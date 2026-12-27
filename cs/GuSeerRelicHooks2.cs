// R371 · 第三批复刻遗物的战斗触发分派（开战 / 回合开始 / 回合末 / ModifyDamage / 获得 / 受击挂载）。
//
// 【持有判定】复用 GuXianGuRelicUtil.Has / Foes（同程序集 internal）。
// 【上下文】开战 Hook 拿 IRunState；回合开始/末拿 ICombatState；获得走 RelicCmd.Obtain Postfix。
// 【防崩】每个分支独立 try/catch，单件失败不拖垮整场；数值集中在本文件常量。
// 【待骨架】末席猎印（敌人站位索引）、塔克林格挡锁（防御无法下降拦截点）、伤害回金币（伤害结算回调）
//   现役通路缺，未在本文件落地，登记到 S2 待骨架分组。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

// ── 原「开战」组 → R943 起改挂「回合开始时」（玩家侧），与 Hooks1 同口径 ─────────

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuSeer2CombatStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(ICombatState combatState, CombatSide side)
    {
        try
        {
            if ((int)side != 1) return;                     // CombatSide.Player
            var me = combatState is null ? null : LocalContext.GetMe(combatState);
            _ = RunAsync(me, combatState);
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·三批] 回合开始分派异常: " + e.Message); }
    }

    internal static async Task RunAsync(Player? me, ICombatState? combatState)
    {
        try
        {
            if (me?.Creature is null || combatState is null) return;
            var ctx = new ThrowingPlayerChoiceContext();
            var foes = GuXianGuRelicUtil.Foes(combatState);
            var self = me.Creature;

            // 18. 卡桑蛊：全体敌人全属性 -1
            if (GuXianGuRelicUtil.Has(me, typeof(GuKaSangGuRelic)))
            {
                foreach (var foe in foes)
                {
                    try { await GuAttributeBoost.ApplyAllAsync(foe, -1m, self, ctx); }
                    catch (Exception e) { GD.PrintErr("[卡桑蛊] 削全属性失败: " + e.Message); }
                }
            }

            // 19. 昆仑蛊：8 点伤害分摊全体敌人；敌人 >3 时翻倍（16）
            if (GuXianGuRelicUtil.Has(me, typeof(GuKunLunGuRelic)) && foes.Count > 0)
            {
                decimal dmg = foes.Count > 3 ? 16m : 8m;
                foreach (var foe in foes)
                {
                    try { await CreatureCmd.Damage(ctx, foe, dmg, ValueProp.Unpowered, self, null, null); }
                    catch (Exception e) { GD.PrintErr("[昆仑蛊] 分摊伤害失败: " + e.Message); }
                }
            }

            // 21. 三角蛊：开战自身全属性 +1
            if (GuXianGuRelicUtil.Has(me, typeof(GuSanJiaoShouGuRelic)))
            {
                try { await GuAttributeBoost.ApplyAllAsync(self, 1m, self, ctx); }
                catch (Exception e) { GD.PrintErr("[三角蛊] 加全属性失败: " + e.Message); }
            }

            // 16. 火猴蛊：R943 起不再开场挂一次性 Power，改由 GuSeerHpChangedPatch 在「每次体力值变化时」直接结算。
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·三批] 开战分派失败: " + e.Message); }
    }
}

// ── 回合开始：BeforeSideTurnStart（玩家侧）─────────────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeSideTurnStart))]
internal static class GuSeer2SideTurnStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(ICombatState combatState, CombatSide side, IReadOnlyList<Creature> participants,
        ref Task __result)
    {
        try
        {
            if (combatState is null || __result is null) return;
            if ((int)side != 1) return;                     // 只在玩家回合开始判定
            var me = LocalContext.GetMe(combatState);
            if (me?.Creature is null) return;
            __result = RunAfterAsync(__result, me);
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·三批] 回合开始分派异常: " + e.Message); }
    }

    internal static async Task RunAfterAsync(Task previous, Player me)
    {
        await previous;
        try
        {
            var ctx = new ThrowingPlayerChoiceContext();
            var self = me.Creature!;

            // 17. 杰里蛊：格挡 <8 得 6 格挡；否则自身力量 -1
            if (GuXianGuRelicUtil.Has(me, typeof(GuJieLiGuRelic)))
            {
                if (self.Block < 8m)
                {
                    try { await CreatureCmd.GainBlock(self, 6m, ValueProp.Move, null); }
                    catch (Exception e) { GD.PrintErr("[杰里蛊] 格挡失败: " + e.Message); }
                }
                else
                {
                    try { await PowerCmd.Apply<StrengthPower>(ctx, self, -1m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[杰里蛊] 削力失败: " + e.Message); }
                }
            }

            // 21. 三角蛊：回合开始自身全属性 -1
            if (GuXianGuRelicUtil.Has(me, typeof(GuSanJiaoShouGuRelic)))
            {
                try { await GuAttributeBoost.ApplyAllAsync(self, -1m, self, ctx); }
                catch (Exception e) { GD.PrintErr("[三角蛊] 减全属性失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·三批] 回合开始结算失败: " + e.Message); }
    }
}

// ── 回合末：AfterSideTurnEnd（玩家侧）─────────────────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
internal static class GuSeer2SideTurnEndPatch
{
    [HarmonyPostfix]
    private static void AfterEnd(ICombatState combatState, CombatSide side)
        => _ = RunAsync(combatState, side);

    internal static async Task RunAsync(ICombatState combatState, CombatSide side)
    {
        try
        {
            if (side != CombatSide.Player) return;
            var me = LocalContext.GetMe(combatState);
            if (me?.Creature is null) return;
            var ctx = new ThrowingPlayerChoiceContext();
            var self = me.Creature;
            var foes = GuXianGuRelicUtil.Foes(combatState);

            // 11. 金刚蛊：回合结束时若无格挡，获得 6 格挡
            if (GuXianGuRelicUtil.Has(me, typeof(GuGangJingGuRelic)) && self.Block <= 0m)
            {
                try { await CreatureCmd.GainBlock(self, 6m, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[金刚蛊] 格挡失败: " + e.Message); }
            }

            // 12. 波比蛊：格挡 <8 时，全体敌人力量 -2
            if (GuXianGuRelicUtil.Has(me, typeof(GuBoBiGuRelic)) && self.Block < 8m)
            {
                foreach (var foe in foes)
                {
                    try { await PowerCmd.Apply<StrengthPower>(ctx, foe, -2m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[波比蛊] 削力失败: " + e.Message); }
                }
            }

            // 13. 波戈蛊：格挡 <8 时，获得 6 格挡
            if (GuXianGuRelicUtil.Has(me, typeof(GuBoGeGuRelic)) && self.Block < 8m)
            {
                try { await CreatureCmd.GainBlock(self, 6m, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[波戈蛊] 格挡失败: " + e.Message); }
            }

            // 14. 晶岩蛊：格挡在 5~10 之间，全体敌人虚弱 1
            if (GuXianGuRelicUtil.Has(me, typeof(GuJingYanChongGuRelic))
                && self.Block >= 5m && self.Block <= 10m)
            {
                foreach (var foe in foes)
                {
                    try { await PowerCmd.Apply<WeakPower>(ctx, foe, 1m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[晶岩蛊] 虚弱失败: " + e.Message); }
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·三批] 回合末分派失败: " + e.Message); }
    }
}

// ── 受伤修正：ModifyDamage（魔狮蛊受伤 +25% / 玛尔蛊减伤 15%）───────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class GuSeer2ModifyDamagePatch
{
    [HarmonyPostfix]
    private static void AfterModifyDamage(ref decimal __result, Creature? dealer, Creature? target)
    {
        try
        {
            if (__result <= 0m) return;
            if (dealer is null || target is null) return;

            // 15. 魔狮蛊：玩家受到的伤害 +25%（dealer 敌人、target 玩家）
            if (dealer.IsMonster && !dealer.IsPet && target.IsPlayer && !target.IsPet)
            {
                var me = target.Player;
                if (me is not null && LocalContext.IsMe(me)
                    && GuXianGuRelicUtil.Has(me, typeof(GuMoShiDiLuRelic)))
                {
                    __result = Math.Round(__result * 1.25m, 0, MidpointRounding.AwayFromZero);
                    return;
                }
            }

            // 20. 玛尔蛊：身上无四属性增益的敌人，攻击伤害 -15%（dealer 敌人、target 玩家）
            if (dealer.IsMonster && !dealer.IsPet && target.IsPlayer && !target.IsPet)
            {
                var me = target.Player;
                if (me is not null && LocalContext.IsMe(me)
                    && GuXianGuRelicUtil.Has(me, typeof(GuMaErGuRelic))
                    && !HasAttributeBoost(dealer))
                {
                    __result = Math.Round(__result * 0.85m, 0, MidpointRounding.AwayFromZero);
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·三批] 受伤修正失败: " + e.Message); }
    }

    /// <summary>敌人身上是否带任一四属性增益（力量/防御/命中/速度层数 >0）。</summary>
    private static bool HasAttributeBoost(Creature c)
    {
        if ((c.GetPower<StrengthPower>()?.Amount ?? 0m) > 0m) return true;
        if ((c.GetPower<GuDefensePower>()?.Amount ?? 0m) > 0m) return true;
        if ((c.GetPower<GuAccuracyPower>()?.Amount ?? 0m) > 0m) return true;
        if ((c.GetPower<GuSpeedPower>()?.Amount ?? 0m) > 0m) return true;
        return false;
    }
}

// ── 获得遗物时：RelicCmd.Obtain（魔狮蛊生命上限 +10）───────────────────────

[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain),
    new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
internal static class GuSeer2ObtainPatch
{
    [HarmonyPostfix]
    private static void AfterObtain(RelicModel relic, Player player)
    {
        try
        {
            if (relic is null || player?.Creature is null) return;
            if (!LocalContext.IsMe(player)) return;
            if (relic is not GuMoShiDiLuRelic) return;

            var c = player.Creature;
            CreatureCmd.GainMaxHp(c, 10m);
            _ = CreatureCmd.Heal(c, 10m);
            GD.Print("[魔狮蛊] 获得 → 生命上限 +10 并回满");
        }
        catch (Exception e) { GD.PrintErr("[魔狮蛊] 生命上限结算失败: " + e.Message); }
    }
}


// ══ R660 第四批 6 件（原 GuSeerRelics3/Hooks3，2026-12-22 并入，防并行清理误收）══
// ── 回合末：渡魂蛊（回血）/ 夺势蛊（抽力）────────────────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
internal static class GuSeer3SideTurnEndPatch
{
    [HarmonyPostfix]
    private static void AfterEnd(ICombatState combatState, CombatSide side)
    {
        try
        {
            if (side != CombatSide.Player) return;
            _ = RunAsync(combatState);
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·四批] 回合末分派异常: " + e.Message); }
    }

    internal static async Task RunAsync(ICombatState combatState)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            if (me?.Creature is null) return;
            var self = me.Creature;
            var foes = GuXianGuRelicUtil.Foes(combatState);
            var ctx = new ThrowingPlayerChoiceContext();

            // 渡魂蛊：敌人每有 1 种增益，回复 3 点生命
            if (GuXianGuRelicUtil.Has(me, typeof(GuDuHunGuRelic)))
            {
                int kinds = 0;
                foreach (var foe in foes) kinds += BuffKinds(foe);
                if (kinds > 0)
                {
                    try { await CreatureCmd.Heal(self, 3m * kinds); }
                    catch (Exception e) { GD.PrintErr("[渡魂蛊] 回血失败: " + e.Message); }
                }
            }

            // 夺势蛊：意图含攻击的敌人 -2 力量，自身 +2×N
            if (GuXianGuRelicUtil.Has(me, typeof(GuDuoShiGuRelic)))
            {
                int n = 0;
                foreach (var foe in foes)
                {
                    if (!IntendsAttack(foe)) continue;
                    n++;
                    try { await PowerCmd.Apply<StrengthPower>(ctx, foe, -2m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[夺势蛊] 削敌力失败: " + e.Message); }
                }
                if (n > 0)
                {
                    try { await PowerCmd.Apply<StrengthPower>(ctx, self, 2m * n, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[夺势蛊] 加己力失败: " + e.Message); }
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·四批] 回合末结算失败: " + e.Message); }
    }

    /// <summary>敌人身上正向增益的「种类数」（力量/防御/命中/速度/荆棘各计 1）。</summary>
    private static int BuffKinds(Creature foe)
    {
        int k = 0;
        try
        {
            if ((foe.GetPower<StrengthPower>()?.Amount ?? 0m) > 0m) k++;
            if ((foe.GetPower<GuDefensePower>()?.Amount ?? 0m) > 0m) k++;
            if ((foe.GetPower<GuAccuracyPower>()?.Amount ?? 0m) > 0m) k++;
            if ((foe.GetPower<GuSpeedPower>()?.Amount ?? 0m) > 0m) k++;
            if ((foe.GetPower<ThornsPower>()?.Amount ?? 0m) > 0m) k++;
        }
        catch { }
        return k;
    }

    /// <summary>下一招是否含攻击意图（与 GuMingBai 读意图同一路径）。</summary>
    private static bool IntendsAttack(Creature foe)
    {
        try
        {
            var intents = foe.Monster?.NextMove?.Intents;
            if (intents is null) return false;
            return intents.Any(i => i is AttackIntent);
        }
        catch { return false; }
    }
}

// ── 回合开始：清辉蛊（清敌人属性）/ 聚气蛊（+1 能量）────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuSeer3SideTurnStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(ICombatState combatState, CombatSide side)
    {
        try
        {
            if (side != CombatSide.Player) return;
            _ = RunAsync(combatState);
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·四批] 回合开始分派异常: " + e.Message); }
    }

    internal static async Task RunAsync(ICombatState combatState)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            if (me?.Creature is null || me.PlayerCombatState is null) return;
            var self = me.Creature;

            // 清辉蛊：清掉所有敌人的属性提升，每 1 级 +3 格挡
            if (GuXianGuRelicUtil.Has(me, typeof(GuQingHuiGuRelic)))
            {
                int levels = 0;
                foreach (var foe in GuXianGuRelicUtil.Foes(combatState))
                {
                    try
                    {
                        // 快照后删：边遍历边删会改动 Powers 集合（GuElementType 同款写法）
                        foreach (var p in foe.Powers.ToList())
                        {
                            decimal amt = 0m;
                            if (p is StrengthPower || p is GuDefensePower || p is GuAccuracyPower || p is GuSpeedPower)
                                amt = p.Amount;
                            if (amt <= 0m) continue;
                            levels += (int)amt;
                            _ = PowerCmd.Remove(p);
                        }
                    }
                    catch (Exception e) { GD.PrintErr("[清辉蛊] 清属性失败: " + e.Message); }
                }
                if (levels > 0)
                {
                    try { await CreatureCmd.GainBlock(self, 3m * levels, ValueProp.Move, null); }
                    catch (Exception e) { GD.PrintErr("[清辉蛊] 格挡失败: " + e.Message); }
                }
            }

            // 聚气蛊：回合开始 +1 能量
            if (GuXianGuRelicUtil.Has(me, typeof(GuJuQiGuRelic)))
            {
                try { await PlayerCmd.GainEnergy(1m, me); }
                catch (Exception e) { GD.PrintErr("[聚气蛊] 加能量失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物·四批] 回合开始结算失败: " + e.Message); }
    }
}

// ── 抽牌数：微焰蛊（残血多抽 1）────────────────────────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyHandDraw))]
internal static class GuSeer3HandDrawPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, ref decimal __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            if (me?.Creature is null) return;
            if (!GuXianGuRelicUtil.Has(me, typeof(GuWeiYanGuRelic))) return;
            var foes = GuXianGuRelicUtil.Foes(combatState);
            if (foes.Count == 0) return;
            decimal minHp = foes.Min(f => f.CurrentHp);
            if (me.Creature.CurrentHp < minHp) __result += 1m;
        }
        catch (Exception e) { GD.PrintErr("[微焰蛊] 抽牌数结算失败: " + e.Message); }
    }
}

// ── 获得时：复生琥珀蛊（生命调到 60%）──────────────────────────────────────

[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain),
    new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
internal static class GuSeer3ObtainPatch
{
    [HarmonyPostfix]
    private static void AfterObtain(RelicModel relic, Player player)
    {
        try
        {
            if (relic is not GuFuShengHuPoGuRelic) return;
            if (player?.Creature is null || !LocalContext.IsMe(player)) return;
            var c = player.Creature;
            decimal target = Math.Round(c.MaxHp * 0.6m, 0, MidpointRounding.AwayFromZero);
            if (target < 1m) target = 1m;
            _ = CreatureCmd.SetCurrentHp(c, target);
            GD.Print("[复生琥珀蛊] 获得 → 生命调整为最大生命的 60%");
        }
        catch (Exception e) { GD.PrintErr("[复生琥珀蛊] 生命调整失败: " + e.Message); }
    }
}

// ── 进房：复生琥珀蛊（每房回 5）────────────────────────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
internal static class GuSeer3RoomEnteredPatch
{
    [HarmonyPostfix]
    private static void AfterEntered(IRunState runState)
    {
        try
        {
            var me = runState is null ? null : LocalContext.GetMe(runState);
            if (me?.Creature is null) return;
            if (!GuXianGuRelicUtil.Has(me, typeof(GuFuShengHuPoGuRelic))) return;
            _ = CreatureCmd.Heal(me.Creature, 5m);
        }
        catch (Exception e) { GD.PrintErr("[复生琥珀蛊] 进房回血失败: " + e.Message); }
    }
}

