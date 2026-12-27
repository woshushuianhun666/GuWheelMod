// 920 条遗物全量移植 · 数据驱动效果引擎（自动生成，勿手改）
// 一张效果表 + 一组 Hook Postfix；每条遗物按 SeerDef 分派。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Orbs;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

public enum SeerTrig { CombatStart, SideTurnStart, SideTurnEnd, CardPlayed, Obtain, DamageReceived, CombatEnd, RoomEntered, Death, CardExhausted, CardDiscarded, CardDrawn, HpChanged, ItemPurchased, Shuffle, PotionUsed, RestHeal, CardRemoved, HandEmptied }
public enum SeerOp { None, BlockSelf, StrSelf, StrFoe, DexSelf, DexFoe, VulnFoe, WeakFoe, PoisonFoe, ThornsSelf, Energy, Draw, Gold, HealSelf, MaxHpSelf, DamageAllFoe, DamageRandomFoe, HpLossSelf, HpLossPctSelf, Revive, EnemyHpTo1, AddCardToDeck, KeywordEthereal, KeywordInnate, KeywordEternal, RemoveRandomCards, TransformCards, RitualSelf, AddAttackCard, AddSkillCard, AddPowerCard, AddAnyCard, AddCurseCard, AddCardToHand, UpgradeRandomInDeck, GainPotion, GainRelic, AddOrbSlots, ChannelOrb, EvokeOrb, EnchantRandomInDeck, ForgeSelf, HpLossReduce, HpLossCap, DamageAllFoeEqBlock, EvolveSelf, ExhaustDiscard, ExecuteLowFoe, NamedPowerSelf, NamedPowerFoe, StarSelf, ReplayRandomInDeck, UpgradeGeneratedCards, MerchantUpgrade, MerchantPriceUp, DowngradeUpgradedCombat, UpgradePlayedCard, AutoPlaySovereignBlade, AddEnlightenment, DuplicateDeckAdd, HandLimitUp, MapUnknownToTreasure, MapUnknownToRestSite, FocusSelf, ReduceBossMaxHpPct, PotionSlotUp, DriftFoes }
public enum SeerCond { Always, BlockZero, BlockLt, BlockRange, CardIsPower, CardIsAttack, CardIsSkill, CardIsStatus, CardIsCurse, HandEmpty, HandFull, HpPctBelow50, CardCostAtLeast, EnergyLeft, CardIsAttackOrSkill, RoomIsTreasure, RoomIsBoss }

/// <summary>被动伤害修正的种类（R681 新增通道，走 Hook.ModifyDamage）。</summary>
public enum SeerDmgKind
{
    /// <summary>无条件增伤：V 就是百分比（30 ⇒ ×1.30）。</summary>
    PctBoost,
    /// <summary>按已损生命增伤：每损 1 点 ×(1+V%)，低于半血的那部分翻倍。</summary>
    PerHpLostPct,
    /// <summary>目标本回合意图是攻击时才增伤（V 是百分比）。</summary>
    PctBoostTargetAttacking,
    /// <summary>目标身上有易伤时才额外增伤（V 是相对 1.5 的补差百分比，75/50-1 ⇒ 16.6667）。</summary>
    PctBoostTargetVulnerable,
    /// <summary>牌名含指定子串时加固定伤害：V 为固定值，Tag 为子串（R1001）。</summary>
    FlatIfCardNameContains,
    /// <summary>牌组中每有一张牌名含 Tag 的牌，增伤 V%（R1002）。</summary>
    PctPerDeckCardNameContains,
    /// <summary>牌名含 Tag 子串时按百分比增伤（R1025；V=100 ⇒ ×2）。</summary>
    PctIfCardNameContains,
    /// <summary>这张牌当前带附魔时加固定伤害（R1025）。</summary>
    FlatIfCardEnchanted,
}

public sealed class SeerDmgMod
{
    public SeerDmgKind Kind; public float V; public string Tag = "";
    public SeerDmgMod(SeerDmgKind k, float v, string tag = "") { Kind = k; V = v; Tag = tag; }
}

public sealed class SeerAct
{
    public SeerOp Op; public float V; public SeerCond Cond; public string Tag; public int Period;
    public SeerAct(SeerOp op, float v, SeerCond c) { Op = op; V = v; Cond = c; Tag = ""; Period = 0; }
    public SeerAct(SeerOp op, float v, SeerCond c, string tag) { Op = op; V = v; Cond = c; Tag = tag ?? ""; Period = 0; }
    public SeerAct(SeerOp op, float v, SeerCond c, string tag, int period) { Op = op; V = v; Cond = c; Tag = tag ?? ""; Period = period; }
}
public sealed class SeerDef
{
    public Type Relic = typeof(RelicModel); public SeerTrig[] Trigs = Array.Empty<SeerTrig>();
    public SeerAct[] Acts = Array.Empty<SeerAct>(); public string Id = ""; public string Dao = "";
    public SeerDmgMod[] DmgMods = Array.Empty<SeerDmgMod>();
    // R765：按触发分组的动作 —— 同一条遗物在不同时机做不同事时用；为 null 时退回 Acts（老行为）。
    public Dictionary<SeerTrig, SeerAct[]>? ByTrig;
}

internal static class GuSeerAllEngine
{
    // R1004：回合内计数通道（出牌数 / 连续攻击数），由 AfterCardPlayed 与 AfterSideTurnStart 维护
    internal static int CardsPlayedThisTurnLocal = 0;
    internal static int AttackStreakLocal = 0;
    /// <summary>本回合出牌数 ≤ N 时，受到的伤害减半（键=遗物类型，值=N）。</summary>
    internal static readonly Dictionary<Type, int> TakenHalfIfCardsLe = new Dictionary<Type, int>
    {
        { typeof(GuSeerAll0464Relic), 3 },
    };
    /// <summary>连续打出攻击牌时，攻击伤害按连续数 ×V% 增伤（键=遗物类型，值=V）。</summary>
    internal static readonly Dictionary<Type, int> StreakAttackPct = new Dictionary<Type, int>
    {
        { typeof(GuSeerAll0273Relic), 10 },
    };

    internal static readonly SeerDef[] All = new SeerDef[]
    {
        new SeerDef { Id = "GU_SEER_ALL_0017_RELIC", Relic = typeof(GuSeerAll0017Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.ReduceBossMaxHpPct, 10f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0018_RELIC", Relic = typeof(GuSeerAll0018Relic), Dao = "斩道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.EnemyHpTo1, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0019_RELIC", Relic = typeof(GuSeerAll0019Relic), Dao = "斩道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnemyHpTo1, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0020_RELIC", Relic = typeof(GuSeerAll0020Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0021_RELIC", Relic = typeof(GuSeerAll0021Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 2f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0022_RELIC", Relic = typeof(GuSeerAll0022Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 1f, SeerCond.Always), new SeerAct(SeerOp.HpLossPctSelf, 40f, SeerCond.Always) }, DmgMods = new[] { new SeerDmgMod(SeerDmgKind.PerHpLostPct, 1f) } },
        new SeerDef { Id = "GU_SEER_ALL_0023_RELIC", Relic = typeof(GuSeerAll0023Relic), Dao = "运道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0024_RELIC", Relic = typeof(GuSeerAll0024Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0025_RELIC", Relic = typeof(GuSeerAll0025Relic), Dao = "剑道", Trigs = new[] { SeerTrig.HpChanged }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0027_RELIC", Relic = typeof(GuSeerAll0027Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0028_RELIC", Relic = typeof(GuSeerAll0028Relic), Dao = "运道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0029_RELIC", Relic = typeof(GuSeerAll0029Relic), Dao = "人道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0030_RELIC", Relic = typeof(GuSeerAll0030Relic), Dao = "剑道", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 3f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0032_RELIC", Relic = typeof(GuSeerAll0032Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0034_RELIC", Relic = typeof(GuSeerAll0034Relic), Dao = "生死道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.Revive, 0.5f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0035_RELIC", Relic = typeof(GuSeerAll0035Relic), Dao = "生死道", Trigs = new[] { SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.Revive, 0.5f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0036_RELIC", Relic = typeof(GuSeerAll0036Relic), Dao = "人道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0037_RELIC", Relic = typeof(GuSeerAll0037Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0038_RELIC", Relic = typeof(GuSeerAll0038Relic), Dao = "人道", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0039_RELIC", Relic = typeof(GuSeerAll0039Relic), Dao = "运道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0040_RELIC", Relic = typeof(GuSeerAll0040Relic), Dao = "气道", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0041_RELIC", Relic = typeof(GuSeerAll0041Relic), Dao = "运道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0042_RELIC", Relic = typeof(GuSeerAll0042Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0043_RELIC", Relic = typeof(GuSeerAll0043Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Draw, 9f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0044_RELIC", Relic = typeof(GuSeerAll0044Relic), Dao = "气道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0045_RELIC", Relic = typeof(GuSeerAll0045Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0046_RELIC", Relic = typeof(GuSeerAll0046Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Draw, 9f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0047_RELIC", Relic = typeof(GuSeerAll0047Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0048_RELIC", Relic = typeof(GuSeerAll0048Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0050_RELIC", Relic = typeof(GuSeerAll0050Relic), Dao = "运道", Trigs = new[] { SeerTrig.ItemPurchased }, Acts = new[] { new SeerAct(SeerOp.Gold, 15f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0051_RELIC", Relic = typeof(GuSeerAll0051Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDiscarded }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0052_RELIC", Relic = typeof(GuSeerAll0052Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0053_RELIC", Relic = typeof(GuSeerAll0053Relic), Dao = "气道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0054_RELIC", Relic = typeof(GuSeerAll0054Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EvokeOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0055_RELIC", Relic = typeof(GuSeerAll0055Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0057_RELIC", Relic = typeof(GuSeerAll0057Relic), Dao = "血道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.HpLossSelf, 3f, SeerCond.HandFull) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CardDrawn, new[] { new SeerAct(SeerOp.HpLossSelf, 3f, SeerCond.HandFull) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0058_RELIC", Relic = typeof(GuSeerAll0058Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0059_RELIC", Relic = typeof(GuSeerAll0059Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0060_RELIC", Relic = typeof(GuSeerAll0060Relic), Dao = "运道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0061_RELIC", Relic = typeof(GuSeerAll0061Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0062_RELIC", Relic = typeof(GuSeerAll0062Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0064_RELIC", Relic = typeof(GuSeerAll0064Relic), Dao = "运道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0065_RELIC", Relic = typeof(GuSeerAll0065Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0066_RELIC", Relic = typeof(GuSeerAll0066Relic), Dao = "生死道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0067_RELIC", Relic = typeof(GuSeerAll0067Relic), Dao = "运道", Trigs = new[] { SeerTrig.ItemPurchased }, Acts = new[] { new SeerAct(SeerOp.Gold, 10f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0068_RELIC", Relic = typeof(GuSeerAll0068Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0073_RELIC", Relic = typeof(GuSeerAll0073Relic), Dao = "金道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0074_RELIC", Relic = typeof(GuSeerAll0074Relic), Dao = "剑道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0076_RELIC", Relic = typeof(GuSeerAll0076Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.ForgeSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0077_RELIC", Relic = typeof(GuSeerAll0077Relic), Dao = "暗道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 1f, SeerCond.Always), new SeerAct(SeerOp.WeakFoe, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.WeakFoe, 1f, SeerCond.Always) } }, { SeerTrig.SideTurnEnd, new[] { new SeerAct(SeerOp.WeakFoe, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0078_RELIC", Relic = typeof(GuSeerAll0078Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0079_RELIC", Relic = typeof(GuSeerAll0079Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0080_RELIC", Relic = typeof(GuSeerAll0080Relic), Dao = "智道", Trigs = new[] { SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.RoomIsTreasure) } },
        new SeerDef { Id = "GU_SEER_ALL_0081_RELIC", Relic = typeof(GuSeerAll0081Relic), Dao = "剑道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0082_RELIC", Relic = typeof(GuSeerAll0082Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0083_RELIC", Relic = typeof(GuSeerAll0083Relic), Dao = "人道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0084_RELIC", Relic = typeof(GuSeerAll0084Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0085_RELIC", Relic = typeof(GuSeerAll0085Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0086_RELIC", Relic = typeof(GuSeerAll0086Relic), Dao = "气道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.CardCostAtLeast) } },
        new SeerDef { Id = "GU_SEER_ALL_0087_RELIC", Relic = typeof(GuSeerAll0087Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0088_RELIC", Relic = typeof(GuSeerAll0088Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0089_RELIC", Relic = typeof(GuSeerAll0089Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0090_RELIC", Relic = typeof(GuSeerAll0090Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0091_RELIC", Relic = typeof(GuSeerAll0091Relic), Dao = "运道", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0092_RELIC", Relic = typeof(GuSeerAll0092Relic), Dao = "气道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0093_RELIC", Relic = typeof(GuSeerAll0093Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0094_RELIC", Relic = typeof(GuSeerAll0094Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0095_RELIC", Relic = typeof(GuSeerAll0095Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0096_RELIC", Relic = typeof(GuSeerAll0096Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.ReplayRandomInDeck, 1f, SeerCond.Always, "CardIsPower", 10) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CardPlayed, new[] { new SeerAct(SeerOp.ReplayRandomInDeck, 1f, SeerCond.Always, "CardIsPower", 10) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0097_RELIC", Relic = typeof(GuSeerAll0097Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always, "", 3) } },
        new SeerDef { Id = "GU_SEER_ALL_0098_RELIC", Relic = typeof(GuSeerAll0098Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0099_RELIC", Relic = typeof(GuSeerAll0099Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.KeywordEternal, 0f, SeerCond.Always), new SeerAct(SeerOp.TransformCards, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0100_RELIC", Relic = typeof(GuSeerAll0100Relic), Dao = "运道", Trigs = new[] { SeerTrig.ItemPurchased }, Acts = new[] { new SeerAct(SeerOp.MerchantUpgrade, 1f, SeerCond.Always), new SeerAct(SeerOp.MerchantPriceUp, 10f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0101_RELIC", Relic = typeof(GuSeerAll0101Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0102_RELIC", Relic = typeof(GuSeerAll0102Relic), Dao = "气道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.ChannelOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0103_RELIC", Relic = typeof(GuSeerAll0103Relic), Dao = "暗道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerFoe, 1f, SeerCond.CardIsPower, "Doom") } },
        new SeerDef { Id = "GU_SEER_ALL_0104_RELIC", Relic = typeof(GuSeerAll0104Relic), Dao = "金道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0105_RELIC", Relic = typeof(GuSeerAll0105Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0106_RELIC", Relic = typeof(GuSeerAll0106Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.UpgradeGeneratedCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0107_RELIC", Relic = typeof(GuSeerAll0107Relic), Dao = "", Trigs = new[] { SeerTrig.CardExhausted }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0108_RELIC", Relic = typeof(GuSeerAll0108Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddEnlightenment, 0f, SeerCond.CardIsPower) } },
        new SeerDef { Id = "GU_SEER_ALL_0109_RELIC", Relic = typeof(GuSeerAll0109Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "HardToKill") } },
        new SeerDef { Id = "GU_SEER_ALL_0110_RELIC", Relic = typeof(GuSeerAll0110Relic), Dao = "暗道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0111_RELIC", Relic = typeof(GuSeerAll0111Relic), Dao = "生死道", Trigs = new[] { SeerTrig.CardDrawn, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always), new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0112_RELIC", Relic = typeof(GuSeerAll0112Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0113_RELIC", Relic = typeof(GuSeerAll0113Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0114_RELIC", Relic = typeof(GuSeerAll0114Relic), Dao = "运道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0115_RELIC", Relic = typeof(GuSeerAll0115Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0116_RELIC", Relic = typeof(GuSeerAll0116Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0117_RELIC", Relic = typeof(GuSeerAll0117Relic), Dao = "力道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.StrFoe, 1f, SeerCond.CardIsAttack) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CardPlayed, new[] { new SeerAct(SeerOp.StrFoe, 1f, SeerCond.CardIsAttack) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0118_RELIC", Relic = typeof(GuSeerAll0118Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 4f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0119_RELIC", Relic = typeof(GuSeerAll0119Relic), Dao = "气道", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always, "", 10) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.Shuffle, new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always, "", 10) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0120_RELIC", Relic = typeof(GuSeerAll0120Relic), Dao = "金道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart, SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0121_RELIC", Relic = typeof(GuSeerAll0121Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0122_RELIC", Relic = typeof(GuSeerAll0122Relic), Dao = "气道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always), new SeerAct(SeerOp.NamedPowerFoe, 1f, SeerCond.Always, "Artifact") }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } }, { SeerTrig.CombatStart, new[] { new SeerAct(SeerOp.NamedPowerFoe, 1f, SeerCond.Always, "Artifact") } } } },
        new SeerDef { Id = "GU_SEER_ALL_0123_RELIC", Relic = typeof(GuSeerAll0123Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 0f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0124_RELIC", Relic = typeof(GuSeerAll0124Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0125_RELIC", Relic = typeof(GuSeerAll0125Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0126_RELIC", Relic = typeof(GuSeerAll0126Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0127_RELIC", Relic = typeof(GuSeerAll0127Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0128_RELIC", Relic = typeof(GuSeerAll0128Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 0f, SeerCond.Always), new SeerAct(SeerOp.AddCardToDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0129_RELIC", Relic = typeof(GuSeerAll0129Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardRemoved }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0130_RELIC", Relic = typeof(GuSeerAll0130Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0131_RELIC", Relic = typeof(GuSeerAll0131Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddOrbSlots, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0132_RELIC", Relic = typeof(GuSeerAll0132Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always), new SeerAct(SeerOp.RemoveRandomCards, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0133_RELIC", Relic = typeof(GuSeerAll0133Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.ForgeSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0134_RELIC", Relic = typeof(GuSeerAll0134Relic), Dao = "暗道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.DowngradeUpgradedCombat, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0135_RELIC", Relic = typeof(GuSeerAll0135Relic), Dao = "气道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddOrbSlots, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0136_RELIC", Relic = typeof(GuSeerAll0136Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0137_RELIC", Relic = typeof(GuSeerAll0137Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0138_RELIC", Relic = typeof(GuSeerAll0138Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0139_RELIC", Relic = typeof(GuSeerAll0139Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0140_RELIC", Relic = typeof(GuSeerAll0140Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0141_RELIC", Relic = typeof(GuSeerAll0141Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0142_RELIC", Relic = typeof(GuSeerAll0142Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.KeywordEthereal, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0143_RELIC", Relic = typeof(GuSeerAll0143Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0144_RELIC", Relic = typeof(GuSeerAll0144Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0145_RELIC", Relic = typeof(GuSeerAll0145Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>(), DmgMods = new[] { new SeerDmgMod(SeerDmgKind.PctBoostTargetAttacking, 30f) } },
        new SeerDef { Id = "GU_SEER_ALL_0146_RELIC", Relic = typeof(GuSeerAll0146Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 3f, SeerCond.Always), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0147_RELIC", Relic = typeof(GuSeerAll0147Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Dodge", 3) } },
        new SeerDef { Id = "GU_SEER_ALL_0148_RELIC", Relic = typeof(GuSeerAll0148Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0149_RELIC", Relic = typeof(GuSeerAll0149Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.ReplayRandomInDeck, 2f, SeerCond.Always), new SeerAct(SeerOp.ReplayRandomInDeck, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.Obtain, new[] { new SeerAct(SeerOp.ReplayRandomInDeck, 2f, SeerCond.Always) } }, { SeerTrig.CombatEnd, new[] { new SeerAct(SeerOp.ReplayRandomInDeck, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0150_RELIC", Relic = typeof(GuSeerAll0150Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0151_RELIC", Relic = typeof(GuSeerAll0151Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardPlayed, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0152_RELIC", Relic = typeof(GuSeerAll0152Relic), Dao = "气道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.ChannelOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0153_RELIC", Relic = typeof(GuSeerAll0153Relic), Dao = "力道", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Artifact") } },
        new SeerDef { Id = "GU_SEER_ALL_0154_RELIC", Relic = typeof(GuSeerAll0154Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0155_RELIC", Relic = typeof(GuSeerAll0155Relic), Dao = "力道", Trigs = new[] { SeerTrig.PotionUsed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Moran") } },
        new SeerDef { Id = "GU_SEER_ALL_0156_RELIC", Relic = typeof(GuSeerAll0156Relic), Dao = "剑道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0157_RELIC", Relic = typeof(GuSeerAll0157Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.StrFoe, 1f, SeerCond.Always, "", 2), new SeerAct(SeerOp.DexFoe, 1f, SeerCond.Always, "", 2) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.StrFoe, 1f, SeerCond.Always, "", 2), new SeerAct(SeerOp.DexFoe, 1f, SeerCond.Always, "", 2) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0158_RELIC", Relic = typeof(GuSeerAll0158Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0159_RELIC", Relic = typeof(GuSeerAll0159Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 0f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0160_RELIC", Relic = typeof(GuSeerAll0160Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>(), DmgMods = new[] { new SeerDmgMod(SeerDmgKind.PctPerDeckCardNameContains, 10f, "龙") } },
        new SeerDef { Id = "GU_SEER_ALL_0161_RELIC", Relic = typeof(GuSeerAll0161Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddEnlightenment, 1f, SeerCond.CardIsPower) } },
        new SeerDef { Id = "GU_SEER_ALL_0162_RELIC", Relic = typeof(GuSeerAll0162Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0163_RELIC", Relic = typeof(GuSeerAll0163Relic), Dao = "金道", Trigs = new[] { SeerTrig.PotionUsed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0164_RELIC", Relic = typeof(GuSeerAll0164Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0165_RELIC", Relic = typeof(GuSeerAll0165Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0166_RELIC", Relic = typeof(GuSeerAll0166Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0167_RELIC", Relic = typeof(GuSeerAll0167Relic), Dao = "生死道", Trigs = new[] { SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.Revive, 0.5f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0168_RELIC", Relic = typeof(GuSeerAll0168Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoeEqBlock, 0f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.SideTurnEnd, new[] { new SeerAct(SeerOp.DamageAllFoeEqBlock, 0f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0169_RELIC", Relic = typeof(GuSeerAll0169Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0170_RELIC", Relic = typeof(GuSeerAll0170Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 2f, SeerCond.Always), new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0171_RELIC", Relic = typeof(GuSeerAll0171Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0172_RELIC", Relic = typeof(GuSeerAll0172Relic), Dao = "剑道", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.ReplayRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0173_RELIC", Relic = typeof(GuSeerAll0173Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.ReplayRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0174_RELIC", Relic = typeof(GuSeerAll0174Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0175_RELIC", Relic = typeof(GuSeerAll0175Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0176_RELIC", Relic = typeof(GuSeerAll0176Relic), Dao = "力道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0177_RELIC", Relic = typeof(GuSeerAll0177Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0178_RELIC", Relic = typeof(GuSeerAll0178Relic), Dao = "智道", Trigs = new[] { SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0179_RELIC", Relic = typeof(GuSeerAll0179Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0180_RELIC", Relic = typeof(GuSeerAll0180Relic), Dao = "力道", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Xianzhi") } },
        new SeerDef { Id = "GU_SEER_ALL_0181_RELIC", Relic = typeof(GuSeerAll0181Relic), Dao = "力道", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Sudu") } },
        new SeerDef { Id = "GU_SEER_ALL_0182_RELIC", Relic = typeof(GuSeerAll0182Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0183_RELIC", Relic = typeof(GuSeerAll0183Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0184_RELIC", Relic = typeof(GuSeerAll0184Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardPlayed, SeerTrig.CardDrawn, SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0185_RELIC", Relic = typeof(GuSeerAll0185Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0186_RELIC", Relic = typeof(GuSeerAll0186Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0187_RELIC", Relic = typeof(GuSeerAll0187Relic), Dao = "力道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.CardIsAttack, "Xianzhi") } },
        new SeerDef { Id = "GU_SEER_ALL_0188_RELIC", Relic = typeof(GuSeerAll0188Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0189_RELIC", Relic = typeof(GuSeerAll0189Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.CombatEnd }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0190_RELIC", Relic = typeof(GuSeerAll0190Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0191_RELIC", Relic = typeof(GuSeerAll0191Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0192_RELIC", Relic = typeof(GuSeerAll0192Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0193_RELIC", Relic = typeof(GuSeerAll0193Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0194_RELIC", Relic = typeof(GuSeerAll0194Relic), Dao = "智道", Trigs = new[] { SeerTrig.DamageReceived, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0195_RELIC", Relic = typeof(GuSeerAll0195Relic), Dao = "智道", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.RitualSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0196_RELIC", Relic = typeof(GuSeerAll0196Relic), Dao = "暗道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.NamedPowerFoe, 2f, SeerCond.Always, "Sleep") } },
        new SeerDef { Id = "GU_SEER_ALL_0197_RELIC", Relic = typeof(GuSeerAll0197Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.ForgeSelf, 5f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0198_RELIC", Relic = typeof(GuSeerAll0198Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0199_RELIC", Relic = typeof(GuSeerAll0199Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0200_RELIC", Relic = typeof(GuSeerAll0200Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0201_RELIC", Relic = typeof(GuSeerAll0201Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0202_RELIC", Relic = typeof(GuSeerAll0202Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0203_RELIC", Relic = typeof(GuSeerAll0203Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0204_RELIC", Relic = typeof(GuSeerAll0204Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0205_RELIC", Relic = typeof(GuSeerAll0205Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0206_RELIC", Relic = typeof(GuSeerAll0206Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0207_RELIC", Relic = typeof(GuSeerAll0207Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0208_RELIC", Relic = typeof(GuSeerAll0208Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0209_RELIC", Relic = typeof(GuSeerAll0209Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0210_RELIC", Relic = typeof(GuSeerAll0210Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0211_RELIC", Relic = typeof(GuSeerAll0211Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0212_RELIC", Relic = typeof(GuSeerAll0212Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0213_RELIC", Relic = typeof(GuSeerAll0213Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0214_RELIC", Relic = typeof(GuSeerAll0214Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0215_RELIC", Relic = typeof(GuSeerAll0215Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.KeywordEternal, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0216_RELIC", Relic = typeof(GuSeerAll0216Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0217_RELIC", Relic = typeof(GuSeerAll0217Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0218_RELIC", Relic = typeof(GuSeerAll0218Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0219_RELIC", Relic = typeof(GuSeerAll0219Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0220_RELIC", Relic = typeof(GuSeerAll0220Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0221_RELIC", Relic = typeof(GuSeerAll0221Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0222_RELIC", Relic = typeof(GuSeerAll0222Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0223_RELIC", Relic = typeof(GuSeerAll0223Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0224_RELIC", Relic = typeof(GuSeerAll0224Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0225_RELIC", Relic = typeof(GuSeerAll0225Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0226_RELIC", Relic = typeof(GuSeerAll0226Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0227_RELIC", Relic = typeof(GuSeerAll0227Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0228_RELIC", Relic = typeof(GuSeerAll0228Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0229_RELIC", Relic = typeof(GuSeerAll0229Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 1f, SeerCond.Always, "", 2) } },
        new SeerDef { Id = "GU_SEER_ALL_0230_RELIC", Relic = typeof(GuSeerAll0230Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0231_RELIC", Relic = typeof(GuSeerAll0231Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0232_RELIC", Relic = typeof(GuSeerAll0232Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0233_RELIC", Relic = typeof(GuSeerAll0233Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0234_RELIC", Relic = typeof(GuSeerAll0234Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0235_RELIC", Relic = typeof(GuSeerAll0235Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0236_RELIC", Relic = typeof(GuSeerAll0236Relic), Dao = "力道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "JinHuo"), new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "LanHuo"), new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "LvHuo"), new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "ZiHuo") } },
        new SeerDef { Id = "GU_SEER_ALL_0237_RELIC", Relic = typeof(GuSeerAll0237Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0238_RELIC", Relic = typeof(GuSeerAll0238Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0239_RELIC", Relic = typeof(GuSeerAll0239Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0240_RELIC", Relic = typeof(GuSeerAll0240Relic), Dao = "力道", Trigs = new[] { SeerTrig.Obtain, SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 2f, SeerCond.Always), new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Xianzhi") }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.Obtain, new[] { new SeerAct(SeerOp.AddCurseCard, 2f, SeerCond.Always) } }, { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Xianzhi") } } } },
        new SeerDef { Id = "GU_SEER_ALL_0241_RELIC", Relic = typeof(GuSeerAll0241Relic), Dao = "人道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0242_RELIC", Relic = typeof(GuSeerAll0242Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0243_RELIC", Relic = typeof(GuSeerAll0243Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0244_RELIC", Relic = typeof(GuSeerAll0244Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0245_RELIC", Relic = typeof(GuSeerAll0245Relic), Dao = "运道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0246_RELIC", Relic = typeof(GuSeerAll0246Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0247_RELIC", Relic = typeof(GuSeerAll0247Relic), Dao = "毒道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.PoisonFoe, 1f, SeerCond.CardIsStatus), new SeerAct(SeerOp.PoisonFoe, 1f, SeerCond.CardIsCurse) } },
        new SeerDef { Id = "GU_SEER_ALL_0248_RELIC", Relic = typeof(GuSeerAll0248Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0249_RELIC", Relic = typeof(GuSeerAll0249Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0250_RELIC", Relic = typeof(GuSeerAll0250Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0251_RELIC", Relic = typeof(GuSeerAll0251Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 4f, SeerCond.Always, "Imbued") } },
        new SeerDef { Id = "GU_SEER_ALL_0252_RELIC", Relic = typeof(GuSeerAll0252Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0253_RELIC", Relic = typeof(GuSeerAll0253Relic), Dao = "", Trigs = new[] { SeerTrig.RoomEntered, SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.MapUnknownToTreasure, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0254_RELIC", Relic = typeof(GuSeerAll0254Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0255_RELIC", Relic = typeof(GuSeerAll0255Relic), Dao = "金道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0256_RELIC", Relic = typeof(GuSeerAll0256Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0257_RELIC", Relic = typeof(GuSeerAll0257Relic), Dao = "暗道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerFoe, 1f, SeerCond.CardIsPower, "Ma") } },
        new SeerDef { Id = "GU_SEER_ALL_0258_RELIC", Relic = typeof(GuSeerAll0258Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 3f, SeerCond.CardIsAttack, "", 2) } },
        new SeerDef { Id = "GU_SEER_ALL_0259_RELIC", Relic = typeof(GuSeerAll0259Relic), Dao = "力道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.StrFoe, 1f, SeerCond.CardIsAttack) } },
        new SeerDef { Id = "GU_SEER_ALL_0260_RELIC", Relic = typeof(GuSeerAll0260Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0261_RELIC", Relic = typeof(GuSeerAll0261Relic), Dao = "暗道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 2f, SeerCond.Always), new SeerAct(SeerOp.DexFoe, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0262_RELIC", Relic = typeof(GuSeerAll0262Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.AutoPlaySovereignBlade, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0263_RELIC", Relic = typeof(GuSeerAll0263Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.ChannelOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0264_RELIC", Relic = typeof(GuSeerAll0264Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0265_RELIC", Relic = typeof(GuSeerAll0265Relic), Dao = "剑道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0266_RELIC", Relic = typeof(GuSeerAll0266Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0267_RELIC", Relic = typeof(GuSeerAll0267Relic), Dao = "", Trigs = new[] { SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0268_RELIC", Relic = typeof(GuSeerAll0268Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always, "", 3) } },
        new SeerDef { Id = "GU_SEER_ALL_0269_RELIC", Relic = typeof(GuSeerAll0269Relic), Dao = "智道", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0270_RELIC", Relic = typeof(GuSeerAll0270Relic), Dao = "力道", Trigs = new[] { SeerTrig.CombatEnd, SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always), new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always), new SeerAct(SeerOp.DexSelf, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CombatEnd, new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } }, { SeerTrig.CombatStart, new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always), new SeerAct(SeerOp.DexSelf, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0271_RELIC", Relic = typeof(GuSeerAll0271Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.ForgeSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0272_RELIC", Relic = typeof(GuSeerAll0272Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.CardIsCurse) } },
        new SeerDef { Id = "GU_SEER_ALL_0273_RELIC", Relic = typeof(GuSeerAll0273Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0274_RELIC", Relic = typeof(GuSeerAll0274Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0275_RELIC", Relic = typeof(GuSeerAll0275Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0276_RELIC", Relic = typeof(GuSeerAll0276Relic), Dao = "气道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0277_RELIC", Relic = typeof(GuSeerAll0277Relic), Dao = "力道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.CardIsAttack, "FreeAttack", 10) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CardPlayed, new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.CardIsAttack, "FreeAttack", 10) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0278_RELIC", Relic = typeof(GuSeerAll0278Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0279_RELIC", Relic = typeof(GuSeerAll0279Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0280_RELIC", Relic = typeof(GuSeerAll0280Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.KeywordEthereal, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0281_RELIC", Relic = typeof(GuSeerAll0281Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.KeywordInnate, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0282_RELIC", Relic = typeof(GuSeerAll0282Relic), Dao = "剑道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0283_RELIC", Relic = typeof(GuSeerAll0283Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0284_RELIC", Relic = typeof(GuSeerAll0284Relic), Dao = "运道", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0285_RELIC", Relic = typeof(GuSeerAll0285Relic), Dao = "", Trigs = new[] { SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.MapUnknownToRestSite, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0286_RELIC", Relic = typeof(GuSeerAll0286Relic), Dao = "气道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0287_RELIC", Relic = typeof(GuSeerAll0287Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddPowerCard, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0288_RELIC", Relic = typeof(GuSeerAll0288Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0289_RELIC", Relic = typeof(GuSeerAll0289Relic), Dao = "气道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0290_RELIC", Relic = typeof(GuSeerAll0290Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0291_RELIC", Relic = typeof(GuSeerAll0291Relic), Dao = "金道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0292_RELIC", Relic = typeof(GuSeerAll0292Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0293_RELIC", Relic = typeof(GuSeerAll0293Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddSkillCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0294_RELIC", Relic = typeof(GuSeerAll0294Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAttackCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0295_RELIC", Relic = typeof(GuSeerAll0295Relic), Dao = "剑道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0296_RELIC", Relic = typeof(GuSeerAll0296Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.HandLimitUp, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0297_RELIC", Relic = typeof(GuSeerAll0297Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0298_RELIC", Relic = typeof(GuSeerAll0298Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0299_RELIC", Relic = typeof(GuSeerAll0299Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0300_RELIC", Relic = typeof(GuSeerAll0300Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0301_RELIC", Relic = typeof(GuSeerAll0301Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0302_RELIC", Relic = typeof(GuSeerAll0302Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0303_RELIC", Relic = typeof(GuSeerAll0303Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 0f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0304_RELIC", Relic = typeof(GuSeerAll0304Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart, SeerTrig.CardPlayed, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0305_RELIC", Relic = typeof(GuSeerAll0305Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0306_RELIC", Relic = typeof(GuSeerAll0306Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 2f, SeerCond.Always), new SeerAct(SeerOp.AddCardToHand, 2f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CombatStart, new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 2f, SeerCond.Always) } }, { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.AddCardToHand, 2f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0307_RELIC", Relic = typeof(GuSeerAll0307Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0308_RELIC", Relic = typeof(GuSeerAll0308Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0309_RELIC", Relic = typeof(GuSeerAll0309Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0310_RELIC", Relic = typeof(GuSeerAll0310Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0311_RELIC", Relic = typeof(GuSeerAll0311Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0312_RELIC", Relic = typeof(GuSeerAll0312Relic), Dao = "智道", Trigs = new[] { SeerTrig.RestHeal }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always, "", 2) } },
        new SeerDef { Id = "GU_SEER_ALL_0313_RELIC", Relic = typeof(GuSeerAll0313Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always, "", 3) } },
        new SeerDef { Id = "GU_SEER_ALL_0314_RELIC", Relic = typeof(GuSeerAll0314Relic), Dao = "生死道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0315_RELIC", Relic = typeof(GuSeerAll0315Relic), Dao = "剑道", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0316_RELIC", Relic = typeof(GuSeerAll0316Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0317_RELIC", Relic = typeof(GuSeerAll0317Relic), Dao = "力道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Moran"), new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Moran") }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CombatStart, new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Moran") } }, { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Moran") } } } },
        new SeerDef { Id = "GU_SEER_ALL_0318_RELIC", Relic = typeof(GuSeerAll0318Relic), Dao = "力道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0319_RELIC", Relic = typeof(GuSeerAll0319Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0320_RELIC", Relic = typeof(GuSeerAll0320Relic), Dao = "力道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 2f, SeerCond.Always), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0321_RELIC", Relic = typeof(GuSeerAll0321Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0322_RELIC", Relic = typeof(GuSeerAll0322Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0323_RELIC", Relic = typeof(GuSeerAll0323Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0324_RELIC", Relic = typeof(GuSeerAll0324Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0325_RELIC", Relic = typeof(GuSeerAll0325Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0326_RELIC", Relic = typeof(GuSeerAll0326Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddOrbSlots, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0327_RELIC", Relic = typeof(GuSeerAll0327Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerFoe, 1f, SeerCond.Always, "Shrink") } },
        new SeerDef { Id = "GU_SEER_ALL_0328_RELIC", Relic = typeof(GuSeerAll0328Relic), Dao = "智道", Trigs = new[] { SeerTrig.RestHeal }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0329_RELIC", Relic = typeof(GuSeerAll0329Relic), Dao = "气道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0330_RELIC", Relic = typeof(GuSeerAll0330Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0331_RELIC", Relic = typeof(GuSeerAll0331Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 0f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0332_RELIC", Relic = typeof(GuSeerAll0332Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0333_RELIC", Relic = typeof(GuSeerAll0333Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0334_RELIC", Relic = typeof(GuSeerAll0334Relic), Dao = "运道", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0335_RELIC", Relic = typeof(GuSeerAll0335Relic), Dao = "智道", Trigs = new[] { SeerTrig.HpChanged }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0336_RELIC", Relic = typeof(GuSeerAll0336Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0337_RELIC", Relic = typeof(GuSeerAll0337Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0338_RELIC", Relic = typeof(GuSeerAll0338Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0339_RELIC", Relic = typeof(GuSeerAll0339Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0340_RELIC", Relic = typeof(GuSeerAll0340Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0341_RELIC", Relic = typeof(GuSeerAll0341Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0342_RELIC", Relic = typeof(GuSeerAll0342Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0343_RELIC", Relic = typeof(GuSeerAll0343Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0344_RELIC", Relic = typeof(GuSeerAll0344Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0345_RELIC", Relic = typeof(GuSeerAll0345Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0346_RELIC", Relic = typeof(GuSeerAll0346Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Nightmare") } },
        new SeerDef { Id = "GU_SEER_ALL_0347_RELIC", Relic = typeof(GuSeerAll0347Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0348_RELIC", Relic = typeof(GuSeerAll0348Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0349_RELIC", Relic = typeof(GuSeerAll0349Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.ChannelOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0350_RELIC", Relic = typeof(GuSeerAll0350Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0351_RELIC", Relic = typeof(GuSeerAll0351Relic), Dao = "剑道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0352_RELIC", Relic = typeof(GuSeerAll0352Relic), Dao = "人道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 4f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0353_RELIC", Relic = typeof(GuSeerAll0353Relic), Dao = "运道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0354_RELIC", Relic = typeof(GuSeerAll0354Relic), Dao = "人道", Trigs = new[] { SeerTrig.DamageReceived, SeerTrig.CombatEnd, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0355_RELIC", Relic = typeof(GuSeerAll0355Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0356_RELIC", Relic = typeof(GuSeerAll0356Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0357_RELIC", Relic = typeof(GuSeerAll0357Relic), Dao = "", Trigs = new[] { SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0358_RELIC", Relic = typeof(GuSeerAll0358Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0359_RELIC", Relic = typeof(GuSeerAll0359Relic), Dao = "剑道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0360_RELIC", Relic = typeof(GuSeerAll0360Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0361_RELIC", Relic = typeof(GuSeerAll0361Relic), Dao = "金道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.ForgeSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0362_RELIC", Relic = typeof(GuSeerAll0362Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0363_RELIC", Relic = typeof(GuSeerAll0363Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0364_RELIC", Relic = typeof(GuSeerAll0364Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0365_RELIC", Relic = typeof(GuSeerAll0365Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Xianzhi"), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Xianzhi") } }, { SeerTrig.CardPlayed, new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0366_RELIC", Relic = typeof(GuSeerAll0366Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0367_RELIC", Relic = typeof(GuSeerAll0367Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0368_RELIC", Relic = typeof(GuSeerAll0368Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0369_RELIC", Relic = typeof(GuSeerAll0369Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0370_RELIC", Relic = typeof(GuSeerAll0370Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0371_RELIC", Relic = typeof(GuSeerAll0371Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0372_RELIC", Relic = typeof(GuSeerAll0372Relic), Dao = "", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.StarSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0373_RELIC", Relic = typeof(GuSeerAll0373Relic), Dao = "木道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.ThornsSelf, 3f, SeerCond.Always), new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0374_RELIC", Relic = typeof(GuSeerAll0374Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0375_RELIC", Relic = typeof(GuSeerAll0375Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0376_RELIC", Relic = typeof(GuSeerAll0376Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0377_RELIC", Relic = typeof(GuSeerAll0377Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0378_RELIC", Relic = typeof(GuSeerAll0378Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0379_RELIC", Relic = typeof(GuSeerAll0379Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0380_RELIC", Relic = typeof(GuSeerAll0380Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0381_RELIC", Relic = typeof(GuSeerAll0381Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0382_RELIC", Relic = typeof(GuSeerAll0382Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0383_RELIC", Relic = typeof(GuSeerAll0383Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0384_RELIC", Relic = typeof(GuSeerAll0384Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0385_RELIC", Relic = typeof(GuSeerAll0385Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0386_RELIC", Relic = typeof(GuSeerAll0386Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0387_RELIC", Relic = typeof(GuSeerAll0387Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0388_RELIC", Relic = typeof(GuSeerAll0388Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0389_RELIC", Relic = typeof(GuSeerAll0389Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0390_RELIC", Relic = typeof(GuSeerAll0390Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0391_RELIC", Relic = typeof(GuSeerAll0391Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0392_RELIC", Relic = typeof(GuSeerAll0392Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0393_RELIC", Relic = typeof(GuSeerAll0393Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0394_RELIC", Relic = typeof(GuSeerAll0394Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0395_RELIC", Relic = typeof(GuSeerAll0395Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0396_RELIC", Relic = typeof(GuSeerAll0396Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0397_RELIC", Relic = typeof(GuSeerAll0397Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0398_RELIC", Relic = typeof(GuSeerAll0398Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain, SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always), new SeerAct(SeerOp.AddCardToDeck, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.Obtain, new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } }, { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.AddCardToDeck, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0399_RELIC", Relic = typeof(GuSeerAll0399Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0400_RELIC", Relic = typeof(GuSeerAll0400Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 3f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 5f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0401_RELIC", Relic = typeof(GuSeerAll0401Relic), Dao = "金道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0402_RELIC", Relic = typeof(GuSeerAll0402Relic), Dao = "人道", Trigs = new[] { SeerTrig.CardRemoved }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0403_RELIC", Relic = typeof(GuSeerAll0403Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Vigor") } },
        new SeerDef { Id = "GU_SEER_ALL_0404_RELIC", Relic = typeof(GuSeerAll0404Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0405_RELIC", Relic = typeof(GuSeerAll0405Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0406_RELIC", Relic = typeof(GuSeerAll0406Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0407_RELIC", Relic = typeof(GuSeerAll0407Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0408_RELIC", Relic = typeof(GuSeerAll0408Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0409_RELIC", Relic = typeof(GuSeerAll0409Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.CardIsAttack, "", 1) } },
        new SeerDef { Id = "GU_SEER_ALL_0410_RELIC", Relic = typeof(GuSeerAll0410Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0411_RELIC", Relic = typeof(GuSeerAll0411Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.VulnFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0412_RELIC", Relic = typeof(GuSeerAll0412Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0413_RELIC", Relic = typeof(GuSeerAll0413Relic), Dao = "", Trigs = new[] { SeerTrig.HpChanged }, Acts = new[] { new SeerAct(SeerOp.HpLossCap, 20f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0414_RELIC", Relic = typeof(GuSeerAll0414Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Swift") } },
        new SeerDef { Id = "GU_SEER_ALL_0415_RELIC", Relic = typeof(GuSeerAll0415Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 5f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0416_RELIC", Relic = typeof(GuSeerAll0416Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.DexSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0417_RELIC", Relic = typeof(GuSeerAll0417Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0418_RELIC", Relic = typeof(GuSeerAll0418Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0419_RELIC", Relic = typeof(GuSeerAll0419Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain, SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 1f, SeerCond.Always), new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.Obtain, new[] { new SeerAct(SeerOp.RemoveRandomCards, 1f, SeerCond.Always) } }, { SeerTrig.Shuffle, new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0420_RELIC", Relic = typeof(GuSeerAll0420Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.DuplicateDeckAdd, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0421_RELIC", Relic = typeof(GuSeerAll0421Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0422_RELIC", Relic = typeof(GuSeerAll0422Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0423_RELIC", Relic = typeof(GuSeerAll0423Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0424_RELIC", Relic = typeof(GuSeerAll0424Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0425_RELIC", Relic = typeof(GuSeerAll0425Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0426_RELIC", Relic = typeof(GuSeerAll0426Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0427_RELIC", Relic = typeof(GuSeerAll0427Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0428_RELIC", Relic = typeof(GuSeerAll0428Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.CardPlayed }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0429_RELIC", Relic = typeof(GuSeerAll0429Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0430_RELIC", Relic = typeof(GuSeerAll0430Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0431_RELIC", Relic = typeof(GuSeerAll0431Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Draw, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0432_RELIC", Relic = typeof(GuSeerAll0432Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0433_RELIC", Relic = typeof(GuSeerAll0433Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0434_RELIC", Relic = typeof(GuSeerAll0434Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0435_RELIC", Relic = typeof(GuSeerAll0435Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always, "", 5) } },
        new SeerDef { Id = "GU_SEER_ALL_0436_RELIC", Relic = typeof(GuSeerAll0436Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0437_RELIC", Relic = typeof(GuSeerAll0437Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.ThornsSelf, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0438_RELIC", Relic = typeof(GuSeerAll0438Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0439_RELIC", Relic = typeof(GuSeerAll0439Relic), Dao = "", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0440_RELIC", Relic = typeof(GuSeerAll0440Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0441_RELIC", Relic = typeof(GuSeerAll0441Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0442_RELIC", Relic = typeof(GuSeerAll0442Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0443_RELIC", Relic = typeof(GuSeerAll0443Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0444_RELIC", Relic = typeof(GuSeerAll0444Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0445_RELIC", Relic = typeof(GuSeerAll0445Relic), Dao = "", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.Draw, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0446_RELIC", Relic = typeof(GuSeerAll0446Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0447_RELIC", Relic = typeof(GuSeerAll0447Relic), Dao = "", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0448_RELIC", Relic = typeof(GuSeerAll0448Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0449_RELIC", Relic = typeof(GuSeerAll0449Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0450_RELIC", Relic = typeof(GuSeerAll0450Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0451_RELIC", Relic = typeof(GuSeerAll0451Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0452_RELIC", Relic = typeof(GuSeerAll0452Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0453_RELIC", Relic = typeof(GuSeerAll0453Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0454_RELIC", Relic = typeof(GuSeerAll0454Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.ChannelOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0455_RELIC", Relic = typeof(GuSeerAll0455Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0456_RELIC", Relic = typeof(GuSeerAll0456Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0457_RELIC", Relic = typeof(GuSeerAll0457Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0458_RELIC", Relic = typeof(GuSeerAll0458Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0459_RELIC", Relic = typeof(GuSeerAll0459Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.FocusSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0460_RELIC", Relic = typeof(GuSeerAll0460Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0461_RELIC", Relic = typeof(GuSeerAll0461Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0462_RELIC", Relic = typeof(GuSeerAll0462Relic), Dao = "", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.HpLossSelf, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0463_RELIC", Relic = typeof(GuSeerAll0463Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0464_RELIC", Relic = typeof(GuSeerAll0464Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0465_RELIC", Relic = typeof(GuSeerAll0465Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0466_RELIC", Relic = typeof(GuSeerAll0466Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HpLossSelf, 9f, SeerCond.Always), new SeerAct(SeerOp.AddAnyCard, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0467_RELIC", Relic = typeof(GuSeerAll0467Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.StarSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0468_RELIC", Relic = typeof(GuSeerAll0468Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.StarSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0469_RELIC", Relic = typeof(GuSeerAll0469Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCardToDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0470_RELIC", Relic = typeof(GuSeerAll0470Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0471_RELIC", Relic = typeof(GuSeerAll0471Relic), Dao = "", Trigs = new[] { SeerTrig.RestHeal }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0472_RELIC", Relic = typeof(GuSeerAll0472Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0473_RELIC", Relic = typeof(GuSeerAll0473Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0474_RELIC", Relic = typeof(GuSeerAll0474Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0475_RELIC", Relic = typeof(GuSeerAll0475Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Imbued") } },
        new SeerDef { Id = "GU_SEER_ALL_0476_RELIC", Relic = typeof(GuSeerAll0476Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0477_RELIC", Relic = typeof(GuSeerAll0477Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.EvokeOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0478_RELIC", Relic = typeof(GuSeerAll0478Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0479_RELIC", Relic = typeof(GuSeerAll0479Relic), Dao = "", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0480_RELIC", Relic = typeof(GuSeerAll0480Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0481_RELIC", Relic = typeof(GuSeerAll0481Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0482_RELIC", Relic = typeof(GuSeerAll0482Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0483_RELIC", Relic = typeof(GuSeerAll0483Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always, "", 1) } },
        new SeerDef { Id = "GU_SEER_ALL_0484_RELIC", Relic = typeof(GuSeerAll0484Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0485_RELIC", Relic = typeof(GuSeerAll0485Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0486_RELIC", Relic = typeof(GuSeerAll0486Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0487_RELIC", Relic = typeof(GuSeerAll0487Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.BlockZero) } },
        new SeerDef { Id = "GU_SEER_ALL_0488_RELIC", Relic = typeof(GuSeerAll0488Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0489_RELIC", Relic = typeof(GuSeerAll0489Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>(), DmgMods = new[] { new SeerDmgMod(SeerDmgKind.FlatIfCardNameContains, 1f, "打击") } },
        new SeerDef { Id = "GU_SEER_ALL_0490_RELIC", Relic = typeof(GuSeerAll0490Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0491_RELIC", Relic = typeof(GuSeerAll0491Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.ForgeSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0492_RELIC", Relic = typeof(GuSeerAll0492Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0493_RELIC", Relic = typeof(GuSeerAll0493Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0494_RELIC", Relic = typeof(GuSeerAll0494Relic), Dao = "", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0495_RELIC", Relic = typeof(GuSeerAll0495Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HpLossSelf, 3f, SeerCond.Always), new SeerAct(SeerOp.UpgradeRandomInDeck, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0496_RELIC", Relic = typeof(GuSeerAll0496Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Nimble") } },
        new SeerDef { Id = "GU_SEER_ALL_0497_RELIC", Relic = typeof(GuSeerAll0497Relic), Dao = "", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.CardIsPower) } },
        new SeerDef { Id = "GU_SEER_ALL_0498_RELIC", Relic = typeof(GuSeerAll0498Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0499_RELIC", Relic = typeof(GuSeerAll0499Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.EnemyHpTo1, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0500_RELIC", Relic = typeof(GuSeerAll0500Relic), Dao = "", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0501_RELIC", Relic = typeof(GuSeerAll0501Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0502_RELIC", Relic = typeof(GuSeerAll0502Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0503_RELIC", Relic = typeof(GuSeerAll0503Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0504_RELIC", Relic = typeof(GuSeerAll0504Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0505_RELIC", Relic = typeof(GuSeerAll0505Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0506_RELIC", Relic = typeof(GuSeerAll0506Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0507_RELIC", Relic = typeof(GuSeerAll0507Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0508_RELIC", Relic = typeof(GuSeerAll0508Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Sharp") } },
        new SeerDef { Id = "GU_SEER_ALL_0509_RELIC", Relic = typeof(GuSeerAll0509Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0510_RELIC", Relic = typeof(GuSeerAll0510Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0511_RELIC", Relic = typeof(GuSeerAll0511Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EvokeOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0512_RELIC", Relic = typeof(GuSeerAll0512Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0513_RELIC", Relic = typeof(GuSeerAll0513Relic), Dao = "", Trigs = new[] { SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0514_RELIC", Relic = typeof(GuSeerAll0514Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.VulnFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0515_RELIC", Relic = typeof(GuSeerAll0515Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always, "", 1) } },
        new SeerDef { Id = "GU_SEER_ALL_0516_RELIC", Relic = typeof(GuSeerAll0516Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0517_RELIC", Relic = typeof(GuSeerAll0517Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DexSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0518_RELIC", Relic = typeof(GuSeerAll0518Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0519_RELIC", Relic = typeof(GuSeerAll0519Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0520_RELIC", Relic = typeof(GuSeerAll0520Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0521_RELIC", Relic = typeof(GuSeerAll0521Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.ChannelOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0522_RELIC", Relic = typeof(GuSeerAll0522Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0523_RELIC", Relic = typeof(GuSeerAll0523Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0524_RELIC", Relic = typeof(GuSeerAll0524Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0525_RELIC", Relic = typeof(GuSeerAll0525Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0526_RELIC", Relic = typeof(GuSeerAll0526Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0527_RELIC", Relic = typeof(GuSeerAll0527Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0528_RELIC", Relic = typeof(GuSeerAll0528Relic), Dao = "", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0529_RELIC", Relic = typeof(GuSeerAll0529Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0530_RELIC", Relic = typeof(GuSeerAll0530Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Adroit") } },
        new SeerDef { Id = "GU_SEER_ALL_0531_RELIC", Relic = typeof(GuSeerAll0531Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DexSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0532_RELIC", Relic = typeof(GuSeerAll0532Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0533_RELIC", Relic = typeof(GuSeerAll0533Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0534_RELIC", Relic = typeof(GuSeerAll0534Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0535_RELIC", Relic = typeof(GuSeerAll0535Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0536_RELIC", Relic = typeof(GuSeerAll0536Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0537_RELIC", Relic = typeof(GuSeerAll0537Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0538_RELIC", Relic = typeof(GuSeerAll0538Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0539_RELIC", Relic = typeof(GuSeerAll0539Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 4f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0540_RELIC", Relic = typeof(GuSeerAll0540Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0541_RELIC", Relic = typeof(GuSeerAll0541Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0542_RELIC", Relic = typeof(GuSeerAll0542Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0543_RELIC", Relic = typeof(GuSeerAll0543Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0544_RELIC", Relic = typeof(GuSeerAll0544Relic), Dao = "", Trigs = new[] { SeerTrig.ItemPurchased }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0545_RELIC", Relic = typeof(GuSeerAll0545Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0546_RELIC", Relic = typeof(GuSeerAll0546Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0547_RELIC", Relic = typeof(GuSeerAll0547Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0548_RELIC", Relic = typeof(GuSeerAll0548Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.StarSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0549_RELIC", Relic = typeof(GuSeerAll0549Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0550_RELIC", Relic = typeof(GuSeerAll0550Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0551_RELIC", Relic = typeof(GuSeerAll0551Relic), Dao = "", Trigs = new[] { SeerTrig.ItemPurchased }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0552_RELIC", Relic = typeof(GuSeerAll0552Relic), Dao = "", Trigs = new[] { SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0553_RELIC", Relic = typeof(GuSeerAll0553Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0554_RELIC", Relic = typeof(GuSeerAll0554Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0555_RELIC", Relic = typeof(GuSeerAll0555Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MerchantPriceUp, -15f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0556_RELIC", Relic = typeof(GuSeerAll0556Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0557_RELIC", Relic = typeof(GuSeerAll0557Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0558_RELIC", Relic = typeof(GuSeerAll0558Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0559_RELIC", Relic = typeof(GuSeerAll0559Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0560_RELIC", Relic = typeof(GuSeerAll0560Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0561_RELIC", Relic = typeof(GuSeerAll0561Relic), Dao = "", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.CardIsAttack) } },
        new SeerDef { Id = "GU_SEER_ALL_0562_RELIC", Relic = typeof(GuSeerAll0562Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0563_RELIC", Relic = typeof(GuSeerAll0563Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.CardIsPower, "FreePower") }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CardPlayed, new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.CardIsPower, "FreePower") } } } },
        new SeerDef { Id = "GU_SEER_ALL_0564_RELIC", Relic = typeof(GuSeerAll0564Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0565_RELIC", Relic = typeof(GuSeerAll0565Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0566_RELIC", Relic = typeof(GuSeerAll0566Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>(), DmgMods = new[] { new SeerDmgMod(SeerDmgKind.FlatIfCardEnchanted, 3f) } },
        new SeerDef { Id = "GU_SEER_ALL_0567_RELIC", Relic = typeof(GuSeerAll0567Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HpLossSelf, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0568_RELIC", Relic = typeof(GuSeerAll0568Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0569_RELIC", Relic = typeof(GuSeerAll0569Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0570_RELIC", Relic = typeof(GuSeerAll0570Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0571_RELIC", Relic = typeof(GuSeerAll0571Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0572_RELIC", Relic = typeof(GuSeerAll0572Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0573_RELIC", Relic = typeof(GuSeerAll0573Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0574_RELIC", Relic = typeof(GuSeerAll0574Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "TezcatarasEmber") } },
        new SeerDef { Id = "GU_SEER_ALL_0575_RELIC", Relic = typeof(GuSeerAll0575Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.DexSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0576_RELIC", Relic = typeof(GuSeerAll0576Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0577_RELIC", Relic = typeof(GuSeerAll0577Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0578_RELIC", Relic = typeof(GuSeerAll0578Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0579_RELIC", Relic = typeof(GuSeerAll0579Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0580_RELIC", Relic = typeof(GuSeerAll0580Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0581_RELIC", Relic = typeof(GuSeerAll0581Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0582_RELIC", Relic = typeof(GuSeerAll0582Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0583_RELIC", Relic = typeof(GuSeerAll0583Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0584_RELIC", Relic = typeof(GuSeerAll0584Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0585_RELIC", Relic = typeof(GuSeerAll0585Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0586_RELIC", Relic = typeof(GuSeerAll0586Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0587_RELIC", Relic = typeof(GuSeerAll0587Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.EnergyLeft, "EnergyNextTurn") } },
        new SeerDef { Id = "GU_SEER_ALL_0588_RELIC", Relic = typeof(GuSeerAll0588Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 3f, SeerCond.Always), new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.Obtain, new[] { new SeerAct(SeerOp.RemoveRandomCards, 3f, SeerCond.Always) } }, { SeerTrig.CombatEnd, new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0589_RELIC", Relic = typeof(GuSeerAll0589Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0590_RELIC", Relic = typeof(GuSeerAll0590Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 0f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0591_RELIC", Relic = typeof(GuSeerAll0591Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.RoomIsBoss) } },
        new SeerDef { Id = "GU_SEER_ALL_0592_RELIC", Relic = typeof(GuSeerAll0592Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 2f, SeerCond.Always), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0593_RELIC", Relic = typeof(GuSeerAll0593Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>(), DmgMods = new[] { new SeerDmgMod(SeerDmgKind.PctBoostTargetVulnerable, 16.6667f) } },
        new SeerDef { Id = "GU_SEER_ALL_0594_RELIC", Relic = typeof(GuSeerAll0594Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0595_RELIC", Relic = typeof(GuSeerAll0595Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0596_RELIC", Relic = typeof(GuSeerAll0596Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0597_RELIC", Relic = typeof(GuSeerAll0597Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0598_RELIC", Relic = typeof(GuSeerAll0598Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0599_RELIC", Relic = typeof(GuSeerAll0599Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0600_RELIC", Relic = typeof(GuSeerAll0600Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0601_RELIC", Relic = typeof(GuSeerAll0601Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0602_RELIC", Relic = typeof(GuSeerAll0602Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0603_RELIC", Relic = typeof(GuSeerAll0603Relic), Dao = "", Trigs = new[] { SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0604_RELIC", Relic = typeof(GuSeerAll0604Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0605_RELIC", Relic = typeof(GuSeerAll0605Relic), Dao = "", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0606_RELIC", Relic = typeof(GuSeerAll0606Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0607_RELIC", Relic = typeof(GuSeerAll0607Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.PotionSlotUp, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0608_RELIC", Relic = typeof(GuSeerAll0608Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0609_RELIC", Relic = typeof(GuSeerAll0609Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0610_RELIC", Relic = typeof(GuSeerAll0610Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 2f, SeerCond.Always), new SeerAct(SeerOp.HpLossSelf, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0611_RELIC", Relic = typeof(GuSeerAll0611Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0612_RELIC", Relic = typeof(GuSeerAll0612Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0613_RELIC", Relic = typeof(GuSeerAll0613Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0614_RELIC", Relic = typeof(GuSeerAll0614Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0615_RELIC", Relic = typeof(GuSeerAll0615Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Momentum") } },
        new SeerDef { Id = "GU_SEER_ALL_0616_RELIC", Relic = typeof(GuSeerAll0616Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0617_RELIC", Relic = typeof(GuSeerAll0617Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0618_RELIC", Relic = typeof(GuSeerAll0618Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.UpgradePlayedCard, 1f, SeerCond.CardIsAttackOrSkill) } },
        new SeerDef { Id = "GU_SEER_ALL_0619_RELIC", Relic = typeof(GuSeerAll0619Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0620_RELIC", Relic = typeof(GuSeerAll0620Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 3f, SeerCond.HpPctBelow50) } },
        new SeerDef { Id = "GU_SEER_ALL_0621_RELIC", Relic = typeof(GuSeerAll0621Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0622_RELIC", Relic = typeof(GuSeerAll0622Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0623_RELIC", Relic = typeof(GuSeerAll0623Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0624_RELIC", Relic = typeof(GuSeerAll0624Relic), Dao = "", Trigs = new[] { SeerTrig.ItemPurchased }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0625_RELIC", Relic = typeof(GuSeerAll0625Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "RetainHand") } },
        new SeerDef { Id = "GU_SEER_ALL_0626_RELIC", Relic = typeof(GuSeerAll0626Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0627_RELIC", Relic = typeof(GuSeerAll0627Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0628_RELIC", Relic = typeof(GuSeerAll0628Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0629_RELIC", Relic = typeof(GuSeerAll0629Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.HpLossSelf, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0630_RELIC", Relic = typeof(GuSeerAll0630Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0631_RELIC", Relic = typeof(GuSeerAll0631Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0632_RELIC", Relic = typeof(GuSeerAll0632Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddOrbSlots, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0633_RELIC", Relic = typeof(GuSeerAll0633Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "RetainHand") } },
        new SeerDef { Id = "GU_SEER_ALL_0634_RELIC", Relic = typeof(GuSeerAll0634Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0635_RELIC", Relic = typeof(GuSeerAll0635Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0636_RELIC", Relic = typeof(GuSeerAll0636Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0637_RELIC", Relic = typeof(GuSeerAll0637Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0638_RELIC", Relic = typeof(GuSeerAll0638Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0639_RELIC", Relic = typeof(GuSeerAll0639Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0640_RELIC", Relic = typeof(GuSeerAll0640Relic), Dao = "", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.HpLossSelf, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0641_RELIC", Relic = typeof(GuSeerAll0641Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0642_RELIC", Relic = typeof(GuSeerAll0642Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0643_RELIC", Relic = typeof(GuSeerAll0643Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0644_RELIC", Relic = typeof(GuSeerAll0644Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0645_RELIC", Relic = typeof(GuSeerAll0645Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0646_RELIC", Relic = typeof(GuSeerAll0646Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0647_RELIC", Relic = typeof(GuSeerAll0647Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0648_RELIC", Relic = typeof(GuSeerAll0648Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0649_RELIC", Relic = typeof(GuSeerAll0649Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.PoisonFoe, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0650_RELIC", Relic = typeof(GuSeerAll0650Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0651_RELIC", Relic = typeof(GuSeerAll0651Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0652_RELIC", Relic = typeof(GuSeerAll0652Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0653_RELIC", Relic = typeof(GuSeerAll0653Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0654_RELIC", Relic = typeof(GuSeerAll0654Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0655_RELIC", Relic = typeof(GuSeerAll0655Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0656_RELIC", Relic = typeof(GuSeerAll0656Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0657_RELIC", Relic = typeof(GuSeerAll0657Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0658_RELIC", Relic = typeof(GuSeerAll0658Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0659_RELIC", Relic = typeof(GuSeerAll0659Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Barricade") } },
        new SeerDef { Id = "GU_SEER_ALL_0660_RELIC", Relic = typeof(GuSeerAll0660Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0661_RELIC", Relic = typeof(GuSeerAll0661Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always, "", 3) } },
        new SeerDef { Id = "GU_SEER_ALL_0662_RELIC", Relic = typeof(GuSeerAll0662Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.ChannelOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0663_RELIC", Relic = typeof(GuSeerAll0663Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0664_RELIC", Relic = typeof(GuSeerAll0664Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0665_RELIC", Relic = typeof(GuSeerAll0665Relic), Dao = "", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0666_RELIC", Relic = typeof(GuSeerAll0666Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0667_RELIC", Relic = typeof(GuSeerAll0667Relic), Dao = "", Trigs = new[] { SeerTrig.ItemPurchased }, Acts = new[] { new SeerAct(SeerOp.MerchantPriceUp, -10f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0668_RELIC", Relic = typeof(GuSeerAll0668Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Duplication") } },
        new SeerDef { Id = "GU_SEER_ALL_0669_RELIC", Relic = typeof(GuSeerAll0669Relic), Dao = "", Trigs = new[] { SeerTrig.CardDiscarded }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0670_RELIC", Relic = typeof(GuSeerAll0670Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0671_RELIC", Relic = typeof(GuSeerAll0671Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0672_RELIC", Relic = typeof(GuSeerAll0672Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0673_RELIC", Relic = typeof(GuSeerAll0673Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0674_RELIC", Relic = typeof(GuSeerAll0674Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0675_RELIC", Relic = typeof(GuSeerAll0675Relic), Dao = "", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.CardIsSkill) } },
        new SeerDef { Id = "GU_SEER_ALL_0676_RELIC", Relic = typeof(GuSeerAll0676Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0677_RELIC", Relic = typeof(GuSeerAll0677Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Instinct") } },
        new SeerDef { Id = "GU_SEER_ALL_0678_RELIC", Relic = typeof(GuSeerAll0678Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = new[] { new SeerAct(SeerOp.HpLossReduce, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0679_RELIC", Relic = typeof(GuSeerAll0679Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0680_RELIC", Relic = typeof(GuSeerAll0680Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.PoisonFoe, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0681_RELIC", Relic = typeof(GuSeerAll0681Relic), Dao = "", Trigs = new[] { SeerTrig.HandEmptied }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0682_RELIC", Relic = typeof(GuSeerAll0682Relic), Dao = "", Trigs = new[] { SeerTrig.HpChanged }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0683_RELIC", Relic = typeof(GuSeerAll0683Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0684_RELIC", Relic = typeof(GuSeerAll0684Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0685_RELIC", Relic = typeof(GuSeerAll0685Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0686_RELIC", Relic = typeof(GuSeerAll0686Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0687_RELIC", Relic = typeof(GuSeerAll0687Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0688_RELIC", Relic = typeof(GuSeerAll0688Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0689_RELIC", Relic = typeof(GuSeerAll0689Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0690_RELIC", Relic = typeof(GuSeerAll0690Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0691_RELIC", Relic = typeof(GuSeerAll0691Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>(), DmgMods = new[] { new SeerDmgMod(SeerDmgKind.PctIfCardNameContains, 100f, "仆从") } },
        new SeerDef { Id = "GU_SEER_ALL_0692_RELIC", Relic = typeof(GuSeerAll0692Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0693_RELIC", Relic = typeof(GuSeerAll0693Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0694_RELIC", Relic = typeof(GuSeerAll0694Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0695_RELIC", Relic = typeof(GuSeerAll0695Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0696_RELIC", Relic = typeof(GuSeerAll0696Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.GainPotion, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0697_RELIC", Relic = typeof(GuSeerAll0697Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0698_RELIC", Relic = typeof(GuSeerAll0698Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0699_RELIC", Relic = typeof(GuSeerAll0699Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0700_RELIC", Relic = typeof(GuSeerAll0700Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0701_RELIC", Relic = typeof(GuSeerAll0701Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0702_RELIC", Relic = typeof(GuSeerAll0702Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0703_RELIC", Relic = typeof(GuSeerAll0703Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0704_RELIC", Relic = typeof(GuSeerAll0704Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0705_RELIC", Relic = typeof(GuSeerAll0705Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0706_RELIC", Relic = typeof(GuSeerAll0706Relic), Dao = "智道", Trigs = new[] { SeerTrig.RestHeal }, Acts = new[] { new SeerAct(SeerOp.StarSelf, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0707_RELIC", Relic = typeof(GuSeerAll0707Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.StarSelf, 1f, SeerCond.Always, "", 3) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CardPlayed, new[] { new SeerAct(SeerOp.StarSelf, 1f, SeerCond.Always, "", 3) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0708_RELIC", Relic = typeof(GuSeerAll0708Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0709_RELIC", Relic = typeof(GuSeerAll0709Relic), Dao = "金道", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0710_RELIC", Relic = typeof(GuSeerAll0710Relic), Dao = "力道", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Buffer") } },
        new SeerDef { Id = "GU_SEER_ALL_0711_RELIC", Relic = typeof(GuSeerAll0711Relic), Dao = "力道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.CardIsStatus) } },
        new SeerDef { Id = "GU_SEER_ALL_0712_RELIC", Relic = typeof(GuSeerAll0712Relic), Dao = "力道", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Buffer") } },
        new SeerDef { Id = "GU_SEER_ALL_0713_RELIC", Relic = typeof(GuSeerAll0713Relic), Dao = "人道", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0714_RELIC", Relic = typeof(GuSeerAll0714Relic), Dao = "力道", Trigs = new[] { SeerTrig.RoomEntered }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Taitan") } },
        new SeerDef { Id = "GU_SEER_ALL_0715_RELIC", Relic = typeof(GuSeerAll0715Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0716_RELIC", Relic = typeof(GuSeerAll0716Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Glam") } },
        new SeerDef { Id = "GU_SEER_ALL_0717_RELIC", Relic = typeof(GuSeerAll0717Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 4f, SeerCond.Always), new SeerAct(SeerOp.AddCurseCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0718_RELIC", Relic = typeof(GuSeerAll0718Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0719_RELIC", Relic = typeof(GuSeerAll0719Relic), Dao = "气道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0720_RELIC", Relic = typeof(GuSeerAll0720Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0721_RELIC", Relic = typeof(GuSeerAll0721Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0722_RELIC", Relic = typeof(GuSeerAll0722Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.ExhaustDiscard, 0f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0723_RELIC", Relic = typeof(GuSeerAll0723Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0724_RELIC", Relic = typeof(GuSeerAll0724Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0725_RELIC", Relic = typeof(GuSeerAll0725Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 1f, SeerCond.Always, "", 4) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CardPlayed, new[] { new SeerAct(SeerOp.RemoveRandomCards, 1f, SeerCond.Always, "", 4) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0726_RELIC", Relic = typeof(GuSeerAll0726Relic), Dao = "人道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0727_RELIC", Relic = typeof(GuSeerAll0727Relic), Dao = "剑道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0728_RELIC", Relic = typeof(GuSeerAll0728Relic), Dao = "", Trigs = Array.Empty<SeerTrig>(), Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0729_RELIC", Relic = typeof(GuSeerAll0729Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0730_RELIC", Relic = typeof(GuSeerAll0730Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.DamageReceived, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0731_RELIC", Relic = typeof(GuSeerAll0731Relic), Dao = "生死道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0732_RELIC", Relic = typeof(GuSeerAll0732Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0733_RELIC", Relic = typeof(GuSeerAll0733Relic), Dao = "暗道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0734_RELIC", Relic = typeof(GuSeerAll0734Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0735_RELIC", Relic = typeof(GuSeerAll0735Relic), Dao = "生死道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always), new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0736_RELIC", Relic = typeof(GuSeerAll0736Relic), Dao = "律道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.VulnFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0737_RELIC", Relic = typeof(GuSeerAll0737Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EvokeOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0738_RELIC", Relic = typeof(GuSeerAll0738Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.ChannelOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0739_RELIC", Relic = typeof(GuSeerAll0739Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Sown") } },
        new SeerDef { Id = "GU_SEER_ALL_0740_RELIC", Relic = typeof(GuSeerAll0740Relic), Dao = "运道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0741_RELIC", Relic = typeof(GuSeerAll0741Relic), Dao = "暗道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0742_RELIC", Relic = typeof(GuSeerAll0742Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0743_RELIC", Relic = typeof(GuSeerAll0743Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0744_RELIC", Relic = typeof(GuSeerAll0744Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Draw, 9f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0745_RELIC", Relic = typeof(GuSeerAll0745Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0746_RELIC", Relic = typeof(GuSeerAll0746Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0747_RELIC", Relic = typeof(GuSeerAll0747Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0748_RELIC", Relic = typeof(GuSeerAll0748Relic), Dao = "人道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0749_RELIC", Relic = typeof(GuSeerAll0749Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0750_RELIC", Relic = typeof(GuSeerAll0750Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Doom") } },
        new SeerDef { Id = "GU_SEER_ALL_0751_RELIC", Relic = typeof(GuSeerAll0751Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0752_RELIC", Relic = typeof(GuSeerAll0752Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0753_RELIC", Relic = typeof(GuSeerAll0753Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0754_RELIC", Relic = typeof(GuSeerAll0754Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerFoe, 1f, SeerCond.Always, "Sleep") } },
        new SeerDef { Id = "GU_SEER_ALL_0755_RELIC", Relic = typeof(GuSeerAll0755Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0756_RELIC", Relic = typeof(GuSeerAll0756Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Duoluo"), new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Duoluo") } }, { SeerTrig.CombatEnd, new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0757_RELIC", Relic = typeof(GuSeerAll0757Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Swift") } },
        new SeerDef { Id = "GU_SEER_ALL_0758_RELIC", Relic = typeof(GuSeerAll0758Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Swift") } },
        new SeerDef { Id = "GU_SEER_ALL_0759_RELIC", Relic = typeof(GuSeerAll0759Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Corrupted") } },
        new SeerDef { Id = "GU_SEER_ALL_0760_RELIC", Relic = typeof(GuSeerAll0760Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0761_RELIC", Relic = typeof(GuSeerAll0761Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0762_RELIC", Relic = typeof(GuSeerAll0762Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Juggling") } },
        new SeerDef { Id = "GU_SEER_ALL_0763_RELIC", Relic = typeof(GuSeerAll0763Relic), Dao = "金道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardPlayed, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0764_RELIC", Relic = typeof(GuSeerAll0764Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0765_RELIC", Relic = typeof(GuSeerAll0765Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0766_RELIC", Relic = typeof(GuSeerAll0766Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0767_RELIC", Relic = typeof(GuSeerAll0767Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0768_RELIC", Relic = typeof(GuSeerAll0768Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 2f, SeerCond.Always, "EnergyNextTurn") } },
        new SeerDef { Id = "GU_SEER_ALL_0769_RELIC", Relic = typeof(GuSeerAll0769Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0770_RELIC", Relic = typeof(GuSeerAll0770Relic), Dao = "金道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0771_RELIC", Relic = typeof(GuSeerAll0771Relic), Dao = "", Trigs = new[] { SeerTrig.CardPlayed }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0772_RELIC", Relic = typeof(GuSeerAll0772Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0773_RELIC", Relic = typeof(GuSeerAll0773Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0774_RELIC", Relic = typeof(GuSeerAll0774Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0775_RELIC", Relic = typeof(GuSeerAll0775Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.StrFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0776_RELIC", Relic = typeof(GuSeerAll0776Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 4f, SeerCond.Always), new SeerAct(SeerOp.DriftFoes, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.CombatStart, new[] { new SeerAct(SeerOp.HealSelf, 4f, SeerCond.Always) } }, { SeerTrig.CombatEnd, new[] { new SeerAct(SeerOp.DriftFoes, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0777_RELIC", Relic = typeof(GuSeerAll0777Relic), Dao = "剑道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0778_RELIC", Relic = typeof(GuSeerAll0778Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0779_RELIC", Relic = typeof(GuSeerAll0779Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 4f, SeerCond.Always, "", 3) } },
        new SeerDef { Id = "GU_SEER_ALL_0780_RELIC", Relic = typeof(GuSeerAll0780Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.CardPlayed, SeerTrig.DamageReceived, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.BlockZero), new SeerAct(SeerOp.Draw, 1f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0781_RELIC", Relic = typeof(GuSeerAll0781Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0782_RELIC", Relic = typeof(GuSeerAll0782Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0783_RELIC", Relic = typeof(GuSeerAll0783Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Intangible") } },
        new SeerDef { Id = "GU_SEER_ALL_0784_RELIC", Relic = typeof(GuSeerAll0784Relic), Dao = "力道", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0785_RELIC", Relic = typeof(GuSeerAll0785Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0786_RELIC", Relic = typeof(GuSeerAll0786Relic), Dao = "木道", Trigs = new[] { SeerTrig.HpChanged }, Acts = new[] { new SeerAct(SeerOp.ThornsSelf, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0787_RELIC", Relic = typeof(GuSeerAll0787Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.ChannelOrb, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0788_RELIC", Relic = typeof(GuSeerAll0788Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddOrbSlots, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0789_RELIC", Relic = typeof(GuSeerAll0789Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EvolveSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0790_RELIC", Relic = typeof(GuSeerAll0790Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EvolveSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0791_RELIC", Relic = typeof(GuSeerAll0791Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EvolveSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0792_RELIC", Relic = typeof(GuSeerAll0792Relic), Dao = "人道", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0793_RELIC", Relic = typeof(GuSeerAll0793Relic), Dao = "智道", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.RitualSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0794_RELIC", Relic = typeof(GuSeerAll0794Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0795_RELIC", Relic = typeof(GuSeerAll0795Relic), Dao = "力道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0796_RELIC", Relic = typeof(GuSeerAll0796Relic), Dao = "金道", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0797_RELIC", Relic = typeof(GuSeerAll0797Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0798_RELIC", Relic = typeof(GuSeerAll0798Relic), Dao = "人道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0799_RELIC", Relic = typeof(GuSeerAll0799Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0800_RELIC", Relic = typeof(GuSeerAll0800Relic), Dao = "", Trigs = new[] { SeerTrig.DamageReceived }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0801_RELIC", Relic = typeof(GuSeerAll0801Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageAllFoe, 1f, SeerCond.Always) }, ByTrig = new Dictionary<SeerTrig, SeerAct[]> { { SeerTrig.SideTurnStart, new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } }, { SeerTrig.SideTurnEnd, new[] { new SeerAct(SeerOp.DamageAllFoe, 1f, SeerCond.Always) } } } },
        new SeerDef { Id = "GU_SEER_ALL_0802_RELIC", Relic = typeof(GuSeerAll0802Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0803_RELIC", Relic = typeof(GuSeerAll0803Relic), Dao = "生死道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0804_RELIC", Relic = typeof(GuSeerAll0804Relic), Dao = "生死道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardPlayed, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0805_RELIC", Relic = typeof(GuSeerAll0805Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0806_RELIC", Relic = typeof(GuSeerAll0806Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.ExecuteLowFoe, 30f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0807_RELIC", Relic = typeof(GuSeerAll0807Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0808_RELIC", Relic = typeof(GuSeerAll0808Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0809_RELIC", Relic = typeof(GuSeerAll0809Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0810_RELIC", Relic = typeof(GuSeerAll0810Relic), Dao = "力道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Jueke") } },
        new SeerDef { Id = "GU_SEER_ALL_0811_RELIC", Relic = typeof(GuSeerAll0811Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0812_RELIC", Relic = typeof(GuSeerAll0812Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0813_RELIC", Relic = typeof(GuSeerAll0813Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0814_RELIC", Relic = typeof(GuSeerAll0814Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0815_RELIC", Relic = typeof(GuSeerAll0815Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0816_RELIC", Relic = typeof(GuSeerAll0816Relic), Dao = "运道", Trigs = new[] { SeerTrig.ItemPurchased }, Acts = new[] { new SeerAct(SeerOp.Gold, 15f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0817_RELIC", Relic = typeof(GuSeerAll0817Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0818_RELIC", Relic = typeof(GuSeerAll0818Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0819_RELIC", Relic = typeof(GuSeerAll0819Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0820_RELIC", Relic = typeof(GuSeerAll0820Relic), Dao = "生死道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardPlayed, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0821_RELIC", Relic = typeof(GuSeerAll0821Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0822_RELIC", Relic = typeof(GuSeerAll0822Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.StarSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0823_RELIC", Relic = typeof(GuSeerAll0823Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0824_RELIC", Relic = typeof(GuSeerAll0824Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0825_RELIC", Relic = typeof(GuSeerAll0825Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0826_RELIC", Relic = typeof(GuSeerAll0826Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0827_RELIC", Relic = typeof(GuSeerAll0827Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0828_RELIC", Relic = typeof(GuSeerAll0828Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0829_RELIC", Relic = typeof(GuSeerAll0829Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.CardPlayed }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0830_RELIC", Relic = typeof(GuSeerAll0830Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardPlayed, SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0831_RELIC", Relic = typeof(GuSeerAll0831Relic), Dao = "人道", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 3f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0832_RELIC", Relic = typeof(GuSeerAll0832Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnStart, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0833_RELIC", Relic = typeof(GuSeerAll0833Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0834_RELIC", Relic = typeof(GuSeerAll0834Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0835_RELIC", Relic = typeof(GuSeerAll0835Relic), Dao = "人道", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0836_RELIC", Relic = typeof(GuSeerAll0836Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0837_RELIC", Relic = typeof(GuSeerAll0837Relic), Dao = "剑道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0838_RELIC", Relic = typeof(GuSeerAll0838Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0839_RELIC", Relic = typeof(GuSeerAll0839Relic), Dao = "运道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0840_RELIC", Relic = typeof(GuSeerAll0840Relic), Dao = "运道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Gold, 10f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0841_RELIC", Relic = typeof(GuSeerAll0841Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddOrbSlots, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0842_RELIC", Relic = typeof(GuSeerAll0842Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.ForgeSelf, 12f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0843_RELIC", Relic = typeof(GuSeerAll0843Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.ForgeSelf, 5f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0844_RELIC", Relic = typeof(GuSeerAll0844Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.NamedPowerFoe, 2f, SeerCond.Always, "Sleep") } },
        new SeerDef { Id = "GU_SEER_ALL_0845_RELIC", Relic = typeof(GuSeerAll0845Relic), Dao = "人道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0846_RELIC", Relic = typeof(GuSeerAll0846Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "TezcatarasEmber") } },
        new SeerDef { Id = "GU_SEER_ALL_0847_RELIC", Relic = typeof(GuSeerAll0847Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0848_RELIC", Relic = typeof(GuSeerAll0848Relic), Dao = "暗道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0849_RELIC", Relic = typeof(GuSeerAll0849Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0850_RELIC", Relic = typeof(GuSeerAll0850Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 20f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0851_RELIC", Relic = typeof(GuSeerAll0851Relic), Dao = "力道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.StrFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0852_RELIC", Relic = typeof(GuSeerAll0852Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CombatEnd, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 25f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0853_RELIC", Relic = typeof(GuSeerAll0853Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0854_RELIC", Relic = typeof(GuSeerAll0854Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.SideTurnEnd, SeerTrig.DamageReceived }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0855_RELIC", Relic = typeof(GuSeerAll0855Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0856_RELIC", Relic = typeof(GuSeerAll0856Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0857_RELIC", Relic = typeof(GuSeerAll0857Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.UpgradeRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0858_RELIC", Relic = typeof(GuSeerAll0858Relic), Dao = "人道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0859_RELIC", Relic = typeof(GuSeerAll0859Relic), Dao = "剑道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0860_RELIC", Relic = typeof(GuSeerAll0860Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Intangible") } },
        new SeerDef { Id = "GU_SEER_ALL_0861_RELIC", Relic = typeof(GuSeerAll0861Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0862_RELIC", Relic = typeof(GuSeerAll0862Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0863_RELIC", Relic = typeof(GuSeerAll0863Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0864_RELIC", Relic = typeof(GuSeerAll0864Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0865_RELIC", Relic = typeof(GuSeerAll0865Relic), Dao = "生死道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always), new SeerAct(SeerOp.Energy, 1f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0866_RELIC", Relic = typeof(GuSeerAll0866Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "MachineLearning") } },
        new SeerDef { Id = "GU_SEER_ALL_0867_RELIC", Relic = typeof(GuSeerAll0867Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0868_RELIC", Relic = typeof(GuSeerAll0868Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0869_RELIC", Relic = typeof(GuSeerAll0869Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.CardExhausted }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0870_RELIC", Relic = typeof(GuSeerAll0870Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0871_RELIC", Relic = typeof(GuSeerAll0871Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0872_RELIC", Relic = typeof(GuSeerAll0872Relic), Dao = "金道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0873_RELIC", Relic = typeof(GuSeerAll0873Relic), Dao = "气道", Trigs = new[] { SeerTrig.CardPlayed }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0874_RELIC", Relic = typeof(GuSeerAll0874Relic), Dao = "生死道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0875_RELIC", Relic = typeof(GuSeerAll0875Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0876_RELIC", Relic = typeof(GuSeerAll0876Relic), Dao = "智道", Trigs = new[] { SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.TransformCards, 0f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0877_RELIC", Relic = typeof(GuSeerAll0877Relic), Dao = "生死道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.DamageReceived, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.Revive, 1f, SeerCond.Always), new SeerAct(SeerOp.Energy, 1f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0878_RELIC", Relic = typeof(GuSeerAll0878Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCurseCard, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0879_RELIC", Relic = typeof(GuSeerAll0879Relic), Dao = "土道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.DexFoe, 1f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0880_RELIC", Relic = typeof(GuSeerAll0880Relic), Dao = "运道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardPlayed, SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.Gold, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0881_RELIC", Relic = typeof(GuSeerAll0881Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0882_RELIC", Relic = typeof(GuSeerAll0882Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0883_RELIC", Relic = typeof(GuSeerAll0883Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Sharp") } },
        new SeerDef { Id = "GU_SEER_ALL_0884_RELIC", Relic = typeof(GuSeerAll0884Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0885_RELIC", Relic = typeof(GuSeerAll0885Relic), Dao = "", Trigs = new[] { SeerTrig.CombatEnd }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0886_RELIC", Relic = typeof(GuSeerAll0886Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0887_RELIC", Relic = typeof(GuSeerAll0887Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Imbued") } },
        new SeerDef { Id = "GU_SEER_ALL_0888_RELIC", Relic = typeof(GuSeerAll0888Relic), Dao = "力道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.StrSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0889_RELIC", Relic = typeof(GuSeerAll0889Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardPlayed, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0890_RELIC", Relic = typeof(GuSeerAll0890Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0891_RELIC", Relic = typeof(GuSeerAll0891Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0892_RELIC", Relic = typeof(GuSeerAll0892Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnEnd }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0893_RELIC", Relic = typeof(GuSeerAll0893Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.AddAnyCard, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0894_RELIC", Relic = typeof(GuSeerAll0894Relic), Dao = "智道", Trigs = new[] { SeerTrig.CardPlayed, SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0895_RELIC", Relic = typeof(GuSeerAll0895Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.EnchantRandomInDeck, 1f, SeerCond.Always, "Imbued") } },
        new SeerDef { Id = "GU_SEER_ALL_0896_RELIC", Relic = typeof(GuSeerAll0896Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatEnd, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0897_RELIC", Relic = typeof(GuSeerAll0897Relic), Dao = "人道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.DamageReceived, SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0898_RELIC", Relic = typeof(GuSeerAll0898Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0899_RELIC", Relic = typeof(GuSeerAll0899Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0900_RELIC", Relic = typeof(GuSeerAll0900Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0901_RELIC", Relic = typeof(GuSeerAll0901Relic), Dao = "暗道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.WeakFoe, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0902_RELIC", Relic = typeof(GuSeerAll0902Relic), Dao = "人道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0903_RELIC", Relic = typeof(GuSeerAll0903Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0904_RELIC", Relic = typeof(GuSeerAll0904Relic), Dao = "智道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.RemoveRandomCards, 2f, SeerCond.Always), new SeerAct(SeerOp.AddCurseCard, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0905_RELIC", Relic = typeof(GuSeerAll0905Relic), Dao = "人道", Trigs = new[] { SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.MaxHpSelf, 4f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0906_RELIC", Relic = typeof(GuSeerAll0906Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.AddCardToHand, 1f, SeerCond.Always, "", 2) } },
        new SeerDef { Id = "GU_SEER_ALL_0907_RELIC", Relic = typeof(GuSeerAll0907Relic), Dao = "木道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.ThornsSelf, 3f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0908_RELIC", Relic = typeof(GuSeerAll0908Relic), Dao = "气道", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.Energy, 1f, SeerCond.Always), new SeerAct(SeerOp.DamageAllFoe, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0909_RELIC", Relic = typeof(GuSeerAll0909Relic), Dao = "智道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.StarSelf, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0910_RELIC", Relic = typeof(GuSeerAll0910Relic), Dao = "", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Regen") } },
        new SeerDef { Id = "GU_SEER_ALL_0911_RELIC", Relic = typeof(GuSeerAll0911Relic), Dao = "人道", Trigs = new[] { SeerTrig.Death }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0912_RELIC", Relic = typeof(GuSeerAll0912Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = new[] { new SeerAct(SeerOp.NamedPowerFoe, 1f, SeerCond.Always, "Regen") } },
        new SeerDef { Id = "GU_SEER_ALL_0913_RELIC", Relic = typeof(GuSeerAll0913Relic), Dao = "", Trigs = new[] { SeerTrig.Obtain }, Acts = Array.Empty<SeerAct>() },
        new SeerDef { Id = "GU_SEER_ALL_0914_RELIC", Relic = typeof(GuSeerAll0914Relic), Dao = "人道", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0915_RELIC", Relic = typeof(GuSeerAll0915Relic), Dao = "金道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.DamageReceived }, Acts = new[] { new SeerAct(SeerOp.BlockSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.HpLossSelf, 2f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0916_RELIC", Relic = typeof(GuSeerAll0916Relic), Dao = "", Trigs = new[] { SeerTrig.HpChanged }, Acts = new[] { new SeerAct(SeerOp.StarSelf, 1f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0917_RELIC", Relic = typeof(GuSeerAll0917Relic), Dao = "力道", Trigs = new[] { SeerTrig.SideTurnStart }, Acts = new[] { new SeerAct(SeerOp.NamedPowerSelf, 1f, SeerCond.Always, "Xuli") } },
        new SeerDef { Id = "GU_SEER_ALL_0918_RELIC", Relic = typeof(GuSeerAll0918Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnEnd, SeerTrig.CardDrawn, SeerTrig.Shuffle }, Acts = new[] { new SeerAct(SeerOp.Draw, 1f, SeerCond.Always), new SeerAct(SeerOp.HealSelf, 6f, SeerCond.Always), new SeerAct(SeerOp.DamageRandomFoe, 8f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0919_RELIC", Relic = typeof(GuSeerAll0919Relic), Dao = "智道", Trigs = new[] { SeerTrig.SideTurnStart, SeerTrig.SideTurnEnd, SeerTrig.CardPlayed, SeerTrig.CardDrawn }, Acts = new[] { new SeerAct(SeerOp.Draw, 5f, SeerCond.Always) } },
        new SeerDef { Id = "GU_SEER_ALL_0920_RELIC", Relic = typeof(GuSeerAll0920Relic), Dao = "", Trigs = new[] { SeerTrig.CombatStart }, Acts = new[] { new SeerAct(SeerOp.GainRelic, 1f, SeerCond.Always) } },
    };

    /// <summary>遗物类型 → 道属（供通用道痕词条查询）。</summary>
    internal static string? DaoOf(Type t)
    {
        EnsureIndex();
        string dao;
        return _daoOf!.TryGetValue(t, out dao) ? dao : null;
    }

    internal static bool HasTrig(SeerDef d, SeerTrig t)
    {
        for (int i = 0; i < d.Trigs.Length; i++) if (d.Trigs[i] == t) return true;
        return false;
    }

    private static bool CondMet(SeerCond c, Player me, ICombatState? cs, CardModel? card = null, float v = 0f)
    {
        // R771：手牌状态与生命比例条件
        if (c == SeerCond.HandEmpty) { var h0 = me.PlayerCombatState?.Hand; return h0 is null || h0.Cards.Count == 0; }
        if (c == SeerCond.HandFull) { var h1 = me.PlayerCombatState?.Hand; return h1 is not null && h1.Cards.Count >= CardPile.MaxCardsInHand; }
        if (c == SeerCond.HpPctBelow50)
        {
            decimal mx0 = me.Creature?.MaxHp ?? 0m;
            return mx0 > 0m && (me.Creature!.CurrentHp / mx0) * 100m <= 50m;
        }
        if (c == SeerCond.Always) return true;
        if (c == SeerCond.CardIsPower) return card is not null && card.Type == CardType.Power;
        if (c == SeerCond.CardIsAttack) return card is not null && card.Type == CardType.Attack;
        if (c == SeerCond.CardIsSkill) return card is not null && card.Type == CardType.Skill;
        if (c == SeerCond.CardIsStatus) return card is not null && card.Type == CardType.Status;
        if (c == SeerCond.CardIsCurse) return card is not null && card.Type == CardType.Curse;
        // R793：牌面费用不低于 2（用来判「费用高的牌」一类效果；阈值取 2 是占位口径）
        if (c == SeerCond.CardCostAtLeast) return card is not null && card.EnergyCost.Canonical >= 2;
        // R795：回合结束时手里还有未花完的能量
        if (c == SeerCond.EnergyLeft) return (me.PlayerCombatState?.Energy ?? 0) > 0;
        // R958：攻击牌或技能牌（能力/状态/诅咒均不算）
        if (c == SeerCond.CardIsAttackOrSkill) return card is not null && (card.Type == CardType.Attack || card.Type == CardType.Skill);
        // R1020：宝箱房判定（RunState.CurrentRoom.RoomType == Treasure），供「打开宝箱时」类效果使用
        if (c == SeerCond.RoomIsTreasure)
        {
            var rs0 = me.RunState;
            return rs0 is not null && rs0.CurrentRoom is not null && rs0.CurrentRoom.RoomType == RoomType.Treasure;
        }
        // R1024：首领房判定，供「Boss 战开始时」类效果使用（RoomType.Boss 在引擎里已有先例）
        if (c == SeerCond.RoomIsBoss)
        {
            var rs1 = me.RunState;
            return rs1 is not null && rs1.CurrentRoom is not null && rs1.CurrentRoom.RoomType == RoomType.Boss;
        }
        decimal blk = me.Creature?.Block ?? 0m;
        if (c == SeerCond.BlockZero) return blk <= 0m;
        if (c == SeerCond.BlockLt) return blk < 8m;
        if (c == SeerCond.BlockRange) return blk >= 5m && blk <= 10m;
        return true;
    }

    internal static async Task Apply(SeerAct a, Player me, ICombatState? cs, PlayerChoiceContext ctx, Type? relicType = null, CardModel? card = null)
    {
        var self = me.Creature!;
        var foes = GuXianGuRelicUtil.Foes(cs);
        switch (a.Op)
        {
            case SeerOp.BlockSelf:
                await CreatureCmd.GainBlock(self, (decimal)a.V, ValueProp.Move, null); break;
            case SeerOp.StrSelf:
                await PowerCmd.Apply<StrengthPower>(ctx, self, (decimal)a.V, self, null, false); break;
            case SeerOp.StrFoe:
                foreach (var f in foes) await PowerCmd.Apply<StrengthPower>(ctx, f, -(decimal)a.V, self, null, false); break;
            case SeerOp.DexSelf:
                await PowerCmd.Apply<DexterityPower>(ctx, self, (decimal)a.V, self, null, false); break;
            case SeerOp.DexFoe:
                foreach (var f in foes) await PowerCmd.Apply<DexterityPower>(ctx, f, -(decimal)a.V, self, null, false); break;
            case SeerOp.VulnFoe:
                foreach (var f in foes) await PowerCmd.Apply<VulnerablePower>(ctx, f, (decimal)a.V, self, null, false); break;
            case SeerOp.WeakFoe:
                foreach (var f in foes) await PowerCmd.Apply<WeakPower>(ctx, f, (decimal)a.V, self, null, false); break;
            case SeerOp.PoisonFoe:
                foreach (var f in foes) await PowerCmd.Apply<PoisonPower>(ctx, f, (decimal)a.V, self, null, false); break;
            case SeerOp.ThornsSelf:
                await PowerCmd.Apply<ThornsPower>(ctx, self, (decimal)a.V, self, null, false); break;
            case SeerOp.DriftFoes:
                // R1051：让有攻击意图的敌人各游移 1 次（换一条可达招式重掷意图）
                GuSeerRelicUx.DriftAttackingFoes(cs); break;
            case SeerOp.Energy:
                PlayerCmd.GainEnergy((decimal)a.V, me); break;
            case SeerOp.Draw:
                await CardPileCmd.Draw(ctx, (decimal)a.V, me); break;
            case SeerOp.Gold:
                _ = PlayerCmd.GainGold((decimal)a.V, me, false); break;
            case SeerOp.HealSelf:
                await CreatureCmd.Heal(self, (decimal)a.V); break;
            case SeerOp.MaxHpSelf:
                await CreatureCmd.GainMaxHp(self, (decimal)a.V); break;
            case SeerOp.ReduceBossMaxHpPct:
                {
                    // R1002：仅在首领房生效，按百分比削减所有敌方最大生命（同时压当前生命）
                    var rs = me.RunState;
                    bool isBoss = rs is not null && rs.CurrentRoom is not null && rs.CurrentRoom.RoomType == RoomType.Boss;
                    if (isBoss)
                        foreach (var f in foes)
                        {
                            decimal cut = Math.Floor(f.MaxHp * (decimal)a.V / 100m);
                            if (cut <= 0m) continue;
                            decimal nm = f.MaxHp - cut; if (nm < 1m) nm = 1m;
                            f.SetMaxHpInternal(nm);
                            if (f.CurrentHp > nm) f.SetCurrentHpInternal(nm);
                        }
                }
                break;
            case SeerOp.PotionSlotUp:
                // R1003：药水栏位上限 +V（本体 Player.AddToMaxPotionCount）
                if ((int)a.V > 0) me.AddToMaxPotionCount((int)a.V);
                break;
            case SeerOp.DamageAllFoe:
                foreach (var f in foes) await CreatureCmd.Damage(ctx, f, (decimal)a.V, ValueProp.Move, self, null, null); break;
            case SeerOp.DamageAllFoeEqBlock:
                {
                    decimal eqb = self.Block;
                    if (eqb > 0m) foreach (var f in foes)
                        await CreatureCmd.Damage(ctx, f, eqb, ValueProp.Unblockable, self, null, null);
                }
                break;
            case SeerOp.DamageRandomFoe:
                if (foes.Count > 0) { var f = foes[UnityRandom(foes.Count)]; await CreatureCmd.Damage(ctx, f, (decimal)a.V, ValueProp.Move, self, null, null); } break;
            case SeerOp.HpLossSelf:
                await CreatureCmd.SetCurrentHp(self, Math.Max(0m, self.CurrentHp - (decimal)a.V)); break;
            case SeerOp.HpLossPctSelf:
                await CreatureCmd.SetCurrentHp(self, Math.Max(0m, self.CurrentHp * (1m - (decimal)a.V / 100m))); break;
            case SeerOp.EnemyHpTo1:
                foreach (var f in foes) await CreatureCmd.SetCurrentHp(f, 1m); break;
            case SeerOp.ExecuteLowFoe:
                foreach (var f in foes)
                    if (f.MaxHp > 0m && f.CurrentHp > 0m && f.CurrentHp / f.MaxHp * 100m <= (decimal)a.V)
                        await CreatureCmd.SetCurrentHp(f, 0m);
                break;
            case SeerOp.ExhaustDiscard:
                try
                {
                    var dp = me.PlayerCombatState is null ? null : me.PlayerCombatState.DiscardPile;
                    if (dp is not null)
                    {
                        var pile = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>(dp.Cards);
                        int lim = a.V > 0 ? (int)a.V : pile.Count;
                        for (int i = 0; i < pile.Count && i < lim; i++)
                            await CardCmd.Exhaust(ctx, pile[i]);
                    }
                }
                catch (Exception e) { GD.PrintErr("[全量遗物] 消耗弃牌堆失败: " + e.Message); }
                break;
            case SeerOp.Revive:
                break; // 复活由 Hook.BeforeDeath 通路的既有逻辑接管（本轮不重复实现）
            case SeerOp.AddCardToDeck:
                try
                {
                    int nAdd = Math.Max(1, (int)a.V);
                    for (int iAdd = 0; iAdd < nAdd; iAdd++)
                    {
                        CardModel canonical = ModelDb.Card<GuYiZhuanShaGu>();
                        CardModel? inst = me.RunState?.CreateCard(canonical, me);
                        if (inst is null) break;
                        await CardPileCmd.Add(inst, PileType.Deck);
                    }
                }
                catch (Exception ex) { GD.PrintErr("[全量遗物] 加牌失败: " + ex.Message); }
                break;
            case SeerOp.KeywordEthereal:
                AddKeywordToDeck(me, a.V, CardKeyword.Ethereal); break;
            case SeerOp.KeywordInnate:
                AddKeywordToDeck(me, a.V, CardKeyword.Innate); break;
            case SeerOp.KeywordEternal:
                AddKeywordToDeck(me, a.V, CardKeyword.Eternal); break;
            case SeerOp.RemoveRandomCards:
                await RemoveRandomFromDeck(me, a.V); break;
            case SeerOp.TransformCards:
                await TransformRandomInDeck(me, a.V); break;
            case SeerOp.UpgradeRandomInDeck:
                UpgradeRandomInDeck(me, a.V); break;
            case SeerOp.ReplayRandomInDeck:
                ReplayRandomInDeck(me, a.V); break;
            case SeerOp.UpgradeGeneratedCards:
                UpgradeGenerated = true; break;
            case SeerOp.MerchantUpgrade:
                MerchantUpgradeAll = true; break;
            case SeerOp.MerchantPriceUp:
                if (a.V > MerchantPricePct) MerchantPricePct = a.V; break;
            case SeerOp.DowngradeUpgradedCombat:
                DowngradeUpgradedCombat(me); break;
            case SeerOp.GainPotion:
                await GainRandomPotion(me); break;
            case SeerOp.GainRelic:
                await GainRandomRelic(me); break;
            case SeerOp.EvolveSelf:
                await EvolveSelf(me, relicType); break;
            case SeerOp.AddOrbSlots:
                await OrbSlotAdd(me, (int)a.V); break;
            case SeerOp.ChannelOrb:
                await OrbChannelRandom(me, (int)a.V); break;
            case SeerOp.EvokeOrb:
                await OrbEvokeNext(me, (int)a.V); break;
            case SeerOp.EnchantRandomInDeck:
                EnchantInDeck(me, (int)a.V, a.Tag); break;
            case SeerOp.ForgeSelf:
                await ForgeSelf(me, a.V); break;
            case SeerOp.HpLossReduce:
            case SeerOp.HpLossCap:
                break;  // R706 通道类：由 Hook.ModifyHpLost 后置修正，执行期无动作
            case SeerOp.NamedPowerSelf:
                await NamedPower(ctx, me, cs, a.Tag, (int)a.V, false); break;
            case SeerOp.NamedPowerFoe:
                await NamedPower(ctx, me, cs, a.Tag, (int)a.V, true); break;
            case SeerOp.StarSelf:
                try { if (me.PlayerCombatState is not null) _ = PlayerCmd.GainStars((decimal)a.V, me); }
                catch (Exception e) { GD.PrintErr("[全量遗物] 辉星失败: " + e.Message); }
                break;
            case SeerOp.FocusSelf:
                await PowerCmd.Apply<FocusPower>(ctx, self, (decimal)a.V, self, null, false); break;
            case SeerOp.RitualSelf:
                await PowerCmd.Apply<RitualPower>(ctx, self, (decimal)a.V, self, null, false); break;
            case SeerOp.AddAttackCard:
                await AddTypedCardToDeck(me, a.V, CardType.Attack); break;
            case SeerOp.AddSkillCard:
                await AddTypedCardToDeck(me, a.V, CardType.Skill); break;
            case SeerOp.AddPowerCard:
                await AddTypedCardToDeck(me, a.V, CardType.Power); break;
            case SeerOp.AddAnyCard:
                await AddTypedCardToDeck(me, a.V, CardType.None); break;
            case SeerOp.AddCurseCard:
                await AddCurseToDeck(me, a.V); break;
            case SeerOp.AddCardToHand:
                await AddTypedCardToHand(me, a.V); break;
            case SeerOp.UpgradePlayedCard:
                // R958：正在打出的这张牌在本场战斗内升级（本体 CardCmd.Upgrade，离开本场恢复）
                try { if (card is not null && !card.IsUpgraded) CardCmd.Upgrade(card, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None); }
                catch (Exception e) { GD.PrintErr("[全量遗物] 本场升级失败: " + e.Message); }
                break;
            case SeerOp.AutoPlaySovereignBlade:
                await AutoPlaySovereign(ctx, me, cs);
                break;
            case SeerOp.MapUnknownToTreasure:
                // R964：把本幕地图上所有「未知」节点改判为宝箱（MapPoint.PointType 本体即可写）
                try
                {
                    var map = me.RunState?.Map;
                    if (map is not null)
                    {
                        int conv = 0;
                        foreach (var pt in map.GetAllMapPoints())
                        {
                            if (pt is null || !pt.CanBeModified) continue;
                            if (pt.PointType != MegaCrit.Sts2.Core.Map.MapPointType.Unknown) continue;
                            pt.PointType = MegaCrit.Sts2.Core.Map.MapPointType.Treasure;
                            conv++;
                        }
                        if (conv > 0) GD.Print("[全量遗物] #253 未知节点→宝箱 " + conv + " 个");
                    }
                }
                catch (Exception e) { GD.PrintErr("[全量遗物] 改判宝箱失败: " + e.Message); }
                break;
            case SeerOp.MapUnknownToRestSite:
                // R966：#285 把本幕地图上所有「未知」节点改判为休息处（原文为接下来 N 个，数据无值，按全部近似）
                try
                {
                    var map2 = me.RunState?.Map;
                    if (map2 is not null)
                    {
                        int conv2 = 0;
                        foreach (var pt2 in map2.GetAllMapPoints())
                        {
                            if (pt2 is null || !pt2.CanBeModified) continue;
                            if (pt2.PointType != MegaCrit.Sts2.Core.Map.MapPointType.Unknown) continue;
                            pt2.PointType = MegaCrit.Sts2.Core.Map.MapPointType.RestSite;
                            conv2++;
                        }
                        if (conv2 > 0) GD.Print("[全量遗物] #285 未知节点→休息处 " + conv2 + " 个");
                    }
                }
                catch (Exception e2) { GD.PrintErr("[全量遗物] #285 地图改判失败: " + e2.Message); }
                break;
            case SeerOp.HandLimitUp:
                break;   // R963 通道类：加成由 SeerHandLimit() 汇总进 GuHandLimit.Seer
            case SeerOp.DuplicateDeckAdd:
                DuplicateDeckAdd = true; break;
            case SeerOp.AddEnlightenment:
                // R959：把 1 张「开悟」(本体 Enlightenment) 放进弃牌堆；a.V>=1 时给升级版
                try
                {
                    var canonEnl = ModelDb.Card<MegaCrit.Sts2.Core.Models.Cards.Enlightenment>();
                    var instEnl = me.RunState?.CreateCard(canonEnl, me);
                    if (instEnl is not null)
                    {
                        if (a.V >= 1) { try { CardCmd.Upgrade(instEnl, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None); } catch { } }
                        await CardPileCmd.Add(instEnl, PileType.Discard);
                    }
                }
                catch (Exception e) { GD.PrintErr("[全量遗物] 加入开悟失败: " + e.Message); }
                break;
        }
    }

    /// <summary>按类型从本职业卡池随机取牌，真加进牌组（Obtain 时机安全，纯数据操作）。</summary>
    private static async Task AddTypedCardToDeck(Player me, float v, CardType want)
    {
        try
        {
            int n = Math.Max(1, (int)v);
            var all = me.Character.CardPool
                .GetUnlockedCards(me.UnlockState, me.RunState.CardMultiplayerConstraint)
                .ToList();
            var pool = want == CardType.None ? all : all.Where(c => c.Type == want).ToList();
            if (pool.Count == 0) pool = all;
            if (pool.Count == 0) return;
            var rnd = new System.Random((int)(System.DateTime.Now.Ticks & 0x7fffffff));
            for (int i = 0; i < n; i++)
            {
                try
                {
                    var canon = pool[rnd.Next(pool.Count)];
                    var inst = me.RunState.CreateCard(canon, me);
                    if (inst is null) break;
                    await CardPileCmd.Add(inst, PileType.Deck);
                }
                catch (Exception e) { GD.PrintErr("[全量遗物] 加牌失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 加牌失败: " + e.Message); }
    }

    /// <summary>随机本职业牌直接进手牌（真实现：PileType.Hand，不走抽牌堆）。</summary>
    private static async Task AddTypedCardToHand(Player me, float v)
    {
        try
        {
            int n = Math.Max(1, (int)v);
            var pool = me.Character.CardPool
                .GetUnlockedCards(me.UnlockState, me.RunState.CardMultiplayerConstraint)
                .ToList();
            if (pool.Count == 0) return;
            var rnd = new System.Random((int)(System.DateTime.Now.Ticks & 0x7fffffff));
            for (int i = 0; i < n; i++)
            {
                try
                {
                    var canon = pool[rnd.Next(pool.Count)];
                    var inst = me.RunState.CreateCard(canon, me);
                    if (inst is null) break;
                    await CardPileCmd.Add(inst, PileType.Hand);
                }
                catch (Exception e) { GD.PrintErr("[全量遗物] 加手牌失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 加手牌失败: " + e.Message); }
    }

    /// <summary>随机诅咒牌加进牌组'（真实现：ModelDb.AllCards 里筛 CardType.Curse）。</summary>
    private static async Task AddCurseToDeck(Player me, float v)
    {
        try
        {
            int n = Math.Max(1, (int)v);
            var pool = ModelDb.AllCards.Where(c => c.Type == CardType.Curse).ToList();
            if (pool.Count == 0) return;
            var rnd = new System.Random((int)(System.DateTime.Now.Ticks & 0x7fffffff));
            for (int i = 0; i < n; i++)
            {
                try
                {
                    var canon = pool[rnd.Next(pool.Count)];
                    var inst = me.RunState.CreateCard(canon, me);
                    if (inst is null) break;
                    await CardPileCmd.Add(inst, PileType.Deck);
                }
                catch (Exception e) { GD.PrintErr("[全量遗物] 加诅咒失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 加诅咒失败: " + e.Message); }
    }

    /// <summary>给牌组中随机 N 张牌附加关键字（真实现：写进卡牌关键词集合，永久生效）。</summary>
    private static void AddKeywordToDeck(Player me, float v, CardKeyword kw)
    {
        try
        {
            var deck = me.Deck?.Cards;
            if (deck is null || deck.Count == 0) return;
            int n = Math.Max(1, (int)v); if (n > deck.Count) n = deck.Count;
            var order = new List<int>(deck.Count);
            for (int i = 0; i < deck.Count; i++) order.Add(i);
            var rnd = new System.Random((int)(System.DateTime.Now.Ticks & 0x7fffffff));
            for (int i = order.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); int t = order[i]; order[i] = order[j]; order[j] = t; }
            for (int k = 0; k < n; k++)
            {
                try { CardCmd.ApplyKeyword(deck[order[k]], new[] { kw }); }
                catch (Exception e) { GD.PrintErr("[全量遗物] 加关键字失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 加关键字失败: " + e.Message); }
    }

    /// <summary>从牌组随机移除 N 张牌（真实现）。</summary>
    private static async Task RemoveRandomFromDeck(Player me, float v)
    {
        try
        {
            var deck = me.Deck?.Cards;
            if (deck is null || deck.Count == 0) return;
            // R1020：v<=0 表示清空整副牌组（#128 用）
            int n = (int)v <= 0 ? deck.Count : Math.Min((int)v, deck.Count);
            var list = new List<CardModel>(deck);
            var rnd = new System.Random((int)(System.DateTime.Now.Ticks & 0x7fffffff));
            for (int i = list.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); var t = list[i]; list[i] = list[j]; list[j] = t; }
            for (int k = 0; k < n; k++)
            {
                try { await CardPileCmd.RemoveFromDeck(list[k], false); }
                catch (Exception e) { GD.PrintErr("[全量遗物] 删牌失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 删牌失败: " + e.Message); }
    }

    /// <summary>充能球栏位 +N（本体 OrbCmd.AddSlots，返回 Task）。</summary>
    private static async Task OrbSlotAdd(Player me, int n)
    {
        try { await OrbCmd.AddSlots(me, Math.Max(1, n)); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 增加充能球栏位失败: " + e.Message); }
    }

    /// <summary>生成 N 个随机充能球（本体 OrbCmd.Channel 随机重载）。</summary>
    private static readonly Random _orbRng = new Random();

    private static async Task OrbChannelRandom(Player me, int n)
    {
        try
        {
            var ctx = new BlockingPlayerChoiceContext();
            for (int i = 0; i < Math.Max(1, n); i++)
            {
                switch (_orbRng.Next(5))
                {
                    case 0: await OrbCmd.Channel<LightningOrb>(ctx, me); break;
                    case 1: await OrbCmd.Channel<FrostOrb>(ctx, me); break;
                    case 2: await OrbCmd.Channel<DarkOrb>(ctx, me); break;
                    case 3: await OrbCmd.Channel<GlassOrb>(ctx, me); break;
                    default: await OrbCmd.Channel<PlasmaOrb>(ctx, me); break;
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 生成充能球失败: " + e.Message); }
    }

    /// <summary>激发下一个 N 个充能球（本体 OrbCmd.EvokeNext）。</summary>
    private static async Task OrbEvokeNext(Player me, int n)
    {
        try
        {
            var ctx = new BlockingPlayerChoiceContext();
            for (int i = 0; i < Math.Max(1, n); i++)
                await OrbCmd.EvokeNext(ctx, me, false);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 激发充能球失败: " + e.Message); }
    }

    /// <summary>铸造 N（本体 ForgeCmd.Forge(decimal, Player, AbstractModel)）。</summary>
    private static async Task ForgeSelf(Player me, float v)
    {
        try { await ForgeCmd.Forge(v <= 0f ? 1m : (decimal)v, me, null!); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 铸造失败: " + e.Message); }
    }

    /// <summary>把牌组中随机 N 张未附魔的牌附魔（tag 指定具体附魔类，空=随机一种）。</summary>
    private static void EnchantInDeck(Player me, int n, string tag)
    {
        try
        {
            var deck = me.Deck?.Cards; if (deck is null) return;
            var list = new List<CardModel>();
            foreach (var c in deck)
            {
                if (c is null) continue;
                try { if (c.Enchantment is not null) continue; } catch { }
                list.Add(c);
            }
            if (list.Count == 0) return;
            if (n <= 0) n = list.Count;
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = _orbRng.Next(i + 1);
                var tmp = list[i]; list[i] = list[j]; list[j] = tmp;
            }
            foreach (var c in list)
            {
                if (n-- <= 0) break;
                try { ApplyOneEnchant(c, tag); }
                catch (Exception e) { GD.PrintErr("[全量遗物] 单张附魔失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 附魔失败: " + e.Message); }
    }

    private static void ApplyOneEnchant(CardModel c, string tag)
    {
        switch (tag)
        {
            case "Swift": CardCmd.Enchant(ModelDb.Enchantment<Swift>(), c, 1m); return;
            case "Sharp": CardCmd.Enchant(ModelDb.Enchantment<Sharp>(), c, 1m); return;
            case "Nimble": CardCmd.Enchant(ModelDb.Enchantment<Nimble>(), c, 1m); return;
            case "Imbued": CardCmd.Enchant(ModelDb.Enchantment<Imbued>(), c, 1m); return;
            case "Momentum": CardCmd.Enchant(ModelDb.Enchantment<Momentum>(), c, 1m); return;
            case "Instinct": CardCmd.Enchant(ModelDb.Enchantment<Instinct>(), c, 1m); return;
            case "Sown": CardCmd.Enchant(ModelDb.Enchantment<Sown>(), c, 1m); return;
            case "Corrupted": CardCmd.Enchant(ModelDb.Enchantment<Corrupted>(), c, 1m); return;
            case "Glam": CardCmd.Enchant(ModelDb.Enchantment<Glam>(), c, 1m); return;
            case "Slither": CardCmd.Enchant(ModelDb.Enchantment<Slither>(), c, 1m); return;
            case "Adroit": CardCmd.Enchant(ModelDb.Enchantment<Adroit>(), c, 1m); return;
            case "PerfectFit": CardCmd.Enchant(ModelDb.Enchantment<PerfectFit>(), c, 1m); return;
            case "TezcatarasEmber": CardCmd.Enchant(ModelDb.Enchantment<TezcatarasEmber>(), c, 1m); return;
            default: break;
        }
        switch (_orbRng.Next(4))
        {
            case 0: CardCmd.Enchant(ModelDb.Enchantment<Swift>(), c, 1m); return;
            case 1: CardCmd.Enchant(ModelDb.Enchantment<Sharp>(), c, 1m); return;
            case 2: CardCmd.Enchant(ModelDb.Enchantment<Nimble>(), c, 1m); return;
            default: CardCmd.Enchant(ModelDb.Enchantment<Vigorous>(), c, 1m); return;
        }
    }

    /// <summary>随机获得 1 瓶药水（本体 PotionCmd.TryToProcure）。</summary>
    private static async Task GainRandomPotion(Player me)
    {
        try { await PotionCmd.TryToProcure<PotionModel>(me); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 获得药水失败: " + e.Message); }
    }

    /// <summary>R776：把自身这件遗物「进化」掉 —— 熔掉自己再随机获得 1 件（走本体 RelicCmd.Melt/Obtain）。</summary>
    private static async Task EvolveSelf(Player me, Type? relicType)
    {
        try
        {
            if (relicType is not null && me.Relics is not null)
            {
                RelicModel? self = null;
                foreach (var r in me.Relics) if (r is not null && r.GetType() == relicType) { self = r; break; }
                if (self is null) return;
                await RelicCmd.Melt(self);
            }
            await RelicCmd.Obtain<RelicModel>(me);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 进化失败: " + e.Message); }
    }

    /// <summary>随机获得 1 件遗物（本体 RelicCmd.Obtain）。</summary>
    private static async Task GainRandomRelic(Player me)
    {
        try { await RelicCmd.Obtain<RelicModel>(me); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 获得遗物失败: " + e.Message); }
    }

    /// <summary>把牌组中随机 N 张牌升级（v<=0 表示整副牌组；已升级的牌由引擎自行忽略）。</summary>
    private static void UpgradeRandomInDeck(Player me, float v)
    {
        try
        {
            var deck = me.Deck?.Cards;
            if (deck is null || deck.Count == 0) return;
            var list = new List<CardModel>(deck);
            var rnd = new System.Random((int)(System.DateTime.Now.Ticks & 0x7fffffff));
            for (int i = list.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); var t = list[i]; list[i] = list[j]; list[j] = t; }
            int n = v <= 0f ? list.Count : Math.Max(1, (int)v);
            if (n > list.Count) n = list.Count;
            var rng = me.RunState!.Rng.CombatCardGeneration;
            for (int k = 0; k < n; k++)
            {
                try { CardCmd.Upgrade(list[k], MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None); }
                catch (Exception e) { GD.PrintErr("[全量遗物] 升级失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 升级失败: " + e.Message); }
    }

    /// <summary>把本场战斗四个牌堆里所有已升级的牌降级（R786，走 CardCmd.Downgrade）。</summary>
    private static void DowngradeUpgradedCombat(Player me)
    {
        try
        {
            var pcs = me.PlayerCombatState;
            if (pcs is null) return;
            var piles = new List<CardPile?> { pcs.Hand, pcs.DrawPile, pcs.DiscardPile, pcs.ExhaustPile };
            foreach (var pile in piles)
            {
                if (pile is null) continue;
                foreach (var card in new List<CardModel>(pile.Cards))
                {
                    try { if (card.IsUpgraded) CardCmd.Downgrade(card); }
                    catch (Exception e) { GD.PrintErr("[全量遗物] 降级失败: " + e.Message); }
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 降级失败: " + e.Message); }
    }

    /// <summary>让牌组中随机 N 张牌在本场战斗获得重放 1（R782 新增通道，走 CardModel.BaseReplayCount）。</summary>
    private static void ReplayRandomInDeck(Player me, float v)
    {
        try
        {
            var deck = me.Deck?.Cards;
            if (deck is null || deck.Count == 0) return;
            var list = new List<CardModel>(deck);
            var rnd = new System.Random((int)(System.DateTime.Now.Ticks & 0x7fffffff));
            for (int i = list.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); var t = list[i]; list[i] = list[j]; list[j] = t; }
            int n = v <= 0f ? list.Count : Math.Max(1, (int)v);
            if (n > list.Count) n = list.Count;
            for (int k = 0; k < n; k++)
            {
                try { list[k].BaseReplayCount += 1; }
                catch (Exception e) { GD.PrintErr("[全量遗物] 重放失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 重放失败: " + e.Message); }
    }

    /// <summary>把牌组中随机 N 张牌幻变成同稀有度的其他牌（真实现）。</summary>
    private static async Task TransformRandomInDeck(Player me, float v)
    {
        try
        {
            var deck = me.Deck?.Cards;
            if (deck is null || deck.Count == 0) return;
            int n = v <= 0f ? deck.Count : Math.Max(1, (int)v); if (n > deck.Count) n = deck.Count;
            var list = new List<CardModel>(deck);
            var rnd = new System.Random((int)(System.DateTime.Now.Ticks & 0x7fffffff));
            for (int i = list.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); var t = list[i]; list[i] = list[j]; list[j] = t; }
            var rng = me.RunState!.Rng.CombatCardGeneration;
            for (int k = 0; k < n; k++)
            {
                try { await CardCmd.TransformToRandom(list[k], rng, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None); }
                catch (Exception e) { GD.PrintErr("[全量遗物] 幻变失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 幻变失败: " + e.Message); }
    }

    private static int UnityRandom(int n) => (int)(System.DateTime.Now.Ticks % n);

    /// <summary>R710：按 tag 施加本体已有 Power（中文状态名 → 本体 Power 类型）。目标可为我方或全部敌人。</summary>
    /// <summary>
    /// R958：从弃牌堆自动打出 1 张「君王之剑」（本体 SovereignBlade）。
    /// 认牌口径双保险：①本地化标题含「君王」②内部 Id 含 SOVEREIGN，任一命中即认，避免改名后失配。
    /// 目标取第一个存活敌人；弃牌堆没有就什么也不做（不编造、不消耗）。
    /// </summary>
    private static async Task AutoPlaySovereign(PlayerChoiceContext ctx, Player me, ICombatState? combat)
    {
        try
        {
            var pcs = me.PlayerCombatState; if (pcs is null) return;
            var pile = new List<CardModel>(pcs.DiscardPile.Cards);
            CardModel? pick = null;
            foreach (var c in pile)
            {
                if (c is null) continue;
                bool hit = false;
                try { hit = (c.Title ?? "").Contains("君王"); } catch { }
                if (!hit) { try { hit = c.Id.Entry.IndexOf("SOVEREIGN", StringComparison.OrdinalIgnoreCase) >= 0; } catch { } }
                if (hit) { pick = c; break; }
            }
            if (pick is null) return;
            Creature? tgt = null;
            if (combat is not null) foreach (var e in combat.Enemies) { if (e is not null && e.CurrentHp > 0m) { tgt = e; break; } }
            await CardCmd.AutoPlay(ctx, pick, tgt);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 自动打出君王之剑失败: " + e.Message); }
    }

    private static async Task NamedPower(PlayerChoiceContext ctx, Player me, ICombatState? combat, string tag, int amount, bool toFoes)
    {
        var self = me.Creature; if (self is null || amount <= 0) return;
        List<Creature> targets = new List<Creature>();
        if (toFoes)
        {
            if (combat is not null) foreach (var e in combat.Enemies) if (e is not null) targets.Add(e);
        }
        else targets.Add(self);
        foreach (var t in targets)
        {
            try
            {
                switch (tag)
                {
                    case "Sleep": await PowerCmd.Apply<AsleepPower>(ctx, t, amount, self, null, false); break;
                    case "Intangible": await PowerCmd.Apply<IntangiblePower>(ctx, t, amount, self, null, false); break;
                    case "Shrink": await PowerCmd.Apply<ShrinkPower>(ctx, t, amount, self, null, false); break;
                    case "Regen": await PowerCmd.Apply<RegenPower>(ctx, t, amount, self, null, false); break;
                    case "Buffer": await PowerCmd.Apply<BufferPower>(ctx, t, amount, self, null, false); break;
                    case "Doom": await PowerCmd.Apply<DoomPower>(ctx, t, amount, self, null, false); break;
                    case "MachineLearning": await PowerCmd.Apply<MachineLearningPower>(ctx, t, amount, self, null, false); break;
                    case "Nightmare": await PowerCmd.Apply<NightmarePower>(ctx, t, amount, self, null, false); break;
                    case "Juggling": await PowerCmd.Apply<JugglingPower>(ctx, t, amount, self, null, false); break;
                    case "HardToKill": await PowerCmd.Apply<HardToKillPower>(ctx, t, amount, self, null, false); break;
                    case "Vigor": await PowerCmd.Apply<VigorPower>(ctx, t, amount, self, null, false); break;
                    case "Ma": await PowerCmd.Apply<GuSeerMaPower>(ctx, t, amount, self, null, false); break;
                    case "Artifact": await PowerCmd.Apply<ArtifactPower>(ctx, t, amount, self, null, false); break;
                    // R771：扩充本体 Power 通道（原文状态名与之同义者直接落本体实装）
                    case "RetainHand": await PowerCmd.Apply<RetainHandPower>(ctx, t, amount, self, null, false); break;
                    case "Barricade": await PowerCmd.Apply<BarricadePower>(ctx, t, amount, self, null, false); break;
                    case "Blur": await PowerCmd.Apply<BlurPower>(ctx, t, amount, self, null, false); break;
                    case "Duplication": await PowerCmd.Apply<DuplicationPower>(ctx, t, amount, self, null, false); break;
                    case "FreeAttack": await PowerCmd.Apply<FreeAttackPower>(ctx, t, amount, self, null, false); break;
                    case "FreeSkill": await PowerCmd.Apply<FreeSkillPower>(ctx, t, amount, self, null, false); break;
                    case "FreePower": await PowerCmd.Apply<FreePowerPower>(ctx, t, amount, self, null, false); break;
                    case "EchoForm": await PowerCmd.Apply<EchoFormPower>(ctx, t, amount, self, null, false); break;
                    case "Juggernaut": await PowerCmd.Apply<JuggernautPower>(ctx, t, amount, self, null, false); break;
                    case "Envenom": await PowerCmd.Apply<EnvenomPower>(ctx, t, amount, self, null, false); break;
                    case "NoxiousFumes": await PowerCmd.Apply<NoxiousFumesPower>(ctx, t, amount, self, null, false); break;
                    case "DoubleDamage": await PowerCmd.Apply<DoubleDamagePower>(ctx, t, amount, self, null, false); break;
                    case "Rage": await PowerCmd.Apply<RagePower>(ctx, t, amount, self, null, false); break;
                    case "FeelNoPain": await PowerCmd.Apply<FeelNoPainPower>(ctx, t, amount, self, null, false); break;
                    case "Rupture": await PowerCmd.Apply<RupturePower>(ctx, t, amount, self, null, false); break;
                    case "DemonForm": await PowerCmd.Apply<DemonFormPower>(ctx, t, amount, self, null, false); break;
                    case "ToolsOfTrade": await PowerCmd.Apply<ToolsOfTheTradePower>(ctx, t, amount, self, null, false); break;
                    case "Mayhem": await PowerCmd.Apply<MayhemPower>(ctx, t, amount, self, null, false); break;
                    case "InfiniteBlades": await PowerCmd.Apply<InfiniteBladesPower>(ctx, t, amount, self, null, false); break;
                    case "Storm": await PowerCmd.Apply<StormPower>(ctx, t, amount, self, null, false); break;
                    case "Loop": await PowerCmd.Apply<LoopPower>(ctx, t, amount, self, null, false); break;
                    case "Corruption": await PowerCmd.Apply<CorruptionPower>(ctx, t, amount, self, null, false); break;
                    case "Afterimage": await PowerCmd.Apply<AfterimagePower>(ctx, t, amount, self, null, false); break;
                    case "Panache": await PowerCmd.Apply<PanachePower>(ctx, t, amount, self, null, false); break;
                    case "Dodge": await PowerCmd.Apply<GuDodgePower>(ctx, t, amount, self, null, false); break;
                    case "EnergyNextTurn": await PowerCmd.Apply<EnergyNextTurnPower>(ctx, t, amount, self, null, false); break;
                    case "DrawNextTurn": await PowerCmd.Apply<DrawCardsNextTurnPower>(ctx, t, amount, self, null, false); break;
                    case "StarNextTurn": await PowerCmd.Apply<StarNextTurnPower>(ctx, t, amount, self, null, false); break;
                    case "BlockNextTurn": await PowerCmd.Apply<BlockNextTurnPower>(ctx, t, amount, self, null, false); break;
                    default: await GuSeerStatePowers.Apply(ctx, t, tag, amount, self); break;
                }
            }
            catch (Exception e) { GD.PrintErr("[全量遗物] 状态施加失败(" + tag + "): " + e.Message); }
        }
    }

    // R743：事件级持有集合——原来每个命中条目都做一次「遍历玩家遗物 + IsInstanceOfType」反射判定，
    // 打一张牌 167 命中 × 玩家 30 件遗物 ≈ 5000 次反射；改成进事件时扫一遍遗物取精确类型集合。
    internal static HashSet<Type> HeldSet(Player? me)
    {
        var set = new HashSet<Type>();
        if (me?.Relics is null) return set;
        foreach (var r in me.Relics) if (r is not null) set.Add(r.GetType());
        return set;
    }

    // R741：按触发建索引——8 个 Hook 每次事件都扫全表 893 条太浪费，改为每种触发一张命中表（懒建一次）
    // R742：同一张索引表顺带产出「失血修正表」与「类型→道属字典」，三条线性查找一并消掉
    private static Dictionary<SeerTrig, SeerDef[]>? _byTrig;
    private static SeerDef[]? _hpReduce;
    private static SeerDef[]? _hpCap;
    private static Dictionary<Type, string>? _daoOf;
    private static readonly object _idxLock = new object();

    private static void EnsureIndex()
    {
        if (_byTrig is not null) return;
        lock (_idxLock)
        {
            if (_byTrig is not null) return;
            var m = new Dictionary<SeerTrig, SeerDef[]>();
            foreach (SeerTrig e in Enum.GetValues(typeof(SeerTrig)))
            {
                var lst = new List<SeerDef>();
                foreach (var d in All) if (HasTrig(d, e)) lst.Add(d);
                m[e] = lst.ToArray();
            }
            var red = new List<SeerDef>();
            var cap = new List<SeerDef>();
            var dao = new Dictionary<Type, string>();
            foreach (var d in All)
            {
                bool hr = false, hc = false;
                foreach (var a in d.Acts)
                {
                    if (a.Op == SeerOp.HpLossReduce) hr = true;
                    else if (a.Op == SeerOp.HpLossCap) hc = true;
                }
                if (hr) red.Add(d);
                if (hc) cap.Add(d);
                if (!string.IsNullOrEmpty(d.Dao)) dao[d.Relic] = d.Dao!;
            }
            _hpReduce = red.ToArray();
            _hpCap = cap.ToArray();
            _daoOf = dao;
            _byTrig = m;
        }
    }

    internal static SeerDef[] ForTrig(SeerTrig t)
    {
        EnsureIndex();
        SeerDef[] arr;
        return _byTrig!.TryGetValue(t, out arr) ? arr : Array.Empty<SeerDef>();
    }

    /// <summary>R706：失血修正通道。遍历玩家持有的全量遗物，按 HpLossReduce / HpLossCap 改写失血量。</summary>
    internal static decimal AdjustHpLost(Player me, decimal amount)
    {
        decimal res = amount;
        EnsureIndex();
        var held = HeldSet(me);
        foreach (var d in _hpReduce!)
        {
            if (!held.Contains(d.Relic)) continue;
            foreach (var a in d.Acts) if (a.Op == SeerOp.HpLossReduce) res = Math.Max(0m, res - (decimal)a.V);
        }
        foreach (var d in _hpCap!)
        {
            if (!held.Contains(d.Relic)) continue;
            foreach (var a in d.Acts) if (a.Op == SeerOp.HpLossCap) res = Math.Min(res, (decimal)a.V);
        }
        return res;
    }

    private static readonly Dictionary<string, int> _counters = new Dictionary<string, int>();

    /// <summary>R783：战斗中生成的卡牌是否自动升级（由 106 号遗物在开战时置真）。</summary>
    internal static bool UpgradeGenerated;
    /// <summary>R959: 往牌组添牌时额外添一张同名牌(#420)。</summary>
    internal static bool DuplicateDeckAdd;

    /// <summary>R785：商店出售的牌是否强制已升级。</summary>
    internal static bool MerchantUpgradeAll;

    /// <summary>R785：商店商品涨价百分比（0 表示不涨）。</summary>
    internal static float MerchantPricePct;

    internal static void ResetCounters() { _counters.Clear(); UpgradeGenerated = false; DuplicateDeckAdd = false; }

    internal static async Task Run(SeerTrig trig, Player? me, ICombatState? cs, CardModel? card = null, Type? only = null)
    {
        if (me?.Creature is null) return;
        var ctx = new ThrowingPlayerChoiceContext();
        var held = HeldSet(me);
        try { GuHandLimit.Seer = SeerHandLimit(held); } catch { }
        foreach (var d in ForTrig(trig))
        {
            try
            {
                if (only is not null && d.Relic != only) continue;
                if (!held.Contains(d.Relic)) continue;
                var _actsRun = d.Acts;
                if (d.ByTrig is not null)
                {
                    SeerAct[]? _bt;
                    _actsRun = d.ByTrig.TryGetValue(trig, out _bt) ? _bt : Array.Empty<SeerAct>();
                }
                for (int ai = 0; ai < _actsRun.Length; ai++)
                {
                    var a = _actsRun[ai];
                    if (!CondMet(a.Cond, me, cs, card, a.V)) continue;
                    if (a.Period > 0)
                    {
                        string ckey = d.Id + "#" + ai;
                        int cn2; _counters.TryGetValue(ckey, out cn2); cn2++;
                        if (cn2 < a.Period) { _counters[ckey] = cn2; continue; }
                        _counters[ckey] = 0;
                    }
                    try { await Apply(a, me, cs, ctx, d.Relic, card); }
                    catch (Exception e) { GD.PrintErr("[全量遗物] " + d.Id + " 动作失败: " + e.Message); }
                }
            }
            catch (Exception e) { GD.PrintErr("[全量遗物] " + d.Id + " 分派失败: " + e.Message); }
        }
    }

    /// <summary>
    /// R963：把「持有中的全量遗物」给出的手牌上限加成汇总成一个数，供既有
    /// <c>GuHandLimitPatch</c>（本体 CardPile.MaxCardsInHand 的 Postfix）统一加。
    /// 只统计持有中的遗物，不持有即 0，跨局不残留。
    /// </summary>
    private static int SeerHandLimit(HashSet<Type> held)
    {
        int sum = 0;
        foreach (var d in All)
        {
            if (!held.Contains(d.Relic)) continue;
            foreach (var a in d.Acts)
                if (a.Op == SeerOp.HandLimitUp) sum += (int)a.V;
        }
        return sum;
    }

    internal static void RunObtain(RelicModel relic, Player player)
    {
        if (relic is null || player is null) return;
        var held2 = HeldSet(player);
        foreach (var d in ForTrig(SeerTrig.Obtain))
        {
            if (d.Relic != relic.GetType()) continue;
            try
            {
                foreach (var a in d.Acts)
                {
                    try
                    {
                        var t = Apply(a, player, null, new ThrowingPlayerChoiceContext());
                        t.ContinueWith(x => { }, TaskScheduler.Default);
                    }
                    catch (Exception e) { GD.PrintErr("[全量遗物] obtain 动作失败: " + d.Id + ": " + e.Message); }
                }
            }
            catch (Exception e) { GD.PrintErr("[全量遗物] obtain 分派失败: " + d.Id + ": " + e.Message); }
        }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuSeerAllCombatStartPatch
{
    [HarmonyPostfix]
    private static void Post(IRunState runState, ICombatState? combatState)
    {
        try { var me = runState is null ? null : LocalContext.GetMe(runState); GuSeerAllEngine.ResetCounters(); _ = GuSeerAllEngine.Run(SeerTrig.CombatStart, me, combatState); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 开战失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardGeneratedForCombat))]
internal static class GuSeerAllCardGeneratedPatch
{
    [HarmonyPostfix]
    private static void Post(ICombatState combatState, CardModel card, Player? creator)
    {
        try
        {
            if (!GuSeerAllEngine.UpgradeGenerated || card is null) return;
            if (creator is null || !LocalContext.IsMe(creator)) return;
            if (card.IsUpgraded) return;
            CardCmd.Upgrade(card, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 生成卡升级失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuSeerAllTurnStartPatch
{
    [HarmonyPostfix]
    private static void Post(ICombatState combatState, CombatSide side)
    {
        try
        {
            if (side != CombatSide.Player) return;
            GuSeerAllEngine.CardsPlayedThisTurnLocal = 0;
            GuSeerAllEngine.AttackStreakLocal = 0;
            var me = LocalContext.GetMe(combatState); _ = GuSeerAllEngine.Run(SeerTrig.SideTurnStart, me, combatState);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 回合开始失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
internal static class GuSeerAllTurnEndPatch
{
    [HarmonyPostfix]
    private static void Post(ICombatState combatState, CombatSide side)
    {
        try { if (side != CombatSide.Player) return; var me = LocalContext.GetMe(combatState); _ = GuSeerAllEngine.Run(SeerTrig.SideTurnEnd, me, combatState); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 回合结束失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuSeerAllCardPlayedPatch
{
    [HarmonyPostfix]
    private static void Post(CardPlay cardPlay)
    {
        try
        {
            var me = cardPlay?.Player; if (me is null) return;
            if (LocalContext.IsMe(me))
            {
                GuSeerAllEngine.CardsPlayedThisTurnLocal++;
                if (cardPlay!.Card is not null && cardPlay.Card.Type == CardType.Attack) GuSeerAllEngine.AttackStreakLocal++;
                else GuSeerAllEngine.AttackStreakLocal = 0;
            }
            _ = GuSeerAllEngine.Run(SeerTrig.CardPlayed, me, null, cardPlay.Card);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 出牌失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCardRemoved))]
internal static class GuSeerAllCardRemovedPatch
{
    [HarmonyPostfix]
    private static void Post(IRunState runState, CardModel card)
    {
        try
        {
            var me = runState is null ? null : LocalContext.GetMe(runState);
            _ = GuSeerAllEngine.Run(SeerTrig.CardRemoved, me, null);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 移除牌失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMerchantCardCreationResults))]
internal static class GuSeerAllMerchantCardsPatch
{
    // 商店生成卡列表：按索引绑定参数，避免签名里泛型列表名字不匹配
    [HarmonyPostfix]
    private static void Post(object __0, Player __1, System.Collections.Generic.List<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult> __2)
    {
        try
        {
            if (!GuSeerAllEngine.MerchantUpgradeAll || __1 is null || !LocalContext.IsMe(__1) || __2 is null) return;
            foreach (var item in __2)
            {
                var card = item?.Card;
                if (card is null || card.IsUpgraded) continue;
                CardCmd.Upgrade(card, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None);
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 商店卡升级失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMerchantPrice))]
internal static class GuSeerAllMerchantPricePatch
{
    [HarmonyPostfix]
    private static void Post(object __0, Player __1, object __2, Decimal __3, ref Decimal __result)
    {
        try
        {
            if (__1 is null || !LocalContext.IsMe(__1)) return;
            var pct = GuSeerAllEngine.MerchantPricePct;
            if (pct <= 0f) return;
            __result = __result * (1m + (decimal)pct / 100m);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 商店涨价失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterHandEmptied))]
internal static class GuSeerAllHandEmptiedPatch
{
    [HarmonyPostfix]
    private static void Post(ICombatState combatState, PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player is null || !LocalContext.IsMe(player)) return;
            _ = GuSeerAllEngine.Run(SeerTrig.HandEmptied, player, combatState);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 手牌清空失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain), new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
internal static class GuSeerAllObtainPatch
{
    [HarmonyPostfix]
    private static void Post(RelicModel relic, Player player)
    {
        try { if (player is null || !LocalContext.IsMe(player)) return; GuSeerAllEngine.RunObtain(relic, player); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 获得失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDamageReceived))]
internal static class GuSeerAllDamagePatch
{
    [HarmonyPostfix]
    private static void Post(PlayerChoiceContext choiceContext, Creature target, DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        try
        {
            if (target is null || result.UnblockedDamage <= 0) return;
            var me = target.Player; if (me is null || !LocalContext.IsMe(me)) return;
            _ = GuSeerAllEngine.Run(SeerTrig.DamageReceived, me, null);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 受击失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyHpLost))]
internal static class GuSeerAllHpLostPatch
{
    // 参数按索引绑定（__0=IRunState, __1=ICombatState, __2=Creature target），避免参数名不匹配导致补丁失效
    [HarmonyPostfix]
    private static void Post(object __0, object __1, Creature __2, ref Decimal __result)
    {
        try
        {
            if (__2 is null || __result <= 0m) return;
            var me = __2.Player; if (me is null || !LocalContext.IsMe(me)) return;
            __result = GuSeerAllEngine.AdjustHpLost(me, __result);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 失血修正失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
internal static class GuSeerAllCombatEndPatch
{
    [HarmonyPostfix]
    private static void Post(ICombatState? combatState)
    {
        try { var me = combatState is null ? null : LocalContext.GetMe(combatState); _ = GuSeerAllEngine.Run(SeerTrig.CombatEnd, me, combatState); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 战斗结束失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
internal static class GuSeerAllRoomEnteredPatch
{
    [HarmonyPostfix]
    private static void Post(IRunState runState)
    {
        try { var me = runState is null ? null : LocalContext.GetMe(runState); _ = GuSeerAllEngine.Run(SeerTrig.RoomEntered, me, null); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 进房失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionUsed))]
internal static class GuSeerAllPotionPatch
{
    [HarmonyPostfix]
    private static void Post(IRunState runState, ICombatState? combatState, PotionModel potion, Creature? target)
    {
        try { var me = runState is null ? null : LocalContext.GetMe(runState); _ = GuSeerAllEngine.Run(SeerTrig.PotionUsed, me, combatState); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 用药失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRestSiteHeal))]
internal static class GuSeerAllRestHealPatch
{
    [HarmonyPostfix]
    private static void Post(IRunState runState, Player player, bool isMimicked)
    {
        try { if (player is null || !LocalContext.IsMe(player)) return; _ = GuSeerAllEngine.Run(SeerTrig.RestHeal, player, null); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 休息失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRestSiteSmith))]
internal static class GuSeerAllRestSmithPatch
{
    [HarmonyPostfix]
    private static void Post(IRunState runState, Player player)
    {
        try { if (player is null || !LocalContext.IsMe(player)) return; _ = GuSeerAllEngine.Run(SeerTrig.RestHeal, player, null); }
        catch (Exception e) { GD.PrintErr("[全量遗物] 锻造失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardExhausted))]
internal static class GuSeerAllExhaustPatch
{
    [HarmonyPostfix]
    private static void Post(PlayerChoiceContext choiceContext, CardModel card, bool causedByEthereal)
    {
        try
        {
            var me = card?.Owner; if (me is null || !LocalContext.IsMe(me)) return;
            _ = GuSeerAllEngine.Run(SeerTrig.CardExhausted, me, null, card);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 消耗失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardDiscarded))]
internal static class GuSeerAllDiscardPatch
{
    [HarmonyPostfix]
    private static void Post(PlayerChoiceContext choiceContext, CardModel card)
    {
        try
        {
            var me = card?.Owner; if (me is null || !LocalContext.IsMe(me)) return;
            _ = GuSeerAllEngine.Run(SeerTrig.CardDiscarded, me, null, card);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 弃牌失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCurrentHpChanged))]
internal static class GuSeerAllHpChangedPatch
{
    [HarmonyPostfix]
    private static void Post(IRunState runState, ICombatState? combatState, Creature creature, decimal delta)
    {
        try
        {
            if (creature is null || delta >= 0) return;
            var me = creature.Player; if (me is null || !LocalContext.IsMe(me)) return;
            _ = GuSeerAllEngine.Run(SeerTrig.HpChanged, me, combatState);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 生命变化失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterShuffle))]
internal static class GuSeerAllShufflePatch
{
    [HarmonyPostfix]
    private static void Post(ICombatState combatState, PlayerChoiceContext choiceContext, Player shuffler)
    {
        try
        {
            if (shuffler is null || !LocalContext.IsMe(shuffler)) return;
            _ = GuSeerAllEngine.Run(SeerTrig.Shuffle, shuffler, combatState);
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 洗牌失败: " + e.Message); }
    }
}

/// <summary>
/// 被动伤害修正（R681）：挂 <c>Hook.ModifyDamage</c> Postfix，只吃「倍率段」一次，
/// 只作用于「本地玩家出手的有威力攻击」，按持有遗物的 DmgMods 累乘。
/// 口径与 <c>GuDamageBoostPower</c> / 本体 Strength 同路（Additive 先求和，乘区逐个连乘）。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class GuSeerAllDmgModPatch
{
    [HarmonyPostfix]
    private static void Post(ICombatState? combatState, Creature? dealer, Creature? target, ValueProp props,
        MegaCrit.Sts2.Core.Models.CardModel? cardSource,
        ModifyDamageHookType modifyDamageHookType, CardPreviewMode previewMode, ref decimal __result)
    {
        try
        {
            if (!modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative)) return;
            if (__result <= 0m) return;

            // R1004：#464 我方本回合出牌数 ≤ 阈值时，受到的伤害减半
            var tgtPlayer = target?.Player;
            if (tgtPlayer is not null && LocalContext.IsMe(tgtPlayer)
                && (dealer?.Player is null || !LocalContext.IsMe(dealer.Player)))
            {
                foreach (var kv in GuSeerAllEngine.TakenHalfIfCardsLe)
                {
                    if (!GuXianGuRelicUtil.Has(tgtPlayer, kv.Key)) continue;
                    if (GuSeerAllEngine.CardsPlayedThisTurnLocal <= kv.Value)
                        __result = Math.Floor(__result / 2m);
                }
                return;
            }

            if (dealer?.Player is null || !LocalContext.IsMe(dealer.Player)) return;
            if (!props.IsPoweredAttack()) return;

            Player me = dealer.Player;
            Creature? self = me.Creature; if (self is null) return;

            decimal mult = 1m;
            decimal addFlat = 0m;
            foreach (var d in GuSeerAllEngine.All)
            {
                if (d.DmgMods.Length == 0) continue;
                if (!GuXianGuRelicUtil.Has(me, d.Relic)) continue;
                foreach (var m in d.DmgMods)
                {
                    if (m.Kind == SeerDmgKind.PerHpLostPct)
                    {
                        decimal max = self.MaxHp, cur = self.CurrentHp;
                        decimal lost = max - cur;
                        if (lost <= 0m) continue;
                        decimal half = max / 2m;
                        decimal eff = lost + (lost > half ? lost - half : 0m);   // 低于半血的部分翻倍
                        mult *= 1m + eff * (decimal)m.V / 100m;
                    }
                    else if (m.Kind == SeerDmgKind.PctBoost)
                    {
                        mult *= 1m + (decimal)m.V / 100m;
                    }
                    else if (m.Kind == SeerDmgKind.PctBoostTargetAttacking)
                    {
                        if (IsAttackingTarget(target)) mult *= 1m + (decimal)m.V / 100m;
                    }
                    else if (m.Kind == SeerDmgKind.PctBoostTargetVulnerable)
                    {
                        if (target?.GetPower<VulnerablePower>() is not null) mult *= 1m + (decimal)m.V / 100m;
                    }
                    else if (m.Kind == SeerDmgKind.PctPerDeckCardNameContains)
                    {
                        // R1002：牌组里每有一张牌名含 Tag 的牌，增伤 V%
                        string? tg = m.Tag;
                        if (!string.IsNullOrEmpty(tg))
                        {
                            int cnt = 0;
                            var dc = me.Deck?.Cards;
                            if (dc != null)
                                foreach (var c in dc)
                                {
                                    string? t = c?.Title;
                                    if (!string.IsNullOrEmpty(t) && t!.Contains(tg!)) cnt++;
                                }
                            if (cnt > 0) mult *= 1m + cnt * (decimal)m.V / 100m;
                        }
                    }
                    else if (m.Kind == SeerDmgKind.FlatIfCardNameContains)
                    {
                        // R1001：牌名含 Tag 子串（如「打击」）才加固定伤害；拿不到牌名时不生效
                        string? title = cardSource?.Title;
                        if (!string.IsNullOrEmpty(m.Tag) && !string.IsNullOrEmpty(title) && title!.Contains(m.Tag!))
                            addFlat += (decimal)m.V;
                    }
                    else if (m.Kind == SeerDmgKind.PctIfCardNameContains)
                    {
                        // R1025：牌名含 Tag 子串时乘算增伤（V=100 ⇒ 双倍）
                        string? title2 = cardSource?.Title;
                        if (!string.IsNullOrEmpty(m.Tag) && !string.IsNullOrEmpty(title2) && title2!.Contains(m.Tag!))
                            mult *= 1m + (decimal)m.V / 100m;
                    }
                    else if (m.Kind == SeerDmgKind.FlatIfCardEnchanted)
                    {
                        // R1025：当前打出的这张牌带附魔才加固定伤害
                        try
                        {
                            if (cardSource?.Enchantment is not null) addFlat += (decimal)m.V;
                        }
                        catch { /* 读不到附魔就当没有，不阻断伤害结算 */ }
                    }
                }
            }
            // R1004：#273 连续攻击增伤（按当前连续数）
            if (GuSeerAllEngine.AttackStreakLocal > 0)
            {
                foreach (var kv in GuSeerAllEngine.StreakAttackPct)
                {
                    if (!GuXianGuRelicUtil.Has(me, kv.Key)) continue;
                    mult *= 1m + GuSeerAllEngine.AttackStreakLocal * (decimal)kv.Value / 100m;
                }
            }
            if (addFlat != 0m) __result += addFlat;
            if (mult != 1m) __result = __result * mult;
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 增伤修正失败: " + e.Message); }
    }

    /// <summary>目标的当前意图里是否有攻击意图（防御式：任何异常一律按「不是攻击」处理）。</summary>
    private static bool IsAttackingTarget(Creature? c)
    {
        try
        {
            var mv = c?.Monster?.NextMove;
            if (mv is null) return false;
            var intents = mv.Intents;
            if (intents is null) return false;
            foreach (var it in intents)
            {
                if (it is null) continue;
                if (it is AttackIntent) return true;
                if (it.GetType().Name.Contains("Attack")) return true;
            }
        }
        catch { }
        return false;
    }
}
