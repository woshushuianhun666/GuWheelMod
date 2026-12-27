// GuChoicePatches —— 把「选择」也交给系统记账（R1001）。
//
// 为什么补这一层：日记桥与三志都有「选择」这一档（choiceMade / mapPick），
// 接线器也留了 OnChoice / OnMapPick 两个口，但引擎侧从来没有第二个调用者 ——
// 玩家拿奖励、嗑药、换幕，系统一声不吭，那么「每个选择都有系统参与」就是空话。
//
// 只挂三个最稳的 Hook（都是本体 public static async Task，签名已用 ilspycmd 核过）：
//   AfterRewardTaken(IRunState, Player, Reward)                     → 拿奖励/跳过
//   AfterPotionUsed(IRunState, ICombatState?, PotionModel, Creature?) → 嗑药
//   AfterMapGenerated(IRunState, ActMap, int actIndex)              → 换了新图（不是选择，是里程碑）
//
// 一切名字只取类型名，不碰 Reward/PotionModel 的成员 —— 那两个模型换版本最容易改属性名，
// 取类型名最多是「Reward」这种丑字，不会编译不过。

using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace GuWheelMod.TianJi
{
    public static class GuChoicePatchState
    {
        public static string LastError = "";
    }

    // ① 奖励被拿走（或跳过）：这是「选择」里最频繁的一种
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterRewardTaken))]
    public static class GuChoiceRewardPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Player player, Reward reward)
        {
            try
            {
                if (player is null) return;
                if (GuNarrBridge.IsOurHost is not null && !GuNarrBridge.IsOurHost(player)) return;
                string kind = reward?.GetType().Name ?? "Reward";
                GuTianJiWiring.OnChoiceTaken("reward", kind);
            }
            catch (Exception e) { GuChoicePatchState.LastError = "choice.reward:" + e.Message; }
        }
    }

    // ② 嗑药：玩家主动用了道具，系统该有反应
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionUsed))]
    public static class GuChoicePotionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, PotionModel potion)
        {
            try
            {
                string kind = potion?.GetType().Name ?? "Potion";
                GuTianJiWiring.OnChoiceTaken("potion", kind);
            }
            catch (Exception e) { GuChoicePatchState.LastError = "choice.potion:" + e.Message; }
        }
    }

    // ③ 新图生成：换幕了。里程碑，不是选择，所以只进纪事、不写「选择」类
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterMapGenerated))]
    public static class GuChoiceMapPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, int actIndex)
        {
            try
            {
                GuTianJiWiring.OnActMap(actIndex);
            }
            catch (Exception e) { GuChoicePatchState.LastError = "choice.map:" + e.Message; }
        }
    }
}
