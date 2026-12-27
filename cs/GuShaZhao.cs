// 改良杀招（用户 2026-11-26 计划4）：**仙窍中随时可进行**，不受休息处限制。
//
// 参考模组的做法（见 guzhenren\参考模组分析-灾劫与杀招.md C 节）：
//   配方=遗物、材料=牌组里的卡（谓词匹配）、产物=Token 卡；
//   入口硬绑休息处（TryModifyRestSiteOptions → Hook.ModifyRestSiteOptions）。
// 我们的差异：**入口改为仙窍面板随时开**，且**先加产物再删材料**，
// 避免参考实现里「加牌失败却已删材料」的数据丢失缺陷（ShaZhaoRecipeSystem.cs:517-521）。
//
// 自研规则（用户未给具体配方，先做一套可用的骨架，数值可调）：
//   把牌组里 2 张**同转数**的低转蛊虫，合成 1 张高一转的杀招牌（从本体已有卡里取，不自造卡）。
//   需要仙窍（已升仙）才能改良；每次改良消耗 100 元石。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

// ⚠ 2026-11-26 对照重写：杀招逻辑已移到 GuRecipe.cs（配方+材料谓词结构，自写）。
// 本文件只保留仙窍面板 UI 与 F10 入口。

/// <summary>
/// 仙窍面板：升仙后按 F10 随时打开（不限休息处），可就地改良杀招。
/// ⚠ Godot 派生类必须 partial 且不能嵌套。
/// </summary>
public sealed partial class GuXianQiaoPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuXianQiaoPanel? _inst;
    private static ulong _lastToggleFrame;

    /// <summary>面板当前是否已打开。</summary>
    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    /// <summary>本帧内是否刚发生过开关（钩子与面板自身据此相互避让）。</summary>
    internal static bool ToggledThisFrame => Engine.GetProcessFrames() == _lastToggleFrame;

    /// <summary>记录本帧发生了开关。</summary>
    internal static void MarkToggleFrame() => _lastToggleFrame = Engine.GetProcessFrames();

    internal static void Toggle(Node anyNode)
    {
        try
        {
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            MarkToggleFrame();
            if (_inst is not null && GodotObject.IsInstanceValid(_inst))
            {
                _layer?.QueueFree(); _inst = null; _layer = null; return;
            }
            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuXianQiaoPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
        }
        catch (Exception e) { GD.PrintErr("[仙窍] 面板打开失败: " + e.Message); }
    }

    private Label _info = null!;
    private Label _result = null!;
    private Button _btn = null!;

    public GuXianQiaoPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var bg = new ColorRect { Color = new Color(0.04f, 0.03f, 0.07f, 0.95f), MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var title = Mk("仙窍 · 一方小天地", 30, new Color(0.83f, 0.69f, 0.22f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 60; title.OffsetBottom = 104;
        AddChild(title);

        _info = Mk("", 18, new Color(0.85f, 0.85f, 0.9f));
        _info.SetAnchorsPreset(LayoutPreset.Center);
        _info.OffsetLeft = -320; _info.OffsetRight = 320;
        _info.OffsetTop = -60; _info.OffsetBottom = 20;
        AddChild(_info);

        _btn = new Button { Text = "改良杀招（耗 " + GuShaZhao.Cost + " 元石）", CustomMinimumSize = new Vector2(300, 46) };
        _btn.AddThemeFontSizeOverride("font_size", 18);
        _btn.SetAnchorsPreset(LayoutPreset.Center);
        _btn.OffsetLeft = -150; _btn.OffsetRight = 150;
        _btn.OffsetTop = 40; _btn.OffsetBottom = 86;
        _btn.Pressed += OnCraft;
        AddChild(_btn);

        _result = Mk("", 17, new Color(0.9f, 0.8f, 0.5f));
        _result.SetAnchorsPreset(LayoutPreset.Center);
        _result.OffsetLeft = -320; _result.OffsetRight = 320;
        _result.OffsetTop = 96; _result.OffsetBottom = 130;
        AddChild(_result);

        var esc = Mk("F10 / ESC = 关闭　·　仙窍中随时可改良，不必去休息处", 15, new Color(0.55f, 0.5f, 0.45f));
        esc.SetAnchorsPreset(LayoutPreset.BottomWide);
        esc.OffsetTop = -70; esc.OffsetBottom = -40;
        AddChild(esc);

        Refresh();
    }

    private void Refresh()
    {
        var p = Me();
        bool ok = GuShaZhao.CanCraft(p, out string why);
        _info.Text = "转数 " + GuEconomy.Rank + "　修为 " + GuEconomy.XiuWei + "　元石 " + GuEconomy.YuanShi + "\n"
            + "灾劫：已成功 " + GuTribulation.Wins + " 次"
            + (GuTribulation.Pending ? "　⚠ 下场战斗引动灾劫" : (GuTribulation.Cooldown > 0 ? "　冷却 " + GuTribulation.Cooldown + " 场" : ""))
            + "\n改良：" + (ok ? GuShaZhao.Describe(p) : why);
        _btn.Disabled = !ok;
    }

    private void OnCraft()
    {
        var p = Me();
        if (p is null) return;
        _ = DoCraft(p);
    }

    private async Task DoCraft(Player p)
    {
        bool ok = await GuShaZhao.CraftAsync(p);
        _result.Text = ok ? "▸ 改良已成，杀招入册" : "▸ 改良未成（详见日志）";
        Refresh();
    }

    private static Player? Me()
    {
        var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
        return rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey k || !k.Pressed || k.Echo) return;
        if (k.Keycode == Key.Escape || k.Keycode == Key.F10)
        {
            _layer?.QueueFree(); _inst = null; _layer = null;
            MarkToggleFrame();
            GetViewport()?.SetInputAsHandled();
        }
    }

    private static Label Mk(string t, int size, Color c)
    {
        var l = new Label { Text = t, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", c);
        return l;
    }
}

/// <summary>F10 开仙窍面板（升仙后任意时刻可用）。</summary>
/// ⚠ 2026-11-26 修正：原先挂在 `NRun._UnhandledKeyInput` 上，但本体 NRun 没有这个方法
/// （按键统一在 NInputManager 里处理），补丁目标解析为 null →
/// `补丁类失败（已跳过）: GuXianQiaoKeyPatch → Patching exception in method null`
/// （godot.log:199），F10 一直打不开。改挂 NInputManager 的 override。
[HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.CommonUi.NInputManager), "_UnhandledKeyInput")]
public static class GuXianQiaoKeyPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static void BeforeKey(MegaCrit.Sts2.Core.Nodes.CommonUi.NInputManager __instance, InputEvent inputEvent)
    {
        try
        {
            if (inputEvent is not InputEventKey k || !k.Pressed || k.Echo || k.Keycode != Key.F10) return;
            if (!GuAscension.Ascended) return;
            // 本帧已由面板自身（或本钩子）处理过这次按键 → 放行，避免同一次按下既开又关
            if (GuXianQiaoPanel.ToggledThisFrame) return;
            GuXianQiaoPanel.Toggle(__instance);
        }
        catch (Exception e) { GD.PrintErr("[仙窍] F10 钩子失败: " + e.Message); }
    }
}
