// ─────────────────────────────────────────────────────────────────────────────
//  GuAscSeerPortPatch —— 进阶 A14 / A20 / A23 / A26 四项「赛尔号原表有、我方之前缺」的机制
//  （R1086，2026-12-27，用户口径：把赛尔号模组 3748889938 的进阶功能复刻进我们模组）
//
//  ★ 命名纪律（用户明令）：本模组的进阶名称**不得**与赛尔号模组文本相同。
//    故这四项全用我方蛊道语汇重新起名，只搬机制与数值，不搬一个字：
//      A14 蛊材腾贵  ← 赛尔号 A14（商店遗物 +30%）       → 只作用于**我方蛊界遗物**
//      A20 元石枯脉  ← 赛尔号 A20（掉落降到 60%）         → 战后**金币奖励** ×0.6
//      A23 残息难续  ← 赛尔号 A23（首回合禁止切换精灵）   → 我方无精灵切换体系 ⇒ 映射为「每回合少抽 4 张」
//      A26 天恩渐薄  ← 赛尔号 A26（战后掉落再降 40%）     → 战后**药水奖励** 40% 直接消失
//
//  ★ 与既有补丁的分工（同一事实只有一个算法，互不重叠）：
//      · A21 遗宝加征（GuAscHighTier.cs）= **本体遗物** +75 金；本文件 A14 只碰我方遗物 +30%。
//        两者用 IsOwnRelic 分界，任何一件遗物只会被其中一个加价一次。
//      · A17 箱箧多虚 = 精英遗物 30% 消失 / 宝箱 30% 空；A26 只动**药水**，不动遗物。
//      · A12 灵药枯竭 = 药水**掉落概率** ×0.6（PotionRewardOdds.Roll）；A26 = 已生成的药水奖励
//        再按 40% 抹掉。两条叠加即「越高阶药水越难见」，与源表阶梯方向一致。
//
//  ⚠ 全部补丁必须登记 ModEntry.cs 的 Group1，否则静默不装。
//  ⚠ 全部 try/catch，异常一律放行原逻辑，绝不因难度系统让游戏崩。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

// ═══════════════════════════════════════════════════════════════════════════
//  A14 蛊材腾贵 —— 商店里的**我方蛊界遗物**涨价 30%
//  本体：MerchantRelicEntry.CalcCost()（与 A21 同一挂点，两个 Postfix 各自分工）
//  ⚠ CalcCost 每次补货/换模型都会重算 ⇒ 语义是「每个定价点都 +30%」，与源表一致。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(MerchantRelicEntry), nameof(MerchantRelicEntry.CalcCost))]
internal static class GuAscA14RelicMarkupPatch
{
    /// <summary>源表原值：+30%（乘法，不是固定加价）。</summary>
    private const double Markup = 1.3;

    private static readonly System.Reflection.FieldInfo? CostField =
        AccessTools.Field(typeof(MerchantEntry), "_cost");

    private static void Postfix(MerchantRelicEntry __instance)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvRelicMarkup)) return;
            if (__instance?.Model == null) return;                 // 已售罄的空格不定价
            if (!GuDifficulty.IsOwnRelic(__instance.Model)) return; // 只涨我方蛊界遗物
            var field = CostField;
            if (field == null) return;

            object? raw = field.GetValue(__instance);
            if (raw is not int oldCost) return;

            int newCost = Math.Max(oldCost + 1, (int)Math.Round(oldCost * Markup));
            if (newCost == oldCost) return;
            field.SetValue(__instance, newCost);
            Log.Info($"[蛊界难度] A14 蛊材腾贵命中: {__instance.Model.Id} {oldCost}⇒{newCost}（等级 {GuDifficulty.Current()}）");
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A14 异常，按原价放行: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A20 元石枯脉 —— 战后金币奖励降到 60%
//  本体：GoldReward.Populate() ⇒ Amount = rng.NextInt(_min, _max + 1)
//        构造期 Amount = -1（IsPopulated=false），**不能**在 GenerateRewardsFor 里改，
//        那里拿到的是尚未掷点的空壳 ⇒ 必须挂 Populate 之后。
//  Amount 是 { get; private set; } ⇒ 反射写 <Amount>k__BackingField。
//  ⚠ 只管「战后金币奖励」这一路；事件/卡牌给的金币不走 GoldReward，不受影响（与源表口径一致）。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(GoldReward), nameof(GoldReward.Populate))]
internal static class GuAscA20GoldDroughtPatch
{
    /// <summary>保留比例（源表：降到 60%）。</summary>
    private const double KeepRatio = 0.6;

    private static readonly System.Reflection.FieldInfo? AmountField =
        AccessTools.Field(typeof(GoldReward), "<Amount>k__BackingField");

    private static void Postfix(GoldReward __instance)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvGoldDrought)) return;
            if (__instance == null) return;
            var field = AmountField;
            if (field == null) return;
            object? raw = field.GetValue(__instance);
            if (raw is not int amount || amount <= 0) return;

            int reduced = Math.Max(1, (int)Math.Floor(amount * KeepRatio));
            if (reduced >= amount) return;
            field.SetValue(__instance, reduced);
            Log.Info($"[蛊界难度] A20 元石枯脉命中: 金币 {amount}⇒{reduced}（等级 {GuDifficulty.Current()}）", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A20 异常，按原额放行: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A23 残息难续 —— **每一回合**少抽 4 张牌
//  源表 A23 是「首回合禁止切换精灵」；我方没有精灵切换体系（是本体 Pet/式神 与自有奴役体），
//  强行拦切换会踩到队友模组的宠物系统 ⇒ 映射为抽牌资源受限。
//  ★用户 2026-12-27 明确改口径：「改为每回合少抽 4 张牌」（原先是只第一回合 -1）。
//    按本体每回合默认抽 5 张计 ⇒ 常态每回合只剩 1 张；最低仍保底 1 张，绝不抽成空手
//    （空手会让整回合无牌可打、也容易被其它模组的抽牌钩子判成异常）。
//  本体：Hook.ModifyHandDraw(ICombatState, Player, decimal, out modifiers) ⇒ decimal
//  ⚠ 不改抽牌上限常量、不动牌堆 ⇒ 无存档影响、多人一致（各端同一条钩子同参数）。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyHandDraw))]
internal static class GuAscA23FirstTurnCurbPatch
{
    /// <summary>每回合少抽的张数（用户 2026-12-27 口径：4 张）。</summary>
    private const decimal DrawPenalty = 4m;

    private static void Postfix(ICombatState combatState, ref decimal __result)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvFirstTurnCurb)) return;
            if (combatState == null) return;
            if (__result <= 1m) return;                   // 已只剩 1 张，不再往下扣
            decimal before = __result;
            __result = Math.Max(1m, __result - DrawPenalty);   // 保底 1 张
            Log.Info($"[蛊界难度] A23 残息难续命中: 第 {combatState.RoundNumber} 回合抽牌 {before}⇒{__result}（-{DrawPenalty}，等级 {GuDifficulty.Current()}）", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A23 异常，按原抽牌数放行: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A26 天恩渐薄 —— 战后药水奖励再按 40% 概率直接消失
//  本体：RewardsSet.GenerateRewardsFor(Player, AbstractRoom) private ⇒ List<Reward>
//        内部 RollForPotionAndAddTo 决定有没有 PotionReward
//  做法：Postfix 后按「楼层+房间」确定性哈希 40% 概率移除 PotionReward。
//        ★ 用确定性哈希（不消耗局内随机流）⇒ 多人各端结果一致；与 A17 同一套写法。
//  ⚠ 只移除**药水**奖励；卡牌/金币/遗物一律不动（遗物归 A17 管，金币归 A20 管）。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(RewardsSet), "GenerateRewardsFor")]
internal static class GuAscA26GraceFadePatch
{
    /// <summary>抹掉药水奖励的比例（源表：−40%）。</summary>
    private const int FadePercent = 40;

    private static void Postfix(Player player, AbstractRoom room, List<Reward> __result)
    {
        try
        {
            if (__result == null || __result.Count == 0) return;
            if (room == null) return;
            if (room.RoomType is not (RoomType.Monster or RoomType.Elite or RoomType.Boss)) return;
            if (!GuDifficulty.Has(GuDifficulty.LvGraceFade)) return;
            var rs = player?.RunState;
            if (!GuDifficulty.DeterministicChance(rs, 2601, FadePercent)) return;

            int removed = __result.RemoveAll(r => r is PotionReward);
            if (removed > 0)
                Log.Info($"[蛊界难度] A26 天恩渐薄命中: 本场战后药水奖励抹掉 {removed} 个（等级 {GuDifficulty.Current()}）", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A26 异常，按原奖励放行: " + ex.Message, 2);
        }
    }
}
