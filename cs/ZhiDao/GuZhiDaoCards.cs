#nullable enable
// 智道 9 卡（2026-12-19 R530 骨架；R540 接通剩余附魔卡与快照）。
//
// 已接线通路：
//   · 玩意：挂玩意 Tag + 层数，打出得 3 念 3 意。
//   · 新意：挂新意 Tag + 初始 1 层；全局增殖（全部新意卡 +1 层）在 Hook AfterCardPlayed。
//   · 刻意：天生保留；挂刻意 Tag，回合末在 Hook 累计保留回合数，打出按回合数兑念/意。
//   · 假意：本回合正面（+3 能量 / 抽 3 / 自伤 3）；负面挂假意负债 Power，下回合结算（熔断内）。
//   · 特意：三选一（新意/假意/刻意），选中的附魔永久挂到本牌。
//   · 留意：Capture 快照，手牌加入一张执念；执念 Restore 回写。
//   · 杀意 / 天意：Power 型，打出挂对应 Power。
//
// 卡面文案以 cards.loc 为准；本文件只定费用/类型/稀有度/目标与已接线通路。
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>智道附魔·玩意（2 费·技能·普通）：打出附玩意，打出时得 3 念 3 意，可无限叠加。</summary>
public sealed class GuZhiWanYiCard : CardModel
{
    public GuZhiWanYiCard() : base(2, CardType.Skill, CardRarity.Common, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => System.Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        if (me is null || me.IsDead) return;
        // 挂「玩意」Tag，WanYiStack +1（可无限叠）；打出得 3 念、3 意。
        if (play.Card is { } card)
        {
            GuZhiDaoEnchantState.AddTag(card, GuZhiDaoEnchantTags.WanYi);
            GuZhiDaoEnchantState.AddStack(card, "WanYiStack", 1);
        }
        await PowerCmd.Apply<GuNianPower>(ctx, me, 3m, me, this, false);
        await PowerCmd.Apply<GuYiPower>(ctx, me, 3m, me, this, false);
    }
}

/// <summary>智道附魔·新意（3 费·技能·稀有）：附新意（初始 1 层）；每打出任意新意卡，全部新意卡 +1 层。</summary>
public sealed class GuZhiXinYiCard : CardModel
{
    public GuZhiXinYiCard() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => System.Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        if (me is null || me.IsDead) return;
        // 挂新意 Tag，XinYiStack 初始 1；全局增殖在 Hook 内处理。
        if (play.Card is { } card)
        {
            GuZhiDaoEnchantState.AddTag(card, GuZhiDaoEnchantTags.XinYi);
            GuZhiDaoEnchantState.AddStack(card, "XinYiStack", 1);
        }
        await Task.CompletedTask;
    }
}

/// <summary>杀意（1 费·能力·少见）：打出挂杀意；攻击牌由 Hook 累加杀意层，攻击附加等量伤害。</summary>
public sealed class GuZhiShaYiCard : CardModel
{
    public GuZhiShaYiCard() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => System.Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        if (me is null || me.IsDead) return;
        await PowerCmd.Apply<GuShaYiPower>(ctx, me, 1m, me, this, false);
    }
}

/// <summary>天意（2 费·能力·稀有）：打出挂天意；概率判定走 ZhiDaoUtil（占位）。</summary>
public sealed class GuZhiTianYiCard : CardModel
{
    public GuZhiTianYiCard() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => System.Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        if (me is null || me.IsDead) return;
        await PowerCmd.Apply<GuTianYiPower>(ctx, me, 1m, me, this, false);
    }
}

/// <summary>
/// 智道附魔·假意（0 费·技能·少见）：附假意；本回合正面 +3 能量 / 抽 3 / 自伤 3，
/// 下回合由负债 Power 结算负面；惩罚经 GuJiaYiPenaltyCap 熔断。
/// </summary>
public sealed class GuZhiJiaYiCard : CardModel
{
    public GuZhiJiaYiCard() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => System.Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        Player? player = Owner;
        if (me is null || me.IsDead || player is null) return;

        if (play.Card is { } card) GuZhiDaoEnchantState.AddTag(card, GuZhiDaoEnchantTags.JiaYi);

        // 正面：+3 能量、抽 3、自伤 3（Unpowered 自伤，不受格挡/力量加成）。
        try { await PlayerCmd.GainEnergy(3m, player); } catch { }
        try { await CardPileCmd.Draw(ctx, 3m, player); } catch { }
        try { await CreatureCmd.Damage(ctx, me, 3m, (ValueProp)6, null, null); } catch { }

        // 负债：下回合开始结算负面（熔断在负债 Power 内）。
        await PowerCmd.Apply<GuJiaYiDebtPower>(ctx, me, 1m, me, this, false);
    }
}

/// <summary>
/// 智道附魔·刻意（0 费·技能·少见）：天生保留；附刻意并累计保留回合数，
/// 打出时按保留回合数兑念 / 意。保留越久再打收益越高。
/// </summary>
public sealed class GuZhiKeYiCard : CardModel
{
    public GuZhiKeYiCard() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }

    public override IEnumerable<CardKeyword> CanonicalKeywords
    {
        get { yield return CardKeyword.Retain; }
    }

    protected override IEnumerable<DynamicVar> CanonicalVars => System.Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        if (me is null || me.IsDead) return;

        int keptTurns = 0;
        if (play.Card is { } card)
        {
            GuZhiDaoEnchantState.AddTag(card, GuZhiDaoEnchantTags.KeYi);
            keptTurns = GuZhiDaoEnchantState.GetStack(card, "KeYiKeptTurns");
        }
        if (keptTurns > 0)
        {
            await PowerCmd.Apply<GuNianPower>(ctx, me, keptTurns, me, this, false);
            await PowerCmd.Apply<GuYiPower>(ctx, me, keptTurns, me, this, false);
        }
    }
}

/// <summary>智道附魔·特意（1 费·技能·少见）：永久三选一附魔：新意 / 假意 / 刻意。</summary>
public sealed class GuZhiTeYiCard : CardModel
{
    public GuZhiTeYiCard() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => System.Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        Player? player = Owner;
        if (me is null || me.IsDead || player is null || play.Card is null) return;

        // 三张代表卡只用于面板展示与类型判定，裸构造不登记进本场战斗、不污染抽牌堆。
        List<CardModel> options = new()
        {
            new GuZhiXinYiCard(),
            new GuZhiKeYiCard(),
            new GuZhiJiaYiCard(),
        };
        CardModel? chosen = await CardSelectCmd.FromChooseACardScreen(ctx, options, player, true);
        if (chosen is null) return;

        string tag = chosen switch
        {
            GuZhiXinYiCard => GuZhiDaoEnchantTags.XinYi,
            GuZhiKeYiCard => GuZhiDaoEnchantTags.KeYi,
            GuZhiJiaYiCard => GuZhiDaoEnchantTags.JiaYi,
            _ => "",
        };
        if (string.IsNullOrEmpty(tag)) return;

        GuZhiDaoEnchantState.AddTag(play.Card, GuZhiDaoEnchantTags.TeYi);
        GuZhiDaoEnchantState.AddTag(play.Card, tag);
    }
}

/// <summary>智道附魔·留意（3 费·技能·稀有）：记录当前全部状态，向手牌加入一张「执念」。</summary>
public sealed class GuZhiLiuYiCard : CardModel
{
    public GuZhiLiuYiCard() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => System.Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        Player? player = Owner;
        if (me is null || me.IsDead || player is null) return;

        // 落快照（单槽覆盖）；手牌加入一张执念。
        GuYiSnapshot.Capture(me);
        try
        {
            CardModel? relic = me.CombatState.CreateCard<GuZhiZhiNianCard>(player);
            if (relic is not null)
                await CardPileCmd.AddGeneratedCardToCombat(relic, PileType.Hand, player, CardPilePosition.Bottom);
        }
        catch (Exception e) { GD.PrintErr("[留意] 加入执念失败: " + e.Message); }
    }
}

/// <summary>执念（2 费·技能·稀有，衍生）：恢复至「留意」记录的快照状态。</summary>
public sealed class GuZhiZhiNianCard : CardModel
{
    public GuZhiZhiNianCard() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => System.Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature? me = Owner?.Creature;
        if (me is null || me.IsDead) return;
        GuYiSnapshot.RestoreCurrent(me);
        await Task.CompletedTask;
    }
}
