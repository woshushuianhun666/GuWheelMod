#nullable enable
// 星道 · 星卜组（R461 落地，R463 按用户「6 条降级点都做」补齐）
//
// 来源：工坊 3827078973（Luluka）Fortune 25 张，逐张映射见
//   03_中间产物\食道星道_全量复刻_20261218\映射_露露卡112张_食道星道.md §4
//
// 机制：`GuFortune`（标记表 + Hook.AfterCardDrawn 抽牌后检卜 + 帧队列 CardCmd.AutoPlay）。
//
// R463 补齐（此前 6 条降级点全部消掉）：
//   ① 「看顶 N 挑 M」选牌 UI ⇒ 新 op `fortunepeek`（CardSelectCmd.FromSimpleGrid + CardSelectorPrefs，
//      照 Yjcm 武诸葛亮观星 GuanXingHelper 的同一套本体 API）；卜顶类卡全改走它；
//   ② 「因卜打出额外重放」⇒ op `replaynext`（写 CardModel.ExtraReplayThisTurn）；
//      「因卜打出强化 +50%」⇒ op `fortboost`（GuFortuneBoostPower，基类 Boosted 乘 1.5）；
//   ③ 「每回合开始卜顶」⇒ GuFortuneTurnPower.AfterPlayerTurnStart；诚晶蛊打出时施加；
//   ④ 「X 费」⇒ 尽借蛊 override HasEnergyCostX + op `fortunepeekx`（ResolveEnergyXValue 读实际花费）；
//   ⑤ 星读蛊「引发星阵抽 2」⇒ op `arraydraw`；预示蛊「因卜点亮翻倍」⇒ op `autoseal`；
//   ⑥ 王牌蛊 4 段本就用 `autohit` + InAutoPlay，保持。
#nullable disable
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

// ── 二转 ─────────────────────────────────────────────────

/// <summary>二转·牌语蛊：7 伤 + 看顶 2 挑 2 卜之。</summary>
public sealed class GuXingPaiYuGu : GuShiXingOpCard
{
    public GuXingPaiYuGu() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy,
        new[] { ("Damage", 7) }, new[] { ("Damage", 10) },
        new[] { new[] { "hit", "Damage" }, new[] { "fortunepeek", "2", "2" } }) { }
}

/// <summary>二转·卜步蛊：8 伤 + 卜手牌 1 张并置顶。</summary>
public sealed class GuXingBuBuGu : GuShiXingOpCard
{
    public GuXingBuBuGu() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy,
        new[] { ("Damage", 8) }, new[] { ("Damage", 11) },
        new[] { new[] { "hit", "Damage" }, new[] { "fortunehand", "1" } }) { }
}

/// <summary>二转·初卜蛊：看顶 1 挑 1 卜之 + 抽 1。</summary>
public sealed class GuXingChuBuGu : GuShiXingOpCard
{
    public GuXingChuBuGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 2) },
        new[] { new[] { "fortunepeek", "1", "1" }, new[] { "draw", "Draw" } }) { }
}

/// <summary>二转·幸运蛊：8 格挡 + 卜手牌 1 张。</summary>
public sealed class GuXingXingYunGu : GuShiXingOpCard
{
    public GuXingXingYunGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Block", 8) }, new[] { ("Block", 11) },
        new[] { new[] { "block", "Block" }, new[] { "fortunehand", "1" } }) { }
}

/// <summary>二转·署名蛊：卜弃牌堆顶 1 张置顶 + 抽 1，消耗。</summary>
public sealed class GuXingShuMingGu : GuShiXingOpCard
{
    public GuXingShuMingGu() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 2) },
        new[] { new[] { "fortunediscard", "1" }, new[] { "draw", "Draw" } }, exhaust: true) { }
}

// ── 三转 ─────────────────────────────────────────────────

/// <summary>三转·命运蛊：4 伤 ×3 + 看顶 1 挑 1 卜之（卜中打出时抽 1）。</summary>
public sealed class GuXingMingYunGu : GuShiXingOpCard
{
    public GuXingMingYunGu() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 4) }, new[] { ("Damage", 6) },
        new[] { new[] { "hit", "Damage", "3" }, new[] { "fortunepeek", "1", "1", "draw", "1" } }) { }
}

/// <summary>三转·书面蛊：16 伤 + 取抽牌堆一张攻击牌卜并置顶。</summary>
public sealed class GuXingShuMianGu : GuShiXingOpCard
{
    public GuXingShuMianGu() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 16) }, new[] { ("Damage", 20) },
        new[] { new[] { "hit", "Damage" }, new[] { "pullattack" } }) { }
}

/// <summary>三转·宿命蛊：6 伤；本场每因卜自动打出 1 张再加 3 伤；打出后卜本牌。</summary>
public sealed class GuXingSuMingGu : GuShiXingOpCard
{
    public GuXingSuMingGu() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 6) }, new[] { ("Damage", 9) },
        new[] { new[] { "hit", "Damage" }, new[] { "autobonus", "3" }, new[] { "fortuneself" } }) { }
}

/// <summary>三转·换签蛊：卜手牌 2 张置顶 + 抽 2。</summary>
public sealed class GuXingHuanQianGu : GuShiXingOpCard
{
    public GuXingHuanQianGu() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Draw", 2) }, new[] { ("Draw", 3) },
        new[] { new[] { "fortunehand", "2" }, new[] { "draw", "Draw" } }) { }
}

/// <summary>三转·晶球蛊：看顶 5 挑 2 卜之 + 抽 1。</summary>
public sealed class GuXingJingQiuGu : GuShiXingOpCard
{
    public GuXingJingQiuGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 2) },
        new[] { new[] { "fortunepeek", "5", "2" }, new[] { "draw", "Draw" } }) { }
}

/// <summary>三转·吞签蛊：吃至多 2 张手牌 + 看顶 3 挑 3 卜之 + 抽 1。</summary>
public sealed class GuXingTunQianGu : GuShiXingOpCard
{
    public GuXingTunQianGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 2) },
        new[] { new[] { "eat", "2" }, new[] { "fortunepeek", "3", "3" }, new[] { "draw", "Draw" } }) { }
}

/// <summary>三转·星读蛊：点亮原始星云 + 看顶 2 挑 2 卜之；本场星阵已结算过则再抽 2。</summary>
public sealed class GuXingXingDuGu : GuShiXingOpCard
{
    public GuXingXingDuGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "seal", "Dawn", "1" }, new[] { "fortunepeek", "2", "2" }, new[] { "arraydraw", "2" } }) { }
}

// ── 四转 ─────────────────────────────────────────────────

/// <summary>四转·迟运蛊：卜手牌 1 张置顶 + 抽 1。</summary>
public sealed class GuXingChiYunGu : GuShiXingOpCard
{
    public GuXingChiYunGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 2) },
        new[] { new[] { "fortunehand", "1" }, new[] { "draw", "Draw" } }) { }
}

/// <summary>四转·再问蛊：看顶 1 挑 1 卜之 + 抽 1；下一次因卜打出的牌额外重放 1 次。</summary>
public sealed class GuXingZaiWenGu : GuShiXingOpCard
{
    public GuXingZaiWenGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 2) },
        new[] { new[] { "fortunepeek", "1", "1" }, new[] { "draw", "Draw" }, new[] { "replaynext", "1" } }) { }
}

/// <summary>四转·前运蛊：8 格挡 + 看顶 2 挑 2 卜之（卜中打出时各得 8 格挡）。</summary>
public sealed class GuXingQianYunGu : GuShiXingOpCard
{
    public GuXingQianYunGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Block", 8) }, new[] { ("Block", 11) },
        new[] { new[] { "block", "Block" }, new[] { "fortunepeek", "2", "2", "block", "8" } }) { }
}

/// <summary>四转·好事蛊（能力）：每因卜自动打出 1 张抽 1 张；打出时看顶 2 挑 2 卜之。</summary>
public sealed class GuXingHaoShiGu : GuShiXingOpCard
{
    public GuXingHaoShiGu() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "fortdraw", "1" }, new[] { "fortunepeek", "2", "2" } }) { }
}

/// <summary>四转·受祝蛊（能力）：每因卜自动打出 1 张得 4 格挡；打出时看顶 2 挑 2 卜之 + 抽 1。</summary>
public sealed class GuXingShouZhuGu : GuShiXingOpCard
{
    public GuXingShouZhuGu() : base(1, CardType.Power, CardRarity.Rare, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 2) },
        new[] { new[] { "fortblock", "1" }, new[] { "fortunepeek", "2", "2" }, new[] { "draw", "Draw" } }) { }
}

// ── 五转 ─────────────────────────────────────────────────

/// <summary>五转·王牌蛊：18 伤；因卜自动打出时改打 4 段。</summary>
public sealed class GuXingWangPaiGu : GuShiXingOpCard
{
    public GuXingWangPaiGu() : base(3, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
        new[] { ("Damage", 18) }, new[] { ("Damage", 24) },
        new[] { new[] { "hit", "Damage" }, new[] { "autohit", "Damage", "3" } }) { }
}

/// <summary>五转·预示蛊：点亮较小恒星/中子星/原始星云各 1（因卜打出时各 2）+ 看顶 3 挑 3 卜之。</summary>
public sealed class GuXingYuShiGu : GuShiXingOpCard
{
    public GuXingYuShiGu() : base(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
        new[] { ("Damage", 10) }, new[] { ("Damage", 14) },
        new[] { new[] { "hit", "Damage" }, new[] { "seal", "Comet", "1" }, new[] { "seal", "Mirror", "1" },
                  new[] { "seal", "Dawn", "1" }, new[] { "autoseal", "Comet", "1" }, new[] { "autoseal", "Mirror", "1" },
                  new[] { "autoseal", "Dawn", "1" }, new[] { "fortunepeek", "3", "3" } }) { }
}

/// <summary>五转·重洗蛊：卜弃牌堆全部攻/技/能并洗回抽牌堆，抽 5，消耗。</summary>
public sealed class GuXingChongXiGu : GuShiXingOpCard
{
    public GuXingChongXiGu() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Draw", 5) }, new[] { ("Draw", 6) },
        new[] { new[] { "fortuneall" }, new[] { "draw", "Draw" } }, exhaust: true) { }
}

/// <summary>五转·借明蛊：看顶 3 挑 3 卜之，各复制一张入手，消耗。</summary>
public sealed class GuXingJieMingGu : GuShiXingOpCard
{
    public GuXingJieMingGu() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "fortunepeek", "3", "3" }, new[] { "copytop", "3" } }, exhaust: true) { }
}

// ── 六转 ─────────────────────────────────────────────────

/// <summary>六转·诚晶蛊：看顶 2 挑 2 卜之 + 抽 1；此后每回合开始卜顶 2 + 抽 1。</summary>
public sealed class GuXingChengJingGu : GuShiXingOpCard
{
    public GuXingChengJingGu() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 2) },
        new[] { new[] { "fortunepeek", "2", "2" }, new[] { "draw", "Draw" }, new[] { "fortturn" } }) { }
}

/// <summary>六转·宠儿蛊：看顶 2 挑 2 卜之；此后因卜打出的牌伤害/格挡 +50%。</summary>
public sealed class GuXingChongErGu : GuShiXingOpCard
{
    public GuXingChongErGu() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "fortunepeek", "2", "2" }, new[] { "fortboost" } }) { }
}

/// <summary>六转·见终蛊：看顶 3 挑 3 卜之 + 抽 2。</summary>
public sealed class GuXingJianZhongGu : GuShiXingOpCard
{
    public GuXingJianZhongGu() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Draw", 2) }, new[] { ("Draw", 3) },
        new[] { new[] { "fortunepeek", "3", "3" }, new[] { "draw", "Draw" } }) { }
}

// ── 七转 ─────────────────────────────────────────────────

/// <summary>
/// 七转·尽借蛊：X 费 —— 看顶 X 挑 X 卜之 + 抽 X，消耗。
/// X 费走 CardModel.HasEnergyCostX（protected virtual，需子类 override，不能靠基类字段）。
/// </summary>
public sealed class GuXingJinJieGu : GuShiXingOpCard
{
    protected override bool HasEnergyCostX => true;

    public GuXingJinJieGu() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 1) },
        new[] { new[] { "fortunepeekx" } }, exhaust: true) { }
}
