using System;
using System.Collections.Generic;
using System.Globalization;

namespace GuWheelMod.GuSystem
{
    /// <summary>面板上的一行。纯数据，不认 Godot。</summary>
    public sealed class SysPanelRow
    {
        public string Text = "";
        public string Color = "C8D2DA";
        public int Size = 15;
        public bool Divider;
        public bool Center;

        public SysPanelRow() { }
        public SysPanelRow(string text, string color = "C8D2DA", int size = 15, bool center = false)
        { Text = text; Color = color; Size = size; Center = center; }
    }

    /// <summary>面板要显示的全部内容。取数据在接线层，排版在这一层。</summary>
    public sealed class SysPanelData
    {
        public string Name = "";
        public string Code = "";
        public string GenZh = "";
        public string Temper = "";
        public string AgeLine = "";
        public string HostLine = "";
        public string StatLine = "";
        public List<string> Recent = new();
        public string Tagline = "";

        /// <summary>蛊界纪事那一行数字（R1038：与冒险日志遗物同一本账）。</summary>
        public string JournalLine = "";
        /// <summary>纪事最近几条（最新的在前）。</summary>
        public List<string> Journal = new();

        public static SysPanelData FromIdentity(GuSysIdentity id, string host, string ageLine,
            string statLine, IEnumerable<string>? recent, int salt,
            string journalLine = "", IEnumerable<string>? journal = null)
        {
            var d = new SysPanelData
            {
                Name = id.Signature,
                Code = id.Code,
                GenZh = id.GenZh,
                Temper = "性" + id.TemperZh,
                AgeLine = ageLine ?? "",
                HostLine = string.IsNullOrWhiteSpace(host) ? "无名宿主" : host,
                StatLine = statLine ?? "",
                Tagline = id.Tagline(salt),
                JournalLine = journalLine ?? "",
            };
            if (recent is not null)
                foreach (var r in recent)
                    if (!string.IsNullOrWhiteSpace(r)) d.Recent.Add(r);
            if (journal is not null)
                foreach (var r in journal)
                    if (!string.IsNullOrWhiteSpace(r)) d.Journal.Add(r);
            return d;
        }
    }

    /// <summary>
    /// 「系统面板」的排版（V）。
    ///
    /// 为什么另起一个纯类：面板要能被探针在没有 Godot 的地方整块渲染一遍。
    /// 排版出错的代价是玩家第一次翻开就看见一行乱码/空白，这比玩法 bug 更伤代入感。
    /// </summary>
    public static class GuSysPanelView
    {
        public const string Title = "系 统 面 板";
        public const string RecentHead = "最近这几笔，是它替你记的";

        public static List<SysPanelRow> Render(SysPanelData d, bool dim = false)
        {
            var rows = new List<SysPanelRow>();
            if (d is null) return rows;

            rows.Add(new SysPanelRow(Title, "E8C86A", 19, true));
            rows.Add(new SysPanelRow(string.IsNullOrEmpty(d.Name) ? GuSysIdentity.FallbackName : d.Name,
                "F2E3B0", 24, true));

            var sub = string.Join("　·　", new[]
            {
                string.IsNullOrEmpty(d.Code) ? "" : d.Code,
                string.IsNullOrEmpty(d.GenZh) ? "" : d.GenZh,
                string.IsNullOrEmpty(d.Temper) ? "" : d.Temper,
            }.WhereNonEmpty());
            if (sub.Length > 0) rows.Add(new SysPanelRow(sub, "9AA6B0", 13, true));

            rows.Add(new SysPanelRow { Divider = true });

            rows.Add(new SysPanelRow("宿主　" + (string.IsNullOrEmpty(d.HostLine) ? "无名宿主" : d.HostLine), "D8E6F0", 16));
            if (!string.IsNullOrEmpty(d.AgeLine)) rows.Add(new SysPanelRow(d.AgeLine, "A8B6C0", 14));
            if (!string.IsNullOrEmpty(d.StatLine)) rows.Add(new SysPanelRow(d.StatLine, "A8B6C0", 14));

            rows.Add(new SysPanelRow { Divider = true });

            rows.Add(new SysPanelRow(RecentHead, "E8C86A", 14));
            if (d.Recent.Count == 0)
                rows.Add(new SysPanelRow("还没记上什么。你先去死一次，或者先赢一次——都有得写。", "8C96A0", 14));
            else
                foreach (var r in d.Recent) rows.Add(new SysPanelRow(r, "C8D2DA", 14));

            // ── R1038：蛊界纪事那本账（冒险日志遗物记的），与上面五本账是同一支笔 ──
            rows.Add(new SysPanelRow { Divider = true });
            rows.Add(new SysPanelRow(GuSysJournalView.SectionHead, "E8C86A", 14));
            if (!string.IsNullOrEmpty(d.JournalLine))
                rows.Add(new SysPanelRow(d.JournalLine, "A8B6C0", 14));
            if (d.Journal.Count == 0)
                rows.Add(new SysPanelRow("那本册子还空着。打一张牌、过一间房，它就替你落笔。", "8C96A0", 14));
            else
                foreach (var r in d.Journal) rows.Add(new SysPanelRow(r, "C8D2DA", 13));

            rows.Add(new SysPanelRow { Divider = true });

            if (!string.IsNullOrEmpty(d.Tagline))
                rows.Add(new SysPanelRow(d.Tagline, "8FD6C8", 16));

            rows.Add(new SysPanelRow("R 换一句　·　Esc 收起", "6E7A84", 12, true));
            return rows;
        }

        /// <summary>一行摘要（探针与控制台用）：名/编号/宿主/笔数。</summary>
        public static string Summary(SysPanelData d)
        {
            if (d is null) return "空面板";
            return string.Format(CultureInfo.InvariantCulture,
                "{0} {1} 宿主={2} 近事={3} 行数={4}",
                d.Name, d.Code, d.HostLine, d.Recent.Count, Render(d).Count);
        }
    }

    internal static class SysPanelRowExt
    {
        /// <summary>去掉空串再拼，避免出现「A　·　　·　C」这种断口。</summary>
        public static List<string> WhereNonEmpty(this string[] arr)
        {
            var list = new List<string>(arr.Length);
            foreach (var s in arr) if (!string.IsNullOrWhiteSpace(s)) list.Add(s);
            return list;
        }
    }
}
