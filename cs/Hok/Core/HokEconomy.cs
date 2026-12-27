using System;
using System.IO;
using System.Text.Json;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core
{
    /// <summary>
    /// 经济侧配置。
    /// ★R313（用户明令「王者荣耀的经济系统也照搬」）：数值不再自己编，全部对到王者荣耀的公开档位——
    ///   · 工资（自然经济）：王者每秒都有金币进场，按每分钟 120 金录（≈2 金/秒）。
    ///   · 小兵/兵线：S20 实测一波兵线全额补刀 ≈ 225 金 → 一场普通战斗按「清一波线」给 225。
    ///   · 精英：王者暴君 150 金 → 精英战 150。
    ///   · BOSS：黑暗暴君/风暴龙王 180 金 → BOSS 战 180。
    ///   · 开局金：王者开局 0 金，全靠补刀 → 默认 0（要靠工资和清场金攒）。
    /// 出处：腾讯官方新手页 + 17173/S20 经济表（近战兵 54→81、远程兵 36→54、炮车 93→140、
    /// 红蓝 buff 86→125、暴君 150、黑暗暴君 180、一波兵 225）。
    /// </summary>
    public sealed class HokEconomyConfig
    {
        /// <summary>开局金：王者口径 0（一局从补刀开始攒）。想给可以在这里或设置页改。</summary>
        public int StartGold = 0;
        /// <summary>工资：每分钟自然进账多少金（王者每秒都有，这里按 120 金/分 ≈ 2 金/秒）。</summary>
        public int GoldPerMinute = 120;
        /// <summary>每回合额外金币（默认 0；工资走时间轴，不按回合）。</summary>
        public int GoldPerTurn = 0;
        /// <summary>普通小怪清场金：一波兵线全额补刀 225。</summary>
        public int NormalClearBonus = 225;
        /// <summary>精英清场金：王者暴君 150。</summary>
        public int EliteClearBonus = 150;
        /// <summary>BOSS 清场金：黑暗暴君 / 风暴龙王 180。</summary>
        public int BossClearBonus = 180;
        /// <summary>怪物带装备时额外回收的赏金比例（%）：王者没有这条，默认 0（不用就关）。</summary>
        public int LootBonusPct = 0;

        private static HokEconomyConfig _cur;

        public static HokEconomyConfig Current
        {
            get
            {
                if (_cur != null) return _cur;
                _cur = new HokEconomyConfig();
                try
                {
                    var path = Path.Combine(AppContext.BaseDirectory, "hok_economy.json");
                    if (File.Exists(path))
                    {
                        var loaded = JsonSerializer.Deserialize<HokEconomyConfig>(
                            File.ReadAllText(path),
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (loaded != null) _cur = loaded;
                    }
                }
                catch (Exception e)
                {
                    HokLog.Warn("[GuZhenRenWujiGuzhenrenChar.Hok] hok_economy.json 读取失败，用默认值：" + e.Message);
                }
                // ★R298：设置页「王者装备」分区与「蛊界配置台」遗物面板里的同名键优先（json 只当出厂默认）
                try
                {
                    _cur.StartGold = (int)GuZhenRenWujiGuzhenrenChar.GuModSettings.GetDouble("hok_start_gold", _cur.StartGold);
                    _cur.GoldPerMinute = (int)GuZhenRenWujiGuzhenrenChar.GuModSettings.GetDouble("hok_gold_per_minute", _cur.GoldPerMinute);
                    _cur.NormalClearBonus = (int)GuZhenRenWujiGuzhenrenChar.GuModSettings.GetDouble("hok_normal_clear_gold", _cur.NormalClearBonus);
                    _cur.EliteClearBonus = (int)GuZhenRenWujiGuzhenrenChar.GuModSettings.GetDouble("hok_elite_clear_gold", _cur.EliteClearBonus);
                    _cur.BossClearBonus = (int)GuZhenRenWujiGuzhenrenChar.GuModSettings.GetDouble("hok_boss_clear_gold", _cur.BossClearBonus);
                    _cur.LootBonusPct = (int)GuZhenRenWujiGuzhenrenChar.GuModSettings.GetDouble("hok_loot_bonus_pct", _cur.LootBonusPct);
                }
                catch { /* 设置系统没就绪时按 json/默认走 */ }
                return _cur;
            }
        }
    }

    public static class HokEconomy
    {
        private static bool _startGoldGiven;
        private static double _payAcc;      // 工资累计秒
        private static double _remainder;   // 不足 1 金的零头

        /// <summary>整局第一次进战斗时发一次开局金（王者口径默认 0，等于不发）。</summary>
        public static void GiveStartGoldOnce(object player)
        {
            if (_startGoldGiven) return;
            _startGoldGiven = true;
            if (!HokEquipConfig.SystemOn) return;
            int g = HokEconomyConfig.Current.StartGold;
            if (g > 0)
            {
                HokApi.AddGold(player, g);
                HokLog.Info($"[Hok] 开局金 +{g}（现有 {HokApi.GetGold(player)}）");
            }
        }

        /// <summary>
        /// 工资：按真实时间每秒给，1 秒结算一次，凑够整数才入账（不留小数损失）。
        /// 由 HokKeyNode._Process 每帧喂 delta；只在一局里（抓到玩家）时累计。
        /// </summary>
        public static void Tick(double delta, object player)
        {
            if (!HokEquipConfig.SystemOn || player == null) return;
            int perMin = HokEconomyConfig.Current.GoldPerMinute;
            if (perMin <= 0) return;

            _payAcc += delta;
            if (_payAcc < 1.0) return;
            double sec = Math.Floor(_payAcc);
            _payAcc -= sec;

            _remainder += perMin * sec / 60.0;
            int g = (int)Math.Floor(_remainder);
            if (g <= 0) return;
            _remainder -= g;
            HokApi.AddGold(player, g);
        }

        /// <summary>
        /// 清场金：普通 / 精英 / BOSS 三档（王者档位见 HokEconomyConfig 注释）。
        /// </summary>
        public static int ClearBonus(bool anyEquipped, bool isBoss, bool isElite)
        {
            if (!HokEquipConfig.SystemOn) return 0;
            var cfg = HokEconomyConfig.Current;
            int g = isBoss ? cfg.BossClearBonus : isElite ? cfg.EliteClearBonus : cfg.NormalClearBonus;
            if (anyEquipped && cfg.LootBonusPct > 0) g += g * cfg.LootBonusPct / 100;
            return Math.Max(0, g);
        }

        public static void ResetRun()
        {
            _startGoldGiven = false;
            _payAcc = 0;
            _remainder = 0;
        }
    }
}