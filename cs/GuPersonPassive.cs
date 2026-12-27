// ─────────────────────────────────────────────────────────────
//  GuPersonPassive —— 人物池的「常驻机制」派发（R672）
//
//  为什么单独一层：荒兽池栽过的坑是「按类名去 GuSeerData.PassivePacks 查表」，
//  池里的类名（Bs_xxxx / Rw_xxxx）在表里根本不存在 ⇒ 直接 return、一条常驻都没有。
//  这里不查表：直接复用 GuBeastPassive 的「常驻条目总池 + Fnv1a(类名|修为) 稳定抽签」。
//  规则：修为 ≥7 抽 2 条，否则 1 条；同一局同一只永远同一组（不抖）。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuPersonPassive
{
    private static int _logged;

    /// <summary>给某只人物定常驻包（稳定）：修为 ≥7 两条，否则一条。</summary>
    internal static IReadOnlyList<string>? PackFor(string cls, int rank)
    {
        var pack = GuBeastPassive.PackFor(cls, rank);
        if (pack is not null && System.Threading.Interlocked.Increment(ref _logged) <= 3)
            Godot.GD.Print("[人物池] 常驻示例 " + cls + "（" + rank + " 转）→ " + pack.Count + " 条");
        return pack;
    }
}