// ─────────────────────────────────────────────────────────────────────────────
//  GuHaoPortPatch —— 「更嚎的体验」（工坊 3748889938）功能复刻，第一批
//  （用户口径 2026-12-27：「把 3748889938 这个模组的相关功能复刻到我们模组中，
//    MOD 配置界面还有蛊界控制台实现相关的功能」）
//
//  源模组卖点：一组**可以单独开关**的加难度改动。故本文件每个功能都是独立开关，默认关。
//
//  第一批（本文件）：
//    1) 每幕血量倍率 —— 五幕各一个百分比（默认 100），只作用于**敌方** creature。
//       挂点：Creature.ScaleMonsterHpForMultiplayer(EncounterModel?, int playerCount, int actIndex)
//         · CombatState.cs:249 对每只怪都调用一次，actIndex 直接传进来（0 基），SP 下本体
//           方法体因 playerCount!=1 早退，但 **Postfix 照跑** ⇒ 拿得到 actIndex 又不碰本体逻辑。
//         · 必须在 SetUniqueMonsterHpValue 之后（CombatState.cs:248 先随机血量、249 再缩放）。
//    2) 更好的商店删牌 —— 牌组张数不大于 25 时商店不再提供删牌。
//       挂点：MerchantCardRemovalEntry.DoCardRemoval(Player, bool) static ⇒ Task<bool>
//         · Prefix 直接给 __result = Task.FromResult(false) 并 return false（不改本体方法体）。
//
//  ⚠ 全部补丁必须登记 ModEntry.cs 的 Group1，否则白名单静默 skip（E-670 坑）。
//  ⚠ 全部 try/catch，异常一律放行原逻辑。
//  ⚠ 双端同源：键位在 GuModSettings（hao_act_hp_on / hao_act_hp_act1..5 / hao_shop_removal_gate），
//     RitsuLib 设置页「更嚎的体验（复刻）」分区与蛊界配置台 AllRows 同键同默认。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;

namespace GuZhenRenWujiGuzhenrenChar;

// ═══════════════════════════════════════════════════════════════════════════
//  1) 每幕血量倍率
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(Creature), nameof(Creature.ScaleMonsterHpForMultiplayer))]
internal static class GuHaoActHpPatch
{
    private static void Postfix(Creature __instance, int actIndex)
    {
        try
        {
            if (!GuModSettings.HaoActHpOn) return;
            if (__instance == null) return;
            if (__instance.Monster == null) return;       // 只碰敌方，玩家/宠物不放大

            int pct = GuModSettings.HaoActHpPercent(actIndex);
            if (pct == 100) return;

            int before = __instance.MaxHp;
            if (before <= 0) return;

            decimal scaled = Math.Round(before * (decimal)pct / 100m, MidpointRounding.AwayFromZero);
            if (scaled < 1m) scaled = 1m;
            int after = (int)scaled;
            if (after == before) return;

            __instance.SetMaxHpInternal(after);
            __instance.SetCurrentHpInternal(after);
            Log.Info($"[更嚎] 每幕血量倍率命中: 第 {actIndex + 1} 幕 {before}→{after}（{pct}%，怪={__instance.Monster.Id.Entry}）", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[更嚎] 每幕血量倍率异常，按原血量放行: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  2) 更好的商店删牌（牌组 ≤ 25 张时不给删）
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(MerchantCardRemovalEntry), nameof(MerchantCardRemovalEntry.DoCardRemoval))]
internal static class GuHaoShopRemovalGatePatch
{
    /// <summary>源模组口径：「只有牌组大于 25 时可以使用」。</summary>
    private const int MinDeckForRemoval = 25;

    private static bool Prefix(Player player, ref Task<bool> __result)
    {
        try
        {
            if (!GuModSettings.HaoShopRemovalGate) return true;
            if (player == null) return true;

            int count = 0;
            var deck = player.Deck;
            if (deck != null)
            {
                foreach (var _ in deck.Cards) count++;
            }
            if (count > MinDeckForRemoval) return true;

            Log.Info($"[更嚎] 更好的商店删牌拦下: 牌组 {count} 张 ≤ {MinDeckForRemoval}，本次不可删牌", 2);
            __result = Task.FromResult(false);
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn("[更嚎] 商店删牌门槛异常，按原逻辑放行: " + ex.Message, 2);
            return true;
        }
    }
}
