using System;
using System.Collections.Generic;
using System.Text;

namespace GuWheelMod.GuSystem
{
    /// <summary>一条冒险日志（从 GuJournal 抄过来的纯数据，不认 Godot，可在探针里构造）。</summary>
    public readonly struct SysJournalItem
    {
        public readonly int Floor;
        public readonly int Turn;
        public readonly string Kind;
        public readonly string Text;

        public SysJournalItem(int floor, int turn, string kind, string text)
        {
            Floor = floor; Turn = turn; Kind = kind ?? ""; Text = text ?? "";
        }

        /// <summary>一行排版：「第6层 · 第3回合　金币　拾得 87 金」。</summary>
        public string Line(int width = 46)
        {
            var sb = new StringBuilder();
            sb.Append("第").Append(Floor).Append("层");
            if (Turn > 0) sb.Append(" · 第").Append(Turn).Append("回合");
            sb.Append("　").Append(GuSysJournalView.KindZh(Kind)).Append("　");
            sb.Append(Clip(Text, width));
            return sb.ToString();
        }

        private static string Clip(string s, int width)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= width ? s : s.Substring(0, width) + "…";
        }
    }

    /// <summary>
    /// 蛊界纪事 ↔ 天机系统 的对接排版层（纯 C#，零 Godot）。
    ///
    /// 为什么单独一层：纪事面板（GuAdventureLogPanel）与系统面板（F6）都要用同一套
    /// 「怎么把一条流水说成人话」，一处定义、两处调用，避免两边各写一份中文映射，
    /// 将来加一种事件类型只改这里（一个事实只许一个算法）。
    /// </summary>
    public static class GuSysJournalView
    {
        /// <summary>事件类型 → 中文标签。原来这个映射私藏在纪事面板里，现在收到这里。</summary>
        public static string KindZh(string kind) => kind switch
        {
            "play" => "出牌",
            "gold" => "金币",
            "relic" => "遗物",
            "deck" => "卡组",
            "turn" => "回合",
            "shop" => "商店",
            "potion" => "药水",
            "combat" => "战斗",
            "rest" => "休整",
            "event" => "事件",
            "run" => "开局",
            null or "" => "纪事",
            _ => kind,
        };

        /// <summary>纪事里的「抉择类」事件（事件/篝火/商店），系统最爱拿这些说人话。</summary>
        public static bool IsChoice(string kind) =>
            kind is "event" or "rest" or "shop";

        /// <summary>一行数字摘要：「纪事 87 笔 · 最远第 7 层 · 4 场战斗 · 3 次抉择」。</summary>
        public static string Digest(int count, int maxFloor, int combats, int choices)
        {
            if (count <= 0) return "纪事还没落笔";
            var sb = new StringBuilder();
            sb.Append("纪事 ").Append(count).Append(" 笔");
            if (maxFloor > 0) sb.Append("　·　最远第 ").Append(maxFloor).Append(" 层");
            if (combats > 0) sb.Append("　·　").Append(combats).Append(" 场战斗");
            if (choices > 0) sb.Append("　·　").Append(choices).Append(" 次抉择");
            return sb.ToString();
        }

        /// <summary>纪事面板顶部那一行：「蛊界纪事 · 代笔「XX系统」No.xxxx」。</summary>
        public static string HeadLine(GuSysIdentity? id)
        {
            if (id is null) return "蛊界纪事 · 本地纪事";
            return "蛊界纪事 · 代笔" + id.Signature + " " + id.Code;
        }

        /// <summary>最近 n 条，最新的在最上面（玩家翻开先看见刚发生的事）。</summary>
        public static List<string> RecentLines(IReadOnlyList<SysJournalItem> items, int n, int width = 46)
        {
            var outList = new List<string>();
            if (items is null || items.Count == 0) return outList;
            for (int i = items.Count - 1; i >= 0 && outList.Count < n; i--)
            {
                var it = items[i];
                if (string.IsNullOrWhiteSpace(it.Text)) continue;
                outList.Add(it.Line(width));
            }
            return outList;
        }

        /// <summary>
        /// 系统批注：翻完账，它得说两句。按脾气走四套口气，数字全部来自真纪事。
        /// 返回的每一行都是可直接上屏的成品（不含颜色标记）。
        /// </summary>
        public static List<string> SideNote(GuSysIdentity? id, int count, int maxFloor, int combats, int choices)
            => SideNoteCore(id?.Temper ?? GuSysTemper.Cold,
                            string.IsNullOrEmpty(id?.SelfCall) ? "本座" : id!.SelfCall,
                            count, maxFloor, combats, choices);

        /// <summary>按脾气直调（探针要能单独验四套口气，不靠种子碰运气）。</summary>
        public static List<string> SideNoteOfTemper(GuSysTemper temper, string selfCall,
            int count, int maxFloor, int combats, int choices)
            => SideNoteCore(temper, string.IsNullOrEmpty(selfCall) ? "本座" : selfCall,
                            count, maxFloor, combats, choices);

        private static List<string> SideNoteCore(GuSysTemper t, string me,
            int count, int maxFloor, int combats, int choices)
        {
            var rows = new List<string>();

            if (count <= 0)
            {
                rows.Add(t switch
                {
                    GuSysTemper.Cold => "这一页还是白的。去走两步，我等得起。",
                    GuSysTemper.Tease => "白纸一张。你倒是先动一动啊，我笔都磨好了。",
                    GuSysTemper.Kind => "还没写呢。不急，我等你。",
                    _ => "空的！！本尊最讨厌空账！！去死一次也好，去赢一次也好！",
                });
                return rows;
            }

            rows.Add("这几笔是" + me + "替你记的，不是给你看的：");

            // 第一句：走得多远（用最远层，不用当前层——纪事里最远那层才是真走过的）
            rows.Add(t switch
            {
                GuSysTemper.Cold => "最远到第 " + maxFloor + " 层。" + (combats > 0 ? combats + " 场打下来，你还站着。" : ""),
                GuSysTemper.Tease => "第 " + maxFloor + " 层就这点出息？" + (combats > 0 ? combats + " 场打完，账上没见你长进，倒是多了几条笑话。" : ""),
                GuSysTemper.Kind => "最远走到第 " + maxFloor + " 层，走了 " + combats + " 场。慢慢来，你走一步我记一笔。",
                _ => "第 " + maxFloor + " 层！" + combats + " 场！血！钱！牌！" + me + "全记下来了！！",
            });

            // 第二句：按脾气再补一句真心话
            rows.Add(t switch
            {
                GuSysTemper.Cold => "这一页不写漂亮话，只写你干了什么。翻的时候你最好还活着。",
                GuSysTemper.Tease => "记账的人最诚实：你花的每一枚蛊石、丢的每一条命，我都替你记着，将来一条条念给你听。",
                GuSysTemper.Kind => "疼是真的，记下来就不白疼。哪天你翻这一页，会觉得当时的自己挺可爱。",
                _ => "你打得太难看了，难看得好笑，" + me + "笑了三声才落笔。",
            });

            if (choices > 0)
                rows.Add("另外 " + choices + " 次抉择也都在册——" + (t switch
                {
                    GuSysTemper.Cold => "选错了不怪你，怪你没想清楚。",
                    GuSysTemper.Tease => "每次你犹豫那一下，我都想替你按。",
                    GuSysTemper.Kind => "选了就别回头看，路是往前走的。",
                    _ => "选！都选！选错了才有戏看！",
                }));

            return rows;
        }

        /// <summary>面板上那一段的标题（系统面板 F6 用）。</summary>
        public const string SectionHead = "蛊界纪事（点遗物栏春秋蝉翻全文）";
    }
}
