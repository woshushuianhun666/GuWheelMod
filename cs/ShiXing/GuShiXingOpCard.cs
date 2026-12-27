#nullable enable
// 食道/星道 通用 op 卡基类（2026-12-18 R443）
//
// 为什么要有它：学习对象（工坊 3827078973）是「一个通用基类 + 每张卡一个 3 行子类」的结构，
// 卡牌数值与效果全在卡表里（ops 指令序列）。照它的做法，我们复刻 100+ 张卡才不需要写 100 个
// 各自独立的 OnPlay —— 全部走同一条执行链，出问题只查一处。
//
// 子类只声明：费用/类型/稀有度/目标 + 数值表 + 升级表 + ops 序列 + 是否消耗。
// 执行链：BeginCardPlay（增幅重置）→ 逐条 op → 星阵满阵结算 → 增幅显示同步。
//
// ⚠ 降级点（写在这里，不写在别处）：
//   ① chooseSeal（在若干星里选点亮）在 R472 接上了自建选星界面 GuSealPickPanel；
//      面板打不开 / 超时 / 叠请求时仍退回「第一颗」（绝不把战斗卡死）；
//   ② pierce（无视格挡）按普通伤害打（本体没有公开的"穿透"入口）；
//   ③ exhaust 只加卡牌关键词，不额外动作。
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using GuShiXing;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>食道/星道卡的公共基类：数值 + 升级 + ops 序列全由子类传进来。</summary>
public abstract class GuShiXingOpCard : CardModel
{
    private readonly (string Key, int Value)[] _vars;
    private readonly (string Key, int Value)[] _ups;
    private readonly string[][] _ops;
    private readonly bool _exhaust;
    private readonly bool _retain;

    /// <summary>本牌开始执行前的「已完成阵数」，用于判定「本牌引发星阵」。</summary>
    private int _arrayStart;
    /// <summary>本牌是否击杀过目标（ifkill 用）。</summary>
    private bool _killed;

    /// <summary>本牌这一张牌引发的阵数。</summary>
    private int ArrayDelta => GuShiXingBridge.Array.Arrays - _arrayStart;

    protected GuShiXingOpCard(int cost, CardType type, CardRarity rarity, TargetType target,
        (string Key, int Value)[] vars, (string Key, int Value)[] ups,
        string[][] ops, bool exhaust = false, bool retain = false)
        : base(cost, type, rarity, target)
    {
        _vars = vars ?? Array.Empty<(string, int)>();
        _ups = ups ?? Array.Empty<(string, int)>();
        _ops = ops ?? Array.Empty<string[]>();
        _exhaust = exhaust;
        _retain = retain;
    }

    protected override IEnumerable<DynamicVar> CanonicalVars
    {
        get
        {
            foreach (var kv in _vars)
            {
                if (kv.Key == "Damage") yield return new DamageVar(kv.Value, ValueProp.Move);
                else if (kv.Key == "Block") yield return new BlockVar("Block", kv.Value, ValueProp.Unpowered);
                else yield return new DynamicVar(kv.Key, kv.Value);
            }
        }
    }

    public override IEnumerable<CardKeyword> CanonicalKeywords
    {
        get
        {
            // 枚举成员已反编译核实（CardKeyword: None/Exhaust/Ethereal/Innate/Unplayable/Retain/Sly/Eternal）
            if (_exhaust) yield return CardKeyword.Exhaust;
            if (_retain) yield return CardKeyword.Retain;
        }
    }

    protected override void OnUpgrade()
    {
        foreach (var kv in _ups)
        {
            int baseValue = 0;
            foreach (var b in _vars) if (b.Key == kv.Key) baseValue = b.Value;
            int delta = kv.Value - baseValue;
            if (delta == 0) continue;
            if (DynamicVars.ContainsKey(kv.Key)) DynamicVars[kv.Key].UpgradeValueBy(delta);
        }
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature me = Owner == null ? null : Owner.Creature;
        if (me == null || me.IsDead) return;
        Creature target = play.Target ?? CurrentTarget;

        GuShiXingBridge.BeginCardPlay();
        int completed = 0;
        try { completed = await ExecOpsAsync(ctx, me, target); }
        catch (Exception e) { GD.PrintErr("[食星·卡] " + Id + " 执行异常：" + e.GetType().Name + " " + e.Message); }

        await GuShiXingResolveSink.ResolvePendingAsync(ctx, me, this, target, completed);
        await GuShiXingBridge.SyncAsync(ctx, me, this);
    }

    // ── ops 执行 ──

    private async Task<int> ExecOpsAsync(PlayerChoiceContext ctx, Creature me, Creature target)
    {
        int completed = 0;
        _arrayStart = GuShiXingBridge.Array.Arrays;
        _killed = false;

        foreach (string[] op in _ops)
        {
            if (op == null || op.Length == 0) continue;
            string verb = op[0].ToLowerInvariant();

            switch (verb)
            {
                case "hit":
                case "pierce":
                {
                    int dmg = Boosted(Arg(op, 1));
                    int hits = Math.Max(1, Arg(op, 2) > 0 ? Arg(op, 2) : 1);
                    if (target != null && !target.IsDead && dmg > 0)
                    {
                        await DamageCmd.Attack((decimal)dmg)
                            .FromCard(this, null)
                            .Targeting(target)
                            .WithHitFx("vfx/vfx_attack_slash", null, null)
                            .WithHitCount(hits)
                            .Execute(ctx);
                        if (IsDeadNow(target)) _killed = true;
                    }
                    break;
                }

                case "allhit":
                {
                    int dmg = Boosted(Arg(op, 1));
                    int hits = Math.Max(1, Arg(op, 2) > 0 ? Arg(op, 2) : 1);
                    if (dmg > 0)
                    {
                        IEnumerable<Creature> foes = me.CombatState == null
                            ? (IEnumerable<Creature>)Array.Empty<Creature>()
                            : me.CombatState.GetOpponentsOf(me);
                        foreach (Creature foe in foes)
                        {
                            if (foe == null || foe.IsDead) continue;
                            await DamageCmd.Attack((decimal)dmg)
                                .FromCard(this, null)
                                .Targeting(foe)
                                .WithHitFx("vfx/vfx_attack_slash", null, null)
                                .WithHitCount(hits)
                                .Execute(ctx);
                        }
                    }
                    break;
                }

                case "block":
                {
                    int block = Boosted(Arg(op, 1));
                    if (block > 0) await CreatureCmd.GainBlock(me, (decimal)block, ValueProp.Move, null);
                    break;
                }

                case "draw":
                {
                    int n = Arg(op, 1);
                    if (n > 0 && Owner != null) await CardPileCmd.Draw(ctx, (decimal)n, Owner);
                    break;
                }

                case "energy":
                {
                    int n = Arg(op, 1);
                    if (n != 0 && Owner != null && Owner.PlayerCombatState != null)
                        Owner.PlayerCombatState.GainEnergy(n);
                    break;
                }

                case "seal":
                    completed += AddSeal(op.Length > 1 ? op[1] : "Comet", Math.Max(1, Arg(op, 2) > 0 ? Arg(op, 2) : 1));
                    break;

                case "chooseseal":
                {
                    // R472：选星界面（GuSealPickPanel）——候选 > 1 时由玩家点，单个候选不弹窗
                    int n = Math.Max(1, Arg(op, 2) > 0 ? Arg(op, 2) : 1);
                    SealKind k = await PickSealAsync(op.Length > 1 ? op[1] : "Comet", "点亮哪一颗星？");
                    completed += AddSealKind(k, n);
                    break;
                }

                case "enhanceseal":
                {
                    int pct = Arg(op, 1);
                    if (pct != 0) GuShiXingBridge.Array.EnhanceNext(pct);
                    break;
                }

                case "slots":
                    GuShiXingBridge.Array.AddSlots(Arg(op, 1));
                    break;

                case "exhaust":
                    break;   // 关键词已在构造时加

                case "boost":
                {
                    int n = Arg(op, 1);
                    if (n != 0) GuShiXingBridge.AddBoost(n);
                    break;
                }

                case "eat":
                {
                    int max = Math.Max(1, Arg(op, 1) > 0 ? Arg(op, 1) : 1);
                    bool attackOnly = op.Length > 2 && op[2].ToLowerInvariant() == "attack";
                    await EatHandAsync(ctx, max, attackOnly);
                    break;
                }

                case "make":
                case "food":
                {
                    string key = op.Length > 1 ? op[1] : "香草";
                    int count = Math.Max(1, Arg(op, 2) > 0 ? Arg(op, 2) : 1);
                    int made = await MakeFoodAsync(ctx, key, count);
                    if (made <= 0)
                    {
                        int each = NutritionOf(key);
                        GuShiXingBridge.AddBoost(each * count);
                        GD.Print($"[食道] 造饵 {key}×{count} 未能生成实体牌 → 折算增幅 {each * count}");
                    }
                    break;
                }

                // ── 星卜（R461）：「卜中 = 下次抽到自动打出」 ──
                case "fortunepeek":       // 看顶 N 挑 M（占卜 UI，照 Yjcm 观星）[block B] [draw D]
                {
                    int peek = Math.Max(1, Arg(op, 1));
                    int pick = Arg(op, 2);
                    await GuFortune.PeekMarkTop(ctx, Owner, peek, pick <= 0 ? peek : pick,
                        Tok(op, "block"), Tok(op, "draw"));
                    break;
                }

                case "replaynext":        // 下一次因卜打出的牌额外重放 N 次
                    GuFortune.PendingReplay += Math.Max(1, Arg(op, 1));
                    GD.Print($"[星卜] 下一次卜中出牌额外重放 {Arg(op, 1)}");
                    break;

                case "fortturn":          // 每回合开始卜顶 2 + 抽 1（诚晶蛊）
                    await ApplyFortunePowerAsync<GuFortuneTurnPower>(ctx, 1);
                    break;

                case "fortboost":         // 因卜打出的牌伤害/格挡 +50%（宠儿蛊）
                    await ApplyFortunePowerAsync<GuFortuneBoostPower>(ctx, 1);
                    break;

                case "autoseal":          // 仅因卜自动打出时点亮："别名" N
                {
                    if (!GuFortune.InAutoPlay) break;
                    completed += AddSeal(op.Length > 1 ? op[1] : "Comet",
                        Math.Max(1, Arg(op, 2) > 0 ? Arg(op, 2) : 1));
                    break;
                }

                case "arraydraw":         // 本场星阵已结算过 ⇒ 再抽 N（"引发星阵"的近似）
                {
                    int n = Math.Max(1, Arg(op, 1));
                    int arrays = 0;
                    try { arrays = GuShiXingBridge.Array.Arrays; } catch { }
                    if (arrays > 0 && Owner != null)
                    {
                        await CardPileCmd.Draw(ctx, (decimal)n, Owner);
                        GD.Print($"[星卜] 引发星阵：抽 {n}");
                    }
                    break;
                }

                case "fortunepeekx":      // X 费卜顶：看顶 X 挑 X + 抽 X（X = 实际花费能量）
                {
                    int x = 1;
                    try { int r = ResolveEnergyXValue(); if (r > 0) x = r; } catch { }
                    await GuFortune.PeekMarkTop(ctx, Owner, x, x);
                    if (Owner != null) await CardPileCmd.Draw(ctx, (decimal)x, Owner);
                    GD.Print($"[星卜] X 费卜顶：看顶 {x} 挑 {x} + 抽 {x}");
                    break;
                }

                case "fortunetop":        // 卜顶 N [block B] [draw D]
                {
                    int n = Math.Max(1, Arg(op, 1));
                    int blk = Tok(op, "block");
                    int drw = Tok(op, "draw");
                    GuFortune.MarkTop(Owner, n, blk, drw);
                    break;
                }

                case "fortunehand":       // 卜手牌 N 张并置顶
                {
                    int n = Math.Max(1, Arg(op, 1));
                    await GuFortune.MarkHandToTop(Owner, n, Tok(op, "block"), Tok(op, "draw"));
                    break;
                }

                case "fortunediscard":    // 卜弃牌堆顶 N 张并置顶
                {
                    int n = Math.Max(1, Arg(op, 1));
                    await GuFortune.MarkDiscardToTop(Owner, n, Tok(op, "block"), Tok(op, "draw"));
                    break;
                }

                case "fortuneall":        // 卜弃牌堆全部攻/技/能并洗回
                    await GuFortune.MarkWholeDiscard(Owner);
                    break;

                case "fortuneself":       // 给自己打标记（打出后卜本牌）
                    GuFortune.AddMark(this);
                    break;

                case "pullattack":        // 取抽牌堆第一张攻击牌 → 卜 → 置顶（无选牌 UI）
                {
                    try
                    {
                        var pile = Owner == null ? null : PileType.Draw.GetPile(Owner);
                        CardModel pick = pile?.Cards?.FirstOrDefault(c => c != null && c.Type == CardType.Attack);
                        if (pick != null)
                        {
                            GuFortune.AddMark(pick);
                            await CardPileCmd.Add(pick, PileType.Draw, CardPilePosition.Top, null, false);
                            GD.Print("[星卜] 取攻击牌卜并置顶：" + (pick.Id?.Entry ?? "?"));
                        }
                    }
                    catch (Exception e) { GD.PrintErr("[星卜] 取攻击牌失败: " + e.Message); }
                    break;
                }

                case "autohit":           // 仅在本牌「因卜自动打出」时追加伤害：D 段 H
                case "onlyauto":
                {
                    if (!GuFortune.InAutoPlay) break;
                    int dmgA = Boosted(Arg(op, 1));
                    int hitsA = Math.Max(1, Arg(op, 2) > 0 ? Arg(op, 2) : 1);
                    if (target != null && !target.IsDead && dmgA > 0)
                    {
                        await DamageCmd.Attack((decimal)dmgA)
                            .FromCard(this, null)
                            .Targeting(target)
                            .WithHitFx("vfx/vfx_attack_slash", null, null)
                            .WithHitCount(hitsA)
                            .Execute(ctx);
                    }
                    break;
                }

                case "autobonus":         // 本场每因卜自动打出 1 张，额外 M 点伤害
                {
                    int per = Math.Max(0, Arg(op, 1));
                    int extra = per * GuFortune.AutoPlayed;
                    if (target != null && !target.IsDead && extra > 0)
                    {
                        await DamageCmd.Attack((decimal)extra)
                            .FromCard(this, null)
                            .Targeting(target)
                            .WithHitFx("vfx/vfx_attack_slash", null, null)
                            .WithHitCount(1)
                            .Execute(ctx);
                    }
                    break;
                }

                case "discard":           // 弃自己 N 张手牌
                {
                    int n = Math.Max(1, Arg(op, 1));
                    try
                    {
                        var hand = Owner == null ? null : PileType.Hand.GetPile(Owner);
                        var list = hand?.Cards?.ToList();
                        int done = 0;
                        if (list != null)
                        {
                            foreach (CardModel c in list)
                            {
                                if (done >= n) break;
                                await CardCmd.Discard(ctx, c);
                                done++;
                            }
                        }
                    }
                    catch (Exception e) { GD.PrintErr("[星卜] 弃牌失败: " + e.Message); }
                    break;
                }

                case "copytop":           // 复制抽牌堆顶 N 张入手（消耗）
                {
                    int n = Math.Max(1, Arg(op, 1));
                    try
                    {
                        var pile = Owner == null ? null : PileType.Draw.GetPile(Owner);
                        var src = pile?.Cards?.ToList();
                        int done = 0;
                        if (src != null && Owner.RunState != null)
                        {
                            for (int i = 0; i < src.Count && done < n; i++)
                            {
                                CardModel proto = src[i];
                                CardModel copy = Owner.RunState.CreateCard(proto, Owner);
                                if (copy == null) continue;
                                await CardPileCmd.AddGeneratedCardToCombat(copy, PileType.Hand, Owner, CardPilePosition.Bottom);
                                done++;
                            }
                        }
                        if (done > 0) GD.Print($"[星卜] 复制抽牌堆顶 {done} 张入手");
                    }
                    catch (Exception e) { GD.PrintErr("[星卜] 复制失败: " + e.Message); }
                    break;
                }

                // ── §5 通用组 / §6 补牌（R473） ──

                case "costdown":          // 选一张手牌，本回合费用 -N：("costdown","N")
                {
                    CardModel pick = await PickOneHandAsync(ctx);
                    if (pick == null) break;
                    int n = Math.Max(1, Arg(op, 1));
                    int cur = 0;
                    try { cur = (int)pick.EnergyCost.GetResolved(); } catch { try { cur = pick.EnergyCost.CostsX ? 0 : 1; } catch { } }
                    try
                    {
                        pick.EnergyCost.SetThisTurnOrUntilPlayed(Math.Max(0, cur - n));
                        GD.Print($"[通用] 「{pick.Id?.Entry}」本回合费用 {cur} → {Math.Max(0, cur - n)}");
                    }
                    catch (Exception e) { GD.PrintErr("[通用] 减费失败: " + e.Message); }
                    break;
                }

                case "freehand":          // 本回合手中所有牌费用变 0（揭面蛊）
                {
                    try
                    {
                        var hand = Owner == null ? null : PileType.Hand.GetPile(Owner)?.Cards;
                        int k = 0;
                        if (hand != null) foreach (CardModel c in hand) { if (c == null) continue; c.SetToFreeThisTurn(); k++; }
                        GD.Print($"[通用] 本回合 {k} 张手牌费用变 0");
                    }
                    catch (Exception e) { GD.PrintErr("[通用] 全免费失败: " + e.Message); }
                    break;
                }

                case "consumejinx":       // 可消耗一张手牌里的诅咒/状态；没消耗则抽 N（园艺蛊）
                {
                    CardModel pick = await PickOneHandAsync(ctx, c => c.Type == CardType.Curse || c.Type == CardType.Status);
                    if (pick != null)
                    {
                        try
                        {
                            await CardPileCmd.Add(pick, PileType.Exhaust, CardPilePosition.Bottom, null, false);
                            GD.Print("[通用] 园艺：已消耗 1 张诅咒/状态");
                        }
                        catch (Exception e) { GD.PrintErr("[通用] 消耗失败: " + e.Message); }
                    }
                    else
                    {
                        int n = Arg(op, 1);
                        if (n > 0 && Owner != null) await CardPileCmd.Draw(ctx, (decimal)n, Owner);
                    }
                    break;
                }

                case "copyplay":          // 复制一张手牌，0 费并立刻免费打出一次（并肩蛊）
                {
                    CardModel pick = await PickOneHandAsync(ctx);
                    if (pick == null || Owner == null || Owner.RunState == null) break;
                    try
                    {
                        CardModel copy = Owner.RunState.CreateCard(pick, Owner);
                        if (copy == null) break;
                        copy.SetToFreeThisCombat();
                        await CardPileCmd.AddGeneratedCardToCombat(copy, PileType.Hand, Owner, CardPilePosition.Bottom);
                        await CardCmd.AutoPlay(ctx, copy, target, AutoPlayType.Default, false, false);
                        GD.Print("[通用] 并肩：复制并免费打出 1 次「" + (pick.Id?.Entry ?? "?") + "」");
                    }
                    catch (Exception e) { GD.PrintErr("[通用] 复制打出失败: " + e.Message); }
                    break;
                }

                case "eatsplash":         // 吃 1 张手牌，按其增幅 ×N 打全体并得等量格挡（聚光蛊）
                {
                    CardModel pick = await PickOneHandAsync(ctx);
                    if (pick == null) break;
                    try
                    {
                        int supply = SupplyOf(pick) * Math.Max(1, Arg(op, 1));
                        await CardPileCmd.Add(pick, PileType.Exhaust, CardPilePosition.Bottom, null, false);
                        if (supply > 0)
                        {
                            var foes = me.CombatState == null ? (IEnumerable<Creature>)Array.Empty<Creature>() : me.CombatState.GetOpponentsOf(me);
                            foreach (Creature foe in foes)
                            {
                                if (foe == null || foe.IsDead) continue;
                                await DamageCmd.Attack((decimal)supply).FromCard(this, null).Targeting(foe)
                                    .WithHitFx("vfx/vfx_attack_slash", null, null).Execute(ctx);
                            }
                            await CreatureCmd.GainBlock(me, (decimal)supply, ValueProp.Move, null);
                        }
                        GD.Print($"[通用] 聚光：吃 1 张 → 全体 {supply} 伤 + {supply} 挡");
                    }
                    catch (Exception e) { GD.PrintErr("[通用] 聚光失败: " + e.Message); }
                    break;
                }

                case "stealall":          // 夺目标全部格挡再打 N 伤；目标本来无挡则打 2 段（伪造蛊）
                {
                    int blk = 0;
                    try { if (target != null && !target.IsDead) blk = (int)target.Block; } catch { }
                    int dmg = Boosted(Arg(op, 1));
                    if (dmg <= 0 || target == null) break;
                    if (blk > 0)
                    {
                        try
                        {
                            await CreatureCmd.LoseBlock(ctx, target, (decimal)blk, me);
                            await CreatureCmd.GainBlock(me, (decimal)blk, ValueProp.Move, null);
                        }
                        catch (Exception e) { GD.PrintErr("[通用] 夺挡失败: " + e.Message); }
                        await DamageCmd.Attack((decimal)dmg).FromCard(this, null).Targeting(target)
                            .WithHitFx("vfx/vfx_attack_slash", null, null).Execute(ctx);
                    }
                    else
                    {
                        await DamageCmd.Attack((decimal)dmg).FromCard(this, null).Targeting(target)
                            .WithHitFx("vfx/vfx_attack_slash", null, null).WithHitCount(2).Execute(ctx);
                    }
                    break;
                }

                case "flusharray":        // 现有繁星立刻结算一次（不管满没满）（星陨蛊）
                {
                    int flushed = GuShiXingBridge.Array.Flush();
                    completed += flushed;
                    if (flushed > 0) GD.Print("[星阵] 星陨：现有繁星立即结算");
                    break;
                }

                case "eatall":            // 吃光手牌，每张供给 ×N（饕餮蛊）
                {
                    int mult = Math.Max(1, Arg(op, 1));
                    await EatHandAsync(ctx, int.MaxValue, false, mult);
                    break;
                }

                case "takeback":          // 从消耗堆取回 N 张入手并给保留（同炉蛊 / 莲香蛊）
                {
                    int want = Math.Max(1, Arg(op, 1));
                    if (Owner == null) break;
                    try
                    {
                        var pile = PileType.Exhaust.GetPile(Owner);
                        if (pile?.Cards == null || pile.Cards.Count == 0) { GD.Print("[通用] 消耗堆是空的"); break; }
                        var prefs = new MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs(
                            new MegaCrit.Sts2.Core.Localization.LocString("cards", "GU_XING_SELECT_PROMPT"), 0, want)
                        { Cancelable = true };
                        var got = await CardSelectCmd.FromCombatPile(ctx, pile, Owner, prefs);
                        if (got == null) break;
                        int k = 0;
                        foreach (CardModel c in got.ToList())
                        {
                            if (c == null || k >= want) continue;
                            await CardPileCmd.Add(c, PileType.Hand, CardPilePosition.Bottom, null, false);
                            try { c.GiveSingleTurnRetain(); } catch { }
                            k++;
                        }
                        if (k > 0) GD.Print($"[通用] 从消耗堆取回 {k} 张（给保留）");
                    }
                    catch (Exception e) { GD.PrintErr("[通用] 取回失败: " + e.Message); }
                    break;
                }

                // ── §5 剩余 5 张（R480）：护后 / 脱稿 / 不孤 / 珍藏 / 名帖 ──

                case "huhou":             // 施加「每次出牌得 N 挡，回合末移除」：("huhou","3")
                {
                    await ApplyFortunePowerAsync<GuShiHuHouPower>(ctx, Math.Max(1, Arg(op, 1)));
                    break;
                }

                case "tuogao":            // 施加「每回合首次手动/自动出牌各得 1 能量」
                {
                    await ApplyFortunePowerAsync<GuShiTuoGaoPower>(ctx, 1);
                    break;
                }

                case "bugu":              // 施加「每次自动打出得 N 能量」：("bugu","1")
                {
                    await ApplyFortunePowerAsync<GuShiBuGuPower>(ctx, Math.Max(1, Arg(op, 1)));
                    break;
                }

                case "zencang":           // 选 1 张手牌珍藏：每回合开始回手（0 费+保留），每次打出抽 1
                {
                    CardModel pick2 = await PickOneHandAsync(ctx, c => c != null && c != this);
                    if (pick2 == null || Owner?.Creature == null) break;
                    try
                    {
                        GuShiZhenCangBook.Set(Owner.Creature, pick2.Id?.ToString());
                        await ApplyFortunePowerAsync<GuShiZhenCangPower>(ctx, 1);
                        GD.Print($"[珍藏] 已珍藏「{pick2.Id?.Entry}」");
                    }
                    catch (Exception e) { GD.PrintErr("[珍藏] 设置失败: " + e.Message); }
                    break;
                }

                case "mingtie":           // 名帖蛊：N 伤；击杀则抽 3 + 1 能量，否则给一张「名帖·回响」
                {
                    int dmg = Boosted(Arg(op, 1));
                    if (target == null || Owner == null) break;
                    bool killed = false;
                    try
                    {
                        if (dmg > 0)
                        {
                            await DamageCmd.Attack((decimal)dmg).FromCard(this, null).Targeting(target)
                                .WithHitFx("vfx/vfx_attack_slash", null, null).Execute(ctx);
                            killed = target.IsDead || target.CurrentHp <= 0m;
                        }
                    }
                    catch (Exception e) { GD.PrintErr("[名帖] 伤害失败: " + e.Message); }

                    if (killed)
                    {
                        try
                        {
                            await CardPileCmd.Draw(ctx, 3m, Owner);
                            await PlayerCmd.GainEnergy(1m, Owner);
                            GD.Print("[名帖] 目标已死 → 抽 3 + 1 能量");
                        }
                        catch (Exception e) { GD.PrintErr("[名帖] 击杀补偿失败: " + e.Message); }
                    }
                    else
                    {
                        try
                        {
                            CardModel echo = Owner.RunState.CreateCard<GuShiMingTieEchoCard>(Owner);
                            if (echo != null)
                                await CardPileCmd.AddGeneratedCardToCombat(echo, PileType.Hand, Owner, CardPilePosition.Bottom);
                            GD.Print("[名帖] 目标存活 → 生成「名帖·回响」（0 费·保留·消耗·16 伤）");
                        }
                        catch (Exception e) { GD.PrintErr("[名帖] 生成回响失败: " + e.Message); }
                    }
                    break;
                }

                case "cleanse":           // 解除自身全部减益（莲香蛊）
                {
                    try
                    {
                        int k = 0;
                        var list = me.Powers == null ? null : me.Powers.Where(p => p != null && p.Type == PowerType.Debuff).ToList();
                        if (list != null) foreach (PowerModel p in list) { try { await PowerCmd.Remove(p); k++; } catch { } }
                        GD.Print($"[通用] 解除 {k} 个减益");
                    }
                    catch (Exception e) { GD.PrintErr("[通用] 解减益失败: " + e.Message); }
                    break;
                }

                case "pickdraw":          // 从抽牌堆选 N 张入手并给保留（别室蛊）
                {
                    int want = Math.Max(1, Arg(op, 1));
                    if (Owner == null) break;
                    try
                    {
                        var pile = PileType.Draw.GetPile(Owner);
                        if (pile?.Cards == null || pile.Cards.Count == 0) break;
                        var prefs = new MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs(
                            new MegaCrit.Sts2.Core.Localization.LocString("cards", "GU_XING_SELECT_PROMPT"), 0, want)
                        { Cancelable = true };
                        var got = await CardSelectCmd.FromCombatPile(ctx, pile, Owner, prefs);
                        if (got == null) break;
                        int k = 0;
                        foreach (CardModel c in got.ToList())
                        {
                            if (c == null || k >= want) continue;
                            await CardPileCmd.Add(c, PileType.Hand, CardPilePosition.Bottom, null, false);
                            try { c.GiveSingleTurnRetain(); } catch { }
                            k++;
                        }
                        if (k > 0) GD.Print($"[通用] 从抽牌堆取 {k} 张（给保留）");
                    }
                    catch (Exception e) { GD.PrintErr("[通用] 取抽牌堆失败: " + e.Message); }
                    break;
                }

                case "swap":              // 手牌 1 张与弃牌堆 1 张互换，换入给 0 费 + 保留（掉包蛊）
                {
                    if (Owner == null) break;
                    CardModel outgoing = await PickOneHandAsync(ctx);
                    if (outgoing == null) break;
                    try
                    {
                        var dp = PileType.Discard.GetPile(Owner);
                        if (dp?.Cards == null || dp.Cards.Count == 0) break;
                        var prefs = new MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs(
                            new MegaCrit.Sts2.Core.Localization.LocString("cards", "GU_XING_SELECT_PROMPT"), 0, 1)
                        { Cancelable = true };
                        var got = await CardSelectCmd.FromCombatPile(ctx, dp, Owner, prefs);
                        CardModel incoming = got == null ? null : got.FirstOrDefault();
                        if (incoming == null) break;
                        await CardPileCmd.Add(outgoing, PileType.Discard, CardPilePosition.Bottom, null, false);
                        await CardPileCmd.Add(incoming, PileType.Hand, CardPilePosition.Bottom, null, false);
                        try { incoming.SetToFreeThisCombat(); incoming.GiveSingleTurnRetain(); } catch { }
                        GD.Print("[通用] 掉包：手牌 ↔ 弃牌互换 1 张（换入 0 费 + 保留）");
                    }
                    catch (Exception e) { GD.PrintErr("[通用] 掉包失败: " + e.Message); }
                    break;
                }

                case "copydiscard":       // 复制弃牌堆 1 张：0 费 + 消耗（旧影蛊）
                {
                    if (Owner == null || Owner.RunState == null) break;
                    try
                    {
                        var dp = PileType.Discard.GetPile(Owner);
                        if (dp?.Cards == null || dp.Cards.Count == 0) break;
                        var prefs = new MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs(
                            new MegaCrit.Sts2.Core.Localization.LocString("cards", "GU_XING_SELECT_PROMPT"), 0, 1)
                        { Cancelable = true };
                        var got = await CardSelectCmd.FromCombatPile(ctx, dp, Owner, prefs);
                        CardModel src = got == null ? null : got.FirstOrDefault();
                        if (src == null) break;
                        CardModel copy = Owner.RunState.CreateCard(src, Owner);
                        if (copy == null) break;
                        copy.SetToFreeThisCombat();
                        try { copy.AddKeyword(CardKeyword.Exhaust); } catch { }
                        await CardPileCmd.AddGeneratedCardToCombat(copy, PileType.Hand, Owner, CardPilePosition.Bottom);
                        GD.Print("[通用] 旧影：复制弃牌堆 1 张（0 费 + 消耗）");
                    }
                    catch (Exception e) { GD.PrintErr("[通用] 复制弃牌失败: " + e.Message); }
                    break;
                }

                case "power":             // 施加星阵常驻能力（道痕·衍生·7~11）：("power","EatAurora"|"FortuneSeal"|"Sleepless"|"Galaxy"|"Endless", N)
                {
                    string key = (op.Length > 1 ? op[1] : "Sleepless").ToLowerInvariant();
                    int amt = Math.Max(1, Arg(op, 2) > 0 ? Arg(op, 2) : 1);
                    switch (key)
                    {
                        case "eataurora": await ApplyFortunePowerAsync<GuEatAuroraPower>(ctx, amt); break;
                        case "fortuneseal": await ApplyFortunePowerAsync<GuFortuneSealPower>(ctx, amt); break;
                        case "sleepless": await ApplyFortunePowerAsync<GuSleeplessPower>(ctx, amt); break;
                        case "galaxy": await ApplyFortunePowerAsync<GuGalaxyPower>(ctx, amt); break;
                        case "endless": await ApplyFortunePowerAsync<GuEndlessPower>(ctx, amt); break;
                        default: GD.PrintErr("[星阵] 未知能力：" + key); break;
                    }
                    break;
                }

                case "fortdraw":          // 施加「每卜抽牌」能力                    await ApplyFortunePowerAsync<GuFortuneDrawPower>(ctx, Math.Max(1, Arg(op, 1)));
                    break;

                case "fortblock":         // 施加「每卜格挡」能力
                    await ApplyFortunePowerAsync<GuFortuneBlockPower>(ctx, Math.Max(1, Arg(op, 1)));
                    break;

                // ── 星阵组补牌（R472）：prism 击杀 / 引发重复 / 吃挡 / 选牌置顶 / 重演 / 偷星 / X 费 ──

                case "ifarray":           // 本牌引发星阵时才执行：("ifarray","repeat","Damage","Hits") / ("ifarray","return")
                {
                    if (ArrayDelta <= 0) break;
                    string mode = op.Length > 1 ? op[1].ToLowerInvariant() : "return";
                    if (mode == "repeat")
                    {
                        int dmg = Boosted(Arg(op, 2));
                        int hits = Math.Max(1, Arg(op, 3) > 0 ? Arg(op, 3) : 1);
                        if (target != null && !target.IsDead && dmg > 0)
                            await DamageCmd.Attack((decimal)dmg).FromCard(this, null).Targeting(target)
                                .WithHitFx("vfx/vfx_attack_slash", null, null).WithHitCount(hits).Execute(ctx);
                    }
                    else if (mode == "return")
                    {
                        try { await CardPileCmd.Add(this, PileType.Hand, CardPilePosition.Bottom, null, false); }
                        catch (Exception e) { GD.PrintErr("[星阵] 本牌回手失败: " + e.Message); }
                    }
                    break;
                }

                case "ifkill":            // 本牌击杀过目标才执行：("ifkill","seal","Comet","1")
                {
                    if (!_killed) break;
                    string sub = op.Length > 1 ? op[1].ToLowerInvariant() : "seal";
                    if (sub == "seal")
                    {
                        int n = Math.Max(1, Arg(op, 3) > 0 ? Arg(op, 3) : 1);
                        completed += AddSeal(op.Length > 2 ? op[2] : "Comet", n);
                    }
                    else if (sub == "hit")
                    {
                        int dmg = Boosted(Arg(op, 2));
                        int hits = Math.Max(1, Arg(op, 3) > 0 ? Arg(op, 3) : 1);
                        if (target != null && !target.IsDead && dmg > 0)
                            await DamageCmd.Attack((decimal)dmg).FromCard(this, null).Targeting(target)
                                .WithHitFx("vfx/vfx_attack_slash", null, null).WithHitCount(hits).Execute(ctx);
                    }
                    break;
                }

                case "stealblock":        // 得目标当前格挡等量格挡；目标没格挡则抽 N（蚀月蛊）
                {
                    int blk = 0;
                    try { if (target != null && !target.IsDead) blk = (int)target.Block; } catch { }
                    if (blk > 0)
                    {
                        await CreatureCmd.GainBlock(me, (decimal)blk, ValueProp.Move, null);
                        GD.Print($"[星阵] 蚀月：取走目标格挡 {blk}");
                    }
                    else
                    {
                        int n = Arg(op, 1);
                        if (n > 0 && Owner != null) await CardPileCmd.Draw(ctx, (decimal)n, Owner);
                    }
                    break;
                }

                case "pickhand":          // 选一张手牌：("pickhand","top") 卜并置顶 / ("pickhand","replay","Times") 本回合多打 Times 次
                {
                    if (Owner == null) break;
                    List<CardModel> chosen = null;
                    try
                    {
                        var prefs = new MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs(
                            new MegaCrit.Sts2.Core.Localization.LocString("cards", "GU_XING_SELECT_PROMPT"), 0, 1)
                        { Cancelable = true };
                        var got = await CardSelectCmd.FromHand(ctx, Owner, prefs, null, this);
                        if (got != null) chosen = got.ToList();
                    }
                    catch (Exception e) { GD.PrintErr("[星阵] 选手牌失败: " + e.Message); }
                    if (chosen == null || chosen.Count == 0) break;
                    CardModel pick = chosen[0];
                    string mode = op.Length > 1 ? op[1].ToLowerInvariant() : "top";
                    if (mode == "replay")
                    {
                        int times = Math.Max(1, Arg(op, 2));
                        try { pick.ExtraReplayThisTurn += times; } catch (Exception e) {
                            // 属性不可写时的兜底：用基类可写层
                            try { pick.BaseReplayCount += times; } catch { GD.PrintErr("[星阵] 重放写入失败: " + e.Message); }
                        }
                        GD.Print($"[星阵] 「{pick.Id?.Entry}」本回合额外重放 {times} 次");
                    }
                    else
                    {
                        GuFortune.AddMark(pick, 0, 0);
                        try { await CardPileCmd.Add(pick, PileType.Draw, CardPilePosition.Top, null, false); }
                        catch (Exception e) { GD.PrintErr("[星阵] 置顶失败: " + e.Message); }
                    }
                    break;
                }

                case "topdiscard":        // 把最近打出的一张（弃牌堆顶）卜中并置顶（寄辰蛊）
                {
                    try
                    {
                        var pile = Owner == null ? null : PileType.Discard.GetPile(Owner);
                        var cards = pile?.Cards;
                        if (cards == null || cards.Count == 0) break;
                        CardModel c = cards[cards.Count - 1];
                        if (c == null) break;
                        GuFortune.AddMark(c, 0, 0);
                        await CardPileCmd.Add(c, PileType.Draw, CardPilePosition.Top, null, false);
                        GD.Print("[星阵] 寄辰：最近打出的一张已卜中置顶");
                    }
                    catch (Exception e) { GD.PrintErr("[星阵] 寄辰置顶失败: " + e.Message); }
                    break;
                }

                case "replayarray":       // 重演上一阵；没完成过阵则依次点亮给定三种
                {
                    var last = GuShiXingBridge.Array.LastArray;
                    if (last != null && last.Count > 0)
                    {
                        var copy = last.ToList();
                        foreach (var s in copy) completed += GuShiXingBridge.Array.Add(s.Clone());
                        GD.Print($"[星阵] 重演上一阵 {copy.Count} 枚");
                    }
                    else
                    {
                        int n = Math.Max(1, Arg(op, 4) > 0 ? Arg(op, 4) : 1);
                        for (int i = 1; i <= 3 && i < op.Length; i++)
                            completed += AddSeal(op[i], n);
                    }
                    break;
                }

                case "pocket":            // 偷星：选一种星（原「造口袋星星」，本轮降级为直接点亮）
                {
                    int n = Math.Max(1, Arg(op, 2) > 0 ? Arg(op, 2) : 1);
                    SealKind k = await GuSealPickPanel.RequestAsync(SealNames.EvolutionOrder, "偷走哪一颗星？", n)
                        ?? SealKind.Comet;
                    completed += AddSealKind(k, n);
                    break;
                }

                case "sealx":             // X 枚同类星：(X = 实际花费能量)
                {
                    int x = 1;
                    try { int r = ResolveEnergyXValue(); if (r > 0) x = r; } catch { }
                    SealKind k = await PickSealAsync(op.Length > 1 ? op[1] : "Comet", "点亮哪一颗星？");
                    completed += AddSealKind(k, x);
                    GD.Print($"[星阵] X 费点亮 {SealNames.Title(k)} ×{x}");
                    break;
                }

                case "blockx":            // 得 每点 X 的格挡：("blockx","Block")
                {
                    int x = 1;
                    try { int r = ResolveEnergyXValue(); if (r > 0) x = r; } catch { }
                    int per = Boosted(Arg(op, 1));
                    if (per > 0) await CreatureCmd.GainBlock(me, (decimal)(per * x), ValueProp.Move, null);
                    break;
                }

                default:
                    GD.PrintErr("[食星·卡] " + Id + " 未实现 op：" + string.Join(" ", op));
                    break;
            }
        }

        return completed;
    }

    /// <summary>9 种蜜饵的「滋味」（原作 Nutrition：香草8 巧克力10 草莓6 汽水6 棉花糖6 星屑8 双色14 三球20 芭菲18）。</summary>
    private static int NutritionOf(string key)
    {
        switch (key)
        {
            case "巧克力": case "巧饵": return 10;
            case "草莓": case "莓饵": return 6;
            case "汽水": case "苏打": case "汽饵": return 6;
            case "棉花糖": case "绵饵": return 6;
            case "星屑": case "屑饵": return 8;
            case "双色": case "双色饵": return 14;
            case "三球": case "三球饵": return 20;
            case "芭菲": case "芭菲饵": return 18;
            case "香草":
            default: return 8;
        }
    }

    /// <summary>
    /// 造蜜饵：生成一张 Token 牌到手牌（走 CardPileCmd.AddGeneratedCardToCombat）。
    /// 9 种饵共 9 个类型，只能泛型逐个取；取不到就返回 0，让调用方折算增幅兜底。
    /// </summary>
    private async Task<int> MakeFoodAsync(PlayerChoiceContext ctx, string key, int count)
    {
        Player player = Owner;
        if (player == null || count <= 0) return 0;
        var cs = player.Creature == null ? null : player.Creature.CombatState;
        if (cs == null) return 0;

        int made = 0;
        for (int i = 0; i < count; i++)
        {
            try
            {
                CardModel card = key switch
                {
                    "巧克力" or "巧饵" => cs.CreateCard<GuShiQiaoEr>(player),
                    "草莓" or "莓饵" => cs.CreateCard<GuShiMeiEr>(player),
                    "汽水" or "苏打" or "汽饵" => cs.CreateCard<GuShiQiEr>(player),
                    "棉花糖" or "绵饵" => cs.CreateCard<GuShiMianEr>(player),
                    "星屑" or "屑饵" => cs.CreateCard<GuShiXieEr>(player),
                    "双色" or "双色饵" => cs.CreateCard<GuShiShuangSeEr>(player),
                    "三球" or "三球饵" => cs.CreateCard<GuShiSanQiuEr>(player),
                    "芭菲" or "芭菲饵" => cs.CreateCard<GuShiBaFeiEr>(player),
                    _ => cs.CreateCard<GuShiXiangCaoEr>(player)
                };
                if (card == null) break;
                await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, player, CardPilePosition.Bottom);
                made++;
            }
            catch (Exception e)
            {
                GD.PrintErr("[食道] 生成蜜饵失败：" + key + " " + e.Message);
                break;
            }
        }
        if (made > 0) GD.Print($"[食道] 造饵 {key}×{made} 已入手");
        return made;
    }

    /// <summary>
    /// 吃手牌（真吃）：把牌移进消耗堆，按「可增幅数值之和折半、至少 5」折算增幅进池。
    /// 这是对原作六步算法的**近似**：原作按本牌最大实际增量逐项扣池，这里先算总量再进池。
    /// </summary>
    /// <summary>选一张手牌（可带过滤）；取消/失败返回 null。</summary>
    private async Task<CardModel> PickOneHandAsync(PlayerChoiceContext ctx, Func<CardModel, bool> filter = null)
    {
        if (Owner == null) return null;
        try
        {
            var prefs = new MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs(
                new MegaCrit.Sts2.Core.Localization.LocString("cards", "GU_XING_SELECT_PROMPT"), 0, 1)
            { Cancelable = true };
            var got = await CardSelectCmd.FromHand(ctx, Owner, prefs, filter, this);
            if (got == null) return null;
            return got.FirstOrDefault();
        }
        catch (Exception e) { GD.PrintErr("[通用] 选手牌失败: " + e.Message); return null; }
    }

    private async Task<int> EatHandAsync(PlayerChoiceContext ctx, int max, bool attackOnly, int supplyMult = 1)
    {
        int eaten = 0;
        try
        {
            Player player = Owner;
            if (player == null) return 0;
            CardPile hand = PileType.Hand.GetPile(player);
            if (hand == null) return 0;

            var cards = hand.Cards.ToList();
            foreach (CardModel c in cards)
            {
                if (eaten >= max) break;
                if (c == null || c.Id == null) continue;
                if (attackOnly && c.Type != CardType.Attack) continue;

                int supply = SupplyOf(c) * Math.Max(1, supplyMult);
                GuShiXingBridge.AddBoost(supply);
                try { await CardPileCmd.Add(c, PileType.Exhaust, CardPilePosition.Bottom, null, false); }
                catch (Exception e) { GD.PrintErr("[食道] 移入消耗堆失败：" + e.Message); }
                // R482：普通牌（攻击/技能）吃掉后下回合回到抽牌堆；产物/状态/诅咒不回
                try
                {
                    if (c.Type == CardType.Attack || c.Type == CardType.Skill)
                    {
                        GuShiXingBridge.Eat.Returns.Add(new GuShiXing.ReturnTicket
                        {
                            CardId = c.Id?.Entry?.ToString() ?? "",
                            Turn = GuEatReturn.NextTurn,
                            Mode = GuShiXing.ReturnMode.DrawPile,
                            Card = c
                        });
                    }
                }
                catch (Exception e) { GD.PrintErr("[食道] 回堆票据登记失败：" + e.Message); }
                eaten++;
                GD.Print($"[食道] 吃掉 {c.Id} → 增幅 {supply}");
            }
        }
        catch (Exception e) { GD.PrintErr("[食道] 吃手牌失败：" + e.Message); }
        if (eaten > 0) GuShiXingHooks.AfterAte(Owner == null ? null : Owner.Creature);
        return eaten;
    }

    /// <summary>一张牌能提供的增幅（近似：可增幅数值之和折半向上取整，至少 5）。</summary>
    private static int SupplyOf(CardModel c)
    {
        int total = 0;
        try
        {
            foreach (var kv in c.DynamicVars)
            {
                try
                {
                    if (BoostMath.IsEligible(kv.Key)) total += (int)kv.Value.BaseValue;
                }
                catch { }
            }
        }
        catch { }
        if (total <= 0) total = 16;   // 读不到数值时按中位牌处理
        int half = (total + 1) / 2;
        return half < 5 ? 5 : half;
    }

    /// <summary>从 op 里按 key 找后面的数值（如 ["fortunetop","2","block","8"] 取 block =&gt; 8）。</summary>
    private int Tok(string[] op, string key)
    {
        if (op == null || string.IsNullOrEmpty(key)) return 0;
        for (int i = 0; i + 1 < op.Length; i++)
        {
            if (string.Equals(op[i], key, StringComparison.OrdinalIgnoreCase)) return Arg(op, i + 1);
        }
        return 0;
    }

    /// <summary>给玩家施加一个「每卜触发」的能力（层数 = 触发量）。</summary>
    private async Task ApplyFortunePowerAsync<T>(PlayerChoiceContext ctx, int amount) where T : PowerModel
    {
        try
        {
            Creature me2 = Owner == null ? null : Owner.Creature;
            if (me2 == null || amount <= 0) return;
            await PowerCmd.Apply<T>(ctx, me2, amount, this.Owner?.Creature, this, true);
            GD.Print($"[星卜] 施加 {typeof(T).Name} ×{amount}");
        }
        catch (Exception e) { GD.PrintErr("[星卜] 施加能力失败 " + typeof(T).Name + ": " + e.Message); }
    }

    private static int AddSeal(string name, int count)
    {
        SealKind kind;
        try { kind = (SealKind)Enum.Parse(typeof(SealKind), name, true); }
        catch { GD.PrintErr("[食星·卡] 未知繁星：" + name); return 0; }
        return AddSealKind(kind, count);
    }

    private static int AddSealKind(SealKind kind, int count)
    {
        int completed = 0;
        for (int i = 0; i < Math.Max(1, count); i++)
            completed += GuShiXingBridge.Array.Add(SealTable.Create(kind));
        return completed;
    }

    /// <summary>"Comet,Meteor" → 候选数组（未知名跳过并留日志）。</summary>
    private static SealKind[] ParseSeals(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return Array.Empty<SealKind>();
        var list = new List<SealKind>();
        foreach (string raw in csv.Split(','))
        {
            string s = raw.Trim();
            if (s.Length == 0) continue;
            try { list.Add((SealKind)Enum.Parse(typeof(SealKind), s, true)); }
            catch { GD.PrintErr("[食星·卡] 未知繁星：" + s); }
        }
        return list.ToArray();
    }

    /// <summary>让玩家从候选里点亮一颗（R472）；单候选或界面不可用时取第一颗。</summary>
    private static async Task<SealKind> PickSealAsync(string csv, string prompt)
    {
        SealKind[] kinds = ParseSeals(csv);
        if (kinds.Length == 0) return SealKind.Comet;
        if (kinds.Length == 1) return kinds[0];
        SealKind? picked = await GuSealPickPanel.RequestAsync(kinds, prompt, 1);
        return picked ?? kinds[0];
    }

    private static string FirstOf(string csv)
    {
        int comma = csv.IndexOf(',');
        return comma < 0 ? csv : csv.Substring(0, comma).Trim();
    }

    /// <summary>目标此刻是否已死（击杀判定，ifkill 用）。</summary>
    private static bool IsDeadNow(Creature c)
    {
        if (c == null) return false;
        try { return c.IsDead || c.CurrentHp <= 0; } catch { return c.IsDead; }
    }

    /// <summary>op 参数 → 数字：先当整数读，读不到就当牌面数值键（升级后的当前值）。</summary>
    private int Arg(string[] op, int index)
    {
        if (op == null || op.Length <= index || string.IsNullOrEmpty(op[index])) return 0;
        string token = op[index];
        if (int.TryParse(token, out int v)) return v;
        try { if (DynamicVars.ContainsKey(token)) return (int)DynamicVars[token].BaseValue; }
        catch { }
        return 0;
    }

    /// <summary>数值过增幅六步（食道规则：不足 5 点不加、每项最多翻倍）；
    /// 若正处在「因卜自动打出」且持有宠儿蛊，则再 ×1.5。</summary>
    private static int Boosted(int value)
    {
        int v = GuShiXingBridge.Boost(value);
        int pct = GuFortune.AutoBoostPercent;
        if (pct > 0) v = (int)Math.Round(v * (1.0 + pct / 100.0), MidpointRounding.AwayFromZero);
        return v;
    }
}
