// 蛊界·八卦洛书常驻盘（2026-11-28 新增；2026-11-30 第四次改造：改锚屏幕正中）。
//
// 目的：**不用打开面板**，战斗里就能看到盘面自转。
//
// 演进路径（每次都是踩坑换来的）：
//   第1版 Control 挂角色节点 → 看不见（Control 绘制范围由 Rect 决定，角色节点内部布局把尺寸压成 0，
//        `_Draw` 里 `if (Size.X <= 4f) return;` 直接吞掉全部绘制）。
//   第2~3版 Node2D 挂角色节点、画在角色脚下 → 能看见，但用户 2026-11-30 要求
//        「复刻到角色和怪物战斗场景的屏幕最中间」。
//   第4版 锚屏幕正中。
//   第5版（当前）用户 2026-11-30 再改：**默认贴屏幕左上角**，并在右键遗物面板里给按钮
//        「左上角 / 战场正中 / 角色脚下」三选一，选择存进 gu_settings.json 的 qimen_board_pos。
//        ⇒ 训练界面看得到、右键面板也看得到（面板那套是 GuQiMenPanel，独立渲染，不受影响）。
//
// 三种摆放（QimenBoardPos）：
//   TopLeft（默认）— 屏幕左上角，半径缩到 190（470 在左上角会溢出半个屏幕）
//   Center        — 战场正中，半径 470（与面板同尺寸）
//   UnderPlayer   — 挂角色节点、画在角色脚下
//
// ⚠ Godot 派生类必须 partial 顶层类，构造函数必须无参（用 Init 传参）。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>常驻盘摆放位置。</summary>
public enum QimenBoardPos
{
    /// <summary>屏幕左上角（默认）。</summary>
    TopLeft = 0,
    /// <summary>战场正中央。</summary>
    Center = 1,
    /// <summary>角色脚下（挂角色节点）。</summary>
    UnderPlayer = 2,
}

/// <summary>常驻在战斗画面上的八卦洛书盘（Node2D）。</summary>
public sealed partial class GuQiMenField : Node2D
{
    /// <summary>
    /// 盘面基准半径（像素），战场正中/角色脚下用。对齐王也 QimenFormation.RealOuterRadius = 470f。
    /// </summary>
    private const float BoardRadius = 470f;

    /// <summary>贴左上角时的半径：左上角空间有限，470 会溢出半个屏幕，缩到 190。</summary>
    private const float CornerRadius = 190f;

    /// <summary>左上角盘心距屏幕左上边缘的留白。</summary>
    private const float CornerMargin = 205f;

    /// <summary>挂载重试上限（帧）。战斗房间迟迟不出现就放弃，不留孤儿节点。</summary>
    private const int MaxAttachFrames = 600;

    /// <summary>常驻盘整体透明度：取 0.62 更淡（半径大、覆盖面广，太实会挡视线）。</summary>
    private const float AmbientAlpha = 0.62f;

    /// <summary>绘制层级：略高于角色层，保证盘压在战场之上但不抢 UI 的层。</summary>
    private const int BoardZIndex = 3;

    /// <summary>角色脚下模式下相对角色原点往下挪的像素（让盘落在脚底）。</summary>
    private const float UnderPlayerDownOffset = 60f;

    private Player? _player;
    private readonly GuQiMenAnim _an = new();
    private readonly GuQiMenPainter _p = new();
    private Font? _font;
    private bool _attached;
    private int _attachFrames;
    private int _checkTick;
    private QimenBoardPos _pos = QimenBoardPos.TopLeft;

    /// <summary>
    /// 开关关闭时置 true。_Process 每 20 帧按「有没有遗物」重算 Visible，
    /// 必须叠加这个标志，否则"关掉"只生效一帧、下一帧又被显示回来。
    /// </summary>
    internal bool ForceHidden;

    /// <summary>最近一次核到的「是否有八卦洛书遗物」，供开关接口立刻判断。</summary>
    internal bool HasRelicNow;

    internal void Init(Player player) => _player = player;

    /// <summary>当前摆放位置（面板按钮读它显示选中态）。</summary>
    internal QimenBoardPos Pos => _pos;

    /// <summary>面板按钮切位置：立刻换挂点并重定位，不必等下一场战斗。</summary>
    internal void SetPos(QimenBoardPos pos)
    {
        try
        {
            if (_pos == pos) return;
            _pos = pos;
            _attached = false;
            _attachFrames = 0;
            try { GetParent()?.RemoveChild(this); } catch { }
            try { if (!GodotObject.IsInstanceValid(this)) return; } catch { return; }
            GD.Print("[八卦洛书] 位置切换为 " + pos);
        }
        catch (Exception e) { GD.PrintErr("[八卦洛书] 切换位置失败: " + e.Message); }
    }

    public override void _Ready()
    {
        try
        {
            Name = "GuQiMenAmbientBoard";
            Modulate = new Color(1f, 1f, 1f, AmbientAlpha);
            ZIndex = BoardZIndex;
            Visible = false;

            // Node2D 没有主题字体，从兜底字体取；中文字形由引擎字体回退链处理
            try { _font = ThemeDB.FallbackFont; } catch { }

            _pos = GuQiMenAttach.LoadPos();

            GuQiMenVisual.PalaceFlashed += OnPalace;
            GuQiMenVisual.LinesGlowed += OnLines;
            GuQiMenVisual.FullBoarded += OnFull;

            GD.Print("[八卦洛书] 常驻盘已创建（Node2D），位置=" + _pos);
        }
        catch (Exception e) { GD.PrintErr("[八卦洛书] 常驻盘创建失败: " + e.Message); }
    }

    public override void _ExitTree()
    {
        try
        {
            GuQiMenVisual.PalaceFlashed -= OnPalace;
            GuQiMenVisual.LinesGlowed -= OnLines;
            GuQiMenVisual.FullBoarded -= OnFull;
        }
        catch { }
    }

    private void OnPalace(int palace) { _an.PlayPalace(palace); }
    private void OnLines(List<int> lines) { _an.PlayLines(lines); }
    private void OnFull() { _an.PlayShock(); }

    public override void _Process(double delta)
    {
        try
        {
            if (_player?.Creature is null) { QueueFree(); return; }

            // 每 20 帧核一次遗物：没有「八卦洛书」就不显示
            // ★2026-12-01：叠加 ForceHidden（面板开关关掉时）与配置开关，
            //   否则关掉只生效一帧、下一帧又被「有遗物」显示回来。
            if (++_checkTick % 20 == 0)
            {
                HasRelicNow = GuQiMenRules.FindRelic(_player) is not null;
                Visible = _attached && HasRelicNow && !ForceHidden && GuModSettings.QimenBoardEnabled;
            }

            if (!_attached)
            {
                if (!TryAttach())
                {
                    if (++_attachFrames > MaxAttachFrames)
                    {
                        GD.PrintErr("[八卦洛书] 战斗房间始终未就绪，放弃常驻盘");
                        QueueFree();
                    }
                    return;
                }
                return;
            }

            // 角色脚下模式：每帧跟随角色坐标；另两种对屏幕点（窗口尺寸变化也能跟住）
            if (_pos == QimenBoardPos.UnderPlayer)
                GuBoardAnchor.FollowCreature(this, _player, UnderPlayerDownOffset);
            else
                AnchorToScreen();
            _an.Advance((float)delta);
            QueueRedraw();
        }
        catch (Exception e) { GD.PrintErr("[八卦洛书] 常驻盘更新失败: " + e.Message); }
    }

    /// <summary>按 _pos 挂到对应宿主。</summary>
    private bool TryAttach()
    {
        NCombatRoom? room = NCombatRoom.Instance;
        if (room is null || !GodotObject.IsInstanceValid(room)) return false;

        // —— 模式③：画在角色脚下（改为挂战斗房间 + 每帧跟随，见 GuBoardAnchor.cs）——
        //   ★2026-12-01 修正：原来挂 NCreature 下 + MoveChild(0) + ZIndex=-1，
        //     用户实测 under_player 时三套盘全部看不见。改为挂房间、自己跟随角色坐标。
        if (_pos == QimenBoardPos.UnderPlayer)
        {
            NCreature? creature = room.GetCreatureNode(_player!.Creature);
            if (creature is null || !GodotObject.IsInstanceValid(creature)) return false;

            if (!GuBoardAnchor.AttachToRoom(this)) return false;

            try { _font = room.GetThemeDefaultFont() ?? ThemeDB.FallbackFont; } catch { }
            ZIndex = GuBoardAnchor.BoardZIndex;
            _attached = true;
            HasRelicNow = GuQiMenRules.FindRelic(_player) is not null;
            Visible = HasRelicNow && !ForceHidden && GuModSettings.QimenBoardEnabled;
            GuBoardAnchor.FollowCreature(this, _player, UnderPlayerDownOffset);
            QueueRedraw();
            GD.Print("[八卦洛书] 常驻盘已挂到战斗房间并跟随角色脚下（parent=" + room.Name + "）");
            return true;
        }

        // —— 模式①②：挂战斗房间，自行定位到屏幕某点 ——
        if (!ReferenceEquals(GetParent(), room))
        {
            var prev = GetParent();
            if (prev is not null) { try { prev.RemoveChild(this); } catch { } }
            room.AddChild(this);
            // 排到房间子节点末尾 ⇒ 画在角色与怪物之上（Modulate 已压到 0.62，不会糊住战场）
            try { room.MoveChild(this, room.GetChildCount() - 1); } catch { }
        }

        // 字体：房间是 Control，能取到主题字体（自带中文字形回退链），比 ThemeDB 兜底字体靠谱
        try { _font = room.GetThemeDefaultFont() ?? ThemeDB.FallbackFont; } catch { }

        ZIndex = BoardZIndex;
        _attached = true;
        AnchorToScreen();
        HasRelicNow = GuQiMenRules.FindRelic(_player) is not null;
        Visible = HasRelicNow && !ForceHidden && GuModSettings.QimenBoardEnabled;
        QueueRedraw();
        GD.Print("[八卦洛书] 常驻盘已锚到 " + _pos + "（radius=" + TargetRadius()
                 + ", parent=" + room.Name + ", visible=" + Visible + "）");
        return true;
    }

    /// <summary>当前摆放模式对应的屏幕坐标（视口像素）。</summary>
    private Vector2 TargetScreenPoint()
    {
        Vector2 vp;
        try { vp = GetViewport().GetVisibleRect().Size; }
        catch { vp = new Vector2(1920f, 1080f); }

        return _pos == QimenBoardPos.TopLeft ? new Vector2(CornerMargin, CornerMargin) : vp * 0.5f;
    }

    /// <summary>当前摆放模式对应的半径。</summary>
    private float TargetRadius() => _pos == QimenBoardPos.TopLeft ? CornerRadius : BoardRadius;

    /// <summary>把「视口像素坐标」换算成父节点局部坐标并赋给 Position。</summary>
    private void AnchorToScreen()
    {
        Vector2 target = TargetScreenPoint();
        if (GetParent() is CanvasItem ci)
        {
            try { target = ci.GetGlobalTransform().AffineInverse() * target; } catch { }
        }
        Position = target;
    }

    public override void _Draw()
    {
        try
        {
            // 盘心即节点原点，Node2D 按局部坐标绘制，不吃任何容器布局
            _p.Paint(this, Vector2.Zero, TargetRadius(), _an, true, 1f, _font);
        }
        catch (Exception e) { GD.PrintErr("[八卦洛书] 绘制失败: " + e.Message); }
    }
}

/// <summary>常驻盘的挂载入口。</summary>
internal static class GuQiMenAttach
{
    private static GuQiMenField? _field;

    /// <summary>配置键：盘面摆放位置（top_left / center / under_player）。</summary>
    internal const string PosKey = "qimen_board_pos";

    /// <summary>读配置里的摆放位置，认不出就用默认「左上角」。</summary>
    internal static QimenBoardPos LoadPos()
    {
        try
        {
            string v = GuModSettings.GetValue(PosKey);
            if (string.Equals(v, "center", StringComparison.OrdinalIgnoreCase)) return QimenBoardPos.Center;
            if (string.Equals(v, "under_player", StringComparison.OrdinalIgnoreCase)) return QimenBoardPos.UnderPlayer;
        }
        catch { }
        return QimenBoardPos.TopLeft;
    }

    /// <summary>写配置并立刻应用到当前战斗里的盘（不用等下一场）。</summary>
    internal static void SavePos(QimenBoardPos pos)
    {
        try
        {
            string v = pos switch
            {
                QimenBoardPos.Center => "center",
                QimenBoardPos.UnderPlayer => "under_player",
                _ => "top_left",
            };
            GuModSettings.SetValue(PosKey, v);
            if (_field is not null && GodotObject.IsInstanceValid(_field)) _field.SetPos(pos);
        }
        catch (Exception e) { GD.PrintErr("[八卦洛书] 保存位置失败: " + e.Message); }
    }

    /// <summary>当前生效位置（面板按钮显示选中态用）。</summary>
    internal static QimenBoardPos CurrentPos =>
        _field is not null && GodotObject.IsInstanceValid(_field) ? _field.Pos : LoadPos();

    /// <summary>战斗界面激活时调用。没有「八卦洛书」遗物就不创建，零开销。</summary>
    internal static void OnCombatActivate(Node anyUi, Player? me)
    {
        try
        {
            if (me?.Creature is null) return;
            if (GuQiMenRules.FindRelic(me) is null) return;   // 没遗物不挂

            if (_field is not null && GodotObject.IsInstanceValid(_field))
            {
                var parent = _field.GetParent();
                if (parent is NCombatRoom) return;
                if (parent is NCreature nc && ReferenceEquals(nc, NCombatRoom.Instance?.GetCreatureNode(me.Creature))) return;
                try { _field.QueueFree(); } catch { }
                _field = null;
            }

            var f = new GuQiMenField();
            f.Init(me);
            anyUi.AddChild(f);     // 先挂在战斗 UI 下过渡，_Process 里自行迁到目标宿主
            _field = f;
        }
        catch (Exception e) { GD.PrintErr("[八卦洛书] 常驻盘挂载入口失败: " + e.Message); }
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

    /// <summary>
    /// 显隐控制：只叠加 Visible。
    /// ⚠ 洛书盘的 Visible 在 _Process 里每 20 帧按「有没有遗物」重算，
    ///   所以"关掉"不能只设一次 Visible=false —— 见 GuQiMenField.ForceHidden。
    /// </summary>
    internal static void SetVisible(bool on)
    {
        try
        {
            if (_field is null || !GodotObject.IsInstanceValid(_field)) return;
            _field.ForceHidden = !on;
            _field.Visible = on && _field.HasRelicNow;
        }
        catch { }
    }
}