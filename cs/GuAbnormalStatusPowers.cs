// 「道痕·衍生状态」27 条（R1023，2026-12-26）。
//
// 名单与逐条数值来源：Seer Wiki 异常状态页（12/18/26 版）+ 反编译包
// SeerAbnormalStatus.AllStatuses（27 项，其中狂暴/星赐/凝滞/超频 4 项排除在随机池外）。
// 显示名统一「道痕·衍生状态 · <原名>」，任何对外文本不出现原模组名。
//
// 机制一律照源：倍率方向、固伤数值、衰减时机（回合开始结算后 / 回合末 / 减半 / 转化）逐条对齐。
// 本工程没有的属性（命中 / 先制 / PP / 闪避率）按既定折算口径折成等价值，见各类注释。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

// ══════════════════════════════════════════════════════════════════
// 一、排除在随机池外的 4 种（仍是异常状态，可被免疫/驱散/转移）
// ══════════════════════════════════════════════════════════════════

/// <summary>道痕·衍生状态 · 狂暴。造成的攻击伤害 +15%。回合末 -1。</summary>
public sealed class GuStatusFuryPower : GuAbnormalStatusPower
{
    public override PowerType Type => PowerType.Buff;

    protected override decimal AttackMultiplier(decimal stacks) => 1.15m;
}

/// <summary>
/// 道痕·衍生状态 · 星赐。造成的攻击伤害 +10%；回合结束时恢复自身随机一张牌 2 点 PP。
/// <para>本工程没有 PP 体系，2 点 PP 按既有折算口径等值为 <b>2 点格挡</b>。回合末 -1。</para>
/// </summary>
public sealed class GuStatusStarBlessingPower : GuAbnormalStatusPower
{
    public override PowerType Type => PowerType.Buff;

    protected override decimal AttackMultiplier(decimal stacks) => 1.10m;

    protected override async Task OnOwnerTurnEnd(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive) return;
        await CreatureCmd.GainBlock(Owner, 2m, (ValueProp)0, null);
    }
}

/// <summary>
/// 道痕·衍生状态 · 凝滞。免疫其它衍生状态；回合末 -1。
/// <para>
/// 源另有「怪物持有 → 非攻击意图失效 / 玩家持有 → 无法额外抽牌」两条，本工程没有
/// 「意图失效」与「额外抽牌拦截」的对等钩子，这两条不实现，其余照源。
/// </para>
/// </summary>
public sealed class GuStatusStasisPower : GuAbnormalStatusPower
{
    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target,
        decimal amount, Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (target != Owner || amount <= 0m) return false;
        if (canonicalPower is null) return false;
        if (ReferenceEquals(canonicalPower, this)) return false;
        if (canonicalPower is not GuAbnormalStatusPower) return false;

        modifiedAmount = 0m;
        return true;
    }
}

/// <summary>
/// 道痕·衍生状态 · 超频。回合开始获得 1 层先制；移除时获得 2 层瘫痪；触发后 -1。
/// <para>本工程没有先制，1 层先制按折算口径等值为 <b>1 层力量</b>。</para>
/// </summary>
public sealed class GuStatusOverclockPower : GuAbnormalStatusPower
{
    protected override async Task OnOwnerTurnStart(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive) return;
        await PowerCmd.Apply<StrengthPower>(ctx, Owner, 1m, Owner, null, true);
    }

    public override async Task AfterRemoved(Creature oldOwner)
    {
        try
        {
            if (oldOwner is null || !oldOwner.IsAlive) return;
            await PowerCmd.Apply<GuStatusParalysisPower>(new ThrowingPlayerChoiceContext(), oldOwner, 2m, oldOwner, null, true);
        }
        catch { }
    }
}

// ══════════════════════════════════════════════════════════════════
// 二、减伤类 8 种（睡眠另见 GuSeerSleepPowers.cs，已按本源 30% 口径重做）
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 道痕·衍生状态 · 害怕。攻击伤害 -10%；回合开始失去等同层数的命中；回合末层数减半（向下取整）。
/// <para>命中按折算口径折成 <b>每层额外 -5% 攻击伤害</b>（第 1 层即 -10%−0，第 2 层 -15%…）。</para>
/// </summary>
public sealed class GuStatusFearPower : GuAbnormalStatusPower
{
    protected override decimal AttackMultiplier(decimal stacks) => 0.90m - 0.05m * Math.Max(0m, stacks - 1m);

    protected override bool DecayAtTurnEnd => false;

    protected override async Task OnOwnerTurnEnd(PlayerChoiceContext ctx)
    {
        decimal next = Math.Floor(Math.Max(0m, Amount) / 2m);
        if (next <= 0m)
        {
            try { await PowerCmd.Remove(this); } catch { }
            return;
        }
        await SetStacks(next);
    }
}

/// <summary>道痕·衍生状态 · 沸涌。受到的攻击伤害至少为 5。回合末 -1。</summary>
public sealed class GuStatusBoilingPower : GuAbnormalStatusPower
{
    protected override decimal TakenDamageFloor(decimal stacks) => 5m;
}

/// <summary>
/// 道痕·衍生状态 · 失明。攻击时 50% 概率自伤（该次攻击的 10%），其余情况伤害降至 70%。回合末 -1。
/// </summary>
public sealed class GuStatusBlindPower : GuAbnormalStatusPower
{
    private static readonly Random Rng = new Random();

    protected override decimal AttackMultiplier(decimal stacks) => 0.70m;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || !Owner.IsAlive) return;
        if (dealer != Owner) return;
        if (!props.IsPoweredAttack()) return;
        if (result.TotalDamage <= 0) return;

        bool selfHit;
        lock (Rng) selfHit = Rng.Next(100) < 50;
        if (!selfHit) return;

        try
        {
            decimal backlash = Math.Floor(result.TotalDamage * 0.10m);
            if (backlash < 1m) backlash = 1m;
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), Owner, backlash, UnblockableFixed, null, null);
        }
        catch { }
    }
}

/// <summary>道痕·衍生状态 · 衰弱。每层使受到的攻击伤害 +15%。回合末 -1。</summary>
public sealed class GuStatusWeakenPower : GuAbnormalStatusPower
{
    protected override decimal TakenMultiplier(decimal stacks) => 1m + 0.15m * Math.Max(0m, stacks);
}

/// <summary>
/// 道痕·衍生状态 · 瘫痪。攻击伤害 -10%；回合结束时若本回合未造成过伤害，
/// 获得虚弱 1 层 + 易伤 1 层。回合末 -1。
/// </summary>
public sealed class GuStatusParalysisPower : GuAbnormalStatusPower
{
    private bool _dealtDamageThisTurn;

    protected override decimal AttackMultiplier(decimal stacks) => 0.90m;

    protected override Task OnOwnerTurnStart(PlayerChoiceContext ctx)
    {
        _dealtDamageThisTurn = false;
        return Task.CompletedTask;
    }

    public override Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (dealer == Owner && result.TotalDamage > 0) _dealtDamageThisTurn = true;
        return Task.CompletedTask;
    }

    protected override async Task OnOwnerTurnEnd(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive) return;
        if (_dealtDamageThisTurn) return;
        try
        {
            await PowerCmd.Apply<WeakPower>(ctx, Owner, 1m, Owner, null, true);
            await PowerCmd.Apply<VulnerablePower>(ctx, Owner, 1m, Owner, null, true);
        }
        catch { }
    }
}

/// <summary>道痕·衍生状态 · 麻痹。攻击伤害 -10%；回合开始获得 1 层易伤。回合末 -1。</summary>
public sealed class GuStatusMaPower : GuAbnormalStatusPower
{
    protected override decimal AttackMultiplier(decimal stacks) => 0.90m;

    protected override async Task OnOwnerTurnStart(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive) return;
        await PowerCmd.Apply<VulnerablePower>(ctx, Owner, 1m, Owner, null, true);
    }
}

/// <summary>道痕·衍生状态 · 感染。攻击伤害 -10%；回合末获得 2 层中毒。回合末 -1。</summary>
public sealed class GuStatusInfectPower : GuAbnormalStatusPower
{
    protected override decimal AttackMultiplier(decimal stacks) => 0.90m;

    protected override async Task OnOwnerTurnEnd(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive) return;
        await ApplySelf<GuStatusPoisonPower>(2m);
    }
}

// ══════════════════════════════════════════════════════════════════
// 三、转化类 4 种
// ══════════════════════════════════════════════════════════════════

/// <summary>道痕·衍生状态 · 冰封。攻击伤害 -10%；回合结束时移除并转化为 2 层冻伤。</summary>
public sealed class GuStatusFreezePower : GuAbnormalStatusPower
{
    protected override decimal AttackMultiplier(decimal stacks) => 0.90m;

    protected override bool DecayAtTurnEnd => false;

    protected override async Task OnOwnerTurnEnd(PlayerChoiceContext ctx)
    {
        if (Owner is null) return;
        try
        {
            if (Owner.IsAlive) await ApplySelf<GuStatusFrostbitePower>(2m);
            await PowerCmd.Remove(this);
        }
        catch { }
    }
}

/// <summary>道痕·衍生状态 · 神游。攻击伤害 -10%；回合末获得 2 层睡眠。回合末 -1。</summary>
public sealed class GuStatusTrancePower : GuAbnormalStatusPower
{
    protected override decimal AttackMultiplier(decimal stacks) => 0.90m;

    protected override async Task OnOwnerTurnEnd(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive) return;
        await ApplySelf<GuSeerSleepPower>(2m);
    }
}

/// <summary>道痕·衍生状态 · 焚烬。攻击伤害 -10%；回合末获得 2 层烧伤。回合末 -1。</summary>
public sealed class GuStatusAshPower : GuAbnormalStatusPower
{
    protected override decimal AttackMultiplier(decimal stacks) => 0.90m;

    protected override async Task OnOwnerTurnEnd(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive) return;
        await ApplySelf<GuStatusBurnPower>(2m);
    }
}

/// <summary>道痕·衍生状态 · 易燃。造成攻击伤害 -10%；受到攻击时获得 2 层烧伤。回合末 -1。</summary>
public sealed class GuStatusFlammablePower : GuAbnormalStatusPower
{
    protected override decimal AttackMultiplier(decimal stacks) => 0.90m;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || !Owner.IsAlive) return;
        if (target != Owner) return;
        if (!props.IsPoweredAttack()) return;
        if (result.UnblockedDamage <= 0) return;

        try { await ApplySelf<GuStatusBurnPower>(2m); }
        catch { }
    }
}

// ══════════════════════════════════════════════════════════════════
// 四、持续伤害类 6 种（回合开始结算）
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 道痕·衍生状态 · 烧伤。回合开始受 3 点不可格挡伤害；攻击伤害 -1（每层）。
/// 回合开始结算后 -1。
/// </summary>
public sealed class GuStatusBurnPower : GuAbnormalStatusPower
{
    protected override decimal TurnStartSelfDamage(decimal stacks) => 3m;

    protected override decimal AttackFlatBonus(decimal stacks) => -Math.Max(0m, stacks);

    protected override bool DecayAtTurnEnd => false;

    protected override async Task AfterTurnStartDamage()
    {
        try { await PowerCmd.Decrement(this); }
        catch { }
    }
}

/// <summary>道痕·衍生状态 · 冻伤。回合开始受 5 点不可格挡伤害；回合开始结算后 -1。</summary>
public sealed class GuStatusFrostbitePower : GuAbnormalStatusPower
{
    protected override decimal TurnStartSelfDamage(decimal stacks) => 5m;

    protected override bool DecayAtTurnEnd => false;

    protected override async Task AfterTurnStartDamage()
    {
        try { await PowerCmd.Decrement(this); }
        catch { }
    }
}

/// <summary>道痕·衍生状态 · 中毒。回合开始受等同层数的伤害，结算后层数减半（向下取整）。</summary>
public sealed class GuStatusPoisonPower : GuAbnormalStatusPower
{
    protected override decimal TurnStartSelfDamage(decimal stacks) => Math.Max(0m, stacks);

    protected override bool DecayAtTurnEnd => false;

    protected override async Task AfterTurnStartDamage()
    {
        decimal half = Math.Floor(Math.Max(0m, Amount) / 2m);
        if (half <= 0m)
        {
            try { await PowerCmd.Remove(this); }
            catch { }
            return;
        }
        await SetStacks(half);
    }
}

/// <summary>
/// 道痕·衍生状态 · 流血。回合结束受「层数÷2（向下取整）」伤害；受到有未格挡伤害的攻击时 +1 层；
/// 回合末结算伤害后 -1。
/// </summary>
public sealed class GuStatusBleedPower : GuAbnormalStatusPower
{
    protected override bool DecayAtTurnEnd => false;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || !Owner.IsAlive) return;
        if (target != Owner) return;
        if (!props.IsPoweredAttack()) return;
        if (result.UnblockedDamage <= 0) return;

        try
        {
            await PowerCmd.ModifyAmount(new ThrowingPlayerChoiceContext(), this, 1m, Owner, null, true);
        }
        catch { }
    }

    protected override async Task OnOwnerTurnEnd(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive) return;

        decimal dmg = Math.Floor(Math.Max(0m, Amount) / 2m);
        try
        {
            if (dmg > 0m)
                await CreatureCmd.Damage(ctx, Owner, dmg, UnblockableFixed, null, null);
            if (Owner is not null && Owner.IsAlive)
                await PowerCmd.Decrement(this);
        }
        catch { }
    }
}

/// <summary>
/// 道痕·衍生状态 · 寄生。回合开始受等同层数的固定伤害；随后所有敌人各回复「层数 ÷ 敌人数」（至少 1 点），
/// 然后 -1 层。
/// </summary>
public sealed class GuStatusParasitePower : GuAbnormalStatusPower
{
    protected override decimal TurnStartSelfDamage(decimal stacks) => Math.Max(0m, stacks);

    protected override bool DecayAtTurnEnd => false;

    protected override async Task AfterTurnStartDamage()
    {
        if (Owner is null) return;

        try
        {
            var enemies = new List<Creature>();
            try
            {
                if (Owner.CombatState is not null)
                {
                    foreach (Creature c in Owner.CombatState.GetCreaturesOnSide(Owner.Side == CombatSide.Player ? CombatSide.Enemy : CombatSide.Player))
                    {
                        if (c is not null && c.IsAlive) enemies.Add(c);
                    }
                }
            }
            catch { }

            if (enemies.Count > 0)
            {
                decimal heal = Math.Max(1m, Math.Floor(Math.Max(0m, Amount) / enemies.Count));
                foreach (Creature e in enemies)
                {
                    try { await CreatureCmd.Heal(e, heal); } catch { }
                }
            }
        }
        catch { }

        try { await PowerCmd.Decrement(this); }
        catch { }
    }
}

/// <summary>
/// 道痕·衍生状态 · 混乱。回合开始受 5 点不可格挡伤害，命中 -1（负命中每层让受击目标闪避率 +5%）。
/// <para>命中按折算口径折成 <b>攻击伤害 ×0.95</b>；闪避率无对等物，仅在文案里注明。</para>
/// 回合开始结算后 -1。
/// </summary>
public sealed class GuStatusConfusionPower : GuAbnormalStatusPower
{
    protected override decimal TurnStartSelfDamage(decimal stacks) => 5m;

    protected override decimal AttackMultiplier(decimal stacks) => 0.95m;

    protected override bool DecayAtTurnEnd => false;

    protected override async Task AfterTurnStartDamage()
    {
        try { await PowerCmd.Decrement(this); }
        catch { }
    }
}

// ══════════════════════════════════════════════════════════════════
// 五、特殊机制类 5 种
// ══════════════════════════════════════════════════════════════════

/// <summary>道痕·衍生状态 · 沉默。持有者单次造成的伤害封顶 16（超过按 16 结算，不是归零）。回合末 -1。</summary>
public sealed class GuStatusSilencePower : GuAbnormalStatusPower
{
    protected override decimal SingleHitDamageCap(decimal stacks) => 16m;
}

/// <summary>
/// 道痕·衍生状态 · 束缚。存在时自身无法获取先制。
/// <para>本工程没有先制，等价值取 <b>无法获得力量</b>（力量是本工程唯一的攻击增益）。回合末 -1。</para>
/// </summary>
public sealed class GuStatusConstrictPower : GuAbnormalStatusPower
{
    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target,
        decimal amount, Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (target != Owner || amount <= 0m) return false;
        if (canonicalPower is null) return false;
        if (canonicalPower is not StrengthPower) return false;

        modifiedAmount = 0m;
        return true;
    }
}

/// <summary>
/// 道痕·衍生状态 · 石化。攻击伤害 -50%；本应造成的伤害 50% 转化为自身格挡。回合末 -1。
/// </summary>
public sealed class GuStatusPetrifyPower : GuAbnormalStatusPower
{
    protected override decimal AttackMultiplier(decimal stacks) => 0.50m;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || !Owner.IsAlive) return;
        if (dealer != Owner) return;
        if (!props.IsPoweredAttack()) return;
        if (result.TotalDamage <= 0) return;

        try
        {
            decimal gain = Math.Floor(result.TotalDamage * 0.50m);
            if (gain >= 1m) await CreatureCmd.GainBlock(Owner, gain, (ValueProp)0, null);
        }
        catch { }
    }
}

/// <summary>
/// 道痕·衍生状态 · 诅咒。攻击伤害 -10%。
/// 玩家持有：回合开始获得一张诅咒牌（本工程无「往牌堆塞指定牌」的即用通道，等值折为 3 点不可格挡伤害）；
/// 怪物持有：回合结束按权重受随机伤害（50%→3、40%→5、9%→8、1%→50）。回合末 -1。
/// </summary>
public sealed class GuStatusCursePower : GuAbnormalStatusPower
{
    private static readonly Random Rng = new Random();

    protected override decimal AttackMultiplier(decimal stacks) => 0.90m;

    protected override async Task OnOwnerTurnStart(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive || !Owner.IsPlayer) return;
        try { await CreatureCmd.Damage(ctx, Owner, 3m, UnblockableFixed, null, null); }
        catch { }
    }

    protected override async Task OnOwnerTurnEnd(PlayerChoiceContext ctx)
    {
        if (Owner is null || !Owner.IsAlive || Owner.IsPlayer) return;

        int roll;
        lock (Rng) roll = Rng.Next(100);

        decimal dmg = roll < 50 ? 3m : roll < 90 ? 5m : roll < 99 ? 8m : 50m;
        try { await CreatureCmd.Damage(ctx, Owner, dmg, UnblockableFixed, null, null); }
        catch { }
    }
}

/// <summary>
/// 道痕·衍生状态 · 臣服。攻击伤害 -50%；移除时玩家获得 2 张随从牌、怪物获得 3 层力量。回合末 -1。
/// <para>本工程没有「随从牌」体系，玩家侧那半条不实现，怪物侧照源给 3 层力量。</para>
/// </summary>
public sealed class GuStatusSubjugationPower : GuAbnormalStatusPower
{
    protected override decimal AttackMultiplier(decimal stacks) => 0.50m;

    public override async Task AfterRemoved(Creature oldOwner)
    {
        try
        {
            if (oldOwner is null || !oldOwner.IsAlive) return;
            if (oldOwner.IsPlayer) return;
            await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), oldOwner, 3m, oldOwner, null, true);
        }
        catch { }
    }
}