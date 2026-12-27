// R636 阶段C · 第四批（PANACHE 实证件）。
//
// 【数值口径】PanacheDamage 10 → 升级 +4 = 14（本体卡反编译实证）。
// 参考遗物开战挂 PanachePower 层数；五张牌触发由 Power 内部处理。
#nullable enable
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>神气制胜（PANACHE）：开战自身挂 14 层神气。复刻参考 RelicPanache。</summary>
public sealed class GuAbilityRelicPanache : GuAbilityRelic
{
    public override string AbilityEntry => "PANACHE";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return Task.CompletedTask;
        return PowerCmd.Apply<PanachePower>(ctx, self, 14m, self, null, false);
    }
}
