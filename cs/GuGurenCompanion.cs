#nullable enable
// 「前有古人」助战机制 · 银狼同款重写（2026-11-29 第 9 轮）。
// 用户原话：「银狼召唤助战角色，是点击助战角色一下就会出助战角色牌库的牌……
//           改成具有银狼模组召唤助战的全部机制和代码。」
//
// 旧实现错在两处，本轮全部删掉：① 触发时机 = 玩家回合开始自动触发；② 打的是玩家自己的手牌。
// 改成银狼的两个正确要点：① 驱动 = **玩家点击助战身体**（可长按连发）
//                         ② 出的牌来自**助战自己的牌库**。
//
// ── 与银狼的差异（有意为之，不是偷懒）──
// 银狼给助战造了个真进战斗的影子单位，因此必须打 9 个补丁兜副作用（会掉血、进友方目标池、
// 地图历史按 NetId 查不到必抛、牌堆串台……）。我们把影子 Player **降级成纯"牌的归属容器"**：
//   · 影子单位 = Player 私有构造内部自己 new 的那个 Creature（Player.cs:363-369，血量取我们传的
//     hp>0 ⇒ IsAlive 天然为真，AutoPlay 开头的死亡检查才放行）。只把 CombatState 挂上
//     （Creature.cs:124 public settable），**绝不调 AddCreature / AddPlayer**。
//     ⇒ 不进 _allies（CombatState.cs:264 AttachCreature 只做两件赋值）、无 NCreature 节点、
//       不是任何群体招式的目标、不会掉血、不产生地图历史。
//   · 玩家看得见、点得到的身体仍是原来的宠物壳 GuGurenPet（PlayerCmd.AddPet 通道，
//     外观/动画/血条转发上一轮已实装）。
//   · 影子的五个牌堆由 ResetCombatState() 白送（Player.cs:804-807）。
//   · 伪造 NetId ⇒ LocalContext.IsMe 天然 false（LocalContext.cs:88 就是比 NetId）⇒ 免 IsMe 补丁。
//   · 影子的牌不进 RunState ⇒ 永不进 Deck 堆（本体 Add 对 Deck 有 ContainsCard 硬校验），
//     代打中若真出现"回到牌组"的卡，异常由 PlayOneAsync 的 try/catch 兜住并记日志。
// 结果：补丁从 9 个塌缩到 1 个（GuGurenCompanionPatches.cs）。
//
// ── 两条硬约束（推导见工作笔记）──
// 1) AutoPlay 的 skipCardPileVisuals 必须 true：本体牌堆动画
//    （CardPileCmd.GetTweenForCardsChangingPiles, CardPileCmd.cs:570-640）在桌面找不到这张牌的
//    NCard 时会去 CreateCardNodeAndUpdateVisuals；影子的牌根本不在桌面。传 true 后
//    入堆/归档两处动画整块跳过 ⇒ 不崩、也不会在桌面凭空长出牌。
// 2) skipXCapture 必须 false：X 值要正常捕获（CardCmd.cs:99-113），否则 X 卡数值错。
//    另外 AutoPlay 内部不调 SpendResources（CardCmd.cs:123-129 EnergySpent=0）
//    ⇒「代打不耗真元」是引擎自带行为，不需要自己扣能量。
//
// 借用来源：工坊模组「银狼 PlaytestCompanion」（GPL-3.0），只借机制设计，代码为本工程独立实现。
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 一位在场古人的助战状态：影子玩家（牌的归属）+ 自有牌库 + 点击驱动的出牌队列。
/// 生命周期 = 一场战斗（两张弱表按主人/影子玩家索引，随对象回收）。
/// </summary>
internal sealed class GuGurenShadow
{
    /// <summary>每次点击（含长按连发）每回合最多代打张数。</summary>
    internal const int MaxQuota = 5;

    /// <summary>
    /// 每回合最多代打张数（2026-11-29 第34轮）。
    /// 用户要「能打出牌库里的所有牌」⇒ 放到 99，实际受影子手牌/牌库张数自然限制。
    /// 不设 int.MaxValue 是为了万一出现异常调用能有上界，避免一帧打空几千张卡住主线程。
    /// </summary>
    internal const int TurnPlayLimit = 99;

    /// <summary>影子里的牌总量（手牌+抽+弃）维持在这个数附近。</summary>
    private const int PileSize = 12;

    internal Player Summoner { get; }
    internal Player Actor { get; }

    /// <summary>玩家看得见、点得到的宠物壳单位（外观 = 扮演对象）。</summary>
    internal Creature Body { get; }

    internal int PlayedThisTurn;
    internal int Quota = 1;
    internal bool Pending;
    internal bool Busy;

    /// <summary>扮演对象，决定助战牌库从哪个卡池抽。</summary>
    private readonly CharacterModel _look;

    private int _generation;

    private GuGurenShadow(Player summoner, Player actor, Creature body, CharacterModel look)
    {
        Summoner = summoner; Actor = actor; Body = body; _look = look;
    }

    // ─────────────────── 索引（按主人查 / 判影子身份） ───────────────────

    private static readonly ConditionalWeakTable<Player, GuGurenShadow> ByActor = new();

    // ★2026-11-29 第34轮（用户：「看能不能增加召唤上限，可以多召唤几个古人助战」）：
    //   原结构「一个主人 ↔ 一个影子」，重复召唤只是给同一个影子加 Quota（打牌配额），
    //   所以场上永远只有一个古人。改成「一个主人 → 多个影子」：
    //     · 每召唤物独立身体、独立牌库、独立配额；
    //     · Of(owner) 返回第一个存活影子（兼容既有调用点）；
    //     · AllOf(owner) 返回全部存活影子（逐帧驱动、战斗结束清理用）。
    private static readonly ConditionalWeakTable<Player, List<GuGurenShadow>> BySummonerList = new();

    /// <summary>
    /// 同时存在的古人数上限。
    /// ★★2026-12-15 第190轮（用户：「前有古人召唤数量没有上限限制」）⇒ 放开为不设限。
    ///   保留常量本身（不删），因为下面 Create() 里的闸门代码仍引用它；
    ///   取 int.MaxValue ⇒ `alive.Count >= MaxShadows` 永假 ⇒ 那条"退化成只补牌"的分支
    ///   永不进入，等价于**无上限**。真正的闸在 GuGurenSummon.SpawnAsync（同轮已一并放开）。
    /// </summary>
    internal const int MaxShadows = int.MaxValue;

    private static List<GuGurenShadow> ListOf(Player summoner)
    {
        if (summoner is null) return new List<GuGurenShadow>();
        try
        {
            if (!BySummonerList.TryGetValue(summoner, out var list) || list is null)
            {
                list = new List<GuGurenShadow>();
                BySummonerList.Add(summoner, list);
            }
            return list;
        }
        catch { return new List<GuGurenShadow>(); }
    }

    /// <summary>主人 → 第一个存活助战（无在场古人返回 null）。</summary>
    internal static GuGurenShadow? Of(Player summoner)
    {
        if (summoner is null) return null;
        var all = AllOf(summoner);
        return all.Count > 0 ? all[0] : null;
    }

    /// <summary>主人 → 全部存活助战（顺带清掉已死条目）。</summary>
    internal static IReadOnlyList<GuGurenShadow> AllOf(Player summoner)
    {
        if (summoner is null) return Array.Empty<GuGurenShadow>();
        try
        {
            var list = ListOf(summoner);
            list.RemoveAll(s => s is null || s.Body is not { IsAlive: true });
            return list;
        }
        catch { return Array.Empty<GuGurenShadow>(); }
    }

    /// <summary>这个 Player 是否某个古人的影子玩家（补丁用来认影子）。</summary>
    internal static bool IsShadow(Player? player)
    {
        if (player is null) return false;
        try { return ByActor.TryGetValue(player, out _); } catch { return false; }
    }

    /// <summary>ConditionalWeakTable 的 Update 不保证可用 ⇒ Remove+Add 等价替代。</summary>
    private static void Put(ConditionalWeakTable<Player, GuGurenShadow> table, Player key, GuGurenShadow value)
    {
        table.Remove(key);
        table.Add(key, value);
    }

    // ─────────────────── 影子玩家构造 ───────────────────

    /// <summary>
    /// Player 的私有 15 参构造（Player.cs:252）。顺序：character, netId, currentHp, maxHp,
    /// maxEnergy, gold, potionSlotCount, orbSlotCount, sharedRelicGrabBag, unlockState,
    /// discoveredCards, discoveredEnemies, discoveredEpochs, discoveredPotions, discoveredRelics。
    /// 构造内部自己 new Creature（Player.cs:363-369）并置 IsActiveForHooks，我们不用再造身体。
    /// </summary>
    /// <summary>
    /// 不写 typeof 清单（ModelId 等在哪个命名空间随版本变），改成"找那个 15 参私有构造"，
    /// 首参必须是 CharacterModel，避免误取别的构造。
    /// </summary>
    private static readonly ConstructorInfo? PlayerCtor = typeof(Player)
        .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        .FirstOrDefault(c => c.GetParameters().Length == 15
                          && c.GetParameters()[0].ParameterType == typeof(CharacterModel));

    private static readonly PropertyInfo? PlayerRngProp = AccessTools.Property(typeof(Player), "PlayerRng");
    private static readonly PropertyInfo? PlayerOddsProp = AccessTools.Property(typeof(Player), "PlayerOdds");

    /// <summary>
    /// 给刚召唤出的宠物壳建立影子玩家 + 自有牌库。已在场则走银狼的"重复召唤=强化"分支
    /// （只加配额、补牌，不重建影子）。失败只记日志返回 null，不影响单位本身存在。
    /// </summary>
    internal static GuGurenShadow? Create(Player owner, Creature body, CharacterModel look)
    {
        try
        {
            ICombatState? cs = owner?.Creature?.CombatState;
            if (cs is null || PlayerCtor is null) return null;

            // ★2026-11-29 第34轮：原来重复召唤只给同一个影子加 Quota（永远只有 1 个古人）。
            //   改为：已有存活古人且未达 MaxShadows 时**新建**一个（多召唤几个助战）；
            //   达上限后，退化为给第一个影子补牌（不再无限堆）。
            var alive = AllOf(owner);
            if (alive.Count >= MaxShadows)
            {
                alive[0].Refill();
                return alive[0];
            }
            if (alive.Count > 0)
                GD.Print("[古人] 已有 " + alive.Count + " 位古人，再召唤一位（上限 " + MaxShadows + "）");

            // ① 假 NetId（照银狼 PlaytestCompanion.cs:825-827）：负数高位段 + 自增代际，
            //    和真玩家不撞 ⇒ LocalContext.IsMe 天然 false ⇒ 免掉一整个补丁。
            //    （本体 CombatState 的 ActorGeneration 是 internal 取不到，改自维护计数，效果等价。）
            int slot = IndexOfSummoner(owner);
            ulong netId = (ulong)(-1L - ((long)(slot + 1) << 32) - (uint)ExistCount);
            while (owner.RunState.Players.Any(p => p.NetId == netId)) netId--;

            int hp = Math.Max(1, owner.Creature?.MaxHp ?? 1);
            object? raw = PlayerCtor.Invoke(new object?[]
            {
                look, netId, hp, hp, Math.Max(1, look.MaxEnergy), 0, 0, Math.Max(0, look.BaseOrbSlotCount),
                new RelicGrabBag(), owner.UnlockState, null, null, null, null, null
            });
            if (raw is not Player actor) return null;
            ExistCount++;

            // ② 挂运行状态 + 独立随机源（PlayerRng/PlayerOdds 是 private set ⇒ 只能反射，银狼同款）
            actor.RunState = owner.RunState;
            var rngSet = new PlayerRngSet(owner.RunState.Rng.Seed ^ netId);
            PlayerRngProp?.SetValue(actor, rngSet);
            PlayerOddsProp?.SetValue(actor, new PlayerOddsSet(rngSet));

            // ③ 挂到这场战斗但**不**加进战斗（见文件头：这是砍掉 8 个补丁的关键一步）
            actor.Creature.CombatState = cs;

            var state = new GuGurenShadow(owner, actor, body, look);
            ListOf(owner).Add(state);
            Put(ByActor, actor, state);

            // ④ 五堆容器白送 + 首轮牌
            actor.ResetCombatState();
            PlayerCombatState? pcs = actor.PlayerCombatState;
            if (pcs is not null)
            {
                pcs.ResetEnergy();
                pcs.Phase = PlayerTurnPhase.Play;   // 照银狼 :878，让卡内读到"出牌阶段"
            }
            state.Refill();
            // ★★2026-11-29 第34轮 修复（用户：「还是不行只打出一张牌」）：**把影子登记进地图历史统计**。
            //   实测日志里代打失败有两类：
            //     ① `Player with ID ... not found in player stats for this run history!`
            //     ② `Object reference not set to an instance of an object.`
            //   根因（反编译核实）：
            //     `MapPointHistoryEntry.GetEntry(playerId)` 在 `PlayerStats` 里 FirstOrDefault，
            //     找不到就 **throw**（MapPointHistoryEntry.cs:52）。而 `PlayerStats` 只在构造时
            //     按 `playerCollection.Players` 登记（同文件 :38-45）——影子玩家被我们刻意**不加入**
            //     Players（为免掉 8 个补丁），所以统计里没有它 ⇒ 任何 `GetEntry(影子)` 都炸。
            //   修法：照本体自己的写法（RunState.cs:659 `CurrentMapPointHistoryEntry?.PlayerStats.Add`），
            //     给当前及历史每层地图记录补一条影子统计（幂等）。
            RegisterInMapHistory(owner, netId);
            GD.Print("[古人] 助战牌库就绪（影子玩家 " + netId + "，牌 " + TotalCards(state)
                + " 张，扮演 " + look.Id.Entry + "）");
            return state;
        }
        catch (Exception e)
        {
            GD.PrintErr("[古人] 助战牌库建立失败: " + e.Message);
            return null;
        }
    }

    private static int ExistCount { get; set; } = 1;

    /// <summary>
    /// 把影子玩家补进地图历史统计（本体只在构造 MapPointHistoryEntry 时按 Players 登记，
    /// 影子不在 Players 里 ⇒ 必须自己补）。幂等：已存在则跳过。
    /// 覆盖当前层 + 历史各层，避免进入下一层后旧记录查不到。
    /// </summary>
    private static void RegisterInMapHistory(Player owner, ulong netId)
    {
        try
        {
            var run = owner.RunState;
            if (run is null) return;
            int added = 0;
            foreach (var act in run.MapPointHistory)
            {
                if (act is null) continue;
                foreach (var point in act)
                {
                    if (point?.PlayerStats is null) continue;
                    if (point.PlayerStats.Any(p => p.PlayerId == netId)) continue;
                    point.PlayerStats.Add(new PlayerMapPointHistoryEntry { PlayerId = netId });
                    added++;
                }
            }
            if (added > 0) GD.Print("[古人] 已把影子登记进地图历史统计（新增 " + added + " 条）");
        }
        catch (Exception e) { GD.PrintErr("[古人] 影子登记统计失败: " + e.Message); }
    }

    private static int TotalCards(GuGurenShadow st)
    {
        try { return st.Actor.PlayerCombatState?.AllCards.Count() ?? 0; } catch { return -1; }
    }

    private static int IndexOfSummoner(Player owner)
    {
        try
        {
            IReadOnlyList<Player> list = owner.RunState.Players;
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], owner)) return i;
        }
        catch { }
        return 0;
    }

    // ─────────────────── 自有牌库 ───────────────────

    /// <summary>
    /// 助战牌库候选 = 扮演对象卡池里已解锁的普通/优秀/稀有卡，按 Id 去重排序
    /// （照银狼 PlaytestCompanion.cs:746-757）。扮演对象是怪物时没有卡池 ⇒ 退回主人的卡池。
    /// </summary>
    private List<CardModel> Candidates()
    {
        try
        {
            List<CharacterModel> poolOwners = new() { _look };
            CharacterModel? fallback = Summoner.Character;
            if (fallback is not null && !ReferenceEquals(fallback, _look)) poolOwners.Add(fallback);

            foreach (CharacterModel ch in poolOwners)
            {
                List<CardModel> list = ch.CardPool
                    .GetUnlockedCards(Summoner.UnlockState, CardMultiplayerConstraint.None)
                    .Where(c => c.Rarity >= CardRarity.Common && c.Rarity <= CardRarity.Rare)
                    .DistinctBy(c => c.Id)
                    .OrderBy(c => c.Id.ToString(), StringComparer.Ordinal)
                    .ToList();
                if (list.Count > 0) return list;
            }
        }
        catch (Exception e) { GD.PrintErr("[古人] 取助战卡池失败: " + e.Message); }
        return new List<CardModel>();
    }

    /// <summary>换回合：手牌与出牌堆回收弃牌堆、影子里的牌轮转洗回，再按配额抽新手牌。</summary>
    internal void RefreshTurn()
    {
        try
        {
            PlayerCombatState? pcs = Actor.PlayerCombatState;
            if (pcs is null) return;
            foreach (CardModel c in pcs.Hand.Cards.ToList()) Move(c, PileType.Discard);
            foreach (CardModel c in pcs.PlayPile.Cards.ToList()) Move(c, PileType.Discard);
            foreach (CardModel c in pcs.ExhaustPile.Cards.ToList()) Move(c, PileType.Draw);
            pcs.IncrementTurnNumber();      // public（PlayerCombatState.cs:171）
            PlayedThisTurn = 0;
            // ★★2026-12-16 第194轮（用户：「前有古人召唤的单位点他没有出牌」）：
            //   原来这里传 Quota（=1）⇒ 每回合手牌只有 1 张。而 CanStep 第 456 行要求
            //   「手牌非空」才放行 ⇒ 打完那 1 张后闸门永久关死，PlayOneAsync 里
            //   「手牌空就 Refill」的分支排在闸门之后，永远进不去。
            //   改为按影子牌库总量补满：一轮能连打到的张数 = 影子手里的牌，
            //   上限仍由 TurnPlayLimit(99) 兜住异常调用。Quota/MaxQuota 字段保留不删。
            DrawUpTo(PileSize);
        }
        catch (Exception e) { GD.PrintErr("[古人] 回合换手牌失败: " + e.Message); }
    }

    /// <summary>影子里的牌不够就补满（照银狼"打完再补"）。</summary>
    internal void Refill()
    {
        try
        {
            ICombatState? cs = Summoner.Creature?.CombatState;
            if (cs is null) return;
            List<CardModel> cands = Candidates();
            if (cands.Count == 0) return;

            PlayerCombatState? pcs = Actor.PlayerCombatState;
            if (pcs is null) return;
            int have = pcs.AllCards.Count();
            Rng rng = Summoner.RunState.Rng.CombatCardGeneration;
            int guard = 0;
            while (have < PileSize && guard++ < 40)
            {
                CardModel? proto = rng.NextItem(cands);
                if (proto is null) break;
                // CreateCard 把卡登记进本场战斗并把 Owner 设为影子玩家（CombatState.cs:183-210），
                // 于是 CardModel.Pile 这个计算属性（CardModel.cs:417）只会在影子的堆里找到它
                // ⇒ 不会和玩家的堆串台，也不需要银狼那套入堆改道补丁。
                Move(cs.CreateCard(proto, Actor), PileType.Draw);
                have++;
            }
            // ★第194轮：同 RefreshTurn，补完牌必须把**手牌**填满，
            //   原来传 Quota=1 ⇒ 补完手牌还是 1 张，闸门照样关。
            DrawUpTo(PileSize);
        }
        catch (Exception e) { GD.PrintErr("[古人] 助战补牌失败: " + e.Message); }
    }

    private void DrawUpTo(int count)
    {
        PlayerCombatState? pcs = Actor.PlayerCombatState;
        if (pcs is null) return;
        int guard = 0;
        while (pcs.Hand.Cards.Count < count && pcs.DrawPile.Cards.Count > 0 && guard++ < 20)
            Move(pcs.DrawPile.Cards[pcs.DrawPile.Cards.Count - 1], PileType.Hand);

        if (pcs.Hand.Cards.Count == 0 && pcs.DrawPile.Cards.Count == 0 && pcs.DiscardPile.Cards.Count > 0)
        {
            // 弃牌堆洗回抽牌堆（影子里自己洗，不走本体洗牌管线，也就不需要抽牌改道补丁）
            List<CardModel> arr = pcs.DiscardPile.Cards.ToList();
            foreach (CardModel c in arr) c.RemoveFromCurrentPile(true);
            Rng rng = Summoner.RunState.Rng.Shuffle;
            for (int i = arr.Count - 1; i > 0; i--)
            {
                int j = rng.NextInt(i + 1);
                (arr[i], arr[j]) = (arr[j], arr[i]);
            }
            foreach (CardModel c in arr) pcs.DrawPile.AddInternal(c, -1, true);
            guard = 0;
            while (pcs.Hand.Cards.Count < count && pcs.DrawPile.Cards.Count > 0 && guard++ < 20)
                Move(pcs.DrawPile.Cards[pcs.DrawPile.Cards.Count - 1], PileType.Hand);
        }
    }

    /// <summary>
    /// 静默搬堆（silent=true 不播动画、不触发堆事件）。刻意绕开 CardPileCmd 的抽牌/入堆可视化
    /// ——影子的牌没有桌面容器。
    /// </summary>
    private void Move(CardModel card, PileType to)
    {
        PlayerCombatState? pcs = Actor.PlayerCombatState;
        if (pcs is null) return;
        CardPile dst = to switch
        {
            PileType.Hand => pcs.Hand,
            PileType.Draw => pcs.DrawPile,
            PileType.Discard => pcs.DiscardPile,
            PileType.Exhaust => pcs.ExhaustPile,
            PileType.Play => pcs.PlayPile,
            _ => pcs.DiscardPile,
        };
        card.RemoveFromCurrentPile(true);
        dst.AddInternal(card, -1, true);
    }

    // ─────────────────── 闸门 + 点击驱动 ───────────────────

    /// <summary>
    /// 现在能不能再代打一张（照银狼 PlaytestCompanion.cs:986-1001 的闸门清单，逐条对到本体真属性）。
    /// </summary>
    internal bool CanStep()
    {
        try
        {
            if (Busy || Pending) return false;
            if (Body is not { IsAlive: true }) return false;
            if (Summoner.Creature is not { IsAlive: true }) return false;
            CombatManager cm = CombatManager.Instance;
            if (cm is null || !cm.IsInProgress || cm.IsOverOrEnding) return false;
            if (cm.IsEnemyTurnStarted) return false;
            if (cm.IsPlayerReadyToEndTurn(Summoner)) return false;
            PlayerCombatState? hostPcs = Summoner.PlayerCombatState;
            if (hostPcs is null || hostPcs.Phase != PlayerTurnPhase.Play) return false;
            if ((Actor.PlayerCombatState?.Hand.Cards.Count ?? 0) == 0) return false;
            // ★★2026-11-29 第34轮（用户：「还是只打一张牌」+「他的助战角色是能打出牌库里的所有牌」）：
            //   原实现 `if (PlayedThisTurn >= Math.Clamp(Quota, 1, MaxQuota)) return false;`
            //   Quota 初始只有 1，每次重复召唤才 +1（上限 5）⇒ 每回合基本只能打 1 张。
            //   用户要的是"能连续把影子牌库里的牌都打出来"，故改为**只看是否还有手牌/牌库**，
            //   不再受 Quota 限制。保留 Quota/MaxQuota 字段无害（召唤次数提升仍在用）。
            if (PlayedThisTurn >= TurnPlayLimit) return false;
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[古人] 出牌闸门异常: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// 请求代打一张。走本体动作队列而非直接 await：ActionType=CombatPlayPhaseOnly ⇒
    /// 敌方回合点也不会插队，引擎自动推迟到出牌阶段（ActionQueueSynchronizer.cs:161-168 白送）。
    /// </summary>
    internal void RequestPlay()
    {
        try
        {
            if (Pending || !CanStep()) return;
            var sync = RunManager.Instance?.ActionQueueSynchronizer;
            if (sync is null) return;
            Pending = true;
            sync.RequestEnqueue(new GuGurenPlayAction(this));
        }
        catch (Exception e)
        {
            Pending = false;
            GD.PrintErr("[古人] 代加入队失败: " + e.Message);
        }
    }

    /// <summary>
    /// ★2026-12-22 第202轮（用户：「前有古人召唤的单位他没有出牌，你看我们研究的成果
    ///   银狼模组助战打牌是怎么实现的」）：
    /// 自动代打的**出牌入口仍是 RequestPlay**（与点击完全同一条路径、同一套 CanStep 闸门），
    /// 这样敌回合、非 Play 阶段、战斗已结束等情况照样被拦，不会乱出牌。
    /// 本方法只负责"这一回合还该不该再替它打一张"。
    /// </summary>
    internal bool CanAutoStep()
    {
        try
        {
            if (PlayedThisTurn >= AutoQuotaPerTurn) return false;
            return CanStep();
        }
        catch { return false; }
    }

    /// <summary>
    /// 换回合时顺带把"自动代打配额"重置为本回合可打的张数。
    /// ★2026-12-22 第202轮：取影子牌库总量 PileSize —— **不是新发明的数值**，
    ///   银狼的口径就是把助战塞进回合参与者、让它跑完自己那一轮手牌
    ///   （见 sts2mod/reference/silverwolf/分析/companion-03-回合接线与改道.md），
    ///   我方影子手牌总量本来就是 PileSize ⇒ 自动代打张数 = 手牌总量，天然有上界
    ///   （比 TurnPlayLimit=99 更贴合"打光这一轮"，也不会一帧打空几千张）。
    /// </summary>
    private const int AutoQuotaPerTurn = PileSize;

    /// <summary>影子本回合手牌张数（只用于日志）。</summary>
    internal int HandCount
    {
        get
        {
            try { return Actor.PlayerCombatState?.Hand.Cards.Count ?? 0; }
            catch { return 0; }
        }
    }

    /// <summary>队列执行到这里 = 真正打出这一张。</summary>
    internal async Task PlayOneAsync()
    {
        Pending = false;
        if (!CanStep()) return;
        Busy = true;
        try
        {
            PlayerCombatState? pcs = Actor.PlayerCombatState;
            CardModel? card = pcs?.Hand.Cards.FirstOrDefault();
            if (card is null) { Refill(); card = Actor.PlayerCombatState?.Hand.Cards.FirstOrDefault(); }
            if (card is null) return;

            PlayedThisTurn++;
            Creature? target = PickTarget(card);
            // 手牌→出牌堆的搬堆由 OnPlayWrapper 内部那次 Add(this, Play, skipVisuals:true) 完成，
            // 和玩家手动出牌完全同一条路径（真动画管线关掉、真 OnPlay、真结算、真按结算堆归档）。
            await CardCmd.AutoPlay(new BlockingPlayerChoiceContext(), card, target,
                AutoPlayType.Default, skipXCapture: false, skipCardPileVisuals: true);
            GD.Print("[古人] 代打「" + card.Id.Entry + "」" + (target is null ? "（无目标）" : "（有目标）"));
        }
        catch (Exception e)
        {
            GD.PrintErr("[古人] 代打失败: " + e.Message);
        }
        finally
        {
            Busy = false;
            Pending = false;
        }
    }

    /// <summary>
    /// 目标自己算：AutoPlay 对 AnyEnemy 在 target==null 时会**随机**选敌（CardCmd.cs:73-84），
    /// 随机可能对主人不利 ⇒ 固定挑血最少的敌人（照银狼 MoveTargets 的思路）。
    /// </summary>
    private Creature? PickTarget(CardModel card)
    {
        try
        {
            IReadOnlyList<Creature>? foes = Summoner.Creature?.CombatState?.HittableEnemies;
            if (foes is null || foes.Count == 0) return null;
            return foes.OrderBy(c => c.CurrentHp).First();
        }
        catch { return null; }
    }

    /// <summary>只移除指定这一个影子（多古人时不能整批清）。</summary>
    internal static void RemoveOne(GuGurenShadow st)
    {
        try
        {
            if (st is null) return;
            try { st.Actor.DeactivateHooks(); } catch { }
            try { ByActor.Remove(st.Actor); } catch { }
            try { ListOf(st.Summoner).Remove(st); } catch { }
        }
        catch (Exception e) { GD.PrintErr("[古人] 单个助战清理失败: " + e.Message); }
    }

    /// <summary>战斗结束清理（影子只活在内存里，不做存档）。★第34轮改为清理全部影子。</summary>
    internal static void ClearFor(Player owner)
    {
        try
        {
            var list = AllOf(owner);
            foreach (var st in list)
            {
                try { st.Actor.DeactivateHooks(); } catch { }
                try { ByActor.Remove(st.Actor); } catch { }
            }
            try { ListOf(owner).Clear(); } catch { }
        }
        catch (Exception e) { GD.PrintErr("[古人] 助战状态清理失败: " + e.Message); }
    }
}

/// <summary>
/// 代打出牌动作：必须走本体动作队列，才能在正确时序、正确阶段结算。
///
/// ★★2026-11-29 第33轮 修复（用户：「前有古人点助战角色身体，牌飘在空中打不出去」）：
///   旧实现 `ToNetAction() => throw new NotSupportedException(...)`。
///   但本体 `ActionQueueSynchronizer.RequestEnqueue` 会**先把动作写成回放记录**
///   （`CombatReplayWriter.RecordGameAction` → `ToNetAction()`），
///   所以一抛就整条入队失败，日志是：
///     `Exception encountered in ActionEnqueued for action GuGurenPlayAction:
///      System.NotSupportedException: 古人的代打只在单人模式同步。`
///   随后 `RequestPlay` 的 catch 又把 `Pending` 复位，表现就是"点了没反应、牌飘在空中打不出去"。
///
///   参考做法（银狼 `PlaytestCompanionAction.ToNetAction`，反编译核实）：
///   它**不抛异常**，而是返回一个合法的 `NetConsoleCmdGameAction` 结构
///   （`cmd` + `inCombat` 两个字段，走序列化通道）。
///   我们照同样思路：返回一个**占位但可序列化**的 NetAction。单人模式下这个 NetAction
///   永远不会被真正下发执行（没有远端），所以内容只要合法、不崩即可。
/// </summary>
internal sealed class GuGurenPlayAction : GameAction
{
    private readonly GuGurenShadow _state;
    public GuGurenPlayAction(GuGurenShadow state) { _state = state; }

    public override ulong OwnerId => _state?.Summoner?.NetId ?? 0UL;

    /// <summary>CombatPlayPhaseOnly：非出牌阶段的请求会被自动推迟（GameActionType 枚举注释）。</summary>
    public override GameActionType ActionType => GameActionType.CombatPlayPhaseOnly;

    protected override Task ExecuteAction() => _state.PlayOneAsync();

    /// <summary>
    /// 返回一个合法可序列化的 NetAction（**不能抛异常**，见上方说明）。
    /// 单人模式下不会被下发执行，仅用于满足回放记录/入队校验。
    /// </summary>
    public override INetAction ToNetAction()
    {
        // 照银狼 PlaytestCompanionAction 的做法用 NetConsoleCmdGameAction：
        // 它只有 cmd / inCombat 两个字段，构造零依赖、序列化安全。
        var net = new MegaCrit.Sts2.Core.DevConsole.NetConsoleCmdGameAction
        {
            cmd = "guren:play",   // 占位命令名，单人模式不会被真正解析执行
            inCombat = true,
        };
        return net;
    }
}

/// <summary>
/// 影子玩家的自动选牌器。影子玩家不在 RunState.Players ⇒
/// CardSelectorStack.GetSelectorStackForPlayer 取槽位必为 -1 ⇒ 原方法必抛
/// InvalidOperationException（CardSelectorStack.cs:242-249）⇒ 助战打出任何需要选牌的牌就崩。
/// 本体注释明确：设了 selector 就绕过选牌 UI（CardSelectorStack.cs:155-171）。
/// </summary>
internal sealed class GuGurenAutoSelector : ICardSelector
{
    internal static readonly GuGurenAutoSelector Shared = new();

    public Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
    {
        List<CardModel> list = options?.ToList() ?? new List<CardModel>();
        if (list.Count == 0) return Task.FromResult<IEnumerable<CardModel>>(Array.Empty<CardModel>());
        int take = Math.Min(Math.Max(minSelect, 0) == 0 ? 1 : minSelect, list.Count);
        if (maxSelect > 0) take = Math.Min(take, maxSelect);
        return Task.FromResult<IEnumerable<CardModel>>(list.Take(Math.Max(take, 1)).ToList());
    }

    /// <summary>战斗中几乎走不到（那是奖励选牌），兜底取第一张，绝不抛。</summary>
    public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options,
        IReadOnlyList<CardRewardAlternative> alternatives)
    {
        CardModel? first = null;
        try { if (options is { Count: > 0 }) first = options[0].Card; } catch { }
        return new CardRewardSelection { card = first, alternative = null };
    }
}

/// <summary>
/// 贴在宠物壳身上的点击视图：点一下代打一张；长按 0.3s 起每 0.08s 连发（照银狼 HoldRepeat）。
/// 输入双通道（银狼 PlaytestCompanionUi.cs:344-349 + :646-722 同款）：
///   ① Hitbox.GuiInput（Hitbox 是 Control，NCreature.cs:90）主通道
///   ② _Input 自算命中矩形 兜底通道（Hitbox 的 mouse_filter 被别的逻辑改掉时仍点得到）
/// 命中后必须 AcceptEvent + SetInputAsHandled，否则会连带触发卡牌/目标选择。
/// </summary>
public sealed partial class GuGurenClickView : Node
{
    private GuGurenShadow? _state;
    private Control? _hitbox;
    private double _age;
    private double _sinceRequest;
    /// <summary>★第202轮：自动连打的节拍计时（秒）。</summary>
    private double _autoAccum;
    private bool _leftDown;
    private int _turn = -1;

    /// <summary>
    /// ★2026-12-22 第202轮（用户：「前有古人召唤的单位他没有出牌」）：
    /// 原来 Attach 在 SpawnAsync 里紧跟 AddPet **同一帧**调用，而 AddPet 当刻 NCreature
    /// 节点常常还没进场景树 ⇒ Attach 取不到节点直接 return，且**一条日志都不打**
    /// ⇒ 表现为"召出来了但点没反应、也不自动出牌"，日志里查不到任何异常。
    /// 同文件 PlaceSoonAsync 早就知道要"等两帧再摆"（GuGurenGuard.cs:234-245），
    /// 这里照同一手法：延迟重试，最多 8 次，每次间隔 0.05~0.1s，成功与失败都打日志。
    /// </summary>
    internal static async Task AttachSoonAsync(GuGurenShadow state, Creature body)
    {
        for (int i = 1; i <= 8; i++)
        {
            try { await Cmd.CustomScaledWait(0.05f, 0.1f); }
            catch (Exception e) { GD.PrintErr("[古人] 点击视图延迟等待失败: " + e.Message); return; }

            NCreature? node = null;
            try { node = NCombatRoom.Instance?.GetCreatureNode(body); } catch { }
            if (node is null) continue;

            Attach(state, body);
            GD.Print("[古人] 点击视图已挂载（第 " + i + " 次尝试，影子手牌 " + state.HandCount + " 张）");
            return;
        }
        GD.PrintErr("[古人] 点击视图挂载失败：8 次仍取不到 NCreature 节点（该只古人不会自动出牌，也不会响应点击）");
    }

    /// <summary>把点击视图挂到宠物壳的 NCreature 上（单位消失时随父节点释放）。</summary>
    internal static void Attach(GuGurenShadow state, Creature body)
    {
        try
        {
            NCreature? node = NCombatRoom.Instance?.GetCreatureNode(body);
            if (node is null) return;                       // 非战斗期没有表现节点，正常
            foreach (Node child in node.GetChildren())
                if (child is GuGurenClickView old) { old.QueueFree(); break; }

            var view = new GuGurenClickView();
            view.Init(state, node.Hitbox);
            node.AddChild(view);
            TryMakeInteractable(node);
        }
        catch (Exception e) { GD.PrintErr("[古人] 点击视图挂载失败: " + e.Message); }
    }

    private void Init(GuGurenShadow state, Control? hitbox)
    {
        _state = state;
        _hitbox = hitbox;
    }

    /// <summary>
    /// 本体没有银狼用的 ToggleIsInteractable（那是 BaseLib 扩展），只有 SetIsInteractable(bool,bool)
    /// （NCreature.cs:615）。为不引入 BaseLib，用反射按名调用，取不到就跳过（不影响出牌逻辑）。
    /// </summary>
    private static void TryMakeInteractable(NCreature node)
    {
        try
        {
            MethodInfo? m = AccessTools.Method(node.GetType(), "SetIsInteractable");
            m?.Invoke(node, new object[] { true, false });
        }
        catch { /* 点不到再查，不为这个打断召唤链 */ }
    }

    public override void _Ready()
    {
        SetProcess(true);
        try
        {
            if (_hitbox is not null && GodotObject.IsInstanceValid(_hitbox)) _hitbox.GuiInput += OnBodyInput;
        }
        catch (Exception e) { GD.PrintErr("[古人] 点击事件订阅失败: " + e.Message); }
    }

    /// <summary>
    /// 战斗结束/换房间时父节点 NCreature 被释放 ⇒ 这里必然被调到。
    /// 影子玩家只活在内存里（不进 RunState.Players、不做存档），不清就会被下一场战斗的
    /// Of(owner) 取到过期对象，所以清理挂在这里，比去订阅 CombatManager 事件更可靠。
    /// </summary>
    public override void _ExitTree()
    {
        GuGurenShadow? st = _state;
        _state = null;
        _hitbox = null;
        _leftDown = false;
        // ★2026-11-29 第34轮：支持多个古人后，**只能移除自己**，不能 ClearFor(全部)。
        //   旧写法在一个古人退场时会把同主人其它古人一起清掉（多影子必备修正）。
        if (st is not null) GuGurenShadow.RemoveOne(st);
    }

    public override void _Process(double delta)
    {
        GuGurenShadow? st = _state;
        Control? hb = _hitbox;
        bool hbOk = hb is not null && GodotObject.IsInstanceValid(hb);
        // ★第202轮修正：原写法「Hitbox 取不到就 SetProcess(false)」会把**自动连打**一起永久掐断
        // ——自动连打不需要 Hitbox，只依赖影子状态还在场。故这里只在
        // 「状态没了」或「Hitbox 没了且身体也确实不在场」时才停进程。
        if (st is null || (!hbOk && st.Body is not { IsAlive: true })) { SetProcess(false); return; }

        int turn = TurnOf(st);
        if (turn != _turn) { _turn = turn; _age = 0; _sinceRequest = 0; _autoAccum = 0; st.RefreshTurn(); }

        // ═══════════════════════════════════════════════════════════════════
        // ★★2026-12-22 第202轮（用户：「前有古人召唤的单位他没有出牌，你看我们研究的
        //   成果银狼模组助战打牌是怎么实现的」）—— 自动连打驱动。
        //
        // 银狼的助战能"自己把这一轮手牌打完"，靠的是回合接线（把影子塞进本体回合参与者，
        // 见 sts2mod/reference/silverwolf/分析/companion-03-回合接线与改道.md）。
        // 我方影子刻意降级成"纯牌的归属容器"，不塞回合参与者 ⇒ 拿不到那条接线，
        // 于是改用**本视图已有的每帧循环**做等价驱动：每帧问一次"还能不能替它打一张"，
        // 能就 RequestPlay，打完 finally 清 Busy/Pending，下一帧自然接上下一张。
        //
        // 为什么不新建 Harmony 补丁：现有 GuGurenGuardTurnPatch 已挂在
        // Hook.AfterPlayerTurnStart，同方法再挂 Prefix 会冲突；而挂在 Postfix 里也不行 ——
        // 那一刻宿主 Phase 往往还不是 Play，CanStep 必假，牌一张也发不出去。
        // 每帧驱动天然等到 Play 阶段成立才开始发牌，且**出牌入口仍是 RequestPlay**，
        // 与点击完全同一条路径、同一套闸门（敌回合 / 非 Play 阶段 / 战斗已结束一律拦住）。
        //
        // 节奏：0.12s 一张（不是新数值口径，沿用本文件长按连发的 0.08s 量级并略放宽，
        //       让牌一张张飞出去而不是一帧全打完）；上界 = AutoQuotaPerTurn（影子手牌总量）。
        // ═══════════════════════════════════════════════════════════════════
        _autoAccum += delta;
        if (_autoAccum >= 0.12)
        {
            _autoAccum = 0;
            if (st.CanAutoStep()) st.RequestPlay();
        }

        if (!_leftDown || !hbOk) { _age = 0; _sinceRequest = 0; return; }
        _age += delta;
        _sinceRequest += delta;
        if (_age < 0.3 || _sinceRequest < 0.08 || st.Busy) return;
        if (!HitboxContains(hb, GetViewport().GetMousePosition())) return;
        if (!st.CanStep()) { _leftDown = false; return; }
        _sinceRequest = 0;
        st.RequestPlay();
    }

    /// <summary>兜底通道：整屏输入自己算命中（用全局坐标换算到 Hitbox 局部）。</summary>
    public override void _Input(InputEvent @event)
    {
        GuGurenShadow? st = _state;
        Control? hb = _hitbox;
        if (st is null || hb is null || !GodotObject.IsInstanceValid(hb)) return;
        // ⚠ ButtonIndex / Pressed 在 InputEventMouseButton 上，InputEventMouse 只有位置。
        if (@event is not InputEventMouseButton mb) return;
        if (mb.ButtonIndex != MouseButton.Left) return;
        if (!HitboxContains(hb, mb.GlobalPosition)) return;

        if (mb.Pressed)
        {
            _leftDown = true; _age = 0; _sinceRequest = 0;
            st.RequestPlay();
            hb.AcceptEvent();
            GetViewport().SetInputAsHandled();
        }
        else
        {
            _leftDown = false;
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>主通道：Hitbox 自己的 GuiInput，坐标已是局部坐标。</summary>
    private void OnBodyInput(InputEvent @event)
    {
        GuGurenShadow? st = _state;
        Control? hb = _hitbox;
        if (st is null || hb is null) return;
        if (@event is not InputEventMouseButton mb) return;

        if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
        {
            st.RefreshTurn();            // 右键 = 换一轮手牌（银狼 Ui.cs:514 RequestSkip 的位置）
            hb.AcceptEvent();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (mb.ButtonIndex != MouseButton.Left) return;
        if (!new Rect2(Vector2.Zero, hb.Size).HasPoint(mb.Position)) return;

        if (mb.Pressed)
        {
            _leftDown = true; _age = 0; _sinceRequest = 0;
            st.RequestPlay();
            hb.AcceptEvent();
            GetViewport().SetInputAsHandled();
        }
        else
        {
            _leftDown = false;
        }
    }

    /// <summary>Hitbox 局部坐标命中判定（照银狼 Ui.cs:528-546）。</summary>
    private static bool HitboxContains(Control hb, Vector2 globalPoint)
    {
        try
        {
            Vector2 local = hb.GetGlobalTransformWithCanvas().AffineInverse() * globalPoint;
            return new Rect2(Vector2.Zero, hb.Size).HasPoint(local);
        }
        catch { return false; }
    }

    private static int TurnOf(GuGurenShadow st)
    {
        try { return st.Summoner.PlayerCombatState?.TurnNumber ?? 0; } catch { return 0; }
    }
}
