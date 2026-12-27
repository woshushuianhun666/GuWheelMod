// GuShopPatches —— 商店花钱、捡到药水，这两件事系统也该有反应（R1015）。
//
// 病根：R1009 只接了「拿奖励 / 嗑药 / 换幕」三种选择，商店买东西一声不吭。
// 可商店恰恰是玩家最容易暴露性格的地方：舍不得钱的人、见药水就买的人、
// 盯着 Boss 遗物咬牙买的人。系统要是连这个都不记，那它只是个战报插件。
//
// 只挂两个最稳的 Hook（签名已用 ilspycmd 核过 Hook 静态方法表）：
//   AfterItemPurchased(IRunState, Player, MerchantEntry, int goldSpent) → 在店里买了一样
//   AfterPotionProcured(IRunState, ICombatState?, PotionModel)          → 手里多了一瓶
//
// 名字只取类型名（MerchantEntry 是抽象基类，子类名才说明买的是卡/遗物/药水），
// 不碰任何成员：模型换版本改属性名也不会把我们编译挂掉。

using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuWheelMod.TianJi
{
    public static class GuShopPatchState
    {
        public static string LastError = "";
    }

    // ① 商店里买了一样东西：花钱 + 选择，两笔都要记
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterItemPurchased))]
    public static class GuShopBuyPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Player player, MerchantEntry itemPurchased, int goldSpent)
        {
            try
            {
                if (player is null) return;
                if (GuNarrBridge.IsOurHost is not null && !GuNarrBridge.IsOurHost(player)) return;
                GuTianJiWiring.RememberRun(runState);
                string what = itemPurchased?.GetType().Name ?? "Item";
                GuTianJiWiring.OnPurchase(what, goldSpent);
            }
            catch (Exception e) { GuShopPatchState.LastError = "shop.buy:" + e.Message; }
        }
    }

    // ② 手里多了一瓶药水（买的、捡的、事件给的都算）：这是「收获」，不是「花出去」
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionProcured))]
    public static class GuShopPotionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, PotionModel potion)
        {
            try
            {
                string what = potion?.GetType().Name ?? "Potion";
                GuTianJiWiring.OnPotionGot(what);
            }
            catch (Exception e) { GuShopPatchState.LastError = "shop.potion:" + e.Message; }
        }
    }
}
