#nullable enable
// 「卜」机制（2026-12-19 R461，用户要求把星卜组 25 张全做出来）
//
// 机制定义（照学习对象的 Fortune）：
//   ① 给一张牌打「卜」标记（ConditionalWeakTable 挂在卡实例上，克隆不会误带）
//   ② 这张牌**下次被抽到手牌**时，自动打出（不消耗能量）
//   ③ 卜中打出时可以附带：额外格挡 / 抽牌（这两项本轮真实实现）
//
// 入口全部是本体现成 API（已反编译核过，不是猜）：
//   · 抽牌后钩子：`MegaCrit.Sts2.Core.Hooks.Hook.AfterCardDrawn(ICombatState, PlayerChoiceContext, CardModel, bool)`
//     （CardPileCmd.DrawInternal 在 `await Add(card, hand)` 之后调它 ⇒ 触发时牌已在手牌）
//   · 自动打出  ：`CardCmd.AutoPlay(ctx, card, target, AutoPlayType.Default, skipXCapture, skipCardPileVisuals)`
//     （工程内现成用例：GuGurenCompanion.cs:518、GuTianYi.cs:260）
//   · 队列落帧：Harmony Postfix 里直接 AutoPlay 会在抽牌循环里重入，所以只入队，
//     由 GuFortuneTicker（Node._Process）逐帧执行。
//
// ⚠ R461 初版的三条降级，**R464 已逐条补齐**（此处改回真实状态，不许留过时注释）：
//   ① 「看顶 N 挑 M」→ `PeekMarkTop` 用 `CardSelectCmd.FromSimpleGrid`（真选牌界面，玩家能看到牌面），
//      关闭/失败才退回「全部卜中」。
//   ② 「因卜打出重放 1 次」→ `PendingReplay` + `card.ExtraReplayThisTurn`；
//      「+50%」→ `AutoBoostPercent`，由 `GuShiXingOpCard` 的增幅入口消费（见 GuShiXingOpCard.cs:1182）。
//   ③ X 费（尽借蛊等）→ `fortunepeekx` / `sealx` / `blockx`，配 `HasEnergyCostX`。
// 仍然做不到的只有一条：没有「看顶 N 张任意排序」的拖拽重排 UI —— 只能挑，不能改顺序。
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>「卜」标记表 + 抽牌后自动打出。</summary>
public static class GuFortune
{
    /// <summary>一枚卜标记附带的东西（全部真实生效）。</summary>
    public sealed class MarkInfo
    {
        public int Block;
        public int Draw;
    }

    private static readonly ConditionalWeakTable<CardModel, MarkInfo> _marks = new();
    private static readonly Queue<(CardModel Card, Player Owner, MarkInfo MarkInfo)> _queue = new();

    /// <summary>本场已因卜自动打出的张数（宿命蛊按它加伤）。</summary>
    internal static int AutoPlayed;

    /// <summary>下一次因卜自动打出的牌额外重放几次（再问蛊）。</summary>
    internal static int PendingReplay;

    /// <summary>因卜自动打出期间的数值强化百分比（宠儿蛊：50 = 打出的牌伤害/格挡 ×1.5）。</summary>
    internal static int AutoBoostPercent;

    /// <summary>当前是否处在「因卜自动打出」的 OnPlay 里（王牌蛊据此换段数）。</summary>
    internal static bool InAutoPlay;

    private static Node _ticker;
    private static bool _patched;

    internal static void ResetCombat()
    {
        AutoPlayed = 0;
        InAutoPlay = false;
        PendingReplay = 0;
        AutoBoostPercent = 0;
        _queue.Clear();
    }

    /// <summary>
    /// 看顶 N 挑 M（占卜 UI）——照 Yjcm 武诸葛亮观星 GuanXingHelper 的做法：
    /// `CardSelectCmd.FromSimpleGrid(ctx, 顶 N 张, player, new CardSelectorPrefs(prompt, 0, M))` 让玩家选，
    /// 选中的打卜标记并放回抽牌堆顶，未选的留在原位。
    /// </summary>
    internal static async Task<int> PeekMarkTop(PlayerChoiceContext ctx, Player p, int peek, int pick, int block = 0, int draw = 0)
    {
        if (p == null || peek <= 0) return 0;
        List<CardModel> list;
        try
        {
            var pile = PileType.Draw.GetPile(p);
            if (pile?.Cards == null) return 0;
            list = pile.Cards.Take(Math.Min(peek, pile.Cards.Count)).ToList();
        }
        catch (Exception e) { GD.PrintErr("[星卜] 读抽牌堆失败: " + e.Message); return 0; }
        if (list.Count == 0) return 0;

        int max = Math.Max(1, Math.Min(pick <= 0 ? list.Count : pick, list.Count));
        IEnumerable<CardModel> chosen;
        try
        {
            var prefs = new MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs(
                new MegaCrit.Sts2.Core.Localization.LocString("cards", "GU_XING_SELECT_PROMPT"), 0, max)
            { Cancelable = true };
            chosen = await CardSelectCmd.FromSimpleGrid(ctx, list, p, prefs);
        }
        catch (Exception e)
        {
            GD.PrintErr("[星卜] 选牌界面失败，退回全部卜中: " + e.Message);
            chosen = list;
        }
        if (chosen == null) return 0;

        int cnt = 0;
        foreach (CardModel c in chosen.ToList())
        {
            if (c == null) continue;
            AddMark(c, block, draw);
            try { await CardPileCmd.Add(c, PileType.Draw, CardPilePosition.Top, null, false); }
            catch (Exception e) { GD.PrintErr("[星卜] 卜牌置顶失败: " + e.Message); }
            cnt++;
        }
        if (cnt > 0)
        {
            // R472：兆星（卜中 → 下一枚星值 +%）接在这里
            GuShiXingHooks.AfterFortuned(p, cnt);
            GD.Print($"[星卜] 看顶 {list.Count} 张，卜中 {cnt} 张并置顶");
        }
        return cnt;
    }

    internal static bool IsMarked(CardModel c) => c != null && _marks.TryGetValue(c, out _);

    /// <summary>打标记（可叠加格挡/抽牌红利）。</summary>
    internal static void AddMark(CardModel c, int block = 0, int draw = 0)
    {
        if (c == null) return;
        MarkInfo m = _marks.GetValue(c, _ => new MarkInfo());
        m.Block += block;
        m.Draw += draw;
        try { GD.Print("[星卜] 卜中「" + (c.Id?.Entry ?? "?") + "」"); } catch { }
    }

    /// <summary>取走标记并返回（用于自动打出）。</summary>
    internal static MarkInfo TakeMark(CardModel c)
    {
        if (c == null) return null;
        if (!_marks.TryGetValue(c, out MarkInfo m)) return null;
        _marks.Remove(c);
        return m;
    }

    // ── 卜顶 / 卜手牌 / 卜弃牌 ──

    /// <summary>卜抽牌堆顶 N 张（DrawInternal 取 Cards 的第一个，所以「顶」= 索引 0）。</summary>
    internal static int MarkTop(Player p, int n, int block = 0, int draw = 0)
    {
        if (p == null || n <= 0) return 0;
        List<CardModel> cards;
        try { cards = PileType.Draw.GetPile(p)?.Cards?.ToList(); } catch { return 0; }
        if (cards == null) return 0;

        int cnt = 0;
        for (int i = 0; i < cards.Count && cnt < n; i++)
        {
            AddMark(cards[i], block, draw);
            cnt++;
        }
        if (cnt > 0) GD.Print($"[星卜] 卜顶 {cnt} 张");
        return cnt;
    }

    /// <summary>卜手牌 N 张并置回抽牌堆顶（「卜手牌置顶」）。</summary>
    internal static async Task<int> MarkHandToTop(Player p, int n, int block = 0, int draw = 0)
    {
        if (p == null || n <= 0) return 0;
        List<CardModel> cards;
        try { cards = PileType.Hand.GetPile(p)?.Cards?.ToList(); } catch { return 0; }
        if (cards == null) return 0;

        int cnt = 0;
        for (int i = 0; i < cards.Count && cnt < n; i++)
        {
            CardModel c = cards[i];
            AddMark(c, block, draw);
            try { await CardPileCmd.Add(c, PileType.Draw, CardPilePosition.Top, null, false); }
            catch (Exception e) { GD.PrintErr("[星卜] 手牌置顶失败: " + e.Message); }
            cnt++;
        }
        if (cnt > 0) GD.Print($"[星卜] 卜手牌 {cnt} 张并置顶");
        return cnt;
    }

    /// <summary>卜弃牌堆顶 N 张并置回抽牌堆顶（弃牌堆最新一张在末尾）。</summary>
    internal static async Task<int> MarkDiscardToTop(Player p, int n, int block = 0, int draw = 0)
    {
        if (p == null || n <= 0) return 0;
        List<CardModel> cards;
        try { cards = PileType.Discard.GetPile(p)?.Cards?.ToList(); } catch { return 0; }
        if (cards == null) return 0;

        int cnt = 0;
        for (int i = cards.Count - 1; i >= 0 && cnt < n; i--)
        {
            CardModel c = cards[i];
            AddMark(c, block, draw);
            try { await CardPileCmd.Add(c, PileType.Draw, CardPilePosition.Top, null, false); }
            catch (Exception e) { GD.PrintErr("[星卜] 弃牌置顶失败: " + e.Message); }
            cnt++;
        }
        if (cnt > 0) GD.Print($"[星卜] 卜弃牌 {cnt} 张并置顶");
        return cnt;
    }

    /// <summary>卜弃牌堆全部攻击/技能/能力并洗回抽牌堆（重洗蛊）。</summary>
    internal static async Task<int> MarkWholeDiscard(Player p)
    {
        if (p == null) return 0;
        List<CardModel> cards;
        try { cards = PileType.Discard.GetPile(p)?.Cards?.ToList(); } catch { return 0; }
        if (cards == null) return 0;

        int cnt = 0;
        foreach (CardModel c in cards)
        {
            if (c == null) continue;
            if (c.Type != CardType.Attack && c.Type != CardType.Skill && c.Type != CardType.Power) continue;
            AddMark(c);
            try { await CardPileCmd.Add(c, PileType.Draw, CardPilePosition.Bottom, null, false); }
            catch (Exception e) { GD.PrintErr("[星卜] 洗回失败: " + e.Message); }
            cnt++;
        }
        try { GD.Print($"[星卜] 卜弃牌堆 {cnt} 张并洗回抽牌堆"); } catch { }
        return cnt;
    }

    // ── 抽到即自动打出 ──

    private static void Enqueue(CardModel card, Player owner, MarkInfo mark)
    {
        if (card == null || owner == null) return;
        _queue.Enqueue((card, owner, mark ?? new MarkInfo()));
        EnsureTicker();
    }

    private static void EnsureTicker()
    {
        try
        {
            if (_ticker != null && GodotObject.IsInstanceValid(_ticker)) return;
            SceneTree tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root == null) return;
            _ticker = new GuFortuneTicker { Name = "GuFortuneTicker" };
            tree.Root.CallDeferred(Node.MethodName.AddChild, _ticker);
        }
        catch (Exception e) { GD.PrintErr("[星卜] 帧节点挂载失败: " + e.Message); }
    }

    /// <summary>真正自动打出一张（不消耗能量；附带的格挡/抽牌在此结算）。</summary>
    internal static async Task PlayOneAsync(CardModel card, Player p, MarkInfo mark)
    {
        if (card == null || p == null) return;
        if (p.Creature == null || p.Creature.IsDead) return;
        try
        {
            var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
            if (cm != null && cm.IsOverOrEnding) return;
        }
        catch { }

        InAutoPlay = true;
        int savedBoost = AutoBoostPercent;
        try
        {
            // 再问蛊：下一次因卜打出的牌额外重放（BaseReplayCount 是本体公开可写字段）
            if (PendingReplay > 0)
            {
                try { card.ExtraReplayThisTurn += PendingReplay; GD.Print($"[星卜] 本次卜中出牌额外重放 {PendingReplay}"); }
                catch (Exception e) { GD.PrintErr("[星卜] 加重放失败: " + e.Message); }
                PendingReplay = 0;
            }
            // 宠儿蛊：因卜打出的牌伤害/格挡 +50%
            try
            {
                var boostP = p.Creature?.GetPower<GuFortuneBoostPower>();
                AutoBoostPercent = boostP != null && boostP.Amount > 0 ? 50 : 0;
            }
            catch { AutoBoostPercent = 0; }

            await CardCmd.AutoPlay(new BlockingPlayerChoiceContext(), card, null, AutoPlayType.Default, false, false);
            AutoPlayed++;
            GD.Print($"[星卜] 卜中自动打出「{card.Id?.Entry}」（本场第 {AutoPlayed} 张）");
            // 不孤蛊：每次因卜自动打出 1 张 → 得 N 点能量
            try { await GuShiBuGuPower.OnAutoPlayed(p); }
            catch (Exception e) { GD.PrintErr("[不孤] 自动出牌钩子异常: " + e.Message); }
        }
        catch (Exception e)
        {
            GD.PrintErr("[星卜] 自动打出失败 " + (card.Id?.Entry ?? "?") + ": " + e.Message);
            return;
        }
        finally
        {
            InAutoPlay = false;
            AutoBoostPercent = savedBoost > 0 ? savedBoost : 0;
        }

        try
        {
            if (mark != null && mark.Block > 0 && p.Creature != null && !p.Creature.IsDead)
                await CreatureCmd.GainBlock(p.Creature, (decimal)mark.Block, ValueProp.Unpowered, null);
            if (mark != null && mark.Draw > 0)
                await CardPileCmd.Draw(new BlockingPlayerChoiceContext(), (decimal)mark.Draw, p);

            // 能力牌的红利（好事蛊：每卜抽 1 ／ 受祝蛊：每卜得 4 挡）
            if (p.Creature != null)
            {
                var dp = p.Creature.GetPower<GuFortuneDrawPower>();
                if (dp != null && dp.Amount > 0)
                {
                    // 主动命令通路：原子抽牌点数直接加到命令抽牌数（不挂 Hook 链路，命令点主动取加值）。
                    var atomDraw = GuAtomExecutor.SumAdditive(AtomOwnerKind.Power, dp.GetType().Name, "ModifyHandDraw", "抽牌数");
                    await CardPileCmd.Draw(new BlockingPlayerChoiceContext(), dp.Amount + atomDraw, p);
                }
                var bp = p.Creature.GetPower<GuFortuneBlockPower>();
                if (bp != null && bp.Amount > 0)
                {
                    // 专用换算层：原子格挡增量加到最终格挡 Amount*4 + atomBlock，不叠 Amount，避免 ×4 二次放大。
                    var atomBlock = GuAtomExecutor.SumAdditive(AtomOwnerKind.Power, bp.GetType().Name, "ModifyBlock", "格挡");
                    await CreatureCmd.GainBlock(p.Creature, bp.Amount * 4m + atomBlock, ValueProp.Unpowered, null);
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[星卜] 卜红利结算失败: " + e.Message); }
    }

    /// <summary>排队（供 tick 取）。</summary>
    internal static bool TryDequeue(out CardModel card, out Player owner, out MarkInfo mark)
    {
        card = null; owner = null; mark = null;
        if (_queue.Count == 0) return false;
        var it = _queue.Dequeue();
        card = it.Card; owner = it.Owner; mark = it.MarkInfo;
        return true;
    }

    // ── 钩子 ──

    /// <summary>挂 Hook.AfterCardDrawn（静态方法，全库唯一）。</summary>
    internal static void Attach(HarmonyLib.Harmony harmony)
    {
        if (_patched) return;
        try
        {
            var m = AccessTools.Method(typeof(MegaCrit.Sts2.Core.Hooks.Hook), "AfterCardDrawn");
            if (m == null) { GD.PrintErr("[星卜] 找不到 Hook.AfterCardDrawn"); return; }
            harmony.Patch(m, postfix: new HarmonyMethod(typeof(GuFortune), nameof(Post_AfterCardDrawn)));
            _patched = true;
            EnsureTicker();
            GD.Print("[星卜] 已挂 Hook.AfterCardDrawn（抽牌后检卜）");
        }
        catch (Exception e) { GD.PrintErr("[星卜] 钩子挂载失败: " + e.Message); }
    }

    private static void Post_AfterCardDrawn(CardModel card)
    {
        try
        {
            if (card == null) return;
            if (!IsMarked(card)) return;
            MarkInfo m = TakeMark(card);
            Player owner = card.Owner;
            if (owner == null) return;
            Enqueue(card, owner, m);
        }
        catch (Exception e) { GD.PrintErr("[星卜] 抽牌检卜异常: " + e.Message); }
    }
}

/// <summary>逐帧处理卜队列（不在抽牌循环里重入 AutoPlay）。</summary>
public sealed partial class GuFortuneTicker : Node
{
    private bool _busy;

    public override void _Process(double delta)
    {
        if (_busy) return;
        if (!GuFortune.TryDequeue(out CardModel card, out Player owner, out GuFortune.MarkInfo mark))
        {
            // 空闲超过一帧后自拆，避免常驻
            QueueFree();
            return;
        }
        _busy = true;
        _ = RunAsync(card, owner, mark);
    }

    private async Task RunAsync(CardModel card, Player owner, GuFortune.MarkInfo mark)
    {
        try { await GuFortune.PlayOneAsync(card, owner, mark); }
        catch (Exception e) { GD.PrintErr("[星卜] 帧执行异常: " + e.Message); }
        finally { _busy = false; }
    }
}

