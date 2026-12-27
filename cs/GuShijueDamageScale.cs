// 十绝体·低转卡牌增伤（用户 2026-11-28 三项调整之一）。
//
// 用户原话拆解：
//   第一把「X 转真元会让低于 X 转的卡牌伤害翻 X 倍」→ **删除**（原实现在 GuEconomyPatch
//     的 Hook.ModifyDamage Postfix 里，对所有无极魔尊无条件生效）。
//   第二把「X 转真元会让低于 X 转的卡牌伤害翻 X 减 Y 倍，Y 为卡牌当前转数」
//     → **加到十绝体的所有遗物里**（= 只有**持有任一十绝体遗物**才生效）。
//
// ★ 关于倍率式子：`X − Y`（玩家转数 − 卡牌转数）这一项，被删除的旧实现**本来就是这个式子**
//   （旧代码 `int mult = GuEconomy.Rank - GuEconomy.CardTurn(cardSource)`）。
//   所以本轮真正的改动不是算式，而是**加了持有门槛**：
//     旧：是无极魔尊 → 一律享受倍率
//     新：是无极魔尊 **且持有任一十绝体遗物** → 才享受倍率
//   这一点如实说明，不假称算式从 ×X 改成了 ×(X−Y)。
//
// 【为什么用 Harmony Postfix 而不是给遗物加 Power】
// 十绝体本体是**遗物**（WujimozunRelic5~15，见 GuBody.Map），不是能重写
// `ModifyDamageMultiplicative` 的 PowerModel；给它们各造一个 Power 再每场开战重挂，
// 改动面与风险都更大。伤害结算的唯一汇聚点是 `Hook.ModifyDamage`，在这里按
// 「是否持有十绝体」判定一处即可覆盖全部 10 个体质，且预览阶段无副作用
// （只读判定 + 只改倍率，不写状态、不吃标记）。
//
// 【与旧实现一致的两条边界】
//   1) 只对**本地玩家自己**打出的卡生效（LocalContext.IsMe(dealer) + cardSource 非空）。
//   2) 倍率 >1 才乘（卡牌转数 ≥ 玩家转数−1 时不放大；等于 1 倍不乘，避免无谓的取整扰动）。
//   怪物侧受伤倍率（怪物转数 − 玩家转数）仍在 GuEconomyPatch，本轮**未动**。
#nullable enable
using System;
using HarmonyLib;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>十绝体低转增伤的持有判定与倍率计算（与补丁分开，便于日志/面板复用）。</summary>
internal static class GuShijueDamageScale
{
    /// <summary>是否持有任一十绝体遗物（10 个体质任一即算，含仙胎蛊一并获得的全套）。</summary>
    internal static bool HasAnyBody(Player? p)
    {
        try { return GuBody.Owned(p).Count > 0; }
        catch { return false; }
    }

    /// <summary>倍率 = 玩家转数 − 卡牌转数；不足 2 倍一律按 1 处理（不放大）。</summary>
    internal static int Multiplier(CardModel card)
    {
        int mult = GuEconomy.Rank - GuEconomy.CardTurn(card);
        return mult > 1 ? mult : 1;
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
public static class GuShijueDamageScalePatch
{
    [HarmonyPostfix]
    private static void AfterModifyDamage(ref decimal __result, Creature? dealer, CardModel? cardSource)
    {
        try
        {
            if (__result <= 0m || dealer is null) return;
            if (cardSource is null) return;                        // 只作用于「打出卡牌」这一路
            if (!LocalContext.IsMe(dealer)) return;                // 只放大本地玩家自己的输出
            Player? p = dealer.Player;
            if (p is null || !GuWheelChars.IsWuji(p)) return;      // 只对本模组角色生效
            if (!GuShijueDamageScale.HasAnyBody(p)) return;        // ★门槛：必须持有十绝体遗物

            int mult = GuShijueDamageScale.Multiplier(cardSource);
            if (mult <= 1) return;
            __result *= mult;
        }
        catch (Exception e) { GD.PrintErr("[十绝体增伤] 倍率钩子失败: " + e.Message); }
    }
}
