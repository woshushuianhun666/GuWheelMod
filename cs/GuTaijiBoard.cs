// 蛊界·赵怀真脚下两仪八卦盘（2026-12-01 新增）。
//
// 视觉参考：王者荣耀 S46「赵怀真玩法升级」演示里的被动效果——
//   角色脚下浮现**蓝色太极双鱼**，外扩一圈**淡金光环**，整体缓慢自转 + 呼吸脉动。
// 用户给的素材：C:\Users\15821\Downloads\赵怀真脚下两仪八卦动画。游戏技能升级对比图\
//
// ── 与既有 GuQiMenField（八卦洛书盘）的关系 ──
// 两者**互不复用状态**，各自独立：洛书盘是玩法盘（落宫/成线/满盘，跟遗物绑定），
// 本文件只做「赵怀真被动」的**纯视觉装饰**，不带任何数值与规则，永远挂在角色脚下。
// 复用点只有三处工程经验（都是踩坑换来的）：
//   ① 必须 Node2D + 局部坐标 + 常量半径（Control 会被容器布局压成 0 尺寸 ⇒ 静默看不见）；
//   ② 挂 NCreature 后要 MoveChild(this, 0) + ZIndex=-1，才画在角色贴图背后；
//   ③ Godot 派生类必须 partial 顶层类、构造函数无参（用 Init 传参）。
//
// ── 为什么是程序化矢量绘制 ──
// 杀戮尖塔2 是纯 2D（Godot 4 + C#），没有 3D 模型与骨骼动画管线。
// 王者那种角色模型/法器/符剑做不了；但「脚下法阵」这类**纯平面发光图形**可以 1:1 还原观感，
// 因为它的本质就是圆、弧、多边形、透明度与自转相位——全都能量化绘制。
#nullable enable
using System;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>两仪盘的动画状态机（开阵进度、自转相位、呼吸与扫光）。</summary>
internal sealed class GuTaijiAnim
{
    /// <summary>开阵时长（秒）：从脚下扩散到满幅。</summary>
    internal const float OpenDuration = 1.6f;

    /// <summary>累计时长，驱动呼吸。</summary>
    internal float T;

    /// <summary>开阵进度 0..1。</summary>
    internal float Open;

    /// <summary>太极自转相位（弧度）。</summary>
    internal float Spin;

    /// <summary>外环高光扫过相位（弧度）。</summary>
    internal float Sweep;

    internal void Advance(float dt)
    {
        T += dt;
        if (Open < 1f) Open = MathF.Min(1f, Open + dt / OpenDuration);
        // 太极自转刻意放慢：0.55 rad/s ≈ 11.4 秒一圈，太快会显得躁
        Spin += dt * 0.55f;
        Sweep += dt * 1.9f;
    }

    internal void Replay() => Open = 0f;
}

/// <summary>
/// 两仪太极盘的矢量绘制器。画到任意 CanvasItem（本文件只用于 Node2D）。
/// 全部点先在世界平面 (x, y) 算好，最后统一乘 Persp 压扁 Y 轴——这样「圆」才会变成贴地的椭圆。
/// </summary>
internal sealed class GuTaijiPainter
{
    /// <summary>地面透视压扁系数。比八门盘的 0.5 更扁，贴近「贴在脚下地面」的观感。</summary>
    private const float Persp = 0.42f;

    private static readonly Color Yang = new(0.90f, 0.97f, 1.00f);  // 阳鱼：近白偏冷
    private static readonly Color Yin = new(0.02f, 0.10f, 0.38f);   // 阴鱼：深蓝（视频里是半透明深蓝）
    private static readonly Color Glow = new(0.30f, 0.74f, 1.00f);  // 青蓝辉光
    private static readonly Color Gold = new(0.93f, 0.79f, 0.47f);  // 淡金外环

    private CanvasItem _ci = null!;
    private Vector2 _c;
    private float _R;
    private GuTaijiAnim _an = null!;

    /// <summary>绘制整盘。<paramref name="radius"/> 为基准半径（未压扁的平面半径）。</summary>
    internal void Paint(CanvasItem ci, Vector2 center, float radius, GuTaijiAnim an)
    {
        if (radius < 12f) return;

        _ci = ci; _c = center; _R = radius; _an = an;

        // ease-out 三次：开头快、收尾缓，像"漫开"而不是"弹出"
        float s = 1f - MathF.Pow(1f - Mathf.Clamp(an.Open, 0f, 1f), 3f);
        if (s <= 0.01f) return;
        float R = radius * s;

        // 呼吸：亮度在 0.85~1.0 之间起伏
        float breath = 0.85f + 0.15f * MathF.Sin(an.T * 1.6f);

        try
        {
            GroundGlow(R, breath);
            GoldRing(R, breath);
            Taiji(R, an.Spin, breath);
            SweepArc(R);
        }
        catch (Exception e) { GD.PrintErr("[太极两仪] 绘制失败: " + e.Message); }
    }

    // ============ 基础图元（全部先平面构造、后压扁） ============

    private Vector2 Q(Vector2 planar) => _c + new Vector2(planar.X, planar.Y * Persp);

    private static Vector2 Rot(Vector2 v, float rot)
    {
        float cs = MathF.Cos(rot), sn = MathF.Sin(rot);
        return new Vector2(v.X * cs - v.Y * sn, v.X * sn + v.Y * cs);
    }

    /// <summary>实心圆（压扁成椭圆）。</summary>
    private void Disc(Vector2 center, float r, Color col, int seg = 40)
    {
        if (r <= 0.3f) return;
        var pts = new Vector2[seg];
        for (int i = 0; i < seg; i++)
        {
            float t = MathF.Tau * i / seg;
            pts[i] = Q(new Vector2(center.X + MathF.Cos(t) * r, center.Y + MathF.Sin(t) * r));
        }
        try { _ci.DrawColoredPolygon(pts, col); } catch { }
    }

    /// <summary>实心扇形/半圆（角度区间）。</summary>
    private void Wedge(Vector2 center, float r, float a0, float a1, Color col, int seg = 28)
    {
        if (r <= 0.3f) return;
        var pts = new Vector2[seg + 1];
        for (int i = 0; i <= seg; i++)
        {
            float t = a0 + (a1 - a0) * i / seg;
            pts[i] = Q(new Vector2(center.X + MathF.Cos(t) * r, center.Y + MathF.Sin(t) * r));
        }
        try { _ci.DrawColoredPolygon(pts, col); } catch { }
    }

    /// <summary>环（用 72 段折线模拟，保证压扁后仍是细椭圆环）。</summary>
    private void Ring(float rIn, float rOut, Color col, float width)
    {
        const int Seg = 72;
        for (int i = 0; i < Seg; i++)
        {
            float t0 = MathF.Tau * i / Seg;
            float t1 = MathF.Tau * (i + 1) / Seg;
            _ci.DrawLine(Q(new Vector2(MathF.Cos(t0), MathF.Sin(t0)) * rOut),
                         Q(new Vector2(MathF.Cos(t1), MathF.Sin(t1)) * rOut), col, width);
        }
    }

    /// <summary>弧线（可指定起止角）。</summary>
    private void Arc(float r, float a0, float a1, Color col, float width, int seg = 24)
    {
        var prev = Q(new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * r);
        for (int i = 1; i <= seg; i++)
        {
            float t = a0 + (a1 - a0) * i / seg;
            var cur = Q(new Vector2(MathF.Cos(t), MathF.Sin(t)) * r);
            _ci.DrawLine(prev, cur, col, width);
            prev = cur;
        }
    }

    // ============ 各层 ============

    /// <summary>第 1 层：贴地辉光底，让盘"坐"在地面上而不是浮着。</summary>
    private void GroundGlow(float R, float breath)
    {
        Disc(Vector2.Zero, R * 0.98f, new Color(Glow, 0.075f * breath), 64);
        Disc(Vector2.Zero, R * 0.62f, new Color(Glow, 0.055f * breath), 56);
    }

    /// <summary>第 2 层：淡金外环（双环 + 呼吸）。对应视频里那圈金色圆环。</summary>
    private void GoldRing(float R, float breath)
    {
        Ring(R * 0.995f, R * 1.0f, new Color(Gold, 0.55f * breath), 2.0f);
        Ring(R * 0.955f, R * 0.962f, new Color(Gold, 0.26f * breath), 1.2f);

        // 极细的青色内衬，避免金环在浅色地面上糊掉
        Ring(R * 0.90f, R * 0.906f, new Color(Glow, 0.22f * breath), 1.0f);
    }

    /// <summary>第 3 层：太极双鱼。整圆铺阴色 → 上半铺阳色 → 两个鱼头圆互相咬合 → 鱼眼。</summary>
    private void Taiji(float R, float rot, float breath)
    {
        float r = R * 0.62f;                      // 太极半径
        float alpha = 0.72f * breath;             // 半透明，能看见地面纹理（视频里就是这样）

        // 底：整圆取阴色
        Disc(Vector2.Zero, r, new Color(Yin, alpha * 0.95f), 64);

        // 阳半（上半圆，角度 π→2π 即 y<0 侧）
        Wedge(Vector2.Zero, r, MathF.PI + rot, MathF.Tau + rot, new Color(Yang, alpha), 36);

        // ★阴阳鱼的关键：鱼头必须凸进**另一种颜色的半边**，否则等于没画。
        //   上半是阳，所以「阳鱼头」要落在下半 (0,+r/2)；下半是阴，「阴鱼头」落在上半 (0,-r/2)。
        var headYang = Rot(new Vector2(0f, r * 0.5f), rot);
        Disc(headYang, r * 0.5f, new Color(Yang, alpha), 40);

        var headYin = Rot(new Vector2(0f, -r * 0.5f), rot);
        Disc(headYin, r * 0.5f, new Color(Yin, alpha * 0.95f), 40);

        // 鱼眼：阳鱼头里点阴色（黑眼），阴鱼头里点阳色（白眼）
        Disc(headYang, r * 0.135f, new Color(Yin, 0.92f), 24);
        Disc(headYin, r * 0.135f, new Color(Yang, 0.92f), 24);

        // 太极轮廓 + 内缘微光
        Ring(r * 0.995f, r * 1.0f, new Color(Glow, 0.50f * breath), 1.6f);
        Ring(r * 1.02f, r * 1.045f, new Color(Glow, 0.16f * breath), 1.0f);
    }

    /// <summary>第 4 层：外环高光扫过（一段游走的弧），让静态盘面有"在转"的持续动感。</summary>
    private void SweepArc(float R)
    {
        float a0 = _an.Sweep;
        float span = MathF.PI * 0.45f;
        Arc(R * 0.975f, a0, a0 + span, new Color(Gold, 0.85f), 2.6f, 18);
        // 尾巴渐隐：再补一段更淡的，制造拖影
        Arc(R * 0.975f, a0 - span * 0.55f, a0, new Color(Gold, 0.28f), 1.6f, 14);
    }
}

/// <summary>常驻在玩家角色脚下的两仪太极盘（Node2D）。</summary>
public sealed partial class GuTaijiField : Node2D
{
    /// <summary>基准半径（平面）。角色脚下约角色宽度的 1.5 倍，压扁后正好一圈。</summary>
    private const float BoardRadius = 260f;

    /// <summary>
    /// 相对角色原点往下挪多少像素，让盘落在**脚底**而不是腰上。
    /// 角色贴图约 480×852、原点大致在脚附近，所以取一个小正值即可。
    /// 视觉上偏了只改这一个数。
    /// </summary>
    private const float DownOffset = 60f;

    /// <summary>挂载重试上限（帧）：战斗房间迟迟不出现就放弃，不留孤儿节点。</summary>
    private const int MaxAttachFrames = 600;

    /// <summary>整体透明度：法阵是装饰，压到 0.72 不抢角色与怪物。</summary>
    private const float AmbientAlpha = 0.72f;

    private Player? _player;
    private readonly GuTaijiAnim _an = new();
    private readonly GuTaijiPainter _p = new();
    private bool _attached;
    private int _attachFrames;

    internal void Init(Player player) => _player = player;

    public override void _Ready()
    {
        try
        {
            Name = "GuTaijiBoard";
            Modulate = new Color(1f, 1f, 1f, AmbientAlpha);
            ZIndex = -1;                 // 贴在角色贴图背后
            Visible = false;
            GD.Print("[太极两仪] 节点已创建，等待挂到角色脚下");
        }
        catch (Exception e) { GD.PrintErr("[太极两仪] 节点创建失败: " + e.Message); }
    }

    public override void _Process(double delta)
    {
        long __t = GuFrameProfiler.B();
        try
        {
            if (_player?.Creature is null) { QueueFree(); return; }

            // 换房间/换角色节点：宿主失效就重挂
            if (_attached && GetParent() is not NCombatRoom) _attached = false;

            if (!_attached)
            {
                if (!TryAttach())
                {
                    if (++_attachFrames > MaxAttachFrames)
                    {
                        GD.PrintErr("[太极两仪] 战斗房间始终未就绪，放弃挂载");
                        QueueFree();
                    }
                    return;
                }
                return;
            }

            // 已挂上：每帧把盘挪到角色脚下（视口变化/角色移动都能跟住）
            GuBoardAnchor.FollowCreature(this, _player, DownOffset);
            // ★R866：极简渲染开着就不自转不重绘（位置仍跟随）
            if (GuModSettings.PerfFrugal) return;
            // ★R884：帧时已接近 60fps 时装饰层降半频（30Hz），每帧少提交一次 2D 绘制。
            if (!GuFramePace.DecoDue()) return;
            _an.Advance((float)delta);
            QueueRedraw();
        }
        catch (Exception e) { GD.PrintErr("[太极两仪] 更新失败: " + e.Message); }
        finally { GuFrameProfiler.E("太极.Process", __t); }
    }

    /// <summary>挂到玩家角色节点下、作为第 0 个子节点画在背后。</summary>
    private bool TryAttach()
    {
        NCombatRoom? room = NCombatRoom.Instance;
        if (room is null || !GodotObject.IsInstanceValid(room)) return false;

        NCreature? creature = room.GetCreatureNode(_player!.Creature);
        if (creature is null || !GodotObject.IsInstanceValid(creature)) return false;

        // ★2026-12-01 修正：原来挂到角色节点下 + MoveChild(0) + ZIndex=-1，
        //   用户实测「under_player 时三套盘全看不见」。改为挂战斗房间、自己跟随角色坐标，
        //   不吃角色的缩放与绘制顺序（详见 GuBoardAnchor.cs 的说明）。
        if (!GuBoardAnchor.AttachToRoom(this)) return false;

        ZIndex = GuBoardAnchor.BoardZIndex;
        _attached = true;
        Visible = true;
        _an.Replay();
        GuBoardAnchor.FollowCreature(this, _player, DownOffset);
        QueueRedraw();
        GD.Print("[太极两仪] 已挂到战斗房间并跟随角色脚下（parent=" + (GetParent()?.Name ?? "?") + "）");
        return true;
    }

    public override void _Draw()
    {
        long __t = GuFrameProfiler.B();
        try { _p.Paint(this, Vector2.Zero, BoardRadius, _an); }
        catch (Exception e) { GD.PrintErr("[太极两仪] 绘制异常: " + e.Message); }
        finally { GuFrameProfiler.E("太极.Draw", __t); }
    }
}

/// <summary>两仪盘的挂载入口。</summary>
internal static class GuTaijiAttach
{
    private static GuTaijiField? _field;

    /// <summary>配置键：是否显示角色脚下的两仪太极盘（默认开）。</summary>
    internal const string Key = "taiji_board";

    /// <summary>战斗界面激活时调用。关掉开关就零开销。</summary>
    internal static void OnCombatActivate(Node anyUi, Player? me)
    {
        try
        {
            if (me?.Creature is null) return;
            if (!GuModSettings.TaijiBoardEnabled) return;

            // ★2026-12-01 修正：这里原本有一段「若八卦洛书盘在角色脚下就让位」的互斥判断，
//   结果【把太极盘自己挡住了】——用户把洛书盘设成 UnderPlayer（日志确认位置=UnderPlayer），
//   所以本方法一进来就 return，日志里连 [太极两仪] 四个字都没有，用户看到的就是"完全没效果"。
//   ⇒ 错的根源：两个盘的缩放完全不同。洛书盘 UnderPlayer 是 470 半径的**大玩法盘**（会糊住角色），
//   太极盘只有 260、透明度 0.72，本来就该贴着角色脚下。它们不是"抢位"，是"内外两层"。
//   现在改为：太极盘无条件挂载，由开关 taiji_board 单独控制。
//   实测依据：日志 `[八卦洛书] 常驻盘已挂到角色脚下（parent=Creature）`。

            if (_field is not null && GodotObject.IsInstanceValid(_field))
            {
                var parent = _field.GetParent();
                if (parent is NCreature nc && ReferenceEquals(nc, NCombatRoom.Instance?.GetCreatureNode(me.Creature))) return;
                try { _field.QueueFree(); } catch { }
                _field = null;
            }

            var f = new GuTaijiField();
            f.Init(me);
            anyUi.AddChild(f);
            _field = f;
        }
        catch (Exception e) { GD.PrintErr("[太极两仪] 挂载入口失败: " + e.Message); }
    }

    /// <summary>战斗结束清理。</summary>
    internal static void Detach()
    {
        try
        {
            if (_field is not null && GodotObject.IsInstanceValid(_field)) _field.QueueFree();
        }
        catch { }
        _field = null;
    }

    /// <summary>当前节点（统一开关判断"要不要再建一个"用）。</summary>
    internal static Node? CurrentNode =>
        _field is not null && GodotObject.IsInstanceValid(_field) ? _field : null;

    /// <summary>显隐控制：只改 Visible，不销毁节点（关掉还能立刻开回来）。</summary>
    internal static void SetVisible(bool on)
    {
        try
        {
            if (_field is null || !GodotObject.IsInstanceValid(_field)) return;
            _field.Visible = on;
        }
        catch { }
    }
}