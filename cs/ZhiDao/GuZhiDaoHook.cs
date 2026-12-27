#nullable enable
// 智道全局钩子（2026-12-19 R530 骨架；R540 接通新意增殖与刻意保留计数）。
//
// AfterCardPlayed：
//   · 攻击牌 → 本地玩家杀意 +1（GuShaYiPower）。
//   · 新意牌 → 遍历己方全部新意卡，XinYiStack +1（全局增殖）。
// AfterSideTurnEnd（玩家侧）：
//   · 手牌中带刻意 Tag 的牌，KeYiKeptTurns +1（保留回合计数）。
using System;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuZhiDaoHook
{
    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try
        {
            var p = cardPlay?.Player;
            if (p is null || !LocalContext.IsMe(p)) return;
            if (p.Creature is null || p.Creature.IsDead) return;
            var card = cardPlay.Card;
            if (card is null) return;

            if (card.Type == CardType.Attack)
                _ = ApplyShaYiAsync(p, cardPlay);

            if (GuZhiDaoEnchantState.HasTag(card, GuZhiDaoEnchantTags.XinYi))
                _ = ApplyXinYiBloomAsync(p);
        }
        catch (Exception e) { GD.PrintErr("[智道Hook] 出牌分派失败: " + e.Message); }
    }

    private static async Task ApplyShaYiAsync(Player p, CardPlay play)
    {
        try
        {
            var ctx = new ThrowingPlayerChoiceContext();
            await PowerCmd.Apply<GuShaYiPower>(ctx, p.Creature, 1m, p.Creature, play.Card, false);
        }
        catch (Exception e) { GD.PrintErr("[智道Hook] 杀意累加失败: " + e.Message); }
    }

    /// <summary>打出新意卡后，己方全部新意卡各 +1 层新意（全局增殖）。</summary>
    private static async Task ApplyXinYiBloomAsync(Player p)
    {
        try
        {
            var all = p.PlayerCombatState?.AllCards;
            if (all is null) return;
            foreach (var c in all.ToList())
            {
                if (c is null || !ReferenceEquals(c.Owner, p)) continue;
                if (GuZhiDaoEnchantState.HasTag(c, GuZhiDaoEnchantTags.XinYi))
                    GuZhiDaoEnchantState.AddStack(c, "XinYiStack", 1);
            }
            await Task.CompletedTask;
        }
        catch (Exception e) { GD.PrintErr("[智道Hook] 新意增殖失败: " + e.Message); }
    }
}

/// <summary>回合末（玩家侧）：手牌中刻意牌累计保留回合数。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
internal static class GuZhiDaoTurnEndPatch
{
    [HarmonyPostfix]
    private static void AfterEnd(ICombatState combatState, CombatSide side)
    {
        try
        {
            if (side != CombatSide.Player) return;
            var me = LocalContext.GetMe(combatState);
            if (me is null) return;
            var hand = PileType.Hand.GetPile(me);
            if (hand is null) return;
            foreach (var c in hand.Cards.ToList())
            {
                if (GuZhiDaoEnchantState.HasTag(c, GuZhiDaoEnchantTags.KeYi))
                    GuZhiDaoEnchantState.AddStack(c, "KeYiKeptTurns", 1);
            }
        }
        catch (Exception e) { GD.PrintErr("[智道Hook] 刻意计数失败: " + e.Message); }
    }
}
