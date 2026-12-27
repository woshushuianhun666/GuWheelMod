// ★2026-12-17 第286轮：战斗卡牌奖励的「转数 / 张数 / 稀有度」规则内核
//
// 用户口径（逐条拍板，改之前先读）：
//   ① 一转修为只会拿到「当前转数 ±3」的卡，含边界，最低 1 转、最高 9 转；十转另按 7~10 收。
//   ② 奖励张数 = 当前转数 + 3（1 转 4 张 … 9 转 12 张）。
//   ③ 第 4 张固定是无色/杀招卡，杀招的转数也吃 ±3；第 5 张起回到常规（也吃 ±3）。
//   ④ 稀有度按本体概率：普通房 60/37/3、精英 50/40/10、Boss 必稀有；
//      保底保留：每出一张非稀有，稀有率 +1%，出稀有后清零。
//   ⑤ 商店不吃这套（CardCreationSource.Encounter 之外直接跳过）。
//
// 无转数卡（CardTurn == 0，含本体卡与 349 张待考蛊虫）不受窗口限制 —— 它们没有转数，
// 拿窗口去卡只会把它们整体抽掉，反而违背「±3 只约束转数卡」的本意。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuRewardRules
{
    internal const string Tag = "[蛊界奖励] ";

    internal const int MinTurn = 1;
    internal const int MaxTurn = 9;
    internal const int TurnWindow = 3;      // ±3
    internal const int BaseRewardExtra = 3; // 张数 = 转数 + 3
    internal const int MaxRewardCount = 13; // 十转 10+3
    internal const int ShaZhaoSlot = 3;     // 第 4 张（0 基）

    /// <summary>当前修为转数，钳到 1..10（十转是「仙」档，卡表只到十转）。</summary>
    internal static int Rank => Math.Clamp(GuEconomy.Rank, MinTurn, MaxTurn + 1);

    /// <summary>奖励张数 = 转数 + 3。</summary>
    internal static int RewardCount(int rank) =>
        Math.Clamp(rank + BaseRewardExtra, MinTurn + BaseRewardExtra, MaxRewardCount);

    /// <summary>转数窗口：±3 含边界，夹在 1..9；十转取 7..10。</summary>
    internal static void Window(int rank, out int lo, out int hi)
    {
        if (rank >= MaxTurn + 1) { lo = 7; hi = MaxTurn + 1; return; }
        lo = Math.Max(MinTurn, rank - TurnWindow);
        hi = Math.Min(MaxTurn, rank + TurnWindow);
    }

    /// <summary>转数窗口判定。无转数卡（0）一律放行。</summary>
    internal static bool InWindow(CardModel? card, int lo, int hi)
    {
        int t = GuEconomy.CardTurn(card);
        return t == 0 || (t >= lo && t <= hi);
    }

    // ── 稀有度概率 + 保底 ───────────────────────────────────────────────
    // 本体（spire-codex / teemo 口径）：普通房 60/37/3、精英 50/40/10、Boss 必稀有。
    // 保底：连续非稀有每张 +1% 稀有率（上限 +25%），出稀有后回落到基础值。
    private const float PityStep = 0.01f;
    private const int PityCapSteps = 25;

    private static int _nonRareStreak;
    private static string _pitySeed = "";

    /// <summary>换局（Seed 变）就重置保底计数，避免跨局累积。</summary>
    internal static void SyncPity(string? seed)
    {
        string s = seed ?? "";
        if (string.Equals(s, _pitySeed, StringComparison.Ordinal)) return;
        _pitySeed = s;
        _nonRareStreak = 0;
    }

    internal static CardRarity RollRarity(Rng rng, RoomType? room)
    {
        float common = 0.60f, uncommon = 0.37f, rare = 0.03f;
        switch (room)
        {
            case RoomType.Elite: common = 0.50f; uncommon = 0.40f; rare = 0.10f; break;
            case RoomType.Boss: common = 0.0f; uncommon = 0.0f; rare = 1.0f; break;
        }

        rare = Math.Min(1f, rare + PityStep * Math.Min(_nonRareStreak, PityCapSteps));
        float roll = rng.NextFloat(1f);

        CardRarity got;
        if (roll < rare) got = CardRarity.Rare;
        else if (roll < rare + uncommon) got = CardRarity.Uncommon;
        else got = CardRarity.Common;

        if (got == CardRarity.Rare) _nonRareStreak = 0;
        else if (_nonRareStreak < 10_000) _nonRareStreak++;
        return got;
    }

    /// <summary>当前保底偏移（%），只用于日志。</summary>
    internal static int PityPercent => Math.Min(_nonRareStreak, PityCapSteps);

    /// <summary>按目标稀有度抽卡；该稀有度在窗口内没有卡就降档（稀有→罕见→普通，普通→罕见→稀有）。</summary>
    internal static CardModel? PickByRarity(Rng rng, List<CardModel> pool, CardRarity want)
    {
        if (pool.Count == 0) return null;
        foreach (var lv in Fallbacks(want))
        {
            var tier = pool.Where(c => c.Rarity == lv).ToList();
            if (tier.Count > 0) return tier[rng.NextInt(tier.Count)];
        }
        return pool[rng.NextInt(pool.Count)];
    }

    private static IEnumerable<CardRarity> Fallbacks(CardRarity want)
    {
        yield return want;
        switch (want)
        {
            case CardRarity.Rare:
                yield return CardRarity.Uncommon; yield return CardRarity.Common; break;
            case CardRarity.Uncommon:
                yield return CardRarity.Common; yield return CardRarity.Rare; break;
            default:
                yield return CardRarity.Uncommon; yield return CardRarity.Rare; break;
        }
    }

    /// <summary>把池子裁到转数窗口内（不动入参）。</summary>
    internal static List<CardModel> FilterWindow(IEnumerable<CardModel> pool, int lo, int hi) =>
        pool.Where(c => InWindow(c, lo, hi)).ToList();
}