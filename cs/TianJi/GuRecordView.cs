using System;
using System.Collections.Generic;
using System.Globalization;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>流水面板的一页。</summary>
    public sealed class RecordPage
    {
        public string Header = "";
        public readonly List<RecordLine> Lines = new();
        public string Footer = "";
        public int PageIndex;
        public int PageCount = 1;

        public override string ToString()
            => $"{Header} | {Lines.Count} 行 | {Footer}";
    }

    public sealed class RecordLine
    {
        public int Seq;
        public string Text = "";
        public string ColorHex = "C8D2DA";
        public bool IsSystem;   // 系统自己的话（叮/结算）给冷白，别和战报混
    }

    /// <summary>
    /// 「推演流水」面板的全部排版决策。
    /// 玩家翻这本账的时候要感觉它在记自己，所以页眉永远是宿主档案（名字+步数+道痕+节点+卷），
    /// 页脚永远是那句不客气的说明。Godot 层只负责画。
    /// </summary>
    public static class GuRecordView
    {
        public const int PageSize = 10;

        public static string Header(string host, int steps, int balance, int litNodes, int totalNodes, int volume)
        {
            if (string.IsNullOrWhiteSpace(host)) host = "无名宿主";
            return string.Format(CultureInfo.InvariantCulture,
                "宿主：{0}　步数 {1}　道痕 {2}　蛊纹 {3}/{4}　卷 {5}",
                host, steps, balance, litNodes, totalNodes, volume);
        }

        /// <summary>
        /// 页脚：永远先亮明这是账本（玩家要知道自己在看什么），
        /// 再挂页码，最后按血量给一句系统判断 —— 血低的时候它会催你。
        /// </summary>
        public static string Footer(float hpRatio, string? tail = null)
        {
            string mood = hpRatio <= 0.25f ? "你现在的样子，我记下了。"
                : hpRatio <= 0.5f ? "还能走。别逞。"
                : hpRatio < 0.999f ? "账在走，人也在走。"
                : "满血。这时候最容易死。";
            return "这是账本，不是日记。" + (tail is null ? "" : "　" + tail) + "　" + mood;
        }

        /// <summary>把 ExportRecord() 的多行文本切成行对象（解析 "[推演 007] xxx"）。</summary>
        public static List<RecordLine> Parse(string blob)
        {
            var list = new List<RecordLine>();
            if (string.IsNullOrEmpty(blob)) return list;

            foreach (var raw in blob.Split('\n'))
            {
                var line = raw.TrimEnd('\r', ' ');
                if (line.Length == 0) continue;

                int seq = 0;
                string text = line;
                int close = line.IndexOf(']');
                if (line.StartsWith("[推演 ", StringComparison.Ordinal) && close > 6)
                {
                    var num = line.Substring(4, close - 4);
                    int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out seq);
                    text = line.Substring(close + 1).TrimStart();
                }

                list.Add(new RecordLine
                {
                    Seq = seq,
                    Text = text,
                    ColorHex = GuessColor(text),
                    IsSystem = IsSystemVoice(text),
                });
            }
            return list;
        }

        private static bool IsSystemVoice(string t)
        {
            if (string.IsNullOrEmpty(t)) return false;
            // 系统的口吻很短、很硬；战报一般带数字与“点”
            return t.Length <= 12 || t.StartsWith("叮", StringComparison.Ordinal);
        }

        private static string GuessColor(string t)
        {
            if (string.IsNullOrEmpty(t)) return "C8D2DA";
            if (t.StartsWith("叮", StringComparison.Ordinal)) return "D8E6F0";
            if (t.Contains("死", StringComparison.Ordinal) || t.Contains("退", StringComparison.Ordinal)
                || t.Contains("血", StringComparison.Ordinal)) return "E06C5A";
            if (t.Contains("道痕", StringComparison.Ordinal) || t.Contains("任务", StringComparison.Ordinal)
                || t.Contains("成", StringComparison.Ordinal)) return "E8C86A";
            if (t.Contains("杀", StringComparison.Ordinal) || t.Contains("斩", StringComparison.Ordinal)
                || t.Contains("买", StringComparison.Ordinal) || t.Contains("礼包", StringComparison.Ordinal))
                return "7FD1A6";
            return "C8D2DA";
        }

        /// <summary>
        /// 分页。最新的在最上面（玩家打开账本先看刚发生的事）。
        /// pageIndex 从 0 开始；越界会被夹到合法范围。
        /// </summary>
        public static RecordPage Build(string blob, int pageIndex,
            string host, int steps, int balance, int litNodes, int totalNodes, int volume, float hpRatio)
        {
            var all = Parse(blob);
            all.Reverse();   // 最新在上

            int pageCount = all.Count == 0 ? 1 : (all.Count + PageSize - 1) / PageSize;
            if (pageIndex < 0) pageIndex = 0;
            if (pageIndex > pageCount - 1) pageIndex = pageCount - 1;

            var page = new RecordPage
            {
                Header = Header(host, steps, balance, litNodes, totalNodes, volume),
                PageIndex = pageIndex,
                PageCount = pageCount,
            };

            int start = pageIndex * PageSize;
            for (int i = start; i < start + PageSize && i < all.Count; i++)
                page.Lines.Add(all[i]);

            if (page.Lines.Count == 0)
                page.Lines.Add(new RecordLine { Seq = 0, Text = "还没开始记账。", ColorHex = "C8D2DA", IsSystem = true });

            page.Footer = Footer(hpRatio,
                string.Format(CultureInfo.InvariantCulture, "第 {0}/{1} 页", page.PageIndex + 1, page.PageCount));
            return page;
        }
    }
}
