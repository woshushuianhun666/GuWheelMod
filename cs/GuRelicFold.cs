// 蛊界·遗物栏折叠隐藏（2026-11-30 第 47 轮，用户需求：
//   「参考我电脑中杀戮尖塔遗物折叠隐藏 MOD 的代码，为我们模组也制作这个功能」）
//
// ── 研究了哪两个模组（静态研读，未复用其代码）──
//   · RelicFold「遗物折叠」工坊 3747600443 v1.1.4（作者 一条鱼丸_）：dll 28,672 B，无 pck，零依赖。
//     **克隆重建路线**：折叠时把本体遗物条目 HideOriginalHolders 藏掉，再用
//     `NRelicInventoryHolder.Create(model)` 克隆一整套塞进自建 ScrollContainer + HBoxContainer，
//     实现「折叠后仍是单行可横向滚动」。代价极大：要反射调本体私有回调
//     OnRelicClicked / OnRelicFocused / OnRelicUnfocused（否则点图标打不开详情屏）、
//     一切重建要挂 SceneTree.ProcessFrame 延一帧、`_suspendEnforce` 布尔闸防自激、
//     `EnforceFold` 每次比对「克隆数==本体数 且 容器还挂在自己下面」不对就整体重来。
//     单文件 NRelicInventoryPatch.cs 423 行，是全模组最难的一份。
//   · DixieRelicSort「遗物整理」工坊 3779056963 v0.4.2（作者 地斜）：dll 41,472 B，无 pck，
//     依赖 STS2-RitsuLib ≥0.5.10。**整栏隐藏路线**：`ToggleFold` 只把 `NRelicInventory.Visible`
//     取反（一个 bool 完事），代价是折叠期间完全看不到图标，用「新遗物临时展开 5 秒」补偿。
//     它的其它可借点：可拖动按钮（GuiInput 里按住 100ms 后移动才算拖动、松手位移 >4px 存位置）、
//     `ShowImmediately`/`AnimShow` 后缀「对抗本体」（本体获得遗物时会强制显示遗物栏）、
//     `NSubmenuStack.Push/Pop` 后缀藏按钮（免得浮在设置面板上）、新遗物 `modulate:a` 呼吸闪烁。
//   ★两个模组的 buff 注册表都是空的（powers=0），没有任何 Power 类、不碰数值：
//     这条线的价值 100% 在 Godot 控件树操作与 Harmony 打法，不产出机制/数值借鉴。
//
// ── 我们选哪条，为什么 ──
//   选 **整栏 Visible 取反**（DixieRelicSort 路线）。理由：
//   蛊界模组本身已有一套遗物栏交互在跑（右键分流 GuEcoRelicRightClickPatch 挂
//   NClickableControl._GuiInput、十绝体点击放大、仙元石图标 Reparent 到金币旁），
//   克隆重建会产生「第二套 holder」，上述每一个交互点都得跟着克隆体再实现一遍，
//   任何一个漏掉就是"点了没反应"，且和本体刷新天然打架。
//   整栏隐藏只动一个 Visible，与已装的所有遗物交互零冲突、可随时回退。
//
// ── 与参考实现的三处差异（不是照抄）──
//   1. **配置复用蛊界自己的**：状态存 `user://gu_settings.json`（走 GuModSettings），
//      不再单开一份 gu_relic_ui.json —— 用户已经习惯改一个文件，多一个文件只是多一处要维护。
//   2. **折叠态不能真的全盲**：除了「新遗物临时展开 5 秒」，还加了一条**紧凑摘要**
//      ——折叠时在按钮旁显示「遗物 N」，N 是当前持有数量，让人知道栏里有东西、有多少。
//   3. **不依赖 RitsuLib**：热键自己 patch，持久化自己写，框架不在场也能用。
//
// ── 已知取舍（如实记录，与参考模组同样的瑕疵）──
//   · 折叠＝整栏不可见，折叠期间看不到遗物图标本体（靠 5 秒临时展开 + 数量摘要补偿）。
//   · 排序只重排 Godot 子节点顺序，不动本体 `_relicNodes` 列表 ⇒ 遗物详情屏的左右翻页顺序、
//     手柄焦点邻居顺序仍按「获得顺序」，与视觉顺序可能不一致（不影响任何数值与效果）。
//   · 仙元石图标被 GuXianYuanShiAnchorPatch Reparent 去了金币容器，已不在遗物栏里，
//     因此**不参与遗物栏排序**，也不受折叠影响（它本来就该独立于遗物栏，符合用户原意）。
#nullable enable
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>折叠/排序的全部状态与开关。真值一律落在 gu_settings.json，不引第三方框架。</summary>
internal static class GuRelicUiSettings
{
    // ── 配置键（与 GuModSettings 同一份 JSON）──
    internal const string KeyFolded = "relic_ui_folded";
    internal const string KeySortMode = "relic_ui_sort";
    internal const string KeyBtnX = "relic_ui_btn_x";
    internal const string KeyBtnY = "relic_ui_btn_y";
    internal const string KeyFlash = "relic_ui_flash";
    internal const string KeyTempShow = "relic_ui_temp_show";

    /// <summary>是否处于折叠态。默认不折叠（保持用户原本的界面）。</summary>
    internal static bool Folded
    {
        get => Flag(KeyFolded, false);
        set => GuModSettings.SetValue(KeyFolded, value ? "true" : "false");
    }

    /// <summary>排序方式。取值见 <see cref="GuRelicSortModes"/>。默认 rarity。</summary>
    internal static string SortMode
    {
        get
        {
            string v = GuModSettings.GetValue(KeySortMode);
            return GuRelicSortModes.IsValid(v) ? v : GuRelicSortModes.Rarity;
        }
        set => GuModSettings.SetValue(KeySortMode, value);
    }

    internal static float ButtonX
    {
        get => Number(KeyBtnX, 290f);
        set => GuModSettings.SetValue(KeyBtnX, value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
    }

    internal static float ButtonY
    {
        get => Number(KeyBtnY, 33f);
        set => GuModSettings.SetValue(KeyBtnY, value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>新遗物图标呼吸闪烁。默认开。</summary>
    internal static bool FlashNewRelics
    {
        get => Flag(KeyFlash, true);
        set => GuModSettings.SetValue(KeyFlash, value ? "true" : "false");
    }

    /// <summary>折叠时获得新遗物临时展开 5 秒。默认开（否则折叠期拿了遗物完全无感）。</summary>
    internal static bool TempShowWhileFolded
    {
        get => Flag(KeyTempShow, true);
        set => GuModSettings.SetValue(KeyTempShow, value ? "true" : "false");
    }

    private static bool Flag(string key, bool fallback)
    {
        string v = GuModSettings.GetValue(key);
        if (string.IsNullOrEmpty(v)) return fallback;
        return v.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "on" => true,
            "0" or "false" or "no" or "off" => false,
            _ => fallback,
        };
    }

    private static float Number(string key, float fallback)
    {
        string v = GuModSettings.GetValue(key);
        if (string.IsNullOrWhiteSpace(v)) return fallback;
        return float.TryParse(v, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var f)
            ? Mathf.Clamp(f, -4000f, 8000f)     // 防止手改出离谱值把按钮扔出屏幕
            : fallback;
    }
}

/// <summary>排序方式常量与显示名。第 5 档「按道痕流派」是蛊界独有（两个参考模组都没有）。</summary>
internal static class GuRelicSortModes
{
    internal const string Acquired = "acquired";
    internal const string Rarity = "rarity";
    internal const string RarityDesc = "rarity_desc";
    internal const string Pool = "pool";
    internal const string Effect = "effect";
    internal const string Dao = "dao";

    /// <summary>Ctrl+T 的循环顺序。第 1 档固定「获得顺序」= 不重排，可随时一键回到原始样子。</summary>
    internal static readonly string[] Cycle = [Acquired, Rarity, RarityDesc, Pool, Effect, Dao];

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        [Acquired] = "按获得顺序（不重排）",
        [Rarity] = "按稀有度（高→低）",
        [RarityDesc] = "按稀有度（低→高）",
        [Pool] = "按卡池类别",
        [Effect] = "按效果类型",
        [Dao] = "按道痕流派",
    };

    internal static bool IsValid(string v) => Array.IndexOf(Cycle, v) >= 0;

    internal static string Name(string v) => Names.TryGetValue(v, out var n) ? n : v;

    internal static string Next(string current)
    {
        int i = Array.IndexOf(Cycle, current);
        return Cycle[(i + 1 + Cycle.Length) % Cycle.Length];
    }
}

// ══════════════════════════════════════════════════════════════════════
// 一、折叠：整栏 Visible 取反 + 可拖动按钮 + 数量摘要
// ══════════════════════════════════════════════════════════════════════

/// <summary>
/// 在 NGlobalUi 初始化后注入折叠按钮。
///
/// 挂 `NGlobalUi.Initialize` 而不是 `NGame._Ready`：本体 `NRun._Ready` 里每开一局都会
/// `GlobalUi.Initialize(_state)`（NRun.cs:87），所以挂这里天然覆盖「重开一局」「读档进局」。
/// **不在 initialize 里同步建控件树之外的重活**：本方法只 new 一个 Button 并设位置，
/// 不枚举模型、不读 Description（第 20 轮「点标准模式卡死」的教训：UI 生命周期回调里做全量枚举会死锁）。
/// </summary>
[HarmonyPatch(typeof(NGlobalUi), "Initialize")]
public static class GuRelicFoldPatch
{
    private const float BtnW = 44f;
    private const float BtnH = 30f;
    private const double DragHoldMs = 100.0;   // 按住 100ms 后移动才算拖动，避免点击被误判为拖动
    private const float ClickSlopPx = 4f;      // 松手位移 ≤4px 视为点击（学参考模组阈值）
    private const double TempShowSec = 5.0;

    private static Button? _btn;
    private static Label? _count;
    private static bool _down;
    private static ulong _pressMs;
    private static Vector2 _pressPos;
    private static SceneTreeTimer? _tempTimer;
    /// <summary>临时展开中：期间隐藏按钮上的「折」字样提示会变，避免用户以为状态乱了。</summary>
    private static bool _tempShowing;

    internal static bool IsFolded => GuRelicUiSettings.Folded;

    public static void Postfix(NGlobalUi __instance)
    {
        try
        {
            if (__instance is null || !GodotObject.IsInstanceValid(__instance)) return;

            EnsureButton(__instance);
            ApplyFold(__instance.RelicInventory);
            UpdateCaption();
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界·遗物折叠] 注入失败（不影响游戏）: " + e.Message);
        }
    }

    private static void EnsureButton(NGlobalUi ui)
    {
        // 跨局复用；被释放（换角色/回主菜单可能整棵释放）就重建
        if (_btn is not null && !GodotObject.IsInstanceValid(_btn)) { _btn = null; _count = null; }
        if (_btn is not null) return;

        _btn = new Button
        {
            Text = Caption(),
            TooltipText = "蛊界·遗物栏\n左键点击 = 折叠/展开（也可 Ctrl+R）\n按住拖动 = 改位置（自动记住）\nCtrl+T = 切换排序方式\u3000Ctrl+Shift+R = 恢复默认位置",
            CustomMinimumSize = new Vector2(BtnW, BtnH),
            FocusMode = Control.FocusModeEnum.None,   // 不抢手柄/键鼠焦点，免得打断遗物栏导航
        };
        _btn.AddThemeFontSizeOverride("font_size", 14);
        _btn.GuiInput += OnButtonGuiInput;
        _btn.MouseEntered += () => { try { UpdateCaption(); } catch { } };
        ui.AddChild(_btn);
        _btn.ZIndex = 100;
        _btn.GlobalPosition = new Vector2(GuRelicUiSettings.ButtonX, GuRelicUiSettings.ButtonY);

        // 折叠时的「遗物 N」摘要：不挡点击，纯展示
        _count = new Label
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = new Color(0.95f, 0.92f, 0.85f, 0.9f),
            ZIndex = 100,
        };
        _count.AddThemeFontSizeOverride("font_size", 13);
        ui.AddChild(_count);
    }

    private static string Caption() => IsFolded ? "展" : "折";

    /// <summary>刷新按钮文字与折叠态摘要。任何时刻调用都安全（内部全判空）。</summary>
    internal static void UpdateCaption()
    {
        try
        {
            if (_btn is not null && GodotObject.IsInstanceValid(_btn))
            {
                _btn.Text = IsFolded ? "展" : "折";
                if (_btn.GlobalPosition.X < 0f || _btn.GlobalPosition.Y < 0f)
                    _btn.GlobalPosition = new Vector2(GuRelicUiSettings.ButtonX, GuRelicUiSettings.ButtonY);
            }

            if (_count is null || !GodotObject.IsInstanceValid(_count)) return;
            var inv = Inventory();
            int n = CountVisibleRelics(inv);
            if (!IsFolded || n <= 0)
            {
                _count.Text = "";
                return;
            }
            _count.Text = "遗物 " + n;
            if (_btn is not null && GodotObject.IsInstanceValid(_btn))
            {
                var p = _btn.GlobalPosition;
                _count.GlobalPosition = new Vector2(p.X + BtnW + 4f, p.Y + 6f);
            }
        }
        catch { }
    }

    /// <summary>遗物栏里实际挂着的遗物个数（仙元石已被重挂去金币旁，不计入）。</summary>
    private static int CountVisibleRelics(NRelicInventory? inv)
    {
        try
        {
            if (inv is null || !GodotObject.IsInstanceValid(inv)) return 0;
            int n = 0;
            var nodes = inv.RelicNodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                var h = nodes[i];
                if (h is not null && GodotObject.IsInstanceValid(h) && h.IsInsideTree()) n++;
            }
            return n;
        }
        catch { return 0; }
    }

    internal static NRelicInventory? Inventory()
    {
        try
        {
            var inv = NRun.Instance?.GlobalUi?.RelicInventory;
            return inv is not null && GodotObject.IsInstanceValid(inv) ? inv : null;
        }
        catch { return null; }
    }

    /// <summary>套用当前折叠状态（幂等，可反复调）。</summary>
    internal static void ApplyFold(NRelicInventory? inv)
    {
        try
        {
            if (inv is null || !GodotObject.IsInstanceValid(inv)) return;
            // 临时展开期间不要把栏藏回去，否则「展开 5 秒」等于只显示一帧
            if (_tempShowing) { inv.Visible = true; return; }
            inv.Visible = !IsFolded;
        }
        catch (Exception e) { GD.PrintErr("[蛊界·遗物折叠] 套用折叠失败: " + e.Message); }
    }

    /// <summary>折叠/展开切换（按钮点击与 Ctrl+R 共用）。</summary>
    internal static void Toggle()
    {
        try
        {
            bool next = !IsFolded;
            GuRelicUiSettings.Folded = next;

            // 切状态时清掉临时展开计时，避免"刚展开又被旧计时器藏回去"
            CancelTempShow();

            ApplyFold(Inventory());
            UpdateCaption();
            GuRelicToast.Show(next ? "遗物栏已折叠（Ctrl+R 展开）" : "遗物栏已展开");
        }
        catch (Exception e) { GD.PrintErr("[蛊界·遗物折叠] 切换失败: " + e.Message); }
    }

    /// <summary>折叠态下获得新遗物：临时展开 5 秒再收回去。</summary>
    internal static void TemporarilyShow(NRelicInventory inv)
    {
        try
        {
            if (!IsFolded) return;
            if (inv is null || !GodotObject.IsInstanceValid(inv)) return;
            var tree = inv.GetTree();
            if (tree is null) return;

            _tempShowing = true;
            inv.Visible = true;

            if (_tempTimer is not null) _tempTimer.Timeout -= OnTempTimeout;
            _tempTimer = tree.CreateTimer(TempShowSec);
            _tempTimer.Timeout += OnTempTimeout;
        }
        catch (Exception e) { GD.PrintErr("[蛊界·遗物折叠] 临时展开失败: " + e.Message); }
    }

    private static void CancelTempShow()
    {
        try
        {
            _tempShowing = false;
            if (_tempTimer is not null)
            {
                if (GodotObject.IsInstanceValid(_tempTimer)) _tempTimer.Timeout -= OnTempTimeout;
                _tempTimer = null;
            }
        }
        catch { }
    }

    private static void OnTempTimeout()
    {
        try
        {
            _tempShowing = false;
            _tempTimer = null;
            if (IsFolded) ApplyFold(Inventory());
            UpdateCaption();
        }
        catch { }
    }

    /// <summary>
    /// 本体 ShowImmediately / AnimShow 会把遗物栏强制拉出来（获得遗物、进房间等），
    /// 折叠态下必须立刻藏回去 —— 这是参考模组点明的「对抗本体」关键一处。
    /// </summary>
    internal static void ReHideAfterForceShow(NRelicInventory inv)
    {
        try
        {
            if (!IsFolded) return;
            // 正在「临时展开」窗口内则放行，等计时器到点再收
            if (_tempShowing) return;
            if (inv is null || !GodotObject.IsInstanceValid(inv)) return;
            inv.Visible = false;
        }
        catch { }
    }

    internal static void SetButtonHidden(bool hidden)
    {
        try
        {
            if (_btn is not null && GodotObject.IsInstanceValid(_btn)) _btn.Visible = !hidden;
            if (_count is not null && GodotObject.IsInstanceValid(_count))
                _count.Visible = !hidden && IsFolded;
        }
        catch { }
    }

    /// <summary>Ctrl+Shift+R：按钮回默认位置（手滑拖到屏幕外时的救命键）。</summary>
    internal static void ResetButtonPos()
    {
        try
        {
            GuRelicUiSettings.ButtonX = 290f;
            GuRelicUiSettings.ButtonY = 33f;
            if (_btn is not null && GodotObject.IsInstanceValid(_btn))
                _btn.GlobalPosition = new Vector2(290f, 33f);
            UpdateCaption();
            GuRelicToast.Show("遗物栏按钮位置已复位");
        }
        catch { }
    }

    private static void OnButtonGuiInput(InputEvent ev)
    {
        if (_btn is null || !GodotObject.IsInstanceValid(_btn)) return;
        try
        {
            if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    _down = true;
                    _pressMs = Time.GetTicksMsec();
                    _pressPos = _btn.GlobalPosition;
                    _btn.AcceptEvent();
                }
                else if (_down)
                {
                    _down = false;
                    if (_btn.GlobalPosition.DistanceTo(_pressPos) > ClickSlopPx) SaveButtonPos();
                    else Toggle();
                    _btn.AcceptEvent();
                }
                return;
            }
            if (ev is InputEventMouseMotion mm && _down
                && (Time.GetTicksMsec() - _pressMs) >= (ulong)DragHoldMs)
            {
                var p = _btn.GlobalPosition + mm.Relative;
                if (_btn.GetParent() is Control parent && parent.Size.X > 1f)
                {
                    p.X = Mathf.Clamp(p.X, 0f, Mathf.Max(0f, parent.Size.X - BtnW));
                    p.Y = Mathf.Clamp(p.Y, 0f, Mathf.Max(0f, parent.Size.Y - BtnH));
                }
                _btn.GlobalPosition = p;
                UpdateCaption();
                _btn.AcceptEvent();
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界·遗物折叠] 按钮交互失败: " + e.Message); }
    }

    private static void SaveButtonPos()
    {
        try
        {
            if (_btn is null || !GodotObject.IsInstanceValid(_btn)) return;
            GuRelicUiSettings.ButtonX = _btn.GlobalPosition.X;
            GuRelicUiSettings.ButtonY = _btn.GlobalPosition.Y;
            UpdateCaption();
        }
        catch (Exception e) { GD.PrintErr("[蛊界·遗物折叠] 记住按钮位置失败: " + e.Message); }
    }
}

/// <summary>
/// 热键：Ctrl+R 折叠/展开、Ctrl+T 循环排序、Ctrl+Shift+R 复位按钮位置。
///
/// ★恒 return true **不吞事件**：本体 _Input 里还处理 Alt+Enter 全屏等，吞掉会连带失效。
/// ★只认 Pressed 且非 Echo（挡长按重复）；不判输入框焦点（参考模组的做法），
///   因为本模组没有常驻文本框，且开发者控制台的 Ctrl 组合键走自己的输入处理，互不干扰。
/// </summary>
[HarmonyPatch(typeof(NGame), "_Input")]
public static class GuRelicHotkeyPatch
{
    public static bool Prefix(InputEvent inputEvent)
    {
        try
        {
            if (inputEvent is not InputEventKey k || !k.Pressed || k.Echo) return true;
            if (!k.CtrlPressed || k.AltPressed) return true;

            if (k.Keycode == Key.R)
            {
                if (k.ShiftPressed) GuRelicFoldPatch.ResetButtonPos();
                else GuRelicFoldPatch.Toggle();
            }
            else if (k.Keycode == Key.T)
            {
                GuRelicSortPatch.CycleSortMode();
            }
            else if (k.Keycode == Key.P)
            {
                // ★R1071-C：道包（流派卡包）勾选面板的**保底入口**。
                //   设置页/道痕谱两个按钮都藏在二级界面里，实机日志证明玩家一次都没点开过
                //   （godot.log 里 "[道包] 勾选面板已打开" 零命中，gu_settings.json 里
                //   card_packs_off 也从未写过）——入口够不着，功能就等于不存在。
                //   挂在这里是因为 GuRelicHotkeyPatch 已 patch 本体 NGame._Input，
                //   主菜单、地图、战斗任何界面都能触发，不依赖任何子菜单。
                Node root = (Engine.GetMainLoop() as SceneTree)?.Root;
                if (root != null) GuCardPackPanel.Toggle(root);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界·遗物折叠] 热键失败: " + e.Message); }
        return true;
    }
}

/// <summary>本体两个「强制显示遗物栏」入口：折叠态下重新藏回去。</summary>
[HarmonyPatch(typeof(NRelicInventory), "ShowImmediately")]
public static class GuRelicForceShowPatch
{
    public static void Postfix(NRelicInventory __instance) => GuRelicFoldPatch.ReHideAfterForceShow(__instance);
}

[HarmonyPatch(typeof(NRelicInventory), "AnimShow")]
public static class GuRelicForceAnimShowPatch
{
    public static void Postfix(NRelicInventory __instance) => GuRelicFoldPatch.ReHideAfterForceShow(__instance);
}

/// <summary>打开子菜单（设置/遗物手册等）时藏起按钮，免得浮在面板上；关掉再放回来。</summary>
[HarmonyPatch(typeof(NSubmenuStack), "Push")]
public static class GuRelicSubmenuPushPatch
{
    public static void Postfix(NSubmenuStack __instance)
        => GuRelicFoldPatch.SetButtonHidden(__instance is not null && __instance.SubmenusOpen);
}

[HarmonyPatch(typeof(NSubmenuStack), "Pop")]
public static class GuRelicSubmenuPopPatch
{
    public static void Postfix(NSubmenuStack __instance)
        => GuRelicFoldPatch.SetButtonHidden(__instance is not null && __instance.SubmenusOpen);
}

/// <summary>右上角轻提示，2.5 秒自动消失。整栏折叠操作没有可见反馈会让人以为没生效。</summary>
internal static class GuRelicToast
{
    private static Label? _label;
    private static SceneTreeTimer? _timer;

    internal static void Show(string text)
    {
        try
        {
            var ui = NRun.Instance?.GlobalUi;
            if (ui is null || !GodotObject.IsInstanceValid(ui)) { GD.Print("[蛊界·遗物折叠] " + text); return; }

            if (_label is not null && !GodotObject.IsInstanceValid(_label)) _label = null;
            if (_label is null)
            {
                _label = new Label
                {
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Modulate = new Color(0.95f, 0.92f, 0.85f, 1f),
                    ZIndex = 200,
                };
                _label.AddThemeFontSizeOverride("font_size", 20);
                ui.AddChild(_label);
                _label.SetAnchorsPreset(Control.LayoutPreset.TopWide);
                _label.OffsetTop = 96f;
                _label.OffsetRight = -24f;
            }
            _label.Text = text;
            if (_timer is not null && GodotObject.IsInstanceValid(_timer)) _timer.Timeout -= OnExpire;
            var tree = ui.GetTree();
            if (tree is null) return;
            _timer = tree.CreateTimer(2.5);
            _timer.Timeout += OnExpire;
        }
        catch (Exception e) { GD.Print("[蛊界·遗物折叠] " + text + "（提示控件失败: " + e.Message + "）"); }
    }

    private static void OnExpire()
    {
        try { if (_label is not null && GodotObject.IsInstanceValid(_label)) _label.Text = ""; }
        catch { }
    }
}