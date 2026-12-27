// 异常状态 Power 基类（R1023，2026-12-26）。
//
// 【口径来源】用户指令：「赛尔号模组的所有异常状态 BUFF 都复刻到我们模组里，BUFF 的名字是
//   （道痕·衍生状态 · <原异常名>），不要出现赛尔号/赛尔字眼，代码可以照抄」。
//   27 种名单与逐条数值取自 Seer Wiki「异常状态」页（2026-12-18 版）与反编译包
//   SeerAbnormalStatus.AllStatuses。那份名单是硬口径：27 种，其中狂暴/星赐/凝滞/超频
//   4 种被硬性排除在随机池外，但仍然是异常状态。
//
// 【与已有 GuSeerPowers.g.cs 的区别】
//   那 139 条是第 45 轮的「单效果近似」——比如 GuSeerBurnPower 只做了「自身造成伤害 -1 点」，
//   完全没做「回合开始受 3 点不可格挡伤害」这个核心 DoT；GuSeerAshPower 只做了 -20%，
//   没做「回合末转化 2 层烧伤」。异常状态是复合机制，单效果档位装不下，所以另起一套：
//   本基类按「倍率 / 固伤 / 下限 / 上限 / 回合开始自伤 / 回合末衰减」六族参数收敛，
//   子类只填自己的方向与数值，机制留在基类统一实现，才能一条条对得上 wiki。
//
// 【本工程没有的属性怎么处理】
//   异常状态里用到「命中 / 先制 / PP / 闪避率」四处是原模组独有属性，本工程没有对等物。
//   按用户既定的 MC 折算口径（秒÷10、格→防御、血→临时生命）做等价折算，并在各自
//   description 里写明白折算方向，不允许静默丢效果：
//     命中 -1/层      → 攻击伤害额外 -5%/层
//     先制 1 层       → 1 层力量
//     PP 恢复 2 点    → 2 点格挡
//     闪避率 +5%/层   → 略去（只在描述里说明原机制）
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 27 种「道痕·衍生状态」的统一基类。
/// <para>
/// 层数一律是 <see cref="PowerStackType.Counter"/>：这些状态在源里全部按「持续回合数」计，
/// 且绝大多数回合末 -1。负数层无意义，故 <see cref="AllowNegative"/> 关掉。
/// </para>
/// </summary>
public abstract class GuAbnormalStatusPower : PowerModel
{
    /// <summary>不可格挡 + 不受力量加成（ValueProp.Unblockable|Unpowered = 2|4 = 6），工程内固伤统一口径。</summary>
    protected const ValueProp UnblockableFixed = (ValueProp)6;

    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    // ── 六族参数（子类按需覆写）──

    /// <summary>自身造成的攻击伤害倍率。</summary>
    protected virtual decimal AttackMultiplier(decimal stacks) => 1m;

    /// <summary>自身受到的攻击伤害倍率。</summary>
    protected virtual decimal TakenMultiplier(decimal stacks) => 1m;

    /// <summary>自身造成的攻击伤害固定增减（负数为减）。</summary>
    protected virtual decimal AttackFlatBonus(decimal stacks) => 0m;

    /// <summary>自身受到攻击伤害的固定下限（不足则补到该值）。</summary>
    protected virtual decimal TakenDamageFloor(decimal stacks) => 0m;

    /// <summary>自身单次伤害上限。</summary>
    protected virtual decimal SingleHitDamageCap(decimal stacks) => decimal.MaxValue;

    /// <summary>回合开始时对自身造成的不可格挡固化伤害。</summary>
    protected virtual decimal TurnStartSelfDamage(decimal stacks) => 0m;

    /// <summary>回合末是否自动 -1 层（转化类/中毒/流血自己接管时覆写为 false）。</summary>
    protected virtual bool DecayAtTurnEnd => true;

    // ── 钩子 ──

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (amount <= 0m) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        if (dealer == Owner)
        {
            decimal m = AttackMultiplier(Amount);
            return m <= 0m ? 1m : m;
        }
        if (target == Owner)
        {
            decimal m = TakenMultiplier(Amount);
            return m <= 0m ? 1m : m;
        }
        return 1m;
    }

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (amount <= 0m || !props.IsPoweredAttack()) return 0m;

        if (dealer == Owner)
        {
            decimal flat = AttackFlatBonus(Amount);
            // 不允许把伤害压成负数；最多压到 0
            if (flat < 0m && -flat >= amount) return -amount;
            return flat;
        }

        if (target == Owner)
        {
            decimal floor = TakenDamageFloor(Amount);
            if (floor > 0m && amount < floor) return floor - amount;
        }
        return 0m;
    }

    public override decimal ModifyDamageCap(Creature? target, ValueProp props, Creature? dealer,
        CardModel? cardSource, CardPlay? cardPlay)
    {
        if (dealer != Owner) return decimal.MaxValue;
        return SingleHitDamageCap(Amount);
    }

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null || side != Owner.Side) return;

        try { await OnOwnerTurnStart(new ThrowingPlayerChoiceContext()); }
        catch { }

        try
        {
            decimal dmg = TurnStartSelfDamage(Amount);
            if (dmg > 0m && Owner.IsAlive)
            {
                await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), Owner, dmg, UnblockableFixed, null, null);
            }
        }
        catch { }

        try { await AfterTurnStartDamage(); }
        catch { }
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (Owner is null || side != Owner.Side) return;

        try { await OnOwnerTurnEnd(choiceContext); }
        catch { }

        if (DecayAtTurnEnd)
        {
            try { await PowerCmd.Decrement(this); }
            catch { }
        }
    }

    /// <summary>己方回合开始、自伤结算之前的钩子。</summary>
    protected virtual Task OnOwnerTurnStart(PlayerChoiceContext ctx) => Task.CompletedTask;

    /// <summary>己方回合开始、自伤结算之后的钩子（中毒/流血这类「结算后衰减」写这里）。</summary>
    protected virtual Task AfterTurnStartDamage() => Task.CompletedTask;

    /// <summary>己方回合结束、通用 -1 之前的钩子。</summary>
    protected virtual Task OnOwnerTurnEnd(PlayerChoiceContext ctx) => Task.CompletedTask;

    // ── 工具 ──

    /// <summary>给持有者自己挂另一条衍生状态。</summary>
    protected async Task ApplySelf<T>(decimal amount) where T : PowerModel
    {
        if (Owner is null || amount <= 0m) return;
        await PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), Owner, amount, Owner, null, true);
    }

    /// <summary>给指定单位挂另一条衍生状态。</summary>
    protected async Task ApplyTo<T>(Creature target, decimal amount) where T : PowerModel
    {
        if (target is null || !target.IsAlive || amount <= 0m) return;
        await PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), target, amount, Owner, null, true);
    }

    /// <summary>把自身层数改成指定值（用于「减半」这类非线性衰减，走 PowerCmd.ModifyAmount）。</summary>
    protected async Task SetStacks(decimal newStacks)
    {
        if (Owner is null) return;
        decimal delta = newStacks - Amount;
        if (delta == 0m) return;
        try
        {
            await PowerCmd.ModifyAmount(new ThrowingPlayerChoiceContext(), this, delta, Owner, null, true);
        }
        catch { }
    }
}