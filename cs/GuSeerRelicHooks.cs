// R363 后 · 第二批复刻遗物的战斗触发分派（开战 / 回合末 / 获得 / 受击 Power 挂载）。
//
// 【持有判定】复用 GuXianGuRelicUtil.Has / Foes（同程序集 internal）。
// 【上下文】开战 Hook 拿 IRunState；回合末拿 ICombatState；获得走 RelicCmd.Obtain Postfix。
// 【防崩】每个分支独立 try/catch，单件失败不拖垮整场；数值集中在本文件。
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

// ── 原「开战」组 → R943 起改挂「回合开始时」（玩家侧）─────────────────────────
//   口径统一（2026-12-25 用户令）：遗物文案里的「开战 / 战斗开始时」一律改写为「回合开始时」，
//   钩子同步从 Hook.BeforeCombatStart 改挂 Hook.AfterSideTurnStart（side==Player），
//   每回合开始各结算一次，不再只在开战那一下跑。
//   类名保持不变（ModEntry 补丁白名单按类名登记，改名＝一次都不挂）。

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuSeerCombatStartPatch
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
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 回合开始分派异常: " + e.Message); }
    }

    internal static async Task RunAsync(Player? me, ICombatState? combatState)
    {
        try
        {
            if (me?.Creature is null || combatState is null) return;
            var ctx = new ThrowingPlayerChoiceContext();
            var foes = GuXianGuRelicUtil.Foes(combatState);
            var self = me.Creature;

            // 1. 裂易蛊：全体敌人 3 层易伤；自身 +3 力量
            if (GuXianGuRelicUtil.Has(me, typeof(GuLieYiGuRelic)))
            {
                foreach (var foe in foes)
                {
                    try { await PowerCmd.Apply<VulnerablePower>(ctx, foe, 3m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[裂易蛊] 易伤失败: " + e.Message); }
                }
                try { await PowerCmd.Apply<StrengthPower>(ctx, self, 3m, self, null, false); }
                catch (Exception e) { GD.PrintErr("[裂易蛊] 力量失败: " + e.Message); }
            }

            // 2. 蚀力蛊：全体敌人力量 -2
            if (GuXianGuRelicUtil.Has(me, typeof(GuShiLiGuRelic)))
            {
                foreach (var foe in foes)
                {
                    try { await PowerCmd.Apply<StrengthPower>(ctx, foe, -2m, self, null, false); }
                    catch (Exception e) { GD.PrintErr("[蚀力蛊] 削力失败: " + e.Message); }
                }
            }

            // 3. 淬血蛊：生命低于半血时回复 8
            if (GuXianGuRelicUtil.Has(me, typeof(GuCuiXueGuRelic)) && self.CurrentHp <= self.MaxHp / 2m)
            {
                try { await CreatureCmd.Heal(self, 8m); }
                catch (Exception e) { GD.PrintErr("[淬血蛊] 回血失败: " + e.Message); }
            }

            // 4. 初障蛊：开战自身 9 格挡
            if (GuXianGuRelicUtil.Has(me, typeof(GuChuZhangGuRelic)))
            {
                try { await CreatureCmd.GainBlock(self, 9m, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[初障蛊] 格挡失败: " + e.Message); }
            }

            // 5. 棘皮蛊：开战自身 +3 荆棘
            if (GuXianGuRelicUtil.Has(me, typeof(GuJiPiGuRelic)))
            {
                try { await PowerCmd.Apply<ThornsPower>(ctx, self, 3m, self, null, false); }
                catch (Exception e) { GD.PrintErr("[棘皮蛊] 荆棘失败: " + e.Message); }
            }

            // 7/8/9. 蛰肤蛊 / 搏力蛊 / 拾金蛊：R943 起不再在开场挂「一次性 Power」，
            //        改由 GuSeerHpChangedPatch 在「每次体力值变化时」直接结算（文案同步「每次」）。
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 开战分派失败: " + e.Message); }
    }
}

// ── 回合末：AfterSideTurnEnd（玩家侧）─────────────────────────────────────

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
internal static class GuSeerSideTurnEndPatch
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
            var self = me.Creature;

            // 6. 循甲蛊：回合末自身 4 格挡
            if (GuXianGuRelicUtil.Has(me, typeof(GuXunJiaGuRelic)))
            {
                try { await CreatureCmd.GainBlock(self, 4m, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[循甲蛊] 格挡失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 回合末分派失败: " + e.Message); }
    }
}

// ── 原「每场战斗首次受击」四件 → R943 起改挂「体力值变化时」──────────────────
//   口径统一：文案「每场战斗首次 / 受到伤害后」→「每次 / 体力值变化时」。
//   实现从「开场挂一次性 Power（GuSeerRelicPowers 四件，触发后自移除）」
//   改为 Hook.AfterCurrentHpChanged 直接结算：掉血、回血、上限连带变化都算，次数不限。
//   这四个效果本身都不改生命值（只给格挡/力量/金币）⇒ 不会自激。

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCurrentHpChanged))]
internal static class GuSeerHpChangedPatch
{
    private static bool _inRun;

    [HarmonyPostfix]
    private static void Post(IRunState runState, ICombatState? combatState, Creature creature, decimal delta)
    {
        try
        {
            if (creature is null || delta == 0m) return;
            if (_inRun) return;
            var me = creature.Player;
            if (me is null || !LocalContext.IsMe(me)) return;
            _ = RunAsync(combatState, me);
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 体力变化分派失败: " + e.Message); }
    }

    internal static async Task RunAsync(ICombatState? combatState, Player me)
    {
        if (me?.Creature is null) return;
        var self = me.Creature;
        _inRun = true;
        try
        {
            var ctx = new ThrowingPlayerChoiceContext();

            // 7. 蛰肤蛊：体力值变化时得 10 格挡
            if (GuXianGuRelicUtil.Has(me, typeof(GuZhiFuGuRelic)))
            {
                try { await CreatureCmd.GainBlock(self, 10m, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[蛰肤蛊] 格挡失败: " + e.Message); }
            }

            // 8. 搏力蛊：体力值变化时 +2 力量
            if (GuXianGuRelicUtil.Has(me, typeof(GuBoLiGuRelic)))
            {
                try { await PowerCmd.Apply<StrengthPower>(ctx, self, 2m, self, null, false); }
                catch (Exception e) { GD.PrintErr("[搏力蛊] 力量失败: " + e.Message); }
            }

            // 9. 拾金蛊：体力值变化时得 8 金币
            if (GuXianGuRelicUtil.Has(me, typeof(GuShiJinGuRelic)))
            {
                try { await PlayerCmd.GainGold(8m, me, false); }
                catch (Exception e) { GD.PrintErr("[拾金蛊] 金币失败: " + e.Message); }
            }

            // 16. 火猴蛊（三批）：体力值变化时 +1 力量
            if (GuXianGuRelicUtil.Has(me, typeof(GuXiaoHuoHouGuRelic)))
            {
                try { await PowerCmd.Apply<StrengthPower>(ctx, self, 1m, self, null, false); }
                catch (Exception e) { GD.PrintErr("[火猴蛊] 力量失败: " + e.Message); }
            }

            // 17. 一视同仁：体力值变化时抽 2 张牌（每次）—— R956 从「受击一次性 Power」迁入
            if (GuXianGuRelicUtil.Has(me, typeof(GuYiShiTongRenRelic)))
            {
                try { await CardPileCmd.Draw(ctx, 2m, me); }
                catch (Exception e) { GD.PrintErr("[一视同仁] 抽牌失败: " + e.Message); }
            }

            // 18. 溪纱：体力值变化时得 8 格挡（每次）—— R956 从「受击一次性 Power」迁入
            if (GuXianGuRelicUtil.Has(me, typeof(GuXiShaRelic)))
            {
                try { await CreatureCmd.GainBlock(self, 8m, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[溪纱] 格挡失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 体力变化结算失败: " + e.Message); }
        finally { _inRun = false; }
    }
}

// ── 获得遗物时：RelicCmd.Obtain（#10 圆命蛊生命上限）───────────────────────

[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain),
    new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
internal static class GuSeerObtainPatch
{
    [HarmonyPostfix]
    private static void AfterObtain(RelicModel relic, Player player)
    {
        try
        {
            if (relic is null || player?.Creature is null) return;
            if (!LocalContext.IsMe(player)) return;
            if (relic is not GuYuanMingGuRelic) return;

            var c = player.Creature;
            CreatureCmd.GainMaxHp(c, 6m);
            _ = CreatureCmd.Heal(c, 6m);
            GD.Print("[圆命蛊] 获得 → 生命上限 +6 并回满 6");
        }
        catch (Exception e) { GD.PrintErr("[圆命蛊] 生命上限结算失败: " + e.Message); }
    }
}
