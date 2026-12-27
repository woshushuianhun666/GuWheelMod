using System;
using System.Collections.Generic;
using Godot;
using GuWheelMod.GuSystem;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>
    /// 「三志」面板：玩家翻的那本志（R976）。
    ///
    /// 与 GuRecordPanel 的分工：
    ///   · 账本（RecordPanel）= 流水，最近 10 条，一页一页翻，回答「我刚才干了什么」；
    ///   · 三志（本类）= 编年，一局跑完能从头翻到尾，回答「我这一路是怎么过来的」。
    /// 账本页脚写着「这是账本，不是日记。」——这本就是日记。
    ///
    /// 三卷：冒险志（每个房间一条）/ 战志（每场仗一条）/ 系统志（系统说的每句话）。
    /// 上下换卷、左右翻页、Esc 收起。换卷记住各自的页码，翻回去还在原地。
    /// </summary>
    public partial class GuChroniclePanel : CanvasLayer
    {
        public static GuChroniclePanel? Instance;

        private ColorRect _dim = null!;
        private Label _header = null!;
        private Label _tabs = null!;
        private VBoxContainer _lines = null!;
        private Label _footer = null!;
        private Label _hint = null!;

        private GuChronicle? _chron;
        /// <summary>三卷各自的当前页码：0 = 最新页。</summary>
        private readonly Dictionary<string, int> _pageOf = new(StringComparer.OrdinalIgnoreCase);
        private int _chan;
        private int _pageCount = 1;

        public bool IsOpen => Visible;
        public int ChannelIndex => _chan;
        public int PageCount => _pageCount;
        public string CurrentChannel => _chron is null || _chron.ChannelIds.Count == 0
            ? ""
            : _chron.ChannelIds[Math.Clamp(_chan, 0, _chron.ChannelIds.Count - 1)];

        /// <summary>三卷各自的色：冒险志冷、战志暗红、系统志金。</summary>
        private static Color ToneOf(string channel) => channel switch
        {
            "adv" => new Color("9FC4D8"),
            "cmb" => new Color("D89292"),
            "sys" => new Color("E8C86A"),
            _ => new Color("C8D2DA"),
        };

        public override void _Ready()
        {
            Instance = this;
            Layer = 161;
            Visible = false;

            _dim = new ColorRect { Color = new Color(0.02f, 0.02f, 0.03f, 0.88f) };
            _dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _dim.MouseFilter = Control.MouseFilterEnum.Stop;
            AddChild(_dim);

            var panel = new PanelContainer();
            panel.AnchorLeft = 0.12f; panel.AnchorRight = 0.88f;
            panel.AnchorTop = 0.07f; panel.AnchorBottom = 0.93f;
            var st = new StyleBoxFlat
            {
                BgColor = new Color(0.045f, 0.05f, 0.062f, 0.975f),
                BorderColor = new Color("B8A46A"),
                ContentMarginLeft = 24, ContentMarginRight = 24,
                ContentMarginTop = 16, ContentMarginBottom = 14,
            };
            st.SetBorderWidthAll(1);
            st.SetCornerRadiusAll(2);
            panel.AddThemeStyleboxOverride("panel", st);
            AddChild(panel);

            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 7);
            panel.AddChild(v);

            _header = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _header.AddThemeColorOverride("font_color", new Color("E8C86A"));
            _header.AddThemeFontSizeOverride("font_size", 19);
            v.AddChild(_header);

            // 卷签：只有当前卷亮，其余压暗——一眼看出现在翻的是哪本
            _tabs = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _tabs.AddThemeFontSizeOverride("font_size", 15);
            v.AddChild(_tabs);

            v.AddChild(new HSeparator());

            var scroll = new ScrollContainer
            {
                SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            v.AddChild(scroll);

            _lines = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            _lines.AddThemeConstantOverride("separation", 10);
            scroll.AddChild(_lines);

            v.AddChild(new HSeparator());

            _footer = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            _footer.AddThemeColorOverride("font_color", new Color("C8D2DA"));
            _footer.AddThemeFontSizeOverride("font_size", 14);
            v.AddChild(_footer);

            _hint = new Label
            {
                Text = "↑ ↓ 换卷　·　← → 翻页　·　Esc 收起　·　这是志，不是日志",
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

        /// <summary>打开面板。传 null 只画空卷，不抛。</summary>
        public void Open(GuChronicle? chron, int startChannel = 0)
        {
            _chron = chron;
            _chan = chron is null || chron.ChannelIds.Count == 0
                ? 0
                : Math.Clamp(startChannel, 0, chron.ChannelIds.Count - 1);
            _pageOf.Clear();
            Render();
            Visible = true;
        }

        public void Close() => Visible = false;

        public void SwitchChannel(int delta)
        {
            if (_chron is null || _chron.ChannelIds.Count == 0) return;
            int n = _chron.ChannelIds.Count;
            _chan = ((_chan + delta) % n + n) % n;
            Render();
        }

        public void NextPage()
        {
            int cur = PageOfCurrent();
            if (cur + 1 >= _pageCount) return;   // page 0 是最新页，往后翻是往更早走
            _pageOf[CurrentChannel] = cur + 1;
            Render();
        }

        public void PrevPage()
        {
            int cur = PageOfCurrent();
            if (cur <= 0) return;
            _pageOf[CurrentChannel] = cur - 1;
            Render();
        }

        private int PageOfCurrent()
        {
            string ch = CurrentChannel;
            if (ch.Length > 0 && _pageOf.TryGetValue(ch, out int p)) return p;
            return 0;
        }

        private void Render()
        {
            if (_chron is null)
            {
                _header.Text = "志";
                _tabs.Text = "";
                _footer.Text = "这本志还是空的。";
                foreach (var c in _lines.GetChildren()) c.QueueFree();
                _pageCount = 1;
                return;
            }

            string ch = CurrentChannel;
            int page = PageOfCurrent();
            var rows = _chron.Page(ch, page, out int pc);
            _pageCount = pc;
            // Page 内部会把越界页夹回末页，这里同步夹回去，免得页码跟显示不一致
            page = Math.Clamp(page, 0, Math.Max(0, pc - 1));
            _pageOf[ch] = page;

            string zh = _chron.NameOf(ch);
            int total = _chron.CountOf(ch);
            _header.Text = "志 · " + zh;

            // 卷签：当前卷亮，其余压暗
            var ids = _chron.ChannelIds;
            var parts = new List<string>();
            for (int i = 0; i < ids.Count; i++)
                parts.Add(i == _chan ? "【" + _chron.NameOf(ids[i]) + "】" : _chron.NameOf(ids[i]));
            _tabs.Text = string.Join("　", parts);

            foreach (var c in _lines.GetChildren()) c.QueueFree();

            if (rows.Count == 0)
            {
                var empty = new Label { Text = "　这一卷还没有字。", AutowrapMode = TextServer.AutowrapMode.WordSmart };
                empty.AddThemeColorOverride("font_color", new Color(0.55f, 0.6f, 0.64f));
                empty.AddThemeFontSizeOverride("font_size", 15);
                _lines.AddChild(empty);
            }
            else
            {
                var tone = ToneOf(ch);
                foreach (var ln in rows)
                {
                    // 一条一个 VBox：抬头一行（细、暗、带卷色），正文一行（亮、大）
                    var cell = new VBoxContainer();
                    cell.AddThemeConstantOverride("separation", 2);

                    var head = new Label { Text = ln.Head, AutowrapMode = TextServer.AutowrapMode.WordSmart };
                    head.AddThemeColorOverride("font_color", new Color(tone.R, tone.G, tone.B, 0.72f));
                    head.AddThemeFontSizeOverride("font_size", 13);
                    cell.AddChild(head);

                    var body = new Label { Text = "　" + ln.Body, AutowrapMode = TextServer.AutowrapMode.WordSmart };
                    body.AddThemeColorOverride("font_color", new Color("E4EAF0"));
                    body.AddThemeFontSizeOverride("font_size", 17);
                    cell.AddChild(body);

                    _lines.AddChild(cell);
                }
            }

            int pageDisplay = page + 1;               // page 0 是最新页，给人看是「第 1 页」
            _footer.Text = string.Format(
                "{0}　共 {1} 条　·　第 {2}/{3} 页　·　{4}",
                zh, total, pageDisplay, pc,
                page == 0 ? "最新在前，往后翻是往更早走" : "往左翻回最新");
        }

        public override void _Input(InputEvent e)
        {
            if (!Visible) return;
            if (e.IsActionPressed("ui_cancel")) { Close(); GetViewport().SetInputAsHandled(); return; }
            if (e.IsActionPressed("ui_right")) { NextPage(); GetViewport().SetInputAsHandled(); return; }
            if (e.IsActionPressed("ui_left")) { PrevPage(); GetViewport().SetInputAsHandled(); return; }
            if (e.IsActionPressed("ui_down")) { SwitchChannel(1); GetViewport().SetInputAsHandled(); return; }
            if (e.IsActionPressed("ui_up")) { SwitchChannel(-1); GetViewport().SetInputAsHandled(); }
        }
    }
}
