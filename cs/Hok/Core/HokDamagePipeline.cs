using System;
using GuZhenRenWujiGuzhenrenChar.Hok.Data;
using GuZhenRenWujiGuzhenrenChar.Hok.Powers;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core
{
    /// <summary>
    /// 伤害/治疗的单点修正入口。所有装备效果只在这里结算，避免多处叠加重复计算。
    /// 玩家与怪物共用同一套公式：先看 attacker / target 身上有没有装备负载（HokEnemyStore），
    /// 有就走怪物缩放后的数值，没有就走玩家装备。
    /// 调用点：Patches/HokPatches.cs（攻击牌伤害、受到伤害、回合开始）。
    /// </summary>
    public static class HokDamagePipeline
    {
        private static readonly Random Rng = new();
        private static HokEquipEngine Eng => HokEquipEngine.Instance;

        /// <summary>攻击牌打出时：算最终伤害（含装备加成、暴击、破军、迟缓）。</summary>
        public static int OutgoingAttack(Creature attacker, Creature target, int baseDamage, out bool crit)
        {
            crit = false;

            // ── 怪物攻击：吃怪物自己的装备 ──
            var eatk = HokEnemyStore.EffectiveOf(attacker);
            if (eatk != null)
            {
                int d = baseDamage + eatk.AttackBonus;
                d -= HokApi.Stack(attacker, HokPowerIds.Slow);
                if (d < 0) d = 0;
                if (eatk.CritChance > 0 && Rng.Next(100) < eatk.CritChance)
                {
                    crit = true;
                    d = d * eatk.CritMultPct / 100;
                }
                if (eatk.LowHpDamagePct > 0 && IsLowHp(target))
                    d += d * eatk.LowHpDamagePct / 100;
                return Math.Max(0, d);
            }

            var st = Eng.Stats;
            int dmg = baseDamage + st.AttackBonus;

            // 迟缓：每层 -1（最低 0）
            dmg -= HokApi.Stack(attacker, HokPowerIds.Slow);
            if (dmg < 0) dmg = 0;

            // 暴击
            if (st.CritChance > 0 && Rng.Next(100) < st.CritChance)
            {
                crit = true;
                dmg = dmg * st.CritMultPct / 100;
            }

            // 破军：对生命低于 50% 的目标增伤
            if (st.LowHpDamagePct > 0 && IsLowHp(target))
                dmg += dmg * st.LowHpDamagePct / 100;

            // 闪电匕首：每 3 张攻击牌一次额外雷伤由钩子计数，这里不加
            return Math.Max(0, dmg);
        }

        /// <summary>技能牌伤害：只吃法强，不吃攻击加成与暴击。</summary>
        public static int OutgoingSkill(Creature attacker, Creature target, int baseDamage)
        {
            var eatk = HokEnemyStore.EffectiveOf(attacker);
            if (eatk != null)
            {
                int ed = baseDamage + eatk.SkillBonus;
                ed -= HokApi.Stack(attacker, HokPowerIds.Slow);
                if (ed < 0) ed = 0;
                if (eatk.LowHpDamagePct > 0 && IsLowHp(target))
                    ed += ed * eatk.LowHpDamagePct / 100;
                return ed;
            }

            var st = Eng.Stats;
            int dmg = baseDamage + st.SkillBonus;
            dmg -= HokApi.Stack(attacker, HokPowerIds.Slow);
            if (st.LowHpDamagePct > 0 && IsLowHp(target))
                dmg += dmg * st.LowHpDamagePct / 100;
            return Math.Max(0, dmg);
        }

        /// <summary>
        /// 受到伤害：护甲/魔抗提供固定减免（玩家上限 12，怪物上限 6）。
        /// 若攻击方是带装备的怪物，它的穿透会先削掉玩家的固定减免。
        /// </summary>
        public static int Incoming(Creature target, int damage, bool isAttack, Creature attacker = null)
        {
            // 目标是怪物：用怪物自己的护甲
            var edef = HokEnemyStore.EffectiveOf(target);
            if (edef != null)
            {
                int eflat = isAttack ? edef.FlatArmor : edef.FlatMr;
                return Math.Max(0, damage - eflat);
            }

            var st = Eng.Stats;
            int flat = isAttack ? st.FlatArmor : st.FlatMr;

            var eatk = HokEnemyStore.EffectiveOf(attacker);
            if (eatk != null && flat > 0)
            {
                flat -= flat * eatk.ArmorPenPct / 100;
                flat -= eatk.ArmorBreakStacks;
                if (flat < 0) flat = 0;
            }

            return Math.Max(0, damage - flat);
        }

        /// <summary>目标格挡可被无视的点数（破甲/穿透）。</summary>
        public static int BlockPierce(Creature target, int targetBlock)
        {
            var st = Eng.Stats;
            int pierce = targetBlock * st.ArmorPenPct / 100;
            pierce += HokApi.Stack(target, HokPowerIds.ArmorBreak) * 3;
            return Math.Min(targetBlock, pierce);
        }

        /// <summary>打出攻击牌后：吸血 + 施加破甲/流血 + 反伤刺甲。</summary>
        public static void AfterAttack(Creature attacker, Creature target, int dealt, bool crit)
        {
            // 怪物攻击：它的吸血与破甲
            var eatk = HokEnemyStore.EffectiveOf(attacker);
            if (eatk != null)
            {
                if (eatk.LifestealPct > 0 && dealt > 0)
                    Heal(attacker, Math.Max(1, dealt * eatk.LifestealPct / 100));
                if (eatk.ArmorBreakStacks > 0)
                    HokApi.AddPower<HokArmorBreakPower>(target, eatk.ArmorBreakStacks);
                return;
            }

            // 玩家攻击带「反伤刺甲」的怪物：吃反弹
            var edef = HokEnemyStore.EffectiveOf(target);
            if (edef != null && edef.ThornsDamage > 0 && dealt > 0)
                DealUnblocked(target, attacker, edef.ThornsDamage);

            var st = Eng.Stats;
            if (st.LifestealPct > 0 && dealt > 0)
                Heal(attacker, Math.Max(1, dealt * st.LifestealPct / 100));

            if (st.ArmorBreakStacks > 0)
                HokApi.AddPower<HokArmorBreakPower>(target, st.ArmorBreakStacks);
        }

        public static void AfterSkill(Creature caster, Creature target, int dealt)
        {
            var st = Eng.Stats;
            if (st.SpellVampPct > 0 && dealt > 0)
                Heal(caster, Math.Max(1, dealt * st.SpellVampPct / 100));
        }

        /// <summary>怪物回合开始：回血 + 红莲斗篷灼烧玩家。</summary>
        public static void EnemyTurnStart(Creature enemy, Creature player)
        {
            var eff = HokEnemyStore.EffectiveOf(enemy);
            if (eff == null) return;
            if (eff.RegenPerTurn > 0) Heal(enemy, eff.RegenPerTurn);
            if (eff.AuraDamage > 0 && player != null) DealUnblocked(enemy, player, eff.AuraDamage);
        }

        public static void Heal(Creature c, int amount)
        {
            if (c == null || amount <= 0) return;
            c.GetType().GetMethod("Heal")
                ?.Invoke(c, new object[] { amount });
        }

        private static void DealUnblocked(Creature from, Creature to, int n)
        {
            var m = from?.GetType().GetMethod("DealUnblockedDamage");
            if (m == null || to == null) return;
            var ps = m.GetParameters();
            if (ps.Length == 2) m.Invoke(from, new object[] { to, n });
            else m.Invoke(from, new object[] { n });
        }

        private static bool IsLowHp(Creature c)
        {
            if (c == null) return false;
            var cur = c.GetType().GetProperty("CurrentHp")?.GetValue(c);
            var max = c.GetType().GetProperty("MaxHp")?.GetValue(c);
            if (cur == null || max == null) return false;
            double hp = Convert.ToDouble(cur), mx = Convert.ToDouble(max);
            return mx > 0 && hp / mx < 0.5;
        }
    }
}