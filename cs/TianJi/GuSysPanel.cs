using System;
using Godot;

namespace GuWheelMod.GuSystem
{
    /// <summary>
    /// F6：系统面板（R1036）。
    ///
    /// 玩家此前能翻到五本账（流水/三志/日记/纪事/手记），但**没有一处能看清「它是谁」**：
    /// 这一局绑的是哪个系统、什么编号第几代、脾气如何、陪了你几天、替你记了多少笔。
    /// 这一层就是那张「宿主证」——翻开它，对面那个东西第一次有了名字和脸。
    ///
    /// 排版在 <see cref="GuSysPanelView"/>（纯 C#，可探针），这里只管控件、按键与开关。
    /// </summary>
    public partial class GuSysPanel : CanvasLayer
    {
        public static GuSysPanel? Instance;

        private ColorRect _dim = null!;
        private VBoxContainer _body = null!;
        private SysPanelData? _data;
        private GuSysIdentity? _id;
        private int _salt;

        public bool IsOpen => Visible;

        public override void _Ready()
        {
            Instance = this;
            Layer = 165;
            Visible = false;
            ProcessMode = ProcessModeEnum.Always;

            _dim = new ColorRect { Color = new Color(0.015f, 0.015f, 0.025f, 0.90f) };
            _dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _dim.MouseFilter = Control.MouseFilterEnum.Stop;
            AddChild(_dim);

            var panel = new PanelContainer();
            panel.AnchorLeft = 0.18f; panel.AnchorRight = 0.82f;
            panel.AnchorTop = 0.08f; panel.AnchorBottom = 0.92f;
            var st = new StyleBoxFlat
            {
                BgColor = new Color(0.045f, 0.042f, 0.05f, 0.978f),
                BorderColor = new Color("C9B06A"),
                ContentMarginLeft = 34, ContentMarginRight = 34,
                ContentMarginTop = 18, ContentMarginBottom = 14,
            };
            st.SetBorderWidthAll(1);
            st.SetCornerRadiusAll(3);
            panel.AddThemeStyleboxOverride("panel", st);
            AddChild(panel);

            _body = new VBoxContainer();
            _body.AddThemeConstantOverride("separation", 6);
            panel.AddChild(_body);
        }

        public override void _ExitTree()
        {
            if (Instance == this) Instance = null;
        }

        public void Open(SysPanelData d, GuSysIdentity? id)
        {
            _data = d; _id = id; _salt = 0;
            Render();
            Visible = true;
        }

        public void Refresh(SysPanelData d, GuSysIdentity? id)
        {
            _data = d; _id = id;
            if (Visible) Render();
        }

        public void Close() => Visible = false;

        /// <summary>R：换一句它的话。盐一加，同一个人说不同的话——这是「活人」和「录音」的区别。</summary>
        public void RerollTagline()
        {
            if (_data is null) return;
            _salt++;
            if (_id is not null) _data.Tagline = _id.Tagline(_salt);
            Render();
        }

        private void Render()
        {
            foreach (var c in _body.GetChildren()) c.QueueFree();
            if (_data is null) return;

            foreach (var row in GuSysPanelView.Render(_data))
            {
                if (row.Divider)
                {
                    var sep = new HSeparator();
                    _body.AddChild(sep);
                    continue;
                }
                var l = new Label
                {
                    Text = row.Text,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    HorizontalAlignment = row.Center ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                };
                l.AddThemeColorOverride("font_color", new Color(row.Color));
                l.AddThemeFontSizeOverride("font_size", row.Size);
                _body.AddChild(l);
            }
        }

        public override void _Input(InputEvent e)
        {
            if (!Visible) return;
            if (e.IsActionPressed("ui_cancel")) { Close(); GetViewport().SetInputAsHandled(); return; }
            if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.R)
            {
                RerollTagline();
                GetViewport().SetInputAsHandled();
            }
        }
    }
}
