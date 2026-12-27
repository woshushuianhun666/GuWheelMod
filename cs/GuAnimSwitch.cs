// 蛊界·三套战斗动画的统一开关入口（2026-12-01 新增）。
//
// ── 为什么需要这个文件 ──
// 用户要求「给这三个动画各加一个开关设置」，而且切换要**当场生效**。
// 三套动画分别挂在三个不同节点上（GuQiMenField / GuTaijiField / GuFuheField），
// 各自有独立的静态持有者，所以需要一处统一的地方做「读配置 → 增删节点 → 刷新可见性」。
//
// ── 为什么不做 RitsuLib / BaseLib 设置页（诚实说明）──
// 本机 **RitsuLib 只有源码、没有编译好的 dll**（躺在 mods_disabled_backup 里，
// 全盘搜不到 RitsuLib.dll）；BaseLib 也没有装。
// 本体自带的模组管理页只有"启用/停用整个模组"一个勾选框，**没有每个模组的设置插槽**。
// ⇒ 想做「游戏内点得到的开关」，只有两条路：
//    ① 引进第三方框架（本机没有，且本项目历史上因框架缺失踩过坑）；
//    ② **自己画在已有面板里** ← 选这条。
// 开关落在已经能打开的「八卦洛书」面板（右键八卦洛书遗物），零新依赖、当场生效。
//
// ── 三条设计原则 ──
//   ① 开关只管**显示**，不管玩法：关掉伏鹤卦盘，卦位点亮与奖励照旧；关掉洛书盘，九宫玩法照旧。
//   ② 每次切换都**重新读配置**，不缓存，避免"改了文件但界面没变"这类错位。
//   ③ 任何一步失败都只记日志，绝不让面板卡死或抛异常。
#nullable enable
using System;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>三套战斗动画的统一开关。</summary>
internal static class GuAnimSwitch
{
    /// <summary>
    /// 立即把三个开关作用到当前战斗界面。
    /// <paramref name="hostOrNull"/> 为 null 时自动找当前战斗房间。
    /// </summary>
    internal static void ApplyNow(Node? hostOrNull = null)
    {
        try
        {
            var room = NCombatRoom.Instance;
            Player? me = null;
            try
            {
                var state = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
                me = state is null ? null : LocalContext.GetMe(state);
            }
            catch { }
            if (me?.Creature is null) me = null;

            Node? host = hostOrNull ?? (Node?)room;
            if (host is null || !GodotObject.IsInstanceValid(host)) return;

            // ── ① 八卦洛书盘 ──
            if (GuModSettings.QimenBoardEnabled)
            {
                if (GuQiMenAttach.CurrentNode is null && me is not null)
                    GuQiMenAttach.OnCombatActivate(host, me);
                else
                    GuQiMenAttach.SetVisible(true);
            }
            else
            {
                GuQiMenAttach.SetVisible(false);
            }

            // ── ② 两仪太极盘 ──
            if (GuModSettings.TaijiBoardEnabled)
            {
                if (GuTaijiAttach.CurrentNode is null && me is not null)
                    GuTaijiAttach.OnCombatActivate(host, me);
                GuTaijiAttach.SetVisible(true);
            }
            else
            {
                GuTaijiAttach.SetVisible(false);
            }

            // ── ③ 伏鹤八卦阵 ──
            if (GuModSettings.FuheBoardEnabled)
            {
                if (GuFuheRules.CurrentNode is null && me is not null)
                    GuFuheRules.OnCombatActivate(host, me);
                GuFuheRules.SetVisible(true);
            }
            else
            {
                GuFuheRules.SetVisible(false);
            }

            GD.Print("[蛊界动画] 已应用开关：洛书=" + GuModSettings.QimenBoardEnabled
                     + " 太极=" + GuModSettings.TaijiBoardEnabled
                     + " 伏鹤=" + GuModSettings.FuheBoardEnabled);
        }
        catch (Exception e) { GD.PrintErr("[蛊界动画] 应用开关失败: " + e.Message); }
    }
}