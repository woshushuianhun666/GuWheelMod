#nullable enable
// 仙元抽奖专属 Power（2026-11-28 第 2 轮）：为 18 档奖池补上本体没有的两个机制。
//   1. GuDamageReducePower —— 永久减伤（每层 -2% 受到伤害，加算叠加，封顶 -60%）
//   2. GuLotteryEnergyPower 直接复用已有的 GuMaxEnergyPower（GuBuffRegistry.cs:190），不重复造。
// 减伤走本体 AbstractModel.ModifyDamageMultiplicative（gameproj/src/Core/Models/AbstractModel.cs:1654），
// 这是 PowerModel 上的虚方法（继承自 AbstractModel），照 ColossusPower.cs:27 的写法判 target != Owner 返回 1m。
using System;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 永久减伤：每层使受到的伤害 ×(1 - 2%)，加算叠加，总减伤上限 60%（30 层封顶）。
/// 只减少自身受到的伤害；不区分伤害来源，攻击/反伤/自伤都减（与原版 Intangible 的语义区分开）。
/// </summary>
public sealed class GuDamageReducePower : PowerModel
{
    /// <summary>每层减伤比例（2%）。</summary>
    internal const decimal PerStack = 0.02m;

    /// <summary>减伤总上限（60%）。超过只提示，不再增加有效减伤。</summary>
    internal const decimal MaxReduce = 0.60m;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        // 只作用于自己
        if (target != Owner) return 1m;

        int stacks = (int)Amount;
        if (stacks <= 0) return 1m;

        decimal reduce = stacks * PerStack;
        if (reduce > MaxReduce) reduce = MaxReduce;
        decimal mul = 1m - reduce;
        return mul < 0m ? 0m : mul;
    }
}