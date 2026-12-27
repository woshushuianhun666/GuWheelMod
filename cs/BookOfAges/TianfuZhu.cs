using System;
using System.Collections.Generic;

namespace Baishishu.Tianfu
{
    // ============================================================
    // TianfuZhu —— 十八烛注册表（源：net.guzhenren.tianfu.TianfuZhu，4,419 B / 17 常量 + 8 方法）
    // 每烛 = ⟨id, name, liupai, daohenKey, color, bodyTizhi⟩；
    // BY_TIZHI 19 键（血烛额外映射 53）、BY_ID 18 键（count() 取的是 BY_ID）
    // ============================================================
    public sealed class TianfuCandle
    {
        public string Id = "";
        public string Name = "";
        public string Liupai = "";
        public string DaohenKey = "";
        public int Color;
        public int BodyTizhi;
    }

    public static class TianfuZhu
    {
        /// <summary>BASE_DURATION（ConstantValue int）= 200。</summary>
        public const int BaseDuration = 200;

        /// <summary>ELAPSED_SCALE（ConstantValue double）= 0.1。</summary>
        public const double ElapsedScale = 0.1;

        /// <summary>category() 恒返 MobEffectCategory.NEUTRAL —— 十八烛全是中性效果，不会被净化。</summary>
        public const string Category = "NEUTRAL";

        private static TianfuCandle C(string id, string name, string liupai,
            string daohenKey, int color, int tizhi)
            => new TianfuCandle
            {
                Id = id, Name = name, Liupai = liupai,
                DaohenKey = daohenKey, Color = color, BodyTizhi = tizhi,
            };

        /// <summary>
        /// clinit 的 18 条，顺序即 BY_TIZHI 的插入序（LinkedHashMap）。
        /// `qi` / `zhi` / `zhou` 三条的 daohenKey 是 `dahen_` 前缀（原作第 6–8 处笔误），必须原样保留。
        /// </summary>
        public static readonly IReadOnlyList<TianfuCandle> Ordered = new[]
        {
            C("tianfu_zhu_tu",      "土烛",   "TuDao",     "daohen_tudao",      -3562969, 17),
            C("tianfu_zhu_bing",    "兵烛",   "BingDao",   "daohen_bingdao",    -6642255, 18),
            C("tianfu_zhu_bingxue", "冰雪烛", "BingXueDao","daohen_bingxuedao", -6299408, 19),
            C("tianfu_zhu_feng",    "风烛",   "FengDao",   "daohen_fengdao",    -5711680, 21),
            C("tianfu_zhu_gu",      "骨烛",   "GuDao",     "daohen_gudao",      -1515312, 22),
            C("tianfu_zhu_hun",     "魂烛",   "HunDao",    "daohen_hundao",     -9465896, 24),
            C("tianfu_zhu_jian",    "剑烛",   "JianDao",   "daohen_jiandao",    -2561808, 25),
            C("tianfu_zhu_jin",     "金烛",   "JinDao",    "daohen_jindao",      -997304, 26),
            C("tianfu_zhu_li",      "力烛",   "LiDao",     "daohen_lidao",      -5210032, 28),
            C("tianfu_zhu_mu",      "木烛",   "MuDao",     "daohen_mudao",      -9453713, 30),
            C("tianfu_zhu_qi",      "气烛",   "QiDao",     "dahen_qidao",       -2041696, 31),
            C("tianfu_zhu_xue",     "血烛",   "XueDao",    "daohen_xuedao",     -4181968, 33),
            C("tianfu_zhu_xu",      "虚烛",   "XuDao",     "daohen_xudao",      -4677416, 37),
            C("tianfu_zhu_ying",    "影烛",   "YingDao",   "daohen_yingdao",    -8753008, 39),
            C("tianfu_zhu_yue",     "月烛",   "YueDao",    "daohen_yuedao",     -1513224, 40),
            C("tianfu_zhu_zhi",     "智烛",   "ZhiDao",    "dahen_zhidao",      -9387816, 42),
            C("tianfu_zhu_zhou",    "宙烛",   "ZhouDao",   "dahen_zhoudao",     -3627954, 43),
            C("tianfu_zhu_meng",    "梦烛",   "MengDao",   "daohen_mengdao",    -4153120, 48),
        };

        /// <summary>BY_TIZHI：18 条自身 + 收尾额外 put(53 → 血烛)，故 19 键。</summary>
        public static readonly IReadOnlyDictionary<int, TianfuCandle> ByTizhi = BuildByTizhi();

        private static Dictionary<int, TianfuCandle> BuildByTizhi()
        {
            var m = new Dictionary<int, TianfuCandle>();
            foreach (var c in Ordered) m[c.BodyTizhi] = c;
            // clinit 末尾单独一条 BY_TIZHI.put(53, XUE)：血烛同时对应「血食」体质 53
            m[53] = Ordered[11];
            return m;
        }

        /// <summary>BY_ID：18 键（id 唯一，无重复覆盖）。</summary>
        public static readonly IReadOnlyDictionary<string, TianfuCandle> ByIdMap = BuildById();

        private static Dictionary<string, TianfuCandle> BuildById()
        {
            var m = new Dictionary<string, TianfuCandle>(StringComparer.Ordinal);
            foreach (var c in Ordered) m[c.Id] = c;
            return m;
        }

        /// <summary>of(int tizhi)：Map.get，未命中原生返回 null（不抛）。</summary>
        public static TianfuCandle Of(int tizhi)
            => ByTizhi.TryGetValue(tizhi, out var c) ? c : null;

        /// <summary>byId(String)：Map.get，未命中返回 null。</summary>
        public static TianfuCandle ById(string id)
        {
            if (id == null) return null;
            return ByIdMap.TryGetValue(id, out var c) ? c : null;
        }

        /// <summary>all()：直接返回 BY_TIZHI（19 项）。</summary>
        public static IReadOnlyDictionary<int, TianfuCandle> All() => ByTizhi;

        /// <summary>count()：返回 **BY_ID.size()** = 18，不是 BY_TIZHI 的 19。</summary>
        public static int Count() => ByIdMap.Count;
    }

    // ============================================================
    // TianfuOriginBonus —— 出身加分的消费口（源：net.guzhenren.tianfu.v2.TianfuOriginBonus，2,552 B）
    // 只做两件事：炼蛊进度加成（区域+出身）与元石加成（仅出身），且都必须 confirmed。
    // ============================================================
    public interface IOriginSnapshot
    {
        bool Confirmed { get; }
        TianfuOriginRef Origin { get; }
    }

    public static class TianfuOriginBonus
    {
        /// <summary>
        /// liangu（94 B）：snapshot 为空或未确认 → 0；origin 为空 → 0；
        /// 否则 region.lianguBonus + background.lianguBonus（任一查不到按 0 计，不抛）。
        /// regionId 为 null 时查表用 `"常量".equals(null)` 语义 → 恒 false → 0 贡献。
        /// </summary>
        public static double Liangu(IOriginSnapshot snap)
        {
            if (snap == null || !snap.Confirmed) return 0.0;
            var o = snap.Origin;
            if (o == null) return 0.0;
            double acc = 0.0;
            var r = TianfuOriginTable.RegionById(o.RegionId);
            if (r != null) acc += r.LianguBonus;
            var b = TianfuOriginTable.BackgroundById(o.BackgroundId);
            if (b != null) acc += b.LianguBonus;
            return acc;
        }

        /// <summary>
        /// yuanshi（52 B）：snapshot 为空或未确认 → 0；origin 为空**或 backgroundId 为空** → 0；
        /// background 查不到 → 0；否则 background.yuanshiBonus。
        /// 注意与 liangu 的差别：这里 backgroundId 为 null 就提前 return，不做任何累加。
        /// </summary>
        public static double Yuanshi(IOriginSnapshot snap)
        {
            if (snap == null || !snap.Confirmed) return 0.0;
            var o = snap.Origin;
            if (o == null || o.BackgroundId == null) return 0.0;
            var b = TianfuOriginTable.BackgroundById(o.BackgroundId);
            return b == null ? 0.0 : b.YuanshiBonus;
        }
    }
}
