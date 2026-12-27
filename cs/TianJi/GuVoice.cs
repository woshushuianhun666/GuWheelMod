// 蛊界万象 · 天机系统 —— 系统的"嘴"（纯 C#，不依赖 Godot / RitsuLib）
// 干四件事：开场绑定流程、按事件选台词、防重复（once/冷却）、留一份可翻的推演记录。
// 设计原则：宁可不说话，也不说错话。没合适的台词就返回空串（沉默本身也是人设）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GuWheelMod.GuSystem
{
    public sealed class GuVoiceLine
    {
        public string Id = "";
        public string Zh = "";
        public string En = "";
        public bool Once;
        public int Cool;
        public int Prio = 1;
        public bool Used;
        public int LastBeat = -9999;
    }

    public sealed class GuVoiceCategory
    {
        public string Name = "";
        public List<GuVoiceLine> Lines = new List<GuVoiceLine>();
        /// <summary>上次用过的台词 id，用来保证同一类别不连着说同一句。</summary>
        public string LastId = "";
    }

    public sealed class GuIntroStep
    {
        public int Step;
        public string Zh = "";
        public string En = "";
        /// <summary>形如 "gain:1"；目前只做声明，由引擎执行。</summary>
        public string Effect = "none";
    }

    public sealed class GuVoiceTable
    {
        public string PersonaZh = "万象";
        public string PersonaEn = "Wanxiang";
        public string ToneZh = "";
        public string ToneEn = "";
        public int MaxCharsZh = 26;
        public int RecordCap = 240;
        public List<GuIntroStep> Intro = new List<GuIntroStep>();
        public Dictionary<string, string> EventMap = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, GuVoiceCategory> Categories =
            new Dictionary<string, GuVoiceCategory>(StringComparer.Ordinal);

        /// <summary>只由代码直接调用、不经 eventMap 的类别（开场/绑定/声音丢失等）。</summary>
        public HashSet<string> ReachabilityWhitelist = new HashSet<string>(StringComparer.Ordinal);

        public int LineCount
        {
            get
            {
                int n = 0;
                foreach (var kv in Categories) n += kv.Value.Lines.Count;
                return n;
            }
        }

        public static GuVoiceTable Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new FormatException("台词表为空");
            var t = new GuVoiceTable();
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;

                if (root.TryGetProperty("persona", out var p))
                {
                    t.PersonaZh = Str(p, "nameZh");
                    t.PersonaEn = Str(p, "nameEn");
                    t.ToneZh = Str(p, "toneZh");
                    t.ToneEn = Str(p, "toneEn");
                }
                if (root.TryGetProperty("rules", out var r))
                {
                    if (r.TryGetProperty("maxCharsZh", out _)) t.MaxCharsZh = Int(r, "maxCharsZh");
                    if (r.TryGetProperty("recordCap", out _)) t.RecordCap = Int(r, "recordCap");
                    if (r.TryGetProperty("reachabilityWhitelist", out var wl))
                    {
                        foreach (var w in wl.EnumerateArray())
                        {
                            var s = w.GetString();
                            if (!string.IsNullOrEmpty(s)) t.ReachabilityWhitelist.Add(s!);
                        }
                    }
                }
                if (root.TryGetProperty("intro", out var intro))
                {
                    foreach (var s in intro.EnumerateArray())
                    {
                        t.Intro.Add(new GuIntroStep
                        {
                            Step = Int(s, "step"),
                            Zh = Str(s, "zh"),
                            En = Str(s, "en"),
                            Effect = s.TryGetProperty("effect", out _) ? Str(s, "effect") : "none"
                        });
                    }
                }
                if (root.TryGetProperty("eventMap", out var em))
                {
                    foreach (var prop in em.EnumerateObject())
                        t.EventMap[prop.Name] = prop.Value.GetString() ?? "";
                }
                if (root.TryGetProperty("categories", out var cats))
                {
                    foreach (var prop in cats.EnumerateObject())
                    {
                        var cat = new GuVoiceCategory { Name = prop.Name };
                        int i = 0;
                        foreach (var line in prop.Value.EnumerateArray())
                        {
                            i++;
                            cat.Lines.Add(new GuVoiceLine
                            {
                                Id = prop.Name + "#" + i,
                                Zh = Str(line, "zh"),
                                En = Str(line, "en"),
                                Once = line.TryGetProperty("once", out var onceEl) && onceEl.GetBoolean(),
                                Cool = line.TryGetProperty("cool", out _) ? Int(line, "cool") : 0,
                                Prio = line.TryGetProperty("prio", out _) ? Int(line, "prio") : 1
                            });
                        }
                        t.Categories[prop.Name] = cat;
                    }
                }
            }
            t.Validate();
            return t;
        }

        private void Validate()
        {
            if (Intro.Count < 4) throw new FormatException("开场流程至少要 4 步（叮→穿越→绑定→礼包）");
            if (Categories.Count == 0) throw new FormatException("台词表里没有 categories");
            if (LineCount < 30) throw new FormatException("台词总量太少（" + LineCount + "），做不出系统感");
            // R966：类目铺到 40+ 之后，句子密度不许塌（一个类别 1 句＝反复复读，玩家立刻觉得假）
            if (Categories.Count >= 40 && LineCount < 100)
                throw new FormatException("类别 " + Categories.Count + " 个但只有 " + LineCount
                    + " 句，太稀：每类至少留 2~3 句，避免复读感");
            foreach (var s in Intro)
            {
                if (string.IsNullOrEmpty(s.Zh) || string.IsNullOrEmpty(s.En))
                    throw new FormatException("开场第 " + s.Step + " 步缺中英文本");
                if (GuSystemTable.HasCjk(s.En))
                    throw new FormatException("开场第 " + s.Step + " 步英文里混了中文");
            }
            bool hasGift = false;
            foreach (var s in Intro)
                if (s.Effect.StartsWith("gain:", StringComparison.Ordinal)) hasGift = true;
            if (!hasGift) throw new FormatException("开场流程必须包含新手礼包（effect=gain:N）");

            int total = 0;
            foreach (var kv in Categories)
            {
                var cat = kv.Value;
                if (cat.Lines.Count == 0) throw new FormatException("类别 " + cat.Name + " 没有台词");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var l in cat.Lines)
                {
                    if (!ids.Add(l.Id)) throw new FormatException("台词 id 重复：" + l.Id);
                    if (string.IsNullOrEmpty(l.Zh) || string.IsNullOrEmpty(l.En))
                        throw new FormatException(l.Id + ": 中英文本必填");
                    if (l.Zh.Length > MaxCharsZh)
                        throw new FormatException(l.Id + ": 中文超过 " + MaxCharsZh + " 字纪律（" + l.Zh.Length + "）");
                    if (GuSystemTable.HasCjk(l.En))
                        throw new FormatException(l.Id + ": 英文里混了中文");
                    if (l.Cool < 0) throw new FormatException(l.Id + ": cool 不能为负");
                    total++;
                }
            }

            foreach (var kv in EventMap)
            {
                if (!Categories.ContainsKey(kv.Value))
                    throw new FormatException("eventMap[" + kv.Key + "] 指向不存在的类别 " + kv.Value);
            }

            // R966：类别可达性——每个类别都必须能被某个 eventMap 键触发，否则就是死台词。
            // 曾经踩过：combat.start 类别写了却忘了挂 eventMap，Notify 永远返回空串，
            // 战斗中系统一声不吭，玩家以为"系统坏了"。白名单只放代码直接调用的开场类。
            var reachable = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in EventMap) reachable.Add(kv.Value);
            foreach (var w in ReachabilityWhitelist) reachable.Add(w);
            foreach (var kv in Categories)
            {
                if (!reachable.Contains(kv.Key))
                    throw new FormatException("类别 " + kv.Key + " 不可达：没有任何 eventMap 键指向它，"
                        + "台词永远不会出现（补 eventMap 或写进 rules.reachabilityWhitelist）");
            }
        }

        private static string Str(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        private static int Int(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
    }

    /// <summary>系统的嘴：选词、去重、记流水。</summary>
    public sealed class GuVoice
    {
        private readonly GuVoiceTable _t;
        private readonly Action<string>? _log;
        private readonly List<string> _records = new List<string>();
        private int _seq;
        private int _beats;
        private int _silent;

        public GuVoice(GuVoiceTable table, Action<string>? log = null)
        {
            _t = table ?? throw new ArgumentNullException(nameof(table));
            _log = log;
        }

        public GuVoiceTable Table => _t;
        public string PersonaName => _t.PersonaZh;
        public int Beats => _beats;
        public int RecordCount => _records.Count;
        public int SilentCount => _silent;

        /// <summary>推进一拍（进战斗、进房间、点开面板各算一拍）。冷却按拍算，不按秒。</summary>
        public void Beat()
        {
            _beats++;
            _log?.Invoke("[GuVoice] beat=" + _beats);
        }

        /// <summary>按事件选一句。没合适的就返回空串（沉默），绝不硬凑。</summary>
        public string Say(string category, params string[] args)
        {
            if (!_t.Categories.TryGetValue(category ?? "", out var cat))
            {
                _log?.Invoke("[GuVoice] 未知类别 " + category);
                return "";
            }

            bool hasArgs = args != null && args.Length > 0;
            GuVoiceLine? pick = Select(cat, relaxCooldown: false, hasArgs)
                ?? Select(cat, relaxCooldown: true, hasArgs);
            if (pick == null)
            {
                _silent++;
                _log?.Invoke("[GuVoice] silent category=" + category);
                return "";
            }

            pick.Used = true;
            pick.LastBeat = _beats;
            cat.LastId = pick.Id;

            string text = Fill(pick.Zh, args);
            string en = Fill(pick.En, args);
            _seq++;
            string rec = "[推演 " + _seq.ToString("000", CultureInfo.InvariantCulture) + "] " + text;
            _records.Add(rec);
            if (_records.Count > _t.RecordCap) _records.RemoveAt(0);

            _log?.Invoke("[GuVoice] say cat=" + category + " id=" + pick.Id + " text=" + text);
            _lastEn = en;
            return text;
        }

        private string _lastEn = "";
        /// <summary>上一次 Say 的英文版（做双语包时用）。</summary>
        public string LastEn => _lastEn;

        private GuVoiceLine? Select(GuVoiceCategory cat, bool relaxCooldown, bool hasArgs)
        {
            var pool = new List<GuVoiceLine>();
            foreach (var l in cat.Lines)
            {
                if (l.Once && l.Used) continue;
                if (!relaxCooldown && _beats - l.LastBeat < l.Cool) continue;
                // 带占位符的句子在没有参数时不许选：宁可沉默，也不能让玩家看到「差  道痕」这种空洞
                if (!hasArgs && l.Zh.IndexOf('{') >= 0) continue;
                pool.Add(l);
            }
            // 有参数时优先报数：玩家名字、任务名、道痕数都摆到面前了，
            // 却挑一句不带数字的话说，等于把玩家给的信息扔了。
            if (hasArgs)
            {
                var withSlots = new List<GuVoiceLine>();
                foreach (var l in pool) if (l.Zh.IndexOf('{') >= 0) withSlots.Add(l);
                if (withSlots.Count > 0) pool = withSlots;
            }
            // 同一类别绝不连着说同一句（池里只剩一句时除外）
            if (pool.Count > 1) pool.RemoveAll(l => l.Id == cat.LastId);
            if (pool.Count == 0) return null;

            // 一次性且高优先的"名场面"台词先上（比如第一次杀人必须说「第一个。」）
            GuVoiceLine? drama = null;
            foreach (var l in pool)
                if (l.Once && (drama == null || l.Prio > drama.Prio)) drama = l;
            if (drama != null) return drama;

            // 其余按优先级排好后轮转：可复现、不重复、不老是同一句
            pool.Sort((a, b) => b.Prio != a.Prio ? b.Prio.CompareTo(a.Prio) : string.CompareOrdinal(a.Id, b.Id));
            int idx = (_beats * 3 + _seq) % pool.Count;
            return pool[idx];
        }

        private static string Fill(string s, string[] args)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (args != null)
                for (int i = 0; i < args.Length; i++)
                    s = s.Replace("{" + i + "}", args[i] ?? "");
            s = StripSlots(s);
            // 占位符被剥掉后常留下「差  道痕」这种双空格，压平它
            while (s.IndexOf("  ", StringComparison.Ordinal) >= 0)
                s = s.Replace("  ", " ");
            return s;
        }

        private static string StripSlots(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('{') < 0) return s ?? "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '{')
                {
                    int close = s.IndexOf('}', i);
                    if (close > i) { i = close; continue; }
                }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        /// <summary>不上屏、只记账：玩家的选择/动作留痕用。系统可以沉默，账不能断。</summary>
        public void Note(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            _seq++;
            _records.Add("[推演 " + _seq.ToString("000", CultureInfo.InvariantCulture) + "] " + text);
            while (_records.Count > _t.RecordCap) _records.RemoveAt(0);
            _log?.Invoke("[GuVoice] note " + text);
        }

        public IReadOnlyList<GuIntroStep> Intro() => _t.Intro;

        /// <summary>把开场流程拼成可直接上屏的多行文本。</summary>
        public string IntroText()
        {
            var sb = new StringBuilder();
            foreach (var s in _t.Intro)
                sb.AppendLine("【" + _t.PersonaZh + "】" + s.Zh);
            return sb.ToString();
        }

        /// <summary>推演记录（跑团感的那本账）。</summary>
        public string RecordText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("— 推演记录 · " + _t.PersonaZh + " —");
            foreach (var r in _records) sb.AppendLine(r);
            return sb.ToString();
        }

        public string ExportRecord() => string.Join("\n", _records);

        public bool ImportRecord(string blob, out string err)
        {
            err = "";
            try
            {
                _records.Clear();
                if (string.IsNullOrWhiteSpace(blob)) { _seq = 0; return true; }
                foreach (var line in blob.Split('\n'))
                {
                    if (line.Trim().Length == 0) continue;
                    _records.Add(line.TrimEnd());
                }
                while (_records.Count > _t.RecordCap) _records.RemoveAt(0);
                _seq = _records.Count;
                return true;
            }
            catch (Exception e) { err = "读记录失败：" + e.Message; return false; }
        }
    }
}
