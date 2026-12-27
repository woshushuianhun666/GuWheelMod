using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using GuTianJi.Chron;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>纪事面板里的一行（Godot 无关，纯数据，方便以后进探针）。</summary>
    public sealed class SysLogLine
    {
        public string Text = "";
        public string ColorHex = "C8D2DA";
        public bool IsEdge;   // 生死两笔加粗，账本上要跳出来
    }

    /// <summary>
    /// 「系统纪事」面板的全部排版决策。
    ///
    /// 它要显出的三样东西，缺一样就变成普通日志：
    ///   1 账龄（自某日开张 / 第 N 次开机）——历史感，靠真实日期撑，不靠形容词。
    ///   2 每行左上是真实日期钟点，右边才是蛊历日与层——两个时间轴并排，玩家才知道自己走了多久。
    ///   3 页脚永远是「这本记的是我，不是你」——立场要一句话说清，否则玩家以为是战报。
    /// </summary>
    public static class GuSysLogView
    {
        public const int PageSize = 12;

        public static string Header(GuSystemLog? log, string host)
        {
            if (string.IsNullOrWhiteSpace(host)) host = "无名宿主";
            string age = log is null ? "账还没开张" : log.Age();
            return "系统纪事　·　" + host + "　·　" + age;
        }

        public static string ColorOf(string kind)
        {
            switch (kind)
            {
                case "death": return "E06C5A";
                case "hurt": return "E08A6A";
                case "win": return "E8C86A";
                case "boot": return "D8E6F0";
                case "legacy": return "B9A7E0";
                case "shop": case "chest": case "greed": return "7FD1A6";
                case "diary": return "A8C8E8";
                case "idle": return "8C96A0";
                case "boss": case "elite": return "E0A040";
                default: return "C8D2DA";
            }
        }

        /// <summary>翻一页（最新在上）。pageIndex 越界会被夹回合法范围。</summary>
        public static List<SysLogLine> Page(GuSystemLog? log, int pageIndex,
            out int pageCount, out string footer, string host = "", float hpRatio = 1f)
        {
            var lines = new List<SysLogLine>();
            var all = log?.Entries;
            int n = all?.Count ?? 0;

            pageCount = n == 0 ? 1 : (n + PageSize - 1) / PageSize;
            if (pageIndex < 0) pageIndex = 0;
            if (pageIndex > pageCount - 1) pageIndex = pageCount - 1;

            for (int k = 0; k < PageSize; k++)
            {
                int idx = n - 1 - (pageIndex * PageSize + k);   // 倒序取
                if (idx < 0) break;
                var e = all![idx];
                string stamp = e.Stamp.Length > 0 ? e.Stamp : "??-?? ??:??";
                string where = (e.Day > 0 ? "蛊历" + e.Day + "日" : "") + (e.Floor > 0 ? "·第" + e.Floor + "层" : "");
                string head = stamp + (where.Length > 0 ? "　" + where : "") + "　";
                lines.Add(new SysLogLine
                {
                    Text = head + e.Text,
                    ColorHex = ColorOf(e.Kind),
                    IsEdge = e.Kind == "death" || e.Kind == "win",
                });
            }

            if (lines.Count == 0)
            {
                lines.Add(new SysLogLine
                {
                    Text = "第一笔还没写。等你踏进门，我就落笔。",
                    ColorHex = "8C96A0",
                });
            }

            string mood = hpRatio <= 0.25f ? "你现在这样，我记着。"
                : hpRatio <= 0.5f ? "别逞。账上还有空位。"
                : "这本记的是我，不是你。";
            footer = mood + string.Format(CultureInfo.InvariantCulture, "　第 {0}/{1} 页", pageIndex + 1, pageCount);
            return lines;
        }
    }

    /// <summary>
    /// 「系统纪事」面板：点 F4 翻开我这本值班日志。
    /// 与账本（推演流水）不同：账本记的是这一局干了什么，纪事记的是我陪了宿主多久、说过什么。
    /// </summary>
    public partial class GuSysLogPanel : CanvasLayer
    {
        public static GuSysLogPanel? Instance;

        private ColorRect _dim = null!;
        private Label _header = null!;
        private VBoxContainer _lines = null!;
        private Label _footer = null!;
        private Label _hint = null!;
        private Label _empty = null!;

        private GuSystemLog? _log;
        private string _host = "";
        private float _hp = 1f;
        private int _page;

        public bool IsOpen => Visible;
        public int PageIndex => _page;
        public int PageCount { get; private set; } = 1;

        public override void _Ready()
        {
            Instance = this;
            Layer = 163;
            Visible = false;

            _dim = new ColorRect { Color = new Color(0.02f, 0.02f, 0.03f, 0.86f) };
            _dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _dim.MouseFilter = Control.MouseFilterEnum.Stop;
            AddChild(_dim);

            var panel = new PanelContainer();
            panel.AnchorLeft = 0.12f; panel.AnchorRight = 0.88f;
            panel.AnchorTop = 0.08f; panel.AnchorBottom = 0.92f;
            var st = new StyleBoxFlat
            {
                BgColor = new Color(0.04f, 0.045f, 0.055f, 0.975f),
                BorderColor = new Color("8C96A0"),
                ContentMarginLeft = 24, ContentMarginRight = 24,
                ContentMarginTop = 14, ContentMarginBottom = 12,
            };
            st.SetBorderWidthAll(1);
            st.SetCornerRadiusAll(3);
            panel.AddThemeStyleboxOverride("panel", st);
            AddChild(panel);

            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 7);
            panel.AddChild(v);

            _header = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _header.AddThemeColorOverride("font_color", new Color("D8E6F0"));
            _header.AddThemeFontSizeOverride("font_size", 17);
            v.AddChild(_header);

            var rule = new HSeparator();
            v.AddChild(rule);

            _empty = new Label { Text = "……", Visible = false };
            v.AddChild(_empty);

            _lines = new VBoxContainer();
            _lines.AddThemeConstantOverride("separation", 3);
            _lines.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            v.AddChild(_lines);

            var rule2 = new HSeparator();
            v.AddChild(rule2);

            _footer = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _footer.AddThemeColorOverride("font_color", new Color("9AA6B0"));
            _footer.AddThemeFontSizeOverride("font_size", 14);
            v.AddChild(_footer);

            _hint = new Label
            {
                Text = "← / → 翻账　·　Esc 收起　·　这本日志不给你删改",
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            _hint.AddThemeColorOverride("font_color", new Color(0.62f, 0.68f, 0.72f, 0.8f));
            _hint.AddThemeFontSizeOverride("font_size", 12);
            v.AddChild(_hint);
        }

        public override void _ExitTree()
        {
            if (Instance == this) Instance = null;
        }

        public void Open(GuSystemLog? log, string host = "", float hpRatio = 1f, int startPage = 0)
        {
            _log = log;
            _host = host;
            _hp = hpRatio;
            _page = startPage;
            Render();
            Visible = true;
        }

        public void Refresh(GuSystemLog? log, string host = "", float hpRatio = 1f)
        {
            _log = log;
            _host = host;
            _hp = hpRatio;
            if (Visible) Render();
        }

        public void Close() => Visible = false;

        public void NextPage()
        {
            if (_page + 1 >= PageCount) return;
            _page++;
            Render();
        }

        public void PrevPage()
        {
            if (_page <= 0) return;
            _page--;
            Render();
        }

        private void Render()
        {
            var lines = GuSysLogView.Page(_log, _page, out int pc, out string footer, _host, _hp);
            PageCount = pc;
            if (_page > pc - 1) _page = pc - 1;
            if (_page < 0) _page = 0;
            _header.Text = GuSysLogView.Header(_log, _host);
            _footer.Text = footer;

            foreach (var c in _lines.GetChildren()) c.QueueFree();
            foreach (var ln in lines)
            {
                var row = new Label
                {
                    Text = ln.Text,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                };
                row.AddThemeColorOverride("font_color", new Color(ln.ColorHex));
                row.AddThemeFontSizeOverride("font_size", ln.IsEdge ? 17 : 15);
                _lines.AddChild(row);
            }
        }

        public override void _Input(InputEvent e)
        {
            if (!Visible) return;
            if (e.IsActionPressed("ui_cancel")) { Close(); GetViewport().SetInputAsHandled(); return; }
            if (e.IsActionPressed("ui_right")) { NextPage(); GetViewport().SetInputAsHandled(); return; }
            if (e.IsActionPressed("ui_left")) { PrevPage(); GetViewport().SetInputAsHandled(); }
        }
    }
}
