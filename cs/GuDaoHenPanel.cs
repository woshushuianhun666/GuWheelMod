// 道痕面板（2026-11-27 用户需求）：34 道分道账本一览。
//
//   右键「蛊界手册」遗物的第二功能入口不方便，这里单独挂一个入口：
//   在 F9 属性框旁边增加一个「道痕」按钮；同时提供静态 Toggle 供其他界面调用。
//
// 显示内容：每道 → 当前道痕点数 → 对应倍率 → 下一个档位还差多少。
// ⚠ Godot 派生类必须 partial 且不能嵌套。
#nullable enable
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>34 道道痕一览面板（只读，用于查看分道进度与倍率）。</summary>
public sealed partial class GuDaoHenPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuDaoHenPanel? _inst;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuDaoHenPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            GD.Print("[道痕] 面板已打开（34 道）");
        }
        catch (Exception e) { GD.PrintErr("[道痕] 面板打开失败: " + e.Message); }
    }

    internal static void Close()
    {
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    private static readonly Color CInk = new(0.16f, 0.13f, 0.11f);
    private static readonly Color CPaper = new(0.93f, 0.90f, 0.84f);
    private static readonly Color CSeal = new(0.65f, 0.15f, 0.13f);
    private static readonly Color CGold = new(0.55f, 0.42f, 0.15f);
    private static readonly Color CMute = new(0.42f, 0.38f, 0.33f);

    private Label _sum = null!;
    private Label _mapState = null!;
    private Button _mapBtn = null!;
    private GridContainer _grid = null!;

    public GuDaoHenPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var bg = new ColorRect { Color = CPaper, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var head = new ColorRect { Color = CSeal };
        head.SetAnchorsPreset(LayoutPreset.TopWide);
        head.OffsetBottom = 76;
        head.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(head);

        var title = new Label
        {
            Text = "道 痕 谱",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 34);
        title.AddThemeColorOverride("font_color", new Color(0.97f, 0.94f, 0.86f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 8; title.OffsetBottom = 50;
        AddChild(title);

        _sum = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _sum.AddThemeFontSizeOverride("font_size", 14);
        _sum.AddThemeColorOverride("font_color", new Color(0.95f, 0.86f, 0.72f));
        _sum.SetAnchorsPreset(LayoutPreset.TopWide);
        _sum.OffsetTop = 50; _sum.OffsetBottom = 74;
        AddChild(_sum);

        var close = new Button { Text = "✕" };
        close.AddThemeFontSizeOverride("font_size", 22);
        close.SetAnchorsPreset(LayoutPreset.TopRight);
        close.OffsetLeft = -60; close.OffsetRight = -14;
        close.OffsetTop = 14; close.OffsetBottom = 56;
        close.Pressed += Close;
        AddChild(close);

        var scroll = new ScrollContainer();
        scroll.SetAnchorsPreset(LayoutPreset.FullRect);
        scroll.OffsetTop = 118; scroll.OffsetLeft = 20; scroll.OffsetRight = -20; scroll.OffsetBottom = -46;
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        AddChild(scroll);

        // 映射表开关（默认开启，可关闭）
        var mapBar = new HBoxContainer();
        mapBar.SetAnchorsPreset(LayoutPreset.TopWide);
        mapBar.OffsetTop = 80; mapBar.OffsetBottom = 114;
        mapBar.OffsetLeft = 20; mapBar.OffsetRight = -20;
        mapBar.AddThemeConstantOverride("separation", 10);
        AddChild(mapBar);

        var mapLabel = new Label { Text = "卡→道映射表" };
        mapLabel.AddThemeFontSizeOverride("font_size", 16);
        mapLabel.AddThemeColorOverride("font_color", CInk);
        mapBar.AddChild(mapLabel);

        _mapBtn = new Button { CustomMinimumSize = new Vector2(96, 0) };
        _mapBtn.AddThemeFontSizeOverride("font_size", 16);
        _mapBtn.Pressed += () =>
        {
            DaoMap.Instance.ToggleEnabled();
            RefreshMapState();
        };
        mapBar.AddChild(_mapBtn);

        _mapState = new Label { Text = "" };
        _mapState.AddThemeFontSizeOverride("font_size", 14);
        _mapState.AddThemeColorOverride("font_color", CMute);
        mapBar.AddChild(_mapState);

        // ★R1071：道包勾选入口（与道痕谱同一处，玩家不用记两个热键）
        var packBtn = new Button { Text = "道包勾选", CustomMinimumSize = new Vector2(96, 0) };
        packBtn.AddThemeFontSizeOverride("font_size", 16);
        packBtn.Pressed += () =>
        {
            Node tree = GetTree()?.Root;
            if (tree != null) GuCardPackPanel.Toggle(tree);
        };
        mapBar.AddChild(packBtn);

        _grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _grid.AddThemeConstantOverride("h_separation", 18);
        _grid.AddThemeConstantOverride("v_separation", 6);
        scroll.AddChild(_grid);

        var hint = new Label
        {
            Text = "规则：每 100 点该道道痕 → 该道卡牌数值 +10%；每满 1000 点再翻一倍　·　ESC = 关闭",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        hint.AddThemeFontSizeOverride("font_size", 13);
        hint.AddThemeColorOverride("font_color", CMute);
        hint.SetAnchorsPreset(LayoutPreset.BottomWide);
        hint.OffsetTop = -38; hint.OffsetBottom = -10;
        AddChild(hint);

        Refresh();
    }

    private void Refresh()
    {
        RefreshMapState();

        foreach (var c in _grid.GetChildren()) { c.QueueFree(); }

        int total = GuDaoHen.Total;
        int owned = 0;
        foreach (var s in GuDaoHen.Schools) if (GuDaoHen.Of(s) > 0) owned++;
        _sum.Text = "道痕总计 " + total + "　·　已开 " + owned + " / " + GuDaoHen.Schools.Length + " 道";

        foreach (var s in GuDaoHen.Schools)
        {
            int n = GuDaoHen.Of(s);
            decimal mult = GuDaoHen.MultiplierFor(s);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);

            var name = new Label { Text = s, CustomMinimumSize = new Vector2(90, 0) };
            name.AddThemeFontSizeOverride("font_size", 16);
            name.AddThemeColorOverride("font_color", n > 0 ? CInk : CMute);
            row.AddChild(name);

            var val = new Label { Text = n.ToString(), CustomMinimumSize = new Vector2(70, 0) };
            val.AddThemeFontSizeOverride("font_size", 16);
            val.AddThemeColorOverride("font_color", n >= 1000 ? CSeal : CInk);
            row.AddChild(val);

            var rate = new Label { Text = "×" + mult.ToString("0.##"), CustomMinimumSize = new Vector2(80, 0) };
            rate.AddThemeFontSizeOverride("font_size", 16);
            rate.AddThemeColorOverride("font_color", mult > 1m ? CGold : CMute);
            row.AddChild(rate);

            var next = new Label { Text = NextTip(n) };
            next.AddThemeFontSizeOverride("font_size", 13);
            next.AddThemeColorOverride("font_color", CMute);
            row.AddChild(next);

            _grid.AddChild(row);
        }
    }

    /// <summary>刷新映射表开关的按钮文字与说明。</summary>
    private void RefreshMapState()
    {
        var map = DaoMap.Instance;
        bool on = map.Enabled;
        _mapBtn.Text = on ? "已开启" : "已关闭";
        _mapBtn.AddThemeColorOverride("font_color", on ? new Color(0.15f, 0.45f, 0.20f) : CMute);
        int n = map.Count;
        int eff, nm, py, fb;
        if (DaoAutoMap.Built && DaoAutoMap.Count > 0)
        {
            // 已在运行时为所有模组卡牌建过表，优先显示实测结果
            n = DaoAutoMap.Count;
            eff = DaoAutoMap.Stats.TryGetValue("effect", out int a) ? a : 0;
            nm = DaoAutoMap.Stats.TryGetValue("name", out int b) ? b : 0;
            py = DaoAutoMap.Stats.TryGetValue("pinyin", out int c) ? c : 0;
            fb = DaoAutoMap.Stats.TryGetValue("fallback", out int d) ? d : 0;
        }
        else
        {
            eff = map.Stats.TryGetValue("effect", out int e1) ? e1 : 0;
            nm = map.Stats.TryGetValue("name", out int e2) ? e2 : 0;
            py = map.Stats.TryGetValue("pinyin", out int e3) ? e3 : 0;
            fb = map.Stats.TryGetValue("fallback", out int e4) ? e4 : 0;
        }
        _mapState.Text = on
            ? "已自动建表 " + n + " 张（效果 " + eff + "　卡名 " + nm + "　拼音 " + py + "　人道兜底 " + fb + "）"
            : "已关闭：仅按命名/关键词判定道属，本体卡多数不吃加成";
    }

    /// <summary>提示距离下一个加成档位还差多少。</summary>
    private static string NextTip(int n)
    {
        if (n < 100) return "再 " + (100 - n) + " 点 +10%";
        int toStep = 100 - (n % 100);
        if (n < 1000) return "再 " + toStep + " 点 +10%　·　距 ×2.0 还差 " + (1000 - n) + " 点";
        // 满 1000 之后仍是每 100 点 +10%，不再有额外跳变
        return "再 " + toStep + " 点 +10%";
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape)
        {
            Close();
            GetViewport()?.SetInputAsHandled();
        }
    }
}