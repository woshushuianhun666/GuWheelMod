using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GuWheelMod.GuSystem;

/// <summary>一条志。Head 是抬头（第几层、什么房间），Body 是那句话本身。</summary>
public sealed class GuChLine
{
    public string Channel = "";
    public int Floor;
    public string Head = "";
    public string Body = "";

    public GuChLine() { }
    public GuChLine(string channel, int floor, string head, string body)
    {
        Channel = channel; Floor = floor; Head = head; Body = body;
    }

    /// <summary>给人看的一行：抬头在前，正文换行缩进。</summary>
    public string Render() => string.IsNullOrEmpty(Head) ? Body : Head + "\n　" + Body;

    public override string ToString() => "[" + Channel + "·" + Floor + "] " + Render();
}

/// <summary>一个志通道的定义。</summary>
public sealed class GuChChannel
{
    public string Id = "";
    public string Zh = "";
    public string En = "";
    public string HeadFmt = "";
    public int Cap;
    /// <summary>本通道的行长上限。0 = 跟全局 MaxLineZh。
    /// 为什么按通道放开：气泡一句话压在屏幕上，30 字到头；
    /// 志是翻看时读的，战志还得装「战报句 + 打了X挨了Y倒了Z」，30 字必然截掉数字尾巴。</summary>
    public int MaxZh;
    /// <summary>按房间类型分组的话（冒险志）。</summary>
    public Dictionary<string, List<string>> Lines = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>按战报档分组的话（战斗志）。</summary>
    public Dictionary<string, List<string>> Verdicts = new(StringComparer.OrdinalIgnoreCase);
    public string TailFmt = "";
}

/// <summary>三志表：TPS 一条 json，纯数据。</summary>
public sealed class GuChronicleTable
{
    public string Schema = "";
    public Dictionary<string, int> Caps = new(StringComparer.OrdinalIgnoreCase);
    public List<GuChChannel> Channels = new();
    public Dictionary<string, string> RoomNames = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>台词类别前缀 → 系统志抬头的中文短标签（bind→契、sys→天机、shop→货摊）。</summary>
    public Dictionary<string, string> SysLabels = new(StringComparer.OrdinalIgnoreCase);
    public int PageSize = 8;
    public int MaxLineZh = 30;
    public int AdvPerRoom = 1;
    public int CmbPerCombat = 1;

    public GuChChannel? Find(string id)
    {
        foreach (var c in Channels)
            if (string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) return c;
        return null;
    }

    public int CapOf(string id)
    {
        if (Caps.TryGetValue(id, out int v) && v > 0) return v;
        var c = Find(id);
        return c is not null && c.Cap > 0 ? c.Cap : 120;
    }

    public string RoomNameOf(string key)
    {
        if (!string.IsNullOrEmpty(key) && RoomNames.TryGetValue(key, out var v)) return v;
        return RoomNames.TryGetValue("unknown", out var u) ? u : "无名处";
    }

    /// <summary>某通道的行长上限：通道自己声明优先，否则跟全局。</summary>
    public int LimitOf(string id)
    {
        var c = Find(id);
        if (c is not null && c.MaxZh > 0) return c.MaxZh;
        return MaxLineZh > 0 ? MaxLineZh : 30;
    }

    /// <summary>台词类别 → 系统志中文抬头。整串优先，其次取「.」前段，最后回落「天机」。</summary>
    public string SysLabelOf(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) return "天机";
        string cat = category!.Trim();
        if (SysLabels.TryGetValue(cat, out var exact) && !string.IsNullOrEmpty(exact)) return exact;
        int dot = cat.IndexOf('.');
        if (dot > 0 && SysLabels.TryGetValue(cat.Substring(0, dot), out var head) && !string.IsNullOrEmpty(head))
            return head;
        return "天机";
    }

    public static GuChronicleTable Load(string path) => Parse(File.ReadAllText(path));

    public static GuChronicleTable Parse(string json) => Parse(JsonDocument.Parse(json).RootElement);

    public static GuChronicleTable Parse(JsonElement root)
    {
        var t = new GuChronicleTable();
        if (root.TryGetProperty("schema", out var sc)) t.Schema = sc.GetString() ?? "";
        if (!string.Equals(t.Schema, "gu_system_chronicle_v1", StringComparison.Ordinal))
            throw new InvalidDataException("三志表 schema 不对：期望 gu_system_chronicle_v1，实际 " + t.Schema);

        if (root.TryGetProperty("caps", out var caps) && caps.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in caps.EnumerateObject())
                if (p.Value.TryGetInt32(out int n)) t.Caps[p.Name] = n;
        }

        if (root.TryGetProperty("roomNames", out var rn) && rn.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in rn.EnumerateObject())
                t.RoomNames[p.Name] = p.Value.GetString() ?? "";
        }

        if (root.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Object)
        {
            if (rules.TryGetProperty("pageSize", out var ps) && ps.TryGetInt32(out int a)) t.PageSize = a;
            if (rules.TryGetProperty("maxLineZh", out var ml) && ml.TryGetInt32(out int b)) t.MaxLineZh = b;
            if (rules.TryGetProperty("advPerRoom", out var ar) && ar.TryGetInt32(out int c)) t.AdvPerRoom = c;
            if (rules.TryGetProperty("cmbPerCombat", out var cc) && cc.TryGetInt32(out int d)) t.CmbPerCombat = d;
        }

        if (!root.TryGetProperty("channels", out var chs) || chs.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("三志表缺 channels 数组");

        foreach (var ce in chs.EnumerateArray())
        {
            var ch = new GuChChannel();
            if (ce.TryGetProperty("id", out var id)) ch.Id = id.GetString() ?? "";
            if (ce.TryGetProperty("zh", out var zh)) ch.Zh = zh.GetString() ?? "";
            if (ce.TryGetProperty("en", out var en)) ch.En = en.GetString() ?? "";
            if (ce.TryGetProperty("headFmt", out var hf)) ch.HeadFmt = hf.GetString() ?? "";
            if (ce.TryGetProperty("tailFmt", out var tf)) ch.TailFmt = tf.GetString() ?? "";
            if (ce.TryGetProperty("maxZh", out var mz) && mz.TryGetInt32(out int mzv)) ch.MaxZh = mzv;

            if (ce.TryGetProperty("lines", out var ls) && ls.ValueKind == JsonValueKind.Object)
                foreach (var p in ls.EnumerateObject())
                    ch.Lines[p.Name] = ReadLines(p.Value);

            if (ce.TryGetProperty("verdicts", out var vs) && vs.ValueKind == JsonValueKind.Object)
                foreach (var p in vs.EnumerateObject())
                    ch.Verdicts[p.Name] = ReadLines(p.Value);

            if (ce.TryGetProperty("labelMap", out var lm) && lm.ValueKind == JsonValueKind.Object)
                foreach (var p in lm.EnumerateObject())
                    t.SysLabels[p.Name] = p.Value.GetString() ?? "";

            if (string.IsNullOrEmpty(ch.Id))
                throw new InvalidDataException("三志表某通道缺 id");
            if (ch.Lines.Count == 0 && ch.Verdicts.Count == 0 && ch.Id != "sys")
                throw new InvalidDataException("三志通道 " + ch.Id + " 一句话都没有");

            ch.Cap = t.CapOf(ch.Id);
            t.Channels.Add(ch);
        }

        if (t.Channels.Count == 0) throw new InvalidDataException("三志表 channels 是空的");
        if (t.PageSize <= 0) t.PageSize = 8;
        if (t.MaxLineZh <= 0) t.MaxLineZh = 30;
        return t;
    }

    private static List<string> ReadLines(JsonElement arr)
    {
        var list = new List<string>();
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in arr.EnumerateArray())
        {
            string s = e.GetString() ?? "";
            if (s.Trim().Length > 0) list.Add(s);
        }
        return list;
    }
}

/// <summary>
/// 三志层：冒险志 / 战志 / 系统志。
///
/// 为什么单独一层：盘账层（GuLedger）给的是**数字**，流水（GuVoice）给的是**系统说过的话**，
/// 两者都不是「玩家自己的传记」。三志层补的就是这个缺口 —— 让玩家跑完一局能翻出
/// 「我在第 4 层推开门，里面的东西醒了」这种句子，而不是「combat.turns=6」。
///
/// 三条通道各自环形，不互相挤。存档串用三个不可见分隔符，避开中文与 JSON 转义。
/// </summary>
public sealed class GuChronicle
{
    private const char SepField = '\u0001';
    private const char SepRow = '\u0002';
    private const char SepChan = '\u0003';

    public GuChronicleTable Table { get; }
    public string LastError { get; private set; } = "";

    private readonly Dictionary<string, List<GuChLine>> _lines = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _cursor = new(StringComparer.OrdinalIgnoreCase);
    private int _salt;
    private readonly Action<string>? _log;

    public GuChronicle(GuChronicleTable table, Action<string>? log = null)
    {
        Table = table ?? throw new ArgumentNullException(nameof(table));
        _log = log;
        foreach (var c in table.Channels) _lines[c.Id] = new List<GuChLine>();
    }

    public int CountOf(string channel) =>
        _lines.TryGetValue(channel, out var l) ? l.Count : 0;

    public int Total => CountOf("adv") + CountOf("cmb") + CountOf("sys");

    public string NameOf(string channel) => Table.Find(channel)?.Zh ?? channel;

    public IReadOnlyList<string> ChannelIds
    {
        get
        {
            var list = new List<string>();
            foreach (var c in Table.Channels) list.Add(c.Id);
            return list;
        }
    }

    // ── 写 ────────────────────────────────────────────────────────

    /// <summary>冒险志：进门时写一条。</summary>
    public GuChLine? Adv(int floor, string roomKey, string? roomNameOverride = null)
    {
        var ch = Table.Find("adv");
        if (ch is null) return null;
        string room = roomNameOverride ?? Table.RoomNameOf(roomKey);

        List<string>? pool = null;
        if (!string.IsNullOrEmpty(roomKey)) ch.Lines.TryGetValue(roomKey, out pool);
        pool ??= (ch.Lines.TryGetValue("unknown", out var u) ? u : null);
        if (pool is null || pool.Count == 0) return null;

        string body = Pick(pool);
        body = SafeFormat(body, ch, floor, room);
        string head = SafeFormat(ch.HeadFmt, ch, floor, room);
        return Add("adv", floor, head, body);
    }

    /// <summary>战志：一场仗打完写一条。</summary>
    public GuChLine? Cmb(int floor, int turns, int dealt, int taken, int kills, string verdictCat = "odd")
    {
        var ch = Table.Find("cmb");
        if (ch is null) return null;

        List<string>? pool = null;
        if (!string.IsNullOrEmpty(verdictCat)) ch.Verdicts.TryGetValue(verdictCat, out pool);
        pool ??= (ch.Verdicts.TryGetValue("odd", out var o) ? o : null);
        if (pool is null || pool.Count == 0) return null;

        string verdict = Pick(pool);
        string tail = ch.TailFmt.Length > 0
            ? SafeFormat(ch.TailFmt, ch, dealt, taken, kills)
            : "";
        string body = tail.Length > 0 ? verdict + " " + tail : verdict;
        string head = SafeFormat(ch.HeadFmt, ch, floor, turns);
        return Add("cmb", floor, head, body);
    }

    /// <summary>系统志：系统说了一句，就抄一条进来。</summary>
    public GuChLine? Sys(string labelZh, string text, int floor = 0)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string head = string.IsNullOrWhiteSpace(labelZh) ? "系统" : labelZh;
        return Add("sys", floor, head, text.Trim());
    }

    /// <summary>系统志（按台词类别自动取中文抬头）：接线器只传 req.Category，不用自己建映射。
    /// 匹配顺序：整串 → 「.」前段 → 回落「天机」。所以 sys.fate.good 会落到 sys 的「天机」，
    /// 而 shop.buy 会落到 shop 的「货摊」。</summary>
    public GuChLine? SysByCategory(string category, string text, int floor = 0)
        => Sys(Table.SysLabelOf(category), text, floor);

    private GuChLine Add(string channel, int floor, string head, string body)
    {
        if (!_lines.TryGetValue(channel, out var list))
        {
            list = new List<GuChLine>();
            _lines[channel] = list;
        }
        body = Clip(body, channel);
        var line = new GuChLine(channel, floor, head ?? "", body);
        list.Add(line);

        int cap = Table.CapOf(channel);
        while (list.Count > cap) list.RemoveAt(0);
        return line;
    }

    // ── 读 ────────────────────────────────────────────────────────

    /// <summary>取某通道第 page 页（0 = 最新一页），按时间正序返回。</summary>
    public List<GuChLine> Page(string channel, int page, out int pageCount)
    {
        pageCount = 1;
        if (!_lines.TryGetValue(channel, out var list) || list.Count == 0) return new List<GuChLine>();

        int per = Table.PageSize;
        pageCount = (list.Count + per - 1) / per;
        if (page < 0) page = 0;
        if (page >= pageCount) page = pageCount - 1;

        // page 0 是最新一页 → 从尾部往前切
        int end = list.Count - page * per;
        int start = Math.Max(0, end - per);
        var outList = new List<GuChLine>(end - start);
        for (int i = start; i < end; i++) outList.Add(list[i]);
        return outList;
    }

    /// <summary>最近 n 条（跨通道按写入时间，给气泡/小结用）。</summary>
    public List<GuChLine> Latest(int n)
    {
        var all = AllInOrder();
        if (n <= 0 || all.Count == 0) return new List<GuChLine>();
        int start = Math.Max(0, all.Count - n);
        var r = new List<GuChLine>(all.Count - start);
        for (int i = start; i < all.Count; i++) r.Add(all[i]);
        return r;
    }

    /// <summary>三志按层数重排（同一层内保持写入顺序）。翻总览时用。</summary>
    public List<GuChLine> AllInOrder()
    {
        var all = new List<GuChLine>();
        foreach (var c in Table.Channels)
            if (_lines.TryGetValue(c.Id, out var l)) all.AddRange(l);
        all.Sort((a, b) => a.Floor != b.Floor ? a.Floor.CompareTo(b.Floor) : 0);
        return all;
    }

    // ── 存取 ──────────────────────────────────────────────────────

    /// <summary>压成一行：通道用 \u0003，行用 \u0002，字段用 \u0001。不含 ; 与 |，可安全并进主存档。</summary>
    public string Export()
    {
        var sb = new StringBuilder();
        bool firstChan = true;
        foreach (var c in Table.Channels)
        {
            if (!_lines.TryGetValue(c.Id, out var list) || list.Count == 0) continue;
            if (!firstChan) sb.Append(SepChan);
            firstChan = false;
            sb.Append(c.Id);
            foreach (var ln in list)
            {
                sb.Append(SepRow)
                  .Append(ln.Floor).Append(SepField)
                  .Append(Clean(ln.Head)).Append(SepField)
                  .Append(Clean(ln.Body));
            }
        }
        return sb.ToString();
    }

    public bool Import(string? blob, out string error)
    {
        error = "";
        if (string.IsNullOrEmpty(blob)) { error = "空串"; return false; }
        try
        {
            var chans = blob!.Split(SepChan);
            int rows = 0;
            foreach (var cseg in chans)
            {
                if (cseg.Length == 0) continue;
                var parts = cseg.Split(SepRow);
                if (parts.Length == 0) continue;
                string id = parts[0];
                if (!_lines.TryGetValue(id, out var list))
                {
                    error = "未知通道 " + id;
                    return false;
                }
                for (int i = 1; i < parts.Length; i++)
                {
                    var f = parts[i].Split(SepField);
                    if (f.Length < 3)
                    {
                        error = "通道 " + id + " 第 " + i + " 行字段数 " + f.Length + "（要 3）";
                        return false;
                    }
                    if (!int.TryParse(f[0], out int floor))
                    {
                        error = "通道 " + id + " 第 " + i + " 行层数不是整数：" + f[0];
                        return false;
                    }
                    list.Add(new GuChLine(id, floor, f[1], f[2]));
                    rows++;
                }
                int cap = Table.CapOf(id);
                while (list.Count > cap) list.RemoveAt(0);
            }
            if (rows == 0) { error = "一行都没读到"; return false; }
            return true;
        }
        catch (Exception e)
        {
            error = e.GetType().Name + ": " + e.Message;
            return false;
        }
    }

    public void ResetRun()
    {
        foreach (var k in new List<string>(_lines.Keys)) _lines[k].Clear();
        _cursor.Clear();
        _salt = 0;
        LastError = "";
    }

    public string Describe()
    {
        var sb = new StringBuilder();
        foreach (var c in Table.Channels)
            sb.Append(c.Id).Append(' ').Append(CountOf(c.Id)).Append('/').Append(Table.CapOf(c.Id)).Append("　");
        sb.Append("合计 ").Append(Total);
        return sb.ToString().Trim();
    }

    /// <summary>三志的完整排版稿（给面板或控制台 dump 用）。</summary>
    public string RenderAll()
    {
        var sb = new StringBuilder();
        foreach (var c in Table.Channels)
        {
            sb.Append("── ").Append(c.Zh).Append(" ──").Append('\n');
            if (!_lines.TryGetValue(c.Id, out var list) || list.Count == 0)
            {
                sb.Append("　（空）").Append('\n');
                continue;
            }
            foreach (var ln in list) sb.Append("　").Append(ln.Render()).Append('\n');
        }
        return sb.ToString();
    }

    // ── 内部 ──────────────────────────────────────────────────────

    /// <summary>确定性挑句：同一次运行里不会因为重入而跳句。</summary>
    private string Pick(List<string> pool)
    {
        _salt = unchecked(_salt * 1103515245 + 12345) & 0x7FFFFFF;
        int i = _salt % pool.Count;
        return pool[i];
    }

    private string SafeFormat(string fmt, GuChChannel ch, params object[] args)
    {
        if (string.IsNullOrEmpty(fmt)) return "";
        try { return string.Format(fmt, args); }
        catch (Exception e)
        {
            LastError = "格式串异常（通道 " + ch.Id + "）：" + e.Message + " / fmt=" + fmt;
            _log?.Invoke(LastError);
            return fmt;
        }
    }

    private string Clip(string s, string channel)
    {
        if (string.IsNullOrEmpty(s)) return "";
        int max = Table.LimitOf(channel);
        if (max <= 1 || s.Length <= max) return s;
        return s.Substring(0, max - 1) + "…";
    }

    private static string Clean(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace(SepField, ' ').Replace(SepRow, ' ').Replace(SepChan, ' ')
                .Replace('\n', ' ').Replace('\r', ' ');
    }
}
