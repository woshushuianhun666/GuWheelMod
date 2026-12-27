// 备置界面层（2026-11-28 用户需求：向上拖动参战、向下拖动备置）。
//
// 挂在 NDeckViewScreen 下的全屏 Control（由 GuBenchDeckScreenPatch 在 _Ready 后 AddChild）。
// 只在玩家持有「养蛊囊」时才挂载，否则完全不碰本体界面。
//
// 【布局】上半屏 = 本体卡组网格（参战区）；底部一条 = 备置区（自己画）。
//   落区判定用两个矩形 HasPoint，不比较位移方向 —— 方向语义由布局天然保证。
// 【拖拽】完全自管：按下记点位 → 移动超 10px 起飞 → 造 NCard 代理跟鼠标 → 松手判落区。
//   不依赖本体任何拖拽 API（本体网格的拖动是用来滚动的，会打架，起飞时关掉它）。
// 【兜底】右键单击卡 = 直接切换（拖拽不便时用；也方便手柄/触屏）。
//
// ⚠ 只用公开 API + 少量反射读私有字段；反射一律判空降级，本体升级最多退化为「刷新跳顶部」，不会崩。
// ⚠ Godot 派生类必须 partial 且非嵌套（否则脚本桥注册失败）。
#nullable enable
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>卡组界面的备置交互层：底部备置条 + 上下拖拽 + 右键兜底。</summary>
public sealed partial class GuBenchDeckLayer : Control
{
    private const float DragThreshold = 10f;
    private const float StripHeight = 210f;      // 备置条高度（未缩放基准）
    private const float CardWidthInStrip = 132f; // 备置条里卡的宽度
    private const int ProxyZ = 1800;

    private static readonly Color CBg = new Color(0.09f, 0.07f, 0.06f, 0.92f);
    private static readonly Color CLine = new Color(0.55f, 0.42f, 0.24f, 1f);
    private static readonly Color CHot = new Color(0.55f, 1f, 0.69f, 1f);
    private static readonly Color CText = new Color(0.92f, 0.88f, 0.78f, 1f);

    private readonly NDeckViewScreen _screen;
    private readonly Player _player;
    private NCardGrid? _grid;

    private ColorRect? _stripBg;
    private ColorRect? _stripLine;
    private Label? _stripTitle;
    private Label? _stripHint;
    private Control? _stripCards;
    private readonly List<NCard> _stripNodes = new();

    // 两个开关（用户 2026-11-28 需求）：备置总开关默认开、怪物强化默认关。
    // 即使总开关关闭也要显示这两个按钮，否则关了就开不回来。
    private Button? _btnBench;
    private Button? _btnBoost;
    private Label? _boostTip;

    // 拖拽状态
    private NCardHolder? _pressedHolder;
    private CardModel? _dragCard;
    private bool _dragFromStrip;
    private Vector2 _pressPos;
    private Vector2 _pressScale = Vector2.One;
    private NCard? _proxy;
    private int _proxyOldZ;
    private bool _dragging;

    private float _scale = 1f;

    public GuBenchDeckLayer(NDeckViewScreen screen, Player player)
    {
        _screen = screen;
        _player = player;
    }

    public override void _Ready()
    {
        try
        {
            MouseFilter = MouseFilterEnum.Ignore;   // 不吞本体点击，只在拖拽时接管
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _grid = AccessTools.Field(typeof(NCardsViewScreen), "_grid")?.GetValue(_screen) as NCardGrid;

            BuildStrip();
            SetProcess(true);
            SetProcessInput(true);

            // 右键兜底：本体已把 HolderAltPressed 接到「看详情」，这里再挂一个自己的回调（并存）。
            if (_grid is not null)
                _grid.Connect(NCardGrid.SignalName.HolderAltPressed, Callable.From<NCardHolder>(OnAltPressed));

            Refresh();
        }
        catch (Exception e) { GD.PrintErr("[备置] 界面初始化失败: " + e.Message); }
    }

    public override void _ExitTree()
    {
        try { EndDrag(); } catch { }
    }

    // ---------------- 备置条 ----------------

    private void BuildStrip()
    {
        _stripBg = new ColorRect { Color = CBg, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_stripBg);

        _stripLine = new ColorRect { Color = CLine, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_stripLine);

        _stripTitle = new Label { Text = "备置", MouseFilter = MouseFilterEnum.Ignore };
        _stripTitle.AddThemeFontSizeOverride("font_size", 22);
        _stripTitle.AddThemeColorOverride("font_color", CText);
        AddChild(_stripTitle);

        _stripHint = new Label { Text = "", MouseFilter = MouseFilterEnum.Ignore };
        _stripHint.AddThemeFontSizeOverride("font_size", 14);
        _stripHint.AddThemeColorOverride("font_color", CText);
        AddChild(_stripHint);

        _stripCards = new Control { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_stripCards);

        // ---- 两个开关按钮（右上角）----
        _btnBench = new Button { Text = "", CustomMinimumSize = new Vector2(150, 40) };
        _btnBench.Pressed += () =>
        {
            GuBenchSettings.SetBenchEnabled(!GuBenchSettings.BenchEnabled);
            Refresh();
        };
        AddChild(_btnBench);

        _btnBoost = new Button { Text = "", CustomMinimumSize = new Vector2(190, 40) };
        _btnBoost.Pressed += () =>
        {
            GuBenchSettings.SetMonsterBoost(!GuBenchSettings.MonsterBoost);
            Refresh();
        };
        AddChild(_btnBoost);

        _boostTip = new Label { Text = "", MouseFilter = MouseFilterEnum.Ignore };
        _boostTip.AddThemeFontSizeOverride("font_size", 14);
        _boostTip.AddThemeColorOverride("font_color", new Color(1f, 0.78f, 0.45f, 1f));
        AddChild(_boostTip);
    }

    /// <summary>刷新两个开关按钮的文字与强化提示。</summary>
    private void UpdateSwitchUi()
    {
        if (_btnBench is not null)
            _btnBench.Text = GuBenchSettings.BenchEnabled ? "备置系统：开" : "备置系统：关";
        if (_btnBoost is not null)
            _btnBoost.Text = GuBenchSettings.MonsterBoost ? "怪物强化：开" : "怪物强化：关";
        if (_boostTip is not null)
            _boostTip.Text = GuBenchSettings.BenchEnabled ? GuBenchSettings.BoostTip(_player) : "";
    }

    /// <summary>
    /// 总开关关闭时的样子：只留两个开关按钮，备置条整体隐藏，网格交还本体。
    /// ⚠ 必须把 _cards 还原成完整牌库，否则关闭后界面上仍少显示那些备置牌。
    /// </summary>
    private void ShowDisabled()
    {
        SetStripVisible(false);
        UpdateSwitchUi();
        LayoutSwitches();
        try
        {
            if (_player.Deck is not null) SyncGrid(_player.Deck.Cards.ToList());
        }
        catch { }
    }

    private void SetStripVisible(bool v)
    {
        if (_stripBg is not null) _stripBg.Visible = v;
        if (_stripLine is not null) _stripLine.Visible = v;
        if (_stripTitle is not null) _stripTitle.Visible = v;
        if (_stripHint is not null) _stripHint.Visible = v;
        if (_stripCards is not null) _stripCards.Visible = v;
    }

    /// <summary>开关按钮与提示的摆位（右上角，跟随视口缩放）。</summary>
    private void LayoutSwitches()
    {
        var s = GetViewportRect().Size;
        float y = 12f * _scale;
        float h = 40f * _scale;
        if (_btnBench is not null)
        {
            _btnBench.Scale = new Vector2(_scale, _scale);
            _btnBench.Position = new Vector2(s.X - (150f + 190f + 24f) * _scale, y);
        }
        if (_btnBoost is not null)
        {
            _btnBoost.Scale = new Vector2(_scale, _scale);
            _btnBoost.Position = new Vector2(s.X - (190f + 12f) * _scale, y);
        }
        if (_boostTip is not null)
            _boostTip.Position = new Vector2(s.X - 560f * _scale, y + h + 6f * _scale);
    }

    /// <summary>备置条的全局矩形（落区判定用）。</summary>
    private Rect2 StripRect()
    {
        var s = GetViewportRect().Size;
        float h = StripHeight * _scale;
        return new Rect2(0, s.Y - h, s.X, h);
    }

    /// <summary>
    /// 参战区矩形 = 备置条以上的整片视口区域。
    /// ⚠ BUGFIX 2026-11-28：原先用网格自身的 GetGlobalRect()，牌少时网格很矮、
    /// 四周大片空白不算参战区，往上拖容易落在网格外被判无效。改为「只要不在备置条里就是参战区」。
    /// </summary>
    private Rect2 CombatRect()
    {
        var s = GetViewportRect().Size;
        float h = StripHeight * _scale;
        return new Rect2(0, 0, s.X, Math.Max(1f, s.Y - h));
    }

    private void LayoutStrip()
    {
        var s = GetViewportRect().Size;
        _scale = Math.Min(1f, Math.Min(s.X / 1500f, s.Y / 900f));
        float h = StripHeight * _scale;
        float top = s.Y - h;

        if (_stripBg is not null) { _stripBg.Position = new Vector2(0, top); _stripBg.Size = new Vector2(s.X, h); }
        if (_stripLine is not null) { _stripLine.Position = new Vector2(0, top); _stripLine.Size = new Vector2(s.X, 2f); }
        if (_stripTitle is not null) _stripTitle.Position = new Vector2(18f * _scale, top + 8f * _scale);
        if (_stripHint is not null) _stripHint.Position = new Vector2(90f * _scale, top + 14f * _scale);
        if (_stripCards is not null) { _stripCards.Position = new Vector2(0, top + 40f * _scale); _stripCards.Size = new Vector2(s.X, h - 40f * _scale); }

        // 卡横排，超宽就压缩间距（不做扇形，够用且稳）
        float cw = CardWidthInStrip * _scale;
        float ch = cw * (NCard.defaultSize.Y / NCard.defaultSize.X);
        int n = _stripNodes.Count;
        float avail = s.X - 40f * _scale;
        float step = n > 1 ? Math.Min(cw * 0.82f, (avail - cw) / (n - 1)) : 0f;
        float startX = 20f * _scale;
        for (int i = 0; i < n; i++)
        {
            var node = _stripNodes[i];
            if (!Godot.GodotObject.IsInstanceValid(node)) continue;
            float sc = cw / NCard.defaultSize.X;
            node.Scale = new Vector2(sc, sc);
            // NCard 的原点在中心（本体 holder 里 Position=Zero 即居中），这里按中心摆放。
            node.Position = new Vector2(startX + i * step + cw * 0.5f, ch * 0.5f + 4f * _scale);
            node.ZIndex = 10 + i;
        }
    }

    /// <summary>重建备置条内容 + 刷新参战区网格（只显示参战牌）。</summary>
    internal void Refresh()
    {
        try
        {
            if (!Godot.GodotObject.IsInstanceValid(this)) return;

            // 总开关关闭：只留开关按钮，其余交还本体（牌库顺序与计数都保留不动）
            if (!GuBenchSettings.BenchEnabled) { ShowDisabled(); return; }
            SetStripVisible(true);

            GuBench.Normalize(_player);

            // 1) 备置条：以牌库尾部为权威序做差分
            var deck = _player.Deck;
            int n = GuBench.Count(_player);
            var benched = n > 0 ? deck.Cards.Skip(deck.Cards.Count - n).ToList() : new List<CardModel>();

            for (int i = _stripNodes.Count - 1; i >= benched.Count; i--)
            {
                var old = _stripNodes[i];
                _stripNodes.RemoveAt(i);
                if (Godot.GodotObject.IsInstanceValid(old)) old.QueueFreeSafely();
            }
            for (int i = 0; i < benched.Count; i++)
            {
                NCard node;
                if (i < _stripNodes.Count && Godot.GodotObject.IsInstanceValid(_stripNodes[i]))
                {
                    node = _stripNodes[i];
                    if (!ReferenceEquals(node.Model, benched[i])) node.Model = benched[i];
                }
                else
                {
                    var created = NCard.Create(benched[i]);
                    if (created is null) continue;
                    node = created;
                    node.MouseFilter = MouseFilterEnum.Ignore;
                    _stripCards?.AddChildSafely(node);
                    _stripNodes.Add(node);
                }
                node.UpdateVisuals(PileType.Deck, CardPreviewMode.Normal);
            }

            // 2) 参战区：把本体的 _cards 换成「去掉备置」的列表再让它自己重排
            var combat = deck.Cards.Take(deck.Cards.Count - n).ToList();
            SyncGrid(combat);

            // 3) 文案
            if (_stripTitle is not null) _stripTitle.Text = $"备置 {benched.Count}";
            if (_stripHint is not null)
                _stripHint.Text = benched.Count == 0
                    ? $"往下拖到这里 = 备置（不进战斗）· 右键可切换 · 诅咒不可备置 · 牌库须留 {GuBench.MinCombatCards} 张"
                    : $"参战 {GuBench.CombatCount(_player)} 张 · 往上拖回上方 = 参战 · 右键可切换 · 诅咒不可备置";

            UpdateSwitchUi();
            LayoutStrip();
            LayoutSwitches();
        }
        catch (Exception e) { GD.PrintErr("[备置] 刷新失败: " + e.Message); }
    }

    /// <summary>
    /// 让本体网格只显示参战牌。
    /// 走公开 SetCards（会异步重建网格），之后把滚动位置写回去，避免每次切换都跳回顶部。
    /// </summary>
    private void SyncGrid(List<CardModel> combat)
    {
        if (_grid is null || !Godot.GodotObject.IsInstanceValid(_grid)) return;
        try
        {
            var cardsField = AccessTools.Field(typeof(NCardsViewScreen), "_cards");
            cardsField?.SetValue(_screen, combat);

            var sortField = AccessTools.Field(typeof(NDeckViewScreen), "_sortingPriority");
            var sort = sortField?.GetValue(_screen) as List<SortingOrders> ?? new List<SortingOrders>();

            float scroll = 0f;
            var dragField = AccessTools.Field(typeof(NCardGrid), "_targetDrag");
            if (dragField is not null) scroll = (float)(dragField.GetValue(_grid) ?? 0f);

            _grid.SetCards(combat, PileType.Deck, sort);
            _grid.SetScrollPosition(scroll);
        }
        catch (Exception e) { GD.PrintErr("[备置] 网格同步失败: " + e.Message); }
    }

    // ---------------- 输入 ----------------

    private void OnAltPressed(NCardHolder holder)
    {
        try
        {
            if (_dragging) return;
            var card = holder?.CardModel;
            if (card is null) return;
            if (GuBench.Toggle(_player, card)) Refresh();
        }
        catch (Exception e) { GD.PrintErr("[备置] 右键切换失败: " + e.Message); }
    }

    public override void _Input(InputEvent ev)
    {
        try
        {
            // 总开关关闭 → 完全不接管输入（开关按钮是标准 Button，自己会处理点击）
            if (!GuBenchSettings.BenchEnabled) return;
            if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed) BeginPending(mb.Position);
                else if (_dragging) CompleteDrop(mb.Position);
                else ClearPending();
                return;
            }
            if (ev is InputEventMouseMotion mm)
            {
                if ((mm.ButtonMask & MouseButtonMask.Left) == 0)
                {
                    if (_dragging) EndDrag();
                    ClearPending();
                    return;
                }
                // ⚠ BUGFIX 2026-11-28：此前条件只认 _pressedHolder != null，
                // 而备置条里的卡是直接按 NCard 命中的（_pressedHolder 恒为 null）
                // → 从备置条往上拖永远起不了飞（用户实测「往上拖回参战不生效」）。
                // 两个来源任一成立即可起飞。
                bool hasSource = _pressedHolder is not null || (_dragFromStrip && _dragCard is not null);
                if (!_dragging && hasSource &&
                    mm.Position.DistanceTo(_pressPos) >= DragThreshold &&
                    !CombatManager.Instance.IsInProgress && !CombatManager.Instance.IsStarting)
                {
                    BeginDrag();
                }
                if (_dragging && _proxy is not null)
                {
                    GetViewport().SetInputAsHandled();
                    _proxy.GlobalPosition = mm.Position;
                    UpdateFeedback(mm.Position);
                }
            }
        }
        catch { }
    }

    public override void _Process(double delta)
    {
        try
        {
            if (_dragging)
            {
                // 本体会在拖拽中把原卡显示回来，这里每帧压住；同时禁掉网格滚动。
                if (_pressedHolder is not null && Godot.GodotObject.IsInstanceValid(_pressedHolder) &&
                    _pressedHolder.CardNode is not null)
                    _pressedHolder.CardNode.Visible = false;
                SetGridDragging(false);

                if (!Input.IsMouseButtonPressed(MouseButton.Left)) { EndDrag(); return; }
                var mp = GetViewport().GetMousePosition();
                if (_proxy is not null) _proxy.GlobalPosition = mp;
                UpdateFeedback(mp);
            }
            else if (!GuBenchSettings.BenchEnabled)
            {
                LayoutSwitches();   // 关闭态只需跟随窗口重排按钮
            }
            else if (_stripBg is not null)
            {
                // 视口尺寸变化时重排（窗口缩放）
                var r = StripRect();
                if (Math.Abs(_stripBg.Size.Y - r.Size.Y) > 0.5f) { LayoutStrip(); LayoutSwitches(); }
            }
        }
        catch { }
    }

    private void BeginPending(Vector2 pos)
    {
        ClearPending();
        _pressPos = pos;

        // 点在开关按钮上 → 不当作拖卡（否则会把按钮下面的卡拖起来）
        if (_btnBench is not null && Godot.GodotObject.IsInstanceValid(_btnBench) &&
            _btnBench.GetGlobalRect().HasPoint(pos)) return;
        if (_btnBoost is not null && Godot.GodotObject.IsInstanceValid(_btnBoost) &&
            _btnBoost.GetGlobalRect().HasPoint(pos)) return;

        // 先看是不是备置条里的卡
        var stripCard = StripCardAt(pos);
        if (stripCard is not null)
        {
            _dragCard = stripCard;
            _dragFromStrip = true;
            _pressScale = Vector2.One * (CardWidthInStrip * _scale / NCard.defaultSize.X);
            _pressedHolder = null;
            return;
        }

        var holder = HolderAt(pos);
        if (holder?.CardModel is null) return;
        _pressedHolder = holder;
        _dragCard = holder.CardModel;
        _dragFromStrip = false;
        _pressScale = holder.CardNode?.Scale ?? Vector2.One;
    }

    private void ClearPending()
    {
        _pressedHolder = null;
        _dragCard = null;
        _dragFromStrip = false;
    }

    private CardModel? StripCardAt(Vector2 pos)
    {
        if (!StripRect().HasPoint(pos)) return null;
        // 从上层往下找（ZIndex 大的在前）
        for (int i = _stripNodes.Count - 1; i >= 0; i--)
        {
            var node = _stripNodes[i];
            if (!Godot.GodotObject.IsInstanceValid(node) || node.Model is null) continue;
            if (node.GetGlobalRect().HasPoint(pos)) return node.Model;
        }
        // 兜底：卡重叠/缩放后矩形可能算不准，点在条内就取水平方向最近的一张，
        // 保证「在备置条里按下总能拖得动」。
        CardModel? best = null;
        float bestDx = float.MaxValue;
        foreach (var node in _stripNodes)
        {
            if (!Godot.GodotObject.IsInstanceValid(node) || node.Model is null) continue;
            float dx = Math.Abs(node.GlobalPosition.X - pos.X);
            if (dx < bestDx) { bestDx = dx; best = node.Model; }
        }
        return bestDx <= CardWidthInStrip * _scale ? best : null;
    }

    private NCardHolder? HolderAt(Vector2 pos)
    {
        if (_grid is null || !Godot.GodotObject.IsInstanceValid(_grid)) return null;
        foreach (var h in _grid.CurrentlyDisplayedCardHolders)
        {
            if (h is null || !Godot.GodotObject.IsInstanceValid(h)) continue;
            if (!h.Visible || h.CardModel is null) continue;
            if (h.GetGlobalRect().HasPoint(pos)) return h;
        }
        return null;
    }

    private void BeginDrag()
    {
        if (_dragCard is null) return;
        _dragging = true;
        SetGridDragging(false);

        if (_pressedHolder is not null && Godot.GodotObject.IsInstanceValid(_pressedHolder))
        {
            _pressedHolder.SetClickable(false);
            if (_pressedHolder.CardNode is not null) _pressedHolder.CardNode.Visible = false;
        }

        _proxy = NCard.Create(_dragCard);
        if (_proxy is null) { _dragging = false; return; }
        _proxy.MouseFilter = MouseFilterEnum.Ignore;
        this.AddChildSafely(_proxy);
        _proxyOldZ = _proxy.ZIndex;
        _proxy.ZIndex = ProxyZ;
        _proxy.Scale = _pressScale;
        _proxy.UpdateVisuals(PileType.Deck, CardPreviewMode.Normal);
        _proxy.GlobalPosition = GetViewport().GetMousePosition();
    }

    private void UpdateFeedback(Vector2 pos)
    {
        bool inStrip = StripRect().HasPoint(pos);
        bool inCombat = CombatRect().HasPoint(pos);
        bool eligible = (_dragFromStrip && inCombat) || (!_dragFromStrip && inStrip);
        if (_stripLine is not null)
            _stripLine.Color = eligible && inStrip ? CHot : CLine;
        if (_stripHint is not null && _dragCard is not null)
        {
            if (eligible && inStrip) _stripHint.Text = "松手 → 备置（不进战斗）";
            else if (eligible && inCombat) _stripHint.Text = "松手 → 参战";
            else _stripHint.Text = GuBench.Summary(_player);
        }
    }

    private void CompleteDrop(Vector2 pos)
    {
        var card = _dragCard;
        bool fromStrip = _dragFromStrip;
        bool inStrip = StripRect().HasPoint(pos);
        bool inCombat = CombatRect().HasPoint(pos);
        EndDrag();
        if (card is null) return;

        // 只有「跨区」才算有效位移；落回原区什么都不做。
        bool cross = (!fromStrip && inStrip) || (fromStrip && inCombat);
        if (!cross) return;
        if (GuBench.Toggle(_player, card)) Refresh();
        else Refresh();   // 被拒绝也刷一次，把提示语和视觉恢复
    }

    private void EndDrag()
    {
        try
        {
            _dragging = false;
            SetGridDragging(false);
            if (_grid is not null && Godot.GodotObject.IsInstanceValid(_grid))
            {
                foreach (var h in _grid.CurrentlyDisplayedCardHolders)
                {
                    if (h is null || !Godot.GodotObject.IsInstanceValid(h)) continue;
                    h.SetClickable(true);
                    if (h.CardNode is not null) h.CardNode.Visible = true;
                }
            }
            if (_proxy is not null && Godot.GodotObject.IsInstanceValid(_proxy))
            {
                _proxy.ZIndex = _proxyOldZ;
                _proxy.QueueFreeSafely();
            }
            _proxy = null;
            if (_stripLine is not null) _stripLine.Color = CLine;
            ClearPending();
        }
        catch { }
    }

    /// <summary>关掉本体网格的滚动拖拽，避免和我们的卡牌拖拽抢输入。</summary>
    private void SetGridDragging(bool v)
    {
        try
        {
            if (_grid is null || !Godot.GodotObject.IsInstanceValid(_grid)) return;
            AccessTools.Field(typeof(NCardGrid), "_isDragging")?.SetValue(_grid, v);
        }
        catch { }
    }
}