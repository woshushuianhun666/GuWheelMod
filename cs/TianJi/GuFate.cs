using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GuWheelMod.GuSystem
{
    /// <summary>吉 / 平 / 凶。</summary>
    public enum GuFateBand
    {
        Good = 0,
        Even = 1,
        Bad = 2
    }

    /// <summary>一个判定点（进精英前、开箱、首领前、进店……）。</summary>
    public sealed class GuFatePoint
    {
        public string Id = "";
        public string Zh = "";
        public string En = "";
        /// <summary>这一局只有一次机会。</summary>
        public bool Once = true;
        /// <summary>到点时系统主动开口的百分比（0~100）。不给机会就不问，别变成每次进屋都弹窗。</summary>
        public int Offer = 60;
    }

    /// <summary>一档判定的定义与代价。</summary>
    public sealed class GuFateBandDef
    {
        public string Id = "";
        public string Zh = "";
        public string En = "";
        /// <summary>平账用：只有正数才进 Gain（负数会破坏 earned/spent 对账）。</summary>
        public int Trace = 0;
        /// <summary>凶不加到「已得」，但把下次的吉线往下压这么多（内部的债，可回正）。</summary>
        public int Debt = 0;
        public string Note = "";
    }

    /// <summary>gu_system_fate.json 的强类型视图。</summary>
    public sealed class GuFateTable
    {
        public string Schema = "";
        public int Faces = 100;
        public int GoodBelow = 45;
        public int EvenBelow = 85;
        public int BiasScale = 40;
        public int BiasFloor = -18;
        public int BiasCeil = 18;
        public int DebtCap = 15;
        public int DebtRelief = 5; // 吉/平各消一点债，凶才不是一辈子的判决
        public readonly Dictionary<string, int> WillBias = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly List<GuFatePoint> Points = new List<GuFatePoint>();
        public readonly Dictionary<string, GuFateBandDef> Bands = new Dictionary<string, GuFateBandDef>(StringComparer.Ordinal);
        public string RecordPrefix = "[推演 {0:000}] ";
        public string RecordFormat = "天机判定：{1} · {2}（第 {3} 层）";
        public string RecordDecline = "天机判定：{1} · 没摇（第 {2} 层）";

        public GuFatePoint? FindPoint(string id)
        {
            for (int i = 0; i < Points.Count; i++)
                if (Points[i].Id == id) return Points[i];
            return null;
        }

        public GuFateBandDef BandDef(GuFateBand b) => Bands[b == GuFateBand.Good ? "good" : b == GuFateBand.Even ? "even" : "bad"];

        /// <summary>
        /// 偏移后的判定。bias 为正是「天帮你」——等价于判定值往下走。
        /// 减法而不是改阈值：阈值可以越界，减法不会。
        /// </summary>
        public GuFateBand BandOf(int value, int bias)
        {
            int v = value - bias;
            if (v < GoodBelow) return GuFateBand.Good;
            if (v < EvenBelow) return GuFateBand.Even;
            return GuFateBand.Bad;
        }

        public static GuFateTable Load(string path)
        {
            using var fs = File.OpenRead(path);
            using var doc = JsonDocument.Parse(fs);
            return Parse(doc.RootElement);
        }

        public static GuFateTable Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return Parse(doc.RootElement);
        }

        public static GuFateTable Parse(JsonElement root)
        {
            var t = new GuFateTable();
            if (root.TryGetProperty("schema", out var sc)) t.Schema = sc.GetString() ?? "";

            if (root.TryGetProperty("dice", out var dice))
            {
                t.Faces = Num(dice, "faces", 100);
                t.GoodBelow = Num(dice, "goodBelow", 45);
                t.EvenBelow = Num(dice, "evenBelow", 85);
                t.BiasScale = Math.Max(1, Num(dice, "biasScale", 40));
                t.BiasFloor = Num(dice, "biasFloor", -18);
                t.BiasCeil = Num(dice, "biasCeil", 18);
                t.DebtCap = Math.Max(0, Num(dice, "debtCap", 15));
                t.DebtRelief = Math.Max(0, Num(dice, "debtRelief", 5));
                if (dice.TryGetProperty("willBias", out var wb) && wb.ValueKind == JsonValueKind.Object)
                    foreach (var p in wb.EnumerateObject())
                        t.WillBias[p.Name] = p.Value.GetInt32();
            }

            if (root.TryGetProperty("points", out var ps) && ps.ValueKind == JsonValueKind.Array)
                foreach (var p in ps.EnumerateArray())
                    t.Points.Add(new GuFatePoint
                    {
                        Id = Str(p, "id"),
                        Zh = Str(p, "zh"),
                        En = Str(p, "en"),
                        Once = !p.TryGetProperty("once", out var once) || once.GetBoolean(),
                        Offer = Num(p, "offer", 60)
                    });

            if (root.TryGetProperty("bands", out var bs) && bs.ValueKind == JsonValueKind.Object)
                foreach (var p in bs.EnumerateObject())
                    t.Bands[p.Name] = new GuFateBandDef
                    {
                        Id = p.Value.TryGetProperty("id", out var bid) ? bid.GetString() ?? p.Name : p.Name,
                        Zh = Str(p.Value, "zh"),
                        En = Str(p.Value, "en"),
                        Trace = Num(p.Value, "trace", 0),
                        Debt = Num(p.Value, "debt", 0),
                        Note = Str(p.Value, "note")
                    };

            if (root.TryGetProperty("record", out var rec))
            {
                var pre = Str(rec, "prefix");
                var fmt = Str(rec, "format");
                var dcl = Str(rec, "decline");
                if (pre.Length > 0) t.RecordPrefix = pre;
                if (fmt.Length > 0) t.RecordFormat = fmt;
                if (dcl.Length > 0) t.RecordDecline = dcl;
            }

            foreach (var need in new[] { "good", "even", "bad" })
                if (!t.Bands.ContainsKey(need))
                    throw new InvalidDataException("gu_system_fate.json 缺判定档：" + need);

            if (t.Points.Count == 0) throw new InvalidDataException("gu_system_fate.json 没有判定点");
            if (t.Faces < 2) throw new InvalidDataException("faces 必须 ≥ 2");
            if (t.GoodBelow < 1 || t.GoodBelow > t.EvenBelow || t.EvenBelow >= t.Faces)
                throw new InvalidDataException("吉/平 阈值必须满足 1 ≤ goodBelow ≤ evenBelow < faces");
            return t;
        }

        private static int Num(JsonElement e, string name, int dflt)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : dflt;

        private static string Str(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    /// <summary>一次判定的结果（值、档、偏移、流水行）。</summary>
    public struct GuFateRoll
    {
        public string PointId;
        public string PointZh;
        public string PointEn;
        public int Value;
        public int Bias;
        public GuFateBand Band;
        public int Trace;
        public int Index;
        public int Seed;

        public string BandZh => Band == GuFateBand.Good ? "吉" : Band == GuFateBand.Even ? "平" : "凶";
        public string BandEn => Band == GuFateBand.Good ? "Favorable" : Band == GuFateBand.Even ? "Even" : "Ominous";

        /// <summary>
        /// 给 GuVoice 的两枚实参：{0} 中文点名、{1} 英文点名。
        /// 中文句只许引 {0}、英文句只许引 {1}（同一套实参填两语，混引必露空洞）。
        /// </summary>
        public string[] Args() => new[] { PointZh, PointEn };
    }

    /// <summary>
    /// 天机判定：玩家在既定节点主动「摇一卦」，系统当场给吉凶，并记进流水。
    /// 设计三条：
    ///   1) 同种子必复现——值只由 (runSeed, 点名, 该点第几次) 决定，读档重进摇不出第二个结果，SL 刷吉不成立。
    ///   2) 认知参与——先问再摇，摇了才生效；不摇也算一次选择，系统照例答一句。
    ///   3) 有代价但不破账——凶不扣道痕（会让 earned/spent 对不上），改压下次吉线，且吉/平各消一点债。
    /// </summary>
    public sealed class GuFate
    {
        public GuFateTable Table { get; }

        private int _seed;
        private int _rolls;
        private int _debt;
        private readonly Dictionary<string, int> _rollCount = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> _offered = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _declined = new HashSet<string>(StringComparer.Ordinal);
        private GuFateRoll? _last;

        public GuFate(GuFateTable table, int runSeed = 0)
        {
            Table = table ?? throw new ArgumentNullException(nameof(table));
            _seed = runSeed;
        }

        public int Seed => _seed;
        public int Rolls => _rolls;
        public int Debt => _debt;
        public int OfferedCount => _offered.Count;
        public int DeclinedCount => _declined.Count;
        public GuFateRoll? LastRoll => _last;
        public IReadOnlyCollection<string> RolledPoints => _rollCount.Keys;

        public void Reseed(int runSeed)
        {
            _seed = runSeed;
        }

        /// <summary>这个点已经摇过几次（存档要存它，否则读档后判定序列会错位）。</summary>
        public int RollIndexOf(string pointId)
            => _rollCount.TryGetValue(pointId, out int n) ? n : 0;

        /// <summary>
        /// 到点了要不要开口问「摇一卦」。
        /// 只有一次机会的点，问过/摇过就不再问；没摇过但拒绝了也算问过。
        /// </summary>
        public bool ShouldOffer(string pointId)
        {
            var p = Table.FindPoint(pointId);
            if (p == null) return false;
            if (p.Once && (_offered.Contains(pointId) || _rollCount.ContainsKey(pointId))) return false;
            int pick = (int)(Hash(_seed, "offer:" + pointId, 0) % 100u);
            return pick < p.Offer;
        }

        /// <summary>记一次「问过了」。</summary>
        public void MarkOffered(string pointId) => _offered.Add(pointId);

        /// <summary>玩家说「不摇」。知道就不问第二次，也不挽留。</summary>
        public void Decline(string pointId)
        {
            _offered.Add(pointId);
            _declined.Add(pointId);
        }

        public bool HasDeclined(string pointId) => _declined.Contains(pointId);

        /// <summary>当前天机偏移：意志画像的偏置减去凶留下的债。正数=偏吉。</summary>
        public int EffectiveBias(GuWill? will)
        {
            int b = WillBiasOf(will) - _debt;
            return Math.Clamp(b, Table.BiasFloor - Table.DebtCap, Table.BiasCeil);
        }

        /// <summary>意志画像带来的偏置（不含债）。褒义轴抬高吉线，贬义轴压低。</summary>
        public int WillBiasOf(GuWill? will)
        {
            if (will == null || Table.WillBias.Count == 0) return 0;
            int raw = 0;
            foreach (var kv in Table.WillBias)
                raw += will.ScoreOf(kv.Key) * kv.Value;
            int b = raw / Table.BiasScale; // 整数除法，可复现，不引入浮点
            return Math.Clamp(b, Table.BiasFloor, Table.BiasCeil);
        }

        /// <summary>摇一卦。同 (seed, pointId, 该点序号) 永远同一个值。</summary>
        public GuFateRoll Roll(string pointId, GuWill? will = null)
        {
            var p = Table.FindPoint(pointId)
                    ?? throw new ArgumentException("未登记的判定点：" + pointId, nameof(pointId));

            int idx = RollIndexOf(pointId);
            int value = (int)(Hash(_seed, pointId, idx) % (uint)Table.Faces);
            int bias = EffectiveBias(will);
            var band = Table.BandOf(value, bias);
            var def = Table.BandDef(band);

            _rollCount[pointId] = idx + 1;
            _offered.Add(pointId);
            _rolls++;

            if (def.Debt > 0) _debt = Math.Min(Table.DebtCap, _debt + def.Debt);
            else _debt = Math.Max(0, _debt - Table.DebtRelief);

            var roll = new GuFateRoll
            {
                PointId = p.Id,
                PointZh = p.Zh,
                PointEn = p.En,
                Value = value,
                Bias = bias,
                Band = band,
                Trace = def.Trace,
                Index = idx + 1,
                Seed = _seed
            };
            _last = roll;
            return roll;
        }

        /// <summary>把判定结果落到账上。只有正的才进账（负数会破坏 earned/spent 对账）。返回实际加的道痕。</summary>
        public int Apply(GuSystemState? state, GuFateRoll roll)
        {
            if (state == null || roll.Trace <= 0) return 0;
            state.Gain(roll.Trace, "fate:" + roll.PointId);
            return roll.Trace;
        }

        /// <summary>流水行：`[推演 031] 天机判定：凶 · 精英前（第 3 层）`。这是玩家回看的「跑团记录」。</summary>
        public string RecordLine(GuFateRoll roll, int floor, int index)
        {
            string head = string.Format(CultureInfo.InvariantCulture, Table.RecordPrefix, index);
            return head + string.Format(CultureInfo.InvariantCulture, Table.RecordFormat,
                index, roll.PointZh, roll.BandZh, Math.Max(1, floor));
        }

        /// <summary>没摇的流水行：留着才是账本——「这里他怂了」也得记。</summary>
        public string DeclineLine(string pointId, int floor, int index)
        {
            var p = Table.FindPoint(pointId);
            string zh = p?.Zh ?? pointId;
            string head = string.Format(CultureInfo.InvariantCulture, Table.RecordPrefix, index);
            return head + string.Format(CultureInfo.InvariantCulture, Table.RecordDecline, index, zh, Math.Max(1, floor));
        }

        // ---------------------------------------------------------------
        // 存档：三格，全部塞进意志段（`w=...` 内部用 `;` 分键值），值里不许出现 `;` 与 `|`。
        //   fa.p = elite.before:2,boss.before:1
        //   fa.d = 10      （债）
        //   fa.t = 3       （总次数）
        // ---------------------------------------------------------------

        public List<KeyValuePair<string, string>> ExportPairs()
        {
            var sb = new StringBuilder();
            foreach (var kv in _rollCount)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(kv.Key).Append(':').Append(kv.Value.ToString(CultureInfo.InvariantCulture));
            }
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("fa.p", sb.ToString()),
                new KeyValuePair<string, string>("fa.d", _debt.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("fa.t", _rolls.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("fa.s", _seed.ToString(CultureInfo.InvariantCulture))
            };
        }

        /// <summary>
        /// 读档。先算临时变量，全部成功才提交——坏档只报错，不清空已有计数。
        /// </summary>
        public bool Import(IReadOnlyDictionary<string, string>? segment, out string error)
        {
            error = "";
            if (segment == null || segment.Count == 0) return true;
            if (!segment.TryGetValue("fa.p", out var pRaw)) return true;

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            try
            {
                if (!string.IsNullOrEmpty(pRaw))
                    foreach (var kv in pRaw.Split(','))
                    {
                        if (kv.Length == 0) continue;
                        var pair = kv.Split(':');
                        if (pair.Length != 2) throw new FormatException("fa.p 段格式错：" + kv);
                        if (Table.FindPoint(pair[0]) == null) continue; // 旧档里的点名已删，静默跳过
                        counts[pair[0]] = Math.Max(0, int.Parse(pair[1], CultureInfo.InvariantCulture));
                    }

                int debt = 0, rolls = 0, seed = _seed;
                if (segment.TryGetValue("fa.d", out var dRaw) && dRaw.Length > 0)
                    debt = Math.Clamp(int.Parse(dRaw, CultureInfo.InvariantCulture), 0, Table.DebtCap);
                if (segment.TryGetValue("fa.t", out var tRaw) && tRaw.Length > 0)
                    rolls = Math.Max(0, int.Parse(tRaw, CultureInfo.InvariantCulture));
                if (segment.TryGetValue("fa.s", out var sRaw) && sRaw.Length > 0)
                    seed = int.Parse(sRaw, CultureInfo.InvariantCulture);

                _rollCount.Clear();
                foreach (var kv in counts) _rollCount[kv.Key] = kv.Value;
                _debt = debt;
                _rolls = rolls;
                _seed = seed;
                _offered.UnionWith(counts.Keys);
                return true;
            }
            catch (Exception ex)
            {
                error = "天机存档读失败：" + ex.Message;
                return false;
            }
        }

        public void ResetRun(int runSeed = 0)
        {
            _seed = runSeed;
            _rolls = 0;
            _debt = 0;
            _rollCount.Clear();
            _offered.Clear();
            _declined.Clear();
            _last = null;
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("天机 摇").Append(_rolls).Append("次");
            sb.Append("，债").Append(_debt);
            if (_last.HasValue)
                sb.Append("，最近：").Append(_last.Value.PointZh).Append('·').Append(_last.Value.BandZh)
                  .Append('（').Append(_last.Value.Value).Append('+').Append(_last.Value.Bias).Append('）');
            if (_declined.Count > 0) sb.Append("，没摇 ").Append(_declined.Count).Append(" 次");
            sb.Append('。');
            return sb.ToString();
        }

        // ---------------------------------------------------------------
        // 确定性散列：不引 Random（跨运行时/跨版本不保证同序列），只用手算散列。
        // ---------------------------------------------------------------

        private static uint Hash(int seed, string key, int index)
        {
            unchecked
            {
                uint h = 2166136261u ^ (uint)seed;
                foreach (char c in key)
                {
                    h ^= (byte)(c & 0xFF); h *= 16777619u;
                    h ^= (byte)(c >> 8);  h *= 16777619u;
                }
                h ^= (uint)index; h *= 16777619u;
                h ^= h >> 13; h *= 0x5BD1E995u; h ^= h >> 15;
                return h;
            }
        }
    }
}
