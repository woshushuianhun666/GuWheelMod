#nullable enable
// 星阵组常驻能力卡 5 张（R472，2026-12-19）——§2 星阵组 17 张的最后 5 张。
//
// 对应能力（道痕·衍生·7~11，见 GuShiXingPowers2.cs）+ 钩子（GuShiXingHooks.cs）。
// 卡面文案按「实际实现」写：
//   · 银河蛊：原作「每次完成阵选一枚造口袋星星」⇒ 我们实现为「每次阵结算后自动补点亮 1 枚原始星云」，
//     卡面如实写「自动补点亮」，不写「选择」。
//   · 不眠蛊：升级减费（3→2）本体走 CardModel 的升级预约，基类没有该入口，本轮未做，卡面不写。
#nullable disable
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>三转·吞光蛊：立即点亮 1 枚白矮星；此后每回合首次食用时，再点亮 1 枚白矮星。</summary>
public sealed class GuXingTunGuangGu : GuShiXingOpCard
{
    public GuXingTunGuangGu() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "power", "EatAurora", "Count" },
            new[] { "seal", "Aurora", "Count" }
        }) { }
}

/// <summary>三转·兆星蛊：立即点亮 1 枚原始星云；每次卜中，下一枚星值额外 +50%。</summary>
public sealed class GuXingZhaoXingGu : GuShiXingOpCard
{
    public GuXingZhaoXingGu() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self,
        new[] { ("Count", 1), ("Percent", 50) }, new[] { ("Count", 1), ("Percent", 75) },
        new[]
        {
            new[] { "power", "FortuneSeal", "Percent" },
            new[] { "seal", "Dawn", "Count" }
        }) { }
}

/// <summary>六转·不眠蛊：立即及每回合开始，从较小恒星 / 白矮星 / 原始星云中选一颗点亮 1 枚。</summary>
public sealed class GuXingBuMianGu : GuShiXingOpCard
{
    public GuXingBuMianGu() : base(3, CardType.Power, CardRarity.Rare, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 1) },
        new[]
        {
            new[] { "power", "Sleepless", "Count" },
            new[] { "chooseseal", "Comet,Aurora,Dawn", "Count" }
        }) { }
}

/// <summary>六转·银河蛊：立即选一颗星点亮；此后每次阵结算完，自动补点亮 1 枚原始星云。</summary>
public sealed class GuXingYinHeGu : GuShiXingOpCard
{
    public GuXingYinHeGu() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self,
        new[] { ("Count", 1) }, new[] { ("Count", 2) },
        new[]
        {
            new[] { "power", "Galaxy", "Count" },
            new[] { "pocket", "any", "Count" }
        }) { }
}

/// <summary>六转·无尽蛊：每完成一次星阵，之后点亮 +15%（累计）。</summary>
public sealed class GuXingWuJinGu : GuShiXingOpCard
{
    public GuXingWuJinGu() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self,
        new[] { ("Percent", 15) }, new[] { ("Percent", 20) },
        new[]
        {
            new[] { "power", "Endless", "Percent" }
        }) { }
}
