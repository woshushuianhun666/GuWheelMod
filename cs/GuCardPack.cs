#nullable enable
// 道包（流派卡包）开关（R1071 / 2026-12-27）
//
// ── 用户口径 ──
//   「把我们模组对应的 50 多个道或者流派，拆分成 50 多个道或者流派的卡包，
//     玩家可以自由选择哪些流派的卡包加入游戏，没有加入游戏的卡包不会出现在本局游戏。」
//   参考：影之诗模组的「选人卡包勾选」（按扩展包裁剪本职业卡池），只借思路不搬代码/美术。
//
// ── 包清单来源（单一真值，不另建表）──
//   · 48 道 = GuDaoHen.Schools（道痕账本那套，R269 已扩到 48）
//   ·  3 道 = GuDaoHen.NoOwnDaoHen（魅道/情道/飞行道：不单独结算道痕，但卡要能被勾选）
//   ·  1 包 = 「未归类」（判不出道属的卡，默认放行，可单独关）
//   ⇒ 合计 52 包 = 用户说的「50 多个道或者流派」。
//
// ── 卡 → 包 的判定 ──
//   直接复用 GuDaoHen.SchoolOf(card)（道痕账本那一套，含桩卡 dao-map、文案道名、类名流派段、
//   拼音兜底等五级判定），**不再另写一套映射表** —— 避免「道痕谱说是律道、卡包说不是律道」的双源。
//
// ── 开关状态 ──
//   配置键 user://gu_settings.json 的 "card_packs_off"（逗号分隔的「关掉的包」）。
//   缺省/空串 = 全部启用 ⇒ 不装任何补丁，行为与加这个功能前**一字不差**（老存档零影响）。
//   玩家关掉哪些包，就只记这些包名，天然抗「道清单以后再加道」——新道默认是开的。
//
// ── 性能 ──
//   全开时 Allow() 第一行就返回 true，不碰 SchoolOf（2300 张卡 × 每次奖励零开销）。
//   只有真的关了包才逐卡判定，判定结果按 CardId 记忆到 _memo，配置变更时整表清空。
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>道包（流派卡包）注册表 + 开关状态 + 卡池过滤判定。</summary>
internal static class GuCardPack
{
    /// <summary>配置键：逗号分隔的「关掉的包」，缺省 = 全开。</summary>
    internal const string OffKey = "card_packs_off";

    /// <summary>判不出道属的卡归到这个包（默认开，可单独关）。</summary>
    internal const string Unassigned = "未归类";

    // ── 本体角色卡包（2026-12-27 用户追加）───────────────────────────────
    //   用户口径：「再把杀戮尖塔2 5个原始角色的卡包也加入这个卡包」。
    //   判定走 card.Pool.Title（"ironclad" / "silent" / …），不靠卡名——本体卡也大量带道名，
    //   但「属于哪个角色池」只有一个答案，最稳。
    //   与道包是「与」关系：任一所关，这张卡本局就不出现（用户 2026-12-27 确认取「与关系」）。
    //   显示名取游戏自己的角色名（LocString），中文客户端直接是中文名，不另维护词表。
    // ★★ 字段顺序有语义，别动 ★★
    //   C# 静态字段初始化器按「文本顺序」执行。_roleZh 必须声明在 _roleDefs 之前，
    //   否则 _roleDefs = BuildRoleDefs() 先跑时 _roleZh 还是 null → NRE →
    //   TypeInitializationException → 整个 GuCardPack 类型废掉（R1084 实机日志：
    //   "[道包] 自检失败: The type initializer for 'GuCardPack' threw an exception"），
    //   面板打不开、张数全没有、卡池过滤也不生效。

    // 本体角色中文名（内置兜底）。
    //   ★为什么不再从 CharacterModel.ShortTitle 取：
    //     实测日志 `[道包] 角色名读取失败(ironclad): The given key 'CHARACTER.IRONCLAD'
    //     was not present in the dictionary`——本机 loc 表里没有这六个键，ShortTitle 直接抛。
    //     而 BuildRoleDefs 是静态构造，跑在 ModManager 初始化之前，拿不到名字只会刷 6 条 Err。
    //   ★名字来源：GuAbilityRelicCatalog 里已在用的 AbilityChar→CharacterZh 表（同一套叫法，
    //     玩家在能力遗物里看到的就是这几个词），不另起一套译名。
    private static readonly Dictionary<string, string> _roleZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ironclad"] = "铁甲战士",
        ["silent"] = "猎人",
        ["defect"] = "机器人",
        ["regent"] = "摄政王",
        ["necrobinder"] = "亡灵",
        ["fool"] = "愚者",
    };

    private static readonly List<KeyValuePair<string, string>> _roleDefs = BuildRoleDefs();

    /// <summary>本体角色卡包（面板显示名，内置中文表，不再依赖运行时 loc）。</summary>
    internal static readonly string[] RolePacks = _roleDefs.Select(kv => kv.Value).ToArray();

    /// <summary>卡池 Title → 角色包显示名。</summary>
    private static readonly Dictionary<string, string> _roleByTitle =
        _roleDefs.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

    private static List<KeyValuePair<string, string>> BuildRoleDefs()
    {
        var list = new List<KeyValuePair<string, string>>();
        void Add(string title)
        {
            // 纯查表，不碰 ModelDb：静态构造期间 ModelDb 一定还没就绪（撞过
            // "ModManager is not finished initializing!"），这里一次都不该碰它。
            string display = _roleZh.TryGetValue(title, out string? zh) && !string.IsNullOrWhiteSpace(zh)
                ? zh : title;
            list.Add(new KeyValuePair<string, string>(title, display));
        }
        Add("ironclad");
        Add("silent");
        Add("defect");
        Add("regent");
        Add("necrobinder");
        Add("fool");
        return list;
    }

    /// <summary>道（流派）卡包：48 道 + 3 个不结算道痕的道 + 「未归类」。</summary>
    internal static readonly string[] DaoPacks = BuildDaoPacks();

    /// <summary>全部包（面板与计数用）：道包 + 本体角色包。</summary>
    private static string[] _all;
    internal static string[] All => _all ??= DaoPacks.Concat(RolePacks).ToArray();

    private static string[] BuildDaoPacks()
    {
        var list = new List<string>();
        try
        {
            foreach (string s in GuDaoHen.Schools)
                if (!string.IsNullOrEmpty(s) && !list.Contains(s)) list.Add(s);
            foreach (string s in GuDaoHen.NoOwnDaoHen)
                if (!string.IsNullOrEmpty(s) && !list.Contains(s)) list.Add(s);
        }
        catch (Exception e) { GD.PrintErr("[道包] 包清单构建失败: " + e.Message); }
        list.Add(Unassigned);
        return list.ToArray();
    }

    // ── 状态缓存 ──────────────────────────────────────────────────────────
    private static string _offRaw = "\u0000";                       // 哨兵：还没读过配置
    private static HashSet<string> _off = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, bool> _memo = new(StringComparer.Ordinal);
    private static Func<CardModel, bool> _composed;                 // 我们挂上去的那一个 filter（幂等用）
    private static readonly HashSet<string> _warned = new(StringComparer.Ordinal);

    /// <summary>配置里的原始串。</summary>
    internal static string OffRaw
    {
        get
        {
            try { return GuModSettings.GetValue(OffKey) ?? ""; }
            catch { return ""; }
        }
    }

    /// <summary>已关掉的包集合（配置串变了就重建）。</summary>
    internal static HashSet<string> OffSet
    {
        get
        {
            string raw = OffRaw;
            if (!string.Equals(raw, _offRaw, StringComparison.Ordinal))
            {
                _offRaw = raw;
                var set = new HashSet<string>(StringComparer.Ordinal);
                foreach (string part in raw.Split(new[] { ',', '，', '、', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string p = part.Trim();
                    if (p.Length > 0) set.Add(p);
                }
                _off = set;
                _memo.Clear();
            }
            return _off;
        }
    }

    /// <summary>是否全开（= 总闸关着，或一个包都没关；此时补丁完全不介入）。</summary>
    internal static bool AllOn
    {
        get
        {
            try { if (!GuModSettings.CardPackGuard) return true; } catch { }
            return OffSet.Count == 0;
        }
    }

    /// <summary>某包当前是否启用。</summary>
    internal static bool IsOn(string pack)
    {
        if (string.IsNullOrEmpty(pack)) return true;
        return !OffSet.Contains(pack);
    }

    /// <summary>已启用的流派（道）包数。</summary>
    internal static int OnCount
    {
        get
        {
            int n = 0;
            foreach (string p in DaoPacks) if (IsOn(p)) n++;
            return n;
        }
    }

    /// <summary>已停用的本体角色包数。</summary>
    internal static int RoleOffCount
    {
        get
        {
            int n = 0;
            foreach (string p in RolePacks) if (!IsOn(p)) n++;
            return n;
        }
    }

    /// <summary>切换一个包的开关并立刻落盘。</summary>
    internal static void SetOn(string pack, bool on)
    {
        if (string.IsNullOrEmpty(pack)) return;
        var set = new HashSet<string>(OffSet, StringComparer.Ordinal);
        if (on) set.Remove(pack); else set.Add(pack);

        // 按 All 顺序拼回去，保证同一个状态只有一种写法（便于肉眼对比配置文件）
        var ordered = new List<string>();
        foreach (string p in All) if (set.Contains(p)) ordered.Add(p);
        foreach (string p in set) if (!All.Contains(p)) ordered.Add(p);   // 表外的包名原样保留

        GuModSettings.SetValue(OffKey, string.Join(",", ordered));
        _offRaw = "\u0000";     // 强制下一次 OffSet 重读
        _memo.Clear();
        GD.Print("[道包] " + pack + " → " + (on ? "启用" : "停用") + "（现启用 " + OnCount + "/" + All.Length + " 包）");
    }

    internal static void Toggle(string pack) => SetOn(pack, !IsOn(pack));

    /// <summary>全开 / 全关（全关保留「未归类」，否则池子会空到没法开局）。</summary>
    /// <summary>
    /// 流派（道）包全开 / 全关。全关时保留「未归类」，否则池子会空到没法开局。
    /// 本体角色包不参与这里（两个维度分开管），已有的角色包开关原样保留。
    /// </summary>
    internal static void SetAll(bool on)
    {
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (string p in OffSet) if (!DaoPacks.Contains(p)) keep.Add(p);   // 角色包等保持原状
        if (!on) foreach (string p in DaoPacks) if (p != Unassigned) keep.Add(p);

        var ordered = new List<string>();
        foreach (string p in All) if (keep.Contains(p)) ordered.Add(p);
        foreach (string p in keep) if (!All.Contains(p)) ordered.Add(p);      // 表外的包名原样保留

        GuModSettings.SetValue(OffKey, string.Join(",", ordered));
        _offRaw = "\u0000";
        _memo.Clear();
        GD.Print("[道包] 流派包" + (on ? "全部启用" : "全部停用（保留未归类）"));
    }

    /// <summary>本体角色包全开 / 全关。</summary>
    internal static void SetAllRoles(bool on)
    {
        var set = new HashSet<string>(OffSet, StringComparer.Ordinal);
        foreach (string p in RolePacks) { if (on) set.Remove(p); else set.Add(p); }

        var ordered = new List<string>();
        foreach (string p in All) if (set.Contains(p)) ordered.Add(p);
        foreach (string p in set) if (!All.Contains(p)) ordered.Add(p);

        GuModSettings.SetValue(OffKey, string.Join(",", ordered));
        _offRaw = "\u0000";
        _memo.Clear();
        GD.Print("[道包] 本体角色包" + (on ? "全部启用" : "全部停用"));
    }

    // ── 卡 → 包 ──────────────────────────────────────────────────────────

    /// <summary>这张卡属于哪个包（判不出 → 「未归类」）。</summary>
    internal static string PackOf(CardModel card)
    {
        if (card == null) return Unassigned;
        try
        {
            string s = GuDaoHen.SchoolOf(card);
            if (!string.IsNullOrEmpty(s)) return s;
        }
        catch { }
        return Unassigned;
    }

    /// <summary>这张卡若属于本体某角色的卡池，返回该角色包显示名；否则 null。</summary>
    internal static string RoleOf(CardModel card)
    {
        if (card == null || _roleByTitle.Count == 0) return null;
        try
        {
            CardPoolModel pool = card.Pool;
            if (pool == null) return null;
            string title = pool.Title;
            if (string.IsNullOrEmpty(title)) return null;
            return _roleByTitle.TryGetValue(title, out string disp) ? disp : null;
        }
        catch { return null; }
    }

    private static string KeyOf(CardModel card)
    {
        try { return card.Id.Entry ?? ""; } catch { return ""; }
    }

    /// <summary>某个包有多少张卡：角色包按卡池归属数，道包走道痕统计（卡面「道属」同一套）。</summary>
    internal static int CountOf(string pack)
    {
        if (string.IsNullOrEmpty(pack)) return 0;
        try
        {
            foreach (KeyValuePair<string, string> kv in _roleByTitle)
            {
                if (!string.Equals(kv.Value, pack, StringComparison.Ordinal)) continue;
                // ★先按「卡自己的 Pool.Title」数：与 Allow()/RoleOf() 同一判据，
                //   不依赖 ModelDb.Character<T>()（那个在 ModelDb 未就绪或 loc 缺键时会给 null 或抛，
                //   于是角色包张数会显示成 0/—，用户看到的就是「卡包后面没有张数」）。
                int byPool = CountByPoolTitle(kv.Key);
                if (byPool > 0) return byPool;
                CardPoolModel pool = RolePool(kv.Key);
                if (pool == null) return 0;
                return pool.AllCards.Count();
            }
        }
        catch { }
        try { return GuDaoHenCardLabel.CountCardsOf(pack); } catch { return 0; }
    }

    /// <summary>这张包是不是「本体角色包」（角色包张数不依赖道痕统计，永远算得出来）。</summary>
    internal static bool IsRolePack(string pack)
    {
        try
        {
            if (string.IsNullOrEmpty(pack)) return false;
            foreach (KeyValuePair<string, string> kv in _roleByTitle)
                if (string.Equals(kv.Value, pack, StringComparison.Ordinal)) return true;
        }
        catch { }
        return false;
    }

    /// <summary>
    /// 道包张数是否已经统计出来。未就绪时 UI 必须显示「统计中」而不是「0 张」/「—」——
    /// 道痕统计要等 DaoAutoMap 建完表，选人界面刚打开那一刻很可能还没好，
    /// 直接显示 0 会让人以为这些流派真的没卡。
    /// </summary>
    internal static bool DaoCountsReady
    {
        get { try { return GuDaoHenCardLabel.CountsReady; } catch { return false; } }
    }

    /// <summary>按卡池 Title 统计张数（同 Entry 只算一次，与 RoleOf 判据一致）。</summary>
    private static int CountByPoolTitle(string title)
    {
        int n = 0;
        try
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (CardModel? c in ModelDb.AllCards)
            {
                if (c is null) continue;
                string t;
                try { t = c.Pool?.Title ?? ""; } catch { continue; }
                if (!string.Equals(t, title, StringComparison.OrdinalIgnoreCase)) continue;
                string key;
                try { key = c.Id.Entry ?? ""; } catch { key = ""; }
                if (key.Length == 0) key = c.GetType().Name;
                if (!seen.Add(key)) continue;
                n++;
            }
        }
        catch { }
        return n;
    }

    /// <summary>角色池实例（拿不到返回 null）。</summary>
    private static CardPoolModel RolePool(string title)
    {
        try
        {
            switch (title)
            {
                case "ironclad": return ModelDb.Character<Ironclad>()?.CardPool;
                case "silent": return ModelDb.Character<Silent>()?.CardPool;
                case "defect": return ModelDb.Character<Defect>()?.CardPool;
                case "regent": return ModelDb.Character<Regent>()?.CardPool;
                case "necrobinder": return ModelDb.Character<Necrobinder>()?.CardPool;
                case "fool": return ModelDb.Character<Fool>()?.CardPool;
            }
        }
        catch { }
        return null;
    }

    /// <summary>卡池过滤判据：这张卡允不允许出现在本局。全开时零开销直接 true。</summary>
    internal static bool Allow(CardModel card)
    {
        if (card == null) return true;
        if (AllOn) return true;

        // 判定模式纳入缓存键：玩家切换「联动 / 只看角色包」或角色包总闸后，旧结论自动作废。
        bool roleGuard = RoleGuardOn;
        bool roleSolo = RoleSoloMode;
        string key = KeyOf(card);
        if (key.Length > 0) key = key + (roleGuard ? "|g" : "|n") + (roleSolo ? "|s" : "|l");
        if (key.Length > 0 && _memo.TryGetValue(key, out bool hit)) return hit;

        bool ok = true;
        // 本体角色卡的判法由玩家选（★R1071-C）：
        //   联动模式（默认）：要「角色包开着」且「流派包开着」两个条件同时满足；
        //   单独模式　　　　：只看角色包，不参与流派/道属划分。
        // 角色包总闸关掉时，角色维度整体不参与（角色包形同没有），流派包照常。
        string role = RoleOf(card);
        if (roleGuard && !string.IsNullOrEmpty(role))
        {
            if (!IsOn(role)) ok = false;                            // 角色包关着 → 一律不出现
            else if (!roleSolo && !IsOn(PackOf(card))) ok = false;   // 联动模式还要满足流派包
        }
        else
        {
            if (!IsOn(PackOf(card))) ok = false;                       // 其余卡（我方卡等）走流派包
        }

        // 道属自动表（DaoAutoMap）没建完时判出来的「未归类」不可信：
        // 记进缓存会让整张卡被永久误判成未归类（本局后续即便建表完成也不重判），所以未就绪不写缓存。
        if (key.Length > 0 && DaoReady) _memo[key] = ok;
        return ok;
    }

    /// <summary>道属自动建表是否已完成（未完成时 SchoolOf 可能返回 null，不能当结论缓存）。</summary>
    private static bool DaoReady
    {
        get { try { return DaoAutoMap.Built; } catch { return false; } }
    }

    // ── filter 组合（奖励通路）────────────────────────────────────────────

    /// <summary>把一个 options 上原有的 filter 与道包过滤合成一个（幂等：重复调用返回同一个委托）。</summary>
    internal static Func<CardModel, bool> Compose(Func<CardModel, bool> old)
    {
        if (_composed != null && ReferenceEquals(old, _composed)) return _composed;
        _composed = c => (old == null || old(c)) && Allow(c);
        return _composed;
    }

    /// <summary>这个 filter 是不是我们自己挂的（用于幂等判断）。</summary>
    internal static bool IsOurs(Func<CardModel, bool> f)
        => _composed != null && ReferenceEquals(f, _composed);

    /// <summary>
    /// 预检：按当前开关过滤后，这个 options 还能不能抽到牌。
    /// 返回 false 表示「过滤会抽空池子」——此时宁可不拦（否则 CreateForReward 会抛
    /// 「couldn't generate a valid card」并打断奖励/抽牌流程）。
    /// </summary>
    internal static bool HasAnySurvivor(CardCreationOptions options, Player player)
    {
        if (options == null || player == null) return true;
        try
        {
            foreach (CardModel c in options.GetPossibleCards(player))
                if (c != null && Allow(c)) return true;
            return false;
        }
        catch { return true; }   // 任何异常都按「有」处理，绝不因为预检而拦掉整条通路
    }

    /// <summary>
    /// 这次 options 该不该被过滤。
    /// 尊重本体的 NoCardPoolModifications 语义（如「只给能力牌」那类 hook 内生成，
    /// 改了池子会让它拿不到牌）。
    /// </summary>
    internal static bool ShouldFilter(CardCreationOptions options)
    {
        if (options == null) return false;
        if (AllOn) return false;
        try
        {
            if (options.Flags.HasFlag(CardCreationFlags.NoCardPoolModifications)) return false;
        }
        catch { }
        return true;
    }

    internal static void WarnEmpty(string where)
    {
        if (!_warned.Add(where)) return;
        GD.PrintErr("[道包] " + where + "：当前开关过滤后牌池为空，本次改为放行全部（请至少开一个包）");
    }

    /// <summary>角色包总闸：默认开。关掉＝本体角色维度整体放行（角色包形同没有），流派包不受影响。</summary>
    internal static bool RoleGuardOn
    {
        get { try { return GuModSettings.RolePackGuard; } catch { return true; } }
    }

    /// <summary>角色卡是否只看角色包（玩家可选；默认 false＝与流派联动，两个条件同时满足）。</summary>
    internal static bool RoleSoloMode
    {
        get { try { return GuModSettings.RolePackSolo; } catch { return false; } }
    }

    /// <summary>
    /// 玩家是否已确认过流派卡包选择（★R1081）。
    /// 读异常时返回 true＝放行：门禁只该拦「确定没选过」的情况，
    /// 绝不能因为读配置抛异常就把玩家永久锁在选人界面外。
    /// </summary>
    internal static bool Confirmed
    {
        get { try { return GuModSettings.CardPackConfirmed; } catch { return true; } }
    }

    /// <summary>写「已确认选择」位（勾选面板里的「✔ 确认选择」按钮调）。</summary>
    internal static void SetConfirmed(bool v)
    {
        try { GuModSettings.SetValue(GuModSettings.CardPackConfirmedKey, v ? "true" : "false"); }
        catch (Exception e) { GD.PrintErr("[道包] 写确认位失败: " + e.Message); }
    }

    /// <summary>给面板/日志用的一句话状态。</summary>
    internal static string Summary()
    {
        if (AllOn) return "全部 " + All.Length + " 个包已启用（不干预卡池）";
        string role = RolePacks.Length == 0 ? ""
                    : (RoleGuardOn
                        ? "，本体角色包停用 " + RoleOffCount + "/" + RolePacks.Length
                          + (RoleSoloMode ? "（角色卡只看角色包）" : "（角色卡与流派联动）")
                        : "，本体角色包**总闸已关**（角色维度放行）");
        return "流派包启用 " + OnCount + "/" + DaoPacks.Length + role;
    }
}