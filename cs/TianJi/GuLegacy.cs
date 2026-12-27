// GuLegacy.cs —— 天机·前世层（R998）
//
// 为什么要有这一层：
//   前七层都在记「这一局」。可穿越者最该有的东西是「上辈子」——
//   玩家一读档重开，系统如果什么都不记得，那它只是个统计面板；
//   它记得你上次死在哪、怎么死的、临了说了什么，才像个跟你一起熬过几世的东西。
//
// 三条硬约束：
//   1. 纯 C#，不引用 Godot、不引用其他天机类型 —— 探针可以直接反射跑，不需要引擎进程。
//   2. 文本只给「口径」，不给句子堆：句子池在表里（gu_system_diary.json 的 legacyOpen / legacyEcho
//      与 gu_diary_voice.json 的同名两类），这里只负责「该说哪一类、取第几条」。
//      为什么：文案要能改而不重编译，这是从 R957 起的规矩。
//   3. 最多记 3 世。记多了不叫历史感，叫流水账；而且老玩家翻不到第一世也不心疼。
//
// 落盘格式故意用可见分隔符（\u0001 字段、\u0002 行），跟 GuDiary.Export 一路，方便肉眼核对：
//   世数\u0001天数\u0001层数\u0001死因\u0001遗言
// 读坏了不抛：整层退化成「没有前世」，日记照写。

using System;
using System.Collections.Generic;
using System.Text;

namespace GuTianJi.Diary
{
    /// <summary>一世。字段全部是值类型/字符串，方便原样序列化。</summary>
    public sealed class GuLegacyLife
    {
        public int Day;
        public int Floor;
        /// <summary>死因/结局口径：die 死 / win 通关 / quit 弃局。</summary>
        public string Cause = "die";
        /// <summary>那一世最后一笔写下的字（截断到 24 字），用来在新一世里回指。</summary>
        public string LastLine = "";

        public string CauseZh
        {
            get
            {
                switch (Cause)
                {
                    case "win": return "走完了";
                    case "quit": return "半路没影了";
                    default: return "死了";
                }
            }
        }
    }

    /// <summary>前世账本。只记最近 3 世，越靠后越新。</summary>
    public sealed class GuLegacy
    {
        public const int Cap = 3;
        public const char Fs = '\u0001';
        public const char Rs = '\u0002';

        private readonly List<GuLegacyLife> _lives = new List<GuLegacyLife>();

        /// <summary>历史世数（不含当前这一世）。</summary>
        public int Past => _lives.Count;

        /// <summary>当前是第几世（从 1 起）。</summary>
        public int Times => _lives.Count + 1;

        public IReadOnlyList<GuLegacyLife> Lives => _lives;

        public string LastError = "";

        /// <summary>最近一世。没有则 null。</summary>
        public GuLegacyLife Newest => _lives.Count == 0 ? null : _lives[_lives.Count - 1];

        /// <summary>记一世。同一天数+层数+死因视为同一世重复上报，不重复记（读档重进会重复调）。</summary>
        public void Remember(int day, int floor, string cause, string lastLine)
        {
            try
            {
                var life = new GuLegacyLife
                {
                    Day = Math.Max(1, day),
                    Floor = Math.Max(1, floor),
                    Cause = string.IsNullOrEmpty(cause) ? "die" : cause,
                    LastLine = Clip(lastLine, 24)
                };
                if (_lives.Count > 0)
                {
                    var n = _lives[_lives.Count - 1];
                    if (n.Day == life.Day && n.Floor == life.Floor && n.Cause == life.Cause) return;
                }
                _lives.Add(life);
                while (_lives.Count > Cap) _lives.RemoveAt(0);
            }
            catch (Exception e) { LastError = "记前世失败 " + e.Message; }
        }

        /// <summary>
        /// 新一世的开口句。返回空串 = 这次不说话（第一世、或表里没有这一类）。
        /// 池子里取哪条由 day 与世数共同决定，同一世同一日子结果稳定 —— 读档重进不会换句。
        /// </summary>
        public string OpenLine(IReadOnlyList<string> pool)
        {
            if (_lives.Count == 0 || pool == null || pool.Count == 0) return "";
            var n = Newest;
            string s = pool[Idx(pool.Count, n.Day + _lives.Count * 7 + n.Floor)];
            return Fill(s, n);
        }

        /// <summary>某类事情发生时，能不能拿「上一世也这样」去刺一句。pool 为空即不说。</summary>
        public string EchoLine(IReadOnlyList<string> pool, string beatId, int salt)
        {
            if (_lives.Count == 0 || pool == null || pool.Count == 0) return "";
            // 只有这几类值得回指：其他的回指会显得系统在硬凑。
            if (beatId != "nearDeath" && beatId != "badCard" && beatId != "greed"
                && beatId != "haggle" && beatId != "bossDread" && beatId != "restTalk") return "";
            var n = Newest;
            string s = pool[Idx(pool.Count, (beatId ?? "").Length + salt + n.Day + n.Floor * 3)];
            return Fill(s, n);
        }

        /// <summary>占位符替换：{世} {日} {层} {终} {言}。</summary>
        public string Fill(string s, GuLegacyLife n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (n == null) return s;
            return s.Replace("{世}", Times.ToString())
                    .Replace("{日}", n.Day.ToString())
                    .Replace("{层}", n.Floor.ToString())
                    .Replace("{终}", n.CauseZh)
                    .Replace("{言}", n.LastLine ?? "");
        }

        public string Export()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _lives.Count; i++)
            {
                var l = _lives[i];
                if (i > 0) sb.Append(Rs);
                sb.Append(l.Day).Append(Fs)
                  .Append(l.Floor).Append(Fs)
                  .Append(Clean(l.Cause)).Append(Fs)
                  .Append(Clean(l.LastLine));
            }
            return sb.ToString();
        }

        public static GuLegacy Import(string s)
        {
            var g = new GuLegacy();
            if (string.IsNullOrEmpty(s)) return g;
            try
            {
                foreach (var row in s.Split(Rs))
                {
                    if (row.Length == 0) continue;
                    var f = row.Split(Fs);
                    if (f.Length < 3) continue;
                    int day, floor;
                    if (!int.TryParse(f[0], out day)) continue;
                    if (!int.TryParse(f[1], out floor)) continue;
                    var life = new GuLegacyLife
                    {
                        Day = Math.Max(1, day),
                        Floor = Math.Max(1, floor),
                        Cause = f[2],
                        LastLine = f.Length > 3 ? f[3] : ""
                    };
                    g._lives.Add(life);
                }
                while (g._lives.Count > Cap) g._lives.RemoveAt(0);
            }
            catch (Exception e) { g.LastError = "读前世失败 " + e.Message; g._lives.Clear(); }
            return g;
        }

        /// <summary>确定性取下标：负数取模会返回负数（E-872 踩过一次），这里先掩掉符号位。</summary>
        private static int Idx(int len, int seed)
        {
            if (len <= 0) return 0;
            return ((seed >> 3) & 0x7FFFFFFF) % len;
        }

        private static string Clip(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length <= max) return s;
            return s.Substring(0, max - 1) + "…";
        }

        /// <summary>存档字段里不许出现分隔符，否则读回来会多出一世。</summary>
        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace(Fs, ' ').Replace(Rs, ' ');
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("前世=").Append(Past).Append(" 世 当前第").Append(Times).Append("世");
            if (Newest != null)
                sb.Append(" ｜ 上一世：第").Append(Newest.Day).Append("日·第").Append(Newest.Floor)
                  .Append("层·").Append(Newest.CauseZh);
            return sb.ToString();
        }
    }
}
