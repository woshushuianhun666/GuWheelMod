// 蛊界经济·UI 层：元石计数器（原神原石图标），挂在顶部栏金币正下方。
//   右键 = 消耗 1 元石 → +10 真元；左键 = 100 元石 → 1 修为。
//   悬停显示账本与操作说明。常驻 CanvasLayer，按角色显隐。
// ⚠ Godot 派生类必须 partial 且不能嵌套。
#nullable enable
using System;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyLib.HarmonyPatch(typeof(NTopBar), nameof(NTopBar.Initialize))]
public static class GuEcoUiPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterTopBarInit(NTopBar __instance)
    {
        try { GuEcoHud.Ensure(__instance); }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 元石计数器挂载失败: " + e.Message); }
    }
}

// 右键真元遗物：消耗 3 真元 → +1 能量。
// ⚠ BUGFIX 2026-11-25：_GuiInput 声明在基类 NClickableControl 上，NRelicInventoryHolder
// 并未覆写它。之前按子类定位 → Harmony "Undefined target method" → PatchAll 全量回滚
// → 整个模组加载失败（日志可见）。故改挂基类，再用实例类型过滤。
[HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl), "_GuiInput")]
public static class GuEcoRelicRightClickPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool BeforeGuiInput(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl __instance, InputEvent inputEvent)
    {
        try
        {
            if (inputEvent is not InputEventMouseButton mb || !mb.Pressed) return true;
            if (__instance is not MegaCrit.Sts2.Core.Nodes.Relics.NRelicInventoryHolder holder) return true;
            var model = holder.Relic?.Model;
            if (model is null) return true;
            bool left = mb.ButtonIndex == MouseButton.Left;
            bool right = mb.ButtonIndex == MouseButton.Right;
            if (!left && !right) return true;

            // —— 元石遗物（2026-11-27 做成真遗物）——
            if (model is GuYuanShiRelic)
            {
                if (right)
                {
                    var rm0 = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                    var p0 = rm0 is not null && rm0.IsInProgress
                        ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm0.DebugOnlyGetState()) : null;
                    if (GuEconomy.TrySpendYuanShi(p0)) GD.Print("[蛊界经济] 右键元石遗物：-3 元石 → +1 能量");
                    else GD.Print("[蛊界经济] 元石不足 3 或不在战斗中，右键无效");
                }
                else if (GuEconomy.TryBuyXiuWei()) GD.Print("[蛊界经济] 左键元石遗物：-100 元石 → +1 修为");
                else GD.Print("[蛊界经济] 元石不足 100，无法兑换修为");
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }
            // —— 仙元石遗物 ——
            if (model is GuXianYuanShiRelic)
            {
                if (left)
                {
                    if (GuEconomy.TryCondenseXian()) GD.Print("[蛊界经济] 左键仙元石遗物：-1 亿元石 → +1 仙元石");
                    else GD.Print("[蛊界经济] 元石不足 1 亿，无法凝聚仙元石");
                }
                else if (GuEconomy.TryBreakXian()) GD.Print("[蛊界经济] 右键仙元石遗物：-1 仙元石 → +1 亿元石");
                else GD.Print("[蛊界经济] 没有仙元石可散，或元石将溢出");
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 用户 2026-11-27：手册遗物左键开手册——必须放在「只处理右键」的拦截之前，
            // 否则左键会被 return true 提前放行，永远进不到这里。
            if (model is GuManualRelic)
            {
                GuManualPanel.Toggle(holder);   // 手册：左右键都是开手册
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }
            // 道痕谱已拆成独立遗物（用户 2026-11-27）：左右键都开道痕谱
            if (model is GuDaoHenRelic)
            {
                GuDaoHenPanel.Toggle(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 奇门盘（2026-11-28）：左右键都开盘面，同样必须在 `if (!right) return true;` 之前
            if (model is GuQiMenRelic)
            {
                GuQiMenPanel.Toggle(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 成尊劫（2026-11-29 第36轮）：右键开启八转升九转渡劫小游戏
            if (model is GuChengZunRelic)
            {
                if (right) GuChengZunTribulation.Open(holder);
                else GD.Print("[成尊劫] 请右键此遗物开启渡劫");
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 天道·仙道杀招改造（2026-12-01）：右键随时开关，左右键都接管，避免误触发别的分支
            if (model is GuTianDaoRelic)
            {
                bool on = GuModSettings.GetBool(GuTianDaoRules.Key, true);
                GuModSettings.SetValue(GuTianDaoRules.Key, on ? "false" : "true");
                bool now = !on;
                GD.Print("[天道] 右键遗物：" + (now ? "已开启" : "已关闭") + " 仙道杀招改造");
                // 关掉时顺手把已有敌人身上的 BUFF 撤掉，避免"关了还在锁血"
                try
                {
                    if (!now)
                    {
                        var rmTd = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var pTd = rmTd is not null && rmTd.IsInProgress
                            ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rmTd.DebugOnlyGetState()) : null;
                        var st = pTd?.Creature?.CombatState;
                        if (st is not null && pTd?.Creature is not null)
                        {
                            foreach (var foe in GuTianDaoRules.AllFoes(st, pTd.Creature))
                            {
                                if (foe is null || foe.IsDead) continue;
                                try { _ = PowerCmd.Remove<GuTianDaoPower>(foe); } catch { }
                            }
                        }
                    }
                }
                catch (Exception e) { GD.PrintErr("[天道] 撤销 BUFF 失败: " + e.Message); }
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 蛊界配置遗物（2026-12-15 第177轮，用户「可以右键遗物打开这个功能」）：
            //   不依赖 RitsuLib，直接开我方自己的配置面板读写 user://gu_settings.json。
            //   ⚠ 同样必须放在 `if (!right) return true;` 之前，左键才被接管。
            if (model is GuConfigRelic)
            {
                GuConfigPanel.Toggle(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 蛊界万象·控制台遗物（R1027，用户：「你给我发放这个遗物」）：
            //   GuWanxiang 面板本身靠 F1，但它没注册遗物、我方也没有能点开它的遗物，
            //   故补这一件：左右键都走反射打开万象面板，拿不到面板就只打日志提示按 F1。
            //   ⚠ 同样必须放在 `if (!right) return true;` 之前，左键才被接管。
            if (model is GuWanxiangConsoleRelic)
            {
                GuWanxiangConsoleRelic.TogglePanel(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 蛊界书阁（2026-12-21）：左右键都开阅读面板。
            //   ⚠ 同样必须放在 `if (!right) return true;` 之前，左键才被接管。
            if (model is GuNovelRelic)
            {
                try { GuLocInject.EnsureInjected(); } catch { }
                GuNovelPanel.Toggle(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 阵道玉简（2026-12-21 R627/R628）：左右键都开「灵阵推演 · 嵌套轨道工坊」面板——
            // 阵图工坊 / 经典模板 270 条 / 步阵台 / 星图入口 / 代码互通 / 我的阵图，网页全功能。
            //   ⚠ 同样必须在 if (!right) return true; 之前。
            if (model is GuArrayAtlasRelic)
            {
                GuArrayWorkshopPanel.Toggle(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 百世书·天命（2026-12-26 R1031）：左右键都开命格书册——
            //   天命（难度/点数/掷命三次/126 条天赋/十体质/机缘）+ 十八烛 + 百世书（功绩·里程碑·书目）。
            //   用户口径：「百世书做成一个初始遗物，有百世书和天命的所有功能」+「所有角色通用初始遗物」。
            //   ⚠ 同样必须放在 if (!right) return true; 之前，左键才被接管。
            if (model is GuBookOfAgesRelic)
            {
                try { ((GuBookOfAgesRelic)model).EnsureLoc(); } catch { }
                GuBookOfAgesPanel.Toggle(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 蛊界纪事·冒险日志（2026-12-26 R1037）：左右键都开纯日志面板——
            //   用户口径：「蛊界万象里的冒险日志……独立出来单独做成一个所有角色通用初始遗物」。
            //   原来是 F1 开万象面板再点「冒险日志」页签，本件把它单独拎成一个直达入口。
            //   ⚠ 同样必须放在 if (!right) return true; 之前，左键才被接管。
            if (model is GuAdventureLogRelic)
            {
                try { ((GuAdventureLogRelic)model).EnsureLoc(); } catch { }
                GuAdventureLogRelic.TogglePanel(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            // 天机·本命系统（2026-12-26 R1059）：左右键都开系统面板——
            //   用户口径：「这个系统做成通用初始遗物吧」「F6也可以唤出」。
            //   开关走 F6 的同一条路（GuTianJiWiring.Hotkey(5)），两处行为必然一致。
            //   ⚠ 同样必须放在 if (!right) return true; 之前，左键才被接管。
            if (model is GuTianJiRelic)
            {
                try { GuTianJiRelic.RefreshLoc(); } catch { }
                GuTianJiRelic.TogglePanel(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }

            if (!right) return true;   // 以下分支只处理右键
            // 右键仙窍/洞天 → 打开福地面板（用户 2026-11-26）
            // 2026-11-27：新链仙窍（GuXianQiao6..9，在角色 assembly）按类名前缀识别，跨程序集兼容
            // 用户 2026-11-29：仙窍福地只在升仙六转后才开，未到时只提示不开面板
            if (model is GuXianQiaoRelic || model.GetType().Name.StartsWith("GuXianQiao", StringComparison.Ordinal))
            {
                if (!GuFuDi.Unlocked)
                {
                    GD.Print("[福地] 尚未升仙六转（当前 " + GuEconomy.Rank + " 转），仙窍福地未开");
                    GuFuDiPanel.NotifyLocked(holder);
                    holder.GetViewport()?.SetInputAsHandled();
                    return false;
                }
                GuFuDiPanel.Toggle(holder);
                holder.GetViewport()?.SetInputAsHandled();
                return false;
            }
            if (!model.GetType().Name.EndsWith("ExtraResourceRelic", StringComparison.Ordinal)) return true;
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var p = rm is not null && rm.IsInProgress
                ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState())
                : null;
            if (!GuWheelChars.IsWuji(p)) return true;
            if (GuEconomy.TrySpendZhenYuanForEnergy(p))
                GD.Print("[蛊界经济] 右键真元遗物：-3 真元 → +1 能量");
            else
                GD.Print("[蛊界经济] 真元不足 3，右键无效");
            holder.GetViewport()?.SetInputAsHandled();
            return false;   // 吞掉右键，不再走本体点击
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 遗右键钩子失败: " + e.Message); return true; }
    }
}

internal static class GuEcoHud
{
    private static CanvasLayer? _layer;
    internal static GuYuanShiCounter? Counter;
    internal static GuXianYuanShiCounter? XianCounter;

    /// <summary>
    /// 2026-11-27：元石/仙元石改为**真遗物**（见 GuCurrencyRelics.cs，遗物栏天然等大、自动分离），
    /// HUD 自绘计数器不再挂载。保留空实现以免 NTopBar 补丁报错，老代码引用不受影响。
    /// </summary>
    internal static void Ensure(NTopBar topBar)
    {
        // 不再创建 CanvasLayer / 计数器（用户两轮反馈"没独立出来"后确认要做成遗物）
    }
}

/// <summary>
/// 仙元石计数器（第三种货币，1 仙元石 = 1 亿元石）。位置在元石计数器**右侧水平并排**。
/// 左键：1 亿元石 → 凝 1 仙元石；右键：1 仙元石 → 散作 1 亿元石。
/// </summary>
public sealed partial class GuXianYuanShiCounter : Control
{
    private TextureRect _icon = null!;
    private Label _count = null!;
    private Label _sub = null!;
    private NTopBar? _topBar;

    public GuXianYuanShiCounter()
    {
        MouseFilter = MouseFilterEnum.Stop;
        // 2026-11-27 用户要求：仙元石图片要和元石图片**一样大**、两个各自独立不贴合
        // → 容器/图标尺寸与元石计数器完全一致（120×40 / 30×30）
        CustomMinimumSize = new Vector2(120, 40);
        Size = new Vector2(120, 40);

        _icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(30, 30),
            Size = new Vector2(30, 30),
            Position = new Vector2(0, 4),
            MouseFilter = MouseFilterEnum.Ignore
        };
        try
        {
            var tex = GD.Load<Texture2D>("res://images/gu_xianyuan.png");
            if (tex is not null) _icon.Texture = tex;
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 仙元石图标加载失败: " + e.Message); }
        AddChild(_icon);

        _count = new Label { Position = new Vector2(34, 4), MouseFilter = MouseFilterEnum.Ignore };
        _count.AddThemeFontSizeOverride("font_size", 20);
        _count.AddThemeColorOverride("font_color", new Color(0.72f, 0.85f, 1f));
        AddChild(_count);

        _sub = new Label { Position = new Vector2(34, 25), MouseFilter = MouseFilterEnum.Ignore };
        _sub.AddThemeFontSizeOverride("font_size", 11);
        _sub.AddThemeColorOverride("font_color", new Color(0.6f, 0.65f, 0.8f));
        AddChild(_sub);

        GuEconomy.Changed += Refresh;
        Refresh();
    }

    internal void Rebind(NTopBar topBar) => _topBar = topBar;

    // ★R860：`RunManager.Instance / LocalContext.GetMe / IsWuji` 这一串每帧都做没必要（角色不会每帧变），
    //   改成 0.25 秒查一次；位置跟随仍每帧（元石计数器会动）。
    private double _whoAcc;
    private bool _wujiCached;

    public override void _Process(double delta)
    {
        _whoAcc += delta;
        if (_whoAcc >= 0.25)
        {
            _whoAcc = 0;
            try
            {
                bool wuji = false;
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var player = rm is not null && rm.IsInProgress
                    ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState())
                    : null;
                wuji = GuWheelChars.IsWuji(player);
                _wujiCached = wuji;
            }
            catch { _wujiCached = false; }
            Visible = _wujiCached;
        }
        if (!_wujiCached) return;
        try
        {
            // 2026-11-27 用户要求：与元石计数器**水平并排、各自独立**，不再上下紧贴
            // （间距 44px，两者同宽 120，视觉上彻底分开）
            var ys = GuEcoHud.Counter;
            if (ys is not null && GodotObject.IsInstanceValid(ys) && ys.Visible)
                GlobalPosition = ys.GlobalPosition + new Vector2(ys.Size.X + 44, 0);
            else
            {
                var gold = _topBar?.Gold;
                if (gold is not null && GodotObject.IsInstanceValid(gold))
                    GlobalPosition = gold.GlobalPosition + new Vector2(gold.Size.X + 44, 0);
            }
        }
        catch { }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton mb || !mb.Pressed) return;
        if (mb.ButtonIndex == MouseButton.Left)
        {
            if (!GuEconomy.TryCondenseXian())
                GD.Print("[蛊界经济] 元石不足 1 亿，无法凝聚仙元石");
            AcceptEvent();
        }
        else if (mb.ButtonIndex == MouseButton.Right)
        {
            if (!GuEconomy.TryBreakXian())
                GD.Print("[蛊界经济] 没有仙元石可散，或元石将溢出");
            AcceptEvent();
        }
    }

    private void Refresh()
    {
        _count.Text = GuEconomy.XianYuanShi.ToString();
        _sub.Text = "仙元石 · 左凝右散";
    }

    public override void _ExitTree() => GuEconomy.Changed -= Refresh;
}

public sealed partial class GuYuanShiCounter : Control
{
    private TextureRect _icon = null!;
    private Label _count = null!;
    private Label _xiuwei = null!;
    private PanelContainer _tip = null!;
    private Label _tipText = null!;
    private NTopBar? _topBar;

    public GuYuanShiCounter()
    {
        MouseFilter = MouseFilterEnum.Stop;
        CustomMinimumSize = new Vector2(120, 40);
        Size = new Vector2(120, 40);

        _icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(30, 30),
            Size = new Vector2(30, 30),
            Position = new Vector2(0, 4),
            MouseFilter = MouseFilterEnum.Ignore
        };
        try
        {
            var tex = GD.Load<Texture2D>("res://images/gu_yuanshi.png");
            if (tex is not null) _icon.Texture = tex;
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 元石图标加载失败: " + e.Message); }
        AddChild(_icon);

        _count = new Label { Position = new Vector2(34, 6), MouseFilter = MouseFilterEnum.Ignore };
        _count.AddThemeFontSizeOverride("font_size", 20);
        _count.AddThemeColorOverride("font_color", new Color(0.95f, 0.85f, 0.4f));
        AddChild(_count);

        _xiuwei = new Label { Position = new Vector2(34, 26), MouseFilter = MouseFilterEnum.Ignore };
        _xiuwei.AddThemeFontSizeOverride("font_size", 12);
        _xiuwei.AddThemeColorOverride("font_color", new Color(0.7f, 0.8f, 0.95f));
        AddChild(_xiuwei);

        // 悬停说明框
        _tip = new PanelContainer { Visible = false, MouseFilter = MouseFilterEnum.Ignore, ZIndex = 50 };
        var sb = new StyleBoxFlat { BgColor = new Color(0.08f, 0.07f, 0.1f, 0.95f), CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8 };
        sb.SetBorderWidthAll(1);
        sb.BorderColor = new Color(0.83f, 0.69f, 0.22f);
        sb.SetContentMarginAll(10);
        _tip.AddThemeStyleboxOverride("panel", sb);
        _tipText = new Label { MouseFilter = MouseFilterEnum.Ignore };
        _tipText.AddThemeFontSizeOverride("font_size", 14);
        _tipText.AddThemeColorOverride("font_color", new Color(0.92f, 0.9f, 0.85f));
        _tip.AddChild(_tipText);
        AddChild(_tip);

        MouseEntered += () => { RefreshTip(); _tip.Visible = true; };
        MouseExited += () => _tip.Visible = false;

        GuEconomy.Changed += Refresh;
        Refresh();
    }

    internal void Rebind(NTopBar topBar) => _topBar = topBar;

    // ★R866：仙元石计数器（GuXianYuanShiCounter）已在 R860 节流到 0.25 秒，这里是另一个节点，
    //   原来仍每帧跑 RunManager.Instance + LocalContext.GetMe + IsWuji（两处重复同一件事）。
    //   角色不会每帧变 ⇒ 同样 0.25 秒查一次；位置跟随仍每帧（计数器会动）。
    private double _whoAcc = 999;
    private bool _wujiCached;

    public override void _Process(double delta)
    {
        // 跟随金币节点位置（正下方），并按角色显隐
        _whoAcc += delta;
        if (_whoAcc >= 0.25)
        {
            _whoAcc = 0;
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var player = rm is not null && rm.IsInProgress
                    ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState())
                    : null;
                _wujiCached = GuWheelChars.IsWuji(player);
            }
            catch { _wujiCached = false; }
            Visible = _wujiCached;
        }
        if (!_wujiCached) return;

        try
        {
            var gold = _topBar?.Gold;
            if (gold is not null && GodotObject.IsInstanceValid(gold))
                GlobalPosition = gold.GlobalPosition + new Vector2(0, gold.Size.Y + 4);
        }
        catch { }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton mb || !mb.Pressed) return;
        if (mb.ButtonIndex == MouseButton.Right)
        {
            // 右键元石：消耗 1 元石 → +10 真元
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var p = rm is not null && rm.IsInProgress
                ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState())
                : null;
            if (!GuEconomy.TrySpendYuanShi(p))
                GD.Print("[蛊界经济] 元石不足 3 或不在战斗中，右键无效");
            AcceptEvent();
        }
        else if (mb.ButtonIndex == MouseButton.Left)
        {
            // 左键：100 元石 → 1 修为
            if (!GuEconomy.TryBuyXiuWei())
                GD.Print("[蛊界经济] 元石不足 100，无法兑换修为");
            AcceptEvent();
        }
    }

    private void Refresh()
    {
        _count.Text = GuEconomy.YuanShi.ToString();
        _xiuwei.Text = GuEconomy.Rank + " 转 · 修为 " + GuEconomy.XiuWei + " · 寿元 " + GuEconomy.ShouYuan;
        if (_tip.Visible) RefreshTip();
    }

    private void RefreshTip()
    {
        _tipText.Text = "元石 " + GuEconomy.YuanShi + "　" + GuEconomy.Rank + " 转 · 修为 " + GuEconomy.XiuWei + "\n"
            + "右键元石：3 元石 → 1 能量\n"
            + "左键：100 元石 → 1 修为\n"
            + "每回合 +1 真元 · 每 6 张牌 +1 元石\n"
            + "3 真元自动转 1 能量 · 剩余 1 能量转 3 真元\n"
            + "右键真元遗物：3 真元 → 1 能量\n"
            + "每前进一层：修为+1 · 寿元-1 · 受2点伤(不致死)\n"
            + "战死：寿元-25 · 上限-25 · 复活并前进下一层\n"
            + "寿元归零：游戏失败\n"
            + "战斗结束真元 10:1 折元石 · 金币等额送元石\n"
            + "低转卡牌增伤 ×（转数−卡牌转数）：需持有十绝体\n"
            + "怪物转数 = 玩家转数±1；受伤倍率 = 怪物转数 − 玩家转数";
        _tip.Position = new Vector2(0, Size.Y + 6);
    }

    public override void _ExitTree()
    {
        GuEconomy.Changed -= Refresh;
    }
}

