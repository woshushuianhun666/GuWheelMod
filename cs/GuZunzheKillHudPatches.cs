// ═══════════════════════════════════════════════════════════════════
//  尊者击杀 HUD 的装配补丁（2026-12-15 第 183 轮）
//
//  单独成文件的原因：`GuZunzheKillHud.cs` 刻意不含任何 [HarmonyPatch]，
//  这样"哪些类需要进 ModEntry 白名单"一眼可查，不会漏登记。
//
//  ★★ 下面两个类名都**必须**登记进 ModEntry.cs 的 Group1 白名单，
//     否则会「装上但零触发」—— ModEntry.cs:104 / :616 注释写明：
//     带 [HarmonyPatch] 但不在 Group1/Group2 的类直接跳过。
//     （第51轮音乐盒、第121轮都踩过同一个坑。）
//
//  挂载体写法照我方已实机跑通的 GuSplitPlacement.cs:271-291
//  （同一个 NCombatRoom.AddCreature / _ExitTree 组合，已在装机位验证）。
//
//  本体定位（v0.115.0 反编译件核实）：
//    `NCombatRoom` 在 MegaCrit.Sts2.Core.Nodes.Rooms，
//    `public class NCombatRoom : Control`（:34）、
//    `public void AddCreature(Creature creature)`（:745）、
//    `public override void _ExitTree()`（:413）。
//
//  ⚠ 两个 Postfix 全程 try/catch：HUD 是纯表现层，
//    绝不允许因为挂不上面板而把战斗或离场流程打断。
// ═══════════════════════════════════════════════════════════════════
#nullable enable
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 战斗房间里出现**尊者**⇒ 挂上大数字 HUD（幂等，只挂一次）。
///
/// ★★2026-12-15 第190轮（用户：「第一个图的你被击杀、尊者累计伤害、尊者
///   这个只有尊者战斗的时候和尊者一起出现」）：
///   原来 Postfix 里**没有任何尊者判定** ⇒ 任何战斗只要加任何生物就挂 HUD。
///   截图实证：非尊者战斗中左侧露出「你被击杀 0 次／尊者累计伤害 0／尊者 0 / 99」三行红字。
///   ⇒ 加 `GuZunzheGuard.IsZunzhe(creature)` 前置：不是尊者 ⇒ 直接 return 不挂。
///   尊者怪物 id 实机形如 MONSTER.GU_KUANG_MAN_ZUN_MONSTER / GU_JU_YANG_ZUN_MONSTER /
///   GU_YUAN_LIAN_ZUN_MONSTER，判据现成（GuZunzheEternalGuard.cs:69，全工程 20+ 处在用）。
///   离场时 GuZunzheKillHudDetachPatch 已 QueueFree ＋ 清台账 ⇒ 尊者战结束自然消失。
/// </summary>
[HarmonyPatch(typeof(NCombatRoom), "AddCreature")]
internal static class GuZunzheKillHudAttachPatch
{
    private static void Postfix(NCombatRoom __instance, Creature? creature)
    {
        try
        {
            if (creature is null) return;
            if (!GuZunzheGuard.IsZunzhe(creature)) return;   // ★不是尊者 ⇒ 本场这一下不挂 HUD
            GuZunzheKillHudHost.EnsureAttached(__instance);
        }
        catch { /* 表现层，静默 */ }
    }
}

/// <summary>
/// 战斗房间离场 ⇒ 拆 HUD、清台账、清全场切层标记，不带脏数据进下一场。
/// </summary>
[HarmonyPatch(typeof(NCombatRoom), "_ExitTree")]
internal static class GuZunzheKillHudDetachPatch
{
    private static void Postfix(NCombatRoom __instance)
    {
        try
        {
            GuZunzheKillHudHost.Detach(__instance);
            // 坏结局的「已达标/已切层」是全场静态标记，换场必须归零，
            // 否则下一场会一上来就认为"已达 99 次"而立刻切层。
            GuZunzheKillPlayerCyclePower.ResetCombatFlags();
        }
        catch { /* 表现层，静默 */ }
    }
}
