using System;
using System.Collections.Generic;
using Godot;
using GuWheelMod.TianJi;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>
    /// 穿越仪式：开新档时黑屏 →「叮——」→ 恭喜宿主穿越蛊界 → 绑定进度 → 报名字 → 新手礼包 → 顶栏徽标常驻。
    ///
    /// 台词全部来自 gu_system_voice.json 的 intro（脚本结构由 GuCrossingScript 决定），
    /// 这里只按拍子播。玩家按 Esc / 空格可跳过中间叙述，但**必须报名字**才往下走 ——
    /// 名字是玩家跟这个系统之间唯一一份自己签的字。
    /// </summary>
    public partial class GuCrossingRitual : CanvasLayer
    {
        public static GuCrossingRitual? Instance;

        public bool Running { get; private set; }
        public string HostName { get; private set; } = GuCrossingScript.FallbackHost;
        public int BeatIndex { get; private set; }

        private ColorRect _black = null!;
        private Label _big = null!;
        private Label _body = null!;
        private Label _progress = null!;
        private Label _gift = null!;
        private Label _badge = null!;
        private LineEdit _nameEdit = null!;
        private Button _confirm = null!;

        private List<CrossingBeat> _beats = new();
        private float _timer;
        private bool _waitingInput;
        private bool _named;          // R1085：本场已经报过名字 = 仪式不许再回到报名拍
        private int _beatStartChars = -1;
        private GuNarrator? _narrator;
        private GuSysDirector? _director;

        public override void _Ready()
        {
            Instance = this;
            Layer = 150;
            Visible = false;

            _black = new ColorRect { Color = new Color(0, 0, 0, 1) };
            _black.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _black.MouseFilter = Control.MouseFilterEnum.Stop;
            AddChild(_black);

            _big = MakeLabel(64, "D8E6F0");
            _big.AnchorLeft = 0f; _big.AnchorRight = 1f;
            _big.AnchorTop = 0.30f; _big.AnchorBottom = 0.30f;
            _big.HorizontalAlignment = HorizontalAlignment.Center;
            AddChild(_big);

            _body = MakeLabel(22, "C8D2DA");
            _body.AnchorLeft = 0.12f; _body.AnchorRight = 0.88f;
            _body.AnchorTop = 0.46f; _body.AnchorBottom = 0.46f;
            _body.HorizontalAlignment = HorizontalAlignment.Center;
            _body.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            AddChild(_body);

            _progress = MakeLabel(15, "6F7C86");
            _progress.AnchorLeft = 0f; _progress.AnchorRight = 1f;
            _progress.AnchorTop = 0.60f; _progress.AnchorBottom = 0.60f;
            _progress.HorizontalAlignment = HorizontalAlignment.Center;
            AddChild(_progress);

            _gift = MakeLabel(30, "E8C86A");
            _gift.AnchorLeft = 0f; _gift.AnchorRight = 1f;
            _gift.AnchorTop = 0.64f; _gift.AnchorBottom = 0.64f;
            _gift.HorizontalAlignment = HorizontalAlignment.Center;
            _gift.Visible = false;
            AddChild(_gift);

            _nameEdit = new LineEdit
            {
                PlaceholderText = "填个名字，我记下来",
                MaxLength = 12,
                Alignment = HorizontalAlignment.Center,
            };
            _nameEdit.AnchorLeft = 0.35f; _nameEdit.AnchorRight = 0.65f;
            _nameEdit.AnchorTop = 0.52f; _nameEdit.AnchorBottom = 0.52f;
            _nameEdit.OffsetTop = 0f; _nameEdit.OffsetBottom = 44f;
            _nameEdit.Visible = false;
            _nameEdit.TextSubmitted += _ => ConfirmName();
            AddChild(_nameEdit);

            _confirm = new Button { Text = "签下这个名字" };
            _confirm.AnchorLeft = 0.44f; _confirm.AnchorRight = 0.56f;
            _confirm.AnchorTop = 0.58f; _confirm.AnchorBottom = 0.58f;
            _confirm.OffsetTop = 0f; _confirm.OffsetBottom = 40f;
            _confirm.Visible = false;
            _confirm.Pressed += ConfirmName;
            AddChild(_confirm);

            _badge = MakeLabel(15, "D8E6F0");
            _badge.AnchorLeft = 0.985f; _badge.AnchorRight = 0.985f;
            _badge.AnchorTop = 0.012f; _badge.AnchorBottom = 0.012f;
            _badge.HorizontalAlignment = HorizontalAlignment.Right;
            _badge.Visible = false;
            AddChild(_badge);
        }

        private static Label MakeLabel(int size, string hex)
        {
            var l = new Label();
            l.AddThemeColorOverride("font_color", new Color(hex));
            l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.9f));
            l.AddThemeConstantOverride("shadow_offset_x", 2);
            l.AddThemeConstantOverride("shadow_offset_y", 2);
            l.AddThemeFontSizeOverride("font_size", size);
            return l;
        }

        public override void _ExitTree()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>开始仪式。intro 直接喂 GuVoice.Intro()。</summary>
        public void Begin(GuNarrator narrator, GuSysDirector director)
        {
            _narrator = narrator;
            _director = director;

            var intro = new List<(string, string, string)>();
            foreach (var s in narrator.Voice.Intro()) intro.Add((s.Zh, s.En, s.Effect));

            _beats = GuCrossingScript.Build(intro);
            BeatIndex = 0;
            _timer = 0f;
            _waitingInput = false;
            _named = false;
            _beatStartChars = -1;
            // R1085：上一场 Finish() 把 _black 藏了、modulate 淡到 0；重开一局必须把它立回来，
            //   否则第二次穿越没有黑幕（玩家在主菜单亮画面上看仪式）。
            _black.Visible = true;
            _black.Modulate = new Color(1, 1, 1, 1);
            _badge.Visible = false;
            Visible = true;
            Running = true;
            _black.Color = new Color(0, 0, 0, 1);
            // R1085b 打点：开场这一行和 Finish() 的「仪式收尾」配成一对，
            //   日志里只有开场没有收尾 = 卡在中间某一拍（末拍/Hold/输入三处之一）。
            // R1085b 打点：每拍一行。日志里最后一行是哪种 kind，就是卡在哪一拍。
            Godot.GD.Print("[天机] 仪式 " + (BeatIndex + 1) + "/" + _beats.Count + " 拍 " + Cur.Kind);
            PlayBeat();
        }

        private CrossingBeat? Cur => BeatIndex >= 0 && BeatIndex < _beats.Count ? _beats[BeatIndex] : null;

        private void PlayBeat()
        {
            var b = Cur;
            if (b is null) { Finish(); return; }

            _nameEdit.Visible = false;
            _confirm.Visible = false;
            _gift.Visible = false;
            _timer = 0f;
            _beatStartChars = -1;

            switch (b.Kind)
            {
                case "black":
                    _big.Text = "";
                    _body.Text = "";
                    _progress.Text = "";
                    break;

                case "ding":
                    _big.Text = b.Zh;
                    _body.Text = "";
                    _progress.Text = GuCrossingScript.ProgressLine(BeatIndex, _beats.Count);
                    // 叮那一下带一点放大：先小后大再落定
                    _big.Scale = new Vector2(0.86f, 0.86f);
                    var tw = CreateTween();
                    tw.TweenProperty(_big, "scale", Vector2.One, 0.28f)
                      .SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
                    break;

                case "input":
                    _big.Text = "";
                    _body.Text = b.Zh;
                    _progress.Text = GuCrossingScript.ProgressLine(BeatIndex, _beats.Count);
                    _nameEdit.Visible = true;
                    _confirm.Visible = true;
                    _waitingInput = true;
                    _nameEdit.GrabFocus();
                    break;

                case "gift":
                    _body.Text = b.Zh;
                    _gift.Text = "+1 道痕";
                    _gift.Visible = true;
                    _gift.Modulate = new Color(1, 1, 1, 0);
                    var tw2 = CreateTween();
                    tw2.TweenProperty(_gift, "modulate:a", 1.0f, 0.25f);
                    tw2.TweenProperty(_gift, "position:y", _gift.Position.Y - 28f, 1.4f);
                    break;

                case "badge":
                    _big.Text = "";
                    _body.Text = "";
                    _progress.Text = "";
                    // R1036：顶栏常驻的那一行，从此写的是**这一局这个系统自己的名字**，
                    //   不再是模组名「万象」。太长（带抬头的第四形态 10 字）退到短名，
                    //   顶栏挤破了比少两个字难看。
                    string badgeName = GuSysIdentity.Current is { } sid
                        ? sid.ShortName
                        : (_narrator?.Voice.Table.PersonaZh ?? "万象");
                    _badge.Text = badgeName + " · 已绑定 " + HostName;
                    _badge.Visible = true;
                    // ★R1085 修（2026-12-27「翻来覆去签下自己的名字」）：
                    //   badge 是最后一拍、Hold=0，_Process 只在 Hold>0 时推进 ⇒ 这一拍永远停住，
                    //   Running 一直是 true ⇒ _Input 继续吃下所有左键，而 _Input 的跳转又会
                    //   把 BeatIndex 扔回 input 拍（SkipTo）⇒ 玩家每点一下就被押回去重新报名。
                    //   最后一拍必须当场收尾：Finish() 里才把 Running=false、黑幕淡出、把屏幕还给玩家。
                    Finish();
                    return;

                default:
                    _big.Text = "";
                    _body.Text = b.Zh;
                    _progress.Text = GuCrossingScript.ProgressLine(BeatIndex, _beats.Count);
                    break;
            }
        }

        private void ConfirmName()
        {
            HostName = GuCrossingScript.NormalizeHost(_nameEdit.Text);
            _nameEdit.Visible = false;
            _confirm.Visible = false;
            _waitingInput = false;
            _named = true;   // R1085：签过字了，之后任何点击都只往前走

            if (_narrator is not null && !_narrator.Bound)
                _narrator.BindHost(HostName, out _);
            _director?.Bind(HostName);

            Ok();
        }

        private void Ok()
        {
            BeatIndex++;
            PlayBeat();
        }

        public override void _Process(double delta)
        {
            if (!Running || _waitingInput) return;
            var b = Cur;
            if (b is null) { Finish(); return; }

            float dt = (float)delta;
            _timer += dt;

            // 正文打字机
            if (b.Kind is "line" or "gift" && _body.Text.Length > 0)
            {
                int want = (int)(_timer / 0.022f);
                if (want > _body.Text.Length) want = _body.Text.Length;
                if (want != _beatStartChars) { _beatStartChars = want; _body.VisibleCharacters = want; }
            }

            // 黑幕淡出
            if (b.Kind == "black" && _timer > 0.05f)
            {
                float a = Math.Max(0f, 1f - (_timer - 0.05f) / 0.4f);
                _black.Color = new Color(0, 0, 0, a);
            }

            if (b.Hold > 0f && _timer >= b.Hold)
            {
                if (b.Kind == "gift") { /* 礼包停满再往下 */ }
                Ok();
            }
        }

        public override void _Input(InputEvent e)
        {
            if (!Running) return;
            bool skip = e.IsActionPressed("ui_cancel") || e.IsActionPressed("ui_accept")
                        || (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left);
            if (!skip || _waitingInput) return;

            // ★R1085 修：跳过只许往前，绝不许往回。
            //   旧逻辑无条件 BeatIndex = SkipTo(_beats)（SkipTo 永远返回 input 拍的下标），
            //   于是玩家在「报完名字之后」随便点一下，就被拖回报名那一步——
            //   日志实证：一局里 sys.bind 触发 11 次、绑名只成功 1 次，玩家一直在重签。
            //   报过名字（_named）以后，再点 = 直接收尾，不再回头。
            int target = _named ? _beats.Count - 1 : GuCrossingScript.SkipTo(_beats);
            if (target <= BeatIndex) target = Math.Min(BeatIndex + 1, _beats.Count - 1);
            BeatIndex = target;
            PlayBeat();
            GetViewport().SetInputAsHandled();
        }

        private void Finish()
        {
            Running = false;
            // ★R1085：演出收尾必打点。耗时仪器（启动分段/长帧守望）只量慢不量通，
            //   这一行才是「仪式走完没走完」的唯一断言锚点——上一版就是没这行，卡了 40+ 轮没人发现。
            GD.Print("[天机] 仪式收尾：黑幕撤场，交还玩家（宿主=" + HostName + "）");
            var tw = CreateTween();
            tw.TweenProperty(_black, "modulate:a", 0.0f, 0.5f);
            tw.Finished += () =>
            {
                _black.Visible = false;
                _big.Text = "";
                _body.Text = "";
                _progress.Text = "";
                _gift.Visible = false;
                _badge.Visible = true;
                // R1085：收尾这一行也写「这一局这个系统自己的名字」，别再退回模组名「万象」。
                _badge.Text = (GuSysIdentity.Current?.ShortName
                               ?? _narrator?.Voice.Table.PersonaZh ?? "万象") + " · 已绑定 " + HostName;
                Visible = false;
            };
        }

        /// <summary>顶栏徽标每帧对一下余额，玩家抬头就知道「它」还在。</summary>
        public void RefreshBadge(string host, int balance, int lit, int total)
        {
            _badge.Text = string.Format("{0} · {1} 道痕 · 蛊纹 {2}/{3}", host, balance, lit, total);
            _badge.Visible = true;
        }
    }
}
