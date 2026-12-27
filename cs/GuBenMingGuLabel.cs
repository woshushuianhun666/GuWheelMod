// 本命蛊 · 卡面标签（2026-12-27）
//
// 与 GuDaoHenCardLabelPatch 挂同一个方法：CardModel.GetDescriptionForPile(PileType, DescriptionPreviewType, Creature?)
// （3 参 private 版本，第二个参数是 CardModel 的私有嵌套枚举 ⇒ 只能按「名字 + 3 个参数」反射锁定）。
// 区别只在优先级：道属那条用 Priority.Last 保证落在最后一行，本命蛊这条用 Priority.First
// ⇒ 手牌/牌库/奖励预览上看到的是「……效果」→「本命蛊 · 炼道」→「道属 · 炼道」。
//
// 只加一行字，不碰任何数值、不读盘（数据来自 GuBenMingGu.Marked，由协程在选定时写好）。
// ★必须登记进 ModEntry.Group2 白名单，否则 allow.Contains(t.Name) 判 false，补丁一次都不装（静默 skip）。
#nullable enable
using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>卡面追加一行「本命蛊 · X道」。</summary>
[HarmonyPatch]
internal static class GuBenMingGuLabelPatch
{
    private static MethodBase TargetMethod()
    {
        return typeof(CardModel)
            .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .First(m => m.Name == "GetDescriptionForPile" && m.GetParameters().Length == 3);
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.First)]
    private static void After(CardModel __instance, ref string __result)
    {
        try
        {
            if (__instance is null) return;
            if (!GuBenMingGu.TryGetDao(GuBenMingGu.SafeEntry(__instance), out string dao)) return;

            string line = "[gold]本命蛊 · " + dao + "[/gold]";
            if (string.IsNullOrEmpty(__result)) __result = line;
            else if (!__result!.Contains(line, StringComparison.Ordinal)) __result += "\n" + line;
        }
        catch { }
    }
}
