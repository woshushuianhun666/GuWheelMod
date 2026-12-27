// 蛊界书阁（2026-12-21 用户需求原话）：
//   「创建一个蛊真人遗物，可以阅读小说的那种，就是有最基础的小说阅读器的所有功能：
//     可以翻页、可以跳章、可以检索等等，加入角色通用初始遗物。」
//
// ── 这一件算什么 ──
// 一件 Starter 遗物（全员初始），左右键都开「书阁」全屏面板。面板即阅读器：
//   目录跳章 / 全书检索 / 翻页（按钮 + ←→ + PageUp-PageDown）/ 上一章下一章 /
//   按章号或百分比跳转 / 书签增删 / 字号增减 / 昼读夜读 / 断点续读（退出即存）。
//
// ── 正文从哪来（为什么不塞进 pck）──
// 《蛊真人》正文 22.4 MB / 775 万字符。塞 pck 要重打 784 MB 整包，得不偿失。
// 改为随模组目录放纯文本：`mods\GuWheelMod\novel\guzhenren.txt` 与 `renzu.txt`，
// 运行时按 4 个候选路径找（user:// → res:// → 模组目录 → 用户数据目录）。
// 找不到不报错崩，面板里显示"未找到正文，放到哪个路径"。
//
// ── 分页怎么算（不用 RichTextLabel 的滚动，自己排）──
// 逐字符用当前字体量宽（char→width 有缓存），按可用宽度断行、按行高数行，
// 一页的字符区间算成 [start,end) 偏移量；正文区只显示这一段的**硬换行**文本，
// 并关掉自动换行 ⇒ 所见即所算，不会被引擎二次折行打乱页码。
// 每章的分页起点表按（字号, 宽, 高）签名缓存，翻页 O(1)、跳转 O(1)。
//
// ⚠ 玩家可见文案禁写别家模组名。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FileAccess = Godot.FileAccess;
using System.Text;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 蛊界书阁：**所有角色**的初始遗物。左右键都打开阅读面板。
/// </summary>
public sealed class GuNovelRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Starter;

    /// <summary>复用已随包发布的洛书盘图标，不为一件遗物再补美术与导入缓存。</summary>
    protected override string IconBaseName => "gu_config_relic";

    /// <summary>
    /// 标题被取用时顺手补一次 loc。
    /// ModEntry.Initialize 那次注入时 LocManager 往往还没就绪（空跑），
    /// 而补漏补丁只在战斗开场才再跑一次 ⇒ 主菜单/背包里会露 Entry 名。
    /// 这里按需触发，EnsureInjected 自身幂等且已生效时只做两次 Exists 探针。
    /// </summary>
    public override LocString Title
    {
        get
        {
            try { GuLocInject.EnsureInjected(); } catch { /* 取标题不能炸 */ }
            return base.Title;
        }
    }

    /// <summary>最近读到的节号（角标用，让玩家在背包里一眼看到"读到哪儿"）。</summary>
    internal static int ReadChapter;

    public override bool ShowCounter => ReadChapter > 0;

    public override int DisplayAmount => ReadChapter;
}

/// <summary>
/// 一本书：全文 + 章节索引。只存「全文一个 string + 每章起始字符偏移」，
/// 不把 21 万行拆成 string[]（省 ~30 MB 托管堆，也免得解析时卡一下）。
/// </summary>
internal sealed class GuNovelBook
{
    internal readonly string Id;
    internal string Title;
    internal string Text = "";
    internal int[] ChapStart = Array.Empty<int>();
    internal string[] ChapTitle = Array.Empty<string>();
    /// <summary>每节所属卷下标（-1 = 不属任何卷，如卷首、序）。</summary>
    internal int[] ChapVol = Array.Empty<int>();
    /// <summary>卷名，按出现顺序：「第一卷」「第二卷」…</summary>
    internal readonly List<string> VolTitles = new();
    /// <summary>每卷首节下标。</summary>
    internal int[] VolFirstChapter = Array.Empty<int>();
    internal string? Error;
    internal string SourcePath = "";

    internal int ChapterCount => ChapTitle.Length;
    internal bool Ready => Error is null && ChapterCount > 0;

    internal int VolOf(int chapter)
        => chapter >= 0 && chapter < ChapVol.Length ? ChapVol[chapter] : -1;

    internal string VolTitleOf(int chapter)
    {
        int v = VolOf(chapter);
        return v >= 0 && v < VolTitles.Count ? VolTitles[v] : "";
    }

    internal int FirstChapterOfVolume(int v)
        => v >= 0 && v < VolFirstChapter.Length ? VolFirstChapter[v] : 0;

    internal GuNovelBook(string id, string title) { Id = id; Title = title; }

    private static readonly (string File, string Id, string Title)[] Defs =
    {
        ("guzhenren.txt", "guzhenren", "蛊真人"),
        ("renzu.txt", "renzu", "人祖传"),
    };

    private static readonly Dictionary<string, GuNovelBook> Cache = new();
    private bool _tried;

    /// <summary>
    /// 书架：内置两本 + 目录里扫到的所有 .txt（user://novel、模组 novel\）。
    /// 下载进 user://novel 的书会出现在这里，不必改代码。
    /// </summary>
    internal static IReadOnlyList<GuNovelBook> All
    {
        get
        {
            var list = new List<GuNovelBook>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var d in Defs)
            {
                if (!Cache.TryGetValue(d.Id, out var b)) { b = new GuNovelBook(d.Id, d.Title); Cache[d.Id] = b; }
                if (!b._tried) { b._tried = true; b.Load(d.File); }
                list.Add(b);
                ids.Add(d.Id);
            }

            foreach (var (abs, id, title) in ScanDisk())
            {
                if (!ids.Add(id)) continue;
                if (!Cache.TryGetValue(id, out var b)) { b = new GuNovelBook(id, title); Cache[id] = b; }
                if (!b._tried) { b._tried = true; b.LoadFrom(abs); }
                list.Add(b);
            }
            return list;
        }
    }

    /// <summary>丢掉缓存，重新扫盘（下载完新书、手放文件后调用）。</summary>
    internal static void Invalidate() => Cache.Clear();

    private static IEnumerable<(string Abs, string Id, string Title)> ScanDisk()
    {
        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dirs = new List<string> { "user://novel", "res://GuWheelMod/novel" };
        var md = ModDir();
        if (md.Length > 0) dirs.Add(Path.Combine(md, "novel"));

        foreach (var dir in dirs)
        {
            bool res = dir.StartsWith("res://", StringComparison.Ordinal) || dir.StartsWith("user://", StringComparison.Ordinal);
            if (res)
            {
                if (!DirAccess.DirExistsAbsolute(dir)) continue;
                using var da = DirAccess.Open(dir);
                if (da is null) continue;
                foreach (var f in da.GetFiles())
                {
                    if (!f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) continue;
                    if (f.StartsWith(".")) continue;
                    string full = dir.TrimEnd('/') + "/" + f;
                    if (!tried.Add(full)) continue;
                    yield return (full, IdOf(f), TitleOf(full, f));
                }
            }
            else
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var full in Directory.GetFiles(dir, "*.txt"))
                {
                    if (!tried.Add(full)) continue;
                    yield return (full, IdOf(Path.GetFileName(full)), TitleOf(full, Path.GetFileName(full)));
                }
            }
        }
    }

    internal static string IdOf(string fileName)
    {
        var sb = new StringBuilder();
        foreach (char c in Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant())
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_') sb.Append(c);
        return sb.Length > 0 ? sb.ToString() : "book";
    }

    /// <summary>书名取正文第一行的短行，取不到就用文件名（只读前 400 字节，不啃整本）。</summary>
    private static string TitleOf(string path, string fileName)
    {
        try
        {
            string head = ReadHead(path, 400);
            if (head.Length > 0)
            {
                string first = head.Replace("\r", "").Split('\n')[0].Trim().TrimStart('\uFEFF');
                if (first.Length >= 2 && first.Length <= 30) return first;
            }
        }
        catch { }
        return Path.GetFileNameWithoutExtension(fileName);
    }

    internal static GuNovelBook ById(string id)
    {
        foreach (var b in All) if (b.Id == id) return b;
        return All[0];
    }

    /// <summary>模组目录（dll 所在目录）。取不到返回空串。</summary>
    private static string ModDir()
    {
        try
        {
            var loc = typeof(GuNovelBook).Assembly.Location;
            return string.IsNullOrEmpty(loc) ? "" : (Path.GetDirectoryName(loc) ?? "");
        }
        catch { return ""; }
    }

    private void Load(string file)
    {
        Error = null;
        var tried = new List<string>();
        foreach (var p in Candidates(file))
        {
            tried.Add(p);
            try
            {
                string? txt = ReadText(p);
                if (string.IsNullOrEmpty(txt)) continue;
                Text = txt;
                SourcePath = p;
                BuildChapters();
                if (ChapterCount == 0) Error = "正文里没有识别到章节标题（形如「第X章」）";
                return;
            }
            catch (Exception e) { Error = "读取失败：" + e.Message; }
        }
        if (Error is null)
            Error = "未找到正文文件 " + file + "。请放到：\n" + string.Join("\n", tried);
    }

    /// <summary>按绝对路径 / res:// / user:// 路径直接装一本（下载来的书走这条）。</summary>
    internal void LoadFrom(string path)
    {
        Error = null;
        try
        {
            string? txt = ReadText(path);
            if (string.IsNullOrEmpty(txt)) { Error = "文件是空的：" + path; return; }
            Text = txt;
            SourcePath = path;
            BuildChapters();
            if (ChapterCount == 0) Error = "正文里没有识别到章节标题（形如「第X章」）";
        }
        catch (Exception e) { Error = "读取失败：" + e.Message; }
    }

    private static bool IsGodotPath(string p)
        => p.StartsWith("res://", StringComparison.Ordinal) || p.StartsWith("user://", StringComparison.Ordinal);

    /// <summary>读整本正文。user:// / res:// 走 FileAccess，其余走磁盘。</summary>
    internal static string? ReadText(string p)
    {
        if (IsGodotPath(p))
        {
            if (!FileAccess.FileExists(p)) return null;
            using var f = FileAccess.Open(p, FileAccess.ModeFlags.Read);
            return f?.GetAsText();
        }
        return File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8) : null;
    }

    /// <summary>只读开头 n 字节（取书名用，别为了一行标题把 22 MB 全读进内存）。</summary>
    internal static string ReadHead(string p, int bytes)
    {
        if (IsGodotPath(p))
        {
            if (!FileAccess.FileExists(p)) return "";
            using var f = FileAccess.Open(p, FileAccess.ModeFlags.Read);
            if (f is null) return "";
            ulong n = Math.Min((ulong)bytes, f.GetLength());
            if (n == 0) return "";
            return Encoding.UTF8.GetString(f.GetBuffer((long)n)).TrimStart('\uFEFF');
        }
        if (!File.Exists(p)) return "";
        using var fs = File.OpenRead(p);
        var buf = new byte[Math.Min(bytes, (int)fs.Length)];
        int got = fs.Read(buf, 0, buf.Length);
        return Encoding.UTF8.GetString(buf, 0, got).TrimStart('\uFEFF');
    }

    private static string[] Candidates(string file)
    {
        var list = new List<string> { "user://novel/" + file, "res://GuWheelMod/novel/" + file };
        var md = ModDir();
        if (md.Length > 0) list.Add(Path.Combine(md, "novel", file));
        return list.ToArray();
    }

    /// <summary>
    /// 扫全文建立索引：章标题（第X章/节/回 + 序/楔子/引子/前言/尾声/后记）、
    /// 卷标记（第X卷）、每章属卷、每卷首章；文件开头的书名页/简介单独成一节「卷首」。
    /// </summary>
    private void BuildChapters()
    {
        var starts = new List<int>();
        var titles = new List<string>();
        var vols = new List<int>();
        VolTitles.Clear();
        var volFirst = new List<int>();

        int i = 0, len = Text.Length;
        while (i < len)
        {
            int lineEnd = Text.IndexOf('\n', i);
            if (lineEnd < 0) lineEnd = len;
            int s = i, e = lineEnd;
            while (s < e && (Text[s] == ' ' || Text[s] == '\t' || Text[s] == '\u3000')) s++;
            while (e > s && (Text[e - 1] == '\r' || Text[e - 1] == ' ' || Text[e - 1] == '\u3000')) e--;
            int advance = lineEnd + 1;

            if (e - s is > 2 and < 80 && IsVolumeHeading(s, e))
            {
                if (VolTitles.Count > 0) { /* 卷标题行本身不显示在正文里，跳章从卷首节起 */ }
                VolTitles.Add(Text.Substring(s, e - s).Trim());
                volFirst.Add(starts.Count);
                i = advance;
                continue;
            }

            if (e - s is > 2 and < 80 && IsHeading(s, e))
            {
                int titleEnd = e;
                // 标题被排版断成两行时（「序：不是走向成功，」/「就是走向毁灭」）把下一短行接回来
                if (Text[e - 1] is '，' or '、' or '：' or ':')
                {
                    int ns = advance;
                    int ne = ns >= len ? len : (Text.IndexOf('\n', ns) is var q0 && q0 >= 0 ? q0 : len);
                    while (ns < ne && (Text[ns] == ' ' || Text[ns] == '\t' || Text[ns] == '\u3000')) ns++;
                    while (ne > ns && (Text[ne - 1] == '\r' || Text[ne - 1] == ' ' || Text[ne - 1] == '\u3000')) ne--;
                    if (ne - ns is > 0 and <= 24 && !IsHeading(ns, ne) && !IsVolumeHeading(ns, ne))
                    {
                        titleEnd = ne;
                        advance = Text.IndexOf('\n', ne) is var q2 && q2 >= 0 ? q2 + 1 : len;
                    }
                }
                starts.Add(s);
                titles.Add(Text.Substring(s, titleEnd - s).Replace("\r", "").Replace("\n", ""));
                vols.Add(VolTitles.Count - 1);
            }
            i = advance;
        }

        // 第一个标题之前的内容（书名页 / 制作说明 / 简介）若不单独成一节，就永远读不到
        if (starts.Count > 0 && starts[0] > 0)
        {
            bool hasText = false;
            for (int k = 0; k < starts[0]; k++)
                if (!char.IsWhiteSpace(Text[k])) { hasText = true; break; }
            if (hasText)
            {
                starts.Insert(0, 0);
                titles.Insert(0, "卷首 · 书名页与简介");
                vols.Insert(0, -1);
                for (int k = 0; k < volFirst.Count; k++) volFirst[k]++;
            }
        }

        ChapStart = starts.ToArray();
        ChapTitle = titles.ToArray();
        ChapVol = vols.ToArray();
        VolFirstChapter = volFirst.ToArray();
        try
        {
            GD.Print("[蛊界书阁] 《" + Title + "》 " + ChapterCount + " 节 / " + VolTitles.Count + " 卷 / "
                     + (VolTitles.Count > 0 ? string.Join("|", VolTitles) : "无卷") + " / 来源 " + SourcePath);
        }
        catch { }
    }

    /// <summary>「第一卷」这类卷标记行。</summary>
    private bool IsVolumeHeading(int s, int e)
    {
        if (s >= Text.Length || Text[s] != '第') return false;
        int k = s + 1, digits = 0;
        while (k < e)
        {
            char c = Text[k];
            bool isNum = (c >= '0' && c <= '9') || "零一二三四五六七八九十百千两〇".IndexOf(c) >= 0;
            if (isNum) { digits++; k++; continue; }
            break;
        }
        return digits > 0 && k < e && Text[k] == '卷';
    }

    private bool IsHeading(int s, int e)
    {
        if (s >= Text.Length) return false;
        // 形态一：「第X节：」「第X回 」「第X章」
        if (Text[s] == '第')
        {
            int k = s + 1;
            int digits = 0;
            while (k < e)
            {
                char c = Text[k];
                bool isNum = (c >= '0' && c <= '9') || "零一二三四五六七八九十百千两〇".IndexOf(c) >= 0;
                if (isNum) { digits++; k++; continue; }
                break;
            }
            if (digits > 0 && k < e && Text[k] is '节' or '章' or '回' or '集' or '篇') return true;
        }
        // 形态二：「书名（三）——标题」这类分篇行（另一本书用它分卷）
        int lim = Math.Min(e, s + 26);
        for (int i = s; i < lim; i++)
        {
            if (Text[i] != '（' && Text[i] != '(') continue;
            int k = i + 1, d = 0;
            while (k < e)
            {
                char c = Text[k];
                bool isNum = (c >= '0' && c <= '9') || "零一二三四五六七八九十百千两〇".IndexOf(c) >= 0;
                if (isNum) { d++; k++; continue; }
                break;
            }
            if (d > 0 && k < e && (Text[k] == '）' || Text[k] == ')') && i > s) return true;
        }
        // 形态三：「序」「序：副题」「楔子」「引子」「前言」「尾声」「后记」「终章」
        if (Text[s] is '序' or '楔' or '引' or '前' or '尾' or '后' or '终')
        {
            int k = s;
            while (k < e && Text[k] is not ('：' or ':' or ' ' or '\u3000')) k++;
            string kw = Text.Substring(s, k - s);
            switch (kw)
            {
                case "序": case "序章": case "自序": case "原序": case "楔子": case "引子":
                case "引言": case "前言": case "尾声": case "后记": case "终章": case "简介":
                    return true;
            }
        }
        return false;
    }

    /// <summary>换编码重读（本地 txt 很多是 GBK，先 UTF-8 读进来会乱码，这里就地重解）。</summary>
    internal string ReloadWith(Encoding enc)
    {
        try
        {
            byte[] bytes;
            if (IsGodotPath(SourcePath))
            {
                if (!FileAccess.FileExists(SourcePath)) return "文件不在了：" + SourcePath;
                using var f = FileAccess.Open(SourcePath, FileAccess.ModeFlags.Read);
                if (f is null) return "打不开：" + SourcePath;
                bytes = f.GetBuffer((long)f.GetLength());
            }
            else
            {
                if (!File.Exists(SourcePath)) return "文件不在了：" + SourcePath;
                bytes = File.ReadAllBytes(SourcePath);
            }
            Text = enc.GetString(bytes).TrimStart('\uFEFF');
            Error = null;
            BuildChapters();
            if (ChapterCount == 0) { Error = "换编码后仍没认出章节标题"; return Error; }
            return "";
        }
        catch (Exception e) { Error = "换编码失败：" + e.Message; return Error; }
    }

    /// <summary>某字符偏移落在第几章（二分）。</summary>
    internal int ChapterOf(int offset)
    {
        if (ChapStart.Length == 0) return 0;
        int lo = 0, hi = ChapStart.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (ChapStart[mid] <= offset) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    internal int ChapterEnd(int chapter)
        => chapter + 1 < ChapStart.Length ? ChapStart[chapter + 1] : Text.Length;

    /// <summary>全书百分比（按字符位置）。</summary>
    internal double PercentOf(int offset)
        => Text.Length == 0 ? 0 : Math.Clamp(offset * 100.0 / Text.Length, 0, 100);
}

/// <summary>
/// 「写人话」的章号解析：2000 / 2000章 / 第2000章 / 两千 / 第两千章 / 第两千零一章 / 第3卷 都认。
/// 只做数字归一，不做模糊纠错；认不出就返回 false 让界面提示写法。
/// </summary>
internal static class GuNum
{
    internal static bool TryParse(string raw, out int value, out bool isVolume)
    {
        value = 0; isVolume = false;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (s.Contains('卷')) isVolume = true;
        foreach (var ch in new[] { "第", "章", "节", "回", "卷", "篇", "部", " ", "\u3000", "　" })
            s = s.Replace(ch, "");
        if (s.Length == 0) return false;
        if (int.TryParse(s, out value)) return value > 0;
        foreach (char c in s)
            if ("零〇一二三四五六七八九十百千万两".IndexOf(c) < 0) return false;
        return Cn(s, out value);
    }

    private static bool Cn(string s, out int v)
    {
        v = 0;
        int total = 0, section = 0, num = 0;
        bool any = false;
        foreach (char c in s)
        {
            int d = c switch
            {
                '零' or '〇' => 0,
                '一' => 1,
                '二' or '两' => 2,
                '三' => 3,
                '四' => 4,
                '五' => 5,
                '六' => 6,
                '七' => 7,
                '八' => 8,
                '九' => 9,
                _ => -1,
            };
            if (d >= 0) { num = d; any = true; continue; }
            int unit = c switch { '十' => 10, '百' => 100, '千' => 1000, _ => 0 };
            if (unit > 0) { section += (num == 0 ? 1 : num) * unit; num = 0; any = true; continue; }
            if (c == '万') { section = (section + num) * 10000; total += section; section = 0; num = 0; any = true; continue; }
            return false;
        }
        v = total + section + num;
        return any && v > 0;
    }
}

/// <summary>
/// 阅读面板：左栏（目录 / 书签 / 检索三页签）+ 右栏正文。
/// 生命周期与 GuManualPanel / GuConfigPanel 同一套（静态 CanvasLayer，Layer=100）。
/// </summary>
public sealed partial class GuNovelPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuNovelPanel? _inst;
    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            _layer = new CanvasLayer { Layer = 100 };

            var host = new Control { Name = "GuNovelHost", MouseFilter = Control.MouseFilterEnum.Stop };
            host.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _layer.AddChild(host);

            // 压暗底：先铺一层近乎全黑的 scrim，再把书页按 1880×1064 等比缩放居中
            var scrim = new ColorRect
            {
                Color = new Color(0.02f, 0.02f, 0.03f, 0.86f),
                MouseFilter = Control.MouseFilterEnum.Stop,
            };
            scrim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            host.AddChild(scrim);

            _inst = new GuNovelPanel();
            host.AddChild(_inst);
            FitCanvas(_inst, host);
            var panelRef = _inst;
            host.Resized += () => FitCanvas(panelRef, host);
            _inst.Resized += () => FitCanvas(panelRef, host);

            tree.Root.AddChild(_layer);

            // 0.18s 淡入（赛尔手册的 AfterOverlayOpened 同款手感）
            panelRef.Modulate = new Color(1f, 1f, 1f, 0f);
            var tw = panelRef.CreateTween();
            tw.TweenProperty(panelRef, "modulate:a", 1f, 0.18);

            GD.Print("[蛊界书阁] 面板已打开");
        }
        catch (Exception e) { GD.PrintErr("[蛊界书阁] 打开失败: " + e.Message); }
    }

    internal static void Close()
    {
        try { _inst?.SaveProgress(); } catch { }
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    // ── 配色 ──
    private static readonly Color CInk = new(0.16f, 0.13f, 0.11f);
    private static readonly Color CPaper = new(0.93f, 0.90f, 0.84f);
    private static readonly Color CSeal = new(0.65f, 0.15f, 0.13f);
    private static readonly Color CGold = new(0.55f, 0.42f, 0.15f);
    private static readonly Color CMute = new(0.42f, 0.38f, 0.33f);
    private static readonly Color CNightBg = new(0.10f, 0.10f, 0.12f);
    private static readonly Color CNightInk = new(0.80f, 0.78f, 0.72f);

    private bool _night;
    private Color _bg = CPaper, _ink = CInk;
    private Color _inset = new(0.90f, 0.87f, 0.80f);   // 内嵌底（主题跟着换）
    private int _theme;                                 // 0 宣纸 1 竹青 2 夜读
    private int _lineGap = 9;
    private Timer? _autoTimer;
    private int _autoSpeed;                             // 0 关 1 慢 2 中 3 快
    private Button? _themeBtn, _autoBtn;

    private GuNovelBook _book = null!;
    private VBoxContainer _listBox = null!;
    private RichTextLabel _body = null!;
    private Label _crumb = null!;
    private Label _status = null!;
    private LineEdit _filter = null!;
    private LineEdit _searchBox = null!;
    private LineEdit _jumpBox = null!;
    private ColorRect _bgRect = null!;
    private PanelContainer _listPanel = null!;

    // ── 版式参考（赛尔手册的那套「设计画布」做法）──
    //   固定 1880×1064 设计尺寸整体等比缩放，而不是让控件跟着分辨率各拐各的：
    //   分页是按像素量的，画布尺寸固定 ⇒ 不同分辨率下每页字数一致、页码不会漂。
    private const float DesignW = 1880f, DesignH = 1064f;
    private Panel _frame = null!;
    private Timer _searchTimer = null!;
    private Panel _listBg = null!;
    private PanelContainer _rightBg = null!;
    private PanelContainer _bannerPanel = null!;

    private int _tab;                       // 0 目录 1 书签 2 检索
    private HBoxContainer _bookBar = null!;
    private readonly Dictionary<string, Button> _bookBtns = new();
    private Panel? _dlg;
    private LineEdit? _dlUrl, _dlName;
    private Label? _dlStatus;
    private int _chapter;
    private int _offset;
    private int _page;
    private List<int> _pages = new();
    private (int Fs, int W, int H) _sig;
    private Font _font = null!;
    private int _fontSize = 18;
    private float _lineW, _lineH;
    private readonly Dictionary<char, float> _charW = new();
    private string _query = "";
    private List<(int Off, string Snippet)> _hits = new();
    private int _tocPage;

    public sealed class Progress { public int Chapter { get; set; } public int Offset { get; set; } }
    public sealed class Bookmark { public string Book { get; set; } = ""; public int Chapter { get; set; } public int Offset { get; set; } public string Text { get; set; } = ""; }
    public sealed class SaveFile { public Dictionary<string, Progress> Progress { get; set; } = new(); public List<Bookmark> Marks { get; set; } = new(); }

    private static readonly List<Bookmark> Marks = new();
    private const string SavePath = "user://gu_novel_progress.json";

    public GuNovelPanel()
    {
        // 固定设计尺寸 + 居中锚点，缩放由 Toggle() 里的缩放容器负责
        CustomMinimumSize = new Vector2(DesignW, DesignH);
        Size = new Vector2(DesignW, DesignH);
        PivotOffset = new Vector2(DesignW / 2f, DesignH / 2f);
        AnchorLeft = 0.5f; AnchorTop = 0.5f; AnchorRight = 0.5f; AnchorBottom = 0.5f;
        OffsetLeft = -DesignW / 2f; OffsetTop = -DesignH / 2f;
        OffsetRight = DesignW / 2f; OffsetBottom = DesignH / 2f;
        MouseFilter = MouseFilterEnum.Stop;

        _bgRect = new ColorRect { Color = _bg, MouseFilter = MouseFilterEnum.Ignore };
        _bgRect.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_bgRect);

        // 描金外框：一圈细金线 + 内缩一圈暗线，手工版「书框」
        _frame = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        _frame.SetAnchorsPreset(LayoutPreset.FullRect);
        _frame.AddThemeStyleboxOverride("panel", Box(new Color(0, 0, 0, 0), 4, CGold, 2, 0, 0));
        AddChild(_frame);

        // 四角卷草：不用贴图，_Draw 现画（借图鉴/手册那种卷角框，但零美术资源）
        var corners = new GuOrnament { MouseFilter = MouseFilterEnum.Ignore };
        corners.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(corners);

        // 顶部题签
        var head = new ColorRect { Color = CSeal };
        head.SetAnchorsPreset(LayoutPreset.TopWide);
        head.OffsetLeft = 2; head.OffsetRight = -2; head.OffsetTop = 2;
        head.OffsetBottom = 96;
        head.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(head);

        // 题签下的双线（一粗一细，仿线装书的天头界行）
        var rule = new ColorRect { Color = new Color(CGold.R, CGold.G, CGold.B, 0.90f), MouseFilter = MouseFilterEnum.Ignore };
        rule.SetAnchorsPreset(LayoutPreset.TopWide);
        rule.OffsetLeft = 2; rule.OffsetRight = -2; rule.OffsetTop = 96; rule.OffsetBottom = 99;
        AddChild(rule);
        var rule2 = new ColorRect { Color = new Color(CGold.R, CGold.G, CGold.B, 0.38f), MouseFilter = MouseFilterEnum.Ignore };
        rule2.SetAnchorsPreset(LayoutPreset.TopWide);
        rule2.OffsetLeft = 2; rule2.OffsetRight = -2; rule2.OffsetTop = 102; rule2.OffsetBottom = 103;
        AddChild(rule2);

        var title = new Label
        {
            Text = "蛊 界 书 阁",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 38);
        title.AddThemeColorOverride("font_color", new Color(0.98f, 0.95f, 0.88f));
        title.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.55f));
        title.AddThemeConstantOverride("shadow_offset_x", 2);
        title.AddThemeConstantOverride("shadow_offset_y", 2);
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetLeft = 120; title.OffsetRight = -120;
        title.OffsetTop = 8; title.OffsetBottom = 58;
        AddChild(title);

        var motto = new Label
        {
            Text = "人祖传道　·　蛊真载史",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        motto.AddThemeFontSizeOverride("font_size", 16);
        motto.AddThemeColorOverride("font_color", new Color(0.96f, 0.87f, 0.72f));
        motto.SetAnchorsPreset(LayoutPreset.TopWide);
        motto.OffsetTop = 58; motto.OffsetBottom = 84;
        AddChild(motto);

        var close = new Button { Text = "✕" };
        close.AddThemeFontSizeOverride("font_size", 24);
        close.SetAnchorsPreset(LayoutPreset.TopRight);
        close.OffsetLeft = -78; close.OffsetRight = -18;
        close.OffsetTop = 20; close.OffsetBottom = 76;
        StyleButton(close, new Color(0.98f, 0.95f, 0.88f), 24, CSeal);
        close.TooltipText = "关闭（ESC）";
        close.Pressed += Close;
        AddChild(close);

        // 右下角朱印：一枚「蛊」字印，压在描金框内（图鉴那类藏印的做法）
        var seal = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        seal.SetAnchorsPreset(LayoutPreset.BottomRight);
        seal.OffsetLeft = -104; seal.OffsetRight = -40;
        seal.OffsetTop = -104; seal.OffsetBottom = -40;
        seal.PivotOffset = new Vector2(32, 32);
        seal.Rotation = 0.07f;
        seal.AddThemeStyleboxOverride("panel",
            Box(new Color(CSeal.R, CSeal.G, CSeal.B, 0.90f), 4, new Color(0.98f, 0.93f, 0.85f, 0.55f), 2, 0, 0));
        AddChild(seal);
        var sealText = new Label
        {
            Text = "蛊",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        sealText.AddThemeFontSizeOverride("font_size", 34);
        sealText.AddThemeColorOverride("font_color", new Color(0.98f, 0.94f, 0.86f));
        sealText.SetAnchorsPreset(LayoutPreset.FullRect);
        seal.AddChild(sealText);

        // ── 顶部工具栏：书架 / 检索 / 跳转 ──
        var bar = new HBoxContainer();
        bar.SetAnchorsPreset(LayoutPreset.TopWide);
        bar.OffsetTop = 104; bar.OffsetBottom = 152;
        bar.OffsetLeft = 24; bar.OffsetRight = -24;
        bar.AddThemeConstantOverride("separation", 10);
        AddChild(bar);

        // 书架：横向可滚（下载进来的书会越来越多，别把检索框挤出屏幕）
        var shelfScroll = new ScrollContainer
        {
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            CustomMinimumSize = new Vector2(520, 0),
        };
        StyleScrollBars(shelfScroll);
        bar.AddChild(shelfScroll);

        _bookBar = new HBoxContainer();
        _bookBar.AddThemeConstantOverride("separation", 8);
        shelfScroll.AddChild(_bookBar);
        RebuildBookBar();

        var btnDl = new Button { Text = "导入", CustomMinimumSize = new Vector2(88, 0) };
        StyleButton(btnDl, _ink, 18);
        btnDl.TooltipText = "填一个 txt 直链，下载后自动上架（也认 GBK 编码）";
        btnDl.Pressed += OpenDownloadDialog;
        bar.AddChild(btnDl);

        _searchBox = new LineEdit
        {
            PlaceholderText = "全书检索关键词（如：春秋蝉 / 方源 / 宿命蛊）",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = true,
        };
        StyleLineEdit(_searchBox, 18);
        _searchBox.TextChanged += _ => RestartSearchTimer();
        _searchBox.TextSubmitted += _ => RunSearch();
        bar.AddChild(_searchBox);

        var btnSearch = new Button { Text = "检索", CustomMinimumSize = new Vector2(96, 0) };
        StyleButton(btnSearch, _ink, 18);
        btnSearch.Pressed += RunSearch;
        bar.AddChild(btnSearch);

        _jumpBox = new LineEdit
        {
            PlaceholderText = "跳转：2000 / 第2000章 / 两千 / 第3卷 / 42%",
            CustomMinimumSize = new Vector2(220, 0),
        };
        StyleLineEdit(_jumpBox, 18);
        _jumpBox.TextSubmitted += _ => DoJump();
        bar.AddChild(_jumpBox);

        var btnJump = new Button { Text = "跳", CustomMinimumSize = new Vector2(64, 0) };
        StyleButton(btnJump, _ink, 18);
        btnJump.Pressed += DoJump;
        bar.AddChild(btnJump);

        var btnMark = new Button { Text = "加书签", CustomMinimumSize = new Vector2(104, 0) };
        StyleButton(btnMark, _ink, 18);
        btnMark.Pressed += AddMark;
        bar.AddChild(btnMark);

        var btnNight = new Button { Text = "宣纸", CustomMinimumSize = new Vector2(96, 0), ToggleMode = false };
        StyleButton(btnNight, _ink, 18);
        btnNight.TooltipText = "纸色：宣纸 → 竹青 → 夜读（循环）";
        btnNight.Pressed += () => CycleTheme(_theme + 1);
        _themeBtn = btnNight;
        bar.AddChild(btnNight);

        // ── 主体：左栏 + 正文 ──
        var cols = new HBoxContainer();
        cols.SetAnchorsPreset(LayoutPreset.FullRect);
        cols.OffsetTop = 162; cols.OffsetLeft = 24; cols.OffsetRight = -24; cols.OffsetBottom = -64;
        cols.AddThemeConstantOverride("separation", 16);
        AddChild(cols);

        // 左栏：书脊 + 内嵌底，宽 400（赛尔手册是 380，这里正文更长留窄一点）
        var listWrap = new Control { CustomMinimumSize = new Vector2(400, 0) };
        cols.AddChild(listWrap);
        var listBg = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        _listBg = listBg;
        listBg.SetAnchorsPreset(LayoutPreset.FullRect);
        listBg.AddThemeStyleboxOverride("panel", Box(InsetBgC, 8, CGold, 1, 0, 0));
        listWrap.AddChild(listBg);
        var spine = new ColorRect { Color = new Color(CGold.R, CGold.G, CGold.B, 0.55f), MouseFilter = MouseFilterEnum.Ignore };
        spine.SetAnchorsPreset(LayoutPreset.LeftWide);
        spine.OffsetLeft = 8; spine.OffsetRight = 14; spine.OffsetTop = 10; spine.OffsetBottom = -10;
        listWrap.AddChild(spine);

        _listPanel = new PanelContainer { CustomMinimumSize = new Vector2(400, 0) };
        _listPanel.AddThemeStyleboxOverride("panel", Box(new Color(0, 0, 0, 0), 0, null, 0, 0, 0));
        _listPanel.SetAnchorsPreset(LayoutPreset.FullRect);
        _listPanel.OffsetLeft = 22; _listPanel.OffsetRight = -10; _listPanel.OffsetTop = 10; _listPanel.OffsetBottom = -10;
        listWrap.AddChild(_listPanel);
        var listBox = new VBoxContainer();
        listBox.AddThemeConstantOverride("separation", 8);
        _listPanel.AddChild(listBox);

        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 6);
        listBox.AddChild(tabs);
        string[] tabNames = { "目录", "书签", "检索" };
        for (int i = 0; i < tabNames.Length; i++)
        {
            int idx = i;
            var t = new Button { Text = tabNames[i], SizeFlagsHorizontal = SizeFlags.ExpandFill, ToggleMode = true };
            StyleButton(t, _ink, 17);
            t.SetPressedNoSignal(idx == _tab);
            t.Pressed += () => { _tab = idx; RefreshTabButtons(tabs, idx); RebuildList(); };
            tabs.AddChild(t);
        }

        _filter = new LineEdit { PlaceholderText = "在当前列表里筛选…", ClearButtonEnabled = true };
        StyleLineEdit(_filter, 16);
        _filter.TextChanged += _ => RebuildList();
        // 在筛选框里直接敲「2000 / 第两千章 / 第3卷」回车即可跳，不必换到顶栏
        _filter.TextSubmitted += t =>
        {
            if (!_book.Ready) return;
            if (t.EndsWith("%", StringComparison.Ordinal) || t.EndsWith("％", StringComparison.Ordinal)) { _jumpBox.Text = t; DoJump(); return; }
            if (!GuNum.TryParse(t, out int n, out bool isVol)) return;
            if (t.Contains('卷') || isVol)
            {
                if (n >= 1 && n <= _book.VolTitles.Count) gotoChapter(_book.FirstChapterOfVolume(n - 1));
                return;
            }
            if (n >= 1 && n <= _book.ChapterCount) gotoChapter(n - 1);
        };
        listBox.AddChild(_filter);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        StyleScrollBars(scroll);
        listBox.AddChild(scroll);
        _listBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _listBox.AddThemeConstantOverride("separation", 3);
        scroll.AddChild(_listBox);

        // 正文页：内嵌底 + 题签条
        var rightBg = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rightBg = rightBg;
        rightBg.AddThemeStyleboxOverride("panel", Box(InsetBgC, 8, CGold, 1, 18, 12));
        cols.AddChild(rightBg);
        var rightBox = new VBoxContainer();
        rightBox.AddThemeConstantOverride("separation", 10);
        rightBg.AddChild(rightBox);

        var banner = new PanelContainer();
        _bannerPanel = banner;
        banner.AddThemeStyleboxOverride("panel", Box(new Color(CSeal.R, CSeal.G, CSeal.B, 0.14f), 4, null, 0, 14, 6));
        rightBox.AddChild(banner);
        _crumb = new Label { Text = "", VerticalAlignment = VerticalAlignment.Center };
        _crumb.AddThemeFontSizeOverride("font_size", 22);
        _crumb.AddThemeColorOverride("font_color", CSeal);
        banner.AddChild(_crumb);

        _body = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = false,
            ScrollActive = false,
            SelectionEnabled = true,
            AutowrapMode = TextServer.AutowrapMode.Off,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _body.AddThemeFontSizeOverride("normal_font_size", _fontSize);
        _body.AddThemeColorOverride("default_color", _ink);
        _body.AddThemeConstantOverride("line_separation", 9);   // 行距放宽，长文不挤成一坨
        rightBox.AddChild(_body);
        _body.Resized += () => { RecomputeLayout(keepPage: true); Render(); };

        // 底部翻页条
        var nav = new HBoxContainer();
        nav.AddThemeConstantOverride("separation", 10);
        rightBox.AddChild(nav);

        nav.AddChild(MkBtn("◀ 上一章", PrevChapter));
        nav.AddChild(MkBtn("◀ 上一页", PrevPage));
        nav.AddChild(MkBtn("下一页 ▶", NextPage));
        nav.AddChild(MkBtn("下一章 ▶", NextChapter));

        _status = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Center };
        _status.AddThemeFontSizeOverride("font_size", 16);
        _status.AddThemeColorOverride("font_color", LabelMute);
        nav.AddChild(_status);

        nav.AddChild(MkBtn("A-", () => Zoom(-2)));
        nav.AddChild(MkBtn("A+", () => Zoom(+2)));
        nav.AddChild(MkBtn("行-", () => SetLineGap(_lineGap - 3)));
        nav.AddChild(MkBtn("行+", () => SetLineGap(_lineGap + 3)));

        var btnAuto = new Button { Text = "自动", CustomMinimumSize = new Vector2(112, 0) };
        StyleButton(btnAuto, _ink, 17);
        btnAuto.TooltipText = "自动翻页：关 → 6 秒/页 → 3 秒/页 → 1.5 秒/页";
        btnAuto.Pressed += CycleAuto;
        _autoBtn = btnAuto;
        nav.AddChild(btnAuto);

        var btnEnc = new Button { Text = "换编码", CustomMinimumSize = new Vector2(112, 0) };
        StyleButton(btnEnc, _ink, 17);
        btnEnc.TooltipText = "本地 txt 若是 GBK，UTF-8 读进来会乱码；点这里按 GB18030 重读";
        btnEnc.Pressed += ReloadEncoding;
        nav.AddChild(btnEnc);

        var hint = new Label
        {
            Text = "← → 翻页　·　PageUp / PageDown 跳章　·　Home / End 首末章　·　顶栏「导入」下载 txt　·　ESC 关闭（自动记进度）",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        hint.AddThemeFontSizeOverride("font_size", 15);
        hint.AddThemeColorOverride("font_color", new Color(CMute.R, CMute.G, CMute.B, 0.9f));
        hint.SetAnchorsPreset(LayoutPreset.BottomWide);
        hint.OffsetTop = -52; hint.OffsetBottom = -16;
        AddChild(hint);

        // 检索防抖：0.25s 内的连打只算最后一次（赛尔手册同款做法）
        _searchTimer = new Timer { OneShot = true, WaitTime = 0.25 };
        _searchTimer.Timeout += RunSearch;
        AddChild(_searchTimer);

        _book = GuNovelBook.All[0];
        LoadSave();
        _font = _body.GetThemeFont("normal_font");

        if (!_book.Ready) { ShowBookError(); return; }
        RestoreProgress();
        RebuildList();
        RecomputeLayout(false);
        Render();
    }

    private Button MkBtn(string text, Action on)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(112, 0) };
        StyleButton(b, _ink, 17);
        b.Pressed += on;
        return b;
    }

    // ── 皮肤（借鉴赛尔手册的 Style 层：配色常量 + FlatBox + 滚动条统一上色）──
    private Color InsetBgC => _night ? new Color(0.12f, 0.12f, 0.14f) : _inset;
    private Color LabelMute => _night ? new Color(0.66f, 0.64f, 0.60f) : CMute;

    private static StyleBoxFlat Box(Color fill, int radius = 0, Color? border = null, int bw = 1, int ph = 12, int pv = 8)
    {
        var b = new StyleBoxFlat
        {
            BgColor = fill,
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
            ContentMarginLeft = ph,
            ContentMarginRight = ph,
            ContentMarginTop = pv,
            ContentMarginBottom = pv,
        };
        if (border.HasValue && bw > 0) { b.BorderColor = border.Value; b.SetBorderWidthAll(bw); }
        return b;
    }

    private void StyleButton(Button b, Color textColor, int fontSize, Color? accent = null)
    {
        Color a = accent ?? CGold;
        b.AddThemeFontSizeOverride("font_size", fontSize);
        b.AddThemeColorOverride("font_color", textColor);
        b.AddThemeColorOverride("font_hover_color", a);
        b.AddThemeColorOverride("font_pressed_color", a);
        b.AddThemeColorOverride("font_hover_pressed_color", a);
        b.AddThemeColorOverride("font_focus_color", textColor);
        b.AddThemeStyleboxOverride("normal", Box(new Color(a.R, a.G, a.B, 0.08f), 4, new Color(a.R, a.G, a.B, 0.35f), 1, 12, 6));
        b.AddThemeStyleboxOverride("hover", Box(new Color(a.R, a.G, a.B, 0.18f), 4, a, 1, 12, 6));
        b.AddThemeStyleboxOverride("pressed", Box(new Color(a.R, a.G, a.B, 0.30f), 4, a, 2, 12, 6));
        b.AddThemeStyleboxOverride("hover_pressed", Box(new Color(a.R, a.G, a.B, 0.30f), 4, a, 2, 12, 6));
        b.AddThemeStyleboxOverride("focus", Box(new Color(0, 0, 0, 0), 4, null, 0, 12, 6));
    }

    private void StyleLineEdit(LineEdit e, int fontSize)
    {
        e.AddThemeFontSizeOverride("font_size", fontSize);
        e.AddThemeColorOverride("font_color", _ink);
        e.AddThemeColorOverride("font_placeholder_color", LabelMute);
        e.AddThemeColorOverride("caret_color", CSeal);
        foreach (var k in new[] { "normal", "focus", "read_only" })
            e.AddThemeStyleboxOverride(k, Box(new Color(0, 0, 0, 0), 4, CGold, 1, 12, 6));
    }

    private static void StyleScrollBars(ScrollContainer c)
    {
        foreach (var bar in new ScrollBar[] { c.GetVScrollBar(), c.GetHScrollBar() })
        {
            if (bar is null) continue;
            bar.AddThemeStyleboxOverride("scroll", Box(new Color(CInk.R, CInk.G, CInk.B, 0.18f), 5, null, 0, 0, 0));
            bar.AddThemeStyleboxOverride("scroll_focus", Box(new Color(CInk.R, CInk.G, CInk.B, 0.18f), 5, null, 0, 0, 0));
            bar.AddThemeStyleboxOverride("grabber", Box(new Color(CMute.R, CMute.G, CMute.B, 0.85f), 5, null, 0, 0, 0));
            bar.AddThemeStyleboxOverride("grabber_highlight", Box(CGold, 5, null, 0, 0, 0));
            bar.AddThemeStyleboxOverride("grabber_pressed", Box(CSeal, 5, null, 0, 0, 0));
        }
    }

    /// <summary>左栏一行：目录条目、书签、命中都用它，选中时金边＋深字（赛尔手册的章节行做法）。</summary>
    private Button MakeRow(string text, bool active, Action on, int minH = 40)
    {
        var b = new Button
        {
            Text = text,
            ToggleMode = true,
            Alignment = HorizontalAlignment.Left,
            ClipText = true,
            CustomMinimumSize = new Vector2(0, minH),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = text,
        };
        b.AddThemeFontSizeOverride("font_size", 17);
        b.AddThemeColorOverride("font_color", LabelMute);
        b.AddThemeColorOverride("font_hover_color", _ink);
        b.AddThemeColorOverride("font_pressed_color", _ink);
        b.AddThemeColorOverride("font_hover_pressed_color", _ink);
        b.AddThemeColorOverride("font_focus_color", LabelMute);
        b.AddThemeStyleboxOverride("normal", Box(new Color(0, 0, 0, 0), 6, null, 0, 10, 4));
        b.AddThemeStyleboxOverride("hover", Box(new Color(CGold.R, CGold.G, CGold.B, 0.14f), 6, null, 0, 10, 4));
        b.AddThemeStyleboxOverride("pressed", Box(new Color(CGold.R, CGold.G, CGold.B, 0.26f), 6, CGold, 2, 10, 4));
        b.AddThemeStyleboxOverride("hover_pressed", Box(new Color(CGold.R, CGold.G, CGold.B, 0.26f), 6, CGold, 2, 10, 4));
        b.AddThemeStyleboxOverride("focus", Box(new Color(0, 0, 0, 0), 6, null, 0, 10, 4));
        b.SetPressedNoSignal(active);
        b.Pressed += on;
        return b;
    }

    /// <summary>
    /// 目录行（图鉴式缩略卡）：左一枚章号徽章，右标题，底下一行选中金边。
    /// 借用精灵图鉴那种「编号 + 名称」的条目排版，让 2341 章也能一眼定位。
    /// </summary>
    private Button MakeCardRow(int num, string title, bool active, Action on)
    {
        var b = new Button
        {
            ToggleMode = true,
            ClipText = true,
            CustomMinimumSize = new Vector2(0, 46),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = title,
        };
        b.AddThemeStyleboxOverride("normal", Box(new Color(0, 0, 0, 0), 6, null, 0, 6, 3));
        b.AddThemeStyleboxOverride("hover", Box(new Color(CGold.R, CGold.G, CGold.B, 0.14f), 6, null, 0, 6, 3));
        b.AddThemeStyleboxOverride("pressed", Box(new Color(CGold.R, CGold.G, CGold.B, 0.26f), 6, CGold, 2, 6, 3));
        b.AddThemeStyleboxOverride("hover_pressed", Box(new Color(CGold.R, CGold.G, CGold.B, 0.26f), 6, CGold, 2, 6, 3));
        b.AddThemeStyleboxOverride("focus", Box(new Color(0, 0, 0, 0), 6, null, 0, 6, 3));
        b.SetPressedNoSignal(active);

        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.SetAnchorsPreset(LayoutPreset.FullRect);
        row.OffsetLeft = 10; row.OffsetRight = -8;
        row.AddThemeConstantOverride("separation", 10);
        b.AddChild(row);

        var badge = new PanelContainer
        {
            CustomMinimumSize = new Vector2(58, 32),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        badge.AddThemeStyleboxOverride("panel", Box(
            new Color(CSeal.R, CSeal.G, CSeal.B, active ? 0.85f : 0.14f), 4,
            new Color(CSeal.R, CSeal.G, CSeal.B, active ? 0.95f : 0.45f), 1, 4, 2));
        var numLabel = new Label
        {
            Text = num.ToString("0000"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        numLabel.AddThemeFontSizeOverride("font_size", 15);
        numLabel.AddThemeColorOverride("font_color", active ? new Color(0.99f, 0.95f, 0.87f) : CSeal);
        badge.AddChild(numLabel);
        row.AddChild(badge);

        var t = new Label
        {
            Text = title,
            VerticalAlignment = VerticalAlignment.Center,
            ClipText = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        t.AddThemeFontSizeOverride("font_size", 17);
        t.AddThemeColorOverride("font_color", active ? (_night ? new Color(0.95f, 0.85f, 0.62f) : CInk) : LabelMute);
        row.AddChild(t);

        b.Pressed += on;
        return b;
    }

    private static void RefreshTabButtons(Node tabs, int active)
    {
        int i = 0;
        foreach (var c in tabs.GetChildren())
        {
            if (c is Button b) { b.SetPressedNoSignal(i == active); i++; }
        }
    }

    /// <summary>重建书架按钮（下载/导入后书变多，得能刷新）。</summary>
    private void RebuildBookBar()
    {
        if (_bookBar is null || !GodotObject.IsInstanceValid(_bookBar)) return;
        foreach (var c in _bookBar.GetChildren()) { _bookBar.RemoveChild(c); c.QueueFree(); }
        _bookBtns.Clear();
        foreach (var b in GuNovelBook.All)
        {
            var book = b;
            var btn = new Button
            {
                Text = book.Ready ? book.Title : (book.Title + "（缺文件）"),
                CustomMinimumSize = new Vector2(132, 0),
                ToggleMode = true,
                TooltipText = book.Ready
                    ? (book.ChapterCount + " 节" + (book.VolTitles.Count > 0 ? " · " + book.VolTitles.Count + " 卷" : "") + "\n" + book.SourcePath)
                    : (book.Error ?? ""),
            };
            StyleButton(btn, _ink, 18);
            btn.ButtonPressed = _book is not null && book.Id == _book.Id;
            btn.Pressed += () => { SwitchBook(book); RefreshBookButtons(_book.Id); };
            _bookBar.AddChild(btn);
            _bookBtns[book.Id] = btn;
        }
    }

    private void RefreshBookButtons(string activeId)
    {
        foreach (var kv in _bookBtns)
            if (GodotObject.IsInstanceValid(kv.Value)) kv.Value.SetPressedNoSignal(kv.Key == activeId);
    }

    // ── 导入：填 txt 直链，下载后自动上架 ──
    private void OpenDownloadDialog()
    {
        if (_dlg is not null && GodotObject.IsInstanceValid(_dlg)) { _dlg.QueueFree(); _dlg = null; return; }

        var dlg = new Panel { Position = new Vector2(500, 300), Size = new Vector2(880, 330), ZIndex = 20 };
        dlg.AddThemeStyleboxOverride("panel", Box(new Color(0.965f, 0.945f, 0.90f), 10, CGold, 2, 26, 22));
        AddChild(dlg);
        _dlg = dlg;

        var v = new VBoxContainer { MouseFilter = MouseFilterEnum.Pass };
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.OffsetLeft = 26; v.OffsetRight = -26; v.OffsetTop = 20; v.OffsetBottom = -20;
        v.AddThemeConstantOverride("separation", 10);
        dlg.AddChild(v);

        var title = new Label { Text = "导入小说 · 下载 txt" };
        title.AddThemeFontSizeOverride("font_size", 22);
        title.AddThemeColorOverride("font_color", CSeal);
        v.AddChild(title);

        var tip = new Label
        {
            Text = "填一个 .txt 直链（http/https）。下载后存进 user://novel/，书架里立刻出现；UTF-8 与 GBK 都认。",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        tip.AddThemeFontSizeOverride("font_size", 15);
        tip.AddThemeColorOverride("font_color", CMute);
        v.AddChild(tip);

        _dlUrl = new LineEdit { PlaceholderText = "https://…/蛊真人.txt", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        StyleLineEdit(_dlUrl, 17);
        v.AddChild(_dlUrl);

        _dlName = new LineEdit { PlaceholderText = "书架上的书名（可留空，自动从链接或正文首行取）", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        StyleLineEdit(_dlName, 17);
        v.AddChild(_dlName);

        _dlStatus = new Label { Text = "" };
        _dlStatus.AddThemeFontSizeOverride("font_size", 15);
        _dlStatus.AddThemeColorOverride("font_color", CMute);
        v.AddChild(_dlStatus);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        var go = new Button { Text = "下载并上架", CustomMinimumSize = new Vector2(180, 0) };
        StyleButton(go, CSeal, 18);
        go.Pressed += StartDownload;
        var cancel = new Button { Text = "取消", CustomMinimumSize = new Vector2(120, 0) };
        StyleButton(cancel, _ink, 18);
        cancel.Pressed += () => { dlg.QueueFree(); _dlg = null; };
        row.AddChild(go);
        row.AddChild(cancel);
        v.AddChild(row);

        _dlUrl.GrabFocus();
    }

    private void SetDlStatus(string msg)
    {
        if (_dlStatus is not null && GodotObject.IsInstanceValid(_dlStatus)) _dlStatus.Text = msg;
        GD.Print("[蛊界书阁] " + msg);
    }

    private void StartDownload()
    {
        string url = _dlUrl?.Text.Trim() ?? "";
        if (!(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
        {
            SetDlStatus("要填 http/https 开头的 txt 直链");
            return;
        }
        SetDlStatus("正在下载…");

        var http = new HttpRequest { Timeout = 30 };
        AddChild(http);
        http.RequestCompleted += (long result, long code, string[] headers, byte[] body) =>
        {
            try
            {
                if (result != (long)HttpRequest.Result.Success) { SetDlStatus("下载失败（结果码 " + result + "），检查网络或链接"); return; }
                if (code < 200 || code >= 300) { SetDlStatus("服务器返回 " + code + "，多半需要登录或不是直链"); return; }
                if (body is null || body.Length == 0) { SetDlStatus("下到的内容是空的"); return; }

                string text = DecodeBytes(body);
                if (text.Length < 2000) { SetDlStatus("只下到 " + text.Length + " 字，不像整本（可能下的是网页）"); return; }

                string name = SafeName(_dlName?.Text ?? "", url);
                DirAccess.MakeDirRecursiveAbsolute("user://novel");
                string path = "user://novel/" + name;
                using (var f = FileAccess.Open(path, FileAccess.ModeFlags.Write))
                {
                    if (f is null) { SetDlStatus("写文件失败：" + FileAccess.GetOpenError()); return; }
                    f.StoreString(text);
                }

                GuNovelBook.Invalidate();
                RebuildBookBar();
                var book = GuNovelBook.ById(GuNovelBook.IdOf(name));
                SwitchBook(book);
                RebuildBookBar();
                SetDlStatus(book.Ready
                    ? ("已上架：" + book.Title + "　" + book.ChapterCount + " 节" + (book.VolTitles.Count > 0 ? " · " + book.VolTitles.Count + " 卷" : ""))
                    : ("已存盘但解析失败：" + (book.Error ?? "")));
            }
            catch (Exception e) { SetDlStatus("出错：" + e.Message); }
            finally { http.QueueFree(); }
        };

        var err = http.Request(url);
        if (err != Error.Ok) { SetDlStatus("请求没发出去：" + err); http.QueueFree(); }
    }

    private static string SafeName(string want, string url)
    {
        string s = want.Trim();
        if (s.Length == 0)
        {
            string clean = url.Split('?')[0].Split('#')[0].TrimEnd('/');
            int slash = clean.LastIndexOf('/');
            s = slash >= 0 ? clean[(slash + 1)..] : clean;
            try { s = Uri.UnescapeDataString(s); } catch { }
        }
        var sb = new StringBuilder();
        foreach (char c in s)
            if (!(c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' or '\n' or '\r' or '\t')) sb.Append(c);
        s = sb.ToString().Trim().TrimEnd('.');
        if (s.Length == 0) s = "downloaded_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
        if (s.Length > 60) s = s[..60];
        if (!s.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) s += ".txt";
        return s;
    }

    /// <summary>先看 BOM，再试严格 UTF-8，最后按 GB18030 兜（老 txt 多半是 GBK）。</summary>
    private static string DecodeBytes(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
            return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        try { return new UTF8Encoding(false, true).GetString(b); }
        catch { }
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(936).GetString(b);
        }
        catch { }
        return Encoding.UTF8.GetString(b);
    }

    private void RestartSearchTimer()
    {
        if (_searchTimer is null || !GodotObject.IsInstanceValid(_searchTimer)) return;
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    /// <summary>把 1880×1064 的设计画布等比缩放居中到窗口（封顶 1.0，不放大）。</summary>
    internal static void FitCanvas(Control canvas, Control host)
    {
        if (canvas is null || host is null || !GodotObject.IsInstanceValid(canvas)) return;
        var vp = host.GetViewportRect().Size;
        float w = host.Size.X > 10 ? host.Size.X : vp.X;
        float h = host.Size.Y > 10 ? host.Size.Y : vp.Y;
        if (w <= 10 || h <= 10) return;
        float s = Mathf.Min(1f, Mathf.Min((w - 12f) / DesignW, (h - 12f) / DesignH));
        if (s <= 0) s = 0.5f;
        canvas.PivotOffset = new Vector2(DesignW / 2f, DesignH / 2f);
        canvas.Scale = new Vector2(s, s);
    }

    // ── 书 / 章节 ──
    private void SwitchBook(GuNovelBook b)
    {
        SaveProgress();
        _book = b;
        _tab = 0; _query = ""; _hits.Clear(); _tocPage = 0;
        if (!b.Ready) { ShowBookError(); return; }
        RestoreProgress();
        _pages.Clear();
        RebuildList();
        RecomputeLayout(false);
        Render();
    }

    private void ShowBookError()
    {
        _crumb.Text = "正文缺失";
        _body.Text = "[color=#a02521]" + (Esc(_book.Error ?? "未知原因")) + "[/color]\n\n"
                   + "[color=#6d6359]把 guzhenren.txt / renzu.txt（UTF-8 纯文本）放到模组目录下的 novel\\ 文件夹即可。[/color]";
        _status.Text = "";
    }

    // ── 分页 ──
    private float CharW(char c)
    {
        if (_charW.TryGetValue(c, out var w)) return w;
        if (_font is null || !GodotObject.IsInstanceValid(_font))
        {
            _font = _body.GetThemeFont("normal_font")!;
            if (_font is null) { _charW[c] = _fontSize * 0.5f; return _fontSize * 0.5f; }
        }
        try { w = _font.GetStringSize(c.ToString(), HorizontalAlignment.Left, -1, _fontSize).X; }
        catch { w = _fontSize * 0.5f; }
        if (w <= 0) w = _fontSize * 0.5f;
        _charW[c] = w;
        return w;
    }

    private void RecomputeLayout(bool keepPage)
    {
        float w = Math.Max(80, _body.Size.X - 8);
        float h = Math.Max(60, _body.Size.Y - 12);
        var nsig = (_fontSize, (int)w, (int)h);
        if (nsig == _sig && _pages.Count > 0) return;
        _sig = nsig;
        _lineW = w;
        // 行高必须与 RichTextLabel 的 line_separation 对齐（主题里设 9），否则页尾会被裁掉
        try { _lineH = _font.GetHeight(_fontSize) + _lineGap; } catch { _lineH = _fontSize * 1.6f; }
        if (_lineH <= 0) _lineH = _fontSize * 1.6f;
        _charW.Clear();
        BuildPages();
        if (!keepPage) _page = 0;
    }

    private int LinesPerPage => Math.Max(1, (int)Math.Floor((_body.Size.Y - 6) / _lineH));

    private void BuildPages()
    {
        _pages = new List<int>();
        if (!_book.Ready || _lineW <= 0) return;
        int ch = _chapter;
        int start = _book.ChapStart[ch];
        int end = _book.ChapterEnd(ch);
        int maxLines = LinesPerPage;
        var txt = _book.Text;
        _pages.Add(start);
        int pos = start, lines = 0;
        float x = 0;
        while (pos < end)
        {
            char c = txt[pos];
            if (c == '\n') { pos++; lines++; x = 0; if (lines >= maxLines && pos < end) { _pages.Add(pos); lines = 0; } continue; }
            if (c == '\r') { pos++; continue; }
            float cw = CharW(c);
            if (x > 0 && x + cw > _lineW)
            {
                lines++; x = 0;
                if (lines >= maxLines) { _pages.Add(pos); lines = 0; }
                continue;
            }
            x += cw; pos++;
        }
    }

    private void Render()
    {
        if (!_book.Ready) return;
        if (_pages.Count == 0) BuildPages();
        if (_pages.Count == 0) return;
        _page = Math.Clamp(_page, 0, _pages.Count - 1);
        int s = _pages[_page];
        int e = _page + 1 < _pages.Count ? _pages[_page + 1] : _book.ChapterEnd(_chapter);
        if (e <= s) e = Math.Min(_book.Text.Length, s + 1);
        _offset = s;

        string page = WrapSlice(s, e);
        page = Esc(page);
        if (_query.Length > 0)
        {
            string q = Esc(_query);
            if (q.Length > 0) page = page.Replace(q, "[bgcolor=#f0d78c][color=#a02521][b]" + q + "[/b][/color][/bgcolor]");
        }

        string vol = _book.VolTitleOf(_chapter);
        _crumb.Text = (vol.Length > 0 ? vol + "　·　" : "") + _book.ChapTitle[_chapter];
        _body.Text = page;
        string volTag = vol.Length > 0 ? ("第 " + (_book.VolOf(_chapter) + 1) + " / " + _book.VolTitles.Count + " 卷　·　") : "";
        _status.Text = string.Format("{0}第 {1} / {2} 页　·　{3} / {4} 节　·　全书 {5:0.0}%",
            volTag, _page + 1, _pages.Count, _chapter + 1, _book.ChapterCount, _book.PercentOf(s));
        UpdateBookCounter();
    }

    /// <summary>把 [s,e) 这段排成带硬换行的文本（与分页同一套宽度口径）。</summary>
    private string WrapSlice(int s, int e)
    {
        var sb = new StringBuilder(e - s + 64);
        var txt = _book.Text;
        float x = 0;
        for (int pos = s; pos < e && pos < txt.Length; pos++)
        {
            char c = txt[pos];
            if (c == '\n') { sb.Append('\n'); x = 0; continue; }
            if (c == '\r') continue;
            float cw = CharW(c);
            if (x > 0 && x + cw > _lineW) { sb.Append('\n'); x = 0; }
            sb.Append(c); x += cw;
        }
        return sb.ToString();
    }

    private static string Esc(string s)
        => s.IndexOf('[') >= 0 ? s.Replace("[", "[lb]") : s;

    // ── 翻页 / 跳章 ──
    private void NextPage()
    {
        if (!_book.Ready) return;
        if (_page + 1 < _pages.Count) { _page++; Render(); return; }
        if (_chapter + 1 < _book.ChapterCount) { _chapter++; _page = 0; _pages.Clear(); RecomputeLayout(false); Render(); }
    }

    private void PrevPage()
    {
        if (!_book.Ready) return;
        if (_page > 0) { _page--; Render(); return; }
        if (_chapter > 0) { _chapter--; _pages.Clear(); RecomputeLayout(false); _page = Math.Max(0, _pages.Count - 1); Render(); }
    }

    private void NextChapter() { gotoChapter(_chapter + 1); }
    private void PrevChapter() { gotoChapter(_chapter - 1); }

    private void gotoChapter(int ch)
    {
        if (!_book.Ready) return;
        _chapter = Math.Clamp(ch, 0, _book.ChapterCount - 1);
        _page = 0; _pages.Clear();
        RecomputeLayout(false);
        Render();
        RebuildList();
    }

    private void gotoOffset(int off)
    {
        if (!_book.Ready) return;
        off = Math.Clamp(off, 0, Math.Max(0, _book.Text.Length - 1));
        _chapter = _book.ChapterOf(off);
        _pages.Clear();
        RecomputeLayout(false);
        int idx = 0;
        for (int i = 0; i < _pages.Count; i++) if (_pages[i] <= off) idx = i; else break;
        _page = idx;
        Render();
        RebuildList();
    }

    private void DoJump()
    {
        if (!_book.Ready) return;
        string raw = _jumpBox.Text.Trim();
        if (raw.Length == 0) return;

        if (raw.EndsWith("%", StringComparison.Ordinal) || raw.EndsWith("％", StringComparison.Ordinal))
        {
            string num = raw.TrimEnd('%', '％').Trim();
            if (double.TryParse(num, out double pct))
                gotoOffset((int)(_book.Text.Length * Math.Clamp(pct, 0, 100) / 100.0));
            else Toast("百分比要写数字，如 42%");
            return;
        }

        if (!GuNum.TryParse(raw, out int n, out bool isVol))
        {
            Toast("跳转写法：2000 / 第2000章 / 两千 / 第两千章 / 第3卷 / 42%");
            return;
        }

        if (isVol)
        {
            if (n > _book.VolTitles.Count)
            {
                Toast(_book.VolTitles.Count == 0 ? "这本书没有分卷" : "全书只有 " + _book.VolTitles.Count + " 卷");
                return;
            }
            gotoChapter(_book.FirstChapterOfVolume(n - 1));
            return;
        }

        if (n > _book.ChapterCount)
        {
            Toast("全书只有 " + _book.ChapterCount + " 节（没有第 " + n + " 节）");
            return;
        }
        gotoChapter(n - 1);
    }

    /// <summary>底部状态条临时顶一句话，下次翻页渲染时自然被覆盖。</summary>
    private void Toast(string msg)
    {
        if (_status is not null && GodotObject.IsInstanceValid(_status)) _status.Text = msg;
        GD.Print("[蛊界书阁] " + msg);
    }

    private void Zoom(int d)
    {
        int old = _fontSize;
        _fontSize = Math.Clamp(_fontSize + d, 12, 30);
        if (_fontSize == old) return;
        _body.AddThemeFontSizeOverride("normal_font_size", _fontSize);
        _sig = (0, 0, 0);
        string keep = _book.Ready ? _book.ChapTitle[_chapter] : "";
        _pages.Clear();
        RecomputeLayout(false);
        Render();
        if (keep.Length > 0) { }
    }

    /// <summary>行距（像素）：跟字号一样即时重排，不用重开面板。</summary>
    private void SetLineGap(int gap)
    {
        gap = Math.Clamp(gap, 0, 36);
        if (gap == _lineGap) return;
        _lineGap = gap;
        _body.AddThemeConstantOverride("line_separation", _lineGap);
        _sig = (0, 0, 0);
        _pages.Clear();
        RecomputeLayout(false);
        Render();
        Toast("行距 " + _lineGap + "px");
    }

    /// <summary>自动翻页：0 关 / 1 慢 6s / 2 中 3s / 3 快 1.5s（翻到底自动停）。</summary>
    private void CycleAuto()
    {
        _autoSpeed = (_autoSpeed + 1) % 4;
        if (_autoTimer is null || !GodotObject.IsInstanceValid(_autoTimer))
        {
            _autoTimer = new Timer { OneShot = false, WaitTime = 3.0 };
            _autoTimer.Timeout += () =>
            {
                if (!IsOpen || !_book.Ready) { _autoSpeed = 0; return; }
                NextPage();
            };
            AddChild(_autoTimer);
        }
        if (_autoSpeed == 0)
        {
            _autoTimer.Stop();
            if (_autoBtn is not null && GodotObject.IsInstanceValid(_autoBtn)) _autoBtn.Text = "自动";
            Toast("自动翻页：关");
            return;
        }
        double w = _autoSpeed == 1 ? 6.0 : _autoSpeed == 2 ? 3.0 : 1.5;
        _autoTimer.WaitTime = w;
        _autoTimer.Start();
        if (_autoBtn is not null && GodotObject.IsInstanceValid(_autoBtn)) _autoBtn.Text = "自动 " + w.ToString("0.#") + "s";
        Toast("自动翻页：" + w.ToString("0.#") + " 秒/页");
    }

    /// <summary>换编码重读：默认 UTF-8，坏了就按 GB18030 再来一遍。</summary>
    private void ReloadEncoding()
    {
        if (!_book.Ready && string.IsNullOrEmpty(_book.SourcePath)) { Toast("这本书还没读到文件"); return; }
        string err;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            err = _book.ReloadWith(Encoding.GetEncoding(936));
        }
        catch (Exception e) { Toast("换编码失败：" + e.Message); return; }
        if (err.Length > 0)
        {
            // GBK 也不对就退回 UTF-8，别把书读成空
            _book.ReloadWith(Encoding.UTF8);
            Toast("GB18030 没读通，已退回 UTF-8：" + err);
        }
        else Toast("已按 GB18030 重读：" + _book.ChapterCount + " 节");

        _chapter = 0; _page = 0; _pages.Clear();
        _sig = (0, 0, 0);
        RebuildList();
        RecomputeLayout(false);
        Render();
    }

    private void ToggleNight() => CycleTheme((_theme + 1) % 3);

    /// <summary>三套纸色：0 宣纸（原样）1 竹青（浅绿护眼）2 夜读（深底浅字）。</summary>
    private void CycleTheme(int idx)
    {
        _theme = ((idx % 3) + 3) % 3;
        _night = _theme == 2;
        switch (_theme)
        {
            case 1:
                _bg = new Color(0.855f, 0.885f, 0.83f);
                _ink = new Color(0.14f, 0.19f, 0.15f);
                _inset = new Color(0.81f, 0.85f, 0.79f);
                break;
            case 2:
                _bg = CNightBg;
                _ink = CNightInk;
                _inset = new Color(0.12f, 0.12f, 0.14f);
                break;
            default:
                _bg = CPaper;
                _ink = CInk;
                _inset = new Color(0.90f, 0.87f, 0.80f);
                break;
        }
        _bgRect.Color = _bg;
        _body.AddThemeColorOverride("default_color", _ink);
        _body.AddThemeColorOverride("normal_font_color", _ink);
        // 面板底色 / 行文字跟着换一套（不然夜读时左栏深字压深底看不见）
        _listBg?.AddThemeStyleboxOverride("panel", Box(InsetBgC, 8, CGold, 1, 0, 0));
        _rightBg?.AddThemeStyleboxOverride("panel", Box(InsetBgC, 8, CGold, 1, 18, 12));
        _bannerPanel?.AddThemeStyleboxOverride("panel",
            Box(new Color(CSeal.R, CSeal.G, CSeal.B, _night ? 0.30f : 0.14f), 4, null, 0, 14, 6));
        _crumb.AddThemeColorOverride("font_color", _night ? new Color(0.93f, 0.62f, 0.58f) : CSeal);
        _status.AddThemeColorOverride("font_color", LabelMute);
        if (_themeBtn is not null && GodotObject.IsInstanceValid(_themeBtn))
            _themeBtn.Text = _theme switch { 1 => "竹青", 2 => "夜读", _ => "宣纸" };
        RebuildList();
        if (_book.Ready) Render();
        GD.Print("[蛊界书阁] 主题切换为 " + _themeBtn?.Text);
    }

    // ── 左栏 ──
    private void RebuildList()
    {
        foreach (var c in _listBox.GetChildren()) c.QueueFree();
        _filter.PlaceholderText = _tab switch
        {
            0 => "筛选章节（2000 / 第两千章 / 第3卷 / 标题片段，回车直接跳）",
            1 => "筛选书签",
            _ => "筛选检索结果",
        };
        switch (_tab)
        {
            case 1: BuildMarks(); break;
            case 2: BuildHits(); break;
            default: BuildToc(); break;
        }
    }

    private const int TocPerPage = 60;

    private void BuildToc()
    {
        if (!_book.Ready) return;
        string q = _filter.Text.Trim();
        int want = 0;
        bool wantVol = false;
        bool numeric = q.Length > 0 && GuNum.TryParse(q, out want, out wantVol);

        var idxs = new List<int>();
        for (int i = 0; i < _book.ChapterCount; i++)
        {
            if (q.Length == 0) { idxs.Add(i); continue; }
            if (numeric)
            {
                if (wantVol)
                {
                    int v = _book.VolOf(i);
                    if (v >= 0 && v == want - 1) idxs.Add(i);
                }
                else if (i == want - 1) idxs.Add(i);
                continue;
            }
            if (_book.ChapTitle[i].Contains(q, StringComparison.Ordinal)) idxs.Add(i);
        }

        int pages = Math.Max(1, (idxs.Count + TocPerPage - 1) / TocPerPage);
        _tocPage = Math.Clamp(_tocPage, 0, pages - 1);

        if (idxs.Count == 0)
        {
            _listBox.AddChild(new Label { Text = numeric ? ("没有第 " + want + " 节（全书 " + _book.ChapterCount + " 节）") : "没有匹配的章节" });
            return;
        }

        if (pages > 1)
        {
            var nav = new HBoxContainer();
            nav.AddThemeConstantOverride("separation", 4);
            var prev = new Button { Text = "◀", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            prev.Pressed += () => { _tocPage--; RebuildList(); };
            var info = new Label
            {
                Text = (_tocPage + 1) + " / " + pages,
                HorizontalAlignment = HorizontalAlignment.Center,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            info.AddThemeFontSizeOverride("font_size", 13);
            var next = new Button { Text = "▶", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            next.Pressed += () => { _tocPage++; RebuildList(); };
            nav.AddChild(prev); nav.AddChild(info); nav.AddChild(next);
            _listBox.AddChild(nav);
        }

        int from = _tocPage * TocPerPage;
        int to = Math.Min(idxs.Count, from + TocPerPage);
        for (int k = from; k < to; k++)
        {
            int ch = idxs[k];
            // 卷首行：只在不过滤、且跨到新一卷时插一条（按卷分组，目录才看得出「共几卷」）
            if (q.Length == 0 && _book.VolOf(ch) >= 0 && (k == 0 || _book.VolOf(idxs[k - 1]) != _book.VolOf(ch)))
            {
                int vol = _book.VolOf(ch);
                int first = _book.FirstChapterOfVolume(vol);
                int last = (vol + 1 < _book.VolFirstChapter.Length ? _book.VolFirstChapter[vol + 1] : _book.ChapterCount) - 1;
                int capFirst = first;
                string vt = _book.VolTitles[vol];
                var head = MakeVolHeader(vt, (last - first + 1) + " 节 · 点此从卷首读");
                head.GuiInput += (InputEvent ev) =>
                {
                    if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
                        gotoChapter(capFirst);
                };
                _listBox.AddChild(head);
            }
            int captured = ch;
            _listBox.AddChild(MakeCardRow(ch + 1, _book.ChapTitle[ch], ch == _chapter, () => gotoChapter(captured)));
        }
    }

    /// <summary>目录里的卷条：朱底描金、右侧标节数，点一下从卷首读。</summary>
    private Control MakeVolHeader(string title, string sub)
    {
        var p = new PanelContainer { CustomMinimumSize = new Vector2(0, 34), MouseFilter = MouseFilterEnum.Stop };
        p.AddThemeStyleboxOverride("panel", Box(new Color(CSeal.R, CSeal.G, CSeal.B, _night ? 0.34f : 0.13f), 4, CGold, 1, 10, 4));
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        p.AddChild(row);
        var l = new Label
        {
            Text = "❖ " + title,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        l.AddThemeFontSizeOverride("font_size", 16);
        l.AddThemeColorOverride("font_color", _night ? new Color(0.96f, 0.84f, 0.58f) : CSeal);
        row.AddChild(l);
        var s = new Label { Text = sub, MouseFilter = MouseFilterEnum.Ignore };
        s.AddThemeFontSizeOverride("font_size", 13);
        s.AddThemeColorOverride("font_color", LabelMute);
        row.AddChild(s);
        return p;
    }

    private void BuildMarks()
    {
        string q = _filter.Text.Trim();
        int shown = 0;
        foreach (var m in Marks)
        {
            if (m.Book != _book.Id) continue;
            string line = _book.ChapTitle.Length > m.Chapter && m.Chapter >= 0 ? _book.ChapTitle[m.Chapter] : ("第 " + (m.Chapter + 1) + " 节");
            string label = line + "　·　" + m.Text.Replace("\n", " ");
            if (q.Length > 0 && !label.Contains(q, StringComparison.Ordinal)) continue;
            shown++;
            var b = new Button
            {
                Text = label,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, 28),
                ClipText = true,
                TooltipText = "左键跳转　·　右键删除",
            };
            b.AddThemeFontSizeOverride("font_size", 13);
            var captured = m;
            b.Pressed += () => gotoOffset(captured.Offset);
            b.GuiInput += (InputEvent e) =>
            {
                if (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Right)
                {
                    Marks.Remove(captured);
                    SaveProgress();
                    RebuildList();
                }
            };
            _listBox.AddChild(b);
        }
        if (shown == 0) _listBox.AddChild(new Label { Text = "还没有书签。正文里点「加书签」即可。" });
    }

    private void BuildHits()
    {
        if (_hits.Count == 0)
        {
            _listBox.AddChild(new Label { Text = _query.Length == 0 ? "在顶部输入关键词后点「检索」" : "没有命中" });
            return;
        }
        int shown = 0;
        foreach (var h in _hits)
        {
            int ch = _book.ChapterOf(h.Off);
            var b = new Button
            {
                Text = _book.ChapTitle[ch] + "\n" + h.Snippet,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, 46),
                ClipText = true,
            };
            b.AddThemeFontSizeOverride("font_size", 13);
            b.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            int off = h.Off;
            b.Pressed += () => gotoOffset(off);
            _listBox.AddChild(b);
            if (++shown >= 300) break;
        }
        if (_hits.Count > shown)
            _listBox.AddChild(new Label { Text = "仅显示前 " + shown + " 条（共 " + _hits.Count + " 条），请换更精确的词" });
    }

    // ── 检索 ──
    private void RunSearch()
    {
        if (!_book.Ready) return;
        _query = _searchBox.Text.Trim();
        _hits.Clear();
        _tab = 2;
        if (_query.Length == 0) { RebuildList(); return; }
        string t = _book.Text;
        int from = 0, count = 0;
        while (count < 2000)
        {
            int p = t.IndexOf(_query, from, StringComparison.Ordinal);
            if (p < 0) break;
            int s = Math.Max(0, p - 18);
            int len = Math.Min(t.Length - s, _query.Length + 40);
            string snip = t.Substring(s, len).Replace("\r", "").Replace("\n", " ");
            _hits.Add((p, snip));
            count++;
            from = p + Math.Max(1, _query.Length);
        }
        GD.Print("[蛊界书阁] 检索「" + _query + "」命中 " + _hits.Count + " 处");
        RebuildList();
        if (_hits.Count > 0) gotoOffset(_hits[0].Off);
    }

    // ── 书签 / 进度 ──
    private void AddMark()
    {
        if (!_book.Ready) return;
        int s = _offset;
        int len = Math.Min(28, _book.Text.Length - s);
        string snip = len > 0 ? _book.Text.Substring(s, len).Replace("\r", "").Replace("\n", " ") : "";
        Marks.Add(new Bookmark { Book = _book.Id, Chapter = _chapter, Offset = s, Text = snip });
        SaveProgress();
        _tab = 1;
        RebuildList();
        GD.Print("[蛊界书阁] 已加书签：" + _book.ChapTitle[_chapter]);
    }

    private void RestoreProgress()
    {
        var key = _book.Id;
        foreach (var kv in _progress)
        {
            if (kv.Key == key) { _chapter = Math.Clamp(kv.Value.Chapter, 0, Math.Max(0, _book.ChapterCount - 1)); return; }
        }
        _chapter = 0;
    }

    private readonly Dictionary<string, Progress> _progress = new();

    private void LoadSave()
    {
        try
        {
            if (!FileAccess.FileExists(SavePath)) return;
            using var f = FileAccess.Open(SavePath, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var dto = JsonSerializer.Deserialize<SaveFile>(f.GetAsText());
            if (dto is null) return;
            foreach (var kv in dto.Progress) _progress[kv.Key] = kv.Value;
            Marks.Clear();
            Marks.AddRange(dto.Marks);
        }
        catch (Exception e) { GD.PrintErr("[蛊界书阁] 读进度失败: " + e.Message); }
    }

    internal void SaveProgress()
    {
        try
        {
            if (_book is not null && _book.Ready)
                _progress[_book.Id] = new Progress { Chapter = _chapter, Offset = _offset };
            var dto = new SaveFile { Progress = _progress, Marks = Marks };
            using var f = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write);
            if (f is null) return;
            f.StoreString(JsonSerializer.Serialize(dto));
        }
        catch (Exception e) { GD.PrintErr("[蛊界书阁] 存进度失败: " + e.Message); }
    }

    /// <summary>遗物角标显示"读到第几节"，让玩家在背包里就能看到进度。</summary>
    private void UpdateBookCounter()
    {
        try { GuNovelRelic.ReadChapter = _chapter + 1; } catch { }
    }

    // ── 键鼠 ──
    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey k || !k.Pressed || k.Echo) return;
        switch (k.Keycode)
        {
            case Key.Escape: Close(); GetViewport()?.SetInputAsHandled(); return;
            case Key.Left: PrevPage(); GetViewport()?.SetInputAsHandled(); return;
            case Key.Right: NextPage(); GetViewport()?.SetInputAsHandled(); return;
            case Key.Pageup: PrevChapter(); GetViewport()?.SetInputAsHandled(); return;
            case Key.Pagedown: NextChapter(); GetViewport()?.SetInputAsHandled(); return;
            case Key.Home: gotoChapter(0); GetViewport()?.SetInputAsHandled(); return;
            case Key.End: gotoChapter(_book.ChapterCount - 1); GetViewport()?.SetInputAsHandled(); return;
        }
    }
}

/// <summary>
/// 四角卷草：纯 _Draw 画的角标（两根金线 + 小菱形），不依赖任何贴图，
/// 借赛尔手册「四角卷草」的观感但零美术资源、零 pck 改动。
/// </summary>
public sealed partial class GuOrnament : Control
{
    private static readonly Color Gold = new(0.55f, 0.42f, 0.15f, 0.85f);
    private static readonly Color GoldSoft = new(0.55f, 0.42f, 0.15f, 0.45f);

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }

    public override void _Draw()
    {
        var s = Size;
        if (s.X < 40 || s.Y < 40) return;
        const float len = 120f;   // 角线长度
        const float inset = 10f;  // 距边
        const float th = 2f;      // 线宽

        // 四个角：L 形双线 + 菱形坠
        DrawCorner(new Vector2(inset, inset), 1, 1);
        DrawCorner(new Vector2(s.X - inset, inset), -1, 1);
        DrawCorner(new Vector2(inset, s.Y - inset), 1, -1);
        DrawCorner(new Vector2(s.X - inset, s.Y - inset), -1, -1);

        // 顶/底细金线（描书本的天头地脚）
        DrawLine(new Vector2(inset + len + 16, inset), new Vector2(s.X - inset - len - 16, inset), GoldSoft, 1f, true);
        DrawLine(new Vector2(inset + len + 16, s.Y - inset), new Vector2(s.X - inset - len - 16, s.Y - inset), GoldSoft, 1f, true);

        void DrawCorner(Vector2 o, int dx, int dy)
        {
            var a = new Vector2(o.X + dx * len, o.Y);
            var b = new Vector2(o.X, o.Y + dy * len);
            DrawLine(o, a, Gold, th, true);
            DrawLine(o, b, Gold, th, true);
            // 内缩一圈的细线，做出双线框的厚度
            var o2 = new Vector2(o.X + dx * 5, o.Y + dy * 5);
            DrawLine(o2, new Vector2(o2.X + dx * (len - 26), o2.Y), GoldSoft, 1f, true);
            DrawLine(o2, new Vector2(o2.X, o2.Y + dy * (len - 26)), GoldSoft, 1f, true);
            // 菱形坠
            var c = new Vector2(o.X + dx * 16, o.Y + dy * 16);
            DrawPolyline(new[]
            {
                new Vector2(c.X, c.Y - 5), new Vector2(c.X + 5, c.Y),
                new Vector2(c.X, c.Y + 5), new Vector2(c.X - 5, c.Y), new Vector2(c.X, c.Y - 5),
            }, Gold, 1.5f, true);
        }
    }
}
