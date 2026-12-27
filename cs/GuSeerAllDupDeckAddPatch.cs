// GuSeerAllDupDeckAddPatch.cs —— R959 / #420：每当你往牌组中增添卡牌时，额外添加一张相同的牌。
//
// 为什么是手写文件而不是生成文件：这段是纯补丁（无数据依赖），放进生成器会因为
// 「补丁类插在别的补丁方法体内」而语法错（R959 踩过），手写更稳；行为仍由生成器里的
// 数据开关 GuSeerAllEngine.DuplicateDeckAdd 决定（只有持有该遗物时才为 true）。
#nullable enable
using System;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// #420：走 <c>Hook.AfterCardChangedPiles</c>，只在「从别的牌堆进入牌组」时补一张克隆。
/// ThreadStatic 闸门挡住克隆自身引起的重入（否则会无限自我复制）。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardChangedPiles))]
internal static class GuSeerAllDupDeckAddPatch
{
    [ThreadStatic] private static bool _dupAdding;

    [HarmonyPostfix]
    private static void Post(IRunState runState, ICombatState? combatState, CardModel card, PileType oldPile, AbstractModel? clonedBy)
    {
        try
        {
            if (_dupAdding) return;
            if (runState is null || card is null) return;
            if (!GuSeerAllEngine.DuplicateDeckAdd) return;
            if (oldPile == PileType.Deck) return;
            CardPile? pile = card.Pile;
            if (pile is null || pile.Type != PileType.Deck) return;   // 只认「进牌组」
            if (card.IsClone) return;                                 // 克隆本身不再复制
            Player? me = LocalContext.GetMe(runState);
            if (me is null || card.Owner != me) return;               // 只复制玩家自己的牌
            _dupAdding = true;
            try
            {
                CardModel copy = card.CreateClone();
                if (copy is null) { _dupAdding = false; return; }
                var t = CardPileCmd.Add(copy, PileType.Deck);
                t.ContinueWith(_ => { _dupAdding = false; }, TaskScheduler.Default);
            }
            catch
            {
                _dupAdding = false;
            }
        }
        catch (Exception e) { GD.PrintErr("[全量遗物] 复制入组失败: " + e.Message); }
    }
}
