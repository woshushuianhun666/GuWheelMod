#nullable disable
// 阵道玉简 · 周天星斗大阵全屏星图（2026-12-21 R627）
// ─────────────────────────────────────────────────────────────
// 这是把用户给的「阵道结构」网页（app_17mdye4drk6）的**全部功能**搬进游戏的控制台：
//   · 阵道源流（出处说明）      —— 左栏顶
//   · 阵道总览（双主星/五曜/三垣/二十八宿星官 四格统计）
//   · 四象方位图例（东苍龙/南朱雀/西白虎/北玄武）
//   · 推演开关：星曜自转 / 星官名标 / 星周连线（对应网页三个 .switch）
//   · 缩放 －/＋/居中（对应网页 .zoombar，0.6~1.6，步进 ×1.15）
//   · 星图本体：四道天环 + 四象方隅弧 + 北辰星尘 + 天球自转（资产在 GuArrayArt）
//   · 点星看释义：右侧给出 名称 / 归属 / 兽精 / 说明 / 星官列表（对应网页 #detail）
//   · 满阵爆发：点「起阵」把 218 星官一次性点亮（网页没有的加码演出）
//
// ⚠ 交互口径（踩过的坑）：本面板是全屏 Control，MouseFilter=Stop；
//   星图点击走 _GuiInput 自己算命中（距离 < 16px 取最近），不要用子 Control 各画一块，
//   否则 z 序与命中互相打架（R625 星阵 HUD 已踩过 Visible 停画那次）。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>阵道玉简：全屏星图（周天星斗大阵推演台）。</summary>
public sealed partial class GuArrayAtlasPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuArrayAtlasPanel? _inst;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            _layer = new CanvasLayer { Layer = 101 };
            _inst = new GuArrayAtlasPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            GD.Print("[阵道玉简] 星图已打开（" + GuArrayAtlasData.All.Count + " 节点）");
        }
        catch (Exception e) { GD.PrintErr("[阵道玉简] 打开失败: " + e.Message); }
    }

    internal static void Close()
    {
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    // ── 配色 ──
    private static readonly Color CBg = new(0.024f, 0.035f, 0.063f);     // #060910
    private static readonly Color CPanel = new(0.051f, 0.075f, 0.118f, 0.86f);
    private static readonly Color CLine = new(0.910f, 0.769f, 0.478f, 0.16f);
    private static readonly Color CText = new(0.874f, 0.902f, 0.949f);
    private static readonly Color CDim = new(0.529f, 0.580f, 0.659f);
    private static readonly Color CGold = new(0.965f, 0.875f, 0.682f);

    // ── 状态 ──
    private float _time;
    private float _spin;
    private float _zoom = 1f;
    private bool _autoSpin = true;
    private bool _showLabel = true;
    private bool _showLink = true;
    private int _sel = -1;
    private float _burstT = -1f;

    private readonly List<(Vector2 Pos, AtlasNode Node)> _nodes = new();
    private Rect2 _stage;          // 中央星图区域
    private Vector2 _ctr;
    private float _R = 200f;

    private StarCanvas _canvas = null!;
    private RichTextLabel _detail = null!;
    private Label _sum = null!;
    private Button _btnSpin = null!, _btnLabel = null!, _btnLink = null!;

    public GuArrayAtlasPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var bg = new ColorRect { Color = CBg, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        // 星图画布：必须夹在底 ColorRect 之后、左右两栏之前（draw 顺序＝AddChild 顺序）
        _canvas = new StarCanvas { MouseFilter = MouseFilterEnum.Ignore, Panel = this };
        _canvas.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_canvas);

        // ── 顶栏 ──
        var head = new ColorRect { Color = new Color(0.043f, 0.063f, 0.106f), MouseFilter = MouseFilterEnum.Ignore };
        head.SetAnchorsPreset(LayoutPreset.TopWide);
        head.OffsetBottom = 62;
        AddChild(head);

        var title = MakeLabel("周 天 星 斗 大 阵", 24, CGold);
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 8; title.OffsetBottom = 40;
        AddChild(title);

        var sub = MakeLabel("三垣 · 二十八宿 · 五曜 · 日月双主星　｜　星阵推演台", 12, CDim);
        sub.SetAnchorsPreset(LayoutPreset.TopWide);
        sub.OffsetTop = 38; sub.OffsetBottom = 58;
        AddChild(sub);

        var close = new Button { Text = "✕" };
        close.SetAnchorsPreset(LayoutPreset.TopRight);
        close.OffsetLeft = -56; close.OffsetRight = -14; close.OffsetTop = 12; close.OffsetBottom = 50;
        close.Pressed += Close;
        AddChild(close);

        // ── 左栏 ──
        var left = new PanelContainer();
        left.SetAnchorsPreset(LayoutPreset.LeftWide);
        left.OffsetTop = 70; left.OffsetBottom = -14; left.OffsetLeft = 12; left.OffsetRight = 250;
        AddChild(left);
        var leftBox = new VBoxContainer();
        leftBox.AddThemeConstantOverride("separation", 10);
        left.AddChild(leftBox);

        leftBox.AddChild(SectionTitle("阵 道 源 流"));
        var origin = MakeLabel(
            "本阵出自我方星道推演，取自天象二十八宿与三垣四象之序，"
          + "不依任何外部模组的脚本或美术。星位、星轨、星尘全部由代码实时绘制。", 11, CText);
        origin.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        leftBox.AddChild(origin);

        leftBox.AddChild(SectionTitle("阵 道 总 览"));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 6);
        leftBox.AddChild(grid);
        grid.AddChild(StatBox("2", "双主星（日月）"));
        grid.AddChild(StatBox("5", "五曜（五星）"));
        grid.AddChild(StatBox(GuArrayAtlasData.EnclosureTotal.ToString(), "三垣主星"));
        grid.AddChild(StatBox(GuArrayAtlasData.MansionStarTotal().ToString(), "二十八宿星官"));

        leftBox.AddChild(SectionTitle("四 象 方 位"));
        foreach (var kv in GuArrayAtlasData.Zodiac)
            leftBox.AddChild(LegendRow(kv.Value.Name, kv.Value.Color));

        leftBox.AddChild(SectionTitle("推 演 开 关"));
        _btnSpin = ToggleButton("星曜自转", true, () => _autoSpin = !_autoSpin, () => _autoSpin);
        _btnLabel = ToggleButton("星官名标", true, () => _showLabel = !_showLabel, () => _showLabel);
        _btnLink = ToggleButton("星周连线", true, () => _showLink = !_showLink, () => _showLink);
        leftBox.AddChild(_btnSpin);
        leftBox.AddChild(_btnLabel);
        leftBox.AddChild(_btnLink);

        leftBox.AddChild(SectionTitle("缩 放"));
        var zb = new HBoxContainer();
        zb.AddThemeConstantOverride("separation", 6);
        zb.AddChild(SmallButton("－", () => { _zoom = Mathf.Max(0.6f, _zoom / 1.15f); _canvas?.QueueRedraw(); }));
        var pct = MakeLabel("100%", 11, CDim);
        pct.Name = "ZoomPct";
        pct.CustomMinimumSize = new Vector2(52, 0);
        zb.AddChild(pct);
        zb.AddChild(SmallButton("＋", () => { _zoom = Mathf.Min(1.6f, _zoom * 1.15f); _canvas?.QueueRedraw(); }));
        zb.AddChild(SmallButton("居中", () => { _zoom = 1f; _spin = 0f; QueueRedraw(); }));
        leftBox.AddChild(zb);

        var burst = new Button { Text = "起 阵 · 周天星斗" };
        burst.AddThemeFontSizeOverride("font_size", 14);
        burst.Pressed += () => { _burstT = 0f; };
        leftBox.AddChild(burst);

        _sum = MakeLabel("", 11, CDim);
        leftBox.AddChild(_sum);

        // ── 右栏（详情）──
        var right = new PanelContainer();
        right.SetAnchorsPreset(LayoutPreset.RightWide);
        right.OffsetTop = 70; right.OffsetBottom = -14; right.OffsetLeft = -316; right.OffsetRight = -12;
        AddChild(right);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        right.AddChild(scroll);
        _detail = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(272, 0),
        };
        _detail.AddThemeFontSizeOverride("normal_font_size", 13);
        scroll.AddChild(_detail);

        UpdateDetail();
        UpdateSum();
    }

    // ── 小部件 ──
    private static Label MakeLabel(string text, int size, Color color)
    {
        var l = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        return l;
    }

    private static Label SectionTitle(string text)
    {
        var l = MakeLabel(text, 12, CGold);
        l.HorizontalAlignment = HorizontalAlignment.Left;
        return l;
    }

    private static Control StatBox(string n, string t)
    {
        var vb = new VBoxContainer();
        vb.CustomMinimumSize = new Vector2(104, 0);
        var a = MakeLabel(n, 18, CGold);
        a.HorizontalAlignment = HorizontalAlignment.Left;
        var b = MakeLabel(t, 10, CDim);
        b.HorizontalAlignment = HorizontalAlignment.Left;
        vb.AddChild(a);
        vb.AddChild(b);
        return vb;
    }

    private static Control LegendRow(string name, string hex)
    {
        var hb = new HBoxContainer();
        hb.AddThemeConstantOverride("separation", 8);
        var dot = new ColorRect { Color = ColorFromHex(hex), CustomMinimumSize = new Vector2(10, 10) };
        hb.AddChild(dot);
        var l = MakeLabel(name, 11, CText);
        l.HorizontalAlignment = HorizontalAlignment.Left;
        hb.AddChild(l);
        return hb;
    }

    private static Button ToggleButton(string text, bool on, Action flip, Func<bool> state)
    {
        var b = new Button { Text = (on ? "● " : "○ ") + text, Alignment = HorizontalAlignment.Left };
        b.AddThemeFontSizeOverride("font_size", 12);
        b.Pressed += () =>
        {
            flip();
            b.Text = (state() ? "● " : "○ ") + text;
            b.Modulate = state() ? new Color(1, 1, 1) : new Color(0.65f, 0.65f, 0.65f);
        };
        return b;
    }

    private static Button SmallButton(string text, Action act)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(34, 0) };
        b.AddThemeFontSizeOverride("font_size", 12);
        b.Pressed += act;
        return b;
    }

    private static Color ColorFromHex(string hex)
    {
        try { return new Color(hex); } catch { return new Color(0.9f, 0.8f, 0.6f); }
    }

    // ── 铺满视口（Control 挂在 CanvasLayer 下时 anchors 不一定生效，必须按视口显式定尺寸）──
    public override void _Ready()
    {
        ResizeToViewport();
        var vp = GetViewport();
        if (vp is not null) vp.SizeChanged += ResizeToViewport;
    }

    private void ResizeToViewport()
    {
        var vs = GetViewportRect().Size;
        if (vs.X < 10f || vs.Y < 10f) return;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Size = vs;
        QueueRedraw();
    }

    // ── 每帧 ──
    public override void _Process(double d)
    {
        // ★R866：面板关掉/不可见时不要再驱动动画与重绘（原来是无条件 QueueRedraw，
        //   每个隐藏面板也每帧白烧一次 _Draw）。
        if (!IsVisibleInTree()) return;
        float dt = (float)d;
        _time += dt;
        if (_autoSpin) _spin += dt * 0.036f;
        if (_burstT >= 0f) { _burstT += dt; if (_burstT > 2.2f) _burstT = -1f; }
        if (_canvas is not null && GodotObject.IsInstanceValid(_canvas)) _canvas.QueueRedraw();
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && k.Keycode == Key.Escape) { Close(); GetViewport().SetInputAsHandled(); }
    }

    // ── 节点布局（照网页 layout() 的口径）──
    private void LayoutNodes()
    {
        _nodes.Clear();
        var vpSize = GetViewportRect().Size;
        float w = Mathf.Max(Size.X, vpSize.X), h = Mathf.Max(Size.Y, vpSize.Y);
        _stage = new Rect2(252f, 72f, Mathf.Max(200f, w - 252f - 320f), Mathf.Max(200f, h - 100f));
        _ctr = _stage.Position + _stage.Size * 0.5f;
        _R = Mathf.Min(_stage.Size.X, _stage.Size.Y) * 0.44f * _zoom;

        var all = GuArrayAtlasData.All;
        int mansionsSeen = 0, enclosuresSeen = 0, fiveSeen = 0, centralSeen = 0;

        // 四象环：按 xiang 分组各自占一段 90° 弧
        var arcs = new Dictionary<string, (float A0, float A1)>
        {
            ["azure"] = (Mathf.Pi * 0.75f, Mathf.Pi * 1.25f),
            ["vermil"] = (-Mathf.Pi * 0.75f, -Mathf.Pi * 0.25f),
            ["white"] = (-Mathf.Pi * 0.25f, Mathf.Pi * 0.25f),
            ["black"] = (Mathf.Pi * 0.25f, Mathf.Pi * 0.75f),
        };
        var perXiang = new Dictionary<string, List<AtlasNode>>();
        foreach (var n in all)
        {
            if (n.Kind != AtlasKind.Mansion) continue;
            if (!perXiang.ContainsKey(n.Xiang)) perXiang[n.Xiang] = new List<AtlasNode>();
            perXiang[n.Xiang].Add(n);
        }

        float[] encRing = { 0.52f, 0.60f, 0.60f };
        float[] encAng = { -Mathf.Pi * 0.5f, Mathf.Pi * 0.18f, Mathf.Pi * 0.82f };

        foreach (var n in all)
        {
            Vector2 p;
            switch (n.Kind)
            {
                case AtlasKind.Central:
                    p = _ctr + new Vector2(centralSeen++ == 0 ? -_R * 0.14f : _R * 0.14f, 0f);
                    break;
                case AtlasKind.Five:
                    {
                        float a = -Mathf.Pi * 0.5f + fiveSeen * (Mathf.Tau / 5f) + _spin;
                        p = _ctr + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (_R * 0.34f);
                        fiveSeen++;
                        break;
                    }
                case AtlasKind.Enclosure:
                    {
                        int i = Mathf.Min(enclosuresSeen, 2);
                        float a = encAng[i] + _spin;
                        p = _ctr + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (_R * encRing[i]);
                        enclosuresSeen++;
                        break;
                    }
                default:
                    {
                        var list = perXiang.TryGetValue(n.Xiang, out var lst) ? lst : null;
                        int idx = list?.IndexOf(n) ?? 0;
                        int cnt = Mathf.Max(1, list?.Count ?? 1);
                        var (a0, a1) = arcs.TryGetValue(n.Xiang, out var ar) ? ar : (0f, Mathf.Tau);
                        float t = cnt == 1 ? 0.5f : idx / (float)(cnt - 1);
                        float a = a0 + (a1 - a0) * t + _spin;
                        p = _ctr + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (_R * 0.82f);
                        mansionsSeen++;
                        break;
                    }
            }
            _nodes.Add((p, n));
        }
        _ = mansionsSeen;
    }

    private static Color NodeColor(AtlasNode n)
    {
        if (n.Kind == AtlasKind.Central) return GuArrayArt.Gold;
        if (n.Kind == AtlasKind.Five) return GuArrayArt.Teal;
        if (n.Kind == AtlasKind.Enclosure) return GuArrayArt.Violet;
        return GuArrayAtlasData.Zodiac.TryGetValue(n.Xiang, out var z) ? ColorFromHex(z.Color) : GuArrayArt.Silver;
    }

    // ── 绘制 ──
    /// <summary>
    /// 星图绘制层。
    /// ⚠ 为什么单独做成一个子 Control 而不是画在面板自己的 _Draw 里（首帧实测踩过）：
    ///   面板 _Draw 先执行、子节点后执行 ⇒ 铺底的 ColorRect 会**把星图整块盖掉**，
    ///   截图里中央一片空黑。所以星图必须画在「底 ColorRect 之后、左/右栏之前」的独立画布上。
    /// </summary>
    private sealed partial class StarCanvas : Control
    {
        public GuArrayAtlasPanel Panel = null!;
        public override void _Draw() { long __t = GuFrameProfiler.B(); try { if (Panel is not null && GodotObject.IsInstanceValid(Panel)) Panel.DrawStage(this); } finally { GuFrameProfiler.E("阵图.Draw", __t); } }
    }

    private void DrawStage(CanvasItem cv)
    {
        var font = ThemeDB.FallbackFont;
        if (font is null) return;
        LayoutNodes();

        // 背景星空（确定性散点）
        for (int i = 0; i < 120; i++)
        {
            float x = Frac(i * 0.3711f + 0.11f) * Size.X;
            float y = Frac(i * 0.6180f + 0.37f) * Size.Y;
            cv.DrawCircle(new Vector2(x, y), 0.8f, new Color(0.86f, 0.90f, 1f, 0.10f + (i % 7) * 0.02f), true, -1f, true);
        }

        // 星图底盘
        GuArrayArt.DrawAtlas(cv, _ctr, _R, 1f, _spin, _time, true);

        // 星舟连线（四象各自成串 + 三垣连中）
        if (_showLink)
        {
            var byX = new Dictionary<string, List<Vector2>>();
            foreach (var (p, n) in _nodes)
            {
                if (n.Kind != AtlasKind.Mansion) continue;
                if (!byX.ContainsKey(n.Xiang)) byX[n.Xiang] = new List<Vector2>();
                byX[n.Xiang].Add(p);
            }
            foreach (var kv in byX)
            {
                var c = GuArrayAtlasData.Zodiac.TryGetValue(kv.Key, out var z) ? ColorFromHex(z.Color) : GuArrayArt.Silver;
                for (int i = 1; i < kv.Value.Count; i++)
                    cv.DrawLine(kv.Value[i - 1], kv.Value[i], new Color(c.R, c.G, c.B, 0.28f), 1f, true);
            }
            foreach (var (p, n) in _nodes)
                if (n.Kind == AtlasKind.Enclosure)
                    cv.DrawLine(_ctr, p, new Color(GuArrayArt.Gold.R, GuArrayArt.Gold.G, GuArrayArt.Gold.B, 0.22f), 1f, true);
        }

        // 满阵爆发
        if (_burstT >= 0f)
            GuArrayArt.DrawBurstArray(cv, _ctr, _burstT / 0.75f, _time, _R / 160f);

        // 节点
        for (int i = 0; i < _nodes.Count; i++)
        {
            var (p, n) = _nodes[i];
            bool hot = i == _sel || (_burstT >= 0f && _burstT < 1.2f);
            float r = n.Kind switch
            {
                AtlasKind.Central => 11f,
                AtlasKind.Enclosure => 9f,
                AtlasKind.Five => 7f,
                _ => 6f,
            };
            GuArrayArt.DrawNode(cv, p, r * Mathf.Clamp(_zoom, 0.7f, 1.4f), NodeColor(n), hot, _time);

            if (!_showLabel) continue;
            if (n.Kind == AtlasKind.Mansion && _zoom < 0.8f) continue;
            float a = hot ? 1f : 0.80f;

            // 名标沿半径**向外**摆：28 个宿挤在 0.82R 环上，若统一画在节点上方必然叠成一团
            // （首帧实测就是这样）。朝外摆 + 按左右半区分左/右对齐，才排得开。
            Vector2 dir = (p - _ctr);
            dir = dir.LengthSquared() < 1e-4f ? new Vector2(0, -1) : dir.Normalized();
            Vector2 lp = p + dir * (r + 4f);
            float wid = n.Kind == AtlasKind.Mansion ? 96f : 120f;
            float x = dir.X >= 0.12f ? lp.X : lp.X - wid;
            float y = lp.Y - 9f;
            if (n.Kind == AtlasKind.Central) { x = p.X - wid * 0.5f; y = p.Y + r + 8f; }
            if (n.Kind == AtlasKind.Five) { x = p.X - wid * 0.5f; y = p.Y + r + 6f; }

            GuArrayArt.DrawLabel(cv, font, new Vector2(x, y), n.Name, n.Kind == AtlasKind.Mansion ? 12 : 13,
                a, HorizontalAlignment.Left, wid);

            // 兽精名只在选中的那颗上出，避免 28 行小字糊成一片
            if (i == _sel && n.Kind == AtlasKind.Mansion)
                GuArrayArt.DrawLabel(cv, font, new Vector2(x, y + 14f), n.Beast, 9, 0.6f, HorizontalAlignment.Left, wid);
        }

        // 中央题名
        GuArrayArt.DrawLabel(cv, font, _ctr + new Vector2(-90f, 46f), "周天星斗大阵", 15, 0.9f, HorizontalAlignment.Center, 180f);
        GuArrayArt.DrawLabel(cv, font, _ctr + new Vector2(-90f, 66f), "三垣 · 二十八宿 · 五曜归位", 10, 0.55f, HorizontalAlignment.Center, 180f);
    }

    private static float Frac(float x) => x - Mathf.Floor(x);

    /// <summary>命中并选中最近的星位（命中半径 18px）。返回是否真的选中了一颗。</summary>
    public bool TrySelectAt(Vector2 pos)
    {
        LayoutNodes();
        int best = -1;
        float bd = 18f;
        for (int i = 0; i < _nodes.Count; i++)
        {
            float d = _nodes[i].Pos.DistanceTo(pos);
            if (d < bd) { bd = d; best = i; }
        }
        if (best < 0) return false;
        _sel = best;
        UpdateDetail();
        _canvas?.QueueRedraw();
        return true;
    }

    // ── 点击命中 ──
    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton mb || !mb.Pressed) return;
        if (mb.ButtonIndex == MouseButton.Right) { Close(); return; }
        if (mb.ButtonIndex != MouseButton.Left) return;
        if (!_stage.HasPoint(mb.Position)) return;
        if (!TrySelectAt(mb.Position)) return;
        AcceptEvent();
    }

    // ── 详情 ──
    private void UpdateDetail()
    {
        if (_sel < 0 || _sel >= _nodes.Count)
        {
            _detail.Text = "[center][color=#8794a8]星阵已布列完成。[/color]\n"
                         + "[color=#6d7889]点击中央日月、五曜、三垣或二十八宿，\n在此查看所属星官与释义。[/color][/center]";
            return;
        }
        var n = _nodes[_sel].Node;
        var sb = new System.Text.StringBuilder();
        sb.Append("[center][font_size=20][color=#f6dfae]").Append(n.Name).Append("[/color][/font_size][/center]\n");

        string sub = n.Kind switch
        {
            AtlasKind.Central => "双主星 · 曜魄",
            AtlasKind.Five => "五曜 · 五星",
            AtlasKind.Enclosure => "三垣 · " + (n.Beast.Length > 0 ? n.Beast : "中垣") + " · 标 " + n.Count + " 星",
            _ => GuArrayAtlasData.Zodiac.TryGetValue(n.Xiang, out var z) ? z.Name + " · " + n.Beast + " · 二十八宿" : n.Beast,
        };
        sb.Append("[center][color=#8794a8]").Append(sub).Append("[/color][/center]\n\n");

        if (!string.IsNullOrEmpty(n.Desc)) sb.Append("[color=#c3cfdf]").Append(n.Desc).Append("[/color]\n\n");

        if (n.Kind == AtlasKind.Mansion)
            sb.Append("[color=#8794a8]七宿之一，环列于").Append(
                GuArrayAtlasData.Zodiac.TryGetValue(n.Xiang, out var zz) ? zz.Name : "").Append("方位。[/color]\n\n");

        sb.Append("[color=#f6dfae]星官（").Append(n.Stars.Length == 0 ? n.Count : n.Stars.Length).Append(" 名）[/color]\n");
        if (n.Stars.Length == 0)
            sb.Append("[color=#6d7889]（三垣按传统星数计，星表未逐名列出）[/color]\n");
        else
            for (int i = 0; i < n.Stars.Length; i++)
                sb.Append("[color=#c3cfdf]").Append(i + 1).Append(". ").Append(n.Stars[i]).Append("[/color]\n");

        if (n.Kind == AtlasKind.Enclosure)
            sb.Append("\n[color=#8794a8]三垣合计主星 140 颗：紫微 67 · 太微 34 · 天市 39。[/color]\n");

        _detail.Text = sb.ToString();
    }

    private void UpdateSum()
    {
        if (_sum is null) return;
        _sum.Text = "已收录 " + GuArrayAtlasData.All.Count + " 节点 / "
                  + GuArrayAtlasData.MansionStarTotal() + " 星官";
    }
}
