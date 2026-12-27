// 一转杀道杀蛊 · 本场战斗「每 8 张免费」机制（2026-11-29 第32/33轮，用户需求）。
//
// 需求原话：「每打出8张杀蛊，本场战斗打出此牌免费打出」。
//
// ── 设计口径（逐条对齐用户措辞）──
//   · 计数范围 = **本场战斗**（与整局成长的 GuPlayCount 是两套独立计数），每场开始清零；
//   · 计数对象 = 本场打出的**所有**「一转杀道杀蛊」共用同一战斗计数；
//   · 触发阈值 = 8 张；触发后**本场**内所有同名卡打出免费；
//   · 免费实现 = 本体 `CardEnergyCost.SetThisCombat(0)`；
//   · 阈值要调只改 Threshold。
//
// ══════════════ ★★2026-11-29 第33轮 重大修正（用户实测「下一场战斗还是免费」）══════════════
// 根因（反编译核实）：`LocalCostModifierExpiration.EndOfCombat = 0` —— 它是**枚举默认值**，
//   而本体 `CardEnergyCost` 里**只有** EndOfTurn 和 WhenPlayed 的清理代码：
//     · `AfterTurnEndCleanup()` 清 `EndOfTurn`
//     · `AfterCardPlayedCleanup()` 清 `WhenPlayed`
//   全仓**没有任何** `RemoveAll(... EndOfCombat ...)` —— 也就是说这个"本场有效"的修饰器
//   本体根本不清，会**永久残留**在卡实例上（除非该卡实例被销毁重建）。
//   而我上一版还把免费施加到了**牌组真身**（owner.Deck.Cards）上，牌组真身跨战斗一直活着
//   ⇒ 第二场、第三场……该卡永远是 0 费。实测日志正是「每场都触发 → 之后一直免费」。
//
// 本轮修正三点：
//   ① **不再对牌组真身施加免费**。只改战斗内的四个牌区（Draw/Hand/Discard/Exhaust）。
//      牌组真身在战斗外显示的费用不受影响，也不会把残留带进下一场。
//   ② **每场开战主动清理残留**：反射拿 `CardEnergyCost._localModifiers`，移除所有
//      `Expiration == EndOfCombat` 的修饰器。理由见上——本体不清，必须我们自己清，
//      否则上一场留在**卡实例**上的修饰器（战斗内实例通常重建，但保险起见一并清）仍可能残留。
//   ③ 战斗结束时也清一次（`AfterCombatEnd` 方向），把战斗内实例上的残留抹掉。
//
// ⚠ 为什么不改用 `SetThisTurn`：语义不符（用户要的是"本场"，不是"本回合"），
//   且 EndOfTurn 会在回合末清掉，8 张攒不满就失效了。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>本场战斗的杀蛊计数与「满 8 张后免费」施加器。</summary>
internal static class GuYiZhuanShaGuCombat
{
    /// <summary>触发阈值：本场打出这么多张杀蛊后，本场此牌免费。</summary>
    internal const int Threshold = 8;

    private static int _count;
    private static bool _free;

    internal static int Count => _count;
    internal static bool IsFree => _free;

    // ── 反射句柄（一次性探测）──
    private static FieldInfo? _modifiersField;
    private static bool _probed;

    private static void Probe()
    {
        if (_probed) return;
        _probed = true;
        try
        {
            _modifiersField = typeof(CardEnergyCost).GetField("_localModifiers",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (_modifiersField is null)
                GD.PrintErr("[一转杀道杀蛊] 找不到 CardEnergyCost._localModifiers，残留清理将跳过");
        }
        catch (Exception e) { GD.PrintErr("[一转杀道杀蛊] 反射探测失败: " + e.Message); }
    }

    /// <summary>战斗开始清零计数（由 GuYiZhuanShaGu.BeforeCombatStart 调用）。</summary>
    internal static void Reset()
    {
        _count = 0;
        _free = false;
    }

    /// <summary>
    /// 打出一张杀蛊后调用；满阈值时把**本场战斗内**所有同名卡设为免费。
    /// </summary>
    internal static void OnPlayed(Player? owner)
    {
        if (owner is null) return;
        _count++;

        if (_free) return;
        if (_count < Threshold) return;

        _free = true;
        ApplyFreeToCombatPiles(owner);
        GD.Print("[一转杀道杀蛊] 本场已打出 " + _count + " 张 → 触发「本场此牌免费」（仅本场有效）");
    }

    /// <summary>
    /// ★只对**战斗内四个牌区**施加免费，**绝不碰牌组真身**（见文件头第33轮说明）。
    /// </summary>
    private static void ApplyFreeToCombatPiles(Player owner)
    {
        try
        {
            var seen = new HashSet<CardModel>(ReferenceEqualityComparer.Instance);
            foreach (PileType pt in new[] { PileType.Draw, PileType.Hand, PileType.Discard, PileType.Exhaust })
            {
                try
                {
                    foreach (CardModel c in pt.GetPile(owner).Cards)
                    {
                        if (c is not GuYiZhuanShaGu || !seen.Add(c)) continue;
                        c.EnergyCost.SetThisCombat(0, reduceOnly: false);
                    }
                }
                catch { /* 该牌区在当前上下文不存在 */ }
            }
        }
        catch (Exception e) { GD.PrintErr("[一转杀道杀蛊] 本场免费施加失败: " + e.Message); }
    }

    /// <summary>
    /// 清理某张卡上所有 `EndOfCombat` 修饰器（本体不清，必须我们清）。
    /// 返回是否真的清掉了东西。
    /// </summary>
    private static bool ClearEndOfCombatModifiers(CardModel card)
    {
        Probe();
        if (_modifiersField is null) return false;
        try
        {
            var raw = _modifiersField.GetValue(card.EnergyCost) as System.Collections.IList;
            if (raw is null || raw.Count == 0) return false;

            int removed = 0;
            // 倒序删除，避免索引位移
            for (int i = raw.Count - 1; i >= 0; i--)
            {
                object? item = raw[i];
                if (item is null) continue;
                var exp = item.GetType().GetProperty("Expiration")?.GetValue(item);
                if (exp is not LocalCostModifierExpiration e) continue;
                if (!e.HasFlag(LocalCostModifierExpiration.EndOfCombat)) continue;
                raw.RemoveAt(i);
                removed++;
            }
            return removed > 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// 战斗开始／结束时清理残留的「本场免费」标记。
    /// 玩家所有牌区的同名卡 + 牌组真身都扫一遍（牌组真身若残留也一并清掉，
    /// 这是第32轮遗留问题的补救——那一版曾把免费写到真身上）。
    /// </summary>
    internal static void ClearLeftover(Player? owner)
    {
        if (owner is null) return;
        int cleared = 0;
        try
        {
            void TryCard(CardModel? c)
            {
                if (c is not GuYiZhuanShaGu) return;
                if (ClearEndOfCombatModifiers(c)) cleared++;
            }

            foreach (PileType pt in new[] { PileType.Draw, PileType.Hand, PileType.Discard, PileType.Exhaust })
            {
                try { foreach (CardModel c in pt.GetPile(owner).Cards) TryCard(c); } catch { }
            }
            try { foreach (CardModel c in owner.Deck.Cards) TryCard(c); } catch { }

            if (cleared > 0)
                GD.Print("[一转杀道杀蛊] 已清除 " + cleared + " 张卡上的「本场免费」残留（本体不清 EndOfCombat 修饰器）");
        }
        catch (Exception e) { GD.PrintErr("[一转杀道杀蛊] 残留清理失败: " + e.Message); }
    }
}