// 九转至尊仙胎蛊（2026-11-26 用户需求，设计文档此前无设定，数值以本次口述为准）。
//   获得时：修为转数**替换为 6 转**；获得**全部十绝体遗物**；**免疫十绝体负面效果**；
//           **所有种类道痕各 2000**（不互斥）。
//   进入战斗：敌人修为转数 **+1**。
//   击杀敌人：**永久获得该敌人最多一项道痕的一半**，并**修为 +1**。
//
// 敌人道痕：本体没有道痕概念，这里给敌人也建一份「本场道痕」估算——
// 按其转数给基础量（每转 200），击杀时取其最大值的一半掠夺。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>敌人本场道痕（按转数估算，供击杀掠夺）。</summary>
internal static class GuFoeDaoHen
{
    private static readonly ConditionalWeakTable<Creature, Box> Map = new();
    private sealed class Box { public int Amount; }

    /// <summary>取（首次按转数初始化：每转 200 点）。</summary>
    internal static int Of(Creature c)
    {
        if (Map.TryGetValue(c, out var b)) return b.Amount;
        int rank = Math.Max(1, GuMonsterRank.Of(c));
        int amount = rank * 200;
        Map.Add(c, new Box { Amount = amount });
        return amount;
    }
}

/// <summary>仙胎蛊获得时的一次性效果。</summary>
[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain),
    new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
public static class GuXianTaiObtainPatch
{
    [HarmonyPostfix]
    private static void AfterObtain(RelicModel relic, Player player)
    {
        try
        {
            if (relic is null || player is null) return;
            if (!LocalContext.IsMe(player) || !GuWheelChars.IsWuji(player)) return;
            if (!string.Equals(relic.GetType().Name, "WujimozunRelic15X", StringComparison.OrdinalIgnoreCase)) return;
            if (!GuEconomy.BodyPaid.Add("xiantai")) return;   // 一次性

            // ① 修为转数替换为 6 转
            GuEconomy.Rank = 6;
            GuAscension.Ascended = true;
            // ①b 角色工程带空窍链时：把链遗物直接换成仙窍六转（否则 Rank=6 与空窍一转并存）
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("GuKongQiaoChain.GuChainBridge");
                    if (t is null) continue;
                    var m = t.GetMethod("JumpToXian6", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    m?.Invoke(null, new object[] { player });
                    break;
                }
            }
            catch (Exception ex) { GD.PrintErr("[仙胎蛊] 链直入六转失败: " + ex.Message); }
            // ② 所有种类道痕各 2000（不互斥）
            GuDaoHen.AddAll(2000);
            // ③ 获得全部十绝体遗物（其负面效果由 HasXianTai 豁免）
            GuBodyGrant.GrantAll(player);
            GuEconomy.Save(); GuEconomy.Notify();
            GD.Print("[仙胎蛊] 获得 → 修为置 6 转、全十绝体到手（免疫其负面）、各流派道痕 +2000");
        }
        catch (Exception e) { GD.PrintErr("[仙胎蛊] 获得结算失败: " + e.Message); }
    }
}

/// <summary>击杀敌人：掠夺其最多道痕的一半 + 修为 +1。</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterDeath))]
public static class GuXianTaiKillPatch
{
    [HarmonyPostfix]
    private static void AfterDeath(Creature creature)
    {
        try
        {
            if (creature is null || !creature.IsMonster || creature.IsPet) return;
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            Player? p = rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (p is null || !GuWheelChars.IsWuji(p)) return;
            if (!GuBodyGrant.HasXianTai(p)) return;

            int foe = GuFoeDaoHen.Of(creature);
            int gain = foe / 2;
            if (gain > 0)
            {
                // 掠夺计入玩家最多的一项流派（没有则归律道）
                string school = GuDaoHen.Book.Count == 0
                    ? "律道"
                    : GuDaoHen.Book.OrderByDescending(kv => kv.Value).First().Key;
                GuDaoHen.Add(school, gain);
            }
            GuEconomy.XiuWei += 3;   // 设定原文「并使修为加3」（2026-11-28 按设定原文校正，原为 +1）
            GuEconomy.Save(); GuEconomy.Notify();
            GD.Print("[仙胎蛊] 击杀 " + creature.ModelId.Entry + " → 掠夺道痕 +" + gain
                + "（敌 " + foe + " 的一半），修为 +3");
            GuProgress.Check(p);
            GuChainNudge.Go(p);   // 链在位时即时结算晋升，不等下个房间
        }
        catch (Exception e) { GD.PrintErr("[仙胎蛊] 击杀掠夺失败: " + e.Message); }
    }
}
