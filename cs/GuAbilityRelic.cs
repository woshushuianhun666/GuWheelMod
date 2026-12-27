// R626 阶段B · 能力牌遗物复刻基类（目录表先行路线）。
//
// 【落点】现役 guwheelmod；RelicModel 子类由本体 ModelDb 扫描收录，无需手动 Inject。
// 【路线】阶段B 只搭基类 + 目录表（GuAbilityRelicCatalog，122 条）+ 统一分派 Hook + 开关门控；
//   阶段C 每落地一件，建一个 sealed 子类覆写 AbilityEntry/AbilityCharacter/ApplyEffect，
//   并在目录表对应条目回填 RelicType。
// 【loc】本类不覆写 Localization；标题/描述阶段C 走 GuLocInject 注入，复用本体卡牌 loc。
// 【防崩】ApplyEffect 单件失败由 Hook 侧独立 try/catch 兜底，不拖垮整场。
#nullable enable
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>能力牌遗物复刻基类。阶段C 子类在此基础上填元数据与开战效果。</summary>
public abstract class GuAbilityRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    // 占位图标：缺图走本体占位，不黑屏；阶段C 按 entry 对齐 slug 后再换。
    protected override string IconBaseName => "gu_ability_relic";

    /// <summary>本体卡牌 entry（大写，loc 键前缀），阶段C 子类覆写。</summary>
    public abstract string AbilityEntry { get; }

    /// <summary>归属（通用 / 各角色），阶段C 子类覆写。</summary>
    public abstract AbilityChar AbilityCharacter { get; }

    /// <summary>开战战斗效果；阶段C 覆写。基类空实现。
    /// internal 可见性供统一分派 Hook 遍历调用（protected 会被外部分派类挡住）。</summary>
    internal virtual Task ApplyEffect(PlayerChoiceContext ctx, Player owner) => Task.CompletedTask;
}
