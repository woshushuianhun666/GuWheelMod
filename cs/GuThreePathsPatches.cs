// ─────────────────────────────────────────────────────────────────────────────
//  三元问道·补丁层（R936 / 2026-12-25，第二版：按用户口述口径）
//
//  六个补丁，各管一件事：
//    ① GuThreePathsForcePatch      —— 「必读」：每局第一次抽事件时把结果换成三元问道
//    ② GuThreePathsMilestonePatch  —— 出牌累计天意/人意 + 100 张牌 / 1000 点里程碑 → 随机成尊遗物
//    ③ GuThreePathsCombatPatch     —— 开战：拍加点快照；顺带把「本场已用加点」清位
//    ④ GuThreePathsRestorePatch    —— 战斗结束 / 进入下一个房间：把加点改过的数值复原
//    ⑤ GuThreePathsResetPatch      —— 新开一局把开关与账本清零
//    ⑥ （加点入口本身是 GuAddPoint.TryAddPoint，供控制台/面板调用，不是补丁）
//
//  ⚠ 全部类名必须登记 ModEntry 第 1 组白名单，否则 PatchAll 静默跳过（E-526/E-529 坑，
//    R934 就栽在这上面：21 个 GuSeerAll 补丁类从落地起没进白名单，效果全是死代码）。
//
//  ⚠ 为什么「必读」挂 ActModel.PullNextEvent 而不是 Hook.ModifyNextEvent：
//    ModifyNextEvent 已被 GuRelicOverlay（遗物链路）占用，且它拿到的是「候选事件」；
//    PullNextEvent 返回值就是「本房间最终显示哪个事件」，Postfix 改 __result 最直白。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Rngs;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// ① 必读：每局第一次抽事件，直接换成三元问道。
///
/// 判据放宽：只要这局没弹过、且抽出来的是别的事件，就替换。
/// 这样无论玩家走第 1 幕第 4 个问号还是第 3 幕最后一个问号，第一次进事件房必是本事件；
/// 弹过一次后 FiredThisRun = true，之后恢复本体随机（不会把整局事件全顶掉）。
/// 多人局：非本地端不改，避免两端事件不一致（改动那端会同步）。
/// </summary>
[HarmonyPatch(typeof(ActModel), nameof(ActModel.PullNextEvent))]
public static class GuThreePathsForcePatch
{
    [HarmonyPostfix]
    private static void AfterPullNextEvent(RunState runState, ref EventModel __result)
    {
        try
        {
            if (GuThreePathsState.FiredThisRun) return;
            if (__result is null) return;
            if (__result is GuThreePathsEvent) { GuThreePathsState.FiredThisRun = true; return; }
            if (runState is null) return;

            try
            {
                if (runState.Players is not null && runState.Players.Count > 1
                    && !LocalContext.ContainsMe(runState.Players)) return;
            }
            catch { }

            var forced = ModelDb.Event<GuThreePathsEvent>();
            if (forced is null)
            {
                GD.PrintErr("[蛊界三元] 必读失败：ModelDb.Event<GuThreePathsEvent>() 取不到"
                            + "（事件模型没进模型库？「必读」就永远不会换）");
                return;
            }
            GuThreePathsState.FiredThisRun = true;
            GD.Print("[蛊界三元] 必读触发：本局第一次事件已替换为三元问道（原：" + __result.GetType().Name + "）");
            try { GuSanYuanSelfCheck.LogLate(); } catch { }
            try { GD.Print("[蛊界三元] " + GuThreePathsEvent.LocalizationSelfCheck()); }
            catch (Exception e2) { GD.PrintErr("[蛊界三元] 文案自检异常: " + e2.Message); }
            __result = forced;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界三元] 必读替换失败（按原版事件继续）: " + e.Message);
        }
    }
}

/// <summary>
/// ② 出牌累计 + 里程碑。
///
/// ⚠ 只算账、不发 buff：buff 由 GuSanYuanCardPlayedPatch 走 GuRenDingRelicGrant 发放（同一份代码，
///   避免「天意 +3 一次、+9 再一次」的两套数值打架）。
/// 天意岔：每张牌累计 天意 +3（＝人定胜天出牌口径）
/// 人意岔：每张牌累计 人意 +7（＝人定胜天出牌口径）
/// 两条共同里程碑：
///   · 每累计 100 张牌        → 随机成尊遗物 ×1
///   · 每累计 1000 点天意/人意 → 随机成尊遗物 ×1（结算后扣 1000，可重复）
/// 账本在 GuThreePathsState（run 级静态），因为 Power 计数器每场战斗都会被清空。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
public static class GuThreePathsMilestonePatch
{
    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try
        {
            if (GuThreePathsState.Oath == GuOath.None) return;
            var me = cardPlay?.Player;
            if (me is null) return;

            GuThreePathsState.CardsPlayed++;

            if (GuThreePathsState.Oath == GuOath.Heaven)
                GuThreePathsState.TotalTianYi += GuTianYiRelic.TianYiOnPlay;
            else if (GuThreePathsState.Oath == GuOath.Human)
                GuThreePathsState.TotalRenYi += GuRenYiShiRelic.RenYiOnPlay;

            // ── 里程碑：每 100 张牌 ──
            if (GuThreePathsState.CardsPlayed % GuThreePathsEvent.CardsPerMilestone == 0)
            {
                GuThreePathsEvent.GrantMilestoneReward("累计打出 " + GuThreePathsState.CardsPlayed + " 张牌");
                _ = GuChengZunPool.GrantRandomAsync(me,
                    "累计打出 " + GuThreePathsState.CardsPlayed + " 张牌");
            }

            // ── 里程碑：每 1000 点（按当前岔路取对应点数）──
            int pts = GuThreePathsState.Oath == GuOath.Heaven ? GuThreePathsState.TotalTianYi : GuThreePathsState.TotalRenYi;
            while (pts >= GuThreePathsEvent.PointsPerMilestone)
            {
                pts -= GuThreePathsEvent.PointsPerMilestone;
                if (GuThreePathsState.Oath == GuOath.Heaven) GuThreePathsState.TotalTianYi = pts;
                else GuThreePathsState.TotalRenYi = pts;
                string why = "累计 " + GuThreePathsEvent.PointsPerMilestone + " 点"
                             + (GuThreePathsState.Oath == GuOath.Heaven ? "天意" : "人意");
                GuThreePathsEvent.GrantMilestoneReward(why);
                _ = GuChengZunPool.GrantRandomAsync(me, why);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 出牌累计失败: " + e.Message); }
    }
}

/// <summary>
/// ③ 开战：拍加点快照（只在本心岔生效），并把「本场已用加点」清位。
/// 挂 Hook.BeforeCombatStart 的 Postfix——与 GuDifficultyPatches A15 段同一落点，已被实证可用。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
public static class GuThreePathsCombatPatch
{
    [HarmonyPostfix]
    private static void AfterBeforeCombatStart(IRunState runState)
    {
        try
        {
            if (GuThreePathsState.Oath != GuOath.Self) return;
            var me = runState is null ? null : LocalContext.GetMe(runState);
            GuAddPoint.Snapshot(me);
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 开战快照失败: " + e.Message); }
    }
}

/// <summary>
/// ④ 复原：战斗结束 / 进入下一个房间时把加点改过的数值恢复原样。
/// 用户原话：「进入每一幕下一层，下一个节点时，所有变化过的恢复原样。战斗结束…恢复正常。」
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
public static class GuThreePathsRestoreAfterCombatPatch
{
    [HarmonyPostfix]
    private static void AfterCombatEnd(IRunState runState)
    {
        try
        {
            // R1011：战斗结束是天然存档点（天意/人意计数本场刚累计完），无条件写一次账本。
            // 放在 SnapshotTaken 提前返回之前，否则多数战斗都不会落盘。
            GuThreePathsPersist.Save(GuThreePathsPersist.SeedOf(runState), "战斗结束");
            if (!GuThreePathsState.SnapshotTaken) return;
            var me = runState is null ? null : LocalContext.GetMe(runState);
            _ = GuAddPoint.RestoreAsync(me, "战斗结束");
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 战斗结束复原失败: " + e.Message); }
    }
}

/// <summary>④-b 进下一个房间（下一层/下一节点）时再兜一次复原（幂等，没拍过快照就空转）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
public static class GuThreePathsRestoreOnRoomPatch
{
    [HarmonyPostfix]
    private static void AfterRoomEntered(IRunState runState, AbstractRoom room)
    {
        try
        {
            // R1028：老存档补发「蛊界万象·控制台」遗物。
            //   开局清单（StarterRelicTypes）只管新局；用户已在跑的局面进任何房间都会被这里补上，
            //   幂等（已有就不再发），因此不会重复。
            GuWanxiangConsoleRelic.EnsureGranted(runState);

            // R1031：老存档补发「百世书·天命」（所有角色通用初始遗物）。
            //   与新局清单（StarterRelicTypes/CachedStarterTypes）同一幂等口径：已有就不再发。
            GuBookOfAgesRelic.EnsureGranted(runState);

            // R1037：老存档补发「蛊界纪事·冒险日志」（所有角色通用初始遗物）。
            //   用户口径：「蛊界万象里的冒险日志……独立出来单独做成一个所有角色通用初始遗物」。
            //   与新局清单（StarterRelicTypes/CachedStarterTypes）同一幂等口径：已有就不再发。
            GuAdventureLogRelic.EnsureGranted(runState);

            // R1059：老存档补发「天机·本命系统」（所有角色通用初始遗物，点它 = F6 系统面板）。
            //   用户口径：「这个系统做成通用初始遗物吧」「F6也可以唤出」。
            //   与新局清单（StarterRelicTypes/CachedStarterTypes）同一幂等口径：已有就不再发。
            GuTianJiRelic.EnsureGranted(runState);

            // R1076：身份兜底派生。新局钩子（GuTianJiNewRunPatch）若因时机/异常没绑上，
            //   进第一个房间时补一次；已绑且种子一致就立即返回（BootResume 幂等），
            //   不重置账本、不重播穿越音。根因见 GuTianJiRunHooks.cs 头注释。
            try { GuWheelMod.TianJi.GuTianJiWiring.BootResume(runState); } catch { }

            // R1011：进节点也落一次盘（与战斗结束互为兜底），同样放在提前返回之前。
            GuThreePathsPersist.Save(GuThreePathsPersist.SeedOf(runState), "进入下一个节点");
            if (!GuThreePathsState.SnapshotTaken) return;
            var me = runState is null ? null : LocalContext.GetMe(runState);
            _ = GuAddPoint.RestoreAsync(me, "进入下一个节点");
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 进节点复原失败: " + e.Message); }
    }
}

/// <summary>
/// ⑤ 新开一局清零：与 GuWheelNewRunPatch 同一落点（NGame.StartNewSingleplayerRun 的 Postfix）。
/// 清本事件的账本 + 尊者守护层数覆盖（否则下一局还带着「人意」的 9 层）。
/// </summary>
[HarmonyPatch(typeof(NGame), nameof(NGame.StartNewSingleplayerRun))]
public static class GuThreePathsResetPatch
{
    [HarmonyPostfix]
    private static void AfterStartNewRun()
    {
        try
        {
            var old = GuThreePathsState.Oath;
            int oldGuard = GuZunzheGuard.LayerOverride;
            bool fired = GuThreePathsState.FiredThisRun;
            GuThreePathsState.ResetForNewRun();
            if (old != GuOath.None || fired || oldGuard != 0)
                GD.Print("[蛊界三元] 新局清零：上一局誓约 " + old + " / 守护覆盖 " + oldGuard
                         + " / 已弹 " + fired + " → 全清");
            // 新局这一刻 ModelDb 已就绪 ⇒ 在这里复核「事件模型认不认、三件遗物在不在库里」
            try { GuSanYuanSelfCheck.LogLate(); } catch { }
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 新局清零失败（忽略）: " + e.Message); }
    }
}