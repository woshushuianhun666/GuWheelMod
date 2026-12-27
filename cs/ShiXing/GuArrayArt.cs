#nullable enable
// 阵道美术资产库（2026-12-21 R627）
// ─────────────────────────────────────────────────────────────
// 用途：把「周天星斗大阵」这套视觉从 HUD 里抽出来，变成**任何界面都能直接调用**的绘制资产：
//   星阵 HUD（战斗头顶浮条）、阵道玉简面板（全屏星图）、以后的卡面/事件/结局演出都调这一份。
//
// 取参来源（已核）：用户给的「阵道结构」网页（app_17mdye4drk6）内嵌的周天星斗大阵画布，
//   解码后落在 D:\DoubaoMod\03_中间产物\阵道结构_源码\star_atlas_view.html。
//   四道天环 0.34/0.52/0.60/0.82；四象方隅弧各 90°，α.35、线宽 2；
//   北辰星尘 260 颗，r∈[0.92,1.10]R，亮度 0.3+0.3·sin(sp·t+ph)；天球 0.0006 rad/帧。
//
// ⚠ 约定：本文件只画「阵图语汇」，不含任何交互与布局；所有坐标以传入的圆心 + 半径为准，
//   这样同一套资产在 HUD（半径 ~112px）和全屏面板（半径 ~260px）都成立。
#nullable disable
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>阵道美术资产：调色板 + 星图/星位/法阵的绘制原语。纯静态、无状态，可直接复用。</summary>
public static class GuArrayArt
{
    // ── 星图调色（深靛底 + 玉青辐线 + 青金核心 + 紫霞副色）──
    public static readonly Color Ink = new(0.043f, 0.063f, 0.125f);    // #0b1020
    public static readonly Color Teal = new(0.373f, 0.847f, 0.784f);   // #5fd8c8
    public static readonly Color Gold = new(0.910f, 0.788f, 0.541f);   // #e8c98a
    public static readonly Color Violet = new(0.796f, 0.698f, 0.949f); // #cbb2f2
    public static readonly Color Silver = new(0.80f, 0.86f, 0.92f);

    /// <summary>四象配色：东苍龙（木·青）／南朱雀（火·朱）／西白虎（金·白）／北玄武（水·玄）。</summary>
    public static readonly Color Azure = new(0.435f, 0.839f, 0.659f);   // #6fd6a8
    public static readonly Color Vermil = new(1f, 0.478f, 0.42f);       // #ff7a6b
    public static readonly Color White = new(0.910f, 0.925f, 0.957f);   // #e8ecf4
    public static readonly Color Black = new(0.42f, 0.525f, 0.839f);    // #6b86d6

    /// <summary>四道天环的半径比（赤道 / 黄道 / 白道 / 天极）。</summary>
    public static readonly float[] RingRatios = { 0.34f, 0.52f, 0.60f, 0.82f };

    /// <summary>四象弧的起止角（弧度）与配色，顺序：东、南、西、北。</summary>
    public static (float A0, float A1, Color C)[] Quadrants() => new[]
    {
        (Mathf.Pi * 0.75f, Mathf.Pi * 1.25f, Azure),
        (-Mathf.Pi * 0.75f, -Mathf.Pi * 0.25f, Vermil),
        (-Mathf.Pi * 0.25f, Mathf.Pi * 0.25f, White),
        (Mathf.Pi * 0.25f, Mathf.Pi * 0.75f, Black),
    };

    /// <summary>
    /// 画一整座「周天星斗大阵」底盘：四道天环 + 四象方隅弧 + 天球刻痕（+ 可选北辰星尘）。
    /// spin 为天球自转角（弧度），alpha 为整体透明度。
    /// </summary>
    public static void DrawAtlas(CanvasItem ci, Vector2 ctr, float R, float alpha, float spin,
        float time, bool stardust, float dustAlpha = 0.6f)
    {
        if (alpha <= 0.015f) return;

        // ① 四道天环
        for (int i = 0; i < RingRatios.Length; i++)
        {
            float al = (i == RingRatios.Length - 1 ? 0.18f : 0.10f) * alpha;
            ci.DrawArc(ctr, R * RingRatios[i], 0f, Mathf.Tau, 96,
                new Color(Gold.R, Gold.G, Gold.B, al), 1f, true);
        }

        // ② 四象方隅弧
        foreach (var q in Quadrants())
            ci.DrawArc(ctr, R * 0.82f, q.A0, q.A1, 26, new Color(q.C.R, q.C.G, q.C.B, 0.35f * alpha), 2f, true);

        // ③ 天球刻痕：8 道径向细线，随天球走
        for (int q = 0; q < 8; q++)
        {
            float ang = Mathf.Tau * q / 8f + spin;
            var d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            ci.DrawLine(ctr + d * (R * 0.82f), ctr + d * (R * 0.96f),
                new Color(Gold.R, Gold.G, Gold.B, 0.16f * alpha), 1f, true);
        }

        // ④ 北辰星尘：确定性散点（不用随机，保证每帧一致）
        if (!stardust) return;
        for (int i = 0; i < 260; i++)
        {
            float a = Frac(i * 0.6180339887f + 0.137f) * Mathf.Tau;
            float rr = 0.92f + Frac(i * 0.7548776662f + 0.311f) * 0.18f;
            float size = 0.4f + Frac(i * 0.4142135624f + 0.721f) * 1.4f;
            float sp = 0.05f + Frac(i * 0.3183098862f) * 0.15f;
            float ph = Frac(i * 0.2718281828f) * Mathf.Tau;
            float ang = a - spin * 0.5f;
            var p = ctr + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (R * rr);
            float tw = 0.30f + 0.30f * Mathf.Sin(time * sp * 10f + ph);
            ci.DrawCircle(p, size, new Color(0.78f, 0.84f, 1f, tw * alpha * dustAlpha), true, -1f, true);
        }
    }

    /// <summary>
    /// 画一颗星位（节点）：径向辉光 + 星体 + 白边细环。
    /// hot=true 时放大 + 加一圈外环，用于「选中/点亮」态。
    /// </summary>
    public static void DrawNode(CanvasItem ci, Vector2 c, float r, Color tint, bool hot, float time)
    {
        float rad = r * (hot ? 1.35f : 1f);
        float pulse = hot ? 1f + 0.10f * Mathf.Sin(time * 4f) : 1f;

        // 辉光：三层同心圆叠出柔和径向光（CanvasItem 没有径向渐变，同心圆最省）
        for (int g = 3; g >= 1; g--)
            ci.DrawCircle(c, rad * (1.6f + 0.55f * g) * pulse,
                new Color(tint.R, tint.G, tint.B, 0.26f / (g + 1) * 0.55f), true, -1f, true);

        ci.DrawCircle(c, rad, tint, true, -1f, true);
        ci.DrawCircle(c, rad * 0.55f, new Color(1f, 0.99f, 0.96f, 0.92f), true, -1f, true);
        ci.DrawArc(c, rad * 1.55f * pulse, 0f, Mathf.Tau, 28,
            new Color(1f, 1f, 1f, hot ? 0.55f : 0.30f), 1f, true);
    }

    /// <summary>两星之间的星轨（玉青细线 + 内外双线，越靠中越实）。</summary>
    public static void DrawTrack(CanvasItem ci, Vector2 a, Vector2 b, float progress, float alpha)
    {
        if (progress <= 0f) return;
        Vector2 mid = a.Lerp(b, Mathf.Clamp(progress, 0f, 1f));
        ci.DrawLine(a, mid, new Color(Teal.R, Teal.G, Teal.B, alpha * 0.30f), 5f, true);
        ci.DrawLine(a, mid, new Color(0.82f, 0.97f, 0.94f, alpha * 0.92f), 1.3f, true);
    }

    /// <summary>满阵法阵：三重薄环 + 两个反向旋转的三角（六芒）+ 中心核光。k∈[0,1] 为爆发进度。</summary>
    public static void DrawBurstArray(CanvasItem ci, Vector2 ctr, float k, float time, float R = 1f)
    {
        float e = 1f - Mathf.Pow(1f - Mathf.Clamp(k, 0f, 1f), 3f);
        float fade = 1f - Mathf.Clamp(k, 0f, 1f);

        ci.DrawArc(ctr, (10f + 260f * e) * R, 0f, Mathf.Tau, 96, new Color(Ink.R, Ink.G, Ink.B, 0.55f * fade), 1.6f, true);
        ci.DrawArc(ctr, (8f + 190f * e) * R, 0f, Mathf.Tau, 80, new Color(Teal.R, Teal.G, Teal.B, 0.65f * fade), 1.2f, true);
        ci.DrawArc(ctr, (6f + 120f * e) * R, 0f, Mathf.Tau, 64, new Color(Gold.R, Gold.G, Gold.B, 0.75f * fade), 1f, true);

        float hexR = (14f + 96f * e) * R;
        for (int tri = 0; tri < 2; tri++)
        {
            float baseAng = Mathf.Pi * 0.5f * (tri == 0 ? 1f : -1f) + time * 0.6f * (tri == 0 ? 1f : -1f);
            for (int q = 0; q < 3; q++)
            {
                float a0 = baseAng + Mathf.Tau * q / 3f;
                float a1 = baseAng + Mathf.Tau * (q + 1) / 3f;
                ci.DrawLine(ctr + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * hexR,
                            ctr + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * hexR,
                            new Color(Gold.R, Gold.G, Gold.B, 0.55f * fade), 1.4f, true);
            }
        }

        for (int g = 5; g >= 1; g--)
            ci.DrawCircle(ctr, (8f + 9f * g) * R, new Color(Gold.R, Gold.G, Gold.B, 0.05f * fade * 3f / g), true, -1f, true);
        ci.DrawCircle(ctr, 7f * R, new Color(1f, 0.99f, 0.95f, 0.85f * fade), true, -1f, true);
    }

    /// <summary>画一条带底衬的文字（星名/星官名），自动压一层黑边保证在浅色场景可读。</summary>
    public static void DrawLabel(CanvasItem ci, Font font, Vector2 at, string text, int size, float alpha,
        HorizontalAlignment align = HorizontalAlignment.Center, float width = -1f)
    {
        if (alpha <= 0.01f || string.IsNullOrEmpty(text)) return;
        ci.DrawString(font, at + new Vector2(1f, 1f), text, align, width, size, new Color(0f, 0f, 0f, alpha * 0.55f));
        ci.DrawString(font, at, text, align, width, size, new Color(0.95f, 0.97f, 1f, alpha));
    }

    private static float Frac(float x) => x - Mathf.Floor(x);
}
