using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GuWheelMod.GuSystem
{
    /// <summary>条件比较符。只支持这六种——不做表达式求值器，够用且可测。</summary>
    public enum GuLedgerOp
    {
        Ge = 0,
        Gt = 1,
        Le = 2,
        Lt = 3,
        Eq = 4,
        Ne = 5
    }

    /// <summary>一个指标：回合/输出/挨打……带中英两套称呼，因为台词要分别填。</summary>
    public sealed class GuLedgerMetric
    {
        public string Id = "";
        public string Zh = "";
        public string En = "";
    }

    /// <summary>一段账：战斗、商店、火堆、奖励、事件。</summary>
    public sealed class GuLedgerSegment
    {
        public string Id = "";
        public string Zh = "";
        public string En = "";
        public readonly Dictionary<string, GuLedgerMetric> Metrics =
            new Dictionary<string, GuLedgerMetric>(StringComparer.Ordinal);
    }

    /// <summary>一个条件：某指标 与 某值 的比较。</summary>
    public sealed class GuLedgerCond
    {
        public string Metric = "";
        public GuLedgerOp Op = GuLedgerOp.Ge;
        public int Value = 0;

        public bool Eval(int actual)
        {
            switch (Op)
            {
                case GuLedgerOp.Ge: return actual >= Value;
                case GuLedgerOp.Gt: return actual > Value;
                case GuLedgerOp.Le: return actual <= Value;
                case GuLedgerOp.Lt: return actual < Value;
                case GuLedgerOp.Eq: return actual == Value;
                case GuLedgerOp.Ne: return actual != Value;
                default: return false;
            }
        }

        public string OpText
        {
            get
            {
                switch (Op)
                {
                    case GuLedgerOp.Ge: return ">=";
                    case GuLedgerOp.Gt: return ">";
                    case GuLedgerOp.Le: return "<=";
                    case GuLedgerOp.Lt: return "<";
                    case GuLedgerOp.Eq: return "=";
                    default: return "!=";
                }
            }
        }
    }

    /// <summary>一条盘账规则：段内所有条件都满足才命中。</summary>
    public sealed class GuLedgerRule
    {
        public string Id = "";
        public string Seg = "";
        public readonly List<GuLedgerCond> All = new List<GuLedgerCond>();
        public string Cat = "";
        public int Prio = 50;
        /// <summary>组合条件用的短标签（「只买不卖」）。没有就用主指标名。</summary>
        public string LabelZh = "";
        public string LabelEn = "";
    }

    /// <summary>gu_system_ledger.json 的强类型视图。</summary>
    public sealed class GuLedgerTable
    {
        public string Schema = "";
        public int MaxPerClose = 2;
        public int ColdMaxPerClose = 1;
        public int MinActions = 0;
        public readonly List<GuLedgerSegment> Segments = new List<GuLedgerSegment>();
        public readonly List<GuLedgerRule> Rules = new List<GuLedgerRule>();
        public string RecordPrefix = "[推演 {0:000}] ";
        public string RecordFormat = "盘账 · {1}：{2}";

        public GuLedgerSegment? FindSegment(string id)
        {
            for (int i = 0; i < Segments.Count; i++)
                if (Segments[i].Id == id) return Segments[i];
            return null;
        }

        public GuLedgerMetric? FindMetric(string segId, string metricId)
        {
            var s = FindSegment(segId);
            if (s == null) return null;
            return s.Metrics.TryGetValue(metricId, out var m) ? m : null;
        }

        public static GuLedgerTable Load(string path)
        {
            using var fs = File.OpenRead(path);
            using var doc = JsonDocument.Parse(fs);
            return Parse(doc.RootElement);
        }

        public static GuLedgerTable Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return Parse(doc.RootElement);
        }

        public static GuLedgerTable Parse(JsonElement root)
        {
            var t = new GuLedgerTable();
            if (root.TryGetProperty("schema", out var sc)) t.Schema = sc.GetString() ?? "";

            if (root.TryGetProperty("defaults", out var d))
            {
                t.MaxPerClose = Num(d, "maxPerClose", 2);
                t.ColdMaxPerClose = Num(d, "coldMaxPerClose", 1);
                t.MinActions = Num(d, "minActions", 0);
            }

            if (root.TryGetProperty("segments", out var segs) && segs.ValueKind == JsonValueKind.Array)
                foreach (var s in segs.EnumerateArray())
                {
                    var seg = new GuLedgerSegment
                    {
                        Id = Str(s, "id"),
                        Zh = Str(s, "zh"),
                        En = Str(s, "en")
                    };
                    if (s.TryGetProperty("metrics", out var ms) && ms.ValueKind == JsonValueKind.Object)
                        foreach (var m in ms.EnumerateObject())
                        {
                            var pair = m.Value;
                            string zh = "", en = "";
                            if (pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() >= 2)
                            {
                                zh = pair[0].GetString() ?? "";
                                en = pair[1].GetString() ?? "";
                            }
                            seg.Metrics[m.Name] = new GuLedgerMetric { Id = m.Name, Zh = zh.Length > 0 ? zh : m.Name, En = en.Length > 0 ? en : m.Name };
                        }
                    t.Segments.Add(seg);
                }

            if (root.TryGetProperty("rules", out var rs) && rs.ValueKind == JsonValueKind.Array)
                foreach (var r in rs.EnumerateArray())
                {
                    var rule = new GuLedgerRule
                    {
                        Id = Str(r, "id"),
                        Seg = Str(r, "seg"),
                        Cat = Str(r, "cat"),
                        Prio = Num(r, "prio", 50),
                        LabelZh = Str(r, "labelZh"),
                        LabelEn = Str(r, "labelEn")
                    };
                    if (r.TryGetProperty("all", out var all) && all.ValueKind == JsonValueKind.Array)
                        foreach (var c in all.EnumerateArray())
                            rule.All.Add(new GuLedgerCond
                            {
                                Metric = Str(c, "m"),
                                Op = ParseOp(Str(c, "op")),
                                Value = Num(c, "v", 0)
                            });
                    t.Rules.Add(rule);
                }

            if (root.TryGetProperty("record", out var rec))
            {
                var pre = Str(rec, "prefix");
                var fmt = Str(rec, "format");
                if (pre.Length > 0) t.RecordPrefix = pre;
                if (fmt.Length > 0) t.RecordFormat = fmt;
            }

            // 校验：坏表当场抛，不静默跑空
            if (t.Segments.Count == 0) throw new InvalidDataException("gu_system_ledger.json 没有段");
            if (t.Rules.Count == 0) throw new InvalidDataException("gu_system_ledger.json 没有规则");
            foreach (var seg in t.Segments)
                if (seg.Metrics.Count == 0) throw new InvalidDataException("段没有指标：" + seg.Id);
            foreach (var rule in t.Rules)
            {
                if (t.FindSegment(rule.Seg) == null) throw new InvalidDataException("规则指向未登记段：" + rule.Id);
                if (rule.All.Count == 0) throw new InvalidDataException("规则没有条件：" + rule.Id);
                foreach (var c in rule.All)
                    if (t.FindMetric(rule.Seg, c.Metric) == null)
                        throw new InvalidDataException("规则指向未登记指标：" + rule.Id + "." + c.Metric);
            }
            if (t.ColdMaxPerClose > t.MaxPerClose) t.ColdMaxPerClose = t.MaxPerClose;
            return t;
        }

        private static GuLedgerOp ParseOp(string s)
        {
            switch (s)
            {
                case "ge": return GuLedgerOp.Ge;
                case "gt": return GuLedgerOp.Gt;
                case "le": return GuLedgerOp.Le;
                case "lt": return GuLedgerOp.Lt;
                case "eq": return GuLedgerOp.Eq;
                case "ne": return GuLedgerOp.Ne;
                default: throw new InvalidDataException("未知比较符：" + s);
            }
        }

        private static int Num(JsonElement e, string name, int dflt)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : dflt;

        private static string Str(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    /// <summary>一次命中的结果。</summary>
    public struct GuLedgerHit
    {
        public string RuleId;
        public string SegId;
        public string SegZh;
        public string SegEn;
        public string Cat;
        public int Prio;
        public string LabelZh;
        public string LabelEn;
        public int Value;
        /// <summary>
        /// 流水行要不要把数值跟在标签后面。组合规则的标签本身就是一句短叙述
        /// （「一滴没挡」），再挂个「0」就变成「一滴没挡 0」，读着别扭；单指标规则
        /// （「挨打」「跳牌」）挂数值才有数据感。由规则有没有自带标签决定。
        /// </summary>
        public bool ShowValue;

        /// <summary>
        /// 四枚实参：{0} 标签中（或指标中名） {1} 数值 {2} 标签英 {3} 数值。
        /// 中文句只引 {0}{1}、英文句只引 {2}{3}（同 R970 的中英分槽）。
        /// </summary>
        public string[] Args() => new[] { LabelZh, Value.ToString(CultureInfo.InvariantCulture), LabelEn, Value.ToString(CultureInfo.InvariantCulture) };

        public string Summary => ShowValue
            ? LabelZh + " " + Value.ToString(CultureInfo.InvariantCulture)
            : LabelZh;
    }

    /// <summary>
    /// 盘账：一段结束时报这一段真实发生的计数，而不是泛泛地「记了多少笔」。
    /// 三条设计：
    ///   1) 只报这一段真实发生过的事（数据来自 Add/Set），不猜；
    ///   2) 一次最多两句（冷时一句），有命中就报命中、没命中就报一句「没什么可记的」——
    ///      空手走也得有人说话，否则「每个选择都有系统参与」就是空话；
    ///   3) 每段只盘一次，盘完不自动清零（避免上层忘记 Open 就把上一段的数据又报一遍）。
    /// </summary>
    public sealed class GuLedger
    {
        public GuLedgerTable Table { get; }

        private readonly Dictionary<string, int> _values = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> _opened = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _closed = new HashSet<string>(StringComparer.Ordinal);
        private int _hits;
        private int _closes;

        public GuLedger(GuLedgerTable table)
        {
            Table = table ?? throw new ArgumentNullException(nameof(table));
        }

        public int Hits => _hits;
        public int Closes => _closes;
        public IReadOnlyCollection<string> ClosedSegments => _closed;

        private static string Key(string seg, string metric) => seg + "." + metric;

        /// <summary>标记一段开始。没 Open 过的段 Close 不出话（防止上层漏调）。</summary>
        public void Open(string segId)
        {
            if (Table.FindSegment(segId) == null) return;
            _opened.Add(segId);
            _closed.Remove(segId);
        }

        public bool IsOpen(string segId) => _opened.Contains(segId);

        /// <summary>累加。未知段/指标静默忽略（表是唯一真相，代码不自己造指标）。</summary>
        public void Add(string segId, string metricId, int delta = 1)
        {
            if (Table.FindMetric(segId, metricId) == null) return;
            string k = Key(segId, metricId);
            _values.TryGetValue(k, out int cur);
            _values[k] = cur + delta;
        }

        public void Set(string segId, string metricId, int value)
        {
            if (Table.FindMetric(segId, metricId) == null) return;
            _values[Key(segId, metricId)] = value;
        }

        public int Get(string segId, string metricId)
            => _values.TryGetValue(Key(segId, metricId), out int v) ? v : 0;

        /// <summary>这一段一共记了多少个动作（所有指标之和）。</summary>
        public int ActionsOf(string segId)
        {
            var seg = Table.FindSegment(segId);
            if (seg == null) return 0;
            int sum = 0;
            foreach (var m in seg.Metrics.Keys) sum += Get(segId, m);
            return sum;
        }

        public void ResetSegment(string segId)
        {
            var seg = Table.FindSegment(segId);
            if (seg == null) return;
            foreach (var m in seg.Metrics.Keys) _values.Remove(Key(segId, m));
            _opened.Remove(segId);
            _closed.Remove(segId);
        }

        /// <summary>
        /// 盘这一段。返回要说的几句（已按 prio 降序、同类去重、按冷/热限额截断）。
        /// 段没 Open 过、或已盘过，返回空。
        /// </summary>
        public List<GuLedgerHit> Close(string segId, GuWill? will = null)
        {
            var seg = Table.FindSegment(segId);
            var result = new List<GuLedgerHit>();
            if (seg == null) return result;
            if (!_opened.Contains(segId) || _closed.Contains(segId)) return result;
            if (ActionsOf(segId) < Table.MinActions) return result;

            var cand = new List<GuLedgerHit>();
            foreach (var rule in Table.Rules)
            {
                if (rule.Seg != segId) continue;
                bool ok = true;
                for (int i = 0; i < rule.All.Count; i++)
                    if (!rule.All[i].Eval(Get(segId, rule.All[i].Metric))) { ok = false; break; }
                if (!ok) continue;

                var main = rule.All[0];
                var metric = Table.FindMetric(segId, main.Metric);
                cand.Add(new GuLedgerHit
                {
                    RuleId = rule.Id,
                    SegId = segId,
                    SegZh = seg.Zh,
                    SegEn = seg.En,
                    Cat = rule.Cat,
                    Prio = rule.Prio,
                    LabelZh = rule.LabelZh.Length > 0 ? rule.LabelZh : (metric?.Zh ?? main.Metric),
                    LabelEn = rule.LabelEn.Length > 0 ? rule.LabelEn : (metric?.En ?? main.Metric),
                    Value = Get(segId, main.Metric),
                    ShowValue = rule.LabelZh.Length == 0
                });
            }

            cand.Sort((a, b) => b.Prio != a.Prio ? b.Prio.CompareTo(a.Prio) : string.CompareOrdinal(a.RuleId, b.RuleId));

            int limit = will != null && will.IsCold ? Table.ColdMaxPerClose : Table.MaxPerClose;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var h in cand)
            {
                if (result.Count >= limit) break;
                if (!seen.Add(h.Cat)) continue; // 同一类只取最优先的那句，避免「记住了/记住了/记住了」
                result.Add(h);
            }

            _closed.Add(segId);
            _closes++;
            _hits += result.Count;
            return result;
        }

        /// <summary>没命中时的兜底句参数（段中名、动作数、段英名、动作数）。</summary>
        public string[] CloseArgs(string segId)
        {
            var seg = Table.FindSegment(segId);
            string zh = seg?.Zh ?? segId;
            string en = seg?.En ?? segId;
            string n = ActionsOf(segId).ToString(CultureInfo.InvariantCulture);
            return new[] { zh, n, en, n };
        }

        /// <summary>流水行：`[推演 004] 盘账 · 这趟商店：只买不卖 3`。</summary>
        public string RecordLine(GuLedgerHit hit, int index)
        {
            string head = string.Format(CultureInfo.InvariantCulture, Table.RecordPrefix, index);
            return head + string.Format(CultureInfo.InvariantCulture, Table.RecordFormat, index, hit.SegZh, hit.Summary);
        }

        /// <summary>兜底流水行：`[推演 005] 盘账 · 这趟商店：2 笔`。</summary>
        public string CloseLine(string segId, int index)
        {
            var seg = Table.FindSegment(segId);
            string zh = seg?.Zh ?? segId;
            string head = string.Format(CultureInfo.InvariantCulture, Table.RecordPrefix, index);
            return head + string.Format(CultureInfo.InvariantCulture, Table.RecordFormat, index, zh,
                ActionsOf(segId).ToString(CultureInfo.InvariantCulture) + " 笔");
        }

        // ---------------------------------------------------------------
        // 存档：塞进意志段，键名 lg.*，值里不许有 `;` 与 `|`
        //   lg.v = combat.turns:3,shop.bought:2
        //   lg.c = combat,shop        （已盘过的段）
        //   lg.h = 7                  （累计命中数）
        // ---------------------------------------------------------------

        public List<KeyValuePair<string, string>> ExportPairs()
        {
            var sb = new StringBuilder();
            foreach (var kv in _values)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(kv.Key).Append(':').Append(kv.Value.ToString(CultureInfo.InvariantCulture));
            }
            var closed = new StringBuilder();
            foreach (var s in _closed)
            {
                if (closed.Length > 0) closed.Append(',');
                closed.Append(s);
            }
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("lg.v", sb.ToString()),
                new KeyValuePair<string, string>("lg.c", closed.ToString()),
                new KeyValuePair<string, string>("lg.h", _hits.ToString(CultureInfo.InvariantCulture))
            };
        }

        /// <summary>读档：先算临时变量，全成功才提交；坏档只报错，不清空已有账。</summary>
        public bool Import(IReadOnlyDictionary<string, string>? segment, out string error)
        {
            error = "";
            if (segment == null || segment.Count == 0) return true;
            if (!segment.TryGetValue("lg.v", out var vRaw) && !segment.TryGetValue("lg.c", out _)) return true;

            var vals = new Dictionary<string, int>(StringComparer.Ordinal);
            var closed = new HashSet<string>(StringComparer.Ordinal);
            int hits = _hits;
            try
            {
                if (!string.IsNullOrEmpty(vRaw))
                    foreach (var kv in vRaw.Split(','))
                    {
                        if (kv.Length == 0) continue;
                        var pair = kv.Split(':');
                        if (pair.Length != 2) throw new FormatException("lg.v 段格式错：" + kv);
                        var dot = pair[0].LastIndexOf('.');
                        if (dot <= 0) throw new FormatException("lg.v 段点名缺段前缀：" + pair[0]);
                        string seg = pair[0].Substring(0, dot);
                        string met = pair[0].Substring(dot + 1);
                        if (Table.FindMetric(seg, met) == null) continue; // 旧档里的指标已删，静默跳过
                        vals[pair[0]] = int.Parse(pair[1], CultureInfo.InvariantCulture);
                    }

                if (segment.TryGetValue("lg.c", out var cRaw) && !string.IsNullOrEmpty(cRaw))
                    foreach (var s in cRaw.Split(','))
                        if (s.Length > 0 && Table.FindSegment(s) != null) closed.Add(s);

                if (segment.TryGetValue("lg.h", out var hRaw) && !string.IsNullOrEmpty(hRaw))
                    hits = Math.Max(0, int.Parse(hRaw, CultureInfo.InvariantCulture));

                _values.Clear();
                foreach (var kv in vals) _values[kv.Key] = kv.Value;
                _closed.Clear();
                foreach (var s in closed) { _closed.Add(s); _opened.Add(s); }
                _hits = hits;
                return true;
            }
            catch (Exception ex)
            {
                error = "盘账存档读失败：" + ex.Message;
                return false;
            }
        }

        public void ResetRun()
        {
            _values.Clear();
            _opened.Clear();
            _closed.Clear();
            _hits = 0;
            _closes = 0;
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("盘账 ").Append(_closes).Append(" 段，命中 ").Append(_hits).Append(" 句。");
            return sb.ToString();
        }
    }
}
