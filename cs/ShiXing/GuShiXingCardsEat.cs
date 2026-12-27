#nullable enable
// 食道 · 食用组（2026-12-19 R452，批 2 落地 25 张）
//
// 来源：工坊 3827078973（Luluka）IceCream 25 张，逐张映射见
//   03_中间产物\食道星道_全量复刻_20261218\映射_露露卡112张_食道星道.md §3
//
// 卡名按用户口径：「N转·XX蛊」。转数只写进卡名（工程已有 GuCardTurn 的实例转数覆盖，可 1→9 转升）。
//
// ⚠ 本批的降级点（不藏在卡里，统一写这里）：
//   ① `make/food` 不生成蜜饵实体牌，直接按 Nutrition 折算进增幅池（蜜饵 9 张实体牌留待下一轮）；
//   ② `eat` 是"真吃"：手牌移进消耗堆 + 按可增幅值折半(至少5)进池，近似原作的逐项六步扣减；
//   ③ 能力牌（原 Power）用 Skill 承载，持续效果（每吃1抽1、食用增幅×2、每回合造饵等）**尚未实现**，
//      本轮只给一次性等价效果并打日志。这些卡在卡面文案上不写持续收益，避免说得比做得多。
#nullable disable
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

// ── 二转 ────────────────────────────────────────────────

/// <summary>二转·初舐蛊：7 伤 + 造巧克力饵 + 吃 1 张手牌。</summary>
public sealed class GuShiChuShiGu : GuShiXingOpCard
{
    public GuShiChuShiGu() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy,
        new[] { ("Damage", 7) }, new[] { ("Damage", 10) },
        new[] { new[] { "hit", "Damage" }, new[] { "make", "巧克力" }, new[] { "eat", "1" } }) { }
}

/// <summary>二转·筒甲蛊：8 格挡 + 造香草饵 + 吃 1 张手牌。</summary>
public sealed class GuShiTongJiaGu : GuShiXingOpCard
{
    public GuShiTongJiaGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Block", 8) }, new[] { ("Block", 11) },
        new[] { new[] { "block", "Block" }, new[] { "make", "香草" }, new[] { "eat", "1" } }) { }
}

/// <summary>二转·留腹蛊：抽 2 + 造草莓饵。</summary>
public sealed class GuShiLiuFuGu : GuShiXingOpCard
{
    public GuShiLiuFuGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Draw", 2) }, new[] { ("Draw", 3) },
        new[] { new[] { "draw", "Draw" }, new[] { "make", "草莓" } }) { }
}

/// <summary>二转·请客蛊：造 1 份双色饵，消耗。</summary>
public sealed class GuShiQingKeGu : GuShiXingOpCard
{
    public GuShiQingKeGu() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "make", "双色" } }, exhaust: true) { }
}

/// <summary>二转·择味蛊：吃 1 张手牌 + 造香草饵。</summary>
public sealed class GuShiZeWeiGu : GuShiXingOpCard
{
    public GuShiZeWeiGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "eat", "1" }, new[] { "make", "香草" } }) { }
}

// ── 三转 ────────────────────────────────────────────────

/// <summary>三转·啖战蛊：4 伤×3 + 吃 1 张手牌。</summary>
public sealed class GuShiDanZhanGu : GuShiXingOpCard
{
    public GuShiDanZhanGu() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 4) }, new[] { ("Damage", 6) },
        new[] { new[] { "hit", "Damage", "3" }, new[] { "eat", "1" } }) { }
}

/// <summary>三转·末啖蛊：16 伤 + 吃 1 张手牌。</summary>
public sealed class GuShiMoDanGu : GuShiXingOpCard
{
    public GuShiMoDanGu() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 16) }, new[] { ("Damage", 21) },
        new[] { new[] { "hit", "Damage" }, new[] { "eat", "1" } }) { }
}

/// <summary>三转·巧星蛊：9 伤 + 点亮较小恒星 + 吃 1 张手牌。</summary>
public sealed class GuShiQiaoXingGu : GuShiXingOpCard
{
    public GuShiQiaoXingGu() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 9) }, new[] { ("Damage", 12) },
        new[] { new[] { "hit", "Damage" }, new[] { "seal", "Comet" }, new[] { "eat", "1" } }) { }
}

/// <summary>三转·加勺蛊：吃至多 2 张 + 抽 2 + 造香草饵。</summary>
public sealed class GuShiJiaShaoGu : GuShiXingOpCard
{
    public GuShiJiaShaoGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "eat", "2" }, new[] { "draw", "2" }, new[] { "make", "香草" } }) { }
}

/// <summary>三转·偏爱蛊：吃至多 1 张，增幅立刻进池（附着到别的牌留待后续）。</summary>
public sealed class GuShiPianAiGu : GuShiXingOpCard
{
    public GuShiPianAiGu() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "eat", "1" }, new[] { "boost", "4" } }) { }
}

/// <summary>三转·绵糖蛊：造棉花糖饵 + 吃 1 张 + 抽 1。</summary>
public sealed class GuShiMianTangGu : GuShiXingOpCard
{
    public GuShiMianTangGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "make", "棉花糖" }, new[] { "eat", "1" }, new[] { "draw", "1" } }) { }
}

// ── 四转 ────────────────────────────────────────────────

/// <summary>四转·筒天蛊：造星屑饵 + 吃 1 + 点亮一枚星并用增幅强化。</summary>
public sealed class GuShiTongTianGu : GuShiXingOpCard
{
    public GuShiTongTianGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "make", "星屑" }, new[] { "eat", "1" },
                new[] { "chooseseal", "Comet,Aurora,Dawn" }, new[] { "enhanceseal", "25" } }) { }
}

/// <summary>四转·半价蛊：造汽水饵 + 吃至多 2 张（"下张食用牌 0 费"未实现）。</summary>
public sealed class GuShiBanJiaGu : GuShiXingOpCard
{
    public GuShiBanJiaGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "make", "汽水" }, new[] { "eat", "2" } }) { }
}

/// <summary>四转·吞忧蛊：8 格挡 + 吃至多 2 张手牌（诅咒/状态专项筛选待做）。</summary>
public sealed class GuShiTunYouGu : GuShiXingOpCard
{
    public GuShiTunYouGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Block", 8) }, new[] { ("Block", 11) },
        new[] { new[] { "block", "Block" }, new[] { "eat", "2" } }) { }
}

/// <summary>四转·打包蛊：吃至多 2 张弃牌 + 抽 1（"普通牌下回合回手"未实现）。</summary>
public sealed class GuShiDaBaoGu : GuShiXingOpCard
{
    public GuShiDaBaoGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "eat", "2" }, new[] { "draw", "1" } }) { }
}

// ── 五转 ────────────────────────────────────────────────

/// <summary>五转·连啖蛊：造草莓饵 + 造汽水饵（"每吃1抽1"持续效果未实现）。</summary>
public sealed class GuShiLianDanGu : GuShiXingOpCard
{
    public GuShiLianDanGu() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "make", "草莓" }, new[] { "make", "汽水" }, new[] { "draw", "1" } }) { }
}

/// <summary>五转·回甘蛊：增幅 6 + 吃 1 张（"食用增幅×2"未实现）。</summary>
public sealed class GuShiHuiGanGu : GuShiXingOpCard
{
    public GuShiHuiGanGu() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "boost", "6" }, new[] { "eat", "1" } }) { }
}

/// <summary>五转·盛宴蛊：吃 1 张攻击牌，按其伤害打 ×3 + 造芭菲饵。</summary>
public sealed class GuShiShengYanGu : GuShiXingOpCard
{
    public GuShiShengYanGu() : base(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
        new[] { ("Damage", 8) }, new[] { ("Damage", 11) },
        new[] { new[] { "eat", "1", "attack" }, new[] { "hit", "Damage", "3" }, new[] { "make", "芭菲" } }) { }
}

/// <summary>五转·屑雪蛊：14 伤 + 吃至多 2 张 + 点亮较小恒星/中子星/原始星云各 1。</summary>
public sealed class GuShiXieXueGu : GuShiXingOpCard
{
    public GuShiXieXueGu() : base(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
        new[] { ("Damage", 14) }, new[] { ("Damage", 18) },
        new[] { new[] { "hit", "Damage" }, new[] { "eat", "2" },
                new[] { "seal", "Comet" }, new[] { "seal", "Mirror" }, new[] { "seal", "Dawn" } }) { }
}

// ── 六转 ────────────────────────────────────────────────

/// <summary>六转·吞筒蛊：吃至多 3 张，每张对全体 8 伤 + 8 格挡。</summary>
public sealed class GuShiTunTongGu : GuShiXingOpCard
{
    public GuShiTunTongGu() : base(3, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
        new[] { ("Damage", 8), ("Block", 8) }, new[] { ("Damage", 11), ("Block", 11) },
        new[] { new[] { "eat", "3" }, new[] { "allhit", "Damage" }, new[] { "block", "Block" } }) { }
}

/// <summary>六转·万啖蛊：吃至多 2 张 + 抽 1，消耗（"重制吃过的饵 / 复制普通牌"未实现）。</summary>
public sealed class GuShiWanDanGu : GuShiXingOpCard
{
    public GuShiWanDanGu() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "eat", "2" }, new[] { "draw", "1" } }, exhaust: true) { }
}

/// <summary>六转·常开蛊：造 3 份三球饵（"每回合开始各造 1 颗"未实现）。</summary>
public sealed class GuShiChangKaiGu : GuShiXingOpCard
{
    public GuShiChangKaiGu() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "make", "三球" }, new[] { "make", "三球" }, new[] { "make", "三球" } }) { }
}

/// <summary>六转·双甘蛊：增幅 6 + 吃 1 张（"每次食用额外 +1 份"未实现）。</summary>
public sealed class GuShiShuangGanGu : GuShiXingOpCard
{
    public GuShiShuangGanGu() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "boost", "6" }, new[] { "eat", "1" } }) { }
}

/// <summary>六转·饭后蛊：吃至多 2 张 + 增幅 8（"手牌可强化值 +1"未实现）。</summary>
public sealed class GuShiFanHouGu : GuShiXingOpCard
{
    public GuShiFanHouGu() : base(3, CardType.Skill, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "eat", "2" }, new[] { "boost", "8" } }) { }
}

// ── 七转 ────────────────────────────────────────────────

/// <summary>七转·无底蛊：造 2 份芭菲饵 + 吃 1 张，消耗（原 X 费降级为 0 费）。</summary>
public sealed class GuShiWuDiGu : GuShiXingOpCard
{
    public GuShiWuDiGu() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "make", "芭菲", "2" }, new[] { "eat", "1" } }, exhaust: true) { }
}
