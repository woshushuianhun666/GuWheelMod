#nullable enable
// 星阵组常驻能力的钩子（R472，2026-12-19）
//
// 三处事件点，全部接在已有链路上，不新造流程：
//   ① 阵结算完毕 → GuShiXingResolveSink 的 while 循环每结算完一阵调一次（银河 / 无尽）
//   ② 食用完毕   → GuShiXingOpCard.EatHandAsync 真吃进消耗堆之后调一次（吞光）
//   ③ 占卜命中   → GuFortune.PeekMarkTop 每卜中一张调一次（兆星）
//
// 这五个能力都只是「数值/点亮」的微小改动，不需要独立 ticker。
#nullable disable
using System;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using GuShiXing;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuShiXingHooks
{
    /// <summary>每结算完一阵：无尽蛊（之后点亮 +Percent 累计）、银河蛊（再点亮 Count 枚原始星云）。</summary>
    internal static void AfterArrayResolved(Creature me)
    {
        if (me == null || me.IsDead) return;
        try
        {
            GuEndlessPower endless = me.GetPower<GuEndlessPower>();
            if (endless != null)
            {
                int pct = (int)endless.Amount;
                if (pct > 0)
                {
                    GuShiXingBridge.Array.SealPercent += pct;
                    GD.Print($"[星阵] 无尽：之后点亮 +{pct}%（累计 {GuShiXingBridge.Array.SealPercent}%）");
                }
            }

            GuGalaxyPower galaxy = me.GetPower<GuGalaxyPower>();
            if (galaxy != null)
            {
                int n = Math.Max(1, (int)galaxy.Amount);
                for (int i = 0; i < n; i++)
                    GuShiXingBridge.Array.Add(SealTable.Create(SealKind.Dawn));
                GD.Print($"[星阵] 银河：阵后补点亮 {n} 枚原始星云");
            }
        }
        catch (Exception e) { GD.PrintErr("[星阵] 阵后钩子失败: " + e.Message); }
    }

    /// <summary>真吃掉一张手牌之后：吞光蛊（每回合首次食用再点亮 1 枚白矮星）。</summary>
    internal static void AfterAte(Creature me)
    {
        if (me == null || me.IsDead) return;
        try
        {
            GuEatAuroraPower p = me.GetPower<GuEatAuroraPower>();
            if (p == null || p.UsedThisTurn) return;
            p.UsedThisTurn = true;
            int n = Math.Max(1, (int)p.Amount);
            for (int i = 0; i < n; i++)
                GuShiXingBridge.Array.Add(SealTable.Create(SealKind.Aurora));
            GD.Print("[星阵] 吞光：本回合首次食用，补点亮 1 枚白矮星");
        }
        catch (Exception e) { GD.PrintErr("[星阵] 食用钩子失败: " + e.Message); }
    }

    /// <summary>每卜中一张后：兆星蛊（下一枚星值 +Percent）。</summary>
    internal static void AfterFortuned(Player player, int count)
    {
        if (player == null || count <= 0) return;
        try
        {
            Creature me = player.Creature;
            if (me == null) return;
            GuFortuneSealPower p = me.GetPower<GuFortuneSealPower>();
            if (p == null) return;
            int pct = (int)p.Amount;
            if (pct <= 0) return;
            GuShiXingBridge.Array.EnhanceNext(pct * count);
            GD.Print($"[星阵] 兆星：下一枚星值 +{pct * count}%");
        }
        catch (Exception e) { GD.PrintErr("[星阵] 占卜钩子失败: " + e.Message); }
    }

    /// <summary>由能力触发的点亮：Add 完若凑满阵，就地结算（回合一开就满阵时会走到这里）。</summary>
    internal static async System.Threading.Tasks.Task SealAndFlushAsync(
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext ctx, Player player, SealKind kind, int count)
    {
        if (player == null || count <= 0) return;
        int completed = 0;
        for (int i = 0; i < count; i++) completed += GuShiXingBridge.Array.Add(SealTable.Create(kind));
        if (completed <= 0) return;

        Creature me = player.Creature;
        Creature target = null;
        try
        {
            if (me?.CombatState != null)
                target = me.CombatState.GetOpponentsOf(me).FirstOrDefault(c => c != null && !c.IsDead);
        }
        catch { }
        await GuShiXingResolveSink.ResolvePendingAsync(ctx, me, null, target, completed);
    }
}
