#nullable enable
// 助战机制的**唯一** Harmony 补丁（2026-11-29 第 9 轮）。
//
// 银狼为影子助战打了 9 个补丁，根因是它的影子单位真的进了战斗（会掉血、进友方目标池、
// 进地图历史、牌堆和玩家串台）。我们把影子 Player 降级成"纯牌的归属容器"
// （影子单位只挂 CombatState、绝不 AddCreature；牌堆全程静默手工搬；假 NetId 让 IsMe 天然 false），
// 那 8 类副作用全部消失，只剩下面这一条是绕不过去的：
//
//   影子玩家不在 RunState.Players 里 ⇒ CardSelectorStack.GetSelectorStackForPlayer 取槽位必为 -1
//   ⇒ 原方法必抛 InvalidOperationException("Couldn't get selector stack for player …!")
//     （真源码 Core/CardSelection/CardSelectorStack.cs:242-249）。
//   助战打出任何需要选牌的牌（"选择一张手牌"这类卡）都会当场崩。
//
// 本体注释明确给了合法出口（同文件 :155-162）："When set, card selection UI is bypassed and
// cards are selected automatically" ⇒ 给影子玩家返回我们的自动选牌器即可，不碰正常玩家的任何行为。
//
// 注册方式：带 [HarmonyPatch] 的特性类由 ModEntry 批量逐类 CreateClassProcessor().Patch() 自动扫到，
// 不需要改 ModEntry（也不用 PatchAll —— 任一补丁失败会回滚全部，导致模组静默失效）。
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.TestSupport;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>把古人的影子玩家的选牌请求接到自动选牌器上（只认影子玩家，其他玩家一律放行）。</summary>
[HarmonyPatch(typeof(CardSelectorStack), "GetSelector")]
internal static class GuGurenShadowSelectorPatch
{
    private static bool Prefix(Player player, ref ICardSelector? __result)
    {
        if (!GuGurenShadow.IsShadow(player)) return true;   // 正常玩家：原样走本体逻辑
        __result = GuGurenAutoSelector.Shared;
        return false;
    }
}
