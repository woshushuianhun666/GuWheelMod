// R629 阶段C · 首批能力牌遗物（3 件，通用 All）。
//
// 【数值口径】复刻参考模组「开战挂本体升级后同名 Power」。数值取自本体卡升级后 DynamicVars，
//   反编译实证：Footwork 敏捷 2 → 升级 +1 = 3；Inflame 力量 2 → 升级 +1 = 3；
//   EternalArmor 覆甲 9 → 升级 +3 = 12。遗物稀有度三件均为 Common（参考 Rarity=2）。
// 【触发】统一由 GuAbilityRelicCombatStartPatch 遍历调 ApplyEffect；总开关 power_relics_enabled。
// 【防崩】单件失败由 Hook 侧独立 try/catch 兜底；本类不做 Loc 覆写，标题/描述阶段后续走 GuLocInject。
#nullable enable
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>灵动步法（FOOTWORK）：开战自身 +3 敏捷。复刻参考 RelicFootwork。</summary>
public sealed class GuAbilityRelicFootwork : GuAbilityRelic
{
    public override string AbilityEntry => "FOOTWORK";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return Task.CompletedTask;
        return PowerCmd.Apply<DexterityPower>(ctx, self, 3m, self, null, false);
    }
}

/// <summary>燃烧（INFLAME）：开战自身 +3 力量。复刻参考 RelicInflame。</summary>
public sealed class GuAbilityRelicInflame : GuAbilityRelic
{
    public override string AbilityEntry => "INFLAME";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return Task.CompletedTask;
        return PowerCmd.Apply<StrengthPower>(ctx, self, 3m, self, null, false);
    }
}

/// <summary>永恒铠甲（ETERNAL_ARMOR）：开战自身 +12 覆甲。复刻参考 RelicEternalArmor。</summary>
public sealed class GuAbilityRelicEternalArmor : GuAbilityRelic
{
    public override string AbilityEntry => "ETERNAL_ARMOR";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return Task.CompletedTask;
        return PowerCmd.Apply<PlatingPower>(ctx, self, 12m, self, null, false);
    }
}
