// 「永生」状态（用户 2026-11-27：参考杀戮尖塔2蛊真人模组十转仙窍与永生 BUFF 自研移植）。
// 语义对齐参考 YongShengPower（GPL-3.0，只借思路，代码自写、只用本体 API）：
//   · 持有者**不再损失生命**（ModifyHpLostAfterOstyLate → 0）
//   · 战斗中**所有卡零耗能**（TryModifyEnergyCostInCombat → 0）
//   · 回合开始/出牌后**把手牌补满**到上限（CardPileCmd.Draw 差值）
// 由十转仙窍遗物链在每场战斗开始施加（GuChainBridge → 本文件 ApplyYongSheng，跨 assembly 反射）。
// 本体自动扫描注册 PowerModel，不要手动 Inject（DuplicateModelException 坑）。
#nullable enable
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

public sealed class GuYongShengPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.None;

    public override decimal ModifyHpLostAfterOstyLate(Creature target, decimal amount, ValueProp props, Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming timing)
    {
        if (target != Owner || amount <= 0m) return amount;
        try { Flash(); } catch { }
        return 0m;   // 永生：不受任何失血
    }

    public override bool TryModifyEnergyCostInCombat(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = 0m;
        return originalCost > 0m && card.Owner?.Creature == Owner;   // 永生：卡牌全部零耗能
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player?.Creature != Owner) return;
        await FillHand(choiceContext, player);
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var player = cardPlay?.Card?.Owner;
        if (player?.Creature != Owner) return;
        await FillHand(choiceContext, player);
    }

    private static async Task FillHand(PlayerChoiceContext ctx, Player player)
    {
        try
        {
            var hand = PileType.Hand.GetPile(player);
            int missing = CardPile.MaxCardsInHand - hand.Cards.Count;
            if (missing > 0) await CardPileCmd.Draw(ctx, missing, player);
        }
        catch (System.Exception e) { GD.PrintErr("[永生] 补手牌失败: " + e.Message); }
    }
}

/// <summary>给本地玩家挂/续「永生」（开战由本模组自查十转；外部空窍链也可反射调用本方法）。</summary>
internal static class GuYongSheng
{
    /// <summary>
    /// 授予门槛（缺省值）：达到该转数才授永生。
    /// ★★第116轮：原写 10（对齐参考模组"十转·永生"），但**我方体系里十转不可达**——
    ///   转数被两处 setter 硬钳死：GuXianQiao.cs 的 Rank setter 是 Math.Clamp(value, 6, 9)、
    ///   GuRelics.cs:43 空窍是 Math.Clamp(value, 1, 9)，成尊劫成功也只是
    ///   GuChengZunTribulation.cs:189 `Math.Max(Rank, 9)`。GuProgress.cs:97 期待的
    ///   "GuXianQiao10" 类我方从未定义（全库无此类）。
    ///   ⇒ 门槛留在 10 就等于**永远不授予**，整套闸门依旧零触发。
    ///   现缺省 9（= 渡完成尊劫后的最高修为，语义仍是"修为到顶才给永生"），
    ///   并允许用 gu_settings.json 的 `yongsheng_need_rank` 覆盖；想恢复原十转口径
    ///   把该键填 10 即可，不必改代码。
    /// </summary>
    internal const int NeedRank = 9;

    /// <summary>实际生效门槛（可被 gu_settings.json 覆盖）。</summary>
    internal static int NeedRankNow => GuModSettings.GetInt("yongsheng_need_rank", NeedRank);

    internal static void ApplyToMe()
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var p = rm is not null && rm.IsInProgress
                ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            var c = p?.Creature;
            if (c is null)
            {
                GuYongShengRules.OnRevoke();   // 本场确定挂不上 buff ⇒ 别留半激活台账
                GD.Print("[永生] 开战授予：取不到本地玩家 ⇒ 跳过");
                return;
            }
            // 幂等：本场已有永生则不再重复授予（本体 Apply 对同类型是"合并层数"语义）。
            if (GuYongShengGate.HasYongSheng(c)) { GD.Print("[永生] 开战授予：本场已有永生 ⇒ 跳过重复授予"); return; }

            // ★★第116轮修复（"零触发"第二条根因）：
            //   原写法只挂 BUFF、**从不调 OnGrant** ⇒ GuYongShengRules._granted 恒 false
            //   ⇒ ShouldHave 恒 false ⇒ Active 恒 false
            //   ⇒ 四道闸门（判负/玩家死亡/硬杀/清除转移）的 Prefix 全部 return true 放行。
            //   即使 buff 挂上了，也一次都不会拦 —— 用户实测"这套机制实际零触发"正是这个形状。
            //   必须在挂 BUFF **之前**置位：闸门判据是"台账 && 有 buff"，两者都得在场。
            GuYongShengRules.OnGrant();

            var ctx = new ThrowingPlayerChoiceContext();
            _ = PowerCmd.Apply<GuYongShengPower>(ctx, c, 1, c, null, false);
            GD.Print("[永生] 已挂永生（免失血/零耗能/补满手牌）＋四道闸门已激活（本场作用域）");
        }
        catch (System.Exception e) { GD.PrintErr("[永生] 施加失败: " + e.Message); }
    }
}
