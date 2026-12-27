// 备置系统（2026-11-28 用户需求：把弈仙塔的「弈仙牌备置」实装进蛊界模组）。
//
// 【设计取舍】参考模组给每张卡加 [SavedProperty] bool，那要求所有卡都继承它的卡牌基类。
// 我们的模组**不含卡牌类**（卡在角色模组里，且玩家还会用本体卡），改不了别人的基类。
// 所以这里换成等价的「尾部 N 张即备置」模型：
//   · 牌库只有一个（本体 player.Deck），不新建牌堆；
//   · 不变量：备置牌永远排在牌库尾部，参战牌在前；
//   · 于是「哪些牌被备置」= 牌库末尾 BenchCount 张，只需在遗物上存一个 int。
// 好处：零侵入别人的卡牌类、存档只有一个 int（int 是 [SavedProperty] 白名单类型）、
//       对本体卡和任何模组卡都生效。
// 代价：拿牌/删牌必须夹取插入位置，否则不变量被冲散 —— 见 GuBenchPatches。
//
// ⚠ 本体牌库顺序**就是** CardPile 内部 List 的顺序，存档按 List 顺序序列化
//   （SerializablePlayer.Deck 是 List<SerializableCard>），没有 DeckIndex 字段。
// ⚠ MoveToBottomInternal / MoveToTopInternal **不发事件**，改完必须自己 InvokeContentsChanged。
#nullable enable
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>备置账本：判定、切换、顺序维护。全部静态方法，状态存在遗物上。</summary>
internal static class GuBench
{
    /// <summary>
    /// 参战牌下限（用户 2026-11-28 要求：**牌库中的牌不能小于 9 张**，
    /// 无论怎么备置，牌库必须留够 9 张参战牌）。低于此数就不许再备置。
    /// </summary>
    internal const int MinCombatCards = 9;

    /// <summary>取某玩家的备置遗物；没有则 null（= 系统未启用）。</summary>
    internal static GuBenchRelic? Book(Player? p)
    {
        if (p?.Relics is null) return null;
        foreach (var r in p.Relics)
            if (r is GuBenchRelic b && !r.IsMelted) return b;
        return null;
    }

    /// <summary>
    /// 系统是否对该玩家启用：持有未熔毁的备置遗物 **且** 总开关打开。
    /// 用户 2026-11-28 要求可单独关掉整套备置机制 → 关掉后判定、界面、战斗排除全部旁路，
    /// 但牌库顺序与 BenchCount 保留不动，重新打开即恢复。
    /// </summary>
    internal static bool Enabled(Player? p) => GuBenchSettings.BenchEnabled && Book(p) is not null;

    /// <summary>当前备置张数（已夹取到牌库实际长度内）。</summary>
    internal static int Count(Player? p)
    {
        var b = Book(p);
        if (b is null || p?.Deck is null) return 0;
        return Math.Clamp(b.BenchCount, 0, p.Deck.Cards.Count);
    }

    /// <summary>
    /// 这张牌是否处于备置。按「尾部 N 张」判定，不看卡牌类型。
    /// 战斗中传入的是 clone 卡，不在牌库里 → 一律 false（战斗内没有备置概念）。
    /// </summary>
    internal static bool IsBenched(CardModel? card)
    {
        if (card is null) return false;
        try
        {
            var p = card.Owner;
            if (p?.Deck is null) return false;
            var cards = p.Deck.Cards;
            int n = Count(p);
            if (n <= 0) return false;
            int idx = IndexOf(cards, card);
            return idx >= 0 && idx >= cards.Count - n;
        }
        catch { return false; }
    }

    /// <summary>是否诅咒牌（用户 2026-11-28：诅咒不可备置）。取类型失败一律按「不是诅咒」放行。</summary>
    internal static bool IsCurse(CardModel? card)
    {
        try { return card is not null && card.Type == CardType.Curse; }
        catch { return false; }
    }

    private static int IndexOf(IReadOnlyList<CardModel> cards, CardModel card)
    {
        for (int i = 0; i < cards.Count; i++)
            if (ReferenceEquals(cards[i], card)) return i;
        return -1;
    }

    /// <summary>参战牌张数（牌库总数 - 备置数）。</summary>
    internal static int CombatCount(Player? p)
    {
        if (p?.Deck is null) return 0;
        return Math.Max(0, p.Deck.Cards.Count - Count(p));
    }

    /// <summary>能否切换。战斗中/开战瞬间一律禁止（本体的 canonical 卡与 clone 卡都不该改）。</summary>
    internal static bool CanToggle(Player? p, CardModel? card, out string reason)
    {
        reason = "";
        if (!Enabled(p)) { reason = "需要「养蛊囊」"; return false; }
        if (card is null || p?.Deck is null) { reason = "无效卡牌"; return false; }
        if (CombatManager.Instance.IsInProgress || CombatManager.Instance.IsStarting)
        { reason = "战斗中不能调整备置"; return false; }
        if (IndexOf(p.Deck.Cards, card) < 0) { reason = "这张牌不在牌库里"; return false; }
        // 用户 2026-11-28 要求：诅咒牌不能备置（诅咒本来就是负担，不许藏起来）。
        // 已在备置段的诅咒（老档/规则变更前遗留）允许拖回参战，只拦「往备置放」。
        if (!IsBenched(card) && IsCurse(card))
        { reason = "诅咒牌不能备置"; return false; }
        if (!IsBenched(card) && CombatCount(p) <= MinCombatCards)
        { reason = $"牌库必须保留至少 {MinCombatCards} 张参战牌"; return false; }
        return true;
    }

    /// <summary>切换备置/参战。成功返回 true。内部负责维护尾部不变量并通知 UI。</summary>
    internal static bool Toggle(Player? p, CardModel? card)
    {
        if (!CanToggle(p, card, out string reason))
        {
            if (reason.Length > 0) GD.Print("[备置] 拒绝: " + reason);
            return false;
        }
        var book = Book(p)!;
        var deck = p!.Deck;
        try
        {
            bool was = IsBenched(card);
            if (was)
            {
                // 备置 → 参战：先把它挪到最前（脱离尾部段），再把计数减一。
                deck.MoveToTopInternal(card!);
                book.BenchCount = Math.Max(0, book.BenchCount - 1);
            }
            else
            {
                // 参战 → 备置：沉到尾部，计数加一。
                deck.MoveToBottomInternal(card!);
                book.BenchCount = Math.Min(deck.Cards.Count, book.BenchCount + 1);
            }
            Normalize(p);
            deck.InvokeContentsChanged();
            book.NotifyAmount();
            return true;
        }
        catch (Exception e) { GD.PrintErr("[备置] 切换失败: " + e.Message); return false; }
    }

    /// <summary>
    /// 修复不变量：把所有备置牌重新压到尾部。
    /// 用于读档后、拿牌删牌后、以及任何可能打乱顺序的时机。幂等。
    /// </summary>
    internal static void Normalize(Player? p)
    {
        try
        {
            var b = Book(p);
            if (b is null || p?.Deck is null) return;
            var deck = p.Deck;
            int n = Math.Clamp(b.BenchCount, 0, deck.Cards.Count);

            // 用户 2026-11-28 规则：备置段里不许有诅咒牌（老档/规则变更前可能遗留）。
            // 必须扫**整段**（只看末张会漏掉段中间的诅咒）：快照尾部 n 张，
            // 把其中所有诅咒提回参战区，计数按剔除数递减。
            if (n > 0)
            {
                var tailSnapshot = deck.Cards.Skip(deck.Cards.Count - n).ToList();
                int removed = 0;
                foreach (var c in tailSnapshot)
                {
                    if (!IsCurse(c)) continue;
                    deck.MoveToTopInternal(c);
                    removed++;
                }
                n = Math.Max(0, n - removed);
            }
            // 牌库变短（删牌/消耗）时也保证参战牌不少于下限。
            n = Math.Min(n, Math.Max(0, deck.Cards.Count - MinCombatCards));

            if (b.BenchCount != n) b.BenchCount = n;
            if (n <= 0) return;

            // 先快照「应当备置」的那批（当前尾部 n 张），再逐张下沉。
            // 逐张下沉不会改变这批牌彼此的相对顺序，也不会把参战牌带下去。
            var tail = deck.Cards.Skip(deck.Cards.Count - n).ToList();
            foreach (var c in tail) deck.MoveToBottomInternal(c);
        }
        catch (Exception e) { GD.PrintErr("[备置] 顺序修复失败: " + e.Message); }
    }

    /// <summary>
    /// 牌库插入位置夹取：保证新牌不会插进备置段中间。
    /// 新牌一律视为参战牌（刚拿到的牌默认参战）→ 插到第一个备置牌之前。
    /// index &lt; 0 表示「追加到底部」，此时必须改成第一个备置牌的下标，否则新牌会掉进备置区。
    /// </summary>
    internal static int ResolveInsertIndex(CardPile pile, CardModel card, int index)
    {
        try
        {
            if (pile.Type != PileType.Deck) return index;
            // CardPile 没有 Owner 属性，只能从卡牌拿（AddInternal 首行已 AssertMutable，此处必为 mutable 卡）。
            Player? p = card.Owner;
            if (p is null || !ReferenceEquals(p.Deck, pile)) return index;
            if (!Enabled(p)) return index;
            var cards = pile.Cards;
            int n = Count(p);
            if (n <= 0) return index;
            int firstBench = cards.Count - n;   // 第一个备置牌的下标
            if (firstBench < 0) return index;
            if (index < 0) return firstBench;
            return Math.Min(index, firstBench);
        }
        catch { return index; }
    }

    /// <summary>
    /// 战斗初始化时的参战牌表：牌库去掉尾部备置段。
    /// 由 GuBenchPatches 的 Transpiler 顶替本体 PopulateCombatState 里的 ToList 调用。
    /// 签名必须与 Enumerable.ToList&lt;CardModel&gt; 一致（IEnumerable → List）。
    /// </summary>
    internal static List<CardModel> SelectCombatCards(IEnumerable<CardModel> deckCards)
    {
        var list = deckCards.ToList();
        try
        {
            // list 就是牌库快照，取首张的归属玩家即可；再核对张数一致，防止误把别的牌堆当牌库。
            if (list.Count == 0) return list;
            Player? p = list[0].Owner;
            if (p?.Deck is null || p.Deck.Cards.Count != list.Count) return list;
            // 总开关关闭 → 全牌库进战斗（用户可单独关掉备置机制）
            if (!GuBenchSettings.BenchEnabled) return list;
            var book = Book(p);
            if (book is null) return list;
            int n = Math.Clamp(book.BenchCount, 0, list.Count);
            if (n > 0) list.RemoveRange(list.Count - n, n);
        }
        catch (Exception e) { GD.PrintErr("[备置] 战斗牌表过滤失败（按全牌库进战斗）: " + e.Message); }
        return list;
    }

    /// <summary>提示语：给界面用的一行状态。</summary>
    internal static string Summary(Player? p)
    {
        if (!GuBenchSettings.BenchEnabled) return "备置系统已关闭（点右上「备置：开/关」可开启）";
        if (!Enabled(p)) return "备置未启用（需要「养蛊囊」）";
        return $"参战 {CombatCount(p)} 张 · 备置 {Count(p)} 张 · 牌库须留 {MinCombatCards} 张";
    }
}