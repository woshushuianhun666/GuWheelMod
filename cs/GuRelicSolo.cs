// R943 · 蛊虫类遗物的「单件全效果重放」闸门（2026-12-25）
//
// 【为什么这么写】32 件蛊虫类遗物（Gu*GuRelic）的效果体分散在
//   GuSeerRelicHooks.cs / GuSeerRelicHooks2.cs 两处分派里，每块都以
//   `if (GuXianGuRelicUtil.Has(me, typeof(X)))` 逐件守着。
//   于是把 Only 设成某一件、再跑一遍各触发时机的分派入口，等价于「只触发这一件的全部效果」，
//   不必把 32 件效果重抄一遍（重抄＝数值漂移风险，也是 E 类错误高发点）。
//
// 【触发】GuRelicCountAll 里「每打出 N 张牌」到点后调 FireAll；N 按稀有度：
//   Rare = 9 / Uncommon = 12（与 pck 文案 relics.json 同一张表）。
//
// 【防重】重放窗口里 Has() 只认 Only，其它遗物一律当没持有；_busy 期间再出牌不再重放；
//   窗口结束（finally）立刻复位，不跨帧泄漏。
#nullable enable
using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuRelicSolo
{
    /// <summary>非空时：<see cref="GuXianGuRelicUtil.Has"/> 只认这一件，其余按「没持有」处理。</summary>
    internal static Type? Only;

    private static bool _busy;

    /// <summary>当前是否处在单件重放窗口里（供诊断/自检读）。</summary>
    internal static bool Active => Only is not null;

    /// <summary>「每打出 N 张牌」到点：把这一件的所有触发时机各跑一遍。</summary>
    internal static void FireAll(Type relic, Player? me)
    {
        if (relic is null || me?.Creature is null) return;
        if (_busy || Only is not null) return;
        _ = FireAsync(relic, me, me.Creature.CombatState);
    }

    private static async Task FireAsync(Type relic, Player me, ICombatState? cs)
    {
        _busy = true;
        Only = relic;
        GD.Print("[蛊虫计数] " + relic.Name + " 触发全部效果（单件重放）");
        try
        {
            // 原「开战」组（R943 起已改挂回合开始时）
            await GuSeerCombatStartPatch.RunAsync(me, cs);
            await GuSeer2CombatStartPatch.RunAsync(me, cs);
            // 十六件仙蛊的「回合开始时」组（R956 从 BeforeCombatStart 改挂过来）
            await GuXianGuCombatStartPatch.RunAsync(me, cs);
            // 回合开始时组
            await GuSeer2SideTurnStartPatch.RunAfterAsync(Task.CompletedTask, me);
            await GuSeer3SideTurnStartPatch.RunAsync(cs!);
            // 回合末组
            await GuSeerSideTurnEndPatch.RunAsync(cs!, CombatSide.Player);
            await GuSeer2SideTurnEndPatch.RunAsync(cs!, CombatSide.Player);
            await GuSeer3SideTurnEndPatch.RunAsync(cs!);
            await GuXianGuSideTurnEndPatch.RunAsync(cs!, CombatSide.Player);
            // 体力值变化组
            await GuSeerHpChangedPatch.RunAsync(cs, me);
        }
        catch (Exception e) { GD.PrintErr("[蛊虫计数] 重放失败 " + relic.Name + ": " + e.Message); }
        finally { Only = null; _busy = false; }
    }
}