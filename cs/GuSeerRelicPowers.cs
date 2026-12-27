// R363 后 · 第二批复刻遗物的受击承载 Power（每场开场由遗物挂上，触发后自行移除）。
//
// 范式参照 GuXianGuRelicPowers：PowerModel 覆写 AfterDamageReceived，只在目标是自己且真掉血时触发；
// ModelDb 自动扫描收录，无需手动 Inject。
#nullable enable
using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>7. 蛰肤蛊：受击掉血后得 10 格挡，随后移除（旧每场首次版；R943 起已改由体力值变化钩子结算，本类仅留档）。</summary>
public sealed class GuZhiFuGuPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner) return;
        if (result.UnblockedDamage <= 0) return;

        try
        {
            await CreatureCmd.GainBlock(Owner, 10m, ValueProp.Move, null);
            await PowerCmd.Remove(this);
        }
        catch (Exception e) { GD.PrintErr("[蛰肤蛊] 格挡失败: " + e.Message); }
    }
}

/// <summary>8. 搏力蛊：受击掉血后 +2 力量，随后移除（旧每场首次版；R943 起已改由体力值变化钩子结算）。</summary>
public sealed class GuBoLiGuPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner) return;
        if (result.UnblockedDamage <= 0) return;

        try
        {
            await PowerCmd.Apply<StrengthPower>(choiceContext, Owner, 2m, Owner, null, false);
            await PowerCmd.Remove(this);
        }
        catch (Exception e) { GD.PrintErr("[搏力蛊] 力量失败: " + e.Message); }
    }
}

/// <summary>16. 火猴蛊：受击掉血后 +1 力量，随后移除（旧每场首次版；R943 起已改由体力值变化钩子结算）。</summary>
public sealed class GuXiaoHuoHouGuPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner) return;
        if (result.UnblockedDamage <= 0) return;

        try
        {
            await PowerCmd.Apply<StrengthPower>(choiceContext, Owner, 1m, Owner, null, false);
            await PowerCmd.Remove(this);
        }
        catch (Exception e) { GD.PrintErr("[火猴蛊] 力量失败: " + e.Message); }
    }
}

/// <summary>9. 拾金蛊：受击掉血后得 8 金币，随后移除（旧每场首次版；R943 起已改由体力值变化钩子结算）。</summary>
public sealed class GuShiJinGuPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner) return;
        if (result.UnblockedDamage <= 0) return;

        try
        {
            var player = Owner.Player;
            if (player is not null)
                _ = PlayerCmd.GainGold(8m, player, false);
            await PowerCmd.Remove(this);
        }
        catch (Exception e) { GD.PrintErr("[拾金蛊] 金币失败: " + e.Message); }
    }
}
