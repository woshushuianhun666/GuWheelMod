// 杀招配方 + 概率系统（2026-11-26 对照重写版）。
//
// 【重写声明】参照 miku332/STS2-GuZhenRen 的**设计思路**（配方=材料谓词+产物、
// 概率走局内 RNG 且可被修正），但结构/命名/数值/实现全部自写，未复制其源码（GPL-3.0）。
//
// 与参考的机制对齐：
//   · 材料用**谓词匹配**（而非硬编码两张同转），配方可扩展
//   · 概率判定走**局内 RNG**（RunState.Rng），保证同种子可复现、联机一致
//   · 概率可被修正项加减，最后夹在 0..100
// 与参考的刻意差异：
//   · **先加产物成功、再删材料**（参考 TryCraft 加牌失败不回滚已删材料 → 丢牌缺陷）
//   · 入口不限休息处：仙窍面板 F10 随时可改良（用户要求）
//   · 概率修正接我们自己的**资质/天意/修为**，而非参考的自定义状态
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>一份材料需求：要几张 + 什么样的牌算数（谓词）。</summary>
internal sealed class GuIngredient
{
    internal string Desc = "";
    internal int Count;
    internal Func<CardModel, bool> Matches = _ => false;
    internal GuIngredient(string desc, int count, Func<CardModel, bool> matches)
    { Desc = desc; Count = count; Matches = matches; }
}

/// <summary>一张改良配方：材料清单 + 产物挑选 + 花费。</summary>
internal sealed class GuRecipe
{
    internal string Name = "";
    internal int Cost;                                   // 元石花费
    internal List<GuIngredient> Needs = new();
    /// <summary>产物：从牌池里挑一张（返回 null 表示无可用产物）。</summary>
    internal Func<Player, CardModel?> Product = _ => null;
    internal bool Once;                                  // 是否一次性（改良后不可再用）
    internal bool Used;
}

/// <summary>概率判定（自研）：走局内 RNG，可被资质/天意/修为修正。</summary>
internal static class GuChance
{
    /// <summary>
    /// 有效成功率 = 基准 + 修正，夹在 0..100。
    /// 修正来源（我们自己的体系）：天意钟爱 +12 / 眷顾 +6；修为转数每转 +2。
    /// </summary>
    internal static decimal Effective(Player? p, decimal baseChance)
    {
        decimal c = baseChance;
        try
        {
            var r = GuWheelState.Current;
            if (r is not null)
                c += r.TianYi == "钟爱" ? 12m : r.TianYi == "眷顾" ? 6m : 0m;
            c += Math.Max(0, GuEconomy.Rank - 1) * 2m;
        }
        catch { }
        return Math.Clamp(c, 0m, 100m);
    }

    /// <summary>掷一次；优先用局内 RNG（同种子可复现），拿不到则退回本地随机。</summary>
    internal static bool Roll(Player? p, decimal baseChance)
    {
        decimal chance = Effective(p, baseChance);
        if (chance >= 100m) return true;
        if (chance <= 0m) return false;
        try
        {
            var rng = p?.RunState?.Rng?.CombatCardSelection;
            if (rng is not null) return rng.NextFloat(100f) < (float)chance;
        }
        catch { }
        return new Random().Next(100) < (int)chance;
    }
}

internal static class GuShaZhao
{
    internal const int Cost = 100;

    /// <summary>
    /// 配方表（自研）。当前一条通用配方：两张同转凡阶蛊虫 → 高一转杀招。
    /// 结构支持后续扩展多条（不同材料组合/不同产物/一次性配方）。
    /// </summary>
    private static readonly List<GuRecipe> Recipes = new()
    {
        new GuRecipe
        {
            Name = "凡蛊合炼",
            Cost = Cost,
            Needs = new List<GuIngredient>
            {
                new GuIngredient("同转数蛊虫 ×2", 2, c =>
                {
                    if (IsNonShazhao(c)) return false;   // 「一转杀道杀蛊」已不是杀招，永不充当材料
                    int t = GuEconomy.CardTurn(c);
                    return t >= 1 && t <= 5;
                }),
            },
            Product = p => null,   // 运行时按材料转数决定，见 CraftAsync
            Once = false,
        },
    };

    /// <summary>找一份可执行的配方及其匹配到的材料。</summary>
    private static (GuRecipe R, List<CardModel> Mats, int Turn)? Find(Player p)
    {
        try
        {
            var deck = p.Deck?.Cards?.ToList();
            if (deck is null) return null;
            foreach (var r in Recipes)
            {
                if (r.Once && r.Used) continue;
                foreach (var need in r.Needs)
                {
                    var ok = deck.Where(need.Matches).ToList();
                    if (ok.Count < need.Count) continue;
                    // 同转数配对：按转数分组取够数的一组（转数高的优先）
                    foreach (int t in ok.Select(GuEconomy.CardTurn).Distinct().OrderByDescending(x => x))
                    {
                        var grp = ok.Where(c => GuEconomy.CardTurn(c) == t).Take(need.Count).ToList();
                        if (grp.Count == need.Count) return (r, grp, t);
                    }
                }
            }
            return null;
        }
        catch { return null; }
    }

    internal static bool CanCraft(Player? p, out string reason)
    {
        reason = "";
        if (p is null) { reason = "找不到玩家"; return false; }
        if (!GuAscension.Ascended) { reason = "需先升仙（仙窍中方可改良杀招）"; return false; }
        var found = Find(p);
        if (found is null) { reason = "牌组里没有可配对的材料"; return false; }
        if (GuEconomy.YuanShi < found.Value.R.Cost) { reason = "元石不足 " + found.Value.R.Cost; return false; }
        return true;
    }

    /// <summary>当前可改良的说明（面板显示用）。</summary>
    internal static string Describe(Player? p)
    {
        if (p is null) return "";
        var f = Find(p);
        if (f is null) return "无可配对材料";
        return f.Value.R.Name + "：" + f.Value.Turn + " 转 ×" + f.Value.Mats.Count
            + " → " + (f.Value.Turn + 1) + " 转杀招（耗 " + f.Value.R.Cost + " 元石）";
    }

    /// <summary>执行改良：先加产物成功、再删材料，任一步失败都不丢牌。</summary>
    internal static async Task<bool> CraftAsync(Player p)
    {
        try
        {
            if (!CanCraft(p, out string why)) { GD.Print("[改良杀招] 不可改良：" + why); return false; }
            var f = Find(p);
            if (f is null) return false;
            var (recipe, mats, turn) = f.Value;
            int newTurn = turn + 1;

            CardModel? product = PickProduct(p, newTurn);
            if (product is null) { GD.Print("[改良杀招] 找不到 " + newTurn + " 转的产物牌"); return false; }

            // ① 扣元石（可回滚）
            GuEconomy.YuanShi -= recipe.Cost;
            GuEconomy.Save(); GuEconomy.Notify();

            // ② 先加产物
            var added = await CardPileCmd.Add(product, PileType.Deck);
            if (!added.success)
            {
                GuEconomy.YuanShi += recipe.Cost;
                GuEconomy.Save(); GuEconomy.Notify();
                GD.PrintErr("[改良杀招] 产物加入失败，已回滚元石，材料未动");
                return false;
            }

            // ③ 产物到手后才删材料
            foreach (var m in mats) await CardPileCmd.RemoveFromDeck(m, false);
            if (recipe.Once) recipe.Used = true;
            GD.Print("[改良杀招] " + recipe.Name + "：" + turn + " 转 ×" + mats.Count
                + " → " + newTurn + " 转杀招（耗 " + recipe.Cost + " 元石）");
            return true;
        }
        catch (Exception e) { GD.PrintErr("[改良杀招] 执行失败: " + e.Message); return false; }
    }

    private static CardModel? PickProduct(Player p, int turn)
    {
        try
        {
            var pool = p.Character?.CardPool?.AllCards;
            if (pool is null) return null;
            var cands = pool.Where(c => !IsNonShazhao(c) && GuEconomy.CardTurn(c) == turn).ToList();
            return cands.Count == 0 ? null : cands[new Random().Next(cands.Count)];
        }
        catch { return null; }
    }

    /// <summary>
    /// 按卡牌唯一 ID 排除「一转杀道杀蛊」。
    /// 2026-11-28 用户废止"仙道=仙道杀招"规则后，该卡已脱离杀招系列，卡名里的「一转」只是名字的一部分，
    /// 会被 TurnRe 误判成 1 转 ⇒ 既可能被配方当材料吃掉，也可能被选作产物。两处都要挡。
    /// 用类型判定（同 GuYiZhuanShaGuSync.cs:94 的口径），不靠文案，改卡名也不会失效。
    /// </summary>
    internal static bool IsNonShazhao(CardModel? c) => c is GuYiZhuanShaGu;

    internal static void ResetAll() { foreach (var r in Recipes) r.Used = false; }
}
