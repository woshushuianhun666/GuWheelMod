// 沉睡 / 安魂曲（2026-12-13 第 63 轮·第二批，backlog ③ 收口）
//
// 【参考对象】赛尔号 seer v5.2.0（工坊 3748337761），只借思路，代码全部自研、美术一张未用。
//   源码路径：sts2mod\reference\seer\decompiled\Seer\Powers\{SeerSleepPower.cs 281行,
//                                                      SeerMuseRequiemPower.cs 201行}
//
// 【为什么不塞进 GuDaoHenBuffPowerBase 的枚举档位】
//   基类每一档只能改「自己身上的数值」，而这两条的性质是**给别的单位挂状态**：
//     安魂曲：自己被打 → 把「沉睡」挂到**攻击者**身上
//     沉睡：持有者自己出手伤害减半，被打/回合结束则醒
//   基类 AfterDamageReceived 已被 ReflectOnce / 援护庇护占用，再塞会互相干扰；
//   且沉睡必须能被任何来源（不只是道痕 buff）施加，做成独立 Power 才可复用。
//
// 【★与源码的三处刻意偏差，均已核过，不是漏做】
//   1. 源码 `SeerSleepPower.AfterDamageReceived` 里 `applier.Monster is SeerMuseMonster` 是给
//      「沉睡」额外扣层的分支（同一怪物反复打会叠醒）。本工程没有 SeerMuseMonster 这一源怪，
//      该分支的唯一作用对象不存在 ⇒ 不实现，避免造一个永不触发的死代码。
//   2. 源码 `GetScaledAmountForMultiplayer` 按 `combatState.Players.Count` 放大层数，是多人联机补偿。
//      本工程单机运行，Players.Count 恒为 1 ⇒ 不实现（实现了也是 ×1，属空壳）。
//   3. 源码沉睡是 `PowerType 2 / StackType 1`（不可叠、层数=剩余回合）。本工程用
//      `StackType.Counter` 更符合「回合数递减」的表达，且 Counter 才能让 Amount 正常显示为回合数。
//
// 【注册】本体 ModelDb.AllAbstractModelSubtypes 自动扫描模组程序集里的 PowerModel 子类，
//   不需要特性、不需要手动 Inject（手动会 DuplicateModelException）。
#nullable enable
using System;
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
/// 沉睡（赛尔号 <c>SeerSleepPower</c>）：持有者造成的攻击伤害 −50%，被打即醒，
/// 己方回合结束时递减 1 层，减到 0 自动移除。
/// <para>
/// ★方向要点：<c>dealer != Owner</c> 直接返回 1m —— 减的是**持有者自己打出去的伤害**，
/// 不是别人打它的伤害。所以这个状态挂在敌人身上时才是「让它打不动」。
/// </para>
/// </summary>
public sealed class GuSeerSleepPower : PowerModel
{
    /// <summary>
    /// 睡眠时的伤害衰减比例。R1023 按 Seer Wiki 异常状态页校正：源是 30%（不是 50%），
    /// 且被命中时是「-1 层」而不是「立即移除」。50 是旧批次按早期反编译猜的值，已作废。
    /// </summary>
    internal const decimal ReductionPercent = 30m;

    public override PowerType Type => PowerType.Debuff;

    /// <summary>层数 = 剩余回合数，故用 Counter 才能正常显示与递减。</summary>
    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>不允许负层：睡着的回合数没有负数语义。</summary>
    public override bool AllowNegative => false;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        // 只压「持有者自己造成」的伤害（源码同序：dealer != Owner → 1m）
        if (dealer != Owner) return 1m;

        // 只压有威力的攻击，不去动中毒 / 反伤 / 自伤这类 Unpowered 伤害（与本体口径一致）
        if (!props.IsPoweredAttack()) return 1m;

        if (Amount <= 0m) return 1m;

        return 1m - ReductionPercent / 100m;
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        // R1023 校正：源是「受到未被格挡的卡牌或直接伤害时 -1 层」，不是立即清空。
        // 1 层时被打就是 -1 到 0，自然移除。
        if (target != Owner) return;
        if (!props.IsPoweredAttack()) return;
        if (result.UnblockedDamage == 0) return;

        try
        {
            await PowerCmd.ModifyAmount(choiceContext, this, -1m, Owner, null, true);
        }
        catch { }
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
        System.Collections.Generic.IEnumerable<Creature> participants)
    {
        // 持有者所属阵营的回合结束时递减一层（源码同判 side == Owner.Side）
        if (Owner is null || side != Owner.Side) return;

        try
        {
            await PowerCmd.Decrement(this);
        }
        catch { }
    }
}

/// <summary>
/// 安魂曲（赛尔号 <c>SeerMuseRequiemPower</c>）：自身受到攻击伤害后，
/// 给**攻击者**施加等同于「沉睡回合数」层的 <see cref="GuSeerSleepPower"/>。
/// <para>
/// ★源参数：<c>SleepTurns = 2m</c>（CanonicalVars 默认），即被打一次对方睡 2 回合。
/// 判定条件照源码四连：<c>target == Owner &amp;&amp; IsPoweredAttack(props) &amp;&amp; result.UnblockedDamage &gt; 0 &amp;&amp; dealer != null</c>。
/// </para>
/// <para>
/// 与「伤害反弹」的区别：反弹是把伤害数字还回去，安魂曲是让攻击者**自己伤害减半**，
/// 不产生任何伤害事件 ⇒ 不触发二次反弹，不会互相递归。
/// </para>
/// </summary>
public sealed class GuSeerMuseRequiemPower : PowerModel
{
    /// <summary>每次被打给对方施加的沉睡回合数（源码默认 2）。</summary>
    internal const decimal SleepTurns = 2m;

    public override PowerType Type => PowerType.Buff;

    /// <summary>可叠加：多件/多层时被打会施加更多层沉睡（源码 PowerStackType 1 = 可叠）。</summary>
    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null) return;
        if (target != Owner) return;
        if (!props.IsPoweredAttack()) return;
        if (result.UnblockedDamage <= 0) return;
        if (dealer is null || !dealer.IsAlive) return;

        try
        {
            // 层次按自身层数放大：1 层 = 2 回合，2 层 = 4 回合（源码 GetScaledAmountForMultiplayer 的
            // 多人补偿撤掉后，用「层数」承担同等放大职责，避免空壳属性）
            decimal turns = SleepTurns * Math.Max(1m, Amount);
            await PowerCmd.Apply<GuSeerSleepPower>(choiceContext, dealer, turns, Owner, null, true);
        }
        catch { }
    }
}
