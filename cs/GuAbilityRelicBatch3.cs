// R634 阶段C · 第三批能力牌遗物（2 件双 Power，通用 All）。
//
// 【数值口径】复刻参考模组「开战挂本体升级后同名 Power」，双 Power 顺序施加。数值取自本体卡升级后 DynamicVars，
//   反编译实证（基础值 / 升级加成 → 升级后值）：
//     Abrasive 磨蚀：DexterityPower 1（无升级加成）+ ThornsPower 4 → 升级 +2 = 6；
//     Prowess 非凡技艺：StrengthPower 1 → 升级 +1 = 2；DexterityPower 1 → 升级 +1 = 2。
//   两件遗物稀有度均为 Common（参考 Rarity=2）。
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

/// <summary>磨蚀（ABRASIVE）：开战自身 +1 敏捷、+6 荆棘。复刻参考 RelicAbrasive。</summary>
public sealed class GuAbilityRelicAbrasive : GuAbilityRelic
{
    public override string AbilityEntry => "ABRASIVE";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override async Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return;
        await PowerCmd.Apply<DexterityPower>(ctx, self, 1m, self, null, false);
        await PowerCmd.Apply<ThornsPower>(ctx, self, 6m, self, null, false);
    }
}

/// <summary>非凡技艺（PROWESS）：开战自身 +2 力量、+2 敏捷。复刻参考 RelicProwess。</summary>
public sealed class GuAbilityRelicProwess : GuAbilityRelic
{
    public override string AbilityEntry => "PROWESS";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override async Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return;
        await PowerCmd.Apply<StrengthPower>(ctx, self, 2m, self, null, false);
        await PowerCmd.Apply<DexterityPower>(ctx, self, 2m, self, null, false);
    }
}
