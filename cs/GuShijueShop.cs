// 万金妙华体·商店与金币（用户 2026-11-28 全量实装）。
// 设定原文：「战斗结束时获得的金币和元石翻倍，商店物品始终对你打五折」。
//
// 为什么用 Harmony 而不是遗物覆写：万金妙华体本体是角色工程自动生成的
// ExampleMod.WujimozunRelic11，我们不能改它源码去 override ModifyMerchantPrice，
// 所以在本模组统一挂 Hook 静态分发点，按「玩家是否持有该体质」判定。
//
// 落点（逐行核对本体源码）：
//   · Hook.ModifyMerchantPrice(IRunState, Player, MerchantEntry, decimal)  — 商店价目出口，
//     MerchantEntry.Cost 内部调用（本体 MembershipCard 就是这么打五折的）。
//   · PlayerCmd.GainGold(decimal, Player, bool) — 加金币唯一入口；翻倍=再补一份等额，
//     必须用重入护栏（补的那次会再次进本 Postfix，否则无限递归）。
//     元石由既有 GuEcoGoldPatch 按「金币等额送元石」联动，金币翻倍后元石自然跟着翻倍。
#nullable enable
using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>万金妙华体：商店物品永远五折。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMerchantPrice))]
public static class GuShopHalfPricePatch
{
    [HarmonyPostfix]
    private static void AfterPrice(IRunState runState, Player player, MerchantEntry entry, ref decimal __result)
    {
        try
        {
            if (player is null) return;
            if (!GuWheelChars.IsWuji(player)) return;
            if (!GuBody.Has(player, "万金妙华体")) return;
            if (__result <= 0m) return;
            __result = Math.Max(1m, __result * 0.5m);   // 至少留 1 金，别把价格压成 0
            GD.Print("[十绝体] 万金妙华体：商店五折 → " + __result);
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 商店折扣失败: " + e.Message); }
    }
}

/// <summary>
/// 万金妙华体：战斗结束获得的金币翻倍（元石靠 GuEcoGoldPatch 的等额联动自然跟着翻倍）。
/// 重入护栏 _busy：补发那次不再二次翻倍。
/// </summary>
[HarmonyPatch(typeof(PlayerCmd), nameof(PlayerCmd.GainGold))]
public static class GuGoldDoublePatch
{
    private static bool _busy;

    [HarmonyPostfix]
    private static void AfterGold(decimal amount, Player player)
    {
        if (_busy) return;
        try
        {
            if (amount <= 0m || player is null) return;
            if (!GuWheelChars.IsWuji(player)) return;
            if (!GuBody.Has(player, "万金妙华体")) return;

            _busy = true;
            try { _ = PlayerCmd.GainGold(amount, player); }
            finally { _busy = false; }
            GD.Print("[十绝体] 万金妙华体：金币翻倍 → 额外 +" + amount + "（元石同步 +" + amount + "）");
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 金币翻倍失败: " + e.Message); }
        finally { _busy = false; }
    }
}
