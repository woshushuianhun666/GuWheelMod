// 「要大爱是吧，要仙尊是吧！」·账本与挂钩（2026-11-29 第44轮）。
//
// 层数 0~3，存 GuEconomy 同一份存档（字段 daAiTier，旧档读不到按 0）。
// 挂钩一律用 Hook.xxx 静态入口 + void Postfix + fire-and-forget —— 本工程硬规矩
// （见 GuAttributeRealPowers.cs:478 注释与 godot.log:368）。
#nullable enable
using System;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>难度层数账本（对应 KeQiuQiangZheRunData）。</summary>
internal static class GuDaAi
{
    internal static int Tier
    {
        get => _tier;
        set
        {
            int v = Math.Clamp(value, 0, GuDaAiCombat.MaxTier);
            if (v == _tier) return;
            _tier = v;
            try { GuEconomy.Save(); } catch (Exception e) { GD.PrintErr("[大爱] 存档失败: " + e.Message); }
        }
    }
    private static int _tier;

    internal static bool Maxed => _tier >= GuDaAiCombat.MaxTier;

    internal static bool Active => _tier > 0;

    /// <summary>三层文案（对应 OPTION_QIANG_ZHE.description1/2/3，换成用户指定的口气）。</summary>
    internal static string DescFor(int nextTier) => nextTier switch
    {
        1 => "要大爱是吧，要仙尊是吧！——敌修血厚如渊、甲坚如铁，换更厚的机缘。",
        2 => "要大爱是吧，要仙尊是吧！——敌修所修之法尽数翻倍，换更厚的机缘。",
        3 => "要大爱是吧，要仙尊是吧！——敌修行动如风、压我气机，换更厚的机缘。（最后一次）",
        _ => "天意已极，无可再降。",
    };

    /// <summary>当前层数效果摘要。</summary>
    internal static string Summary()
    {
        if (_tier <= 0) return "未启（敌人保持常态）";
        GuDaAiCombat.Stages(_tier, out int s1, out int s2, out int s3);
        return $"第 {_tier} 层：力量+{s1}／最大生命+{s1 * 80}%／覆甲+{s1}层　"
             + $"·　敌增益翻倍 ×{s2}　·　我方每回合 -{s3} 能量";
    }

    internal static bool AddTier()
    {
        if (Maxed) return false;
        Tier = _tier + 1;
        GD.Print("[大爱] 升至第 " + Tier + " 层：" + DescFor(Tier));
        return true;
    }

    internal static void Reset() { _tier = 0; }

    internal static void LoadFrom(int v) { _tier = Math.Clamp(v, 0, GuDaAiCombat.MaxTier); }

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
}

/// <summary>开战：对全部敌人加压（对应 KeQiuCombat.ApplyToAllEnemiesAsync）。</summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuDaAiCombatStartPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterStart(IRunState runState, ICombatState? combatState)
        => _ = Run(combatState);

    private static async Task Run(ICombatState? combatState)
    {
        try
        {
            GuDaAiCombat.ResetCombat();
            if (!GuDaAi.Active || combatState is null) return;
            await GuDaAiCombat.ApplyToAllEnemiesAsync(combatState, new ThrowingPlayerChoiceContext());
            GD.Print("[大爱] 开战加压完成，第 " + GuDaAi.Tier + " 层");
        }
        catch (Exception e) { GD.PrintErr("[大爱] 开战加压失败: " + e.Message); }
    }
}

/// <summary>中途召唤的敌人也要加压（对应 AfterCreatureAddedToCombat）。</summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.AfterCreatureAddedToCombat))]
internal static class GuDaAiCreatureAddedPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterAdded(Creature creature) => _ = Run(creature);

    private static async Task Run(Creature creature)
    {
        try
        {
            if (!GuDaAi.Active || creature is null || creature.IsPet) return;
            var me = GuDaAi.Me();
            if (me is null) return;
            var mySide = me.Creature?.Side;
            if (mySide is not null && creature.Side == mySide) return;
            await GuDaAiCombat.ApplyToCreatureAsync(creature, new ThrowingPlayerChoiceContext());
        }
        catch (Exception e) { GD.PrintErr("[大爱] 新怪加压失败: " + e.Message); }
    }
}

/// <summary>★敌方回合开始复原（对应 AfterSideTurnStart + 赛尔号魔君接管语义）。</summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuDaAiEnemyTurnStartPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterSide(CombatSide side)
    {
        if (side != CombatSide.Enemy) return;
        _ = Run();
    }

    private static async Task Run()
    {
        try
        {
            if (!GuDaAi.Active) return;
            await GuDaAiCombat.RestoreAllAsync(new ThrowingPlayerChoiceContext());
        }
        catch (Exception e) { GD.PrintErr("[大爱] 敌方回合复原失败: " + e.Message); }
    }
}

/// <summary>★敌方回合结束再补一次（对应 AfterSideTurnEnd）。</summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.BeforeSideTurnEnd))]
internal static class GuDaAiEnemyTurnEndPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void BeforeEnd(CombatSide side)
    {
        if (side != CombatSide.Enemy) return;
        _ = Run();
    }

    private static async Task Run()
    {
        try
        {
            if (!GuDaAi.Active) return;
            await GuDaAiCombat.RestoreAllAsync(new ThrowingPlayerChoiceContext());
        }
        catch (Exception e) { GD.PrintErr("[大爱] 敌方回合末复原失败: " + e.Message); }
    }
}

/// <summary>战斗结束清快照。</summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
internal static class GuDaAiCombatEndPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterEnd(ICombatState? combatState)
    {
        try { GuDaAiCombat.ResetCombat(); }
        catch (Exception e) { GD.PrintErr("[大爱] 清快照失败: " + e.Message); }
    }
}

/// <summary>
/// 战后按层加码奖励（对应 GojoRunSetup.TryModifyRewards）。
/// 每层：40% 金币（以本房间已有金币为基数，无则 25）+ 按精英房抽 3 张牌 + 24% 概率遗物。
/// ★入口是 Hook.ModifyRewards 的静态方法（本体 TryModifyRewards 是 AbstractModel 实例虚方法）。
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.ModifyRewards))]
internal static class GuDaAiRewardPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(IRunState runState, Player player, System.Collections.Generic.List<MegaCrit.Sts2.Core.Rewards.Reward> rewards,
        MegaCrit.Sts2.Core.Rooms.AbstractRoom? room)
    {
        try
        {
            if (player is null || rewards is null) return;
            int tier = GuDaAi.Tier;
            if (tier <= 0) return;
            if (room is not MegaCrit.Sts2.Core.Rooms.CombatRoom) return;

            int baseGold = 25;
            try
            {
                var g = rewards.OfType<MegaCrit.Sts2.Core.Rewards.GoldReward>()
                    .Select(r => r.Amount).FirstOrDefault(a => a > 0);
                if (g > 0) baseGold = g;
            }
            catch { }

            int amount = Math.Max(1, (int)Math.Round(baseGold * 0.4f));
            var rng = player.RunState?.Rng?.CombatTargets;
            int added = 0;

            for (int i = 0; i < tier; i++)
            {
                try { rewards.Add(new MegaCrit.Sts2.Core.Rewards.GoldReward(amount, player)); added++; }
                catch (Exception e) { GD.PrintErr("[大爱] 追加金币失败: " + e.Message); }

                try
                {
                    rewards.Add(new MegaCrit.Sts2.Core.Rewards.CardReward(
                        CardCreationOptions.ForRoom(player, RoomType.Elite), 3, player));
                    added++;
                }
                catch (Exception e) { GD.PrintErr("[大爱] 追加卡牌失败: " + e.Message); }

                try
                {
                    if (rng is not null && rng.NextInt(100) < 24)
                    {
                        rewards.Add(new MegaCrit.Sts2.Core.Rewards.RelicReward(player));
                        added++;
                    }
                }
                catch (Exception e) { GD.PrintErr("[大爱] 追加遗物失败: " + e.Message); }
            }

            if (added > 0)
                GD.Print($"[大爱] 战后加码：第 {tier} 层 → 追回 {added} 项（金币基数 {baseGold}，每次 +{amount}）");
        }
        catch (Exception e) { GD.PrintErr("[大爱] 战后加码整体失败: " + e.Message); }
    }
}