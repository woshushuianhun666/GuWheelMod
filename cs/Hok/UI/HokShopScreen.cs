// 王者式装备商店（第 291 轮，2026-12-17 重做 UI）
//
// ── 上一版为什么被用户否掉（截图实证）──
//   ① 面板写死 1180×700 + Center 定位，1280 宽窗口下被挤到左上角且左侧出屏 → 「被挡住了」；
//   ② 点格子直接买（MakeTile 里 `if (!owned && can) DoBuy`），玩家想「看效果」一点就扣钱，
//      详情区根本读不到 → 「看不了装备的具体效果」；
//   ③ 属性只有一行挤在一起的「攻击20 / 攻速10%」，被动/主动/合成路径字号小且不换行；
//   ④ 卖出只在顶部小格子里、且没有独立按钮；
//   ⑤ B 打开后同一帧又被本屏 `_UnhandledInput` 关掉，日志里 open/close 刷了一长串。
//
// ── 本版布局（照王者荣耀局内商店）──
//   全屏暗底 → 面板占满留边（不再写死像素，窗口多大都放得下）
//   顶部：标题 + 金币 + 「我的装备」6 格（带品阶描边，点一格选中它去卖）+ 关闭
//   左列：全部 / 攻击 / 法术 / 防御 / 移动 / 打野 / 辅助 + 怪物装备
//   中列：装备网格（单击＝查看，双击＝直接买）
//   右列：详情（大图标、品阶、属性逐条、合成路径、被动/主动、当前合计、购买/卖出按钮）
//   底部：推荐出装 + 3 套预设 + 操作提示
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using GuZhenRenWujiGuzhenrenChar.Hok.Core;
using GuZhenRenWujiGuzhenrenChar.Hok.Data;

namespace GuZhenRenWujiGuzhenrenChar.Hok.UI
{
    public partial class HokShopScreen : Control
    {
        private const int TileW = 124;
        private const int TileH = 148;

        private Label? _goldLabel;
        private HBoxContainer? _slotBar;
        private GridContainer? _grid;
        private VBoxContainer? _detail;
        private VBoxContainer? _catBox;
        private Label? _listHint;
        private Panel? _panel;

        private EquipCat? _cat;
        private string? _selectedId;
        private string? _selectedSlotId;
        private bool _showEnemies;
        private ulong _openedMs;

        private static readonly Color Tier1 = new(0.86f, 0.86f, 0.86f);
        private static readonly Color Tier2 = new(0.45f, 0.88f, 0.56f);
        private static readonly Color Tier3 = new(1f, 0.74f, 0.32f);
        private static readonly Color GoldText = new(1f, 0.84f, 0.36f);
        private static readonly Color Muted = new(0.66f, 0.66f, 0.70f);
        private static readonly Color BodyText = new(0.90f, 0.92f, 0.96f);

        public override void _Ready()
        {
            SetAnchorsPreset(LayoutPreset.FullRect);
            MouseFilter = MouseFilterEnum.Stop;
            ZIndex = 200;
            _openedMs = Time.GetTicksMsec();
            Build();
            Refresh();
        }

        // ───────── 骨架 ─────────

        // ── R299 布局重写：全部改成「显式矩形」──────────────────────────
        // 上一版把面板塞进 PanelContainer→VBox→HBox 的嵌套容器里，实机只画出两行装备、
        // 下面整片黑（日志却是 83/83 件、8 列）。容器链在 ExpandFill 上的实际分配不可控，
        // 本轮改成：面板里放 5 个 Control 宿主，每个宿主的 Position/Size 由 LayoutHosts()
        // 按面板尺寸直接算出来，宿主里的内容是 FullRect 锚点。这样「画多少、空多少」
        // 只取决于我们自己的算术，不再取决于容器怎么摊空间。
        private const int HeaderH = 96;
        private const int FooterH = 44;
        private const int CatW = 132;
        private const int DetailW = 392;
        private const int PadOut = 24;     // 面板外边
        private const int PadIn = 16;      // 面板内边
        private const int Gap = 12;

        private Control? _headerHost, _catHost, _listHost, _detailHost, _footerHost, _clip;
        private readonly List<Control> _foldTargets = new();
        private int _scroll;
        private int _gridH;
        private bool _layingOut;

        private void Build()
        {
            var bg = new ColorRect { Color = new Color(0f, 0f, 0f, 0.82f) };
            bg.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(bg);

            var panel = new Panel { Name = "ShopPanel" };
            panel.SetAnchorsPreset(LayoutPreset.FullRect);
            panel.OffsetLeft = PadOut; panel.OffsetTop = 16;
            panel.OffsetRight = -PadOut; panel.OffsetBottom = -16;
            var style = new StyleBoxFlat
            {
                BgColor = new Color(0.07f, 0.08f, 0.11f, 0.985f),
                BorderColor = new Color(0.40f, 0.47f, 0.62f, 0.95f),
                CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10,
                CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
            };
            style.SetBorderWidthAll(2);
            panel.AddThemeStyleboxOverride("panel", style);
            AddChild(panel);
            _panel = panel;

            _headerHost = NewHost(panel);
            BuildHeader(_headerHost);

            _catHost = NewHost(panel);
            _foldTargets.Add(_catHost);
            BuildCategoryColumn(_catHost);

            _listHost = NewHost(panel);
            _foldTargets.Add(_listHost);
            BuildCenter(_listHost);

            _detailHost = NewHost(panel);
            _foldTargets.Add(_detailHost);
            BuildDetailColumn(_detailHost);

            _footerHost = NewHost(panel);
            _foldTargets.Add(_footerHost);
            BuildFooter(_footerHost);

            Callable.From(LayoutHosts).CallDeferred();
        }

        private static Control NewHost(Node parent)
        {
            var c = new Control { MouseFilter = MouseFilterEnum.Pass };
            parent.AddChild(c);
            return c;
        }

        /// <summary>按当前面板尺寸把 5 个宿主摆好，并同步网格的列数／高度／滚动位置。</summary>
        private void LayoutHosts()
        {
            if (_panel == null || !GodotObject.IsInstanceValid(_panel)) return;
            var sz = Size;
            if (sz.X < 64 || sz.Y < 64) sz = GetViewportRect().Size;
            if (sz.X < 64 || sz.Y < 64) return;

            float x0 = PadOut + PadIn;
            float y0 = 16 + 12;
            float innerW = sz.X - (PadOut + PadIn) * 2f;
            float theme = 2f; // 边框
            innerW -= theme;
            if (innerW < 200) return;

            _headerHost!.Position = new Vector2(x0, y0);
            _headerHost.Size = new Vector2(innerW, HeaderH);

            float bodyTop = y0 + HeaderH + 10;
            float footerY = sz.Y - 16 - 12 - FooterH;
            float bodyH = Math.Max(120, footerY - 10 - bodyTop);

            int detailW = (int)Math.Clamp(innerW * 0.30f, 260, DetailW);
            int catW = (int)Math.Clamp(innerW * 0.09f, 104, CatW);
            _catHost!.Position = new Vector2(x0, bodyTop);
            _catHost.Size = new Vector2(catW, bodyH);

            _detailHost!.Position = new Vector2(x0 + innerW - detailW, bodyTop);
            _detailHost.Size = new Vector2(detailW, bodyH);

            float listX = x0 + catW + Gap;
            float listW = Math.Max(240, x0 + innerW - detailW - Gap - listX);
            _listHost!.Position = new Vector2(listX, bodyTop);
            _listHost.Size = new Vector2(listW, bodyH);

            _footerHost!.Position = new Vector2(x0, footerY);
            _footerHost.Size = new Vector2(innerW, FooterH);

            if (_clip != null && GodotObject.IsInstanceValid(_clip))
            {
                _clip.Position = new Vector2(0, 24);
                _clip.Size = new Vector2(listW, Math.Max(60, bodyH - 24));
                ApplyScroll();
            }

            _layingOut = true;
            try { Refresh(); } catch (Exception e) { HokLog.Warn("布局后刷新失败：" + e.Message); }
            _layingOut = false;
        }

        public override void _Notification(int what)
        {
            if (what == NotificationResized && _panel != null && !_layingOut) LayoutHosts();
        }

        private void BuildHeader(Control host)
        {
            var top = new HBoxContainer();
            top.SetAnchorsPreset(LayoutPreset.FullRect);
            top.AddThemeConstantOverride("separation", 14);
            host.AddChild(top);

            var title = new Label { Text = "装备商店" };
            title.AddThemeFontSizeOverride("font_size", 26);
            title.AddThemeColorOverride("font_color", GoldText);
            title.VerticalAlignment = VerticalAlignment.Center;
            top.AddChild(title);

            _goldLabel = new Label { Text = "金币 0" };
            _goldLabel.AddThemeFontSizeOverride("font_size", 22);
            _goldLabel.AddThemeColorOverride("font_color", GoldText);
            _goldLabel.VerticalAlignment = VerticalAlignment.Center;
            top.AddChild(_goldLabel);

            top.AddChild(new VSeparator());

            var slotBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            slotBox.AddChild(new Label { Text = "我的装备（不限件数 · 可重复买叠属性 · 点一格选中后卖出）" }.WithFontSize(12, Muted));
            // R296：不限件数后头栏会越来越长，套一层横向滚动，永不挤出面板
            var slotScroll = new ScrollContainer
            {
                CustomMinimumSize = new Vector2(0, 78),
                SizeFlagsVertical = SizeFlags.ShrinkBegin,
                VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            _slotBar = new HBoxContainer();
            _slotBar.AddThemeConstantOverride("separation", 8);
            slotScroll.AddChild(_slotBar);
            slotBox.AddChild(slotScroll);
            top.AddChild(slotBox);

            var fold = new Button { Text = "收起面板", CustomMinimumSize = new Vector2(104, 40), ToggleMode = true };
            fold.AddThemeFontSizeOverride("font_size", 14);
            fold.TooltipText = "只留金币和头栏，先把牌桌露出来";
            fold.Toggled += on =>
            {
                foreach (var t in _foldTargets)
                    if (t != null && GodotObject.IsInstanceValid(t)) t.Visible = !on;
                fold.Text = on ? "展开面板" : "收起面板";
            };
            top.AddChild(fold);

            var close = new Button { Text = "关闭 (B / Esc)", CustomMinimumSize = new Vector2(120, 40) };
            close.AddThemeFontSizeOverride("font_size", 14);
            close.Pressed += Close;
            close.VerticalIconAlignment = VerticalAlignment.Center;
            top.AddChild(close);
        }

        private void BuildCategoryColumn(Control host)
        {
            var sub = new PanelContainer();
            sub.SetAnchorsPreset(LayoutPreset.FullRect);
            sub.AddThemeStyleboxOverride("panel", SubPanelStyle());
            host.AddChild(sub);

            var catScroll = new ScrollContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            sub.AddChild(catScroll);

            _catBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _catBox.AddThemeConstantOverride("separation", 6);
            catScroll.AddChild(_catBox);
        }

        private void BuildCenter(Control host)
        {
            _listHint = new Label { Text = "装备列表 · 单击查看详情，双击直接购买 · 滚轮翻页" }
                .WithFontSize(12, Muted);
            _listHint.SetAnchorsPreset(LayoutPreset.TopWide);
            _listHint.OffsetBottom = 22;
            host.AddChild(_listHint);

            // 手动滚动的裁剪区：网格用 Position.Y = -_scroll 实现滚动。
            // 不用 ScrollContainer 的原因见文件头注释——它的实际高度不可控。
            _clip = new Control
            {
                ClipContents = true,
                MouseFilter = MouseFilterEnum.Stop,
            };
            host.AddChild(_clip);

            _grid = new GridContainer { Columns = 8 };
            _grid.AddThemeConstantOverride("h_separation", 8);
            _grid.AddThemeConstantOverride("v_separation", 8);
            _grid.Position = Vector2.Zero;
            _clip.AddChild(_grid);
        }

        private void BuildDetailColumn(Control host)
        {
            var sub = new PanelContainer();
            sub.SetAnchorsPreset(LayoutPreset.FullRect);
            sub.AddThemeStyleboxOverride("panel", SubPanelStyle());
            host.AddChild(sub);

            var scroll = new ScrollContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
            };
            sub.AddChild(scroll);

            _detail = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _detail.AddThemeConstantOverride("separation", 8);
            scroll.AddChild(_detail);
        }

        private static StyleBoxFlat SubPanelStyle() => new()
        {
            BgColor = new Color(0.12f, 0.14f, 0.18f, 1f),
            BorderColor = new Color(0.26f, 0.30f, 0.40f, 0.9f),
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8,
            CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
            ContentMarginLeft = 10, ContentMarginRight = 10,
            ContentMarginTop = 8, ContentMarginBottom = 8,
        };

        private void BuildFooter(Control host)
        {
            var tools = new HBoxContainer();
            tools.SetAnchorsPreset(LayoutPreset.FullRect);
            tools.AddThemeConstantOverride("separation", 6);
            host.AddChild(tools);

            var enemyBtn = new Button { Text = "怪物装备", ToggleMode = true };
            enemyBtn.Pressed += () => { _showEnemies = !_showEnemies; _selectedSlotId = null; Refresh(); };
            tools.AddChild(enemyBtn);

            tools.AddChild(new VSeparator());

            foreach (var setName in EquipCatalog.Recommended.Keys)
            {
                var name = setName;
                var b = new Button { Text = "推荐·" + name, TooltipText = "一键换上这套推荐出装（金币够才买）" };
                b.Pressed += () =>
                {
                    HokEquipEngine.ApplyRecommended(name, HokApi.LocalPlayer());
                    Refresh();
                };
                tools.AddChild(b);
            }

            tools.AddChild(new VSeparator());

            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var save = new Button { Text = "存" + (idx + 1), TooltipText = "把当前 6 件存为预设" };
                save.Pressed += () => { HokEquipEngine.Instance.SavePreset(idx, null); Refresh(); };
                tools.AddChild(save);

                var apply = new Button { Text = "用" + (idx + 1) };
                var preset = HokEquipEngine.Instance.GetPreset(idx);
                apply.Disabled = preset == null || preset.IsEmpty;
                apply.Pressed += () => { HokEquipEngine.Instance.ApplyPreset(idx, HokApi.LocalPlayer()); Refresh(); };
                tools.AddChild(apply);
            }

            var spacer = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            tools.AddChild(spacer);
            tools.AddChild(new Label
            {
                Text = "回收价为买入价 70% · 材料齐时只补差价"
            }.WithFontSize(11, Muted));
        }

        // ───────── 刷新 ─────────

        private void Refresh()
        {
            var eng = HokEquipEngine.Instance;
            var player = HokApi.LocalPlayer();
            if (_goldLabel != null) _goldLabel.Text = "金币 " + HokApi.GetGold(player);

            RefreshSlotBar(eng);
            RefreshCategories();

            if (_grid == null) return;
            foreach (Node n in _grid.GetChildren()) n.QueueFree();

            if (_showEnemies)
            {
                if (_listHint != null) _listHint.Text = "本场敌人携带的装备（含换算后的实际加成）";
                RefreshEnemies();
                RefreshDetail();
                return;
            }

            var list = Filtered().ToList();
            if (_listHint != null)
                _listHint.Text = (_cat == null ? "全部装备" : _cat.Value.ToString() + " 类")
                    + $" · 共 {list.Count} 件 · 单击看详情，双击直接买（同名可重复买，属性叠加）";

            _grid.Columns = ColumnsForClip();
            int added = 0;
            foreach (var d in list)
            {
                // 单格出错不能拖垮整个列表（旧版一处异常就只剩上面两三行，下面全空）
                try { _grid.AddChild(MakeTile(d, eng, player)); added++; }
                catch (Exception e) { HokLog.Warn("装备格生成失败（" + d?.Name + "）：" + e.Message); }
            }
            FitGridToClip(added);

            RefreshDetail();
        }

        private void RefreshSlotBar(HokEquipEngine eng)
        {
            if (_slotBar == null) return;
            foreach (Node n in _slotBar.GetChildren()) n.QueueFree();

            foreach (var d in eng.Equipped)
            {
                var def = d;
                bool picked = _selectedSlotId == def.Id;
                var b = new Button
                {
                    CustomMinimumSize = new Vector2(64, 64),
                    Icon = HokIcons.Get(def.Id),
                    ExpandIcon = true,
                    TooltipText = def.Name + "\n" + StatText(def) + "\n卖价 " + HokStats.SellValue(def) + " 金（点一下选中后可在右侧卖出）",
                };
                b.AddThemeStyleboxOverride("normal", SlotStyle(ColorOf(def), picked));
                b.AddThemeStyleboxOverride("hover", SlotStyle(ColorOf(def), true));
                b.Pressed += () =>
                {
                    _selectedSlotId = def.Id;
                    _selectedId = def.Id;
                    _showEnemies = false;
                    Refresh();
                };
                _slotBar.AddChild(b);
            }

            for (int i = eng.Used; i < HokEquipEngine.SlotCount; i++)
            {
                var empty = new Panel { CustomMinimumSize = new Vector2(64, 64) };
                var sb = new StyleBoxFlat
                {
                    BgColor = new Color(0.10f, 0.10f, 0.13f, 0.9f),
                    BorderColor = new Color(0.28f, 0.28f, 0.34f, 0.9f),
                    CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6,
                    CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
                };
                sb.SetBorderWidthAll(1);
                empty.AddThemeStyleboxOverride("panel", sb);
                var lbl = new Label { Text = "空" };
                lbl.AddThemeFontSizeOverride("font_size", 12);
                lbl.AddThemeColorOverride("font_color", Muted);
                lbl.SetAnchorsPreset(LayoutPreset.FullRect);
                lbl.HorizontalAlignment = HorizontalAlignment.Center;
                lbl.VerticalAlignment = VerticalAlignment.Center;
                empty.AddChild(lbl);
                _slotBar.AddChild(empty);
            }
        }

        private static StyleBoxFlat SlotStyle(Color tier, bool picked) => new()
        {
            BgColor = picked ? new Color(0.24f, 0.20f, 0.10f, 1f) : new Color(0.14f, 0.15f, 0.19f, 1f),
            BorderColor = picked ? GoldText : tier,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            BorderWidthTop = picked ? 3 : 2, BorderWidthBottom = picked ? 3 : 2,
            BorderWidthLeft = picked ? 3 : 2, BorderWidthRight = picked ? 3 : 2,
        };

        private void RefreshCategories()
        {
            if (_catBox == null) return;
            foreach (Node n in _catBox.GetChildren()) n.QueueFree();

            _catBox.AddChild(new Label { Text = "分类" }.WithFontSize(12, Muted));
            AddCatButton("全部", null);
            foreach (EquipCat c in Enum.GetValues(typeof(EquipCat)))
            {
                var def = EquipCatalog.All.FirstOrDefault(d => d.Cat == c);
                AddCatButton(def != null ? def.CatName : c.ToString(), c);
            }
        }

        private void AddCatButton(string text, EquipCat? cat)
        {
            if (_catBox == null) return;
            var b = new Button
            {
                Text = text,
                ToggleMode = true,
                ButtonPressed = _cat == cat,
                CustomMinimumSize = new Vector2(110, 36),
                Alignment = HorizontalAlignment.Center,
            };
            b.AddThemeFontSizeOverride("font_size", 15);
            b.Pressed += () => { _cat = cat; _showEnemies = false; _selectedSlotId = null; Refresh(); };
            _catBox.AddChild(b);
        }

        private IEnumerable<EquipDef> Filtered() =>
            EquipCatalog.All
                .Where(d => _cat == null || d.Cat == _cat)
                .OrderBy(d => d.Tier).ThenBy(d => d.Price);

        /// <summary>按裁剪区实际宽度算列数（1280 宽约 3 列、2560 宽封顶 12 列），永不横向溢出。</summary>
        private int ColumnsForClip()
        {
            float w = _clip != null && _clip.Size.X > 64 ? _clip.Size.X : 900f;
            int cols = (int)((w + 8) / (TileW + 8));
            return Math.Clamp(cols, 3, 12);
        }

        /// <summary>把网格的实际尺寸写死成「列数 × 行数」，并夹住滚动位置（这是本轮修空白的核心）。</summary>
        private void FitGridToClip(int count)
        {
            if (_grid == null || _clip == null) return;
            float w = _clip.Size.X > 64 ? _clip.Size.X : Math.Max(320, _listHost?.Size.X ?? 900);
            int cols = _grid.Columns <= 0 ? ColumnsForClip() : _grid.Columns;
            int rows = count <= 0 ? 0 : (count + cols - 1) / cols;
            _gridH = Math.Max(0, rows * (TileH + 8) - 8);
            _grid.Size = new Vector2(w, _gridH);
            ApplyScroll();
            HokLog.Info($"[Hok] 商店布局：区 {w:0}×{_clip.Size.Y:0} · {cols} 列 × {rows} 行 · 共 {count} 件"
                        + $" · 格高 {TileH} 滚动 {_scroll}/{Math.Max(0, _gridH - (int)_clip.Size.Y)}");
        }

        private void ApplyScroll()
        {
            if (_grid == null || _clip == null || !GodotObject.IsInstanceValid(_grid)) return;
            int max = Math.Max(0, _gridH - (int)_clip.Size.Y);
            _scroll = Math.Clamp(_scroll, 0, max);
            _grid.Position = new Vector2(0, -_scroll);
        }

        /// <summary>滚轮翻页：鼠标落在列表区就滚，一格 2 行。</summary>
        public override void _Input(InputEvent @event)
        {
            if (_clip == null || !GodotObject.IsInstanceValid(_clip) || !_clip.Visible) return;
            if (@event is not InputEventMouseButton mb || !mb.Pressed) return;
            if (mb.ButtonIndex != MouseButton.WheelUp && mb.ButtonIndex != MouseButton.WheelDown) return;
            if (!_clip.GetGlobalRect().HasPoint(GetViewport().GetMousePosition())) return;
            int max = Math.Max(0, _gridH - (int)_clip.Size.Y);
            if (max <= 0) return;
            _scroll += mb.ButtonIndex == MouseButton.WheelDown ? (TileH + 8) * 2 : -(TileH + 8) * 2;
            ApplyScroll();
            GetViewport().SetInputAsHandled();
        }

        /// <summary>一格装备：大图标 + 名称 + 价格/状态，按品阶描边。单击只选中，双击才买。</summary>
        private Button MakeTile(EquipDef d, HokEquipEngine eng, object? player)
        {
            int gap = eng.PriceGap(d);
            bool owned = eng.IsEquipped(d.Id);
            var can = eng.CanBuy(d, player);
            bool buyable = can == BuyResult.Ok;

            string priceLine = (eng.CanCombine(d) ? gap + " 合成" : gap + " 金")
                             + (owned ? $" · 已有×{OwnedCount(d.Id)}" : "");

            var b = new Button
            {
                CustomMinimumSize = new Vector2(TileW, TileH),
                Icon = HokIcons.Get(d.Id),
                ExpandIcon = true,
                IconAlignment = HorizontalAlignment.Center,
                VerticalIconAlignment = VerticalAlignment.Top,
                Text = d.Name + "\n" + priceLine,
                TooltipText = d.Name + "（" + d.CatName + "·" + RarityName(d.Tier) + "）\n" + StatText(d) +
                              (string.IsNullOrEmpty(d.Passive) ? "" : "\n被动：" + d.Passive) +
                              (d.IsActive ? "\n主动：" + (string.IsNullOrEmpty(d.ActiveDesc) ? d.Active : d.ActiveDesc) : "") +
                              "\n买价 " + HokStats.PriceToGold(d.Price) + " 金 · 卖价 " + HokStats.SellValue(d) + " 金",
                Alignment = HorizontalAlignment.Center,
            };
            b.AddThemeFontSizeOverride("font_size", 13);
            b.AddThemeColorOverride("font_color", owned ? Muted : buyable ? ColorOf(d) : new Color(0.62f, 0.62f, 0.66f));
            var normal = TileStyle(ColorOf(d), false, owned);
            b.AddThemeStyleboxOverride("normal", normal);
            b.AddThemeStyleboxOverride("hover", TileStyle(ColorOf(d), true, owned));
            b.AddThemeStyleboxOverride("pressed", TileStyle(GoldText, true, owned));

            var def = d;
            ulong lastClick = 0;
            b.Pressed += () =>
            {
                _selectedId = def.Id;
                _selectedSlotId = eng.IsEquipped(def.Id) ? def.Id : null;
                _showEnemies = false;
                var now = Time.GetTicksMsec();
                if (now - lastClick < 400 && eng.CanBuy(def, HokApi.LocalPlayer()) == BuyResult.Ok)
                {
                    DoBuy(def);
                    return;
                }
                lastClick = now;
                Refresh();
            };
            return b;
        }

        /// <summary>品阶 → 稀有度名（一级白/二级紫/三级金，与王者装备页一致）。</summary>
        private static string RarityName(int tier) => tier switch
        {
            1 => "普通",
            2 => "史诗",
            3 => "传说",
            _ => "普通"
        };

        private static int OwnedCount(string id)
        {
            int n = 0;
            foreach (var e in HokEquipEngine.Instance.Equipped)
                if (e != null && e.Id == id) n++;
            return n;
        }

        private static StyleBoxFlat TileStyle(Color border, bool hover, bool owned) => new()
        {
            BgColor = hover ? new Color(0.22f, 0.24f, 0.30f, 1f) : new Color(0.15f, 0.16f, 0.20f, 1f),
            BorderColor = owned ? new Color(0.35f, 0.35f, 0.40f) : border,
            CornerRadiusTopLeft = 7, CornerRadiusTopRight = 7,
            CornerRadiusBottomLeft = 7, CornerRadiusBottomRight = 7,
            BorderWidthTop = 2, BorderWidthBottom = 2,
            BorderWidthLeft = 2, BorderWidthRight = 2,
            ContentMarginLeft = 4, ContentMarginRight = 4,
            ContentMarginTop = 4, ContentMarginBottom = 4,
        };

        // ───────── 详情 ─────────

        private void RefreshDetail()
        {
            if (_detail == null) return;
            foreach (Node n in _detail.GetChildren()) n.QueueFree();

            if (_selectedSlotId != null)
            {
                var def = EquipIndex.Get(_selectedSlotId);
                if (def != null) { BuildDetail(def, true); return; }
            }

            var d = EquipIndex.Get(_selectedId ?? "");
            if (d == null)
            {
                _detail.AddChild(new Label
                {
                    Text = "选一件装备看详情\n\n"
                         + "· 单击装备格 = 查看属性，不花钱\n"
                         + "· 双击装备格 = 直接购买\n"
                         + "· 点顶部自己的 6 格 = 选中它去卖出\n"
                         + "· 材料齐时买上级只补差价（合成）\n"
                         + "· 复活甲/名刀是一次性保命，买前想清楚"
                }.WithFontSize(14, Muted));
                return;
            }

            BuildDetail(d, HokEquipEngine.Instance.IsEquipped(d.Id));
        }

        private void BuildDetail(EquipDef d, bool owned)
        {
            if (_detail == null) return;

            var iconBox = new CenterContainer();
            var tex = HokIcons.Get(d.Id);
            if (tex != null)
            {
                iconBox.AddChild(new TextureRect
                {
                    Texture = tex,
                    CustomMinimumSize = new Vector2(112, 112),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                });
            }
            _detail.AddChild(iconBox);

            var nameRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            var nameLbl = new Label { Text = d.Name };
            nameLbl.AddThemeFontSizeOverride("font_size", 24);
            nameLbl.AddThemeColorOverride("font_color", ColorOf(d));
            nameRow.AddChild(nameLbl);
            _detail.AddChild(nameRow);

            _detail.AddChild(new Label
            {
                Text = d.CatName + " · " + d.Tier + " 级 · 全价 " + HokStats.PriceToGold(d.Price) + " 金"
            }.WithFontSize(13, Muted));

            _detail.AddChild(new HSeparator());
            _detail.AddChild(new Label { Text = "属性" }.WithFontSize(13, GoldText));
            var lines = StatLines(d);
            if (lines.Count == 0)
                _detail.AddChild(new Label { Text = "无基础属性（效果全在被动里）" }.WithFontSize(13, Muted));
            else
                foreach (var line in lines)
                {
                    var l = new Label { Text = line };
                    l.AddThemeFontSizeOverride("font_size", 15);
                    l.AddThemeColorOverride("font_color", BodyText);
                    _detail.AddChild(l);
                }

            if (d.From != null && d.From.Length > 0)
            {
                _detail.AddChild(new HSeparator());
                _detail.AddChild(new Label { Text = "合成路径" }.WithFontSize(13, GoldText));
                var eng = HokEquipEngine.Instance;
                foreach (var mid in d.From)
                {
                    var m = EquipIndex.Get(mid);
                    bool have = eng.IsEquipped(mid);
                    string mname = m != null ? m.Name : mid;
                    var l = new Label
                    {
                        Text = (have ? "✔ " : "✘ ") + mname + (have ? "（已拥有）" : "（需先买，" + HokStats.PriceToGold(m != null ? m.Price : 0) + " 金）")
                    };
                    l.AddThemeFontSizeOverride("font_size", 13);
                    l.AddThemeColorOverride("font_color", have ? new Color(0.55f, 0.95f, 0.62f) : Muted);
                    _detail.AddChild(l);
                }
                _detail.AddChild(new Label
                {
                    Text = "材料齐时购买 → 自动吃掉材料，只补差价"
                }.WithFontSize(11, Muted));
            }

            if (!string.IsNullOrEmpty(d.Passive))
            {
                _detail.AddChild(new HSeparator());
                _detail.AddChild(new Label { Text = "被动" }.WithFontSize(13, GoldText));
                _detail.AddChild(new Label { Text = d.Passive }.WithFontSize(13, BodyText));
            }

            if (d.IsActive)
            {
                _detail.AddChild(new HSeparator());
                _detail.AddChild(new Label { Text = "主动" }.WithFontSize(13, GoldText));
                string desc = string.IsNullOrEmpty(d.ActiveDesc) ? d.Active : d.ActiveDesc;
                _detail.AddChild(new Label
                {
                    Text = desc + "（冷却 " + d.ActiveCd + " 回合）"
                }.WithFontSize(13, BodyText));
            }

            if (d.Id == "hok_xianzhedebiihu")
            {
                bool used = HokEquipEngine.Instance.ReviveUsed;
                _detail.AddChild(new Label
                {
                    Text = used ? "复活：本局已用掉" : "复活：本局可用 1 次（死亡时自动触发）"
                }.WithFontSize(12, used ? Muted : new Color(0.5f, 1f, 0.6f)));
            }

            // 当前合计：让玩家看到「这套装备现在给了我什么」
            _detail.AddChild(new HSeparator());
            _detail.AddChild(new Label { Text = "当前合计（六件合计）" }.WithFontSize(13, GoldText));
            foreach (var line in TotalLines())
                _detail.AddChild(new Label { Text = line }.WithFontSize(12, BodyText));

            // ★R313：买与卖同时给，不再「已拥有就只剩卖出」。
            //   旧写法在这里 `if (owned) { 卖出按钮; return; }`，于是第二件同名装备根本没有购买入口——
            //   用户「买第二件买不了、只能先卖掉」就是这一行造成的。
            var eng2 = HokEquipEngine.Instance;
            var player = HokApi.LocalPlayer();
            int haveN = OwnedCount(d.Id);
            var r = eng2.CanBuy(d, player);
            bool combine = eng2.CanCombine(d);
            var buy = new Button
            {
                Text = r == BuyResult.Ok
                    ? (combine
                        ? "合成（补 " + eng2.PriceGap(d) + " 金）"
                        : (haveN > 0 ? "再买一件 " + eng2.PriceGap(d) + " 金（已有 " + haveN + "）"
                                     : "购买 " + eng2.PriceGap(d) + " 金"))
                    : Reason(r, d),
                Disabled = r != BuyResult.Ok,
                CustomMinimumSize = new Vector2(0, 42),
            };
            buy.AddThemeFontSizeOverride("font_size", 16);
            buy.Pressed += () => DoBuy(d);
            _detail.AddChild(buy);
            _detail.AddChild(new Label
            {
                Text = (combine ? "材料齐时只补差价；" : "") + "同名可以无限叠加，属性逐件累加"
            }.WithFontSize(11, Muted));

            if (owned)
            {
                int refund = HokStats.SellValue(d);
                var sell = new Button
                {
                    Text = "卖出 1 件 +" + refund + " 金" + (haveN > 1 ? "（还剩 " + (haveN - 1) + " 件）" : ""),
                    CustomMinimumSize = new Vector2(0, 38),
                };
                sell.AddThemeFontSizeOverride("font_size", 15);
                sell.Pressed += () =>
                {
                    int got = eng2.Sell(d.Id, player);
                    HokLog.Info("[GuZhenRenWujiGuzhenrenChar.Hok] 卖出 " + d.Name + " 回收 " + got + " 金");
                    _selectedSlotId = null;
                    Refresh();
                };
                _detail.AddChild(sell);
                _detail.AddChild(new Label { Text = "卖出全额返还（标准口径），属性立刻扣回" }.WithFontSize(11, Muted));
            }
        }

        private void RefreshEnemies()
        {
            if (_grid == null) return;
            _grid.Columns = 1;
            var all = HokEnemyStore.All;
            if (all.Count == 0)
            {
                _grid.AddChild(new Label
                {
                    Text = "本场敌人没有携带装备（enemy_equip.json 的 enabled 关闭，或当前不在战斗中）"
                }.WithFontSize(14, Muted));
                FitEnemyGrid();
                return;
            }

            foreach (var l in all)
            {
                var box = new VBoxContainer();
                var head = new Label
                {
                    Text = (l.IsBoss ? "【BOSS】" : l.IsElite ? "【精英】" : "") +
                           (l.Creature != null ? l.Creature.GetType().Name : "敌人") + " · " + l.ArchetypeLabel
                };
                head.AddThemeFontSizeOverride("font_size", 15);
                head.AddThemeColorOverride("font_color", new Color(1f, 0.62f, 0.45f));
                box.AddChild(head);

                var icons = new HBoxContainer();
                icons.AddThemeConstantOverride("separation", 6);
                foreach (var d in l.Items)
                {
                    icons.AddChild(new TextureRect
                    {
                        Texture = HokIcons.Get(d.Id),
                        CustomMinimumSize = new Vector2(44, 44),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        TooltipText = d.Name + "\n" + StatText(d),
                    });
                }
                icons.AddChild(new Label { Text = string.Join("、", l.Items.Select(d => d.Name)) }.WithFontSize(13));
                box.AddChild(icons);

                var eff = HokEnemyStore.EffectiveOf(l.Creature);
                if (eff != null)
                {
                    var parts = new List<string>();
                    if (eff.AttackBonus > 0) parts.Add("攻击+" + eff.AttackBonus);
                    if (eff.SkillBonus > 0) parts.Add("法伤+" + eff.SkillBonus);
                    if (eff.FlatArmor > 0) parts.Add("护甲" + eff.FlatArmor);
                    if (eff.FlatMr > 0) parts.Add("魔抗" + eff.FlatMr);
                    if (eff.CritChance > 0) parts.Add("暴击" + eff.CritChance + "%");
                    if (eff.LifestealPct > 0) parts.Add("吸血" + eff.LifestealPct + "%");
                    if (eff.RegenPerTurn > 0) parts.Add("回血" + eff.RegenPerTurn + "/回合");
                    if (eff.ThornsDamage > 0) parts.Add("反伤" + eff.ThornsDamage);
                    if (eff.AuraDamage > 0) parts.Add("灼烧" + eff.AuraDamage + "/回合");
                    box.AddChild(new Label { Text = "→ " + string.Join(" / ", parts) }
                        .WithFontSize(13, new Color(0.78f, 0.86f, 1f)));
                }
                _grid.AddChild(box);
            }
            FitEnemyGrid();
        }

        /// <summary>敌人装备是竖排长条（每条约 90~140 px），高度按实际最小尺寸取，不套格子高度。</summary>
        private void FitEnemyGrid()
        {
            if (_grid == null || _clip == null) return;
            float w = _clip.Size.X > 64 ? _clip.Size.X : 900f;
            var ms = _grid.GetCombinedMinimumSize();
            _gridH = (int)Math.Ceiling(ms.Y);
            _grid.Size = new Vector2(w, _gridH);
            ApplyScroll();
            HokLog.Info($"[Hok] 敌人装备列表：{_grid.GetChildCount()} 块 · 高 {_gridH} · 区 {_clip.Size.Y:0}");
        }

        // ───────── 动作 ─────────

        private void DoBuy(EquipDef d)
        {
            var r = HokEquipEngine.Instance.Buy(d, HokApi.LocalPlayer());
            if (r != BuyResult.Ok)
            {
                HokLog.Warn("[GuZhenRenWujiGuzhenrenChar.Hok] 购买失败：" + r);
            }
            else
            {
                HokLog.Info("[GuZhenRenWujiGuzhenrenChar.Hok] 买入 " + d.Name);
                _selectedSlotId = null;
            }
            Refresh();
        }

        private static string Reason(BuyResult r, EquipDef d) => r switch
        {
            BuyResult.NotEnoughGold => "金币不足（全价 " + HokStats.PriceToGold(d.Price) + "）",
            BuyResult.NoSpace => "装备栏已满（先卖一件）",
            BuyResult.AlreadyOwned => "已拥有",
            _ => "不可购买",
        };

        /// <summary>逐条属性，带正号，便于一眼扫。</summary>
        private static List<string> StatLines(EquipDef d)
        {
            var s = d.Stats;
            var outp = new List<string>();
            void Add(string label, int v, string suffix = "")
            {
                if (v != 0) outp.Add(label + " +" + v + suffix);
            }
            Add("物理攻击", s.Ad);
            Add("法术强度", s.Ap);
            Add("最大生命", s.Hp);
            Add("最大法力", s.Mp);
            Add("物理防御", s.Armor);
            Add("法术防御", s.Mr);
            Add("攻击速度", s.As, "%");
            Add("暴击率", s.Crit, "%");
            Add("吸血", s.Lifesteal, "%");
            Add("冷却缩减", s.Cdr, "%");
            Add("移动速度", s.Ms);
            Add("护甲穿透", s.Pen, "%");
            Add("固定穿透", s.FlatPen);
            Add("韧性", s.Tenacity);
            Add("每5秒回血", s.HpRegen);
            Add("金币获取", s.GoldRate, "%");
            return outp;
        }

        /// <summary>六件换算后的实际加成（玩家能感知的那套数）。</summary>
        private static List<string> TotalLines()
        {
            var st = HokEquipEngine.Instance.Stats;
            var outp = new List<string>();
            void Add(string label, int v, string suffix = "")
            {
                if (v > 0) outp.Add(label + " +" + v + suffix);
            }
            Add("攻击牌伤害", st.AttackBonus);
            Add("技能牌伤害", st.SkillBonus);
            Add("最大生命", st.MaxHpBonus);
            Add("受伤固定减免(物)", st.FlatArmor);
            Add("受伤固定减免(法)", st.FlatMr);
            Add("每回合连环", st.ChainPerTurn);
            Add("暴击率", st.CritChance, "%");
            Add("吸血", st.LifestealPct, "%");
            Add("技能吸血", st.SpellVampPct, "%");
            Add("每回合回血", st.RegenPerTurn);
            Add("首回合抽牌", st.FirstTurnDraw);
            Add("开战额外能量", st.EnergyAtCombat);
            Add("无视格挡", st.ArmorPenPct, "%");
            Add("破甲层数", st.ArmorBreakStacks);
            Add("每回合清负面", st.TenacityCleanse);
            Add("对残血增伤", st.LowHpDamagePct, "%");
            Add("额外金币", st.GoldRatePct, "%");
            if (st.HasRevive) outp.Add("复活：可用");
            if (st.HasDeathImmune) outp.Add("免死：可用");
            if (outp.Count == 0) outp.Add("（还没买装备）");
            return outp;
        }

        private static string StatText(EquipDef d)
        {
            var lines = StatLines(d);
            return lines.Count == 0 ? "无基础属性（靠被动）" : string.Join(" / ", lines);
        }

        private static Color ColorOf(EquipDef d) => d.Tier switch
        {
            3 => Tier3,
            2 => Tier2,
            _ => Tier1,
        };

        // ───────── 关闭 ─────────

        public override void _UnhandledInput(InputEvent @event)
        {
            // 打开它那一次按键会顺带进到这里，300ms 内不理，否则「按 B 一闪就关」
            if (Time.GetTicksMsec() - _openedMs < 300) return;
            if (@event is InputEventKey k && k.Pressed && !k.Echo &&
                (k.Keycode == Key.B || k.Keycode == Key.Escape))
            {
                Close();
                GetViewport().SetInputAsHandled();
            }
        }

        public void Close()
        {
            HokLog.Info("[GuZhenRenWujiGuzhenrenChar.Hok] 商店已关闭（Esc）");
            HokShopState.CloseAll();
        }
    }

    internal static class HokLabelExt
    {
        public static Label WithFontSize(this Label l, int size, Color? color = null)
        {
            l.AddThemeFontSizeOverride("font_size", size);
            if (color.HasValue) l.AddThemeColorOverride("font_color", color.Value);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            return l;
        }
    }

    public static class HokShopState
    {
        public static bool IsOpen;
        private static HokShopScreen? _open;
        private static ulong _openedMs;

        /// <summary>B 键 / 按钮：开着就关，关着就开。</summary>
        public static void Toggle(Node parent)
        {
            if (IsOpen)
            {
                CloseAll();
                HokLog.Info("[GuZhenRenWujiGuzhenrenChar.Hok] 商店已关闭（B）");
                return;
            }
            // 刚关掉又立刻「再开」的抖动由 HokKeyNode 的 250ms 去重负责，这里只管开
            IsOpen = true;
            _open = new HokShopScreen();
            parent.AddChild(_open);
            _openedMs = Time.GetTicksMsec();
            HokLog.Info("[GuZhenRenWujiGuzhenrenChar.Hok] 商店已打开（B 关闭 / Esc 关闭）");
        }

        /// <summary>战斗结束或外部强制收起时用。</summary>
        public static void CloseAll()
        {
            IsOpen = false;
            try
            {
                if (_open != null && GodotObject.IsInstanceValid(_open)) _open.QueueFree();
            }
            catch { }
            _open = null;
            _openedMs = Time.GetTicksMsec();
        }
    }
}