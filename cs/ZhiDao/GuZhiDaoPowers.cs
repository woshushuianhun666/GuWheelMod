#nullable enable
// 智道体系 Power（2026-12-19 R530，按本工程现役 PowerModel 范式接入）。
//
// 说明：
//   · 念 / 意 / 情 三级链复用 GuBuffRegistry 的 GuNianPower / GuYiPower / GuQingPower（星宿念意情同一条链），
//     不在此重复定义，避免两套计数互相覆盖。
//   · 本文件只落智道包额外的三个：杀意 / 人意 / 天意。
//   · 念→意→情 3 换 1、可叠层数存卡牌 ExtraData（不拿 Tag 当计数器）、概率判定走 ZhiDaoUtil 三条硬约束不变。
//
// ── 本轮落地边界（诚实分级，勿越界当成已生效）──
//   · 杀意计数由出牌钩子累加（见 ZhiDaoHook），Power 本体只做攻击加算增伤。
//   · 人意按用户拍板**不封顶**：每回合全额永久叠力量/敏捷；专注本体类型名待核对，暂留 TODO。
//   · 天意只存当前概率；判定 ZhiDaoUtil.TianYiRoll 仍是占位，未接真 RNG。
using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 杀意：打出攻击牌由钩子累加层数；自己造成的攻击额外附加「杀意层数」点伤害（加算区增量）。
/// 只对有威力的攻击生效，不给中毒/反伤/自伤这类 Unpowered 伤害加成。
/// </summary>
public sealed class GuShaYiPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is null || dealer != Owner || Amount <= 0m) return 0m;
        if (!props.IsPoweredAttack()) return 0m;
        return Amount;
    }
}

/// <summary>
/// 人意：每 10 人意，回合开始永久叠力量/敏捷/专注各 n（用户拍板不封顶）。
/// 专注本体类型 FocusPower 已在尊者遗物偷取表核对存在，与力量/敏捷同 Apply 范式。
/// </summary>
public sealed class GuRenYiPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player?.Creature != Owner) return;
            int n = (int)(Amount / 10m);
            if (n <= 0) return;
            await PowerCmd.Apply<StrengthPower>(choiceContext, Owner, n, Owner, null, true);
            await PowerCmd.Apply<DexterityPower>(choiceContext, Owner, n, Owner, null, true);
            await PowerCmd.Apply<FocusPower>(choiceContext, Owner, n, Owner, null, true);
        }
        catch (Exception e) { GD.PrintErr("[人意] 回合结算失败: " + e.Message); }
    }
}

/// <summary>
/// 天意：概率状态记录。初始 99%，判定失败 -1%，下限 50%；范围效果多张概率取最高。
/// 当前只存 CurrentChance；判定走 ZhiDaoUtil.TianYiRoll（占位，未接真 RNG）。
/// </summary>
public sealed class GuTianYiPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    /// <summary>当前概率（百分点）。初始 99，下限 50。</summary>
    public int CurrentChance = ZhiDaoUtil.BaseChance;
}

/// <summary>
/// 假意负债：假意打出时挂上，下回合开始结算负面。
/// 熔断（GuJiaYiPenaltyCap）：负面层数 ≤3、最大生命削减累计 ≤18。
/// 已接：能量 -3、最大生命 -6（熔断内，当前血随上限夹住）。
/// 待接：抽牌 -3（截抽牌通路未核）、敌人意图篡改随机目标（API 未核），不编假效果。
/// </summary>
public sealed class GuJiaYiDebtPower : PowerModel
{
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    private int _hpLostTotal;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player?.Creature != Owner || Owner is null) return;
            var self = Owner;

            // 能量 -3（直扣，本体夹到 0）
            try { player.PlayerCombatState?.GainEnergy(-3m); } catch { }

            // 最大生命 -6，熔断累计 ≤18；当前血由本体 SetMaxHpInternal 夹住新上限
            int cut = GuJiaYiPenaltyCap.ClampHpLoss(_hpLostTotal, 6);
            if (cut > 0)
            {
                int upper = (int)self.MaxHp;
                int next = System.Math.Max(1, upper - cut);
                self.SetMaxHpInternal(next);
                _hpLostTotal += cut;
            }
            // TODO(API 核对): 抽牌 -3；敌人意图篡改随机目标。
        }
        catch (Exception e) { GD.PrintErr("[假意负债] 回合结算失败: " + e.Message); }
    }
}

/// <summary>天意概率工具：常量与判定占位。</summary>
internal static class ZhiDaoUtil
{
    public const int BaseChance = 99;
    public const int MinChance = 50;

    /// <summary>
    /// 天意判定。⚠ 占位实现：恒返回 true，未接真 RNG；失败回调 -1%（下限 50%）也未接线。
    /// 接入时由天意 Power 持有当前概率，isRangeEffect 多张取最高；不许自己另起 Random。
    /// </summary>
    public static bool TianYiRoll(Creature? caster, bool isRangeEffect) => true;
}
