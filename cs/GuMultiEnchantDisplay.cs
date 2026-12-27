// 蛊界·多重附魔显示层补丁
// 目的：牌上挂了多个附魔时，玩家能在卡面上看见，而不是只有第一个附魔有图标。
//
// 为什么这样改（2026-11-28 核实 NCard.cs:464 UpdateEnchantmentVisuals）：
//   卡面附魔位只有一个图标 + 一个数字，且数据源写死为 Model.Enchantment（主槽）。
//   在图标上硬塞多张图会打乱布局；最省事且不破坏原版的做法是：
//   **主槽照原样显示，侧表附魔追加到卡牌描述文本里**（紫色，和本体附魔附加文本同款样式）。
//   这样：图标 = 主附魔（本体行为不变）、描述末尾 = 其余附魔，信息完整不遮挡。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 把侧表附魔追加到卡牌描述末尾。
/// ⚠ GetDescriptionForPile 有**两个**重载（public 2 参 / private 3 参），只写方法名会让
///   Harmony 报 AmbiguousMatchException 并跳过本补丁。而 3 参版本的第二个参数
///   DescriptionPreviewType 是 CardModel 的**私有嵌套枚举**，编译期引用不到，
///   所以用 TargetMethod 反射按「名字 + 3 个参数」锁定。
///   三个视图（牌库/手牌/升级预览）最终都汇流到它，一处补丁全覆盖。
/// </summary>
[HarmonyPatch]
internal static class GuMultiEnchantDescPatch
{
    private static System.Reflection.MethodBase TargetMethod()
    {
        return typeof(CardModel)
            .GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .First(m => m.Name == "GetDescriptionForPile" && m.GetParameters().Length == 3);
    }

    [HarmonyPostfix]
    private static void After(CardModel __instance, ref string __result)
    {
        try
        {
            if (__instance is null || string.IsNullOrEmpty(__result)) return;
            IReadOnlyList<GuExtraEnchant> extras = GuMultiEnchant.Peek(__instance);
            if (extras.Count == 0) return;

            // 每行格式：附魔名 +（层数），与本体 [purple]…[/purple] 富文本一致
            var lines = new List<string>(extras.Count);
            foreach (GuExtraEnchant e in extras)
            {
                EnchantmentModel? inst = e.Bind(__instance);
                if (inst is null) continue;
                string title;
                try { title = inst.Title.GetFormattedText(); }
                catch { title = e.Name; }
                if (string.IsNullOrWhiteSpace(title)) title = e.Name;
                lines.Add(e.Amount > 1 ? $"{title} {e.Amount}" : title);
            }
            if (lines.Count == 0) return;

            __result += "\n[purple]" + string.Join("、", lines) + "[/purple]";
        }
        catch (Exception e) { GuMultiEnchant.Log($"[多重附魔] 描述追加失败：{e.GetType().Name}"); }
    }
}