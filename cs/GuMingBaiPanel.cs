// 「仙道杀招 命败」的卡入口 + 改命面板（2026-11-28）。
//
// 分工：GuMingBai.cs = 规则（字段表/定价/校验/落地），GuMingBaiEdit.cs = 意图改写执行件，
//       本文件 = 卡 + 面板（只收集改动，不写任何结算逻辑）。
//
// UI 范式照本模组既有面板（GuQiMenPanel.cs:19-33 的 CanvasLayer(100)+静态开关、
// GuManual.cs:211-240 的三栏 ScrollContainer、GuShaZhao.cs:90-135 的「按钮→异步结算→Refresh」），
// 保持同一套配色与控件写法。
//
// 为什么面板确认时**自己造 PlayerChoiceContext**，而不是用卡的 OnPlay 传进来的那个：
//   卡的 OnPlay 一返回，它的 ctx 就随出牌动作结束；面板是玩家慢慢操作的，
//   提交时可能已经过了几个动作。本项目 GuBody.cs:98 / GuTribulation.cs:100 已用
//   HookPlayerChoiceContext 这套写法验证过，照用。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 命败卡。打出后打开改命面板，在本回合内（不限次数、只要元石够）修改自己/队友/怪物的属性与怪物意图。
/// 目标选择放在面板里而不是 TargetType，因为一张卡要能扫全场，本体的 TargetType 只能给单一目标语义。
///
/// 仙道杀招共有回手（2026-11-28 用户新增需求）：本卡躺在弃牌堆/消耗堆时，
/// 玩家每再打出 3 张别的牌，本卡回到手牌顶端。写法照赛尔号「邪龙勿用」的
/// <c>AfterCardPlayedLate</c>（见 GuXianDaoReturn.cs 里逐字核对过的门闸与调用参数）。
/// </summary>
public sealed class GuMingBaiCard : CardModel
{
    private int _returnCount;
    private bool _returningToHand;

    public GuMingBaiCard() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self) { }

    /// <summary>回手计数器。⚠ 必须公开属性 + setter 里 AssertMutable，本体才会写进存档。</summary>
    [SavedProperty]
    public int GuReturnCount
    {
        get => _returnCount;
        set { AssertMutable(); _returnCount = value; }
    }

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new EnergyVar(1)
    };

    protected override Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        // 不阻塞出牌流程：面板开着的时候这张牌已经结算完了，代价按每次改动实时扣元石。
        GuMingBaiPanel.Open(Owner);
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayedLate(PlayerChoiceContext ctx, CardPlay play)
    {
        if (_returningToHand) return;
        int counter = _returnCount;
        if (!GuXianDaoReturn.Tick(this, play, ref counter))
        {
            if (counter != _returnCount) GuReturnCount = counter;
            return;
        }
        GuReturnCount = counter;
        _returningToHand = true;
        try { await GuXianDaoReturn.ReturnAsync(this); }
        finally { _returningToHand = false; }
    }

    protected override void OnUpgrade() => DynamicVars.Energy.UpgradeValueBy(-1m);
}

/// <summary>改命面板。⚠ Godot 派生类必须 partial 且不能嵌套（本模组 GuShaZhao.cs:33 的既有教训）。</summary>
public sealed partial class GuMingBaiPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuMingBaiPanel? _inst;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    /// <summary>从任意节点开关面板（遗物右键 / 快捷键都走这里）。</summary>
    internal static void Toggle(Node anyNode)
    {
        if (IsOpen) { Close(); return; }
        Player? p = Me();
        if (p is not null) Open(p);
    }

    /// <summary>卡与遗物调这个。me = 出牌的玩家单位。</summary>
    internal static void Open(Creature me)
    {
        try
        {
            if (IsOpen) Close();
            // ⚠ Creature / 卡模型不是 Godot Node，拿不到 GetTree()；Godot 4 用主循环取场景树
            SceneTree? tree = NCombatRoom.Instance?.GetTree() ?? Engine.GetMainLoop() as SceneTree;
            if (tree?.Root is null) return;
            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuMingBaiPanel(me);
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            GD.Print("[命败] 面板已打开");
        }
        catch (Exception e) { GD.PrintErr("[命败] 打开面板失败: " + e.Message); }
    }

    /// <summary>从玩家单位打开（面板内部需要 Player 来造结算上下文）。</summary>
    internal static void Open(Player p)
    {
        Creature? c = p?.Creature;
        if (c is not null) Open(c);
    }

    internal static void Close()
    {
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    private static Player? Me()
    {
        var rm = RunManager.Instance;
        return rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
    }

    // ---------------- 配色（沿用本模组面板） ----------------
    private static readonly Color CGold = new(0.83f, 0.69f, 0.22f);
    private static readonly Color CMute = new(0.62f, 0.56f, 0.45f);
    private static readonly Color CTxt = new(0.90f, 0.86f, 0.76f);
    private static readonly Color CErr = new(1.00f, 0.42f, 0.34f);
    private static readonly Color COk = new(0.55f, 0.86f, 0.52f);

    // ---------------- 状态 ----------------
    private readonly Creature _me;
    private Creature _target;
    private List<GuMingBaiField> _fields = new();

    /// <summary>本张面板内暂存的改动：字段 Key → 玩家设定的目标值。未记录的字段 = 不改。</summary>
    private readonly Dictionary<string, int> _edits = new();

    private VBoxContainer _targetList = null!;
    private VBoxContainer _fieldList = null!;
    private Label _summary = null!;
    private Label _status = null!;
    private Button _confirm = null!;

    // 整窗拖动（2026-11-28 用户需求：面板整体可拖动）。把手 = 顶部标题行。
    private PanelContainer? _box;
    private bool _dragging;
    private Vector2 _dragGrab;

    public GuMingBaiPanel(Creature me)
    {
        _me = me;
        _target = me;
        try { Build(); }
        catch (Exception e) { GD.PrintErr("[命败] 面板构建失败: " + e.Message); }
        RefreshAll();
    }

    // ---------------- 构建 ----------------
    private void Build()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;   // 面板开着时吞掉所有点击，防止误操作战斗

        var dim = new ColorRect
        {
            Color = new Color(0.02f, 0.02f, 0.03f, 0.72f),
        };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        dim.GuiInput += ev => { if (ev is InputEventMouseButton { Pressed: true }) Close(); };
        AddChild(dim);

        var box = new PanelContainer();
        box.SetAnchorsPreset(LayoutPreset.Center);
        box.OffsetLeft = -600; box.OffsetRight = 600;
        box.OffsetTop = -340; box.OffsetBottom = 340;
        var sb = new StyleBoxFlat
        {
            BgColor = new Color(0.09f, 0.07f, 0.06f, 0.98f),
            BorderColor = CGold,
            CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12,
            CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12
        };
        sb.SetBorderWidthAll(3);
        sb.SetContentMarginAll(16);
        box.AddThemeStyleboxOverride("panel", sb);
        AddChild(box);
        _box = box;

        // 拖动手柄（2026-11-28 用户要求「面板整体是可拖动的」）：把标题+副标题包进一个吃输入的 Panel，
        // 按住标题区即可拖动整窗。放在标题区而不是全窗，是为了不干扰下方列表与按钮的正常点击。
        var header = new VBoxContainer
        {
            // 吃掉标题区的点击，不让它穿透到遮罩（否则会触发遮罩的「点空白即关闭」）
            MouseFilter = MouseFilterEnum.Stop
        };
        header.AddThemeConstantOverride("separation", 6);
        box.AddChild(header);

        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 8);
        box.AddChild(v);

        header.AddChild(Mk("── 仙道杀招 · 命败 ──", 24, CGold, HorizontalAlignment.Center));
        header.AddChild(Mk("胜天半子，命由我改。改动按幅度扣元石，可反复修改，直到关闭面板。", 14, CMute, HorizontalAlignment.Center));
        var grip = new Label
        {
            Text = "⠿ 按住标题区可拖动面板 ⠿",
            HorizontalAlignment = HorizontalAlignment.Center,
            Modulate = new Color(CMute.R, CMute.G, CMute.B, 0.85f)
        };
        grip.AddThemeFontSizeOverride("font_size", 12);
        header.AddChild(grip);
        header.GuiInput += OnHeaderGuiInput;
        v.AddChild(new HSeparator());

        var cols = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        cols.AddThemeConstantOverride("separation", 10);
        v.AddChild(cols);

        // 左：目标
        var lbg = new PanelContainer { CustomMinimumSize = new Vector2(236, 0) };
        cols.AddChild(lbg);
        var lv = new VBoxContainer();
        lbg.AddChild(lv);
        lv.AddChild(Mk("目标", 16, CGold, HorizontalAlignment.Left));
        var lscroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        lv.AddChild(lscroll);
        _targetList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _targetList.AddThemeConstantOverride("separation", 4);
        lscroll.AddChild(_targetList);

        // 中：可改字段
        var mbg = new PanelContainer { CustomMinimumSize = new Vector2(452, 0) };
        cols.AddChild(mbg);
        var mv = new VBoxContainer();
        mbg.AddChild(mv);
        mv.AddChild(Mk("可改之处（单价 = 每改一项的元石）", 16, CGold, HorizontalAlignment.Left));
        var mscroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        mv.AddChild(mscroll);
        _fieldList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _fieldList.AddThemeConstantOverride("separation", 3);
        mscroll.AddChild(_fieldList);

        // 右：汇总
        var rbg = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        cols.AddChild(rbg);
        var rv = new VBoxContainer();
        rbg.AddChild(rv);
        rv.AddChild(Mk("改动清单", 16, CGold, HorizontalAlignment.Left));
        _summary = Mk("", 15, CTxt, HorizontalAlignment.Left);
        _summary.SizeFlagsVertical = SizeFlags.ExpandFill;
        _summary.AutowrapMode = TextServer.AutowrapMode.WordSmart;   // 自动换行，且不抢滚轮
        rv.AddChild(_summary);

        _status = Mk("", 15, COk, HorizontalAlignment.Left);
        rv.AddChild(_status);

        var btns = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        btns.AddThemeConstantOverride("separation", 8);
        rv.AddChild(btns);

        var reload = MkBtn("重读");
        reload.Pressed += RefreshAll;
        btns.AddChild(reload);

        _confirm = MkBtn("确认改命");
        _confirm.Pressed += OnConfirm;
        btns.AddChild(_confirm);

        var close = MkBtn("关闭");
        close.Pressed += Close;
        btns.AddChild(close);

        v.AddChild(new HSeparator());
        v.AddChild(Mk("ESC / 点遮罩 = 关闭（未确认的改动作废）　单价：生命2 护甲2 金币3 增益4 消除8 伤害4 次数6 眩晕20", 13, CMute, HorizontalAlignment.Center));
    }

    // ---------------- 刷新 ----------------
    private void RefreshAll()
    {
        try
        {
            _edits.Clear();
            RefreshTargets();
            RefreshFields();
            RefreshSummary();
        }
        catch (Exception e) { Log("面板刷新失败：" + e.Message, false); }
    }

    private void RefreshTargets()
    {
        foreach (Node n in _targetList.GetChildren()) n.QueueFree();
        IReadOnlyList<Creature>? allies = _me.CombatState?.Allies;
        IReadOnlyList<Creature>? foes = _me.CombatState?.Enemies;
        if (allies is null || foes is null) return;

        void Add(Creature c, string tag)
        {
            if (c is null || !c.IsAlive) return;
            var b = new Button
            {
                Text = tag + " " + SafeName(c),
                Alignment = HorizontalAlignment.Left,
                Disabled = ReferenceEquals(c, _target),
            };
            b.AddThemeFontSizeOverride("font_size", 16);
            b.Pressed += () => SelectTarget(c);
            _targetList.AddChild(b);
        }

        foreach (Creature c in allies.Where(x => x.IsPlayer || x.PetOwner is not null))
            Add(c, ReferenceEquals(c, _me) ? "◈" : "◇");
        foreach (Creature c in foes)
            Add(c, "☠");
    }

    private void SelectTarget(Creature c)
    {
        _target = c;
        _edits.Clear();
        _fields = new();
        RefreshTargets();
        RefreshFields();
        RefreshSummary();
    }

    private void RefreshFields()
    {
        foreach (Node n in _fieldList.GetChildren()) n.QueueFree();
        try { _fields = GuMingBaiRules.Build(_me, _target); }
        catch (Exception e) { Log("读取失败：" + e.Message, false); return; }

        if (_fields.Count == 0) _fieldList.AddChild(Mk("这个目标眼下没有可改之处。", 15, CMute, HorizontalAlignment.Left));
        foreach (GuMingBaiField f in _fields) AddFieldRow(f);
    }

    private void AddFieldRow(GuMingBaiField f)
    {
        int cur = CurVal(f);
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(430, 0) };
        row.AddThemeConstantOverride("separation", 4);

        var name = new Label { Text = f.Label, CustomMinimumSize = new Vector2(168, 0) };
        name.AddThemeFontSizeOverride("font_size", 15);
        name.AddThemeColorOverride("font_color", f.RemoveOnly ? CMute : CTxt);
        name.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(name);

        string val = cur == f.Current
            ? "" + f.Current
            : f.Current + " → " + cur;
        var v = new Label
        {
            Text = val,
            CustomMinimumSize = new Vector2(78, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        v.AddThemeFontSizeOverride("font_size", 15);
        v.AddThemeColorOverride("font_color", cur == f.Current ? CMute : CGold);
        v.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(v);

        var rate = new Label { Text = f.Rate + "石", CustomMinimumSize = new Vector2(40, 0) };
        rate.AddThemeFontSizeOverride("font_size", 13);
        rate.AddThemeColorOverride("font_color", CMute);
        rate.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(rate);

        if (f.RemoveOnly)
        {
            row.AddChild(MkHint("改不回去"));   // 派生型数值下一帧就被自己覆盖（银狼可改性判据）
        }
        else if (f.Max <= 1)
        {
            row.AddChild(MkStep(cur >= f.Max ? "撤销" : "改", () => SetVal(f, cur >= f.Max ? f.Current : f.Max)));
        }
        else
        {
            // 2026-11-29 用户要求：不做「－10/－/＋/＋10」步进，改成纯输入数字。
            // 口径照银狼骇入机制——输入即目标绝对值，Clamp 到该字段 [Min,Max] 后走同一条 SetVal 链路。
            row.AddChild(MkSpin(f, cur));
            row.AddChild(MkStep("－", () => Step(f, -1)));
            row.AddChild(MkStep("＋", () => Step(f, +1)));
        }
        _fieldList.AddChild(row);
    }

    /// <summary>
    /// 数字输入框。Enter 与失焦都提交；提交后**不重建控件树**（避免同帧焦点丢失），
    /// 只刷新数值标签与汇总——所以这里手改 v.Text，再调 RefreshSummary。
    /// </summary>
    private LineEdit MkSpin(GuMingBaiField f, int cur)
    {
        var e = new LineEdit
        {
            Text = cur.ToString(),
            CustomMinimumSize = new Vector2(86, 30),
            Alignment = HorizontalAlignment.Center,
            MaxLength = 9
        };
        e.AddThemeFontSizeOverride("font_size", 15);

        void Commit()
        {
            if (!e.IsInsideTree()) return;
            if (!int.TryParse(e.Text.Trim(), out int want))
            {
                e.Text = CurVal(f).ToString();   // 非数字：还原，不清成空
                return;
            }
            want = Math.Clamp(want, f.Min, f.Max);
            if (f.RemoveOnly) { e.Text = CurVal(f).ToString(); return; }
            _edits.Remove(f.Key);
            if (want != f.Current) _edits[f.Key] = want;
            e.Text = want.ToString();
            RefreshSummary();
        }

        e.TextSubmitted += _ => { Commit(); e.ReleaseFocus(); };
        e.FocusExited += Commit;
        return e;
    }

    private void Step(GuMingBaiField f, int delta)
    {
        if (f.RemoveOnly) return;
        int want = Math.Clamp(CurVal(f) + delta, f.Min, f.Max);
        SetVal(f, want);
    }

    private void SetVal(GuMingBaiField f, int want)
    {
        if (want == f.Current) _edits.Remove(f.Key);
        else _edits[f.Key] = want;
        RefreshFields();
        RefreshSummary();
    }

    private int CurVal(GuMingBaiField f) => _edits.TryGetValue(f.Key, out int v) ? v : f.Current;

    private List<GuMingBaiChange> BuildChanges()
    {
        var list = new List<GuMingBaiChange>();
        foreach (GuMingBaiField f in _fields)
        {
            int after = CurVal(f);
            if (after == f.Current) continue;
            list.Add(new GuMingBaiChange(f.Key, f.Current, after));
        }
        return list;
    }

    private void RefreshSummary()
    {
        List<GuMingBaiChange> ch = BuildChanges();
        int cost = GuMingBaiRules.Cost(ch);
        var sb = new System.Text.StringBuilder();
        sb.Append("目标：").Append(SafeName(_target)).Append('\n');
        if (ch.Count == 0) sb.Append("（还没有改动）");
        foreach (GuMingBaiChange c in ch)
        {
            string lab = _fields.FirstOrDefault(x => x.Key == c.Key)?.Label ?? c.Key;
            sb.Append("· ").Append(lab).Append("　").Append(c.Before).Append(" → ").Append(c.After).Append('\n');
        }
        sb.Append('\n')
          .Append("合计 ").Append(cost).Append(" 元石　现有 ").Append(GuEconomy.YuanShi)
          .Append(cost > GuEconomy.YuanShi ? "　（不足）" : "");
        _summary.Text = sb.ToString();
        _confirm.Disabled = ch.Count == 0;
    }

    // ---------------- 提交 ----------------
    private void OnConfirm()
    {
        List<GuMingBaiChange> ch = BuildChanges();
        if (ch.Count == 0) { Log("没有改动。", false); return; }

        string err = GuMingBaiRules.Validate(_me, _target, _fields, ch);
        if (err.Length > 0) { Log(err, false); return; }
        _ = DoApply(ch);
    }

    private async Task DoApply(List<GuMingBaiChange> ch)
    {
        try
        {
            Player? p = _me.Player ?? _me.PetOwner;
            if (p is null) { Log("找不到结算归属，改动未生效。", false); return; }
            var ctx = new HookPlayerChoiceContext(p, LocalContext.NetId ?? 0UL, GameActionType.Combat);
            string err = await GuMingBaiRules.ApplyAsync(ctx, _me, _target, ch);
            if (err.Length > 0) Log(err, false);
            else Log("改命已成，扣 " + GuMingBaiRules.Cost(ch) + " 元石。", true);
        }
        catch (Exception e)
        {
            Log("改命失败：" + e.Message, false);
            GD.PrintErr("[命败] 结算异常: " + e);
        }
        // 无论成败都重读：失败多半正是"状态漂了"，重读后玩家自己决定要不要再改
        RefreshAll();
    }

    private void Log(string msg, bool ok)
    {
        _status.Text = (ok ? "▸ " : "✕ ") + msg;
        _status.AddThemeColorOverride("font_color", ok ? COk : CErr);
    }

    // ---------------- 生命周期 ----------------
    public override void _Process(double delta)
    {
        TickDrag();
        // 战斗结束 / 跑团中止就自动关，避免面板挂在主菜单上
        try
        {
            if (CombatManager.Instance is null || CombatManager.Instance.IsOverOrEnding) Close();
            else if (!_me.IsAlive) Close();
        }
        catch { Close(); }
    }

    // ---------------- 整窗拖动（2026-11-28 用户要求） ----------------
    private Vector2 MousePos()
    {
        // 用自身实例取视口：面板被 QueueFree 后 _Process 不会再跑，这里也不必再走静态 _inst
        Viewport? vp = GetViewport();
        return vp is not null ? vp.GetMousePosition() : Vector2.Zero;
    }

    private void OnHeaderGuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton mb || mb.ButtonIndex != MouseButton.Left) return;
        if (mb.Pressed)
        {
            PanelContainer? b = _box;
            if (b is null) return;
            _dragging = true;
            _dragGrab = MousePos() - b.Position;
        }
        else
        {
            _dragging = false;
        }
    }

    /// <summary>
    /// 位移在 _Process 里按视口鼠标坐标算，不依赖 motion 事件，
    /// 所以指针滑出标题区、甚至滑出面板，拖动也不会中断（不需要 MouseCapture 特性，兼容性好）。
    /// </summary>
    private void TickDrag()
    {
        if (!_dragging) return;
        PanelContainer? b = _box;
        if (b is null || !GodotObject.IsInstanceValid(b)) { _dragging = false; return; }
        if (!Input.IsMouseButtonPressed(MouseButton.Left)) { _dragging = false; return; }

        Vector2 view = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920f, 1080f);
        float keepX = Math.Min(160f, b.Size.X);   // 至少留这么多宽度可见，绝不可能把面板拖丢
        Vector2 want = MousePos() - _dragGrab;
        want.X = Mathf.Clamp(want.X, keepX - b.Size.X, Math.Max(keepX - b.Size.X, view.X - keepX));
        want.Y = Mathf.Clamp(want.Y, 0f, Math.Max(0f, view.Y - 40f));
        b.Position = want;
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            Close();
            GetViewport()?.SetInputAsHandled();
        }
    }

    // ---------------- 小件 ----------------
    private static string SafeName(Creature c)
    {
        string raw;
        try { raw = c.Name?.ToString() ?? ""; }
        catch { return "?"; }
        if (string.IsNullOrWhiteSpace(raw)) return c.GetType().Name;
        // 缺本地化键时本体 LocString.ToString() 直接把「表名.键名」打出来（monsters.GU_SLAVE_PET.name / powers.XXX.title）。
        // 改命盘不能把这种原始键甩给玩家：认出来就换成中文提示（尾巴留 id 方便排查），键补上以后自然走不到这里。
        var m = System.Text.RegularExpressions.Regex.Match(raw, @"^(monsters|powers)\.(.+)\.(name|title)$");
        if (m.Success)
        {
            string id = m.Groups[2].Value;
            return (m.Groups[1].Value == "monsters" ? "未知目标" : "未知状态") + "〔" + id + "〕";
        }
        return raw;
    }

    private static Label Mk(string text, int size, Color c, HorizontalAlignment h)
    {
        var l = new Label { Text = text, HorizontalAlignment = h, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", c);
        return l;
    }

    private static Label MkHint(string text)
    {
        var l = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", 13);
        l.AddThemeColorOverride("font_color", CMute);
        return l;
    }

    private static Button MkStep(string text, Action onPressed)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(46, 30) };
        b.AddThemeFontSizeOverride("font_size", 15);
        b.Pressed += onPressed;
        return b;
    }

    private static Button MkBtn(string text)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(118, 40) };
        b.AddThemeFontSizeOverride("font_size", 17);
        return b;
    }
}
