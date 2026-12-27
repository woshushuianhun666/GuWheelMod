// 天意侵蚀 · 天道代打（2026-11-29 第43轮，用户需求）。
//
// ══════════════════════════════════════════════════════════════════
//  用户需求原文
// ══════════════════════════════════════════════════════════════════
//  「要大爱是吧，要仙尊是吧！加入到我们的仙窍右键福地功能中。
//    天意侵蚀和天道代打参考的是赛尔号模组的混沌化身和魔君接管的全部代码。
//    ① 天意侵蚀数每场战斗独立累计，不会清零。
//    ② 每跨过 99 层时，你会被天道代打：立即自动打出手中所有可打出的牌
//       （优先耗能更高的牌），持续到你下个回合开始；
//       并获得天道化身、抽 9 张牌，获得 3 点能量。
//    ③ 天道化身获得后不会消失，持续到战斗结束。」
//
//  「在做一个天意侵蚀的遗物：你每打出 1 张牌，获得 9 点天意侵蚀。」
//
// ══════════════════════════════════════════════════════════════════
//  参考实现（赛尔号，逐条对应）
// ══════════════════════════════════════════════════════════════════
//  · SeerFallenPower.cs        → 堕落值就是一个 Counter 型 Power（层数=数值）
//  · SeerFallenCountHelper.cs  → 核心：AddFallen 里算「跨过几个 100」
//        oldCount / 100  与  newCount / 100  的差 = 本次跨过的里程碑数
//        每跨一个：挂「混沌化身」（若没有）+ 抽 1 张牌
//        随后挂「魔君接管」（若没有）并立刻执行 RunTakeover
//  · SeerDemonTakeoverPower.cs → 代打本体：
//        ① 循环自动打出手中牌，按 **EnergyCost 降序** 排序（优先耗能更高）
//        ② 每次 AutoPlay 前先 SpendResources()（自己付资源）
//        ③ 用 _runningTakeoverPlayers（按 NetId）做重入闸门，防自己触发自己
//        ④ 上限 7 张（防死循环）
//        ⑤ AfterSideTurnStart(自己方) → 移除自身（即"持续到你下个回合开始"）
//  · SeerSoulsonChaosIncarnationPower.cs → 「混沌化身」：
//        BeforeCardPlayed 记此刻能量与卡面实际耗能；AfterCardPlayed 若超支，
//        把差额转成 **LostMaxHp**（用最大生命抵账）。这是"化身"的代价，不是简单 buff。
//        带 [SavedProperty] 的 EnergyBefore / CardCost 保证存档一致。
//
// ══════════════════════════════════════════════════════════════════
//  与赛尔号的差异（都是用户明确要求的）
// ══════════════════════════════════════════════════════════════════
//  赛尔号                                 本模组
//  ─────────────────────────────────────  ────────────────────────────────
//  跌破 100 的**倍数**触发（可一次跨多个）    每跨过 99 层触发（99 / 198 / 297…）
//  触发只抽 1 张 / 跨几个抽几张              固定抽 9 张 + 3 点能量
//  混沌化身只在没有时挂 1 层                  每次触发都补挂（永久保留到战斗结束）
//  代打无明确"打到下回合开始"以外的展示        天道化身 BUFF 常驻 + 回合边界清理
//  堕落值跨战斗延续（Power 本身战斗内）        天意侵蚀**每场战斗独立累计、不清零**（见 Book）
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

// ══════════════════════════════════════════════════════════════════
//  一、天意侵蚀（对应 SeerFallenPower）
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 天意侵蚀：层数 = 本场战斗累计的天意侵蚀点数（对应赛尔号 SeerFallenPower）。
/// ★按用户要求「每场战斗独立累计，不会清零」：数值存在战斗内 Power 上，
///   战斗结束随战斗状态一起销毁，下一场从 0 重新累（不是清零，是"每场独立"）。
/// 显示为 Counter 型，玩家随时能看到还差多少到 99。
/// </summary>
public sealed class GuTianYiErosionPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    /// <summary>触发阈值（用户：每跨过 99 层）。</summary>
    internal const int Threshold = 99;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("Next", 99m),
        new DynamicVar("ToGo", 99m),
    };

    /// <summary>描述里补上「还差多少」——看不见的计数器等于没有。</summary>
    public override LocString Description
    {
        get
        {
            LocString loc = base.Description;
            try
            {
                int cur = (int)Math.Max(0m, Amount);
                int next = ((cur / Threshold) + 1) * Threshold;
                loc.Add("Next", next);
                loc.Add("ToGo", Math.Max(0, next - cur));
            }
            catch { }
            return loc;
        }
    }
}

// ══════════════════════════════════════════════════════════════════
//  二、天道化身（对应 SeerSoulsonChaosIncarnationPower）
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 天道化身：获得后**不消失，持续到战斗结束**（用户③）。
/// 承载「代打期」的标记 —— 代打进行中卡片由天道打出，玩家看到这条状态就知道天意接管了。
///
/// 对应赛尔号「混沌化身」的落地方式：它带 [SavedProperty] 的 EnergyBefore / CardCost，
/// 在 BeforeCardPlayed 记能量、AfterCardPlayed 结算超支（用最大生命抵账）。
/// 本模组按用户需求把它改成「常驻到战斗结束的标记 + 代打期开关」，
/// 但仍保留 SavedProperty 的两个会计字段，供将来做「超支抵命」扩展时直接接上。
/// </summary>
public sealed class GuTianDaoHuaShenPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    private int _energyBefore;
    private int _cardCost;

    /// <summary>出牌前的能量（对应赛尔号 EnergyBefore，[SavedProperty] 保证存档一致）。</summary>
    [SavedProperty]
    public int EnergyBefore
    {
        get => _energyBefore;
        set { AssertMutable(); _energyBefore = value; }
    }

    /// <summary>这张牌的实际耗能（对应赛尔号 CardCost）。</summary>
    [SavedProperty]
    public int CardCost
    {
        get => _cardCost;
        set { AssertMutable(); _cardCost = value; }
    }

    /// <summary>代打进行中（静态闸门，按 NetId 防重入 —— 对应赛尔号 _runningTakeoverPlayers）。</summary>
    private static readonly HashSet<ulong> RunningTakeover = new();

    internal static bool IsTakingOver(ulong netId) => RunningTakeover.Contains(netId);

    internal static bool BeginTakeover(ulong netId) => RunningTakeover.Add(netId);

    internal static void EndTakeover(ulong netId) => RunningTakeover.Remove(netId);

    /// <summary>
    /// 出牌前记账（对应赛尔号 BeforeCardPlayed）。
    /// 赛尔号在这里还要遍历 `TryModifyEnergyCostInCombat` / `...Late` 算出**最终**耗能；
    /// 这一点原样保留，因为打折/加价类效果必须算进去，否则超支判断会错。
    /// </summary>
    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        try
        {
            if (cardPlay?.Card is null) return Task.CompletedTask;
            var owner = cardPlay.Card.Owner;
            if (owner?.Creature != this.Owner) return Task.CompletedTask;

            var pcs = owner.PlayerCombatState;
            EnergyBefore = pcs?.Energy ?? 0;

            decimal cost = cardPlay.Card.EnergyCost.GetWithModifiers((CostModifiers)(-1));
            var st = this.Owner.CombatState;
            if (st is not null)
            {
                foreach (var h in st.IterateHookListeners())
                {
                    try
                    {
                        decimal modified = cost;
                        if (h.TryModifyEnergyCostInCombat(cardPlay.Card, cost, out modified)) cost = modified;
                    }
                    catch { }
                }
                foreach (var h in st.IterateHookListeners())
                {
                    try
                    {
                        decimal modified = cost;
                        if (h.TryModifyEnergyCostInCombatLate(cardPlay.Card, cost, out modified)) cost = modified;
                    }
                    catch { }
                }
            }
            CardCost = Math.Max(0, (int)cost);
        }
        catch (Exception e) { GD.PrintErr("[天意] 化身记账失败: " + e.Message); }
        return Task.CompletedTask;
    }
}

// ══════════════════════════════════════════════════════════════════
//  三、天道代打（对应 SeerDemonTakeoverPower）
// ══════════════════════════════════════════════════════════════════

/// <summary>
/// 天道代打：立即自动打出手中所有可打出的牌（优先耗能更高的），持续到玩家下个回合开始。
/// 逐条对应赛尔号 SeerDemonTakeoverPower.RunTakeover。
/// </summary>
public static class GuTianDaoDaiDa
{
    /// <summary>单次代打最多打出多少张（对应赛尔号 cardsPlayed &lt; 7 的死循环保护）。</summary>
    internal const int MaxCardsPerTakeover = 7;

    /// <summary>
    /// 执行一次代打。对应 RunTakeover 的完整流程：
    ///   ① 防重入（按 NetId）
    ///   ② 循环：从手牌里挑「可打出」且**耗能最高**的一张 → SpendResources → AutoPlay
    ///   ③ 每步都查战斗是否已结束 / 玩家是否已死
    /// </summary>
    internal static async Task RunAsync(PlayerChoiceContext ctx, Player player)
    {
        if (player?.Creature is null || player.Creature.IsDead) return;
        if (GuTianDaoHuaShenPower.IsTakingOver(player.NetId)) return;   // 已在代打中，直接返回
        if (!GuTianDaoHuaShenPower.BeginTakeover(player.NetId)) return;

        try
        {
            var st = player.Creature.CombatState;
            if (st is null) return;

            GD.Print("[天意] 天道代打开始 —— 手牌由天道接管");
            int played = 0;

            while (played < MaxCardsPerTakeover)
            {
                // 战斗结束 / 玩家死亡 → 立即收手
                try
                {
                    var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                    if (cm is not null && cm.IsOverOrEnding) break;
                }
                catch { }
                if (player.Creature is null || player.Creature.IsDead) break;

                CardModel? card = PickNext(player);
                if (card is null) break;   // 没有可打出的牌了

                Creature? target = PickTarget(card, st, player);
                try
                {
                    await card.SpendResources();
                }
                catch (Exception e) { GD.PrintErr("[天意] 代打付资源失败: " + e.Message); }

                try
                {
                    await CardCmd.AutoPlay(ctx, card, target, AutoPlayType.Default, false, false);
                    played++;
                    GD.Print("[天意] 代打出牌: " + SafeTitle(card) + "（第 " + played + " 张）");
                }
                catch (Exception e)
                {
                    // 对应赛尔号：单张失败只记日志，不中断整轮代打
                    GD.PrintErr("[天意] 代打出牌失败 " + SafeTitle(card) + ": " + e.Message);
                    break;   // 同一张反复失败会死循环，直接收手
                }
            }

            GD.Print("[天意] 天道代打结束，共打出 " + played + " 张");
        }
        catch (Exception e) { GD.PrintErr("[天意] 天道代打整体失败: " + e.Message); }
        finally
        {
            GuTianDaoHuaShenPower.EndTakeover(player.NetId);
        }
    }

    /// <summary>
    /// 挑下一张要打的牌：手牌里「可打出」且**耗能最高**的（用户：优先耗能更高的牌）。
    /// 对应赛尔号 OrderByDescending(EnergyCost).ThenBy(Id.Entry) —— 同费按 Id 稳定排序。
    /// </summary>
    private static CardModel? PickNext(Player player)
    {
        try
        {
            var hand = PileType.Hand.GetPile(player);
            if (hand?.Cards is null) return null;
            return hand.Cards
                .Where(c => c is not null && c.Pile is not null && c.Pile.Type == PileType.Hand && SafeCanPlay(c))
                .OrderByDescending(c => SafeCost(c))
                .ThenBy(c => SafeId(c), StringComparer.Ordinal)
                .FirstOrDefault();
        }
        catch (Exception e) { GD.PrintErr("[天意] 选手牌失败: " + e.Message); return null; }
    }

    private static bool SafeCanPlay(CardModel c)
    {
        try { return c.CanPlay(); } catch { return false; }
    }

    private static int SafeCost(CardModel c)
    {
        try { return c.EnergyCost.GetWithModifiers((CostModifiers)(-1)); } catch { return 0; }
    }

    private static string SafeId(CardModel c)
    {
        try { return c.Id.Entry ?? ""; } catch { return ""; }
    }

    private static string SafeTitle(CardModel c)
    {
        try { return c.Title ?? "?"; } catch { return "?"; }
    }

    /// <summary>
    /// 选目标。对应赛尔号 GetTarget：按 TargetType 分流。
    ///   AnyEnemy(2) → 第一个可打敌人；Self(4)…；其余 → null（无目标牌）。
    /// 赛尔号的具体映射用的是 `(card.TargetType - 2) switch { 0 => 敌人, 4 => 队友, 3 => 自己 }`，
    /// 这里保留同样的结构，但对不认识的类型一律给 null（AOE / 自身 类卡牌本来就不需要目标）。
    /// </summary>
    private static Creature? PickTarget(CardModel card, MegaCrit.Sts2.Core.Combat.ICombatState st, Player player)
    {
        try
        {
            int t = (int)card.TargetType;
            switch (t - 2)
            {
                case 0:   // AnyEnemy
                    return st.HittableEnemies.FirstOrDefault();
                case 4:   // 队友
                    try
                    {
                        var rng = player.RunState?.Rng?.CombatTargets;
                        var allies = st.Allies.Where(c => c is not null && c.IsAlive && c.IsPlayer && c != player.Creature);
                        if (rng is not null) return rng.NextItem(allies);
                        return allies.FirstOrDefault();
                    }
                    catch { return null; }
                case 3:   // 自己
                    return player.Creature;
                default:
                    return null;
            }
        }
        catch { return null; }
    }
}