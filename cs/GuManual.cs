// 蛊界手册（2026-11-27 用户需求）。
//   · 右键「蛊界手册」遗物 → 打开手册面板
//   · 面板是图书目录：左栏九大卷宗，右栏该卷条目列表，点条目看正文
//   · 内容来源 https://gu-world.pages.dev/ 的文字，已整理为 res://GuWheelMod/manual/manual.json
//   · 参考站点视觉：宣纸底、朱印标题、分卷卡片
// ⚠ Godot 派生类必须 partial 且不能嵌套。
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>手册数据模型（与 manual.json 对应）。</summary>
internal sealed class ManualBook
{
    internal sealed class Section
    {
        public string Title { get; set; } = "";
        public List<string> Paras { get; set; } = new();
    }
    internal sealed class Volume
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Sub { get; set; } = "";
        public List<Section> Sections { get; set; } = new();
    }

    internal List<Volume> Volumes { get; } = new();
    internal bool Loaded { get; private set; }
    internal string? Error { get; private set; }

    private static ManualBook? _inst;
    internal static ManualBook Instance => _inst ??= new ManualBook();

    /// <summary>从 pck 里的 json 载入；失败不抛，面板显示错误文案。</summary>
    internal void EnsureLoaded()
    {
        if (Loaded || Error is not null) return;
        try
        {
            const string path = "res://GuWheelMod/manual/manual.json";
            if (!FileAccess.FileExists(path)) { Error = "手册数据缺失：" + path; return; }
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (f is null) { Error = "手册数据无法打开"; return; }
            string json = f.GetAsText();
            var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var root = JsonSerializer.Deserialize<RootDto>(json, opt);
            if (root?.Volumes is null) { Error = "手册数据格式异常"; return; }
            foreach (var v in root.Volumes)
            {
                if (v is null) continue;
                Volumes.Add(new Volume
                {
                    Id = v.Id ?? "",
                    Title = v.Title ?? "",
                    Sub = v.Sub ?? "",
                    Sections = v.Sections ?? new List<Section>(),
                });
            }
            Loaded = Volumes.Count > 0;
            if (!Loaded) Error = "手册无内容";
        }
        catch (Exception e) { Error = "手册载入失败：" + e.Message; }
    }

    private sealed class RootDto { public List<Volume?>? Volumes { get; set; } }
}

/// <summary>
/// 手册面板：三栏（卷宗 / 条目 / 正文）。右键遗物打开，ESC 或再右键关闭。
/// </summary>
public sealed partial class GuManualPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuManualPanel? _inst;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            var book = ManualBook.Instance;
            book.EnsureLoaded();
            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuManualPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            GD.Print("[蛊界手册] 已打开（" + book.Volumes.Count + " 卷）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界手册] 打开失败: " + e.Message); }
    }

    internal static void Close()
    {
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    // 站点配色
    private static readonly Color CInk = new(0.16f, 0.13f, 0.11f);      // 墨
    private static readonly Color CPaper = new(0.93f, 0.90f, 0.84f);    // 宣纸
    private static readonly Color CSeal = new(0.65f, 0.15f, 0.13f);     // 朱印
    private static readonly Color CGold = new(0.85f, 0.72f, 0.38f);     // 金
    private static readonly Color CMute = new(0.42f, 0.38f, 0.33f);     // 次要字

    private readonly ManualBook _book;
    private VBoxContainer _volList = null!;
    private VBoxContainer _secList = null!;
    private RichTextLabel _body = null!;
    private Label _crumb = null!;
    private LineEdit _searchBox = null!;
    private int _vol = 0;
    private int _sec = -1;

    // 舆图视图（2026-12-21 新增）：与三栏目录互斥显示
    private Control _cols = null!;
    private Control _searchBar = null!;
    private GuManualMapView? _mapView;

    // 搜索状态：命中项按（卷索引, 节索引）记录，跳转时直接定位
    private readonly List<(int V, int S)> _hits = new();
    private bool _searchMode;
    private string _query = "";
    /// <summary>当前是否处于「道痕谱」卷（用户 2026-11-27：道痕谱并入手册目录）。</summary>
    private bool _inDaoHen;

    public GuManualPanel()
    {
        _book = ManualBook.Instance;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        // 宣纸底
        var bg = new ColorRect { Color = CPaper, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        // 顶部题签
        var head = new ColorRect { Color = CSeal };
        head.SetAnchorsPreset(LayoutPreset.TopWide);
        head.OffsetBottom = 76;
        head.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(head);

        var title = new Label
        {
            Text = "蛊 界 手 册",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 34);
        title.AddThemeColorOverride("font_color", new Color(0.97f, 0.94f, 0.86f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 10; title.OffsetBottom = 54;
        AddChild(title);

        var motto = new Label
        {
            Text = "人是万物之灵，蛊是天地真精",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        motto.AddThemeFontSizeOverride("font_size", 14);
        motto.AddThemeColorOverride("font_color", new Color(0.95f, 0.86f, 0.72f));
        motto.SetAnchorsPreset(LayoutPreset.TopWide);
        motto.OffsetTop = 52; motto.OffsetBottom = 74;
        AddChild(motto);

        var close = new Button { Text = "✕" };
        close.AddThemeFontSizeOverride("font_size", 22);
        close.SetAnchorsPreset(LayoutPreset.TopRight);
        close.OffsetLeft = -60; close.OffsetRight = -14;
        close.OffsetTop = 14; close.OffsetBottom = 56;
        close.Pressed += Close;
        AddChild(close);

        // 搜索栏（题签下方，跨三栏）
        var searchBar = new HBoxContainer();
        searchBar.SetAnchorsPreset(LayoutPreset.TopWide);
        searchBar.OffsetTop = 80; searchBar.OffsetBottom = 116;
        searchBar.OffsetLeft = 14; searchBar.OffsetRight = -14;
        searchBar.AddThemeConstantOverride("separation", 8);
        _searchBar = searchBar;
        AddChild(searchBar);

        var btnMap = new Button { Text = "舆图", CustomMinimumSize = new Vector2(84, 0) };
        btnMap.AddThemeFontSizeOverride("font_size", 16);
        btnMap.TooltipText = "五域势力与资源分布图（可缩放拖动）";
        btnMap.Pressed += OpenMap;
        searchBar.AddChild(btnMap);

        _searchBox = new LineEdit
        {
            PlaceholderText = "输入关键词搜索全书（如：方源 / 春秋蝉 / 宿命蛊 / 九转）",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = true,
        };
        _searchBox.AddThemeFontSizeOverride("font_size", 16);
        _searchBox.TextSubmitted += _ => RunSearch();
        searchBar.AddChild(_searchBox);

        var btnSearch = new Button { Text = "搜索", CustomMinimumSize = new Vector2(88, 0) };
        btnSearch.AddThemeFontSizeOverride("font_size", 16);
        btnSearch.Pressed += RunSearch;
        searchBar.AddChild(btnSearch);

        var btnClear = new Button { Text = "返回目录", CustomMinimumSize = new Vector2(100, 0) };
        btnClear.AddThemeFontSizeOverride("font_size", 16);
        btnClear.Pressed += ExitSearch;
        searchBar.AddChild(btnClear);

        // 三栏
        var cols = new HBoxContainer();
        cols.SetAnchorsPreset(LayoutPreset.FullRect);
        cols.OffsetTop = 124; cols.OffsetLeft = 14; cols.OffsetRight = -14; cols.OffsetBottom = -46;
        cols.AddThemeConstantOverride("separation", 12);
        _cols = cols;
        AddChild(cols);

        // 左：卷宗
        var leftBg = new PanelContainer { CustomMinimumSize = new Vector2(228, 0) };
        cols.AddChild(leftBg);
        var leftScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        leftBg.AddChild(leftScroll);
        _volList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _volList.AddThemeConstantOverride("separation", 6);
        leftScroll.AddChild(_volList);

        // 中：条目
        var midBg = new PanelContainer { CustomMinimumSize = new Vector2(268, 0) };
        cols.AddChild(midBg);
        var midScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        midBg.AddChild(midScroll);
        _secList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _secList.AddThemeConstantOverride("separation", 2);
        midScroll.AddChild(_secList);

        // 右：正文
        var rightBg = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        cols.AddChild(rightBg);
        var rightBox = new VBoxContainer();
        rightBg.AddChild(rightBox);

        _crumb = new Label { Text = "" };
        _crumb.AddThemeFontSizeOverride("font_size", 17);
        _crumb.AddThemeColorOverride("font_color", CSeal);
        rightBox.AddChild(_crumb);

        var sep = new HSeparator();
        rightBox.AddChild(sep);

        var bodyScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        rightBox.AddChild(bodyScroll);
        _body = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SelectionEnabled = true,
        };
        _body.AddThemeFontSizeOverride("normal_font_size", 16);
        _body.AddThemeColorOverride("default_color", CInk);
        bodyScroll.AddChild(_body);

        var hint = new Label
        {
            Text = "右键遗物 / ESC = 关闭　·　上方输入关键词搜索全书　·　「舆图」看五域势力与资源分布　·　搜索时 ←→ 逐条翻阅",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        hint.AddThemeFontSizeOverride("font_size", 13);
        hint.AddThemeColorOverride("font_color", CMute);
        hint.SetAnchorsPreset(LayoutPreset.BottomWide);
        hint.OffsetTop = -38; hint.OffsetBottom = -12;
        AddChild(hint);

        BuildVolumes();
        if (_book.Error is not null) ShowError(_book.Error);
        else if (_book.Volumes.Count > 0) SelectVolume(0);
    }

    private void ShowError(string msg)
    {
        _crumb.Text = "载入失败";
        _body.Text = "[color=#a02521]" + msg + "[/color]\n\n请确认 manual.json 已随模组 pck 一并打包。";
    }

    /// <summary>打开五域舆图（2026-12-21）：三栏目录与搜索栏暂时让位。</summary>
    private void OpenMap()
    {
        if (_mapView is not null && GodotObject.IsInstanceValid(_mapView)) return;
        try
        {
            if (_cols is not null) _cols.Visible = false;
            if (_searchBar is not null) _searchBar.Visible = false;
            _mapView = new GuManualMapView(CloseMap);
            _mapView.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(_mapView);
            GD.Print("[蛊界手册] 舆图已打开");
        }
        catch (Exception e) { GD.PrintErr("[蛊界手册] 舆图打开失败: " + e.Message); }
    }

    /// <summary>关掉舆图，回到目录。</summary>
    private void CloseMap()
    {
        try
        {
            if (_mapView is not null && GodotObject.IsInstanceValid(_mapView)) _mapView.QueueFree();
            _mapView = null;
            if (_cols is not null) _cols.Visible = true;
            if (_searchBar is not null) _searchBar.Visible = true;
        }
        catch (Exception e) { GD.PrintErr("[蛊界手册] 舆图关闭失败: " + e.Message); }
    }

    private void BuildVolumes()
    {
        // 道痕谱已拆成独立遗物（用户 2026-11-27），手册恢复为纯卷宗目录
        foreach (var v in _book.Volumes)
        {
            var b = new Button
            {
                Text = v.Title,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, 40),
            };
            b.AddThemeFontSizeOverride("font_size", 17);
            int idx = _book.Volumes.IndexOf(v);
            var captured = v;
            b.Pressed += () => SelectVolume(_book.Volumes.IndexOf(captured));
            b.TooltipText = captured.Sub + "（" + captured.Sections.Count + " 条）";
            _volList.AddChild(b);
        }
    }

    /// <summary>
    /// 道痕谱视图（2026-11-27）：在手册内展示 35 道道痕点数与倍率。
    /// 中栏列出各道；顶部搜索框在本卷内生效时按道名过滤。
    /// </summary>
    private void SelectDaoHenVolume()
    {
        _inDaoHen = true;
        _sec = -1;
        foreach (var c in _secList.GetChildren()) { c.QueueFree(); }

        var schools = GuDaoHen.Schools;
        string q = (_searchBox?.Text ?? "").Trim();
        int shown = 0;
        foreach (var s in schools)
        {
            if (q.Length > 0 && !s.Contains(q, StringComparison.Ordinal)
                && !GuDaoHen.Core(s).Contains(q, StringComparison.Ordinal)) continue;
            shown++;
            int n = GuDaoHen.Of(s);
            decimal mult = GuDaoHen.MultiplierFor(s);
            // ★R665：有流派但不产道痕的道，行尾直接标出来（魅道/情道随智道、飞行道只做标注）
            string mark = GuDaoHen.HasOwnDaoHen(s) ? "" : "　（无独立道痕）";
            var b = new Button
            {
                Text = s + "　" + n + "　×" + mult.ToString("0.##") + mark,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, 30),
            };
            b.AddThemeFontSizeOverride("font_size", 15);
            var captured = s;
            b.Pressed += () => ShowDaoDetail(captured);
            _secList.AddChild(b);
        }

        _crumb.Text = q.Length > 0
            ? "道痕谱　·　筛选「" + q + "」命中 " + shown + " 道"
            : "道痕谱　·　共 " + schools.Length + " 道";

        var sb = new System.Text.StringBuilder();
        sb.Append("[color=#a02521][b]道 痕 谱[/b][/color]\n");
        int total = GuDaoHen.Total, opened = 0;
        foreach (var s in schools) if (GuDaoHen.Of(s) > 0) opened++;
        sb.Append("[color=#6d6359]道痕总计 ").Append(total).Append("　已开 ").Append(opened)
          .Append(" / ").Append(schools.Length).Append(" 道[/color]\n\n");
        sb.Append("[color=#6d6359]规则：每 100 点该道道痕，使该道卡牌数值 +10%；满 1000 点即 ×2.0。[/color]\n\n");
        // ★R665：把「有流派无道痕」与几条共享/互斥关系写进谱面，避免玩家以为漏了道
        sb.Append("[color=#6d6359]流派说明：魅道、情道未完全脱离智道体系，境界与道痕并入智道结算；"
                + "飞行道流派成立但无独立道痕口径，仅作标注。以上三道在谱内保留行，不单独产道痕。"
                + "律道与禁道共享境界、不共享道痕（禁道脱离律道后自身不完整）；"
                + "冰道与雪道是唯一一对原生互不排斥的道痕，合称冰雪道；"
                + "生死道的生、死道痕互相排斥，有炸窍风险；阴阳道是唯一开创失败的完整流派，成果已被人道吞并。[/color]\n\n");

        // ── 流派境界（2026-11-29 用户需求：把设定表的境界 / 区间 / 修为 / 核心说明放进道痕谱）──
        // 判定口径＝最高单道道痕（GuLiuPai.Current 内部就是读 GuDaoHen.Max），与遗物悬停说明同源。
        try
        {
            var cur = GuLiuPai.Current();
            int top = GuDaoHen.Max;
            sb.Append("[color=#a02521][b]流派境界：").Append(cur.Name).Append("[/b][/color]")
              .Append("[color=#6d6359]（最高单道道痕 ").Append(top).Append("）[/color]\n");
            sb.Append("[color=#2a2320]道痕区间　").Append(cur.RangeText).Append("[/color]\n");
            sb.Append("[color=#2a2320]修为对应　").Append(cur.Realm).Append("[/color]\n");
            sb.Append("[color=#2a2320]核心能力　").Append(cur.Ability).Append("[/color]\n");
            sb.Append(cur.ReducePercent > 0
                ? "[color=#8a5a2b]境界效果：受到的攻击伤害永久减少 " + cur.ReducePercent + "%[/color]\n\n"
                : "[color=#6d6359]境界效果：尚未踏入流派（无减伤）[/color]\n\n");

            sb.Append("[color=#6d6359]── 八档对照（▶ 为当前）──[/color]\n");
            foreach (var t in GuLiuPai.Tiers)
            {
                bool hit = ReferenceEquals(t, cur);
                string line = t.Name + "　" + t.RangeText + "　减伤 " + t.ReducePercent + "%";
                sb.Append(hit
                    ? "[color=#a02521][b]▶ " + line + "[/b][/color]\n"
                    : "[color=#6d6359]　" + line + "[/color]\n");
            }
            sb.Append("[color=#8a5a2b]判定取最高单道道痕，非全部道痕之和。[/color]\n\n");
        }
        catch (Exception e) { sb.Append("[color=#6d6359]境界信息读取失败：").Append(e.Message).Append("[/color]\n\n"); }

        sb.Append("[color=#8a5a2b]点击中栏任一道可查看详情；顶部搜索框输入道名可筛选。[/color]\n");
        _body.Text = sb.ToString();
    }

    /// <summary>显示单个道的详情。</summary>
    private void ShowDaoDetail(string school)
    {
        int n = GuDaoHen.Of(school);
        decimal mult = GuDaoHen.MultiplierFor(school);
        var sb = new System.Text.StringBuilder();
        sb.Append("[color=#a02521][b]").Append(school).Append("道痕[/b][/color]\n\n");
        sb.Append("[color=#2a2320]当前点数：").Append(n).Append("[/color]\n");
        sb.Append("[color=#2a2320]数值倍率：×").Append(mult.ToString("0.##")).Append("[/color]\n\n");
        if (n < 100) sb.Append("[color=#6d6359]再 ").Append(100 - n).Append(" 点可获首档 +10%。[/color]");
        else
        {
            int toStep = 100 - (n % 100);
            sb.Append("[color=#6d6359]再 ").Append(toStep).Append(" 点 +10%。[/color]");
            if (n < 1000) sb.Append("　距 ×2.0 还差 ").Append(1000 - n).Append(" 点。");
        }
        _crumb.Text = "道痕谱　·　" + school;

        // 本道对应的卡牌清单（2026-11-29）：让「道痕谱↔卡面道属」互相印证
        sb.Append("\n[color=#a02521][b]本道卡牌[/b][/color]\n");
        if (!GuDaoHenCardLabel.CountsReady)
        {
            sb.Append("[color=#6d6359]统计中（开局建表完成后即可显示）[/color]\n");
        }
        else
        {
            var cards = GuDaoHenCardLabel.CardsOf(school);
            sb.Append("[color=#6d6359]共 ").Append(cards.Count).Append(" 张：[/color]\n");
            int show = Math.Min(cards.Count, 40);
            for (int i = 0; i < show; i++)
                sb.Append("[color=#2a2320]· ").Append(cards[i]).Append("[/color]\n");
            if (cards.Count > show)
                sb.Append("[color=#6d6359]…另有 ").Append(cards.Count - show).Append(" 张未列出[/color]\n");
            if (cards.Count == 0)
                sb.Append("[color=#6d6359]（当前卡池里没有判定为本道的卡）[/color]\n");
        }
        _body.Text = sb.ToString();
    }

    private void SelectVolume(int idx)
    {
        if (idx < 0 || idx >= _book.Volumes.Count) return;
        _inDaoHen = false;   // 离开道痕谱卷
        // 用户主动点卷宗 → 退出搜索模式，恢复普通目录浏览
        if (_searchMode)
        {
            _searchMode = false;
            _query = "";
            _hits.Clear();
            if (_searchBox is not null) _searchBox.Text = "";
        }
        _vol = idx;
        _sec = -1;
        var v = _book.Volumes[idx];

        foreach (var c in _secList.GetChildren()) { c.QueueFree(); }
        int i = 0;
        foreach (var s in v.Sections)
        {
            var b = new Button
            {
                Text = s.Title,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, 30),
            };
            b.AddThemeFontSizeOverride("font_size", 15);
            int captured = i++;
            b.Pressed += () => SelectSection(captured);
            _secList.AddChild(b);
        }

        _crumb.Text = v.Title + "　·　" + v.Sub;
        if (v.Sections.Count == 0)
        {
            _body.Text = "[color=#6d6359]本卷暂无条目。[/color]";
            return;
        }
        // 卷首简介
        var sb = new System.Text.StringBuilder();
        sb.Append("[color=#a02521][b]").Append(v.Title).Append("[/b][/color]\n");
        if (!string.IsNullOrEmpty(v.Sub)) sb.Append("[color=#6d6359]").Append(v.Sub).Append("[/color]\n");
        sb.Append("[color=#6d6359]共 ").Append(v.Sections.Count).Append(" 条，点击中栏条目阅读。[/color]\n\n");
        int shown = 0;
        foreach (var s in v.Sections)
        {
            if (shown++ >= 30) { sb.Append("[color=#6d6359]……（余 ").Append(v.Sections.Count - 30).Append(" 条请从左侧点选）[/color]"); break; }
            sb.Append("[color=#8a5a2b]· [/color][color=#2a2320]").Append(s.Title).Append("[/color]\n");
        }
        _body.Text = sb.ToString();
    }

    private void SelectSection(int idx)
    {
        var v = _book.Volumes[_vol];
        if (idx < 0 || idx >= v.Sections.Count) return;
        _sec = idx;
        var s = v.Sections[idx];
        var sb = new System.Text.StringBuilder();
        sb.Append("[color=#a02521][b]").Append(s.Title).Append("[/b][/color]\n");
        sb.Append("[color=#6d6359]").Append(v.Title).Append("　第 ").Append(idx + 1).Append(" 条 / 共 ").Append(v.Sections.Count).Append(" 条[/color]\n\n");
        foreach (var p in s.Paras)
        {
            string line = p.Replace("[", "[lb]");
            sb.Append("[color=#2a2320]").Append(line).Append("[/color]\n\n");
        }
        _body.Text = sb.ToString();
        _crumb.Text = v.Title + "　·　" + s.Title;
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo)
        {
            if (k.Keycode == Key.Escape)
            {
                // 舆图打开时 ESC 先退回目录，再按一次才关面板
                if (_mapView is not null && GodotObject.IsInstanceValid(_mapView)) { CloseMap(); GetViewport()?.SetInputAsHandled(); return; }
                Close(); GetViewport()?.SetInputAsHandled(); return;
            }
            // 舆图视图吃掉方向键（地图没有左右翻页语义）
            if (_mapView is not null && GodotObject.IsInstanceValid(_mapView)) return;
            // 搜索模式下 ←→ 在命中结果间前后跳转，更符合查找习惯
            if (_searchMode && _hits.Count > 0)
            {
                if (k.Keycode == Key.Right) { StepHit(1); GetViewport()?.SetInputAsHandled(); return; }
                if (k.Keycode == Key.Left) { StepHit(-1); GetViewport()?.SetInputAsHandled(); }
                return;
            }
            if (k.Keycode == Key.Left) { SelectVolume(Math.Max(0, _vol - 1)); GetViewport()?.SetInputAsHandled(); return; }
            if (k.Keycode == Key.Right) { SelectVolume(Math.Min(_book.Volumes.Count - 1, _vol + 1)); GetViewport()?.SetInputAsHandled(); }
        }
    }

    // ===== 搜索 =====

    /// <summary>在全部卷宗里查找关键词；标题命中优先，其次正文命中。</summary>
    private void RunSearch()
    {
        string q = (_searchBox?.Text ?? "").Trim();

        // 处于「道痕谱」卷时，搜索=按道名筛选该卷（用户 2026-11-27 要求）
        if (_inDaoHen)
        {
            if (q.Length == 0) { SelectDaoHenVolume(); return; }
            SelectDaoHenVolume();
            return;
        }

        _hits.Clear();
        if (q.Length == 0) { ExitSearch(); return; }

        _searchMode = true;
        _query = q;
        string needle = q.ToLowerInvariant();

        for (int vi = 0; vi < _book.Volumes.Count; vi++)
        {
            var v = _book.Volumes[vi];
            for (int si = 0; si < v.Sections.Count; si++)
            {
                var s = v.Sections[si];
                bool hit = s.Title.ToLowerInvariant().Contains(needle);
                if (!hit)
                {
                    foreach (var p in s.Paras)
                    {
                        if (p.ToLowerInvariant().Contains(needle)) { hit = true; break; }
                    }
                }
                if (hit) _hits.Add((vi, si));
            }
        }

        RenderHitList();
    }

    /// <summary>把命中项渲染到中栏，逐条可点跳转。</summary>
    private void RenderHitList()
    {
        foreach (var c in _secList.GetChildren()) { c.QueueFree(); }

        if (_hits.Count == 0)
        {
            _crumb.Text = "搜索：「" + _query + "」";
            _body.Text = "[color=#a02521][b]未找到匹配内容[/b][/color]\n\n"
                + "[color=#6d6359]换个更短的关键词试试，例如单个蛊名、人名或流派名。[/color]";
            return;
        }

        int shown = 0;
        foreach (var (vi, si) in _hits)
        {
            var v = _book.Volumes[vi];
            var s = v.Sections[si];
            if (shown++ >= 300) break;
            var b = new Button
            {
                Text = "【" + v.Title + "】" + s.Title,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, 30),
                TooltipText = Snippet(v, s),
            };
            b.AddThemeFontSizeOverride("font_size", 14);
            int cv = vi, cs = si;
            b.Pressed += () => JumpTo(cv, cs);
            _secList.AddChild(b);
        }

        _crumb.Text = "搜索：「" + _query + "」　命中 " + _hits.Count + " 条";
        var sb = new System.Text.StringBuilder();
        sb.Append("[color=#a02521][b]「").Append(Esc(_query)).Append("」[/b][/color]\n");
        sb.Append("[color=#6d6359]全书共命中 ").Append(_hits.Count).Append(" 条，点击中栏结果跳转；←→ 逐条前后翻阅。[/color]\n\n");
        int preview = 0;
        foreach (var (vi, si) in _hits)
        {
            if (preview++ >= 40) { sb.Append("[color=#6d6359]……（余 ").Append(_hits.Count - 40).Append(" 条见中栏）[/color]"); break; }
            var v = _book.Volumes[vi];
            var s = v.Sections[si];
            sb.Append("[color=#8a5a2b]· [/color][color=#6d6359]").Append(Esc(v.Title)).Append(" · [/color][color=#2a2320]").Append(Esc(s.Title)).Append("[/color]\n");
        }
        _body.Text = sb.ToString();
    }

    /// <summary>取命中处上下文片段，作为列表悬停提示。</summary>
    private static string Snippet(ManualBook.Volume v, ManualBook.Section s)
    {
        if (s.Paras.Count == 0) return v.Title;
        string p = s.Paras[0];
        return p.Length > 60 ? p.Substring(0, 60) + "…" : p;
    }

    /// <summary>跳转到指定条目，并在正文里高亮关键词。</summary>
    private void JumpTo(int vi, int si)
    {
        _vol = vi;
        _sec = si;
        var v = _book.Volumes[vi];
        var s = v.Sections[si];

        var sb = new System.Text.StringBuilder();
        sb.Append("[color=#a02521][b]").Append(Esc(s.Title)).Append("[/b][/color]\n");
        sb.Append("[color=#6d6359]").Append(Esc(v.Title)).Append("　第 ").Append(si + 1).Append(" 条 / 共 ").Append(v.Sections.Count).Append(" 条");
        if (_searchMode) sb.Append("　·　搜索「").Append(Esc(_query)).Append("」");
        sb.Append("[/color]\n\n");
        foreach (var p in s.Paras)
        {
            sb.Append(Highlight(p)).Append("\n\n");
        }
        _body.Text = sb.ToString();
        _crumb.Text = v.Title + "　·　" + s.Title;
    }

    /// <summary>在命中结果间前后移动。</summary>
    private void StepHit(int delta)
    {
        if (_hits.Count == 0) return;
        int cur = _hits.FindIndex(h => h.V == _vol && h.S == _sec);
        int next = cur < 0 ? 0 : (cur + delta + _hits.Count) % _hits.Count;
        var (vi, si) = _hits[next];
        JumpTo(vi, si);
    }

    /// <summary>退出搜索，回到普通目录浏览。</summary>
    private void ExitSearch()
    {
        _searchMode = false;
        _query = "";
        _hits.Clear();
        if (_searchBox is not null) _searchBox.Text = "";
        SelectVolume(Math.Clamp(_vol, 0, Math.Max(0, _book.Volumes.Count - 1)));
    }

    /// <summary>BBCode 转义：避免正文里的方括号被当成标签。</summary>
    private static string Esc(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace("[", "[lb]");
    }

    /// <summary>搜索模式下把关键词标红（正文按行拼接后统一处理）。</summary>
    private string Highlight(string text)
    {
        if (string.IsNullOrEmpty(_query) || string.IsNullOrEmpty(text)) return Esc(text);
        string e = Esc(text);
        string q = Esc(_query);
        try { return e.Replace(q, "[color=#c00000][b]" + q + "[/b][/color]"); }
        catch { return e; }
    }
}