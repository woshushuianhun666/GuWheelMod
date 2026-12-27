// 五域舆图（2026-12-21 用户需求：把「五域势力与资源分布图」并进蛊界手册）。
//   · 手册顶部点「舆图」→ 全屏地图视图：底图 + 势力点 + 资源点，可缩放拖动
//   · 数据来自 res://GuWheelMod/manual/territory.json（由 index.html 的 DEFAULT_FACTIONS / DEFAULT_RESOURCES 抽成）
//   · 坐标口径＝原图 SVG viewBox 0..2010，底图由同一份 SVG 无头渲染成 2010×2010，二者原点与比例一致
// ⚠ 底图存为 .bin（原始 png 字节）而不是 .png：避免走 Godot 导入管线生成 .ctex，
//   pck 里放裸字节，这里用 FileAccess + Image.LoadPngFromBuffer 解出来。
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>舆图数据（territory.json）。</summary>
internal sealed class TerritoryData
{
    internal sealed class Item
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Region { get; set; } = "";
        public string Path { get; set; } = "";
        public string Desc { get; set; } = "";
        public string Note { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Size { get; set; } = "";
        public string Type { get; set; } = "";
        public string Alias { get; set; } = "";
        public string Stage { get; set; } = "";
        public string Factions { get; set; } = "";
        public int Level { get; set; }
        public int Mentions { get; set; }
        public float X100 { get; set; }
        public float Y100 { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
    }

    internal readonly List<Item> Factions = new();
    internal readonly List<Item> Resources = new();
    internal readonly List<Item> Places = new();
    internal float ViewBox { get; private set; } = 2010f;
    internal string? Error { get; private set; }

    private static TerritoryData? _inst;
    internal static TerritoryData Instance => _inst ??= new TerritoryData();

    private sealed class RootDto
    {
        public float ViewBox { get; set; } = 2010f;
        public List<Item>? Factions { get; set; }
        public List<Item>? Resources { get; set; }
    }

    internal void EnsureLoaded()
    {
        if (Factions.Count > 0 || Error is not null) return;
        try
        {
            const string path = "res://GuWheelMod/manual/territory.json";
            if (!FileAccess.FileExists(path)) { Error = "舆图数据缺失：" + path; return; }
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (f is null) { Error = "舆图数据无法打开"; return; }
            var dto = JsonSerializer.Deserialize<RootDto>(f.GetAsText(),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (dto is null) { Error = "舆图数据格式异常"; return; }
            ViewBox = dto.ViewBox <= 0 ? 2010f : dto.ViewBox;
            if (dto.Factions is not null) Factions.AddRange(dto.Factions);
            if (dto.Resources is not null) Resources.AddRange(dto.Resources);
            LoadPlaces();
            if (Factions.Count == 0 && Resources.Count == 0) Error = "舆图无内容";
        }
        catch (Exception e) { Error = "舆图载入失败：" + e.Message; }
    }

    /// <summary>蛊界永生的 301 个地点（坐标口径 0–100，已按 viewBox 换算到 0–2010）。</summary>
    private void LoadPlaces()
    {
        try
        {
            const string path = "res://GuWheelMod/manual/places_ext.json";
            if (!FileAccess.FileExists(path)) return;      // 缺文件不影响原舆图
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var dto = JsonSerializer.Deserialize<PlacesDto>(f.GetAsText(),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (dto?.Items is not null) Places.AddRange(dto.Items);
        }
        catch { /* 扩展层坏了不影响主图 */ }
    }

    private sealed class PlacesDto
    {
        public float ViewBox { get; set; } = 2010f;
        public List<Item>? Items { get; set; }
    }
}

/// <summary>五域舆图面板：底图 + 点位 + 右侧详情。</summary>
public sealed partial class GuManualMapView : Control
{
    private static readonly Color CInk = new(0.16f, 0.13f, 0.11f);
    private static readonly Color CPaper = new(0.93f, 0.90f, 0.84f);
    private static readonly Color CSeal = new(0.65f, 0.15f, 0.13f);
    private static readonly Color CGold = new(0.85f, 0.72f, 0.38f);
    private static readonly Color CMute = new(0.42f, 0.38f, 0.33f);
    private static readonly Color CJade = new(0.20f, 0.42f, 0.34f);

    private const string MapPath = "res://GuWheelMod/manual/wuyu_map.bin";
    private static readonly string[] RegionNames = { "中洲", "北原", "南疆", "西漠", "东海" };

    private readonly TerritoryData _data;
    private readonly Action _onBack;
    private readonly List<(Button Btn, TerritoryData.Item Item)> _dots = new();

    private Control _stage = null!;
    private Control _mapBox = null!;
    private TextureRect _texture = null!;
    private RichTextLabel _detail = null!;
    private Label _crumb = null!;

    private Vector2 _offset;
    private float _zoom = 0.4f;
    private bool _dragging;
    private string _region = "全部";
    private bool _showFactions = true;
    private bool _showResources = true;
    private bool _showPlaces;

    public GuManualMapView(Action onBack)
    {
        _data = TerritoryData.Instance;
        _onBack = onBack;

        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var bg = new ColorRect { Color = CPaper, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        _data.EnsureLoaded();
        BuildHead();
        BuildStage();
        BuildDetail();

        if (_data.Error is not null)
        {
            _detail.Text = "[color=#a02521][b]" + _data.Error + "[/b][/color]\n\n"
                + "[color=#6d6359]请确认 territory.json 与 wuyu_map.bin 已随 pck 打包。[/color]";
            return;
        }
        LoadTexture();
        RebuildDots();
        ShowWelcome();
    }

    public override void _Ready() => FitToStage();

    // ── 顶部题签与筛选条 ──
    private void BuildHead()
    {
        var head = new ColorRect { Color = CSeal, MouseFilter = MouseFilterEnum.Ignore };
        head.SetAnchorsPreset(LayoutPreset.TopWide);
        head.OffsetBottom = 92;
        AddChild(head);

        var title = new Label { Text = "五 域 舆 图", MouseFilter = MouseFilterEnum.Ignore };
        title.AddThemeFontSizeOverride("font_size", 26);
        title.AddThemeColorOverride("font_color", new Color(0.97f, 0.94f, 0.86f));
        title.SetAnchorsPreset(LayoutPreset.TopLeft);
        title.OffsetLeft = 18; title.OffsetTop = 8; title.OffsetRight = 280; title.OffsetBottom = 44;
        AddChild(title);

        var sub = new Label
        {
            Text = "势力 " + _data.Factions.Count + " 家　资源 " + _data.Resources.Count + " 处",
            MouseFilter = MouseFilterEnum.Ignore,
        };
        sub.AddThemeFontSizeOverride("font_size", 13);
        sub.AddThemeColorOverride("font_color", new Color(0.95f, 0.86f, 0.72f));
        sub.SetAnchorsPreset(LayoutPreset.TopLeft);
        sub.OffsetLeft = 300; sub.OffsetTop = 14; sub.OffsetRight = 520; sub.OffsetBottom = 44;
        AddChild(sub);

        var back = new Button { Text = "← 返回书阁" };
        back.AddThemeFontSizeOverride("font_size", 15);
        back.SetAnchorsPreset(LayoutPreset.TopRight);
        back.OffsetLeft = -168; back.OffsetRight = -14;
        back.OffsetTop = 12; back.OffsetBottom = 46;
        back.Pressed += () => _onBack();
        AddChild(back);

        var bar = new HBoxContainer();
        bar.SetAnchorsPreset(LayoutPreset.TopWide);
        bar.OffsetTop = 96; bar.OffsetBottom = 130;
        bar.OffsetLeft = 14; bar.OffsetRight = -14;
        bar.AddThemeConstantOverride("separation", 6);
        AddChild(bar);

        bar.AddChild(MakePill("全部", () => SetRegion("全部")));
        foreach (var r in RegionNames)
        {
            string name = r;
            bar.AddChild(MakePill(name, () => SetRegion(name)));
        }
        bar.AddChild(new Control { CustomMinimumSize = new Vector2(14, 0) });
        bar.AddChild(MakePill("势力开关", () => { _showFactions = !_showFactions; RebuildDots(); }));
        bar.AddChild(MakePill("资源开关", () => { _showResources = !_showResources; RebuildDots(); }));
        var placePill = MakePill(PlacePillText(), () =>
        {
            _showPlaces = !_showPlaces;
            _showFactions = !_showPlaces;
            _showResources = !_showPlaces;
            RebuildDots();
        });
        bar.AddChild(placePill);
        bar.AddChild(MakePill("放大 +", () => ZoomAt(_stage.Size * 0.5f, 1.25f)));
        bar.AddChild(MakePill("缩小 −", () => ZoomAt(_stage.Size * 0.5f, 0.8f)));
        bar.AddChild(MakePill("复位", FitToStage));

        _crumb = new Label { Text = "当前： 全部" };
        _crumb.AddThemeFontSizeOverride("font_size", 14);
        _crumb.AddThemeColorOverride("font_color", new Color(0.95f, 0.86f, 0.72f));
        _crumb.SetAnchorsPreset(LayoutPreset.TopLeft);
        _crumb.OffsetLeft = 520; _crumb.OffsetTop = 14; _crumb.OffsetRight = 900; _crumb.OffsetBottom = 44;
        AddChild(_crumb);
    }

    private Button MakePill(string text, Action onClick)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(0, 30) };
        b.AddThemeFontSizeOverride("font_size", 14);
        b.Pressed += onClick;
        return b;
    }

    private void BuildStage()
    {
        _stage = new Control { ClipContents = true, MouseFilter = MouseFilterEnum.Stop };
        _stage.SetAnchorsPreset(LayoutPreset.FullRect);
        _stage.OffsetTop = 136; _stage.OffsetLeft = 14; _stage.OffsetRight = -338; _stage.OffsetBottom = -14;
        AddChild(_stage);

        var paper = new ColorRect
        {
            Color = new Color(0.98f, 0.97f, 0.94f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        paper.SetAnchorsPreset(LayoutPreset.FullRect);
        _stage.AddChild(paper);

        _mapBox = new Control { MouseFilter = MouseFilterEnum.Pass };
        _stage.AddChild(_mapBox);

        _texture = new TextureRect
        {
            MouseFilter = MouseFilterEnum.Ignore,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        };
        _mapBox.AddChild(_texture);

        _stage.GuiInput += OnStageInput;
    }

    private void BuildDetail()
    {
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(LayoutPreset.FullRect);
        panel.OffsetTop = 136; panel.OffsetLeft = -322; panel.OffsetRight = -14; panel.OffsetBottom = -14;
        AddChild(panel);

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        _detail = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            SelectionEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _detail.AddThemeFontSizeOverride("normal_font_size", 15);
        _detail.AddThemeColorOverride("default_color", CInk);
        scroll.AddChild(_detail);
    }

    private void ShowWelcome()
    {
        _detail.Text = "[color=#a02521][b]舆图用法[/b][/color]\n\n"
            + "[color=#2a2320]· 朱点为势力，墨绿点为资源点；点一下看详情。[/color]\n"
            + "[color=#2a2320]· 按住左键拖动地图，滚轮或「放大 / 缩小」缩放。[/color]\n"
            + "[color=#2a2320]· 上方按域筛选，也可单独开关势力或资源层。[/color]\n\n"
            + "[color=#6d6359]点位坐标取自原图 SVG 的 viewBox（0–2010），底图由同一份 SVG "
            + "无头渲染，二者严格对齐。[/color]\n\n"
            + "[color=#6d6359]文字资料见左侧「五域疆域」卷：各域超级势力、势力名录、资源点、五域佳话。[/color]";
    }

    private void LoadTexture()
    {
        try
        {
            byte[] bytes = FileAccess.GetFileAsBytes(MapPath);
            if (bytes is null || bytes.Length == 0)
            {
                _detail.Text = "[color=#a02521]底图缺失：" + MapPath + "[/color]";
                return;
            }
            var img = new Image();
            var err = img.LoadPngFromBuffer(bytes);
            if (err != Error.Ok)
            {
                _detail.Text = "[color=#a02521]底图解压失败：" + err + "[/color]";
                return;
            }
            _texture.Texture = ImageTexture.CreateFromImage(img);
        }
        catch (Exception e) { _detail.Text = "[color=#a02521]底图读取异常：" + e.Message + "[/color]"; }
    }

    private void FitToStage()
    {
        var size = _stage.Size;
        if (size.X <= 8 || size.Y <= 8) size = new Vector2(1000, 900);
        _zoom = Math.Min(size.X - 8, size.Y - 8) / _data.ViewBox;
        float side = _data.ViewBox * _zoom;
        _offset = new Vector2((size.X - side) * 0.5f, (size.Y - side) * 0.5f);
        ApplyTransform();
    }

    private void ApplyTransform()
    {
        float side = _data.ViewBox * _zoom;
        _mapBox.Position = _offset;
        _mapBox.Size = new Vector2(side, side);
        _texture.Position = Vector2.Zero;
        _texture.Size = new Vector2(side, side);
        foreach (var (btn, item) in _dots)
        {
            if (!GodotObject.IsInstanceValid(btn)) continue;
            btn.Position = new Vector2(item.X / _data.ViewBox * side - 6, item.Y / _data.ViewBox * side - 6);
        }
    }

    private void ZoomAt(Vector2 pivot, float factor)
    {
        float before = _zoom;
        float next = Math.Clamp(_zoom * factor, 0.12f, 4.0f);
        if (Math.Abs(next - before) < 0.0001f) return;
        var pivotInMap = (pivot - _offset) / before;
        _zoom = next;
        _offset = pivot - pivotInMap * next;
        ApplyTransform();
    }

    private void OnStageInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed) { ZoomAt(mb.Position, 1.15f); AcceptEvent(); }
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed) { ZoomAt(mb.Position, 1f / 1.15f); AcceptEvent(); }
            else if (mb.ButtonIndex == MouseButton.Left) _dragging = mb.Pressed;
        }
        else if (e is InputEventMouseMotion mm && _dragging)
        {
            _offset += mm.Relative;
            ApplyTransform();
        }
    }

    private void SetRegion(string region)
    {
        _region = region;
        if (_crumb is not null) _crumb.Text = "当前： " + region;
        RebuildDots();
    }

    private string PlacePillText() => "地点层 " + _data.Places.Count;

    private void RebuildDots()
    {
        foreach (var (btn, _) in _dots) { if (GodotObject.IsInstanceValid(btn)) btn.QueueFree(); }
        _dots.Clear();
        if (_texture.Texture is null) return;

        if (_showFactions)
            foreach (var f in _data.Factions)
                if (_region == "全部" || f.Region == _region) AddDot(f, 0);
        if (_showResources)
            foreach (var r in _data.Resources)
                if (_region == "全部" || r.Region == _region) AddDot(r, 1);
        if (_showPlaces)
            foreach (var p in _data.Places)
                if (_region == "全部" || p.Region == _region) AddDot(p, 2);

        ApplyTransform();
    }

    private void AddDot(TerritoryData.Item item, int kind)
    {
        bool place = kind == 2;
        float size = place ? 9f : 12f;
        var bg = kind switch { 0 => CSeal, 1 => CJade, _ => PlaceColor(item.Region) };
        var sb = new StyleBoxFlat
        {
            BgColor = bg,
            CornerRadiusTopLeft = place ? 2 : 6, CornerRadiusTopRight = place ? 2 : 6,
            CornerRadiusBottomLeft = place ? 2 : 6, CornerRadiusBottomRight = place ? 2 : 6,
            BorderWidthTop = 1, BorderWidthBottom = 1, BorderWidthLeft = 1, BorderWidthRight = 1,
            BorderColor = place ? new Color(0.99f, 0.95f, 0.86f) : (kind == 0 ? new Color(1f, 0.92f, 0.78f) : CGold),
        };
        var b = new Button
        {
            Size = new Vector2(size, size),
            CustomMinimumSize = new Vector2(size, size),
            FocusMode = FocusModeEnum.None,
            TooltipText = item.Name + (string.IsNullOrEmpty(item.Region) ? "" : "（" + item.Region + "）"),
        };
        foreach (var st in new[] { "normal", "hover", "pressed", "focus" })
            b.AddThemeStyleboxOverride(st, sb);
        var captured = item;
        int k = kind;
        b.Pressed += () => ShowItem(captured, k);
        _mapBox.AddChild(b);
        _dots.Add((b, item));
    }

    private static Color PlaceColor(string region) => region switch
    {
        "南疆" => new Color(0.62f, 0.20f, 0.16f),
        "北原" => new Color(0.18f, 0.36f, 0.55f),
        "中洲" => new Color(0.42f, 0.24f, 0.48f),
        "东海" => new Color(0.13f, 0.45f, 0.42f),
        "西漠" => new Color(0.66f, 0.48f, 0.17f),
        "天界" => new Color(0.72f, 0.62f, 0.26f),
        _ => new Color(0.35f, 0.33f, 0.30f),
    };

    private void ShowItem(TerritoryData.Item item, int kind)
    {
        bool isFaction = kind == 0, isPlace = kind == 2;
        var sb = new System.Text.StringBuilder();
        sb.Append("[color=#a02521][b]").Append(Esc(item.Name)).Append("[/b][/color]\n\n");
        sb.Append("[color=#6d6359]")
          .Append(isPlace ? "地点" : (isFaction ? "势力" : "资源点")).Append("　·　")
          .Append(Esc(item.Region)).Append("[/color]\n");
        if (!string.IsNullOrEmpty(item.Path))
            sb.Append("[color=#2a2320]流派：").Append(Esc(item.Path)).Append("[/color]\n");
        if (!string.IsNullOrEmpty(item.Kind))
            sb.Append("[color=#2a2320]类型：").Append(Esc(KindName(item.Kind))).Append("[/color]\n");

        if (isPlace)
        {
            if (!string.IsNullOrEmpty(item.Type))
                sb.Append("[color=#2a2320]地点类型：").Append(Esc(item.Type)).Append("[/color]\n");
            if (item.Level > 0)
                sb.Append("[color=#2a2320]层级：第 ").Append(item.Level).Append(" 层[/color]\n");
            if (!string.IsNullOrEmpty(item.Stage))
                sb.Append("[color=#2a2320]阶段：").Append(Esc(item.Stage)).Append("[/color]\n");
            if (!string.IsNullOrEmpty(item.Factions))
                sb.Append("[color=#2a2320]势力：").Append(Esc(item.Factions)).Append("[/color]\n");
            if (item.Mentions > 0)
                sb.Append("[color=#6d6359]原著提及 ").Append(item.Mentions).Append(" 次[/color]\n");
        }

        string body = !string.IsNullOrEmpty(item.Desc) ? item.Desc : item.Note;
        if (!string.IsNullOrEmpty(body))
            sb.Append("\n[color=#2a2320]").Append(Esc(body)).Append("[/color]\n");

        if (isPlace)
            sb.Append("\n[color=#6d6359]蛊界永生坐标 ").Append((int)item.X100).Append(" , ").Append((int)item.Y100)
              .Append("　·　按域归位（同域内保留相对位置，非原著精确地理）[/color]\n");
        else
            sb.Append("\n[color=#6d6359]图位 ").Append((int)item.X).Append(" , ").Append((int)item.Y)
              .Append("（viewBox 2010）[/color]\n");
        _detail.Text = sb.ToString();
    }

    private static string KindName(string kind) => kind switch
    {
        "terrain" => "地形",
        "forest" => "森林",
        "water" => "水脉",
        "mountain" => "山脉",
        "city" => "城镇",
        "ruin" => "遗迹",
        "special" => "奇观",
        _ => kind,
    };

    private static string Esc(string s) => string.IsNullOrEmpty(s) ? "" : s.Replace("[", "[lb]");
}
