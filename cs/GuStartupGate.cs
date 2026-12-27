// ─────────────────────────────────────────────────────────────────────────────
//  启动闸门 + 继续闸门（第139轮，2026-12-14，用户报「点继续卡死」）
//
//  ── 现场（godot.log 2026-12-14 23:00，行 4413 → 4417-4418 → 5518）──
//    4413  ERROR: AssetLoadException: Asset previously failed to load:
//              res://scenes/ui/character_icons/youhun_mo_zun_character_icon.tscn
//    4416  at CharacterModel.get_Icon_Patch2(CharacterModel this)
//    4417  at NTopBar.Initialize_Patch1(NTopBar this, IRunState runState)
//    4418  at NGlobalUi.Initialize_Patch3(NGlobalUi this, RunState runState)   ← 在这里炸断
//    5518  [ERROR] NullReferenceException
//    5519  at Hook.ShouldProceedToNextMapPoint_Patch1(IRunState runState)
//    5520  at NMapScreen.SetTravelEnabled(Boolean enabled)  ← _runState 为 null
//    5521  at RunManager.Proceed()  ← NEventRoom.Proceed ← 用户点事件「继续」
//
//  ── 根因（0.115 反编译实证，NGlobalUi.cs:230-237 / NRun.cs:193-195）──
//    NGlobalUi.Initialize 是**顺序执行**的五步：
//        TopBar → MultiplayerPlayerContainer → RelicInventory → MapScreen → TimeoutOverlay
//    幽魂魔尊的角色小图 `character_icons/*_icon.tscn` 缺件 ⇒ 第一步 TopBar 就抛
//    AssetLoadException ⇒ 后面四步**一步都没跑** ⇒ `NMapScreen._runState` 永远是 null
//    ⇒ 之后每次「继续」都走 `SetTravelEnabled` → `Hook.ShouldProceedToNextMapPoint(null)`
//    → `runState.IterateHookListeners` NRE ⇒ 异常被 TaskHelper 吞掉、Proceed 没跑完 ⇒ 卡死。
//    这跟 R106（2026-12-13）是**同一个坑的第二次发作**：R106 当时靠
//    `CharacterModel.Icon` 兜底 + `Hook.ShouldProceedToNextMapPoint` 前缀救回，
//    那两段代码在这一轮的重构里**丢失了**（cs/ 里 QGW_PROCEED / QGW_ASSET 全为 0 命中）。
//
//  ── 修法（两层，任一层单独成立都能救活，但都要留）──
//    ① GuGlobalUiSafeInitPatch：Prefix 全接管 `NGlobalUi.Initialize`，
//       五步**各自 try/catch**，任何一步缺件只跳过它自己，后面的（尤其 MapScreen）照跑。
//       MapScreen.Initialize 第一句就是 `_runState = runState`（NMapScreen.cs:722-724），
//       所以只要它能进到方法里，点继续就不会再 NRE。
//       另加一道补刀：五步跑完再检查一次 `_runState`，仍为 null 就用 FieldRef 直接写进去。
//    ② GuProceedGatePatch：Prefix 全接管 `Hook.ShouldProceedToNextMapPoint`，
//       `runState == null` 直接放行；否则逐个监听器 try/catch（null 跳过、抛异常的跳过），
//       任何一个要把游戏挡在地图外的监听器都会重演 R106 的卡死，这里绝不让它炸到调用方。
//
//  ── 为什么不改 NGlobalUi 本体资源 ──
//    缺的是幽魂魔尊整套角色美术（character_icons / map_marker / run_history / transition_mat /
//    card_trail / energy_qidao），属于「气道真美术资源替换替身」那条线的活（任务 #48）。
//    闸门先保证「缺图也能进局、能走路」，美术补上后闸门自然只走正常路径（日志会归零）。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using Godot;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 启动闸门：把 `NGlobalUi.Initialize` 的五步拆成五段独立 try/catch。
/// 任何一步因缺资源抛异常，只跳过该步，绝不让后面的 MapScreen/RelicInventory 跟着不初始化。
/// </summary>
[HarmonyPatch(typeof(NGlobalUi), "Initialize")]
internal static class GuGlobalUiSafeInitPatch
{
    private const string Tag = "[启动闸门] ";

    /// <summary>前缀返回 false ⇒ 不走本体（本体是不带任何容错的顺序执行）。</summary>
    private static bool Prefix(NGlobalUi __instance, RunState runState)
    {
        try
        {
            if (__instance == null || !GodotObject.IsInstanceValid(__instance))
            {
                GD.PrintErr(Tag + "NGlobalUi 实例无效，退回本体流程");
                return true;
            }

            if (runState == null)
            {
                GD.PrintErr(Tag + "runState 为 null（读档/开局的时序问题）→ 照常尝试，失败即跳过");
            }

            Step("TopBar", () => __instance.TopBar?.Initialize(runState));
            Step("MultiplayerPlayerContainer", () => __instance.MultiplayerPlayerContainer?.Initialize(runState));
            Step("RelicInventory", () => __instance.RelicInventory?.Initialize(runState));
            Step("MapScreen", () => __instance.MapScreen?.Initialize(runState));
            Step("TimeoutOverlay", () =>
            {
                var rm = RunManager.Instance;
                if (rm != null) __instance.TimeoutOverlay?.Initialize(rm.NetService, isGameLevel: false);
            });

            RepairMapScreenRunState(__instance, runState);
            return false;
        }
        catch (Exception e)
        {
            // 连分段都炸（理论上不会有）⇒ 退回本体，至少保持原行为
            GD.PrintErr(Tag + "整体接管失败，退回本体: " + e.Message);
            return true;
        }
    }

    private static void Step(string name, Action act)
    {
        try
        {
            act();
        }
        catch (Exception e)
        {
            // 典型就是 AssetLoadException（缺图/缺场景）。这里必须吞掉：
            // NGlobalUi.Initialize 由 NRun._Ready 调用，异常冒泡会让 _Ready 后面的
            // ScreenStateTracker 等初始化全部不执行。
            GD.PrintErr(Tag + name + " 初始化失败（已跳过，不影响其它步）: " + e.GetType().Name + " " + e.Message);
        }
    }

    /// <summary>
    /// 补刀：五步都跑完，`NMapScreen._runState` 还是 null 就手动写进去。
    /// 正常路径走不到这里（MapScreen.Initialize 第一句就赋值），只有 MapScreen 自身
    /// 抛在赋值之前、或 MapScreen 节点缺失时才会命中。
    /// </summary>
    private static void RepairMapScreenRunState(NGlobalUi ui, RunState runState)
    {
        try
        {
            var screen = ui.MapScreen;
            if (screen == null || !GodotObject.IsInstanceValid(screen)) return;

            var field = AccessTools.FieldRefAccess<NMapScreen, RunState?>("_runState");
            if (field(screen) != null) return;
            if (runState == null)
            {
                GD.PrintErr(Tag + "MapScreen._runState 与 runState 双双为 null，无法修复（点继续会被继续闸门放行）");
                return;
            }

            field(screen) = runState;
            GD.Print(Tag + "MapScreen._runState 为空 → 已手动补写，点继续恢复正常");
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "MapScreen._runState 补写失败（继续闸门仍会兜底）: " + e.Message);
        }
    }
}

/// <summary>
/// 继续闸门：全接管 `Hook.ShouldProceedToNextMapPoint`。
/// 本体（Hook.cs:2513-2523）是无容错的 `foreach (var m in runState.IterateHookListeners(null))`：
/// runState 为 null 或列表里出现 null/抛异常的监听器，就会把「点继续」整条链路炸掉。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldProceedToNextMapPoint))]
internal static class GuProceedGatePatch
{
    private const string Tag = "[继续闸门] ";

    private static bool Prefix(IRunState runState, ref bool __result)
    {
        try
        {
            if (runState == null)
            {
                // 地图屏没绑运行时状态（见本文件头部：NGlobalUi.Initialize 被打断）
                // ⇒ 这时没有任何监听器可问，必须放行，否则每次点继续都 NRE。
                __result = true;
                GD.PrintErr(Tag + "runState 为 null（地图屏未初始化）→ 直接放行");
                return false;
            }

            int total = 0, nul = 0, veto = 0, boom = 0;
            foreach (AbstractModel m in runState.IterateHookListeners(null))
            {
                total++;
                if (m == null) { nul++; continue; }
                try
                {
                    if (!m.ShouldProceedToNextMapPoint()) veto++;
                }
                catch (Exception e)
                {
                    boom++;
                    GD.PrintErr(Tag + "监听器 " + m.GetType().Name + " 抛异常（已跳过）: " + e.Message);
                }
            }

            if (nul > 0 || boom > 0)
            {
                GD.Print(Tag + "监听器=" + total + " null=" + nul + " 否决=" + veto + " 异常=" + boom);
            }

            __result = veto == 0;
            return false;
        }
        catch (Exception e)
        {
            // 连枚举都炸 ⇒ 一律放行（绝不回退到本体，本体正是那个 NRE 源）
            __result = true;
            GD.PrintErr(Tag + "枚举失败，强制放行: " + e.Message);
            return false;
        }
    }
}