// 升仙·平衡三气小游戏（用户 2026-11-25 计划2）。
// 参考截图：一条横向进度条，游标自动来回移动，点击/空格落定，共玩 3 轮。
// **平衡区位置每轮换**（用户确认）：
//   第1轮 平衡区在中间 → 人气平衡（最左=天气失衡，最右=地气失衡）
//   第2轮 平衡区偏左   → 天气平衡（其余失衡）
//   第3轮 平衡区偏右   → 地气平衡（其余失衡）
// 三轮全部落在平衡区 → 升仙成功（回调 GuAscension.OnSuccess）。
// 任一轮失手 → 本次升仙失败，可再来（不惩罚，用户未指定失败代价）。
//
// ⚠ Godot 派生类必须 partial 且不能嵌套。
#nullable enable
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>升仙流程状态与入口。</summary>
internal static class GuAscension
{
    /// <summary>是否已升仙（空窍→仙窍、仙凡有别生效的依据）。</summary>
    internal static bool Ascended;

    /// <summary>
    /// 升仙失败即死（用户 2026-11-25）：置位后**跳过「被天意做局了」的复活兜底**，
    /// 让本次死亡直接走本体判负。击杀完成后由 GuEcoDeathBlockPatch 复位。
    /// </summary>
    internal static bool ForceDeath;

    private static CanvasLayer? _layer;
    private static GuBalancePanel? _panel;

    /// <summary>打开平衡三气小游戏。已在玩则忽略。</summary>
    internal static void Open(Node anyNode)
    {
        try
        {
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            if (_panel is not null && GodotObject.IsInstanceValid(_panel)) return;
            _layer = new CanvasLayer { Layer = 101 };
            _panel = new GuBalancePanel();
            _layer.AddChild(_panel);
            tree.Root.AddChild(_layer);
            // ok=升仙成功；failed=失衡失败（区别于 ESC 主动放弃）
            _panel.Closed = (ok, failed) =>
            {
                if (_layer is not null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
                _panel = null; _layer = null;
                if (ok) OnSuccess();
                else if (failed) OnFail();
            };
        }
        catch (Exception e) { GD.PrintErr("[升仙] 小游戏打开失败: " + e.Message); }
    }

    private static void OnSuccess()
    {
        Ascended = true;
        // 用户 2026-11-27：升仙纳气吸收的三气越多，福地等级越高、初始自产仙元越多。
        // 3 劫全过即圆满度 3；中途放弃/失手会提前结束，按已过劫数折算。
        try
        {
            int done = Math.Clamp(_panel?.RoundsCleared ?? 3, 0, 3);
            GuFuDi.QiQuality = Math.Clamp(done == 0 ? 1 : done, 1, 3);
            GD.Print("[升仙] 纳气圆满度 " + GuFuDi.QiQuality + "/3 → " + GuFuDi.GradeInfo().grade);
        }
        catch { GuFuDi.QiQuality = 2; }
        GD.Print("[升仙] 三气调和，升仙已成！");
        try { GuXianQiao.Upgrade(); }
        catch (Exception e) { GD.PrintErr("[升仙] 空窍化仙窍失败: " + e.Message); }

        // ★★★ R192（用户实测：「我六转了也升仙了，右键仙窍进入不了福地」）
        //   角色工程装了空窍链时，`GuXianQiao.Upgrade()` 会走 chainMode 直接 return
        //   （六转换发让给链自己），而链的 `GuKongQiao5` 是 `AwaitExternalGate` 外部门形态：
        //   它只在 **Tick 被驱动时** 才检查「已升仙 && 修为够 → Promote」。
        //   升仙小游戏是在 5 转 Tick 里引动的，成功后**没人再驱动链**，于是整局日志里
        //   「晋升 5 → 6 转」一次都没出现，Rank 永远停在 5，右键仙窍被 `GuFuDi.Unlocked` 挡死。
        //   ⇒ 这里升仙成功后立刻驱动一次链结算（链不在则静默），并落盘转数。
        //   ⚠ 驱动点必须放在本方法（升仙成功回调），**不能**放进 GuXianQiao.Upgrade：
        //     链的 MarkAscended 会反射回-call Upgrade，放进去会 Upgrade→Nudge→Promote→
        //     OnPromoted→MarkAscended→Upgrade 自激，且重复 Promote 会重复加生命上限。
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var me = rm is not null && rm.IsInProgress
                ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState())
                : null;
            if (me is not null)
            {
                GuChainNudge.Go(me);   // 链内 Promote 会同步把 GuEconomy.Rank 回写成 6
                // 链没抬起来（修为不够/链不在/换转未完成）时按「升仙已成」兜到六转，
                // 与本文件非链路径 GuXianQiao.cs:152 `Rank = Math.Max(6, Rank)` 同一口径，不是新增数值。
                GuEconomy.Rank = Math.Max(6, GuEconomy.Rank);
                GuEconomy.Save();
                GD.Print("[升仙] 已驱动空窍链补晋升，当前 " + GuEconomy.Rank + " 转");

                // 链的换转是 `RelicCmd.Replace` 异步完成，稍后再补一次对账，
                // 让 Rank 与最终在场的仙窍对齐（此刻身上可能还残留 GuKongQiao5，不能当场 Check）。
                var tree = (Engine.GetMainLoop() as SceneTree)?.Root;
                var timer = tree?.GetTree()?.CreateTimer(0.4);
                if (timer is not null)
                    timer.Timeout += () =>
                    {
                        try
                        {
                            GuChainNudge.Go(me);
                            GuProgress.Check(me);
                            GuEconomy.Save();
                            GD.Print("[升仙] 换转后复查：当前 " + GuEconomy.Rank + " 转，福地" + (GuFuDi.Unlocked ? "已开" : "未开"));
                        }
                        catch (Exception e) { GD.PrintErr("[升仙] 换转后复查失败: " + e.Message); }
                    };
            }
        }
        catch (Exception e) { GD.PrintErr("[升仙] 驱动空窍链晋升失败: " + e.Message); }

        // 用户 2026-11-27：升仙即入福地，立刻展示福地状态
        // （等级／面积／光阴支流／初始自产仙元）。延后一帧再开，避免与小游戏关闭同一帧抢占输入。
        try
        {
            var tree = (Engine.GetMainLoop() as SceneTree)?.Root;
            if (tree is not null)
            {
                var timer = tree.GetTree()?.CreateTimer(0.15);
                if (timer is not null)
                    timer.Timeout += () => { try { GuFuDiPanel.OpenAuto(); } catch { } };
                else GuFuDiPanel.OpenAuto();
            }
        }
        catch (Exception e) { GD.PrintErr("[升仙] 福地自动展示失败: " + e.Message); }
    }

    /// <summary>升仙失败：身死道消，直接死亡、不可复活（用户设定）。</summary>
    private static void OnFail()
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var p = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm?.DebugOnlyGetState());
            var c = p?.Creature;
            if (c is null) { GD.PrintErr("[升仙] 失败但找不到玩家生物，未处决"); return; }
            ForceDeath = true;   // 让复活遗物豁免这一次
            GD.Print("[升仙] 三气失衡，身死道消（不可复活）");
            // force:true 绕过一切防死效应；ShouldDie 补丁也会因 ForceDeath 放行
            _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.Kill(c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[升仙] 失败处决异常: " + e.Message); }
    }
}

/// <summary>
/// 平衡三气面板：横条 + 游标 + 平衡区高亮，3 轮。
/// 左键/空格落定；ESC 放弃本次升仙。
/// </summary>
public sealed partial class GuBalancePanel : Control
{
    /// <summary>回调：(ok=升仙成功, failed=失衡失败)。ESC 主动放弃时两者皆 false，不致死。</summary>
    internal Action<bool, bool>? Closed;

    private int _round;                 // 0..2
    private float _cursor;              // 0..1 当前位置
    private float _dir = 1f;            // 移动方向
    private float _speed = 0.85f;       // 每秒走过的比例
    private bool _landed;               // 本轮已落定
    private double _wait;               // 落定后停顿计时
    private int _hits;                  // 命中轮数
    private bool _done;

    // ── 每秒掉血（用户 2026-11-29）：十绝体 30/秒，其余 5/秒 ──
    private double _drainAcc;           // 秒累加器
    private bool _draining;             // 异步扣血防重入
    private int _hpPerSec = 5;          // 本次劫的每秒流失量（构造时按十绝体定档）
    private bool _hasBody;              // 是否持有十绝体
    private int _drained;               // 累计已流失
    private Label _drain = null!;

    /// <summary>已成功调和的劫数（0~3）。升仙后用于折算福地纳气圆满度。</summary>
    internal int RoundsCleared => Math.Clamp(_hits, 0, 3);

    private Label _title = null!;
    private Label _hint = null!;
    private Label _result = null!;
    private BalanceBar _bar = null!;

    // 每轮平衡区（中心, 半宽）——位置每轮换（用户确认）
    private static readonly (float Center, float Half)[] Zones =
    {
        (0.50f, 0.10f),   // 第1轮：中间 = 人气平衡
        (0.22f, 0.10f),   // 第2轮：偏左 = 天气平衡
        (0.78f, 0.10f),   // 第3轮：偏右 = 地气平衡
    };
    private static readonly string[] ZoneName = { "人气", "天气", "地气" };
    private static readonly string[] LeftName = { "天气失衡", "人气失衡", "天气失衡" };
    private static readonly string[] RightName = { "地气失衡", "地气失衡", "人气失衡" };

    public GuBalancePanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var bg = new ColorRect { Color = new Color(0.04f, 0.03f, 0.06f, 0.95f), MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        _title = MkLabel("平衡三气 · 升仙之劫", 30, new Color(0.83f, 0.69f, 0.22f));
        _title.SetAnchorsPreset(LayoutPreset.TopWide);
        _title.OffsetTop = 60; _title.OffsetBottom = 104;
        AddChild(_title);

        _bar = new BalanceBar { P = this, MouseFilter = MouseFilterEnum.Ignore };
        _bar.SetAnchorsPreset(LayoutPreset.Center);
        _bar.OffsetLeft = -320; _bar.OffsetRight = 320;
        _bar.OffsetTop = -40; _bar.OffsetBottom = 40;
        AddChild(_bar);

        _hint = MkLabel("", 18, new Color(0.8f, 0.78f, 0.72f));
        _hint.SetAnchorsPreset(LayoutPreset.Center);
        _hint.OffsetLeft = -320; _hint.OffsetRight = 320;
        _hint.OffsetTop = 56; _hint.OffsetBottom = 84;
        AddChild(_hint);

        _result = MkLabel("", 22, new Color(0.9f, 0.85f, 0.5f));
        _result.SetAnchorsPreset(LayoutPreset.Center);
        _result.OffsetLeft = -320; _result.OffsetRight = 320;
        _result.OffsetTop = 100; _result.OffsetBottom = 136;
        AddChild(_result);

        // ── 每秒掉血档位：持十绝体 30/秒，其余 5/秒（用户 2026-11-29）──
        _hasBody = ResolveHasBody();
        _hpPerSec = _hasBody ? 30 : 5;
        _drain = MkLabel("", 19, new Color(0.95f, 0.55f, 0.35f));
        _drain.SetAnchorsPreset(LayoutPreset.BottomWide);
        _drain.OffsetTop = -142; _drain.OffsetBottom = -112;
        AddChild(_drain);
        RefreshDrainText();

        var warn = MkLabel("⚠ 失衡或气血耗尽即身死道消 —— 直接死亡，不可复活", 19, new Color(0.92f, 0.35f, 0.3f));
        warn.SetAnchorsPreset(LayoutPreset.BottomWide);
        warn.OffsetTop = -104; warn.OffsetBottom = -76;
        AddChild(warn);

        var esc = MkLabel("空格 / 左键 = 落定　·　ESC = 放弃此劫（不致死）", 15, new Color(0.55f, 0.5f, 0.45f));
        esc.SetAnchorsPreset(LayoutPreset.BottomWide);
        esc.OffsetTop = -70; esc.OffsetBottom = -40;
        AddChild(esc);

        RefreshTexts();
    }

    internal float Cursor => _cursor;
    internal (float C, float H) Zone => Zones[Math.Min(_round, 2)];
    internal bool Landed => _landed;
    internal bool LastHit { get; private set; }

    private void RefreshTexts()
    {
        int r = Math.Min(_round, 2);
        _title.Text = "平衡三气 · 第 " + (_round + 1) + " / 3 劫";
        _hint.Text = "左：" + LeftName[r] + "　　中：" + ZoneName[r] + "平衡　　右：" + RightName[r];
        _bar.QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_done) return;

        // ── 每秒掉血：整个劫期间持续流失（含落定停顿），形成时间压力 ──
        _drainAcc += delta;
        while (_drainAcc >= 1.0)
        {
            _drainAcc -= 1.0;
            if (!_draining) _ = DrainOnce();
        }

        if (_landed)
        {
            _wait -= delta;
            if (_wait <= 0) NextRound();
            return;
        }
        _cursor += _dir * _speed * (float)delta;
        if (_cursor >= 1f) { _cursor = 1f; _dir = -1f; }
        else if (_cursor <= 0f) { _cursor = 0f; _dir = 1f; }
        _bar.QueueRedraw();
    }

    /// <summary>取本地玩家（战斗内外都可取到；小游戏由空窍链在跑图时引动）。</summary>
    private static Player? Me()
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            return MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm?.DebugOnlyGetState());
        }
        catch { return null; }
    }

    /// <summary>是否持有十绝体（决定 30/秒 还是 5/秒）。</summary>
    private static bool ResolveHasBody()
    {
        try { return GuBody.Owned(Me()).Count > 0; }
        catch { return false; }
    }

    private void RefreshDrainText()
    {
        string src = _hasBody ? "十绝体之劫" : "凡躯之劫";
        _drain.Text = "气血翻涌（" + src + "）：每秒流失 " + _hpPerSec + " 点生命　·　已流失 " + _drained;
    }

    /// <summary>
    /// 每秒结算一次失血。刻意不带 Move 位：不被格挡吸收、也不被「受到的招式伤害加成」二次放大。
    /// 扣到 0 即与失衡同路 —— 身死道消、不可复活。
    /// </summary>
    private async Task DrainOnce()
    {
        _draining = true;
        try
        {
            var p = Me();
            var c = p?.Creature;
            if (c is null || c.IsDead || _done) return;

            // 档位每秒重判：劫中若十绝体被熔掉/获得，流失量随之切换
            bool body = GuBody.Owned(p).Count > 0;
            if (body != _hasBody) { _hasBody = body; _hpPerSec = body ? 30 : 5; }

            decimal amount = _hpPerSec;
            // 这一口预计会打死：先置位让复活兜底豁免（与 OnFail 同口径）；
            // 若被免伤类效果（如永生）拦下没死，必须复位，否则会误杀后续正常死亡。
            bool lethal = c.CurrentHp <= amount;
            if (lethal) GuAscension.ForceDeath = true;

            int before = c.CurrentHp;
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), c, amount,
                ValueProp.Unblockable | ValueProp.Unpowered, c, null, null);

            _drained += Math.Max(0, before - c.CurrentHp);
            RefreshDrainText();

            if (c.IsDead) { if (!_done) Finish(false, true); }   // 气血耗尽 → 身死道消
            else if (lethal) GuAscension.ForceDeath = false;
        }
        catch (Exception e) { GD.PrintErr("[升仙] 每秒失血结算失败: " + e.Message); }
        finally { _draining = false; }
    }

    private void Land()
    {
        if (_landed || _done) return;
        var z = Zone;
        LastHit = Math.Abs(_cursor - z.C) <= z.H;
        _landed = true;
        _wait = 0.9;
        if (LastHit) { _hits++; _result.Text = "▸ " + ZoneName[Math.Min(_round, 2)] + "已平"; }
        else _result.Text = "▸ 失衡！此劫未过";
        _bar.QueueRedraw();
    }

    private void NextRound()
    {
        _landed = false;
        _result.Text = "";
        if (!LastHit) { Finish(false, true); return; }   // 失手 → 身死道消
        _round++;
        if (_round >= 3) { Finish(true, false); return; }
        _speed += 0.18f;                           // 每轮更快
        _cursor = 0f; _dir = 1f;
        RefreshTexts();
    }

    private void Finish(bool ok, bool failed)
    {
        _done = true;
        _result.Text = ok ? "══ 三气调和 · 升仙已成 ══"
                          : (failed ? "══ 三气失衡 · 身死道消 ══" : "══ 已放弃此劫 ══");
        _title.Text = ok ? "升仙已成" : (failed ? "身死道消" : "升仙未成");
        // 稍作停顿让玩家看清结果再关
        var t = GetTree().CreateTimer(1.4);
        t.Timeout += () => { var cb = Closed; Closed = null; cb?.Invoke(ok, failed); };
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
        {
            Land();
            AcceptEvent();
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey k || !k.Pressed || k.Echo) return;
        if (k.Keycode == Key.Space) { Land(); GetViewport()?.SetInputAsHandled(); }
        else if (k.Keycode == Key.Escape)
        {
            // ESC = 主动放弃此劫（不致死）；失衡才是身死道消
            var cb = Closed; Closed = null; cb?.Invoke(false, false);
            GetViewport()?.SetInputAsHandled();
        }
    }

    private static Label MkLabel(string text, int size, Color c)
    {
        var l = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", c);
        return l;
    }
}

/// <summary>进度条自绘：左红右蓝两区 + 平衡区高亮 + 白色游标（照参考截图配色）。</summary>
public sealed partial class BalanceBar : Control
{
    internal GuBalancePanel P = null!;

    public override void _Draw()
    {
        if (P is null) return;
        float w = Size.X, h = Size.Y;
        var z = P.Zone;
        float zl = (z.C - z.H) * w, zr = (z.C + z.H) * w;

        // 底色：左半暗红（天气侧）右半暗蓝（地气侧）
        DrawRect(new Rect2(0, 0, w / 2, h), new Color(0.35f, 0.12f, 0.12f));
        DrawRect(new Rect2(w / 2, 0, w / 2, h), new Color(0.12f, 0.18f, 0.38f));
        // 平衡区高亮
        DrawRect(new Rect2(zl, 0, zr - zl, h), new Color(0.18f, 0.42f, 0.28f));
        // 边框
        DrawRect(new Rect2(0, 0, w, h), new Color(0.83f, 0.69f, 0.22f), false, 2f);

        // 游标
        float x = P.Cursor * w;
        Color cc = P.Landed ? (P.LastHit ? new Color(0.4f, 0.95f, 0.5f) : new Color(0.95f, 0.35f, 0.3f)) : Colors.White;
        DrawRect(new Rect2(x - 3, -6, 6, h + 12), cc);
    }
}
