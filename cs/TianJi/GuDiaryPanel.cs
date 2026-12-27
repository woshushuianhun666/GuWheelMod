using System;
using System.Collections.Generic;
using Godot;
using GuTianJi.Diary;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>
    /// 「日记本」面板（R981）：玩家翻的那本万象自己写的私账。
    ///
    /// 与 R976 三志面板的分工，一句话：
    ///   三志是编年史，回答「我这一路是怎么过来的」；日记是第一人称私账，回答「我陪他过的这些天，我是怎么想的」。
    /// 所以这一册只有一本，不分卷；抬头是蛊历纪年 + 天候，不是「第4层」。
    ///
    /// 三条排版纪律：
    ///   1. 抬头细、暗、金色 —— 像书页边缘的纪年，不该抢正文；
    ///   2. 正文亮、大 —— 这是给人读的那件事；
    ///   3. 尾刺单独一行、暖褐、略小 —— 它是系统忍不住的一句私话，视觉上要跟正文分开，
    ///      否则玩家会把吐槽读成叙事的一部分，那个反差就没了。
    /// </summary>
    public partial class GuDiaryPanel : CanvasLayer
    {
        public static GuDiaryPanel? Instance;

        private ColorRect _dim = null!;
        private Label _header = null!;
        private Label _sub = null!;
        private VBoxContainer _lines = null!;
        private Label _footer = null!;
        private Label _hint = null!;

        private GuDiary? _diary;
        private int _page;
        private int _pageCount = 1;

        public bool IsOpen => Visible;
        public int PageIndex => _page;
        public int PageCount => _pageCount;

        /// <summary>抬头色：书页边缘的纪年。</summary>
        private static readonly Color HeadColor = new("B8A46A");
        /// <summary>正文色：要读的那件事。</summary>
        private static readonly Color BodyColor = new("E4EAF0");
        /// <summary>尾刺色：系统忍不住的那句私话。暖褐，不是金色——金色太像褒奖。</summary>
        private static readonly Color JabColor = new("C9A07A");

        public override void _Ready()
        {
            Instance = this;
            Layer = 162;
            Visible = false;

            _dim = new ColorRect { Color = new Color(0.02f, 0.018f, 0.02f, 0.9f) };
            _dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _dim.MouseFilter = Control.MouseFilterEnum.Stop;
            AddChild(_dim);

            var panel = new PanelContainer();
            panel.AnchorLeft = 0.14f; panel.AnchorRight = 0.86f;
            panel.AnchorTop = 0.06f; panel.AnchorBottom = 0.94f;
            var st = new StyleBoxFlat
            {
                BgColor = new Color(0.055f, 0.05f, 0.045f, 0.978f),
                BorderColor = new Color("A8905C"),
                ContentMarginLeft = 26, ContentMarginRight = 26,
                ContentMarginTop = 16, ContentMarginBottom = 14,
            };
            st.SetBorderWidthAll(1);
            st.SetCornerRadiusAll(2);
            panel.AddThemeStyleboxOverride("panel", st);
            AddChild(panel);

            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 6);
            panel.AddChild(v);

            _header = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _header.AddThemeColorOverride("font_color", new Color("D8C48A"));
            _header.AddThemeFontSizeOverride("font_size", 19);
            v.AddChild(_header);

            _sub = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _sub.AddThemeColorOverride("font_color", new Color(0.62f, 0.58f, 0.5f, 0.9f));
            _sub.AddThemeFontSizeOverride("font_size", 13);
            v.AddChild(_sub);

            v.AddChild(new HSeparator());

            var scroll = new ScrollContainer
            {
                SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            v.AddChild(scroll);

            _lines = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            _lines.AddThemeConstantOverride("separation", 14);
            scroll.AddChild(_lines);

            v.AddChild(new HSeparator());

            _footer = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _footer.AddThemeColorOverride("font_color", new Color("C8D2DA"));
            _footer.AddThemeFontSizeOverride("font_size", 14);
            v.AddChild(_footer);

            _hint = new Label
            {
                Text = "← → 翻页　·　Esc 合上　·　这是他写的，也是我写的",
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            _hint.AddThemeColorOverride("font_color", new Color(0.6f, 0.66f, 0.7f, 0.85f));
            _hint.AddThemeFontSizeOverride("font_size", 13);
            v.AddChild(_hint);
        }

        public override void _ExitTree()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>打开。传 null 只画空册，不抛。</summary>
        public void Open(GuDiary? diary, int startPage = 0)
        {
            _diary = diary;
            _page = startPage < 0 ? 0 : startPage;
            Render();
            Visible = true;
        }

        public void Close() => Visible = false;

        public void NextPage()
        {
            if (_page + 1 >= _pageCount) return;   // 0 = 最新页，往后翻是往更早走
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
            foreach (var c in _lines.GetChildren()) c.QueueFree();

            if (_diary is null)
            {
                _header.Text = "日记";
                _sub.Text = "";
                _footer.Text = "这本还是空的。";
                _pageCount = 1;
                return;
            }

            var rows = _diary.Page(_page, out int pc);
            _pageCount = pc;
            // Page 内部会把越界页夹回末页，这里同步夹回去，免得页码跟显示不一致（R976 同一个坑）
            _page = Math.Clamp(_page, 0, Math.Max(0, pc - 1));

            var table = _diary.Table;
            _header.Text = "日记 · " + table.PersonaName;
            _sub.Text = table.CalendarPrefix + "纪年　·　" + (_diary.Count > 0
                ? "写到 第" + _diary.Day + "日 · 第" + _diary.Floor + "层"
                : "还没落笔");

            if (rows.Count == 0)
            {
                var empty = new Label
                {
                    Text = "　他还没做什么值得记的事。",
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                };
                empty.AddThemeColorOverride("font_color", new Color(0.55f, 0.6f, 0.64f));
                empty.AddThemeFontSizeOverride("font_size", 15);
                _lines.AddChild(empty);
            }
            else
            {
                foreach (var e in rows)
                {
                    var cell = new VBoxContainer();
                    cell.AddThemeConstantOverride("separation", 3);

                    var head = new Label
                    {
                        Text = e.Head(table),
                        AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    };
                    head.AddThemeColorOverride("font_color", new Color(HeadColor.R, HeadColor.G, HeadColor.B, 0.75f));
                    head.AddThemeFontSizeOverride("font_size", 13);
                    cell.AddChild(head);

                    var body = new Label
                    {
                        Text = "　" + e.Body,
                        AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    };
                    body.AddThemeColorOverride("font_color", BodyColor);
                    body.AddThemeFontSizeOverride("font_size", 17);
                    cell.AddChild(body);

                    if (!string.IsNullOrEmpty(e.Jab))
                    {
                        var jab = new Label
                        {
                            Text = "　" + e.Jab,
                            AutowrapMode = TextServer.AutowrapMode.WordSmart,
                        };
                        jab.AddThemeColorOverride("font_color", new Color(JabColor.R, JabColor.G, JabColor.B, 0.92f));
                        jab.AddThemeFontSizeOverride("font_size", 15);
                        cell.AddChild(jab);
                    }

                    _lines.AddChild(cell);
                }
            }

            _footer.Text = string.Format(
                "共 {0} 条　·　第 {1}/{2} 页　·　{3}",
                _diary.Count, _page + 1, pc,
                _page == 0 ? "最新在前，往后翻是往更早走" : "往左翻回最新");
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
