#nullable enable
// §5 通用组 + §6 补牌（2026-12-19）—— 露露卡 112 张里最后能真做的 17 张。
//
// 本轮新增 op（GuShiXingOpCard.cs）：
//   costdown / freehand / consumejinx / copyplay / eatsplash / stealall /
//   flusharray / eatall / takeback / cleanse / pickdraw / swap / copydiscard
//
// 另有 5 张按机制缺件押后，不在本文件（卡面也不出）：
//   名帖蛊（下回合延迟再打一次，需延迟 Power）
//   脱稿蛊（每回合首次手动/自动出牌得能量，需出牌后钩子 Power）
//   珍藏蛊（每回合回手 + 每次打出累加强化值，需常驻 Power + 账本）
//   护后蛊（本回合每次出牌再得格挡，需出牌后钩子 Power）
//   不孤蛊（每次自动出牌得能量，需自动出牌钩子 Power）
// `择一` 在原作是选项容器、不进牌池，无独立卡。
#nullable disable
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

// ── 一转 ─────────────────────────────────────────────────

/// <summary>一转·初蜜蛊：6 格挡；造 1 份香草饵。</summary>
public sealed class GuShiChuMiGu : GuShiXingOpCard
{
    public GuShiChuMiGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Block", 6) }, new[] { ("Block", 8) },
        new[]
        {
            new[] { "block", "Block" },
            new[] { "make", "香草", "1" }
        }) { }
}

// ── 二转 ─────────────────────────────────────────────────

/// <summary>二转·换装蛊：弃至多 2 张手牌，抽 3 张；然后选 1 张手牌，本回合费用 −1。</summary>
public sealed class GuShiHuanZhuangGu : GuShiXingOpCard
{
    public GuShiHuanZhuangGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Count", 2), ("Draw", 3) }, new[] { ("Count", 3), ("Draw", 3) },
        new[]
        {
            new[] { "discard", "Count" },
            new[] { "draw", "Draw" },
            new[] { "costdown", "1" }
        }) { }
}

/// <summary>二转·园艺蛊：6 格挡；可消耗手中 1 张诅咒或状态牌，否则抽 1 张。</summary>
public sealed class GuShiYuanYiGu : GuShiXingOpCard
{
    public GuShiYuanYiGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Block", 6), ("Draw", 1) }, new[] { ("Block", 9), ("Draw", 1) },
        new[]
        {
            new[] { "block", "Block" },
            new[] { "consumejinx", "Draw" }
        }) { }
}

// ── 三转 ─────────────────────────────────────────────────

/// <summary>三转·掉包蛊：选 1 张手牌与弃牌堆 1 张互换；换入的牌本场 0 费并获得保留。</summary>
public sealed class GuShiDiaoBaoGu : GuShiXingOpCard
{
    public GuShiDiaoBaoGu() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "swap" }
        }) { }
}

/// <summary>三转·旧影蛊：复制弃牌堆 1 张牌；复制品本场 0 费、消耗，入手。</summary>
public sealed class GuShiJiuYingGu : GuShiXingOpCard
{
    public GuShiJiuYingGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "copydiscard" }
        }) { }
}

/// <summary>三转·莲香蛊：解除自身全部减益；从消耗堆取回 1 张牌并获得保留。</summary>
public sealed class GuShiLianXiangGu : GuShiXingOpCard
{
    public GuShiLianXiangGu() : base(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "cleanse" },
            new[] { "takeback", "Count" }
        }) { }
}

// ── 四转 ─────────────────────────────────────────────────

/// <summary>四转·别室蛊：从抽牌堆选 2 张牌入手，获得保留。</summary>
public sealed class GuShiBieShiGu : GuShiXingOpCard
{
    public GuShiBieShiGu() : base(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 2) }, new[] { ("Count", 3) },
        new[]
        {
            new[] { "pickdraw", "Count" }
        }) { }
}

/// <summary>四转·伪造蛊：夺取目标全部格挡；造成 8 伤害。目标无格挡时改为攻击 2 次。</summary>
public sealed class GuShiWeiZaoGu : GuShiXingOpCard
{
    public GuShiWeiZaoGu() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 8) }, new[] { ("Damage", 11) },
        new[]
        {
            new[] { "stealall", "Damage" }
        }) { }
}

// ── 六转 ─────────────────────────────────────────────────

/// <summary>六转·揭面蛊：本回合手中所有牌费用变为 0；抽 2 张。消耗。</summary>
public sealed class GuShiJieMianGu : GuShiXingOpCard
{
    public GuShiJieMianGu() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Draw", 2) }, new[] { ("Draw", 3) },
        new[]
        {
            new[] { "freehand" },
            new[] { "draw", "Draw" }
        }, exhaust: true) { }
}

// ── 八转 ─────────────────────────────────────────────────

/// <summary>八转·分甘蛊：造 1 份双色饵。</summary>
public sealed class GuShiFenGanGu : GuShiXingOpCard
{
    public GuShiFenGanGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "make", "双色", "Count" }
        }) { }
}

/// <summary>八转·共翻蛊：看抽牌堆顶 3 张，挑 1 张卜为刻星；抽 1 张。消耗。</summary>
public sealed class GuShiGongFanGu : GuShiXingOpCard
{
    public GuShiGongFanGu() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Peek", 3), ("Pick", 1), ("Draw", 1) }, new[] { ("Peek", 4), ("Pick", 2), ("Draw", 1) },
        new[]
        {
            new[] { "fortunepeek", "Peek", "Pick" },
            new[] { "draw", "Draw" }
        }, exhaust: true) { }
}

/// <summary>八转·并肩蛊：选 1 张手牌复制一份，本场 0 费并立刻免费打出一次。消耗。</summary>
public sealed class GuShiBingJianGu : GuShiXingOpCard
{
    public GuShiBingJianGu() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "copyplay" }
        }, exhaust: true) { }
}

/// <summary>八转·聚光蛊：吃 1 张手牌，按其增幅 3 倍对所有敌人造成伤害，并获得等量格挡。消耗。</summary>
public sealed class GuShiJuGuangGu : GuShiXingOpCard
{
    public GuShiJuGuangGu() : base(2, CardType.Attack, CardRarity.Rare, TargetType.AllEnemies,
        new[] { ("Times", 3) }, new[] { ("Times", 4) },
        new[]
        {
            new[] { "eatsplash", "Times" }
        }, exhaust: true) { }
}

/// <summary>八转·同炉蛊：从消耗堆取回 1 张已吃掉的牌，获得保留。消耗。</summary>
public sealed class GuShiTongLuGu : GuShiXingOpCard
{
    public GuShiTongLuGu() : base(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "takeback", "Count" }
        }, exhaust: true) { }
}

// ── 九转 ─────────────────────────────────────────────────

/// <summary>九转·饕餮蛊：吃光全部手牌，每张提供的增幅 2 倍。消耗。</summary>
public sealed class GuShiTaoTieGu : GuShiXingOpCard
{
    public GuShiTaoTieGu() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Times", 2) }, new[] { ("Times", 2) },
        new[]
        {
            new[] { "eatall", "Times" }
        }, exhaust: true) { }
}

/// <summary>九转·晶明蛊：把抽牌堆顶 3 张卜为刻星；造 1 份星屑饵；吃至多 2 张；点亮 1 枚指定繁星；抽 2 张。消耗。</summary>
public sealed class GuXingJingMingGu : GuShiXingOpCard
{
    public GuXingJingMingGu() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Peek", 3), ("Count", 2), ("Draw", 2) }, new[] { ("Peek", 4), ("Count", 3), ("Draw", 2) },
        new[]
        {
            new[] { "fortunetop", "Peek" },
            new[] { "make", "星屑", "1" },
            new[] { "eat", "Count" },
            new[] { "pocket", "any", "1" },
            new[] { "draw", "Draw" }
        }, exhaust: true) { }
}

/// <summary>九转·星陨蛊：现有繁星立刻结算一次（无论星阵是否填满）。</summary>
public sealed class GuXingYunGu : GuShiXingOpCard
{
    public GuXingYunGu() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "flusharray" }
        }) { }
}

// ── §5 剩余 5 张（R480）：机制复用工程既有的出牌后/回合/自动出牌钩子 ──

/// <summary>八转·护后蛊：15 格挡；本回合每打出一张牌再得 3 格挡。</summary>
public sealed class GuShiHuHouGu : GuShiXingOpCard
{
    public GuShiHuHouGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Block", 15), ("Count", 3) }, new[] { ("Block", 20), ("Count", 4) },
        new[]
        {
            new[] { "block", "Block" },
            new[] { "huhou", "Count" }
        }) { }
}

/// <summary>四转·脱稿蛊：能力。每回合首次手动出牌、首次自动出牌各得 1 能量。</summary>
public sealed class GuShiTuoGaoGu : GuShiXingOpCard
{
    public GuShiTuoGaoGu() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 1) },
        new[]
        {
            new[] { "tuogao" }
        }) { }
}

/// <summary>八转·不孤蛊：能力。每次自动打出 1 张牌得 1 能量；卜顶 2 张。</summary>
public sealed class GuShiBuGuGu : GuShiXingOpCard
{
    public GuShiBuGuGu() : base(3, CardType.Power, CardRarity.Rare, TargetType.Self,
        new[] { ("Count", 1), ("Peek", 2) }, new[] { ("Count", 1), ("Peek", 3) },
        new[]
        {
            new[] { "bugu", "Count" },
            new[] { "fortunetop", "Peek" }
        }) { }
}

/// <summary>五转·珍藏蛊：能力。选 1 张手牌珍藏：每回合开始回手（0 费 + 保留），每次打出抽 1。</summary>
public sealed class GuShiZhenCangGu : GuShiXingOpCard
{
    public GuShiZhenCangGu() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 1) },
        new[]
        {
            new[] { "zencang" }
        }) { }
}

/// <summary>四转·名帖蛊：16 伤害；若击败目标则抽 3 张并得 1 能量；否则给一张「名帖·回响」。</summary>
public sealed class GuShiMingTieGu : GuShiXingOpCard
{
    public GuShiMingTieGu() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 16), ("Draw", 3) }, new[] { ("Damage", 22), ("Draw", 3) },
        new[]
        {
            new[] { "mingtie", "Damage" }
        }) { }
}