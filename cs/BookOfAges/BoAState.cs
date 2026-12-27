// ─────────────────────────────────────────────────────────────────────────────
//  BoAState —— 「百世书·天命」遗物的账本与落盘（R1031 · 2026-12-26）
//
//  【两层账本，别混】
//    · 全局层 user://gu_book_of_ages.json      —— 跨局/跨世：世数、功绩、里程碑、累计战果。
//      天命原作里「转世」是跨局概念（下一世带 pointsForGeneration 的加点加成），
//      本模组一局结束就换 seed，所以世数只能落在不带 seed 的全局档。
//    · 本局层 user://gu_book_of_ages_<fnv>.json —— 本局：难度、已购天赋、剩余掷命次数、出身。
//      门闸与 GuThreePathsPersist 同口径：schema + runSeed 都对不上＝旧文件，按空账本处理。
//
//  【为什么不用 SerializableRun】
//    本体那两个扩展槽是硬编码字段（见 GuThreePathsPersist 头注释），加字段要改本体 dll，
//    版本升级硬冲突 ⇒ 一律自管 json。
//
//  【点数口径】
//    可用点 = TianfuDifficulty.PointsForGeneration(难度档, 世数)，原式一字不改：
//    base + (int)min(10, (max(1,gen)-1)*2)。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using Baishishu.Tianfu;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class BoAState
{
    private const string Tag = "[百世书] ";
    private const int Schema = 1;

    private const string GlobalPath = "user://gu_book_of_ages.json";

    // ── 全局层（跨局/跨世）──
    internal static int Generation = 1;
    internal static int Merit;                    // 功绩点（百世书结算产物）
    internal static int TotalSlain;               // 累计杀戮
    internal static int TotalCards;               // 累计打出的牌
    internal static int BestFloor;                // 最远层数
    internal static readonly List<string> Milestones = new();   // 已达里程碑 id

    // ── 本局层 ──
    internal static string DifficultyId = "normal";
    internal static readonly List<string> Owned = new();        // 已获得的天命（含掷命所得）
    internal static int RollsLeft = TianfuRoll.MaxRolls;
    internal static string RegionId = "";
    internal static string BackgroundId = "";
    internal static string Seed = "";

    private static bool _globalLoaded;
    private static bool _runLoaded;

    // ── 派生量 ──
    internal static DifficultyOption Difficulty
        => TianfuDifficulty.ById(DifficultyId) ?? TianfuDifficulty.Options[1];

    internal static int PointsTotal => TianfuDifficulty.PointsForGeneration(Difficulty, Generation);

    internal static int Spent
    {
        get
        {
            try { return TianfuRoll.NetCost(Owned, BoARollPool.I); }
            catch { return 0; }
        }
    }

    internal static int Left => PointsTotal - Spent;

    internal static bool Has(string id) => Owned.Contains(id);

    // ── 操作 ──

    /// <summary>点难度：四档循环，点一次换一档，并把本局点数重算。</summary>
    internal static void CycleDifficulty()
    {
        var opts = TianfuDifficulty.Options;
        int i = 0;
        for (int k = 0; k < opts.Count; k++) if (opts[k].Id == DifficultyId) { i = k; break; }
        i = (i + 1) % opts.Count;
        DifficultyId = opts[i].Id;
        SaveRun("换难度");
    }

    /// <summary>掷命一次：按剩余点数抽一整套（体质优先 + 便宜天赋），结果并入已获得。</summary>
    internal static string RollOnce()
    {
        if (RollsLeft <= 0) return "本世掷命次数已用尽（每世 " + TianfuRoll.MaxRolls + " 次）";
        if (Left <= 0) return "没有剩余点数可掷";

        var rnd = new JavaRandom48(DeriveSeed(Owned.Count));
        List<string> got = TianfuRoll.Generate(Left, BoARollPool.I, rnd);
        if (got.Count == 0) return "点数不足以抽出任何命格";

        var names = new List<string>();
        foreach (var id in got)
        {
            if (Owned.Contains(id)) continue;
            Owned.Add(id);
            names.Add(BoARollPool.NameOf(id));
        }
        RollsLeft--;
        SaveRun("掷命");
        return names.Count == 0 ? "只抽到已持有的命格（已跳过）" : string.Join("、", names);
    }

    /// <summary>
    /// 买一条：正点看余额，负点（负面命格）看补点上限。
    /// 负面命格必须能主动选——「负面补点」本来就是拿缺陷换点数的机制，
    /// 只允许掷命塞、不许玩家自己挑，会让『退了一条负面就超支』变成死局（R1035 实机踩到）。
    /// </summary>
    internal static bool Buy(string id, out string msg)
    {
        msg = "";
        if (Owned.Contains(id)) { msg = "已持有"; return false; }
        int cost = BoARollPool.CostOf(id);
        if (cost < 0)
        {
            int already = TianfuRoll.NegativeGrant(Owned, BoARollPool.I);
            if (already + (-cost) > TianfuRoll.NegativeCap)
            {
                msg = "负面补点已达上限（" + already + "/" + TianfuRoll.NegativeCap + "），不能再补 " + (-cost) + " 点";
                return false;
            }
            Owned.Add(id);
            msg = "已得「" + BoARollPool.NameOf(id) + "」，补 " + (-cost) + " 点";
            SaveRun("补点");
            return true;
        }
        if (cost > Left) { msg = "点数不足（需 " + cost + "，余 " + Left + "）"; return false; }
        Owned.Add(id);
        msg = "已得「" + BoARollPool.NameOf(id) + "」−" + cost;
        SaveRun("购买");
        return true;
    }

    /// <summary>退一条：把点还回来。掷命所得的也允许退（玩家自己决定的命格才算数）。</summary>
    internal static bool Refund(string id, out string msg)
    {
        msg = "";
        int i = Owned.IndexOf(id);
        if (i < 0) { msg = "未持有"; return false; }
        Owned.RemoveAt(i);
        msg = "已退「" + BoARollPool.NameOf(id) + "」+" + BoARollPool.CostOf(id);
        SaveRun("退价");
        return true;
    }

    /// <summary>下一世：世数 +1、功绩结算入全局档、本局天赋清空、掷命次数回满。</summary>
    internal static void NextGeneration()
    {
        int gained = 2 + Owned.Count;
        Merit += gained;
        Generation = Math.Min(99, Generation + 1);
        Owned.Clear();
        RollsLeft = TianfuRoll.MaxRolls;
        RegionId = "";
        BackgroundId = "";
        SaveGlobal("转世");
        SaveRun("转世");
        GD.Print(Tag + "转世：" + Generation + " 世，功绩 +" + gained + " → " + Merit);
    }

    internal static void SetRegion(string id) { RegionId = id; SaveRun("出身区域"); }
    internal static void SetBackground(string id) { BackgroundId = id; SaveRun("出身背景"); }

    // ── 命格书目（百世书的「书」：把某世的命格存成一册，随时载回）──
    //
    //  落点 user://gu_book_of_ages_books.json，独立于全局档与本局档：
    //  书册是玩家资产，不该因为换局/换世被覆盖（这一条是「单文件方案会串味」的老坑）。

    private const string BooksPath = "user://gu_book_of_ages_books.json";
    private const int MaxBooks = 20;

    internal sealed class BookEntry
    {
        internal string Label = "";
        internal int Generation;
        internal string Difficulty = "normal";
        internal List<string> Owned = new();
    }

    private static List<BookEntry> _books = new();
    private static bool _booksLoaded;

    /// <summary>历代累计已得命格条数（功绩页展示用，不参与点数）。</summary>
    internal static int GenOwnedTotal() => Owned.Count;

    internal static List<BookEntry> Books()
    {
        EnsureBooksLoaded();
        return _books;
    }

    private static void EnsureBooksLoaded()
    {
        if (_booksLoaded) return;
        _booksLoaded = true;
        try
        {
            if (!FileAccess.FileExists(BooksPath)) return;
            using var f = FileAccess.Open(BooksPath, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return;
            var d = parsed.AsGodotDictionary();
            if (!d.ContainsKey("schema") || Int(d, "schema") != Schema) return;
            _books.Clear();
            // 每册一行：label \t generation \t difficulty \t id,id,id
            foreach (var row in Split(Str(d, "rows"), '\n'))
            {
                var cols = row.Split('\t');
                if (cols.Length < 4) continue;
                var e = new BookEntry { Label = cols[0], Difficulty = cols[2] };
                int.TryParse(cols[1], out int g);
                e.Generation = g;
                foreach (var id in cols[3].Split(',')) if (id.Length > 0) e.Owned.Add(id);
                _books.Add(e);
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + "书目读取失败（按空架）: " + e.Message); }
    }

    private static void SaveBooks()
    {
        try
        {
            var rows = new List<string>(_books.Count);
            foreach (var b in _books)
                rows.Add(b.Label + "\t" + b.Generation + "\t" + b.Difficulty + "\t" + string.Join(",", b.Owned));
            var d = new Godot.Collections.Dictionary
            {
                ["schema"] = Schema,
                ["rows"] = string.Join("\n", rows),
                ["savedAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            };
            using var f = FileAccess.Open(BooksPath, FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(d));
        }
        catch (Exception e) { GD.PrintErr(Tag + "书目写入失败: " + e.Message); }
    }

    internal static string SaveBook(string label)
    {
        EnsureBooksLoaded();
        while (_books.Count >= MaxBooks) _books.RemoveAt(0);
        var e = new BookEntry { Label = label, Generation = Generation, Difficulty = DifficultyId };
        e.Owned.AddRange(Owned);
        _books.Add(e);
        SaveBooks();
        return "已存《" + label + "》（" + e.Owned.Count + " 命），书架 " + _books.Count + " 册";
    }

    internal static string LoadBook(int idx)
    {
        EnsureBooksLoaded();
        if (idx < 0 || idx >= _books.Count) return "没有这一册";
        var e = _books[idx];
        Owned.Clear();
        Owned.AddRange(e.Owned);
        DifficultyId = TianfuDifficulty.ById(e.Difficulty) is null ? "normal" : e.Difficulty;
        if (e.Generation > 0) Generation = e.Generation;
        SaveRun("载书");
        SaveGlobal("载书");
        return "已载回《" + e.Label + "》：" + e.Owned.Count + " 命 / " + Difficulty.Name;
    }

    internal static string DeleteBook(int idx)
    {
        EnsureBooksLoaded();
        if (idx < 0 || idx >= _books.Count) return "没有这一册";
        string label = _books[idx].Label;
        _books.RemoveAt(idx);
        SaveBooks();
        return "已焚《" + label + "》，余 " + _books.Count + " 册";
    }

    // ── 里程碑 ──

    /// <summary>里程碑表：id / 名 / 判定。判定只看能自证的累计数，不猜本体内部状态。</summary>
    internal static readonly (string Id, string Name, Func<bool> Hit)[] MilestoneTable =
    {
        ("m_first",   "初入蛊道",   () => Generation >= 1),
        ("m_gen3",    "三世轮回",   () => Generation >= 3),
        ("m_gen10",   "十世磨道",   () => Generation >= 10),
        ("m_slain50", "血染五十",   () => TotalSlain >= 50),
        ("m_slain500","斩尽五百",   () => TotalSlain >= 500),
        ("m_card300", "三百杀招",   () => TotalCards >= 300),
        ("m_merit20", "功绩二十",   () => Merit >= 20),
        ("m_merit100","功绩百世",   () => Merit >= 100),
    };

    /// <summary>把新达成的里程碑记进全局档，返回本次新增条数。</summary>
    internal static int CheckMilestones()
    {
        int added = 0;
        foreach (var m in MilestoneTable)
        {
            if (Milestones.Contains(m.Id)) continue;
            bool ok = false;
            try { ok = m.Hit(); } catch { }
            if (!ok) continue;
            Milestones.Add(m.Id);
            added++;
        }
        if (added > 0) SaveGlobal("里程碑");
        return added;
    }

    /// <summary>外部记账：一次击杀 / 一张牌 / 层数。由钩子调用，写完即落盘（低频，不心疼 IO）。</summary>
    internal static void NoteSlain(int n = 1) { TotalSlain += n; CheckMilestones(); SaveGlobal("击杀"); }
    internal static void NoteCard(int n = 1) { TotalCards += n; CheckMilestones(); SaveGlobal("出牌"); }
    internal static void NoteFloor(int f) { if (f <= BestFloor) return; BestFloor = f; SaveGlobal("层数"); }

    // ── 落盘：全局层 ──

    internal static void EnsureGlobalLoaded()
    {
        if (_globalLoaded) return;
        _globalLoaded = true;
        try
        {
            if (!FileAccess.FileExists(GlobalPath)) return;
            using var f = FileAccess.Open(GlobalPath, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return;
            var d = parsed.AsGodotDictionary();
            if (!d.ContainsKey("schema") || Int(d, "schema") != Schema) return;

            Generation = Math.Max(1, Int(d, "generation"));
            Merit = Int(d, "merit");
            TotalSlain = Int(d, "slain");
            TotalCards = Int(d, "cards");
            BestFloor = Int(d, "floor");
            Milestones.Clear();
            Milestones.AddRange(Split(Str(d, "milestones")));
            GD.Print(Tag + "全局档已读：" + Generation + " 世 / 功绩 " + Merit + " / 里程碑 " + Milestones.Count);
        }
        catch (Exception e) { GD.PrintErr(Tag + "全局档读取失败（按新档）: " + e.Message); }
    }

    internal static void SaveGlobal(string why)
    {
        try
        {
            var d = new Godot.Collections.Dictionary
            {
                ["schema"] = Schema,
                ["generation"] = Generation,
                ["merit"] = Merit,
                ["slain"] = TotalSlain,
                ["cards"] = TotalCards,
                ["floor"] = BestFloor,
                ["milestones"] = string.Join(",", Milestones),
                ["savedAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            };
            using var f = FileAccess.Open(GlobalPath, FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(d));
        }
        catch (Exception e) { GD.PrintErr(Tag + "全局档写入失败: " + e.Message); }
    }

    // ── 落盘：本局层 ──

    private static string PathFor(string seed)
    {
        uint h = 2166136261u;
        foreach (char c in seed) { h ^= c; h *= 16777619u; }
        return "user://gu_book_of_ages_" + h.ToString("x8") + ".json";
    }

    /// <summary>开新局：seed 变了就重置本局层（全局层不动）。</summary>
    internal static void BeginRun(string? seed)
    {
        EnsureGlobalLoaded();
        Seed = seed ?? "";
        _runLoaded = false;
        if (!LoadRun(Seed))
        {
            Owned.Clear();
            RollsLeft = TianfuRoll.MaxRolls;
            RegionId = "";
            BackgroundId = "";
            DifficultyId = "normal";
            GD.Print(Tag + "新局账本（seed 空或旧文件）：难度恢复凡尘问道，掷命 " + RollsLeft + " 次");
        }
        _runLoaded = true;
        CheckMilestones();
    }

    internal static bool LoadRun(string seed)
    {
        if (string.IsNullOrEmpty(seed)) return false;
        try
        {
            string path = PathFor(seed);
            if (!FileAccess.FileExists(path)) return false;
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (f is null) return false;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return false;
            var d = parsed.AsGodotDictionary();
            if (!d.ContainsKey("schema") || Int(d, "schema") != Schema) return false;
            if (Str(d, "runSeed") != seed) return false;

            string diff = Str(d, "difficulty");
            if (TianfuDifficulty.ById(diff) is null) diff = "normal";
            DifficultyId = diff;
            RollsLeft = Math.Max(0, Math.Min(TianfuRoll.MaxRolls, Int(d, "rolls")));
            RegionId = Str(d, "region");
            BackgroundId = Str(d, "bg");
            Owned.Clear();
            Owned.AddRange(Split(Str(d, "owned")));
            GD.Print(Tag + "本局账本已读：难度 " + Difficulty.Name + " / 已得 " + Owned.Count
                     + " / 掷命余 " + RollsLeft + " / 点 " + Left + "/" + PointsTotal);
            return true;
        }
        catch (Exception e) { GD.PrintErr(Tag + "本局账本读取失败（按空账本）: " + e.Message); return false; }
    }

    internal static void SaveRun(string why)
    {
        if (string.IsNullOrEmpty(Seed)) return;
        try
        {
            var d = new Godot.Collections.Dictionary
            {
                ["schema"] = Schema,
                ["runSeed"] = Seed,
                ["difficulty"] = DifficultyId,
                ["rolls"] = RollsLeft,
                ["region"] = RegionId,
                ["bg"] = BackgroundId,
                ["owned"] = string.Join(",", Owned),
                ["savedAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ["why"] = why,
            };
            using var f = FileAccess.Open(PathFor(Seed), FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(d));
        }
        catch (Exception e) { GD.PrintErr(Tag + "本局账本写入失败: " + e.Message); }
    }

    // ── 小工具 ──

    private static int Int(Godot.Collections.Dictionary d, string k)
    {
        try { return d.ContainsKey(k) ? (int)d[k] : 0; } catch { return 0; }
    }

    private static string Str(Godot.Collections.Dictionary d, string k)
    {
        try { return d.ContainsKey(k) ? ((string)d[k] ?? "") : ""; } catch { return ""; }
    }

    private static IEnumerable<string> Split(string s) => Split(s, ',');

    private static IEnumerable<string> Split(string s, char sep)
    {
        if (string.IsNullOrEmpty(s)) yield break;
        foreach (var one in s.Split(sep)) if (one.Length > 0) yield return one;
    }

    private static long DeriveSeed(int salt)
    {
        // FNV-1a over (seed + salt)：跨进程稳定，别用 string.GetHashCode()（.NET 会加随机盐）。
        uint h = 2166136261u;
        foreach (char c in Seed) { h ^= c; h *= 16777619u; }
        h ^= (uint)(salt * 2654435761u);
        h *= 16777619u;
        return (long)h;
    }
}
