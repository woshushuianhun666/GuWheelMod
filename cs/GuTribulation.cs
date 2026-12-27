// 灾劫系统（2026-11-26 对照重写版）。
//
// 【重写声明】本文件为**自研实现**：参照 miku332/STS2-GuZhenRen 的**机制设计思路**
// （档位随转数递增、同档随机、双时机生效、劫难分三类），但结构、命名、数值、
// 效果实现全部自行编写，未复制其源码（该仓库 GPL-3.0，直接复制会传染开源义务）。
//
// 与参考的机制对齐点：
//   · 六档（地/天/浩/万/小混沌/大混沌），档位由 (转数, 已成功次数) 决定，同档内随机
//   · 每条劫难有**两个时机**：开战时 + 每回合开始（参考的 OnCombatStart / OnPlayerTurnStart）
//   · 劫难分三类：削弱玩家 / 强化敌人 / 塞负面牌（此前我们只有第一类）
//   · 渡劫成功=打赢；失败=战死（本体判负），不降级
//   · 度劫后 2 场冷却
// 与参考的刻意差异：
//   · 效果只用**本体已有 public 状态与负面卡**，不自造 Power/Card（参考有 30+ 自定义状态）
//   · 渡劫成功额外 +1 修为（参考六转后唯一来源，我们作奖励，避免冷却期零成长）
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace GuZhenRenWujiGuzhenrenChar;

internal enum GuJieTier { Di, Tian, Hao, Wan, XiaoHunDun, DaHunDun }

/// <summary>一条劫难：两个时机各自的效果（可为 null 表示该时机不生效）。</summary>
internal sealed class GuJieDef
{
    internal string Name = "";
    internal GuJieTier Tier;
    internal Func<Player, Task>? OnStart;      // 开战时
    internal Func<Player, Task>? OnTurn;       // 每回合开始
    internal GuJieDef(string name, GuJieTier tier, Func<Player, Task>? onStart, Func<Player, Task>? onTurn = null)
    { Name = name; Tier = tier; OnStart = onStart; OnTurn = onTurn; }
}

internal static class GuTribulation
{
    internal static bool Pending;
    internal static int Cooldown;
    internal static int Wins;
    internal static GuJieDef? Current;

    private static readonly Random Rng = new();

    /// <summary>档位映射（与参考同一套递增规则，独立实现）。</summary>
    internal static GuJieTier TierFor(int rank, int wins)
    {
        if (rank <= 5) return GuJieTier.Di;
        return rank switch
        {
            6 => wins == 0 ? GuJieTier.Di : GuJieTier.Tian,
            7 => wins == 0 ? GuJieTier.Tian : GuJieTier.Hao,
            8 => wins switch { 0 => GuJieTier.Hao, 1 => GuJieTier.Wan, _ => GuJieTier.XiaoHunDun },
            _ => (wins % 6) switch { < 3 => GuJieTier.Hao, < 5 => GuJieTier.Wan, _ => GuJieTier.DaHunDun },
        };
    }

    internal static string TierName(GuJieTier t) => t switch
    {
        GuJieTier.Di => "地劫", GuJieTier.Tian => "天劫", GuJieTier.Hao => "浩劫",
        GuJieTier.Wan => "万劫", GuJieTier.XiaoHunDun => "小混沌", _ => "大混沌",
    };

    // ================= 效果构件（全部用本体 public API）=================

    /// <summary>给玩家挂状态（正=增益层数，负数用于 Dexterity 这类可减的属性）。</summary>
    private static Task OnPlayer<T>(Player p, int amount) where T : PowerModel
        => Apply<T>(p, p?.Creature, amount);

    /// <summary>给随机一个存活敌人挂增益（劫难强化敌人）。</summary>
    private static Task OnRandomEnemy<T>(Player p, int amount) where T : PowerModel
    {
        var foes = LivingFoes(p);
        if (foes.Count == 0) return Task.CompletedTask;
        return Apply<T>(p, foes[Rng.Next(foes.Count)], amount);
    }

    /// <summary>给全体存活敌人挂增益。</summary>
    private static async Task OnAllFoes<T>(Player p, int amount) where T : PowerModel
    {
        foreach (var f in LivingFoes(p)) await Apply<T>(p, f, amount);
    }

    private static async Task Apply<T>(Player p, Creature? target, int amount) where T : PowerModel
    {
        try
        {
            if (p is null || target is null || !target.IsAlive) return;
            var ctx = new HookPlayerChoiceContext(p, LocalContext.NetId ?? 0UL, GameActionType.Combat);
            await PowerCmd.Apply<T>(ctx, target, amount, p.Creature, null, false);
        }
        catch (Exception e) { GD.PrintErr("[灾劫] 施加 " + typeof(T).Name + " 失败: " + e.Message); }
    }

    private static List<Creature> LivingFoes(Player p)
    {
        try
        {
            return p?.Creature?.CombatState?.HittableEnemies?
                .Where(c => c is not null && c.IsAlive).ToList() ?? new List<Creature>();
        }
        catch { return new List<Creature>(); }
    }

    /// <summary>塞一张本体负面牌到指定牌堆（灼伤/虚空/眩晕等）。</summary>
    private static async Task Stuff<TCard>(Player p, PileType pile) where TCard : CardModel
    {
        try
        {
            var cs = p?.Creature?.CombatState;
            if (cs is null || p is null) return;
            var card = cs.CreateCard<TCard>(p);
            await CardPileCmd.AddGeneratedCardToCombat(card, pile, p, CardPilePosition.Bottom);
        }
        catch (Exception e) { GD.PrintErr("[灾劫] 塞牌 " + typeof(TCard).Name + " 失败: " + e.Message); }
    }

    // ================= 劫难表（自研条目，三类效果混合）=================
    private static readonly List<GuJieDef> Defs = new()
    {
        // ---- 地劫：轻度。塞灼伤（每回合重复）/ 轻微削弱 / 敌人小增益 ----
        new GuJieDef("灼骨", GuJieTier.Di,
            p => Stuff<MegaCrit.Sts2.Core.Models.Cards.Burn>(p, PileType.Hand),
            p => Stuff<MegaCrit.Sts2.Core.Models.Cards.Burn>(p, PileType.Hand)),
        new GuJieDef("泥足", GuJieTier.Di, p => OnPlayer<WeakPower>(p, 1)),
        new GuJieDef("钝锋", GuJieTier.Di, p => OnPlayer<DexterityPower>(p, -1)),
        new GuJieDef("虫噬", GuJieTier.Di, p => OnRandomEnemy<StrengthPower>(p, 2)),

        // ---- 天劫：中度。缓慢每回合叠 / 敌人护体 ----
        new GuJieDef("迟缓", GuJieTier.Tian,
            p => OnPlayer<SlowPower>(p, 1), p => OnPlayer<SlowPower>(p, 1)),
        new GuJieDef("虚弱", GuJieTier.Tian, p => OnPlayer<WeakPower>(p, 3)),
        new GuJieDef("脆甲", GuJieTier.Tian, p => OnPlayer<FrailPower>(p, 2)),
        new GuJieDef("铁壁", GuJieTier.Tian, p => OnRandomEnemy<BufferPower>(p, 2)),
        new GuJieDef("眩晕", GuJieTier.Tian,
            p => Stuff<MegaCrit.Sts2.Core.Models.Cards.Dazed>(p, PileType.Draw),
            p => Stuff<MegaCrit.Sts2.Core.Models.Cards.Dazed>(p, PileType.Draw)),

        // ---- 浩劫：重度。虚空塞抽牌堆 / 敌人再生 ----
        new GuJieDef("虚空", GuJieTier.Hao,
            p => Stuff<MegaCrit.Sts2.Core.Models.Cards.Void>(p, PileType.Draw),
            p => Stuff<MegaCrit.Sts2.Core.Models.Cards.Void>(p, PileType.Draw)),
        new GuJieDef("天罗", GuJieTier.Hao, p => OnPlayer<FrailPower>(p, 3)),
        new GuJieDef("锁魂", GuJieTier.Hao, p => OnPlayer<WeakPower>(p, 4)),
        new GuJieDef("缠身", GuJieTier.Hao, p => OnPlayer<ConstrictPower>(p, 2)),
        new GuJieDef("生生不息", GuJieTier.Hao, p => OnAllFoes<RegenPower>(p, 3)),

        // ---- 万劫：复合 ----
        new GuJieDef("雷亟", GuJieTier.Wan, async p =>
        { await OnPlayer<WeakPower>(p, 3); await OnPlayer<FrailPower>(p, 3); }),
        new GuJieDef("困龙", GuJieTier.Wan, async p =>
        { await OnPlayer<ConstrictPower>(p, 3); await OnPlayer<SlowPower>(p, 1); }),
        new GuJieDef("群魔", GuJieTier.Wan, p => OnAllFoes<StrengthPower>(p, 3)),
        new GuJieDef("仪轨", GuJieTier.Wan, p => OnAllFoes<RitualPower>(p, 2)),

        // ---- 混沌：极重 ----
        new GuJieDef("混沌小难", GuJieTier.XiaoHunDun, async p =>
        {
            await OnPlayer<WeakPower>(p, 5); await OnPlayer<FrailPower>(p, 4);
            await Stuff<MegaCrit.Sts2.Core.Models.Cards.Burn>(p, PileType.Draw);
        }),
        new GuJieDef("混沌大难", GuJieTier.DaHunDun, async p =>
        {
            await OnPlayer<WeakPower>(p, 6); await OnPlayer<FrailPower>(p, 5);
            await OnPlayer<ConstrictPower>(p, 3);
            await Stuff<MegaCrit.Sts2.Core.Models.Cards.Void>(p, PileType.Draw);
        }, p => Stuff<MegaCrit.Sts2.Core.Models.Cards.Burn>(p, PileType.Hand)),
    };

    internal static GuJieDef? Select(int rank)
    {
        var tier = TierFor(rank, Wins);
        var pool = Defs.FindAll(d => d.Tier == tier);
        return pool.Count == 0 ? null : pool[Rng.Next(pool.Count)];
    }

    /// <summary>开战：抽签并施加开战效果。</summary>
    internal static async Task OnCombatStart(Player p)
    {
        try
        {
            if (!Pending) return;
            int rank = Math.Max(1, GuEconomy.Rank);
            Current = Select(rank);
            if (Current is null) { Pending = false; return; }
            GD.Print("[灾劫] " + TierName(Current.Tier) + " · " + Current.Name
                + " 降临（" + rank + " 转，已成功 " + Wins + " 次）");
            if (Current.OnStart is not null) await Current.OnStart(p);
        }
        catch (Exception e) { GD.PrintErr("[灾劫] 开战结算失败: " + e.Message); }
    }

    /// <summary>每回合开始：若本场劫难有回合效果则再触发一次（对照参考补强）。</summary>
    internal static async Task OnTurnStart(Player p)
    {
        try
        {
            if (Current?.OnTurn is null) return;
            await Current.OnTurn(p);
        }
        catch (Exception e) { GD.PrintErr("[灾劫] 回合效果失败: " + e.Message); }
    }

    internal static void OnVictory()
    {
        try
        {
            if (Current is null) { if (Cooldown > 0) Cooldown--; return; }
            Wins++;
            Pending = false;
            Cooldown = 2;
            GuEconomy.XiuWei += 1;
            GuEconomy.Save(); GuEconomy.Notify();
            GD.Print("[灾劫] 渡劫成功（累计 " + Wins + " 次）→ 额外修为 +1，冷却 " + Cooldown + " 场");
            Current = null;
        }
        catch (Exception e) { GD.PrintErr("[灾劫] 胜利结算失败: " + e.Message); }
    }

    internal static void TryArm(int rank, int xp, int needed)
    {
        if (Pending || Cooldown > 0 || xp < needed) return;
        Pending = true;
        GD.Print("[灾劫] 修为已满（" + xp + "/" + needed + "），下场战斗将引动 " + TierName(TierFor(rank, Wins)));
    }

    /// <summary>战斗结束/新局清理，避免脏状态跨场。</summary>
    internal static void ClearCombat() { Current = null; }
    internal static void ResetAll() { Pending = false; Cooldown = 0; Wins = 0; Current = null; }
}
