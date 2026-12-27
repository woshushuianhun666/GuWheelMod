#nullable enable
// 食道 / 星道 · 批 1（2026-12-18 R443）：星阵点亮直给类 13 张
//
// 全部继承 GuShiXingOpCard：数值、升级、ops 序列照抄学习对象（工坊 3827078973）的卡表，
// 只把卡名换成本门语汇（「N转·XX蛊」），文案里不出现任何别家模组名。
//
// 归属：星阵系 → 星宿仙尊（卡池 + 初始卡组追加）；食道系 → 幽魂魔尊卡池。
// 本批 13 张全是星阵/通用向，故全部挂星宿仙尊。
//
// ⚠ 转数写在卡名里（一转~九转），与 GuCardTurn 的「实例转数覆盖」同一套前缀规则：
//   升转时前缀会被替换，所以这里的前缀就是它的初始转数。
#nullable disable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

// ── 一转 ──

/// <summary>一转·初星蛊｜造成 6 伤，点亮一枚较小恒星。</summary>
public sealed class GuXingChuXingGu : GuShiXingOpCard
{
    public GuXingChuXingGu() : base(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy,
        new[] { ("Damage", 6), ("Count", 1) }, new[] { ("Damage", 9), ("Count", 1) },
        new[] { new[] { "hit", "Damage" }, new[] { "seal", "Comet", "Count" } }) { }
}

// ── 二转 ──

/// <summary>二转·微星蛊｜7 伤，选择点亮一枚较小恒星或较大恒星（无选印 UI，暂取较小恒星）。</summary>
public sealed class GuXingWeiXingGu : GuShiXingOpCard
{
    public GuXingWeiXingGu() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy,
        new[] { ("Damage", 7), ("Count", 1) }, new[] { ("Damage", 10), ("Count", 1) },
        new[] { new[] { "hit", "Damage" }, new[] { "chooseseal", "Comet,Meteor", "Count" } }) { }
}

/// <summary>二转·夜曜蛊｜8 格挡，选择点亮一枚白矮星或红巨星（无选印 UI，暂取白矮星）。</summary>
public sealed class GuXingYeYaoGu : GuShiXingOpCard
{
    public GuXingYeYaoGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Block", 8), ("Count", 1) }, new[] { ("Block", 11), ("Count", 1) },
        new[] { new[] { "block", "Block" }, new[] { "chooseseal", "Aurora,Lily", "Count" } }) { }
}

/// <summary>二转·晴宿蛊｜抽 1 张，点亮一枚原始星云，消耗。</summary>
public sealed class GuXingQingSuGu : GuShiXingOpCard
{
    public GuXingQingSuGu() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Draw", 1), ("Count", 1) }, new[] { ("Draw", 2), ("Count", 1) },
        new[] { new[] { "draw", "Draw" }, new[] { "seal", "Dawn", "Count" }, new[] { "exhaust" } },
        exhaust: true) { }
}

/// <summary>二转·扰敌蛊｜8 伤（无视格挡口径暂按普通伤害），抽 1 张。</summary>
public sealed class GuShiRaoDiGu : GuShiXingOpCard
{
    public GuShiRaoDiGu() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy,
        new[] { ("Damage", 8), ("Draw", 1) }, null,
        new[] { new[] { "pierce", "Damage" }, new[] { "draw", "Draw" } }) { }
}

/// <summary>二转·月转蛊｜5 伤 ×2 段，获得 5 格挡。</summary>
public sealed class GuXingYueZhuanGu : GuShiXingOpCard
{
    public GuXingYueZhuanGu() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy,
        new[] { ("Damage", 5), ("Hits", 2), ("Block", 5) }, new[] { ("Damage", 7), ("Hits", 2), ("Block", 7) },
        new[] { new[] { "hit", "Damage", "Hits" }, new[] { "block", "Block" } }) { }
}

/// <summary>二转·基功蛊｜得 2 能量，抽 2 张，消耗。</summary>
public sealed class GuShiJiGongGu : GuShiXingOpCard
{
    public GuShiJiGongGu() : base(2, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Energy", 2), ("Draw", 2) }, new[] { ("Energy", 2), ("Draw", 3) },
        new[] { new[] { "energy", "Energy" }, new[] { "draw", "Draw" }, new[] { "exhaust" } },
        exhaust: true) { }
}

// ── 三转 ──

/// <summary>三转·禁愿蛊｜对全体 12 伤，点亮一枚超新星。</summary>
public sealed class GuXingJinYuanGu : GuShiXingOpCard
{
    public GuXingJinYuanGu() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AllEnemies,
        new[] { ("Damage", 12), ("Count", 1) }, new[] { ("Damage", 16), ("Count", 1) },
        new[] { new[] { "allhit", "Damage" }, new[] { "seal", "Nova", "Count" } }) { }
}

/// <summary>三转·留星蛊｜现有繁星数值 +50%，点亮一枚黑矮星。</summary>
public sealed class GuXingLiuXingGu : GuShiXingOpCard
{
    public GuXingLiuXingGu() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Percent", 50), ("Count", 1) }, new[] { ("Percent", 75), ("Count", 1) },
        new[] { new[] { "enhanceseal", "Percent" }, new[] { "seal", "Wish", "Count" } }) { }
}

// ── 四转 ──

/// <summary>四转·猎宿蛊｜15 伤，点亮一枚红超巨星（阵结算打全体）。</summary>
public sealed class GuXingLieSuGu : GuShiXingOpCard
{
    public GuXingLieSuGu() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy,
        new[] { ("Damage", 15), ("Count", 1) }, new[] { ("Damage", 19), ("Count", 1) },
        new[] { new[] { "hit", "Damage" }, new[] { "seal", "Prism", "Count" } }) { }
}

// ── 五转 ──

/// <summary>五转·星雨蛊｜依次点亮较小恒星、较大恒星、红超巨星各一枚。</summary>
public sealed class GuXingXingYuGu : GuShiXingOpCard
{
    public GuXingXingYuGu() : base(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
        new[] { ("Count", 1) }, null,
        new[] { new[] { "seal", "Comet", "Count" }, new[] { "seal", "Meteor", "Count" }, new[] { "seal", "Prism", "Count" } }) { }
}

/// <summary>五转·白莲蛊｜18 伤，依次点亮白矮星、红巨星、超新星各一枚。</summary>
public sealed class GuXingBaiLianGu : GuShiXingOpCard
{
    public GuXingBaiLianGu() : base(3, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
        new[] { ("Damage", 18), ("Count", 1) }, null,
        new[] { new[] { "hit", "Damage" }, new[] { "seal", "Aurora", "Count" },
                new[] { "seal", "Lily", "Count" }, new[] { "seal", "Nova", "Count" } }) { }
}

// ── 九转 ──

/// <summary>九转·星诺蛊｜12 伤，依次点亮较小恒星、白矮星、原始星云各一枚。</summary>
public sealed class GuXingXingNuoGu : GuShiXingOpCard
{
    public GuXingXingNuoGu() : base(1, CardType.Attack, CardRarity.Ancient, TargetType.AnyEnemy,
        new[] { ("Damage", 12), ("Count", 1) }, new[] { ("Damage", 16), ("Count", 1) },
        new[] { new[] { "hit", "Damage" }, new[] { "seal", "Comet", "Count" },
                new[] { "seal", "Aurora", "Count" }, new[] { "seal", "Dawn", "Count" } }) { }
}
