// 天意侵蚀 · 遗物与战斗挂钩（2026-11-29 第43轮）。
//
// 用户需求：
//   「在做一个天意侵蚀的遗物：你每打出 1 张牌，获得 9 点天意侵蚀。」
//
// 遗物本身只负责「出牌时加侵蚀」，触发权全部交给 GuTianYiEngine（对应赛尔号
// 卡牌只负责调 SeerFallenCountHelper.AddFallen，触发逻辑全在 Helper 里）。
//
// ★为什么出牌用 Hook.AfterCardPlayed 补丁而不是遗物自己的 AfterCardPlayed：
//   本工程遗物是 RelicModel 的子类，但遗物只有在**玩家持有**时才进 hook 监听列表；
//   直接写 Hook 补丁再判断持有，语义一样但更好排查（日志里能统一看到）。
//   两种都能过，这里沿用本工程既有的 Hook 补丁范式（见 GuEconomyPatch:110）。
#nullable enable
using System;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 天意侵蚀遗物（★初始遗物，用户 2026-11-29 明确要求）：
/// 每打出 1 张牌 → 获得 9 点天意侵蚀。
/// </summary>
public sealed class GuTianYiShiRelic : RelicModel
{
    /// <summary>每打出一张牌获得的侵蚀点数（用户指定 9）。</summary>
    internal const int PerCard = 9;

    /// <summary>★初始遗物：开局就在身上（发放见 GuRelicStartingPatch.StarterRelicTypes）。</summary>
    public override RelicRarity Rarity => RelicRarity.Starter;

    public override bool ShowCounter => true;

    /// <summary>遗物计数器直接显示当前本场侵蚀值，玩家一眼看到离 99 还差多少。</summary>
    public override int DisplayAmount => GuTianYiEngine.GetCount(Owner);
}

/// <summary>
/// 出牌加侵蚀（遗物驱动）。对应赛尔号各卡牌里那句
/// `SeerFallenCountHelper.AddFallen(ctx, player, FallenGain, this)`，
/// 这里把"卡牌主动加"改成"持有遗物就自动加"。
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuTianYiCardPlayedPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
        => _ = Run(choiceContext, cardPlay);

    private static async Task Run(PlayerChoiceContext ctx, CardPlay cardPlay)
    {
        try
        {
            var owner = cardPlay?.Card?.Owner;
            if (owner is null) return;
            if (!HasRelic(owner)) return;
            // 代打自动打出的牌也算（天道自己也在积累天意，符合"每打出 1 张牌"的字面）
            await GuTianYiEngine.AddAsync(ctx, owner, GuTianYiShiRelic.PerCard, cardPlay!.Card);
        }
        catch (Exception e) { GD.PrintErr("[天意] 出牌加侵蚀失败: " + e.Message); }
    }

    /// <summary>只认我们自己的遗物；取不到就当没装，不抛。</summary>
    private static bool HasRelic(Player player)
    {
        try
        {
            var id = ModelDb.GetId(typeof(GuTianYiShiRelic));
            return player.GetRelicById(id) is not null;
        }
        catch { return false; }
    }
}

/// <summary>
/// 玩家回合开始 → 允许下一轮代打（"持续到你下个回合开始"的语义落点）。
/// 对应赛尔号 SeerDemonTakeoverPower.AfterSideTurnStart 里"自己方回合开始就移除自己"，
/// 本模组改成"清除本轮已触发标记"，因为天道化身按用户要求要**常驻到战斗结束**。
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
internal static class GuTianYiTurnStartPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterTurn()
    {
        try { GuTianYiEngine.OnPlayerTurnStart(); }
        catch (Exception e) { GD.PrintErr("[天意] 回合开始清理失败: " + e.Message); }
    }
}

/// <summary>战斗开始：重置引擎状态（每场战斗独立累计）。</summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuTianYiCombatStartPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterStart(IRunState runState, MegaCrit.Sts2.Core.Combat.ICombatState? combatState)
    {
        try { GuTianYiEngine.ResetCombat(); }
        catch (Exception e) { GD.PrintErr("[天意] 开战重置失败: " + e.Message); }
    }
}