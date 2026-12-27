#nullable enable
// 人定胜天（智道初始遗物，2026-12-19 R540）。
//
// 口径（独立包 Relic_RenDingShengTian）：
//   · 进层 / 拿卡 / 拿遗物 / 拿药水 → 天意 +7、人意 +3
//   · 打出一张牌             → 人意 +7、天意 +3
// 天意计数器走 GuTianYiPower，人意计数器走 GuRenYiPower。
// 持有判定同 GuTianYiShiRelic：只认我方遗物，取不到当没装，不抛。
using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>人定胜天（智道初始遗物）：进层/奖励/药水累加天意与人意，出牌反向累加。</summary>
public sealed class GuRenDingShengTianRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Starter;
    public override bool ShowCounter => true;
}

// ★R936：人意遗物已挪到 cs/GuSanYuanRelics.cs（与天意遗物放一起，三件一对看更清楚），
//   这里不再重复定义，避免同类两名。

/// <summary>人定胜天累加分派（持有遗物才生效）。</summary>
internal static class GuRenDingRelicGrant
{
    internal const int TianYiOnReward = 7;   // 进层/拿卡/遗物/药水：天意 +7
    internal const int RenYiOnReward = 3;    // 进层/拿卡/遗物/药水：人意 +3
    internal const int TianYiOnPlay = 3;     // 出牌：天意 +3
    internal const int RenYiOnPlay = 7;       // 出牌：人意 +7

    internal static bool HasRelic(Player? player)
    {
        try
        {
            if (player is null) return false;
            var id = ModelDb.GetId(typeof(GuRenDingShengTianRelic));
            return player.GetRelicById(id) is not null;
        }
        catch { return false; }
    }

    internal static async Task GrantAsync(Player player, decimal tianYi, decimal renYi)
    {
        if (player.Creature is null) return;
        var ctx = new ThrowingPlayerChoiceContext();
        if (tianYi > 0) await PowerCmd.Apply<GuTianYiPower>(ctx, player.Creature, tianYi, player.Creature, null, false);
        if (renYi > 0) await PowerCmd.Apply<GuRenYiPower>(ctx, player.Creature, renYi, player.Creature, null, false);
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuRenDingCardPlayedPatch
{
    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try
        {
            var p = cardPlay?.Player;
            if (!GuRenDingRelicGrant.HasRelic(p)) return;
            _ = GuRenDingRelicGrant.GrantAsync(p!, GuRenDingRelicGrant.TianYiOnPlay, GuRenDingRelicGrant.RenYiOnPlay);
        }
        catch (Exception e) { GD.PrintErr("[人定胜天] 出牌分派失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
internal static class GuRenDingRoomEnteredPatch
{
    [HarmonyPostfix]
    private static void AfterEntered(IRunState runState, AbstractRoom room)
    {
        try
        {
            var me = runState is null ? null : LocalContext.GetMe(runState);
            if (!GuRenDingRelicGrant.HasRelic(me)) return;
            _ = GuRenDingRelicGrant.GrantAsync(me!, GuRenDingRelicGrant.TianYiOnReward, GuRenDingRelicGrant.RenYiOnReward);
        }
        catch (Exception e) { GD.PrintErr("[人定胜天] 进层分派失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRewardTaken))]
internal static class GuRenDingRewardTakenPatch
{
    [HarmonyPostfix]
    private static void AfterRewardTaken(IRunState runState, Player player, Reward reward)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            if (!GuRenDingRelicGrant.HasRelic(me)) return;
            _ = GuRenDingRelicGrant.GrantAsync(me!, GuRenDingRelicGrant.TianYiOnReward, GuRenDingRelicGrant.RenYiOnReward);
        }
        catch (Exception e) { GD.PrintErr("[人定胜天] 奖励分派失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionProcured))]
internal static class GuRenDingPotionProcuredPatch
{
    [HarmonyPostfix]
    private static void AfterPotion(IRunState runState, ICombatState? combatState, PotionModel potion)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            if (!GuRenDingRelicGrant.HasRelic(me)) return;
            _ = GuRenDingRelicGrant.GrantAsync(me!, GuRenDingRelicGrant.TianYiOnReward, GuRenDingRelicGrant.RenYiOnReward);
        }
        catch (Exception e) { GD.PrintErr("[人定胜天] 药水分派失败: " + e.Message); }
    }
}
