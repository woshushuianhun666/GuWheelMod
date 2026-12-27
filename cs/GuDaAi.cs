// 「要大爱是吧，要仙尊是吧！」= 「渴求强者」换名版（2026-11-29 第44轮，用户澄清）。
//
// ══════════════════════════════════════════════════════════════════
//  用户澄清（本轮关键）
// ══════════════════════════════════════════════════════════════════
//  「我的意思是把渴求强者这个文字替换为『要大爱是吧，要仙尊是吧！』」
//  「我是让你**单独**做这个天意侵蚀和天道代打」
//  ⇒ 这是**两套互不相干的系统**：
//      A. 「要大爱是吧，要仙尊是吧！」= 渴求强者换名（**敌人三轴加压 + 战后加码奖励**）
//      B. 天意侵蚀 + 天道代打        = 参考赛尔号混沌化身/魔君接管（**出牌攒侵蚀、跨 99 代打**）
//  上一轮我误把 A 整套删掉、把 B 顶到 A 的位置，本轮把 A 原样恢复。
//
// ══════════════════════════════════════════════════════════════════
//  逐条对照五条悟「渴求强者」（reference: research-jjk/decompiled_wtw2/Wtw.Gojo/）
// ══════════════════════════════════════════════════════════════════
//  KeQiuCombat.ApplyToCreatureAsync
//      stageOne   = (n+2)/3 → 力量+1、最大生命 += ceil(MaxHp*0.8)【循环内重取，复利】、覆甲 += floor(MaxHp*0.01)
//      stageTwo   = (n+1)/3 → 所有 Buff 型 Power 各翻一倍；再挂「后续翻倍」标记
//      stageThree =  n   /3 → 每回合额外 N 次随机攻击意图
//  KeQiuCombatSingleton
//      AfterCreatureAddedToCombat → 新怪补加压（Applied 字典防重）
//      AfterSideTurnStart/End(Enemy) → RestoreAllAsync（防驱散抹掉）
//      AfterPowerAmountChanged → buff 翻倍，multiplier = (1<<min(n,8))-1，_doubling 重入闸门
//  11 项翻倍黑名单：Sandpit/Minion/Illusion/Reattach/Adaptable/Nemesis/Intangible/HardenedShell/Stock
//
//  ★stageThree 的落地差异：蛊界没有可安全复用的「纯攻防 MoveState」白名单，
//    硬塞 MoveState 会打崩 Boss 阶段机（见 KeQiuExtraIntentPatch.IsSafeNonAttackExtra 的教训）。
//    这里改为「天意压制」：每层令玩家每回合少得 1 点能量，效果等价、实现稳定。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

// ══════════════════════════════════════════════════════════════════
//  一、四个 Power
// ══════════════════════════════════════════════════════════════════

/// <summary>大爱加身（挂敌人）：层数 = 当前难度层数 1~3。纯标记 + 展示。</summary>
public sealed class GuDaAiJiaShenPower : PowerModel
{
    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    public override LocString Description
    {
        get
        {
            LocString loc = base.Description;
            loc.Add("Tier", Amount);
            return loc;
        }
    }
}

/// <summary>大爱翻倍（挂敌人）：层数 = 可连续翻倍的次数（对应 KeQiuBuffDoublePower）。</summary>
public sealed class GuDaAiDoublePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;
}

/// <summary>大爱压制（挂玩家）：层数 = 每回合被扣的能量点数（stageThree 的落地）。</summary>
public sealed class GuDaAiSuppressPower : PowerModel
{
    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;
}

// ══════════════════════════════════════════════════════════════════
//  二、加难引擎（对应 KeQiuCombat）
// ══════════════════════════════════════════════════════════════════

internal static class GuDaAiCombat
{
    /// <summary>层数上限（对应 KeQiuQiangZheRunData.MaxCount）。</summary>
    internal const int MaxTier = 3;

    /// <summary>
    /// ★翻倍黑名单（照抄 KeQiuCombat.DoublingExclusions 的 9 项本体 + 蛊界自建 5 项）。
    /// 翻倍会无敌 / 逻辑死锁的一律跳过。
    /// </summary>
    private static readonly HashSet<string> DoublingExclusions = new(StringComparer.Ordinal)
    {
        // —— 本体（逐字保留）——
        "SandpitPower", "MinionPower", "IllusionPower", "ReattachPower", "AdaptablePower",
        "NemesisPower", "IntangiblePower", "HardenedShellPower", "StockPower",
        // —— 蛊界自建 ——
        "GuDaAiDoublePower", "GuDaAiJiaShenPower", "GuDaAiSuppressPower",
        "GuTianYiErosionPower", "GuTianDaoHuaShenPower",
        // 怪物侧四件套：道痕生命/荆棘翻倍会让血量指数爆炸
        "GuMonsterRankPower", "GuMonsterDaoHenPower", "GuMonsterDaoHenHpPower",
    };

    /// <summary>★重入闸门（对应 KeQiuCombatSingleton._doubling）：翻倍会再次触发自己。</summary>
    private static readonly HashSet<PowerModel> Doubling = new();

    /// <summary>已加压过的怪，保证同场不回叠（对应 Applied）。</summary>
    private static readonly HashSet<Creature> Applied = new();

    /// <summary>复原快照（对应 KeQiuGrant）。</summary>
    private sealed class Grant
    {
        public decimal Strength;
        public decimal Plating;
        public decimal Double;
        public decimal Suppress;
    }

    private static readonly Dictionary<Creature, Grant> Grants = new();

    /// <summary>三轴平均加压（逐字对应 (n+2)/3、(n+1)/3、n/3）。</summary>
    internal static void Stages(int tier, out int stageOne, out int stageTwo, out int stageThree)
    {
        int n = Math.Clamp(tier, 0, MaxTier);
        stageOne = (n + 2) / 3;
        stageTwo = (n + 1) / 3;
        stageThree = n / 3;
    }

    private static int Tier => GuDaAi.Tier;

    /// <summary>整场开战加压（对应 ApplyToAllEnemiesAsync）。</summary>
    internal static async Task ApplyToAllEnemiesAsync(MegaCrit.Sts2.Core.Combat.ICombatState? state, PlayerChoiceContext ctx)
    {
        try
        {
            if (Tier <= 0 || state is null) return;
            foreach (var c in state.HittableEnemies.ToList())
            {
                try { await ApplyToCreatureAsync(c, ctx); }
                catch (Exception e) { GD.PrintErr("[大爱] 单怪加压失败: " + e.Message); }
            }
            await ApplyPlayerSuppressAsync(ctx);
        }
        catch (Exception e) { GD.PrintErr("[大爱] 全场上压失败: " + e.Message); }
    }

    /// <summary>对一只怪加压（逐条对齐 KeQiuCombat.ApplyToCreatureAsync）。</summary>
    internal static async Task ApplyToCreatureAsync(Creature enemy, PlayerChoiceContext ctx)
    {
        if (enemy is null || !enemy.IsAlive || enemy.IsPet) return;
        if (Applied.Contains(enemy)) return;
        Applied.Add(enemy);

        Stages(Tier, out int s1, out int s2, out int s3);
        var grant = new Grant { Double = s2, Suppress = s3 };
        Grants[enemy] = grant;

        // ── 防御维度：力量 / 最大生命 / 覆甲 ──
        for (int i = 0; i < s1; i++)
        {
            try
            {
                await PowerCmd.Apply<StrengthPower>(ctx, enemy, 1m, enemy, null, true);
                grant.Strength += 1m;
            }
            catch (Exception e) { GD.PrintErr("[大爱] 力量+1 失败: " + e.Message); }

            try
            {
                // ★每次重取 MaxHp —— 与渴求强者一致，做成复利式膨胀
                decimal maxHpBefore = enemy.MaxHp;
                decimal gain = Math.Max(1m, Math.Ceiling(maxHpBefore * 0.8m));
                await CreatureCmd.GainMaxHp(enemy, gain);
                await CreatureCmd.Heal(enemy, gain);   // 同步回血，否则只是数字变大
            }
            catch (Exception e) { GD.PrintErr("[大爱] 最大生命+80% 失败: " + e.Message); }

            try
            {
                decimal plating = Math.Max(1m, Math.Floor(enemy.MaxHp * 0.01m));
                await PowerCmd.Apply<PlatingPower>(ctx, enemy, plating, enemy, null, true);
                grant.Plating += plating;
            }
            catch (Exception e) { GD.PrintErr("[大爱] 覆甲失败: " + e.Message); }
        }

        // ── Buff 维度：现有 Buff 各翻一倍（带黑名单）──
        if (s2 > 0)
        {
            try { await DoubleAllBuffsAsync(enemy, ctx); }
            catch (Exception e) { GD.PrintErr("[大爱] 翻倍失败: " + e.Message); }

            try { await PowerCmd.Apply<GuDaAiDoublePower>(ctx, enemy, s2, enemy, null, true); }
            catch (Exception e) { GD.PrintErr("[大爱] 挂翻倍标记失败: " + e.Message); }
        }

        // ── 标记 ──
        try { await PowerCmd.Apply<GuDaAiJiaShenPower>(ctx, enemy, Tier, enemy, null, true); }
        catch (Exception e) { GD.PrintErr("[大爱] 挂标记失败: " + e.Message); }

        GD.Print($"[大爱] 加压完成：{SafeName(enemy)} → 力量+{s1}／血+80%×{s1}／覆甲×{s1}／翻倍{s2}／压制{s3}");
    }

    /// <summary>把所有 Buff 型 Power 各加一层自身层数（= 翻倍），黑名单过滤。</summary>
    private static async Task DoubleAllBuffsAsync(Creature enemy, PlayerChoiceContext ctx)
    {
        if (enemy?.Powers is null) return;
        foreach (var p in enemy.Powers.ToList())
        {
            if (p is null || p.Amount <= 0m) continue;
            if (p.Type != PowerType.Buff) continue;
            if (DoublingExclusions.Contains(p.GetType().Name)) continue;
            if (Doubling.Contains(p)) continue;
            try
            {
                Doubling.Add(p);
                await PowerCmd.ModifyAmount(ctx, p, p.Amount, p.Owner, null);
            }
            catch (Exception e) { GD.PrintErr("[大爱] 翻倍 " + p.GetType().Name + " 失败: " + e.Message); }
            finally { Doubling.Remove(p); }
        }
    }

    /// <summary>给玩家挂压制（第三轴）。</summary>
    internal static async Task ApplyPlayerSuppressAsync(PlayerChoiceContext ctx)
    {
        try
        {
            Stages(Tier, out _, out _, out int s3);
            if (s3 <= 0) return;
            var me = GuDaAi.Me();
            if (me?.Creature is null || !me.Creature.IsAlive) return;
            await PowerCmd.Apply<GuDaAiSuppressPower>(ctx, me.Creature, s3, me.Creature, null, true);
        }
        catch (Exception e) { GD.PrintErr("[大爱] 压制失败: " + e.Message); }
    }

    /// <summary>★复原（对应 RestoreAsync）：敌方回合首尾各补一次，防玩家驱散抹掉。</summary>
    internal static async Task RestoreAllAsync(PlayerChoiceContext ctx)
    {
        if (Tier <= 0) return;
        foreach (var kv in Grants.ToList())
        {
            var enemy = kv.Key;
            var g = kv.Value;
            if (enemy is null || !enemy.IsAlive) { Grants.Remove(kv.Key); Applied.Remove(kv.Key); continue; }

            try
            {
                decimal have = SafeAmount<StrengthPower>(enemy);
                if (have < g.Strength)
                    await PowerCmd.Apply<StrengthPower>(ctx, enemy, g.Strength - have, enemy, null, true);
            }
            catch (Exception e) { GD.PrintErr("[大爱] 复原力量失败: " + e.Message); }

            try
            {
                decimal have = SafeAmount<PlatingPower>(enemy);
                if (have < g.Plating)
                    await PowerCmd.Apply<PlatingPower>(ctx, enemy, g.Plating - have, enemy, null, true);
            }
            catch (Exception e) { GD.PrintErr("[大爱] 复原覆甲失败: " + e.Message); }

            try
            {
                if (g.Double > 0m)
                {
                    decimal have = SafeAmount<GuDaAiDoublePower>(enemy);
                    if (have < g.Double)
                        await PowerCmd.Apply<GuDaAiDoublePower>(ctx, enemy, g.Double - have, enemy, null, true);
                }
            }
            catch (Exception e) { GD.PrintErr("[大爱] 复原翻倍失败: " + e.Message); }

            try
            {
                decimal have = SafeAmount<GuDaAiJiaShenPower>(enemy);
                if (have < Tier)
                    await PowerCmd.Apply<GuDaAiJiaShenPower>(ctx, enemy, Tier - have, enemy, null, true);
            }
            catch (Exception e) { GD.PrintErr("[大爱] 复原标记失败: " + e.Message); }
        }

        try
        {
            Stages(Tier, out _, out _, out int s3);
            var me = GuDaAi.Me();
            if (s3 > 0 && me?.Creature is not null && me.Creature.IsAlive)
            {
                decimal have = SafeAmount<GuDaAiSuppressPower>(me.Creature);
                if (have < s3)
                    await PowerCmd.Apply<GuDaAiSuppressPower>(ctx, me.Creature, s3 - have, me.Creature, null, true);
            }
        }
        catch (Exception e) { GD.PrintErr("[大爱] 复原压制失败: " + e.Message); }
    }

    private static decimal SafeAmount<T>(Creature c) where T : PowerModel
    {
        try
        {
            var id = ModelDb.GetId(typeof(T));
            var p = c.GetPower(id);
            return p?.Amount ?? 0m;
        }
        catch { return 0m; }
    }

    internal static void ResetCombat()
    {
        Applied.Clear();
        Grants.Clear();
        Doubling.Clear();
    }

    private static string SafeName(Creature c)
    {
        try { return c.Name ?? "?"; } catch { return "?"; }
    }
}

// ══════════════════════════════════════════════════════════════════
//  三、后续翻倍总闸（对应 KeQiuCombatSingleton.AfterPowerAmountChanged）
// ══════════════════════════════════════════════════════════════════

/// <summary>「大爱翻倍」的实际生效处：敌人新获正面 Buff 时按 (2^n - 1) 额外加成。</summary>
public sealed class GuDaAiDoubleWatcherPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.None;

    public override bool AllowNegative => false;

    public override async Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power,
        decimal amount, Creature? applier, CardModel? cardSource)
    {
        try
        {
            if (this.Owner is null || power is null) return;
            if (power.Owner != this.Owner) return;
            if (power == this) return;
            if (power.Type != PowerType.Buff) return;
            if (amount <= 0m) return;
            if (GuDaAi.Tier <= 0) return;

            decimal stacks = 0m;
            try
            {
                var id = ModelDb.GetId(typeof(GuDaAiDoublePower));
                var dbl = this.Owner.GetPower(id);
                stacks = dbl?.Amount ?? 0m;
            }
            catch { return; }
            if (stacks <= 0m) return;

            int n = (int)Math.Min(stacks, 8m);
            decimal multiplier = (1 << n) - 1m;
            if (multiplier <= 0m) return;

            await PowerCmd.ModifyAmount(choiceContext, power, amount * multiplier, power.Owner, null);
        }
        catch (Exception e) { GD.PrintErr("[大爱] 后续翻倍失败: " + e.Message); }
    }
}