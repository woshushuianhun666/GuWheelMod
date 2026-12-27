using System;
using System.Collections.Generic;
using Godot;
using GuWheelMod.TianJi;
using GuTianJi.Route;

namespace GuWheelMod.GuSystem.Ui
{
    /// <summary>
    /// 气泡层：系统在这局游戏里的「嘴」。
    ///
    /// 它只做三件事：把 GuBubblePlan 算好的位置照着摆、按 TypeSeconds 一个字一个字吐、
    /// 到点自己消失。所有判断（放哪、什么颜色、留多久、要不要挤掉旧的）都在纯 C# 里，
    /// 这样没有游戏也能测。
    ///
    /// 层级 128：高于战斗 UI，低于全屏面板（面板用 160）。
    /// </summary>
    public partial class GuBubbleLayer : CanvasLayer
    {
        public static GuBubbleLayer? Instance;

        /// <summary>玩家在设置里把系统关了，或者战斗中锁屏时置 true —— 一条都不刷。</summary>
        public bool SilentMode;

        /// <summary>当前是否在战斗：战斗中气泡锁右上，避开手牌。</summary>
        public bool InCombat;

        private sealed class Bubble
        {
            public PanelContainer Root = null!;
            public Label Text = null!;
            public BubbleSpec Spec = null!;
            public float Age;
            public int Shown = -1;
            public bool FadingOut;
            public bool Dead;
        }

        private readonly List<Bubble> _live = new();
        private Control _root = null!;

        /// <summary>
        /// R1011 播报台：所有「想说的话」先排队，一次只放一句出来。
        /// 没有它的时候，一仗打完那一帧会同时冒出战报 / 手记末句 / 奖励选择三条，
        /// 三行一起打字，玩家读到的是噪声——系统的「有人在旁边说话」的味道全没了。
        /// </summary>
        public readonly GuSayQueue Queue = new();

        public int LiveCount => _live.Count;
        public int TotalSaid { get; private set; }

        public override void _Ready()
        {
            Instance = this;
            Layer = 128;

            _root = new Control
            {
                Name = "GuBubbleRoot",
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            AddChild(_root);
        }

        public override void _ExitTree()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// 唯一入口：说一句**已经填好参数**的文本。
        ///
        /// 为什么不收 SayReq：SayReq 只带类别和裸参数，气泡层要是自己拼，
        /// 就会拼出「结算：初次见血 道痕」这种半截话。文本必须由 GuVoice.Say（它负责
        /// 选句 + Fill + 压双空格）生成，主树照下面这行接：
        ///     var text = narrator.Speak(req.Category, req.Args);
        ///     if (text.Length > 0) GuBubbleLayer.Instance?.SayText(req.Category, text, req.Priority);
        /// </summary>
        public void SayText(string category, string text, int priority = 40)
        {
            if (SilentMode) return;
            Queue.Enqueue(category, text, priority, InCombat);
        }

        /// <summary>
        /// 绕过队列，立刻摆到屏幕上。只给「不能等」的几句用：
        /// 穿越那一声「叮」、死讯、以及系统自己念手记末句这种一拍都不能慢的。
        /// 平常一律走 <see cref="SayText"/>，否则四路一起抢屏就是 R1011 要治的病。
        /// </summary>
        public void SayNow(string category, string text, int priority = 40)
        {
            if (SilentMode || string.IsNullOrWhiteSpace(text)) return;

            // 满了就按优先级决定挤不挤
            if (_live.Count >= GuBubblePlan.MaxLive)
            {
                var specs = new List<BubbleSpec>(_live.Count);
                foreach (var b in _live) specs.Add(b.Spec);
                int kick = GuBubblePlan.ShouldPreempt(priority, specs);
                if (kick < 0) return;
                Kill(_live[kick]);
            }

            float h = _root.Size.Y > 1 ? _root.Size.Y : 1080f;
            var spec = GuBubblePlan.Place(category, text, priority, InCombat, _live.Count, h);
            Spawn(spec);

            // 实机证据：日志里能查到「这一句真的上屏了」，不必靠截图判断。
            try
            {
                GD.Print(string.Format("[天机] 播报 {0} ·{1}· {2}", spec.Slot, category, text));
            }
            catch { }
        }

        private void Spawn(BubbleSpec spec)
        {
            var box = new PanelContainer
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                CustomMinimumSize = new Vector2(spec.FontSize >= 24 ? 460 : 380, 0),
            };

            var style = new StyleBoxFlat
            {
                BgColor = new Color(0.04f, 0.05f, 0.07f, 0.82f),
                BorderColor = new Color(spec.ColorHex),
                ContentMarginLeft = 14,
                ContentMarginRight = 14,
                ContentMarginTop = 8,
                ContentMarginBottom = 8,
            };
            style.SetBorderWidthAll(1);
            style.SetCornerRadiusAll(4);
            box.AddThemeStyleboxOverride("panel", style);

            var lbl = new Label
            {
                Text = spec.Text,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                VerticalAlignment = VerticalAlignment.Top,
                VisibleCharacters = 0,
            };
            lbl.AddThemeColorOverride("font_color", new Color(spec.ColorHex));
            lbl.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.85f));
            lbl.AddThemeConstantOverride("shadow_offset_x", 1);
            lbl.AddThemeConstantOverride("shadow_offset_y", 1);
            lbl.AddThemeFontSizeOverride("font_size", spec.FontSize);
            box.AddChild(lbl);

            // 锚点定位：左上角落在 (AnchorX, AnchorY)，宽度由 CustomMinimumSize 撑
            box.AnchorLeft = spec.AnchorX;
            box.AnchorRight = spec.AnchorX;
            box.AnchorTop = spec.AnchorY;
            box.AnchorBottom = spec.AnchorY;
            box.OffsetLeft = 0;
            box.OffsetRight = 0;
            box.OffsetTop = 0;
            box.OffsetBottom = 0;
            box.Modulate = new Color(1, 1, 1, 0);

            _root.AddChild(box);

            var tw = CreateTween();
            tw.TweenProperty(box, "modulate:a", 1.0f, spec.FadeIn);

            _live.Add(new Bubble { Root = box, Text = lbl, Spec = spec });
            TotalSaid++;
        }

        public override void _Process(double delta)
        {
            float dt = (float)delta;

            // R1011：播报台先放一句出来（一次只一句），再走正常的打字与淡出。
            try
            {
                var say = Queue.Pump(dt);
                if (say is not null) SayNow(say.Category, say.Text, say.Priority);
            }
            catch { }

            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var b = _live[i];
                if (b.Dead) { _live.RemoveAt(i); continue; }

                b.Age += dt;

                // 打字机
                int want = b.Spec.Text.Length;
                if (b.Spec.TypeSeconds > 0f)
                {
                    int show = (int)(b.Age / b.Spec.TypeSeconds);
                    if (show > want) show = want;
                    if (show != b.Shown) { b.Shown = show; b.Text.VisibleCharacters = show; }
                }
                else if (b.Shown < 0)
                {
                    b.Shown = want;
                    b.Text.VisibleCharacters = want;
                }

                float typed = b.Spec.TypeSeconds * want;
                if (!b.FadingOut && b.Age >= typed + b.Spec.Hold)
                {
                    b.FadingOut = true;
                    var tw = CreateTween();
                    tw.TweenProperty(b.Root, "modulate:a", 0.0f, b.Spec.FadeOut);
                    tw.Finished += () => Kill(b);
                }
            }
        }

        private void Kill(Bubble b)
        {
            if (b.Dead) return;
            b.Dead = true;
            if (IsInstanceValid(b.Root)) b.Root.QueueFree();
        }

        /// <summary>进战斗：锁右上并清掉已经排着的旁白，别挡牌。</summary>
        public void EnterCombat()
        {
            InCombat = true;
            for (int i = _live.Count - 1; i >= 0; i--)
                if (_live[i].Spec.Priority < 70) Kill(_live[i]);
            Queue.DropBelow(GuSayQueue.UrgentPrio);
        }

        public void LeaveCombat() => InCombat = false;

        /// <summary>一次性全部收起（死亡结算、切幕、开面板时用）。</summary>
        public void ClearAll()
        {
            for (int i = _live.Count - 1; i >= 0; i--) Kill(_live[i]);
            Queue.Clear();
        }
    }
}
