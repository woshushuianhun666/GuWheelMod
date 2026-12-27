// 「前有古人」召唤体的外观接管补丁（2026-12-17 第198轮新增）。
//
// ── 用户报的现象 ──
// 「前有古人召唤出来的角色或者怪物怎么是 NOPE 没有对应的形象」
//
// ── 真根因（godot.log 行 102250 / 110462~110697 实证）──
// 壳类 GuGurenPet 原来把外观路径按扮演对象的 entry 硬拼：
//     SceneHelper.GetScenePath("creature_visuals/" + entry.ToLowerInvariant())
// 对**角色**（SILENT / XIULUO_KAIJIA）成立 —— 角色的 .tscn 在磁盘上。
// 但赛尔号那批怪的场景**根本不在磁盘上**，由 RitsuLib 运行时工厂现造：
//     ERROR: Cannot open file 'res://scenes/creature_visuals/seer_monster_seer_storm_goddess_stiya_monster.tscn'.
//     [ERROR] Encountered exception loading the creature visuals for 风暴女神·斯蒂亚.
//             Falling back to error scene. Exception: System.NullReferenceException
//        at MegaCrit.Sts2.Core.Models.MonsterModel.CreateVisuals_Patch3(MonsterModel this)
//     [wujimozun_anim] 场景 id: 节点='Fallback' 场景='res://scenes/creature_visuals/fallback.tscn'
// 本体的回退是 `MonsterModel.CreateFallbackVisuals()`（MonsterModel.cs:296，路径 :30），
// 那张错误占位图就是玩家看到的 NOPE。
//
// ── 为什么不能只改 VisualsPath 指过去 ──
// 磁盘上没有这个文件，任何路径都打不开。真立绘来自挂在**同一个方法**上的别人补丁：
//     RitsuLib STS2RitsuLib.Scaffolding.Content.Patches.ModModelRuntimeGodotFactoryPatches
//                +MonsterCreatureVisualsRuntimeFactoryPatch.Prefix  (Priority 800)
//     BaseLib    CustomCreateVisuals                               (Priority 400)
// 它们写的是 `__result`，而且要**在被扮演的那个模型上被调用**才生效。
// ⇒ 所以正解是：在 Postfix 里调 `被扮演模型自己的 CreateVisuals()`，
//   这次调用会经过上面两个工厂补丁 ⇒ 拿到真立绘。
//
// ── 为什么只挂 Postfix ──
// 同一方法上已有 RitsuLib(800) / BaseLib(400) / 我方 GuZunzheHandDrawnVisualsPatch(400)。
// ★ 一个方法上**禁止挂第二个 Prefix**（Harmony 只认一个，会直接让补丁安装失败），
//   而 Postfix 可以多个共存 ⇒ 本补丁只写 [HarmonyPostfix]。
//   我方兄弟补丁 GuZunzheHandDrawnVisualsPatch 与本补丁互斥（它要求怪物类型在手绘表里，
//   GuGurenPet 不在表里 ⇒ 它必然原样返回），不会互相覆盖。
//
// ── 失败即无害 ──
// 全程 try/catch，任何一级拿不到就保留 __result（= 原来的错误场景），
// 行为与改动前完全一致，不会让召唤或战斗崩掉。
#nullable enable
using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 扮演对象的外观场景不在磁盘上时（<see cref="GuGurenPet.GuVisualsPathMissing"/>），
/// 改由被扮演模型自己造视觉，绕开本体回退到错误场景。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), "CreateVisuals")]
internal static class GuGurenVisualsPatch
{
    [HarmonyPostfix]
    private static void After(MonsterModel __instance, ref NCreatureVisuals __result)
    {
        try
        {
            // 只处理古人壳，别的怪物一行都不执行。
            if (__instance is not GuGurenPet g) return;
            // 标志由 VisualsPath 的 getter 在同一次调用内先置好（getter 早于 Postfix）。
            if (!g.GuVisualsPathMissing) return;

            string entry = g.GuLookEntry ?? "";
            string before = __result?.GetType().Name ?? "null";

            // ① 扮演的是怪物：让那个怪自己造（这次会经过 RitsuLib / BaseLib 的运行时工厂）。
            NCreatureVisuals? v = TryBuild(() => g.LookMonsterPublic()?.CreateVisuals(),
                                           "怪物 " + entry, out string from);

            // ② 扮演的是角色：CharacterModel.CreateVisuals()（:269）是独立方法、同样返回 NCreatureVisuals。
            if (v is null)
                v = TryBuild(() => g.LookCharacterPublic()?.CreateVisuals(),
                             "角色 " + entry, out from);

            // ③ 都不行，最后试我方尊者手绘序列帧（BuildCore 内部已自查 %Visuals 能否解析）。
            if (v is null && GuZunzheHandDrawn.HasRoleById(entry))
            {
                try
                {
                    NCreatureVisuals? built = GuZunzheHandDrawn.BuildById(entry);
                    if (built is not null) { v = built; from = "手绘 " + entry; }
                }
                catch (Exception e) { GD.PrintErr("[古人][形象] 手绘兜底失败: " + e.Message); }
            }

            if (v is null)
            {
                GD.PrintErr("[古人][形象] 三级兜底全部失败，保留错误场景（扮演 " + entry + "）");
                return;
            }

            __result = v;
            GD.Print("[古人][形象] 已接管 → " + from + "（原=" + before + "）");
        }
        catch (Exception ex)
        {
            // 绝不抛出去：本体在 CardModel.OnPlayWrapper 里调到这里，抛出会让召唤整条链断掉。
            GD.PrintErr("[古人][形象] 补丁异常（保留原视觉）: " + ex.Message);
        }
    }

    /// <summary>安全执行一次造视觉调用；null / 异常都当失败，并记录来源标签。</summary>
    private static NCreatureVisuals? TryBuild(Func<NCreatureVisuals?> build, string label, out string from)
    {
        from = "";
        try
        {
            NCreatureVisuals? r = build();
            if (r is null) return null;
            from = label;
            return r;
        }
        catch (Exception e)
        {
            GD.PrintErr("[古人][形象] " + label + " 造视觉失败: " + e.Message);
            return null;
        }
    }
}
