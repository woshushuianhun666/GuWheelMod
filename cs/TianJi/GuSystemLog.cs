using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GuTianJi.Chron
{
    /// <summary>
    /// 系统值班记录里的一行。
    ///
    /// 与日记的区别（这是本层存在的理由）：
    ///   · 日记是「一天一页的文学体」，写的是宿主；这里是一笔一笔的值班台账，写的是我。
    ///   · 日记只活在这一局；这里有真实日历日（Date）与真实钟点（Clock），跨局跨天累积，
    ///     所以玩家隔三天回来，账龄是真的三天，不是「第 1 日」。
    ///   · 日记要翻页看故事；这里一眼扫下来是流水，像机房墙角那本值班日志。
    /// </summary>
    public sealed class GuSysLogEntry
    {
        /// <summary>真实日历日，yyyy-MM-dd。这是「历史感」的物理来源，不是编的蛊历。</summary>
        public string Date = "";
        /// <summary>真实钟点，HH:mm。</summary>
        public string Clock = "";
        /// <summary>第几次开机（跨局累计，不清零）。</summary>
        public int Runs;
        /// <summary>蛊历第几日（本局内推进）。</summary>
        public int Day;
        /// <summary>第几层。</summary>
        public int Floor;
        /// <summary>类别键：boot/room/elite/boss/shop/rest/chest/event/hurt/death/win/diary/legacy/idle。</summary>
        public string Kind = "";
        /// <summary>正文（已填占位符、已截断，最长 <see cref="GuSystemLog.MaxLen"/>）。</summary>
        public string Text = "";
        /// <summary>场合补充，如房间名/怪物名/商品名，可为空。</summary>
        public string Where = "";

        public string Stamp => Date.Length >= 5 ? Date.Substring(5) + " " + Clock : Date + " " + Clock;

        public override string ToString() => Stamp + " ·" + Kind + "· " + Text;
    }

    /// <summary>
    /// 「系统纪事」：我自己的值班日志。
    ///
    /// 为什么它必须落盘、必须带真实日期：玩家要的「历史感」不能靠文案硬编。
    /// 一句「这是我们第 7 次一起下墓」只有真的数得出 7 次才不心虚；
    /// 一句「上回你也是死在这层」只有上一局的日期真在账上才叫历史。
    /// 所以本类只管三件事：追加（去重）、封存（超容归档）、读写（坏档不抛）。
    /// 纯 C#，不引用 Godot，探针能直接跑。
    /// </summary>
    public sealed class GuSystemLog
    {
        /// <summary>账本容量。满了从最旧的丢，真正的老账由调用方落 archive 文件。</summary>
        public const int Cap = 1200;
        /// <summary>单条正文上限（字符）。面板一行放得下，也防模板填出长句。</summary>
        public const int MaxLen = 46;

        private const char SepField = '\u0003';
        private const char SepLine = '\u0004';

        private readonly List<GuSysLogEntry> _e = new();

        /// <summary>累计开机次数（跨局、跨天，只增不减）。</summary>
        public int Runs { get; private set; }
        /// <summary>这本账开张那天（yyyy-MM-dd）。空 = 还没开张。</summary>
        public string BornOn { get; private set; } = "";
        /// <summary>被挤掉/归档的条数（账龄用得上：说明这本账比 1200 条更长）。</summary>
        public int Archived { get; private set; }

        public int Count => _e.Count;
        public IReadOnlyList<GuSysLogEntry> Entries => _e;
        public GuSysLogEntry? Last => _e.Count == 0 ? null : _e[_e.Count - 1];

        /// <summary>开机一次。同一真实日期重复调用不会重复计数（只补日期，不加次数）。</summary>
        public void Boot(string today, bool countRuns = true)
        {
            if (string.IsNullOrEmpty(today)) today = Today();
            if (BornOn.Length == 0) BornOn = today;
            if (countRuns) Runs++;
        }

        /// <summary>
        /// 追加一笔。去重的判据是「同类别 + 同正文 + 同类同日同层」——
        /// 读档重进会重放同一批事件，不去重的话账本立刻变成复读机（E-872 的血）。
        /// 返回 false 表示被去重挡下（不是错误）。
        /// </summary>
        public bool Append(GuSysLogEntry e)
        {
            if (e is null || e.Text.Length == 0) return false;

            if (e.Date.Length == 0) e.Date = Today();
            if (e.Text.Length > MaxLen) e.Text = Clip(e.Text, MaxLen);
            if (BornOn.Length == 0) BornOn = e.Date;

            int from = Math.Max(0, _e.Count - 3);
            for (int i = from; i < _e.Count; i++)
            {
                var p = _e[i];
                if (p.Kind == e.Kind && p.Text == e.Text && p.Day == e.Day && p.Floor == e.Floor)
                    return false;
            }

            _e.Add(e);
            if (_e.Count > Cap)
            {
                int drop = _e.Count - Cap;
                _e.RemoveRange(0, drop);
                Archived += drop;
            }
            return true;
        }

        /// <summary>账龄：这本账到底陪着宿主多久了。</summary>
        public string Age()
        {
            if (BornOn.Length == 0) return "账还没开张";
            string span = "";
            try
            {
                if (DateTime.TryParseExact(BornOn, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var b))
                {
                    int d = (DateTime.Today - b.Date).Days;
                    span = d <= 0 ? "今日开张" : d == 1 ? "开了 1 天" : "开了 " + d + " 天";
                }
            }
            catch { }
            var sb = new StringBuilder();
            sb.Append("自 ").Append(BornOn).Append(" 起");
            if (span.Length > 0) sb.Append("（").Append(span).Append("）");
            sb.Append("　第 ").Append(Runs).Append(" 次开机");
            sb.Append("　账上 ").Append(_e.Count).Append(" 条");
            if (Archived > 0) sb.Append("（另有 ").Append(Archived).Append(" 条已归档）");
            return sb.ToString();
        }

        public string Describe()
            => "系统纪事：" + _e.Count + " 条 / 开机 " + Runs + " 次 / 开张 " + (BornOn.Length == 0 ? "未" : BornOn)
               + " / 归档 " + Archived;

        // ── 读写 ────────────────────────────────────────────────
        public string Export()
        {
            var sb = new StringBuilder();
            sb.Append("V1").Append(SepField).Append(Runs).Append(SepField).Append(BornOn)
              .Append(SepField).Append(Archived).Append(SepLine);
            foreach (var e in _e)
            {
                sb.Append(e.Date).Append(SepField)
                  .Append(e.Clock).Append(SepField)
                  .Append(e.Runs).Append(SepField)
                  .Append(e.Day).Append(SepField)
                  .Append(e.Floor).Append(SepField)
                  .Append(e.Kind).Append(SepField)
                  .Append(Safe(e.Where)).Append(SepField)
                  .Append(Safe(e.Text)).Append(SepLine);
            }
            return sb.ToString();
        }

        /// <summary>读档。任何一段坏掉都只丢那一段，绝不抛——账本坏了不能拖死开局。</summary>
        public static GuSystemLog Import(string? blob)
        {
            var log = new GuSystemLog();
            if (string.IsNullOrEmpty(blob)) return log;

            try
            {
                var lines = blob!.Split(SepLine);
                bool head = false;
                foreach (var raw in lines)
                {
                    if (raw.Length == 0) continue;
                    var f = raw.Split(SepField);

                    if (!head && f.Length >= 4 && f[0] == "V1")
                    {
                        head = true;
                        if (int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) log.Runs = r;
                        log.BornOn = f[2] ?? "";
                        if (int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int a)) log.Archived = a;
                        continue;
                    }
                    if (f.Length < 8) continue;   // 8 个字段：日期/钟点/开机/日/层/类/场合/正文

                    var e = new GuSysLogEntry
                    {
                        Date = f[0],
                        Clock = f[1],
                        Kind = f[5],
                        Where = f[6],
                        Text = f[7],
                    };
                    int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.Runs);
                    int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.Day);
                    int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out e.Floor);
                    if (e.Text.Length == 0) continue;
                    if (e.Text.Length > MaxLen) e.Text = Clip(e.Text, MaxLen);
                    log._e.Add(e);
                }
            }
            catch
            {
                return new GuSystemLog();
            }
            return log;
        }

        // ── 小工具 ──────────────────────────────────────────────
        public static string Today() => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        public static string Now() => DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);

        private static string Safe(string s) => s.Replace(SepField, ' ').Replace(SepLine, ' ').Replace('\n', ' ');

        /// <summary>截断到限长：优先断在标点，断不了就硬断（宁短不失礼）。</summary>
        public static string Clip(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
            int cut = max;
            for (int i = max - 1; i >= max / 2; i--)
            {
                char c = s[i];
                if (c == '。' || c == '，' || c == '！' || c == '？' || c == '；' || c == '…')
                {
                    cut = i + 1;
                    break;
                }
            }
            return s.Substring(0, Math.Max(1, cut));
        }
    }

    /// <summary>
    /// 值班日志的口吻。
    ///
    /// 三条纪律（与 R995 当场层一致，别让两层说同一种话）：
    ///   1 第一人称是「我」——我是系统，不是旁白；对宿主一律称「你」。
    ///   2 会吐槽，但不骂人：刺的是行为（你在火堆前站了三次），不是人格。
    ///   3 短。一行放得下，扫账本不该停下来读。
    /// 占位符：{宿主}{日}{层}{房}{条}{血}。填不进去就留空，不抛。
    /// </summary>
    public static class GuSysLogVoice
    {
        private static readonly Dictionary<string, string[]> Pool = new(StringComparer.Ordinal)
        {
            ["boot"] = new[]
            {
                "叮。宿主{宿主}，第{条}次开机，我还在。",
                "账本翻到新的一页。你上次留下的东西我都记着。",
                "开机。别急着走，先把命数看一眼。",
                "第{条}次。我记得每一次，你只用记得活着。",
                "叮。这次我不打算客气了。",
            },
            ["room"] = new[]
            {
                "第{层}层，{房}。进去吧，我盯着。",
                "{房}。这里的味道不对，你闻不出来。",
                "第{层}层了。腿软就直说，我不笑。",
                "{房}——记住这地方，将来会用上。",
                "走吧。我在账上给你留了位置。",
            },
            ["elite"] = new[]
            {
                "精英。它比我更想让你死。",
                "{房}。这一场能看出你值不值我留着。",
                "别硬顶。你血条我看得比你清楚。",
                "精英怪不傻，傻的是站它面前的你。",
                "打赢我记一笔，打输我记一辈子。",
            },
            ["boss"] = new[]
            {
                "王。{房}。",
                "到这一层，账要结一次了。",
                "它守了很久，你也走了很久。动手。",
                "我不劝你。我只记。",
                "血别掉到三成以下，我讨厌收拾残局。",
            },
            ["shop"] = new[]
            {
                "钱在袋里响，你在货架前犹豫。老样子。",
                "买吧。省下的钱带不进棺材。",
                "老板笑得比你真诚。看好价。",
                "这东西值不值，你比我清楚——所以你才站着不动。",
                "又看半天不买？我记你一笔「抠」。",
            },
            ["rest"] = new[]
            {
                "歇会儿。我不催。",
                "火堆边最容易想事，也最容易死。",
                "补血还是磨刀，你自己选，别问我。",
                "这一坐，账上又过去一日。",
                "睡吧。醒了我还在。",
            },
            ["chest"] = new[]
            {
                "箱子。开之前想清楚，你手不干净。",
                "宝箱不咬人，里面的东西咬。",
                "开吧。我这辈子没见过几次好运。",
                "又是个箱子。你们人就爱这个。",
                "拿了就走，别在这儿抒情。",
            },
            ["event"] = new[]
            {
                "遇上事了。选吧，我看着你选。",
                "这种事没有对错，只有代价。",
                "别选完再后悔。后悔我记着，但不改。",
                "又一桩。你的选择正在变成你的样子。",
                "挑。挑完我写下来，将来念给你听。",
            },
            ["hurt"] = new[]
            {
                "血 {血}。你还撑得住，我知道。",
                "疼就喊。喊完继续。",
                "掉血了。这一笔我写得比别的用力。",
                "你手在抖。别让我看见第二次。",
                "再挨一下就不是疼的事了。",
            },
            ["death"] = new[]
            {
                "死了。第{层}层，第{日}日。我记下了。",
                "……账合上。下一世我还认你。",
                "这就是结局？行，我收着。",
                "别急着走。让我把你的死因写清楚。",
                "死了也好。至少这次不用我催你回血。",
            },
            ["win"] = new[]
            {
                "走完了。第{日}日，账清。",
                "你活着出去了。这一条我留了很久才敢写。",
                "成了。别高兴太早，下一局照样从零开始。",
                "账结。你值这一趟。",
                "我以为你会死在半路。看来我小看你了。",
            },
            ["diary"] = new[]
            {
                "今日又写了一页。你别偷看。",
                "写了一笔。写的是你，你看不见。",
                "字有点歪，手冷。",
                "这一页我不想让你读。",
                "记完了。翻过去。",
            },
            ["legacy"] = new[]
            {
                "上一世的事，我还没忘。",
                "你现在踩的地方，上次也踩过。",
                "别装作第一次来。我记得。",
                "上一世你也是这么想的。",
                "这层我写过一遍，字迹还新。",
            },
            ["greed"] = new[]
            {
                "又贪。贪一次记一次。",
                "你想要的那个东西，不便宜。",
                "手伸太长，容易断。",
                "钱是好东西，命更是。",
                "这已经是你今天第三次伸手了。",
            },
            ["idle"] = new[]
            {
                "站着不动。我在数你的呼吸。",
                "你在想什么？我不问，我猜。",
                "发什么呆。路在那边。",
                "静了一会儿。账上多了一行空白。",
                "不动也好。动起来就要死人。",
            },
            ["combat"] = new[]
            {
                "这一仗打完了。我记账，你喘气。",
                "打赢了就别回头，地上那些不看也罢。",
                "又一场。手上的血记得擦。",
                "你出刀的样子里有点东西，我说不清。",
                "这条我写得快了，手还抖。",
            },
            ["choice"] = new[]
            {
                "你伸手拿了。我记着。",
                "选了就别回头，回头我也不给退。",
                "这一下是你自己决定的，别赖我。",
                "拿吧。拿了就得担着。",
                "我看见了。这一笔我写得很清楚。",
            },
            ["potion"] = new[]
            {
                "喝吧。瓶子比人结实。",
                "这瓶下去，能多走两步。",
                "你舍不得用的东西，最后都便宜了别人。",
                "灌下去。疼就疼一下。",
                "药是好东西，可惜不能当饭吃。",
            },
        };

        public static bool Known(string kind) => Pool.ContainsKey(kind ?? "");

        public static string[] Kinds()
        {
            var arr = new string[Pool.Count];
            Pool.Keys.CopyTo(arr, 0);
            return arr;
        }

        /// <summary>取一句。seed 建议传「日记页数*31+层*7+日」，同一局同一处永远是同一句。</summary>
        public static string Pick(string kind, int seed,
            string host = "", int day = 0, int floor = 0, string room = "", int count = 0, int hp = -1)
        {
            if (string.IsNullOrEmpty(kind) || !Pool.TryGetValue(kind, out var arr) || arr.Length == 0) return "";
            int i = ((seed * 31 + kind.Length * 7) & 0x7FFFFFFF) % arr.Length;
            string s = arr[i];
            s = s.Replace("{宿主}", string.IsNullOrEmpty(host) ? "宿主" : host)
                 .Replace("{日}", day.ToString(CultureInfo.InvariantCulture))
                 .Replace("{层}", floor.ToString(CultureInfo.InvariantCulture))
                 .Replace("{房}", string.IsNullOrEmpty(room) ? "这里" : room)
                 .Replace("{条}", count.ToString(CultureInfo.InvariantCulture));
            if (hp >= 0) s = s.Replace("{血}", hp.ToString(CultureInfo.InvariantCulture) + "%");
            else s = s.Replace("{血}", "—");
            return GuSystemLog.Clip(s, GuSystemLog.MaxLen);
        }
    }
}
