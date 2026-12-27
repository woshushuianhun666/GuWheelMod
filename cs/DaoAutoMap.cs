// 道属自动映射（2026-11-27 用户需求：启动游戏时为**所有**模组卡牌自动建映射）。
//
// 关键设计：
//   · 不再依赖预生成的 dao-map.json —— 运行时遍历 ModelDb.AllCards（含本体 + 全部模组卡），
//     用卡牌当前的本地化标题与描述现场判定，装什么卡就判什么卡。
//   · 判定顺序（用户明确）：① 实际效果 → ② 卡名关键词 → ③ 拼音首字母逐位兜底
//   · 预生成的 dao-map.json 仍保留为「覆盖层」：其中 overrides 优先级最高，便于手工纠正；
//     cards 只在运行时判定失败时兜底（兼容取不到描述的场景）。
//   · 全程 try/catch，单张卡失败不影响其他卡，绝不阻断启动。
//
// 触发时机：ModInitializer 里调 AutoRegister.Start()，它在 ModelDb.Init 之后才真正跑
// （ModelDb.AllCards 需要初始化完成），故用「首帧 + 懒建」双保险。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>运行时自动为全部卡牌建立「卡 → 道」映射。</summary>
internal static class DaoAutoMap
{
    private static bool _built;
    private static int _attempts;

    /// <summary>已建好的映射（Entry/类名 → 道）。</summary>
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>命中方式统计。</summary>
    internal static readonly Dictionary<string, int> Stats = new(StringComparer.OrdinalIgnoreCase);

    internal static bool Built => _built;
    internal static int Count => Map.Count;

    /// <summary>查询；未建表时先懒建。</summary>
    internal static string? Lookup(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        EnsureBuilt();
        return Map.TryGetValue(key!, out string? v) ? v : null;
    }

    /// <summary>
    /// ★只读查询（2026-11-29 第19轮）：**绝不触发建表**，表没建好就返回 null。
    ///
    /// 为什么必须有这一条：
    ///   `GuDaoHen.SchoolOf` 是本模组最热的函数（伤害/格挡/道痕加成/奇门落宫/卡面显示全在用），
    ///   它原来调的是上面的 `Lookup`，而 `Lookup` 会 `EnsureBuilt()`。
    ///   偏偏 `Build()` 内部要读每张卡的 `Description` → 进 `CardModel.GetDescriptionForPile`
    ///   → 第16轮的卡面道属补丁 → 又回到 `SchoolOf` → 又 `EnsureBuilt()`。
    ///   第18轮加的 `_building` 闸门只是让内层"直接返回"，把无限递归压成了"建表期间判不出道属"，
    ///   但**每次卡面刷新仍会重走这条链**，属于治标。
    ///   现在 `SchoolOf` 改调本方法：建表期间读到的是"空表 → null"，链路第一跳就断掉，
    ///   连 `EnsureBuilt` 都不会被碰一下，从结构上消除递归，而不是靠重入计数兜。
    /// </summary>
    internal static string? Peek(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (!_built) return null;
        return Map.TryGetValue(key!, out string? v) ? v : null;
    }

    /// <summary>
    /// 判断模型库是否已就绪。
    /// ⚠ 关键：`ModelDb.AllCards` 是**记忆化缓存**（`_allCards ??= ...`），而 `ModelDb.Init` 只往字典里填内容、
    /// **不会清空该缓存**。若在 Init 之前读取，空结果会被永久缓存，后续再读永远为空。
    /// 所以必须先确认 Init 已跑（用一张必存在的本体卡探测），再碰 AllCards。
    /// </summary>
    private static bool ModelDbReady()
    {
        try
        {
            // 用共享卡池探测：Init 完成后池子里必有内容；未完成时为空或抛异常。
            foreach (var pool in ModelDb.AllSharedCardPools)
            {
                if (pool is null) continue;
                foreach (var c in pool.AllCards)
                {
                    if (c is not null) return true;
                }
            }
        }
        catch { }
        return false;
    }

    /// <summary>尝试建表；ModelDb 未就绪时静默返回，下次再试。</summary>
    ///
    /// ★★2026-11-29 第18轮修死循环（游戏「程序未响应」的真因，务必保留 `_building` 闸门）：
    ///   Build() 里取 `card.Description`（SafeDesc）会走进 `CardModel.GetDescriptionForPile`，
    ///   而第16轮新增的卡面道属补丁 **GuDaoHenCardLabelPatch** 在该方法上挂 Postfix，
    ///   它调 `GuDaoHen.SchoolOf` → `DaoAutoMap.Lookup` → `EnsureBuilt`。
    ///   此时 `_built` 还是 false（Build 未返回）⇒ 又进一次 Build ⇒ 无限递归。
    ///   旧代码只有 `_attempts++ > 600` 在兜，所以日志里「自动道属建表完成」被刷了 457 次、
    ///   Stats 计数线性叠加（效果 586 → 99888），主线程被占死 ⇒ 未响应。
    ///   现在加 `_building`：建表期间任何重入一律直接返回，取不到道属就按"判不出"处理。
    private static bool _building;

    /// <summary>
    /// ★★2026-11-29 第44轮：**建表总开关（用户要求"先把这个建表功能代码单独剔除试试"）**。
    /// 置 false 后：不读 ModelDb.AllCards、不建道属映射表。
    /// 影响面（均安全降级，不崩溃）：
    ///   · 道痕加成失效（SchoolOf 返回 null ⇒ 倍率按 1 倍，不叠加）
    ///   · 卡面「道属·X道」标签不显示
    ///   · 《道痕谱》面板统计为 0
    /// 依据：第43轮日志确认卡死点在 `EnsureBuilt` 内、`卡→道 映射载入 744 条` 之后，
    /// 即 `ModelDbReady()` / `ModelDb.AllCards` 这一步（探针已进树、第1帧已跑，随后即断）。
    /// </summary>
    internal const bool EnableAutoBuild = false;

    internal static void EnsureBuilt()
    {
        if (!EnableAutoBuild) return;               // ★总开关：本实验彻底剔除建表
        if (_built) return;
        if (_building) return;                      // ★重入闸：正在建表，绝不递归
        if (!DaoMap.Instance.Enabled) return;      // 用户关闭了映射表
        if (_attempts++ > 600) return;             // 防无限重试（首帧探测，最多约 10 秒）

        _building = true;
        try
        {
            if (!ModelDbReady()) return;            // 关键：未就绪绝不碰 AllCards，避免污染缓存

            var all = ModelDb.AllCards;             // 含本体与全部模组卡牌
            if (all is null) return;
            var list = new List<CardModel>();
            foreach (var c in all) { if (c is not null) list.Add(c); }
            if (list.Count == 0) return;

            // ★★2026-11-29 第42轮：**改成分帧增量建表**。
            //   原来 `Build(list)` 在首帧一次跑完 2064 张卡（每张要正则匹配 40 条规则 +
            //   取描述/标题可能触发本地化），实测足以让主线程长时间无响应，
            //   日志停在 `[道痕] 卡→道 映射载入` 之后、`自动道属建表完成` 之前。
            //   现在：一次只处理 Step（默认 128）张，余下的交给 DaoAutoMapProbe 下一帧继续，
            //   主线程每帧只花很小一段 ⇒ 主菜单能正常渲染出来。
            if (_queue is null)
            {
                _queue = list;
                _cursor = 0;
                Map.Clear();
                Stats.Clear();
                _preset ??= DaoMap.Instance;
                GD.Print("[道痕] 开始分帧建表，共 " + list.Count + " 张");
                _sw = System.Diagnostics.Stopwatch.StartNew();
            }

            StepBuild(StepPerFrame);

            if (_cursor >= _queue.Count)
            {
                _built = true;
                _queue = null;
                GD.Print("[道痕] 自动道属建表完成：" + Map.Count + " 张（效果 " +
                         Stat("effect") + " / 卡名 " + Stat("name") + " / 拼音 " + Stat("pinyin") +
                         " / 未归类 " + Stat("none") + "）" +
                         (_sw is not null ? "，总耗时 " + _sw.ElapsedMilliseconds + "ms" : ""));
            }
        }
        catch (Exception e)
        {
            if (_attempts <= 3) GD.Print("[道痕] 自动建表等待中: " + e.Message);
        }
        finally { _building = false; }              // ★必须释放，否则建表永久卡住
    }

    /// <summary>分帧建表的待处理队列与游标（第42轮新增）。</summary>
    private static List<CardModel>? _queue;
    private static int _cursor;
    private static DaoMap? _preset;
    private static System.Diagnostics.Stopwatch? _sw;
    /// <summary>每帧处理多少张。128 ≈ 几毫秒，肉眼无感。</summary>
    private const int StepPerFrame = 128;
    /// <summary>是否已开始分帧建表（探针据此重置等待计数）。</summary>
    internal static bool BuildStarted => _queue is not null;
    /// <summary>本轮已处理张数（超时诊断用）。</summary>
    internal static int ProcessedCount => _cursor;

    /// <summary>从游标处继续处理至多 count 张，处理完不重置游标。</summary>
    private static void StepBuild(int count)
    {
        if (_queue is null) return;
        int end = Math.Min(_cursor + count, _queue.Count);
        for (; _cursor < end; _cursor++)
        {
            BuildOne(_queue[_cursor]);
        }
    }

    private static void BuildOne(CardModel card)
    {
        var preset = _preset ??= DaoMap.Instance;   // 预生成表（含 overrides）

        {
            try
            {
                string entry = SafeEntry(card);
                string type = card.GetType().Name;
                string title = SafeTitle(card);
                string desc = SafeDesc(card);

                // 0) 手工覆盖优先级最高
                string? dao = preset.OverrideOf(entry) ?? preset.OverrideOf(type);

                // 1) 按实际效果
                string method = "effect";
                if (dao is null) { dao = ByEffect(desc); }

                // 2) 按卡名关键词
                if (dao is null) { method = "name"; dao = ByName(title); }

                // 3) 拼音首字母逐位兜底
                if (dao is null) { method = "pinyin"; dao = DaoMap.ByPinyin(title); }

                // 4) 预生成表兜底（运行时取不到描述时，例如某些模组卡）
                if (dao is null)
                {
                    dao = preset.PresetOf(entry) ?? preset.PresetOf(type);
                    method = "preset";
                }

                // 5) 拟声卡兜底：啾叽 / 哇啾叽 这类拟声词凑不出汉字拼音，
                //    用户 2026-11-27 指定归入「音道」（声音之属）。
                if (dao is null && IsOnomatopoeia(title))
                {
                    dao = "音道";
                    method = "onomatopoeia";
                }

                // 6) 最终兜底：以上全部判不出，统一归入「人道」
                //    （用户 2026-11-27 明确：实在归不了类的用人道兜底，不再有未归类）。
                if (dao is null)
                {
                    dao = "人道";
                    method = "fallback";
                }

                Map[entry] = dao;
                if (!string.Equals(entry, type, StringComparison.OrdinalIgnoreCase)) Map[type] = dao;
                Inc(method);
            }
            catch { Inc("none"); }
        }
    }

    private static int Stat(string k) => Stats.TryGetValue(k, out int v) ? v : 0;
    private static void Inc(string k) { Stats[k] = Stat(k) + 1; }

    // ===== 效果判定（与 gen-dao-map.ps1 的 EffectRules 保持一致） =====
    private static readonly (string Pattern, string Dao)[] EffectRules =
    {
        ("中毒|PoisonPower",            "毒道"),
        ("灼烧|燃烧|Burning",            "炎道"),
        ("火焰|地狱|狱火",               "炎道"),
        ("冰|霜|冻|寒|Frost",            "冰雪道"),
        ("暴雪|冰雹",                    "冰雪道"),
        ("闪电|雷电|Lightning",          "雷道"),
        ("集中|充能球",                  "雷道"),
        ("出血|流血|Blood",              "血道"),
        ("亡灵|尸|骨|Osty",              "骨道"),
        ("灵魂|魂|幽|灵体|湮灭|消亡",     "魂道"),
        ("诅咒|恶咒",                    "魂道"),
        ("星|月|辰|群星|黑洞",            "星道"),
        ("风|旋",                        "风道"),
        ("水|潮|波|炼制药水",             "水道"),
        ("土|(?<!元)石|岩|沙尘|钙化",  "土道"),
        ("木|藤|根|植物|种|治愈|再生",     "木道"),
        ("金属|铁|钢|刃|刀扇|小刀|飞刀",   "金道"),
        ("铁壁|壁垒|外壳|硬化",           "金道"),
        ("入梦|梦|幻象|夜魇",             "梦道"),
        ("智慧|洞察|学习|分析|推算",       "智道"),
        ("易伤|脆弱|虚弱",                "律道"),
        ("时间|沙漏",                     "宙道"),
        ("传送|虚空|位面|领域",            "宇道"),
        ("箭|弓|矛|枪|斧|锤|炮",          "兵道"),
        ("剑|斩|劈|刺",                   "剑道"),
        ("音符|声|歌|唱|鸣|乐|曲",        "音道"),
        ("画|绘|墨",                      "画道"),
        ("药水|药剂|炼金",                "丹道"),
        ("熔炉|锻造",                     "炼道"),
        ("进食|吞噬|食用",                "食道"),
        ("召唤|爪牙|仆从|指挥|统御|领袖",  "奴道"),
        ("力量|Strength",                "力道"),
        ("猛击|重击|践踏|碾压|狂暴|激怒",  "力道"),
        ("信仰|祈祷|祷|圣光|神圣",        "信道"),
        ("幸运|运气|随机",                "运道"),
        ("阵法|符|印记",                  "阵道"),
        ("阴阳|太极",                     "阴阳道"),
        ("民心|人望|众人",                "人道"),
        ("天罚|神|圣|审判",               "天道"),
        ("瘟疫|传染",                     "毒道"),
        // 杀道（用户 2026-11-27 新增）：处决、必杀、斩杀类效果
        ("处决|斩杀|必杀|致死|秒杀",       "杀道"),
        ("对生命值最低|直接消灭|立即死亡",  "杀道"),
    };

    /// <summary>
    /// ★★2026-11-29 第42轮：**正则预编译缓存**。
    /// 事故：`Regex.IsMatch(desc, pat)` 未给 RegexOptions.Compiled 时，.NET 仍会走
    /// 内部缓存（默认 Regex.CacheSize=15，且按 pattern 字符串做键）。但我们的 EffectRules
    /// 有 40 条 pattern，**超出 15 的缓存容量** ⇒ 后半数规则每次都重新解析正则。
    /// 2064 张卡 × 40 条循环，反复顶掉缓存 ⇒ 建表阶段 CPU 长时间占满主线程，
    /// 表现为「启动无响应」（日志停在 `[道痕] 卡→道 映射载入` 之后，
    /// `自动道属建表完成` 迟迟打不出来）。
    /// 修法：启动时把 40 条 pattern 全部编译成 Regex 实例并缓存，之后只做 IsMatch。
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex?[] EffectRegex =
        BuildEffectRegex();

    private static System.Text.RegularExpressions.Regex?[] BuildEffectRegex()
    {
        var arr = new System.Text.RegularExpressions.Regex?[EffectRules.Length];
        for (int i = 0; i < EffectRules.Length; i++)
        {
            try
            {
                arr[i] = new System.Text.RegularExpressions.Regex(
                    EffectRules[i].Pattern,
                    System.Text.RegularExpressions.RegexOptions.Compiled
                    | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            }
            catch { arr[i] = null; }   // 单条写错不影响其它规则
        }
        return arr;
    }

    private static string? ByEffect(string desc)
    {
        if (string.IsNullOrWhiteSpace(desc)) return null;
        for (int i = 0; i < EffectRules.Length; i++)
        {
            try
            {
                var re = EffectRegex[i];
                if (re is not null && re.IsMatch(desc)) return EffectRules[i].Dao;
            }
            catch { }
        }
        return null;
    }

    // ===== 卡名关键词（与脚本 NameRules 一致） =====
    private static readonly (string Dao, string[] Keys)[] NameRules =
    {
        ("炎道",   new[]{"火","炎","灼","燃","焰","焚","熔","爆"}),
        ("冰雪道", new[]{"冰","霜","寒","冻","雪"}),
        ("雷道",   new[]{"雷","电","闪"}),
        ("毒道",   new[]{"毒","疫","酸"}),
        ("血道",   new[]{"血","献祭","伤口"}),
        ("骨道",   new[]{"骨","骸","亡灵","尸"}),
        ("魂道",   new[]{"魂","鬼","幽","魄"}),
        ("金道",   new[]{"金","铁","钢","刃","金属"}),
        ("木道",   new[]{"木","藤","草","花","树"}),
        ("水道",   new[]{"水","波","浪","潮","泉","流"}),
        ("土道",   new[]{"土","石","岩","砂","尘"}),
        ("风道",   new[]{"风","旋"}),
        ("剑道",   new[]{"剑","斩","劈","刺"}),
        ("兵道",   new[]{"箭","弓","矛","枪","刀","斧","锤","武装","武器","军"}),
        ("音道",   new[]{"音","声","歌","唱","鸣","钟","乐"}),
        ("画道",   new[]{"画","绘","墨","笔"}),
        ("丹道",   new[]{"丹","药","仙药"}),
        ("炼道",   new[]{"炼","锻","铸","炉"}),
        ("食道",   new[]{"食","吞","噬","餐","醉","酒"}),
        ("奴道",   new[]{"召唤","仆","奴","通灵","役"}),
        ("智道",   new[]{"智","谋","计","算","识","策略","学习","分析"}),
        ("梦道",   new[]{"梦","幻","魇"}),
        ("信道",   new[]{"信","誓","约","言"}),
        ("运道",   new[]{"运","机遇"}),
        ("律道",   new[]{"律","规","法则","秩序"}),
        ("宙道",   new[]{"光阴","轮回","岁月"}),
        ("宇道",   new[]{"空间","虚空","传送","位面"}),
        ("阵道",   new[]{"阵","符","印","纹"}),
        ("星道",   new[]{"星","月","辰","银河"}),
        ("人道",   new[]{"民心","人望","众"}),
        ("天道",   new[]{"神圣","天罚","审判","命运","主宰","创世"}),
        ("阴阳道", new[]{"太极","两仪"}),
        ("力道",   new[]{"拳","击","撞","猛","劲","怒","暴"}),
        ("杀道",   new[]{"杀","戮","屠","诛","殒","灭杀","处决","斩首"}),
    };

    private static string? ByName(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        foreach (var (dao, keys) in NameRules)
        {
            foreach (var k in keys)
            {
                if (title.Contains(k, StringComparison.Ordinal)) return dao;
            }
        }
        return null;
    }

    /// <summary>
    /// 拟声卡识别：卡名由「啾 / 叽 / 哇 / 咕 / 喵 / 呜」等拟声字组成（可夹空格），
    /// 这类名字凑不出有意义的流派语义，用户 2026-11-27 指定归入音道。
    /// </summary>
    private static readonly char[] OnomatopoeiaChars = { '啾', '叽', '哇', '咕', '喵', '呜', '嗡', '咚', '嘭', '啪', '哞', '嘶' };

    private static bool IsOnomatopoeia(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        int total = 0, hit = 0;
        foreach (char c in title)
        {
            if (char.IsWhiteSpace(c) || c == '·' || c == '・') continue;
            total++;
            if (Array.IndexOf(OnomatopoeiaChars, c) >= 0) hit++;
        }
        // 全部（或绝大部分）字符都是拟声字即判定
        return total > 0 && hit * 10 >= total * 8;
    }

    private static string SafeEntry(CardModel card)
    {
        try { return card.Id.Entry ?? ""; } catch { return ""; }
    }

    private static string SafeTitle(CardModel card)
    {
        try
        {
            string t = card.Title;
            if (string.IsNullOrWhiteSpace(t))
            {
                // Title 取不到时退回本地化表
                var ls = card.TitleLocString;
                if (ls is not null) t = ls.GetRawText();
            }
            return t ?? "";
        }
        catch { return ""; }
    }

    private static string SafeDesc(CardModel card)
    {
        try
        {
            var d = card.Description;
            string s = d is null ? "" : d.GetRawText();
            if (string.IsNullOrWhiteSpace(s))
            {
                // 有些卡描述需要带参数格式化才有内容，退回战利品预览
                s = card.GetDescriptionForUpgradePreview() ?? "";
            }
            return s ?? "";
        }
        catch { return ""; }
    }
}