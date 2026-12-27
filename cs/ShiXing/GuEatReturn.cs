// 食用组「普通牌下回合回抽牌堆」结算（R482）
//
// 原作（食用组）：**普通牌被吃掉后，下回合开始回到抽牌堆**；产物牌 / 状态 / 诅咒直接消失不回。
// 工程侧此前只做了「算增幅 + 移进消耗堆」，票据结构（ReturnTicket）有定义、**没有调用点** —— 本轮接线：
//   · 登记：GuShiXingOpCard.EatHandAsync 吃掉 Attack / Skill 时登记票据（Turn = 下一回合）
//   · 结算：Harmony Postfix 挂 `Hook.AfterPlayerTurnStart(ICombatState, PlayerChoiceContext, Player)`
//           （与 GuFortune 已挂的 `Hook.AfterCardDrawn` 同一套写法：同步静态入口 + 只入队）
//   · 落帧：GuEatReturnTicker 逐帧 await CardPileCmd.Add(...PileType.Draw...)
//           （Postfix 是同步 void，不能在里面 await，否则会在回合开始循环里重入）
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using GuShiXing;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuEatReturn
{
    private static bool _patched;
    private static Node _ticker;
    private static int _turn;
    private static readonly Queue<CardModel> _due = new Queue<CardModel>();

    /// <summary>本场已过的玩家回合数（第一回合 = 1 之前为 0）。</summary>
    internal static int Turn => _turn;

    /// <summary>登记票据时用的目标回合：下一次回合开始。</summary>
    internal static int NextTurn => _turn + 1;

    internal static void ResetCombat()
    {
        _turn = 0;
        _due.Clear();
        try { GuShiXingBridge.Eat.Returns.Clear(); } catch { }
    }

    /// <summary>挂 Hook.AfterPlayerTurnStart（静态方法，全库唯一）。</summary>
    internal static void Attach(HarmonyLib.Harmony harmony)
    {
        if (_patched) return;
        try
        {
            var m = HarmonyLib.AccessTools.Method(typeof(MegaCrit.Sts2.Core.Hooks.Hook), "AfterPlayerTurnStart");
            if (m == null) { GD.PrintErr("[食道] 找不到 Hook.AfterPlayerTurnStart"); return; }
            harmony.Patch(m, postfix: new HarmonyLib.HarmonyMethod(typeof(GuEatReturn), nameof(Post_AfterPlayerTurnStart)));
            _patched = true;
            EnsureTicker();
            GD.Print("[食道] 已挂 Hook.AfterPlayerTurnStart（回合开始结算回堆）");
        }
        catch (Exception e) { GD.PrintErr("[食道] 回合开始钩子挂载失败: " + e.Message); }
    }

    /// <summary>Postfix：回合数 +1 → 取到期的票 → 入队等落帧。</summary>
    private static void Post_AfterPlayerTurnStart(Player player)
    {
        try
        {
            if (player == null) return;
            _turn++;

            List<ReturnTicket> due = GuShiXingBridge.Eat.TakeReturnsForTurn(_turn);
            if (due == null || due.Count == 0) return;

            int queued = 0;
            foreach (ReturnTicket t in due)
            {
                CardModel card = t.Card as CardModel;
                if (card == null) continue;
                _due.Enqueue(card);
                queued++;
            }
            if (queued > 0) EnsureTicker();
            GD.Print($"[食道] 第 {_turn} 回合开始：{queued} 张被吃掉的牌返回抽牌堆");
        }
        catch (Exception e) { GD.PrintErr("[食道] 回堆结算异常: " + e.Message); }
    }

    internal static bool TryDequeue(out CardModel card)
    {
        card = null;
        if (_due.Count == 0) return false;
        card = _due.Dequeue();
        return true;
    }

    /// <summary>把一张牌从当前堆移回抽牌堆（回合开始判定过就一定要回）。</summary>
    internal static async Task ReturnAsync(CardModel card)
    {
        if (card == null) return;
        try
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                if (cm != null && cm.IsOverOrEnding) return;
            }
            catch { }

            await CardPileCmd.Add(card, PileType.Draw, CardPilePosition.Bottom, null, false);
            GD.Print($"[食道] 回堆「{card.Id?.Entry}」");
        }
        catch (Exception e) { GD.PrintErr("[食道] 回堆失败: " + e.Message); }
    }

    private static void EnsureTicker()
    {
        try
        {
            if (_ticker != null && GodotObject.IsInstanceValid(_ticker)) return;
            SceneTree tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root == null) return;
            _ticker = new GuEatReturnTicker { Name = "GuEatReturnTicker" };
            tree.Root.CallDeferred(Node.MethodName.AddChild, _ticker);
        }
        catch (Exception e) { GD.PrintErr("[食道] 回堆帧节点挂载失败: " + e.Message); }
    }
}

/// <summary>逐帧把到期的牌移回抽牌堆（不在回合开始循环里重入）。</summary>
public sealed partial class GuEatReturnTicker : Node
{
    private bool _busy;

    public override void _Process(double delta)
    {
        if (_busy) return;
        if (!GuEatReturn.TryDequeue(out CardModel card))
        {
            QueueFree();
            return;
        }
        _busy = true;
        _ = RunAsync(card);
    }

    private async Task RunAsync(CardModel card)
    {
        try { await GuEatReturn.ReturnAsync(card); }
        catch (Exception e) { GD.PrintErr("[食道] 回堆帧执行异常: " + e.Message); }
        finally { _busy = false; }
    }
}
