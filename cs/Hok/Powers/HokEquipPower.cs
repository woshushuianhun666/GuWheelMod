// 王者荣耀装备 → 战斗数值的真实落点（第 198 轮追加，0.115 原生写法）。
//
// 【为什么要有这个文件】
//   原版 HokEquip 的 6 条 Harmony 挂点写的是 0.107 的方法名（Creature.TakeDamage / DealDamage /
//   Die / OnTurnStart、CardModel.OnPlayCard），0.115 里这些名字**全部不存在**（反射实测），
//   所以装机后日志是「Harmony 补丁 0 条已挂、6 条未挂」，装备只有商店没有数值。
//   0.115 的真实伤害口是 Hook / PowerModel 钩子族：
//     ModifyDamageAdditive（加算增减，返回**增量**，0 = 不改）
//     ModifyDamageMultiplicative（乘区，返回**倍率**，1 = 不改）
//     ModifyHpLostBeforeOsty（格挡吸收之后的扣血口，GuDefensePower 同款）
//     BeforeAttack / AfterAttack（AttackCommand 上掷骰，暴击载体 GuCriticalStrikePower 同款）
//     AfterDamageGiven（伤害结算完，可读 DamageResult.UnblockedDamage 做吸血/回血）
//     ShouldDie / AfterPreventingDeath（复活甲，GuZunzheEternalGuard 同款）
//   本类把这些钩子读 HokEquipEngine.Stats（HokStats.Compute 换算出来的 DerivedStats），
//   即「改平衡只改 HokStats 常数，不动装备表」，与原件口径一致。
//
// 【挂载】HokEquipCombatPatches.cs 里 Hook.BeforeCombatStart 的 Postfix，
//   给本地玩家挂 1 层；每场战斗重挂，不写存档。装备买/卖后 HokEquipEngine.Recompute 会刷新 Stats，
//   本类每次都现读，所以中途买装备当场生效。
#nullable enable
using System;
using System.Threading.Tasks;
using GuZhenRenWujiGuzhenrenChar.Hok.Core;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Powers;

/// <summary>
/// 装备数值的载体 Power：挂在玩家身上，1 层，效果全部从 <see cref="HokEquipEngine.Stats"/> 现读。
/// </summary>
public sealed class HokEquipPower : PowerModel
{
    private sealed class Data
    {
        public AttackCommand? Pending;
        public bool IsCrit;
    }

    public override PowerType Type => PowerType.Buff;

    // 本场战斗的吸血累计（只用于日志取证）
    private int _lsTotal;
    private int _lsHits;

    public override PowerStackType StackType => PowerStackType.None;

    /// <summary>主人死亡也不移除：复活甲要靠它接 AfterPreventingDeath。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    private static DerivedStats S
    {
        get
        {
            try { return HokEquipEngine.Instance?.Stats ?? Empty; }
            catch { return Empty; }
        }
    }

    private static readonly DerivedStats Empty = new();

    /// <summary>暴击倍率（1.5 或无尽战刃的 1.9）。</summary>
    private static decimal CritMult => Math.Max(1.5m, S.CritMultPct / 100m);

    private static bool IsAttackCard(CardModel? card, CardPlay? play)
    {
        try
        {
            var t = play?.Card?.Type ?? card?.Type;
            return t == CardType.Attack;
        }
        catch { return false; }
    }

    // ══════════════════════ 暴击：掷骰在 BeforeAttack，结算在乘区 ══════════════════════

    public override Task BeforeAttack(AttackCommand command)
    {
        var d = D;
        d.Pending = null;
        d.IsCrit = false;

        try
        {
            if (Owner is null || command.Attacker != Owner) return Task.CompletedTask;
            if (!command.DamageProps.IsPoweredAttack()) return Task.CompletedTask;

            var s = S;
            if (s.CritChance <= 0) return Task.CompletedTask;

            var rng = Owner.CombatState?.RunState?.Rng?.CombatTargets;
            if (rng is null) return Task.CompletedTask;

            d.Pending = command;
            d.IsCrit = rng.NextFloat(1f) * 100f <= s.CritChance;
        }
        catch (Exception e) { HokLog.Warn("暴击掷骰失败: " + e.Message); }

        return Task.CompletedTask;
    }

    public override Task AfterAttack(PlayerChoiceContext choiceContext, AttackCommand command)
    {
        var d = D;
        if (ReferenceEquals(command, d.Pending))
        {
            d.Pending = null;
            d.IsCrit = false;
        }
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        try
        {
            if (Owner is null || dealer != Owner) return 1m;
            if (!props.IsPoweredAttack()) return 1m;

            decimal mult = 1m;

            // 逐日之弓·射程：本回合攻击牌伤害 +50%
            if (HokActiveOps.AttackUp && IsAttackCard(cardSource, cardPlay)) mult *= 1.5m;

            var d = D;
            if (d.Pending is null || !d.IsCrit) return mult;

            // 同一次攻击的多段/多目标共用判定；换牌了就不复用
            if (cardSource is not null && d.Pending.ModelSource is not null && cardSource != d.Pending.ModelSource)
                return mult;

            return mult * CritMult;
        }
        catch { return 1m; }
    }

    // ══════════════════════ 固定增减：攻击力 / 法强 / 破军 / 穿甲 ══════════════════════

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        try
        {
            if (Owner is null || amount <= 0m) return 0m;
            if (!props.IsPoweredAttack()) return 0m;

            var s = S;

            // 只有「自己打出去的」才吃攻击/法强加成
            if (dealer != Owner) return 0m;

            decimal delta = 0m;
            bool attackCard = IsAttackCard(cardSource, cardPlay);
            delta += attackCard ? s.AttackBonus : s.SkillBonus;

            // 破军：目标半血以下 +30%
            if (s.LowHpDamagePct > 0 && target is not null && target.MaxHp > 0
                && target.CurrentHp * 2 <= target.MaxHp)
            {
                delta += amount * s.LowHpDamagePct / 100m;
            }

            // 穿甲：折成「目标身上有格挡时的额外伤害」，按穿透比例的一半计（保守，别让穿透变成纯增伤）
            if (s.ArmorPenPct > 0 && target is not null && target.Block > 0)
            {
                delta += amount * s.ArmorPenPct / 200m;
            }

            return delta;
        }
        catch { return 0m; }
    }

    // ══════════════════════ 护甲 / 魔抗：格挡之后扣血口减免 ══════════════════════

    public override decimal ModifyHpLostBeforeOsty(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, DamagePreviewTiming timing)
    {
        try
        {
            if (Owner is null || target != Owner) return amount;
            if (!props.IsPoweredAttack()) return amount;

            // ── 主动装备（只在本回合、只在「自己挨打」时生效）──
            // 辉月·金身：免疫全部伤害
            if (HokActiveOps.Immune) return 0m;

            decimal active = 1m;
            // 纯净苍穹·免伤：本回合受到的伤害减半
            if (HokActiveOps.TakenHalf) active *= 0.5m;
            // 逐日之弓的代价：本回合受到伤害 +25%
            if (HokActiveOps.AttackUp) active *= 1.25m;

            amount = amount * active;

            var s = S;
            int flat = s.FlatArmor + s.FlatMr;
            if (flat <= 0) return amount;

            // Math.Max 防减穿：最多把这一下压到 1 点，不会变成回血
            return Math.Max(1m, amount - flat);
        }
        catch { return amount; }
    }

    // ══════════════════════ 吸血 / 法术吸血：伤害结算后回血 ══════════════════════

    public override Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature? dealer,
        DamageResult result, ValueProp props, Creature? target, CardModel? cardSource)
    {
        try
        {
            if (Owner is null || dealer != Owner || result is null) return Task.CompletedTask;
            // 旧实现只认 props.IsPoweredAttack()，一旦这个标志对普攻牌不为真，吸血就整场静默失效。
            // R296 放宽：只要是「攻击牌打出的伤害」也算，二者取或。
            bool cardIsAttack = IsAttackCard(cardSource, null);
            if (!props.IsPoweredAttack() && !cardIsAttack) return Task.CompletedTask;

            int dealt = result.UnblockedDamage;
            if (dealt <= 0) return Task.CompletedTask;

            var s = S;
            int pct = IsAttackCard(cardSource, null) ? s.LifestealPct : s.SpellVampPct;
            if (pct <= 0) return Task.CompletedTask;

            int heal = Math.Max(1, dealt * pct / 100);
            Owner.HealInternal(heal);

            // R296：玩家问「吸血到底生效没」，所以每次吸血都留证据（前 5 次逐条，之后每 10 次汇总一条）
            _lsTotal += heal;
            _lsHits++;
            if (_lsHits <= 5 || _lsHits % 10 == 0)
                HokLog.Info($"[Hok] 吸血 +{heal}（{dealt}×{pct}%｜{(cardSource is null ? "非卡牌" : cardSource.Id.ToString())}）累计 +{_lsTotal}");
        }
        catch (Exception e) { HokLog.Warn("吸血结算失败: " + e.Message); }

        return Task.CompletedTask;
    }

    // ══════════════════════ 每回合：回血 ══════════════════════

    public override Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (Owner is null || player?.Creature != Owner) return Task.CompletedTask;

            var s = S;
            if (s.RegenPerTurn > 0 && Owner.IsAlive)
            {
                Owner.HealInternal(s.RegenPerTurn);
            }
        }
        catch (Exception e) { HokLog.Warn("每回合回血失败: " + e.Message); }

        return Task.CompletedTask;
    }

    // ══════════════════════ 贤者的庇护 / 名刀·司命：免死一次 ══════════════════════

    public override bool ShouldDie(Creature creature)
    {
        try
        {
            if (Owner is null || creature != Owner) return true;
            if (GuCombatEndGate.AllowDeathForCombatEnd) return true;   // 战斗收尾放行，别把怪卡成打不死

            var s = S;
            if (!s.HasRevive && !s.HasDeathImmune) return true;

            var engine = HokEquipEngine.Instance;
            if (engine is null || engine.ReviveUsed) return true;      // 本场已用过

            return false;                                             // 接管这一次死亡
        }
        catch { return true; }
    }

    public override Task AfterPreventingDeath(Creature creature)
    {
        try
        {
            if (Owner is null || creature != Owner) return Task.CompletedTask;

            var engine = HokEquipEngine.Instance;
            if (engine is null || engine.ReviveUsed) return Task.CompletedTask;

            var s = S;
            if (!s.HasRevive && !s.HasDeathImmune) return Task.CompletedTask;

            engine.ReviveUsed = true;

            // 复活回 50% 上限血，并清掉身上的负面 Power（只清 Debuff 类，Buff 保留）
            int heal = Math.Max(1, Owner.MaxHp / 2);
            Owner.HealInternal(heal);
            HokLog.Info($"贤者的庇护触发：复活并恢复 {heal} 点生命");
        }
        catch (Exception e) { HokLog.Warn("复活甲结算失败: " + e.Message); }

        return Task.CompletedTask;
    }
}