using System;
using System.Collections.Generic;
using Godot;
using GuTianJi.Chron;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>手记面板里的一篇（Godot 无关，纯数据）。</summary>
    public sealed class SysNoteLine
    {
        public string Title = "";
        public string Body = "";
        public string ColorHex = "C8D2DA";
    }

    /// <summary>
    /// 「系统手记」排版。与纪事不同：那本一行一条，这本一篇一段，
    /// 所以一页只放两篇，宁可空着也不把长句压成一行。
    /// </summary>
    public static class GuSysNoteView
    {
        public const int PageSize = 2;

        public static string Header(GuSysJournal? j, string host)
        {
            if (string.IsNullOrWhiteSpace(host)) host = "无名宿主";
            string age = j is null ? "还没写过一篇" : j.Age();
            return "系统手记　·　" + host + "　·　" + age;
        }

        public static List<SysNoteLine> Page(GuSysJournal? j, int pageIndex,
            out int pageCount, out string footer)
        {
            var lines = new List<SysNoteLine>();
            var all = j?.Notes;
            int n = all?.Count ?? 0;

            pageCount = n == 0 ? 1 : (n + PageSize - 1) / PageSize;
            if (pageIndex < 0) pageIndex = 0;
            if (pageIndex > pageCount - 1) pageIndex = pageCount - 1;

            for (int k = 0; k < PageSize; k++)
            {
                int idx = n - 1 - (pageIndex * PageSize + k);   // 最新在上
                if (idx < 0) break;
                var x = all![idx];
                lines.Add(new SysNoteLine
                {
                    Title = x.Stamp + "　" + x.Title,
                    Body = x.Body,
                    ColorHex = x.Body.Contains("死了") || x.Body.Contains("断气") ? "E06C5A" : "C8D2DA",
                });
            }

            if (lines.Count == 0)
            {
                lines.Add(new SysNoteLine
                {
                    Title = "第一篇还没动笔",
                    Body = "等你走完一个日子，我就写。写你干了什么，也写我怎么看你。",
                    ColorHex = "8C96A0",
                });
            }

            footer = "这本是我写给我自己的。你可以看，不能改。" +
                     string.Format(System.Globalization.CultureInfo.InvariantCulture, "　第 {0}/{1} 页", pageIndex + 1, pageCount);
            return lines;
        }
    }

    /// <summary>F5：翻开系统自己的手记。</summary>
    public partial class GuSysNotePanel : CanvasLayer
    {
        public static GuSysNotePanel? Instance;

        private ColorRect _dim = null!;
        private Label _header = null!;
        private VBoxContainer _body = null!;
        private Label _footer = null!;

        private GuSysJournal? _j;
        private string _host = "";
        private int _page;

        public bool IsOpen => Visible;
        public int PageCount { get; private set; } = 1;

        public override void _Ready()
        {
            Instance = this;
            Layer = 164;
            Visible = false;

            _dim = new ColorRect { Color = new Color(0.02f, 0.02f, 0.03f, 0.88f) };
            _dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _dim.MouseFilter = Control.MouseFilterEnum.Stop;
            AddChild(_dim);

            var panel = new PanelContainer();
            panel.AnchorLeft = 0.10f; panel.AnchorRight = 0.90f;
            panel.AnchorTop = 0.07f; panel.AnchorBottom = 0.93f;
            var st = new StyleBoxFlat
            {
                BgColor = new Color(0.045f, 0.042f, 0.05f, 0.975f),
                BorderColor = new Color("B9A7E0"),
                ContentMarginLeft = 30, ContentMarginRight = 30,
                ContentMarginTop = 16, ContentMarginBottom = 12,
            };
            st.SetBorderWidthAll(1);
            st.SetCornerRadiusAll(3);
            panel.AddThemeStyleboxOverride("panel", st);
            AddChild(panel);

            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 8);
            panel.AddChild(v);

            _header = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _header.AddThemeColorOverride("font_color", new Color("D8D2F0"));
            _header.AddThemeFontSizeOverride("font_size", 17);
            v.AddChild(_header);

            v.AddChild(new HSeparator());

            _body = new VBoxContainer();
            _body.AddThemeConstantOverride("separation", 14);
            _body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            v.AddChild(_body);

            v.AddChild(new HSeparator());

            _footer = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _footer.AddThemeColorOverride("font_color", new Color("9AA6B0"));
            _footer.AddThemeFontSizeOverride("font_size", 13);
            v.AddChild(_footer);

            var hint = new Label
            {
                Text = "← / → 翻页　·　Esc 收起",
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            hint.AddThemeColorOverride("font_color", new Color(0.62f, 0.68f, 0.72f, 0.8f));
            hint.AddThemeFontSizeOverride("font_size", 12);
            v.AddChild(hint);
        }

        public override void _ExitTree()
        {
            if (Instance == this) Instance = null;
        }

        public void Open(GuSysJournal? j, string host = "")
        {
            _j = j; _host = host; _page = 0;
            Render();
            Visible = true;
        }

        public void Refresh(GuSysJournal? j, string host = "")
        {
            _j = j; _host = host;
            if (Visible) Render();
        }

        public void Close() => Visible = false;

        public void NextPage() { if (_page + 1 < PageCount) { _page++; Render(); } }
        public void PrevPage() { if (_page > 0) { _page--; Render(); } }

        private void Render()
        {
            var lines = GuSysNoteView.Page(_j, _page, out int pc, out string footer);
            PageCount = pc;
            if (_page > pc - 1) _page = pc - 1;
            if (_page < 0) _page = 0;
            _header.Text = GuSysNoteView.Header(_j, _host);
            _footer.Text = footer;

            foreach (var c in _body.GetChildren()) c.QueueFree();
            foreach (var ln in lines)
            {
                var t = new Label { Text = ln.Title, AutowrapMode = TextServer.AutowrapMode.WordSmart };
                t.AddThemeColorOverride("font_color", new Color("E8C86A"));
                t.AddThemeFontSizeOverride("font_size", 15);
                _body.AddChild(t);

                var b = new Label { Text = ln.Body, AutowrapMode = TextServer.AutowrapMode.WordSmart };
                b.AddThemeColorOverride("font_color", new Color(ln.ColorHex));
                b.AddThemeFontSizeOverride("font_size", 16);
                _body.AddChild(b);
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
