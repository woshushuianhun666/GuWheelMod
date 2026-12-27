#nullable enable
// 星阵组补牌 12 张（R472，2026-12-19）——露露卡 112 张里 §2 星阵组未落地的 17 张中的 12 张。
//
// 前置机制（本轮同时建成）：
//   ① 选星界面 GuSealPickPanel（玩家真能选，单候选不弹窗，25 秒兜底取第一颗）
//   ② op `ifarray`（本牌引发星阵 ⇒ 重复伤害 / 本牌回手）
//   ③ op `ifkill`（本牌击杀 ⇒ 再点亮）
//   ④ op `stealblock`（吃目标格挡 / 无挡抽牌）
//   ⑤ op `pickhand`（选手中一张：卜并置顶 / 本回合多打一次）
//   ⑥ op `topdiscard`（最近打出的牌卜中置顶）
//   ⑦ op `replayarray`（重演上一阵，无阵则依次点亮）
//   ⑧ op `pocket`（原「造口袋星星」⇒ 降级为选星直接点亮，卡面文案按此写）
//   ⑨ op `sealx` + `blockx`（X 费：点亮 X 枚 + 3×X 格挡，照尽借蛊的 ResolveEnergyXValue）
//
// 另 5 张（吞光蛊/兆星蛊/不眠蛊/银河蛊/无尽蛊）都要新的常驻 Power，单独一批，不在这份文件里。
#nullable disable
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

// ── 二转 ─────────────────────────────────────────────────

/// <summary>二转·觅光蛊：8 伤 + 点亮 1 枚红超巨星；若本牌击败敌人，再点亮 1 枚较小恒星。</summary>
public sealed class GuXingNiGuangGu : GuShiXingOpCard
{
    public GuXingNiGuangGu() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy,
        new[] { ("Damage", 8), ("Count", 1) }, new[] { ("Damage", 12), ("Count", 1) },
        new[]
        {
            new[] { "hit", "Damage" },
            new[] { "seal", "Prism", "Count" },
            new[] { "ifkill", "seal", "Comet", "1" }
        }) { }
}

/// <summary>二转·绘天蛊：选一颗（较小恒星 / 白矮星 / 较大恒星）点亮；若引发星阵，本牌回手。</summary>
public sealed class GuXingHuiTianGu : GuShiXingOpCard
{
    public GuXingHuiTianGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "chooseseal", "Comet,Aurora,Meteor", "Count" },
            new[] { "ifarray", "return" }
        }) { }
}

// ── 三转 ─────────────────────────────────────────────────

/// <summary>三转·雨舞蛊：6 伤×2 + 点亮 1 枚较大恒星；若引发星阵，伤害部分再重复一遍。</summary>
public sealed class GuXingYuWuGu : GuShiXingOpCard
{
    public GuXingYuWuGu() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 6), ("Hits", 2), ("Count", 1) }, new[] { ("Damage", 8), ("Hits", 2), ("Count", 1) },
        new[]
        {
            new[] { "hit", "Damage", "Hits" },
            new[] { "seal", "Meteor", "Count" },
            new[] { "ifarray", "repeat", "Damage", "Hits" }
        }) { }
}

/// <summary>三转·蚀月蛊：获得目标当前格挡等量格挡；目标没有格挡则抽 2；点亮 1 枚黑洞。</summary>
public sealed class GuXingShiYueGu : GuShiXingOpCard
{
    public GuXingShiYueGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Draw", 2), ("Count", 1) }, new[] { ("Draw", 3), ("Count", 1) },
        new[]
        {
            new[] { "stealblock", "Draw" },
            new[] { "seal", "Eclipse", "Count" }
        }) { }
}

/// <summary>三转·双生蛊：点亮 1 枚行星状星云；可把手中一张牌卜中并置顶。</summary>
public sealed class GuXingShuangShengGu : GuShiXingOpCard
{
    public GuXingShuangShengGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "seal", "Gemini", "Count" },
            new[] { "pickhand", "top" }
        }) { }
}

/// <summary>三转·寄辰蛊：点亮 1 枚黑中子星；把最近打出的一张牌卜中并置顶。</summary>
public sealed class GuXingJiChenGu : GuShiXingOpCard
{
    public GuXingJiChenGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "seal", "Home", "Count" },
            new[] { "topdiscard" }
        }) { }
}

/// <summary>三转·中子星蛊：食用至多 2 张手牌 + 点亮 1 枚中子星。</summary>
public sealed class GuXingJingXingGu : GuShiXingOpCard
{
    public GuXingJingXingGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Eat", 2), ("Count", 1) }, new[] { ("Eat", 3), ("Count", 1) },
        new[]
        {
            new[] { "eat", "Eat" },
            new[] { "seal", "Mirror", "Count" }
        }) { }
}

// ── 四转 ─────────────────────────────────────────────────

/// <summary>四转·囊星蛊：选一颗星直接点亮 1 枚。保留。消耗。</summary>
public sealed class GuXingNangXingGu : GuShiXingOpCard
{
    public GuXingNangXingGu() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "pocket", "any", "Count" }
        }, exhaust: true, retain: true) { }
}

/// <summary>四转·贯辰蛊：抽 1；选手中一张牌，本回合下次打出额外重放 1 次。消耗。</summary>
public sealed class GuXingGuanChenGu : GuShiXingOpCard
{
    public GuXingGuanChenGu() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Draw", 1), ("Times", 1) }, new[] { ("Draw", 2), ("Times", 1) },
        new[]
        {
            new[] { "draw", "Draw" },
            new[] { "pickhand", "replay", "Times" }
        }, exhaust: true) { }
}

// ── 五转 ─────────────────────────────────────────────────

/// <summary>五转·重演蛊：重演上一阵；若还没完成过阵，依次点亮行星状星云 / 原始星云 / 黑中子星。消耗。</summary>
public sealed class GuXingChongYanGu : GuShiXingOpCard
{
    public GuXingChongYanGu() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "replayarray", "Gemini", "Dawn", "Home", "Count" }
        }, exhaust: true) { }
}

/// <summary>五转·增位蛊：下阵 +1 星位，现有星值 +50%，点亮中子星 / 黑矮星各 1。消耗。</summary>
public sealed class GuXingZengWeiGu : GuShiXingOpCard
{
    public GuXingZengWeiGu() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self,
        new[] { ("Slots", 1), ("Percent", 50), ("Count", 1) },
        new[] { ("Slots", 2), ("Percent", 75), ("Count", 2) },
        new[]
        {
            new[] { "slots", "Slots" },
            new[] { "enhanceseal", "Percent" },
            new[] { "seal", "Mirror", "Count" },
            new[] { "seal", "Wish", "Count" }
        }, exhaust: true) { }
}

// ── 六转 ─────────────────────────────────────────────────

/// <summary>
/// 六转·星巡蛊：X 费 —— 选一颗（较小恒星 / 较大恒星 / 红超巨星 / 超新星）点亮 X 枚，得 3×X 格挡。消耗。
/// X 费走 CardModel.HasEnergyCostX（protected virtual，只能子类 override）。
/// </summary>
public sealed class GuXingXingXunGu : GuShiXingOpCard
{
    protected override bool HasEnergyCostX => true;

    public GuXingXingXunGu() : base(0, CardType.Attack, CardRarity.Rare, TargetType.Self,
        new[] { ("Block", 3) }, new[] { ("Block", 5) },
        new[]
        {
            new[] { "sealx", "Comet,Meteor,Prism,Nova" },
            new[] { "blockx", "Block" }
        }, exhaust: true) { }
}
