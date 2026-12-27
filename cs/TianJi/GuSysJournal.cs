using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GuTianJi.Chron
{
    /// <summary>
    /// 系统手记里的一段。与「纪事一行」不同：这是一整篇，有开头、有数、有吐槽、有落款。
    ///
    /// 为什么还要多这一本：纪事是台账（一眼扫完，记「我陪了多久」）；
    /// 手记是文章（一天一篇，记「我怎么想这个宿主」）。玩家要的「日记生活感」不在台账里，
    /// 在这几句会翻旧账的话里——所以 Tail（末句）必须存下来，下一篇要拿它开刀。
    /// </summary>
    public sealed class GuSysNote
    {
        public string Date = "";     // 真实日历日 yyyy-MM-dd
        public string Clock = "";    // HH:mm
        public int Runs;             // 第几次开机
        public int Day;              // 蛊历第几日
        public int Floor;            // 这一夜睡在第几层
        public string Title = "";    // 抬头：第N夜 · 蛊历M日 · 停在第K层
        public string Body = "";     // 正文三段，已填占位、已截断
        public string Tail = "";     // 末句（下一篇要引用的那一句）

        public string Stamp => Date.Length >= 5 ? Date.Substring(5) + " " + Clock : Date + " " + Clock;
        public override string ToString() => Stamp + " · " + Title + " ／ " + Body;
    }

    /// <summary>
    /// 「系统手记」：我写给我自己看的日记，一天一篇，跨局跨天累积。
    ///
    /// 三件事是这层的命：
    ///   1 数得出来。走了几房、打出去多少、挨回来多少、倒了几个——全是本局真实累计，不编。
    ///   2 接得上。每篇开头引上一篇的末句，「上次我写……今天」——这才叫历史感，
    ///     玩家隔三天回来，看见的是「上次我走的时候你还剩两滴血」，不是「欢迎回来」。
    ///   3 有脾气。写完会骂人、会夸、会嫌烦，但只刺行为不刺人。
    /// 纯 C#，不引用 Godot，探针能离线跑。
    /// </summary>
    public sealed class GuSysJournal
    {
        public const int Cap = 300;
        public const int MaxBody = 240;
        public const int MaxTail = 40;

        private const char SepField = '\u0003';
        private const char SepLine = '\u0004';

        private readonly List<GuSysNote> _n = new();

        public int Runs { get; private set; }
        public string BornOn { get; private set; } = "";
        public int Archived { get; private set; }

        public int Count => _n.Count;
        public IReadOnlyList<GuSysNote> Notes => _n;
        public GuSysNote? Last => _n.Count == 0 ? null : _n[_n.Count - 1];
        public string LastTail => Last?.Tail ?? "";

        // ── 今日观察袋（局内累计，不落盘；跨日就清）──
        public int CurDay { get; private set; }
        public int CurFloor { get; private set; }
        public int Rooms { get; private set; }
        public int Kills { get; private set; }
        public int Dealt { get; private set; }
        public int Taken { get; private set; }
        public int Potions { get; private set; }
        public int Choices { get; private set; }
        public int MinHpPct { get; private set; } = 100;
        public bool Died { get; private set; }
        public bool Won { get; private set; }
        public string LastRoom { get; private set; } = "";

        public bool Dirty => Rooms > 0 || Dealt > 0 || Taken > 0 || Kills > 0 || Choices > 0 || Died || Won;

        public void Boot(string today, bool countRuns = true)
        {
            if (string.IsNullOrEmpty(today)) today = Today();
            if (BornOn.Length == 0) BornOn = today;
            if (countRuns) Runs++;
        }

        public void BeginDay(int day, int floor)
        {
            CurDay = day;
            CurFloor = floor;
            Rooms = Kills = Dealt = Taken = Potions = Choices = 0;
            MinHpPct = 100;
            Died = Won = false;
            LastRoom = "";
        }

        public void ObserveRoom(string key, int floor)
        {
            Rooms++;
            if (floor > 0) CurFloor = floor;
            if (!string.IsNullOrEmpty(key)) LastRoom = key;
        }

        public void ObserveCombat(int dealt, int taken, int kills, int floor)
        {
            if (dealt > 0) Dealt += dealt;
            if (taken > 0) Taken += taken;
            if (kills > 0) Kills += kills;
            if (floor > 0) CurFloor = floor;
        }

        public void ObservePotion() { Potions++; Choices++; }
        public void ObserveChoice() { Choices++; }
        public void ObserveDeath() { Died = true; }
        public void ObserveWin() { Won = true; }

        /// <summary>记最低血量百分比（0-100，取整）。低于当前最低才更新。</summary>
        public void ObserveHp(float ratio)
        {
            if (float.IsNaN(ratio)) return;
            int p = (int)Math.Round(Math.Max(0f, Math.Min(1f, ratio)) * 100f);
            if (p < MinHpPct) MinHpPct = p;
        }

        /// <summary>
        /// 结一日之账：压成一篇，入库，清袋子。返回 null 表示今天什么都没发生（不记空篇）。
        /// 生死两笔例外：哪怕今天只干了这一件事，也要写。
        /// </summary>
        public GuSysNote? FlushDay(DateTime now, string host, bool force = false)
        {
            if (!Dirty && !force) return null;

            var note = new GuSysNote
            {
                Date = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Clock = now.ToString("HH:mm", CultureInfo.InvariantCulture),
                Runs = Runs,
                Day = CurDay,
                Floor = CurFloor,
            };

            note.Title = "第" + Math.Max(1, Count + 1) + "夜 · 蛊历" + Math.Max(1, note.Day) + "日 · 停在第" + Math.Max(1, note.Floor) + "层";
            string prevTail = LastTail;
            string body = GuSysNoteVoice.Compose(this, host, prevTail, out string tail);
            note.Body = Clip(body, MaxBody);
            note.Tail = Clip(tail, MaxTail);
            if (note.Tail.Length == 0 && note.Body.Length > 0) note.Tail = Clip(note.Body, MaxTail);

            _n.Add(note);
            if (_n.Count > Cap)
            {
                int drop = _n.Count - Cap;
                _n.RemoveRange(0, drop);
                Archived += drop;
            }
            BeginDay(CurDay, CurFloor);   // 清袋子，日子不动（下一篇接着这一天算）
            return note;
        }

        public string Age()
        {
            if (BornOn.Length == 0) return "还没写过一篇";
            string span = "";
            try
            {
                if (DateTime.TryParseExact(BornOn, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var b))
                {
                    int d = (DateTime.Today - b.Date).Days;
                    span = d <= 0 ? "今夜动笔" : d == 1 ? "写了 1 天" : "写了 " + d + " 天";
                }
            }
            catch { }
            var sb = new StringBuilder();
            sb.Append("自 ").Append(BornOn).Append(" 起");
            if (span.Length > 0) sb.Append("（").Append(span).Append("）");
            sb.Append("　手记 ").Append(_n.Count).Append(" 篇");
            if (Archived > 0) sb.Append("（另有 ").Append(Archived).Append(" 篇已归箱）");
            return sb.ToString();
        }

        public string Describe()
            => "系统手记：" + _n.Count + " 篇 / 动笔 " + (BornOn.Length == 0 ? "未" : BornOn) + " / 归档 " + Archived;

        // ── 读写 ──────────────────────────────────────────────
        public string Export()
        {
            var sb = new StringBuilder();
            sb.Append("V1").Append(SepField).Append(Runs).Append(SepField).Append(BornOn)
              .Append(SepField).Append(Archived).Append(SepLine);
            foreach (var n in _n)
            {
                sb.Append(n.Date).Append(SepField)
                  .Append(n.Clock).Append(SepField)
                  .Append(n.Runs).Append(SepField)
                  .Append(n.Day).Append(SepField)
                  .Append(n.Floor).Append(SepField)
                  .Append(Safe(n.Title)).Append(SepField)
                  .Append(Safe(n.Body)).Append(SepField)
                  .Append(Safe(n.Tail)).Append(SepLine);
            }
            return sb.ToString();
        }

        public static GuSysJournal Import(string? blob)
        {
            var j = new GuSysJournal();
            if (string.IsNullOrEmpty(blob)) return j;
            try
            {
                bool head = false;
                foreach (var raw in blob!.Split(SepLine))
                {
                    if (raw.Length == 0) continue;
                    var f = raw.Split(SepField);
                    if (!head && f.Length >= 4 && f[0] == "V1")
                    {
                        head = true;
                        if (int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) j.Runs = r;
                        j.BornOn = f[2] ?? "";
                        if (int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int a)) j.Archived = a;
                        continue;
                    }
                    if (f.Length < 8) continue;
                    var n = new GuSysNote { Date = f[0], Clock = f[1], Title = f[5], Body = f[6], Tail = f[7] };
                    int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out n.Runs);
                    int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out n.Day);
                    int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out n.Floor);
                    if (n.Body.Length == 0) continue;
                    j._n.Add(n);
                }
            }
            catch { return new GuSysJournal(); }
            return j;
        }

        public static string Today() => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static string Safe(string s) => s.Replace(SepField, ' ').Replace(SepLine, ' ').Replace('\n', ' ');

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

        /// <summary>确定性取句：同样的种子永远取同一句（探针可断言，玩家读档不换词）。防负数取模。</summary>
        public static int Pick(int seed, int mod)
        {
            if (mod <= 0) return 0;
            int v = seed & 0x7FFFFFFF;
            return v % mod;
        }
    }

    /// <summary>
    /// 手记的笔调：第一人称「我」，对宿主称「你」，数着过、会翻旧账、会骂但不骂人格。
    /// 全部句子都只用观察袋里的真数，不写「许多」「不少」这种糊话。
    /// </summary>
    public static class GuSysNoteVoice
    {
        private static readonly string[] Open =
        {
            "蛊历第{日}日，第{层}层。今天这一日，我记下了。",
            "{日}日。你在第{层}层过的夜，我把灯留着。",
            "记第{日}日的事。地方是第{层}层，风里全是虫腥。",
            "第{日}日，{层}层。这一天不算白过。",
            "蛊历{日}日。你今天没死，所以这篇能写完。",
        };

        /// <summary>死的日子不能再用「过的夜」。死有死的抬头。</summary>
        private static readonly string[] OpenDeath =
        {
            "蛊历第{日}日，第{层}层。这一篇是替你写的。",
            "{日}日。第{层}层，你到这儿就不走了。",
            "记第{日}日。第{层}层的地上还温着，人已经不喘了。",
            "第{日}日，{层}层。灯我留着，人没了。",
            "蛊历{日}日。你在第{层}层断的气，我数着的。",
        };

        private static readonly string[] OpenWin =
        {
            "蛊历第{日}日，第{层}层。你从顶上走下来了。",
            "{日}日。第{层}层以上没有路了，你走到了没有路的地方。",
            "记第{日}日。第{层}层，这一世走完了。",
            "第{日}日，{层}层。灯可以收了。",
            "蛊历{日}日。这一篇我写得很慢，怕写快了显得不郑重。",
        };

        private static readonly string[] MidDeath =
        {
            "第{层}层，你没能再往上一步。",
            "牌还在手里，人先凉了。",
            "倒下那一下不响，账本却压得我手沉。",
        };

        private static readonly string[] MidWin =
        {
            "{层}层走到顶，药瓶里还剩{P}瓶没舍得喝。",
            "一路{房}房，最后一步是你自己迈的。",
            "把这一世合上，牌堆整整齐齐，像没打过。",
        };

        private static readonly string[] Count =
        {
            "走了{房}个房间，打出去{打}，挨回来{挨}，倒了{倒}个。",
            "{房}房。出手{打}，被咬{挨}，收尸{倒}具。",
            "过{房}房，账上多了{打}点打出去的，{挨}点挨回来的。",
            "{房}个房间，{倒}个倒了。你身上最疼的那一下，我记着。",
            "推进{房}房，杀了{倒}个，你流的血换成了{打}点杀意。",
        };

        private static readonly string[] TailAlive =
        {
            "明天还走吗？走也行，我跟着。",
            "我把这一页压在账底了。别让我翻得太勤。",
            "睡吧。我在外面替你数着更。",
            "明天别起那么急，先看看牌。",
            "这层楼的味道我不喜欢。明天轻点走。",
        };

        private static readonly string[] TailDeath =
        {
            "你死了。账我照样写，字比平时重。",
            "这一世到这儿。下一世你还认得我，我不认得你。",
            "死了就死了，别装。我把你的名字记在死册上了。",
            "断气的声音我听过太多次，唯独这次有点闷。",
            "这一篇我不删。留着，等你下次回来自己看。",
        };

        private static readonly string[] TailWin =
        {
            "你走完了。这一世我没白跟。",
            "赢了。别笑得太早，下一世从第一层重新数。",
            "通关这一笔我用红墨记。就这一笔。",
            "你活着走了出来。罕见的写法。",
            "成了。我把这一页钉在账本最前面。",
        };

        private static readonly string[] JabHurt =
        {
            "血只剩{血}%的时候你还在算伤害，我服。",
            "最低掉到{血}%。再低一点，这篇就得换墨。",
            "{血}%。你自己不觉得，我看着像要收尸。",
            "挨到{血}%还嘴硬，蛊界不缺你这种死法。",
            "{血}%——这数字我抄下来了，省得你回头不认。",
        };

        private static readonly string[] JabLazy =
        {
            "一天下来没打几场，倒是把{房}个房间逛得很熟。",
            "牌没出几张，路走得挺勤。你是来旅游的？",
            "什么都没有发生。这种日子最费我的耐心。",
            "你逛了{房}房，一道伤口都没添，也算本事。",
            "空手而归。我记一笔，免得你以后说自己天天拼命。",
        };

        private static readonly string[] JabGreed =
        {
            "药用了{P}次。瓶子比你的命经用。",
            "又在商摊前站了半天。你缺的不是牌，是决断。",
            "嗑了{P}瓶。行，反正疼的不是我。",
            "买了，选了，收了。你这一日活得像个体面人。",
            "钱花得挺爽，命还是那条命。",
        };

        private static readonly string[] JabStrong =
        {
            "打出去{打}，挨回来{挨}。今天是你咬人。",
            "{打}比{挨}。难得，我给你留一句好话：还行。",
            "这一日算是你压着它们打。别习惯，会退步。",
            "{倒}个倒在你手里。它们死前都看了你一眼。",
            "{打}点。你的手今天比脑子快，这回是好事。",
        };

        private static readonly string[] LinkPrev =
        {
            "上次我写到「{旧}」——今天",
            "上一页最后一句是「{旧}」。现在说今天：",
            "翻回去看，我上次留了半句「{旧}」。接着写：",
            "「{旧}」——那句话还没凉，今天就来了。",
        };

        /// <summary>拼一篇。host 目前只用于称呼，允许为空。tail 出末句，供下一篇引用。</summary>
        public static string Compose(GuSysJournal j, string host, string prevTail, out string tail)
        {
            tail = "";
            if (j is null) return "";

            var sb = new StringBuilder();
            int seed = j.Count * 37 + j.CurDay * 11 + j.CurFloor * 5 + j.Dealt + j.Taken * 3 + j.Kills * 7 + j.Rooms;

            // ① 开场：有旧账就先翻旧账，这是「历史感」的钩子
            if (!string.IsNullOrWhiteSpace(prevTail))
            {
                string link = Fill(LinkPrev[GuSysJournal.Pick(seed, LinkPrev.Length)], prevTail);
                sb.Append(link).Append(' ');
            }
            if (j.Died)
            {
                sb.Append(Fill(OpenDeath[GuSysJournal.Pick(seed + 12, OpenDeath.Length)], j));
            }
            else if (j.Won)
            {
                sb.Append(Fill(OpenWin[GuSysJournal.Pick(seed + 13, OpenWin.Length)], j));
            }
            else
            {
                sb.Append(Fill(Open[GuSysJournal.Pick(seed + 1, Open.Length)], j));
            }
            sb.Append(' ');

            // ② 数：没有数就不写数（写「0房」比不写更假）
            if (j.Rooms > 0 || j.Dealt > 0 || j.Taken > 0 || j.Kills > 0)
            {
                sb.Append(Fill(Count[GuSysJournal.Pick(seed + 2, Count.Length)], j));
                sb.Append(' ');
            }

            // ③ 吐槽：挑今天最突出的一件，只挑一件（挑多了就是骂街）
            string jab = "";
            bool nearDeath = j.MinHpPct <= 30;
            bool strong = j.Dealt > 0 && j.Taken * 10 <= j.Dealt;
            bool lazy = j.Rooms <= 2 && j.Dealt == 0;
            bool greedy = j.Potions > 0 || j.Choices >= 2;

            if (j.Died) jab = Fill(JabHurt[GuSysJournal.Pick(seed + 3, JabHurt.Length)], j);
            else if (nearDeath) jab = Fill(JabHurt[GuSysJournal.Pick(seed + 9, JabHurt.Length)], j);
            else if (strong) jab = Fill(JabStrong[GuSysJournal.Pick(seed + 4, JabStrong.Length)], j);
            else if (lazy) jab = Fill(JabLazy[GuSysJournal.Pick(seed + 5, JabLazy.Length)], j);
            else if (greedy) jab = Fill(JabGreed[GuSysJournal.Pick(seed + 6, JabGreed.Length)], j);

            if (jab.Length > 0) { sb.Append(jab).Append(' '); }

            // ③b 世上只剩这一件事的日子（死/通关），光有数太寡，补一句实的
            if (j.Died)
            {
                sb.Append(Fill(MidDeath[GuSysJournal.Pick(seed + 14, MidDeath.Length)], j)).Append(' ');
            }
            else if (j.Won)
            {
                sb.Append(Fill(MidWin[GuSysJournal.Pick(seed + 15, MidWin.Length)], j)).Append(' ');
            }

            // ④ 落款末句：生死优先，其次常态
            string[] t = j.Died ? TailDeath : j.Won ? TailWin : TailAlive;
            tail = Fill(t[GuSysJournal.Pick(seed + 7, t.Length)], j);
            sb.Append(tail);

            // 占位符清尾：{宿主}
            string s = sb.ToString().Replace("{宿主}", string.IsNullOrWhiteSpace(host) ? "你" : host);
            return s;
        }

        private static string Fill(string s, GuSysJournal j)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("{日}", Math.Max(1, j.CurDay).ToString(CultureInfo.InvariantCulture))
                    .Replace("{层}", Math.Max(1, j.CurFloor).ToString(CultureInfo.InvariantCulture))
                    .Replace("{房}", j.Rooms.ToString(CultureInfo.InvariantCulture))
                    .Replace("{打}", j.Dealt.ToString(CultureInfo.InvariantCulture))
                    .Replace("{挨}", j.Taken.ToString(CultureInfo.InvariantCulture))
                    .Replace("{倒}", j.Kills.ToString(CultureInfo.InvariantCulture))
                    .Replace("{血}", j.MinHpPct.ToString(CultureInfo.InvariantCulture))
                    .Replace("{P}", j.Potions.ToString(CultureInfo.InvariantCulture));
        }

        private static string Fill(string s, string prevTail)
            => string.IsNullOrEmpty(s) ? "" : s.Replace("{旧}", prevTail ?? "");
    }
}
