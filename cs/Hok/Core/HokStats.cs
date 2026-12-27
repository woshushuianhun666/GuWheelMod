using System;
using System.Collections.Generic;
using System.Linq;
using GuZhenRenWujiGuzhenrenChar.Hok.Data;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core
{
    /// <summary>
    /// 王者荣耀属性 → 杀戮尖塔2 数值的换算结果（一次汇总，战斗内只读）。
    /// </summary>
    public sealed class DerivedStats
    {
        public int AttackBonus;      // 攻击牌 +伤害
        public int SkillBonus;       // 技能/能力牌 +伤害
        public int MaxHpBonus;       // 最大生命
        public int FlatArmor;        // 受到攻击伤害固定减免
        public int FlatMr;           // 受到法术/异常伤害固定减免
        public int ChainPerTurn;     // 每回合「连环」层数（攻击多打一段）
        public int CritChance;       // 暴击率 %
        public int CritMultPct;      // 暴击倍率 %
        public int LifestealPct;     // 攻击吸血 %
        public int SpellVampPct;     // 技能吸血 %
        public int CdrTurns;         // 每 N 回合 +1 能量（0 = 无）
        public int FirstTurnDraw;    // 战斗首回合额外抽牌
        public int ArmorPenPct;      // 无视目标格挡 %
        public int ArmorBreakStacks; // 攻击时施加「破甲」层数
        public int TenacityCleanse;  // 每回合清除负面层数
        public int RegenPerTurn;     // 每回合回血
        public int EnergyAtCombat;   // 战斗开始额外能量
        public int GoldRatePct;      // 额外金币 %
        public int LowHpDamagePct;   // 对低血敌人伤害加成（破军）
        public int ExecuteBonus;     // 斩杀线加成
        public bool HasRevive;       // 贤者的庇护
        public bool HasDeathImmune;  // 名刀·司命

        public int Scale(int raw, int per, int cap = int.MaxValue) =>
            cap == int.MaxValue ? raw / per : Math.Min(cap, raw / per);
    }

    /// <summary>
    /// 换算口径唯一入口。改数值平衡只改这里，不动装备表。
    /// </summary>
    public static class HokStats
    {
        // ── 换算常数（1 单位 STS2 数值需要多少点王者荣耀属性）──
        // v0.2.0：按 tools/sim_balance.py 的模拟结果整体收紧一档
        // （旧值 10/10/20 会让满装物理套装单张攻击牌打出 60+，怪物血量撑不住）
        public const int PerAttack = 25;      // 25 物理攻击 = +1 攻击伤害
        public const int PerSkill = 50;       // 50 法强 = +1 技能伤害
        public const int PerHp = 30;          // 30 生命 = +1 最大生命
        public const int PerArmor = 60;       // 60 护甲 = 1 点固定减伤
        public const int PerMr = 60;          // 60 魔抗 = 1 点法术减伤
        public const int PerChain = 30;       // 30% 攻速 = 每回合 1 层连环
        public const int PerDraw = 30;        // 30 移速 = 首回合 +1 抽牌
        public const int PerEnergy = 800;     // 800 法力 = 战斗开始 +1 能量
        public const int PerRegen = 40;       // 40 每5秒回血 = 每回合 1 生命
        public const int PerTenacity = 100;   // 100 韧性 = 每回合清 1 层负面
        public const int PerFlatPen = 80;     // 80 固定穿透 = 1 层破甲

        /// <summary>合成差价底价（成品全价的百分比），防止组件超支时白送成品。</summary>
        public const int CombineFloorPct = 15;

        public const int FlatArmorCap = 6;    // 固定减伤硬上限（怪物普攻 base 8，12 会全免）
        public const int FlatMrCap = 6;

        public static DerivedStats Compute(IReadOnlyCollection<EquipDef> owned)
        {
            var st = new DerivedStats();
            if (owned == null || owned.Count == 0) return st;

            int ad = 0, ap = 0, hp = 0, armor = 0, mr = 0, mp = 0, asPct = 0;
            int crit = 0, ls = 0, cdr = 0, ms = 0, pen = 0, flatPen = 0;
            int tenacity = 0, regen = 0, goldRate = 0;

            foreach (var e in owned)
            {
                var s = e.Stats;
                ad += s.Ad; ap += s.Ap; hp += s.Hp; armor += s.Armor; mr += s.Mr;
                mp += s.Mp; asPct += s.As; crit += s.Crit; ls += s.Lifesteal;
                cdr += s.Cdr; ms += s.Ms; pen += s.Pen; flatPen += s.FlatPen;
                tenacity += s.Tenacity; regen += s.HpRegen; goldRate += s.GoldRate;
            }

            // 装备被动里的百分比修正（只认装备 id，不解析文本）
            bool hasBoshu = owned.Any(e => e.Id == "hok_boxuezhizhenu");
            if (hasBoshu) ap = ap * 135 / 100;

            bool hasPoxiao = owned.Any(e => e.Id == "hok_poxiao");
            bool hasSuixing = owned.Any(e => e.Id == "hok_suixingchui");
            if (hasSuixing) pen += 40;
            if (hasPoxiao) pen *= 2;

            st.AttackBonus = ad / PerAttack;
            st.SkillBonus = ap / PerSkill;
            st.MaxHpBonus = hp / PerHp;
            st.FlatArmor = Math.Min(FlatArmorCap, armor / PerArmor);
            st.FlatMr = Math.Min(FlatMrCap, mr / PerMr);
            st.ChainPerTurn = asPct / PerChain;
            st.CritChance = Math.Min(100, crit);
            st.CritMultPct = owned.Any(e => e.Id == "hok_wujinzhanren") ? 190 : 150;
            st.LifestealPct = ls;
            st.SpellVampPct = owned.Any(e => e.Id == "hok_shishenzhishu") ? 20 : 0;
            st.CdrTurns = cdr <= 0 ? 0 : Math.Max(2, (int)Math.Round(100.0 / cdr));
            st.FirstTurnDraw = ms / PerDraw;
            st.ArmorPenPct = Math.Min(75, pen);
            st.ArmorBreakStacks = flatPen / PerFlatPen;
            st.TenacityCleanse = tenacity / PerTenacity;
            st.RegenPerTurn = regen / PerRegen;
            st.EnergyAtCombat = mp / PerEnergy;
            st.GoldRatePct = goldRate;
            st.LowHpDamagePct = owned.Any(e => e.Id == "hok_pojun") ? 30 : 0;
            st.HasRevive = owned.Any(e => e.Id == "hok_xianzhedebiihu");
            st.HasDeathImmune = owned.Any(e => e.Id == "hok_mingdaosiming");
            return st;
        }

        /// <summary>
        /// 王者荣耀价格 → STS2 金币。
        /// ★R296 重定：旧口径 /20 把 250 的散件压成 10 金，比原生一张卡（50~150）便宜一个数量级，
        ///   玩家一眼就看穿「太便宜」。新口径对准原生商店价位的三档：
        ///     一级散件 250~500  →  45~70 金（≈ 原生普通卡）
        ///     二级件   700~1500 →  85~165 金（≈ 原生罕见卡）
        ///     三级件   1800~2990 → 190~305 金（≈ 原生遗物）
        ///   公式：20 + 价格×9.5%，取整到 5，夹在 [40, 320]。
        /// </summary>
        public static int PriceToGold(int hokPrice)
        {
            // ★R313（用户明令）：**完全照搬王者荣耀商店价，1:1，不再做任何换算**。
            //   前两轮一直用公式（20+价×9.5% / 90+价×26%）想贴合原生物价，用户连着否了三次
            //   「价格还是太便宜」——他要的不是「手感像」，而是「数字就是王者那个数字」：
            //   铁剑 250、无尽战刃 2140、破晓 2990。换算系数一律取消。
            if (hokPrice <= 0) return 0;
            return hokPrice;
        }

        /// <summary>
        /// 回收价：**全额**（王者出售装备返还 100%，不折价）。
        /// 只有全额才撑得起「无限买卖」——玩家可以随时换装试套路，不亏钱。
        /// </summary>
        public static int SellValue(EquipDef def) => def == null ? 0 : PriceToGold(def.Price);
    }
}