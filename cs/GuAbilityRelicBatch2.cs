// R631 阶段C · 第二批能力牌遗物（5 件，通用 All）。
//
// 【数值口径】复刻参考模组「开战挂本体升级后同名 Power」。数值取自本体卡升级后 DynamicVars，
//   反编译实证（基础值 / 升级加成 → 升级后值）：
//     Barricade 壁垒：参考固定 1m（本体卡无 PowerVar）；
//     Buffer 缓冲：BufferPower 1 → 升级 +1 = 2；
//     Caltrops 铁蒺藜：ThornsPower 3 → 升级 +2 = 5；
//     NeutronAegis 中子护盾：PlatingPower 8 → 升级 +3 = 11；
//     StoneArmor 岩石铠甲：PlatingPower 4 → 升级 +2 = 6。
//   五件遗物稀有度均为 Common（参考 Rarity=2）。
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

/// <summary>壁垒（BARRICADE）：开战自身 1 层屏障。复刻参考 RelicBarricade。</summary>
public sealed class GuAbilityRelicBarricade : GuAbilityRelic
{
    public override string AbilityEntry => "BARRICADE";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return Task.CompletedTask;
        return PowerCmd.Apply<BarricadePower>(ctx, self, 1m, self, null, false);
    }
}

/// <summary>缓冲（BUFFER）：开战自身 +2 缓冲。复刻参考 RelicBuffer。</summary>
public sealed class GuAbilityRelicBuffer : GuAbilityRelic
{
    public override string AbilityEntry => "BUFFER";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return Task.CompletedTask;
        return PowerCmd.Apply<BufferPower>(ctx, self, 2m, self, null, false);
    }
}

/// <summary>铁蒺藜（CALTROPS）：开战自身 +5 荆棘。复刻参考 RelicCaltrops。</summary>
public sealed class GuAbilityRelicCaltrops : GuAbilityRelic
{
    public override string AbilityEntry => "CALTROPS";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return Task.CompletedTask;
        return PowerCmd.Apply<ThornsPower>(ctx, self, 5m, self, null, false);
    }
}

/// <summary>中子护盾（NEUTRON_AEGIS）：开战自身 +11 覆甲。复刻参考 RelicNeutronAegis。</summary>
public sealed class GuAbilityRelicNeutronAegis : GuAbilityRelic
{
    public override string AbilityEntry => "NEUTRON_AEGIS";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return Task.CompletedTask;
        return PowerCmd.Apply<PlatingPower>(ctx, self, 11m, self, null, false);
    }
}

/// <summary>岩石铠甲（STONE_ARMOR）：开战自身 +6 覆甲。复刻参考 RelicStoneArmor。</summary>
public sealed class GuAbilityRelicStoneArmor : GuAbilityRelic
{
    public override string AbilityEntry => "STONE_ARMOR";
    public override AbilityChar AbilityCharacter => AbilityChar.All;
    public override RelicRarity Rarity => RelicRarity.Common;

    internal override Task ApplyEffect(PlayerChoiceContext ctx, Player owner)
    {
        var self = owner.Creature;
        if (self is null) return Task.CompletedTask;
        return PowerCmd.Apply<PlatingPower>(ctx, self, 6m, self, null, false);
    }
}
