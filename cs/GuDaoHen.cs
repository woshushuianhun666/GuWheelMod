// 道痕账本（2026-11-27 用户需求）：按 34 个「道」分别记账。
//
// 规则（用户原文）：
//   每有 100 的 X道道痕 → X道卡牌数值 +10%
//   每有 1000 道痕 → X道卡牌数值翻倍
//
// 倍率口径（本项目取值，公式写死在此处便于日后调参）：
//   倍率 = 1 + floor(道痕/100)*0.1，若道痕 >= 1000 再 ×2
//   例：500 → ×1.5；1000 → ×4.0；2000 → ×6.0（翻倍每满 1000 叠一次）
//
// 卡牌归属判定（按优先级）：
//   1. 卡牌 Id.Entry 以道名前缀开头（如 "JIN_xxx" / "金_xxx"）
//   2. 卡牌 Id.Entry / 类型名 / Id.Title 文本包含中文道名（如 "金道剑"、"炎爆"）
//   3. 卡牌类型名包含道名
//   4. 判定不出 → 视为无道属，不吃任何道痕加成（保守，不瞎给）
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>道痕流派账本（34 道，各道独立累加、互不转化）。</summary>
internal static class GuDaoHen
{
    /// <summary>34 个道，顺序与用户给定分组一致（分组仅用于展示，记账不分层）。</summary>
    /// <summary>35 个道（原 34 道 + 用户 2026-11-27 新增杀道），顺序仅用于展示。</summary>
    internal static readonly string[] Schools =
    {
        // 五行与气象
        "金道", "木道", "水道", "炎道", "土道", "气道", "风道", "雷道", "冰雪道",
        // 血肉与魂智
        "血道", "骨道", "力道", "毒道", "魂道", "智道", "梦道",
        // 天象与规理
        "阵道", "星道", "信道", "运道", "律道", "宙道", "宇道",
        // 技艺与杂学
        "炼道", "丹道", "奴道", "食道", "画道", "剑道", "兵道", "音道",
        // 至高与本源
        "人道", "天道", "阴阳道",
        // 杀伐（用户 2026-11-27 新增）
        "杀道",
        // 禁制（2026-12-02 为用户「无极搜索」豁免名单新增。原话含"禁道"，但它此前只出现在
        // 说明书文字里（"流派：禁道·律道"），不在表内 ⇒ 不注册就会静默不豁免，
        // 与历史「变化道/偷道」静默失效同构）
        "禁道",
        // ★2026-12-17 R269（豆包线）：36 → 48，补原作里存在但我方未建的 12 道。
        //   用户 51 道权威清单 + 拍板归并后确定的行；一律**追加在末尾**，
        //   不插入旧序 ⇒ GuElementType 的 0..35 序号、旧存档道名键值全部不动。
        "光道", "暗道", "影道", "云道", "月道", "刀道",
        "虚道", "幻道", "偷道", "变化道", "生死道", "成败道",
    };

    /// <summary>各路名称 → 英文前缀（卡牌 Entry 命名用）。</summary>
    internal static readonly Dictionary<string, string> Prefix = new(StringComparer.Ordinal)
    {
        ["金道"] = "JIN", ["木道"] = "MU", ["水道"] = "SHUI", ["炎道"] = "YAN", ["土道"] = "TU",
        ["气道"] = "QI", ["风道"] = "FENG", ["雷道"] = "LEI", ["冰雪道"] = "BING",
        ["血道"] = "XUE", ["骨道"] = "GU", ["力道"] = "LI", ["毒道"] = "DU",
        ["魂道"] = "HUN", ["智道"] = "ZHI", ["梦道"] = "MENG",
        ["阵道"] = "ZHEN", ["星道"] = "XING", ["信道"] = "XIN", ["运道"] = "YUN",
        ["律道"] = "LV", ["宙道"] = "ZHOU", ["宇道"] = "YU",
        ["炼道"] = "LIAN", ["丹道"] = "DAN", ["奴道"] = "NU", ["食道"] = "SHI",
        ["画道"] = "HUA", ["剑道"] = "JIAN", ["兵道"] = "BING_DAO", ["音道"] = "YIN",
        ["人道"] = "REN", ["天道"] = "TIAN", ["阴阳道"] = "YINYANG", ["杀道"] = "SHA",
        // ★R269：禁道原先一直没有前缀（全表 36 道却只有 35 条 Prefix），
        //   这是「自己写 Prefix 也匹配不到禁道」的根因，本次一并补上。
        ["禁道"] = "JINZHI",
        // ★R269 新增 12 道前缀。命名避坑：云道**不能**用 "YUN"（会与运道 "YUN" 的
        //   `YUN_` 前缀互吞，先到先得），改用 "YUNWU"；刀道用 "DAO" 时与类名规则
        //   无冲突（类名规则跳过带下划线的项，且卡类名不以此开头）。
        ["光道"] = "GUANG", ["暗道"] = "AN", ["影道"] = "YING", ["云道"] = "YUNWU",
        ["月道"] = "YUE", ["刀道"] = "DAO", ["虚道"] = "XU", ["幻道"] = "HUAN",
        ["偷道"] = "TOU", ["变化道"] = "BIANHUA", ["生死道"] = "SHENGSI", ["成败道"] = "CHENGBAI",
    };

    /// <summary>不单独结算道痕的道（只在道痕谱标注，图层数恒 0）。</summary>
    internal static readonly HashSet<string> NoOwnDaoHen = new(StringComparer.Ordinal)
    {
        "魅道", "情道", "飞行道",
    };

    /// <summary>该道是否单独结算道痕（false = 只在道痕谱标注，图层数恒 0）。</summary>
    internal static bool HasOwnDaoHen(string school) => !NoOwnDaoHen.Contains(school);

    /// <summary>道名去掉「道」字后的核心字（用于宽松匹配卡名，如「金道」→「金」）。</summary>
    internal static string Core(string school) =>
        school.EndsWith("道", StringComparison.Ordinal) ? school.Substring(0, school.Length - 1) : school;

    /// <summary>各道道痕点数。</summary>
    internal static readonly Dictionary<string, int> Book = new(StringComparer.Ordinal);

    /// <summary>体质 → 主修流派（设计文档三；十绝体映射保持原样）。</summary>
    internal static readonly Dictionary<string, string> BodySchool = new(StringComparer.Ordinal)
    {
        ["太日阳莽体"] = "宇道",
        ["古月阴荒体"] = "宙道",
        ["北冥冰魄体"] = "魂道",
        ["森海轮回体"] = "木道",
        ["炎煌雷泽体"] = "炎道",
        ["万金妙华体"] = "金道",
        ["大力真武体"] = "力道",
        ["逍遥智心体"] = "智道",
        ["厚土元央体"] = "土道",
        ["宇宙大衍体"] = "律道",
    };

    internal static int Of(string school) => Book.TryGetValue(school, out int v) ? v : 0;

    internal static int Total => Book.Values.Sum();

    internal static int Max => Book.Count == 0 ? 0 : Book.Values.Max();

    internal static void Add(string school, int n)
    {
        if (n <= 0 || string.IsNullOrEmpty(school)) return;
        // ★R525 尊者六转遗物道痕翻倍闸口：念意情翻倍智道/星道，成双入对翻倍宇道/偷道。
        n = GuZunzheSixTurnDaoHen.DoubleIfBounded(school, n);
        Book[school] = Of(school) + n;
        GuDaoHenPower.Sync(Total);
        GuEconomy.Save(); GuEconomy.Notify();
    }

    /// <summary>给所有 34 道各加 n（仙胎蛊：各 2000）。</summary>
    internal static void AddAll(int n)
    {
        foreach (var s in Schools) Book[s] = Of(s) + n;
        GuDaoHenPower.Sync(Total);
        GuEconomy.Save(); GuEconomy.Notify();
    }

    /// <summary>渡劫奖励（用户 2026-11-27）：n 点道痕全部加进**当前持有最多**的那道
    /// （一道都没有则归律道）。供角色工程空窍链跨程序集反射调用，故公开。</summary>
    public static void AddMaxSchool(int n)
    {
        if (n <= 0) return;
        string school = Book.Count == 0
            ? "律道"
            : Book.OrderByDescending(kv => kv.Value).First().Key;
        Add(school, n);
        GD.Print("[蛊界道痕] 渡劫奖励 → " + school + " +" + n + "（计入最多那道，现 " + Of(school) + "）");
    }

    internal static void Reset() { Book.Clear(); GuDaoHenPower.Sync(0); }

    internal static string Serialize() => string.Join(",", Book.OrderBy(kv => kv.Key, StringComparer.Ordinal)
        .Select(kv => kv.Key + ":" + kv.Value));

    internal static void Deserialize(string? s)
    {
        Book.Clear();
        if (!string.IsNullOrEmpty(s))
        {
            foreach (var part in s.Split(','))
            {
                int i = part.LastIndexOf(':');
                if (i <= 0) continue;
                string k = part.Substring(0, i);
                if (int.TryParse(part.Substring(i + 1), out int v) && v > 0) Book[k] = v;
            }
        }
        GuDaoHenPower.Sync(Total);
    }

    // ===== 卡牌归属判定 =====

    /// <summary>
    /// 判定一张卡属于哪个道；判定不出返回 null（不吃任何道痕加成）。
    /// 判定顺序：Entry 前缀 → Entry/标题/类名文本包含中文道名 → 类名包含英文前缀。
    /// </summary>
    internal static string? SchoolOf(CardModel? card)
    {
        if (card is null) return null;

        // ★2026-11-29 第37轮（用户实测「一转杀道杀蛊加的是骨道道痕」）：
        //   根因：Prefix 表里 ["骨道"]="GU"，而本模组所有卡 Entry 都是 `GU_xxx`
        //   （如 GU_YI_ZHUAN_SHA_GU），第 1 步 `e.StartsWith("GU_")` 立刻命中 ⇒ 全部判成骨道，
        //   连名字里明明写着「杀道」的牌也被盖掉。
        //   修法：`GU_` 是模组命名空间，不是骨道 ⇒ 这类 Entry **跳过第 1 步前缀匹配**，
        //   让它往下走第 2 步「标题含完整道名」——「一转杀道杀蛊」含「杀道」即正确归杀道。
        string entry0 = SafeId(card);
        bool guNamespace = entry0.StartsWith("GU_", StringComparison.OrdinalIgnoreCase)
                        || entry0.StartsWith("GU-", StringComparison.OrdinalIgnoreCase);

        string entry = entry0;
        string title = SafeTitle(card);
        string type = card.GetType().Name;

        string e = entry.ToUpperInvariant();

        // 1. Entry 前缀（JIN_xxx）——`GU_` 是模组命名空间，不参与道名前缀匹配
        if (!guNamespace)
        {
            foreach (var kv in Prefix)
            {
                string p = kv.Value.ToUpperInvariant();
                if (e == p || e.StartsWith(p + "_", StringComparison.Ordinal) || e.StartsWith(p + "-", StringComparison.Ordinal))
                    return kv.Key;
            }
        }

        // 2. 文本包含完整道名（金道/炎道…），最长优先避免「宇道」被「道」误吞
        foreach (var s in Schools.OrderByDescending(x => x.Length))
        {
            if (entry.Contains(s, StringComparison.Ordinal) || title.Contains(s, StringComparison.Ordinal)) return s;
        }

        // ★R269（2026-12-17）：桩卡走专门通路，别让第 3 步把 2283 张全吞成骨道。
        //   现象：桩卡类名/Entry 形如 `GuQi0001`（气道第 1 张）、`GuZhi0123`，
        //   而 Prefix 里 ["骨道"]="GU"，第 3 步 `type.StartsWith("GU")` 一次全中 ⇒
        //   实测 2254/2283 张被判骨道，只有 29 张靠标题里的「剑道·…」侥幸正确。
        //   根因与 2026-11-29 那次「GU_ 是命名空间」同源：`Gu` 是桩卡前缀，不是骨道。
        //   修法：桩卡只认 ①dao-map 静态表（权威标签落表） → ②运行时表 → ③类名流派段反查。
        if (IsStubCard(type))
        {
            var stubMap = DaoMap.Instance;
            // 这里不先看 Ready：Ready 要等 Ensure 读完 json 才置位，先看它会让首次判定漏表。
            // Lookup 内部只有 Ensure（读 res://…/dao-map.json）+ 字典命中，不会再回到本函数。
            if (stubMap.Lookup(entry) is string byStub && byStub.Length > 0) return byStub;
            if (DaoAutoMap.Peek(entry) is string byStubRt && byStubRt.Length > 0) return byStubRt;
            return StubTagSchool(type);
        }

        // 3. 类名包含英文前缀（JinDaoXxx / YanBao…）
        foreach (var kv in Prefix.OrderByDescending(x => x.Value.Length))
        {
            string p = kv.Value;
            if (p.Contains('_')) continue;   // 带下划线的只用于 Entry，不参与类名
            if (type.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return kv.Key;
        }

        // 4. 运行时自动建表结果（★只读，绝不触发建表）
        // 2026-11-29 第19轮：原来调 DaoAutoMap.Lookup，它会 EnsureBuilt()；而建表过程要读
        // card.Description → 触发 GetDescriptionForPile 上的卡面道属补丁 → 又回到本函数，
        // 形成 SchoolOf ⇄ Build 的互相递归（第18轮的游戏卡死就是它）。
        // 改成 Peek：表没建好就返回 null，这里直接跳过，链路第一跳即断。
        var rt = DaoAutoMap.Peek(entry) ?? DaoAutoMap.Peek(type);
        if (rt is string byRt && byRt.Length > 0) return byRt;

        // 5. 预生成表（兼容运行时取不到文案的情况）
        var map = DaoMap.Instance;
        if (map.Ready)
        {
            if (map.Lookup(entry) is string byEntry && byEntry.Length > 0) return byEntry;
            if (map.Lookup(type) is string byType && byType.Length > 0) return byType;
        }

        // 5. 拼音首字母逐位兜底（用户 2026-11-27：归不了类的按拼音第 1 个字查道，
//    查不到就查第 2 个字，依次往后）。开关关闭时不启用。
        if (map.Enabled)
        {
            if (DaoMap.ByPinyin(title) is string byPy && byPy.Length > 0) return byPy;
        }

        return null;
    }

    // ===== 桩卡（Gu<流派><4位序号>）识别与兜底 =====
    // 本模组 2283 张 GU 桩卡统一命名 GuQi0001 / GuZhi0123 / GuLi0045 …
    // 类名首段既不是道名前缀（会被 ["骨道"]="GU" 误吞），所以单独认。
    private static readonly System.Text.RegularExpressions.Regex _stubTypeRe =
        new(@"^Gu([A-Za-z]+?)(\d{4})$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _stubSchoolCache =
        new(StringComparer.Ordinal);

    private static bool IsStubCard(string type) => !string.IsNullOrEmpty(type) && _stubTypeRe.IsMatch(type);

    /// <summary>
    /// 桩卡按类名里的流派段反查道（GuQi0001 → QI → 气道；GuGu0001 → GU → 骨道）。
    /// 命中不了（GuMisc0001 这种混装桶）返回 null，让它不吃任何道痕加成。
    /// </summary>
    private static string? StubTagSchool(string type)
    {
        if (_stubSchoolCache.TryGetValue(type, out string cached))
            return cached.Length == 0 ? null : cached;

        string? dao = null;
        var m = _stubTypeRe.Match(type);
        if (m.Success)
        {
            string tag = m.Groups[1].Value.Replace("_", "").ToUpperInvariant();
            foreach (var kv in Prefix)
            {
                if (kv.Value.Replace("_", "").ToUpperInvariant() == tag) { dao = kv.Key; break; }
            }
        }
        _stubSchoolCache[type] = dao ?? string.Empty;
        return dao;
    }

    private static string SafeId(CardModel card)
    {
        try { return card.Id.Entry ?? ""; } catch { return ""; }
    }

    private static string SafeTitle(CardModel card)
    {
        // ⚠ 2026-11-28 修正：此前直接返回「类名 + Entry」，导致上面第 2 步
        // 「文本包含完整道名」对任何卡都不可能命中 —— 角色卡叫「一转律道一蛊」，
        // 中文道名只出现在**本地化标题**里，类名 SevenSlash / Entry SEVEN_SLASH 都没有。
        // 结果这类卡全部掉到第 4 步自动建表，被描述里的无关词误判
        // （「消耗一块元石」→ 土道），表现为「打律道卡不加律道道痕」。
        // 现在优先取真实标题，取不到再退回类名 + Entry。
        try
        {
            string t = card.Title;
            if (!string.IsNullOrWhiteSpace(t)) return t;
            var ls = card.TitleLocString;
            if (ls is not null)
            {
                string raw = ls.GetRawText();
                if (!string.IsNullOrWhiteSpace(raw)) return raw;
            }
        }
        catch { }
        // ModelId 只有 Category / Entry，没有 Title；退回类名兜底。
        try { return card.GetType().Name + " " + (card.Id.Entry ?? ""); }
        catch { return card.GetType().Name; }
    }

    /// <summary>
    /// 某道道痕对应的卡牌数值倍率（用户规则，2026-11-27 明确口径）。
    /// ★2026-12-14 第39轮：去掉 `n &lt; 100 → 1m` 的门槛，与
    ///   <see cref="GuDaoHenPowerBase.Multiplier"/> 保持同一公式（详见该处注释）。
    /// </summary>
    internal static decimal MultiplierFor(string? school)
    {
        if (string.IsNullOrEmpty(school)) return 1m;
        int n = Of(school);
        if (n <= 0) return 1m;
        // 每 100 点 +10%：100→1.1、500→1.5、1000→2.0、1500→2.5、2000→3.0
        // ⚠ 不再额外叠乘翻倍，「每 1000 点 ×2」正是这条线性式的自然结果（1000 点 = 10 个 10% = 2.0）
        return 1m + n / 100m * 0.1m;
    }

    /// <summary>按卡牌查它所属道的倍率。</summary>
    internal static decimal MultiplierOf(CardModel? card) => MultiplierFor(SchoolOf(card));

    /// <summary>
    /// 把**已开通道**的道痕抬到下限（★2026-12-14 第39轮新增）。
    ///
    /// ── 为什么需要 ──
    ///   玩家的道痕累积通道要么条件苛刻、要么量级极小（GuBody 体质 +2000、
    ///   GuRelics +2、GuShijuePowers 律道 +6 …），实测整局只攒到 0~2 点，
    ///   而境界表/倍率表都是按尊者量级（几十万~几亿）设计的。
    ///   结果就是「BUFF 挂上了但永远是 1.0 倍」+「境界永远停在普通档」这两条用户反馈。
    ///
    /// ── 口径 ──
    ///   下限 = 200 × 转数（2 转 400 点 = 1.4 倍，3 转 600 = 1.6 倍，9 转 1800 = 2.8 倍）。
    ///   只抬不降；**只补已经开过的道**（值 > 0），不会凭空把 36 条全部打开。
    ///   每场进房间调一次，返回实际被抬高的通道数（0 表示无需改动）。
    /// </summary>
    internal static int EnsureFloor()
    {
        int rank = 1;
        try { rank = GuEconomy.Rank; } catch { rank = 1; }
        if (rank < 1) rank = 1;

        int floor = 200 * rank;
        int changed = 0;
        try
        {
            foreach (string school in Book.Keys.ToList())
            {
                int cur = Of(school);
                if (cur <= 0 || cur >= floor) continue;
                Book[school] = floor;
                changed++;
            }
        }
        catch { return 0; }

        if (changed > 0)
        {
            GuDaoHenPower.Sync(Total);
            try { GuEconomy.Save(); GuEconomy.Notify(); } catch { }
            GD.Print("[蛊界道痕] 按 " + rank + " 转补齐下限 " + floor + " → 抬升 " + changed + " 条通道（共 " + Book.Count + " 条已开）");
        }
        return changed;
    }
}

/// <summary>
/// 卡牌 → 道 映射表（res://GuWheelMod/manual/dao-map.json）。
/// 本体卡牌 Entry 形如 STRIKE，不含道名，靠这张表归类（2026-11-27 用户要求）。
/// 懒加载一次，失败不影响其他判定路径。
/// </summary>
internal sealed class DaoMap
{
    private static DaoMap? _inst;
    internal static DaoMap Instance => _inst ??= new DaoMap();

    internal bool Ready { get; private set; }
    private int _tried;
    private readonly Dictionary<string, string> _map = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>预生成表原始条目（不含 overrides）。</summary>
    private readonly Dictionary<string, string> _cart = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>手工覆盖条目（优先级最高）。</summary>
    private readonly Dictionary<string, string> _overrides = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>命中方式统计（effect / name / pinyin → 数量），来自 json 的 stats。</summary>
    internal readonly Dictionary<string, int> Stats = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>默认是否启用（读 json 的 enabled 字段，缺省视为 true）。</summary>
    private bool _defaultEnabled = true;
    /// <summary>用户运行期开关，持久化到 user://gu_dao_map_ui.json，覆盖 json 默认值。</summary>
    private bool? _userEnabled;

    private const string UiCfgPath = "user://gu_dao_map_ui.json";

    /// <summary>当前是否启用映射表（用户开关优先于 json 默认值）。</summary>
    internal bool Enabled
    {
        get
        {
            Ensure();
            return _userEnabled ?? _defaultEnabled;
        }
    }

    /// <summary>切换开关并落盘（供《道痕谱》按钮调用）。</summary>
    internal bool ToggleEnabled()
    {
        Ensure();
        bool v = !Enabled;
        _userEnabled = v;
        try
        {
            using var f = FileAccess.Open(UiCfgPath, FileAccess.ModeFlags.Write);
            f?.StoreString("{\"enabled\":" + (v ? "true" : "false") + "}");
            f?.Close();
        }
        catch (Exception e) { GD.PrintErr("[道痕] 开关保存失败: " + e.Message); }
        GD.Print("[道痕] 卡→道 映射表 " + (v ? "已启用" : "已关闭"));
        return v;
    }

    internal int Count { get { Ensure(); return _map.Count; } }

    /// <summary>手工覆盖项（优先级最高，不受开关影响）。</summary>
    internal string? OverrideOf(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        Ensure();
        return _overrides.TryGetValue(key!, out string? v) && v.Length > 0 ? v : null;
    }

    /// <summary>预生成表里的条目（运行时判定失败时兜底）。</summary>
    internal string? PresetOf(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        Ensure();
        return _cart.TryGetValue(key!, out string? v) && v.Length > 0 ? v : null;
    }

    /// <summary>查映射；未启用时直接返回 null（不吃加成）。</summary>
    internal string? Lookup(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        Ensure();
        if (!Enabled) return null;
        return _map.TryGetValue(key!, out string? v) ? v : null;
    }

    private void Ensure()
    {
        if (_tried > 0) return;
        _tried = 1;

        // 1) 先读用户开关（独立小文件，坏了不影响主表）
        try
        {
            if (FileAccess.FileExists(UiCfgPath))
            {
                using var uf = FileAccess.Open(UiCfgPath, FileAccess.ModeFlags.Read);
                if (uf is not null)
                {
                    var ud = System.Text.Json.JsonDocument.Parse(uf.GetAsText());
                    if (ud.RootElement.TryGetProperty("enabled", out var ev))
                    {
                        if (ev.ValueKind == System.Text.Json.JsonValueKind.True) _userEnabled = true;
                        else if (ev.ValueKind == System.Text.Json.JsonValueKind.False) _userEnabled = false;
                    }
                    ud.Dispose();
                }
            }
        }
        catch { }

        // 2) 读主表
        try
        {
            const string path = "res://GuWheelMod/manual/dao-map.json";
            if (!FileAccess.FileExists(path)) { GD.PrintErr("[道痕] 缺少 dao-map.json，本体卡将不吃加成"); return; }
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var doc = System.Text.Json.JsonDocument.Parse(f.GetAsText());
            // enabled 默认值
            if (doc.RootElement.TryGetProperty("enabled", out var en)
                && en.ValueKind == System.Text.Json.JsonValueKind.False) _defaultEnabled = false;

            if (doc.RootElement.TryGetProperty("cards", out var cards))
            {
                foreach (var p in cards.EnumerateObject())
                    if (p.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        string val = p.Value.GetString() ?? "";
                        _cart[p.Name] = val;
                        _map[p.Name] = val;
                    }
            }
            // 手工覆盖优先
            if (doc.RootElement.TryGetProperty("overrides", out var ov))
            {
                foreach (var p in ov.EnumerateObject())
                    if (p.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        string val = p.Value.GetString() ?? "";
                        _overrides[p.Name] = val;
                        _map[p.Name] = val;
                    }
            }
            // 命中方式统计
            if (doc.RootElement.TryGetProperty("stats", out var st))
            {
                foreach (var p in st.EnumerateObject())
                    if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Number)
                        Stats[p.Name] = p.Value.GetInt32();
            }
            doc.Dispose();
            Ready = _map.Count > 0;
            GD.Print("[道痕] 卡→道 映射载入 " + _map.Count + " 条（" + (Enabled ? "已启用" : "已关闭") + "）");
        }
        catch (Exception e) { GD.PrintErr("[道痕] 映射表载入失败: " + e.Message); }
    }

    // ===== 拼音首字母逐位兜底 =====

    /// <summary>字母 → 道（与 dao-map.json 的 daoByLetter 保持一致，内置一份防止文件缺失）。</summary>
    private static readonly Dictionary<char, string> LetterToDao = new()
    {
        ['B'] = "兵道", ['D'] = "丹道", ['F'] = "风道", ['G'] = "骨道", ['H'] = "画道",
        ['J'] = "剑道", ['L'] = "炼道", ['M'] = "梦道", ['N'] = "奴道", ['Q'] = "气道",
        ['R'] = "人道", ['S'] = "食道", ['T'] = "天道", ['X'] = "信道", ['Y'] = "阴阳道",
        ['Z'] = "宙道",
    };

    /// <summary>
    /// 拼音兜底：从卡名第 1 个字开始取拼音首字母查道，查不到就取第 2 个字，
    /// 依次往后（用户 2026-11-27 明确要求）。全部查不到返回 null。
    /// 非汉字字符跳过；只认 GB2312 一级常用字（拼音排序，可反推首字母）。
    /// </summary>
    internal static string? ByPinyin(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (char c in name!)
        {
            if (c < 0x4E00 || c > 0x9FFF) continue;      // 跳过非汉字
            char? l = Gb2312Initial(c);
            if (l is null) continue;
            if (LetterToDao.TryGetValue(l.Value, out string? dao)) return dao;
        }
        return null;
    }

    // GB2312 一级汉字：16-55 区，按拼音顺序排列；下表为各字母段起始区位码（实测）
    private static readonly int[] BoundIdx = { 1602, 1643, 1833, 2078, 2274, 2302, 2433, 2594, 2787, 3106, 3213, 3472, 3635, 3722, 3730, 3858, 4027, 4086, 4390, 4558, 4684, 4925, 5249 };
    private static readonly char[] BoundLetter = { 'A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'J', 'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'W', 'X', 'Y', 'Z' };

    /// <summary>汉字 → 拼音首字母（GB2312 编码法，无需外部拼音库）。</summary>
    private static char? Gb2312Initial(char ch)
    {
        try
        {
            byte[] bytes = System.Text.Encoding.GetEncoding(936).GetBytes(ch.ToString());
            if (bytes.Length != 2) return null;
            int idx = (bytes[0] - 160) * 100 + (bytes[1] - 160);
            if (idx < 1602 || idx > 5589) return null;    // 非一级常用字
            char res = 'A';
            for (int i = 0; i < BoundIdx.Length; i++)
            {
                if (idx >= BoundIdx[i]) res = BoundLetter[i];
                else break;
            }
            return res;
        }
        catch { return null; }
    }
}

/// <summary>十绝体遗物自动获得 + 仙胎蛊特殊规则。</summary>
internal static class GuBodyGrant
{
    /// <summary>体质名 → 用户存档遗物类名（与 GuBody.Map 反向）。</summary>
    private static readonly Dictionary<string, string> BodyToClass = new(StringComparer.Ordinal)
    {
        ["北冥冰魄体"] = "WujimozunRelic5",
        ["古月阴荒体"] = "WujimozunRelic6",
        ["太日阳莽体"] = "WujimozunRelic7",
        ["森海轮回体"] = "WujimozunRelic8",
        ["炎煌雷泽体"] = "WujimozunRelic10",
        ["万金妙华体"] = "WujimozunRelic11",
        ["大力真武体"] = "WujimozunRelic12",
        ["逍遥智心体"] = "WujimozunRelic13",
        ["厚土元央体"] = "WujimozunRelic14",
        ["宇宙大衍体"] = "WujimozunRelic15",
    };

    /// <summary>是否持有仙胎蛊（免疫十绝体负面效果的依据）。</summary>
    internal static bool HasXianTai(Player? p)
    {
        try
        {
            if (p?.Relics is null) return false;
            foreach (var r in p.Relics)
                if (r is not null && !r.IsMelted &&
                    string.Equals(r.GetType().Name, "WujimozunRelic15X", StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        catch { }
        return false;
    }

    /// <summary>按体质名发放对应遗物（已有则跳过）。</summary>
    internal static void Grant(Player? p, string bodyName)
    {
        try
        {
            if (p is null || !BodyToClass.TryGetValue(bodyName, out string? cls)) return;
            foreach (var r in p.Relics)
                if (string.Equals(r.GetType().Name, cls, StringComparison.OrdinalIgnoreCase)) return;   // 已有

            var t = FindRelicType(cls);
            if (t is null) { GD.PrintErr("[十绝体] 找不到遗物类型 " + cls); return; }
            // ModelDb.Get(Type) 是 private，反射调用（公开泛型包装无法按运行时类型取）；MethodInfo 缓存，别每次查
            var get = ModelDbGetMethod();
            if (get is null) { GD.PrintErr("[十绝体] 找不到 ModelDb.Get(Type)"); return; }
            var proto = get.Invoke(null, new object[] { t }) as RelicModel;
            if (proto is null) { GD.PrintErr("[十绝体] 取原型失败 " + cls); return; }
            var model = proto.ToMutable();
            _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain(model, p);
            GD.Print("[十绝体] 资质落定 → 自动获得 " + bodyName + "（" + cls + "）");
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 自动获得失败: " + e.Message); }
    }

    /// <summary>发放全部十绝体（仙胎蛊用）。</summary>
    internal static void GrantAll(Player? p)
    {
        foreach (var kv in BodyToClass) Grant(p, kv.Key);
    }

    // ── R937 性能：遗物类型索引 ─────────────────────────────────────────────
    // 旧实现每次调用都把「所有已加载程序集」GetTypes() 全扫一遍（本体 sts2.dll 数千类型，
    // 还要吃 ReflectionTypeLoadException 再重建数组）。GrantAll 一次要发 10 个十绝体遗物，
    // 等于连扫十遍 —— 战斗中点仙胎蛊会有肉眼可见的顿感。
    // 现在改成：首次调用建一张「类名 → Type」索引，之后只查字典；
    // 查找未命中时再扫一次并补进索引（有的模组程序集是懒加载的，索引建完之后才出现）。
    private static Dictionary<string, Type?>? _relicIndex;
    private static System.Reflection.MethodInfo? _modelDbGet;

    private static Dictionary<string, Type?> BuildRelicIndex()
    {
        var map = new Dictionary<string, Type?>(StringComparer.OrdinalIgnoreCase);
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
            catch { continue; }
            foreach (var t in types)
                if (t is not null && !t.IsAbstract && typeof(RelicModel).IsAssignableFrom(t))
                    map.TryAdd(t.Name, t);
        }
        return map;
    }

    /// <summary>反射找遗物类型（ModelDb.Get(Type) 是 private，用公开泛型包装绕开）。</summary>
    private static Type? FindRelicType(string className)
    {
        if (string.IsNullOrEmpty(className)) return null;
        var idx = _relicIndex ??= BuildRelicIndex();
        if (idx.TryGetValue(className, out var hit) && hit is not null) return hit;

        // 未命中：可能是索引建好之后才加载的程序集 —— 重扫一遍并补进索引
        var fresh = BuildRelicIndex();
        foreach (var kv in fresh) idx.TryAdd(kv.Key, kv.Value);
        return idx.TryGetValue(className, out var hit2) ? hit2 : null;
    }

    private static System.Reflection.MethodInfo? ModelDbGetMethod()
    {
        return _modelDbGet ??= typeof(ModelDb).GetMethod("Get",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
            null, new[] { typeof(Type) }, null);
    }
}