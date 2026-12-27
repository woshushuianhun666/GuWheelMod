// 十绝体·独特机制状态集（用户 2026-11-28：把模组中所有十绝体遗物的效果与代码全部实装）。
// 设定原文权威来源：`guzhenren\设定原文-十绝体.txt`（从用户存档遗物 CET:CustomDescription 提取）。
// 全部为**自研 PowerModel**（只借参考模组的设计概念，代码自写，只用本体 public API）；
// 由 GuBody.OnCombatStart 每场战斗开始施加，战斗结束自然清除，跨场不残留。
//
// ⚠ 三条实现约束（调研本体源码所得，务必遵守）：
//   1) 本体无「流派」枚举（CardKeyword/CardTag 里没有炎雷力等），流派只能按卡名判定
//      （GuDaoHen.SchoolOf 的中文前缀表）。
//   2) 附魔不可叠加：卡上已有附魔时 CardCmd.Enchant 会抛 InvalidOperationException
//      → 施前必须自查 `card.Enchantment is null`。
//   3) 「下一张免费」不能靠费用钩子做一次性标记（费用钩子在预览阶段也会被调，标记会被
//      预览吃掉/漏吃）→ 改为直接对目标卡 `EnergyCost.SetThisCombat(0)`，确定且预览安全。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Afflictions;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 北冥冰魄体·免疫魂缚。本体的「魂缚」是卡牌侵蚀 <see cref="Bound"/>（魂缚牌每回合限打一张），
/// 另有同名状态 SoulboundPower（往抽牌堆塞 Soul）。两者都挡：
///   · ShouldAfflict 拦 Bound 侵蚀
///   · TryModifyPowerAmountReceived 把 SoulboundPower 的施加量压成 0（= 施加失败）
/// </summary>
public sealed class GuSoulboundImmunePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override bool ShouldAfflict(CardModel card, AfflictionModel affliction)
    {
        if (affliction is Bound)
        {
            GD.Print("[十绝体] 北冥冰魄体：免疫魂缚（拦下卡牌侵蚀）");
            return false;
        }
        return true;
    }

    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target, decimal amount, Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (target != Owner || amount <= 0m) return false;
        if (canonicalPower is null || canonicalPower.GetType().Name != "SoulboundPower") return false;
        modifiedAmount = 0m;      // 0 → 本体 PowerCmd 直接 return，等于施加失败
        try { Flash(); } catch { }
        return true;
    }
}

/// <summary>
/// 炎煌雷泽体·灼烧联动（设定：抽到灼烧状态牌时抽 2 张牌，且本回合所有牌费用减少 1）。
/// 本回合费用削减用「记录生效回合号」判定，不靠一次性标记 → 预览安全。
/// </summary>
public sealed class GuYanhuangBurnPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    private int _cutTurn = -1;
    private bool _drawing;      // 防「抽牌→触发抽牌」递归

    public override async Task AfterCardDrawn(PlayerChoiceContext choiceContext, CardModel card, bool fromHandDraw)
    {
        if (_drawing) return;
        if (card is null || !(card is Burn)) return;
        var player = Owner.Player;
        if (player is null) return;

        _cutTurn = CurrentTurn();
        try
        {
            _drawing = true;
            await CardPileCmd.Draw(choiceContext, 2m, player);
            GD.Print("[十绝体] 炎煌雷泽体：抽到灼伤 → 抽 2 张，本回合所有牌费用 -1");
        }
        finally { _drawing = false; }
        await Task.CompletedTask;
    }

    public override bool TryModifyEnergyCostInCombat(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = originalCost;
        if (originalCost <= 0m) return false;
        if (_cutTurn != CurrentTurn()) return false;
        if (card?.Owner?.Creature != Owner) return false;
        modifiedCost = Math.Max(0m, originalCost - 1m);
        return true;
    }

    /// <summary>
    /// 设定：每回合抽牌结束时，把一半手牌变化为「可免费打出」的炎道或雷道卡牌。
    /// AfterPlayerTurnStart 在本体顺序里就是抽牌阶段之后（CombatManager.SetupPlayerTurn）。
    /// 变化用 CardCmd.Transform(original, replacement) 直接指定目标卡，绕开候选池的稀有度过滤；
    /// 免费用 EnergyCost.SetThisCombat(0)。
    /// </summary>
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player?.Creature != Owner) return;
        var hand = GuShijueUtil.Hand(player);
        int take = hand.Count / 2;
        if (take <= 0) return;

        var pool = YanLeiOptions(player);
        if (pool.Count == 0) return;

        int done = 0;
        foreach (var c in hand.OrderBy(_ => Guid.NewGuid()))
        {
            if (done >= take) break;
            if (c is null) continue;
            try
            {
                // ⚠ 必须传**原型**：RunState.CreateCard 内部自己 ToMutable()，
                // 预先 ToMutable 会让它二次转换 → AssertCanonical 抛异常。
                var repl = pool[Rnd(player, pool.Count)];
                var created = player.RunState?.CreateCard(repl, player);
                if (created is null) continue;
                var res = await CardCmd.Transform(c, created);
                // 实际入手的实例以结果为准（牌组分支会被 Hook 改写），拿不到结果退回 created
                var final = res?.cardAdded ?? created;
                try { final.EnergyCost.SetThisCombat(0, reduceOnly: false); } catch { }
                done++;
            }
            catch (Exception e) { GD.PrintErr("[十绝体] 炎煌变化手牌失败: " + e.Message); }
        }
        if (done > 0) GD.Print("[十绝体] 炎煌雷泽体：抽牌结束 → " + done + " 张手牌化为免费炎/雷卡");
    }

    /// <summary>炎道/雷道候选（按卡名流派表判定；限定可战斗中生成、非基础/诅咒）。</summary>
    private static List<CardModel> YanLeiOptions(Player player)
    {
        var list = new List<CardModel>();
        try
        {
            foreach (var c in ModelDb.AllCards)
            {
                if (c is null || !c.CanBeGeneratedInCombat) continue;
                if (c.Rarity is CardRarity.Basic or CardRarity.Curse or CardRarity.Status
                    or CardRarity.Quest or CardRarity.Token or CardRarity.None) continue;
                string? s = GuDaoHen.SchoolOf(c);
                if (s is null) continue;
                if (s.Contains("炎道", StringComparison.Ordinal) || s.Contains("雷道", StringComparison.Ordinal))
                    list.Add(c);
            }
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 炎雷候选取失败: " + e.Message); }
        return list;
    }

    private static int Rnd(Player player, int max)
    {
        if (max <= 1) return 0;
        try
        {
            // 变换候选的专用随机流挂在玩家身上（RunRngSet 没有 Transformations）
            var rng = player.PlayerRng?.Transformations;
            if (rng is not null) return rng.NextInt(max);
        }
        catch { }
        return new Random().Next(max);
    }

    private int CurrentTurn()
    {
        try { return Owner.Player?.PlayerCombatState?.TurnNumber ?? 0; } catch { return 0; }
    }
}

/// <summary>
/// 炎煌雷泽体·炎道/雷道卡牌数值翻倍（设定原文）。判定走卡名流派表（本体无流派枚举）。
/// </summary>
public sealed class GuSchoolDoublePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => dealer == Owner && GuSchoolDoublePower.Matches(amount, props, cardSource, "炎道", "雷道") ? 2m : 1m;

    internal static bool Matches(decimal amount, ValueProp props, CardModel? cardSource, params string[] schools)
    {
        if (amount <= 0m) return false;
        if (!props.IsPoweredAttack()) return false;
        string? school = GuDaoHen.SchoolOf(cardSource);
        if (school is null) return false;
        foreach (string s in schools)
            if (school.Contains(s, StringComparison.Ordinal)) return true;
        return false;
    }
}

/// <summary>
/// 宇宙大衍体·律道卡牌数值翻倍（设定：修为六转起，律道卡数值翻倍，与其他 buff 乘算）。
/// 倍率走 ModifyDamageMultiplicative → 天然与威力等 buff 乘算。
/// </summary>
public sealed class GuLeiSchoolDoublePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => dealer == Owner && GuSchoolDoublePower.Matches(amount, props, cardSource, "律道") ? 2m : 1m;
}

/// <summary>
/// 太日阳莽体·蛇形与出牌限制。设定四条：
///   ① 奇数回合开始时，一半手牌被附魔「蛇行」（本体最接近「蛇形」的附魔，抽到时耗能 0~3 随机）
///   ② 每打出 1 张牌，再随机附魔一张手牌蛇行
///   ③ 打出附魔蛇行的牌 → 下一张牌免费（对随机手牌 SetThisCombat(0)，预览安全）
///   ④ 偶数回合只能打出 3 张牌（ShouldPlay 拦截，第 4 张起变灰不可打）
/// </summary>
public sealed class GuShiyangSnakeskinPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    private int _lastOddEnchanted = -1;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player?.Creature != Owner) return;
        int turn = Turn();
        if (turn % 2 != 1) return;              // 只在奇数回合
        if (_lastOddEnchanted == turn) return;  // 同回合不重复
        _lastOddEnchanted = turn;
        var hand = Hand(player);
        int take = hand.Count / 2;              // 一半手牌
        await EnchantSome(choiceContext, player, hand, take, "奇数回合蛇形");
        await Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var player = cardPlay?.Card?.Owner;
        if (player is null || player.Creature != Owner) return;

        // ③ 打出的是蛇行附魔牌 → 让一张手牌本战斗 0 费
        if (HasSlither(cardPlay.Card))
        {
            var free = Eligible(player).OrderBy(_ => Guid.NewGuid()).FirstOrDefault();
            if (free is not null)
            {
                try
                {
                    free.EnergyCost.SetThisCombat(0, reduceOnly: true);
                    GD.Print("[十绝体] 太日阳莽体：打出蛇行牌 → 「" + free.Title + "」本战斗免费");
                }
                catch (Exception e) { GD.PrintErr("[十绝体] 免费改写失败: " + e.Message); }
            }
        }
        else
        {
            // ② 每打出一张牌，随机再附魔一张手牌
            var hand = Hand(player);
            await EnchantSome(choiceContext, player, hand, 1, "出牌蛇形");
        }
        await Task.CompletedTask;
    }

    /// <summary>
    /// ④ 偶数回合最多打出 3 张。
    /// ⚠ 用户 2026-11-28 明确：这条是纯负面，**修为六转起解除**（蛇形附魔与免费联动保留）。
    /// 判定走 GuEconomy.Rank（永久账本，跨战斗跨读档），不用本场临时状态。
    /// </summary>
    public override bool ShouldPlay(CardModel card, AutoPlayType autoPlayType)
    {
        try
        {
            if (card?.Owner?.Creature != Owner) return true;
            if (RankUnlocked()) return true;             // 六转后负面已移除
            int turn = Turn();
            if (turn % 2 != 0) return true;             // 只限制偶数回合
            var cs = CombatState;
            if (cs is null) return true;
            int played = CombatManager.Instance.History.CardPlaysStarted
                .Count(e => e.HappenedThisTurn(cs) && e.CardPlay.Player == Owner.Player);
            return played < 3;
        }
        catch { return true; }
    }

    private async Task EnchantSome(PlayerChoiceContext ctx, Player player, List<CardModel> pool, int count, string why)
    {
        if (count <= 0 || pool.Count == 0) return;
        var slither = ModelDb.Enchantment<Slither>();
        int done = 0;
        foreach (var c in pool.OrderBy(_ => Guid.NewGuid()))
        {
            if (done >= count) break;
            if (c is null) continue;
            // 2026-11-28 起支持一牌多附魔：只排除「已带蛇行」的牌，别的附魔不挡（走 GuMultiEnchant.Add）
            if (GuMultiEnchant.AlreadyHas(c, typeof(Slither))) continue;
            try
            {
                if (GuMultiEnchant.Add(c, slither, 1) is not null) done++;
            }
            catch (Exception e) { GD.PrintErr("[十绝体] 蛇形附魔失败: " + e.Message); }
        }
        if (done > 0) GD.Print("[十绝体] 太日阳莽体：" + why + " → 附魔蛇行 " + done + " 张");
        await Task.CompletedTask;
    }

    private static bool HasSlither(CardModel? card)
    {
        // 主槽 + 侧表都算（多重附魔后蛇行可能落在侧表里）
        return GuMultiEnchant.AlreadyHas(card, typeof(Slither));
    }

    private List<CardModel> Eligible(Player player)
    {
        try
        {
            var slither = ModelDb.Enchantment<Slither>();
            return Hand(player)
                .Where(c => c is not null && !GuMultiEnchant.AlreadyHas(c, typeof(Slither))
                            && slither.CanEnchantCardType(c.Type))
                .ToList();
        }
        catch { return new List<CardModel>(); }
    }

    private static List<CardModel> Hand(Player player)
    {
        try { return PileType.Hand.GetPile(player).Cards.ToList(); } catch { return new List<CardModel>(); }
    }

    private int Turn()
    {
        try { return Owner.Player?.PlayerCombatState?.TurnNumber ?? 0; } catch { return 0; }
    }

    /// <summary>修为是否已到六转（含以上）。取不到账本时按 false 处理，宁可保守保留负面。</summary>
    private static bool RankUnlocked()
    {
        try { return GuEconomy.Rank >= 6; } catch { return false; }
    }
}

/// <summary>
/// 万金妙华体·活力（设定：每打出一张牌后获得 3 点活力）。
/// 本体「活力」= VigorPower（对下一张攻击牌加算伤害），直接复用，语义正对。
/// </summary>
public sealed class GuWakinVigorPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var player = cardPlay?.Card?.Owner;
        if (player?.Creature != Owner || Owner is null || !Owner.IsAlive) return;
        try
        {
            await PowerCmd.Apply<VigorPower>(choiceContext, Owner, 3m, Owner, null, true);
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 万金妙华体活力失败: " + e.Message); }
    }
}

/// <summary>
/// 大力真武体·奇数回合群体乘伤（设定：每有一个单位存活，伤害×存活单位数）。
/// 倍率直接返回存活数（ModifyDamageMultiplicative 返回乘数）；带本体标准守卫。
/// 附加：每打出 4 张牌 → 生命上限永久 +6（体力上限按 MaxHp 口径）。
/// </summary>
public sealed class GuDaliSwarmPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    private int _plays;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (dealer != Owner || amount <= 0m) return 1m;
        if (!props.IsPoweredAttack()) return 1m;
        int turn = 0;
        try { turn = Owner.Player?.PlayerCombatState?.TurnNumber ?? 0; } catch { }
        if (turn % 2 != 1) return 1m;                 // 只奇数回合
        int alive = AliveCount();
        return alive >= 2 ? alive : 1m;               // 至少 2 个单位才有意义（含自己）
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var player = cardPlay?.Card?.Owner;
        if (player?.Creature != Owner) return;
        _plays++;
        if (_plays < 4) return;
        _plays = 0;
        try
        {
            await CreatureCmd.SetMaxHp(Owner, Owner.MaxHp + 6);
            GD.Print("[十绝体] 大力真武体：每 4 张牌 → 体力上限 +6（现 " + Owner.MaxHp + "）");
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 体力上限提升失败: " + e.Message); }
    }

    private int AliveCount()
    {
        try
        {
            var cs = CombatState;
            if (cs is null) return 1;
            return cs.Allies.Count(c => c is not null && c.IsAlive)
                 + cs.Enemies.Count(c => c is not null && c.IsAlive);
        }
        catch { return 1; }
    }
}

/// <summary>
/// 古月阴荒体·出牌叠重放（用户 2026-11-28：原设定「蛊虫冷却 -0.2 倍」改为此机制）：
/// 本场战斗每打出 4 张牌 → 为己方全部卡牌各 +1 层重放。
///
/// 三条实现依据（均查本体反编译源码核实）：
///   1) 战斗开始时 <c>Player.PopulateCombatState</c> 把整副牌 <c>CloneCard</c> 进抽牌堆，
///      改的是**战斗克隆实例**，牌组本体不受影响 → 天然只在当场生效，跨战斗不累积。
///   2) 加重放的官方写法就是 <c>card.BaseReplayCount++</c>（SoldiersStew / Transfigure /
///      HiddenGem / SwordSagePower 全部如此），且取全部卡走 <c>PlayerCombatState.AllCards</c>。
///   3) 只统计 <c>CardPlay.IsFirstInSeries</c>（PlayIndex==0）的那一次 → 重放本身不再喂计数器，
///      否则「4 张触发 → 全场多 1 次打出 → 更快触发」会指数级自我放大把回合打爆。
/// </summary>
public sealed class GuYinhuangReplayPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    private int _plays;

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var card = cardPlay?.Card;
        Player? owner = card?.Owner;
        if (card is null || owner?.Creature != Owner) return;
        if (!cardPlay.IsFirstInSeries) return;              // 重放不计入"打出 4 张"
        _plays++;
        if (_plays % 4 != 0) return;

        int hit = 0;
        try
        {
            var all = owner.PlayerCombatState?.AllCards;
            if (all is null) return;
            foreach (var c in all.ToList())
            {
                if (c is null || !ReferenceEquals(c.Owner, owner)) continue;
                try { c.BaseReplayCount++; hit++; } catch { }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[十绝体] 阴荒叠重放失败: " + e.Message);
            return;
        }
        GD.Print("[十绝体] 古月阴荒体：已打出 " + _plays + " 张 → 本场全部 " + hit + " 张牌重放 +1");
        await Task.CompletedTask;
    }
}

/// <summary>
/// 森海轮回体·每回合 2 层再生（设定：每回合获得 2 层再生）。
/// 本体 RegenPower：每回合结束回 Amount 点血并减 1 层 → 语义完全对上。
/// </summary>
public sealed class GuSenghaiRegenPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player?.Creature != Owner || Owner is null || !Owner.IsAlive) return;
        try { await PowerCmd.Apply<RegenPower>(choiceContext, Owner, 2m, Owner, null, true); }
        catch (Exception e) { GD.PrintErr("[十绝体] 森海轮回体再生失败: " + e.Message); }
    }

    /// <summary>
    /// 设定：当再生层数大于体力上限时，每次获得正面效果使所有正面效果层数翻倍（不迭代反复触发）。
    /// 本体唯一闸口是 TryModifyPowerAmountReceived（无 ShouldApply）；本钩子只改数值、
    /// 不再施加新状态，因此天然不会递归自触发（=「不迭代反复触发」）。
    /// </summary>
    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target, decimal amount, Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (amount <= 0m || target != Owner) return false;
        if (canonicalPower is null) return false;
        if (ReferenceEquals(canonicalPower, this)) return false;
        if (canonicalPower.Type != PowerType.Buff) return false;
        int regen = 0;
        try { regen = Owner.GetPower<RegenPower>()?.Amount ?? 0; } catch { }
        if (regen <= Owner.MaxHp) return false;          // 再生未超过体力上限 → 不翻倍

        modifiedAmount = amount * 2m;
        GD.Print("[十绝体] 森海轮回体：再生 " + regen + " > 体力上限 " + Owner.MaxHp
            + " → 「" + canonicalPower.GetType().Name + "」层数翻倍 " + amount + " → " + modifiedAmount);
        return true;
    }
}

/// <summary>
/// 宇宙大衍体·格挡换生命上限（设定：你获得格挡时，永久减少敌方 6 点体力上限，永久增加自己 6 点体力上限）。
/// 自己走 SetMaxHp(+6)；敌方走 LoseMaxHp（会夹当前血，符合"减上限"）。
/// 每次获得格挡只算一次（记录上一次触发回合+格挡事件数），避免一次多张牌叠爆。
/// </summary>
public sealed class GuYutianBlockPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    private bool _busy;

    public override async Task AfterBlockGained(Creature creature, decimal amount, ValueProp props, CardModel? cardSource)
    {
        if (_busy || creature != Owner || amount <= 0m) return;
        var cs = CombatState;
        if (cs is null) return;
        _busy = true;
        try
        {
            await CreatureCmd.SetMaxHp(Owner, Owner.MaxHp + 6);
            foreach (var foe in cs.Enemies)
                if (foe is not null && foe.IsAlive)
                    await CreatureCmd.LoseMaxHp(new ThrowingPlayerChoiceContext(), foe, 6m, null);
            GD.Print("[十绝体] 宇宙大衍体：获得格挡 → 自身体力上限 +6、敌方全体 -6");
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 格挡换上限失败: " + e.Message); }
        finally { _busy = false; }
        await Task.CompletedTask;
    }

    /// <summary>设定：使用攻击牌时额外获得 6 点律道道痕。</summary>
    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            var player = cardPlay?.Card?.Owner;
            if (player?.Creature != Owner) return;
            if (cardPlay.Card.Type != CardType.Attack) return;
            GuDaoHen.Add("律道", 6);
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 律道道痕失败: " + e.Message); }
        await Task.CompletedTask;
    }
}

/// <summary>
/// 逍遥智心体·抽牌与手牌上限（设定：永久每回合多抽 2 张、手牌上限 +2；
/// 修为每提升一转，再各 +2 → 按 (转数-4) 计，六转=4 张、九转=10 张，夹到 10 张上限防炸）。
/// 抽牌走 ModifyHandDraw；手牌上限走 GuHandLimit.Body（GuHandLimitPatch 读取）。
/// </summary>
public sealed class GuXiaoyaoMindPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    /// <summary>本转累计加成（2 的倍数）。</summary>
    internal static int Bonus()
    {
        int rank = Math.Clamp(GuEconomy.Rank, 1, 10);
        int stacks = rank <= 5 ? 1 : rank - 4;     // 1~5 转=1 份，六转=2 份 …… 九转=5 份
        return Math.Min(10, 2 * stacks);
    }

    public override decimal ModifyHandDraw(Player player, decimal count)
    {
        if (player?.Creature != Owner) return count;
        return count + Bonus();
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player?.Creature != Owner) return;
        GuHandLimit.Body = Bonus();
        await Task.CompletedTask;
    }
}

/// <summary>手牌上限来源汇总（抽奖 + 十绝体），由 GuHandLimitPatch 统一读取。</summary>
internal static class GuHandLimit
{
    internal static int Lottery;    // 仙元石抽奖「手牌上限+3」
    internal static int Body;       // 逍遥智心体
    internal static int Qing;        // 情（念意情第三级）回合开始全额给的手牌上限（战斗内，开战重置）
    internal static int Seer;        // R963：全量遗物（#296 等）给出的手牌上限加成，由 GuSeerAllEngine 汇总
    internal static int Total => Lottery + Body + Qing + Seer;
}
