using System;
using System.Collections.Generic;
using Godot;
using GuWheelMod.TianJi;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>
    /// 「推演流水」面板：玩家翻的那本账。
    ///
    /// 它回答一个问题 —— 这局我到底干了什么？
    /// 页眉永远是宿主档案（名字/步数/道痕/蛊纹/卷），正文是最新的流水（10 条一页），
    /// 页脚是系统按血量给的一句判断。排版全部由 GuRecordView 决定，这里只画。
    /// </summary>
    public partial class GuRecordPanel : CanvasLayer
    {
        public static GuRecordPanel? Instance;

        private ColorRect _dim = null!;
        private Label _header = null!;
        private VBoxContainer _lines = null!;
        private Label _footer = null!;
        private Label _hint = null!;

        private int _page;
        private string _blob = "";
        private string _host = "";
        private int _steps, _balance, _lit, _total = 18, _volume = 1;
        private float _hpRatio = 1f;

        public bool IsOpen => Visible;
        public int PageIndex => _page;
        public int PageCount { get; private set; } = 1;

        public override void _Ready()
        {
            Instance = this;
            Layer = 160;
            Visible = false;

            _dim = new ColorRect { Color = new Color(0.02f, 0.02f, 0.03f, 0.86f) };
            _dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _dim.MouseFilter = Control.MouseFilterEnum.Stop;
            AddChild(_dim);

            var panel = new PanelContainer();
            panel.AnchorLeft = 0.14f; panel.AnchorRight = 0.86f;
            panel.AnchorTop = 0.10f; panel.AnchorBottom = 0.90f;
            var st = new StyleBoxFlat
            {
                BgColor = new Color(0.05f, 0.055f, 0.07f, 0.97f),
                BorderColor = new Color("D8E6F0"),
                ContentMarginLeft = 22, ContentMarginRight = 22,
                ContentMarginTop = 16, ContentMarginBottom = 14,
            };
            st.SetBorderWidthAll(1);
            st.SetCornerRadiusAll(3);
            panel.AddThemeStyleboxOverride("panel", st);
            AddChild(panel);

            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 8);
            panel.AddChild(v);

            _header = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _header.AddThemeColorOverride("font_color", new Color("E8C86A"));
            _header.AddThemeFontSizeOverride("font_size", 19);
            v.AddChild(_header);

            var rule = new HSeparator();
            v.AddChild(rule);

            _lines = new VBoxContainer();
            _lines.AddThemeConstantOverride("separation", 4);
            _lines.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            v.AddChild(_lines);

            var rule2 = new HSeparator();
            v.AddChild(rule2);

            _footer = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _footer.AddThemeColorOverride("font_color", new Color("C8D2DA"));
            _footer.AddThemeFontSizeOverride("font_size", 15);
            v.AddChild(_footer);

            _hint = new Label { Text = "← / → 翻页　·　Esc 收起　·　这本账只记你", HorizontalAlignment = HorizontalAlignment.Center };
            _hint.AddThemeColorOverride("font_color", new Color(0.62f, 0.68f, 0.72f, 0.85f));
            _hint.AddThemeFontSizeOverride("font_size", 13);
            v.AddChild(_hint);
        }

        public override void _ExitTree()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>打开面板。步数与余额由调用方给（GuNarrator 不持有账面，GuSystemState 才有）。</summary>
        public void Open(GuVoice voice, GuNarrator narrator, int steps, int balance,
            int lit, int total, int volume, float hpRatio)
        {
            _blob = voice.ExportRecord();
            _host = narrator.HostName;
            _steps = steps;
            _balance = balance;
            _lit = lit;
            _total = total <= 0 ? 18 : total;
            _volume = volume;
            _hpRatio = hpRatio;
            _page = 0;
            Render();
            Visible = true;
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
            var page = GuRecordView.Build(_blob, _page, _host, _steps, _balance, _lit, _total, _volume, _hpRatio);
            PageCount = page.PageCount;
            _page = page.PageIndex;
            _header.Text = page.Header;
            _footer.Text = page.Footer;

            foreach (var c in _lines.GetChildren()) c.QueueFree();
            foreach (var ln in page.Lines)
            {
                var row = new Label
                {
                    Text = ln.Seq > 0 ? $"{ln.Seq:000}　{ln.Text}" : ln.Text,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                };
                row.AddThemeColorOverride("font_color", new Color(ln.ColorHex));
                row.AddThemeFontSizeOverride("font_size", ln.IsSystem ? 18 : 16);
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
