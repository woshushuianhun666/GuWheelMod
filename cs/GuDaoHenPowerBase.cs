// 道痕 Power 基类（2026-11-27）。
//
// 用户要求：每个道在游戏里要有**自己独立的一条 buff**，而不是只有一个汇总 buff。
// 所以生成 35 个子类（GuDaoHenPowers.g.cs），每个覆写 Dao 返回道名；
// 加成逻辑全部收敛到本基类，按「卡牌所属道 == 本 buff 的道」时生效。
//
// 层数语义：Amount = 该道道痕点数（不是总和）。由 GuDaoHen.SyncPowers() 负责同步。
#nullable enable
using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>道痕 buff 基类：一个道一条，层数=该道道痕点数。</summary>
public abstract class GuDaoHenPowerBase : PowerModel
{
    /// <summary>本 buff 对应的道名（子类覆写）。</summary>
    internal abstract string Dao { get; }

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>
    /// 本道当前倍率（按层数算）。0 层不显示加成。
    ///
    /// ★2026-12-14 第39轮：原式 `if (n &lt; 100) return 1m;` 会让玩家侧道痕（实测 0~2 点）
    ///   永远乘 1.0，于是「XX道·道痕」这条 BUFF 挂在身上却毫无效果 —— 用户反馈的
    ///   「原先的道痕，什么道BUFF的增益和对应效果恢复一下」正是指这个。
    ///   现改为分段线性：0~100 点也按每 100 点 = +10% 的比例给（100 点内线性），
    ///   n >= 100 时与原式**完全等值**（100→1.1、500→1.5、1000→2.0），不动原有平衡。
    ///   配套 <see cref="GuDaoHen.EnsureFloor"/> 会把已开通道抬到 200×转数，量级才不会永远是 0~2。
    /// </summary>
    internal decimal Multiplier
    {
        get
        {
            int n = Amount;
            if (n <= 0) return 1m;
            return 1m + n / 100m * 0.1m;
        }
    }

    /// <summary>卡牌是否属于本道。</summary>
    private bool BelongsToMe(CardModel? card)
    {
        if (card is null) return false;
        string? school = GuDaoHen.SchoolOf(card);
        return school is not null && string.Equals(school, Dao, StringComparison.Ordinal);
    }

    // —— 伤害 ——
    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (dealer != Owner || amount <= 0m) return 1m;
        if (!BelongsToMe(cardSource)) return 1m;
        decimal m = Multiplier;
        return m <= 1m ? 1m : m;
    }

    // —— 格挡 ——
    public override decimal ModifyBlockMultiplicative(Creature target, decimal block, ValueProp props,
        CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Owner || block <= 0m) return 1m;
        if (!BelongsToMe(cardSource)) return 1m;
        decimal m = Multiplier;
        return m <= 1m ? 1m : m;
    }

    // —— 给敌人的 Power 层数（毒/灼烧/易伤等）——
    public override decimal ModifyPowerAmountGivenMultiplicative(PowerModel power, Creature giver, decimal amount,
        Creature? target, CardModel? cardSource)
    {
        if (giver != Owner || amount <= 0m) return 1m;
        if (!BelongsToMe(cardSource)) return 1m;
        decimal m = Multiplier;
        return m <= 1m ? 1m : m;
    }
}