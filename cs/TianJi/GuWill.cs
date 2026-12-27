// 蛊界万象 · 天机 —— 系统意志层（纯 C#，不依赖 Godot / RitsuLib）
// 一句话：R957 管账，R967 让它会开口，R968 让它看得见；这一层让它「有立场」。
//
// 为什么需要这一层：
//   会播报的系统只是语音助手。让玩家觉得「这是我的系统」的，是它记得你干过什么、
//   对你有个评价、会因此给你派不同的活、会因为你老是不接活而冷下来。
//   系统流小说的爽点全在这里：系统不是 NPC，是「另一双盯着你的眼睛」。
//
// 设计边界（守 R957 的纪律）：
//   1. 这里不算账、不发道痕——发钱只走 GuSystemState.Gain，避免两套经济。
//   2. 这里不写字：所有台词在 gu_system_voice.json 的 sys.will.* 类别，避免双份文案漂移。
//   3. 这里不碰 Godot：纯数据进、纯结论出，可离线全测。
//   4. 全程可存档可复现：画像分与拒绝记录写进存档的 w= 段，读档后性格不变。
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GuWheelMod.GuSystem
{
    /// <summary>一个画像维度：慎 / 莽 / 贪 / 舍 / 忍 / 狠。</summary>
    public sealed class GuWillAxis
    {
        public string Id = "";
        public string Zh = "";
        public string En = "";
        public string[] Titles = Array.Empty<string>();
        /// <summary>英文称号，与 Titles 一一对应。给英文句用（{3}），中文句用 Titles（{0}）。</summary>
        public string[] TitlesEn = Array.Empty<string>();

        /// <summary>强度档：0=未成形，1..3=对应 titles[0..2]。</summary>
        public int Band(int score, int[] bands)
        {
            int s = score < 0 ? -score : score;
            int n = 0;
            for (int i = 0; i < bands.Length && i < Titles.Length; i++)
                if (s >= bands[i]) n = i + 1;
            return n;
        }
    }

    /// <summary>意志表的容器（json 解析结果）。</summary>
    public sealed class GuWillTable
    {
        public string Schema = "";
        public readonly List<GuWillAxis> Axes = new();
        public int[] Bands = Array.Empty<int>();
        public readonly Dictionary<string, List<(string Axis, int Delta)>> Signals = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> TaskAxis = new(StringComparer.Ordinal);
        public readonly List<string> TaskOrder = new();
        public readonly HashSet<string> Hidden = new(StringComparer.Ordinal);

        public int ColdAfterRefusals = 3;
        public int SilenceQuietBeats = 6;
        public int RespectStreak = 6;
        public int TendencyAt = 6;
        public int TendencyEvery = 4;

        public int ClampMin = -40;
        public int ClampMax = 60;

        public int BandCount => Bands.Length;

        public GuWillAxis? Find(string id)
        {
            for (int i = 0; i < Axes.Count; i++)
                if (Axes[i].Id == id) return Axes[i];
            return null;
        }

        public int IndexOf(string id)
        {
            for (int i = 0; i < Axes.Count; i++)
                if (Axes[i].Id == id) return i;
            return -1;
        }

        public static GuWillTable Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("意志表为空");

            var t = new GuWillTable();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            t.Schema = Str(root, "schema");
            if (t.Schema != "gu-system-will/1")
                throw new FormatException("意志表版本不认：" + t.Schema);

            var bands = new List<int>();
            if (root.TryGetProperty("bands", out var be) && be.ValueKind == JsonValueKind.Array)
                foreach (var one in be.EnumerateArray())
                    if (one.ValueKind == JsonValueKind.Number) bands.Add(one.GetInt32());
            else
                throw new FormatException("意志表缺 bands");

            // bands 必须严格递增：档位判定依赖它，乱了称号会跳档
            for (int i = 1; i < bands.Count; i++)
                if (bands[i] <= bands[i - 1])
                    throw new FormatException("bands 非递增：" + string.Join(",", bands));

            var bt = new GuWillTable();
            bt.Bands = bands.ToArray();
            // 用同一个实例继续填
            t = bt;
            t.Schema = "gu-system-will/1";

            if (!root.TryGetProperty("axes", out var axes) || axes.ValueKind != JsonValueKind.Array)
                throw new FormatException("意志表缺 axes");

            foreach (var a in axes.EnumerateArray())
            {
                var ax = new GuWillAxis
                {
                    Id = Str(a, "id"),
                    Zh = Str(a, "zh"),
                    En = Str(a, "en"),
                    Titles = StrArray(a, "titles"),
                    TitlesEn = StrArray(a, "titlesEn")
                };
                if (ax.Id.Length == 0) throw new FormatException("轴缺 id");
                if (ax.Titles.Length != t.Bands.Length)
                    throw new FormatException("轴 " + ax.Id + " 的称号数 " + ax.Titles.Length
                                              + " 与档数 " + t.Bands.Length + " 不符");
                // 英文称号缺了会让英文句露中文（英文纪律），这是硬错不是软警告
                if (ax.TitlesEn.Length != ax.Titles.Length)
                    throw new FormatException("轴 " + ax.Id + " 的英文称号数 " + ax.TitlesEn.Length
                                              + " 与中文称号数 " + ax.Titles.Length + " 不符");
                if (t.Find(ax.Id) != null) throw new FormatException("轴重复：" + ax.Id);
                t.Axes.Add(ax);
            }
            if (t.Axes.Count == 0) throw new FormatException("意志表没有任何轴");

            if (!root.TryGetProperty("signals", out var sig) || sig.ValueKind != JsonValueKind.Object)
                throw new FormatException("意志表缺 signals");

            foreach (var p in sig.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Array)
                    throw new FormatException("信号 " + p.Name + " 的值不是数组");
                var list = new List<(string, int)>();
                foreach (var pair in p.Value.EnumerateArray())
                {
                    if (pair.ValueKind != JsonValueKind.Array) continue;
                    string axis = "";
                    int delta = 0;
                    int k = 0;
                    foreach (var e in pair.EnumerateArray())
                    {
                        if (k == 0 && e.ValueKind == JsonValueKind.String) axis = e.GetString() ?? "";
                        else if (k == 1 && e.ValueKind == JsonValueKind.Number) delta = e.GetInt32();
                        k++;
                    }
                    if (axis.Length == 0) continue;
                    if (t.Find(axis) == null)
                        throw new FormatException("信号 " + p.Name + " 指向不存在的轴：" + axis);
                    list.Add((axis, delta));
                }
                if (list.Count == 0) throw new FormatException("信号 " + p.Name + " 没有任何有效轴");
                t.Signals[p.Name] = list;
            }

            if (root.TryGetProperty("tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in tasks.EnumerateObject())
                {
                    string axis = p.Value.ValueKind == JsonValueKind.String ? (p.Value.GetString() ?? "") : "";
                    if (axis.Length > 0 && t.Find(axis) == null)
                        throw new FormatException("任务 " + p.Name + " 偏好不存在的轴：" + axis);
                    t.TaskAxis[p.Name] = axis;
                    t.TaskOrder.Add(p.Name);
                }
            }

            if (root.TryGetProperty("hidden", out var hid) && hid.ValueKind == JsonValueKind.Array)
                foreach (var one in hid.EnumerateArray())
                    if (one.ValueKind == JsonValueKind.String)
                    {
                        string id = one.GetString() ?? "";
                        if (id.Length > 0) t.Hidden.Add(id);
                    }

            if (root.TryGetProperty("mood", out var mood) && mood.ValueKind == JsonValueKind.Object)
            {
                t.ColdAfterRefusals = Int(mood, "coldAfterRefusals", t.ColdAfterRefusals);
                t.SilenceQuietBeats = Int(mood, "silenceQuietBeats", t.SilenceQuietBeats);
                t.RespectStreak = Int(mood, "respectStreak", t.RespectStreak);
                t.TendencyAt = Int(mood, "tendencyAt", t.TendencyAt);
                t.TendencyEvery = Int(mood, "tendencyEvery", t.TendencyEvery);
            }

            if (root.TryGetProperty("clamp", out var cl) && cl.ValueKind == JsonValueKind.Object)
            {
                t.ClampMin = Int(cl, "min", t.ClampMin);
                t.ClampMax = Int(cl, "max", t.ClampMax);
            }
            if (t.ClampMax <= t.ClampMin)
                throw new FormatException("clamp 区间非法：" + t.ClampMin + ".." + t.ClampMax);

            return t;
        }

        // ─────────── JSON 取值小工具（与 GuSystemTable 同款，不引第三方） ───────────

        private static string Str(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

        private static int Int(JsonElement e, string name, int dft)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : dft;

        private static string[] StrArray(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array)
                return Array.Empty<string>();
            var list = new List<string>();
            foreach (var one in v.EnumerateArray())
                if (one.ValueKind == JsonValueKind.String) list.Add(one.GetString() ?? "");
            return list.ToArray();
        }
    }

    /// <summary>
    /// 系统对宿主的评价账本。
    /// 它不判对错——只记「你偏哪边」，然后按这个偏好说话、派活、冷淡或高看。
    /// </summary>
    public sealed class GuWill
    {
        private readonly GuWillTable _t;
        private readonly Action<string>? _log;
        private readonly int[] _score;
        private readonly List<string> _refused = new();
        private readonly List<string> _offered = new();

        private int _refusals;
        private int _ticks;
        private int _lastTendencyTick = -999;

        public GuWill(GuWillTable table, Action<string>? log = null)
        {
            _t = table ?? throw new ArgumentNullException(nameof(table));
            _log = log;
            _score = new int[table.Axes.Count];
        }

        public GuWillTable Table => _t;

        /// <summary>记了多少次宿主行为。</summary>
        public int Ticks => _ticks;

        public int ScoreOf(string axisId)
        {
            int i = _t.IndexOf(axisId);
            return i < 0 ? 0 : _score[i];
        }

        /// <summary>某维度的强度档 0..3。</summary>
        public int BandOf(string axisId)
        {
            var ax = _t.Find(axisId);
            return ax == null ? 0 : ax.Band(ScoreOf(axisId), _t.Bands);
        }

        /// <summary>
        /// 记一次行为。信号不在表里就静默忽略（返回 false），绝不抛——
        /// 主树会在很多地方顺手调它，一个陌生信号不该把整局打断。
        /// </summary>
        public bool Tick(string signal, int times = 1)
        {
            if (string.IsNullOrEmpty(signal)) return false;
            if (!_t.Signals.TryGetValue(signal, out var deltas))
            {
                _log?.Invoke("[Will] 未登记信号：" + signal);
                return false;
            }
            if (times == 0) return false;

            bool changed = false;
            for (int i = 0; i < deltas.Count; i++)
            {
                int idx = _t.IndexOf(deltas[i].Axis);
                if (idx < 0) continue;
                int before = _score[idx];
                int next = before + deltas[i].Delta * times;
                if (next < _t.ClampMin) next = _t.ClampMin;
                if (next > _t.ClampMax) next = _t.ClampMax;
                if (next == before) continue;
                _score[idx] = next;
                changed = true;
            }
            if (changed)
            {
                _ticks++;
                _log?.Invoke("[Will] " + signal + "×" + times + " → " + Scores());
            }
            return changed;
        }

        // ───────────────────── 画像结论 ─────────────────────

        /// <summary>最突出的一维（比绝对值，平手取表序靠前）。全 0 或最高为 0 → 空串。</summary>
        public string TopAxis
        {
            get
            {
                int best = -1, bestAbs = 0;
                for (int i = 0; i < _score.Length; i++)
                {
                    int abs = _score[i] < 0 ? -_score[i] : _score[i];
                    if (abs > bestAbs) { bestAbs = abs; best = i; }
                }
                return best < 0 ? "" : _t.Axes[best].Id;
            }
        }

        public int TopStrength => BandOf(TopAxis);

        /// <summary>当前称号（例：莽 → 「不管不顾」）。未成形给空串，别硬造。</summary>
        public string Title
        {
            get
            {
                string top = TopAxis;
                if (top.Length == 0) return "";
                int b = BandOf(top);
                if (b <= 0) return "";
                var ax = _t.Find(top)!;
                return ax.Titles[b - 1];
            }
        }

        /// <summary>当前称号所属轴的中文名（「慎」/「莽」…）。</summary>
        public string TitleAxisZh
        {
            get
            {
                var ax = _t.Find(TopAxis);
                return ax == null ? "" : ax.Zh;
            }
        }

        /// <summary>英文称号（给英文句用）。未成形给空串。</summary>
        public string TitleEn
        {
            get
            {
                string top = TopAxis;
                if (top.Length == 0) return "";
                int b = BandOf(top);
                if (b <= 0) return "";
                var ax = _t.Find(top)!;
                return b - 1 < ax.TitlesEn.Length ? ax.TitlesEn[b - 1] : "";
            }
        }

        public string TitleAxisEn
        {
            get
            {
                var ax = _t.Find(TopAxis);
                return ax == null ? "" : ax.En;
            }
        }

        /// <summary>是否到了「该报一次画像」的时候：够分 + 距上次够远。</summary>
        public bool ShouldAnnounceTendency()
        {
            if (TopStrength <= 0) return false;
            if (_ticks < _t.TendencyAt) return false;
            if (_ticks - _lastTendencyTick < _t.TendencyEvery) return false;
            _lastTendencyTick = _ticks;
            return true;
        }

        /// <summary>
        /// 报画像要用的四个参数：{0}=中文称号 {1}=轴中文 {2}=英文称号 {3}=轴英文。
        /// 中文句只引用 {0}/{1}，英文句只引用 {2}/{3}——同一套实参填两语，谁都不会串味。
        /// </summary>
        public string[] TendencyArgs()
        {
            string titleZh = Title;
            string zh = TitleAxisZh;
            if (titleZh.Length == 0) titleZh = zh;
            string titleEn = TitleEn;
            string en = TitleAxisEn;
            if (titleEn.Length == 0) titleEn = en;
            return new[] { titleZh, zh, titleEn, en };
        }

        // ───────────────────── 派活 ─────────────────────

        /// <summary>某任务的画像偏置（越高越该派）。1 = 无偏好，3/5/7 = 一/二/三档。</summary>
        public int BiasOf(string taskId)
        {
            if (string.IsNullOrEmpty(taskId)) return 1;
            if (!_t.TaskAxis.TryGetValue(taskId, out var axis) || axis.Length == 0) return 1;
            return 1 + BandOf(axis) * 2;
        }

        /// <summary>
        /// 从候选里挑一条该派的活：先滤掉隐藏任务与已完成，再按偏置降序，平手按表序。
        /// 全滤光返回空串——那说明这一轮系统没什么好派的，宁可不说。
        /// </summary>
        public string PickTask(GuSystemState state, IEnumerable<string> candidates)
        {
            if (candidates == null) return "";
            string best = "";
            int bestBias = -1;
            int bestOrder = int.MaxValue;

            foreach (var id in candidates)
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (_t.Hidden.Contains(id)) continue;
                if (!_t.TaskAxis.ContainsKey(id)) continue;
                if (state != null && state.IsTaskDone(id)) continue;

                int bias = BiasOf(id);
                int order = _t.TaskOrder.IndexOf(id);
                if (order < 0) order = int.MaxValue - 1;

                if (bias > bestBias || (bias == bestBias && order < bestOrder))
                {
                    best = id; bestBias = bias; bestOrder = order;
                }
            }
            _log?.Invoke("[Will] 派活=" + (best.Length == 0 ? "(无)" : best) + " bias=" + bestBias);
            return best;
        }

        /// <summary>系统主动记下「这一轮给过哪些活」，供 recap 用。</summary>
        public void NoteOffered(string taskId)
        {
            if (string.IsNullOrEmpty(taskId)) return;
            if (!_offered.Contains(taskId)) _offered.Add(taskId);
        }

        public IReadOnlyList<string> Offered => _offered;

        // ───────────────────── 拒绝与冷淡 ─────────────────────

        /// <summary>宿主拒了一桩活。第三次起系统就不热了。</summary>
        public bool Refuse(string taskId, out int refusals)
        {
            if (!string.IsNullOrEmpty(taskId) && !_refused.Contains(taskId)) _refused.Add(taskId);
            _refusals++;
            refusals = _refusals;
            _log?.Invoke("[Will] 拒绝×" + _refusals + " task=" + (taskId ?? ""));
            return _refusals >= _t.ColdAfterRefusals;
        }

        public int Refusals => _refusals;

        public IReadOnlyList<string> Refused => _refused;

        /// <summary>冷下来了：不再主动搭话，只答不问。</summary>
        public bool IsCold => _refusals >= _t.ColdAfterRefusals;

        /// <summary>接活或打出漂亮一手，把冷脸消一点（不清零，要挣回来）。</summary>
        public void Warm(int amount = 1)
        {
            if (_refusals <= 0) return;
            _refusals -= amount;
            if (_refusals < 0) _refusals = 0;
            _log?.Invoke("[Will] 回暖，剩拒绝×" + _refusals);
        }

        /// <summary>连击够数 = 系统高看你一眼。</summary>
        public bool ShouldRespect(int streak) => streak >= _t.RespectStreak && streak > 0 && streak % _t.RespectStreak == 0;

        /// <summary>该不该问「你还在吗」：连静够久且不是冷脸状态（冷脸时它不问，这本身就是态度）。</summary>
        public bool ShouldSilence(int quietBeats)
            => !IsCold && quietBeats >= _t.SilenceQuietBeats && quietBeats % _t.SilenceQuietBeats == 0;

        // ───────────────────── 文本 ─────────────────────

        public string Scores()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _score.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(_t.Axes[i].Id).Append('=').Append(_score[i]);
            }
            return sb.ToString();
        }

        /// <summary>给控制台 / 面板看的一段（中文，能直接显示）。</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("— 天 机 · 意 志 —");
            for (int i = 0; i < _score.Length; i++)
            {
                var ax = _t.Axes[i];
                int b = ax.Band(_score[i], _t.Bands);
                string title = b > 0 ? ax.Titles[b - 1] : "—";
                sb.AppendLine(ax.Zh + " " + _score[i].ToString(CultureInfo.InvariantCulture).PadLeft(4)
                              + "  " + title);
            }
            sb.Append("记 ").Append(_ticks).Append(" 笔");
            if (TopStrength > 0) sb.Append("　当前：").Append(TitleAxisZh).Append("·").Append(Title);
            if (_refusals > 0) sb.Append("　拒活 ").Append(_refusals).Append(" 次").Append(IsCold ? "（已冷）" : "");
            sb.AppendLine();
            return sb.ToString();
        }

        // ───────────────────── 存档（独立一段，挂在主存档的 w= 后） ─────────────────────

        /// <summary>
        /// 格式：w1;s=cau:3,ras:8;f=2;r=t_a,t_b;o=t_c
        /// 用 ';' 而不是 '|' 分隔：主存档是单行 '|' 分段，意志段要能整段塞进一个 '|' 格里，
        /// 否则内层 '|' 会把主的段切开（GuSystemState.Import 按 '|' 走）。
        /// </summary>
        public string Export()
        {
            var sb = new StringBuilder();
            sb.Append("w1;s=");
            bool first = true;
            for (int i = 0; i < _score.Length; i++)
            {
                if (_score[i] == 0) continue;
                if (!first) sb.Append(',');
                sb.Append(_t.Axes[i].Id).Append(':').Append(_score[i]);
                first = false;
            }
            sb.Append(";f=").Append(_refusals);
            sb.Append(";r=").Append(string.Join(",", _refused));
            sb.Append(";o=").Append(string.Join(",", _offered));
            return sb.ToString();
        }

        public bool Import(string blob, out string err)
        {
            err = "";
            // 先算到临时变量，成功才提交：读档失败绝不能把当前性格清成半截（否则重进一次档就失忆）
            var tmpScore = new int[_score.Length];
            var tmpRefused = new List<string>();
            var tmpOffered = new List<string>();
            int tmpRefusals = 0;

            try
            {
                if (string.IsNullOrWhiteSpace(blob)) { err = "意志段为空"; return false; }
                var norm = blob.Trim();
                if (norm.StartsWith("w=", StringComparison.Ordinal)) norm = norm.Substring(2);
                // 兼容 '|' 与 ';' 两种分隔：老的 '|' 写法仍能读，新写法能整段塞进主档
                norm = norm.Replace('|', ';');
                var parts = norm.Split(';', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || parts[0] != "w1") { err = "意志段版本不认：" + parts[0]; return false; }

                foreach (var seg in parts)
                {
                    int eq = seg.IndexOf('=');
                    if (eq < 0) continue;
                    string head = seg.Substring(0, eq);
                    string body = seg.Substring(eq + 1);
                    switch (head)
                    {
                        case "s":
                            foreach (var kv in body.Split(',', StringSplitOptions.RemoveEmptyEntries))
                            {
                                var p = kv.Split(':');
                                if (p.Length != 2) continue;
                                int idx = _t.IndexOf(p[0]);
                                if (idx < 0) continue;   // 表里删掉的轴：静默丢弃，不炸档
                                tmpScore[idx] = int.Parse(p[1], CultureInfo.InvariantCulture);
                            }
                            break;
                        case "f":
                            tmpRefusals = int.Parse(body, CultureInfo.InvariantCulture);
                            if (tmpRefusals < 0) tmpRefusals = 0;
                            break;
                        case "r":
                            foreach (var one in body.Split(',', StringSplitOptions.RemoveEmptyEntries))
                                if (!tmpRefused.Contains(one)) tmpRefused.Add(one);
                            break;
                        case "o":
                            foreach (var one in body.Split(',', StringSplitOptions.RemoveEmptyEntries))
                                if (!tmpOffered.Contains(one)) tmpOffered.Add(one);
                            break;
                    }
                }

                Array.Copy(tmpScore, _score, _score.Length);
                _refused.Clear();
                _refused.AddRange(tmpRefused);
                _offered.Clear();
                _offered.AddRange(tmpOffered);
                _refusals = tmpRefusals;
                return true;
            }
            catch (Exception e)
            {
                err = "读意志段异常：" + e.Message;
                return false;
            }
        }

        public void ResetRun()
        {
            Array.Clear(_score, 0, _score.Length);
            _refused.Clear();
            _offered.Clear();
            _refusals = 0;
            _ticks = 0;
            _lastTendencyTick = -999;
            _log?.Invoke("[Will] 新的一局，意志归零");
        }
    }
}
