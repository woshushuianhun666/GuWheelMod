// ─────────────────────────────────────────────────────────────────────────────
//  百世书·天命 —— 「天命录」面板（R1035 · 2026-12-26 深墨暗金重做）
//
//  设计口径来自参考实况（B 站「天命附属 UI 更新」公布的重做规格）：
//    · 深墨暗金底色，告别原先拥挤的单列长列表与右侧常驻详情栏；
//    · 三列切角铭牌网格：牌面只留「左名称 + 右点数」，负面补点用鎏金负数标出，
//      左键单击即选定 / 撤销；
//    · 悬停浮窗：冰青「效果」＋ 鎏金「说明」两段；
//    · 顶部十幕自由切换（全部 + 九族），每幕配一句古风引语，另有关键词搜索与「已选」筛选；
//    · 底部居中「剩余可用天赋」玉徽（含负面补点上限 X/24），保留随机抽选（掷命）。
//
//  三页签仍在：天命（铭牌网格） / 十八烛 / 百世书（功绩·里程碑·书目）。
//  数据全部来自 BoAData（json 生成）+ 复刻件，运行时零文件读取（除自管账本）。
//
//  ⚠ Godot 派生类必须 sealed partial，且不能在类里再派生 Control 子类（本模组第 41 轮坑）。
//    所以铭牌用 PanelContainer + 信号实现，不写自定义控件类。
//  ⚠ 所有点击都 try/catch 包死：面板抛异常会连带整条遗物栏输入失效。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Baishishu.Tianfu;
using Baishishu.Manual;

namespace GuZhenRenWujiGuzhenrenChar;

public sealed partial class GuBookOfAgesPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuBookOfAgesPanel? _inst;

    private static bool _open;
    internal static bool IsOpen => _open && _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;

            // 打开即对账本：按本局 seed 还原天命进度（新局/旧文件自动重置）。
            try
            {
                string seed = "";
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                if (rm is not null && rm.IsInProgress)
                    seed = GuThreePathsPersist.SeedOf(rm.DebugOnlyGetState());
                BoAState.BeginRun(seed);
            }
            catch (Exception e) { GD.PrintErr("[百世书] 开局账本失败: " + e.Message); }

            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuBookOfAgesPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            _open = true;
            GD.Print("[百世书] 面板已打开");
        }
        catch (Exception e) { GD.PrintErr("[百世书] 面板打开失败: " + e.Message); }
    }

    internal static void Close()
    {
        // R1047：先 Hide 再 QueueFree —— QueueFree 要到帧末才真删，
        // 这一帧内面板仍会吃掉「结束回合」的点击（表现为点了没反应）。
        try { if (_layer is not null && GodotObject.IsInstanceValid(_layer)) { _layer.Hide(); _layer.Visible = false; } } catch { }
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null; _open = false;
    }

    // ── 深墨暗金 ──
    private static readonly Color CDeep = new(0.052f, 0.045f, 0.038f);   // 全屏底
    private static readonly Color CInk = new(0.088f, 0.076f, 0.062f);    // 铭牌底
    private static readonly Color CInkOn = new(0.150f, 0.118f, 0.062f);  // 已选铭牌底
    private static readonly Color CGold = new(0.867f, 0.706f, 0.325f);   // 鎏金
    private static readonly Color CGoldDim = new(0.549f, 0.443f, 0.204f);
    private static readonly Color CIce = new(0.545f, 0.827f, 0.878f);    // 冰青「效果」
    private static readonly Color CText = new(0.886f, 0.847f, 0.760f);
    private static readonly Color CTextDim = new(0.573f, 0.533f, 0.451f);
    private static readonly Color CSeal = new(0.639f, 0.157f, 0.129f);

    // ── 十幕（全部 + 九族，族名与数据 group 逐字一致）──
    private static readonly (string Key, string Name, string Quote)[] Acts =
    {
        ("",            "全部",       "命由天定，运由己争 —— 一百一十五道命格，尽在此卷。"),
        ("词条·初阶",   "初 阶",     "凡人之始，一念初生，微芒亦可照夜。"),
        ("词条·中阶",   "中 阶",     "行至中途，筋骨渐成，风雪不折其志。"),
        ("词条·高阶",   "高 阶",     "登高望远，翻手为云，覆手为雨。"),
        ("亲和/大成",   "亲 和",     "一道既亲，百道皆通，终有登堂入室之日。"),
        ("神/极",       "神 极",     "神游天外，极处无声，一念可镇山河。"),
        ("恶意·空窍",   "恶·空窍",   "空窍既定，资质难改，命数自开局已分高下。"),
        ("恶意·残缺",   "恶·残缺",   "身有残缺，志不可夺，以残躯行远道。"),
        ("恶意·决绝",   "恶·决绝",   "断绝退路者，方有绝处逢生之机。"),
        ("恶意·护佑",   "恶·护佑",   "祸福相倚，护佑之下，亦有代价暗生。"),
    };

    private VBoxContainer _body = null!;
    private GridContainer _grid = null!;
    private ScrollContainer _scroll = null!;
    private Label _sum = null!;
    private Label _quote = null!;
    private Label _badge = null!;
    private Label _empty = null!;
    private LineEdit _search = null!;
    private HBoxContainer _nav = null!;
    private Button _onlyBtn = null!;
    private PanelContainer _tip = null!;
    private Label _tipTitle = null!;
    private Label _tipFx = null!;
    private Label _tipDesc = null!;
    private readonly List<Button> _actBtns = new();
    private readonly List<Button> _tabBtns = new();

    private int _tab;          // 0 天命 / 1 十八烛 / 2 百世书 / 3 手册
    private int _manualCh;     // 手册当前章（0 起）
    private int _act;          // 分幕下标
    private bool _onlyOwned;
    private string _query = "";

    public GuBookOfAgesPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        SetProcess(true);

        var bg = new ColorRect { Color = CDeep, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var frame = new PanelContainer();
        frame.SetAnchorsPreset(LayoutPreset.FullRect);
        frame.OffsetLeft = 16; frame.OffsetTop = 12; frame.OffsetRight = -16; frame.OffsetBottom = -12;
        frame.AddThemeStyleboxOverride("panel", FrameBox());
        AddChild(frame);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 24);
        margin.AddThemeConstantOverride("margin_right", 24);
        margin.AddThemeConstantOverride("margin_top", 14);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        frame.AddChild(margin);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 6);
        margin.AddChild(root);

        // ── 标题行 ──
        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 12);
        var title = new Label { Text = "天 命 录", VerticalAlignment = VerticalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 32);
        title.AddThemeColorOverride("font_color", CGold);
        head.AddChild(title);
        var sub = new Label { Text = "百世书 · 天命　通用初始遗物", VerticalAlignment = VerticalAlignment.Bottom };
        sub.AddThemeFontSizeOverride("font_size", 14);
        sub.AddThemeColorOverride("font_color", CGoldDim);
        head.AddChild(sub);
        var sp = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        head.AddChild(sp);
        head.AddChild(SmallBtn("手册", () => SelectTab(3), 92));
        head.AddChild(SmallBtn("十八烛", () => SelectTab(1), 92));
        head.AddChild(SmallBtn("百世书", () => SelectTab(2), 92));
        head.AddChild(SmallBtn("天命", () => SelectTab(0), 92));
        // R1047：战斗里翻册时面板是全屏、会吃掉底层「结束回合」等点击，
        // 玩家点不到容易以为卡死 —— 头部常驻一行退出提示。
        var hint = new Label { Text = "F7 / ESC 关闭　返回战斗", VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        hint.AddThemeFontSizeOverride("font_size", 12);
        hint.AddThemeColorOverride("font_color", CGoldDim);
        head.AddChild(hint);
        var close = new Button { Text = "✕", CustomMinimumSize = new Vector2(40, 34), Flat = true };
        close.AddThemeFontSizeOverride("font_size", 20);
        close.AddThemeColorOverride("font_color", CGold);
        close.Pressed += Close;
        head.AddChild(close);
        root.AddChild(head);

        // ── 状态条 ──
        _sum = new Label { MouseFilter = MouseFilterEnum.Ignore };
        _sum.AddThemeFontSizeOverride("font_size", 14);
        _sum.AddThemeColorOverride("font_color", CTextDim);
        root.AddChild(_sum);

        root.AddChild(Rule());

        // ── 分幕导航 ──
        _nav = new HBoxContainer();
        _nav.AddThemeConstantOverride("separation", 6);
        for (int i = 0; i < Acts.Length; i++)
        {
            int idx = i;
            var b = new Button { Text = Acts[i].Name, CustomMinimumSize = new Vector2(0, 34) };
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.AddThemeFontSizeOverride("font_size", 15);
            b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
            b.Pressed += () => { _act = idx; RefreshActStyles(); RebuildDeferred(); };
            _nav.AddChild(b);
            _actBtns.Add(b);
        }
        root.AddChild(_nav);

        _quote = new Label { MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _quote.AddThemeFontSizeOverride("font_size", 13);
        _quote.AddThemeColorOverride("font_color", CGoldDim);
        root.AddChild(_quote);

        // ── 内容区 ──
        _scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        root.AddChild(_scroll);

        _body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _body.AddThemeConstantOverride("separation", 6);
        _scroll.AddChild(_body);

        _grid = new GridContainer
        {
            Columns = 3,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false,
        };
        _grid.AddThemeConstantOverride("h_separation", 10);
        _grid.AddThemeConstantOverride("v_separation", 10);
        _body.AddChild(_grid);

        _empty = new Label
        {
            Text = "此幕无符合的命格。",
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
        };
        _empty.AddThemeFontSizeOverride("font_size", 15);
        _empty.AddThemeColorOverride("font_color", CTextDim);
        _body.AddChild(_empty);

        // ── 底部：操作 / 玉徽 / 搜索 ──
        root.AddChild(Rule());
        var foot = new HBoxContainer();
        foot.AddThemeConstantOverride("separation", 8);
        root.AddChild(foot);

        foot.AddChild(SmallBtn("换 难 度", () =>
        {
            try { BoAState.CycleDifficulty(); RebuildDeferred(); } catch (Exception e) { GD.PrintErr("[百世书] " + e.Message); }
        }, 96));
        foot.AddChild(SmallBtn("掷 命", () =>
        {
            try { GD.Print("[百世书] 掷命：" + BoAState.RollOnce()); RebuildDeferred(); }
            catch (Exception e) { GD.PrintErr("[百世书] 掷命失败: " + e.Message); }
        }, 96));
        foot.AddChild(SmallBtn("转 世", () =>
        {
            try { BoAState.NextGeneration(); RebuildDeferred(); } catch (Exception e) { GD.PrintErr("[百世书] 转世失败: " + e.Message); }
        }, 96));

        foot.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var badgeBox = new PanelContainer();
        badgeBox.AddThemeStyleboxOverride("panel", BadgeBox());
        _badge = new Label
        {
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _badge.AddThemeFontSizeOverride("font_size", 16);
        _badge.AddThemeColorOverride("font_color", CGold);
        badgeBox.AddChild(_badge);
        foot.AddChild(badgeBox);

        foot.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _search = new LineEdit
        {
            PlaceholderText = "搜索命格…",
            CustomMinimumSize = new Vector2(190, 34),
            ClearButtonEnabled = true,
        };
        _search.AddThemeFontSizeOverride("font_size", 14);
        _search.AddThemeStyleboxOverride("normal", FieldBox(false));
        _search.AddThemeStyleboxOverride("focus", FieldBox(true));
        _search.TextChanged += s => { _query = s ?? ""; RebuildDeferred(); };
        foot.AddChild(_search);

        _onlyBtn = SmallBtn("仅看已选", () => { _onlyOwned = !_onlyOwned; RebuildDeferred(); }, 92);
        foot.AddChild(_onlyBtn);

        // ── 悬停浮窗（挂在面板根，MouseFilter 全忽略）──
        _tip = new PanelContainer
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(420, 0),
        };
        _tip.AddThemeStyleboxOverride("panel", TipBox());
        var tipMargin = new MarginContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
        };
        tipMargin.AddThemeConstantOverride("margin_left", 14);
        tipMargin.AddThemeConstantOverride("margin_right", 14);
        tipMargin.AddThemeConstantOverride("margin_top", 10);
        tipMargin.AddThemeConstantOverride("margin_bottom", 10);
        _tip.AddChild(tipMargin);
        var tipBox = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        tipBox.AddThemeConstantOverride("separation", 4);
        tipMargin.AddChild(tipBox);

        _tipTitle = WindLabel(18, CGold, 392);
        _tipFx = WindLabel(14, CIce, 392);
        _tipDesc = WindLabel(13, CGold, 392);
        tipBox.AddChild(_tipTitle);
        tipBox.AddChild(_tipFx);
        tipBox.AddChild(_tipDesc);
        AddChild(_tip);

        RefreshActStyles();
        SelectTab(0);
    }

    private static Label WindLabel(int size, Color c, int w)
    {
        var l = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(w, 0),
        };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", c);
        return l;
    }

    public override void _Process(double delta)
    {
        try
        {
            if (_tip is null || !GodotObject.IsInstanceValid(_tip) || !_tip.Visible) return;
            var m = GetLocalMousePosition();
            var vp = Size;
            var sz = _tip.Size;
            float x = Mathf.Clamp(m.X + 20, 4, Mathf.Max(4, vp.X - sz.X - 10));
            float y = Mathf.Clamp(m.Y + 18, 4, Mathf.Max(4, vp.Y - sz.Y - 10));
            _tip.Position = new Vector2(x, y);
        }
        catch { }
    }

    // ── 样式 ──

    private static StyleBoxFlat FrameBox() => new()
    {
        BgColor = new Color(0.070f, 0.060f, 0.050f, 0.985f),
        BorderColor = CGoldDim,
        BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
        CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3, CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3,
        ContentMarginLeft = 0, ContentMarginRight = 0, ContentMarginTop = 0, ContentMarginBottom = 0,
    };

    private static StyleBoxFlat BadgeBox() => new()
    {
        BgColor = new Color(0.118f, 0.094f, 0.055f),
        BorderColor = CGold,
        BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
        CornerRadiusTopLeft = 26, CornerRadiusTopRight = 26, CornerRadiusBottomLeft = 26, CornerRadiusBottomRight = 26,
        ContentMarginLeft = 26, ContentMarginRight = 26, ContentMarginTop = 6, ContentMarginBottom = 6,
    };

    private static StyleBoxFlat TipBox() => new()
    {
        BgColor = new Color(0.043f, 0.039f, 0.035f, 0.985f),
        BorderColor = CGold,
        BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
        CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
    };

    private static StyleBoxFlat FieldBox(bool focus) => new()
    {
        BgColor = new Color(0.102f, 0.086f, 0.070f),
        BorderColor = focus ? CGold : CGoldDim,
        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
        CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3, CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3,
        ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 4, ContentMarginBottom = 4,
    };

    private static HSeparator Rule()
    {
        var sep = new HSeparator();
        var line = new StyleBoxFlat { BgColor = new Color(0.239f, 0.204f, 0.129f), ContentMarginTop = 1 };
        sep.AddThemeStyleboxOverride("separator", line);
        return sep;
    }

    private Button SmallBtn(string text, Action onPress, int w)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(w, 32) };
        b.AddThemeFontSizeOverride("font_size", 14);
        b.AddThemeColorOverride("font_color", CText);
        b.AddThemeColorOverride("font_hover_color", CGold);
        b.AddThemeColorOverride("font_pressed_color", CGold);
        b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        var n = new StyleBoxFlat
        {
            BgColor = new Color(0.110f, 0.094f, 0.075f),
            BorderColor = new Color(0.259f, 0.224f, 0.145f),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2, CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2,
            ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 4, ContentMarginBottom = 4,
        };
        var h = (StyleBoxFlat)n.Duplicate();
        h.BgColor = new Color(0.157f, 0.129f, 0.075f);
        h.BorderColor = CGold;
        b.AddThemeStyleboxOverride("normal", n);
        b.AddThemeStyleboxOverride("hover", h);
        b.AddThemeStyleboxOverride("pressed", h);
        b.Pressed += onPress;
        return b;
    }

    private void RefreshActStyles()
    {
        for (int i = 0; i < _actBtns.Count; i++)
        {
            bool on = i == _act;
            var b = _actBtns[i];
            b.AddThemeColorOverride("font_color", on ? CDeep : CTextDim);
            b.AddThemeColorOverride("font_hover_color", on ? CDeep : CGold);
            var sb = new StyleBoxFlat
            {
                BgColor = on ? CGold : new Color(0.098f, 0.086f, 0.070f),
                BorderColor = on ? CGold : new Color(0.216f, 0.188f, 0.129f),
                BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
                CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2, CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2,
                ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 4, ContentMarginBottom = 4,
            };
            b.AddThemeStyleboxOverride("normal", sb);
            b.AddThemeStyleboxOverride("hover", sb);
            b.AddThemeStyleboxOverride("pressed", sb);
        }
        _quote.Text = Acts[Mathf.Clamp(_act, 0, Acts.Length - 1)].Quote;
    }

    private void SelectTab(int idx)
    {
        try
        {
            _tab = idx;
            // 十幕导航、引语、搜索、已选筛选只对「天命」页有意义，其余页收起，避免占位。
            bool tm = idx == 0;
            _nav.Visible = tm;
            _quote.Visible = tm;
            _search.Visible = tm;
            _onlyBtn.Visible = tm;
            RebuildDeferred();
        }
        catch (Exception e) { GD.PrintErr("[百世书] 切页失败: " + e.Message); }
    }

    private void ClearBody()
    {
        HideTip();
        foreach (Node c in _body.GetChildren())
        {
            // _grid 与 _empty 是常驻控件：只隐藏不销毁。
            // 若把 _empty 一并 QueueFree，下一次 BuildTianming 访问它就抛
            // 「Cannot access a disposed object.」，表现为整页重建失败、点了没反应（R1035 实测）。
            if (c == _grid) { _grid.Visible = false; continue; }
            if (c == _empty) { _empty.Visible = false; continue; }
            _body.RemoveChild(c);
            c.QueueFree();
        }
    }

    /// <summary>
    /// 延迟一帧重建。为什么必须延迟：Rebuild 会把当前被点击的那张铭牌 RemoveChild+QueueFree，
    /// 如果直接在 GuiInput/按钮 Pressed 回调里同步重建，引擎还在分发这次输入、源节点已被摘掉，
    /// 随后访问就抛「Cannot access a disposed object.」，表现为「点一下没反应」（R1035 实测）。
    /// </summary>
    private void RebuildDeferred()
    {
        try { Callable.From(Rebuild).CallDeferred(); }
        catch (Exception e) { GD.PrintErr("[百世书] 排队重建失败: " + e.Message); }
    }

    private void Rebuild()
    {
        ClearBody();
        try
        {
            switch (_tab)
            {
                case 0: BuildTianming(); break;
                case 1: BuildZhu(); break;
                case 3: BuildManual(); break;
                default: BuildBook(); break;
            }
            RefreshSummary();
        }
        catch (Exception e) { GD.PrintErr("[百世书] 建页失败: " + e.Message); }
    }

    private void RefreshSummary()
    {
        try
        {
            _sum.Text = "第 " + BoAState.Generation + " 世　·　" + BoAState.Difficulty.Name
                + "（基础 " + BoAState.PointsTotal + " 点）　·　已得 " + BoAState.Owned.Count
                + " 条　·　掷命 " + BoAState.RollsLeft + "/" + TianfuRoll.MaxRolls
                + "　·　功绩 " + BoAState.Merit;
            int neg = 0;
            foreach (var id in BoAState.Owned)
            {
                int c = BoARollPool.CostOf(id);
                if (c < 0) neg += -c;
            }
            int left = BoAState.Left;
            _badge.Text = (left < 0
                    ? "点数超支 " + (-left) + "（选一条鎏金负面补点即可平账）"
                    : "剩余可用天赋  " + left)
                + "　｜　负面补点 " + neg + "/" + TianfuRoll.NegativeCap;
        }
        catch { }
    }

    private void ShowTip(BoATalentRow t)
    {
        try
        {
            bool owned = BoAState.Has(t.Id);
            _tipTitle.Text = t.Name + "　【" + t.Quality + "】　" + t.Group;
            string cost = t.Cost < 0 ? "返还 " + (-t.Cost) + " 点" : "花费 " + t.Cost + " 点";
            string state = owned ? "　（已得，左键撤销）" : "　（左键选定）";
            _tipFx.Text = "◆ 效果　点数" + cost + "　·　" + FxText(t);
            _tipDesc.Text = "◆ 说明　" + t.Desc + state;
            _tip.Visible = true;
        }
        catch (Exception e) { GD.PrintErr("[百世书] 浮窗失败: " + e.Message); }
    }

    private void HideTip()
    {
        try { if (_tip is not null && GodotObject.IsInstanceValid(_tip)) _tip.Visible = false; } catch { }
    }

    private static string FxText(BoATalentRow t)
    {
        if (t.Fx.Count == 0) return "无数值";
        var parts = new List<string>();
        foreach (var f in t.Fx)
        {
            string v;
            if (Math.Abs(f.A) < 5.0 && f.A != 0)
                v = (f.A > 0 ? "+" : "") + (f.A * 100.0).ToString("0.#", CultureInfo.InvariantCulture) + "%";
            else
                v = (f.A > 0 ? "+" : "") + f.A.ToString("0.##", CultureInfo.InvariantCulture);
            parts.Add(OpName(f.Op) + " " + v);
            if (parts.Count >= 4) break;
        }
        return string.Join("　·　", parts);
    }

    private static string OpName(string op) => op switch
    {
        "APTITUDE_SET" => "空窍档位",
        "GU_CD" => "蛊冷却",
        "FIELD_MULT" => "道痕倍率",
        "REDUCTION" => "减伤",
        "CRIT_CHANCE" => "暴击率",
        "CRIT_DAMAGE" => "暴击伤害",
        "DODGE" => "闪避",
        "LEECH" => "吸血",
        "REGEN_HP_5S" => "生命回复",
        "ATTACK_SPEED_MULT" => "攻速",
        "BREAKTHROUGH" => "突破",
        "LIFESPAN" => "寿元",
        "V2_LIFESPAN_SCAR" => "寿元代价",
        "ZHENYUAN" => "真元",
        "ZHENYUAN_MAX" => "真元上限",
        "JINGLI" => "精力",
        "JINGLI_MAX" => "精力上限",
        "HUNPO" => "魂魄",
        "NIANTOU" => "念头",
        "QIYUN" => "气运",
        "HP_MAX" => "生命上限",
        "ARMOR" => "护甲",
        "DAMAGE_MULT" => "伤害倍率",
        "BLOCK" => "格挡",
        "STRENGTH" => "力量",
        "DEXTERITY" => "敏捷",
        "" => "效果",
        _ => op,
    };

    // ── ① 天命：三列铭牌网格 ──

    private void BuildTianming()
    {
        _grid.Visible = true;
        _empty.Visible = false;
        foreach (Node c in _grid.GetChildren()) { _grid.RemoveChild(c); c.QueueFree(); }

        string key = Acts[Mathf.Clamp(_act, 0, Acts.Length - 1)].Key;
        string q = (_query ?? "").Trim();
        int shown = 0;

        foreach (var t in BoAData.Talents)
        {
            if (key.Length > 0 && t.Group != key) continue;
            if (_onlyOwned && !BoAState.Has(t.Id)) continue;
            if (q.Length > 0
                && t.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                && t.Desc.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                && t.Group.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            _grid.AddChild(MakePlate(t));
            shown++;
        }

        if (shown == 0) _empty.Visible = true;
        GD.Print("[百世书] 天命幕「" + Acts[Mathf.Clamp(_act, 0, Acts.Length - 1)].Name + "」显示 " + shown + " 枚铭牌");
    }

    private BoACutPlate MakePlate(BoATalentRow t)
    {
        bool owned = BoAState.Has(t.Id);
        bool negative = t.Cost < 0;

        var p = new BoACutPlate
        {
            CustomMinimumSize = new Vector2(0, 76),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Stop,
            Owned = owned,
            Negative = negative,
        };
        var plateMargin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        plateMargin.SetAnchorsPreset(LayoutPreset.FullRect);
        plateMargin.AddThemeConstantOverride("margin_left", 17);
        plateMargin.AddThemeConstantOverride("margin_right", 14);
        plateMargin.AddThemeConstantOverride("margin_top", 8);
        plateMargin.AddThemeConstantOverride("margin_bottom", 8);
        p.AddChild(plateMargin);

        var h = new HBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
        };
        h.AddThemeConstantOverride("separation", 8);
        plateMargin.AddChild(h);

        var left = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        left.AddThemeConstantOverride("separation", 0);
        h.AddChild(left);

        var nm = new Label
        {
            Text = (owned ? "◆ " : "") + t.Name,
            AutowrapMode = TextServer.AutowrapMode.Off,
            MouseFilter = MouseFilterEnum.Ignore,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        nm.AddThemeFontSizeOverride("font_size", 17);
        nm.AddThemeColorOverride("font_color", owned ? CGold : CText);
        left.AddChild(nm);

        var meta = new Label
        {
            Text = t.Group + "　" + t.Quality,
            MouseFilter = MouseFilterEnum.Ignore,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        meta.AddThemeFontSizeOverride("font_size", 12);
        meta.AddThemeColorOverride("font_color", CTextDim);
        left.AddChild(meta);

        var costLbl = new Label
        {
            Text = (t.Cost < 0 ? "−" + (-t.Cost) : t.Cost.ToString(CultureInfo.InvariantCulture)),
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            CustomMinimumSize = new Vector2(46, 0),
        };
        costLbl.AddThemeFontSizeOverride("font_size", 22);
        costLbl.AddThemeColorOverride("font_color", negative ? CGold : (owned ? CIce : CText));
        h.AddChild(costLbl);

        string cap = t.Id;
        bool isOwned = owned;
        p.GuiInput += (InputEvent ev) =>
        {
            try
            {
                if (ev is not InputEventMouseButton mb || !mb.Pressed) return;
                if (mb.ButtonIndex == MouseButton.Left)
                {
                    if (isOwned) BoAState.Refund(cap, out _);
                    else if (!BoAState.Buy(cap, out string msg)) GD.Print("[百世书] " + msg);
                    RebuildDeferred();
                    AcceptEvent();
                }
            }
            catch (Exception e) { GD.PrintErr("[百世书] 铭牌点击失败: " + e.Message); }
        };
        p.MouseEntered += () =>
        {
            try
            {
                p.SetHover(true);
                ShowTip(t);
            }
            catch { }
        };
        p.MouseExited += () =>
        {
            try
            {
                p.SetHover(false);
                HideTip();
            }
            catch { }
        };
        return p;
    }

    // ── ② 十八烛 ──

    private void BuildZhu()
    {
        _grid.Visible = false;
        Head("十八烛（共 " + BoAData.Candles.Count + " 烛 · 时长 " + TianfuZhu.BaseDuration
            + " × " + TianfuZhu.ElapsedScale.ToString("0.###", CultureInfo.InvariantCulture) + "）");
        _body.AddChild(Line("烛火按本命体质点燃，点燃后沿对应道痕持续供能；分类 " + TianfuZhu.Category
            + "（中性，不被净化移除）。", 14, CTextDim));
        foreach (var c in BoAData.Candles)
        {
            string tizhi = c.BodyTizhi > 0
                ? "体质 " + c.BodyTizhi + "（" + TianfuNames.BodyName(c.BodyTizhi) + "）"
                : "通用";
            _body.AddChild(Line("◈ " + c.Name + "　流派 " + c.Liupai + "　道痕 " + c.DaohenKey + "　" + tizhi, 15));
        }
    }

    // ── ③ 百世书 ──

    private void BuildBook()
    {
        _grid.Visible = false;
        Head("功绩结算");
        _body.AddChild(Line("累计：第 " + BoAState.Generation + " 世　·　功绩 " + BoAState.Merit
            + "　·　历代已得命格 " + BoAState.GenOwnedTotal() + " 条", 16));
        _body.AddChild(Line("本世：难度 " + BoAState.Difficulty.Name + "　·　已得 " + BoAState.Owned.Count
            + " 条　·　掷命余 " + BoAState.RollsLeft + " 次", 14, CTextDim));
        _body.AddChild(Line("效果层：已接线 " + BoAFxBridge.WiredOps.Length
            + " / 38 项（攻击增伤 · 非护甲减伤 · 闪避 · 暴击 · 生命上限 · 每回合回复）；"
            + "其余 op 属 MC 专属字段，面板显示数值但不参与战斗结算", 13, CSeal));

        Head("里程碑");
        int got = 0;
        foreach (var m in BoAState.MilestoneTable)
        {
            bool ok = BoAState.Milestones.Contains(m.Id);
            if (ok) got++;
            _body.AddChild(Line((ok ? "✔ " : "○ ") + m.Name, 15, ok ? CGold : CTextDim));
        }
        _body.AddChild(Line("已达成 " + got + " / " + BoAState.MilestoneTable.Length
            + "　（达成即写入全局档，跨局不丢）", 13, CTextDim));

        Head("命格书目（把当前命格存成一册）");
        var bar = new HBoxContainer();
        bar.AddThemeConstantOverride("separation", 8);
        bar.AddChild(SmallBtn("存 为 一 册", () =>
        {
            try
            {
                string name = "第" + BoAState.Generation + "世·" + BoAState.Difficulty.Name
                            + "·" + BoAState.Owned.Count + "命";
                GD.Print("[百世书] " + BoAState.SaveBook(name));
                RebuildDeferred();
            }
            catch (Exception e) { GD.PrintErr("[百世书] 存档失败: " + e.Message); }
        }, 140));
        _body.AddChild(bar);
        // ⚠ 长文本不能塞进 HBoxContainer 里（HBox 会把 Label 压到最窄，中文被压成竖排 —— R1033 实机报障）。
        _body.AddChild(Line("（最多 20 册，超出挤掉最早的）", 13, CTextDim));

        var books = BoAState.Books();
        if (books.Count == 0)
        {
            _body.AddChild(Line("书架还空着。", 14, CTextDim));
        }
        else
        {
            for (int i = 0; i < books.Count; i++)
            {
                var bk = books[i];
                int idx = i;
                var line = new HBoxContainer();
                line.AddThemeConstantOverride("separation", 8);
                line.AddChild(Line(bk.Label + "　（" + bk.Owned.Count + " 命）", 15));
                line.AddChild(SmallBtn("载 回", () =>
                {
                    try { GD.Print("[百世书] " + BoAState.LoadBook(idx)); RebuildDeferred(); }
                    catch (Exception e) { GD.PrintErr("[百世书] 载书失败: " + e.Message); }
                }, 78));
                line.AddChild(SmallBtn("焚 毁", () =>
                {
                    try { GD.Print("[百世书] " + BoAState.DeleteBook(idx)); RebuildDeferred(); }
                    catch (Exception e) { GD.PrintErr("[百世书] 焚书失败: " + e.Message); }
                }, 78));
                _body.AddChild(line);
            }
        }

        _body.AddChild(Line("说明：本面板的命格目前只记在书册账本上；把命格效果接进战斗结算（体质/道痕/天赋 op）"
            + "是下一步「效果层」，按层与链纪律标注为「层已就绪、未接线」。", 13, CTextDim));
    }

    // ── ④ 蛊界手册 ──
    //
    //  形制照参考实况（赛尔手册「章→节→块」＋ 阿罗德斯手册「可折叠目录 + 正文」）：
    //  上面一排章按钮当目录，下面正文按「§ 节号 标题」+ 段落/列表/表格/提示 渲染。
    //  与参考的两点取舍：
    //    · 不另起独立全屏面板 —— 复用本册（遗物自然是入口），玩家不必记第二个快捷键；
    //    · 不做 30 章全量体系书 —— 全量命格/烛/书册在各自页里有活数据，手册只写「怎么开始、
    //      怎么看懂、哪里会踩坑」，并明确写「不复述清单」，避免两处口径打架。
    private void BuildManual()
    {
        _grid.Visible = false;
        var chs = GuManualData.Chapters;
        _body.AddChild(Line(GuManualData.BookTitle, 22, CGold));
        _body.AddChild(Line(GuManualData.BookSub, 13, CGoldDim));
        _body.AddChild(Line("与参考实况同一形制：章 → 节 → 块。本册只讲「怎么开始 · 怎么看懂 · 哪里会踩坑」；"
            + "全量命格在「天命」页、烛在「十八烛」页、功绩书目在「百世书」页，那三页读的是活账，永远比本书新 —— 本书不复述清单。",
            14, CTextDim));

        // 章目录
        var nav = new GridContainer { Columns = 4, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        nav.AddThemeConstantOverride("h_separation", 8);
        nav.AddThemeConstantOverride("v_separation", 6);
        for (int i = 0; i < chs.Length; i++)
        {
            int idx = i;
            var c = chs[i];
            bool on = idx == _manualCh;
            var b = new Button
            {
                Text = "第" + c.Num + "章　" + c.Title,
                TooltipText = c.Quote,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, 32),
            };
            b.AddThemeFontSizeOverride("font_size", 14);
            b.AddThemeColorOverride("font_color", on ? CDeep : CTextDim);
            b.AddThemeColorOverride("font_hover_color", on ? CDeep : CGold);
            var sb = new StyleBoxFlat
            {
                BgColor = on ? CGold : new Color(0.098f, 0.086f, 0.070f),
                BorderColor = on ? CGold : new Color(0.216f, 0.188f, 0.129f),
                BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
                CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2, CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2,
                ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 4, ContentMarginBottom = 4,
            };
            b.AddThemeStyleboxOverride("normal", sb);
            b.AddThemeStyleboxOverride("hover", sb);
            b.AddThemeStyleboxOverride("pressed", sb);
            b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
            b.Pressed += () =>
            {
                _manualCh = idx;
                if (_scroll is not null && GodotObject.IsInstanceValid(_scroll)) _scroll.ScrollVertical = 0;
                RebuildDeferred();
            };
            nav.AddChild(b);
        }
        _body.AddChild(nav);

        int cur = Mathf.Clamp(_manualCh, 0, chs.Length - 1);
        var chapter = chs[cur];
        _body.AddChild(Rule());
        _body.AddChild(Line("第 " + chapter.Num + " 章　" + chapter.Title, 21, CGold));
        if (!string.IsNullOrEmpty(chapter.Quote))
            _body.AddChild(Line("「" + chapter.Quote + "」", 13, CGoldDim));

        foreach (var sec in chapter.Sections)
        {
            _body.AddChild(Line("§ " + sec.Num + "　" + sec.Title, 16, CGoldDim));
            foreach (var blk in sec.Blocks)
            {
                switch (blk.T)
                {
                    case "ul":
                        if (blk.Items is not null)
                            foreach (var it in blk.Items) _body.AddChild(Line("　·　" + Plain(it), 14));
                        break;
                    case "tip":
                        _body.AddChild(Line("　※ " + Plain(blk.Text ?? ""), 14, CSeal));
                        break;
                    case "hr":
                        _body.AddChild(Rule());
                        break;
                    case "table":
                        BuildManualTable(blk);
                        break;
                    default:
                        _body.AddChild(Line(Plain(blk.Text ?? ""), 15));
                        break;
                }
            }
            _body.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
        }
        _body.AddChild(Line("—— 本册共 " + chs.Length + " 章 / " + GuManualData.BlockCount()
            + " 块　　内容源：gu_manual_src.json（生成器出 g.cs，禁手改）", 12, CTextDim));
    }

    private void BuildManualTable(ManualBlock blk)
    {
        int cols = blk.Head is not null ? blk.Head.Length : (blk.Rows is not null && blk.Rows.Length > 0 ? blk.Rows[0].Length : 2);
        if (cols < 1) cols = 1;
        var t = new GridContainer { Columns = cols, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        t.AddThemeConstantOverride("h_separation", 10);
        t.AddThemeConstantOverride("v_separation", 3);
        if (blk.Head is not null)
            foreach (var h in blk.Head) t.AddChild(Line(Plain(h), 14, CGold));
        if (blk.Rows is not null)
            foreach (var row in blk.Rows)
                foreach (var cell in row) t.AddChild(Line(Plain(cell), 14, CText));
        _body.AddChild(t);
    }

    /// <summary>把内容稿里的 [b]…[/b] 之类轻标记剥成纯文本（Label 未开 bbcode，留着会原样显示）。</summary>
    private static string Plain(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace("[b]", "").Replace("[/b]", "").Replace("[i]", "").Replace("[/i]", "");
    }

    // ── 小控件 ──

    private Label Line(string text, int size = 15, Color? color = null)
    {
        var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        // ⚠ 必须 ExpandFill：Line 经常被塞进 HBoxContainer（行尾带按钮）里，
        //   不给 ExpandFill 时 Label 会被压到最小宽度 —— 中文即被压成一列竖排（R1033 实机截图，用户报障）。
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color ?? CText);
        return l;
    }

    private void Head(string text)
    {
        var l = Line("◈ " + text, 18, CGold);
        _body.AddChild(l);
    }
}

/// <summary>
/// 三列铭牌的自绘底板：左上 / 右下切角 + 细金边，深墨底，已得加亮、悬停亮边。
/// 为什么自绘：StyleBoxFlat 只能画圆角矩形，而「天命录」规格要的是切角铭牌；
/// 这里用 Control._Draw 画六边形，内容仍交给 MarginContainer 正常排版。
/// </summary>
public sealed partial class BoACutPlate : Control
{
    private static readonly Color FillInk = new(0.098f, 0.086f, 0.071f);
    private static readonly Color FillInkOn = new(0.178f, 0.145f, 0.086f);
    private static readonly Color EdgeIdle = new(0.235f, 0.204f, 0.149f);
    private static readonly Color EdgeGold = new(0.867f, 0.706f, 0.325f);
    private static readonly Color EdgeIce = new(0.545f, 0.827f, 0.878f);
    private const float Cut = 12f;

    public bool Owned;
    public bool Negative;
    private bool _hover;

    public void SetHover(bool on)
    {
        if (_hover == on) return;
        _hover = on;
        QueueRedraw();
    }

    public override void _Draw()
    {
        Vector2 s = Size;
        if (s.X < Cut * 2f + 4f || s.Y < Cut * 2f + 4f) return;

        Vector2[] pts =
        {
            new(Cut, 0f), new(s.X, 0f), new(s.X, s.Y - Cut),
            new(s.X - Cut, s.Y), new(0f, s.Y), new(0f, Cut),
        };
        DrawColoredPolygon(pts, Owned ? FillInkOn : FillInk);

        // 左侧族色竖条：负面鎏金、正面冰青（切角内缩，避免压到斜边）
        Color bar = Negative ? EdgeGold : EdgeIce;
        var barColor = new Color(bar.R, bar.G, bar.B, Owned || _hover ? 0.95f : 0.5f);
        DrawRect(new Rect2(new Vector2(2.5f, Cut * 0.75f), new Vector2(2.5f, s.Y - Cut * 1.5f)), barColor);

        Color edge = Owned ? EdgeGold : (_hover ? (Negative ? EdgeGold : EdgeIce) : EdgeIdle);
        float w = Owned || _hover ? 1.8f : 1.2f;
        var loop = new Vector2[pts.Length + 1];
        Array.Copy(pts, loop, pts.Length);
        loop[pts.Length] = pts[0];
        DrawPolyline(loop, edge, w, true);
    }

    public override void _Notification(int what)
    {
        if (what == (int)NotificationResized) QueueRedraw();
    }
}

/// <summary>
/// 百世书·天命 的快捷键入口（R1035）。
/// 为什么需要：遗物栏只有两行，52 件遗物时最后发放的「百世书·天命」会被挤出可视区，
/// 小窗口下根本点不到（实测 1600x950 时 index 51 不可见）。F7 作为第二入口兜底。
/// ⚠ F9 已被「蛊界转盘」占用，这里只用 F7。
/// </summary>
public sealed partial class GuBookOfAgesHotkey : Node
{
    public override void _Ready()
    {
        try { ProcessMode = ProcessModeEnum.Always; } catch { }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        try
        {
            if (e is not InputEventKey k || !k.Pressed || k.Echo) return;
            // R1047：面板开着时 ESC 就是「退出面板」，绝不能落到本体暂停菜单上；
            // 否则玩家在战斗里翻完册按 ESC，得到的是暂停菜单，回战斗后还看不见面板，
            // 顺手去点「结束回合」被面板吃掉 —— 现场表现就是「点回合结束没反应、卡死」。
            if (k.Keycode == Key.Escape && GuBookOfAgesPanel.IsOpen)
            {
                GuBookOfAgesPanel.Close();
                GD.Print("[百世书] ESC 关闭面板");
                GetViewport()?.SetInputAsHandled();
                return;
            }
            if (k.Keycode != Key.F7) return;
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            if (rm is null || !rm.IsInProgress)
            {
                GD.Print("[百世书] F7：本局还没开始（先开局再翻册）");
                GetViewport()?.SetInputAsHandled();
                return;
            }
            GuBookOfAgesPanel.Toggle(this);
            GetViewport()?.SetInputAsHandled();
        }
        catch (Exception ex) { GD.PrintErr("[百世书] F7 开册失败: " + ex.Message); }
    }
}
