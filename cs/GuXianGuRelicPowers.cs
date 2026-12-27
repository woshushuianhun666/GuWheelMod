// R341 · 两件「受击触发」仙蛊遗物的承载 Power（历史版本：每场开场挂上、触发后自移除）。
//
// 范式参照 GuSeerSleepPowers / GuSeerMuseRequiemPower：PowerModel 覆写 AfterDamageReceived，
// 只在目标是自己且真的掉了血时触发；ModelDb 自动扫描收录，无需手动 Inject。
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

/// <summary>4. 一视同仁：受击掉血后抽 2 张牌，随后移除（旧每场首次版；R956 起已改由体力值变化钩子结算，本类仅留档）。</summary>
public sealed class GuYiShiTongRenPower : PowerModel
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
                await CardPileCmd.Draw(choiceContext, 2m, player);
            await PowerCmd.Remove(this);
        }
        catch (Exception e) { GD.PrintErr("[一视同仁] 抽牌失败: " + e.Message); }
    }
}

/// <summary>7. 溪纱：受击后得 8 格挡，随后移除（旧每场首次版；R956 起已改由体力值变化钩子结算）。</summary>
public sealed class GuXiShaPower : PowerModel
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
            await CreatureCmd.GainBlock(Owner, 8m, ValueProp.Move, null);
            await PowerCmd.Remove(this);
        }
        catch (Exception e) { GD.PrintErr("[溪纱] 格挡失败: " + e.Message); }
    }
}
