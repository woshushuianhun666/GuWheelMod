// R341 · 十六件仙蛊遗物的战斗触发分派（Hook 补丁 + 两件受击 Power）。
//
// 【持有判定】统一在玩家 Relics 集合里按类型匹配；与 GuBenchPatches / GuDaoHenPermanentPatch 同口径。
// 【上下文】开场/回合末 Hook 拿 ICombatState；玩家经 LocalContext.GetMe(...) 取。
// 【防崩】每个分支独立 try/catch，单件失败不拖垮整场；数值常量集中在本文件顶部，便于后续调平衡。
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
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>持有判定与共享小工具。</summary>
internal static class GuXianGuRelicUtil
{
    /// <summary>玩家是否持有指定遗物类型。</summary>
    /// <remarks>
    /// R943（2026-12-25）·「每打出 N 张牌触发本遗物全部效果」靠 <see cref="GuRelicSolo.Only"/> 做单件过滤：
    /// 重放窗口里只认被点名的那一件，其余一律按「没持有」处理，于是同一批分派入口天然只跑这一件的效果。
    /// </remarks>
    internal static bool Has(Player? p, Type relicType)
    {
        if (GuRelicSolo.Only is not null && relicType != GuRelicSolo.Only) return false;
        if (p?.Relics is null) return false;
        foreach (var r in p.Relics)
            if (r is not null && relicType.IsInstanceOfType(r)) return true;
        return false;
    }

    /// <summary>取本场所有可命中的存活敌人。</summary>
    internal static List<Creature> Foes(ICombatState? state)
    {
        if (state is null) return new List<Creature>();
        return state.HittableEnemies
            .Where(c => c is not null && c.IsAlive && !c.IsPet)
            .ToList()!;
    }

    /// <summary>本场击杀计数（财富蛊结算用）；单实例，战后清零。</summary>
    internal static int KillCount;
}

// ── 原「开战」组 → R956 起改挂「回合开始时」（玩家侧）────────────────────
//   口径统一（2026-12-25 用户令，第二次强调）：遗物文案写「回合开始时」，钩子就必须是
//   Hook.AfterSideTurnStart(side==Player)，不能只在开战那一下跑。
//   类名保持不变（ModEntry 补丁白名单按类名登记，改名＝一次都不挂）。

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuXianGuCombatStartPatch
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
        catch (Exception e) { GD.PrintErr("[仙蛊遗物] 回合开始分派异常: " + e.Message); }
    }

    internal static async Task RunAsync(Player? me, ICombatState? combatState)
    {
        try
        {
            if (me?.Creature is null || combatState is null) return;
            var ctx = new ThrowingPlayerChoiceContext();
            var foes = GuXianGuRelicUtil.Foes(combatState);
            var self = me.Creature;

            // 1. 万我大手印：全体敌人 10 伤害；玩家 +2 力量
            if (GuXianGuRelicUtil.Has(me, typeof(GuWanWoDaShouYinRelic)))
            {
                foreach (var foe in foes)
                {
                    try { await CreatureCmd.Damage(ctx, foe, 10m, ValueProp.Unpowered, self, null, null); }
                    catch (Exception e) { GD.PrintErr("[万我大手印] 伤害失败: " + e.Message); }
                }
                try { await PowerCmd.Apply<StrengthPower>(ctx, self, 2m, self, null, false); }
                catch (Exception e) { GD.PrintErr("[万我大手印] 力量失败: " + e.Message); }
            }

            // 2. 君子如竹：11 格挡 + 4 荆棘
            if (GuXianGuRelicUtil.Has(me, typeof(GuJunZiRuZhuRelic)))
            {
                try { await CreatureCmd.GainBlock(self, 11m, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[君子如竹] 格挡失败: " + e.Message); }
                try { await PowerCmd.Apply<ThornsPower>(ctx, self, 4m, self, null, false); }
                catch (Exception e) { GD.PrintErr("[君子如竹] 荆棘失败: " + e.Message); }
            }

            // 5. 量变蛊：按牌组同名牌重复数给力量（每对同名 +1，封顶 5）
            if (GuXianGuRelicUtil.Has(me, typeof(GuLiangBianGuRelic)))
            {
                try
                {
                    int pairs = 0;
                    if (me.Deck?.Cards is not null)
                    {
                        pairs = me.Deck.Cards
                            .GroupBy(c => c?.Id?.Entry ?? "")
                            .Select(g => g.Count() / 2)
                            .Sum();
                    }
                    int gain = Math.Min(5, pairs);
                    if (gain > 0) await PowerCmd.Apply<StrengthPower>(ctx, self, gain, self, null, false);
                }
                catch (Exception e) { GD.PrintErr("[量变蛊] 力量失败: " + e.Message); }
            }

            // 10. 七杀虹光：全体敌人 3 层易伤（附带 12 伤害）
            if (GuXianGuRelicUtil.Has(me, typeof(GuQiShaHongGuangRelic)))
            {
                foreach (var foe in foes)
                {
                    try { await CreatureCmd.Damage(ctx, foe, 12m, ValueProp.Unpowered, self, null, null); }
                    catch (Exception e) { GD.PrintErr("[七杀虹光] 伤害失败: " + e.Message); }
                    try { await PowerCmd.Apply<VulnerablePower>(ctx, foe, 3m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[七杀虹光] 易伤失败: " + e.Message); }
                }
            }

            // 11. 众生皆苦：全体敌人 1 层虚弱；玩家 5 格挡
            if (GuXianGuRelicUtil.Has(me, typeof(GuZhongShengJieKuRelic)))
            {
                foreach (var foe in foes)
                {
                    try { await PowerCmd.Apply<WeakPower>(ctx, foe, 1m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[众生皆苦] 虚弱失败: " + e.Message); }
                }
                try { await CreatureCmd.GainBlock(self, 5m, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[众生皆苦] 格挡失败: " + e.Message); }
            }

            // 12. 妇人心蛊：全体敌人 4 层中毒
            if (GuXianGuRelicUtil.Has(me, typeof(GuFuRenXinGuRelic)))
            {
                foreach (var foe in foes)
                {
                    try { await PowerCmd.Apply<PoisonPower>(ctx, foe, 4m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[妇人心蛊] 中毒失败: " + e.Message); }
                }
            }

            // 一视同仁 / 溪纱：R956 起不再挂「一次性受击 Power」，
            // 改由 GuSeerHpChangedPatch 在「每次体力值变化时」直接结算（文案同步「每次」）。
        }
        catch (Exception e) { GD.PrintErr("[仙蛊遗物] 回合开始分派失败: " + e.Message); }
    }
}

// ── 回合末：AfterSideTurnEnd（玩家侧）────────────────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
internal static class GuXianGuSideTurnEndPatch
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

            // 3. 防备蛊：自身格挡 < 8 时，全体敌人力量 -2
            if (GuXianGuRelicUtil.Has(me, typeof(GuFangBeiGuRelic)) && self.Block < 8m)
            {
                foreach (var foe in foes)
                {
                    try { await PowerCmd.Apply<StrengthPower>(ctx, foe, -2m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[防备蛊] 削力失败: " + e.Message); }
                }
            }

            // 6. 金钟图腾：格挡 < 10 补到保底 10
            if (GuXianGuRelicUtil.Has(me, typeof(GuJinZhongTuTengRelic)) && self.Block < 10m)
            {
                try { await CreatureCmd.GainBlock(self, 10m - self.Block, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[金钟图腾] 补格挡失败: " + e.Message); }
            }

            // 8. 分明图：按手牌数给格挡（每手牌 1 格挡）
            if (GuXianGuRelicUtil.Has(me, typeof(GuFenMingTuRelic)))
            {
                int hand = me.PlayerCombatState?.Hand?.Cards?.Count ?? 0;
                if (hand > 0)
                {
                    try { await CreatureCmd.GainBlock(self, hand, ValueProp.Move, null); }
                    catch (Exception e) { GD.PrintErr("[分明图] 格挡失败: " + e.Message); }
                }
            }

            // 9. 一剑纵横：格挡 ≥ 5 时反刺随机存活敌人 13 伤害
            if (GuXianGuRelicUtil.Has(me, typeof(GuYiJianZongHengRelic)) && self.Block >= 5m && foes.Count > 0)
            {
                var foe = foes[Random.Shared.Next(foes.Count)];
                try { await CreatureCmd.Damage(ctx, foe, 13m, ValueProp.Unpowered, self, null, null); }
                catch (Exception e) { GD.PrintErr("[一剑纵横] 反刺失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[仙蛊遗物] 回合末分派失败: " + e.Message); }
    }
}

// ── 击杀：AfterDeath（#13 回血 + #14 计数）──────────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDeath))]
internal static class GuXianGuAfterDeathPatch
{
    [HarmonyPostfix]
    private static void AfterDeath(Creature creature)
    {
        try
        {
            if (creature is null || !creature.IsMonster || creature.IsPet) return;
            var rm = RunManager.Instance;
            var me = rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (me?.Creature is null) return;

            // 14. 财富蛊：累计本场击杀（战后结算）
            if (GuXianGuRelicUtil.Has(me, typeof(GuCaiFuGuRelic)))
                GuXianGuRelicUtil.KillCount++;

            // 13. 起死回生蛊：击杀敌人后玩家回血 6
            if (GuXianGuRelicUtil.Has(me, typeof(GuQiSiHuiShenGuRelic)))
            {
                _ = HealAsync(me);
            }
        }
        catch (Exception e) { GD.PrintErr("[仙蛊遗物] 击杀分派失败: " + e.Message); }
    }

    private static async Task HealAsync(Player me)
    {
        try { await CreatureCmd.Heal(me.Creature!, 6m); }
        catch (Exception e) { GD.PrintErr("[起死回生蛊] 回血失败: " + e.Message); }
    }
}

// ── 战后：AfterCombatEnd（#14 财富蛊结算金币）────────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
internal static class GuXianGuCombatEndPatch
{
    [HarmonyPostfix]
    private static void AfterEnd(ICombatState? combatState)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            int kills = GuXianGuRelicUtil.KillCount;
            GuXianGuRelicUtil.KillCount = 0;   // 无论是否持有都清零，避免跨场残留
            if (me is null || !GuXianGuRelicUtil.Has(me, typeof(GuCaiFuGuRelic))) return;
            if (kills <= 0) return;
            decimal gold = kills * 5m;
            try { _ = PlayerCmd.GainGold(gold, me, false); }
            catch (Exception e) { GD.PrintErr("[财富蛊] 金币失败: " + e.Message); }
        }
        catch (Exception e) { GD.PrintErr("[财富蛊] 战后结算失败: " + e.Message); }
    }
}

// ── 获得时：RelicCmd.Obtain（#15 血脉蛊生命上限）────────────────────────

[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain),
    new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
internal static class GuXianGuObtainPatch
{
    [HarmonyPostfix]
    private static void AfterObtain(RelicModel relic, Player player)
    {
        try
        {
            if (relic is null || player?.Creature is null) return;
            if (!LocalContext.IsMe(player)) return;
            if (relic is not GuXueMai2GuRelic) return;

            var c = player.Creature;
            CreatureCmd.GainMaxHp(c, 12m);
            _ = CreatureCmd.Heal(c, 12m);
            GD.Print("[血脉蛊] 获得 → 生命上限 +12 并回满");
        }
        catch (Exception e) { GD.PrintErr("[血脉蛊] 生命上限结算失败: " + e.Message); }
    }
}

// ── 受击减伤：ModifyDamage（#16 鼎力，常驻 -3）───────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class GuXianGuDingLiPatch
{
    [HarmonyPostfix]
    private static void AfterModifyDamage(ref decimal __result, Creature? dealer, Creature? target)
    {
        try
        {
            if (__result <= 0m) return;
            if (dealer is null || !dealer.IsMonster || dealer.IsPet) return;
            if (target is null || !target.IsPlayer || target.IsPet) return;
            var me = target.Player;
            if (me is null || !LocalContext.IsMe(me)) return;
            if (!GuXianGuRelicUtil.Has(me, typeof(GuDingLiRelic))) return;

            __result = Math.Max(0m, __result - 3m);
        }
        catch (Exception e) { GD.PrintErr("[鼎力] 减伤失败: " + e.Message); }
    }
}
