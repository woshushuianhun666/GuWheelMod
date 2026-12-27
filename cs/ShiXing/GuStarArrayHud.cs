#nullable enable
// 星阵 HUD · 点亮星位的动画演出（R624，2026-12-21）
// ─────────────────────────────────────────────────────────────
// 参考来源（已核）：露露卡 LulukaMod 的星阵 HUD 是 C# 桥 + GDScript 画，
//   C# 侧 StarArrayUi.cs 只做三件事：①按 Creature 建 Control ②把阵状态序列化成 JSON
//   ③调 set_state_json / play_resolve 让脚本自己去动；真正的动画在 res://Luluka/ui/star_array/star_array.gd。
//   我们的 pck 里没有那个 gd（全盘搜 star_array.gd = 0 命中，Luluka pck 也没落地），
//   所以这里不复刻它的脚本，而是用 C# 的 Control._Draw + 每帧插值把同一套演出重写：
//
//   点亮一颗星的能量曲线（照它的"单星点亮 → 星轨生长 → 满阵爆发"三段节奏）：
//     t∈[0,0.10)  白闪：核心 2.6→1.0 倍，纯白覆盖，做出"点燃"那一瞬
//     t∈[0,0.60)  光环：半径 9→55，线宽 3→0.5，透明度 .85→0
//     t∈[0.03,0.30]  四芒：十字星芒 0→满长（30px），之后回落到 0.65 倍常驻
//     t∈[0,1.2)   余辉：外发光呼吸（sin），常驻
//     t∈[0.10,0.40]  星轨：从上一颗星往这颗星"长"出一条线（draw 进度 0→1）
//     t=0 一瞬     迸溅：16 颗火星，每颗随机方向 40~150 px/s，阻力 0.88，寿命 0.55s
//   满阵：整条星阵过白 0.12s → 冲击波半径 0→260 → 全部星放大 1.35 后淡出 → 清空
//   额外星位（ExtraSlots）出现：新槽位 0→1 弹入，带一圈小涟漪
//
// 为什么不用 Tween：_Draw 里所有量都是"时间函数"，Tween 串 30 个节点反而更乱；
//   Control._Process + QueueRedraw 一目了然，也不吃场景树节点数。
#nullable disable
using System;
using System.Collections.Generic;
using Godot;
using GuShiXing;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>星阵阵位 HUD：星位、星轨、点亮演出、满阵爆发。</summary>
public sealed partial class GuStarArrayHud : Control
{
    // ── 版式（像素，1200p 基准）──
    private const float SlotGap = 92f;
    private const float PanelY = -186f;     // 相对角色头顶再往上抬
    private const float StarBaseR = 9f;

    // ── 星图配色（取自「星图」参考：深靛底 + 玉青辐线 + 青金核心 + 紫霞副色）──
    private static readonly Color Ink = new Color(0.043f, 0.063f, 0.125f);   // #0b1020 深靛
    private static readonly Color Teal = new Color(0.373f, 0.847f, 0.784f);  // #5fd8c8 玉青
    private static readonly Color Gold = new Color(0.910f, 0.788f, 0.541f);  // #e8c98a 青金
    private static readonly Color Violet = new Color(0.796f, 0.698f, 0.949f);// #cbb2f2 紫霞

    private sealed class Slot
    {
        public bool Lit;
        public float T = -1f;          // 点亮后的秒数（<0 = 未点亮）
        public float Appear = 1f;      // 槽位弹入进度 0→1
        public SealKind Kind;
    }

    private sealed class Spark
    {
        public Vector2 Pos, Vel;
        public float Life, Max, Size;
        public Color Col;
    }

    private static GuStarArrayHud _inst;
    private static bool _subscribed;

    private readonly List<Slot> _slots = new List<Slot>();
    private readonly List<Spark> _sparks = new List<Spark>();
    private readonly List<(float t, string text)> _floaters = new List<(float, string)>();

    // ── 周天星斗大阵 · 星图背景（照「阵道结构」HTML 原型的画法：四道天环 + 四象方隅弧 + 北辰星尘 + 天球自转）──
    //   原型取参：环半径比 0.34/0.52/0.60/0.82，环色 #e8c47a α.10（最外 .18）；
    //   四象弧各 90°，东苍龙 #6fd6a8 / 南朱雀 #ff7a6b / 西白虎 #e8ecf4 / 北玄武 #6b86d6，α.35、线宽 2；
    //   星尘 260 颗，r∈[0.92,1.10]R，亮度 0.3+0.3·sin(t/600·sp+ph)，随天球半速反转；天球角速度 0.0006 rad/帧。
    private sealed class AtlasStar { public float A, R, S, Sp, Ph; }
    private AtlasStar[] _atlas;
    private float _spin;

    private float _completeT = -1f;   // 满阵爆发计时
    private float _idleT;             // 用于呼吸
    private float _lastLitAt = -99f;
    private float _time;
    private int _lastKnownSlots = -1;

    // ── 挂载 ────────────────────────────────────────────────
    /// <summary>幂等挂载。异常只打日志，绝不影响战斗。</summary>
    public static void Ensure()
    {
        try
        {
            if (_inst != null && GodotObject.IsInstanceValid(_inst)) return;
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root == null) return;

            var layer = new CanvasLayer { Name = "GuStarArrayLayer", Layer = 88 };
            var hud = new GuStarArrayHud { Name = "GuStarArrayHud" };
            hud.SetAnchorsPreset(LayoutPreset.FullRect);
            hud.MouseFilter = MouseFilterEnum.Ignore;
            layer.AddChild(hud);
            tree.Root.AddChild(layer, false, Node.InternalMode.Disabled);
            _inst = hud;
            GD.Print("[星阵·HUD] 已挂到 /root（GuStarArrayLayer）：星位点亮的闪白/光环/四芒/火星/星轨 + 满阵爆发");
        }
        catch (Exception e) { GD.PrintErr("[星阵·HUD] 挂载失败: " + e.Message); }
    }

    public override void _Ready()
    {
        if (_atlas == null)
        {
            var rnd = new RandomNumberGenerator { Seed = 20261221UL };
            _atlas = new AtlasStar[260];
            for (int i = 0; i < _atlas.Length; i++)
                _atlas[i] = new AtlasStar
                {
                    A = rnd.Randf() * Mathf.Tau,
                    R = 0.92f + rnd.Randf() * 0.18f,
                    S = 0.4f + rnd.Randf() * 1.4f,
                    Sp = 0.05f + rnd.Randf() * 0.15f,
                    Ph = rnd.Randf() * Mathf.Tau,
                };
        }
        if (_subscribed) return;
        StarArray.SealLit += OnSealLit;
        StarArray.Cleared += OnCleared;
        _subscribed = true;
    }

    public override void _ExitTree()
    {
        if (!_subscribed) return;
        StarArray.SealLit -= OnSealLit;
        StarArray.Cleared -= OnCleared;
        _subscribed = false;
        if (ReferenceEquals(_inst, this)) _inst = null;
    }

    // ── 事件 ────────────────────────────────────────────────
    private void OnSealLit(Seal seal, int completed)
    {
        _lastLitAt = _time;
        SyncSlots();

        if (completed > 0)
        {
            // 这一枚是被"取走去结算"的，不再占星位：直接播满阵爆发
            _completeT = 0f;
            PushFloater("星阵已成");
            for (int i = 0; i < _slots.Count; i++)
            {
                if (!_slots[i].Lit) continue;
                float n = _slots.Count;
                float totalW = (n - 1) * SlotGap;
                SpawnAt(new Vector2(_anchor.X - totalW * 0.5f + i * SlotGap, _anchor.Y), KindColor(_slots[i].Kind));
            }
            return;
        }

        for (int i = 0; i < _slots.Count; i++)
        {
            if (_slots[i].Lit) continue;
            _slots[i].Lit = true;
            _slots[i].T = 0f;
            _slots[i].Kind = seal != null ? seal.Kind : SealKind.Dawn;
            break;
        }
    }

    private void OnCleared()
    {
        foreach (var s in _slots) { s.Lit = false; s.T = -1f; }
        _completeT = -1f;
    }

    private void SyncSlots()
    {
        int want = Math.Max(1, GuShiXingBridge.Array?.Slots ?? 3);
        while (_slots.Count < want) _slots.Add(new Slot { Appear = 0f });
        while (_slots.Count > Math.Max(3, want)) _slots.RemoveAt(_slots.Count - 1);
        _lastKnownSlots = want;
    }

    // ── 每帧 ────────────────────────────────────────────────
    public override void _Process(double d)
    {
        try
        {
            float dt = (float)d;
            // ★R866：极简渲染开着就不再驱动自转与重绘（数值/点亮状态仍由钩子更新）
            if (GuModSettings.PerfFrugal) return;
            // ★R884：帧时已接近 60fps 时装饰层降半频（30Hz），每帧少提交一次 2D 绘制。
            if (!GuZhenRenWujiGuzhenrenChar.GuFramePace.DecoDue()) return;
            _time += dt;
            _idleT += dt;
            _spin += dt * 0.036f;   // 天球自转：0.0006 rad/帧 × 60fps
            // ★R860：原来是**无条件** QueueRedraw()（每个 HUD 都每帧重绘，即使一个星位都没亮），
            //   在 60fps 下等于白烧一次 _Draw。改成只在"真有东西在动"时才请求重绘：
            //   完成闪光、槽位弹入、点亮计时、火星、飘字、或者有星位亮着（需要跟随角色）。
            //   注意：Visible 仍然不碰——之前踩过 Visible=false 会让 CanvasItem 停画、动画冻在首帧。
            bool anim = false;

            if (_completeT >= 0f) { _completeT += dt; anim = true; }

            // 槽位弹入
            foreach (var s in _slots) if (s.Appear < 1f) { s.Appear = Mathf.Min(1f, s.Appear + dt * 4.5f); anim = true; }
            // 点亮计时
            foreach (var s in _slots) if (s.Lit && s.T >= 0f) { s.T += dt; anim = true; }

            // 火星
            if (_sparks.Count > 0) anim = true;
            for (int i = _sparks.Count - 1; i >= 0; i--)
            {
                var p = _sparks[i];
                p.Life -= dt;
                if (p.Life <= 0f) { _sparks.RemoveAt(i); continue; }
                p.Pos += p.Vel * dt;
                p.Vel *= Mathf.Pow(0.88f, dt * 60f);
            }
            // 飘字
            if (_floaters.Count > 0) anim = true;
            for (int i = _floaters.Count - 1; i >= 0; i--)
            {
                var f = _floaters[i];
                float nt = f.t + dt;
                if (nt > 1.4f) { _floaters.RemoveAt(i); continue; }
                _floaters[i] = (nt, f.text);
            }

            bool hasSeal = (_slots.Exists(s => s.Lit)) || (GuShiXingBridge.Array != null && GuShiXingBridge.Array.Array.Count > 0);
            bool linger = (_time - _lastLitAt) < 2.2f || _completeT >= 0f;
            if (!(hasSeal || linger || anim)) return;   // 不再用 Visible 开关（会让 CanvasItem 停画、动画冻在首帧）

            UpdateAnchor();
            QueueRedraw();
        }
        catch { }
    }

    private Vector2 _anchor = new Vector2(-9999, -9999);

    /// <summary>仅供离线预览脚本钉住画布锚点（游戏内由角色位置每帧驱动）。</summary>
    public void SetPreviewAnchor(Vector2 p) => _anchor = p;

    /// <summary>离线预览调试：打印各星位状态。</summary>
    public string DebugState()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("slots=").Append(_slots.Count).Append(" vis=").Append(Visible).Append(" anchor=").Append(_anchor).Append(" | ");
        foreach (var s in _slots) sb.Append(s.Lit ? "L" : "-").Append(s.T.ToString("0.00")).Append("(").Append(s.Kind).Append(") ");
        return sb.ToString();
    }

    private void UpdateAnchor()
    {
        try
        {
            var room = NCombatRoom.Instance;
            if (room == null) return;
            var p = Hok.Core.HokApi.LocalPlayer() as Player;
            var creature = p?.Creature;
            if (creature == null) return;
            var node = room.GetCreatureNode(creature);
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            Vector2 screen = node.GetGlobalTransformWithCanvas().Origin;
            _anchor = new Vector2(screen.X, screen.Y + PanelY);
        }
        catch { }
    }

    // ── 绘制 ────────────────────────────────────────────────
    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        if (font == null) return;

        float n = Math.Max(1, _slots.Count);
        float totalW = (n - 1) * SlotGap;
        float baseX = _anchor.X - totalW * 0.5f;
        float baseY = _anchor.Y;
        const float R = StarBaseR;

        // ── 周天星斗大阵背景：点亮越多，星图越"显形"；满阵爆发时随冲击波淡出 ──
        int litCount = 0;
        for (int i = 0; i < _slots.Count; i++) if (_slots[i].Lit) litCount++;
        float atlasA = Mathf.Clamp(litCount / 3f, 0f, 1f);
        if (_completeT >= 0f) atlasA *= Mathf.Clamp(1f - _completeT / 0.90f, 0f, 1f);
        if (atlasA > 0.02f)
        {
            float atlasR = Mathf.Max(112f, totalW * 0.5f + 66f);
            DrawAtlasBackdrop(new Vector2(baseX + totalW * 0.5f, baseY), atlasR, atlasA);
        }

        // 满阵爆发：六芒星阵 + 三重薄环（照参考星图的「环 + 辐条」语汇，刻意不用大面积白罩）
        if (_completeT >= 0f && _completeT < 1.1f)
        {
            float k = Mathf.Clamp(_completeT / 0.75f, 0f, 1f);
            float e = 1f - Mathf.Pow(1f - k, 3f);
            float cx = baseX + totalW * 0.5f;
            var ctr = new Vector2(cx, baseY);

            // 三重薄环，速度递减
            DrawArc(ctr, 10f + 260f * e, 0f, Mathf.Tau, 96, new Color(Ink.R, Ink.G, Ink.B, 0.55f * (1f - k)), 1.6f, true);
            DrawArc(ctr, 8f + 190f * e, 0f, Mathf.Tau, 80, new Color(Teal.R, Teal.G, Teal.B, 0.65f * (1f - k)), 1.2f, true);
            DrawArc(ctr, 6f + 120f * e, 0f, Mathf.Tau, 64, new Color(Gold.R, Gold.G, Gold.B, 0.75f * (1f - k)), 1.0f, true);

            // 六芒：两个三角形反向旋转展开
            float hexR = 14f + 96f * e;
            for (int tri = 0; tri < 2; tri++)
            {
                float baseAng = Mathf.Pi * 0.5f * (tri == 0 ? 1f : -1f) + _idleT * 0.6f * (tri == 0 ? 1f : -1f);
                for (int q = 0; q < 3; q++)
                {
                    float a0 = baseAng + Mathf.Tau * q / 3f;
                    float a1 = baseAng + Mathf.Tau * (q + 1) / 3f;
                    DrawLine(ctr + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * hexR,
                             ctr + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * hexR,
                             new Color(Gold.R, Gold.G, Gold.B, 0.55f * (1f - k)), 1.4f, true);
                }
            }

            // 中心核光（同心圆叠出来的柔和径向光，非矩形）
            float flash = Mathf.Clamp(1f - _completeT / 0.30f, 0f, 1f);
            if (flash > 0f)
            {
                for (int g = 5; g >= 1; g--)
                    DrawCircle(ctr, 8f + 9f * g, new Color(Gold.R, Gold.G, Gold.B, 0.05f * flash / g * 3f), true, -1f, true);
                DrawCircle(ctr, 7f, new Color(1f, 0.99f, 0.95f, 0.85f * flash), true, -1f, true);
            }
        }

        // 星轨（先画线，星星压在上面）
        for (int i = 1; i < _slots.Count; i++)
        {
            var a = _slots[i - 1];
            var b = _slots[i];
            if (!b.Lit) continue;
            float prog = a.Lit ? Mathf.Clamp((b.T - 0.10f) / 0.30f, 0f, 1f) : 0f;
            Vector2 pa = new Vector2(baseX + (i - 1) * SlotGap, baseY);
            Vector2 pb = new Vector2(baseX + i * SlotGap, baseY);
            Vector2 mid = pa.Lerp(pb, prog);
            float alpha = 0.22f + 0.55f * prog;
            // 星轨：玉青细线 + 双向渐隐（照参考星图里「辐条越靠外越淡」的画法）
            DrawLine(pa, mid, new Color(Teal.R, Teal.G, Teal.B, alpha * 0.30f), 5f, true);
            DrawLine(pa, mid, new Color(0.82f, 0.97f, 0.94f, alpha * 0.92f), 1.3f, true);
            if (prog >= 0.999f)
            {
                // 星轨流光：一颗玉青彗星 + 三节拖尾
                float k = Mathf.PosMod(_time * 0.5f + i * 0.25f, 1f);
                for (int tail = 3; tail >= 1; tail--)
                {
                    float kk = Mathf.Max(0f, k - 0.045f * tail);
                    Vector2 tp = pa.Lerp(pb, kk);
                    DrawCircle(tp, 2.6f - 0.5f * tail, new Color(Teal.R, Teal.G, Teal.B, 0.20f - 0.05f * tail), true, -1f, true);
                }
                Vector2 sp = pa.Lerp(pb, k);
                DrawCircle(sp, 6.5f, new Color(Teal.R, Teal.G, Teal.B, 0.14f), true, -1f, true);
                DrawCircle(sp, 2.2f, new Color(0.93f, 1f, 0.98f, 0.95f), true, -1f, true);
            }
        }

        // 逐星
        for (int i = 0; i < _slots.Count; i++)
        {
            var s = _slots[i];
            Vector2 c = new Vector2(baseX + i * SlotGap, baseY);
            float appear = EaseOutBack(s.Appear);

            if (!s.Lit)
            {
                // 空位：虚线环 + 冷点
                float pr = 1f + 0.06f * Mathf.Sin(_idleT * 1.6f + i);
                int seg = 12;
                for (int q = 0; q < seg; q += 2)
                {
                    float a0 = Mathf.Tau * q / seg;
                    float a1 = Mathf.Tau * (q + 1) / seg;
                    DrawArc(c, (R + 5f) * pr * appear, a0, a1, 6, new Color(Teal.R, Teal.G, Teal.B, 0.20f), 1f);
                }
                DrawCircle(c, 2.2f * appear, new Color(Teal.R, Teal.G, Teal.B, 0.28f), true, -1f, true);
                continue;
            }

            float t = Mathf.Max(0f, s.T);
            Color tint = KindColor(s.Kind);

            // 余辉（常驻呼吸）
            float breathe = 0.55f + 0.45f * Mathf.Sin(_idleT * 2.1f + i * 0.9f);
            for (int g = 3; g >= 1; g--)
                DrawCircle(c, (R + 7f * g) * (0.9f + 0.10f * breathe), new Color(tint.R, tint.G, tint.B, 0.040f * breathe / g), true, -1f, true);

            // ① 点亮环：两道薄环先后扩散（参考星图的同心细环，不用厚光环）
            if (t < 0.95f)
            {
                float k1 = Mathf.Clamp(t / 0.70f, 0f, 1f);
                float e1 = 1f - Mathf.Pow(1f - k1, 2.2f);
                DrawArc(c, R * 1.15f + 30f * e1, 0f, Mathf.Tau, 56,
                    new Color(Teal.R, Teal.G, Teal.B, 0.80f * (1f - k1)), 1.6f, true);

                float k2 = Mathf.Clamp((t - 0.10f) / 0.80f, 0f, 1f);
                if (k2 > 0f)
                {
                    float e2 = 1f - Mathf.Pow(1f - k2, 2.2f);
                    DrawArc(c, R * 1.05f + 17f * e2, 0f, Mathf.Tau, 40,
                        new Color(tint.R, tint.G, tint.B, 0.75f * (1f - k2)), 1.1f, true);
                }
            }

            // ② 辐条：12 条玉青短线向外生长，端点光点外移（这是与别家「四芒十字」最明显的区别）
            float spokeK = Mathf.Clamp((t - 0.04f) / 0.34f, 0f, 1f);
            if (spokeK > 0f)
            {
                float grow = EaseOutCubic(spokeK);
                float fade = 1f - Mathf.Clamp((t - 0.34f) / 0.38f, 0f, 1f); // 长满后 0.38s 淡出
                if (fade > 0.01f)
                {
                    for (int q = 0; q < 12; q++)
                    {
                        float ang = Mathf.Tau * q / 12f + 0.13f;
                        Vector2 d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                        float inner = R * 0.95f;
                        float outer = R * 0.95f + (7f + 9f * grow) * grow;
                        DrawLine(c + d * inner, c + d * outer,
                            new Color(Teal.R, Teal.G, Teal.B, 0.60f * fade), 1.1f, true);
                        // 端点光点随生长外移
                        Vector2 dp = c + d * (inner + (outer - inner) * Mathf.PosMod(t * 2.6f + q * 0.083f, 1f));
                        DrawCircle(dp, 2.6f, new Color(Teal.R, Teal.G, Teal.B, 0.13f * fade), true, -1f, true);
                        DrawCircle(dp, 1.0f, new Color(0.94f, 1f, 0.99f, 0.85f * fade), true, -1f, true);
                    }
                }
            }

            // ③ 常驻星体：外薄环 + 内薄环 + 8 枚刻痕（缓慢旋转）+ 星核
            float stable = Mathf.Clamp((t - 0.12f) / 0.45f, 0f, 1f);
            if (stable > 0.01f)
            {
                float pulse = 1f + 0.03f * Mathf.Sin(_idleT * 1.7f + i);
                DrawArc(c, R * 1.95f * pulse * appear, 0f, Mathf.Tau, 44,
                    new Color(tint.R, tint.G, tint.B, 0.40f * stable * appear), 0.9f, true);
                DrawArc(c, R * 1.32f * appear, 0f, Mathf.Tau, 32,
                    new Color(tint.R, tint.G, tint.B, 0.26f * stable * appear), 0.8f, true);

                for (int q = 0; q < 8; q++)
                {
                    float ang = Mathf.Tau * q / 8f + _idleT * 0.28f;
                    Vector2 d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                    DrawLine(c + d * (R * 1.72f), c + d * (R * 1.95f),
                        new Color(Gold.R, Gold.G, Gold.B, 0.34f * stable * appear), 0.9f, true);
                }
            }

            // 星核（点燃瞬间白闪 + 回弹）
            float coreK = Mathf.Clamp(t / 0.22f, 0f, 1f);
            float scale = EaseOutBack(coreK) * (1f + 1.6f * Mathf.Clamp(1f - t / 0.10f, 0f, 1f));
            scale *= appear;
            if (_completeT >= 0f && _completeT < 0.5f)
                scale *= 1f + 0.35f * Mathf.Sin(Mathf.Clamp(_completeT / 0.5f, 0f, 1f) * Mathf.Pi);

            DrawCircle(c, R * 1.90f * scale, new Color(tint.R, tint.G, tint.B, 0.09f), true, -1f, true);
            DrawCircle(c, R * 1.15f * scale, new Color(tint.R, tint.G, tint.B, 0.26f), true, -1f, true);
            DrawCircle(c, R * 0.95f * scale, new Color(tint.R, tint.G, tint.B, 0.55f), true, -1f, true);
            DrawCircle(c, R * 0.66f * scale, new Color(1f, 0.99f, 0.96f, 0.98f), true, -1f, true);

            // 星名（点亮 0.3s 后浮出）
            float nameA = Mathf.Clamp((t - 0.30f) / 0.35f, 0f, 1f);
            if (nameA > 0.01f)
            {
                string nm = SealNames.Title(s.Kind);
                if (string.IsNullOrEmpty(nm)) nm = "星";
                // 描边底衬，避免压在浅色场景上看不清
                DrawString(font, new Vector2(c.X - 43f, c.Y + R + 23f), nm,
                    HorizontalAlignment.Center, 86f, 14,
                    new Color(0f, 0f, 0f, nameA * 0.55f));
                DrawString(font, new Vector2(c.X - 44f, c.Y + R + 22f), nm,
                    HorizontalAlignment.Center, 88f, 14,
                    new Color(0.95f, 0.97f, 1f, nameA * 0.92f));
            }
        }

        // 火星
        foreach (var p in _sparks)
        {
            float a = Mathf.Clamp(p.Life / p.Max, 0f, 1f);
            DrawCircle(p.Pos, p.Size * (0.4f + 0.6f * a), new Color(p.Col.R, p.Col.G, p.Col.B, a), true, -1f, true);
        }

        // 飘字
        foreach (var (t, text) in _floaters)
        {
            float a = 1f - Mathf.Clamp((t - 0.7f) / 0.7f, 0f, 1f);
            float up = 34f * EaseOutCubic(Mathf.Clamp(t / 1.2f, 0f, 1f));
            DrawString(font, new Vector2(baseX - 60f, baseY - 46f - up), text,
                HorizontalAlignment.Center, totalW + 120f, 17,
                new Color(1f, 0.94f, 0.78f, a * 0.95f));
        }
    }

    // ── 周天星斗大阵（星图背景）────────────────────────────────
    private void DrawAtlasBackdrop(Vector2 ctr, float R, float a)
    {
        if (a <= 0.015f) return;

        // ① 四道天环：赤道 0.34 / 黄道 0.52 / 白道 0.60 / 天极 0.82（最外一环更实一点）
        float[] rings = { 0.34f, 0.52f, 0.60f, 0.82f };
        for (int i = 0; i < rings.Length; i++)
        {
            float al = (i == rings.Length - 1 ? 0.18f : 0.10f) * a;
            DrawArc(ctr, R * rings[i], 0f, Mathf.Tau, 84, new Color(Gold.R, Gold.G, Gold.B, al), 1f, true);
        }

        // ② 四象方隅弧：每象 90°，各承一色（东苍龙／南朱雀／西白虎／北玄武）
        DrawArc(ctr, R * 0.82f, Mathf.Pi * 0.75f, Mathf.Pi * 1.25f, 26,
            new Color(0.435f, 0.839f, 0.659f, 0.35f * a), 2f, true);
        DrawArc(ctr, R * 0.82f, -Mathf.Pi * 0.75f, -Mathf.Pi * 0.25f, 26,
            new Color(1f, 0.478f, 0.42f, 0.35f * a), 2f, true);
        DrawArc(ctr, R * 0.82f, -Mathf.Pi * 0.25f, Mathf.Pi * 0.25f, 26,
            new Color(0.910f, 0.925f, 0.957f, 0.35f * a), 2f, true);
        DrawArc(ctr, R * 0.82f, Mathf.Pi * 0.25f, Mathf.Pi * 0.75f, 26,
            new Color(0.42f, 0.525f, 0.839f, 0.35f * a), 2f, true);

        // ③ 北辰星尘：260 颗，半径 0.92~1.10R，各自呼吸，随天球半速（反向）缓慢巡行
        if (_atlas != null)
        {
            float spinB = -_spin * 0.5f;
            for (int i = 0; i < _atlas.Length; i++)
            {
                var s = _atlas[i];
                float ang = s.A + spinB;
                Vector2 p = ctr + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (R * s.R);
                float tw = 0.30f + 0.30f * Mathf.Sin(_time * s.Sp * 10f + s.Ph);
                DrawCircle(p, s.S, new Color(0.78f, 0.84f, 1f, tw * a), true, -1f, true);
            }
        }

        // ④ 天球刻痕：8 道径向细线，随天球自转（与内圈刻痕反向，观感像两层星轨）
        for (int q = 0; q < 8; q++)
        {
            float ang = Mathf.Tau * q / 8f + _spin;
            Vector2 d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            DrawLine(ctr + d * (R * 0.82f), ctr + d * (R * 0.96f),
                new Color(Gold.R, Gold.G, Gold.B, 0.16f * a), 1f, true);
        }
    }

    // ── 小工具 ──────────────────────────────────────────────
    private void SpawnAt(Vector2 c, Color tint)
    {
        var rnd = new RandomNumberGenerator();
        rnd.Randomize();
        for (int i = 0; i < 16; i++)
        {
            float ang = rnd.RandfRange(0f, Mathf.Tau);
            float sp = rnd.RandfRange(40f, 150f);
            _sparks.Add(new Spark
            {
                Pos = c,
                Vel = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * sp,
                Life = 0.55f, Max = 0.55f,
                Size = rnd.RandfRange(1.2f, 2.6f),
                Col = i % 3 == 0 ? Colors.White : tint,
            });
        }
    }

    private void PushFloater(string text) => _floaters.Add((0f, text));

    /// <summary>星印配色：统一到「星图」调色板（深靛底／玉青／青金／紫霞）。</summary>
    private static Color KindColor(SealKind k)
    {
        switch (k)
        {
            case SealKind.Nova: return new Color(0.94f, 0.84f, 0.62f);   // 青金
            case SealKind.Eclipse: return new Color(0.80f, 0.70f, 0.95f);// 紫霞
            case SealKind.Prism: return new Color(0.55f, 0.93f, 0.87f);  // 玉青
            case SealKind.Mirror: return new Color(0.80f, 0.86f, 0.92f); // 银蓝
            case SealKind.Gemini: return new Color(0.95f, 0.75f, 0.85f); // 粉紫
            case SealKind.Wish: return new Color(0.98f, 0.90f, 0.68f);   // 暖金
            case SealKind.Lily: return new Color(0.72f, 0.95f, 0.82f);   // 青绿
            default: return new Color(0.95f, 0.90f, 0.78f);              // 米金
        }
    }

    private static float EaseOutCubic(float x) => 1f - Mathf.Pow(1f - x, 3f);

    private static float EaseOutBack(float x)
    {
        const float c1 = 1.70158f, c3 = 2.70158f;
        float p = Mathf.Clamp(x, 0f, 1f) - 1f;
        return 1f + c3 * p * p * p + c1 * p * p;
    }
}

/// <summary>战斗开始就挂 HUD（照工程既有 Harmony 口径，独立成类，不掺别的补丁）。</summary>
[HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.BeforeCombatStart))]
internal static class GuStarArrayHudBoot
{
#pragma warning disable IDE0051
    private static void Postfix()
    {
        try { GuStarArrayHud.Ensure(); } catch { }
    }
}





