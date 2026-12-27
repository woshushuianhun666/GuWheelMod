#nullable enable
// 食道/星道的两个承载 Power（R431 并入主工程）
//
// ① GuShiXingAmplifyPower —— 「待用增幅」显示层。层数 = 池里还剩多少点。
//    语义照逆向：待用增幅有独立一层，人物身上能看到；到 5 点时才有意义（不足 5 点不触发）。
// ② GuShiXingAnchorPower —— 战斗级锚：开战清零、战斗结束清零。
//    它不改变任何数值，只保证一场打完不会把增幅/阵带进下一场。
//
// 说明（重要）：loc 键为 GU_SHI_XING_AMPLIFY_POWER / GU_SHI_XING_ANCHOR_POWER，
//   已写进 godot\GuWheelMod\localization\zhs\powers.json；
//   **但要重打 pck 才会在游戏里显示中文**，本轮未打 pck（见交接单）。
using System;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>待用增幅（食道）。层数即剩余点数，打出可增幅牌时按六步算法扣。</summary>
public sealed class GuShiXingAmplifyPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    /// <summary>少于 5 点时不生效（附一个标记，UI 可据此提示"还不够"）。</summary>
    public bool BelowThreshold => Amount > 0 && Amount < 5m;

    /// <summary>战斗结束自动移除（本体清 Power，这里只做兜底记录）。</summary>
    public override Task AfterCombatEnd(CombatRoom room)
    {
        GuShiXingBridge.ResetCombat();
        return Task.CompletedTask;
    }
}

/// <summary>
/// 「每因卜自动打出 1 张 → 抽 N 张」（好事蛊）。层数 = 每次触发抽几张。
/// 结算点：GuFortune.PlayOneAsync 自动打出成功后读本 Power。
/// </summary>
public sealed class GuFortuneDrawPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;
}

/// <summary>
/// 「每因卜自动打出 1 张 → 得 4×层数 格挡」（受祝蛊）。层数 = 触发倍率。
/// </summary>
public sealed class GuFortuneBlockPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;
}

/// <summary>
/// 「因卜自动打出的牌伤害/格挡 +50%」（宠儿蛊）。存在即生效（层数无意义，保持 1）。
/// 结算点：GuFortune.PlayOneAsync 在 AutoPlay 前把 AutoBoostPercent 置 50，基类 Boosted 应用。
/// </summary>
public sealed class GuFortuneBoostPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override bool AllowNegative => false;
}

/// <summary>
/// 「每回合开始：卜顶 2 张 + 抽 1 张」（诚晶蛊）。
/// 回合钩子用本体 AbstractModel.AfterPlayerTurnStart（反编译核过）。
/// </summary>
public sealed class GuFortuneTurnPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override bool AllowNegative => false;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player == null || player.Creature == null || player.Creature != Owner) return;
            GuFortune.MarkTop(player, 2);
            await CardPileCmd.Draw(choiceContext, 1m, player);
            GD.Print("[星卜] 诚晶：回合开始卜顶 2 + 抽 1");
        }
        catch (Exception e) { GD.PrintErr("[星卜] 诚晶回合触发失败: " + e.Message); }
    }
}

public sealed class GuShiXingAnchorPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override bool AllowNegative => false;

    public override Task BeforeCombatStart()
    {
        GuShiXingBridge.ResetCombat();
        GD.Print("[食道·星道] 开战：增幅池与星阵已清零");
        return Task.CompletedTask;
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        try { GuShiXingBridge.ResetCombat(); }
        catch (Exception e) { GD.PrintErr("[食道·星道] 战后清零失败: " + e.Message); }
        return Task.CompletedTask;
    }
}
