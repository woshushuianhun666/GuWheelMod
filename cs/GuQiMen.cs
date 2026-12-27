// 蛊界·奇门阵（2026-11-28 新增）：风后奇门在蛊界侧的战斗内实装。
//
// 玩法（自定，蛊界量级）：
//   每打出一张有道属的牌 → 按道属落到九宫中的固定一宫（一次点亮，本场保留）。
//   三条横线成 → 抽 1 张；三条竖线成 → 回 1 能量；两条斜线成 → 本场伤害 +15%（可叠）。
//   九宫全亮 → 对全体敌人造成 12 点伤害，然后清盘重来。
//
// 实现要点（踩过的坑）：
//   · 伤害不直接调 DamageCmd（遗物钩子里拿不到稳定的 Attacker），改为由
//     GuQiMenDamagePower 的 ModifyDamageMultiplicative 加成本场伤害 —— 与既有的
//     道痕倍率同一套写法，实测路径最稳。
//   · 面板状态放静态字段而非 [SavedProperty]，因为这是「单场战斗」的东西，
//     战斗结束就该归零；[SavedProperty] 只认 int，也不适合存掩码以外的结构。
//   · 出牌结算走 Hook.AfterCardPlayed 的 Postfix（与 GuEcoCardPlayedPatch 同处），
//     不新开遗物钩子，避免同一张牌被两条链路各算一次。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 奇门盘状态（单场战斗内有效）。所有读写都走这里，面板只读。
/// </summary>
internal static class GuQiMen
{
    /// <summary>已点亮的宫位掩码（bit0..bit8 对应洛书九宫的行优先下标）。</summary>
    internal static int Mask;

    /// <summary>本场累计成线数（含已结算的），用于面板展示。</summary>
    internal static int LinesFormed;

    /// <summary>斜线加成累计的百分比（15 的倍数），由 GuQiMenDamagePower 读取。</summary>
    internal static int DamagePct;

    /// <summary>本次点亮是否有动画请求（面板据此播放落宫特效）。</summary>
    internal static int LastPalace = -1;

    /// <summary>面板打开状态变化时由 UI 注册。</summary>
    internal static event Action? Changed;

    internal static void Reset()
    {
        Mask = 0;
        LinesFormed = 0;
        DamagePct = 0;
        LastPalace = -1;
        Notify();
    }

    internal static void Notify()
    {
        try { Changed?.Invoke(); } catch { }
    }

    /// <summary>
    /// 点亮一宫。返回 true 表示这是**新**点亮（重复落宫不再触发动画与奖励）。
    /// </summary>
    internal static bool Light(int palace, out int beforeMask)
    {
        beforeMask = Mask;
        if (palace < 0 || palace > 8) return false;
        int bit = 1 << palace;
        if ((Mask & bit) != 0) return false;
        Mask |= bit;
        LastPalace = palace;
        return true;
    }

    /// <summary>把「这次点亮带来的新线」结算成奖励，返回本次成线的下标。</summary>
    internal static List<int> Settle(int beforeMask)
    {
        var got = GuQiMenData.NewLines(beforeMask, Mask);
        if (got.Count == 0) return got;
        LinesFormed += got.Count;
        foreach (int i in got)
        {
            GuQiMenData.LineReward(i, out _, out _, out int pct);
            DamagePct += pct;
        }
        GuQiMenVisual.RequestLines(got);   // 面板若开着，播连线特效
        return got;
    }
}

/// <summary>
/// 奇门·伤害加成。层数 = 斜线累计百分比，由 <see cref="GuQiMen"/> 结算后同步。
/// 写法照 GuLeiSchoolDoublePower 的 ModifyDamageMultiplicative。
/// </summary>
public sealed class GuQiMenDamagePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        // 只加成本方造成的伤害；Amount 是百分比点数，15 层 = +15%
        if (dealer is null || Owner is null || !ReferenceEquals(dealer, Owner)) return 1m;
        if (amount <= 0m || Amount <= 0) return 1m;
        return 1m + (decimal)Amount / 100m;
    }
}

/// <summary>奇门盘遗物：本身不产生战斗效果，是打开盘面的入口，兼显示已亮宫数。</summary>
public sealed class GuQiMenRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => true;

    /// <summary>计数器 = 已点亮宫数（0..9）。</summary>
    public override int DisplayAmount => GuQiMenData.Count(GuQiMen.Mask);

    protected override string IconBaseName => "gu_qi_men_relic";

    public override Task AfterRoomEntered(AbstractRoom room) => Task.CompletedTask;

    /// <summary>盘面变动后刷新计数器（InvokeDisplayAmountChanged 是 protected，只能自调）。</summary>
    public void NotifyAmount() { try { InvokeDisplayAmountChanged(); } catch { } }
}

/// <summary>
/// 奇门结算：出牌后落宫 → 成线给奖 → 满盘群伤。
/// 独立成一个静态类，由 GuEcoCardPlayedPatch 在末尾调用，保持既有补丁不动大手术。
/// </summary>
internal static class GuQiMenRules
{
    /// <summary>本场是否已经初始化（每场战斗清盘一次）。</summary>
    private static bool _initedThisCombat;

    /// <summary>战斗开始时清盘，并把加成 Power 归零。</summary>
    internal static void OnCombatStart(Player p)
    {
        try
        {
            if (_initedThisCombat) return;
            _initedThisCombat = true;
            GuQiMen.Reset();
            GD.Print("[奇门] 新战斗，盘面清零");
        }
        catch (Exception e) { GD.PrintErr("[奇门] 开战初始化失败: " + e.Message); }
    }

    /// <summary>战斗结束复位（下一场重新清盘）。</summary>
    internal static void OnCombatEnd()
    {
        _initedThisCombat = false;
    }

    /// <summary>
    /// 出牌结算入口。<paramref name="cardPlay"/> 已经过调用方的归属/自动打出过滤。
    /// </summary>
    internal static void OnCardPlayed(Player p, CardPlay cardPlay)
    {
        try
        {
            var card = cardPlay.Card;
            if (card is null) return;

            string? school = GuDaoHen.SchoolOf(card);

            // ★ 落宫规则（2026-11-29 改造，学王也 QimenRules.Place + BestEmptyPalace）：
            //   ① 先算「全局最优空宫」best（能新成的线最多；并列时取穿过线多的，即中宫/角宫优先）；
            //   ② 道属固定宫 want 只在**不比 best 差**时才优先采用，保留「道属落宫」的设定感；
            //   ③ 道属判不出（school == null，非蛊界卡/其他模组卡）也照样落 best。
            // 旧版是「固定宫 + 已亮即 return」，道属种类少的卡组永远只亮那一两格，
            // 用户实测爬塔 50 层一次没触发 —— 这是根因。
            int best = GuQiMenData.BestEmptyPalace(GuQiMen.Mask);
            if (best < 0) return;                   // 九宫已满（理论上满盘会先清盘）

            int palace = best;
            int want = GuQiMenData.PalaceOfSchool(school);
            if (want >= 0 && (GuQiMen.Mask & (1 << want)) == 0
                && GuQiMenData.LinesIfPlaced(GuQiMen.Mask, want) >= GuQiMenData.LinesIfPlaced(GuQiMen.Mask, best))
                palace = want;                      // 道属宫不拖慢成线，则按道属落

            if (!GuQiMen.Light(palace, out int before)) return;

            var got = GuQiMen.Settle(before);
            GuQiMenVisual.RequestPalace(palace);
            var relic = FindRelic(p);
            relic?.NotifyAmount();
            GuQiMen.Notify();

            if (got.Count > 0)
            {
                var names = string.Join("/", got.Select(i => GuQiMenData.LineNames[i]));
                GD.Print("[奇门] 成线 " + names + "（累计 " + GuQiMen.LinesFormed + " 条，伤害 +" + GuQiMen.DamagePct + "%）");
            }

            // 满盘：群伤 + 清盘
            if (GuQiMenData.IsFull(GuQiMen.Mask))
            {
                GD.Print("[奇门] 九宫满盘，触发群伤");
                _ = FullBoardStrike(p);
            }
            else
            {
                _ = SyncDamagePower(p);
                _ = GrantLineRewards(p, got);
            }
        }
        catch (Exception e) { GD.PrintErr("[奇门] 出牌结算失败: " + e.Message); }
    }

    /// <summary>把斜线累计百分比同步到 Power（层数即百分比点数）。</summary>
    private static async Task SyncDamagePower(Player p)
    {
        try
        {
            var c = p.Creature;
            if (c is null) return;
            var id = ModelDb.GetId(typeof(GuQiMenDamagePower));
            var existing = c.GetPower(id);
            int have = existing?.Amount ?? 0;
            int want = GuQiMen.DamagePct;
            if (have == want) return;
            var ctx = new HookPlayerChoiceContext(p, LocalContext.NetId ?? 0UL, GameActionType.Combat);
            await PowerCmd.Apply<GuQiMenDamagePower>(ctx, c, (decimal)(want - have), c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[奇门] 同步伤害加成失败: " + e.Message); }
    }

    /// <summary>成线奖励：横线抽牌、竖线回能、斜线已由 Power 承担。</summary>
    private static async Task GrantLineRewards(Player p, List<int> got)
    {
        try
        {
            int draws = 0, energy = 0;
            foreach (int i in got)
            {
                GuQiMenData.LineReward(i, out int d, out int e, out _);
                draws += d; energy += e;
            }
            if (draws > 0)
            {
                var ctx = new HookPlayerChoiceContext(p, LocalContext.NetId ?? 0UL, GameActionType.Combat);
                await CardPileCmd.Draw(ctx, draws, p);
                GD.Print("[奇门] 横线成，抽 " + draws + " 张");
            }
            if (energy > 0)
            {
                await PlayerCmd.GainEnergy(energy, p);
                GD.Print("[奇门] 竖线成，回 " + energy + " 能量");
            }
        }
        catch (Exception e) { GD.PrintErr("[奇门] 发放成线奖励失败: " + e.Message); }
    }

    /// <summary>
    /// 满盘收益（用户 2026-11-30 定）：自身全属性 +1 / 获得 20 格挡 /
    /// 全体敌人各获「最大体力上限 ÷ 8」的消亡（DemisePower）与灾厄（DoomPower），然后清盘。
    /// ⚠ 为什么不直接打群伤：`DamageCmd.Attack` 的攻击者只能来自卡牌 / 神灵 / 怪物
    /// （`FromCard` / `FromOsty` / `FromMonster`），遗物与 Power 钩子里拿不到合规来源，
    /// 硬凑会抛 "No attacker set."。故满盘改为「强化 + 护体 + 长期侵蚀」这类可靠结算。
    /// </summary>
    private static async Task FullBoardStrike(Player p)
    {
        try
        {
            var c = p.Creature;
            var state = c?.CombatState;
            if (c is null || state is null) return;

            // 先给面板一个满盘特效的机会
            GuQiMenVisual.RequestFullBoard();

            // ① 全属性 +1（力量 / 防御 / 命中 / 速度四连，复用现成工具）
            await GuAttributeBoost.ApplyAllAsync(c, (decimal)GuQiMenData.FullBoardAllAttributes, c, null);

            // ② 获得 20 格挡
            await CreatureCmd.GainBlock(c, (decimal)GuQiMenData.FullBoardBlock, ValueProp.Move, null);

            // ③ 每名敌人：最大体力 1/8 的消亡 + 最大体力 1/8 的灾厄
            var foes = state.GetOpponentsOf(c);
            var ctx = new HookPlayerChoiceContext(p, LocalContext.NetId ?? 0UL, GameActionType.Combat);
            int hit = 0;
            foreach (var foe in foes)
            {
                if (foe is null || foe.IsDead) continue;

                // 按「最大体力上限」取整，至少 1 层（避免小怪吃到 0 层白吃满盘）
                int stack = Math.Max(1, foe.MaxHp / GuQiMenData.FullBoardMaxHpDivisor);
                await PowerCmd.Apply<DemisePower>(ctx, foe, (decimal)stack, c, null, true);
                await PowerCmd.Apply<DoomPower>(ctx, foe, (decimal)stack, c, null, true);
                hit++;
            }

            GD.Print("[奇门] 九宫满盘：全属性 +" + GuQiMenData.FullBoardAllAttributes
                     + "，+" + GuQiMenData.FullBoardBlock + " 格挡，"
                     + hit + " 个敌人各获最大体力 1/" + GuQiMenData.FullBoardMaxHpDivisor
                     + " 的消亡与灾厄，清盘重来");
        }
        catch (Exception e) { GD.PrintErr("[奇门] 满盘群伤失败: " + e.Message); }
        finally
        {
            // 无论伤害是否成功，都要清盘，否则会卡在满盘状态反复触发
            GuQiMen.Reset();
            // ★ Reset 只清静态数值，Power 上的层数还在。必须显式同步一次，
            //   否则面板显示 +0% 而实际伤害加成仍然生效（用户看不出来但数字对不上）。
            _ = SyncDamagePower(p);
            var relic = FindRelic(p);
            relic?.NotifyAmount();
            GuQiMen.Notify();
        }
    }

    /// <summary>找玩家身上有没有奇门遗物（没有就整套不生效，避免白算）。</summary>
    internal static GuQiMenRelic? FindRelic(Player? p)
    {
        if (p?.Relics is null) return null;
        foreach (var r in p.Relics)
            if (r is GuQiMenRelic q && !q.IsMelted) return q;
        return null;
    }
}