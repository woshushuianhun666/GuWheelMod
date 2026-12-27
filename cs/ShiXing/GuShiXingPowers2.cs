#nullable enable
// 星阵组常驻能力 5 个（R472，2026-12-19）
//
// 用户口径：复刻出来的 BUFF 一律叫「道痕·衍生·N」，图标复用道痕·血气的图，不沿用对方 BUFF 名。
// 已有的 1~6 在 GuShiXingPowers.cs（增幅/好事/受祝/宠儿/诚晶/战斗锚），这里接 7~11：
//   7 GuEatAuroraPower   吞光蛊：每回合首次食用 → 再点亮 1 枚白矮星
//   8 GuFortuneSealPower 兆星蛊：每次卜中 → 下一枚星值 +Amount%
//   9 GuSleeplessPower   不眠蛊：立即及每回合开始，从较小恒星/白矮星/原始星云里选一颗点亮
//  10 GuGalaxyPower      银河蛊：每次阵结算完，再点亮 Amount 枚原始星云
//  11 GuEndlessPower     无尽蛊：每次阵结算完，之后点亮 +Amount%（累计，写进 StarArray.SealPercent）
//
// 卡面文案严格按这里实现的口径写（银河是「自动补点亮原始星云」，不是原作的「选一枚造口袋星星」）。
#nullable disable
using System;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using GuShiXing;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>道痕·衍生·7｜吞光：本回合首次食用后再点亮（每回合重置一次）。</summary>
public sealed class GuEatAuroraPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    /// <summary>本回合是否已经触发过（真字段，不靠层数）。</summary>
    public bool UsedThisTurn;

    public override Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        UsedThisTurn = false;
        return Task.CompletedTask;
    }
}

/// <summary>道痕·衍生·8｜兆星：每次卜中，下一枚星值 +Amount%。</summary>
public sealed class GuFortuneSealPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;
}

/// <summary>道痕·衍生·9｜不眠：回合开始选一颗点亮（较小恒星 / 白矮星 / 原始星云）。</summary>
public sealed class GuSleeplessPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player == null || player.Creature == null || player.Creature != Owner) return;
            int n = Math.Max(1, (int)Amount);
            SealKind? picked = await GuSealPickPanel.RequestAsync(
                new[] { SealKind.Comet, SealKind.Aurora, SealKind.Dawn }, "不眠：点亮哪一颗星？", n);
            SealKind kind = picked ?? SealKind.Comet;
            await GuShiXingHooks.SealAndFlushAsync(choiceContext, player, kind, n);
            GD.Print("[星阵] 不眠：回合开始点亮「" + SealNames.Title(kind) + "」×" + n);
        }
        catch (Exception e) { GD.PrintErr("[星阵] 不眠回合触发失败: " + e.Message); }
    }
}

/// <summary>道痕·衍生·10｜银河：每次阵结算完，再点亮 Amount 枚原始星云。</summary>
public sealed class GuGalaxyPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;
}

/// <summary>道痕·衍生·11｜无尽：每次阵结算完，之后点亮 +Amount%（累计）。</summary>
public sealed class GuEndlessPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;
}
