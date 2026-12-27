#nullable enable
// 露露卡 §5 剩余 5 张卡所需的常驻能力（2026-12-19，R480）
//
// 用户问「机制代码不是有吗」——核实结果：**有四条能直接复用，一条撞到本体硬限制**。
//   ① 出牌后钩子：PowerModel.AfterCardPlayed(ctx, cardPlay) 已在 GuDaoHenBuffPowerBase 用过
//   ② 回合开始钩子：AfterPlayerTurnStart 已在 GuFortuneTurnPower 用过
//   ③ 回合结束钩子：AfterSideTurnEnd(side, participants, combatState)，side 判 CombatSide.Player
//   ④ 自动出牌钩子：GuFortune.PlayOneAsync 的 InAutoPlay 段，就在这里埋点
//   ⑤ 撞墙：`DamageCmd.Attack` 的攻击者只有 FromCard/FromOsty/FromMonster，**Power 内打伤害会抛
//      "No attacker set."**（工程 GuQiMen.cs:271 已实证）。所以「下回合再打 16」不能靠 Power 结算，
//      改成「生成 1 张 0 费回响牌」，由牌自己打。
//
// 新增能力编号沿用用户口径：道痕·衍生·12 ~ 16。图标复用「道痕·血气」。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

// ═════════════════════════ 道痕·衍生·12：护后（护后蛊）═════════════════════════

/// <summary>持有者每打出一张牌得 {Amount} 点格挡；玩家回合结束时移除（=「本回合」）。</summary>
public sealed class GuShiHuHouPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner is null || Amount <= 0m) return;
        try
        {
            if (cardPlay?.Card?.Owner?.Creature != Owner) return;
            var atomBlock = GuAtomExecutor.SumAdditive(AtomOwnerKind.Power, GetType().Name, "ModifyBlock", "格挡");
            await CreatureCmd.GainBlock(Owner, new BlockVar("BlockPerCard", Amount + atomBlock, ValueProp.Unpowered), cardPlay, false);
        }
        catch (Exception e) { GD.PrintErr("[护后] 出牌加挡失败: " + e.Message); }
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
        IEnumerable<Creature> participants)
    {
        try
        {
            if (Owner is null) return;
            if (side != CombatSide.Player) return;
            if (participants != null && !participants.Contains(Owner)) return;
            await PowerCmd.Remove(this);
            GD.Print("[护后] 本回合结束，护后已移除");
        }
        catch (Exception e) { GD.PrintErr("[护后] 回合末移除失败: " + e.Message); }
    }
}

// ═════════════════════════ 道痕·衍生·13：脱稿（脱稿蛊）═════════════════════════

/// <summary>每回合首次「手动出牌」「因卜自动出牌」各得 1 点能量。</summary>
public sealed class GuShiTuoGaoPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override bool AllowNegative => false;

    private bool _manualUsed;
    private bool _autoUsed;

    public override Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player?.Creature != Owner) return Task.CompletedTask;
            _manualUsed = false;
            _autoUsed = false;
        }
        catch { }
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            if (Owner is null || cardPlay?.Card?.Owner?.Creature != Owner) return;
            Player p = cardPlay.Card.Owner;
            if (p == null) return;

            bool isAuto = GuFortune.InAutoPlay;
            if (isAuto)
            {
                if (_autoUsed) return;
                _autoUsed = true;
            }
            else
            {
                if (_manualUsed) return;
                _manualUsed = true;
            }
            await PlayerCmd.GainEnergy(1m, p);
            GD.Print($"[脱稿] 本回合首次{(isAuto ? "自动" : "手动")}出牌 → +1 能量");
        }
        catch (Exception e) { GD.PrintErr("[脱稿] 给能量失败: " + e.Message); }
    }
}

// ═════════════════════════ 道痕·衍生·14：不孤（不孤蛊）═════════════════════════

/// <summary>每次因卜自动打出 1 张牌，得 {Amount} 点能量。结算点：GuFortune.PlayOneAsync。</summary>
public sealed class GuShiBuGuPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    /// <summary>由 GuFortune.PlayOneAsync 自动打出成功后调用。</summary>
    internal static async Task OnAutoPlayed(Player p)
    {
        try
        {
            if (p?.Creature == null || p.Creature.IsDead) return;
            GuShiBuGuPower pw = p.Creature.GetPower<GuShiBuGuPower>();
            if (pw == null || pw.Amount <= 0m) return;
            var atomEnergy = GuAtomExecutor.SumAdditive(AtomOwnerKind.Power, pw.GetType().Name, "ModifyEnergyGain", "能量获取");
            await PlayerCmd.GainEnergy(pw.Amount + atomEnergy, p);
            GD.Print($"[不孤] 自动打出 1 张 → +{pw.Amount} 能量");
        }
        catch (Exception e) { GD.PrintErr("[不孤] 给能量失败: " + e.Message); }
    }
}

// ═════════════════════════ 道痕·衍生·15：珍藏（珍藏蛊）═════════════════════════

/// <summary>珍藏牌账本：按持有者存卡 Id（Power 被移除后账本自然失效）。</summary>
internal static class GuShiZhenCangBook
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Creature, string> _ids
        = new System.Runtime.CompilerServices.ConditionalWeakTable<Creature, string>();

    internal static void Set(Creature c, string id)
    {
        if (c == null || string.IsNullOrEmpty(id)) return;
        _ids.Remove(c);
        _ids.Add(c, id);
    }

    internal static string? Get(Creature c)
    {
        if (c == null) return null;
        return _ids.TryGetValue(c, out string id) ? id : null;
    }
}

/// <summary>
/// 被珍藏的牌：每回合开始若不在手牌，从弃牌/抽牌/消耗堆找回来并给「本回合 0 费 + 保留」；
/// 每次这张牌被打出，抽 1 张。
/// ⚠ 原作是「每次打出 +1 可强化值」，工程没有「卡牌可强化值」的可写入口，降级为抽 1，卡面按此写。
/// </summary>
public sealed class GuShiZhenCangPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override bool AllowNegative => false;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player?.Creature != Owner) return;
            string id = GuShiZhenCangBook.Get(Owner);
            if (string.IsNullOrEmpty(id)) return;

            var hand = PileType.Hand.GetPile(player);
            if (hand?.Cards != null && hand.Cards.Any(c => c?.Id?.ToString() == id))
            {
                GD.Print("[珍藏] 珍藏牌本就在手里");
                return;
            }

            CardModel found = null;
            foreach (PileType pt in new[] { PileType.Discard, PileType.Draw, PileType.Exhaust })
            {
                try
                {
                    var pile = pt.GetPile(player);
                    if (pile?.Cards == null) continue;
                    found = pile.Cards.FirstOrDefault(c => c?.Id?.ToString() == id);
                    if (found != null) break;
                }
                catch { }
            }
            if (found == null) { GD.Print("[珍藏] 没找到珍藏牌（可能已消耗/移除）"); return; }

            await CardPileCmd.Add(found, PileType.Hand, CardPilePosition.Bottom, null, false);
            try { found.SetToFreeThisTurn(); found.GiveSingleTurnRetain(); } catch { }
            GD.Print($"[珍藏] 回手「{id}」（本回合 0 费 + 保留）");
        }
        catch (Exception e) { GD.PrintErr("[珍藏] 回手失败: " + e.Message); }
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            if (Owner is null) return;
            string id = GuShiZhenCangBook.Get(Owner);
            if (string.IsNullOrEmpty(id)) return;
            if (cardPlay?.Card?.Id?.ToString() != id) return;
            Player p = cardPlay.Card.Owner;
            if (p == null) return;
            await CardPileCmd.Draw(choiceContext, 1m, p);
            GD.Print("[珍藏] 珍藏牌打出 → 抽 1");
        }
        catch (Exception e) { GD.PrintErr("[珍藏] 抽牌失败: " + e.Message); }
    }
}

// ═════════════════════════ 道痕·衍生·16：回响（名帖蛊）═════════════════════════

/// <summary>
/// 名帖蛊的延迟部分不是 Power 打伤害（本体不允许），而是生成一张「名帖·回响」牌：
/// 0 费 · 技能 · 保留 · 消耗，打出时对单体造成 {Damage} 伤害。生产点在 op `mingtie`。
/// </summary>
public sealed class GuShiMingTieEchoCard : GuShiXingOpCard
{
    public GuShiMingTieEchoCard() : base(0, CardType.Skill, CardRarity.Common, TargetType.AnyEnemy,
        new[] { ("Damage", 16) }, new[] { ("Damage", 16) },
        new[]
        {
            new[] { "hit", "Damage" }
        }, exhaust: true, retain: true) { }
}

/// <summary>名帖蛊挂在目标身上的记号：层数 = 回响伤害。实际伤害由回响牌结算，Power 只做可见标记。</summary>
public sealed class GuShiMingTiePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;
}
