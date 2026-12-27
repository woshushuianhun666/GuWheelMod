// GuDiary.cs —— R981 日记层
//
// 与 R976 三志层的分工（这一条要先说清，否则会做重）：
//   三志 = 编年史，第三人称，每个房间一条，回答「我这一路是怎么过来的」。
//   日记 = 系统亲手写的私账，第一人称「我」，有事才记，回答「我陪他过的这些天，我是怎么想的」。
//
// 三个不可让掉的设计：
//   1. 抬头必须是蛊历纪年 + 天候，不是「第4层」。日子要有人过过的痕迹。
//   2. 正文写事，尾刺写嘴。日记的灵魂在尾刺——它不是旁白，是系统忍不住的一句私话。
//   3. 挑句用确定性 LCG，不用 Random：同一局重放不跳句、读档接得上、不与本体抢随机源。
//
// 纯 C#，不引 sts2 / Godot：这一层要能被探针在无游戏环境里跑穿。

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace GuTianJi.Diary
{
    /// <summary>一类日记事件的模板：正文若干句 + 尾刺若干句，各自独立挑。</summary>
    public sealed class GuDiaryBeat
    {
        public string Id { get; set; } = "";
        public string Zh { get; set; } = "";
        public string[] Body { get; set; } = Array.Empty<string>();
        public string[] Jab { get; set; } = Array.Empty<string>();

        /// <summary>
        /// 按口气分组的尾刺池。key 是 toneId（cold/tired/keen/sour/heavy/dry），value 是那口气下说的话。
        /// 为什么只分尾刺不分正文：正文记的是**事**，事不因心情而变；尾刺是**评点**，同一件事，累了说一句、
        /// 来劲了说另一句。日记的人味全在尾刺上，所以口气只该动这里。
        /// 没配某个 tone 就回退到 Jab 池——所以旧表（无 jabTone）行为完全不变。
        /// </summary>
        public Dictionary<string, string[]> JabTone { get; set; } =
            new Dictionary<string, string[]>(StringComparer.Ordinal);

        /// <summary>
        /// 这一笔允不允许「回声」——在正文底下回指册子里的旧一页。
        /// 不是每类都该回指：首夜没有前情可引；终局那一笔一引就轻了。
        /// 真日记里，人是在平常那些日子里忽然想起「上次我写过……」——所以回声只开给有前后文的类。
        /// </summary>
        public bool Echo { get; set; }

        public override string ToString()
            => $"{Id}/{Zh} body={Body.Length} jab={Jab.Length}"
             + (JabTone.Count > 0 ? $" jabTone={JabTone.Count}" : "")
             + (Echo ? " echo" : "");
    }

    /// <summary>天候：日记抬头第三段。蛊界的天气不是装饰，是当日会发生什么事的预告。</summary>
    public sealed class GuDiaryWeather
    {
        public string Id { get; set; } = "";
        public string Zh { get; set; } = "";
        public string Note { get; set; } = "";
        public override string ToString() => $"{Id}/{Zh}";
    }

    /// <summary>口气：日记抬头之后不显示，但决定尾刺往哪个方向挑（干/冷/酸/沉…）。</summary>
    public sealed class GuDiaryTone
    {
        public string Id { get; set; } = "";
        public string Zh { get; set; } = "";
        public override string ToString() => $"{Id}/{Zh}";
    }

    /// <summary>日子节点：到第七日、十四日自动多写一条，给玩家「我走了多远」的年头感。</summary>
    public sealed class GuDiaryMilestone
    {
        public int Day { get; set; }
        public string Body { get; set; } = "";
        public string Jab { get; set; } = "";
        public override string ToString() => $"day{Day}";
    }

    /// <summary>一条写好的日记。抬头由表算出（不让调用方拼），因为纪年格式属于表，不属于调用点。</summary>
    public sealed class GuDiaryEntry
    {
        public int Day { get; set; }
        public int Floor { get; set; }
        public string BeatId { get; set; } = "";
        public string BeatZh { get; set; } = "";
        public string WeatherId { get; set; } = "";
        public string ToneId { get; set; } = "";
        public string Body { get; set; } = "";
        public string Jab { get; set; } = "";

        /// <summary>回声：回指旧页的一句，形如「第3日：「他还没名字。」」。空串 = 这一笔没回指。</summary>
        public string Echo { get; set; } = "";

        /// <summary>
        /// 这一天里的第几笔（从 1 起）。一天落两笔时（里程碑 + 问名、自省 + 别的事），
        /// 抬头会多个「又记」——真日记就是这样的：同一天写了两回，第二回自己会标一下。
        /// 不存档，读档后按同日顺序重排，所以旧档也补得回来。
        /// </summary>
        public int Seq { get; set; } = 1;

        /// <summary>抬头：蛊历四层 · 七日 · 血雾</summary>
        public string Head(GuDiaryTable t)
        {
            string h = t is null ? $"第{Floor}层 · 第{Day}日" : t.HeadOf(Floor, Day, WeatherId);
            return Seq > 1 ? h + " · 又记" : h;
        }

        /// <summary>整条渲染：抬头 / 正文 / 回声 / 尾刺，四段。回声夹在正文与尾刺之间——
        /// 先说完今天的事，再想起旧事，最后才是那句私话。顺序换了读起来就不是一个人在想。</summary>
        public string Render(GuDiaryTable t)
        {
            var sb = new StringBuilder();
            sb.Append(Head(t));
            if (!string.IsNullOrEmpty(Body)) sb.Append('\n').Append("　").Append(Body);
            if (!string.IsNullOrEmpty(Echo)) sb.Append('\n').Append("　（").Append(Echo).Append("）");
            if (!string.IsNullOrEmpty(Jab)) sb.Append('\n').Append(Jab);
            return sb.ToString();
        }

        public override string ToString() => $"[{Day}] {BeatId} {Body}";
    }

    /// <summary>日记表。缺字段一律响亮地报错，不静默取默认值——日记是给玩家读的，不能有半条。</summary>
    public sealed class GuDiaryTable
    {
        public string Schema { get; set; } = "gu_system_diary_v1";
        public string PersonaName { get; set; } = "万象";
        public string SelfZh { get; set; } = "我";
        public string HostZh { get; set; } = "他";
        public string CalendarPrefix { get; set; } = "蛊历";
        public string HeadFmt { get; set; } = "{0}{1}层 · {2}日 · {3}";
        public Dictionary<int, string> DayNames { get; } = new Dictionary<int, string>();
        public List<GuDiaryWeather> Weather { get; } = new List<GuDiaryWeather>();
        public List<GuDiaryTone> Tone { get; } = new List<GuDiaryTone>();
        public Dictionary<string, GuDiaryBeat> Beats { get; } = new Dictionary<string, GuDiaryBeat>(StringComparer.Ordinal);
        public Dictionary<int, GuDiaryMilestone> Milestones { get; } = new Dictionary<int, GuDiaryMilestone>();
        public int MaxBodyZh { get; set; } = 44;
        public int MaxJabZh { get; set; } = 42;
        public int Cap { get; set; } = 200;
        public int PageSize { get; set; } = 6;

        /// <summary>空白日：一天一笔都没记，日推时补一页「今日无事」。关掉就完全退回 R988 行为。</summary>
        public bool IdleGate { get; set; } = true;
        /// <summary>空白日冷却：上一次空白日至少隔几日才允许再补。3 = 三天里最多一页「无事」。</summary>
        public int IdleCool { get; set; } = 3;
        /// <summary>系统记自己的日子：每几日一笔。</summary>
        public int SelfEvery { get; set; } = 5;
        /// <summary>自评：每几日回头挑自己一句。</summary>
        public int CritiqueEvery { get; set; } = 10;
        /// <summary>回指旧页：册子里至少有几笔才允许回指（太早回指没有前情可引）。</summary>
        public int EchoAt { get; set; } = 5;
        /// <summary>回指概率分母：1/N。3 = 三笔里大约一笔带回声。</summary>
        public int EchoChance { get; set; } = 3;

        public string LastError { get; private set; } = "";

        /// <summary>抬头的唯一算法。层数 → 日名（首日/七日/廿一日）→ 天候。</summary>
        public string HeadOf(int floor, int day, string weatherId)
        {
            string w = WeatherZhOf(weatherId);
            string d = DayZhOf(day);
            try { return string.Format(HeadFmt, CalendarPrefix, floor, d, w); }
            catch { return CalendarPrefix + floor + "层 · " + d + " · " + w; }
        }

        public string DayZhOf(int day)
        {
            if (DayNames.TryGetValue(day, out var s) && !string.IsNullOrEmpty(s)) return s;
            return "第" + day + "日";
        }

        public string WeatherZhOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return "阴";
            var w = Weather.FirstOrDefault(x => x.Id == id);
            return w is null ? "阴" : w.Zh;
        }

        public string ToneZhOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            var t = Tone.FirstOrDefault(x => x.Id == id);
            return t is null ? "" : t.Zh;
        }

        public GuDiaryBeat BeatOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return Beats.TryGetValue(id, out var b) ? b : null;
        }

        public static GuDiaryTable Load(string path)
        {
            var t = new GuDiaryTable();
            try
            {
                if (!System.IO.File.Exists(path)) { t.LastError = "文件不存在 " + path; return t; }
                t.Parse(JsonDocument.Parse(System.IO.File.ReadAllText(path, Encoding.UTF8)));
            }
            catch (Exception e) { t.LastError = "读表失败 " + e.Message; }
            return t;
        }

        /// <summary>静态工厂：给接线器的 ParseTable&lt;T&gt;(Func&lt;string,T&gt;) 用。
        /// 解析失败不抛，把原因记进 LastError，表退化成空表——缺日记不该拖停整条接线。</summary>
        public static GuDiaryTable FromJson(string json)
        {
            var t = new GuDiaryTable();
            if (string.IsNullOrWhiteSpace(json)) { t.LastError = "空表"; return t; }
            t.Parse(json);
            return t;
        }

        public void Parse(string json)
        {
            try { Parse(JsonDocument.Parse(json)); }
            catch (Exception e) { LastError = "解析失败 " + e.Message; }
        }

        public void Parse(JsonDocument doc)
        {
            var r = doc.RootElement;
            if (r.TryGetProperty("schema", out var sc)) Schema = sc.GetString() ?? Schema;

            if (r.TryGetProperty("persona", out var p))
            {
                if (p.TryGetProperty("nameZh", out var v1)) PersonaName = v1.GetString() ?? PersonaName;
                if (p.TryGetProperty("selfZh", out var v2)) SelfZh = v2.GetString() ?? SelfZh;
                if (p.TryGetProperty("hostZh", out var v3)) HostZh = v3.GetString() ?? HostZh;
            }

            if (r.TryGetProperty("calendar", out var cal))
            {
                if (cal.TryGetProperty("prefix", out var v1)) CalendarPrefix = v1.GetString() ?? CalendarPrefix;
                if (cal.TryGetProperty("headFmt", out var v2)) HeadFmt = v2.GetString() ?? HeadFmt;
                if (cal.TryGetProperty("dayNames", out var dn) && dn.ValueKind == JsonValueKind.Object)
                    foreach (var kv in dn.EnumerateObject())
                        if (int.TryParse(kv.Name, out int d) && kv.Value.ValueKind == JsonValueKind.String)
                            DayNames[d] = kv.Value.GetString();
            }

            if (r.TryGetProperty("weather", out var wa) && wa.ValueKind == JsonValueKind.Array)
                foreach (var e in wa.EnumerateArray())
                    Weather.Add(new GuDiaryWeather
                    {
                        Id = e.TryGetProperty("id", out var a) ? a.GetString() : "",
                        Zh = e.TryGetProperty("zh", out var b) ? b.GetString() : "",
                        Note = e.TryGetProperty("note", out var c) ? c.GetString() : ""
                    });

            if (r.TryGetProperty("tone", out var ta) && ta.ValueKind == JsonValueKind.Array)
                foreach (var e in ta.EnumerateArray())
                    Tone.Add(new GuDiaryTone
                    {
                        Id = e.TryGetProperty("id", out var a) ? a.GetString() : "",
                        Zh = e.TryGetProperty("zh", out var b) ? b.GetString() : ""
                    });

            if (r.TryGetProperty("beats", out var bs) && bs.ValueKind == JsonValueKind.Object)
                foreach (var kv in bs.EnumerateObject())
                {
                    if (kv.Value.ValueKind != JsonValueKind.Object) continue;
                    var beat = new GuDiaryBeat
                    {
                        Id = kv.Name,
                        Zh = kv.Value.TryGetProperty("zh", out var a) ? a.GetString() : "",
                        Body = StrArr(kv.Value, "body"),
                        Jab = StrArr(kv.Value, "jab")
                    };
                    if (kv.Value.TryGetProperty("jabTone", out var jt) && jt.ValueKind == JsonValueKind.Object)
                        foreach (var tk in jt.EnumerateObject())
                        {
                            var pool = StrArr(jt, tk.Name);
                            if (pool.Length > 0) beat.JabTone[tk.Name] = pool;
                        }
                    if (kv.Value.TryGetProperty("echo", out var ec)
                        && (ec.ValueKind == JsonValueKind.True || ec.ValueKind == JsonValueKind.False))
                        beat.Echo = ec.GetBoolean();
                    Beats[kv.Name] = beat;
                }

            if (r.TryGetProperty("milestones", out var ms) && ms.ValueKind == JsonValueKind.Object)
                foreach (var kv in ms.EnumerateObject())
                {
                    if (!int.TryParse(kv.Name, out int d)) continue;
                    if (kv.Value.ValueKind != JsonValueKind.Object) continue;
                    Milestones[d] = new GuDiaryMilestone
                    {
                        Day = d,
                        Body = kv.Value.TryGetProperty("body", out var a) ? a.GetString() : "",
                        Jab = kv.Value.TryGetProperty("jab", out var b) ? b.GetString() : ""
                    };
                }

            if (r.TryGetProperty("rules", out var ru))
            {
                if (ru.TryGetProperty("maxBodyZh", out var v1) && v1.TryGetInt32(out int a1)) MaxBodyZh = a1;
                if (ru.TryGetProperty("maxJabZh", out var v2) && v2.TryGetInt32(out int a2)) MaxJabZh = a2;
                if (ru.TryGetProperty("cap", out var v3) && v3.TryGetInt32(out int a3)) Cap = a3;
                if (ru.TryGetProperty("pageSize", out var v4) && v4.TryGetInt32(out int a4)) PageSize = a4;
                if (ru.TryGetProperty("idleGate", out var v5)
                    && (v5.ValueKind == JsonValueKind.True || v5.ValueKind == JsonValueKind.False)) IdleGate = v5.GetBoolean();
                if (ru.TryGetProperty("idleCool", out var v5b) && v5b.TryGetInt32(out int a5b)) IdleCool = a5b;
                if (ru.TryGetProperty("selfEvery", out var v6) && v6.TryGetInt32(out int a6)) SelfEvery = a6;
                if (ru.TryGetProperty("critiqueEvery", out var v7) && v7.TryGetInt32(out int a7)) CritiqueEvery = a7;
                if (ru.TryGetProperty("echoAt", out var v8) && v8.TryGetInt32(out int a8)) EchoAt = a8;
                if (ru.TryGetProperty("echoChance", out var v9) && v9.TryGetInt32(out int a9)) EchoChance = a9;
            }

            if (Beats.Count == 0) LastError = "beat 表为空";
        }

        static string[] StrArr(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            var list = new List<string>();
            foreach (var x in a.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String) list.Add(x.GetString());
            return list.ToArray();
        }

        public string Describe()
        {
            var ids = string.Join(",", Beats.Keys.OrderBy(x => x, StringComparer.Ordinal));
            return $"schema={Schema} 人物={PersonaName} 天候={Weather.Count} 口气={Tone.Count} " +
                   $"事件类={Beats.Count} 里程碑={Milestones.Count} 页大小={PageSize} " +
                   $"正文上限={MaxBodyZh} 尾刺上限={MaxJabZh} 容量={Cap} " +
                   $"空白日={(IdleGate ? "开" : "关")}@{IdleCool}日 自记=每{SelfEvery}日 自评=每{CritiqueEvery}日 " +
                   $"回指=1/{EchoChance}@≥{EchoAt}笔｜{ids}";
        }
    }

    /// <summary>
    /// 日记引擎。日子由 Tick 推进（每进一个房间算一日），但只有「有事」才写一条，
    /// 所以它是日记不是流水账：翻回去看到的每一页都是一件被记住的事。
    /// </summary>
    public sealed class GuDiary
    {
        readonly List<GuDiaryEntry> _entries = new List<GuDiaryEntry>();
        readonly List<GuDiaryEntry> _today = new List<GuDiaryEntry>();
        uint _salt = 0x9E3779B9u;
        /// <summary>上一次回指发生时册子里有几笔。用来挡「连着好几笔都在回指」。</summary>
        int _echoAt = int.MinValue / 2;
        /// <summary>每一类上一次用过的正文句 / 尾刺句。用来挡「隔几天又抄回同一句」——那一眼就看出是模板。</summary>
        readonly Dictionary<string, string> _lastBody = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<string, string> _lastJab = new Dictionary<string, string>(StringComparer.Ordinal);

        public GuDiaryTable Table { get; private set; }
        public string LastError { get; private set; } = "";
        public int Day { get; private set; } = 1;
        public int Floor { get; private set; } = 1;
        public int Count => _entries.Count;
        public IReadOnlyList<GuDiaryEntry> Entries => _entries;

        /// <summary>
        /// 宿主名。空串 = 系统还不知道他叫什么——这是 R981 的全程状态，也是默认状态。
        /// 一旦填上，正文与尾刺里的 <c>{名}</c> 才会换成真名；没填就换成表里的 HostZh（默认「他」）。
        /// 为什么要这个：名字一落笔，这本册子就从"账本"变成"私物"。所以它必须是一个能被选择开启的事件，
        /// 而不是一个从头就在的字段。
        /// </summary>
        public string HostName { get; set; } = "";

        public GuDiary(GuDiaryTable table) { Table = table ?? new GuDiaryTable(); }

        /// <summary>
        /// 把 <c>{名}</c> 换成真名。没名字时换回「他」——所以旧表（14 类、不含占位符）
        /// 走这个函数是完全无变化的，这是 R981 那 71 条断言不被破的原因。
        /// </summary>
        public string Subst(string s) => Subst(s, null);

        /// <summary>
        /// 把占位符换成当下的真值。四类：
        ///   <c>{名}</c> 宿主名，未知名时回落表里的 HostZh（默认「他」）
        ///   <c>{候}</c> 这一笔的天候（血雾/蛊潮/阴……）——天候不能只在抬头挂个词，正文里也得落一笔，
        ///              否则「蛊历四层 · 七日 · 血雾」跟后面那句「他啃干粮」毫无关系，读起来就是两张皮
        ///   <c>{日}</c> 今天第几日
        ///   <c>{已记}</c> 册子到此刻已经记了几笔（本笔尚未计入）
        /// 旧表（14 类、只含 {名}）走这里完全无变化。
        /// </summary>
        public string Subst(string s, string weatherId)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (s.IndexOf('{') < 0) return s;
            if (s.Contains("{名}"))
            {
                string name = string.IsNullOrEmpty(HostName) ? (Table?.HostZh ?? "他") : HostName;
                s = s.Replace("{名}", name);
            }
            if (s.Contains("{候}"))
                s = s.Replace("{候}", Table?.WeatherZhOf(weatherId) ?? "阴");
            if (s.Contains("{日}"))
                s = s.Replace("{日}", Day.ToString());
            if (s.Contains("{已记}"))
                s = s.Replace("{已记}", Count.ToString());
            return s;
        }

        int PickInt(int lo, int hi)
        {
            _salt = (_salt * 1103515245u + 12345u) & 0x7FFFFFFFu;
            if (hi <= lo) return lo;
            return lo + (int)(_salt % (uint)(hi - lo));
        }

        /// <summary>推进一日。每进一个房间调一次；楼层变了就跟着记。</summary>
        public void Tick(int floor)
        {
            Floor = floor < 1 ? 1 : floor;

            // 先给「昨日」结账，再翻到今天。
            // 顺序不能反：这一笔补的是**已经过完的那一天**，此刻 Day 还没加一。
            TryIdle();

            Day++;
            _today.Clear();
            if (Table.Milestones.TryGetValue(Day, out var ms))
            {
                string mw = PickWeather();          // 先取天候，正文里的 {候} 要用它（也保持旧的取数顺序）
                var e = new GuDiaryEntry
                {
                    Day = Day,
                    Floor = Floor,
                    BeatId = "milestone" + ms.Day,
                    BeatZh = "日",
                    WeatherId = mw,
                    ToneId = PickTone(),
                    Body = Clip(Subst(ms.Body, mw), Table.MaxBodyZh),
                    Jab = Clip(Subst(ms.Jab, mw), Table.MaxJabZh)
                };
                Push(e);
            }
        }

        /// <summary>
        /// 空白日：昨天一个事件都没撞上，今天也不该当那天不存在。
        /// 真日记里最多的就是这种页——「今日无事」。没有这些页，日子就是断的，翻回去全是事件，像案卷不像日子。
        /// 两条不许：册子还空的时候不写（第一页不该是空白）；连着两页空白不写（那是断更，不是生活）。
        /// </summary>
        void TryIdle()
        {
            if (!Table.IdleGate) return;
            if (_entries.Count == 0) return;
            if (_today.Count > 0) return;
            if (_entries[_entries.Count - 1].BeatId == "idleDay") return;
            // 冷却：没有这一道，一局里大半页都会是「无事」，真事被淹掉。
            // 日记的分量在「稀」——它记的是被记住的日子，不是每一天。
            if (Table.IdleCool > 0)
            {
                for (int i = _entries.Count - 1; i >= 0 && Day - _entries[i].Day < Table.IdleCool; i--)
                    if (_entries[i].BeatId == "idleDay") return;
            }
            var beat = Table.BeatOf("idleDay");
            if (beat is null || beat.Body.Length == 0) return;
            Write("idleDay", PickWeather(), "dry");
        }

        /// <summary>写一条日记。beat 不存在返回 null（不是抛异常：接线器可能传了本版没有的事件）。</summary>
        public GuDiaryEntry Write(string beatId, string weatherId = null, string toneId = null)
        {
            var beat = Table.BeatOf(beatId);
            if (beat is null)
            {
                LastError = "未知事件类 " + (beatId ?? "null");
                return null;
            }
            if (beat.Body.Length == 0)
            {
                LastError = "事件类 " + beatId + " 没有正文句";
                return null;
            }
            // 同一类事件同一天只记一条：日记不该把一件事写两遍
            if (_today.Any(x => x.BeatId == beatId))
            {
                LastError = "今日已记过 " + beatId;
                return null;
            }

            string w = string.IsNullOrEmpty(weatherId) ? PickWeather() : weatherId;
            string t = string.IsNullOrEmpty(toneId) ? PickTone() : toneId;

            // 口气只动尾刺：有这一口气的专属池就从中挑，没有就回退到 Jab 池（旧表就是这么走的）
            string[] jabPool = beat.Jab;
            if (!string.IsNullOrEmpty(t)
                && beat.JabTone != null
                && beat.JabTone.TryGetValue(t, out var tonePool)
                && tonePool != null && tonePool.Length > 0)
                jabPool = tonePool;

            var entry = new GuDiaryEntry
            {
                Day = Day,
                Floor = Floor,
                BeatId = beat.Id,
                BeatZh = beat.Zh,
                WeatherId = w,
                ToneId = t,
                Body = Clip(Subst(PickNoRepeat(beat.Id + "#body", beat.Body, _lastBody), w), Table.MaxBodyZh),
                Jab = jabPool.Length > 0
                      ? Clip(Subst(PickNoRepeat(beat.Id + "#jab#" + (t ?? ""), jabPool, _lastJab), w), Table.MaxJabZh)
                      : ""
            };
            entry.Echo = MakeEcho(beat);
            Push(entry);
            return entry;
        }

        /// <summary>
        /// 挑一句，但不挑上一次刚用过的那句（池里只有一句就照旧）。
        /// 为什么要：七个池子里连抽两次抽到同一句，读起来立刻像模板。真人口头语会重复，
        /// 但不会隔三天一字不差地重复——挡掉紧邻重复，剩下的重复才像习惯。
        /// 取数仍走 PickInt，所以确定性不变：同 seed 同池两次独立日记仍抽到同一句。
        /// </summary>
        string PickNoRepeat(string key, string[] pool, Dictionary<string, string> memo)
        {
            int i = PickInt(0, pool.Length);
            string s = pool[i];
            if (pool.Length > 1 && memo.TryGetValue(key, out var last) && last == s)
            {
                i = (i + 1) % pool.Length;
                s = pool[i];
            }
            memo[key] = s;
            return s;
        }

        /// <summary>
        /// 本笔记完之后，要不要在底下回指旧页、回指哪一页。空串 = 不回指。
        /// 四道闸：这一类允许回指 / 册子够厚（EchoAt）/ 上一回离现在至少三笔 / LCG 命中。
        /// 「至少三笔」那一道是必须的——不然连着几页都在回指，读起来是卖弄，不是回想。
        /// </summary>
        string MakeEcho(GuDiaryBeat beat)
        {
            if (beat is null || !beat.Echo) return "";
            if (Table.EchoChance <= 0) return "";
            if (Count < Table.EchoAt) return "";
            if (Count - _echoAt < 3) return "";
            int maxBack = Math.Min(Count, 12);
            if (maxBack < 2) return "";
            if (PickInt(0, Table.EchoChance) != 0) return "";
            string e = Echo(PickInt(2, maxBack + 1));
            if (!string.IsNullOrEmpty(e)) _echoAt = Count;
            return e;
        }

        /// <summary>
        /// 取往前数第 back 笔，摘它的第一句，做成一句回指：「第3日：「他还没名字。」」。
        /// 越界或那一笔没正文返回空串。只摘首句——整段抄过来就不是回想，是复印。
        /// </summary>
        public string Echo(int back)
        {
            if (back <= 0 || back > _entries.Count) return "";
            var e = _entries[_entries.Count - back];
            if (e is null || string.IsNullOrEmpty(e.Body)) return "";
            string body = e.Body;
            int stop = body.IndexOfAny(new[] { '。', '！', '？', '；', '…' });
            string first = stop >= 0 ? body.Substring(0, stop + 1) : body;
            if (first.Length > 20) first = first.Substring(0, 19) + "…";
            return "第" + e.Day + "日：「" + first + "」";
        }

        void Push(GuDiaryEntry e)
        {
            e.Seq = _today.Count + 1;          // 当日的第几笔（里程碑/空白日走这里时 _today 是空的，自然是 1）
            _entries.Add(e);
            _today.Add(e);
            while (_entries.Count > Table.Cap) _entries.RemoveAt(0);
        }

        string PickWeather()
        {
            if (Table.Weather.Count == 0) return "overcast";
            return Table.Weather[PickInt(0, Table.Weather.Count)].Id;
        }

        string PickTone()
        {
            if (Table.Tone.Count == 0) return "dry";
            return Table.Tone[PickInt(0, Table.Tone.Count)].Id;
        }

        /// <summary>
        /// 按字数上限截。日记正文和尾刺是两个上限（44 / 42），不能共用一个全局值——
        /// R976 已经在气泡与志上踩过一次（E-862），这里一开始就分开。
        /// </summary>
        static string Clip(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Clean(s);
            if (max <= 0 || s.Length <= max) return s;
            return s.Substring(0, Math.Max(1, max - 1)) + "…";
        }

        static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
                if (c != '\u0001' && c != '\u0002' && c != '\u0003' && c != '\r' && c != '\n') sb.Append(c);
            return sb.ToString();
        }

        /// <summary>第 page 页（0 = 最新一页），条数按 PageSize。越界页自动夹到末页。</summary>
        public List<GuDiaryEntry> Page(int page, out int pageCount)
        {
            int ps = Math.Max(1, Table.PageSize);
            pageCount = Math.Max(1, (_entries.Count + ps - 1) / ps);
            if (page < 0) page = 0;
            if (page > pageCount - 1) page = pageCount - 1;
            int end = _entries.Count - page * ps;
            int start = Math.Max(0, end - ps);
            if (end <= start) return new List<GuDiaryEntry>();
            return _entries.GetRange(start, end - start);
        }

        public List<GuDiaryEntry> Latest(int n)
        {
            if (n <= 0 || _entries.Count == 0) return new List<GuDiaryEntry>();
            int start = Math.Max(0, _entries.Count - n);
            return _entries.GetRange(start, _entries.Count - start);
        }

        public string RenderAll()
        {
            var sb = new StringBuilder();
            foreach (var e in _entries) sb.Append(e.Render(Table)).Append("\n\n");
            return sb.ToString().TrimEnd();
        }

        /// <summary>存档串：v1 \u0003 day \u0003 floor \u0003 条目... 条目内字段用 \u0001（9 个），条目间 \u0002。</summary>
        public string Export()
        {
            var sb = new StringBuilder();
            sb.Append("v1\u0003").Append(Day).Append('\u0003').Append(Floor);
            foreach (var e in _entries)
            {
                sb.Append('\u0002');
                sb.Append(e.Day).Append('\u0001')
                  .Append(e.Floor).Append('\u0001')
                  .Append(e.BeatId ?? "").Append('\u0001')
                  .Append(e.BeatZh ?? "").Append('\u0001')
                  .Append(e.WeatherId ?? "").Append('\u0001')
                  .Append(e.ToneId ?? "").Append('\u0001')
                  .Append(Clean(e.Body)).Append('\u0001')
                  .Append(Clean(e.Jab)).Append('\u0001')
                  .Append(Clean(e.Echo));            // 第 9 字段：R990 加的回声
            }
            return sb.ToString();
        }

        /// <summary>读档。坏串要说清坏在哪，且整次作废不留脏数据。</summary>
        public bool Import(string blob, out string error)
        {
            error = "";
            _entries.Clear();
            _today.Clear();
            Day = 1;
            Floor = 1;
            _echoAt = int.MinValue / 2;
            if (string.IsNullOrEmpty(blob)) { error = "空串"; return false; }

            var parts = blob.Split('\u0002');
            var head = parts[0].Split('\u0003');
            if (head.Length < 3 || head[0] != "v1") { error = "抬头不是 v1（读到 " + head[0] + "）"; return false; }
            if (!int.TryParse(head[1], out int day)) { error = "抬头日数不是整数：" + head[1]; return false; }
            if (!int.TryParse(head[2], out int floor)) { error = "抬头层数不是整数：" + head[2]; return false; }

            var tmp = new List<GuDiaryEntry>();
            for (int i = 1; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                var f = parts[i].Split('\u0001');
                // 8 字段是 R981~R988 的旧档（没有回声），9 字段是本轮。两种都要读得进来——
                // 玩家升级模组后读旧档，日记不能整本作废。
                if (f.Length != 8 && f.Length != 9) { error = $"第 {i} 条字段数 {f.Length}（要 8 或 9）"; return false; }
                if (!int.TryParse(f[0], out int d)) { error = $"第 {i} 条日数不是整数：{f[0]}"; return false; }
                if (!int.TryParse(f[1], out int fl)) { error = $"第 {i} 条层数不是整数：{f[1]}"; return false; }
                tmp.Add(new GuDiaryEntry
                {
                    Day = d, Floor = fl,
                    BeatId = f[2], BeatZh = f[3],
                    WeatherId = f[4], ToneId = f[5],
                    Body = f[6], Jab = f[7],
                    Echo = f.Length >= 9 ? f[8] : ""
                });
            }

            Day = day < 1 ? 1 : day;
            Floor = floor < 1 ? 1 : floor;
            _entries.AddRange(tmp);

            // 序不存档，读回来按同日顺序重排一遍——否则同一天的两笔会都标成「第一笔」。
            var perDay = new Dictionary<int, int>();
            foreach (var e in _entries)
            {
                perDay.TryGetValue(e.Day, out int c);
                c++;
                perDay[e.Day] = c;
                e.Seq = c;
            }
            _lastBody.Clear();
            _lastJab.Clear();
            return true;
        }

        public void ResetRun()
        {
            _entries.Clear();
            _today.Clear();
            Day = 1;
            Floor = 1;
            _salt = 0x9E3779B9u;
            _echoAt = int.MinValue / 2;
            _lastBody.Clear();
            _lastJab.Clear();
            LastError = "";
        }

        public string Describe()
        {
            var first = _entries.Count > 0 ? _entries[0].Render(Table) : "（空）";
            var last = _entries.Count > 0 ? _entries[_entries.Count - 1].Render(Table) : "（空）";
            return $"日记 {_entries.Count}/{Table.Cap} 条 ｜ 第{Day}日 · 第{Floor}层 ｜ 首条：{Brief(first)} ｜ 末条：{Brief(last)}";
        }

        static string Brief(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace('\n', ' ');
            return s.Length <= 40 ? s : s.Substring(0, 39) + "…";
        }
    }
}
