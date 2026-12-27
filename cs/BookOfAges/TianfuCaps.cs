// TianfuTalents 的封顶逻辑复刻（limitFor / FIELD_CAPS / HEALTH_CAP / REGEN_ZY_CAP）
// 只实现字节码确证的 6 项代码级封顶；数据层另有 4 项（减伤/闪避/暴击率/暴击伤害）不在本类硬编码。
using System;
using System.Collections.Generic;

namespace Baishishu.Tianfu
{
    public readonly struct FieldCap
    {
        public readonly double Mult;
        public readonly double Add;
        public FieldCap(double mult, double add) { Mult = mult; Add = add; }
    }

    public static class TianfuCaps
    {
        public static readonly double MaxValue = double.MaxValue;

        /// <summary>FIELD_CAPS（TianfuTalents.&lt;clinit&gt; putstatic，实测仅 4 项）</summary>
        public static readonly Dictionary<string, FieldCap> FieldCaps = new()
        {
            ["qiyun_shangxian"] = new FieldCap(3.0, 0.0),
            ["zuida_hunpo"] = new FieldCap(3.0, 0.0),
            ["hunpochengzaijixian"] = new FieldCap(3.0, 0.0),
            ["shouyuan"] = new FieldCap(0.0, 300.0),
        };

        public const double HealthCap = 4.0;      // HEALTH_CAP 字段常量
        public const double RegenZyCap = 3.0;     // REGEN_ZY_CAP 字段常量
        public const string AmpKey = "amp:";      // AMP_KEY
        public const string OriginPrefix = "origin:"; // ORIGIN_PREFIX

        /// <summary>limitFor(key, v)：乘性上限与加性上限取更小者；未知键不封顶。</summary>
        public static double LimitFor(string key, double v)
        {
            if (key == null || !FieldCaps.TryGetValue(key, out var cap)) return MaxValue;
            double lim = MaxValue;
            if (cap.Mult > 0 && v > 0) lim = Math.Min(lim, v * cap.Mult);
            if (cap.Add > 0) lim = Math.Min(lim, v + cap.Add);
            return lim;
        }

        public static double Clamp(string key, double v) => Math.Min(v, LimitFor(key, v));

        /// <summary>乘性封顶（生命上限 / 真元恢复）：min(v, cap)。</summary>
        public static double ClampMult(double v, double cap) => Math.Min(v, cap);

        public static double ClampHealth(double v) => ClampMult(v, HealthCap);
        public static double ClampRegenZy(double v) => ClampMult(v, RegenZyCap);

        /// <summary>出身天赋 id 形如 origin:&lt;backgroundId&gt;（ORIGIN_PREFIX 实测 "origin:"）。</summary>
        public static string OriginTalentId(string backgroundId) => OriginPrefix + backgroundId;
        public static bool IsOriginTalent(string id) => id != null && id.StartsWith(OriginPrefix, StringComparison.Ordinal);
        public static string AmpKeyOf(string field) => AmpKey + field;
    }
}
