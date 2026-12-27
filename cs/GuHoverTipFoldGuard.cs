// GuHoverTipFoldGuard.cs —— R676（2026-12-22）
//
// ── 现场（godot.log 14:18 那份，110 次）──
//   System.ArgumentOutOfRangeException: Index was out of range
//     at System.Collections.Generic.List`1.get_Item(Int32 index)
//     at BaseLib.Patches.UI.ModSourceTooltip.Fold(IEnumerable<IHoverTip> tips, AbstractModel model, Boolean foldLast)
//     at MegaCrit.Sts2.Core.Models.PowerModel.get_HoverTips_Patch6(...)
//     at Creature.get_HoverTips_Patch3 → NCreatureStateDisplay.OnHovered
//   Harmony 栈显示 `PowerModel.get_HoverTips` 上叠了一串 Prefix/Postfix，其中最外面是
//   seer.Powers.SeerPowerDynamicHoverTipsPatch.Prefix（Priority 400）。
//   ⇒ seer 的动态悬浮提示补丁把「我们这四个自定义 Power（GuDefense/GuAccuracy/GuSpeed/…）」的
//     提示列表改成了空/错长，BaseLib 再按"折叠最后一条"取下标就直接越界；
//     结果是**这排增益的悬浮面板整块画不出来**（观感上就像增益不见了）。
//   这是别的模组补丁之间的错配，改不到 seer/BaseLib 内部；本文件的处理是：
//   给 BaseLib.Fold 挂一个 Finalizer —— 它炸了就退回"不折叠的原始提示列表"，绝不把异常抛上去。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.HoverTips;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuHoverTipFoldGuard
{
    private static bool _done;

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        if (_done) return;
        try
        {
            var t = AccessTools.TypeByName("BaseLib.Patches.UI.ModSourceTooltip");
            if (t is null)
            {
                GD.Print("[悬停兜底] 没找到 BaseLib.Patches.UI.ModSourceTooltip（未装 BaseLib），跳过");
                return;
            }
            var m = AccessTools.Method(t, "Fold");
            if (m is null)
            {
                GD.Print("[悬停兜底] BaseLib ModSourceTooltip 里没有 Fold 方法，跳过");
                return;
            }
            var fin = new HarmonyMethod(typeof(GuHoverTipFoldGuard)
                .GetMethod(nameof(Finalizer), BindingFlags.Static | BindingFlags.NonPublic));
            harmony.Patch(m, finalizer: fin);
            _done = true;
            GD.Print("[悬停兜底] 已接管 BaseLib.ModSourceTooltip.Fold 的越界异常（增益悬浮面板不再半途崩）");
        }
        catch (Exception e) { GD.PrintErr("[悬停兜底] 安装失败: " + e.Message); }
    }

    /// <summary>炸了就退回未折叠的原始提示列表，异常不往上抛。</summary>
    private static Exception? Finalizer(Exception __exception, IEnumerable<IHoverTip> __0,
                                        ref IEnumerable<IHoverTip> __result)
    {
        if (__exception is null) return null;
        try { __result = __0 ?? Array.Empty<IHoverTip>(); }
        catch { __result = Array.Empty<IHoverTip>(); }
        return null;
    }
}