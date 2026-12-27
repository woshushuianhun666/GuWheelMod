// 蛊界·伏鹤「八卦洞真」卦盘（2026-12-01 新增）。
//
// 视觉参考：王者荣耀 S46 新英雄伏鹤设计理念视频（八卦洞真，天地可算）。
// 素材：C:\Users\15821\Downloads\鹤的动画效果和技能效果和模型效果\（85 帧，frame_79~165）
//
// ── 从素材里逐帧读出的四个视觉要素 ──
//   frame_110（大招全景）：**正八边形金色阵边**（八角带亮尖）+ 八个卦位各嵌一枚**铜钱** +
//                          阵内淡**青色**领域 + 白色**扩散波** + 中心圆形印记
//   frame_79 （大招爆发）：整片**橙红色**圆形领域 + 空中悬浮**金色符剑** + 地面**红光扫过**
//   frame_145（常态）  ：角色脚下是一圈**小型金色卦象圆环**，血条旁有四向进度图标
//   ⇒ 归纳成三态：① 常态小环（八位进度）② 点亮一卦的扩散波 ③ 八象齐后铺开的八边形大阵
//
// ── 与既有两套盘的关系（刻意的分层，别合并）──
//   · 八卦洛书盘（GuQiMenField）：**玩法盘**，九宫落子/成线/满盘，跟遗物绑定，可摆左上角/正中/脚下
//   · 两仪太极盘（GuTaijiField）：**装饰**，赵怀真式阴阳鱼，半径 260
//   · 本盘（GuFuheField）：**装饰 + 轻奖励**，伏鹤式八边形，半径 380，画在最外圈
//   ⇒ 三者同心不冲突：外圈八卦（伏鹤）套内圈太极（赵怀真），正好呼应两人师兄弟的设定。
//
// ── 为什么只做"平面图形"这部分 ──
// 本体是纯 2D（Godot 4 + C#），没有 3D 模型与骨骼动画管线：
//   做不了——角色/法器「天衡八钱」的 3D 模型、符剑的骨骼动画、12 段空间位移；
//   做得到——脚下法阵、八边形阵边、卦爻、铜钱、扩散波、领域填充、扫光。
// 本文件只做后者，且全部用 DrawLine / DrawColoredPolygon 画，零贴图。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>伏鹤卦盘的规则与状态（静态，跨节点共享）。</summary>
internal static class GuFuhe
{
    /// <summary>八个方位：与 GuQiMenData.Trigrams 同序（坎坤震巽乾兑艮离）。</summary>
    internal const int Directions = 8;

    /// <summary>已点亮方位的位掩码。</summary>
    internal static int Mask;

    /// <summary>已点亮数量（等于 PopCount(Mask)，单独存便于 UI 直接读）。</summary>
    internal static int Count;

    /// <summary>「八卦洞真」已触发次数（整场累计，仅用于面板/日志）。</summary>
    internal static int Triggered;

    /// <summary>大阵铺开剩余时间（秒），>0 时画八边形。</summary>
    internal static float ArrayTime;

    /// <summary>大阵总时长。</summary>
    internal const float ArrayDuration = 3.2f;

    /// <summary>点亮一卦时的扩散波动画强度 0..1。</summary>
    internal static float Pulse;

    /// <summary>本场是否已初始化。</summary>
    private static bool _inited;

    /// <summary>战斗开始清盘。</summary>
    internal static void OnCombatStart()
    {
        if (_inited) return;
        _inited = true;
        Reset();
        GD.Print("[伏鹤] 新战斗，卦盘清零");
    }

    /// <summary>战斗结束复位。</summary>
    internal static void OnCombatEnd() => _inited = false;

    internal static void Reset()
    {
        Mask = 0;
        Count = 0;
        Triggered = 0;
        ArrayTime = 0f;
        Pulse = 0f;
    }

    /// <summary>
    /// 点亮下一个未亮方位。按「最优」顺序点亮：优先点亮能凑成对称图的空位，
    /// 这里简化为从当前空缺里选逆时针第一个——视觉上形成稳定的顺时针填充感。
    /// </summary>
    internal static bool LightNext(out int dir)
    {
        dir = -1;
        for (int i = 0; i < Directions; i++)
        {
            if ((Mask & (1 << i)) == 0) { dir = i; break; }
        }
        if (dir < 0) return false;
        Mask |= 1 << dir;
        Count = PopCount(Mask);
        Pulse = 1f;
        return true;
    }

    /// <summary>
    /// 八象齐：开启大阵。
    /// ★ 不清空 Mask。真正的清零交给 <see cref="Advance"/> 在大阵播完那一刻做——
    ///   如果这里就清零，下一次出牌 LightNext 又会从第 0 位开始，
    ///   看上去就像卦盘卡住、老在同一个位置闪。
    /// </summary>
    internal static void FinishRound()
    {
        ArrayTime = ArrayDuration;
        Triggered++;
        GD.Print("[伏鹤] 八卦洞真！八象齐，大阵铺开（第 " + Triggered + " 次）");
    }

    private static int PopCount(int v)
    {
        int n = 0;
        while (v != 0) { n += v & 1; v >>= 1; }
        return n;
    }

    /// <summary>每帧推进动画计时；大阵播完那一刻真正重置卦位。</summary>
    internal static void Advance(float dt)
    {
        float before = ArrayTime;
        if (ArrayTime > 0f) ArrayTime = MathF.Max(0f, ArrayTime - dt);
        if (Pulse > 0f) Pulse = MathF.Max(0f, Pulse - dt * 1.6f);

        // 大阵播完 → 这一轮结束，卦位归零，下一张牌从坎位重新起
        if (before > 0f && ArrayTime <= 0f)
        {
            Mask = 0;
            Count = 0;
            GD.Print("[伏鹤] 大阵收阵，卦位重置");
        }
    }
}

/// <summary>
/// 伏鹤卦盘的矢量绘制器。
/// 全部点先在世界平面 (x,y) 算好，最后统一乘 Persp 压扁 Y 轴 —— 这样「正八边形」才会贴地。
/// </summary>
internal sealed class GuFuhePainter
{
    /// <summary>地面透视压扁系数（与太极盘 0.42 一致，两盘同处一块地面）。</summary>
    private const float Persp = 0.42f;

    private static readonly Color Gold = new(0.95f, 0.80f, 0.42f);    // 阵边金
    private static readonly Color GoldHot = new(1.00f, 0.93f, 0.66f); // 亮金（已亮卦位）
    private static readonly Color Bronze = new(0.72f, 0.56f, 0.26f);  // 铜钱
    private static readonly Color Cyan = new(0.36f, 0.86f, 0.92f);    // 领域青
    private static readonly Color Dim = new(0.22f, 0.24f, 0.20f);     // 未亮卦位

    private CanvasItem _ci = null!;
    private Vector2 _c;
    private float _R;
    private Font? _font;

    /// <summary>绘制整盘。</summary>
    internal void Paint(CanvasItem ci, Vector2 center, float radius, Font? font)
    {
        if (radius < 12f) return;

        _ci = ci; _c = center; _R = radius; _font = font;

        try
        {
            bool big = GuFuhe.ArrayTime > 0f;

            // ★ 同心半径布局（以底盘半径为 1）—— 三套盘叠在同一块地面上，必须错开：
            //     0.42  太极盘（GuTaijiPainter 的 260 半径 / 本盘 620 ≈ 0.42）→ 内芯
            //     0.62  卦位环（铜钱 + 三爻）→ 中环，与太极外环 0.62 重合，故意贴合
            //     1.00  八边形阵边 → 外框，只在八象齐时出现，平时不占视觉
            if (big) PaintArray(radius);
            PaintGuaRing(radius);
            PaintSlots(radius, big);
            if (big) PaintSweep(radius);
            if (GuFuhe.Pulse > 0f) PaintPulse(radius);
        }
        catch (Exception e) { GD.PrintErr("[伏鹤] 绘制失败: " + e.Message); }
    }

    // ============ 基础图元 ============

    private Vector2 Q(Vector2 planar) => _c + new Vector2(planar.X, planar.Y * Persp);

    private static Vector2 Polar(float a, float r) => new(MathF.Cos(a) * r, MathF.Sin(a) * r);

    /// <summary>八个方位的基准角度：从正上方开始，顺时针。</summary>
    private static float DirAngle(int i) => -MathF.PI * 0.5f + MathF.Tau * i / 8f;

    /// <summary>正八边形的八个外顶点。</summary>
    private static Vector2[] Octagon(float r, float rot = 0f)
    {
        var pts = new Vector2[8];
        for (int i = 0; i < 8; i++) pts[i] = Polar(DirAngle(i) + rot, r);
        return pts;
    }

    private void Polygon(Vector2[] planar, Color col)
    {
        var pts = new Vector2[planar.Length];
        for (int i = 0; i < planar.Length; i++) pts[i] = Q(planar[i]);
        try { _ci.DrawColoredPolygon(pts, col); } catch { }
    }

    private void PolyLine(Vector2[] planar, Color col, float w)
    {
        for (int i = 0; i < planar.Length; i++)
        {
            var a = Q(planar[i]);
            var b = Q(planar[(i + 1) % planar.Length]);
            _ci.DrawLine(a, b, col, w);
        }
    }

    private void Disc(Vector2 center, float r, Color col, int seg = 24)
    {
        if (r <= 0.3f) return;
        var pts = new Vector2[seg];
        for (int i = 0; i < seg; i++)
            pts[i] = Q(center + Polar(MathF.Tau * i / seg, r));
        try { _ci.DrawColoredPolygon(pts, col); } catch { }
    }

    private void EllipseRing(Vector2 center, float r, Color col, float w, int seg = 56)
    {
        var prev = Q(center + Polar(0f, r));
        for (int i = 1; i <= seg; i++)
        {
            var cur = Q(center + Polar(MathF.Tau * i / seg, r));
            _ci.DrawLine(prev, cur, col, w);
            prev = cur;
        }
    }

    // ============ 各层 ============

    /// <summary>① 大阵：青色领域 + 正八边形金色阵边（带八角亮尖）。</summary>
    private void PaintArray(float R)
    {
        // 开阵时从 0.75 倍扩到 1 倍，收阵时缩回
        float t = GuFuhe.ArrayTime / GuFuhe.ArrayDuration;      // 1 → 0
        float grow = t > 0.85f ? (1f - t) / 0.15f : 1f;          // 开头 15% 做扩散
        float fade = t < 0.18f ? t / 0.18f : 1f;                 // 结尾 18% 淡出
        float r = R * (0.75f + 0.25f * grow);

        // 领域填充：只取八边形，不取圆
        var oct = Octagon(r);
        Polygon(oct, new Color(Cyan, 0.10f * fade));
        Polygon(Octagon(r * 0.80f), new Color(Cyan, 0.07f * fade));

        // 阵边：双线
        PolyLine(oct, new Color(Gold, 0.85f * fade), 3.0f);
        PolyLine(Octagon(r * 0.975f), new Color(Gold, 0.40f * fade), 1.4f);

        // 八角亮尖：每个顶点向外一小段高光
        for (int i = 0; i < 8; i++)
        {
            float a = DirAngle(i);
            var p0 = Q(Polar(a, r * 0.99f));
            var p1 = Q(Polar(a, r * 1.055f));
            _ci.DrawLine(p0, p1, new Color(GoldHot, 0.9f * fade), 3.4f);
            Disc(Polar(a, r * 1.055f), r * 0.016f, new Color(GoldHot, 0.85f * fade), 12);
        }

        // 顶点之间的内折线（让八边形看起来像"阵"而不是"框"）
        var inner = Octagon(r * 0.90f, MathF.Tau / 16f);
        PolyLine(inner, new Color(Gold, 0.22f * fade), 1.0f);
    }

    /// <summary>② 卦位环：细金环衬底。半径 0.62 与太极盘外环重合，形成「太极外就是卦位」的层次。</summary>
    private void PaintGuaRing(float R)
    {
        EllipseRing(Vector2.Zero, R * 0.62f, new Color(Gold, 0.55f), 1.6f);
        EllipseRing(Vector2.Zero, R * 0.585f, new Color(Cyan, 0.26f), 1.0f);
    }

    /// <summary>
    /// ③ 八个卦位：铜钱外环 + 内嵌三爻。未亮暗淡、已亮发金光并带光晕。
    /// 这一步是全场最像素材的地方——素材 frame_110 里八个卦位就是「铜钱包着爻」。
    /// </summary>
    private void PaintSlots(float R, bool big)
    {
        // 半径固定 0.62（与 PaintGuaRing 的衬底环完全重合）。
        // 开大阵时不再外扩——因为八边形阵边在 1.0，往里挪会让卦位掉进太极盘里，反而乱。
        float slotR = R * 0.62f;
        float coin = big ? R * 0.062f : R * 0.050f;

        for (int i = 0; i < GuFuhe.Directions; i++)
        {
            bool lit = (GuFuhe.Mask & (1 << i)) != 0;
            float a = DirAngle(i);
            var at = Polar(a, slotR);

            var coinCol = lit ? GoldHot : Dim;
            float coinA = lit ? 0.95f : 0.55f;

            // 铜钱：外环（方孔用内框示意）
            EllipseRing(at, coin, new Color(coinCol, coinA), lit ? 2.2f : 1.4f, 24);
            EllipseRing(at, coin * 0.62f, new Color(lit ? Bronze : Dim, coinA * 0.9f), 1.2f, 20);

            // 已亮：加光晕 + 三爻画在铜钱中心
            if (lit)
            {
                Disc(at, coin * 1.5f, new Color(GoldHot, 0.16f), 20);
                Trigram(at, GuQiMenData.Trigrams[i], coin * 0.52f, new Color(GoldHot, 0.95f));
            }
            else
            {
                Trigram(at, GuQiMenData.Trigrams[i], coin * 0.52f, new Color(Dim, 0.75f));
            }
        }
    }

    /// <summary>三爻（三根横线，阳爻整、阴爻断）。size 为半宽。</summary>
    private void Trigram(Vector2 center, bool[] yao, float size, Color col)
    {
        if (yao is null || yao.Length < 3) return;
        float h = size * 0.20f;
        float gap = size * 0.62f;
        for (int k = 0; k < 3; k++)
        {
            // 居中：三爻中线在 0，所以 k=0/1/2 对应 +gap / 0 / -gap
            float y = (1 - k) * gap;
            var p0 = Q(center + new Vector2(-size, y - h));
            var p1 = Q(center + new Vector2(size, y - h));
            var p2 = Q(center + new Vector2(size, y + h));
            var p3 = Q(center + new Vector2(-size, y + h));

            if (yao[k])
            {
                try { _ci.DrawColoredPolygon(new[] { p0, p1, p2, p3 }, col); } catch { }
            }
            else
            {
                float g = size * 0.30f;
                try
                {
                    _ci.DrawColoredPolygon(new[]
                    {
                        p0, Q(center + new Vector2(-g, y - h)), Q(center + new Vector2(-g, y + h)), p3
                    }, col);
                    _ci.DrawColoredPolygon(new[]
                    {
                        Q(center + new Vector2(g, y - h)), p1, p2, Q(center + new Vector2(g, y + h))
                    }, col);
                }
                catch { }
            }
        }
    }

    /// <summary>⑤ 开阵扫光：沿八边形绕一圈的金色亮弧。</summary>
    private void PaintSweep(float R)
    {
        float t = 1f - GuFuhe.ArrayTime / GuFuhe.ArrayDuration;   // 0 → 1
        float baseA = t * MathF.Tau * 1.2f;
        const int Seg = 10;
        for (int i = 0; i < Seg; i++)
        {
            int k = i;
            var p0 = Q(AngOnOctagon(R * 0.995f, baseA + MathF.Tau * k / 40f));
            var p1 = Q(AngOnOctagon(R * 0.995f, baseA + MathF.Tau * (k + 1) / 40f));
            float a = (1f - (float)i / Seg) * 0.85f;
            _ci.DrawLine(p0, p1, new Color(GoldHot, a), 3.0f);
        }
    }

    /// <summary>把角度映射到八边形边界上的点（不是圆，这样扫光才贴着阵边走）。</summary>
    private static Vector2 AngOnOctagon(float apothem, float ang)
    {
        // 正八边形的外接半径 = apothem / cos(π/8)
        float R = apothem / MathF.Cos(MathF.PI / 8f);
        float sector = MathF.Tau / 8f;
        float half = sector * 0.5f;
        float rel = ang - (-MathF.PI * 0.5f);
        int idx = (int)MathF.Floor(rel / sector);
        float local = rel - idx * sector - half;      // -half..half
        // 扇形内到边界的距离
        float rr = R * MathF.Cos(half) / MathF.Cos(local);
        return Polar(ang, rr);
    }

    /// <summary>⑥ 点亮一卦的扩散波。</summary>
    private void PaintPulse(float R)
    {
        float p = GuFuhe.Pulse;                        // 1 → 0
        int lit = GuFuhe.Count - 1;
        if (lit < 0) return;
        var at = Polar(DirAngle(lit), R * 0.72f);
        float rr = R * (0.08f + 0.30f * (1f - p));
        EllipseRing(at, rr, new Color(GoldHot, 0.75f * p), 2.4f, 32);
        EllipseRing(at, rr * 0.7f, new Color(Cyan, 0.45f * p), 1.4f, 28);
    }
}

/// <summary>常驻在玩家角色脚下的伏鹤卦盘（Node2D）。半径 380，画在太极盘外圈。</summary>
public sealed partial class GuFuheField : Node2D
{
    /// <summary>
    /// 基准半径（平面）。取 430 的理由：
    /// 太极盘 260 在本盘 0.62 处 = 267 ≈ 正好包住太极外环；
    /// 八边形阵边 430，整体落在角色脚下一小圈范围内，不会糊满战场。
    /// （原来写 620 是按"包住整个角色"估的，实机比例偏大，已下调。）
    /// </summary>
    private const float BoardRadius = 430f;

    /// <summary>相对角色原点往下挪多少像素，让卦盘落在脚底。与太极盘取同一值，两盘同心。</summary>
    private const float DownOffset = 60f;

    private const int MaxAttachFrames = 600;

    /// <summary>整体透明度：外圈面积大，压淡一些不抢视线。</summary>
    private const float AmbientAlpha = 0.80f;

    private Player? _player;
    private readonly GuFuhePainter _p = new();
    private Font? _font;
    private bool _attached;
    private int _attachFrames;

    internal void Init(Player player) => _player = player;

    public override void _Ready()
    {
        try
        {
            Name = "GuFuheBoard";
            Modulate = new Color(1f, 1f, 1f, AmbientAlpha);
            ZIndex = -1;
            Visible = false;
            try { _font = ThemeDB.FallbackFont; } catch { }
            GD.Print("[伏鹤] 卦盘节点已创建，等待挂到角色脚下");
        }
        catch (Exception e) { GD.PrintErr("[伏鹤] 节点创建失败: " + e.Message); }
    }

    public override void _Process(double delta)
    {
        long __t = GuFrameProfiler.B();
        try
        {
            if (_player?.Creature is null) { QueueFree(); return; }

            if (_attached && GetParent() is not NCombatRoom) _attached = false;

            if (!_attached)
            {
                if (!TryAttach())
                {
                    if (++_attachFrames > MaxAttachFrames)
                    {
                        GD.PrintErr("[伏鹤] 战斗房间始终未就绪，放弃挂载");
                        QueueFree();
                    }
                    return;
                }
                return;
            }

            GuBoardAnchor.FollowCreature(this, _player, DownOffset);
            // ★R866：极简渲染开着就不自转不重绘（位置仍跟随）
            if (GuModSettings.PerfFrugal) return;
            // ★R884：帧时已接近 60fps 时装饰层降半频（30Hz），每帧少提交一次 2D 绘制。
            if (!GuFramePace.DecoDue()) return;
            GuFuhe.Advance((float)delta);
            QueueRedraw();
        }
        catch (Exception e) { GD.PrintErr("[伏鹤] 更新失败: " + e.Message); }
        finally { GuFrameProfiler.E("伏鹤.Process", __t); }
    }

    private bool TryAttach()
    {
        NCombatRoom? room = NCombatRoom.Instance;
        if (room is null || !GodotObject.IsInstanceValid(room)) return false;

        NCreature? creature = room.GetCreatureNode(_player!.Creature);
        if (creature is null || !GodotObject.IsInstanceValid(creature)) return false;

        // ★2026-12-01 修正：原来挂角色节点下、ZIndex=-1，用户实测看不见。
        //   改为挂战斗房间、自己跟随角色坐标（详见 GuBoardAnchor.cs）。
        if (!GuBoardAnchor.AttachToRoom(this)) return false;

        ZIndex = GuBoardAnchor.BoardZIndex;
        _attached = true;
        Visible = true;
        GuBoardAnchor.FollowCreature(this, _player, DownOffset);
        QueueRedraw();
        GD.Print("[伏鹤] 已挂到战斗房间并跟随角色脚下（parent=" + (GetParent()?.Name ?? "?") + "）");
        return true;
    }

    public override void _Draw()
    {
        long __t = GuFrameProfiler.B();
        try { _p.Paint(this, Vector2.Zero, BoardRadius, _font); }
        catch (Exception e) { GD.PrintErr("[伏鹤] 绘制异常: " + e.Message); }
        finally { GuFrameProfiler.E("伏鹤.Draw", __t); }
    }
}

/// <summary>
/// 出牌钩子：点亮伏鹤卦位。
///
/// ⚠ 刻意**不复用** <c>GuEcoCardPlayedPatch</c>：那个补丁第 119 行有
/// <c>!GuWheelChars.IsWuji(p)</c> 的硬门槛，只对蛊界角色生效。
/// 伏鹤卦盘是全员可见的视觉，所以单开一个补丁、只判「是不是我」。
///
/// ⚠ 必须登记进 <c>ModEntry.Group2</c> 白名单，否则 <c>Initialize</c> 里
/// 「不在当前组 → 停用」会把它静默跳过（历史上踩过这个坑）。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterCardPlayed))]
public static class GuFuheCardPlayedPatch
{
    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try
        {
            Player? p = cardPlay?.Player;
            if (p is null || !LocalContext.IsMe(p)) return;
            GuFuheRules.OnCardPlayed(p, cardPlay);
        }
        catch (Exception e) { GD.PrintErr("[伏鹤] 出牌钩子失败: " + e.Message); }
    }
}

/// <summary>
/// 战斗结束清理：卦位与计时全部归零，下一场从头起卦。
///
/// ⚠ 也刻意不复用 <c>GuEcoCombatEndPatch</c>：那个补丁只对蛊界角色生效
/// （<c>!GuWheelChars.IsWuji(me)</c> 直接 return），伏鹤卦盘是全员可见的，必须单独挂。
/// 同样必须登记进 <c>ModEntry.Group2</c>。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterCombatEnd))]
public static class GuFuheCombatEndPatch
{
    [HarmonyPostfix]
    private static void AfterCombatEnd(MegaCrit.Sts2.Core.Combat.ICombatState? combatState)
    {
        try
        {
            Player? p = LocalContext.GetMe(combatState);
            if (p is null) return;
            GuFuheRules.Detach();
            GuTianDaoRules.OnCombatEnd();   // 天道：下一场重新布置
        }
        catch (Exception e) { GD.PrintErr("[伏鹤] 战斗结束清理失败: " + e.Message); }
    }
}

/// <summary>伏鹤八卦的规则结算与挂载入口。</summary>
internal static class GuFuheRules
{
    /// <summary>配置键：脚下卦盘开关（默认开）。</summary>
    internal const string BoardKey = "fuhe_board";

    /// <summary>配置键：八象齐是否给抽牌奖励（默认开，关掉就纯视觉）。</summary>
    internal const string RewardKey = "fuhe_reward";

    private static GuFuheField? _field;

    /// <summary>八象齐的奖励：抽 1 张牌（模拟「强化普攻」多打一段）。</summary>
    private const int RewardDraws = 1;

    /// <summary>出牌后结算。<paramref name="p"/> 已确认是本地玩家。</summary>
    internal static void OnCardPlayed(Player p, object? cardPlay)
    {
        try
        {
            if (p?.Creature is null) return;
            if (!GuModSettings.FuheBoardEnabled) return;

            if (!GuFuhe.LightNext(out int dir)) return;

            GD.Print("[伏鹤] 点亮卦位 " + GuQiMenData.TrigramNames[dir]
                     + "（" + GuFuhe.Count + "/8）");

            if (GuFuhe.Count >= GuFuhe.Directions)
            {
                // 记快照 + 开大阵；真正的清零交给 Advance 在大阵播完后做，
                // 否则下一张牌会立刻又点亮第 0 位（看起来像卡死）。
                GuFuhe.FinishRound();
                if (GuModSettings.FuheRewardEnabled) _ = GrantAsync(p);
            }
        }
        catch (Exception e) { GD.PrintErr("[伏鹤] 出牌结算失败: " + e.Message); }
    }

    private static async System.Threading.Tasks.Task GrantAsync(Player p)
    {
        try
        {
            var ctx = new HookPlayerChoiceContext(p, LocalContext.NetId ?? 0UL, GameActionType.Combat);
            await CardPileCmd.Draw(ctx, RewardDraws, p);
            GD.Print("[伏鹤] 八象齐，强化普攻：抽 " + RewardDraws + " 张");
        }
        catch (Exception e) { GD.PrintErr("[伏鹤] 奖励抽牌失败: " + e.Message); }
    }

    /// <summary>战斗界面激活时调用。</summary>
    internal static void OnCombatActivate(Node anyUi, Player? me)
    {
        try
        {
            if (me?.Creature is null) return;
            if (!GuModSettings.FuheBoardEnabled) return;

            GuFuhe.OnCombatStart();

            if (_field is not null && GodotObject.IsInstanceValid(_field))
            {
                var parent = _field.GetParent();
                if (parent is NCreature nc && ReferenceEquals(nc, NCombatRoom.Instance?.GetCreatureNode(me.Creature))) return;
                try { _field.QueueFree(); } catch { }
                _field = null;
            }

            var f = new GuFuheField();
            f.Init(me);
            anyUi.AddChild(f);
            _field = f;
        }
        catch (Exception e) { GD.PrintErr("[伏鹤] 挂载入口失败: " + e.Message); }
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
        GuFuhe.OnCombatEnd();
    }

    /// <summary>当前节点（统一开关判断"要不要再建一个"用）。</summary>
    internal static Node? CurrentNode =>
        _field is not null && GodotObject.IsInstanceValid(_field) ? _field : null;

    /// <summary>显隐控制：只改 Visible，不动卦位状态（关掉再开回来还在原进度）。</summary>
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