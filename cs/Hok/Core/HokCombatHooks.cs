using System.Collections.Generic;
using System.Linq;
using GuZhenRenWujiGuzhenrenChar.Hok.Data;
using GuZhenRenWujiGuzhenrenChar.Hok.Powers;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core
{
    /// <summary>
    /// 战斗生命周期挂载。入口在 ModEntry（事件总线）与 Patches/HokPatches.cs（Harmony）。
    /// 计数类状态（攻击牌张数等）只活一场战斗，OnCombatEnd 清空。
    /// </summary>
    public static class HokCombatHooks
    {
        private static int _attackCount;
        private static int _skillCount;
        private static int _turn;

        /// <summary>当前玩家回合号（主动装备的「本回合」判定靠它）。</summary>
        public static int Turn => _turn;
        /// <summary>整局只送一次出门装（新开一局由 Engine.OnNewRun 复位）。</summary>
        private static bool _starterGiven;

        internal static void ResetStarter() => _starterGiven = false;

        public static void OnCombatStart(Creature player, Creature[] enemies)
        {
            _attackCount = 0; _skillCount = 0; _turn = 0;
            HokActiveOps.ResetAll();
            // ★R313：总开关关掉＝这套系统整体不参与（装备加成、出门装、开局金、怪物带装全不生效）
            if (!HokEquipConfig.SystemOn) return;
            // ★开局金要发到「带 Gold 的 Player」上，发到 Creature 上是空转（Creature 没有 Gold）
            HokEconomy.GiveStartGoldOnce(HokApi.CurrentPlayer ?? (object)player);

            // 2026-12-17：首件装备来源 —— 整局第一次进战斗且身上空着时白送一把铁剑。
            // 原来装备栏永远是空的（83 件全靠买，而玩家不知道该买、也没入口），
            // 送一件出门装能让「装备栏」在第一时间就有东西可见，也顺手验证 6 格 UI。
            if (!_starterGiven && HokEquipEngine.Instance.Used == 0)
            {
                _starterGiven = true;
                if (HokEquipEngine.Instance.GiveFree("hok_tiejian"))
                    HokLog.Info("[Hok] 首件装备已发放：铁剑（出门装，顶部装备栏可见）");
            }

            var st = HokEquipEngine.Instance.Stats;

            if (st.MaxHpBonus > 0) ApplyMaxHp(player, st.MaxHpBonus);
            if (st.HasDeathImmune) HokApi.AddPower<HokDeathImmunePower>(player, 1);

            // 首回合额外抽牌 / 战斗开始能量
            if (st.FirstTurnDraw > 0) DrawCards(player, st.FirstTurnDraw);
            if (st.EnergyAtCombat > 0) GainEnergy(player, st.EnergyAtCombat);

            // 魔女斗篷：开局法术护盾（用格挡近似）
            if (HokEquipEngine.Instance.IsEquipped("hok_monvdoupeng")) GainBlock(player, 8);

            // 怪物装备：战斗开始时按原型/镜像分配（参考「怪物也携带遗物」类 Mod 的做法）
            HokEnemyStore.AssignTo(enemies, player);

            HokEquipEngine.Instance.Recompute();
            LogStatsSummary(HokEquipEngine.Instance.Stats);
        }

        /// <summary>开战打一条装备加成汇总：玩家问「效果到底生效没」时，日志里能直接对上数值。</summary>
        private static void LogStatsSummary(DerivedStats st)
        {
            var parts = new List<string>();
            if (st.AttackBonus != 0) parts.Add($"攻+{st.AttackBonus}");
            if (st.SkillBonus != 0) parts.Add($"技+{st.SkillBonus}");
            if (st.MaxHpBonus != 0) parts.Add($"生命+{st.MaxHpBonus}");
            if (st.FlatArmor != 0) parts.Add($"减伤{st.FlatArmor}");
            if (st.FlatMr != 0) parts.Add($"法减{st.FlatMr}");
            if (st.LifestealPct != 0) parts.Add($"吸血{st.LifestealPct}%");
            if (st.SpellVampPct != 0) parts.Add($"法吸{st.SpellVampPct}%");
            if (st.CritChance != 0) parts.Add($"暴击{st.CritChance}%");
            if (st.ChainPerTurn != 0) parts.Add($"连环{st.ChainPerTurn}/回合");
            if (st.FirstTurnDraw != 0) parts.Add($"首抽+{st.FirstTurnDraw}");
            if (st.RegenPerTurn != 0) parts.Add($"回血{st.RegenPerTurn}/回合");
            if (st.GoldRatePct != 0) parts.Add($"金币+{st.GoldRatePct}%");
            HokLog.Info($"[Hok] 本场装备 {HokEquipEngine.Instance.Used} 件｜加成：" +
                        (parts.Count > 0 ? string.Join(" ", parts) : "无"));
        }

        public static void OnTurnStart(Creature player)
        {
            if (!HokEquipConfig.SystemOn) return;
            _turn++;
            HokActiveOps.Turn = _turn;                       // 主动装备的「本回合」基准
            HokEquipEngine.Instance.TickActiveCooldowns();    // 冷却每回合掉 1（符咒同款）
            var st = HokEquipEngine.Instance.Stats;

            int goldPerTurn = HokEconomyConfig.Current.GoldPerTurn;
            if (goldPerTurn > 0) HokApi.AddGold(player, goldPerTurn);

            if (st.ChainPerTurn > 0) HokApi.AddPower<HokChainPower>(player, st.ChainPerTurn);
            if (st.RegenPerTurn > 0) HokDamagePipeline.Heal(player, st.RegenPerTurn);
            if (st.CdrTurns > 0 && _turn % st.CdrTurns == 0) GainEnergy(player, 1);
            if (st.TenacityCleanse > 0) CleanseNegative(player);
        }

        public static void OnCardPlayed(Creature player, bool isAttack, Creature target, int dealt, bool crit)
        {
            if (!HokEquipConfig.SystemOn) return;
            if (isAttack)
            {
                _attackCount++;
                HokDamagePipeline.AfterAttack(player, target, dealt, crit);

                // 闪电匕首：每 3 张攻击牌
                if (HokEquipEngine.Instance.IsEquipped("hok_shandiangaobishou") && _attackCount % 3 == 0)
                    DealTrue(player, target, 4);

                // 宗师之力：每 3 张攻击牌
                if (HokEquipEngine.Instance.IsEquipped("hok_zongshizhili") && _attackCount % 3 == 0)
                    HokApi.AddPower<HokChainPower>(player, 1);
            }
            else
            {
                _skillCount++;
                HokDamagePipeline.AfterSkill(player, target, dealt);

                if (HokEquipEngine.Instance.IsEquipped("hok_huixiangzhizhang") && _skillCount % 3 == 0)
                    DealTrue(player, null, 5);
            }
        }

        public static void OnTurnEnd(Creature player, Creature[] enemies)
        {
            if (!HokEquipConfig.SystemOn) return;
            var st = HokEquipEngine.Instance.Stats;

            // 红莲斗篷：回合结束群体灼烧
            if (HokEquipEngine.Instance.IsEquipped("hok_hongliandoupeng"))
                foreach (var e in enemies) DealTrue(player, e, 2);

            // 霸者重装：回合结束回血
            if (HokEquipEngine.Instance.IsEquipped("hok_bazhezhongzhuang"))
                HokDamagePipeline.Heal(player, 3);

            // 圣杯：每 3 回合一次额外能量
            if (HokEquipEngine.Instance.IsEquipped("hok_shengbei") && _turn % 3 == 0)
                GainEnergy(player, 1);
        }

        public static void OnCombatEnd(Creature player)
        {
            // 总开关关掉时仍然要做清理（掉落/冷却/计数），只是不发钱
            bool on = HokEquipConfig.SystemOn;
            var st = HokEquipEngine.Instance.Stats;
            if (on && st.GoldRatePct > 0) HokApi.AddGold(player, 5 + st.GoldRatePct / 5);

            // 打赢带装备的怪物：掉落它的装备（有空格才收）+ 按件数补金币
            var looted = HokEnemyStore.Loot();
            if (looted.Count > 0)
                HokLog.Info("[GuZhenRenWujiGuzhenrenChar.Hok] 击杀掉落：" + string.Join("、", looted));

            int bonus = HokEnemyStore.BonusGold();
            bonus += HokEconomy.ClearBonus(
                HokEnemyStore.All.Count > 0,
                HokEnemyStore.All.Any(l => l.IsBoss),
                HokEnemyStore.All.Any(l => l.IsElite));
            if (bonus > 0 && on)
            {
                HokApi.AddGold(player, bonus);
                HokLog.Info($"[Hok] 清场金 +{bonus}（现有 {HokApi.GetGold(player)}）");
            }
            HokEnemyStore.Clear();

            HokEquipEngine.Instance.OnCombatEnd();
            HokActiveOps.ResetAll();
            _attackCount = _skillCount = _turn = 0;
        }

        /// <summary>死亡拦截：名刀免死一次、贤者的庇护复活（整局一次）。返回 true 表示拦下了。</summary>
        public static bool OnDeath(Creature player)
        {
            if (!HokEquipConfig.SystemOn) return false;
            // 怪物侧：Boss 的贤者的庇护（默认关闭，需 enemy_equip.json 打开）
            if (HokEnemyStore.TryRevive(player)) return true;

            var eng = HokEquipEngine.Instance;
            if (HokApi.Stack(player, HokPowerIds.DeathImmune) > 0)
            {
                HokApi.RemovePower(player, HokPowerIds.DeathImmune);
                HokDamagePipeline.Heal(player, 8);
                return true;
            }
            if (eng.IsEquipped("hok_xianzhedebiihu") && !eng.ReviveUsed)
            {
                eng.ReviveUsed = true;
                HokDamagePipeline.Heal(player, System.Math.Max(1, MaxHp(player) * 3 / 10));
                return true;
            }
            return false;
        }

        // ───────── API 包装 ─────────
        private static void ApplyMaxHp(Creature c, int n)
        {
            c.GetType().GetMethod("GainMaxHp")?.Invoke(c, new object[] { n });
        }

        private static int MaxHp(Creature c) =>
            System.Convert.ToInt32(c.GetType().GetProperty("MaxHp")?.GetValue(c) ?? 50);

        private static void GainBlock(Creature c, int n)
        {
            c.GetType().GetMethod("GainBlock")?.Invoke(c, new object[] { n });
        }

        private static void GainEnergy(Creature c, int n)
        {
            c.GetType().GetMethod("GainEnergy")?.Invoke(c, new object[] { n });
        }

        private static void DrawCards(Creature c, int n)
        {
            c.GetType().GetMethod("DrawCards")?.Invoke(c, new object[] { n });
        }

        private static void DealTrue(Creature from, Creature to, int n)
        {
            var m = from.GetType().GetMethod("DealUnblockedDamage");
            if (m == null) return;
            if (to == null) m.Invoke(from, new object[] { n });
            else m.Invoke(from, new object[] { to, n });
        }

        private static void CleanseNegative(Creature c)
        {
            if (TryConsumeOne<HokSlowPower>(c, HokPowerIds.Slow)) return;
            if (TryConsumeOne<HokArmorBreakPower>(c, HokPowerIds.ArmorBreak)) return;
            TryConsumeOne<HokBleedPower>(c, HokPowerIds.Bleed);
        }

        /// <summary>移除 1 层；若还有剩余层数，重新挂回去。</summary>
        private static bool TryConsumeOne<T>(Creature c, string id) where T : PowerModel, new()
        {
            int n = HokApi.Stack(c, id);
            if (n <= 0) return false;
            HokApi.RemovePower(c, id);
            if (n > 1) HokApi.AddPower<T>(c, n - 1);
            return true;
        }
    }
}