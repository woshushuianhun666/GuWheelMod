using System;
using System.Collections.Generic;

namespace Baishishu.Tianfu
{
    // ============================================================
    // TianfuOriginTable —— 出身表（源：net.guzhenren.tianfu.v2.TianfuOriginTable，6,138 B）
    // 5 区域（cost 全 0）+ 11 背景（cost −3..2）+ 44 项中州道痕（各 30.0）
    // 只复刻「查名」与「数据」两侧；加分逻辑在 TianfuOriginBonus（未复刻）
    // ============================================================
    public sealed class OriginFx
    {
        public string Op = "";
        public double Value;
        public OriginFx(string op, double value) { Op = op; Value = value; }
    }

    public sealed class OriginRegion
    {
        public string Id = "";
        public string Name = "";
        public int Cost;
        public Dictionary<string, double> Daohen = new(StringComparer.Ordinal);
        public double LianguBonus;
    }

    public sealed class OriginBackground
    {
        public string Id = "";
        public string Name = "";
        public int Cost;
        public double LuckCapBonus;
        public double LianguBonus;
        public double YuanshiBonus;
        public List<OriginFx> Fx = new();
        public string Desc = "";
    }

    public static class TianfuOriginTable
    {
        /// <summary>CENTRAL_DAOHEN：44 项，全部 30.0（中州专属，含 jindao2 / yundao2 两个带 2 的后缀）。</summary>
        public static readonly IReadOnlyDictionary<string, double> CentralDaohEn = BuildCentral();

        private static Dictionary<string, double> BuildCentral()
        {
            var keys = new[]
            {
                "dahen_liandao", "dahen_nudao", "dahen_qidao", "dahen_rendao", "dahen_tiandao",
                "dahen_xingdao", "dahen_zhendao", "dahen_zhidao", "dahen_zhoudao", "daohen_andao",
                "daohen_bianhuadao", "daohen_bingdao", "daohen_bingxuedao", "daohen_dandao",
                "daohen_daodao", "daohen_dudao", "daohen_fengdao", "daohen_guangdao", "daohen_gudao",
                "daohen_huadao", "daohen_huandao", "daohen_hundao", "daohen_jiandao", "daohen_jindao",
                "daohen_jindao2", "daohen_leidao", "daohen_lidao", "daohen_lvdao", "daohen_mengdao",
                "daohen_mudao", "daohen_shidao", "daohen_shuidao", "daohen_toudao", "daohen_tudao",
                "daohen_xindao", "daohen_xudao", "daohen_xuedao", "daohen_yandao", "daohen_yindao",
                "daohen_yingdao", "daohen_yudao", "daohen_yuedao", "daohen_yundao", "daohen_yundao2",
            };
            var m = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var k in keys) m[k] = 30.0;
            return m;
        }

        private static OriginRegion R(string id, string name, string daohKey, double liangu)
        {
            var r = new OriginRegion { Id = id, Name = name, Cost = 0, LianguBonus = liangu };
            if (daohKey != null) r.Daohen[daohKey] = 200.0;
            return r;
        }

        /// <summary>REGIONS（clinit 5 条，cost 恒 0）：北原/南疆/西漠/东海 各送 1 项道痕 +200，中州送 44 项各 +30。</summary>
        public static readonly IReadOnlyList<OriginRegion> Regions = new[]
        {
            R("beiyuan", "北原", "daohen_lidao", 0.0),
            R("nanjiang", "南疆", "daohen_dudao", 0.1),
            R("ximo", "西漠", "daohen_jindao", 0.0),
            R("donghai", "东海", "daohen_shuidao", 0.0),
            new OriginRegion { Id = "zhongzhou", Name = "中州", Cost = 0, LianguBonus = 0.0,
                               Daohen = new Dictionary<string, double>(CentralDaohEn, StringComparer.Ordinal) },
        };

        private static OriginBackground B(string id, string name, int cost, double luck,
            double liangu, double yuanshi, OriginFx[] fx, string desc)
            => new OriginBackground { Id = id, Name = name, Cost = cost, LuckCapBonus = luck,
                                      LianguBonus = liangu, YuanshiBonus = yuanshi,
                                      Fx = new List<OriginFx>(fx ?? Array.Empty<OriginFx>()), Desc = desc };

        /// <summary>BACKGROUNDS（clinit 11 条，cost −3..2，顺序即数组下标）。</summary>
        public static readonly IReadOnlyList<OriginBackground> Backgrounds = new[]
        {
            B("foundling", "弃婴", -3, -0.3, 0.0, 0.0,
                new[] { new OriginFx("CRIT_DAMAGE", 0.3) }, "气运上限 −30%\n暴击伤害 +30%\n无人认领，命硬"),
            B("orphan", "亡族遗孤", -2, -0.2, 0.0, 0.0,
                new[] { new OriginFx("DAOHEN_ALL", 150.0) }, "气运上限 −20%\n44 项非汇总道痕各 +150\n血债在后，道在前"),
            B("clan", "家族子弟", -1, -0.1, 0.0, 0.2, null, "气运上限 −10%\n确认时元石 +20%\n家里给本钱，也给你枷锁"),
            B("branch", "世家旁支", 0, -0.05, 0.08, 0.0, null, "气运上限 −5%\n炼蛊进度 +8%\n沾着姓，进不了堂"),
            B("wanderer", "散修", 1, 0.15, 0.1, 0.0, null, "气运上限 +15%\n炼蛊进度 +10%\n无门无派，天地皆路"),
            B("merchant", "商贾", 1, 0.1, 0.0, 0.15, null, "气运上限 +10%\n确认时元石 +15%\n本钱是算盘打出来的"),
            B("hunter", "猎户", 1, 0.0, 0.0, 0.0,
                new[] { new OriginFx("CRIT_CHANCE", 0.06), new OriginFx("DODGE", 0.04) },
                "暴击率 +6%\n闪避 +4%\n山里长大，知道要害在哪"),
            B("apprentice", "蛊师学徒", 2, 0.0, 0.2, 0.0,
                new[] { new OriginFx("GU_CD", 0.15) }, "炼蛊进度 +20%\n蛊冷却时长 −13%\n师父领进门"),
            B("herbalist", "药童", 2, 0.0, 0.0, 0.0,
                new[] { new OriginFx("REGEN_HP_5S", 0.02), new OriginFx("XIULIAN", 0.1) },
                "每 5 秒回复 2% 生命\n修炼效率 +10%\n药炉边的日子不白过"),
            B("tribal", "部族勇士", 2, 0.0, 0.0, 0.0,
                new[] { new OriginFx("HEALTH_MULT", 0.1), new OriginFx("KNOCKBACK_FLAT", 0.2) },
                "生命上限 +10%\n击退抗性 +0.2\n先挨打，再还手"),
            B("scholar", "书痴", 2, 0.0, 0.05, 0.0,
                new[] { new OriginFx("XIULIAN", 0.15), new OriginFx("BREAKTHROUGH", 0.1) },
                "修炼效率 +15%\n突破成功率 +10%\n炼蛊进度 +5%\n纸上也有道"),
        };

        /// <summary>Stream.filter(id::equals).map(name::get).findFirst().orElse("") 的等价：找不到给空串，不是 null。</summary>
        public static string RegionName(string id)
        {
            if (id == null) return "";
            foreach (var r in Regions) if (r.Id == id) return r.Name ?? "";
            return "";
        }

        public static string BackgroundName(string id)
        {
            if (id == null) return "";
            foreach (var b in Backgrounds) if (b.Id == id) return b.Name ?? "";
            return "";
        }

        public static OriginRegion RegionById(string id)
        {
            if (id == null) return null;
            foreach (var r in Regions) if (r.Id == id) return r;
            return null;
        }

        public static OriginBackground BackgroundById(string id)
        {
            if (id == null) return null;
            foreach (var b in Backgrounds) if (b.Id == id) return b;
            return null;
        }
    }

    // ============================================================
    // TianfuDestinyTimeline —— 命格过场运镜曲线（源：TianfuDestinyTimeline，3,892 B；$Frame 3,067 B）
    // 全程 3.2 秒，按 t∈[0,1] 分四段（0.18 / 0.42 / 0.76）插值 12 个浮点通道
    // ============================================================
    public sealed class TianfuDestinyFrame
    {
        public float Progress;
        public float VignetteAlpha;
        public float ScrollReveal;
        public float TitleScale;
        public float TitleAlpha;
        public float FlashAlpha;
        public float RingRadius;
        public float RingAlpha;
        public float SubtitleAlpha;
        public float SealAlpha;
        public float VeilStrength;
        public float VeilFlash;
    }

    public static class TianfuDestinyTimeline
    {
        /// <summary>DURATION_SECONDS = 3.2（ConstantValue: double）。</summary>
        public const double DurationSeconds = 3.2;

        /// <summary>PREVIEW_FALLBACK_SUBTITLE：预览态没有命格时的兜底文案。</summary>
        public const string PreviewFallbackSubtitle = "逆天争命 · 南疆散修 · 断岳剑心体";

        /// <summary>命格已定：四段都没拼出任何非空段时的兜底。</summary>
        public const string SettledSubtitle = "此世命格已定";

        /// <summary>段分隔符：空格 + U+00B7 + 空格。</summary>
        public const string Separator = " \u00B7 ";

        /// <summary>超长截断阈值（按码点计），超过 48 就取前 47 码点 + 一个省略号。</summary>
        public const int MaxCodePoints = 48;
        public const int TruncateTo = 47;

        /// <summary>clean（14 B）：null → ""，否则 strip()。</summary>
        public static string Clean(string s) => s == null ? "" : JavaStrip(s);

        /// <summary>
        /// Java String.strip()：按 Character.isWhitespace 判定，注意 U+3000 全角空格
        /// 在 Java 里**不是** whitespace（属 space char），C# 的 Trim() 会误删 → 必须自实现。
        /// </summary>
        public static string JavaStrip(string s)
        {
            int i = 0, j = s.Length;
            while (i < j && IsJavaWhitespace(s[i])) i++;
            while (j > i && IsJavaWhitespace(s[j - 1])) j--;
            return s.Substring(i, j - i);
        }

        private static bool IsJavaWhitespace(char c)
        {
            if (c == '\t' || c == '\n' || c == '\u000B' || c == '\f' || c == '\r') return true;
            if (c >= '\u001C' && c <= '\u001F') return true;
            switch (char.GetUnicodeCategory(c))
            {
                case System.Globalization.UnicodeCategory.SpaceSeparator:
                case System.Globalization.UnicodeCategory.LineSeparator:
                case System.Globalization.UnicodeCategory.ParagraphSeparator:
                    // Java 把这几类里除 U+00A0 / U+2007 / U+202F 之外的都算 whitespace
                    if (c == '\u00A0' || c == '\u2007' || c == '\u202F') return false;
                    return true;
            }
            return false;
        }

        /// <summary>
        /// formatSubtitle（155 B）：
        /// parts = [clean(a), clean(b) + clean(c), clean(d)]；剔空 → join(" · ")；
        /// 空列表给「此世命格已定」；码点 &gt; 48 取前 47 码点 + 「…」。
        /// </summary>
        public static string FormatSubtitle(string a, string b, string c, string d)
        {
            var raw = new[]
            {
                Clean(a),
                Clean(b) + Clean(c),
                Clean(d),
            };
            var parts = new List<string>();
            foreach (var p in raw) if (!IsBlank(p)) parts.Add(p);
            string s = parts.Count == 0 ? SettledSubtitle : string.Join(Separator, parts);
            if (CodePointCount(s) > MaxCodePoints)
                s = SubstringByCodePoint(s, TruncateTo) + "\u2026";
            return s;
        }

        /// <summary>Java String.isBlank()：全为 whitespace 即空，"" 也算空。</summary>
        public static bool IsBlank(string s)
        {
            if (s == null) return true;
            for (int i = 0; i < s.Length; i++) if (!IsJavaWhitespace(s[i])) return false;
            return true;
        }

        /// <summary>C# string 是 UTF-16；Java 的 codePointCount 要按代理对折算。</summary>
        public static int CodePointCount(string s)
        {
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
                n++;
            }
            return n;
        }

        public static string SubstringByCodePoint(string s, int count)
        {
            int n = 0, i = 0;
            while (i < s.Length && n < count)
            {
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i += 2;
                else i++;
                n++;
            }
            return s.Substring(0, i);
        }

        /// <summary>clamp（21 B）：NaN → 0.0；其余 max(0, min(1, x))。</summary>
        public static float Clamp(float x)
        {
            if (float.IsNaN(x)) return 0f;
            return Math.Max(0f, Math.Min(1f, x));
        }

        /// <summary>smooth（16 B）：k = clamp(x)；k * (3 - 2k)。</summary>
        public static float Smooth(float x)
        {
            float k = Clamp(x);
            return k * (3f - 2f * k);
        }

        /// <summary>
        /// sample（379 B）四段曲线。注意各段**只写自己涉及的槽**，未写的保留上一段/初始值：
        /// 初始 (p, 0, 0, 1.0, 0, 0, 0, 0, 0, 0, 0, 0)，所以第三、四段 titleScale 回到 1.0、
        /// flashAlpha/ringAlpha/veilFlash 恒 0。
        /// </summary>
        public static TianfuDestinyFrame Sample(float t)
        {
            float p = Clamp(t);
            float s2 = 0f, s3 = 0f, s4 = 1f, s5 = 0f, s6 = 0f;
            float s7 = 0f, s8 = 0f, s9 = 0f, s10 = 0f, s11 = 0f, s12 = 0f;

            if (p < 0.18f)
            {
                float k = p / 0.18f;
                s2 = 0.58f * Smooth(k);
                s3 = 1f - (float)Math.Pow(1f - k, 3.0);
                s4 = 1.65f;
                s11 = 0.35f * Smooth(k);
            }
            else if (p < 0.42f)
            {
                float k = (p - 0.18f) / 0.24f;
                s2 = 0.58f + 0.14f * Smooth(k);
                s3 = 1f;
                float back = 1f + 2.70158f * (float)Math.Pow(k - 1f, 3.0)
                                + 1.70158f * (float)Math.Pow(k - 1f, 2.0);
                s4 = Math.Max(0.97f, 1.65f - 0.65f * back);
                s5 = Smooth(k * 2f);
                float inner = Smooth(k / 0.08f) - Smooth((1f - k) / 0.5f);
                s6 = 0.26f * inner;
                s12 = 0.45f * inner;
                s7 = k;
                s8 = 0.85f * (1f - Smooth(k));
                s11 = 0.35f + 0.55f * Smooth(k);
            }
            else if (p < 0.76f)
            {
                s2 = 0.72f;
                s3 = 1f;
                s5 = 1f;
                s7 = 1f;
                s9 = Smooth((p - 0.42f) / 0.12f);
                s10 = Smooth((p - 0.5f) / 0.12f);
                s11 = 0.9f - 0.25f * Smooth((p - 0.59f) / 0.17f);
            }
            else
            {
                float k = 1f - Smooth((p - 0.76f) / 0.24f);
                s2 = 0.72f * k;
                s3 = k;
                s5 = k;
                s9 = k;
                s10 = k;
                s11 = 0.65f * k;
                s7 = 1f;
            }

            return new TianfuDestinyFrame
            {
                Progress = p,
                VignetteAlpha = s2,
                ScrollReveal = s3,
                TitleScale = s4,
                TitleAlpha = s5,
                FlashAlpha = s6,
                RingRadius = s7,
                RingAlpha = s8,
                SubtitleAlpha = s9,
                SealAlpha = s10,
                VeilStrength = s11,
                VeilFlash = s12,
            };
        }
    }

    // ============================================================
    // TianfuDestinySummary —— 命格副标题拼装（源：TianfuDestinySummary，5,699 B / 5 方法）
    // ============================================================
    public static class TianfuDestinySummary
    {
        /// <summary>
        /// subtitle（325 B）。原方法从 TianfuV2Store / TianfuData / TianfuPool / TianfuTalents
        /// 各取一段；这里把外部读数抽成参数，逻辑逐条对齐：
        /// 1) regionName / backgroundName：快照 origin 为空时**直接给空串**，不查表；
        /// 2) 遍历 purchased：kind∈{BODY,SIJUE} 覆盖 body；isAptitudeTier 覆盖 tier（后写胜）；
        /// 3) 第四参数用 body，body 为空才用 tier；
        /// 4) preview 且（难度&lt;0 或 副标题=此世命格已定 且 body、tier 皆空）→ 返回兜底文案。
        /// </summary>
        public static string Subtitle(
            bool preview,
            int difficultyIndex,
            TianfuOriginRef origin,
            IReadOnlyList<string> purchased,
            Func<string, PoolSpec> poolById,
            Func<string, string> talentName,
            Func<string, bool> isAptitudeTier)
        {
            var opt = TianfuDifficulty.ByIndex(difficultyIndex);

            string regionName = origin == null ? "" : TianfuOriginTable.RegionName(origin.RegionId);
            string bgName = origin == null ? "" : TianfuOriginTable.BackgroundName(origin.BackgroundId);

            string body = "";
            string tier = "";
            if (purchased != null)
            {
                foreach (var id in purchased)
                {
                    if (id == null) continue;
                    var spec = poolById != null ? poolById(id) : null;
                    if (spec != null && (spec.Kind == PoolKind.BODY || spec.Kind == PoolKind.SIJUE))
                        body = spec.Name ?? "";
                    if (isAptitudeTier != null && isAptitudeTier(id))
                    {
                        var n = talentName != null ? talentName(id) : null;
                        if (n != null) tier = n;
                    }
                }
            }

            string diffName = opt == null ? "" : (opt.Name ?? "");
            string sub = TianfuDestinyTimeline.FormatSubtitle(
                diffName, regionName, bgName, body.Length == 0 ? tier : body);

            if (preview &&
                (difficultyIndex < 0 ||
                 (sub == TianfuDestinyTimeline.SettledSubtitle && body.Length == 0 && tier.Length == 0)))
                return TianfuDestinyTimeline.PreviewFallbackSubtitle;

            return sub;
        }
    }

    /// <summary>TianfuSelection$Origin 的两个键（原为 record(String regionId, String backgroundId, ...)）。</summary>
    public sealed class TianfuOriginRef
    {
        public string RegionId = "";
        public string BackgroundId = "";
        public TianfuOriginRef(string regionId, string backgroundId)
        {
            RegionId = regionId;
            BackgroundId = backgroundId;
        }
    }
}
