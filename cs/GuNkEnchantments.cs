// 16 附魔复刻（2026-12-19 R503，用户指令「16 个附魔…都接入」）。
//
// 来源：HowNikaidoHiro（二阶堂希罗）Compat 0.114.0 反编译
//       D:\DoubaoMod\03_中间产物\nikaido_逆向\full_src\HowNikaidoHiro.HowNikaidoHiroCode.Enchantments\
// 未接的 16 个类在此逐个落地（R474 遗留至此，此前源码 `: EnchantmentModel` 子类 = 0 个）。
//
// ★ 为什么不再用对方的 ModEnchantmentTemplate/[RegisterEnchantment]：
//   RitsuLib 的自动注册会给 ID 加「<模组ID>_ENCHANTMENT_」前缀（对方词条是
//   HOW_NIKAIDO_HIRO_ENCHANTMENT_TEAM_LEADER_CHARM），我方 ID 规则必须与 120 个 Power 一致
//   （类名 → GU_XXX 大写蛇形、无额外前缀），故直接 `: EnchantmentModel`，
//   走本体对模组程序集的自有扫描注册。
//
// ★ 命名：类名统一 GuNk<原名>Enchant（GuNk = 二阶堂希罗线），词条显示名一律加「附魔·」前缀，
//   与对方原名区分（同 R467 对 BUFF 的口径）。
//
// ★ 图标：EnchantmentModel 无自定义图标通路时用本体 missing_enchantment.png；
//   我方未做 16 张 png（pck 未加资源）⇒ 实机图标是「缺失附魔」占位，已记在交接单降级项。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>16 附魔共同基类：不可叠层；只允许附在攻击/技能/能力牌上。</summary>
public abstract class GuNkEnchantBase : EnchantmentModel
{
    public override bool IsStackable => false;

    // CardType：1 = Attack，2 = Skill，3 = Power（与对方基类同口径）
    public override bool CanEnchantCardType(CardType cardType) => (int)cardType is 1 or 2 or 3;

    protected static Player? OwnerOf(CardPlay? cp) => cp?.Card.Owner;

    protected static void ResetCostToZero(CardModel card)
        => card.EnergyCost.AddThisCombat(-card.EnergyCost.Canonical, false);
}

/// <summary>只能附在攻击/技能牌上的子集（对方 NikaidoHiroEnchantmentNoPower 同口径）。</summary>
public abstract class GuNkEnchantNoPowerBase : GuNkEnchantBase
{
    public override bool CanEnchantCardType(CardType cardType) => (int)cardType is 1 or 2;
}

// ── 1 团队领头人的气质：打出时把本牌放回抽牌堆顶端 ─────────────────────────────
public sealed class GuNkTeamLeaderCharmEnchant : GuNkEnchantNoPowerBase
{
    public override async Task AfterCardPlayedLate(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (cardPlay?.Card is null || Card is null || cardPlay.Card != Card) return;
        // PileType 1 = Draw，CardPilePosition 2 = 顶端
        await CardPileCmd.Add(Card, (PileType)1, (CardPilePosition)2, null, false);
    }
}

// ── 2 预防压力：2 格挡 + 2 活力 ────────────────────────────────────────────────
public sealed class GuNkStressReliefEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner?.Creature is null || cardPlay is null) return;
        await CreatureCmd.GainBlock(owner.Creature, 2m, (ValueProp)4, null, false);
        await PowerCmd.Apply<VigorPower>(choiceContext, owner.Creature, 2m, owner.Creature, cardPlay.Card, false);
    }
}

// ── 3 每天写日记：2 层临时敏捷 ────────────────────────────────────────────────
public sealed class GuNkDailyDiaryEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner?.Creature is null || cardPlay is null) return;
        await PowerCmd.Apply<AnticipatePower>(choiceContext, owner.Creature, 2m, owner.Creature, cardPlay.Card, false);
    }
}

// ── 4 赤红的蝴蝶：2 层临时力量 ────────────────────────────────────────────────
public sealed class GuNkCrimsonButterflyEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner?.Creature is null || cardPlay is null) return;
        await PowerCmd.Apply<SetupStrikePower>(choiceContext, owner.Creature, 2m, owner.Creature, cardPlay.Card, false);
    }
}

// ── 5 化作残骸：获得 1 个「石头形状的药水」 ───────────────────────────────────
public sealed class GuNkTurnToRubbleEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner is null) return;
        await PotionCmd.TryToProcure<PotionShapedRock>(owner);
    }
}

// ── 6 与艾玛的再会：随机常见牌入手牌，附加「虚无」 ────────────────────────────
public sealed class GuNkEmaReunionEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner is null || cardPlay is null) return;
        // Rarity 2 = 常见（对方同口径）
        IEnumerable<CardModel> pool = owner.Character.CardPool
            .GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint)
            .Where(c => (int)c.Rarity == 2);
        CardModel? card = CardFactory.GetDistinctForCombat(owner, pool, 1, owner.RunState.Rng.CombatCardGeneration).FirstOrDefault();
        if (card is null) return;
        CardCmd.ApplyKeyword(card, (CardKeyword)2); // 2 = 虚无
        await CardPileCmd.AddGeneratedCardToCombat(card, (PileType)2, owner, (CardPilePosition)1);
    }
}

// ── 7 与奈叶香的再会：随机无色牌入手牌，附加「虚无」 ─────────────────────────
public sealed class GuNkNanokaReunionEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner is null || cardPlay is null) return;
        IEnumerable<CardModel> pool = ModelDb.CardPool<ColorlessCardPool>()
            .GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint);
        CardModel? card = CardFactory.GetDistinctForCombat(owner, pool, 1, owner.RunState.Rng.CombatCardGeneration).FirstOrDefault();
        if (card is null) return;
        CardCmd.ApplyKeyword(card, (CardKeyword)2); // 2 = 虚无
        await CardPileCmd.AddGeneratedCardToCombat(card, (PileType)2, owner, (CardPilePosition)1);
    }
}

// ── 8 发狂挣扎：自身 1 易伤，抽牌堆塞一张本牌复制品 ──────────────────────────
public sealed class GuNkPanicStruggleEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner?.Creature is null || cardPlay is null) return;
        await PowerCmd.Apply<VulnerablePower>(choiceContext, owner.Creature, 1m, owner.Creature, cardPlay.Card, false);
        await CardPileCmd.AddGeneratedCardToCombat(cardPlay.Card.CreateClone(), (PileType)1, owner, (CardPilePosition)1);
    }
}

// ── 9 避免产生感情：随机敌人 1 易伤 + 1 虚弱 ─────────────────────────────────
public sealed class GuNkAvoidAttachmentEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner is null || cardPlay is null) return;
        List<Creature> enemies = cardPlay.Card.CombatState?.Enemies?
            .Where(c => c.IsAlive && c.CanReceivePowers).ToList() ?? new List<Creature>();
        if (enemies.Count == 0) return;
        Creature target = enemies[owner.RunState.Rng.CombatCardGeneration.NextInt(enemies.Count)];
        await PowerCmd.Apply<VulnerablePower>(choiceContext, target, 1m, owner.Creature, cardPlay.Card, false);
        await PowerCmd.Apply<WeakPower>(choiceContext, target, 1m, owner.Creature, cardPlay.Card, false);
    }
}

// ── 10 询问名侦探的意见：从抽牌堆选 1 张入手牌（真选牌界面） ─────────────────
public sealed class GuNkDetectiveAdviceEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner is null) return;
        List<CardModel> draw = ((PileType)1).GetPile(owner).Cards.ToList();
        if (draw.Count == 0) return;
        var prefs = new CardSelectorPrefs(new LocString("cards", "GU_NK_SELECT_FROM_DRAW_PROMPT"), 1);
        CardModel? chosen = (await CardSelectCmd.FromSimpleGrid(choiceContext, draw, owner, prefs)).FirstOrDefault();
        if (chosen is null) return;
        await CardPileCmd.Add(chosen, (PileType)2, (CardPilePosition)1, null, false);
    }
}

// ── 11 典狱长报时：对随机敌人造成「当前回合数」伤害 ──────────────────────────
public sealed class GuNkWardenChimeEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner is null || cardPlay is null) return;
        List<Creature> enemies = cardPlay.Card.CombatState?.Enemies?
            .Where(c => c.IsAlive && c.CanReceivePowers).ToList() ?? new List<Creature>();
        if (enemies.Count == 0) return;
        Creature target = enemies[owner.RunState.Rng.CombatCardGeneration.NextInt(enemies.Count)];
        decimal round = cardPlay.Card.CombatState?.RoundNumber ?? 0;
        await CreatureCmd.Damage(choiceContext, target, round, (ValueProp)4, owner.Creature);
    }
}

// ── 12 逃走。被杀。醒来。：失去 2 生命，生命上限 +1 ──────────────────────────
public sealed class GuNkRunDieWakeEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner?.Creature is null || cardPlay is null) return;
        await CreatureCmd.Damage(choiceContext, owner.Creature, 2m, (ValueProp)14, owner.Creature); // 14 = 直接扣血（HP loss）
        await CreatureCmd.GainMaxHp(owner.Creature, 1m);
    }
}

// ── 13 食堂顺来的小刀：生成 1 张小刀入手，并给小刀附「墨化」 ─────────────────
public sealed class GuNkCafeteriaKnifeEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner is null || cardPlay is null) return;
        IEnumerable<CardModel> shivs = await Shiv.CreateInHand(owner, 1, cardPlay.Card.CombatState, null);
        foreach (CardModel c in shivs) CardCmd.Enchant<Inky>(c, 1m);
    }
}

// ── 14 自证清白：本牌本场战斗费用 -1 ────────────────────────────────────────
public sealed class GuNkSelfVindicationEnchant : GuNkEnchantNoPowerBase
{
    public override Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        cardPlay?.Card?.EnergyCost.AddThisCombat(-1, false);
        return Task.CompletedTask;
    }
}

// ── 15 消灭证据：选 1 张手牌消耗（不能选本牌自己） ──────────────────────────
public sealed class GuNkDestroyEvidenceEnchant : GuNkEnchantBase
{
    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner is null || cardPlay is null) return;
        List<CardModel> hand = ((PileType)2).GetPile(owner).Cards
            .Where(c => c != cardPlay.Card).ToList();
        if (hand.Count == 0) return;
        var prefs = new CardSelectorPrefs(CardSelectorPrefs.ExhaustSelectionPrompt, 1);
        CardModel? chosen = (await CardSelectCmd.FromHand(choiceContext, owner, prefs, null, this)).FirstOrDefault();
        if (chosen is null) return;
        await CardCmd.Exhaust(choiceContext, chosen, false, false);
    }
}

// ── 16 舞台剧：集齐其余 15 种附魔后，3 张金卡选 1，本回合费用 0 入手 ─────────
public sealed class GuNkStagePlayEnchant : GuNkEnchantBase
{


    /// <summary>
    /// 原作 IsEnchantmentPoolComplete 的等价实现（2026-12-19 R508 按反编译原文对齐）：
    /// 取 PileType 6（牌组）的卡，只看 card.Enchantment 的运行时类型（不看多附魔额外槽），
    /// 要求 16 种附魔全部出现——原作 All(EnchantmentPool) 也把自身算在 16 里。
    /// </summary>
    private static bool PoolComplete(Player owner)
    {
        HashSet<Type> seen = new();
        foreach (CardModel c in ((PileType)6).GetPile(owner).Cards)
        {
            EnchantmentModel? e = c.Enchantment;
            if (e is not null) seen.Add(e.GetType());
        }
        return GuNkEnchantRegistry.Types.All(seen.Contains);
    }

    public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        Player? owner = OwnerOf(cardPlay);
        if (owner is null || cardPlay is null) return;
        if (!PoolComplete(owner)) return;

        // Rarity 4 = 金卡（对方同口径）
        List<CardModel> golds = CardFactory
            .GetDistinctForCombat(owner,
                owner.Character.CardPool.GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint)
                    .Where(c => (int)c.Rarity == 4),
                3, owner.RunState.Rng.CombatCardGeneration)
            .ToList();
        if (golds.Count == 0) return;
        CardModel? chosen = await CardSelectCmd.FromChooseACardScreen(choiceContext, golds, owner, true);
        if (chosen is null) return;
        ResetCostToZero(chosen);
        await CardPileCmd.AddGeneratedCardToCombat(chosen, (PileType)2, owner, (CardPilePosition)1);
    }
}

/// <summary>
/// 16 个附魔的登记表（R518）：舞台剧条件与炼蛊「附魔炼」共用同一份类型清单。
/// 实例一律走 ModelDb.GetByIdOrNull(ModelDb.GetId(t))，与 GuLianSystem.AllEnchantments 同口径。
/// </summary>
internal static class GuNkEnchantRegistry
{
    internal static readonly Type[] Types =
    {
        typeof(GuNkTeamLeaderCharmEnchant), typeof(GuNkStressReliefEnchant), typeof(GuNkDailyDiaryEnchant),
        typeof(GuNkCrimsonButterflyEnchant), typeof(GuNkTurnToRubbleEnchant), typeof(GuNkEmaReunionEnchant),
        typeof(GuNkNanokaReunionEnchant), typeof(GuNkPanicStruggleEnchant), typeof(GuNkAvoidAttachmentEnchant),
        typeof(GuNkDetectiveAdviceEnchant), typeof(GuNkWardenChimeEnchant), typeof(GuNkRunDieWakeEnchant),
        typeof(GuNkCafeteriaKnifeEnchant), typeof(GuNkSelfVindicationEnchant), typeof(GuNkDestroyEvidenceEnchant),
        typeof(GuNkStagePlayEnchant),
    };

    /// <summary>16 条 canonical 实例（查不到的跳过，不抛）。</summary>
    internal static List<EnchantmentModel> All()
    {
        List<EnchantmentModel> list = new(16);
        foreach (Type t in Types)
        {
            try
            {
                EnchantmentModel? m = ModelDb.GetByIdOrNull<EnchantmentModel>(ModelDb.GetId(t));
                if (m is not null) list.Add(m);
            }
            catch { }
        }
        return list;
    }
}
