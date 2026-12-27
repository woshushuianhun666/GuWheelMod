// 蛊界·奇门盘面视觉（2026-11-28 新增；二次改造：常驻显示 + 洛书点缀；三次改造：拆出共享绘制器）。
//
// 全部程序化矢量绘制（DrawLine / DrawCircle / DrawColoredPolygon），不使用任何外部贴图。
// 布局依据传统奇门盘：九宫格内每格按**洛书点阵**点缀（点数为该宫洛书数），外环八卦旁同样挂洛书点阵；
// 内环八门、外环九星，中心太极；透视压扁 Y 轴 0.5，双环反向自转。
//
// ★ 三次改造的关键教训（第二轮「挂载成功但看不见」的根因）：
//   同样的绘制挂在**角色节点**下时，用 Control 会失效——Control 的绘制范围由自身 Rect 决定，
//   而角色节点内部的布局会把子 Control 的尺寸压成 0，`_Draw` 里 `if (Size.X <= 4) return;` 直接吞掉。
//   王也模组的 QimenFormation 是 **Node2D**（按局部坐标画，不吃容器布局），所以照它的写法必须也用 Node2D。
//   ⇒ 面板层用 Control（GuQiMenBoard，尺寸由面板给），常驻层用 Node2D（GuQiMenField），两者共用 GuQiMenPainter。
//
// ⚠ Godot 派生类必须 partial 顶层类（不能嵌套），否则 ScriptManagerBridge 扫不到。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>盘面的动画状态（开阵进度、自转相位、各类闪光）。面板与常驻盘各持一份。</summary>
internal sealed class GuQiMenAnim
{
    internal const float OpenDuration = 3.2f;

    internal float OpenT;
    internal float Spin;
    internal float Alpha;
    internal float Flash;
    internal int FlashPalace = -1;
    internal float LineGlow;
    internal readonly List<int> GlowLines = new();
    internal float Shock;

    internal void Advance(float dt)
    {
        if (OpenT < OpenDuration)
        {
            OpenT = MathF.Min(OpenDuration, OpenT + dt);
            Alpha = MathF.Min(1f, OpenT / 0.6f);
        }
        Spin += dt * (OpenT >= OpenDuration ? 1f : 0.35f);
        if (Flash > 0f) Flash = MathF.Max(0f, Flash - dt * 1.8f);
        if (LineGlow > 0f) LineGlow = MathF.Max(0f, LineGlow - dt * 0.9f);
        if (Shock > 0f) Shock = MathF.Max(0f, Shock - dt * 0.7f);
    }

    internal void PlayPalace(int palace) { FlashPalace = palace; Flash = 1f; }

    internal void PlayLines(List<int> lines)
    {
        GlowLines.Clear();
        GlowLines.AddRange(lines);
        LineGlow = 1f;
    }

    internal void PlayShock() => Shock = 1f;

    internal void Replay() { OpenT = 0f; Alpha = 0f; }
}

/// <summary>把盘面画到任意 CanvasItem 上（Control 面板 或 Node2D 常驻盘都适用）。</summary>
internal sealed class GuQiMenPainter
{
    private const float PerspectiveY = 0.5f;

    private const float TaijiR = 0.20f;
    internal const float PalaceOuterR = 0.72f;
    private const float BaguaInnerR = 0.74f;
    private const float BaguaOuterR = 0.92f;
    private const float BaguaGlyphR = 0.83f;
    private const float GateR = 0.42f;
    private const float StarR = 0.63f;

    private static readonly Color CCore = new(0.85f, 0.96f, 1.0f);
    private static readonly Color CBright = new(0.25f, 0.72f, 1.0f);
    private static readonly Color CDeep = new(0.03f, 0.14f, 0.60f);
    private static readonly Color CClash = new(1.0f, 0.25f, 0.22f);
    private static readonly Color CDim = new(0.16f, 0.28f, 0.46f);

    /// <summary>
    /// 洛书点阵排布：每个数字对应的点位（单位：格距）。
    /// 与传世洛书九星图一致：一居中、二右上、三左下到右上斜排、四踞四角、
    /// 五中心十字、六两列、七横三竖三加心、八环列、九满格。
    /// </summary>
    private static readonly Vector2[][] LuoShuDots =
    {
        Array.Empty<Vector2>(),                                                  // 0
        new[] { new Vector2(0, 0) },                                             // 1
        new[] { new Vector2(0, -1), new Vector2(0, 1) },                         // 2
        new[] { new Vector2(-1, -1), new Vector2(0, 0), new Vector2(1, 1) },     // 3
        new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1) },  // 4
        new[] { new Vector2(0, 0), new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1) }, // 5
        new[] { new Vector2(-1, -1), new Vector2(-1, 0), new Vector2(-1, 1),
                new Vector2(1, -1), new Vector2(1, 0), new Vector2(1, 1) },       // 6
        new[] { new Vector2(-1, -1), new Vector2(-1, 0), new Vector2(-1, 1),
                new Vector2(0, 0),
                new Vector2(1, -1), new Vector2(1, 0), new Vector2(1, 1) },       // 7
        new[] { new Vector2(-1, -1), new Vector2(0, -1), new Vector2(1, -1),
                new Vector2(-1, 0), new Vector2(1, 0),
                new Vector2(-1, 1), new Vector2(0, 1), new Vector2(1, 1) },       // 8
        new[] { new Vector2(-1, -1), new Vector2(0, -1), new Vector2(1, -1),
                new Vector2(-1, 0), new Vector2(0, 0), new Vector2(1, 0),
                new Vector2(-1, 1), new Vector2(0, 1), new Vector2(1, 1) },       // 9
    };

    private CanvasItem _ci = null!;
    private Vector2 _c;
    private float _R;
    private float _a;
    private GuQiMenAnim _an = null!;
    private bool _ambient;
    private Font? _font;

    /// <summary>
    /// 绘制整个盘面。<paramref name="center"/> 是绘制原点（Control 传自身中心，Node2D 传 Zero），
    /// <paramref name="radius"/> 是基准半径，<paramref name="fallbackFont"/> 用于八门九星小字。
    /// </summary>
    internal void Paint(CanvasItem ci, Vector2 center, float radius, GuQiMenAnim an,
                        bool ambient, float opacityScale, Font? fallbackFont)
    {
        if (radius < 8f) return;
        float a = MathF.Max(an.Alpha, 0f) * Mathf.Clamp(opacityScale, 0f, 1f);
        if (a <= 0.01f) return;

        _ci = ci; _c = center; _R = radius; _a = a; _an = an; _ambient = ambient; _font = fallbackFont;

        try
        {
            // 1) 底光：常驻模式省掉，避免糊住战场
            if (!_ambient) _ci.DrawCircle(_c, _R * 0.98f, new Color(CDeep, 0.16f * _a));

            // 2) 外环（八卦 + 九星 + 洛书点阵）
            Ring(_c, _R * BaguaInnerR, _R * BaguaOuterR, new Color(CBright, 0.35f * _a), 1.4f);
            BaguaRing(_an.Spin * 6f * 0.10f);

            // 3) 内环（八门）
            GateRing(_an.Spin * 6f * -0.16f);

            // 4) 九宫格（含洛书点阵）
            PalaceGrid();

            // 5) 太极
            Taiji(_c, _R * TaijiR * (0.6f + 0.4f * Stage(0.15f, 0.8f)));

            // 6) 成线高亮
            if (_an.LineGlow > 0f && _an.GlowLines.Count > 0) LitLines();

            // 7) 落宫闪光
            if (_an.Flash > 0f && _an.FlashPalace >= 0) PalaceFlash();

            // 8) 满盘冲击
            if (_an.Shock > 0f) ShockWave();
        }
        catch (Exception e) { GD.PrintErr("[奇门] 绘制失败: " + e.Message); }
    }

    // ============ 投影 ============

    private static Vector2 Pj(Vector2 v) => new(v.X, v.Y * PerspectiveY);

    private static Vector2 Polar(float angle, float radius) =>
        Pj(new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius);

    private float Stage(float start, float end)
    {
        if (_an.OpenT <= start) return 0f;
        if (_an.OpenT >= end) return 1f;
        return (_an.OpenT - start) / MathF.Max(0.0001f, end - start);
    }

    private static float Ease(float t) => t * t * (3f - 2f * t);

    private void Ring(Vector2 c, float rIn, float rOut, Color col, float width)
    {
        const int Seg = 72;
        for (int i = 0; i < Seg; i++)
        {
            float t0 = MathF.Tau * i / Seg;
            float t1 = MathF.Tau * (i + 1) / Seg;
            _ci.DrawLine(c + Polar(t0, rOut), c + Polar(t1, rOut), col, width);
        }
    }

    // ============ 各层 ============

    private void BaguaRing(float angle)
    {
        for (int i = 0; i < 8; i++)
        {
            float p = Ease(Stage(1.30f + i * 0.07f, 1.30f + i * 0.07f + 0.35f));
            if (p <= 0f) continue;

            float dir = -MathF.PI * 0.5f + MathF.Tau * i / 8f + angle;
            var at = _c + Polar(dir, _R * BaguaGlyphR);
            Trigram(at, GuQiMenData.Trigrams[i], MathF.Max(6f, _R * 0.055f), new Color(CBright, _a * p));

            var at2 = _c + Polar(dir + MathF.Tau / 16f, _R * StarR);
            Tiny(at2, GuQiMenData.Stars[i], _a * p * 0.75f);

            // 洛书点阵：八卦外侧，用该卦对应宫的洛书数
            int num = GuQiMenData.Grid[GuQiMenData.PalaceOfTrigram(i)];
            var dotAt = _c + Polar(dir, _R * 0.975f);
            LuoShu(dotAt, num, MathF.Max(1.2f, _R * 0.0135f), CCore, _a * p * 0.9f);
        }
    }

    private void GateRing(float angle)
    {
        for (int i = 0; i < 8; i++)
        {
            float p = Ease(Stage(0.70f + i * 0.06f, 0.70f + i * 0.06f + 0.35f));
            if (p <= 0f) continue;
            float dir = -MathF.PI * 0.5f + MathF.Tau * i / 8f + angle;
            Tiny(_c + Polar(dir, _R * GateR), GuQiMenData.Gates[i], _a * p);
        }
    }

    private float GridHalf => _R * PalaceOuterR * 0.72f;

    private Vector2 PalacePoint(int i)
    {
        float half = GridHalf;
        return _c + Pj(new Vector2(
            -half + 2f * half * ((i % 3) + 0.5f) / 3f,
            -half + 2f * half * ((i / 3) + 0.5f) / 3f));
    }

    private void PalaceGrid()
    {
        float half = GridHalf;
        var frame = new Color(CBright, 0.45f * _a);
        _ci.DrawLine(_c + Pj(new Vector2(-half, -half)), _c + Pj(new Vector2(half, -half)), frame, 1.5f);
        _ci.DrawLine(_c + Pj(new Vector2(half, -half)), _c + Pj(new Vector2(half, half)), frame, 1.5f);
        _ci.DrawLine(_c + Pj(new Vector2(half, half)), _c + Pj(new Vector2(-half, half)), frame, 1.5f);
        _ci.DrawLine(_c + Pj(new Vector2(-half, half)), _c + Pj(new Vector2(-half, -half)), frame, 1.5f);

        for (int k = 1; k <= 2; k++)
        {
            float off = -half + 2f * half * k / 3f;
            var soft = new Color(CBright, 0.22f * _a);
            _ci.DrawLine(_c + Pj(new Vector2(off, -half)), _c + Pj(new Vector2(off, half)), soft, 1f);
            _ci.DrawLine(_c + Pj(new Vector2(-half, off)), _c + Pj(new Vector2(half, off)), soft, 1f);
        }

        for (int i = 0; i < 9; i++)
        {
            float p = Ease(Stage(0.70f + i * 0.06f, 0.70f + i * 0.06f + 0.35f));
            if (p <= 0f) continue;

            var pc = PalacePoint(i);
            bool lit = (GuQiMen.Mask & (1 << i)) != 0;

            if (lit)
            {
                float cellHalf = half / 3f * 0.92f;
                RectPj(pc, cellHalf, new Color(CBright, 0.22f * _a * p));
            }

            // 洛书点阵（点数=该宫洛书数），已亮宫亮色、未亮宫暗色
            float d = MathF.Max(1.8f, _R * 0.022f);
            LuoShu(pc, GuQiMenData.Grid[i], d, lit ? CCore : CDim, _a * p * (lit ? 1f : 0.75f));

            if (lit) _ci.DrawCircle(pc, _R * 0.055f, new Color(CBright, 0.18f * _a * p));
        }
    }

    private void RectPj(Vector2 c, float half, Color col)
    {
        try
        {
            _ci.DrawColoredPolygon(new[]
            {
                c + Pj(new Vector2(-half, -half)),
                c + Pj(new Vector2(half, -half)),
                c + Pj(new Vector2(half, half)),
                c + Pj(new Vector2(-half, half)),
            }, col);
        }
        catch { }
    }

    /// <summary>洛书点阵：奇数实心、偶数空心，贴近古图观感。</summary>
    private void LuoShu(Vector2 center, int num, float d, Color col, float a)
    {
        if (num <= 0 || num >= LuoShuDots.Length) return;
        var pts = LuoShuDots[num];
        float step = d * 2.7f;
        bool solid = (num % 2) == 1;
        foreach (var o in pts)
        {
            var q = center + Pj(new Vector2(o.X * step, o.Y * step));
            if (solid)
            {
                _ci.DrawCircle(q, d, new Color(col, a));
            }
            else
            {
                _ci.DrawCircle(q, d, new Color(col, a * 0.30f));
                Ring(q, d * 0.70f, d, new Color(col, a), 1.2f);
            }
        }
    }

    private void LitLines()
    {
        var col = new Color(CCore, 0.9f * _an.LineGlow * _a);
        foreach (int li in _an.GlowLines)
        {
            if (li < 0 || li >= GuQiMenData.Lines.Length) continue;
            var l = GuQiMenData.Lines[li];
            _ci.DrawLine(PalacePoint(l[0]), PalacePoint(l[1]), col, 2f);
            _ci.DrawLine(PalacePoint(l[1]), PalacePoint(l[2]), col, 2f);
        }
    }

    private void PalaceFlash()
    {
        var pos = PalacePoint(_an.FlashPalace);
        float r = _R * (0.06f + 0.14f * (1f - _an.Flash));
        _ci.DrawCircle(pos, r, new Color(CClash, 0.45f * _an.Flash * _a));
        _ci.DrawCircle(pos, r * 0.55f, new Color(CCore, 0.8f * _an.Flash * _a));
    }

    private void ShockWave()
    {
        float r = _R * (0.4f + 0.75f * (1f - _an.Shock));
        Ring(_c, r * 0.98f, r, new Color(CClash, 0.55f * _an.Shock * _a), 2.5f);
    }

    // ============ 基础图元 ============

    private void Taiji(Vector2 c, float r)
    {
        if (r <= 1f) return;
        _ci.DrawCircle(c, r, new Color(CCore, 0.18f * _a));
        HalfDisc(c, r * 0.92f, -MathF.PI * 0.5f, MathF.PI * 0.5f, new Color(CCore, 0.75f * _a));
        HalfDisc(c, r * 0.92f, MathF.PI * 0.5f, -MathF.PI * 0.5f, new Color(CDeep, 0.85f * _a));
        _ci.DrawCircle(c + Polar(-MathF.PI * 0.5f, r * 0.42f), r * 0.16f, new Color(CDeep, 0.9f * _a));
        _ci.DrawCircle(c + Polar(MathF.PI * 0.5f, r * 0.42f), r * 0.16f, new Color(CCore, 0.9f * _a));
        Ring(c, r * 0.96f, r, new Color(CCore, 0.55f * _a), 1.5f);
    }

    private void HalfDisc(Vector2 c, float r, float a0, float a1, Color col)
    {
        const int Seg = 24;
        var poly = new Vector2[Seg + 1];
        for (int i = 0; i <= Seg; i++)
        {
            float t = a0 + (a1 - a0) * i / Seg;
            poly[i] = c + Polar(t, r);
        }
        try { _ci.DrawColoredPolygon(poly, col); } catch { }
    }

    private void Trigram(Vector2 c, bool[] yao, float w, Color col)
    {
        float h = w * 0.30f;
        float gap = w * 0.55f;
        float halfW = w * 1.15f;
        for (int k = 0; k < 3; k++)
        {
            float y = (1 - k) * gap;
            var p0 = c + Pj(new Vector2(-halfW, -y));
            var p1 = c + Pj(new Vector2(halfW, -y));
            var d0 = c + Pj(new Vector2(-halfW, h - y));
            var d1 = c + Pj(new Vector2(halfW, h - y));
            if (yao[k])
            {
                _ci.DrawColoredPolygon(new[] { p0, p1, d1, d0 }, col);
            }
            else
            {
                float gapHalf = halfW * 0.28f;
                _ci.DrawColoredPolygon(new[]
                {
                    p0, c + Pj(new Vector2(-gapHalf, -y)), c + Pj(new Vector2(-gapHalf, h - y)), d0
                }, col);
                _ci.DrawColoredPolygon(new[]
                {
                    c + Pj(new Vector2(gapHalf, -y)), p1, d1, c + Pj(new Vector2(gapHalf, h - y))
                }, col);
            }
        }
    }

    private void Tiny(Vector2 c, string text, float a)
    {
        if (string.IsNullOrEmpty(text) || _font is null) return;
        int fs = Math.Max(10, (int)(_R * 0.062f));
        float w = fs * (text.Length + 1.2f);
        _ci.DrawString(_font, c + new Vector2(-w * 0.5f, fs * 0.36f), text,
            HorizontalAlignment.Center, w, fs, new Color(CBright, 0.95f * a));
    }
}

/// <summary>面板用的盘面（Control，尺寸由面板容器给）。</summary>
public sealed partial class GuQiMenBoard : Control
{
    private readonly GuQiMenAnim _an = new();
    private readonly GuQiMenPainter _p = new();

    public GuQiMenBoard()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetProcess(true);
    }

    internal void PlayPalaceFlash(int palace) { _an.PlayPalace(palace); QueueRedraw(); }
    internal void PlayLineGlow(List<int> lines) { _an.PlayLines(lines); QueueRedraw(); }
    internal void PlayShock() { _an.PlayShock(); QueueRedraw(); }
    internal void ReplayOpen() { _an.Replay(); QueueRedraw(); }

    public override void _Process(double delta)
    {
        // ★R860：盘面每帧重绘是必要的（自转相位一直在变），但**不可见时完全没必要**。
        //   原来隐藏状态也每帧 Advance + QueueRedraw，等于白烧一次 _Draw。
        // ★R866：加自耗埋点，用来区分"整帧慢"到底是我们的盘拖的还是引擎的。
        long __t = GuFrameProfiler.B();
        try
        {
            if (!IsVisibleInTree()) return;
            // ★R866：极简渲染开着就只画静态帧（不 Advance、不重绘）
            if (GuModSettings.PerfFrugal) return;
            // ★R884：帧时已接近 60fps 时装饰层降半频（30Hz），每帧少提交一次 2D 绘制。
            if (!GuFramePace.DecoDue()) return;
            _an.Advance((float)delta);
            QueueRedraw();
        }
        finally { GuFrameProfiler.E("奇门.Process", __t); }
    }

    public override void _Draw()
    {
        long __t = GuFrameProfiler.B();
        try
        {
            var size = Size;
            if (size.X <= 4f || size.Y <= 4f) return;
            Font? f = null;
            try { f = GetThemeDefaultFont(); } catch { }
            f ??= ThemeDB.FallbackFont;
            _p.Paint(this, size * 0.5f, MathF.Min(size.X, size.Y) * 0.46f, _an, false, 1f, f);
        }
        finally { GuFrameProfiler.E("奇门.Draw", __t); }
    }
}

/// <summary>
/// 盘面特效的静态桥接：规则层（无 UI 引用）通过它请求动画，常驻盘与面板各自注册。
/// </summary>
internal static class GuQiMenVisual
{
    internal static event Action<int>? PalaceFlashed;
    internal static event Action<List<int>>? LinesGlowed;
    internal static event Action? FullBoarded;

    internal static void RequestPalace(int palace)
    {
        try { PalaceFlashed?.Invoke(palace); } catch { }
    }

    internal static void RequestLines(List<int> lines)
    {
        try { LinesGlowed?.Invoke(lines); } catch { }
    }

    internal static void RequestFullBoard()
    {
        try { FullBoarded?.Invoke(); } catch { }
    }
}