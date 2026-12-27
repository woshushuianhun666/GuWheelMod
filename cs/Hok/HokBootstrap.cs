// 王者荣耀装备系统 · 接入引导（第 198 轮，2026-12-16）
//
// ── 为什么需要这一层 ──
//   原版 hok_equip 是**独立模组**：自己的 ModEntry(Node) 负责装 Harmony、挂事件桥、抓 B 键。
//   现在整套并进 GuWheelMod，入口只能有一个 —— 所以 Node 版入口删掉，改成静态 Install()，
//   由 ModEntry.Initialize() 在音乐盒之后调用（同样刻意绕开 Harmony 白名单，理由同音乐盒：
//   白名单按类名过滤，这里 5 条补丁的类名不在 Group1/2/3，进白名单会被静默跳过）。
//
// ── 三件事 ──
//   ① HokPatches.Install()          自己的 Harmony 实例（id = hokequip.patches），逐条挂、错一条不连坐
//   ② HokCombatEventBridge.Install()战斗开始/结束事件（反射，找不到就靠补丁驱动）
//   ③ HokKeyNode                    常驻节点，抓 B 键开商店（原来在 ModEntry._Input 里）
//
// ── 降级保证 ──
//   三步各自 try/catch，任何一步失败只打日志：商店打不开但不会影响蛊界本体。
#nullable enable
namespace GuZhenRenWujiGuzhenrenChar.Hok;

public static class HokBootstrap
{
    private static bool _installed;
    private static HokKeyNode? _keyNode;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        try { Patches.HokPatches.Install(); }
        catch (Exception e) { Core.HokLog.Warn("补丁安装异常（已跳过）：" + e.Message); }

        try { Core.HokCombatEventBridge.Install(); }
        catch (Exception e) { Core.HokLog.Warn("战斗事件桥异常（已跳过）：" + e.Message); }

        try { AttachKeyNode(); }
        catch (Exception e) { Core.HokLog.Warn("B 键节点挂载失败（已跳过）：" + e.Message); }

        Core.HokLog.Info("装备与经济系统已并入蛊界转盘：83 件装备 / 6 格 / B 键商店（买卖、合成、复活甲）");
    }

    private static void AttachKeyNode()
    {
        if (_keyNode is not null) return;
        var tree = Engine.GetMainLoop() as SceneTree;
        if (tree?.Root is null) return;
        _keyNode = new HokKeyNode { Name = "GuHokKeyNode" };
        tree.Root.AddChild(_keyNode, forceReadableName: false, Node.InternalMode.Disabled);
        Core.HokLog.Info("B 键节点已挂到 /root（GuHokKeyNode）：战斗中按 B 开关装备商店");
    }
}

/// <summary>常驻输入节点：战斗里按 B 开/关王者式装备商店。</summary>
public partial class HokKeyNode : Node
{
    private ulong _lastToggleMs;
    private double _hudAcc;
    private double _tickAcc;   // ★R860：工资结算节流累加器（0.1 秒一次）

    /// <summary>2026-12-17：HUD 幂等挂载（装备按钮 + 6 格装备栏）。挂了以后即使 B 键被挡，也有鼠标入口。</summary>
    public override void _Process(double delta)
    {
        // ★R313：王者式「工资」——只要在一局里（抓到玩家），每秒按 120 金/分进账。
        //   放这里而不是战斗钩子，是因为回合制里没有稳定时钟，`_Process` 是唯一可信的秒表。
        // ★R860：原来每帧先求值 Core.HokApi.LocalPlayer() 再传给 Tick（Tick 内部才判系统开关），
        //   等于系统关着也每帧做一次反射取玩家。改成先判开关，关着就完全不碰。顺带把 Tick 降到每 0.1 秒一次
        //   （工资按秒结算，0.1 秒精度足够，省 6 倍的每帧开销）。
        _tickAcc += delta;
        if (_tickAcc < 0.1) goto hud;
        double tickDelta = _tickAcc;
        _tickAcc = 0;
        try
        {
            if (Core.HokEquipConfig.SystemOn)
                Core.HokEconomy.Tick(tickDelta, Core.HokApi.LocalPlayer());
        }
        catch { }

    hud:

        _hudAcc += delta;
        if (_hudAcc < 0.5) return;
        _hudAcc = 0;
        try { UI.HokHudBar.Ensure(); } catch { }
    }

    public override void _Input(InputEvent @event) => HandleKey(@event);

    /// <summary>2026-12-17 兜底：_Input 被上游 SetInputAsHandled 吃掉时（卡片界面/弹窗抢输入），
    /// 未处理阶段还能抓到 B —— 诊断里「日志有挂载、0 条 B 键按下」就是这条缺失造成的。</summary>
    public override void _UnhandledKeyInput(InputEvent @event) => HandleKey(@event);

    private void HandleKey(InputEvent @event)
    {
        try
        {
            if (@event is not InputEventKey k || !k.Pressed || k.Echo) return;

            // R296：主动装备（辉月/纯净苍穹/逐日之弓…）的键盘兜底 —— F1~F6 对应主动件第 1~6 个。
            // 鼠标按钮在 HUD 上，但战斗界面有一层吃输入的全屏 Control，万一按钮点不到，键盘还能放技能。
            if (k.Keycode >= Key.F1 && k.Keycode <= Key.F6)
            {
                UseActiveByIndex((int)(k.Keycode - Key.F1));
                return;
            }

            if (k.Keycode != Key.B) return;

            // _Input 与 _UnhandledKeyInput 可能对同一次按键各触发一次，250ms 内只认一次
            var now = Time.GetTicksMsec();
            if (now - _lastToggleMs < 250) return;

            var hasPlayer = Core.HokApi.LocalPlayer() != null;
            Core.HokLog.Info($"B 键按下（抓到玩家={hasPlayer}，InCombat={Core.HokApi.InCombat}）");

            // ★2026-12-16 修：原来这里写的是 `if (!InCombat) return;`，而 InCombat 只有
            //   官方 CombatStarted 事件能置真 —— 0.115 上那个事件根本不存在（反射实测），
            //   于是 InCombat 恒 false，**按 B 永远被这行挡掉，商店一辈子打不开**。
            //   现在改成「抓到玩家就放行」，并把被挡的原因打进日志（以前静默 return，查不出来）。
            // ★R313：总开关（设置页 / 蛊界配置台「王者装备与经济系统」）关掉时整套系统不工作
            if (!Core.HokEquipConfig.SystemOn)
            {
                WarnOnce("B 键：装备与经济系统已在设置里关闭（hok_system_enabled=false）");
                return;
            }

            if (!Core.HokEquipConfig.Current.ShopEnabled
                || !GuZhenRenWujiGuzhenrenChar.GuModSettings.GetBool("hok_shop_enabled", true))
            {
                WarnOnce("B 键：商店开关关闭（hok_equip.json 的 ShopEnabled=false）");
                return;
            }

            var player = Core.HokApi.LocalPlayer();
            if (player == null)
            {
                WarnOnce("B 键：还没抓到本地玩家（不在战斗里 / 开战挂点没跑），本次不开商店");
                return;
            }

            var tree = GetTree();
            var parent = tree?.Root as Node ?? (Node)this;
            UI.HokShopState.Toggle(parent);
            _lastToggleMs = now;
            GetViewport()?.SetInputAsHandled();
        }
        catch (Exception e)
        {
            Core.HokLog.Warn("B 键处理异常：" + e.Message);
        }
    }

    private static bool _gateWarned;

    /// <summary>按序号（0 起）用掉第 N 件主动装备，F1~F6 走的这条。</summary>
    private void UseActiveByIndex(int idx)
    {
        try
        {
            if (!Core.HokApi.InCombat) return;
            var actives = new List<string>();
            foreach (var d in Core.HokEquipEngine.Instance.Equipped)
                if (d != null && d.IsActive) actives.Add(d.Id);
            if (idx < 0 || idx >= actives.Count) return;
            var msg = Core.HokActiveOps.Use(actives[idx]);
            if (!string.IsNullOrEmpty(msg)) Core.HokLog.Info("[Hok] " + msg);
            GetViewport()?.SetInputAsHandled();
        }
        catch (Exception e) { Core.HokLog.Warn("主动装备按键失败：" + e.Message); }
    }

    private static void WarnOnce(string msg)
    {
        if (_gateWarned) return;
        _gateWarned = true;
        Core.HokLog.Warn(msg);
    }
}