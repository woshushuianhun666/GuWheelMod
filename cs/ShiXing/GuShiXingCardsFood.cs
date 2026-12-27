#nullable enable
// 食道 · 蜜饵产物 9 张（2026-12-19 R456）
//
// 原作 Food 9 张（香草/巧克力/草莓/苏打/棉花糖/星屑/双色/三球/芭菲），映射见
//   03_中间产物\食道星道_全量复刻_20261218\映射_露露卡112张_食道星道.md「蜜饵产物」节
//
// 它们是**产物牌**（CardRarity.Token，不进卡池），由 `make` op 在战斗中生成到手牌。
// 「滋味」（Nutrition）由 op 侧直接折算进增幅池：打出这张牌时按标称数值加增幅。
//
// 卡面只写实际生效的效果：原作里「杀敌得能量」「可回顶一张」「最高费手牌 -1」等
// 需要额外判定/UI 的部分没有实现，也没有写进文案。
#nullable disable
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>七转·香草饵：增幅 8；7 格挡。保留 + 消耗。</summary>
public sealed class GuShiXiangCaoEr : GuShiXingOpCard
{
    public GuShiXiangCaoEr() : base(1, CardType.Skill, CardRarity.Token, TargetType.Self,
        new[] { ("Block", 7) }, new[] { ("Block", 10) },
        new[] { new[] { "boost", "8" }, new[] { "block", "Block" } }, exhaust: true, retain: true) { }
}

/// <summary>七转·巧饵：增幅 10；9 伤。</summary>
public sealed class GuShiQiaoEr : GuShiXingOpCard
{
    public GuShiQiaoEr() : base(1, CardType.Skill, CardRarity.Token, TargetType.AnyEnemy,
        new[] { ("Damage", 9) }, new[] { ("Damage", 12) },
        new[] { new[] { "boost", "10" }, new[] { "hit", "Damage" } }, exhaust: true) { }
}

/// <summary>七转·莓饵：增幅 6；抽 2。</summary>
public sealed class GuShiMeiEr : GuShiXingOpCard
{
    public GuShiMeiEr() : base(1, CardType.Skill, CardRarity.Token, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "boost", "6" }, new[] { "draw", "2" } }, exhaust: true) { }
}

/// <summary>七转·汽饵：增幅 6；得 1 能量。</summary>
public sealed class GuShiQiEr : GuShiXingOpCard
{
    public GuShiQiEr() : base(1, CardType.Skill, CardRarity.Token, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "boost", "6" }, new[] { "energy", "1" } }, exhaust: true) { }
}

/// <summary>七转·绵饵：增幅 6；抽 1。</summary>
public sealed class GuShiMianEr : GuShiXingOpCard
{
    public GuShiMianEr() : base(1, CardType.Skill, CardRarity.Token, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "boost", "6" }, new[] { "draw", "1" } }, exhaust: true) { }
}

/// <summary>七转·屑饵：增幅 8；点亮一枚较小恒星。</summary>
public sealed class GuShiXieEr : GuShiXingOpCard
{
    public GuShiXieEr() : base(1, CardType.Skill, CardRarity.Token, TargetType.Self,
        System.Array.Empty<(string, int)>(), System.Array.Empty<(string, int)>(),
        new[] { new[] { "boost", "8" }, new[] { "seal", "Comet" } }, exhaust: true) { }
}

/// <summary>七转·双色饵：增幅 14；7 格挡 + 抽 1（两味并行）。</summary>
public sealed class GuShiShuangSeEr : GuShiXingOpCard
{
    public GuShiShuangSeEr() : base(2, CardType.Skill, CardRarity.Token, TargetType.Self,
        new[] { ("Block", 7) }, new[] { ("Block", 10) },
        new[] { new[] { "boost", "14" }, new[] { "block", "Block" }, new[] { "draw", "1" } }, exhaust: true) { }
}

/// <summary>七转·三球饵：增幅 20；9 伤 + 抽 1。</summary>
public sealed class GuShiSanQiuEr : GuShiXingOpCard
{
    public GuShiSanQiuEr() : base(3, CardType.Skill, CardRarity.Token, TargetType.AnyEnemy,
        new[] { ("Damage", 9) }, new[] { ("Damage", 12) },
        new[] { new[] { "boost", "20" }, new[] { "hit", "Damage" }, new[] { "draw", "1" } }, exhaust: true) { }
}

/// <summary>七转·芭菲饵：增幅 18；9 伤 + 点亮一枚中子星。</summary>
public sealed class GuShiBaFeiEr : GuShiXingOpCard
{
    public GuShiBaFeiEr() : base(2, CardType.Skill, CardRarity.Token, TargetType.AnyEnemy,
        new[] { ("Damage", 9) }, new[] { ("Damage", 12) },
        new[] { new[] { "boost", "18" }, new[] { "hit", "Damage" }, new[] { "seal", "Mirror" } }, exhaust: true) { }
}
