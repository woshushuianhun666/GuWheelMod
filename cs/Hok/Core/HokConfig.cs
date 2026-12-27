using System;
using System.IO;
using System.Text.Json;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core
{
    /// <summary>
    /// 模组总开关（可选文件 hok_equip.json，缺失时全用默认值）。
    /// 放在一起是为了出问题时能一键关掉某一块，而不用改代码重编译。
    /// </summary>
    public sealed class HokEquipConfig
    {
        /// <summary>是否把装备加成算进玩家伤害（DealDamage 前缀）。真机伤害异常时先关这个排查。</summary>
        public bool ApplyDamagePipeline = true;
        /// <summary>是否启用 B 键商店。</summary>
        public bool ShopEnabled = true;
        /// <summary>
        /// ★R313：王者荣耀「装备 + 经济」整套系统的总开关。
        /// 关掉＝不开商店、不显示 HUD、不发开局金/工资/清场金、装备加成也不参与结算（等于这套系统不存在）。
        /// 与设置页 `hok_system_enabled`、蛊界配置台同名键同源，任意一处关都算关。
        /// </summary>
        public bool SystemEnabled = true;
        /// <summary>是否在商店顶部显示自己的装备栏（点格子卖出）。</summary>
        public bool ShowOwnedBar = true;

        private static HokEquipConfig _cur;

        public static HokEquipConfig Current
        {
            get
            {
                if (_cur != null) return _cur;
                _cur = new HokEquipConfig();
                try
                {
                    var path = Path.Combine(AppContext.BaseDirectory, "hok_equip.json");
                    if (File.Exists(path))
                    {
                        var loaded = JsonSerializer.Deserialize<HokEquipConfig>(
                            File.ReadAllText(path),
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (loaded != null) _cur = loaded;
                    }
                }
                catch (Exception e)
                {
                    HokLog.Warn("[GuZhenRenWujiGuzhenrenChar.Hok] hok_equip.json 读取失败，用默认值：" + e.Message);
                }
                return _cur;
            }
        }

        /// <summary>
        /// 整套系统「现在是否开启」的唯一判据：json 开关 AND 设置页/配置台开关。
        /// 缓存 1 秒（_Process 每帧都问，别每帧反射设置页）。
        /// </summary>
        private static bool _onCache;
        private static ulong _onAt = ulong.MaxValue;

        public static bool SystemOn
        {
            get
            {
                var now = Time.GetTicksMsec();
                if (_onAt != ulong.MaxValue && now - _onAt < 1000) return _onCache;
                bool on = true;
                try { on = Current.SystemEnabled; } catch { }
                if (on)
                {
                    try { on = GuZhenRenWujiGuzhenrenChar.GuModSettings.GetBool("hok_system_enabled", true); }
                    catch { /* 设置系统没就绪＝按开 */ }
                }
                _onCache = on;
                _onAt = now;
                return on;
            }
        }
    }
}