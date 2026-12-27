#nullable disable
// 阵道玉简 · 灵阵推演工坊（2026-12-21 R628）
// ─────────────────────────────────────────────────────────────
// 用户原话：「https://acnqm0gg55sp.doubao.link/app/app_17mdye4drk6 这个网页的所有功能完美复刻到那个阵法遗物中」。
// 本文件是那个网页（「阵道结构 · 灵阵推演 嵌套轨道工坊 v0.2」）在游戏内的完整复刻，逐项对应：
//   阵图工坊 —— 嵌套轨道编辑器：图层（层名/流派 tags/威力/难度）、轨道（半径·倾角·转速·珠数·色·相位）、
//               子轨（角度·转速·半径·珠数）、阵心命名；全场自转、网格、拖尾、连线、名标、缩放。
//   经典模板 —— 网页 LIB 全量 8 组 270 条模板（洪荒十大/上古战阵/超级蛊阵/实用蛊阵/八阵图/修仙家族6.4/名库/仙蛊屋），
//               可「载入」替换或「叠加」为层，层名/阵心/流派/威力/难度与原网页一致。
//   步阵台   —— 阵心蛊转数（一转~五转）定最大环数 min(5,转数)；每环四方位（北东南西）阵眼；
//               五行石 × 步阵蛊 嵌蛊；五类效果（伤害/控制/防护/辅助/侵蚀）实时结算；十道杀招配方校验。
//   星阵     —— 转交《周天星斗大阵》全屏星图（GuArrayAtlasPanel，218 星官）。
//   阵评     —— 网页 evaluate() 的逐行移植：raw=Σpow*0.84^i、协同/冲突、节点承载、四元加成、
//               奇门八门八神、阵蛊寄生、成功率与品阶（下品/中品/上品/绝品/禁忌）与提示。
//   代码互通 —— 与网页完全同构的 JSON（app/version/name/core/quad/qimen/layers/view/tracks），可双向导入导出。
//   我的阵图 —— 存档列表（user://gu_arrays/*.json），存/取/删。
//
// 数据表由 gen_cs.js 从网页 main.js 原样抽取 → GuArrayWorkshopData.cs，勿手改。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>阵道工坊：网页「灵阵推演 · 嵌套轨道工坊」的游戏内复刻。</summary>
public sealed partial class GuArrayWorkshopPanel : Control
{
    // ── 单例外壳 ──
    private static CanvasLayer? _layer;
    private static GuArrayWorkshopPanel? _inst;
    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            _layer = new CanvasLayer { Layer = 101 };
            _inst = new GuArrayWorkshopPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            GD.Print("[阵道工坊] 已打开（模板 " + WorkshopData.All.Count + " 条 / 步阵蛊 " + WorkshopData.GuLib.Count + " 条）");
        }
        catch (Exception e) { GD.PrintErr("[阵道工坊] 打开失败: " + e.Message); }
    }

    internal static void Close()
    {
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    // ── 配色（沿用阵道玉简口径）──
    private static readonly Color CBg = new(0.024f, 0.035f, 0.063f);
    private static readonly Color CPanel = new(0.051f, 0.075f, 0.118f, 0.94f);
    private static readonly Color CText = new(0.874f, 0.902f, 0.949f);
    private static readonly Color CDim = new(0.529f, 0.580f, 0.659f);
    private static readonly Color CGold = new(0.965f, 0.875f, 0.682f);
    private static readonly Color CTeal = new(0.373f, 0.847f, 0.784f);
    private static readonly Color CAnne = new(0.902f, 0.427f, 0.478f);

    // ── 数据模型 ──
    private sealed class WSub
    {
        public float Angle, Speed = 1f, Ring = 0.1f, T;
        public int Glyphs = 3;
        public string Color = "#e8c47a";
    }

    private sealed class WTrack
    {
        public string Name = "轨道";
        public float R = 0.45f, Tilt, Speed = 0.5f, Phase;
        public int Glyphs = 6;
        public string Color = "#e8c47a";
        public int Layer;
        public List<WSub> Subs = new();
    }

    private sealed class WLayer
    {
        public string Name = "基础灵阵";
        public string Core = "阵心";
        public string[] Tags = new[] { "未定" };
        public int Pow = 50, Diff = 3;
        public List<string> Gu = new();
        public List<WTrack> Tracks = new();
    }

    // ── 状态 ──
    private readonly List<WLayer> _layers = new();
    private string _coreName = "阵心";
    private string _mapName = "基础灵阵";

    private readonly int[] _quad = new int[4];       // 阵基/阵眼/阵膜/遥感 0..3
    private bool _qmOn;
    private string _qmMode = "wuhou";
    private readonly bool[] _doors = new bool[8];
    private readonly bool[] _gods = new bool[8];

    private float _zoom = 1f, _spin;
    private bool _grid = true, _poly = true, _links, _names = true, _autoSpin = true;
    private bool _trail = true;                       // 兼容旧存档：true 即拖尾开
    private int _trailLen = 2;                        // 0 关 / 1 短 / 2 中 / 3 长（网页 S.trail 同口径）
    private bool _glow = true;                         // 光晕（网页 S.glow）
    private bool _fillMode = true;                     // true 填充 / false 线条（网页 S.fillMode）
    private float _speedMul = 1f;                      // 倍率（网页 S.speed）

    private float _size = 3f;                        // 阵点大小 1..5

    // 步阵台
    private int _turn = 3, _rings = 1, _activeSlot;
    private readonly List<(string El, string Gu)> _slots = new();

    // 模板库
    private string _tplGroup = "";
    private int _tplSel = -1;

    // UI
    private int _tab;
    private Control _body = null!;
    private StageCanvas _stage = null!;
    private RichTextLabel _evalBox = null!;
    private Label _trackHint = null!;
    private int _activeLayer;
    private int _selTrack = -1;
    private TextEdit _codeBox = null!;
    private RichTextLabel _stepOut = null!;
    private RichTextLabel _recipeOut = null!;

    // ── 构造 ──
    public GuArrayWorkshopPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var bg = new ColorRect { Color = CBg, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var head = new ColorRect { Color = new Color(0.043f, 0.063f, 0.106f), MouseFilter = MouseFilterEnum.Ignore };
        head.SetAnchorsPreset(LayoutPreset.TopWide);
        head.OffsetBottom = 76;
        AddChild(head);

        var title = MakeLabel("灵 阵 推 演 · 嵌套轨道工坊", 22, CGold);
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 6; title.OffsetBottom = 38;
        AddChild(title);

        var sub = MakeLabel("阵图工坊 · 经典模板 270 条 · 步阵台 · 星阵 · 代码互通", 11, CDim);
        sub.SetAnchorsPreset(LayoutPreset.TopWide);
        sub.OffsetTop = 38; sub.OffsetBottom = 54;
        AddChild(sub);

        // 分页
        var tabs = new HBoxContainer();
        tabs.SetAnchorsPreset(LayoutPreset.TopWide);
        tabs.OffsetTop = 50; tabs.OffsetBottom = 76; tabs.OffsetLeft = 14;
        tabs.AddThemeConstantOverride("separation", 6);
        AddChild(tabs);
        string[] names = { "阵图工坊", "经典模板", "步阵台", "星阵", "代码互通", "我的阵图", "炼蛊台", "蛊方", "帮助" };
        for (int i = 0; i < names.Length; i++)
        {
            int k = i;
            var b = new Button { Text = names[i] };
            b.AddThemeFontSizeOverride("font_size", 13);
            b.CustomMinimumSize = new Vector2(96, 0);
            b.Pressed += () => { _tab = k; Rebuild(); };
            tabs.AddChild(b);
        }

        var close = new Button { Text = "✕" };
        close.SetAnchorsPreset(LayoutPreset.TopRight);
        close.OffsetLeft = -56; close.OffsetRight = -14; close.OffsetTop = 12; close.OffsetBottom = 46;
        close.Pressed += Close;
        AddChild(close);

        _body = new Control { MouseFilter = MouseFilterEnum.Pass };
        _body.SetAnchorsPreset(LayoutPreset.FullRect);
        _body.OffsetTop = 80; _body.OffsetBottom = -8; _body.OffsetLeft = 8; _body.OffsetRight = -8;
        AddChild(_body);

        DefaultArray();
        _selTrack = 0;
        Rebuild();
    }

    // ── 基础构造工具 ──
    private static Label MakeLabel(string text, int size, Color color, bool left = false)
    {
        var l = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore };
        l.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        return l;
    }

    private static Label SectionTitle(string text) => MakeLabel(text, 12, CGold, true);

    private static Button Btn(string text, Action act, int fontSize = 12)
    {
        var b = new Button { Text = text };
        b.AddThemeFontSizeOverride("font_size", fontSize);
        b.Pressed += act;
        return b;
    }

    private static Color HexColor(string hex)
    {
        try { return new Color(hex); } catch { return new Color(0.9f, 0.8f, 0.6f); }
    }

    private PanelContainer MakePanel()
    {
        var p = new PanelContainer();
        var sb = new StyleBoxFlat { BgColor = CPanel, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 };
        sb.SetContentMarginAll(8);
        sb.BorderWidthLeft = 1; sb.BorderWidthTop = 1; sb.BorderWidthRight = 1; sb.BorderWidthBottom = 1;
        sb.BorderColor = new Color(0.91f, 0.77f, 0.48f, 0.18f);
        p.AddThemeStyleboxOverride("panel", sb);
        return p;
    }

    private ScrollContainer MakeScroll(int width = 0)
    {
        var s = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        if (width > 0) s.CustomMinimumSize = new Vector2(width, 0);
        return s;
    }

    private WLayer? CurrentLayer => _activeLayer >= 0 && _activeLayer < _layers.Count ? _layers[_activeLayer] : null;

    private string TrailName => _trailLen == 0 ? "关" : _trailLen == 1 ? "短" : _trailLen == 2 ? "中" : "长";

    /// <summary>网页「均分」：倾角 -60..60 均摊，转速按 0.6-0.07i 正负交替。</summary>
    private void DistributeTracks()
    {
        var L = CurrentLayer;
        if (L is null || L.Tracks.Count == 0) return;
        int n = L.Tracks.Count;
        for (int i = 0; i < n; i++)
        {
            L.Tracks[i].Tilt = Mathf.Round(-60f + (120f / Mathf.Max(1, n - 1)) * i);
            L.Tracks[i].Speed = (float)Math.Round((i % 2 == 1 ? -1f : 1f) * (0.6f - i * 0.07f), 3);
        }
        GD.Print("[阵道工坊] 倾角与速度已均分（" + n + " 轨）");
        Rebuild();
    }

    // ── 视口尺寸 ──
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
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && k.Keycode == Key.Escape) { Close(); GetViewport().SetInputAsHandled(); }
    }

    public override void _Process(double d)
    {
        // ★R866：工坊面板不可见时不做自转推进与重绘（原来无条件 QueueRedraw 每帧一次 _Draw）。
        if (!IsVisibleInTree()) return;
        float dt = (float)d;
        if (_autoSpin) _spin += dt * 0.18f * _speedMul;
        if (_stage is not null && GodotObject.IsInstanceValid(_stage)) _stage.QueueRedraw();
    }

    // ══════════════════════════════════════════════════════════
    // 分页
    // ══════════════════════════════════════════════════════════
    private void Rebuild()
    {
        foreach (var c in _body.GetChildren()) c.QueueFree();
        _stage = null!;
        _evalBox = null!;
        _codeBox = null!;
        _stepOut = null!;
        _recipeOut = null!;
        _cardListBox = null!;
        _cardCount = null!;
        _cardBasket = null!;
        _cardMsg = null!;
        switch (_tab)
        {
            case 0: BuildOrbitTab(); break;
            case 1: BuildTplTab(); break;
            case 2: BuildStepTab(); break;
            case 3: BuildStarTab(); break;
            case 4: BuildCodeTab(); break;
            case 5: BuildMineTab(); break;
            case 6: BuildBuildTab(); break;
            case 7: BuildRecipeTab(); break;
            default: BuildHelpTab(); break;
        }
    }

    // ══════════════════════════════════════════════════════════
    // 页 1 · 阵图工坊
    // ══════════════════════════════════════════════════════════
    private void BuildOrbitTab()
    {
        var root = new HBoxContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 8);
        _body.AddChild(root);

        // ── 左：图层 / 轨道 ──
        var left = MakeScroll(286);
        root.AddChild(left);
        var lv = new VBoxContainer { CustomMinimumSize = new Vector2(276, 0) };
        lv.AddThemeConstantOverride("separation", 6);
        left.AddChild(lv);

        lv.AddChild(SectionTitle("阵 名"));
        var nameRow = new HBoxContainer();
        nameRow.AddThemeConstantOverride("separation", 4);
        var nameEdit = new LineEdit { Text = _mapName, CustomMinimumSize = new Vector2(150, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        nameEdit.TextChanged += s => { _mapName = s; };
        nameRow.AddChild(nameEdit);
        var coreEdit = new LineEdit { Text = _coreName, CustomMinimumSize = new Vector2(90, 0) };
        coreEdit.TextChanged += s => { _coreName = s; };
        nameRow.AddChild(coreEdit);
        lv.AddChild(nameRow);
        lv.AddChild(MakeLabel("左：阵名　　右：阵心名", 9, CDim, true));

        lv.AddChild(SectionTitle("图 层（内层在前的顺序参与评价）"));
        if (_layers.Count == 0) lv.AddChild(MakeLabel("尚无阵层。到「经典模板」载入一座，或点下方「＋空阵层」。", 10, CDim, true));
        for (int i = 0; i < _layers.Count; i++)
        {
            int idx = i;
            var L = _layers[i];
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);
            var tagTxt = string.Join("/", L.Tags);
            var b = new Button
            {
                Text = (idx == _activeLayer ? "▶ " : "") + (i + 1) + ". " + L.Name,
                Alignment = HorizontalAlignment.Left,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TooltipText = "流派：" + tagTxt + "　威力：" + L.Pow + "　难度：" + L.Diff,
            };
            b.AddThemeFontSizeOverride("font_size", 11);
            b.Pressed += () =>
            {
                _activeLayer = idx;
                _selTrack = _layers[idx].Tracks.Count > 0 ? 0 : -1;
                Rebuild();
            };
            row.AddChild(b);
            row.AddChild(Btn("✕", () =>
            {
                _layers.RemoveAt(idx);
                _activeLayer = Mathf.Clamp(_activeLayer, 0, Mathf.Max(0, _layers.Count - 1));
                _selTrack = -1;
                Resettle();
                Rebuild();
            }, 11));
            lv.AddChild(row);
            lv.AddChild(MakeLabel("　" + tagTxt + "　威力 " + L.Pow + "　难度 " + L.Diff + "　阵蛊 " + L.Gu.Count, 9, CDim, true));
        }

        var ops = new HBoxContainer();
        ops.AddThemeConstantOverride("separation", 4);
        ops.AddChild(Btn("＋空阵层", () =>
        {
            var L = new WLayer { Name = "自建阵层 " + (_layers.Count + 1), Core = "阵心", Tags = new[] { "自定" } };
            L.Tracks.Add(NewTrack("轨道 1", 0.42f, 0, 0.4f, 6, WorkshopData.Palette[0]));
            L.Tracks.Add(NewTrack("轨道 2", 0.72f, -22, -0.3f, 9, WorkshopData.Palette[1]));
            _layers.Add(L);
            _activeLayer = _layers.Count - 1;
            Resettle();
            Rebuild();
        }, 11));
        ops.AddChild(Btn("＋核心层", () =>
        {
            var L = new WLayer { Name = "阵核", Core = "阵心", Tags = new[] { "自定" } };
            L.Tracks.Add(NewTrack("核", 0.28f, 0, 0.5f, 3, WorkshopData.Palette[4]));
            L.Tracks[0].Subs.Add(new WSub { Angle = 0, Ring = 0.12f });
            _layers.Add(L);
            _activeLayer = _layers.Count - 1;
            Resettle();
            Rebuild();
        }, 11));
        lv.AddChild(ops);

        // 轨道编辑（当前层）
        if (_layers.Count > 0 && _activeLayer >= 0 && _activeLayer < _layers.Count)
        {
            var L = _layers[_activeLayer];
            lv.AddChild(SectionTitle("轨 道 · " + L.Name));
            if (_selTrack < 0 || _selTrack >= L.Tracks.Count)
                lv.AddChild(MakeLabel("点下面的轨道行选中，再调参数", 10, CDim, true));
            for (int i = 0; i < L.Tracks.Count; i++)
            {
                int ti = i;
                var t = L.Tracks[i];
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 4);
                var b = new Button
                {
                    Text = (i == _selTrack ? "● " : "○ ") + t.Name,
                    Alignment = HorizontalAlignment.Left,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                };
                b.AddThemeFontSizeOverride("font_size", 11);
                b.Pressed += () => { _selTrack = ti; Rebuild(); };
                row.AddChild(b);
                row.AddChild(Btn("✕", () => { L.Tracks.RemoveAt(ti); _selTrack = -1; Rebuild(); }, 11));
                lv.AddChild(row);
            }

            if (_selTrack >= 0 && _selTrack < L.Tracks.Count)
            {
                var t = L.Tracks[_selTrack];
                lv.AddChild(SectionTitle("轨 道 参 数"));
                var nameRow2 = new HBoxContainer();
                nameRow2.AddThemeConstantOverride("separation", 4);
                var ne = new LineEdit { Text = t.Name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
                ne.TextChanged += s => { t.Name = s; };
                nameRow2.AddChild(ne);
                lv.AddChild(nameRow2);

                lv.AddChild(Knob("半径", t.R.ToString("0.00"), () =>
                {
                    t.R = Mathf.Clamp(t.R - 0.04f, 0.08f, 1.02f);
                }, () =>
                {
                    t.R = Mathf.Clamp(t.R + 0.04f, 0.08f, 1.02f);
                }, () => { _selTrack = _selTrack; Rebuild(); }));
                lv.AddChild(Knob("倾角", ((int)t.Tilt) + "°", () => t.Tilt -= 8f, () => t.Tilt += 8f, Rebuild));
                lv.AddChild(Knob("转速", t.Speed.ToString("0.00"), () => t.Speed = Mathf.Clamp(t.Speed - 0.08f, -1.2f, 1.2f), () => t.Speed = Mathf.Clamp(t.Speed + 0.08f, -1.2f, 1.2f), Rebuild));
                lv.AddChild(Knob("珠数", t.Glyphs.ToString(), () => t.Glyphs = Math.Max(1, t.Glyphs - 1), () => t.Glyphs = Math.Min(48, t.Glyphs + 1), Rebuild));
                lv.AddChild(Knob("子轨", t.Subs.Count.ToString(), () =>
                {
                    if (t.Subs.Count > 0) t.Subs.RemoveAt(t.Subs.Count - 1);
                }, () =>
                {
                    if (t.Subs.Count < 8) t.Subs.Add(new WSub { Angle = t.Subs.Count * 72, Ring = 0.12f, Color = t.Color });
                }, Rebuild));

                var colorRow = new HBoxContainer();
                colorRow.AddThemeConstantOverride("separation", 4);
                colorRow.AddChild(MakeLabel("颜色", 10, CDim, true));
                foreach (var hex in WorkshopData.Palette)
                {
                    string h = hex;
                    var cb = new Button { CustomMinimumSize = new Vector2(24, 22) };
                    var sbx = new StyleBoxFlat { BgColor = HexColor(h) };
                    cb.AddThemeStyleboxOverride("normal", sbx);
                    cb.Pressed += () => { t.Color = h; t.Subs.ForEach(s => s.Color = h); Rebuild(); };
                    colorRow.AddChild(cb);
                }
                lv.AddChild(colorRow);

                var ops2 = new HBoxContainer();
                ops2.AddThemeConstantOverride("separation", 4);
                ops2.AddChild(Btn("＋轨道", () =>
                {
                    L.Tracks.Add(NewTrack("轨道 " + (L.Tracks.Count + 1), Mathf.Min(1f, 0.3f + 0.16f * L.Tracks.Count), L.Tracks.Count * 18, 0.3f, 6, WorkshopData.Palette[L.Tracks.Count % WorkshopData.Palette.Length]));
                }, 11));
                ops2.AddChild(Btn("复制轨道", () =>
                {
                    var c = new WTrack
                    {
                        Name = t.Name + "·副本", R = Mathf.Min(1.02f, t.R + 0.1f), Tilt = t.Tilt + 12, Speed = -t.Speed,
                        Glyphs = t.Glyphs, Color = t.Color, Phase = t.Phase, Layer = t.Layer,
                    };
                    foreach (var s in t.Subs) c.Subs.Add(new WSub { Angle = s.Angle + 40, Ring = s.Ring, Speed = s.Speed, Glyphs = s.Glyphs, Color = s.Color });
                    L.Tracks.Add(c);
                    Rebuild();
                }, 11));
                lv.AddChild(ops2);
            }

            // 阵蛊（寄生工具蛊）
            lv.AddChild(SectionTitle("寄 生 阵 蛊"));
            foreach (var kv in WorkshopData.Gu)
            {
                string gn = kv.Key;
                var g = kv.Value;
                bool on = L.Gu.Contains(gn);
                var b = new Button
                {
                    Text = (on ? "● " : "○ ") + gn + "　" + g.Desc,
                    Alignment = HorizontalAlignment.Left,
                    TooltipText = "成功率 +" + g.Suc + "　威力 +" + g.Pow.ToString("0.00") + (g.Cap > 0 ? "　节点上限 +" + g.Cap : ""),
                };
                b.AddThemeFontSizeOverride("font_size", 10);
                b.Pressed += () =>
                {
                    if (on) L.Gu.Remove(gn); else L.Gu.Add(gn);
                    Rebuild();
                };
                lv.AddChild(b);
            }
        }

        // ── 中：画布 ──
        var mid = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        mid.AddThemeConstantOverride("separation", 6);
        root.AddChild(mid);

        var bar = new HBoxContainer();
        bar.AddThemeConstantOverride("separation", 4);
        bar.AddChild(Btn("－", () => _zoom = Mathf.Max(0.55f, _zoom / 1.15f)));
        bar.AddChild(Btn("＋", () => _zoom = Mathf.Min(1.8f, _zoom * 1.15f)));
        bar.AddChild(Btn("居中", () => { _zoom = 1f; _spin = 0f; }));
        bar.AddChild(ToggleBtn("自转", _autoSpin, v => _autoSpin = v));
        bar.AddChild(ToggleBtn("网格", _grid, v => _grid = v));
        var trailBtn = new Button { Text = "拖尾:" + TrailName };
        trailBtn.AddThemeFontSizeOverride("font_size", 11);
        trailBtn.Pressed += () => { _trailLen = (_trailLen + 1) % 4; _trail = _trailLen > 0; Rebuild(); };
        bar.AddChild(trailBtn);
        bar.AddChild(ToggleBtn("光晕", _glow, v => _glow = v));
        var fillBtn = new Button { Text = _fillMode ? "填充" : "线条" };
        fillBtn.AddThemeFontSizeOverride("font_size", 11);
        fillBtn.Pressed += () => { _fillMode = !_fillMode; Rebuild(); };
        bar.AddChild(fillBtn);
        var spdBtn = new Button { Text = "倍率 " + _speedMul.ToString("0.#") + "×" };
        spdBtn.AddThemeFontSizeOverride("font_size", 11);
        spdBtn.Pressed += () =>
        {
            float[] steps = { 0.5f, 1f, 1.5f, 2f, 3f };
            int k = 0;
            for (int i = 0; i < steps.Length; i++) if (Mathf.Abs(steps[i] - _speedMul) < 0.01f) k = i;
            _speedMul = steps[(k + 1) % steps.Length];
            Rebuild();
        };
        bar.AddChild(spdBtn);
        mid.AddChild(bar);

        var bar2 = new HBoxContainer();
        bar2.AddThemeConstantOverride("separation", 4);
        bar2.AddChild(Btn("均分", DistributeTracks));
        bar2.AddChild(ToggleBtn("名标", _names, v => _names = v));
        bar2.AddChild(ToggleBtn("连线", _links, v => _links = v));
        bar2.AddChild(Btn("重置", () => { DefaultArray(); _selTrack = 0; Rebuild(); }));
        mid.AddChild(bar2);

        var canvasHolder = MakePanel();
        canvasHolder.SizeFlagsVertical = SizeFlags.ExpandFill;
        mid.AddChild(canvasHolder);
        _stage = new StageCanvas { Workshop = this, MouseFilter = MouseFilterEnum.Stop };
        _stage.SizeFlagsVertical = SizeFlags.ExpandFill;
        _stage.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _stage.CustomMinimumSize = new Vector2(240, 240);
        canvasHolder.AddChild(_stage);

        // ── 右：阵评 + 四元 ──
        var right = MakeScroll(348);
        root.AddChild(right);
        var rv = new VBoxContainer { CustomMinimumSize = new Vector2(338, 0) };
        rv.AddThemeConstantOverride("separation", 6);
        right.AddChild(rv);

        rv.AddChild(SectionTitle("阵 评"));
        _evalBox = new RichTextLabel { BbcodeEnabled = true, FitContent = true, CustomMinimumSize = new Vector2(320, 200), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _evalBox.AddThemeFontSizeOverride("normal_font_size", 12);
        rv.AddChild(_evalBox);

        rv.AddChild(SectionTitle("阵 道 四 元"));
        for (int q = 0; q < WorkshopData.Quad.Count; q++)
        {
            int qi = q;
            var def = WorkshopData.Quad[q];
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);
            var lab = MakeLabel(def.Name + "·" + def.Lv[_quad[qi]], 11, CText, true);
            lab.CustomMinimumSize = new Vector2(96, 0);
            row.AddChild(lab);
            row.AddChild(Btn("－", () => { _quad[qi] = Mathf.Max(0, _quad[qi] - 1); Rebuild(); }, 11));
            row.AddChild(Btn("＋", () => { _quad[qi] = Mathf.Min(3, _quad[qi] + 1); Rebuild(); }, 11));
            var tip = MakeLabel(def.Tip, 9, CDim, true);
            row.AddChild(tip);
            rv.AddChild(row);
        }

        rv.AddChild(SectionTitle("奇 门 八 门"));
        rv.AddChild(ToggleBtn("开奇门局", _qmOn, v => { _qmOn = v; Rebuild(); }));
        var modeRow = new HBoxContainer();
        modeRow.AddThemeConstantOverride("separation", 4);
        modeRow.AddChild(Btn("武侯（常规）", () => { _qmMode = "wuhou"; Rebuild(); }, 11));
        modeRow.AddChild(Btn("风后（自由）", () => { _qmMode = "fenghou"; Rebuild(); }, 11));
        rv.AddChild(modeRow);
        for (int i = 0; i < WorkshopData.Doors.Count; i++)
        {
            int di = i;
            var door = WorkshopData.Doors[i];
            bool on = _doors[i];
            var b = new Button
            {
                Text = (on ? "● " : "○ ") + door.Name + (door.Good ? "（吉）" : "（凶）") + "　" + door.Desc,
                Alignment = HorizontalAlignment.Left,
            };
            b.AddThemeFontSizeOverride("font_size", 10);
            b.Pressed += () => { _doors[di] = !_doors[di]; Rebuild(); };
            rv.AddChild(b);
        }
        rv.AddChild(SectionTitle("八 神"));
        for (int i = 0; i < WorkshopData.Gods.Count; i++)
        {
            int gi = i;
            var g = WorkshopData.Gods[i];
            bool on = _gods[i];
            var b = new Button
            {
                Text = (on ? "● " : "○ ") + g.Name + "　" + g.Desc,
                Alignment = HorizontalAlignment.Left,
                TooltipText = "成功率 " + g.Suc.ToString("+#;-#;0") + "　威力 +" + g.Pow.ToString("0.00"),
            };
            b.AddThemeFontSizeOverride("font_size", 10);
            b.Pressed += () => { _gods[gi] = !_gods[gi]; Rebuild(); };
            rv.AddChild(b);
        }

        UpdateEval();
    }

    private HBoxContainer Knob(string name, string value, Action minus, Action plus, Action refresh)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 4);
        var lab = MakeLabel(name, 11, CText, true);
        lab.CustomMinimumSize = new Vector2(46, 0);
        row.AddChild(lab);
        row.AddChild(Btn("－", () => { minus(); refresh(); }, 11));
        var val = MakeLabel(value, 11, CGold);
        val.CustomMinimumSize = new Vector2(52, 0);
        row.AddChild(val);
        row.AddChild(Btn("＋", () => { plus(); refresh(); }, 11));
        return row;
    }

    private Button ToggleBtn(string text, bool on, Action<bool> set)
    {
        var b = new Button { Text = (on ? "● " : "○ ") + text };
        b.AddThemeFontSizeOverride("font_size", 11);
        b.Pressed += () =>
        {
            bool now = !b.Text!.StartsWith("●");
            b.Text = (now ? "● " : "○ ") + text;
            set(now);
            if (now) b.Modulate = Colors.White; else b.Modulate = new Color(0.65f, 0.65f, 0.65f);
        };
        if (!on) b.Modulate = new Color(0.65f, 0.65f, 0.65f);
        return b;
    }

    // ══════════════════════════════════════════════════════════
    // 页 2 · 经典模板
    // ══════════════════════════════════════════════════════════
    private void BuildTplTab()
    {
        if (string.IsNullOrEmpty(_tplGroup)) _tplGroup = WorkshopData.GroupOrder.Count > 0 ? WorkshopData.GroupOrder[0] : "";

        var root = new HBoxContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 8);
        _body.AddChild(root);

        // 组列表
        var gv = new VBoxContainer { CustomMinimumSize = new Vector2(230, 0) };
        gv.AddThemeConstantOverride("separation", 4);
        root.AddChild(gv);
        gv.AddChild(SectionTitle("模 板 分 组"));
        foreach (var g in WorkshopData.GroupOrder)
        {
            string gg = g;
            int cnt = WorkshopData.ByGroup.TryGetValue(g, out var lst) ? lst.Count : 0;
            var b = new Button
            {
                Text = (g == _tplGroup ? "▶ " : "　") + g + "（" + cnt + "）",
                Alignment = HorizontalAlignment.Left,
            };
            b.AddThemeFontSizeOverride("font_size", 11);
            b.Pressed += () => { _tplGroup = gg; _tplSel = 0; Rebuild(); };
            gv.AddChild(b);
        }
        gv.AddChild(MakeLabel("合计 " + WorkshopData.All.Count + " 条", 10, CDim, true));

        // 条目列表
        var midScroll = MakeScroll();
        midScroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        root.AddChild(midScroll);
        var mv = new VBoxContainer { CustomMinimumSize = new Vector2(360, 0) };
        mv.AddThemeConstantOverride("separation", 3);
        midScroll.AddChild(mv);
        var items = WorkshopData.ByGroup.TryGetValue(_tplGroup, out var l2) ? l2 : new List<WTpl>();
        if (items.Count == 0) mv.AddChild(MakeLabel("（空）", 11, CDim, true));
        for (int i = 0; i < items.Count; i++)
        {
            int ii = i;
            var t = items[i];
            var b = new Button
            {
                Text = (i == _tplSel ? "▶ " : "") + t.Name + "　·　" + t.Rings.Length + " 轨",
                Alignment = HorizontalAlignment.Left,
                TooltipText = t.Desc,
            };
            b.AddThemeFontSizeOverride("font_size", 12);
            b.Pressed += () => { _tplSel = ii; Rebuild(); };
            mv.AddChild(b);
        }

        // 详情
        var rv = new VBoxContainer { CustomMinimumSize = new Vector2(330, 0) };
        rv.AddThemeConstantOverride("separation", 6);
        root.AddChild(rv);
        rv.AddChild(SectionTitle("模 板 详 情"));
        var info = new RichTextLabel { BbcodeEnabled = true, FitContent = true, CustomMinimumSize = new Vector2(320, 260) };
        info.AddThemeFontSizeOverride("normal_font_size", 12);
        rv.AddChild(info);

        if (_tplSel >= 0 && _tplSel < items.Count)
        {
            var t = items[_tplSel];
            var sb = new System.Text.StringBuilder();
            sb.Append("[font_size=17][color=#f6dfae]").Append(t.Name).Append("[/color][/font_size]\n");
            sb.Append("[color=#8794a8]").Append(t.Group).Append("[/color]\n\n");
            sb.Append("[color=#c3cfdf]").Append(t.Desc).Append("[/color]\n\n");
            sb.Append("[color=#f6dfae]阵心[/color] ").Append(t.Core).Append('\n');
            sb.Append("[color=#f6dfae]流派[/color] ").Append(string.Join(" · ", t.Tags)).Append('\n');
            sb.Append("[color=#f6dfae]威力[/color] ").Append(t.Pow).Append("　[color=#f6dfae]难度[/color] ").Append(t.Diff).Append("\n\n");
            for (int i = 0; i < t.Rings.Length; i++)
            {
                var r = t.Rings[i];
                sb.Append("[color=#7fd8ff]").Append(i + 1).Append(". ").Append(r.Name).Append("[/color]　半径 ")
                  .Append(r.R.ToString("0.00")).Append("　倾角 ").Append(((int)r.Tilt)).Append("°　转速 ")
                  .Append(r.Speed.ToString("0.00")).Append("　珠 ").Append(r.Glyphs)
                  .Append("　子轨 ").Append(r.Subs).Append('\n');
            }
            info.Text = sb.ToString();

            var acts = new HBoxContainer();
            acts.AddThemeConstantOverride("separation", 6);
            acts.AddChild(Btn("载 入（替换当前）", () => { ApplyTemplate(t, false); _tab = 0; Rebuild(); }, 13));
            acts.AddChild(Btn("叠 加 为 层", () => { ApplyTemplate(t, true); _tab = 0; Rebuild(); }, 13));
            rv.AddChild(acts);
            rv.AddChild(MakeLabel("载入＝清空重来；叠加＝作为复合阵的一层并重算威力与成功率。", 10, CDim, true));
        }
        else
        {
            info.Text = "[color=#8794a8]左侧选一个分组，中间点一条阵法，这里给出阵心、流派、威力、难度与全部轨道参数。[/color]";
        }
    }

    private void ApplyTemplate(WTpl t, bool append)
    {
        if (!append) { _layers.Clear(); }
        var L = new WLayer { Name = t.Name, Core = t.Core, Tags = t.Tags, Pow = t.Pow, Diff = t.Diff };
        for (int i = 0; i < t.Rings.Length; i++)
        {
            var r = t.Rings[i];
            var tr = new WTrack
            {
                Name = r.Name, R = r.R, Tilt = r.Tilt, Speed = r.Speed, Glyphs = r.Glyphs,
                Color = r.Color, Phase = i * 0.9f, Layer = _layers.Count,
            };
            for (int s = 0; s < r.Subs; s++) tr.Subs.Add(new WSub { Angle = s * (360f / Mathf.Max(1, r.Subs)), Ring = 0.12f, Color = r.Color });
            L.Tracks.Add(tr);
        }
        _layers.Add(L);
        _activeLayer = _layers.Count - 1;
        _selTrack = 0;
        Resettle();
        GD.Print("[阵道工坊] " + (append ? "叠加" : "载入") + "模板：" + t.Name + "（" + t.Rings.Length + " 轨）");
    }

    /// <summary>照网页 buildTemplate 的口径重算 阵心名 / 图名。</summary>
    private void Resettle()
    {
        if (_layers.Count == 0) { _coreName = "阵心"; _mapName = "空阵"; return; }
        var last = _layers[_layers.Count - 1];
        _coreName = _layers.Count == 1 ? (string.IsNullOrEmpty(last.Core) ? "阵心" : last.Core) : "复合阵心";
        _mapName = _layers.Count == 1 ? last.Name : "复合阵 · " + _layers.Count + "层";
        if (_layers.Count > 0) _activeLayer = Mathf.Clamp(_activeLayer, 0, _layers.Count - 1);
    }

    private static WTrack NewTrack(string name, float r, float tilt, float speed, int glyphs, string color) =>
        new() { Name = name, R = r, Tilt = tilt, Speed = speed, Glyphs = glyphs, Color = color };

    /// <summary>网页 defaultArray()：基础灵阵 6 核 · 3 轨。</summary>
    private void DefaultArray()
    {
        _layers.Clear();
        var L = new WLayer { Name = "基础灵阵", Core = "阵心", Tags = new[] { "未定" }, Pow = 60, Diff = 2 };
        L.Tracks.Add(new WTrack { Name = "轨道 1", R = 0.40f, Tilt = 14, Speed = 0.52f, Glyphs = 6, Color = "#e8c47a", Subs = { new WSub { Angle = 0, Ring = 0.1f }, new WSub { Angle = 180, Ring = 0.1f } } });
        L.Tracks.Add(new WTrack { Name = "轨道 2", R = 0.62f, Tilt = -26, Speed = -0.34f, Glyphs = 8, Color = "#7fd8ff", Subs = { new WSub { Angle = 90, Ring = 0.1f } } });
        L.Tracks.Add(new WTrack { Name = "轨道 3", R = 0.86f, Tilt = 40, Speed = 0.20f, Glyphs = 11, Color = "#c79bff", Subs = { new WSub { Angle = 0, Ring = 0.1f }, new WSub { Angle = 200, Ring = 0.1f } } });
        _layers.Add(L);
        _activeLayer = 0;
        _coreName = "阵心";
        _mapName = "基础灵阵";
    }

    // ══════════════════════════════════════════════════════════
    // 页 3 · 步阵台
    // ══════════════════════════════════════════════════════════
    private int StepMaxRings() => Mathf.Min(5, _turn);

    private void StepResize()
    {
        int max = StepMaxRings();
        if (_rings > max) _rings = max;
        if (_rings < 1) _rings = 1;
        int need = _rings * 4;
        while (_slots.Count < need) _slots.Add((null, null));
        if (_slots.Count > need) _slots.RemoveRange(need, _slots.Count - need);
        if (_activeSlot >= _slots.Count) _activeSlot = 0;
    }

    private void BuildStepTab()
    {
        StepResize();
        var root = new HBoxContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 8);
        _body.AddChild(root);

        var lv = new VBoxContainer { CustomMinimumSize = new Vector2(560, 0) };
        lv.AddThemeConstantOverride("separation", 6);
        root.AddChild(lv);

        lv.AddChild(SectionTitle("阵 心 蛊 · 转 数（转数决定可布环数）"));
        var turnRow = new HBoxContainer();
        turnRow.AddThemeConstantOverride("separation", 4);
        for (int i = 1; i <= 5; i++)
        {
            int tv = i;
            var b = new Button { Text = WorkshopData.TurnName[i] };
            b.AddThemeFontSizeOverride("font_size", 12);
            b.Modulate = i == _turn ? Colors.White : new Color(0.62f, 0.62f, 0.62f);
            b.Pressed += () => { _turn = tv; StepResize(); Rebuild(); };
            turnRow.AddChild(b);
        }
        lv.AddChild(turnRow);

        lv.AddChild(SectionTitle("环 数（上限 " + StepMaxRings() + "）"));
        var ringRow = new HBoxContainer();
        ringRow.AddThemeConstantOverride("separation", 4);
        for (int i = 1; i <= 5; i++)
        {
            int rv2 = i;
            var b = new Button { Text = i + " 环" };
            b.AddThemeFontSizeOverride("font_size", 12);
            if (i > StepMaxRings())
            {
                b.Disabled = true;
                b.Modulate = new Color(0.4f, 0.4f, 0.4f);
            }
            else b.Modulate = i == _rings ? Colors.White : new Color(0.62f, 0.62f, 0.62f);
            b.Pressed += () => { _rings = rv2; StepResize(); Rebuild(); };
            ringRow.AddChild(b);
        }
        lv.AddChild(ringRow);

        lv.AddChild(SectionTitle("步 阵 盘（每环四方位 · 点格选中）"));
        var board = new GridContainer { Columns = 5 };
        board.AddThemeConstantOverride("h_separation", 4);
        board.AddThemeConstantOverride("v_separation", 4);
        lv.AddChild(board);
        board.AddChild(MakeLabel("", 10, CDim));
        foreach (var dn in WorkshopData.DirName) board.AddChild(MakeLabel(dn, 11, CGold));
        for (int r = 0; r < _rings; r++)
        {
            board.AddChild(MakeLabel((r + 1) + " 环", 11, CGold, true));
            for (int d = 0; d < 4; d++)
            {
                int idx = r * 4 + d;
                var sl = _slots[idx];
                string txt = (sl.El is null ? "· 空" : sl.El + (sl.Gu is null ? "" : " " + sl.Gu));
                var b = new Button
                {
                    Text = (idx == _activeSlot ? "▶ " : "") + txt,
                    CustomMinimumSize = new Vector2(112, 46),
                };
                b.AddThemeFontSizeOverride("font_size", 12);
                if (sl.El is not null)
                {
                    var sb = new StyleBoxFlat { BgColor = HexColor(ElColor(sl.El)).Darkened(0.72f) };
                    sb.SetContentMarginAll(3);
                    b.AddThemeStyleboxOverride("normal", sb);
                }
                b.Pressed += () => { _activeSlot = idx; Rebuild(); };
                board.AddChild(b);
            }
        }

        lv.AddChild(SectionTitle("嵌 蛊 · 五 行 石（先点上方格子选位）"));
        var elRow = new HBoxContainer();
        elRow.AddThemeConstantOverride("separation", 4);
        foreach (var el in WorkshopData.Els)
        {
            string en = el.Name;
            var b = new Button { Text = en, TooltipText = el.Desc, CustomMinimumSize = new Vector2(56, 0) };
            b.AddThemeFontSizeOverride("font_size", 13);
            var sb = new StyleBoxFlat { BgColor = HexColor(el.Color).Darkened(0.6f) };
            b.AddThemeStyleboxOverride("normal", sb);
            b.Pressed += () =>
            {
                var sl = _slots[_activeSlot];
                _slots[_activeSlot] = (sl.El == en ? null! : en, sl.Gu);
                Rebuild();
            };
            elRow.AddChild(b);
        }
        lv.AddChild(elRow);

        var fillRow = new HBoxContainer();
        fillRow.AddThemeConstantOverride("separation", 6);
        fillRow.AddChild(Btn("一键铺满阵眼石", () =>
        {
            StepResize();
            var els = WorkshopData.Els;
            for (int i = 0; i < _slots.Count && els.Count > 0; i++)
                _slots[i] = (els[i % els.Count].Name, _slots[i].Gu);
            Rebuild();
            GD.Print("[阵道工坊] 步阵台已铺满阵眼石（" + _slots.Count + " 位）");
        }, 11));
        fillRow.AddChild(Btn("清空所有阵眼", () =>
        {
            for (int i = 0; i < _slots.Count; i++) _slots[i] = (null!, null!);
            Rebuild();
            GD.Print("[阵道工坊] 步阵台阵眼已清空");
        }, 11));
        lv.AddChild(fillRow);

        var guScroll = MakeScroll();
        guScroll.CustomMinimumSize = new Vector2(0, 190);
        lv.AddChild(guScroll);
        var guBox = new VBoxContainer();
        guBox.AddThemeConstantOverride("separation", 2);
        guScroll.AddChild(guBox);
        foreach (var g in WorkshopData.GuLib)
        {
            string gn = g.Name;
            var b = new Button
            {
                Text = gn + "　[" + g.Cat + "]　" + g.Desc,
                Alignment = HorizontalAlignment.Left,
            };
            b.AddThemeFontSizeOverride("font_size", 10);
            b.Pressed += () =>
            {
                var sl = _slots[_activeSlot];
                if (sl.El is null) { GD.Print("[阵道工坊] 先给该格嵌五行石"); return; }
                _slots[_activeSlot] = (sl.El, sl.Gu == gn ? null : gn);
                Rebuild();
            };
            guBox.AddChild(b);
        }

        // 右侧结果
        var rv = MakeScroll(420);
        root.AddChild(rv);
        var rb = new VBoxContainer { CustomMinimumSize = new Vector2(410, 0) };
        rb.AddThemeConstantOverride("separation", 6);
        rv.AddChild(rb);
        rb.AddChild(SectionTitle("阵 效 结 算"));
        _stepOut = new RichTextLabel { BbcodeEnabled = true, FitContent = true, CustomMinimumSize = new Vector2(400, 150) };
        _stepOut.AddThemeFontSizeOverride("normal_font_size", 12);
        rb.AddChild(_stepOut);
        rb.AddChild(SectionTitle("杀 招 配 方"));
        _recipeOut = new RichTextLabel { BbcodeEnabled = true, FitContent = true, CustomMinimumSize = new Vector2(400, 320) };
        _recipeOut.AddThemeFontSizeOverride("normal_font_size", 11);
        rb.AddChild(_recipeOut);

        UpdateStep();
    }

    private static string ElColor(string el)
    {
        foreach (var e in WorkshopData.Els) if (e.Name == el) return e.Color;
        return "#e8c47a";
    }

    private void UpdateStep()
    {
        if (_stepOut is null || !GodotObject.IsInstanceValid(_stepOut)) return;
        float scale = 1f + 0.18f * (_turn - 1);
        var eff = WorkshopStep.Run(_turn, _rings, _slots);
        var sum = new Dictionary<string, float>
        {
            ["伤害"] = eff.Dmg, ["控制"] = eff.Ctl, ["防护"] = eff.Def, ["辅助"] = eff.Aux, ["侵蚀"] = eff.Erode,
        };
        int placed = eff.Placed;
        var sb = new System.Text.StringBuilder();
        sb.Append("[color=#f6dfae]").Append(WorkshopData.TurnName[_turn]).Append("阵心 · ").Append(_rings).Append(" 环 · 已嵌 ").Append(placed).Append(" 位[/color]\n");
        sb.Append("[color=#8794a8]转数系数 ×").Append(scale.ToString("0.00")).Append("，每外一环衰减 12%[/color]\n\n");
        (string Name, string Key, string Color)[] bars =
        {
            ("伤害", "伤害", "#ff8f6b"), ("控制", "控制", "#7fd8ff"), ("防护", "防护", "#8ce6b8"),
            ("辅助", "辅助", "#e8c47a"), ("侵蚀", "侵蚀", "#c79bff"),
        };
        foreach (var bar in bars)
        {
            float v = sum[bar.Key];
            sb.Append("[color=").Append(bar.Color).Append("]").Append(bar.Name).Append("[/color]　")
              .Append(Mathf.RoundToInt(v)).Append("　");
            int n = Mathf.Clamp(Mathf.RoundToInt(v / 4f), 0, 30);
            sb.Append("[color=").Append(bar.Color).Append("]").Append(new string('▮', n)).Append("[/color]\n");
        }
        _stepOut.Text = sb.ToString();

        // 配方
        var equipped = new HashSet<string>();
        foreach (var sl in _slots) if (sl.El is not null && sl.Gu is not null) equipped.Add(sl.Gu);
        var rb = new System.Text.StringBuilder();
        foreach (var r in WorkshopData.Recipes)
        {
            int have = 0;
            foreach (var n in r.Need) if (equipped.Contains(n)) have++;
            bool ok = have == r.Need.Length;
            rb.Append(ok ? "[color=#8ce6b8]● " : "[color=#8794a8]○ ")
              .Append(r.Name).Append("[/color]　[color=#6d7889]").Append(r.Tier).Append(" · 达成 ").Append(have).Append('/').Append(r.Need.Length).Append("[/color]\n");
            rb.Append("[color=#c3cfdf]　　需 ").Append(string.Join(" + ", r.Need)).Append("[/color]\n");
            rb.Append("[color=#8794a8]　　").Append(r.Stream).Append(" — ").Append(r.Fx).Append("[/color]\n");
        }
        _recipeOut.Text = rb.ToString();
    }

    // ══════════════════════════════════════════════════════════
    // 页 4 · 星阵
    // ══════════════════════════════════════════════════════════
    private void BuildStarTab()
    {
        var v = new VBoxContainer();
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.AddThemeConstantOverride("separation", 10);
        _body.AddChild(v);
        v.AddChild(SectionTitle("周 天 星 斗 大 阵"));
        var t = new RichTextLabel { BbcodeEnabled = true, FitContent = true };
        t.AddThemeFontSizeOverride("normal_font_size", 13);
        t.Text = "星阵推演与阵图工坊共用同一套阵道数据：\n\n"
               + "· 日月双主星 2 曜、五曜 5 星、三垣 " + GuArrayAtlasData.EnclosureTotal + " 主星、二十八宿 " + GuArrayAtlasData.MansionStarTotal() + " 星官，共 "
               + GuArrayAtlasData.All.Count + " 个节点；\n"
               + "· 可缩放、可自转、可隐去名标与连线，点星看释义；\n"
               + "· 点「起阵」一次点亮周天星斗，看满阵爆发。\n\n"
               + "星阵本体在独立全屏视图中打开（与阵图工坊互不遮挡）。";
        v.AddChild(t);
        v.AddChild(Btn("打 开 周 天 星 斗 星 图", () =>
        {
            try { GuArrayAtlasPanel.Toggle(this); } catch (Exception e) { GD.PrintErr("[阵道工坊] 星图打开失败: " + e.Message); }
        }, 14));
        v.AddChild(Btn("关 闭 星 图", () =>
        {
            try { GuArrayAtlasPanel.Close(); } catch { }
        }, 12));
    }

    // ══════════════════════════════════════════════════════════
    // 页 5 · 代码互通
    // ══════════════════════════════════════════════════════════
    private void BuildCodeTab()
    {
        var v = new VBoxContainer();
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.AddThemeConstantOverride("separation", 6);
        _body.AddChild(v);
        v.AddChild(SectionTitle("阵 图 代 码（与网页同一格式，可双向粘贴）"));
        _codeBox = new TextEdit
        {
            Text = ExportJson(),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            Editable = true,
        };
        _codeBox.AddThemeFontSizeOverride("font_size", 11);
        v.AddChild(_codeBox);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(Btn("刷新导出", () => { _codeBox.Text = ExportJson(); }, 12));
        row.AddChild(Btn("导入这段代码", () =>
        {
            if (ImportJson(_codeBox.Text)) { _tab = 0; Rebuild(); }
            else GD.PrintErr("[阵道工坊] 导入失败：JSON 结构不符（必须含 tracks 数组）");
        }, 12));
        row.AddChild(Btn("复制到剪贴板", () => { DisplayServer.ClipboardSet(_codeBox.Text); GD.Print("[阵道工坊] 代码已复制"); }, 12));
        row.AddChild(Btn("从文件导入…", () =>
        {
            var fd = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = false,
                Title = "选一个阵图 JSON",
                CurrentDir = SaveDir,
            };
            fd.AddFilter("*.json", "阵图 JSON");
            fd.FileSelected += path =>
            {
                try
                {
                    using var fa = FileAccess.Open(path, FileAccess.ModeFlags.Read);
                    if (fa is null) { GD.PrintErr("[阵道工坊] 打不开文件 " + path); return; }
                    if (ImportJson(fa.GetAsText())) { _tab = 0; Rebuild(); }
                    else GD.PrintErr("[阵道工坊] 文件里没有 tracks 数组，导入失败");
                }
                catch (Exception e) { GD.PrintErr("[阵道工坊] 文件导入失败: " + e.Message); }
                finally { fd.QueueFree(); }
            };
            fd.Canceled += () => fd.QueueFree();
            AddChild(fd);
            fd.PopupCentered(new Vector2I(760, 520));
        }, 12));
        v.AddChild(row);
        v.AddChild(MakeLabel("格式：{app, version, name, core{name}, quad{ji,yan,mo,yao}, qimen{on,mode,doors,gods}, layers[], view{}, tracks[{name,r,tilt,speed,glyphs,color,phase,subs[]}]}", 10, CDim, true));
    }

    // ══════════════════════════════════════════════════════════
    // 页 6 · 我的阵图
    // ══════════════════════════════════════════════════════════
    private const string SaveDir = "user://gu_arrays";

    private void BuildMineTab()
    {
        var v = new VBoxContainer();
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.AddThemeConstantOverride("separation", 6);
        _body.AddChild(v);
        v.AddChild(SectionTitle("我 的 阵 图（" + SaveDir + "）"));

        var nameRow = new HBoxContainer();
        nameRow.AddThemeConstantOverride("separation", 6);
        var nameEdit = new LineEdit { Text = _mapName, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        nameRow.AddChild(nameEdit);
        nameRow.AddChild(Btn("存 档", () =>
        {
            try
            {
                DirAccess.MakeDirRecursiveAbsolute(SaveDir);
                string safe = nameEdit.Text.Trim().Length == 0 ? "未命名" : nameEdit.Text.Trim();
                foreach (char c in "\\/:*?\"<>|") safe = safe.Replace(c, '_');
                string path = SaveDir + "/" + safe + ".json";
                using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
                if (f is null) { GD.PrintErr("[阵道工坊] 存档失败 " + path); return; }
                f.StoreString(ExportJson());
                GD.Print("[阵道工坊] 已存档 " + path);
                Rebuild();
            }
            catch (Exception e) { GD.PrintErr("[阵道工坊] 存档异常: " + e.Message); }
        }, 12));
        v.AddChild(nameRow);

        var scroll = MakeScroll();
        scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        v.AddChild(scroll);
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 3);
        scroll.AddChild(list);

        var files = new List<string>();
        try
        {
            if (DirAccess.DirExistsAbsolute(SaveDir))
            {
                var dir = DirAccess.Open(SaveDir);
                if (dir is not null)
                    foreach (var fn in dir.GetFiles()) if (fn.EndsWith(".json")) files.Add(fn);
            }
        }
        catch (Exception e) { GD.PrintErr("[阵道工坊] 列存档失败: " + e.Message); }

        if (files.Count == 0) list.AddChild(MakeLabel("（还没有存档）", 11, CDim, true));
        files.Sort();
        foreach (var fn in files)
        {
            string f = fn;
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);
            var b = new Button { Text = f, Alignment = HorizontalAlignment.Left, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            b.AddThemeFontSizeOverride("font_size", 11);
            b.Pressed += () =>
            {
                try
                {
                    using var fa = FileAccess.Open(SaveDir + "/" + f, FileAccess.ModeFlags.Read);
                    if (fa is null) return;
                    if (ImportJson(fa.GetAsText())) { _tab = 0; Rebuild(); }
                }
                catch (Exception e) { GD.PrintErr("[阵道工坊] 读取失败: " + e.Message); }
            };
            row.AddChild(b);
            row.AddChild(Btn("删", () =>
            {
                try { DirAccess.RemoveAbsolute(SaveDir + "/" + f); } catch { }
                Rebuild();
            }, 11));
            list.AddChild(row);
        }
    }
    // ══════════════════════════════════════════════════════════
    // 页 8 · 蛊方（蛊界永生 0.4.24 的 500 条炼制配方）
    // ══════════════════════════════════════════════════════════
    private sealed class RecipePart
    {
        public string N { get; set; } = "";
        public int C { get; set; } = 1;
    }

    private sealed class WRecipe
    {
        public string Id { get; set; } = "";
        public string Out { get; set; } = "";
        public string Base { get; set; } = "";
        public string Desc { get; set; } = "";
        public int Rank { get; set; }
        public double Chance { get; set; }
        public double Yuanshi { get; set; }
        public double Zhenyuan { get; set; }
        public bool Benming { get; set; }
        public List<RecipePart> Gus { get; set; } = new();
        public List<RecipePart> Items { get; set; } = new();
    }

    private sealed class RecipeRoot
    {
        public List<WRecipe> Items { get; set; } = new();
    }

    private static List<WRecipe>? _recipes;
    private string _recQuery = "";
    private int _recRank;
    private bool _recOnlyReady;
    private VBoxContainer _recList = null!;
    private RichTextLabel _recDetail = null!;
    private Button? _recToBasket;
    private Button? _recProd;
    private WRecipe? _recCur;

    private static List<WRecipe> Recipes()
    {
        if (_recipes is not null) return _recipes;
        _recipes = new List<WRecipe>();
        try
        {
            const string path = "res://GuWheelMod/manual/gu_recipes.json";
            if (!FileAccess.FileExists(path)) return _recipes;
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (f is null) return _recipes;
            var dto = System.Text.Json.JsonSerializer.Deserialize<RecipeRoot>(f.GetAsText(),
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (dto?.Items is not null) _recipes = dto.Items;
        }
        catch (Exception e) { GD.PrintErr("[阵道工坊] 蛊方读取失败：" + e.Message); }
        return _recipes;
    }

    private void BuildRecipeTab()
    {
        var all = Recipes();
        var root = new HBoxContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 8);
        _body.AddChild(root);

        // 左：筛选 + 配方列表
        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        left.AddThemeConstantOverride("separation", 5);
        root.AddChild(left);
        left.AddChild(SectionTitle("蛊 方 · 蛊 界 永 生 炼 制 配 方（" + all.Count + " 条）"));

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var se = new LineEdit { PlaceholderText = "搜产物名", SizeFlagsHorizontal = SizeFlags.ExpandFill, Text = _recQuery };
        se.AddThemeFontSizeOverride("font_size", 11);
        se.TextChanged += t => { _recQuery = t; FillRecipeList(); };
        row.AddChild(se);
        left.AddChild(row);

        var chips = new HBoxContainer();
        chips.AddThemeConstantOverride("separation", 4);
        chips.AddChild(MakeLabel("转数", 11, CText, true));
        for (int i = 0; i <= 5; i++)
        {
            int t = i;
            var b = Btn(t == 0 ? "全部" : t + " 转", () => { _recRank = t; FillRecipeList(); }, 11);
            chips.AddChild(b);
        }
        chips.AddChild(MakeLabel("　", 11, CText, true));
        var onlyBtn = new Button { Text = _recOnlyReady ? "● 只看需蛊齐全" : "只看需蛊齐全" };
        onlyBtn.AddThemeFontSizeOverride("font_size", 11);
        onlyBtn.TooltipText = "只列「需蛊」全部能在炼蛊台蛊池里找到的蛊方";
        onlyBtn.Pressed += () => { _recOnlyReady = !_recOnlyReady; Rebuild(); };
        chips.AddChild(onlyBtn);
        left.AddChild(chips);

        var scroll = MakeScroll();
        scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        left.AddChild(scroll);
        _recList = new VBoxContainer { CustomMinimumSize = new Vector2(520, 0) };
        _recList.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(_recList);

        // 右：详情
        var right = MakePanel();
        right.CustomMinimumSize = new Vector2(380, 0);
        root.AddChild(right);
        var rv = new VBoxContainer();
        rv.AddThemeConstantOverride("separation", 6);
        right.AddChild(rv);
        var rs = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        rv.AddChild(rs);
        _recDetail = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, SelectionEnabled = true };
        _recDetail.AddThemeFontSizeOverride("normal_font_size", 12);
        rs.AddChild(_recDetail);

        _recToBasket = Btn("按此方选蛊 → 阵盘", () => { if (_recCur != null) SendRecipeToBasket(_recCur, false); }, 12);
        _recToBasket.Disabled = true;
        _recToBasket.TooltipText = "把这条蛊方的「需蛊」一键放进阵盘篮筐，只算已有的蛊";
        rv.AddChild(_recToBasket);
        var prodRow = new HBoxContainer();
        prodRow.AddThemeConstantOverride("separation", 6);
        _recProd = Btn("产物也入篮", () => { if (_recCur != null) SendRecipeToBasket(_recCur, true); }, 11);
        _recProd.Disabled = true;
        prodRow.AddChild(_recProd);
        rv.AddChild(prodRow);

        FillRecipeList();
        _recDetail.Text = all.Count == 0
            ? "[color=#a02521]蛊方数据缺失：res://GuWheelMod/manual/gu_recipes.json[/color]"
            : "[color=#6d6359]左侧点一条配方看详情。数据来源：蛊界永生 0.4.24 的 recipes.json（500 条）。[/color]";
    }

    private void FillRecipeList()
    {        if (_recList is null || !GodotObject.IsInstanceValid(_recList)) return;
        foreach (var c in _recList.GetChildren()) c.QueueFree();

        int shown = 0;
        foreach (var r in Recipes())
        {
            if (_recRank > 0 && r.Rank != _recRank) continue;
            if (!string.IsNullOrEmpty(_recQuery) && r.Out.IndexOf(_recQuery, StringComparison.Ordinal) < 0) continue;
            if (_recOnlyReady && !RecipeReady(r)) continue;
            if (shown >= 240) break;
            shown++;

            var parts = new List<string>();
            foreach (var it in r.Items) parts.Add(it.N + "×" + it.C);
            foreach (var g in r.Gus) parts.Add(g.N + "×" + g.C);
            string line = (RecipeReady(r) ? "✓ " : "") + r.Out + "　" + (int)r.Chance + "%　" + string.Join(" ", parts);
            var b = Btn(line, () => ShowRecipe(r), 11);
            b.Alignment = HorizontalAlignment.Left;
            _recList.AddChild(b);
        }
        if (shown == 0)
            _recList.AddChild(MakeLabel("没有匹配的配方", 11, CDim, true));
    }

    private static int PoolIdx(string name)
    {
        string kb = name.TrimEnd('蛊');
        return GuCards.All.FindIndex(c => c.Name == name || c.Name == kb || c.Name.TrimEnd('蛊') == kb);
    }

    /// <summary>该蛊方的「需蛊」有几味在蛊池里。</summary>
    private static int RecipeHit(WRecipe r)
    {
        int hit = 0;
        foreach (var g in r.Gus) if (PoolIdx(g.N) >= 0) hit++;
        return hit;
    }

    private static bool RecipeReady(WRecipe r) => r.Gus.Count > 0 && RecipeHit(r) == r.Gus.Count;

    private void ShowRecipe(WRecipe r)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("[color=#e8c47a][b]").Append(r.Out).Append("[/b][/color]\n\n");
        sb.Append("转数 ").Append(r.Rank).Append("　成功率 ").Append((int)r.Chance).Append("%")
          .Append(r.Benming ? "　[b]本命蛊方[/b]" : "").Append("\n");
        sb.Append("耗元石 ").Append(r.Yuanshi).Append("　真元 ").Append(r.Zhenyuan).Append("\n");
        if (r.Items.Count > 0)
        {
            sb.Append("\n[color=#e8c47a]材料[/color]\n");
            foreach (var it in r.Items) sb.Append("· ").Append(it.N).Append(" × ").Append(it.C).Append("\n");
        }
        if (r.Gus.Count > 0)
        {
            sb.Append("\n[color=#e8c47a]需蛊[/color]\n");
            foreach (var g in r.Gus) sb.Append("· ").Append(g.N).Append(" × ").Append(g.C).Append("\n");
        }
        if (!string.IsNullOrEmpty(r.Base)) sb.Append("\n主蛊：").Append(r.Base).Append("\n");
        if (!string.IsNullOrEmpty(r.Desc)) sb.Append("\n").Append(r.Desc).Append("\n");

        int hit = GuCards.All.FindIndex(c => c.Name == r.Out || c.Name == r.Out.TrimEnd('蛊'));
        sb.Append("\n");
        if (hit >= 0) sb.Append("[color=#7bb86a]此产物在炼蛊台蛊池内（第 ").Append(hit + 1).Append(" 条）。[/color]");
        else sb.Append("[color=#8a8078]此产物不在炼蛊台蛊池内（蛊池 ").Append(GuCards.All.Count).Append(" 条，本配方出自蛊界永生）。[/color]");

        int gHit = RecipeHit(r);
        sb.Append("\n[color=#6d6359]需蛊 ").Append(r.Gus.Count).Append(" 种，其中 ").Append(gHit).Append(" 种在蛊池内。[/color]");

        _recCur = r;
        if (_recToBasket != null && GodotObject.IsInstanceValid(_recToBasket))
        {
            _recToBasket.Disabled = false;
            _recToBasket.Text = "按此方选蛊 → 阵盘（命中 " + gHit + "/" + r.Gus.Count + "）";
        }
        if (_recProd != null && GodotObject.IsInstanceValid(_recProd)) _recProd.Disabled = false;
        _recDetail.Text = sb.ToString();
    }

    /// <summary>把蛊方的「需蛊」搬进阵盘的篮筐，然后切到阵盘页（tab 6）。</summary>
    private void SendRecipeToBasket(WRecipe r, bool includeProduct)
    {
        _cardSel.Clear();
        var names = new List<string>();
        foreach (var g in r.Gus) names.Add(g.N);
        if (includeProduct) names.Add(r.Out);
        if (names.Count == 0 && !string.IsNullOrEmpty(r.Out)) names.Add(r.Out);

        int miss = 0;
        foreach (var n in names)
        {
            if (_cardSel.Count >= 12) { miss++; continue; }
            string k = n;
            string kb = k.TrimEnd('蛊');
            int idx = GuCards.All.FindIndex(c => c.Name == k || c.Name == kb || c.Name.TrimEnd('蛊') == kb);
            if (idx >= 0) _cardSel.Add(idx); else miss++;
        }
        _cardName = r.Out + (r.Benming ? "·本命方" : "·蛊方");
        _cardDao = ""; _cardTurn = 0; _cardQuery = "";
        _tab = 6;
        Rebuild();
        GD.Print("[阵道工坊] 蛊方入篮：" + names.Count + " 名，命中 " + _cardSel.Count + "，未命中 " + miss);
    }

    // ══════════════════════════════════════════════════════════
    // 页 9 · 帮助（网页「使用帮助」弹窗的落地版）
    // ══════════════════════════════════════════════════════════
    private void BuildHelpTab()
    {
        var scroll = MakeScroll();
        scroll.SetAnchorsPreset(LayoutPreset.FullRect);
        scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _body.AddChild(scroll);
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(760, 0) };
        v.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(v);

        v.AddChild(SectionTitle("阵 道 玉 简 · 使 用 帮 助"));
        v.AddChild(MakeLabel("本遗物把「阵道结构 · 灵阵推演」网页的整体功能搬进游戏，九页各司其职。", 11, CText, true));
        v.AddChild(MakeLabel("", 6, CText));

        (string, string)[] rows =
        {
            ("阵图工坊", "建阵、调阵。左栏换阵名/阵心名、增删图层与轨道；中栏看阵盘（点珠点可直接选中该轨道），工具栏有 缩放－/＋、居中、自转、网格、拖尾（关/短/中/长）、光晕、填充/线条、倍率（0.5×~3×）、均分、名标、连线、重置、＋空阵层/＋核心层；右栏调半径、倾角、转速、珠数、子轨、颜色、寄生阵蛊，并实时看阵评与四元、奇门八门八神。"),
            ("经典模板", "270 座现成阵：洪荒十大阵法、上古战阵、超级蛊阵、实用蛊阵、八阵图、修仙家族 6.4、阵法名库、仙蛊屋。点「载入」替换当前阵图，点「叠加」在当前阵图上再压一层（复合阵）。"),
            ("步阵台", "先定阵心蛊转数（环数随转数放开），每环四方位嵌五行石与步阵蛊，实时结算伤害/控制/防护/辅助/侵蚀，并校验十道杀招配方是否齐备。"),
            ("星阵", "周天星斗星图：日月五曜、三垣二十八宿，节点可点查星官与所属。"),
            ("代码互通", "与网页同构的 JSON：可整段复制出去，也可把网页导出的 JSON 粘回来导入；用于跨端搬运阵图。"),
            ("我的阵图", "存档目录 user://gu_arrays/*.json。炼蛊台炼出的阵/屋/杀招会自动入册到这里，点文件名即可载入，右侧「删」删档。"),
            ("炼蛊台", "用蛊虫自建阵：按道属/转数筛选或搜名，最多选 12 枚。可炼「阵图」（八环）「仙蛊屋」（五重），或出「凡道杀招 / 仙道杀招」（按转数排出起手→承接→收势，仙道须含仙蛊）；还能在「以阵为招」里选一座模板阵当阵基，叠在杀招之后。威力、难度、道属标签都按网页同一套公式算。"),
            ("蛊方", "蛊界永生 0.4.24 的 500 条炼制配方：按转数筛或搜产物名，右侧看材料、需蛊、耗元石/真元、成功率与本命标记；产物若在炼蛊台蛊池内会提示第几条。"),
            ("帮助", "就是这一页。"),
        };
        foreach (var (t, d) in rows)
        {
            v.AddChild(MakeLabel("· " + t, 12, CGold, true));
            var l = MakeLabel("　　" + d, 11, CText, true);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            l.CustomMinimumSize = new Vector2(740, 0);
            v.AddChild(l);
        }
        v.AddChild(MakeLabel("", 8, CText));
        v.AddChild(MakeLabel("小提示：拖尾/光晕/填充只看画面，不影响阵评；阵评看的是图层、轨道数、珠数、四元、八门八神与协同冲突。", 10, CDim, true));
    }

    // ══════════════════════════════════════════════════════════
    // 页 7 · 炼蛊台（网页 X_BUILD_V1：用蛊虫自建阵法 / 仙蛊屋 / 杀招）
    // ══════════════════════════════════════════════════════════
    private string _cardQuery = "";
    private string _cardDao = "";
    private int _cardTurn;
    private string _cardName = "";
    private int _cardBase = -1;
    private readonly List<int> _cardSel = new();
    private VBoxContainer _cardListBox = null!;
    private Label _cardCount = null!;
    private HBoxContainer _cardBasket = null!;
    private Label _cardMsg = null!;

    private void BuildBuildTab()
    {
        var root = new HBoxContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 8);
        _body.AddChild(root);

        // ── 左：筛选 + 蛊池 ──
        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        left.AddThemeConstantOverride("separation", 5);
        root.AddChild(left);

        left.AddChild(SectionTitle("炼 蛊 台 · 用 蛊 虫 筑 阵（蛊池 " + GuCards.All.Count + " 枚 / 52 道属）"));

        var filterRow = new HBoxContainer();
        filterRow.AddThemeConstantOverride("separation", 6);
        filterRow.AddChild(MakeLabel("道属", 11, CText, true));
        var daoScroll = MakeScroll();
        daoScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Auto;
        daoScroll.VerticalScrollMode = ScrollContainer.ScrollMode.Disabled;
        daoScroll.CustomMinimumSize = new Vector2(0, 40);
        daoScroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        filterRow.AddChild(daoScroll);
        var daoRow = new HBoxContainer();
        daoRow.AddThemeConstantOverride("separation", 4);
        daoScroll.AddChild(daoRow);
        daoRow.AddChild(DaoChip("全部道属", ""));
        var daos = new List<string>();
        foreach (var c in GuCards.All) if (!string.IsNullOrEmpty(c.Dao) && !daos.Contains(c.Dao)) daos.Add(c.Dao);
        daos.Sort(StringComparer.Ordinal);
        foreach (var d in daos) daoRow.AddChild(DaoChip(d, d));
        left.AddChild(filterRow);

        var turnRow = new HBoxContainer();
        turnRow.AddThemeConstantOverride("separation", 4);
        turnRow.AddChild(MakeLabel("转数", 11, CText, true));
        turnRow.AddChild(TurnChip("全部", 0));
        for (int i = 1; i <= 9; i++) turnRow.AddChild(TurnChip(i + "转", i));
        left.AddChild(turnRow);

        var searchRow = new HBoxContainer();
        searchRow.AddThemeConstantOverride("separation", 6);
        var se = new LineEdit
        {
            PlaceholderText = "搜蛊名，如 剑阵蛊 / 魂 / 运",
            Text = _cardQuery,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        se.AddThemeFontSizeOverride("font_size", 12);
        se.TextChanged += s => { _cardQuery = s; RefreshCardList(); };
        searchRow.AddChild(se);
        _cardCount = MakeLabel("", 11, CDim, true);
        searchRow.AddChild(_cardCount);
        left.AddChild(searchRow);

        var listScroll = MakeScroll();
        listScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        left.AddChild(listScroll);
        _cardListBox = new VBoxContainer { CustomMinimumSize = new Vector2(420, 0) };
        _cardListBox.AddThemeConstantOverride("separation", 2);
        listScroll.AddChild(_cardListBox);

        // ── 右：篮筐 + 炼成 ──
        var rv = MakeScroll(390);
        root.AddChild(rv);
        var rb = new VBoxContainer { CustomMinimumSize = new Vector2(380, 0) };
        rb.AddThemeConstantOverride("separation", 6);
        rv.AddChild(rb);

        rb.AddChild(SectionTitle("篮 筐（已选 12 上限）"));
        _cardBasket = new HBoxContainer();
        _cardBasket.AddThemeConstantOverride("separation", 4);
        rb.AddChild(_cardBasket);

        rb.AddChild(SectionTitle("阵 名"));
        var nameEdit = new LineEdit { Text = _cardName, PlaceholderText = "留空自动命名：首蛊名+阵/屋/杀招" };
        nameEdit.TextChanged += s => _cardName = s;
        rb.AddChild(nameEdit);

        rb.AddChild(SectionTitle("炼 成"));
        var b1 = Btn("炼 成 阵 图（八环阵形）", () => BuildFromCards(false), 13);
        rb.AddChild(b1);
        var b2 = Btn("炼 成 仙 蛊 屋（五重屋形）", () => BuildFromCards(true), 13);
        rb.AddChild(b2);
        rb.AddChild(MakeLabel("　　规则同网页：环数 = min(上限, 蛊数)，按选中顺序轮流分环；威力 = 底值 + Σ转数×系数；难度 = 最高转数 − 2。", 10, CDim, true));

        var kRow = new HBoxContainer();
        kRow.AddThemeConstantOverride("separation", 6);
        kRow.AddChild(Btn("凡道杀招", () => BuildKiller(false), 13));
        kRow.AddChild(Btn("仙道杀招", () => BuildKiller(true), 13));
        rb.AddChild(kRow);
        rb.AddChild(MakeLabel("　　杀招按转数从低到高分「起手 / 承接 / 收势」三环；仙道杀招须含仙蛊（名带「仙蛊」或七转以上）。", 10, CDim, true));

        rb.AddChild(SectionTitle("以 阵 为 招（可选阵基，叠在杀招之后）"));
        var baseBtn = new OptionButton();
        baseBtn.AddThemeFontSizeOverride("font_size", 11);
        baseBtn.AddItem("（不叠阵基）", 0);
        for (int i = 0; i < WorkshopData.All.Count; i++)
            baseBtn.AddItem(WorkshopData.All[i].Group + " · " + WorkshopData.All[i].Name, i + 1);
        baseBtn.Selected = _cardBase + 1;
        baseBtn.ItemSelected += idx =>
        {
            _cardBase = (int)idx - 1;
            baseBtn.Selected = _cardBase + 1;
        };
        rb.AddChild(baseBtn);

        _cardMsg = MakeLabel("", 11, CGold, true);
        _cardMsg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        rb.AddChild(_cardMsg);

        RefreshCardList();
        RefreshBasket();
    }

    private Button DaoChip(string label, string dao)
    {
        var b = new Button { Text = label };
        b.AddThemeFontSizeOverride("font_size", 11);
        if (dao == _cardDao) b.Modulate = Colors.White; else b.Modulate = new Color(0.62f, 0.62f, 0.62f);
        if (!string.IsNullOrEmpty(dao))
        {
            var sb = new StyleBoxFlat { BgColor = HexColor(GuCards.Color(dao)).Darkened(0.75f) };
            sb.SetContentMarginAll(3);
            b.AddThemeStyleboxOverride("normal", sb);
        }
        b.Pressed += () => { _cardDao = dao; Rebuild(); };
        return b;
    }

    private Button TurnChip(string label, int turn)
    {
        var b = new Button { Text = label };
        b.AddThemeFontSizeOverride("font_size", 11);
        b.Modulate = turn == _cardTurn ? Colors.White : new Color(0.62f, 0.62f, 0.62f);
        b.Pressed += () => { _cardTurn = turn; Rebuild(); };
        return b;
    }

    private bool CardSelected(int idx) => _cardSel.Contains(idx);

    private void RefreshCardList()
    {
        if (_cardListBox is null || !GodotObject.IsInstanceValid(_cardListBox)) return;
        foreach (var c in _cardListBox.GetChildren()) c.QueueFree();

        string q = (_cardQuery ?? "").Trim().ToLowerInvariant();
        int total = 0;
        var shown = new List<int>();
        for (int i = 0; i < GuCards.All.Count; i++)
        {
            var c = GuCards.All[i];
            if (!string.IsNullOrEmpty(_cardDao) && c.Dao != _cardDao) continue;
            if (_cardTurn > 0 && c.Turn != _cardTurn) continue;
            if (q.Length > 0 && !c.Name.ToLowerInvariant().Contains(q)) continue;
            total++;
            if (shown.Count < 240) shown.Add(i);
        }

        foreach (var i in shown)
        {
            int idx = i;
            var c = GuCards.All[i];
            bool on = CardSelected(i);
            var b = new Button
            {
                Text = (on ? "● " : "") + c.Name + "　" + (string.IsNullOrEmpty(c.Dao) ? "—" : c.Dao) + " · " + (c.Turn > 0 ? c.Turn + "转" : "转数待考"),
                Alignment = HorizontalAlignment.Left,
                TooltipText = (on ? "再点一次移出篮筐" : "点一下放入篮筐"),
            };
            b.AddThemeFontSizeOverride("font_size", 11);
            var sb = new StyleBoxFlat { BgColor = on ? new Color(0.10f, 0.13f, 0.21f) : new Color(0.059f, 0.090f, 0.153f) };
            sb.SetContentMarginAll(4);
            if (on) sb.BorderColor = new Color(1f, 0.843f, 0.416f); else sb.BorderColor = new Color(0.137f, 0.184f, 0.278f);
            sb.BorderWidthLeft = 3;
            b.AddThemeStyleboxOverride("normal", sb);
            b.AddThemeColorOverride("font_color", HexColor(GuCards.Color(c.Dao)));
            b.Pressed += () =>
            {
                if (CardSelected(idx)) _cardSel.Remove(idx);
                else if (_cardSel.Count < 12) _cardSel.Add(idx);
                else { if (_cardMsg is not null) _cardMsg.Text = "篮筐已满（12 枚），先移出一枚。"; return; }
                if (_cardMsg is not null) _cardMsg.Text = "";
                RefreshCardList();
                RefreshBasket();
            };
            _cardListBox.AddChild(b);
        }

        if (_cardCount is not null && GodotObject.IsInstanceValid(_cardCount))
            _cardCount.Text = "匹配 " + total + " 条，已选 " + _cardSel.Count + " 枚";
    }

    private void RefreshBasket()
    {
        if (_cardBasket is null || !GodotObject.IsInstanceValid(_cardBasket)) return;
        foreach (var c in _cardBasket.GetChildren()) c.QueueFree();
        if (_cardSel.Count == 0)
        {
            _cardBasket.AddChild(MakeLabel("（空）左欄点蛊名放入，最多 12 枚", 10, CDim, true));
            return;
        }
        var copy = new List<int>(_cardSel);
        foreach (var idx in copy)
        {
            int k = idx;
            var c = GuCards.All[k];
            var b = new Button { Text = c.Name + " ×" };
            b.AddThemeFontSizeOverride("font_size", 11);
            b.AddThemeColorOverride("font_color", HexColor(GuCards.Color(c.Dao)));
            b.Pressed += () => { _cardSel.Remove(k); RefreshCardList(); RefreshBasket(); };
            _cardBasket.AddChild(b);
        }
    }

    /// <summary>炼蛊台产物自动入册到「我的阵图」（user://gu_arrays/*.json，与手动存档同一目录同一格式）。</summary>
    private void AutoSaveArray(string nm)
    {
        try
        {
            DirAccess.MakeDirRecursiveAbsolute(SaveDir);
            string safe = string.IsNullOrEmpty(nm) ? "未命名" : nm.Trim();
            foreach (char c in "\\/:*?\"<>|") safe = safe.Replace(c, '_');
            string path = SaveDir + "/" + safe + ".json";
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
            if (f is null) { GD.PrintErr("[阵道工坊] 自动入册失败 " + path); return; }
            f.StoreString(ExportJson());
            GD.Print("[阵道工坊] 炼蛊台自动入册 → " + path);
        }
        catch (Exception e) { GD.PrintErr("[阵道工坊] 自动入册异常: " + e.Message); }
    }

    /// <summary>网页 buildRings()：把蛊虫分环成阵（八环阵形 / 五重屋形）。算核在 GuCardsRings。</summary>
    private List<WTrack> BuildRingsFromCards(bool house)
    {
        var sel = new List<WCard>();
        foreach (var i in _cardSel) sel.Add(GuCards.All[i]);

        var tracks = new List<WTrack>();
        var specs = GuCardsRings.Build(sel, house);
        for (int i = 0; i < specs.Count; i++)
        {
            var sp = specs[i];
            var t = new WTrack
            {
                Name = sp.Name,
                R = sp.R,
                Tilt = sp.Tilt,
                Speed = sp.Speed,
                Glyphs = sp.Glyphs,
                Color = sp.Color,
                Phase = i * 0.9f,
            };
            if (sp.Subs > 0) t.Subs.Add(new WSub { Angle = 0, Ring = 0.1f, Color = t.Color });
            tracks.Add(t);
        }
        return tracks;
    }

    private void BuildFromCards(bool house)
    {
        if (_cardSel.Count < 2) { if (_cardMsg is not null) _cardMsg.Text = "至少选 2 枚蛊虫。"; return; }
        var sel = new List<WCard>();
        foreach (var i in _cardSel) sel.Add(GuCards.All[i]);

        string nm = _cardName.Trim();
        if (nm.Length == 0)
            nm = house ? TrimGuSuffix(sel[0].Name) + "屋" : sel[0].Name + "阵";

        int sumTurn = 0;
        foreach (var c in sel) sumTurn += c.Turn > 0 ? c.Turn : 3;
        int maxTurn = 0;
        foreach (var c in sel) maxTurn = Mathf.Max(maxTurn, c.Turn > 0 ? c.Turn : 3);

        int pow = house ? Mathf.Min(99, 50 + sumTurn * 5) : Mathf.Min(99, 38 + sumTurn * 4);
        int diff = Mathf.Clamp(maxTurn - 2, 2, 5);

        var tags = new List<string>();
        if (house) tags.Add("仙蛊屋");
        foreach (var c in sel)
        {
            string d = string.IsNullOrEmpty(c.Dao) ? "无属" : c.Dao;
            if (!tags.Contains(d)) tags.Add(d);
        }

        var L = new WLayer { Name = nm, Core = nm + "·阵心", Tags = tags.ToArray(), Pow = pow, Diff = diff };
        L.Tracks.AddRange(BuildRingsFromCards(house));
        _layers.Clear();
        _layers.Add(L);
        _activeLayer = 0;
        _selTrack = 0;
        Resettle();
        AutoSaveArray(nm);
        if (_cardMsg is not null) _cardMsg.Text = "已炼成「" + nm + "」：" + sel.Count + " 蛊 · " + L.Tracks.Count + " 环 · 威力 " + pow + " · 难度 " + diff;
        GD.Print("[阵道工坊] 炼蛊台成阵：" + nm + "（" + sel.Count + " 蛊 / " + L.Tracks.Count + " 环 / 威力 " + pow + "）");
        _tab = 0;
        Rebuild();
    }

    /// <summary>对应网页 .replace(/蛊$/, "")：只去掉末尾那个「蛊」。</summary>
    private static string TrimGuSuffix(string s) =>
        !string.IsNullOrEmpty(s) && s.EndsWith("蛊") ? s.Substring(0, s.Length - 1) : (s ?? "");

    private static bool IsImmortalCard(WCard c) =>
        (c.Name ?? "").Contains("仙蛊") || c.Turn >= 7;

    private void BuildKiller(bool immortal)
    {
        if (_cardSel.Count < 2) { if (_cardMsg is not null) _cardMsg.Text = "至少选 2 枚蛊虫。"; return; }
        var sel = new List<WCard>();
        foreach (var i in _cardSel) sel.Add(GuCards.All[i]);

        var imm = sel.FindAll(IsImmortalCard);
        if (immortal && imm.Count == 0) { if (_cardMsg is not null) _cardMsg.Text = "仙道杀招至少要 1 枚仙蛊（名字带「仙蛊」或七转以上）。"; return; }
        if (!immortal && imm.Count > 0) { if (_cardMsg is not null) _cardMsg.Text = "选中的 " + imm[0].Name + " 是仙蛊，请改用「仙道杀招」。"; return; }

        string nm = _cardName.Trim();
        if (nm.Length == 0) nm = TrimGuSuffix(sel[0].Name) + (immortal ? "仙杀" : "杀招");

        // 按转数从低到高＝出招顺序
        var seq = new List<WCard>(sel);
        seq.Sort((a, b) => (a.Turn > 0 ? a.Turn : 3).CompareTo(b.Turn > 0 ? b.Turn : 3));

        int cnt = Mathf.Min(3, seq.Count);
        string[] names3 = { "起手", "承接", "收势" };
        string[] names = cnt >= 3 ? names3 : (cnt == 2 ? new[] { "起手", "收势" } : new[] { "起手" });
        float[] rs = { 0.34f, 0.62f, 0.92f };
        float[] tilts = { 0f, 26f, -26f };
        float[] speeds = { 0.40f, -0.30f, 0.22f };

        var L = new WLayer { Name = nm, Core = nm + "·阵心" };
        var tags = new List<string> { immortal ? "仙道杀招" : "凡道杀招" };
        foreach (var c in sel)
        {
            string d = string.IsNullOrEmpty(c.Dao) ? "无属" : c.Dao;
            if (!tags.Contains(d)) tags.Add(d);
        }
        L.Tags = tags.ToArray();

        for (int i = 0; i < cnt; i++)
        {
            var group = new List<WCard>();
            for (int k = 0; k < seq.Count; k++) if (k % cnt == i) group.Add(seq[k]);
            var main = group.Count > 0 ? group[0] : seq[0];
            int mainTurn = main.Turn > 0 ? main.Turn : 4;
            var bugNames = new List<string>();
            foreach (var g in group) bugNames.Add(g.Name);
            var t = new WTrack
            {
                Name = names[i] + "·" + (bugNames.Count > 0 ? string.Join("/", bugNames) : "—"),
                R = rs[Mathf.Min(i, 2)],
                Tilt = tilts[Mathf.Min(i, 2)],
                Speed = speeds[Mathf.Min(i, 2)],
                Glyphs = Mathf.Clamp(mainTurn + (immortal ? 3 : 2), 4, 16),
                Color = immortal ? "#ffe9a8" : GuCards.Color(main.Dao),
                Phase = i * 0.9f,
            };
            if (mainTurn >= 7) t.Subs.Add(new WSub { Angle = 0, Ring = 0.1f, Color = t.Color });
            L.Tracks.Add(t);
        }

        int sumTurn = 0;
        foreach (var c in seq) sumTurn += c.Turn > 0 ? c.Turn : 3;
        int maxTurn = 0;
        foreach (var c in seq) maxTurn = Mathf.Max(maxTurn, c.Turn > 0 ? c.Turn : 3);
        L.Pow = Mathf.Min(99, (immortal ? 60 : 30) + sumTurn * (immortal ? 7 : 5));
        L.Diff = Mathf.Clamp(maxTurn - 2, 2, 5);

        _layers.Clear();
        _layers.Add(L);

        var order = new List<string>();
        foreach (var c in seq) order.Add(c.Name);
        string msg = "杀招「" + nm + "」已成：" + string.Join(" → ", order);

        // 以阵为招：把选中的阵基叠成一层
        if (_cardBase >= 0 && _cardBase < WorkshopData.All.Count)
        {
            ApplyTemplate(WorkshopData.All[_cardBase], true);
            msg += "；已叠上阵基「" + WorkshopData.All[_cardBase].Name + "」，阵即招";
        }

        _activeLayer = _layers.Count - 1;
        _selTrack = 0;
        Resettle();
        AutoSaveArray(nm);
        if (_cardMsg is not null) _cardMsg.Text = msg;
        GD.Print("[阵道工坊] 炼蛊台杀招：" + nm + "（" + seq.Count + " 蛊 / " + L.Pow + " 威）");
        _tab = 0;
        Rebuild();
    }



    // ══════════════════════════════════════════════════════════
    // 评价（网页 evaluate 移植）
    // ══════════════════════════════════════════════════════════
    /// <summary>把面板状态映射成算核输入（算法本体在 WorkshopEval，纯 C#，可脱离引擎对表）。</summary>
    private EvalOut Evaluate()
    {
        var input = new EvalIn
        {
            Ji = _quad[0], Yan = _quad[1], Mo = _quad[2], Yao = _quad[3],
            QmOn = _qmOn, QmMode = _qmMode,
        };
        int nodes = 0;
        foreach (var L in _layers)
        {
            var li = new EvalLayerIn { Name = L.Name, Tags = L.Tags, Pow = L.Pow, Diff = L.Diff };
            li.Gu.AddRange(L.Gu);
            input.Layers.Add(li);
            foreach (var t in L.Tracks) nodes += 1 + t.Subs.Count + t.Glyphs;
        }
        input.Nodes = nodes;
        for (int i = 0; i < WorkshopData.Doors.Count && i < _doors.Length; i++)
            if (_doors[i]) input.Doors.Add(WorkshopData.Doors[i].Name);
        for (int i = 0; i < WorkshopData.Gods.Count && i < _gods.Length; i++)
            if (_gods[i]) input.Gods.Add(WorkshopData.Gods[i].Name);
        return WorkshopEval.Run(input);
    }
    private void UpdateEval()
    {
        if (_evalBox is null || !GodotObject.IsInstanceValid(_evalBox)) return;
        var e = Evaluate();
        var sb = new System.Text.StringBuilder();
        sb.Append("[font_size=16][color=#f6dfae]").Append(e.Tier).Append("[/color][/font_size]");
        sb.Append("　[color=#7fd8ff]威力 ").Append(e.Power).Append("[/color]");
        sb.Append("　[color=#8ce6b8]成功率 ").Append(e.Success).Append("%[/color]\n");
        sb.Append("[color=#c3cfdf]").Append(e.Role).Append("[/color]\n");
        sb.Append("[color=#8794a8]层 ").Append(e.N).Append("　节点 ").Append(e.Nodes).Append(" / 承载 ").Append(e.QNodes)
          .Append("　协同 ").Append(e.Syn.Count).Append("　冲突 ").Append(e.Conf.Count)
          .Append("　阵蛊 +").Append(e.GuSuc).Append("[/color]\n\n");
        foreach (var hint in e.Hints)
        {
            string color = hint.Kind == "ok" ? "#8ce6b8" : hint.Kind == "danger" ? "#e86d7a" : hint.Kind == "warn" ? "#e8c47a" : "#c3cfdf";
            sb.Append("[color=").Append(color).Append("]· ").Append(hint.Text).Append("[/color]\n");
        }
        if (e.Syn.Count > 0)
        {
            var parts = new List<string>();
            foreach (var p in e.Syn) parts.Add(p.A + "×" + p.B);
            sb.Append("\n[color=#8ce6b8]协同：").Append(string.Join("、", parts)).Append("[/color]\n");
        }
        if (e.Conf.Count > 0)
        {
            var parts = new List<string>();
            foreach (var p in e.Conf) parts.Add(p.A + "×" + p.B);
            sb.Append("[color=#e86d7a]冲突：").Append(string.Join("、", parts)).Append("[/color]\n");
        }
        _evalBox.Text = sb.ToString();
    }

    // ══════════════════════════════════════════════════════════
    // 序列化（与网页 serialize/deserialize 同构）
    // ══════════════════════════════════════════════════════════
    internal string ExportJson()
    {
        var o = new Godot.Collections.Dictionary
        {
            ["app"] = "灵阵推演 · 嵌套轨道工坊",
            ["version"] = "v0.2",
            ["name"] = _mapName,
            ["core"] = new Godot.Collections.Dictionary { ["name"] = _coreName },
            ["quad"] = new Godot.Collections.Dictionary { ["ji"] = _quad[0], ["yan"] = _quad[1], ["mo"] = _quad[2], ["yao"] = _quad[3] },
            ["qimen"] = new Godot.Collections.Dictionary
            {
                ["on"] = _qmOn,
                ["mode"] = _qmMode,
                ["doors"] = DoorNames(),
                ["gods"] = GodNames(),
            },
            ["view"] = new Godot.Collections.Dictionary
            {
                ["zoom"] = Mathf.Snapped(_zoom, 0.01f), ["grid"] = _grid, ["trail"] = _trailLen, ["trailLen"] = _trailLen,
                ["glow"] = _glow, ["fill"] = _fillMode ? "fill" : "line", ["speedMul"] = _speedMul, ["poly"] = _poly,
                ["links"] = _links, ["names"] = _names, ["size"] = _size, ["spin"] = _autoSpin,
            },
        };
        var layers = new Godot.Collections.Array();
        foreach (var L in _layers)
        {
            var la = new Godot.Collections.Array();
            foreach (var g in L.Gu) la.Add(g);
            layers.Add(new Godot.Collections.Dictionary
            {
                ["name"] = L.Name, ["tags"] = TagArray(L.Tags),
                ["pow"] = L.Pow, ["diff"] = L.Diff, ["gu"] = la,
            });
        }
        o["layers"] = layers;

        var tracks = new Godot.Collections.Array();
        foreach (var L in _layers)
            foreach (var t in L.Tracks)
            {
                var subs = new Godot.Collections.Array();
                foreach (var s in t.Subs)
                    subs.Add(new Godot.Collections.Dictionary
                    {
                        ["angle"] = Mathf.Snapped(s.Angle, 0.01f), ["speed"] = Mathf.Snapped(s.Speed, 0.01f),
                        ["ring"] = Mathf.Snapped(s.Ring, 0.001f), ["glyphs"] = s.Glyphs, ["color"] = s.Color,
                    });
                tracks.Add(new Godot.Collections.Dictionary
                {
                    ["name"] = t.Name, ["r"] = Mathf.Snapped(t.R, 0.001f), ["tilt"] = t.Tilt,
                    ["speed"] = Mathf.Snapped(t.Speed, 0.01f), ["glyphs"] = t.Glyphs, ["color"] = t.Color,
                    ["phase"] = Mathf.Snapped(t.Phase, 0.01f), ["subs"] = subs,
                });
            }
        o["tracks"] = tracks;
        return Json.Stringify(o, "  ");
    }

    private static Godot.Collections.Array TagArray(string[] tags)
    {
        var a = new Godot.Collections.Array();
        foreach (var t in tags) a.Add(t);
        return a;
    }

    private Godot.Collections.Array DoorNames()
    {
        var a = new Godot.Collections.Array();
        for (int i = 0; i < WorkshopData.Doors.Count && i < _doors.Length; i++) if (_doors[i]) a.Add(WorkshopData.Doors[i].Name);
        return a;
    }

    private Godot.Collections.Array GodNames()
    {
        var a = new Godot.Collections.Array();
        for (int i = 0; i < WorkshopData.Gods.Count && i < _gods.Length; i++) if (_gods[i]) a.Add(WorkshopData.Gods[i].Name);
        return a;
    }

    internal bool ImportJson(string text)
    {
        try
        {
            var v = Json.ParseString(text);
            if (v.VariantType != Variant.Type.Dictionary) return false;
            var d = v.AsGodotDictionary();
            if (!d.ContainsKey("tracks") || d["tracks"].VariantType != Variant.Type.Array) return false;

            _layers.Clear();
            if (d.ContainsKey("name")) _mapName = d["name"].AsString();
            if (d.ContainsKey("core") && d["core"].VariantType == Variant.Type.Dictionary)
                _coreName = d["core"].AsGodotDictionary().ContainsKey("name") ? d["core"].AsGodotDictionary()["name"].AsString() : "阵心";

            // 图层（网页 deserialize 恢复 layers；无则按轨道数兜一层）
            if (d.ContainsKey("layers") && d["layers"].VariantType == Variant.Type.Array)
            {
                foreach (var lv in d["layers"].AsGodotArray())
                {
                    if (lv.VariantType != Variant.Type.Dictionary) continue;
                    var ld = lv.AsGodotDictionary();
                    var L = new WLayer
                    {
                        Name = ld.ContainsKey("name") ? ld["name"].AsString() : "导入层",
                        Core = _coreName,
                        Pow = ld.ContainsKey("pow") ? (int)ld["pow"].AsDouble() : 50,
                        Diff = ld.ContainsKey("diff") ? (int)ld["diff"].AsDouble() : 3,
                    };
                    if (ld.ContainsKey("tags") && ld["tags"].VariantType == Variant.Type.Array)
                    {
                        var tl = new List<string>();
                        foreach (var t in ld["tags"].AsGodotArray()) tl.Add(t.AsString());
                        if (tl.Count > 0) L.Tags = tl.ToArray();
                    }
                    if (ld.ContainsKey("gu") && ld["gu"].VariantType == Variant.Type.Array)
                        foreach (var g in ld["gu"].AsGodotArray()) L.Gu.Add(g.AsString());
                    _layers.Add(L);
                }
            }
            if (_layers.Count == 0)
            {
                var L0 = new WLayer { Name = _mapName, Core = _coreName, Tags = new[] { "导入" } };
                _layers.Add(L0);
            }

            // 轨道按顺序摊进各层（网页只存一条 tracks 平表）
            var allTracks = d["tracks"].AsGodotArray();
            int per = Mathf.Max(1, Mathf.CeilToInt(allTracks.Count / (float)_layers.Count));
            for (int i = 0; i < allTracks.Count; i++)
            {
                if (allTracks[i].VariantType != Variant.Type.Dictionary) continue;
                var td = allTracks[i].AsGodotDictionary();
                var t = new WTrack
                {
                    Name = td.ContainsKey("name") ? td["name"].AsString() : "轨道",
                    R = td.ContainsKey("r") ? (float)td["r"].AsDouble() : 0.45f,
                    Tilt = td.ContainsKey("tilt") ? (float)td["tilt"].AsDouble() : 0f,
                    Speed = td.ContainsKey("speed") ? (float)td["speed"].AsDouble() : 0.5f,
                    Glyphs = td.ContainsKey("glyphs") ? (int)td["glyphs"].AsDouble() : 6,
                    Color = td.ContainsKey("color") ? td["color"].AsString() : WorkshopData.Palette[0],
                    Phase = td.ContainsKey("phase") ? (float)td["phase"].AsDouble() : 0f,
                };
                if (td.ContainsKey("subs") && td["subs"].VariantType == Variant.Type.Array)
                    foreach (var sv in td["subs"].AsGodotArray())
                    {
                        if (sv.VariantType != Variant.Type.Dictionary) continue;
                        var sd = sv.AsGodotDictionary();
                        t.Subs.Add(new WSub
                        {
                            Angle = sd.ContainsKey("angle") ? (float)sd["angle"].AsDouble() : 0f,
                            Speed = sd.ContainsKey("speed") ? (float)sd["speed"].AsDouble() : 1f,
                            Ring = sd.ContainsKey("ring") ? (float)sd["ring"].AsDouble() : 0.1f,
                            Glyphs = sd.ContainsKey("glyphs") ? (int)sd["glyphs"].AsDouble() : 3,
                            Color = sd.ContainsKey("color") ? sd["color"].AsString() : (td.ContainsKey("color") ? td["color"].AsString() : WorkshopData.Palette[0]),
                        });
                    }
                _layers[Mathf.Min(_layers.Count - 1, i / per)].Tracks.Add(t);
            }

            if (d.ContainsKey("quad") && d["quad"].VariantType == Variant.Type.Dictionary)
            {
                var q = d["quad"].AsGodotDictionary();
                _quad[0] = q.ContainsKey("ji") ? (int)q["ji"].AsDouble() : 0;
                _quad[1] = q.ContainsKey("yan") ? (int)q["yan"].AsDouble() : 0;
                _quad[2] = q.ContainsKey("mo") ? (int)q["mo"].AsDouble() : 0;
                _quad[3] = q.ContainsKey("yao") ? (int)q["yao"].AsDouble() : 0;
            }
            if (d.ContainsKey("qimen") && d["qimen"].VariantType == Variant.Type.Dictionary)
            {
                var m = d["qimen"].AsGodotDictionary();
                _qmOn = m.ContainsKey("on") && m["on"].AsBool();
                _qmMode = m.ContainsKey("mode") ? m["mode"].AsString() : "wuhou";
                for (int i = 0; i < _doors.Length; i++) _doors[i] = false;
                for (int i = 0; i < _gods.Length; i++) _gods[i] = false;
                if (m.ContainsKey("doors") && m["doors"].VariantType == Variant.Type.Array)
                    foreach (var dv in m["doors"].AsGodotArray())
                        for (int i = 0; i < WorkshopData.Doors.Count; i++)
                            if (WorkshopData.Doors[i].Name == dv.AsString()) _doors[i] = true;
                if (m.ContainsKey("gods") && m["gods"].VariantType == Variant.Type.Array)
                    foreach (var gv in m["gods"].AsGodotArray())
                        for (int i = 0; i < WorkshopData.Gods.Count; i++)
                            if (WorkshopData.Gods[i].Name == gv.AsString()) _gods[i] = true;
            }
            if (d.ContainsKey("view") && d["view"].VariantType == Variant.Type.Dictionary)
            {
                var w = d["view"].AsGodotDictionary();
                if (w.ContainsKey("zoom")) _zoom = (float)w["zoom"].AsDouble();
                if (w.ContainsKey("grid")) _grid = w["grid"].AsBool();
                if (w.ContainsKey("trail"))
                {
                    var tv = w["trail"];
                    if (tv.VariantType == Variant.Type.Int || tv.VariantType == Variant.Type.Float)
                        _trailLen = Mathf.Clamp((int)tv.AsDouble(), 0, 3);
                    else
                        _trailLen = tv.AsBool() ? 2 : 0;
                    _trail = _trailLen > 0;
                }
                if (w.ContainsKey("trailLen")) { _trailLen = Mathf.Clamp((int)w["trailLen"].AsDouble(), 0, 3); _trail = _trailLen > 0; }
                if (w.ContainsKey("glow")) _glow = w["glow"].AsBool();
                if (w.ContainsKey("fill")) _fillMode = w["fill"].AsString() != "line";
                if (w.ContainsKey("speedMul")) _speedMul = Mathf.Clamp((float)w["speedMul"].AsDouble(), 0.25f, 6f);
                if (w.ContainsKey("names")) _names = w["names"].AsBool();
                if (w.ContainsKey("size")) _size = (float)w["size"].AsDouble();
                if (w.ContainsKey("spin")) _autoSpin = w["spin"].AsBool();
            }

            _activeLayer = 0;
            _selTrack = _layers.Count > 0 && _layers[0].Tracks.Count > 0 ? 0 : -1;
            GD.Print("[阵道工坊] 导入成功：层 " + _layers.Count + " 轨 " + allTracks.Count);
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[阵道工坊] 导入异常: " + e.Message);
            return false;
        }
    }

    // ══════════════════════════════════════════════════════════
    // 画布
    // ══════════════════════════════════════════════════════════
    private sealed partial class StageCanvas : Control
    {
        public GuArrayWorkshopPanel Workshop = null!;

        public override void _Draw()
        {
            long __t = GuFrameProfiler.B();
            try
            {
                if (Workshop is not null && GodotObject.IsInstanceValid(Workshop)) Workshop.DrawWorkshop(this);
            }
            finally { GuFrameProfiler.E("阵坊.Draw", __t); }
        }

        public override void _GuiInput(InputEvent e)
        {
            if (Workshop is null || !GodotObject.IsInstanceValid(Workshop)) return;
            if (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
            {
                Workshop.OnStageClick(mb.Position);
                AcceptEvent();
            }
        }
    }

    private Vector2 Ellipse(Vector2 c, float radius, float tiltDeg, float a)
    {
        float x = radius * Mathf.Cos(a);
        float y = radius * 0.62f * Mathf.Sin(a);
        float t = Mathf.DegToRad(tiltDeg);
        return c + new Vector2(x * Mathf.Cos(t) - y * Mathf.Sin(t), x * Mathf.Sin(t) + y * Mathf.Cos(t));
    }

    private void DrawWorkshop(Control cv)
    {
        var font = ThemeDB.FallbackFont;
        var sz = cv.Size;
        var ctr = sz * 0.5f;
        float baseR = Mathf.Min(sz.X, sz.Y) * 0.46f * _zoom;

        // 网格
        if (_grid)
        {
            var gc = new Color(0.91f, 0.77f, 0.48f, 0.055f);
            for (int i = 1; i < 8; i++)
            {
                float x = sz.X * i / 8f, y = sz.Y * i / 8f;
                cv.DrawLine(new Vector2(x, 0), new Vector2(x, sz.Y), gc, 1f, true);
                cv.DrawLine(new Vector2(0, y), new Vector2(sz.X, y), gc, 1f, true);
            }
        }

        // 星尘底
        for (int i = 0; i < 90; i++)
        {
            float x = Frac(i * 0.3711f + 0.11f) * sz.X;
            float y = Frac(i * 0.6180f + 0.37f) * sz.Y;
            cv.DrawCircle(new Vector2(x, y), 0.8f, new Color(0.86f, 0.90f, 1f, 0.10f + (i % 7) * 0.02f), true, -1f, true);
        }

        float time = _spin;
        for (int li = 0; li < _layers.Count; li++)
        {
            var L = _layers[li];
            bool active = li == _activeLayer;
            float alpha = active ? 1f : 0.42f;
            foreach (var t in L.Tracks)
            {
                var col = HexColor(t.Color);
                float radius = Mathf.Max(6f, t.R * baseR);
                var cc = new Color(col.R, col.G, col.B, (active ? 0.55f : 0.22f));

                // 轨道椭圆（填充=双线加厚 / 线条=细描边）
                var prev = Ellipse(ctr, radius, t.Tilt, 0f);
                float ringW = _fillMode ? (active ? 3.0f : 2.0f) : (active ? 1.4f : 1f);
                if (_fillMode)
                {
                    var inner = Ellipse(ctr, Mathf.Max(2f, radius - 3f), t.Tilt, 0f);
                    for (int s2 = 1; s2 <= 96; s2++)
                    {
                        var p2 = Ellipse(ctr, Mathf.Max(2f, radius - 3f), t.Tilt, Mathf.Tau * s2 / 96f);
                        cv.DrawLine(inner, p2, new Color(col.R, col.G, col.B, (active ? 0.20f : 0.09f)), 1f, true);
                        inner = p2;
                    }
                }
                for (int s = 1; s <= 96; s++)
                {
                    var p = Ellipse(ctr, radius, t.Tilt, Mathf.Tau * s / 96f);
                    cv.DrawLine(prev, p, cc, ringW, true);
                    prev = p;
                }

                // 珠点
                float glyphR = Mathf.Clamp(radius * 0.012f * _size, 1.4f, 7f);
                var gps = new List<Vector2>();
                for (int g = 0; g < t.Glyphs; g++)
                {
                    float a = t.Phase + time * t.Speed + Mathf.Tau * g / Mathf.Max(1, t.Glyphs);
                    var p = Ellipse(ctr, radius, t.Tilt, a);
                    if (_trailLen > 0)
                    {
                        int seg = _trailLen == 1 ? 4 : _trailLen == 2 ? 8 : 16;
                        float step = _trailLen == 1 ? 0.05f : _trailLen == 2 ? 0.035f : 0.022f;
                        float fade = 0.42f / seg;
                        var prevTrail = p;
                        for (int s = 1; s <= seg; s++)
                        {
                            var q = Ellipse(ctr, radius, t.Tilt, a - step * s);
                            cv.DrawLine(prevTrail, q, new Color(col.R, col.G, col.B, (0.45f - fade * s) * alpha), 1f, true);
                            prevTrail = q;
                        }
                    }
                    if (_glow)
                        cv.DrawCircle(p, glyphR * 2.2f, new Color(col.R, col.G, col.B, 0.20f * alpha), true, -1f, true);
                    cv.DrawCircle(p, glyphR * 1.9f, new Color(col.R, col.G, col.B, 0.16f * alpha), true, -1f, true);
                    cv.DrawCircle(p, glyphR, new Color(col.R, col.G, col.B, 0.95f * alpha), true, -1f, true);
                    gps.Add(p);
                }
                if (_links && gps.Count > 1)
                {
                    for (int li2 = 1; li2 < gps.Count; li2++)
                        cv.DrawLine(gps[li2 - 1], gps[li2], new Color(col.R, col.G, col.B, 0.24f * alpha), 1f, true);
                    cv.DrawLine(gps[gps.Count - 1], gps[0], new Color(col.R, col.G, col.B, 0.24f * alpha), 1f, true);
                }

                // 子轨
                foreach (var s in t.Subs)
                {
                    var center = Ellipse(ctr, radius, t.Tilt, Mathf.DegToRad(s.Angle) + time * t.Speed * 0.4f);
                    float sr = Mathf.Max(5f, s.Ring * baseR);
                    var scol = new Color(col.R, col.G, col.B, 0.5f * alpha);
                    var pv = center + new Vector2(sr, 0);
                    for (int k = 1; k <= 40; k++)
                    {
                        float a2 = Mathf.Tau * k / 40f;
                        var p2 = center + new Vector2(Mathf.Cos(a2), Mathf.Sin(a2)) * sr;
                        cv.DrawLine(pv, p2, new Color(scol.R, scol.G, scol.B, 0.30f * alpha), 1f, true);
                        pv = p2;
                    }
                    for (int g2 = 0; g2 < s.Glyphs; g2++)
                    {
                        float a3 = time * s.Speed + Mathf.Tau * g2 / Mathf.Max(1, s.Glyphs);
                        var p3 = center + new Vector2(Mathf.Cos(a3), Mathf.Sin(a3)) * sr;
                        cv.DrawCircle(p3, Mathf.Max(1.2f, glyphR * 0.7f), new Color(col.R, col.G, col.B, 0.9f * alpha), true, -1f, true);
                    }
                }

                // 轨道名
                if (_names && font is not null)
                {
                    var lp = Ellipse(ctr, radius, t.Tilt, Mathf.Pi * 0.5f);
                    ShadowText(cv, font, lp + new Vector2(4f, -2f), t.Name, active ? 12 : 10, (active ? 0.85f : 0.35f));
                }
            }
        }

        // 阵心
        float pulse = 0.85f + 0.15f * Mathf.Sin(_spin * 2.2f);
        cv.DrawCircle(ctr, 16f * pulse, new Color(0.965f, 0.875f, 0.682f, 0.22f), true, -1f, true);
        cv.DrawCircle(ctr, 6f, new Color(0.965f, 0.875f, 0.682f, 0.95f), true, -1f, true);
        if (font is not null)
        {
            GuArrayArt.DrawLabel(cv, font, ctr + new Vector2(-120f, 24f), _coreName, 13, 0.92f, HorizontalAlignment.Center, 240f);
            GuArrayArt.DrawLabel(cv, font, ctr + new Vector2(-140f, sz.Y * 0.5f - 74f), _mapName, 15, 0.9f, HorizontalAlignment.Center, 280f);
        }
    }

    private void ShadowText(CanvasItem cv, Font font, Vector2 pos, string text, int size, float alpha)
    {
        GuArrayArt.DrawLabel(cv, font, pos + new Vector2(1f, 1f), text, size, alpha * 0.6f, HorizontalAlignment.Left, 200f);
        GuArrayArt.DrawLabel(cv, font, pos, text, size, alpha, HorizontalAlignment.Left, 200f);
    }

    private static float Frac(float x) => x - Mathf.Floor(x);

    // 画布点击（由 StageCanvas._GuiInput 转进来，坐标已相对画布）：选中最近的珠点所属轨道
    internal void OnStageClick(Vector2 pos)
    {
        if (_stage is null || !GodotObject.IsInstanceValid(_stage)) return;
        var sz = _stage.Size;
        var ctr = sz * 0.5f;
        float baseR = Mathf.Min(sz.X, sz.Y) * 0.46f * _zoom;
        int bestLayer = -1, bestTrack = -1;
        float bd = 22f;
        for (int li = 0; li < _layers.Count; li++)
        {
            var L = _layers[li];
            for (int ti = 0; ti < L.Tracks.Count; ti++)
            {
                var t = L.Tracks[ti];
                float radius = Mathf.Max(6f, t.R * baseR);
                for (int g = 0; g < t.Glyphs; g++)
                {
                    float a = t.Phase + _spin * t.Speed + Mathf.Tau * g / Mathf.Max(1, t.Glyphs);
                    var p = Ellipse(ctr, radius, t.Tilt, a);
                    float d = p.DistanceTo(pos);
                    if (d < bd) { bd = d; bestLayer = li; bestTrack = ti; }
                }
            }
        }
        if (bestLayer >= 0)
        {
            _activeLayer = bestLayer;
            _selTrack = bestTrack;
            Rebuild();
        }
    }
}








