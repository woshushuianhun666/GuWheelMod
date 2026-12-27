// 王者荣耀装备系统 · 局内可视化入口（第 289 轮，2026-12-17）
//
// ── 为什么加这一层（诊断依据）──
//   1) 日志里「B 键节点已挂到 /root」「商店可用：按 B 开关」都打了，却 **0 条「B 键按下」**
//      → 商店一次都没打开过：玩家不知道有这东西，且 _Input 会被上游 SetInputAsHandled 吃掉。
//   2) HOK_EQUIP_POWER 的 title/icon 都缺（pck 里的 powers.json 没有这几个键、
//      power_atlas 没有 hok_equip_power）→ 光靠 Power 图标永远「见不到」。
//
// ── 做法（刻意不碰 300MB pck）──
//   自带一个 CanvasLayer HUD：顶部居中一条「【装备 B】按钮 + 金币 + 6 格装备栏」。
//   图标走 HokIcons（dll 旁 Art\Items\*.png 磁盘直读，改图免重打包），
//   名称取 EquipCatalog 里的中文名（在代码里，不依赖 localization）。
//   另外尝试把一枚「装备」按钮塞进原生顶栏的金币容器（NTopBarGold 是 HBoxContainer），
//   塞不进去也不影响 —— HUD 自己那条永远是主入口。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using GuZhenRenWujiGuzhenrenChar.Hok.Core;
using GuZhenRenWujiGuzhenrenChar.Hok.Data;

namespace GuZhenRenWujiGuzhenrenChar.Hok.UI;

/// <summary>常驻 HUD：装备按钮 + 6 格装备栏 + 金币读数。Ensure() 幂等。</summary>
public partial class HokHudBar : CanvasLayer
{
    private const int SlotPx = 46;

    private static HokHudBar? _inst;
    private static bool _topBarTried;

    private Button? _openBtn;
    private Button? _foldBtn;
    private PanelContainer? _panel;
    private Button? _showBtn;
    private Control? _foldBody;
    private Label? _moreLabel;
    private Label? _goldLabel;
    private static bool _collapsed;
    /// <summary>★R316（用户：「这个装备 B 这个框弄成可以的可隐藏的」）：整条栏被玩家手动隐藏，只留右侧一枚小圆钮。</summary>
    private static bool _userHidden;
    // ★R316：位置也可拖、可记住（user://hok_hud_ui.json）
    private static Vector2? _savedPos;
    private bool _dragging;
    private Vector2 _dragOffset;
    private const string UiPath = "user://hok_hud_ui.json";
    private readonly List<Panel> _slotPanels = new();
    private readonly List<TextureRect> _slotIcons = new();
    private HBoxContainer? _activeRow;
    private readonly List<Button> _activeBtns = new();
    private readonly List<string> _activeIds = new();
    private string _activeSig = "";
    private Label? _hintLabel;
    private double _acc;
    private bool _subscribed;

    /// <summary>幂等挂载。任何异常都只打日志，不影响战斗。</summary>
    public static void Ensure()
    {
        try
        {
            if (_inst is not null && GodotObject.IsInstanceValid(_inst)) return;
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root is null) return;
            var node = new HokHudBar { Name = "GuHokHudBar", Layer = 90 };
            tree.Root.AddChild(node, forceReadableName: false, Node.InternalMode.Disabled);
            _inst = node;
            HokLog.Info("装备 HUD 已挂到 /root（GuHokHudBar）：顶部【装备 B】按钮 + 6 格装备栏（图标读 Art\\Items）");
        }
        catch (Exception e)
        {
            HokLog.Warn("装备 HUD 挂载失败（不影响战斗）：" + e.Message);
        }
    }

    public override void _Ready()
    {
        try
        {
            LoadUi();
            Build();
            if (!_subscribed)
            {
                HokEquipEngine.Instance.Changed += Refresh;
                _subscribed = true;
            }
            Refresh();
        }
        catch (Exception e) { HokLog.Warn("装备 HUD 构建失败：" + e.Message); }
    }

    public override void _ExitTree()
    {
        if (_subscribed)
        {
            try { HokEquipEngine.Instance.Changed -= Refresh; } catch { }
            _subscribed = false;
        }
        if (ReferenceEquals(_inst, this)) _inst = null;
    }

    public override void _Process(double delta)
    {
        _acc += delta;
        if (_acc < 0.5) return;
        _acc = 0;
        try
        {
            // 只有「战斗中 + 商店没开 + 系统没被关」才显示：主菜单/地图上不再留一条金币横条
            // ★R313：InCombat 已改成问引擎真值（IsInProgress），换层/回主菜单不会再卡在 true
            bool live = HokApi.InCombat && !HokShopState.IsOpen && HokEquipConfig.SystemOn;
            Visible = live;
            // ★R316：玩家按 ✕ 后整条收进右侧小圆钮，不再由 _Process 强行拉回来
            if (_panel is not null && GodotObject.IsInstanceValid(_panel)) _panel.Visible = !_userHidden;
            if (_showBtn is not null && GodotObject.IsInstanceValid(_showBtn)) _showBtn.Visible = _userHidden;
            if (_foldBody is not null && GodotObject.IsInstanceValid(_foldBody))
                _foldBody.Visible = !_collapsed;
            if (_foldBtn is not null && GodotObject.IsInstanceValid(_foldBtn))
                _foldBtn.Text = _collapsed ? "▸" : "▾";
            RefreshGold();
            RefreshActive();
            TryMountTopBarButton();
        }
        catch { }
    }

    // ───────────── 构建 ─────────────

    private void Build()
    {
        var panel = new PanelContainer { Name = "HokHudPanel" };
        var sb = new StyleBoxFlat
        {
            BgColor = new Color(0.06f, 0.05f, 0.08f, 0.86f),
            BorderColor = new Color(0.85f, 0.68f, 0.28f, 0.9f),
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8,
            CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
            ContentMarginLeft = 8, ContentMarginRight = 8,
            ContentMarginTop = 5, ContentMarginBottom = 5,
        };
        sb.SetBorderWidthAll(1);
        panel.AddThemeStyleboxOverride("panel", sb);
        panel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        panel.GrowHorizontal = Control.GrowDirection.Both;
        panel.GrowVertical = Control.GrowDirection.End;
        panel.OffsetTop = 46;
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        AddChild(panel);
        _panel = panel;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        panel.AddChild(box);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        box.AddChild(row);

        // ★R316：拖手（用户：「弄成可以移动的可隐藏的」）——按住这个「⠿」整条栏跟着走，松手落位并记住
        var grip = new Label
        {
            Text = "⠿",
            TooltipText = "按住拖动这条装备栏（位置会记住）",
            CustomMinimumSize = new Vector2(16, SlotPx),
            VerticalAlignment = VerticalAlignment.Center,
        };
        grip.AddThemeFontSizeOverride("font_size", 15);
        grip.AddThemeColorOverride("font_color", new Color(0.85f, 0.72f, 0.45f, 0.9f));
        grip.MouseFilter = Control.MouseFilterEnum.Stop;
        grip.MouseDefaultCursorShape = Control.CursorShape.Move;
        AttachDrag(grip);
        row.AddChild(grip);

        _openBtn = new Button
        {
            Text = "装备 B",
            TooltipText = "打开装备商店（战斗内也能开，点格子卖出，可合成大件）",
            CustomMinimumSize = new Vector2(88, SlotPx),
        };
        _openBtn.AddThemeFontSizeOverride("font_size", 16);
        _openBtn.Pressed += OpenShop;
        row.AddChild(_openBtn);

        // ★R316：整条栏隐藏（连标题条一起收）——只留右侧一枚小圆钮，点它再回来。
        var hideBtn = new Button
        {
            Text = "✕",
            TooltipText = "把整条装备栏藏起来（右边留一枚小钮，点它恢复）",
            CustomMinimumSize = new Vector2(28, SlotPx),
        };
        hideBtn.AddThemeFontSizeOverride("font_size", 14);
        hideBtn.AddThemeColorOverride("font_color", new Color(0.9f, 0.6f, 0.6f));
        hideBtn.Pressed += () => SetUserHidden(true);
        row.AddChild(hideBtn);

        // 折叠开关：把金币/装备格/主动键整块收起来，只留「装备 B」这一个按钮（不挡牌桌）
        _foldBtn = new Button
        {
            Text = _collapsed ? "▸" : "▾",
            TooltipText = "折叠 / 展开这条装备栏",
            CustomMinimumSize = new Vector2(30, SlotPx),
        };
        _foldBtn.AddThemeFontSizeOverride("font_size", 16);
        _foldBtn.Pressed += () =>
        {
            _collapsed = !_collapsed;
            _foldBtn.Text = _collapsed ? "▸" : "▾";
            if (_foldBody is not null && GodotObject.IsInstanceValid(_foldBody)) _foldBody.Visible = !_collapsed;
            SaveUi();
        };
        row.AddChild(_foldBtn);

        _foldBody = new VBoxContainer();
        _foldBody.AddThemeConstantOverride("separation", 4);
        box.AddChild(_foldBody);

        var foldRow = new HBoxContainer();
        foldRow.AddThemeConstantOverride("separation", 6);
        _foldBody.AddChild(foldRow);

        _goldLabel = new Label { Text = "金币 0" };
        _goldLabel.AddThemeFontSizeOverride("font_size", 15);
        _goldLabel.AddThemeColorOverride("font_color", new Color(1f, 0.84f, 0.36f));
        _goldLabel.VerticalAlignment = VerticalAlignment.Center;
        foldRow.AddChild(_goldLabel);

        _moreLabel = new Label { Text = "" };
        _moreLabel.AddThemeFontSizeOverride("font_size", 13);
        _moreLabel.AddThemeColorOverride("font_color", new Color(0.78f, 0.78f, 0.84f));
        _moreLabel.VerticalAlignment = VerticalAlignment.Center;

        for (int i = 0; i < HokEquipEngine.SlotCount; i++)
        {
            var slot = new Panel { CustomMinimumSize = new Vector2(SlotPx, SlotPx) };
            var ssb = new StyleBoxFlat
            {
                BgColor = new Color(0.12f, 0.11f, 0.15f, 0.95f),
                BorderColor = new Color(0.45f, 0.4f, 0.55f, 0.85f),
                CornerRadiusTopLeft = 5, CornerRadiusTopRight = 5,
                CornerRadiusBottomLeft = 5, CornerRadiusBottomRight = 5,
            };
            ssb.SetBorderWidthAll(1);
            slot.AddThemeStyleboxOverride("panel", ssb);
            slot.MouseFilter = Control.MouseFilterEnum.Stop;

            var icon = new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            icon.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            icon.OffsetLeft = 2; icon.OffsetTop = 2; icon.OffsetRight = -2; icon.OffsetBottom = -2;
            slot.AddChild(icon);

            var idx = i;
            slot.GuiInput += ev =>
            {
                if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
                {
                    var list = HokEquipEngine.Instance.Equipped;
                    if (idx < list.Count) ShowSlotTip(list[idx]);
                    else OpenShop();
                }
            };

            row.AddChild(slot);
            _slotPanels.Add(slot);
            _slotIcons.Add(icon);
        }
        foldRow.AddChild(_moreLabel);

        // ── 主动装备按钮行（辉月·金身这一类，只在装备了主动件时才出现）──
        _activeRow = new HBoxContainer { Name = "HokActiveRow" };
        _activeRow.AddThemeConstantOverride("separation", 4);
        _foldBody.AddChild(_activeRow);

        _hintLabel = new Label { Text = "", Visible = false };
        _hintLabel.AddThemeFontSizeOverride("font_size", 13);
        _hintLabel.AddThemeColorOverride("font_color", new Color(1f, 0.78f, 0.4f));
        _foldBody.AddChild(_hintLabel);

        // ── 右侧小圆钮：整条栏被藏起来后，只剩它在，点一下恢复 ──
        var show = new Button
        {
            Text = "装",
            TooltipText = "装备栏已隐藏，点这里恢复（商店仍可按 B 打开）",
            CustomMinimumSize = new Vector2(34, 34),
            Visible = false,
        };
        show.AddThemeFontSizeOverride("font_size", 15);
        show.SetAnchorsPreset(Control.LayoutPreset.CenterRight);
        show.OffsetLeft = -52; show.OffsetRight = -18;
        show.OffsetTop = -35; show.OffsetBottom = -1;
        var ssbShow = new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.07f, 0.10f, 0.88f),
            BorderColor = new Color(0.85f, 0.68f, 0.28f, 0.95f),
            CornerRadiusTopLeft = 17, CornerRadiusTopRight = 17,
            CornerRadiusBottomLeft = 17, CornerRadiusBottomRight = 17,
        };
        ssbShow.SetBorderWidthAll(1);
        foreach (var st in new[] { "normal", "hover", "pressed", "focus" })
            show.AddThemeStyleboxOverride(st, ssbShow);
        show.AddThemeColorOverride("font_color", new Color(1f, 0.86f, 0.42f));
        show.Pressed += () => SetUserHidden(false);
        AddChild(show);
        _showBtn = show;

        ApplySavedPos();
        _foldBody.Visible = !_collapsed;
        _panel.Visible = !_userHidden;
        _showBtn.Visible = _userHidden;
    }

    // ───────────── 拖动 / 隐藏 / 位置记忆（R316）─────────────

    /// <summary>给某个控件装上「按住拖整条栏」：按下开始、移动跟手、松手落位并存盘。</summary>
    private void AttachDrag(Control handle)
    {
        handle.GuiInput += ev =>
        {
            try
            {
                if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
                {
                    _dragging = mb.Pressed;
                    _dragOffset = mb.Position;                 // 相对被按住的控件
                    if (!mb.Pressed) SaveUi();
                    handle.AcceptEvent();
                }
                else if (ev is InputEventMouseMotion mm && _dragging && _panel is not null)
                    DragTo(mm.GlobalPosition - _dragOffset);   // GlobalPosition 是视口坐标，CanvasLayer 无变换
            }
            catch { }
        };
    }

    private void DragTo(Vector2 topLeft)
    {
        if (_panel is null || !GodotObject.IsInstanceValid(_panel)) return;
        // 一旦手动拖过，就从「顶部居中」切到绝对定位，之后不再被 preset 拽回去
        if (_panel.AnchorLeft != 0f || _panel.AnchorTop != 0f)
            _panel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);

        var vp = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
        var sz = _panel.Size;
        if (sz.X <= 1f || sz.Y <= 1f) sz = new Vector2(260, 120);
        topLeft.X = Mathf.Clamp(topLeft.X, 0f, Mathf.Max(0f, vp.X - sz.X));
        topLeft.Y = Mathf.Clamp(topLeft.Y, 0f, Mathf.Max(0f, vp.Y - sz.Y));
        _panel.Position = topLeft;
        _savedPos = topLeft;
    }

    private void ApplySavedPos()
    {
        if (_savedPos is not Vector2 p || _panel is null || !GodotObject.IsInstanceValid(_panel)) return;
        _panel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        _panel.Position = p;
        _savedPos = p;
    }

    /// <summary>玩家按 ✕ 隐藏 / 按小圆钮恢复；两处都存盘，下次进战斗沿用。</summary>
    private void SetUserHidden(bool hidden)
    {
        _userHidden = hidden;
        if (_panel is not null && GodotObject.IsInstanceValid(_panel)) _panel.Visible = !hidden;
        if (_showBtn is not null && GodotObject.IsInstanceValid(_showBtn)) _showBtn.Visible = hidden;
        SaveUi();
        HokLog.Info(hidden ? "装备栏已隐藏（右侧小圆钮可恢复）" : "装备栏已恢复显示");
    }

    private static void LoadUi()
    {
        try
        {
            if (!FileAccess.FileExists(UiPath)) return;
            using var f = FileAccess.Open(UiPath, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var v = Json.ParseString(f.GetAsText());
            if (v.VariantType != Variant.Type.Dictionary) return;
            var d = v.AsGodotDictionary();
            if (d.ContainsKey("hidden")) _userHidden = d["hidden"].AsBool();
            if (d.ContainsKey("collapsed")) _collapsed = d["collapsed"].AsBool();
            if (d.ContainsKey("moved") && d["moved"].AsBool())
                _savedPos = new Vector2(d["x"].AsSingle(), d["y"].AsSingle());
        }
        catch (Exception e) { HokLog.Warn("装备栏 UI 状态读取失败（用默认布局）：" + e.Message); }
    }

    private static void SaveUi()
    {
        try
        {
            var d = new Godot.Collections.Dictionary
            {
                { "hidden", _userHidden },
                { "collapsed", _collapsed },
                { "moved", _savedPos.HasValue },
                { "x", _savedPos?.X ?? 0f },
                { "y", _savedPos?.Y ?? 0f },
            };
            using var f = FileAccess.Open(UiPath, FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(d));
        }
        catch (Exception e) { HokLog.Warn("装备栏 UI 状态保存失败：" + e.Message); }
    }

    // ───────────── 刷新 ─────────────

    private void Refresh()
    {
        try
        {
            var list = HokEquipEngine.Instance.Equipped;
            for (int i = 0; i < _slotIcons.Count; i++)
            {
                var icon = _slotIcons[i];
                var panel = _slotPanels[i];
                if (i < list.Count && list[i] is EquipDef def)
                {
                    icon.Texture = HokIcons.Get(def.Id);
                    icon.Visible = icon.Texture is not null;
                    panel.TooltipText = Describe(def);
                    panel.Modulate = Colors.White;
                }
                else
                {
                    icon.Texture = null;
                    icon.Visible = false;
                    panel.TooltipText = "空格（点这里或按 B 打开装备商店）";
                    panel.Modulate = new Color(1, 1, 1, 0.55f);
                }
            }
            RefreshGold();
            RefreshActive();

            // R296 不限件数：顶栏只放 6 个图标，多出来的用「另有 N 件」标出来
            if (_moreLabel is not null && GodotObject.IsInstanceValid(_moreLabel))
                _moreLabel.Text = list.Count > _slotIcons.Count
                    ? $"+{list.Count - _slotIcons.Count} 件"
                    : "";
        }
        catch { }
    }

    private void RefreshGold()
    {
        if (_goldLabel is null || !GodotObject.IsInstanceValid(_goldLabel)) return;
        var p = HokApi.LocalPlayer();
        _goldLabel.Text = p is null ? "金币 -" : $"金币 {HokApi.GetGold(p)}";
        if (_openBtn is not null && GodotObject.IsInstanceValid(_openBtn))
            _openBtn.Text = HokShopState.IsOpen ? "关闭 B" : "装备 B";
    }

    /// <summary>
    /// 主动装备按钮行：装了几件主动件就出几个按钮，文字带冷却剩余回合。
    /// 装备变化时重建按钮集合，平时只刷文字与可点状态。
    /// </summary>
    private void RefreshActive()
    {
        if (_activeRow is null || !GodotObject.IsInstanceValid(_activeRow)) return;

        var list = new List<EquipDef>();
        foreach (var d in HokEquipEngine.Instance.Equipped)
            if (d is not null && d.IsActive) list.Add(d);

        var sig = string.Join(",", list.ConvertAll(d => d.Id));
        if (sig != _activeSig)
        {
            _activeSig = sig;
            foreach (var b in _activeBtns)
            {
                if (GodotObject.IsInstanceValid(b)) { _activeRow.RemoveChild(b); b.QueueFree(); }
            }
            _activeBtns.Clear();
            _activeIds.Clear();

            foreach (var def in list)
            {
                var d = def;
                var btn = new Button
                {
                    CustomMinimumSize = new Vector2(104, 34),
                    TooltipText = $"{d.Name}·{d.Active}\n{(string.IsNullOrWhiteSpace(d.ActiveDesc) ? "" : d.ActiveDesc)}\n冷却 {d.ActiveCd} 回合 · 也可按 F{_activeIds.Count}",
                };
                btn.AddThemeFontSizeOverride("font_size", 14);
                btn.MouseFilter = Control.MouseFilterEnum.Stop;
                btn.Pressed += () => UseActive(d);
                _activeRow.AddChild(btn);
                _activeBtns.Add(btn);
                _activeIds.Add(d.Id);
            }
            if (list.Count > 0)
                HokLog.Info($"[Hok] 主动装备按钮已生成 {list.Count} 个：" + string.Join("、", list.ConvertAll(d => d.Name)));
        }

        bool inCombat = HokApi.InCombat;
        for (int i = 0; i < _activeBtns.Count && i < _activeIds.Count; i++)
        {
            var btn = _activeBtns[i];
            if (!GodotObject.IsInstanceValid(btn)) continue;
            var d = EquipIndex.Get(_activeIds[i]);
            if (d is null) continue;
            int left = HokEquipEngine.Instance.ActiveCdLeft(d.Id);
            string tag = left > 0 ? $"冷却{left}" : d.Active;
            btn.Text = $"{d.Name}·{tag}";
            btn.Disabled = !(inCombat && left <= 0);
            btn.Modulate = left > 0
                ? new Color(0.72f, 0.72f, 0.72f, 0.9f)
                : (inCombat ? Colors.White : new Color(1, 1, 1, 0.7f));
        }
    }

    private void UseActive(EquipDef d)
    {
        try
        {
            string msg = HokActiveOps.Use(d.Id);
            if (!string.IsNullOrEmpty(msg))
            {
                HokLog.Info("[HokEquip] " + msg);
                if (_hintLabel is not null && GodotObject.IsInstanceValid(_hintLabel))
                {
                    _hintLabel.Text = msg;
                    _hintLabel.Visible = true;
                }
            }
            RefreshActive();
        }
        catch (Exception e) { HokLog.Warn("主动装备使用失败：" + e.Message); }
    }

    private static string Describe(EquipDef d)
    {
        var parts = new List<string>();
        var s = d.Stats;
        if (s.Ad != 0) parts.Add($"物攻+{s.Ad}");
        if (s.Ap != 0) parts.Add($"法强+{s.Ap}");
        if (s.Hp != 0) parts.Add($"生命+{s.Hp}");
        if (s.Armor != 0) parts.Add($"物防+{s.Armor}");
        if (s.Mr != 0) parts.Add($"法防+{s.Mr}");
        if (s.As != 0) parts.Add($"攻速+{s.As}%");
        if (s.Crit != 0) parts.Add($"暴击+{s.Crit}%");
        if (s.Lifesteal != 0) parts.Add($"吸血+{s.Lifesteal}%");
        if (s.Cdr != 0) parts.Add($"冷却-{s.Cdr}%");
        string head = $"{d.Name}（{d.CatName}·{d.Tier}级）";
        string body = parts.Count > 0 ? string.Join(" ", parts) : "";
        string pas = string.IsNullOrWhiteSpace(d.Passive) ? "" : "\n被动：" + d.Passive;
        string act = d.IsActive ? "\n主动：" + (string.IsNullOrWhiteSpace(d.ActiveDesc) ? d.Active : d.ActiveDesc) : "";
        return $"{head}\n{body}{pas}{act}\n卖价 {HokStats.SellValue(d)} 金";
    }

    private void ShowSlotTip(EquipDef d)
    {
        // 顶栏空间太小，这里直接用商店展示详情；点空格开商店
        OpenShop();
    }

    private void OpenShop()
    {
        try
        {
            var tree = GetTree();
            if (tree?.Root is null) return;
            HokShopState.Toggle(tree.Root);
            RefreshGold();
        }
        catch (Exception e) { HokLog.Warn("HUD 打开商店失败：" + e.Message); }
    }

    // ───────────── 原生顶栏按钮（尽力而为） ─────────────

    private void TryMountTopBarButton()
    {
        if (_topBarTried) return;
        try
        {
            var gold = MegaCrit.Sts2.Core.Nodes.NRun.Instance?.GlobalUi?.TopBar?.Gold;
            if (gold is null || !GodotObject.IsInstanceValid(gold)) return;   // 还不在局内，下次再试
            _topBarTried = true;
            if (gold.GetNodeOrNull<Button>("GuHokShopButton") is not null) return;

            var btn = new Button
            {
                Name = "GuHokShopButton",
                Text = "装备",
                TooltipText = "装备商店（等同按 B）",
                CustomMinimumSize = new Vector2(52, 40),
            };
            btn.AddThemeFontSizeOverride("font_size", 15);
            btn.Pressed += OpenShop;
            btn.MouseFilter = Control.MouseFilterEnum.Stop;
            gold.AddChild(btn);
            HokLog.Info("顶栏「装备」按钮已挂到金币旁（NTopBarGold）");
        }
        catch (Exception e)
        {
            _topBarTried = true;
            HokLog.Warn("顶栏按钮挂载失败（HUD 那条仍可用）：" + e.Message);
        }
    }
}