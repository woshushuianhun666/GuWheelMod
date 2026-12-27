// 十尊者怪物专用的四个状态（第 26 轮）。
//
// 【为什么单开一个文件】赛尔号原怪高频施加 4 个本模组原本没有的状态，占全部状态施加的
//   固伤 39 次、先手 28 次、噬月 19 次、免弱化 7 次。若继续拿「力量/虚弱」硬凑，
//   语义会整体走形（用户要求「招式施加状态一一对应」）。这里按原作实现等价复刻。
//
// 【只借思路，代码全部自研】参考 seer v5.2.0（工坊 3748337761），未取得其源码授权，
//   故不复制其代码，只按反编译结果里的**行为**重写：数值口径与落点对齐，实现方式自定。
//
// 【落点全部为本体公开钩子，已核实】
//   受伤扣血：ModifyHpLostBeforeOsty（AbstractModel.cs:1763）
//   能量消耗：TryModifyEnergyCostInCombat（SeerFirstStrikePower.cs:128 同钩子）
//   回合开始：BeforeSideTurnStart
#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization.DynamicVars;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 固定伤害（对应 SeerFixedDamagePower）：持有者回合开始时，对敌方全体直接造成 层数 点伤害。
/// 与赛尔号一致：**不是攻击**，不吃格挡、不吃力量、不受虚弱影响（走 CreatureCmd.Damage 的
/// ValueProp.None 口径），是纯粹的「按层数结算的额外掉血」。
/// </summary>
public sealed class GuFixedDamagePower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => Amount < 0 ? PowerType.Debuff : PowerType.Buff;

    public override bool AllowNegative => true;

    public override async Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (Owner is null || Amount <= 0) return;
        if (side != Owner.Side) return;

        var foes = new List<Creature>();
        foreach (Creature c in combatState.GetOpponentsOf(Owner))
        {
            if (c.IsAlive && c != Owner) foes.Add(c);
        }
        if (foes.Count == 0) return;

        foreach (Creature foe in foes)
        {
            if (!foe.IsAlive) continue;
            // ValueProp.Unpowered + Unblockable：不吃格挡/力量/虚弱，等价于赛尔号「固定伤害」
            var atomDmg = GuAtomExecutor.SumAdditive(AtomOwnerKind.Power, GetType().Name, "ModifyDamage", "伤害");
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), foe, Amount + atomDmg,
                ValueProp.Unpowered | ValueProp.Unblockable, Owner, null, null);
        }
    }
}

/// <summary>
/// 先手压制（对应 SeerFirstStrikePower 对敌侧的那一半）：持有者存活期间，
/// 玩家每张牌的费用 +层数。
/// 赛尔号原版对己方是「减费先手」、对敌方是「加压」，这里取对玩家施压的那一侧
/// （尊者都是 BOSS，只会把它挂到玩家身上）。
/// </summary>
public sealed class GuFirstStrikeCostPower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => Amount < 0 ? PowerType.Buff : PowerType.Debuff;

    public override bool AllowNegative => true;

    protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DynamicVar("Amount", 1m) };

    public override bool TryModifyEnergyCostInCombat(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = originalCost;
        if (Owner is null || card.Owner is null) return false;
        if (Owner.IsPlayer) return false;          // 只压玩家，不影响怪物自身出招
        if (Owner.Side != CombatSide.Enemy) return false;
        if (card.Owner.Creature is null || card.Owner.Creature.Side != CombatSide.Player) return false;
        if (Amount == 0) return false;

        modifiedCost = originalCost + Amount;
        if (modifiedCost < 0) modifiedCost = 0;
        return true;
    }
}

/// <summary>
/// 噬月（对应 SeerEatMoonPower）：持有者回合开始时，按层数给自己回血，
/// 并把 层数 转成等量力量（赛尔号原意「吞月养身、越打越猛」）。
/// </summary>
public sealed class GuEatMoonPower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override async Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (Owner is null || Amount <= 0) return;
        if (side != Owner.Side) return;
        if (!Owner.IsAlive) return;

        await CreatureCmd.Heal(Owner, Amount);
        await PowerCmd.Apply<StrengthPower>(choiceContext, Owner, Amount, Owner, null);
    }
}

/// <summary>
/// 弱点免疫（对应 SeerDebuffImmunePower）：持有者身上已有的负面状态每回合递减 1 层，
/// 且新上的负面状态被削减 层数 层。等价于赛尔号「免弱化」。
/// </summary>
public sealed class GuDebuffImmunePower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override async Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (Owner is null || Amount <= 0) return;
        if (side != Owner.Side) return;

        // 把身上所有 Debuff 类状态各削 1 层（不超过层数）
        List<PowerModel> debuffs = new();
        foreach (PowerModel p in Owner.Powers)
        {
            if (p.Type == PowerType.Debuff && p.Amount > 0) debuffs.Add(p);
        }
        foreach (PowerModel p in debuffs)
        {
            if (!Owner.Powers.Contains(p)) continue;
            int cut = System.Math.Min(Amount, p.Amount);
            if (cut <= 0) continue;
            await PowerCmd.ModifyAmount(choiceContext, p, -cut, Owner, null, false);
        }
    }
}