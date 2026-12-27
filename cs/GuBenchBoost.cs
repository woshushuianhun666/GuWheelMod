// 备置的代价：怪物强化（用户 2026-11-28 需求）。
//   每往备置区放入一张牌 → 怪物**血量上限 +10%**、怪物**造成伤害 +10%**。
//   由 GuBenchSettings.MonsterBoost 单独控制，**默认关闭**；界面上有开关与提示。
//
// 【数值口径】按「当前备置张数」线性累加：n 张 → 倍率 1 + 0.1n。
//   拖回参战张数减少 → 倍率同步回落（不是永久累积），这样开关和备置数量始终一致。
//
// 【血量落点】Hook.BeforeCombatStart 的 Postfix（开战时全部敌人已就位）
//   + Hook.AfterCreatureAddedToCombat 的 Postfix（战斗中新增的怪，含召唤出来的敌人）。
//   ⚠ 每只怪只抬一次：用 ConditionalWeakTable 打标，战斗结束随 Creature 实例回收，
//     不写存档、不污染下一场。倍率在抬血那一刻按当时备置数定下（战斗中本来也不许改备置）。
//   ⚠ SetMaxHpInternal 会把 CurrentHp 夹到新上限，所以随后必须把当前血也补到新上限，
//     否则「上限涨了但血没涨」，等于没强化。
//
// 【伤害落点】Hook.ModifyDamage 的 Postfix，只算「怪物 → 本地玩家」这一方向，
//   排除 IsPet（召唤物不算怪物）。写法照既有 GuEcoDamagePatch。
//
// ⚠ 全部 try/catch：任何一处失败只丢强化效果，不影响战斗本身。
#nullable enable
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>怪物强化的账本与工具。</summary>
internal static class GuBenchBoost
{
    /// <summary>已抬过上限的怪物（每只一次；随实例回收，不入存档）。</summary>
    private static readonly ConditionalWeakTable<Creature, Box> Scaled = new();
    private sealed class Box { public bool Done; }

    /// <summary>取本地玩家（局未开始/主菜单时返回 null）。</summary>
    internal static Player? Me()
    {
        try
        {
            var rm = RunManager.Instance;
            if (rm is null || !rm.IsInProgress) return null;
            return LocalContext.GetMe(rm.DebugOnlyGetState());
        }
        catch { return null; }
    }

    /// <summary>给一只怪抬血量上限（幂等）。返回是否真的抬了。</summary>
    internal static bool ScaleHp(Creature? c, Player? me)
    {
        try
        {
            if (c is null || me is null) return false;
            if (!c.IsMonster || c.IsPet) return false;      // 召唤物不强化
            if (!GuBenchSettings.MonsterBoost) return false;
            if (!GuBench.Enabled(me)) return false;

            // 已抬过就跳过（开战钩子与入场钩子可能都命中同一只）
            if (Scaled.TryGetValue(c, out var b) && b.Done) return false;

            decimal mult = GuBenchSettings.BoostMultiplier(me);
            if (mult <= 1m) return false;

            int oldMax = c.MaxHp;
            decimal newMax = Math.Max(1m, Math.Round(oldMax * mult, MidpointRounding.AwayFromZero));
            if (newMax <= oldMax) return false;

            c.SetMaxHpInternal(newMax);
            c.SetCurrentHpInternal(newMax);   // 上限涨了当前血也要跟上，否则等于没强化
            Scaled.AddOrUpdate(c, new Box { Done = true });

            GD.Print("[备置强化] " + c.ModelId.Entry + " 血量上限 " + oldMax + " → " + c.MaxHp
                + "（备置 " + GuBench.Count(me) + " 张，×" + mult + "）");
            return true;
        }
        catch (Exception e) { GD.PrintErr("[备置强化] 抬血失败: " + e.Message); return false; }
    }
}

/// <summary>开战时给全部敌人抬血量上限。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuBenchBoostCombatStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(IRunState runState, ICombatState? combatState)
    {
        try
        {
            if (!GuBenchSettings.MonsterBoost) return;
            if (combatState is null) return;
            var me = runState is null ? GuBenchBoost.Me() : LocalContext.GetMe(runState);
            if (me is null || !GuBench.Enabled(me)) return;
            foreach (var c in combatState.Enemies) GuBenchBoost.ScaleHp(c, me);
        }
        catch (Exception e) { GD.PrintErr("[备置强化] 开战抬血失败: " + e.Message); }
    }
}

/// <summary>战斗中新增的怪物也要抬（含中途召唤出来的敌人）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCreatureAddedToCombat))]
internal static class GuBenchBoostCreatureAddedPatch
{
    [HarmonyPostfix]
    private static void AfterAdded(Creature creature)
    {
        try
        {
            if (!GuBenchSettings.MonsterBoost) return;
            GuBenchBoost.ScaleHp(creature, GuBenchBoost.Me());
        }
        catch { }
    }
}

/// <summary>怪物打玩家的伤害按备置张数加成。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class GuBenchBoostDamagePatch
{
    [HarmonyPostfix]
    private static void AfterModifyDamage(ref decimal __result, Creature? dealer, Creature? target)
    {
        try
        {
            if (__result <= 0m) return;
            if (!GuBenchSettings.MonsterBoost) return;
            if (dealer is null || !dealer.IsMonster || dealer.IsPet) return;
            if (target is null || !target.IsPlayer || target.IsPet) return;

            Player? victim = target.Player;
            if (victim is null || !LocalContext.IsMe(victim)) return;
            if (!GuBench.Enabled(victim)) return;

            decimal mult = GuBenchSettings.BoostMultiplier(victim);
            if (mult > 1m) __result *= mult;
        }
        catch (Exception e) { GD.PrintErr("[备置强化] 伤害加成失败: " + e.Message); }
    }
}