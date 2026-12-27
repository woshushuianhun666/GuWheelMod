#nullable enable
// 一转补牌三张（R467）：露露卡 112 张映射表 §6 的「一转缺口」——原本一转只有 2 张，玩家攒不起阵也攒不起增幅。
//
// 口径：卡面只写实际生效效果；数值照映射表 §6 定稿。
//   缀星蛊：0 费技能，点亮 1 枚较小恒星（最低阶起手）。
//   望星蛊：1 费技能，抽 1，点亮 1 枚原始星云。
//   初味蛊：1 费技能，得 3 点待用增幅（不足 5 点不触发，靠叠加凑一次）。
#nullable disable
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>一转·缀星蛊：点亮 1 枚较小恒星。</summary>
public sealed class GuXingZhuiXingGu : GuShiXingOpCard
{
    public GuXingZhuiXingGu() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "seal", "Comet", "1" } }) { }
}

/// <summary>一转·望星蛊：抽 1，点亮 1 枚原始星云。</summary>
public sealed class GuXingWangXingGu : GuShiXingOpCard
{
    public GuXingWangXingGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        new[] { ("Draw", 1) }, new[] { ("Draw", 2) },
        new[] { new[] { "seal", "Dawn", "1" }, new[] { "draw", "Draw" } }) { }
}

/// <summary>一转·初味蛊：得 3 点待用增幅。</summary>
public sealed class GuShiChuWeiGu : GuShiXingOpCard
{
    public GuShiChuWeiGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "boost", "3" } }) { }
}
