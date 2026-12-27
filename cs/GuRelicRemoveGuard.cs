#nullable enable
// R1020（2026-12-26）用户报障「战斗结束后点前进前进不了」的根因修复。
//
// 实测根因（godot.log 38406 行内出现 16 次同一条栈）：
//   空窍链晋升 GuZhenRen.Relics.AbstractKongQiaoRelic.AfterCombatVictory
//     → ReplaceWithNextStage → RelicCmd.Replace → RelicCmd.Remove
//     → Player.RemoveRelicInternal → NRelicInventory.OnRelicRemoved
//     → NRelicInventory.Remove_Patch2 抛
//       System.InvalidOperationException: Sequence contains no matching element
//   异常沿 Hook.AfterCombatVictory → CombatManager.EndCombatInternal 往上抛，
//   整条「战斗结束」链断掉 ⇒ 奖励页／前进按钮不再出现。
//
// 这条链上有别家补丁（STS2RitsuLib 的 HarmonyAsyncTaskBridge、Loadout.Patches.Core 的
// LoadoutNativeRelicRemoveContentPatch），我们改不到别人的代码；但可以在
// NRelicInventory.Remove 上挂 Finalizer，把这一类「遗物栏里找不到这个条目」的
// InvalidOperationException 吞掉 —— 本来就没有图标可删，跳过是安全的。
using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Nodes.Relics;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// R1021（2026-12-26）遗物栏「插入越界」护栏 —— 这才是 107 次越界的真源头。
/// <para>
/// 实测栈（godot.log 09:24 局，`bounds of the List` 107 行 / 52 个完整栈）：
///   RelicCmd.Obtain(relic, player, index)
///     → Player.AddRelicInternal → NRelicInventory.OnRelicObtained
///     → NRelicInventory.Add_Patch6 → <c>_relicNodes.Insert(index, holder)</c> 抛
///       ArgumentOutOfRangeException: Index must be within the bounds of the List.
/// 触发点包括远古事件的遗物选项（AncientEventModel.RelicOption.OnChosen）与空窍链的
/// RelicCmd.Replace。
/// </para>
/// <para>
/// 为什么 index 会越界：本体 <c>Add</c> 只在 <c>index &lt; 0</c> 时走 <c>_relicNodes.Add</c>，
/// 否则直接 <c>Insert(index)</c>，**不做上界钳制**；而 <c>index</c> 是调用方按
/// <c>player.Relics.Count</c> 算出来的。我方 <see cref="GuRelicHideBorrowedPatch"/> 会让
/// 「借来的遗物」跳过本体 Add（不建节点）⇒ <c>_relicNodes.Count</c> 比
/// <c>Relics.Count</c> 少，任何按 Relics.Count 算的 index 就必然越界。
/// </para>
/// <para>
/// 修法取最小面：Prefix 里把越界 index 钳到 <c>_relicNodes.Count</c>（等价「追加到末尾」）。
/// 此时 <c>Insert</c> 与随后的 <c>MoveChildSafely(holder, index)</c> 都落在合法范围
/// （holder 刚 AddChild 完，child 数 = 旧+1，index = 旧 Count = count-1）。钳制只影响
/// 图标排列顺序，不影响遗物本体、层数、存档。
/// </para>
/// </summary>
[HarmonyPatch(typeof(NRelicInventory), "Add")]
internal static class GuRelicAddIndexGuardPatch
{
    private static AccessTools.FieldRef<NRelicInventory, List<NRelicInventoryHolder>>? _nodesRef;
    private static bool _refScanned;
    private static int _clampLogs;

    private static void Prefix(NRelicInventory __instance, ref int index)
    {
        try
        {
            if (index < 0) return;   // 本体自己会走 Add，安全

            if (!_refScanned)
            {
                _refScanned = true;
                try { _nodesRef = AccessTools.FieldRefAccess<NRelicInventory, List<NRelicInventoryHolder>>("_relicNodes"); }
                catch (Exception e) { GD.PrintErr("[遗物插入护栏] 取 _relicNodes 失败：" + e.Message); }
            }
            if (_nodesRef is null || __instance is null) return;

            int max = _nodesRef(__instance)?.Count ?? 0;
            if (index <= max) return;

            if (_clampLogs < 8)
            {
                _clampLogs++;
                GD.PrintErr("[遗物插入护栏] index " + index + " 超过遗物栏节点数 " + max
                            + "，已钳到末尾（遗物本体与存档不受影响）");
            }
            index = max;
        }
        catch (Exception e)
        {
            if (_clampLogs < 3) { _clampLogs++; GD.PrintErr("[遗物插入护栏] 出错（放行）：" + e.Message); }
        }
    }
}

[HarmonyPatch(typeof(NRelicInventory), "Remove")]
internal static class GuRelicRemoveGuardPatch
{
    [HarmonyFinalizer]
    private static Exception? Finalizer(Exception? __exception)
    {
        if (__exception is null) return null;

        // 同一个病根（遗物栏里没有这条遗物的节点）在 Remove 内部有两种抛法：
        //   ① LINQ First/FirstOrDefault 之后取默认值 → InvalidOperationException
        //        "Sequence contains no matching element"
        //      实测来自空窍链晋升 AbstractKongQiaoRelic.ReplaceWithNextStage（16 次）。
        //   ② 直接按 List 下标取 → ArgumentOutOfRangeException
        //        "Index must be within the bounds of the List. (Parameter 'index')"
        //      实测来自仙元抽奖发奖 RelicCmd.Obtain（109 次：稀有 50 / 先古 33 / 他人初始 26）。
        // 两种都是「本来就没有图标可删」，吞掉是安全的；其余异常一律原样上抛。
        bool missingNode =
            __exception is InvalidOperationException
            || (__exception is ArgumentOutOfRangeException
                && (__exception.Message ?? "").Contains("bounds of the List", StringComparison.Ordinal));

        if (missingNode)
        {
            GD.PrintErr("[遗物移除护栏] 已吞掉 NRelicInventory.Remove 的「遗物栏无此条目」异常："
                        + __exception.GetType().Name + " / " + __exception.Message
                        + "（跳过删图标；战斗结束与抽奖发奖流程继续）");
            return null;
        }
        return __exception;
    }
}

/// <summary>
/// 开战兜底复位：GuEcoTurnStartPatch._bodyStartedThisCombat 原来只在 Hook.AfterCombatEnd 复位，
/// 而这个钩子会被上面的战斗结束异常链一并带走 ⇒ 标志卡死在 true ⇒ 下一场战斗的
/// 「开战类效果」（十绝体 / 仙元抽奖永久属性 / 奇门盘 / 灾劫）一个都不发。
/// 改成开战时无条件复位，与战斗结束复位双保险。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuEcoCombatFlagResetPatch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        try { GuEcoTurnStartPatch._bodyStartedThisCombat = false; } catch { }
    }
}