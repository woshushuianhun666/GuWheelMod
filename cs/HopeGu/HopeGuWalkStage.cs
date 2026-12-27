// HopeGuWalkStage.cs —— 希望蛊开窍演出：走花海 → 光团炸开 → 空窍初生 → 元海注水
//
// 复刻自《蛊界永生》v0.4.14 的 src/ui/components/kaiqiao_stage.gd（原始 1151 行 GDScript）。
// 原作用 webp 素材（cave / water / walker / flower_1..6）；本实现改为纯程序化绘制，
// 不依赖任何外部贴图，方便直接塞进 STS2 模组里跑。
//
// 演出语法（保持原作的三个“层”）：
//   1) 本体层（普通混合）：洞窟、地面、河流、花、人影、涟漪
//   2) 加色层（Add 混合）：希望蛊光点 + 拖尾 + 丹田光团；不用 Add 就出不来“光”
//   3) 顶层（无混合）：炸开白闪、射线、压暗、空窍圆与元海水面
//
// 依赖：Godot 4.x（C#）；不使用 Unity / BepInEx。
// 说明：本文件按 Godot 4 API 编写，但当前 Linux 云主机没有 dotnet SDK，**未编译验证**。

using System;
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar
{
    public partial class HopeGuWalkStage : Control
    {
        // ===== 对外信号 =====
        [Signal] public delegate void StepTakenEventHandler(int n);
        [Signal] public delegate void BurstStartedEventHandler();
        [Signal] public delegate void RevealedEventHandler();
        // v2：走到咬牙节点，演出暂停等人做决定
        [Signal] public delegate void NodeReachedEventHandler(int nodeIndex, int step);

        // ===== 配色（照抄原作常量，保证水墨青绿的同一口气）=====
        private static readonly Color SkyTop = new("081C1F");
        private static readonly Color SkyMid = new("17393A");
        private static readonly Color SkyLow = new("2B5149");
        private static readonly Color[] Rocks = { new("163637"), new("1B3F3B"), new("21463F") };
        private static readonly Color Stalac = new("071819");
        private static readonly Color[] Ground = { new("24483F"), new("143330"), new("081C1E") };
        private static readonly Color[] Water = { new("A6D0B8"), new("5F927F"), new("2B5C55"), new("0C2829") };
        private static readonly Color ShoreDark = new(0.024f, 0.086f, 0.09f, 0.38f);
        private static readonly Color ShoreDark2 = new(0.024f, 0.086f, 0.09f, 0.22f);
        private static readonly Color MidLight = new(0.67f, 0.84f, 0.75f, 0.07f);
        private static readonly Color WetEdge = new(0.016f, 0.063f, 0.063f, 0.22f);
        private static readonly Color Glint = new("CEECD8");
        private static readonly Color SpringGlint = new("F4F6DA");
        private static readonly Color Foam = new("C4E6CE");
        private static readonly Color StoneTop = new("3A5A50");
        private static readonly Color StoneLow = new("122A28");
        private static readonly Color Leaf = new(0.2f, 0.43f, 0.38f);
        private static readonly Color Stem = new("96D6BA");
        private static readonly Color PetalBlue = new("A9B9EE");
        private static readonly Color PetalPink = new("E6B8D6");
        private static readonly Color CMote = new("E8ECAA");   // 希望蛊本体色（米黄）
        private static readonly Color CSpring = new("ECF6E2");
        private static readonly Color CSage = new("96C4A8");
        private static readonly Color CPearl = new("EEECFF");
        private static readonly Color CWarm = new("F6E2A0");
        private static readonly Color CGold = new("F6CF6A");
        private static readonly Color CMist = new("78A091");
        private static readonly Color CShaft = new("D2ECD6");
        private static readonly Color Trail = new("D6EAA6");
        private static readonly Color BodyEdge = new(0.7f, 0.86f, 0.77f, 0.14f);
        private static readonly Color BodyHalo = new(0.59f, 0.77f, 0.66f, 0.06f);
        private static readonly Color HeadCol = new(0.027f, 0.078f, 0.086f, 0.55f);
        private static readonly Color Reflect = new(0.024f, 0.078f, 0.086f, 0.12f);
        private static readonly Color Rim = new(0.745f, 0.886f, 0.808f);
        private static readonly Color Ripple = new("C4E6C8");
        private static readonly Color Fog = new("0B2529");
        private static readonly Color Vignette = new(0.016f, 0.055f, 0.063f);
        private static readonly Color ApDeep = new("0F2B2F");
        private static readonly Color ApInner = new("24504A");
        private static readonly Color[] ApSea = { new("9CCEB0"), new("68AE8C"), new("205947") };
        private static readonly Color ApWave = new(0.87f, 0.93f, 0.69f, 0.6f);
        private static readonly Color ApRim = new("D8D3A3");
        private static readonly Color ApRing = new(0.44f, 0.59f, 0.48f, 0.45f);
        private static readonly Color ApLabel = new(0.91f, 0.95f, 0.86f, 0.75f);
        private static readonly Color Flash = new("F6FAEC");
        private static readonly Color DimCol = new("091E21");
        private static readonly Color[] Rays = { new("D9E7C7"), new("E6EED2"), new("F3E3A8"), new("F6CF6A") };

        // ===== 时间轴（秒，照抄原作）=====
        private const float StepStart = 0.36f;   // 第一步的节奏
        private const float StepEnd = 0.66f;     // 第 45 步之后的节奏（越走越慢）
        private const float MoteDur = 2.4f;      // 光点飞行时长
        private const float Flow = 0.9f;         // 水纹流速
        private const float TSw = 0.7f;          // 0.00~0.70 光团膨胀、镜头震
        private const float TFlash = 0.78f;      // 0.78 白闪峰值
        private const float TFlashEnd = 1.9f;    // 1.90 白闪散尽
        private const float TAp = 1.35f;         // 1.35 压暗 + 空窍浮现
        private const float TApGrow = 0.85f;     // 空窍放大时长
        private const float TFill = 2.0f;        // 2.00 开始注元海
        private const float TFillLen = 1.5f;     // 注水 1.5 秒
        private const float TResult = 3.7f;      // 3.70 出结果

        // ===== 透视参数 =====
        private const float RefW = 380f;
        private const float CamBack = 3f;
        private const float Hor = 0.3f;
        private const float WaterY = 0.8f;
        private const float Far = 64f;
        private const float FlowerFar = 40f;
        private const float FlowerDz = 0.42f;

        private static readonly string[] GradeNames = { "丁", "丙", "乙", "甲" };

        // ===== 运行状态 =====
        public enum StagePhase { Walk, Reveal, Done }

        public int Fen { get; private set; } = 44;
        public int Burst { get; private set; } = 22;   // 需要走到的步数
        public int GradeIndex { get; private set; } = 1;
        public StagePhase Phase { get; private set; } = StagePhase.Walk;
        /// <summary>转盘七档资质原文（结果页直显，不折甲乙丙丁）。</summary>
        public string AptLabel { get; private set; } = "";

        // v2：咬牙
        public int Stacks { get; private set; }              // 反噬层数 = 咬牙次数
        public bool PausedAtNode { get; private set; }        // 是否停在节点等玩家决定
        public int PendingNodeIndex { get; private set; } = -1;
        private readonly bool[] _nodeDone = new bool[HopeGuRite.NodeSteps.Length];

        public float WalkSpeed { get; set; } = 1f;
        public float Walk { get; private set; }          // 当前步数（浮点，便于插值）
        public int Target { get; private set; }          // 已经点出来的目标步数
        public int Absorbed { get; private set; }        // 已被吸收的希望蛊数量
        public float RevealTime { get; private set; }    // 进入 reveal 后的计时

        private float _t;          // 全局时间
        private float _pulse;      // 吸收一个光点时的脉冲
        private float _shake;      // 镜头震动强度
        private float _wake;       // 走动时水面余波
        private float _lastRipple;
        private float _camX;
        private Vector2 _shakeOffset;

        private readonly List<Mote> _motes = new();
        private readonly List<(float T0, float Side)> _ripples = new();

        // 投影缓存
        private float _w = 380f, _h = 400f, _yh, _f, _g, _camZ, _relNear, _k = 0.3f;

        private struct Mote
        {
            public float Xw, Z, H, Side, T0, Dur;
        }

        // 三个绘制层
        private AddLayer _add;
        private TopLayer _top;
        private GradientTexture2D _glowTex;
        private GradientTexture2D _vigTex;

        public float BallRadius => ComputeBallRadius();

        public override void _Ready()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            ClipContents = true;

            _glowTex = MakeRadial(new[] { 0f, 0.22f, 0.55f, 1f }, new[] { 1f, 0.6f, 0.16f, 0f });
            _vigTex = MakeRadial(new[] { 0f, 0.42f, 1f }, new[] { 0f, 0f, 1f });

            _add = new AddLayer { OwnerStage = this, MouseFilter = MouseFilterEnum.Ignore };
            SetFullRect(_add);
            AddChild(_add);

            _top = new TopLayer { OwnerStage = this, MouseFilter = MouseFilterEnum.Ignore };
            SetFullRect(_top);
            AddChild(_top);

            _camX = MidCurve(0f);
        }

        private static void SetFullRect(Control c)
        {
            c.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        private static GradientTexture2D MakeRadial(float[] offsets, float[] alphas)
        {
            var g = new Gradient();
            g.Offsets = offsets;
            var cols = new Color[alphas.Length];
            for (int i = 0; i < alphas.Length; i++) cols[i] = new Color(1, 1, 1, alphas[i]);
            g.Colors = cols;
            return new GradientTexture2D
            {
                Gradient = g,
                Fill = GradientTexture2D.FillEnum.Radial,
                FillFrom = new Vector2(0.5f, 0.5f),
                FillTo = new Vector2(1f, 0.5f),
                Width = 128,
                Height = 128,
            };
        }

        // ================= 对外控制 =================

        /// <summary>设置隐藏资质，派生步数与档位。面板在开演前调用一次。</summary>
        public void Setup(int fen) => Setup("", fen);

        /// <summary>带七档资质原文的开演入口：AptLabel 供结果页直显，内部强度仍由 fen 折算。</summary>
        public void Setup(string aptLabel, int fen)
        {
            AptLabel = aptLabel ?? "";
            Fen = Mathf.Clamp(fen, HopeGuRite.MinFen, HopeGuRite.MaxFen);
            Burst = HopeGuRite.BurstSteps(Fen);
            GD.Print($"[开窍] Setup apt={AptLabel} fen={Fen} burst={Burst}");
            GradeIndex = Math.Max(0, Array.IndexOf(GradeNames, HopeGuRite.GradeOf(Fen)));
            Walk = 0f;
            Target = 0;
            Absorbed = 0;
            Phase = StagePhase.Walk;
            RevealTime = 0f;
            Stacks = 0;
            PausedAtNode = false;
            PendingNodeIndex = -1;
            Array.Clear(_nodeDone, 0, _nodeDone.Length);
            _motes.Clear();
            _ripples.Clear();
            _camX = MidCurve(0f);
            QueueRedraw();
            _add?.QueueRedraw();
            _top?.QueueRedraw();
        }

        /// <summary>往前迈一步（“按住前行”每跳一次调用一次）。停节点时无效。</summary>
        public void StepForward()
        {
            if (Phase != StagePhase.Walk || PausedAtNode) return;
            if (Target < Burst) Target++;
        }

        /// <summary>
        /// v2 咬牙：元海 +gain，反噬 +1，终点随之后移。
        /// 演出继续走，走到新的节点/终点再说。
        /// </summary>
        public void PushAtNode(int gain)
        {
            if (!PausedAtNode) return;
            Stacks++;
            Fen = HopeGuRite.PushFen(Fen, gain);
            Burst = HopeGuRite.BurstSteps(Fen);
            GradeIndex = Math.Max(0, Array.IndexOf(GradeNames, HopeGuRite.GradeOf(Fen)));
            _shake = Mathf.Max(_shake, 0.35f);   // 咬牙的那一下要“疼”，给一次短震
            _pulse = 1f;
            ResumeInternal();
        }

        /// <summary>v2 稳住：不咬牙，直接继续走（若已是最后一步则转入开窍）。</summary>
        public void ResumeAfterNode()
        {
            if (!PausedAtNode) return;
            ResumeInternal();
        }

        private void ResumeInternal()
        {
            PausedAtNode = false;
            PendingNodeIndex = -1;
            if (Walk >= Burst) EnterReveal();
            EmitSignal(SignalName.StepTaken, (int)Mathf.Floor(Walk)); // 让面板重绘按钮状态
            QueueRedraw();
            _add?.QueueRedraw();
            _top?.QueueRedraw();
        }

        private void EnterReveal()
        {
            if (Phase == StagePhase.Reveal || Phase == StagePhase.Done) return;
            Phase = StagePhase.Reveal;
            RevealTime = 0f;
            EmitSignal(SignalName.BurstStarted);
        }

        /// <summary>补丁：原版 JumpToEnd 跳过时也要把节点判完，否则会卡在节点。</summary>
        private void MarkAllNodesDone()
        {
            for (int i = 0; i < _nodeDone.Length; i++) _nodeDone[i] = true;
            PausedAtNode = false;
            PendingNodeIndex = -1;
        }

        private int NodeIndexAt(int n)
        {
            for (int i = 0; i < HopeGuRite.NodeSteps.Length; i++)
                if (HopeGuRite.NodeSteps[i] == n && !_nodeDone[i]) return i;
            return -1;
        }

        /// <summary>跳到演出末尾（对应原作的“跳过演出”）。</summary>
        public void SkipToEnd()
        {
            MarkAllNodesDone();
            Target = Burst;
            Walk = Burst;
            Absorbed = Math.Max(Absorbed, Burst * (2 + GradeIndex));
            _motes.Clear();
            _camX = MidCurve(Walk);
            var was = Phase;
            Phase = StagePhase.Done;
            RevealTime = TResult;
            if (was == StagePhase.Walk) EmitSignal(SignalName.BurstStarted);
            EmitSignal(SignalName.Revealed);
            QueueRedraw();
            _add?.QueueRedraw();
            _top?.QueueRedraw();
        }

        // ================= 每帧 =================

        public override void _Process(double delta)
        {
            float dt = Mathf.Min((float)delta, 0.05f);
            _t += dt;
            _pulse = Mathf.Max(0f, _pulse - dt * 2.2f);
            _shake = Mathf.Max(0f, _shake - dt * 2.5f);
            _camX += (MidCurve(Walk) - _camX) * Mathf.Min(1f, dt * 1.2f);

            // 走步：越走越慢（原作按 walk/45 插值 0.36→0.66 秒一步）
            if (Phase == StagePhase.Walk && Walk < Target)
            {
                int before = (int)Mathf.Floor(Walk + 1e-6f);
                float perStep = StepStart + (StepEnd - StepStart) * Mathf.Clamp(Walk / 45f, 0f, 1f);
                Walk = Mathf.Min(Target, Walk + dt * WalkSpeed / perStep);
                int after = (int)Mathf.Floor(Walk + 1e-6f);
                for (int n = before + 1; n <= after; n++)
                {
                    OnStep(n);
                    if (Phase != StagePhase.Walk) break;
                }
            }

            float moving = (Phase == StagePhase.Walk && Walk < Target) ? 1f : 0f;
            _wake += (moving - _wake) * 0.08f;

            // 光点吸附结算
            for (int i = _motes.Count - 1; i >= 0; i--)
            {
                var m = _motes[i];
                if (Phase != StagePhase.Walk)
                    m.Dur = Mathf.Min(m.Dur, _t - m.T0 + 0.35f);
                if (_t - m.T0 >= m.Dur)
                {
                    Absorbed++;
                    _pulse = 1f;
                    _motes.RemoveAt(i);
                }
                else
                {
                    _motes[i] = m;
                }
            }

            // 涟漪老化
            _ripples.RemoveAll(r => _t - r.T0 >= 1.8f);
            if (Walk > 0f && _t - _lastRipple > 1.4f)
            {
                _ripples.Add((_t, 0f));
                _lastRipple = _t;
            }

            if (Phase == StagePhase.Reveal)
            {
                RevealTime += dt;
                if (RevealTime < TSw)
                    _shake = Mathf.Max(_shake, 0.5f * RevealTime / TSw);
                if (RevealTime >= TResult)
                {
                    Phase = StagePhase.Done;
                    EmitSignal(SignalName.Revealed);
                }
            }
            else if (Phase == StagePhase.Done)
            {
                RevealTime += dt;
            }

            QueueRedraw();
            _add?.QueueRedraw();
            _top?.QueueRedraw();
        }

        private void OnStep(int n)
        {
            SpawnMotes(n);
            _ripples.Add((_t, n % 2 == 0 ? -1f : 1f));
            _lastRipple = _t;
            if (n > 28) _shake = Mathf.Max(_shake, 0.15f);
            EmitSignal(SignalName.StepTaken, n);

            // v2：节点优先于终点。走到 10/20/30 步时停住，等人决定咬不咬牙；
            // 这一步可能正好是终点（低资质 + 第 10 步），所以必须排在终点判断前面。
            int ni = NodeIndexAt(n);
            if (ni >= 0)
            {
                _nodeDone[ni] = true;
                PausedAtNode = true;
                PendingNodeIndex = ni;
                Target = n;
                Walk = n;                      // 对齐到整数步，避免演出在节点上继续滑
                EmitSignal(SignalName.NodeReached, ni, n);
                return;
            }

            if (n >= Burst) EnterReveal();
        }

        /// <summary>
        /// 造希望蛊：每步 2 + 档位 (+50% 概率再 +1) 个。
        /// 约三成光点从水面升起，其余从两岸花丛升起 —— 这是“花海里的光点”这个印象的来源。
        /// </summary>
        private void SpawnMotes(int n)
        {
            int per = 2 + GradeIndex + (Hash01(n, 90) < 0.5f ? 1 : 0);
            for (int i = 0; i < per; i++)
            {
                bool fromWater = Hash01(n, i + 91) < 0.3f;
                float z = Walk + 1.2f + Hash01(n, i + 92) * 7f;
                float side = Hash01(n, i + 93) < 0.5f ? -1f : 1f;
                float xw = fromWater
                    ? MidCurve(z) + (Hash01(n, i + 94) - 0.5f) * HalfWidth(z) * 1.4f
                    : Bank(z, side) + side * (0.15f + Hash01(n, i + 95) * 1.6f);

                _motes.Add(new Mote
                {
                    Xw = xw,
                    Z = z,
                    H = fromWater ? 0.03f : 0.25f,
                    Side = xw > MidCurve(z) ? 1f : -1f,
                    T0 = _t + i * 0.09f,
                    Dur = MoteDur * (0.85f + 0.3f * Hash01(n, i + 96)),
                });
            }
        }

        // ================= 几何 / 投影 =================

        private void SetupProjection()
        {
            _w = Size.X;
            _h = Size.Y;
            _yh = _h * Hor;
            _f = (WaterY - Hor) * _h * CamBack;
            _g = 0.3f * _w * CamBack;
            _camZ = Walk - CamBack;
            _relNear = _f / (_h + 30f - _yh);
            _k = 0.3f + 0.7f * Mathf.Clamp(Walk / 50f, 0f, 1f);
        }

        private float Px => _w / RefW;

        /// <summary>世界坐标 (xw, z, 高度 h) → 屏幕坐标（z 同时充当透视缩放）。</summary>
        private (Vector2 Pos, float Depth) Project(float xw, float z, float hgt = 0f)
        {
            float rel = z - _camZ;
            float sx = _w * 0.5f + _g * (xw - _camX) / rel;
            float sy = _yh + (_f - hgt * _g) / rel;
            return (new Vector2(sx, sy), CamBack / rel);
        }

        // 河道中心与半宽：纯正弦叠加，保证左右岸自然蜿蜒又完全确定
        private static float CenterCurve(float z)
            => 1.25f * Mathf.Sin(z * 0.11f + 0.4f) + 0.6f * Mathf.Sin(z * 0.043f + 2f);

        private static float HalfLeft(float z)
            => 0.95f + 0.22f * Mathf.Sin(z * 0.17f + 1.1f) + 0.09f * Mathf.Sin(z * 0.9f + 0.3f) + 0.05f * Mathf.Sin(z * 2.3f + 1.7f);

        private static float HalfRight(float z)
            => 0.95f + 0.22f * Mathf.Sin(z * 0.15f + 2.6f) + 0.09f * Mathf.Sin(z * 0.8f + 2.1f) + 0.05f * Mathf.Sin(z * 2.1f + 0.4f);

        private static float HalfWidth(float z) => (HalfLeft(z) + HalfRight(z)) * 0.5f;

        private static float MidCurve(float z) => CenterCurve(z) + (HalfRight(z) - HalfLeft(z)) * 0.5f;

        private static float Bank(float z, float side) => side < 0f ? CenterCurve(z) - HalfLeft(z) : CenterCurve(z) + HalfRight(z);

        /// <summary>确定性哈希：同一个 (a,b) 永远同一个 [0,1) 随机数，演出可重放。</summary>
        private static float Hash01(float a, float b)
        {
            float s = Mathf.Sin(a * 12.9898f + b * 78.233f) * 43758.5453f;
            return s - Mathf.Floor(s);
        }

        private static float Ease(float t) => t * t * (3f - 2f * t);
        private static float EaseOut(float t) => 1f - Mathf.Pow(1f - t, 3f);

        // ================= 本体层 =================

        public override void _Draw()
        {
            if (Size.X <= 1f || Size.Y <= 1f) return;
            SetupProjection();

            float sh = _shake * 4f;
            _shakeOffset = sh > 0.01f
                ? new Vector2(Mathf.Sin(_t * 53f) * sh, Mathf.Cos(_t * 47f) * sh * 0.75f)
                : Vector2.Zero;
            DrawSetTransform(_shakeOffset, 0f, Vector2.One);

            // 有原作洞窟素材（user://HopeGuArt/cave.webp）就铺满，否则走程序化
            if (!HopeGuArt.TryDrawCave(this, Size, new Color(0.94f, 0.99f, 0.97f, 1f)))
                DrawCave();
            DrawGround();
            DrawRiver();
            DrawStones();

            // 花：以摄像机为界分远近，人影夹在中间 —— 产生“走进花海”的纵深
            var far = new List<(int R, int I, float Z, float Rel, float Side, float D, float Xw, float Fade)>();
            var near = new List<(int R, int I, float Z, float Rel, float Side, float D, float Xw, float Fade)>();
            CollectFlowers(far, near);
            foreach (var f in far) DrawFlower(f);
            DrawWalker();
            foreach (var f in near) DrawFlower(f);

            DrawFront();
        }

        private void DrawQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
        {
            DrawPolygon(new[] { a, b, c, d }, new[] { ca, cb, cc, cd });
        }

        private void Glow(CanvasItem ci, Color c, Vector2 p, float r, float a, float sx = 1f, float sy = 1f)
        {
            if (a <= 0.003f || r <= 0.3f) return;
            ci.DrawTextureRect(_glowTex,
                new Rect2(p.X - r * sx, p.Y - r * sy, 2f * r * sx, 2f * r * sy),
                false, new Color(c.R, c.G, c.B, Mathf.Min(1f, a)));
        }

        private void DrawCave()
        {
            float w = _w, yh = _yh;
            DrawQuad(new Vector2(-10, -10), new Vector2(w + 10, -10), new Vector2(w + 10, yh * 0.7f), new Vector2(-10, yh * 0.7f),
                SkyTop, SkyTop, SkyMid, SkyMid);
            DrawQuad(new Vector2(-10, yh * 0.7f), new Vector2(w + 10, yh * 0.7f), new Vector2(w + 10, yh), new Vector2(-10, yh),
                SkyMid, SkyMid, SkyLow, SkyLow);

            // 泉眼天光：三道自上而下的光柱
            var c = new Vector2(w * 0.5f, yh);
            for (int i = 0; i < 6; i++)
            {
                float ang = -Mathf.Pi / 2f + (i - 2.5f) * 0.32f + Mathf.Sin(_t * 0.15f + i) * 0.05f;
                float len = _h * (0.5f + 0.12f * Mathf.Sin(_t * 0.4f + i * 2f));
                float wd = 0.07f + 0.03f * Mathf.Sin(i * 3f);
                DrawPolygon(
                    new[] { c, c + Vector2.FromAngle(ang - wd) * len, c + Vector2.FromAngle(ang + wd) * len },
                    new[] { new Color(CShaft, 0.1f * _k), new Color(CShaft, 0f), new Color(CShaft, 0f) });
            }

            // 远山三层（R1017）：原写法把 27 个点拼成一条多边形喂三角化，山脊叠加视差 off 后
            // earcut 必失败，Godot 每帧报 "Invalid polygon data, triangulation failed"，
            // _Draw 在 DrawCave 处中断 → 开窍大典卡在第十步、按什么都不走。
            // 改为逐段两个三点三角形：三点多边形不走三角化，不可能失败。
            for (int l = 0; l < 3; l++)
            {
                float off = -_camX * _g * 0.012f * (l + 1) / CamBack;
                float yBase = yh + 2f;
                float pxl = -10f + off;
                float pyl = yh - _h * (0.035f + 0.045f * l)
                            - Mathf.Sin(l * 2f + off * 0.02f) * _h * (0.03f + 0.01f * l)
                            - Mathf.Sin(l) * _h * 0.04f;
                for (int j = 1; j <= 24; j++)
                {
                    float x = -10f + (w + 20f) * j / 24f;
                    float y = yh - _h * (0.035f + 0.045f * l)
                              - Mathf.Sin(j * 1.3f + l * 2f + off * 0.02f) * _h * (0.03f + 0.01f * l)
                              - Mathf.Sin(j * 0.47f + l) * _h * 0.04f;
                    float cx = x + off;
                    DrawColoredPolygon(new[] { new Vector2(pxl, yBase), new Vector2(pxl, pyl), new Vector2(cx, y) }, Rocks[l]);
                    DrawColoredPolygon(new[] { new Vector2(pxl, yBase), new Vector2(cx, y), new Vector2(cx, yBase) }, Rocks[l]);
                    pxl = cx; pyl = y;
                }
                Glow(this, CMist, new Vector2(w * 0.5f, yh - _h * 0.02f * l), w * 0.7f, 0.1f, 1.2f, 0.18f);
            }

            Glow(this, CSage, new Vector2(w * 0.5f, yh), w * (0.3f + 0.25f * _k), 0.3f * _k, 1.4f, 0.55f);
            Glow(this, CSpring, new Vector2(w * 0.5f, yh - 2), w * (0.08f + 0.08f * _k), 0.75f * _k);
            Glow(this, Colors.White, new Vector2(w * 0.5f, yh - 2), w * (0.02f + 0.02f * _k), 0.9f * _k);

            // 钟乳石 + 尖端微光
            for (int i = 0; i < 17; i++)
            {
                float x = (i + 0.5f) / 17f * w + (Hash01(i, 1) - 0.5f) * w * 0.04f;
                float sw = w * (0.022f + Hash01(i, 2) * 0.03f);
                float ln = _h * (0.04f + Hash01(i, 3) * 0.13f);
                var poly = new List<Vector2> { new(x - sw, -2) };
                QuadBezier(poly, new Vector2(x - sw, -2), new Vector2(x - sw * 0.35f, ln * 0.55f), new Vector2(x, ln), 4);
                QuadBezier(poly, new Vector2(x, ln), new Vector2(x + sw * 0.35f, ln * 0.55f), new Vector2(x + sw, -2), 4);
                DrawColoredPolygon(poly.ToArray(), Stalac);
                Glow(this, CSage, new Vector2(x, ln), 5f * Px + sw * 0.2f, 0.18f + 0.12f * Mathf.Sin(_t * 0.9f + i));
            }

            DrawQuad(new Vector2(0, 0), new Vector2(w, 0), new Vector2(w, _h * 0.14f), new Vector2(0, _h * 0.14f),
                Stalac, Stalac, new Color(Stalac, 0f), new Color(Stalac, 0f));
        }

        private void DrawGround()
        {
            float y1 = _yh + (_h - _yh) * 0.25f;
            DrawQuad(new Vector2(-10, _yh), new Vector2(_w + 10, _yh), new Vector2(_w + 10, y1), new Vector2(-10, y1),
                Ground[0], Ground[0], Ground[1], Ground[1]);
            DrawQuad(new Vector2(-10, y1), new Vector2(_w + 10, y1), new Vector2(_w + 10, _h + 10), new Vector2(-10, _h + 10),
                Ground[1], Ground[1], Ground[2], Ground[2]);
        }

        private Color WaterCol(float y)
        {
            float t = (y - _yh) / Mathf.Max(1f, _h - _yh);
            if (t <= 0f) return Water[0];
            if (t <= 0.07f) return Water[0].Lerp(Water[1], t / 0.07f);
            if (t <= 0.35f) return Water[1].Lerp(Water[2], (t - 0.07f) / 0.28f);
            return Water[2].Lerp(Water[3], (t - 0.35f) / 0.65f);
        }

        private void DrawRiver()
        {
            // 等比取样的“近密远疏”，让透视地面不出现台阶
            const int N = 70;
            var samples = new List<float[]>(N + 1); // [y, xL, xR, depth, rel, z]
            for (int i = 0; i <= N; i++)
            {
                float rel = _relNear * Mathf.Pow(Far / _relNear, (float)i / N);
                float z = _camZ + rel;
                var (l, _) = Project(Bank(z, -1f), z);
                var (r, _) = Project(Bank(z, 1f), z);
                samples.Add(new[] { l.Y, l.X, r.X, CamBack / rel, rel, z });
            }

            void Strip(float f0, float f1, Color col, bool useWater = false)
            {
                for (int i = 1; i < samples.Count; i++)
                {
                    var a = samples[i - 1];
                    var b = samples[i];
                    float ax0 = Mathf.Lerp(a[1], a[2], f0), ax1 = Mathf.Lerp(a[1], a[2], f1);
                    float bx0 = Mathf.Lerp(b[1], b[2], f0), bx1 = Mathf.Lerp(b[1], b[2], f1);
                    Color ca = useWater ? WaterCol(a[0]) : col;
                    Color cb = useWater ? WaterCol(b[0]) : col;
                    DrawQuad(new Vector2(ax0, a[0]), new Vector2(ax1, a[0]), new Vector2(bx1, b[0]), new Vector2(bx0, b[0]), ca, ca, cb, cb);
                }
            }

            Strip(0f, 1f, Colors.White, true);
            Strip(0f, 0.16f, ShoreDark);
            Strip(0.84f, 1f, ShoreDark);
            Strip(0.16f, 0.3f, ShoreDark2);
            Strip(0.7f, 0.84f, ShoreDark2);
            Strip(0.35f, 0.65f, MidLight);

            // 泉眼在水面上的一条亮带
            for (int i = 0; i < 26; i++)
            {
                float rel = _relNear + Mathf.Pow((float)i / 25f, 1.6f) * (Far - _relNear);
                float z = _camZ + rel;
                var (p, depth) = Project(MidCurve(z), z);
                Glow(this, CSpring, p, 22f * depth * Px + 4f, 0.07f * _k * Mathf.Clamp(1.4f - rel / Far, 0.3f, 1f), 1f, 0.5f);
            }

            // 顺流漂移的水光短线
            for (int i = 0; i < 150; i++)
            {
                const float span = 40f;
                float zw = _camZ + _relNear + Mathf.PosMod(Hash01(i, 21) * span - _t * Flow * (0.8f + 0.4f * Hash01(i, 22)), span);
                float u = (Hash01(i, 23) - 0.5f) * 1.7f;
                var (p, depth) = Project(MidCurve(zw) + u * HalfWidth(zw), zw);
                float rel = zw - _camZ;
                float ln = (0.05f + 0.13f * Hash01(i, 24)) * _g / rel;
                float nr = Mathf.Clamp(1.25f - rel / span, 0f, 1f);
                float fl = 0.5f + 0.5f * Mathf.Sin(_t * (1.5f + Hash01(i, 25) * 2f) + i);
                float a = (0.08f + 0.24f * fl) * nr * (0.5f + 0.7f * Mathf.Exp(-u * u * 1.8f));
                if (a < 0.02f) continue;

                var arc = new List<Vector2> { new(p.X - ln, p.Y) };
                QuadBezier(arc, new Vector2(p.X - ln, p.Y), new Vector2(p.X, p.Y + ln * 0.16f), new Vector2(p.X + ln, p.Y), 3);
                DrawPolyline(arc.ToArray(), new Color(Glint, a), Mathf.Max(0.8f, 1.2f * depth * Px), true);
            }
        }

        private void DrawStones()
        {
            float px = Px;
            const float step = 4.3f;
            int n0 = (int)Mathf.Floor((_camZ + _relNear) / step);
            int n1 = (int)Mathf.Floor((_camZ + 36f) / step);
            for (int n = n1; n >= n0; n--)
            {
                float z = n * step + Hash01(n, 31) * 2f;
                float rel = z - _camZ;
                if (rel < _relNear || z < -1f || rel > 36f) continue;
                float side = Hash01(n, 32) < 0.5f ? -1f : 1f;
                var (p, depth) = Project(Bank(z, side) - side * (0.05f + 0.2f * Hash01(n, 33)), z);
                float rx = (0.07f + 0.08f * Hash01(n, 34)) * _g / rel;
                float ry = rx * 0.5f;
                var poly = new Vector2[9];
                var cols = new Color[9];
                for (int q = 0; q < 9; q++)
                {
                    float ang = Mathf.Pi + q / 8f * Mathf.Pi;
                    float rr = 0.8f + 0.3f * Hash01(n, 35 + q);
                    poly[q] = new Vector2(p.X + Mathf.Cos(ang) * rx * rr, p.Y + Mathf.Sin(ang) * ry * rr * 1.5f);
                    cols[q] = StoneTop.Lerp(StoneLow, Mathf.Clamp((poly[q].Y - (p.Y - ry * 1.5f)) / Mathf.Max(1f, ry * 1.5f), 0f, 1f));
                }
                DrawPolygon(poly, cols);
                float fl = 0.5f + 0.5f * Mathf.Sin(_t * 2f + n);
                Ring(new Vector2(p.X, p.Y), rx * 1.25f, ry * 0.5f, new Color(Foam, 0.14f + 0.14f * fl), Mathf.Max(0.8f, depth * px));
            }
        }

        // 花：两岸 + 远处的花海。原作用 6 张 webp，这里用新月花瓣程序化生长
        private void CollectFlowers(
            List<(int, int, float, float, float, float, float, float)> far,
            List<(int, int, float, float, float, float, float, float)> near)
        {
            int r0 = (int)Mathf.Ceil((_camZ + _relNear) / FlowerDz);
            int r1 = (int)Mathf.Floor((_camZ + FlowerFar) / FlowerDz);
            for (int r = r1; r >= r0; r--)
            {
                for (int i = 0; i < 10; i++)
                {
                    float z = r * FlowerDz + (Hash01(r, i + 40) - 0.5f) * FlowerDz;
                    float rel = z - _camZ;
                    if (rel < _relNear || rel > FlowerFar) continue;
                    float side = i < 5 ? -1f : 1f;
                    float d = -0.04f + Mathf.Pow(Hash01(r, i + 50), 1.5f) * 4.2f;
                    float xw = Bank(z, side) + side * d;
                    float fade = Mathf.Clamp(1.25f - rel / FlowerFar, 0.2f, 1f);
                    var item = (r, i, z, rel, side, d, xw, fade);
                    if (rel > CamBack + 0.2f) far.Add(item); else near.Add(item);
                }
            }
        }

        private void DrawFlower((int R, int I, float Z, float Rel, float Side, float D, float Xw, float Fade) f)
        {
            float px = Px;
            var (basePos, depth) = Project(f.Xw, f.Z);
            if (basePos.X < -40f || basePos.X > _w + 40f) return;

            float sway = Mathf.Sin(_t * 1.2f + f.R * 0.7f + f.I) * 0.03f;
            var (head3, _) = Project(f.Xw + sway, f.Z, 0.16f + 0.12f * Hash01(f.R, f.I + 60));
            var head = new Vector2(head3.X, head3.Y);
            var b = basePos;
            float tw = 0.6f + 0.4f * Mathf.Sin(_t * 1.7f + f.R + f.I * 2f);

            Glow(this, CPearl, head, (9f * depth + 2f) * px, 0.2f * tw * f.Fade);
            if (depth < 0.3f)
            {
                Glow(this, CPearl, head, (2.4f * depth + 1f) * px, 0.8f * f.Fade);
                return;
            }

            float sp = depth * px;
            // 茎与两片叶
            for (int q = 0; q < 2; q++)
            {
                float lean = (q == 1 ? 1f : -1f) * (6f + 6f * Hash01(f.R, f.I + q + 66)) * sp;
                var leaf = new List<Vector2> { b };
                QuadBezier(leaf, b, b + new Vector2(lean * 0.3f, -8f * sp), b + new Vector2(lean, -11f * sp), 3);
                DrawPolyline(leaf.ToArray(), new Color(Leaf, 0.7f * f.Fade), Mathf.Max(0.8f, 1.6f * sp), true);
            }
            var stem = new List<Vector2> { b };
            QuadBezier(stem, b, new Vector2(b.X + 3f * sp, (b.Y + head.Y) * 0.5f), head + new Vector2(0, 3f * sp), 3);
            DrawPolyline(stem.ToArray(), new Color(Stem, 0.5f * f.Fade), Mathf.Max(0.8f, 1.1f * sp), true);

            // 三片新月花瓣（蓝紫 ↔ 粉，按哈希决定冷暖）
            float pr = 6.8f * sp * (0.85f + 0.3f * Hash01(f.R, f.I + 80));
            Color petal = PetalBlue.Lerp(PetalPink, Hash01(f.R, f.I + 70));
            float tilt = (Hash01(f.R, f.I + 81) - 0.5f) * 0.6f;
            Crescent(head + new Vector2(-pr * 0.25f, pr * 0.1f), pr * 1.05f, Mathf.Pi / 2f + tilt - 0.45f, new Color(petal, 0.55f * f.Fade));
            Crescent(head + new Vector2(pr * 0.25f, pr * 0.1f), pr * 1.05f, Mathf.Pi / 2f + tilt + 0.45f, new Color(petal, 0.55f * f.Fade));
            Crescent(head + new Vector2(0, pr * 0.25f), pr, Mathf.Pi / 2f + tilt, new Color(petal, 0.9f * f.Fade));
            Glow(this, CPearl, head, (2.6f * depth + 0.8f) * px, 0.95f * f.Fade * tw);
        }

        private void Crescent(Vector2 c, float r, float a, Color col)
        {
            var d = Vector2.FromAngle(a);
            var pts = new List<Vector2>();
            for (int k = 0; k < 9; k++) pts.Add(c + Vector2.FromAngle(a - 1.45f + 2.9f * k / 8f) * r * 0.5f);
            var ic = c - d * r * 0.2f;
            for (int k = 0; k < 9; k++) pts.Add(ic + Vector2.FromAngle(a + 1.2f - 2.4f * k / 8f) * r * 0.42f);
            DrawColoredPolygon(pts.ToArray(), col);
        }

        // 人影：纯剪影 + 水面倒影 + 涟漪。原作用 walker.webp，这里等效用剪影轮廓保证“看不清脸”的观感
        private (float X, float Y, float U, float Bob) Walker()
        {
            var (p, depth) = Project(MidCurve(Walk), Walk);
            float u = _g / (Walk - _camZ) * (1f - 0.1f * Mathf.Clamp(Walk / 50f, 0f, 1f));
            float stp = Mathf.Sin(Walk * Mathf.Pi);
            return (p.X + stp * 2.2f * depth * Px, p.Y, u, -Mathf.Abs(stp) * 2.2f * Px);
        }

        /// <summary>丹田位置：光点飞向这里，空窍也在这里绽开。</summary>
        public Vector2 Dantian()
        {
            SetupProjection();
            var w = Walker();
            return new Vector2(w.X, w.Y + w.Bob - 0.4f * w.U);
        }

        private void DrawWalker()
        {
            float px = Px;
            var w = Walker();
            float x = w.X, y = w.Y, u = w.U, by = y + w.Bob;
            float hunch = 0.03f * Mathf.Clamp(Walk / 45f, 0f, 1f);
            float ball = ComputeBallRadius();

            if (ball > 0f)
                Glow(this, CMote, new Vector2(x, y + 0.02f * u), ball * 4.2f, 0.12f + 0.08f * _pulse, 1.6f, 0.35f);
            Glow(this, CSage, new Vector2(x, y), u * 0.6f, 0.1f, 1.4f, 0.3f);

            // 倒影
            var body = Silhouette(x, y, u, hunch);
            var refl = new Vector2[body.Count];
            var rcols = new Color[body.Count];
            for (int i = 0; i < body.Count; i++)
            {
                float dy = (y - body[i].Y) * 0.85f;
                refl[i] = new Vector2(body[i].X + Mathf.Sin(_t * 3f + dy * 0.08f) * 2.2f * px, y + dy);
                rcols[i] = new Color(Reflect.R, Reflect.G, Reflect.B, Reflect.A * Mathf.Clamp(1f - dy / (0.6f * u), 0f, 1f));
            }
            DrawPolygon(refl, rcols);

            // 涟漪
            foreach (var r in _ripples)
            {
                float age = (_t - r.T0) / 1.8f;
                if (age > 1f) continue;
                float rx = (0.06f + 0.6f * EaseOut(age)) * u;
                Ring(new Vector2(x + r.Side * 0.07f * u, y + 0.01f * u), rx, rx * 0.2f, new Color(Ripple, (1f - age) * 0.35f));
            }

            if (_wake > 0.02f)
            {
                foreach (float sd in new[] { -1f, 1f })
                {
                    var tr = new List<Vector2> { new(x + sd * 0.14f * u, y + 0.01f * u) };
                    QuadBezier(tr, tr[0], new Vector2(x + sd * 0.45f * u, y + 0.06f * u), new Vector2(x + sd * 0.85f * u, y + 0.2f * u), 5);
                    DrawPolyline(tr.ToArray(), new Color(Ripple, 0.22f * _wake), 1f, true);
                }
            }

            // 有原作背影素材（user://HopeGuArt/walker.webp）时用贴图替代程序化剪影，
            // 光晕/倒影/涟漪保持原样；素材不存在则继续往下画多边形剪影。
            if (HopeGuArt.TryDrawWalker(this, x, by, u, 0f, Mathf.Sin(_t * 4.2f) * 0.006f))
            {
                Ring(new Vector2(x, y + 0.01f * u), 0.24f * u, 0.035f * u, new Color(Ripple, 0.3f));
                return;
            }

            // 身体
            body = Silhouette(x, by, u, hunch);
            var cols = new Color[body.Count];
            float top = by - 0.95f * u;
            for (int i = 0; i < body.Count; i++)
            {
                float t = (body[i].Y - top) / Mathf.Max(1f, y - top);
                Color c = t <= 0.55f
                    ? new Color(0.047f, 0.133f, 0.141f, 0.5f).Lerp(new Color(0.07f, 0.18f, 0.172f, 0.34f), t / 0.55f)
                    : new Color(0.07f, 0.18f, 0.172f, 0.34f).Lerp(new Color(0.157f, 0.314f, 0.275f, 0.08f), (t - 0.55f) / 0.45f);
                cols[i] = c;
            }
            DrawPolygon(body.ToArray(), cols);

            var edge = new List<Vector2>(body) { body[0] };
            DrawPolyline(edge.ToArray(), BodyHalo, 6f * px, true);
            DrawPolyline(edge.ToArray(), BodyEdge, 1.2f * px, true);

            float hy = by + (-0.885f + hunch * 1.6f) * u;
            DrawColoredPolygon(Ellipse(new Vector2(x, hy), 0.072f * u, 0.09f * u, 16).ToArray(), HeadCol);
            DrawColoredPolygon(Ellipse(new Vector2(x, hy - 0.095f * u), 0.04f * u, 0.034f * u, 16).ToArray(), HeadCol);
            DrawArc(new Vector2(x, hy), 0.08f * u, Mathf.Pi * 1.15f, Mathf.Pi * 1.85f, 14, new Color(Rim, 0.35f), 1.2f * px, true);
            DrawArc(new Vector2(x, hy - 0.095f * u), 0.037f * u, Mathf.Pi * 1.1f, Mathf.Pi * 1.9f, 10, new Color(Rim, 0.35f), 1.2f * px, true);
            Ring(new Vector2(x, y + 0.01f * u), 0.24f * u, 0.035f * u, new Color(Ripple, 0.3f));
        }

        private List<Vector2> Silhouette(float x, float y, float u, float hunch)
        {
            var R = new[]
            {
                new[] { 0.035f, -0.79f }, new[] { 0.17f, -0.735f }, new[] { 0.24f, -0.6f }, new[] { 0.27f, -0.4f },
                new[] { 0.2f, -0.37f }, new[] { 0.155f, -0.42f }, new[] { 0.18f, -0.18f }, new[] { 0.205f, 0.02f },
            };
            var pts = new List<Vector2>
            {
                new(x - 0.035f * u, y + (-0.79f + hunch) * u),
                new(x + 0.035f * u, y + (-0.79f + hunch) * u),
            };
            for (int i = 1; i < R.Length; i++)
            {
                var p = R[i - 1];
                var q = R[i];
                float hy = i < 4 ? hunch : hunch * 0.5f;
                var ctrl = new Vector2(x + (p[0] + q[0]) * 0.5f * u + 0.01f * u, y + ((p[1] + q[1]) * 0.5f + hy) * u);
                QuadBezier(pts, pts[pts.Count - 1], ctrl, new Vector2(x + q[0] * u, y + (q[1] + (i < 5 ? hunch : 0f)) * u), 4);
            }
            pts.Add(new Vector2(x - R[^1][0] * u, y + R[^1][1] * u));
            for (int i = R.Length - 1; i > 0; i--)
            {
                var p = R[i];
                var q = R[i - 1];
                float hy = i < 5 ? hunch : hunch * 0.5f;
                var ctrl = new Vector2(x - ((p[0] + q[0]) * 0.5f * u + 0.01f * u), y + ((p[1] + q[1]) * 0.5f + hy) * u);
                QuadBezier(pts, pts[pts.Count - 1], ctrl, new Vector2(x - q[0] * u, y + (q[1] + (i - 1 < 5 ? hunch : 0f)) * u), 4);
            }
            pts.RemoveAt(pts.Count - 1);
            return pts;
        }

        /// <summary>
        /// 丹田光团半径：r = min((4 + 2.3√吸收数) × w/420, 30 × w/420)。
        /// 开窍瞬间再乘 1 + 2.2×ease，就是“腹中光团骤然膨胀”的那一下。
        /// </summary>
        private float ComputeBallRadius()
        {
            if (Absorbed <= 0) return 0f;
            float r = Mathf.Min((4f + 2.3f * Mathf.Sqrt(Absorbed)) * _w / 420f, 30f * _w / 420f);
            if (Phase == StagePhase.Reveal)
                r *= 1f + 2.2f * Ease(Mathf.Clamp(RevealTime / TSw, 0f, 1f));
            return r;
        }

        private void DrawFront()
        {
            for (int i = 0; i < 4; i++)
            {
                float x = Mathf.PosMod(Hash01(i, 130) * _w * 1.6f + _t * (6f + i * 3f) * Px, _w * 1.6f) - _w * 0.3f;
                Glow(this, CMist, new Vector2(x, _h * (0.5f + 0.1f * i)), _w * 0.5f, 0.05f, 1.4f, 0.22f);
            }
            float y0 = _h * 0.84f;
            DrawQuad(new Vector2(-10, y0), new Vector2(_w + 10, y0), new Vector2(_w + 10, _h + 10), new Vector2(-10, _h + 10),
                new Color(Fog, 0f), new Color(Fog, 0f), Fog, Fog);

            float press = 0.35f + 0.3f * Mathf.Clamp(Walk / 45f, 0f, 1f);
            float rad = Mathf.Max(_w, _h) * 0.8f;
            DrawTextureRect(_vigTex, new Rect2(_w * 0.5f - rad, _h * 0.55f - rad, rad * 2f, rad * 2f), false,
                new Color(Vignette, press));
        }

        private void Ring(Vector2 c, float rx, float ry, Color col, float wdt = 1f)
        {
            var pts = Ellipse(c, rx, ry, 32);
            pts.Add(pts[0]);
            DrawPolyline(pts.ToArray(), col, wdt, true);
        }

        private static List<Vector2> Ellipse(Vector2 c, float rx, float ry, int n)
        {
            var pts = new List<Vector2>(n);
            for (int i = 0; i < n; i++)
            {
                float a = Mathf.Tau * i / n;
                pts.Add(c + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry));
            }
            return pts;
        }

        private static void QuadBezier(List<Vector2> outPts, Vector2 a, Vector2 ctrl, Vector2 b, int n)
        {
            for (int i = 1; i <= n; i++)
            {
                float t = (float)i / n;
                outPts.Add(a.Lerp(ctrl, t).Lerp(ctrl.Lerp(b, t), t));
            }
        }

        // ================= 加色层：希望蛊 + 丹田光团 =================

        private partial class AddLayer : Control
        {
            public HopeGuWalkStage OwnerStage;

            public override void _Draw()
            {
                var s = OwnerStage;
                if (s == null || s.Size.X <= 1f) return;
                s.SetupProjection();
                float px = s.Px;
                float sh = s._shake * 4f;
                DrawSetTransform(sh > 0.01f
                    ? new Vector2(Mathf.Sin(s._t * 53f) * sh, Mathf.Cos(s._t * 47f) * sh * 0.75f)
                    : Vector2.Zero, 0f, Vector2.One);

                // 岸边零散的“背景蛊”，只做氛围，不进光团
                for (int i = 0; i < 14; i++)
                {
                    float z = s._camZ + 4f + Hash01(i, 120) * 30f;
                    float side = Hash01(i, 121) < 0.5f ? -1f : 1f;
                    var (p, depth) = s.Project(Bank(z, side) + side * (0.4f + Hash01(i, 122) * 2f), z, 0.35f + 0.15f * Mathf.Sin(s._t * 0.8f + i));
                    s.Glow(this, CMote, p, (6f * depth + 2f) * px, 0.18f + 0.12f * Mathf.Sin(s._t * 1.3f + i * 2f));
                }

                var d = s.Dantian();
                foreach (var m in s._motes)
                {
                    float q = (s._t - m.T0) / m.Dur;
                    if (q < 0f) continue;
                    var p = s.MotePos(m, q, d);
                    float a = Mathf.Clamp(q * 6f, 0f, 1f) * (1f - Mathf.Pow(q, 10f));
                    if (q > 0.12f && q < 0.95f)
                        DrawLine(s.MotePos(m, q - 0.035f, d), p, new Color(Trail, 0.22f * a), 0.9f * px, true);
                    s.Glow(this, CMote, p, 9f * px, 0.35f * a);
                    s.Glow(this, Colors.White, p, 2.2f * px, 0.95f * a);
                }

                float ball = s.ComputeBallRadius();
                if (ball > 0f)
                {
                    s.Glow(this, CMote, d, ball * 2.6f, 0.32f + 0.25f * s._pulse);
                    s.Glow(this, CWarm, d, ball * 1.1f, 0.45f + 0.3f * s._pulse);
                    s.Glow(this, Colors.White, d, ball * 0.35f, 0.55f + 0.3f * s._pulse);
                }
            }
        }

        /// <summary>光点飞行：二次贝塞尔，先向侧上方甩出，再折向丹田。</summary>
        private Vector2 MotePos(Mote m, float q, Vector2 target)
        {
            var (p0, depth) = Project(m.Xw, Mathf.Max(m.Z, _camZ + _relNear + 0.4f), m.H + 0.25f * Ease(Mathf.Clamp(q / 0.18f, 0f, 1f)));
            float s = Mathf.Clamp(depth, 0.2f, 1.4f) * Px;
            float e = Ease(Mathf.Clamp((q - 0.12f) / 0.88f, 0f, 1f));
            var a0 = p0;
            var c1 = a0 + new Vector2(m.Side * 60f * s, -70f * s);
            return a0.Lerp(c1, e).Lerp(c1.Lerp(target, e), e);
        }

        // ================= 顶层：炸开 → 空窍 → 元海 =================

        private partial class TopLayer : Control
        {
            public HopeGuWalkStage OwnerStage;

            public override void _Draw()
            {
                var s = OwnerStage;
                if (s == null || s.Size.X <= 1f) return;
                if (s.Phase == StagePhase.Walk) return;

                var d = s.Dantian();
                Color ray = Rays[s.GradeIndex];
                Color halo = s.GradeIndex >= 3 ? CGold : (s.GradeIndex == 2 ? CWarm : Colors.White);
                float rt = s.RevealTime;
                float ft = rt - TFlash;

                // 1) 白闪之后的放射光：8 + 4×档位 道
                if (ft > 0f)
                {
                    float ra = Mathf.Clamp(1f - ft / 2.4f, 0f, 1f);
                    int rays = 8 + 4 * s.GradeIndex;
                    float ln = s._w * (0.35f + 0.65f * EaseOut(Mathf.Clamp(ft / 0.6f, 0f, 1f))) * (0.85f + 0.1f * s.GradeIndex);
                    for (int i = 0; i < rays; i++)
                    {
                        float a = Mathf.Tau * i / rays + ft * 0.18f;
                        float wd = 0.02f + 0.012f * s.GradeIndex;
                        float l = ln * (0.65f + 0.35f * Hash01(i, 140));
                        DrawPolygon(
                            new[] { d, d + Vector2.FromAngle(a - wd) * l, d + Vector2.FromAngle(a + wd) * l },
                            new[] { new Color(ray, 0.5f * ra), new Color(ray, 0f), new Color(ray, 0f) });
                    }
                    for (int i = 0; i <= s.GradeIndex; i++)
                    {
                        float t = ft - 0.16f * i;
                        if (t <= 0f || t > 1.5f) continue;
                        DrawArc(d, EaseOut(t / 1.5f) * s._w * 0.95f, 0f, Mathf.Tau, 64,
                            new Color(ray, 0.7f * (1f - t / 1.5f)), 1f + 3f * (1f - t / 1.5f), true);
                    }
                    s.Glow(this, halo, d, s._w * 0.5f, 0.8f * ra);
                }

                // 2) 白闪本体
                if (ft > -0.08f)
                {
                    float fl = ft < 0f ? (ft + 0.08f) / 0.08f : Mathf.Clamp(1f - ft / (TFlashEnd - TFlash), 0f, 1f);
                    DrawRect(new Rect2(Vector2.Zero, s.Size), new Color(Flash, 0.92f * Mathf.Pow(fl, 1.5f)));
                }

                // 3) 压暗 + 空窍（元海注水）
                float ot = rt - TAp;
                if (ot <= 0f) return;
                DrawRect(new Rect2(Vector2.Zero, s.Size), new Color(DimCol, 0.8f * Mathf.Clamp(ot / 0.7f, 0f, 1f)));

                float e = EaseOut(Mathf.Clamp(ot / TApGrow, 0f, 1f));
                float big = Mathf.Min(s._w * 0.31f, s._h * 0.3f);
                var c = d.Lerp(new Vector2(s._w * 0.5f, s._h * 0.42f), e);
                float rr = big * (0.06f + 0.94f * e) * (1f + 0.08f * Mathf.Sin(Mathf.Pi * e));
                float level = EaseOut(Mathf.Clamp((rt - TFill) / TFillLen, 0f, 1f)) * s.Fen / 100f;
                s.DrawAperture(this, c, rr, level, e);
            }
        }

        /// <summary>
        /// 空窍：深色圆 + 内光 + 水下气泡 + 一张波动的水面 + “元海”二字。
        /// 水位 = level，最终停在 fen/100，所以玩家一眼看到的“水面高度”就是资质。
        /// </summary>
        private void DrawAperture(CanvasItem ci, Vector2 c, float r, float level, float e)
        {
            float px = Px;
            Glow(ci, CSage, c, r * 1.75f, 0.28f + 0.06f * Mathf.Sin(_t * 1.2f));
            if (GradeIndex >= 3) Glow(ci, CGold, c, r * 1.5f, 0.12f);

            ci.DrawCircle(c, r, ApDeep);
            Glow(ci, ApInner, c + new Vector2(0, -r * 0.3f), r * 1.1f, 0.9f);
            for (int i = 0; i < 22; i++)
            {
                float a = Hash01(i, 150) * Mathf.Tau;
                float dd = Mathf.Sqrt(Hash01(i, 151)) * r * 0.9f;
                Glow(ci, Colors.White, c + Vector2.FromAngle(a) * dd, 1.6f * px, 0.25f + 0.35f * Mathf.Abs(Mathf.Sin(_t * 1.1f + i)));
            }

            if (level > 0.002f)
            {
                float wy = c.Y + r - r * 2f * level;
                float amp = Mathf.Min(3f * px, r * 0.04f);
                float dy = wy - c.Y;
                float half = Mathf.Sqrt(Mathf.Max(0f, r * r - dy * dy));

                // 水面曲线
                var surface = new List<Vector2>();
                for (int k = 0; k < 41; k++)
                {
                    float q = k / 40f;
                    float xx = c.X - half + 2f * half * q;
                    float env = Mathf.Sin(q * Mathf.Pi);
                    surface.Add(new Vector2(xx, wy + (Mathf.Sin(k * 0.3f + _t * 1.1f) * amp + Mathf.Sin(k * 0.1f - _t * 0.6f) * amp * 0.6f) * env));
                }

                // 水体：按列切片，逐列算圆的上下边界，得到“圆里灌水”的填充
                float xr = wy < c.Y ? r : half;
                const int colsN = 48;
                var prev = new Vector2[3];
                bool hasPrev = false;
                for (int k = 0; k <= colsN; k++)
                {
                    float xx = c.X - xr + 2f * xr * k / colsN;
                    float dx = xx - c.X;
                    float span = Mathf.Sqrt(Mathf.Max(0f, r * r - dx * dx));
                    float top = Mathf.Max(c.Y - span, wy);
                    if (Mathf.Abs(dx) < half)
                    {
                        float q = (dx + half) / (2f * half);
                        top = Mathf.Max(c.Y - span, wy + (Mathf.Sin(q * 12f + _t * 1.1f) * amp + Mathf.Sin(q * 4f - _t * 0.6f) * amp * 0.6f) * Mathf.Sin(q * Mathf.Pi));
                    }
                    float bot = c.Y + span;
                    var cur = new[] { new Vector2(xx, top), new Vector2(xx, Mathf.Lerp(top, bot, 0.12f)), new Vector2(xx, bot) };
                    if (hasPrev)
                    {
                        DrawQuadN(ci, prev[0], cur[0], cur[1], prev[1], ApSea[0], ApSea[0], ApSea[1], ApSea[1]);
                        DrawQuadN(ci, prev[1], cur[1], cur[2], prev[2], ApSea[1], ApSea[1], ApSea[2], ApSea[2]);
                    }
                    prev = cur;
                    hasPrev = true;
                }

                ci.DrawPolyline(surface.ToArray(), ApWave, 1f * px, true);

                // 水中上浮的微光
                for (int i = 0; i < 14; i++)
                {
                    float xx = c.X + (Hash01(i, 160) - 0.5f) * r * 1.6f;
                    float yy = c.Y + r - Mathf.PosMod(Hash01(i, 161) * r * 2f + _t * 8f * px, c.Y + r - wy + 1f);
                    if (yy > wy + 3f && (new Vector2(xx, yy) - c).Length() < r - 2f)
                        Glow(ci, Colors.White, new Vector2(xx, yy), 1.4f * px, 0.4f);
                }

                // “元海”二字：只在水位够高且演出结束时出现，避免抢戏
                if (level > 0.15f && Phase == StagePhase.Done)
                {
                    var font = GetThemeDefaultFont();
                    int fs = (int)(r * 0.13f);
                    float ly = Mathf.Min(c.Y + r * 0.62f, Mathf.Max(wy + r * 0.25f, c.Y + r * 0.35f));
                    ci.DrawString(font, new Vector2(c.X - r, ly), "元海", HorizontalAlignment.Center, r * 2f, fs, ApLabel);
                }
            }

            ci.DrawArc(c, r, 0f, Mathf.Tau, 72, new Color(ApRim, 0.9f * e), 1.4f * px, true);
            ci.DrawArc(c, r + 7f * px, 0f, Mathf.Tau, 72, new Color(ApRing, ApRing.A * e), 1f * px, true);
        }

        private static void DrawQuadN(CanvasItem ci, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
        {
            ci.DrawPolygon(new[] { a, b, c, d }, new[] { ca, cb, cc, cd });
        }

        // 让子层能读到私有的时间/状态
        private float tPublic => _t;
    }
}