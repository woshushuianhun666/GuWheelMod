using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Baishishu.Tianfu
{
    // ============================================================
    // TianfuDaohen —— 道痕容器复刻（源：net.guzhenren.tianfu.TianfuDaohen，35,948 B / 5 方法）
    // 口径：1000 道痕 = 1.0 倍效果；write/revoke 一次 ±1000 道痕 ±100 流派等价
    // 三层名字表互不一致：write/revoke 19 名、addDaohen 18 名、hasDaochen 29 编号
    // ============================================================
    public sealed class DaohenState
    {
        /// <summary>字段名 → 值（字段名含原作笔误，如 dahen_qidao / Liupai_gudao）。</summary>
        public Dictionary<string, double> Fields = new(StringComparer.Ordinal);

        public double Get(string f) => Fields.TryGetValue(f, out var v) ? v : 0.0;
        public void Set(string f, double v) => Fields[f] = v;

        public string ToJson()
        {
            var keys = new List<string>(Fields.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var k in keys)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(k).Append("\":").Append(Fields[k].ToString("R", CultureInfo.InvariantCulture));
            }
            return sb.Append('}').ToString();
        }

        public DaohenState Clone()
        {
            var s = new DaohenState();
            foreach (var kv in Fields) s.Fields[kv.Key] = kv.Value;
            return s;
        }
    }

    public static class TianfuDaohen
    {
        public const double DaohenUnit = 1000.0;
        public const double LiupaiEquivalent = 100.0;

        /// <summary>write / revoke 共用的 19 名表（索引顺序 = 原作 switch 序号）。</summary>
        public static readonly string[] WriteNames =
        {
            "bingdao", "bingxuedao", "fengdao", "gudao", "hundao", "jiandao", "jindao", "lidao", "mudao",
            "qidao", "xudao", "yingdao", "yuedao", "zhidao", "zhoudao", "feixingdao", "mengdao", "xiuluo", "tudao",
        };

        /// <summary>write / revoke 的「名 → (道痕字段, 流派字段)」；feixingdao 只有流派字段。</summary>
        public static readonly Dictionary<string, (string? daoh, string? liupai)> WriteMap = new(StringComparer.Ordinal)
        {
            ["bingdao"] = ("daohen_bingdao", "liupai_bingdao"),
            ["bingxuedao"] = ("daohen_bingxuedao", "liupai_bingxuedao"),
            ["fengdao"] = ("daohen_fengdao", "liupai_fengdao"),
            ["gudao"] = ("daohen_gudao", "Liupai_gudao"),          // 原作笔误：大写 L
            ["hundao"] = ("daohen_hundao", "liupai_hundao"),
            ["jiandao"] = ("daohen_jiandao", "liupai_jiandao"),
            ["jindao"] = ("daohen_jindao", "liupai_jindao"),
            ["lidao"] = ("daohen_lidao", "liupai_lidao"),
            ["mudao"] = ("daohen_mudao", "liupai_mudao"),
            ["qidao"] = ("dahen_qidao", "liupai_qidao"),           // 原作笔误：缺 o
            ["xudao"] = ("daohen_xudao", "liupai_xudao"),
            ["yingdao"] = ("daohen_yingdao", "liupai_yingdao"),
            ["yuedao"] = ("daohen_yuedao", "liupai_yuedao"),
            ["zhidao"] = ("dahen_zhidao", "liupai_zhidao"),        // 原作笔误：缺 o
            ["zhoudao"] = ("dahen_zhoudao", "liupai_zhoudao"),     // 原作笔误：缺 o
            ["feixingdao"] = (null, "liupai_feixingdao"),         // 只有流派字段，没有道痕字段
            ["mengdao"] = ("daohen_mengdao", "liupai_mengdao"),
            ["xiuluo"] = ("daohen_xuedao", "liupai_xuedao"),        // 名=修罗，字段=血道
            ["tudao"] = ("daohen_tudao", "liupai_tudao"),
        };

        /// <summary>addDaohen 的 18 名表（与 write 表不同：含 shuidao/jindao2/leidao/yandao/lvdao/yudao）。</summary>
        public static readonly string[] AddNames =
        {
            "jiandao", "jindao", "shuidao", "xuedao", "lidao", "mudao", "yudao", "fengdao", "bingdao",
            "jindao2", "hundao", "leidao", "yandao", "lvdao", "tudao", "qidao", "zhidao", "zhoudao",
        };

        /// <summary>addDaohen 只有道痕字段（无流派字段），jindao2 是独立槽。</summary>
        public static readonly Dictionary<string, string> AddMap = new(StringComparer.Ordinal)
        {
            ["jiandao"] = "daohen_jiandao",
            ["jindao"] = "daohen_jindao",
            ["shuidao"] = "daohen_shuidao",
            ["xuedao"] = "daohen_xuedao",
            ["lidao"] = "daohen_lidao",
            ["mudao"] = "daohen_mudao",
            ["yudao"] = "daohen_yudao",
            ["fengdao"] = "daohen_fengdao",
            ["bingdao"] = "daohen_bingdao",
            ["jindao2"] = "daohen_jindao2",
            ["hundao"] = "daohen_hundao",
            ["leidao"] = "daohen_leidao",
            ["yandao"] = "daohen_yandao",
            ["lvdao"] = "daohen_lvdao",
            ["tudao"] = "daohen_tudao",
            ["qidao"] = "dahen_qidao",
            ["zhidao"] = "dahen_zhidao",
            ["zhoudao"] = "dahen_zhoudao",
        };

        /// <summary>hasDaochen 的 29 个 true 编号（tableswitch lo=1 hi=48）。</summary>
        public static readonly HashSet<int> DaohenIds = new()
        {
            1, 2, 3, 4, 5, 6, 7, 8, 9, 10,
            17, 18, 19, 21, 22, 24, 25, 26, 28, 30, 31, 33, 37, 39, 40, 42, 43, 45, 48,
        };

        /// <summary>scale（8 B）：daohen / 1000.0 * x —— 1000 道痕 = 1.0 倍效果。</summary>
        public static double Scale(double daohen, double x) => daohen / DaohenUnit * x;

        /// <summary>hasDaochen（218 B）：编号是否在道痕白名单里。</summary>
        public static bool HasDaochen(int id) => DaohenIds.Contains(id);

        /// <summary>write（1042 B）：+1000 道痕 / +100 流派。名不在表内 → 返回 null（静默失败）。</summary>
        public static DaohenState? Write(DaohenState st, string name)
        {
            if (!WriteMap.TryGetValue(name, out var m)) return null;
            var s = st.Clone();
            if (m.daoh != null) s.Set(m.daoh, s.Get(m.daoh) + DaohenUnit);
            if (m.liupai != null) s.Set(m.liupai, s.Get(m.liupai) + LiupaiEquivalent);
            return s;
        }

        /// <summary>revoke（1042 B）：-1000 道痕 / -100 流派，**不 clamp 到 0**。名不在表内 → 原样返回 false。</summary>
        public static bool Revoke(DaohenState st, string name)
        {
            if (!WriteMap.TryGetValue(name, out var m)) return false;
            if (m.daoh != null) st.Set(m.daoh, st.Get(m.daoh) - DaohenUnit);
            if (m.liupai != null) st.Set(m.liupai, st.Get(m.liupai) - LiupaiEquivalent);
            return true;
        }

        /// <summary>addDaohen（786 B）：+d 到道痕字段，返回 true；名不在 18 名表 → false。</summary>
        public static bool AddDaohen(DaohenState st, string name, double d)
        {
            if (!AddMap.TryGetValue(name, out var f)) return false;
            st.Set(f, st.Get(f) + d);
            return true;
        }
    }
}

