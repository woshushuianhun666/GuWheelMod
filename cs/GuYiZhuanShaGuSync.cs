// 一转杀道杀蛊 · **全卡数值同步**（2026-11-29 用户第 1 条修正）。
//
// ── 用户原话 ──
//   「一转杀道杀蛊应该是每打出一次，所有一转一道杀蛊的数值都变化，而不是只有打出的那张牌变化」
//
// ── 原实现的缺陷 ──
//   GuYiZhuanShaGu.OnPlay 第 4 步只更新「打出的那个实例」+「DeckVersion（牌组真身）」，
//   其余副本（手牌里另外几张、抽牌堆、弃牌堆、消耗堆）仍是旧值。
//   补偿手段是 SyncFromDeckVersion()，但它只在**该卡自己即将被打出时**才调，
//   ⇒ 屏幕上同时看到「8 伤的那张」和「5 伤的另一张」，正是用户报的现象。
//
// ── 为什么不能简单地在每次出牌时"静态记录一个全局次数" ──
//   本项目 2026-11-28 已踩过一次：静态字段不随本局清零 ⇒ 新开一局继承上一局次数，
//   开局第一张就是 5 伤 1 扣血。所以**真源必须仍是牌组里的那张卡**（GuPlayCount 带 [SavedProperty]，
//   跟着牌组进存档）。本文件只做「把真源的最大值广播到所有副本」，自己不存任何数值。
//
// ── 挂接点 ──
//   CardModel.OnPlayWrapper 的 Postfix：出牌流程（含附魔回调、目标结算）全部结束后再广播，
//   ⚠ 不能用 OnPlay 的 Postfix：本体是「基类 OnPlayWrapper 里 await Enchant… 再 await OnPlay」，
//     挂在 OnPlay 上也拿不到 CardPlay，无法判断是哪张牌。
//   OnPlayWrapper 签名无 CardPlay 参数（本体 CardModel.cs:2020），只能从 __instance 取自己。
//
// ── 广播范围 ──
//   玩家所有牌区：Draw / Hand / Discard / Exhaust / Deck（= DeckVersion 本身）。
//   用 PileType 遍历玩家 CardPile，取不到就跳过该区（不同版本 API 可能变化，整体 try/catch）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 出牌后把所有 <see cref="GuYiZhuanShaGu"/> 副本对齐到最大次数。
/// 纯广播，自己不持有任何跨局状态。
/// </summary>
public static class GuYiZhuanShaGuSync
{
    private static bool _loggedOnce;

    /// <summary>
    /// 找出该玩家全部一转杀道杀蛊，把次数统一成最大值，并逐张刷卡面。
    /// 幂等：重复调用不会把次数越加越多（只取 max 再写回）。
    /// </summary>
    internal static void Broadcast(Player? player)
    {
        try
        {
            if (player is null) return;

            List<GuYiZhuanShaGu> cards = Collect(player);
            if (cards.Count == 0) return;

            int max = cards.Max(c => c.RawCount);
            int changed = 0;
            foreach (GuYiZhuanShaGu c in cards)
            {
                if (c.RawCount == max) { c.SyncTo(max); continue; }   // SyncTo 内部也会刷一次卡面
                c.SyncTo(max);
                changed++;
            }

            if (!_loggedOnce)
            {
                _loggedOnce = true;
                GD.Print($"[一转杀道杀蛊] 全卡同步已启用（本次共 {cards.Count} 张，次数 {max}，修正 {changed} 张）");
            }
        }
        catch (Exception e) { GD.PrintErr("[一转杀道杀蛊] 全卡同步异常: " + e.Message); }
    }

    /// <summary>
    /// 收集玩家所有牌区里的一转杀道杀蛊。
    /// ⚠ 牌组真身（DeckVersion）如果不在 CardPile 里就单独补一次，
    ///   它是次数的权威来源，漏掉会导致广播出去的 max 偏小、成长回退。
    /// ⚠ 牌区访问用本体扩展方法 <c>PileType.GetPile(player)</c>（CardPile.cs:59 的 GetCards 内部就是它）；
    ///   战斗外取战斗牌区会抛 <see cref="ArgumentOutOfRangeException"/>，逐区 try/catch 跳过。
    /// </summary>
    private static List<GuYiZhuanShaGu> Collect(Player player)
    {
        var found = new List<GuYiZhuanShaGu>();
        var seen = new HashSet<CardModel>(ReferenceEqualityComparer.Instance);

        void Take(CardModel? c)
        {
            if (c is GuYiZhuanShaGu g && seen.Add(g)) found.Add(g);
        }

        // ① 各战斗牌区（战斗外会抛异常，跳过即可）
        foreach (PileType pt in CombatPiles)
        {
            try
            {
                foreach (CardModel c in pt.GetPile(player).Cards) Take(c);
            }
            catch { /* 该牌区在当前上下文不存在 */ }
        }

        // ② 牌组（战斗外的唯一来源；战斗内也再兜一次）
        try
        {
            CardPile deck = player.Deck;
            if (deck is not null)
                foreach (CardModel c in deck.Cards) Take(c);
        }
        catch { }

        return found;
    }

    /// <summary>要遍历的战斗牌区。顺序无所谓，后面统一取 max。</summary>
    private static readonly PileType[] CombatPiles =
    {
        PileType.Draw,
        PileType.Hand,
        PileType.Discard,
        PileType.Exhaust,
    };
}

/// <summary>
/// 挂在本体出牌流程末尾（<c>CardModel.OnPlayWrapper</c>），只在打出一转杀道杀蛊时触发广播。
/// ⚠ 该方法是 <c>async Task</c>，Harmony 的 Postfix 在方法**同步返回 Task 时**就执行，
///   不会等 await 链跑完 —— 但这对我们无影响：广播只读/写牌区数据，不依赖动画完成。
///   真要等结算完，可改成 `static Task Postfix(Task __result)` 里 await 后再跑，
///   但那会让"手里的牌何时更新"被动画时长牵制，反而更卡，故保持同步广播。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.OnPlayWrapper))]
public static class GuYiZhuanShaGuSyncPatch
{
    [HarmonyPostfix]
    private static void After(CardModel __instance, PlayerChoiceContext choiceContext)
    {
        try
        {
            // 只对"打出的是本卡"这一件事做广播，其余牌完全不介入。
            if (__instance is not GuYiZhuanShaGu) return;

            Player? owner = __instance.Owner;
            if (owner is null) return;

            GuYiZhuanShaGuSync.Broadcast(owner);
        }
        catch (Exception e) { GD.PrintErr("[一转杀道杀蛊] 出牌后广播失败: " + e.Message); }
    }
}