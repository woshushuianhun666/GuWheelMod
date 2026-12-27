// R197（2026-12-16）「炼蛊」六法的面板层。
//   · GuLianPanel      —— 六法主面板（火堆与仙窍福地共用同一个入口）
//   · GuLianRelicPick  —— 遗物单选面板（炼己选"炼哪一只"）
//   · GuLianLoc        —— 往本体本地化表里注入我方文案（火堆按钮标题/描述、选牌提示语）
//
// ★为什么文案要走 GuLianLoc 注入而不是硬写：
//   本体 RestSiteOption.Title / CardSelectorPrefs.Prompt 的类型是 LocString，
//   而 LocString 只是 (表名, 键) 的指针 —— 拿不到真实键会在渲染时抛 LocException 炸游戏。
//   本体 LocTable.MergeWith 是 public，可直接把键塞进已存在的表里（不动 pck、不重导包）。
//   注入失败（表名不存在/框架变化）⇒ SelectPrompt() 退到本体一定存在的 UpgradeSelectionPrompt，
//   火堆入口则**干脆不注入**（见 GuLianPatches），只留福地入口，绝不冒炸局的风险。
//
// ★Godot 纪律：派生自 Godot 类型的类必须 partial、且不能嵌套在别的类里。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>把六法文案注入本体本地化表；全部失败也不外抛。</summary>
internal static class GuLianLoc
{
    private const string Tag = "[炼蛊·文案] ";

    /// <summary>火堆选项 id（全大写 ⇒ 本体按 OPTION_{id}.name 找键、图标名 option_{id小写}.png）。</summary>
    internal const string OptionId = "GUJIN";

    private const string RestTable = "rest_site_ui";
    private const string SelectTable = "card_selection";
    private const string SelectKey = "GU_LIAN_SELECT";

    private static bool _tried;
    private static bool _restOk;
    private static bool _selectOk;

    private const string ZhName = "炼蛊";
    private const string ZhDesc = "以蛊炼蛊、以蛊炼地、以蛊炼天、以蛊炼人、以人炼蛊。"
                                + "合炼／逆炼／升炼／平炼／残炼／附魔炼／炼己在此施行，不消耗火堆行动次数。";

    /// <summary>注入（幂等）。换语言后需再调一次 —— 本体 SetLanguage 会重建整批表。</summary>
    internal static void EnsureInjected()
    {
        try
        {
            var lm = LocManager.Instance;
            if (lm is null) return;

            lm.GetTable(RestTable).MergeWith(new Dictionary<string, string>
            {
                ["OPTION_" + OptionId + ".name"] = ZhName,
                ["OPTION_" + OptionId + ".description"] = ZhDesc,
                ["OPTION_" + OptionId + ".descriptionDisabled"] = ZhDesc,
            });
            _restOk = LocString.Exists(RestTable, "OPTION_" + OptionId + ".name");

            lm.GetTable(SelectTable).MergeWith(new Dictionary<string, string>
            {
                [SelectKey] = "选出 {MaxCount} 张蛊来炼",
            });
            _selectOk = LocString.Exists(SelectTable, SelectKey);

            if (!_tried)
            {
                _tried = true;
                GD.Print(Tag + "火堆文案=" + _restOk + "，选牌文案=" + _selectOk);
            }
        }
        catch (Exception e)
        {
            _restOk = false;
            _selectOk = false;
            GD.PrintErr(Tag + "注入失败（火堆入口将不显示，福地入口照常）: " + e.Message);
        }
    }

    /// <summary>火堆按钮文案是否可用（不可用则不注入火堆入口）。</summary>
    internal static bool RestReady
    {
        get { EnsureInjected(); return _restOk; }
    }

    /// <summary>选牌提示语。注入不成 ⇒ 退本体一定存在的键。</summary>
    internal static LocString SelectPrompt()
    {
        EnsureInjected();
        if (_selectOk)
        {
            try { return new LocString(SelectTable, SelectKey); } catch { }
        }
        return MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs.UpgradeSelectionPrompt;
    }
}

/// <summary>
/// 炼蛊主面板：六个按钮 ＋ 结果回显。火堆与福地共用。
/// 用法：GuLianPanel.Toggle(anyNode) 或 GuLianPanel.OpenAuto()。
/// </summary>
public sealed partial class GuLianPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuLianPanel? _inst;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    private Label _result = null!;
    private bool _busy;
    private long _busySince;

    /// <summary>
    /// ★陈旧锁看门狗（毫秒）。兜底用：必须大于 ActionTimeoutMs，让内层先优雅收尾。
    /// 存在的原因：同场其他模组（实测 CardFusion 的 FusedCard.OnUpgrade 在 0.115 抛
    /// MissingMethodException）会把本体选牌屏的 TaskCompletionSource 炸成永不完成，
    /// 我方 await 就永久挂起 ⇒ finally 不执行 ⇒ _busy 卡 true ⇒ 只看到「上一炉还没炼完」。
    /// </summary>
    private const int StaleLockMs = 75000;

    /// <summary>
    /// ★单炉动作最长等待（毫秒），必须小于 StaleLockMs。
    /// 给足 60 秒是因为玩家翻牌组选牌本来就要时间，只有真正挂死才会触发。
    /// </summary>
    private const int ActionTimeoutMs = 60000;

    /// <summary>开关面板（福地里用：已开就关）。</summary>
    internal static void Toggle(Node anyNode)
    {
        try
        {
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            if (IsOpen) { Close(); return; }
            Spawn(tree.Root);
        }
        catch (Exception e) { GD.PrintErr("[炼蛊] 面板打开失败: " + e.Message); }
    }

    /// <summary>只开不关（火堆 OnSelect 用）。</summary>
    internal static void OpenAuto()
    {
        try
        {
            if (IsOpen) return;
            var root = (Engine.GetMainLoop() as SceneTree)?.Root;
            if (root is null) { GD.PrintErr("[炼蛊] 无场景树，面板无法打开"); return; }
            Spawn(root);
        }
        catch (Exception e) { GD.PrintErr("[炼蛊] 面板自动打开失败: " + e.Message); }
    }

    private static void Spawn(Node root)
    {
        _layer = new CanvasLayer { Layer = 110 };
        _inst = new GuLianPanel();
        _layer.AddChild(_inst);
        root.AddChild(_layer);
        GD.Print("[炼蛊] 开炉");
    }

    internal static void Close()
    {
        // ★离炉强制复位锁：防上一次动作被别的模组炸挂后，下次开炉第一个按钮就被挡住。
        try { if (_inst is not null) _inst._busy = false; } catch { }
        try { _layer?.QueueFree(); } catch { }
        _inst = null;
        _layer = null;
    }

    public GuLianPanel()
    {
        // ★R197c：每炉新面板 ⇒ 先清掉上一炉的按钮登记（配额本身不在这里重置，
        //   重置只发生在「进入火堆」与「打开福地」两处，见 GuLianPatches / GuFuDi）
        QuotaButtons.Clear();

        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var dim = new ColorRect { Color = new Color(0.02f, 0.015f, 0.01f, 0.86f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);

        var title = Mk("炼蛊 · 以蛊炼蛊，以人炼蛊", 34, new Color(0.98f, 0.84f, 0.45f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 60; title.OffsetBottom = 108;
        AddChild(title);

        var plate = new ColorRect
        {
            Color = new Color(0.07f, 0.05f, 0.03f, 0.82f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        plate.SetAnchorsPreset(LayoutPreset.Center);
        plate.OffsetLeft = -470; plate.OffsetRight = 470;
        plate.OffsetTop = -230; plate.OffsetBottom = 230;
        AddChild(plate);

        // 两行三列，按钮各带一句说明
        var grid = new GridContainer { Columns = 3 };
        grid.SetAnchorsPreset(LayoutPreset.Center);
        grid.OffsetLeft = -450; grid.OffsetRight = 450;
        grid.OffsetTop = -210; grid.OffsetBottom = 120;
        grid.AddThemeConstantOverride("h_separation", 16);
        grid.AddThemeConstantOverride("v_separation", 14);
        AddChild(grid);

        AddAction(grid, "合炼", "两只同名蛊并一只·添一层重放", GuLianSystem.HeLian, GuLianQuota.He);
        AddAction(grid, "逆炼", "分解还原·回收同流派", GuLianSystem.NiLian, GuLianQuota.Ni);
        AddAction(grid, "升炼", "一转升二转·封顶九转", GuLianSystem.ShengLian, GuLianQuota.Sheng);
        AddAction(grid, "平炼", "一变二·同流派低一转", GuLianSystem.PingLian, GuLianQuota.Ping);
        AddAction(grid, "残炼", "随机淬一道附魔·可叠", GuLianSystem.CanLian, GuLianQuota.Can);
        AddAction(grid, "附魔炼", "定向淬「附魔·」16 种之一·优先未得", GuLianSystem.NkLian, GuLianQuota.Nk);
        AddAction(grid, "炼己·换", "遗物炼成更高稀有", GuLianSystem.LianJiHuan, GuLianQuota.Ji);
        AddAction(grid, "炼己·弃", "熔去遗物三选一", GuLianSystem.LianJiQi, GuLianQuota.Ji);

        _result = Mk("炉火已燃。合/逆/升/平/残/附魔炼/炼己 每次进炉各可施行一次，离炉重置；"
                   + "炼蛊不消耗火堆／福地的休息与锻造次数。", 18, new Color(0.92f, 0.88f, 0.78f));
        _result.SetAnchorsPreset(LayoutPreset.Center);
        _result.OffsetLeft = -450; _result.OffsetRight = 450;
        _result.OffsetTop = 132; _result.OffsetBottom = 208;
        _result.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AddChild(_result);

        var hint = Mk("ESC / 右键 = 离炉", 15, new Color(0.7f, 0.68f, 0.62f));
        hint.SetAnchorsPreset(LayoutPreset.BottomWide);
        hint.OffsetTop = -56; hint.OffsetBottom = -26;
        AddChild(hint);

        RefreshQuotaUi();
    }

    /// <summary>
    /// ★R197c：本炉配额按钮登记表。静态是为了让 GuLianQuota.MarkUsed 能反过来刷 UI，
    ///   每次新建面板（新炉）时清空重建；面板已释放时靠 IsInstanceValid 兜住。
    /// </summary>
    private static readonly List<(Button Btn, string Key, string Name, string Sub)> QuotaButtons = new();

    /// <summary>按当前配额刷新按钮文案与可用性（面板不重开也能立刻看到"已用"）。</summary>
    internal static void RefreshQuotaUi()
    {
        for (int i = QuotaButtons.Count - 1; i >= 0; i--)
        {
            var it = QuotaButtons[i];
            if (!GodotObject.IsInstanceValid(it.Btn)) { QuotaButtons.RemoveAt(i); continue; }
            bool ok = GuLianQuota.Available(it.Key);
            try
            {
                it.Btn.Text = it.Name + "\n" + it.Sub + "\n〔" + GuLianQuota.StatusOf(it.Key) + "〕";
                it.Btn.Disabled = !ok;
            }
            catch { }
        }
    }

    private void AddAction(GridContainer grid, string name, string sub, Func<Player, Task<string>> action, string quotaKey)
    {
        var b = new Button
        {
            Text = name + "\n" + sub + "\n〔" + GuLianQuota.StatusOf(quotaKey) + "〕",
            CustomMinimumSize = new Vector2(280, 96),
        };
        b.AddThemeFontSizeOverride("font_size", 18);
        b.TooltipText = name + "：" + sub + "\n" + GuLianQuota.StatusOf(quotaKey);
        b.Pressed += () => Run(action);
        grid.AddChild(b);
        QuotaButtons.Add((b, quotaKey, name, sub));
    }

    private void Run(Func<Player, Task<string>> action)
    {
        if (_busy)
        {
            long held = System.Environment.TickCount64 - _busySince;
            if (held > StaleLockMs)
            {
                GD.PrintErr("[炼蛊·超时] 上一炉卡住 " + (held / 1000) + " 秒，强制收尾放行。多半是同场其他模组把选牌屏炸挂了。");
                _busy = false;
            }
            else
            {
                Say("上一炉还没炼完，稍候。");
                return;
            }
        }
        var p = Me();
        if (p is null) { Say("找不到当前玩家，炼蛊作罢。"); return; }
        _ = RunAsync(action, p);
    }

    private async Task RunAsync(Func<Player, Task<string>> action, Player p)
    {
        _busy = true;
        _busySince = System.Environment.TickCount64;
        try
        {
            if (!GuLianSystem.Enabled)
            {
                Say("炼蛊已被模组设置关闭（gu_lian_enabled=false）。");
                return;
            }
            // ★统一超时兜底：六法都要"打开卡组分牌 / 弹遗物面板"等同外部 UI 的动作。
            // 同场若有模组（实测 CardFusion）让本体选牌屏的 TaskCompletionSource 永不完成，
            // action 这个 task 会永久挂起。这里用 WhenAny 最多等 ActionTimeoutMs，
            // 到点就放弃它、复位 _busy，保证面板不会被一把永远解不开的锁焊死。
            var task = action(p);
            var done = await Task.WhenAny(task, Task.Delay(ActionTimeoutMs));
            if (done != task)
            {
                GD.PrintErr("[炼蛊·超时] 一炉动作超过 " + (ActionTimeoutMs / 1000) + " 秒未返回，判定被同场其他模组卡住，自动收尾。");
                Say("这一炉被卡住了——多半是同场某个模组的卡牌界面在本版本上出错了。已自动收尾，牌组未受损；请按 ESC 关掉残留界面后重试。");
                return;
            }
            string msg = await task;
            Say(msg);
        }
        catch (Exception e)
        {
            GD.PrintErr("[炼蛊] 面板执行异常: " + e.Message);
            Say("这一炉炸了（牌组未受损）：" + e.Message);
        }
        finally { _busy = false; }
    }

    private void Say(string s)
    {
        try { if (_result is not null && GodotObject.IsInstanceValid(_result)) _result.Text = s; } catch { }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape)
        {
            Close();
            GetViewport()?.SetInputAsHandled();
        }
    }

    private static Player? Me()
    {
        var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
        return rm is not null && rm.IsInProgress ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
    }

    private static Label Mk(string t, int size, Color c)
    {
        var l = new Label { Text = t, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", c);
        l.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        l.AddThemeConstantOverride("outline_size", 4);
        return l;
    }
}

/// <summary>
/// 遗物单选面板（炼己用）。Ask 返回的 Task 在玩家点选/取消后完成。
/// ★本体在非战斗处没有遗物选择器，故自绘；点空白处＝取消（返回 null，调用方据此不改动任何遗物）。
/// </summary>
public sealed partial class GuLianRelicPick : Control
{
    private static CanvasLayer? _layer;
    private static GuLianRelicPick? _inst;

    internal static Task<RelicModel?> Ask(string prompt, List<RelicModel> owned)
    {
        var tcs = new TaskCompletionSource<RelicModel?>();
        try
        {
            var root = (Engine.GetMainLoop() as SceneTree)?.Root;
            if (root is null) { tcs.TrySetResult(null); return tcs.Task; }

            _layer = new CanvasLayer { Layer = 120 };
            _inst = new GuLianRelicPick();
            _inst._tcs = tcs;
            _inst.Build(prompt, owned);
            _layer.AddChild(_inst);
            root.AddChild(_layer);
        }
        catch (Exception e)
        {
            GD.PrintErr("[炼蛊] 遗物选择面板失败: " + e.Message);
            tcs.TrySetResult(null);
        }
        return tcs.Task;
    }

    private TaskCompletionSource<RelicModel?>? _tcs;

    private void Build(string prompt, List<RelicModel> owned)
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        // 点背景＝取消
        var dim = new ColorRect { Color = new Color(0f, 0f, 0f, 0.8f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        dim.GuiInput += @event => { if (@event is InputEventMouseButton mb && mb.Pressed) Finish(null); };
        AddChild(dim);

        var title = new Label
        {
            Text = prompt,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 28);
        title.AddThemeColorOverride("font_color", new Color(0.98f, 0.84f, 0.45f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 90; title.OffsetBottom = 136;
        AddChild(title);

        var scroll = new ScrollContainer();
        scroll.SetAnchorsPreset(LayoutPreset.Center);
        scroll.OffsetLeft = -430; scroll.OffsetRight = 430;
        scroll.OffsetTop = -240; scroll.OffsetBottom = 240;
        AddChild(scroll);

        var col = new VBoxContainer();
        col.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        col.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(col);

        foreach (RelicModel r in owned)
        {
            RelicModel capture = r;
            string name = SafeName(r);
            string rar = RarityName(r.Rarity);
            var b = new Button { Text = name + "　【" + rar + "】", CustomMinimumSize = new Vector2(820, 54) };
            b.AddThemeFontSizeOverride("font_size", 19);
            b.TooltipText = name + " · " + rar;
            b.Pressed += () => Finish(capture);
            col.AddChild(b);
        }

        var cancel = new Button { Text = "取消（什么都不炼）", CustomMinimumSize = new Vector2(820, 50) };
        cancel.AddThemeFontSizeOverride("font_size", 19);
        cancel.Pressed += () => Finish(null);
        col.AddChild(cancel);
    }

    private void Finish(RelicModel? pick)
    {
        try
        {
            _tcs?.TrySetResult(pick);
            GD.Print("[炼蛊] 遗物选择：" + (pick is null ? "取消" : SafeName(pick)));
        }
        catch (Exception e) { GD.PrintErr("[炼蛊] 收尾异常: " + e.Message); }
        finally
        {
            try { _layer?.QueueFree(); } catch { }
            _inst = null;
            _layer = null;
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape)
        {
            Finish(null);
            GetViewport()?.SetInputAsHandled();
        }
    }

    private static string SafeName(RelicModel r)
    {
        try { return r.Title.GetFormattedText(); } catch { return r.Id.Entry; }
    }

    private static string RarityName(RelicRarity x) => x switch
    {
        RelicRarity.Starter => "初始",
        RelicRarity.Common => "普通",
        RelicRarity.Uncommon => "罕见",
        RelicRarity.Rare => "稀有",
        RelicRarity.Shop => "商店",
        RelicRarity.Event => "奇遇",
        RelicRarity.Ancient => "远古",
        _ => "无",
    };
}
