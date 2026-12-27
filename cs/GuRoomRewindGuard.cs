#nullable disable
// 房间回跳守卫（R1108 / 2026-12-27）
//
// ── 现场（用户 godot2026-12-27T11.34.28.log 实证）──
//   19455 [Trainer] RestSite Proceed Prefix: IsNestedEvent=False
//   21995 [Trainer] SaveCurrentRoom: type=Event, point=Ancient, modelId=EVENT.NEOW
//   22000 BeforeRoomEntered → rest.enter            ← 先古之民刚存完就被换成火堆
//   22229 [Trainer] SaveCurrentRoom: type=Monster ... ENCOUNTER.SLIMES_NORMAL
//   22263 [Trainer] RestSite Proceed Prefix: IsNestedEvent=True
//   22264 [Trainer] ReturnToSavedRoom: roomType=Monster ... ENCOUNTER.SLIMES_NORMAL
//   22265 [Trainer] Re-entering combat: ENCOUNTER.SLIMES_NORMAL
//   ⇒ 用户看到的「每一层打着打着就跳进下一场战斗」，来源是工坊模组
//     Free Loadout（3747573916，FreeLoadout.dll，Bootstrap=FreeLoadout.TrainerBootstrap）
//     的「训练态」：它把当前房间存成 SavedRoom，之后 RestSite / Event 的 Proceed 会被
//     它的 RestSiteProceedReturnPatch / EventProceedReturnPatch 拽回那个存档房间，
//     于是同一层会**第二次**开战（Re-entering combat）。这不是我们模组的代码。
//     全游戏目录 dll 双编码扫描（_scan_trainer_dll_20261227.py）唯一命中
//     workshop\content\2868840\3747573916\FreeLoadout.dll。
//
// ── 本文件干什么（不动别人的模组，只给我们自己上保险）──
//   ① 记「这一层已经打过、已经打完」；
//   ② 若同一层**在 10 分钟内又开了一场战斗** ⇒ 判定为回跳/串场，等 0.8 秒怪装配好后
//      直接按胜利收尾（复用 GuBattleSelfHeal 的清怪 + CheckWinCondition 通路），
//      玩家不会卡在第二场莫名其妙的战斗里；
//   ③ 兜住「点了回合结束没反应」：给 NEndTurnButton.OnRelease 挂一个只记时间的探针，
//      看门狗发现「点了 >2.5 秒、交互还锁着、也没有卡在播动画」就立刻强制放行
//      （原来的 8 秒钝感阈值保留，作为第二道）。
//
//   关闭开关：%APPDATA%\SlayTheSpire2\gu_room_rewind_guard_off.txt（存在即不接线）
//   自愈流水：%APPDATA%\SlayTheSpire2\gu_selfheal.jsonl（kind=rewind / endturn_unstick）
#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>房间回跳（同一层重复开战）守卫 + 结束回合点击探针。</summary>
internal static class GuRoomRewindGuard
{
    private const string OffSwitch = "gu_room_rewind_guard_off.txt";
    private const double SameFloorWindowSec = 600.0;   // 10 分钟内同层再开战 = 回跳
    private const double SettleDelaySec = 0.8;

    /// <summary>这一层第一场战斗的起始时刻。</summary>
    private static readonly Dictionary<int, double> _startedAt = new();
    /// <summary>这一层已经打完（AfterCombatEnd 过）的层号。</summary>
    private static readonly HashSet<int> _endedFloors = new();

    internal static int RewindsCaught;
    internal static int RewindsCleared;
    internal static int EndTurnUnsticks;

    /// <summary>最近一次「点了结束回合」的时刻（秒）。0 = 没有待办。</summary>
    internal static double LastEndTurnClickSec;

    private static double _pendingSince = -1;
    private static bool _attached;

    private static double Now => Time.GetTicksMsec() / 1000.0;

    internal static void Attach(HarmonyLib.Harmony harmony)
    {
        try
        {
            if (_attached) return;
            if (FileAccess.FileExists("user://" + OffSwitch))
            {
                GD.Print("[房间回跳守卫] 已被 user://" + OffSwitch + " 关闭，不接线");
                return;
            }

            int ok = 0, bad = 0;
            if (TryPatch(harmony, typeof(Hook), "BeforeCombatStart", nameof(Postfix_CombatStart))) ok++; else bad++;
            if (TryPatch(harmony, typeof(Hook), "AfterCombatEnd", nameof(Postfix_CombatEnd))) ok++; else bad++;

            // 结束回合按钮：只挂「记时间」的探针，不动它的逻辑
            if (TryPatchAny(harmony, "MegaCrit.Sts2.Core.Nodes.Combat.NEndTurnButton", "OnRelease",
                    nameof(Postfix_EndTurnClick))) ok++; else bad++;

            _attached = true;
            GD.Print($"[房间回跳守卫] 已挂 {ok} 处（失败 {bad}）：同层重复开战自动收尾 + 结束回合点击探针");
        }
        catch (Exception e)
        {
            GD.PrintErr("[房间回跳守卫] 接线异常: " + e);
        }
    }

    private static bool TryPatch(HarmonyLib.Harmony harmony, Type type, string name, string patchName)
    {
        try
        {
            MethodInfo target = AccessTools.Method(type, name);
            MethodInfo patch = AccessTools.Method(typeof(GuRoomRewindGuard), patchName);
            if (target == null || patch == null)
            {
                GD.PrintErr($"[房间回跳守卫] 找不到 {type.Name}.{name}（patch={patch != null}）");
                return false;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(patch));
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr($"[房间回跳守卫] {type.Name}.{name} 挂载失败: {e.Message}");
            return false;
        }
    }

    /// <summary>按「类型名 + 方法名」找重载（不指定参数表，取第一个），用于外部模组的 UI 类。</summary>
    private static bool TryPatchAny(HarmonyLib.Harmony harmony, string typeFullName, string methodName, string patchName)
    {
        try
        {
            Type type = AccessTools.TypeByName(typeFullName);
            if (type == null)
            {
                GD.PrintErr($"[房间回跳守卫] 类型不存在：{typeFullName}");
                return false;
            }
            MethodInfo target = null;
            foreach (MethodInfo m in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name == methodName && !m.IsAbstract) { target = m; break; }
            }
            MethodInfo patch = AccessTools.Method(typeof(GuRoomRewindGuard), patchName);
            if (target == null || patch == null)
            {
                GD.PrintErr($"[房间回跳守卫] 找不到 {typeFullName}.{methodName}（patch={patch != null}）");
                return false;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(patch));
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr($"[房间回跳守卫] {typeFullName}.{methodName} 挂载失败: {e.Message}");
            return false;
        }
    }

    // ─────────────────── 开战 / 收战 ───────────────────

    private static void Postfix_CombatStart(IRunState runState)
    {
        try
        {
            if (runState == null) return;
            int floor = runState.TotalFloor;
            double now = Now;

            bool alreadyEnded = _endedFloors.Contains(floor);
            bool sameFloorAgain = _startedAt.TryGetValue(floor, out double firstAt) && now - firstAt < SameFloorWindowSec;

            if (alreadyEnded || sameFloorAgain)
            {
                RewindsCaught++;
                GuBattleSelfHeal.LogJsonl("rewind", "floor=" + floor + " ended=" + alreadyEnded + " again=" + sameFloorAgain);
                GD.PrintErr($"[房间回跳守卫] 第 {floor} 层又开了一场战斗（已打完={alreadyEnded}，同层重复={sameFloorAgain}）"
                            + " —— 判定为房间回跳/串场，" + SettleDelaySec.ToString("0.0") + " 秒后按胜利收尾（累计 " + RewindsCaught + " 次）");
                if (_pendingSince < 0) _pendingSince = now;
                return;
            }

            _startedAt[floor] = now;
            if (_startedAt.Count > 64) _startedAt.Clear();
        }
        catch (Exception e)
        {
            GD.PrintErr("[房间回跳守卫] 开战探针异常（已吞）: " + e.Message);
        }
    }

    private static void Postfix_CombatEnd(IRunState runState, CombatRoom room)
    {
        try
        {
            if (runState == null) return;
            int floor = runState.TotalFloor;
            _endedFloors.Add(floor);
            if (_endedFloors.Count > 128) _endedFloors.Clear();
            _pendingSince = -1;   // 本层正常收尾了，清掉待处理
        }
        catch (Exception e)
        {
            GD.PrintErr("[房间回跳守卫] 收战探针异常（已吞）: " + e.Message);
        }
    }

    private static void Postfix_EndTurnClick()
    {
        try { LastEndTurnClickSec = Now; }
        catch { }
    }

    // ─────────────────── 看门狗每帧调用 ───────────────────

    /// <summary>由 GuBattleWatchdog 每 0.25 秒调一次（必须在主线程）。</summary>
    internal static void Tick(double now)
    {
        // ① 回跳战斗：等怪装配稳定后收尾
        if (_pendingSince >= 0 && now - _pendingSince >= SettleDelaySec)
        {
            _pendingSince = -1;
            try
            {
                CombatManager cm = CombatManager.Instance;
                if (cm != null && cm.IsInProgress)
                {
                    GuBattleSelfHeal.FinishCombatNow(cm, "room-rewind");
                    RewindsCleared++;
                }
                else
                {
                    GD.Print("[房间回跳守卫] 待收尾的战斗已经自己结束了，无需插手");
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[房间回跳守卫] 收尾回跳战斗失败（已吞）: " + e.Message);
            }
        }

        // ② 结束回合点了没反应：2.5 秒仍锁着交互、也没有卡在播动画 ⇒ 立刻放行
        if (LastEndTurnClickSec > 0 && now - LastEndTurnClickSec > 2.5 && now - LastEndTurnClickSec < 60)
        {
            try
            {
                CombatManager cm = CombatManager.Instance;
                if (cm == null || !cm.IsInProgress) { LastEndTurnClickSec = 0; return; }

                // 敌方回合点结束回合本来就该「没反应」，别在这里插手，也别留待办
                try
                {
                    var st = cm.DebugOnlyGetState();
                    if (st != null && st.CurrentSide != CombatSide.Player) { LastEndTurnClickSec = 0; return; }
                }
                catch { }

                if (!cm.PlayerActionsDisabled) { LastEndTurnClickSec = 0; return; }   // 已经进下一回合了

                if (GuBattleSelfHeal.HasCardAnimating(now)) return;                   // 正在播动画，别插手

                if (GuBattleSelfHeal.UnstickPlayerActions(cm, "endturn-click-" + (now - LastEndTurnClickSec).ToString("0.0") + "s"))
                {
                    EndTurnUnsticks++;
                    GuBattleSelfHeal.LogJsonl("endturn_unstick", "after-click");
                    GD.PrintErr($"[房间回跳守卫] 点了回合结束 {(now - LastEndTurnClickSec):0.0}s 仍未进下一回合 —— 已强制放行交互（累计 {EndTurnUnsticks} 次）");
                }
                LastEndTurnClickSec = 0;
            }
            catch (Exception e)
            {
                GD.PrintErr("[房间回跳守卫] 回合结束兜底异常（已吞）: " + e.Message);
                LastEndTurnClickSec = 0;
            }
        }
    }
}
