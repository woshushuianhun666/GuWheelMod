// 十绝体·获得代价与出牌抽牌（2026-11-26 用户新数值）。
//
// ① 获得任一十绝体遗物时：**生命上限 -33%、寿元上限 -33%**（一次性，按遗物实例幂等）
//    ⚠ 用户实测反馈「反而加了上限」——原因是此前只有森海轮回体的升转加血在跑，
//    没有实现「获得时扣减」这条。这里补上，且与森海加血是两件独立的事。
// ② 持有十绝体时：**每打出 4 张牌抽 1 张**（独立计数，不与元石的「每6张」混用）
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>获得十绝体的代价：生命上限与寿元上限各**永久** -33%（用户 2026-11-26 明确）。</summary>
// 0.114.0 起 RelicCmd.Obtain 有两个重载（泛型 Obtain<T>(Player) 与 Obtain(RelicModel, Player, int)），
// 只写方法名会让 Harmony 报 "Ambiguous match"，因此必须显式指定参数类型数组。
[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain), new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
public static class GuBodyObtainCostPatch
{
    [HarmonyPostfix]
    private static void AfterObtain(RelicModel relic, Player player)
    {
        try
        {
            if (relic is null || player is null) return;
            if (!LocalContext.IsMe(player) || !GuWheelChars.IsWuji(player)) return;
            if (!GuBody.IsBodyRelic(relic)) return;
            // 仙胎蛊：免疫十绝体负面效果（用户 2026-11-26）
            if (GuBodyGrant.HasXianTai(player))
            {
                GD.Print("[仙胎蛊] 免疫十绝体负面：跳过 -33% 代价");
                return;
            }

            // **永久**：已扣过的记在存档里（BodyPaid），读档/重复获得都不再扣、也不恢复
            string key = relic.GetType().Name;
            if (!GuEconomy.BodyPaid.Add(key)) return;

            var c = player.Creature;
            if (c is not null && c.MaxHp > 1)
            {
                int cut = (int)Math.Floor(c.MaxHp * 0.33m);
                int newMax = Math.Max(1, c.MaxHp - cut);
                // SetMaxHp 会同时把当前血夹到新上限 → 永久生效
                _ = CreatureCmd.SetMaxHp(c, newMax);
                GD.Print("[十绝体] 获得 " + key + "：生命上限永久 -33%（-" + cut + " → " + newMax + "）");
            }

            // 寿元上限永久 -33%，当前寿元夹到新上限
            int capBefore = GuEconomy.ShouYuanCap;
            int cutCap = (int)Math.Floor(capBefore * 0.33m);
            GuEconomy.ShouYuanCap = Math.Max(1, capBefore - cutCap);
            if (GuEconomy.ShouYuan > GuEconomy.ShouYuanCap) GuEconomy.ShouYuan = GuEconomy.ShouYuanCap;
            GuEconomy.Save(); GuEconomy.Notify();
            GD.Print("[十绝体] 寿元上限永久 -33%（" + capBefore + " → " + GuEconomy.ShouYuanCap
                + "，当前寿元 " + GuEconomy.ShouYuan + "）");
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 获得代价结算失败: " + e.Message); }
    }
}

/// <summary>
/// 森海轮回体·额外增加 40 初始生命上限（用户设定，2026-11-28 补实装）。
/// 与 -33% 代价是两件独立的事：先扣三成，再 +40（同一只遗物只算一次，走 BodyPaid 幂等）。
/// </summary>
[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain), new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
public static class GuSenghaiHpPatch
{
    [HarmonyPostfix]
    private static void AfterObtain(RelicModel relic, Player player)
    {
        try
        {
            if (relic is null || player is null) return;
            if (!LocalContext.IsMe(player) || !GuWheelChars.IsWuji(player)) return;
            if (!string.Equals(relic.GetType().Name, "WujimozunRelic8", StringComparison.OrdinalIgnoreCase)) return;
            if (!GuEconomy.BodyPaid.Add("senghai:hp40")) return;   // 一次性
            var c = player.Creature;
            if (c is null) return;
            _ = CreatureCmd.SetMaxHp(c, c.MaxHp + 40);
            GD.Print("[十绝体] 森海轮回体：初始生命上限 +40（现 " + c.MaxHp + "）");
            GuEconomy.Save(); GuEconomy.Notify();
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 森海加血失败: " + e.Message); }
    }
}

/// <summary>持有十绝体：每打出 4 张牌抽 1 张。</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterCardPlayed))]
public static class GuBodyDrawPatch
{
    private static int _count;

    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try
        {
            Player? p = cardPlay?.Player;
            if (p is null || !LocalContext.IsMe(p) || !GuWheelChars.IsWuji(p)) return;
            if (GuBody.Owned(p).Count == 0) return;   // 没十绝体不生效
            // 道痕：每打出 1 张牌 +2 点，**计入打出那张卡自己的道**（2026-11-28 修正：
            // 原先不分牌一律加到「最多那道」，导致打律道卡却涨宙道）
            GuDaoHenBook.AddForCard(cardPlay?.Card, 2);
            _count++;
            if (_count < 4) return;
            _count = 0;
            _ = DrawOne(p);
            // 北冥冰魄体：每打出 4 张牌 → **所有敌人**缓慢翻倍（用户 2026-11-27 实测反馈补上）。
            if (GuBody.Has(p, "北冥冰魄体")) _ = GuShijueSlow.DoubleAllFoes(p);
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 出牌抽牌失败: " + e.Message); }
    }

    private static async Task DrawOne(Player p)
    {
        try
        {
            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.HookPlayerChoiceContext(
                p, LocalContext.NetId ?? 0UL,
                MegaCrit.Sts2.Core.Entities.Multiplayer.GameActionType.Combat);
            await CardPileCmd.Draw(ctx, 1m, p);
            GD.Print("[十绝体] 每 4 张牌 → 抽 1 张");
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 抽牌失败: " + e.Message); }
    }

    internal static void ResetAll() => _count = 0;
}
