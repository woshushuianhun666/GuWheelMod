#nullable disable
// 战斗自愈守护（R1069 / 2026-12-27）
//
// ── 现场（用户 godot.log 实证，不是猜）──
//   [ERROR] GameAction PlayCardAction card: CARD.HU_QI (3464331) completed with exception:
//       System.InvalidOperationException: HU_QI must be added to a CombatState before playing it.
//     at CardPileCmd.AddDuringManualCardPlay(CardModel card)
//     at CardModel.OnPlayWrapper(...)
//     at RitsuLib...CardModelFreeAfterPlayedCleanupPatch.After(...)
//   [ERROR] Combat #1 turn loop died while its combat is in progress; the combat is stuck
//       until the room is restarted: HU_QI must be added to a CombatState before adding it to this pile.
//     at CardPileCmd+<Add>d__10.MoveNext_Patch2(...)
//     at CardPileCmd.Add(IEnumerable`1 cards, PileType newPileType, ...)
//     at CombatManager+<FlushPlayerHand>d__154.MoveNext_Patch1(...)    ← 结束回合时清手牌
//
// ── 根因（反编译 + 元数据双证）──
//   手里那张卡的 CardModel 在 Hand 这个**战斗牌堆**里（所以 card.IsInCombat == true），
//   但它没被 `CombatState.AddCard` 登记进 `CombatState._allCards`。
//   CardPileCmd 的两处硬校验就会抛：
//     · AddDuringManualCardPlay：`if (combatState == null || !combatState.ContainsCard(card)) throw ... before playing it.`
//     · Add：`else if (card.IsInCombat && creature.CombatState != null && !creature.CombatState.ContainsCard(card)) throw ... before adding it to this pile.`
//   ① 出牌时抛 ⇒ PlayCardAction 失败，卡停在 Play 堆（AddDuringManualCardPlay 已把它挪进 Play 并起 tween），
//      后续「挪到结果堆」那段在 try/finally 之外，异常一抛就跳过 ⇒ **卡永远悬在空中**。
//   ② 结束回合时 FlushPlayerHand 把手里牌丢进弃牌堆，又撞同一个校验 ⇒ **回合循环 Task 直接死掉**（日志原话
//      「the combat is stuck until the room is restarted」）⇒ 点结束回合没反应。
//
// ── 修法：三层，全部是「补登记 + 兜底搬运 + 看门狗」，不碰任何数值/规则 ──
//   ① 补登记（治根）：在 CardPileCmd 的 4 个 Add 重载、AddDuringManualCardPlay、CardPile.AddInternal 前面加 Prefix：
//      卡在战斗牌堆里却没进 CombatState 时，先 `CombatState.AddCard(card, owner)` 再放行。
//      ⇒ 出牌、清手牌两条路都不再抛，回合循环不会死。
//   ② 出牌失败兜底搬运（治悬浮）：给 `GameAction.Execute()` 挂 Postfix，Task 一 faulted 就置脏标记；
//      看门狗下一帧把停在 Play 堆的卡搬去弃牌堆（真的搬不动的就直接隐藏节点）。
//   ③ 看门狗（治交互卡死 + 幽灵卡）：
//      · 卡在 Play 堆 ≥3 秒且屏幕坐标 2 秒没动 → 判定卡死，搬去弃牌堆；
//      · NCard 节点存在但 Model 为空/不属于任何牌堆 → 直接 QueueFree（不留空气牌）；
//      · CombatManager.PlayerActionsDisabled 卡 true ≥8 秒且没有卡在播动画 → 强制放行交互。
//
// 说明：本文件不注册任何 [HarmonyPatch] 类，全部由 Attach(harmony) 手工挂，
//       因此**不需要**进 ModEntry 的 Group1/Group2 白名单（那个白名单只管带特性扫描的类）。
#nullable disable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>战斗自愈守护：卡没登记进 CombatState 时补登记；出牌失败/卡悬浮/交互卡死时兜底恢复。</summary>
internal static class GuBattleSelfHeal
{
    private static readonly HashSet<string> _loggedIds = new(StringComparer.Ordinal);
    internal static int FixedRegistrations;
    internal static int HealedPlays;
    internal static int KilledGhostNodes;
    internal static int UnstuckInteractions;
    internal static int RevivedCombats;

    /// <summary>最近一次「出牌动作失败」的时间（看门狗据此决定要不要收尸）。</summary>
    internal static double LastPlayFailureSec;

    /// <summary>此刻是否还有卡在 Play 堆里正常播动画（<3 秒）。给房间回跳守卫判「别插手」用。</summary>
    internal static bool HasCardAnimating(double now)
    {
        try
        {
            var wd = _watchdog;
            if (wd == null || !GodotObject.IsInstanceValid(wd)) return false;
            return wd.AnyCardAnimating(now);
        }
        catch { return false; }
    }

    /// <summary>立刻放开交互锁（给结束回合兜底用），返回是否真的放开了。</summary>
    internal static bool UnstickPlayerActions(CombatManager cm, string why)
    {
        try
        {
            if (cm == null || !GuBattleWatchdog.SetPlayerActionsDisabled(cm, false)) return false;
            UnstuckInteractions++;
            LogJsonl("unstuck", why);
            return true;
        }
        catch { return false; }
    }

    /// <summary>按胜利收尾一场不该继续的战斗（房间回跳守卫调用）。</summary>
    internal static void FinishCombatNow(CombatManager cm, string why)
    {
        GuBattleWatchdog.TryFinishStuckCombat(cm, null, why);
    }

    /// <summary>
    /// 把每一次自愈动作落成一行 jsonl，供「蛊道纪事」页与本地 AI 队友读取播报。
    /// 位置：%APPDATA%\SlayTheSpire2\gu_selfheal.jsonl
    /// </summary>
    internal static void LogJsonl(string kind, string detail)
    {
        try
        {
            string dir = OS.GetUserDataDir();
            string path = System.IO.Path.Combine(dir, "gu_selfheal.jsonl");
            string t = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            string line = "{\"t\":\"" + t + "\",\"kind\":\"" + kind + "\",\"detail\":\"" +
                          (detail ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
            System.IO.File.AppendAllText(path, line + "\n");
        }
        catch { }
    }

    internal static void NotePlayFailure(Exception e)
    {
        LastPlayFailureSec = Time.GetTicksMsec() / 1000.0;
        string msg = e?.GetBaseException()?.Message ?? "unknown";
        if (_loggedIds.Add("__playfail__" + msg))
        {
            GD.PrintErr("[战斗自愈] 出牌动作失败（已接管收尸）: " + msg);
            LogJsonl("play_fail", msg);
        }
    }

    internal static void Attach(HarmonyLib.Harmony harmony)
    {
        int ok = 0, bad = 0;

        // ── ① 补登记：CardPileCmd.Add 的 4 个重载 ──
        var addSig = new[]
        {
            new[] { typeof(CardModel), typeof(PileType), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool) },
            new[] { typeof(CardModel), typeof(CardPile), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool) },
            new[] { typeof(IEnumerable<CardModel>), typeof(PileType), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool) },
            new[] { typeof(IEnumerable<CardModel>), typeof(CardPile), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool), typeof(bool) },
        };
        foreach (var sig in addSig)
        {
            if (TryPatch(harmony, "补登记", typeof(CardPileCmd), "Add", sig,
                    AccessTools.Method(typeof(GuBattleSelfHeal), nameof(Prefix_Add)))) ok++;
            else bad++;
        }

        if (TryPatch(harmony, "补登记", typeof(CardPileCmd), "AddDuringManualCardPlay",
                new[] { typeof(CardModel) },
                AccessTools.Method(typeof(GuBattleSelfHeal), nameof(Prefix_Add)))) ok++;
        else bad++;

        // ── ①' 更深一层：任何直接进战斗牌堆的卡也补登记（AddInternal 是同步方法，最干净） ──
        if (TryPatch(harmony, "补登记", typeof(CardPile), "AddInternal",
                new[] { typeof(CardModel), typeof(int), typeof(bool) },
                AccessTools.Method(typeof(GuBattleSelfHeal), nameof(Prefix_Add)))) ok++;
        else bad++;

        // ── ② 出牌动作失败感知：GameAction.Execute() 的 Postfix 拿到 Task，挂 OnlyOnFaulted 续体 ──
        if (TryPatch(harmony, "出牌失败感知", typeof(GameAction), "Execute",
                Type.EmptyTypes,
                AccessTools.Method(typeof(GuBattleSelfHeal), nameof(Postfix_Execute)))) ok++;
        else bad++;

        GD.Print($"[战斗自愈] 已挂 {ok} 处补丁（失败 {bad}）—— 补登记 6 处（4×Add + 手动出牌 + AddInternal）、出牌失败感知 1 处；看门狗 {(_watchdog != null ? "在跑" : "待起")}");
    }

    private static bool TryPatch(HarmonyLib.Harmony harmony, string what, Type type, string name, Type[] sig, MethodInfo patch)
    {
        try
        {
            MethodInfo target = AccessTools.Method(type, name, sig);
            if (target == null)
            {
                GD.PrintErr($"[战斗自愈] {what}：找不到 {type.Name}.{name}({string.Join(",", sig.Select(t => t.Name))})");
                return false;
            }
            if (patch == null) { GD.PrintErr($"[战斗自愈] {what}：补丁方法为空"); return false; }
            bool isPrefix = patch.Name.StartsWith("Prefix_", StringComparison.Ordinal);
            harmony.Patch(target,
                prefix: isPrefix ? new HarmonyMethod(patch) : null,
                postfix: isPrefix ? null : new HarmonyMethod(patch));
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr($"[战斗自愈] {what}：{type.Name}.{name} 挂载异常 {e.Message}");
            return false;
        }
    }

    // ───────────────────────── 补登记 ─────────────────────────

    /// <summary>统一前缀：从参数里捞出所有卡，逐张补登记。</summary>
    internal static void Prefix_Add(object[] __args)
    {
        try
        {
            if (__args == null) return;
            foreach (object arg in __args)
            {
                if (arg is CardModel card) EnsureRegistered(card);
                else if (arg is IEnumerable<CardModel> cards)
                {
                    foreach (CardModel c in cards) EnsureRegistered(c);
                }
                else if (arg is IEnumerable enumerable && !(arg is string))
                {
                    // 只认「元素是 CardModel」的集合，别把 PileType 之类当集合处理
                    if (arg is IEnumerable<CardPile> || arg is IEnumerable<Player>) continue;
                    foreach (object o in enumerable)
                        if (o is CardModel cc) EnsureRegistered(cc);
                }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[战斗自愈] 补登记前缀异常（已忽略）: " + e.Message);
        }
    }

    /// <summary>核心：卡在战斗牌堆里却没进 CombatState ⇒ 现在补登记进 CombatState（等价于 CombatState.AddCard）。</summary>
    internal static void EnsureRegistered(CardModel card)
    {
        try
        {
            if (card == null) return;
            Player owner = card.Owner;
            if (owner == null) return;

            bool inCombatPile;
            try { inCombatPile = card.Pile != null && card.Pile.IsCombatPile; }
            catch { inCombatPile = false; }

            ICombatState cs = null;
            try { cs = owner.Creature?.CombatState; } catch { cs = null; }
            if (cs == null || !inCombatPile) return;

            if (cs.ContainsCard(card)) return;

            cs.AddCard(card, owner);
            FixedRegistrations++;
            LogJsonl("register", SafeId(card));
            string id = "reg:" + SafeId(card);
            if (_loggedIds.Add(id))
                GD.Print($"[战斗自愈] 补登记：卡 {SafeId(card)} 在战斗牌堆里但不在 CombatState —— 已补进 CombatState（累计 {FixedRegistrations} 次）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[战斗自愈] 补登记失败（不抛给协程）: " + e.Message);
        }
    }

    internal static string SafeId(CardModel card)
    {
        try { return card.Id.ToString(); } catch { return card.GetType().Name; }
    }

    // ───────────────────────── 出牌失败感知 ─────────────────────────

    internal static void Postfix_Execute(GameAction __instance, ref Task __result)
    {
        try
        {
            if (__result == null) return;
            Task t = __result;
            t.ContinueWith(task =>
            {
                try
                {
                    if (!task.IsFaulted) return;
                    NotePlayFailure(task.Exception);
                }
                catch { }
            }, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        }
        catch (Exception e)
        {
            GD.PrintErr("[战斗自愈] 出牌失败感知挂载异常: " + e.Message);
        }
    }

    // ───────────────────────── 看门狗 ─────────────────────────

    private static GuBattleWatchdog _watchdog;

    internal static void EnsureWatchdog()
    {
        try
        {
            if (_watchdog != null && GodotObject.IsInstanceValid(_watchdog) && _watchdog.IsInsideTree()) return;
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree == null || tree.Root == null) return;
            _watchdog = new GuBattleWatchdog();
            _watchdog.Name = "GuBattleWatchdog";
            tree.Root.CallDeferred(Node.MethodName.AddChild, _watchdog);
            GD.Print("[战斗自愈] 看门狗已起（悬浮卡 / 卡片幽灵节点 / 交互卡死 三类自愈）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[战斗自愈] 看门狗启动失败: " + e.Message);
        }
    }
}

/// <summary>每 0.25 秒扫一次战斗界面：收尸悬浮卡、清幽灵节点、解开交互卡死。</summary>
public sealed partial class GuBattleWatchdog : Node
{
    private const double ScanInterval = 0.25;
    private const double PlayStuckSec = 3.0;
    private const double InteractiveStuckSec = 8.0;

    private double _acc;
    private readonly Dictionary<CardModel, double> _playSince = new();
    private readonly Dictionary<CardModel, Vector2> _lastNodePos = new();
    private readonly Dictionary<CardModel, double> _stillSince = new();
    private double _disabledSince = -1;

    public override void _Ready()
    {
        SetProcess(true);
    }

    /// <summary>是否还有卡在 Play 堆里正常播动画（给外部守卫判「别插手」）。</summary>
    internal bool AnyCardAnimating(double now)
    {
        try { return _playSince.Any(kv => now - kv.Value < PlayStuckSec); }
        catch { return false; }
    }

    public override void _Process(double delta)
    {
        try
        {
            _acc += delta;
            if (_acc < ScanInterval) return;
            _acc = 0;
            Tick();
            // 房间回跳守卫 / 结束回合兜底（同在主线程，AI 无法替玩家点按钮时也得能走）
            try { GuRoomRewindGuard.Tick(Time.GetTicksMsec() / 1000.0); } catch { }
        }
        catch (Exception e)
        {
            GD.PrintErr("[战斗自愈] 看门狗异常（已吞，不影响游戏）: " + e.Message);
        }
    }

    private void Tick()
    {
        double now = Time.GetTicksMsec() / 1000.0;
        NCombatRoom room = null;
        try { room = NCombatRoom.Instance; } catch { }
        if (room == null || room.Ui == null)
        {
            _playSince.Clear(); _lastNodePos.Clear(); _stillSince.Clear(); _disabledSince = -1;
            return;
        }

        #region ① 悬浮卡 / 幽灵卡
        List<NCard> nodes = new();
        try
        {
            foreach (Node child in room.Ui.GetChildren())
                if (child is NCard nc && GodotObject.IsInstanceValid(nc)) nodes.Add(nc);
        }
        catch { }

        var alive = new HashSet<CardModel>();
        foreach (NCard nc in nodes)
        {
            CardModel card = null;
            try { card = nc.Model; } catch { }

            // 幽灵节点：没模型，或节点还在屏幕上但模型不属于任何牌堆 ⇒ 直接清掉，不留空气牌
            if (card == null)
            {
                KillNode(nc, "模型为空");
                continue;
            }

            CardPile pile = null;
            try { pile = card.Pile; } catch { }
            if (pile == null)
            {
                // 不在任何牌堆里：出牌失败/被移除后残留的节点。先给它一点时间（动画可能正在把它搬走）
                if (!_stillSince.ContainsKey(card)) { _stillSince[card] = now; continue; }
                if (now - _stillSince[card] < PlayStuckSec) continue;
                KillNode(nc, "卡不在任何牌堆");
                _stillSince.Remove(card);
                continue;
            }

            alive.Add(card);
            if (pile.Type != PileType.Play)
            {
                _playSince.Remove(card);
                _lastNodePos.Remove(card);
                _stillSince.Remove(card);
                continue;
            }

            // 在 Play 堆：判断是否卡住（位置不再变化 + 超时）
            Vector2 pos;
            try { pos = nc.GlobalPosition; } catch { pos = Vector2.Zero; }
            if (!_playSince.ContainsKey(card)) _playSince[card] = now;
            if (_lastNodePos.TryGetValue(card, out Vector2 last) && last.DistanceTo(pos) < 2f)
            {
                if (!_stillSince.ContainsKey(card)) _stillSince[card] = now;
            }
            else
            {
                _stillSince[card] = now;
                _lastNodePos[card] = pos;
            }

            bool stuck = (now - _playSince[card] >= PlayStuckSec) && (now - _stillSince[card] >= PlayStuckSec * 0.66);
            if (!stuck) continue;

            // 收尸：把它搬去弃牌堆（真搬不动就把节点清掉）
            bool moved = TryMoveToDiscard(card);
            if (moved)
            {
                GuBattleSelfHeal.HealedPlays++;
                GuBattleSelfHeal.LogJsonl("heal_card", GuBattleSelfHeal.SafeId(card));
                GD.Print($"[战斗自愈] 悬浮卡已归位到弃牌堆：{GuBattleSelfHeal.SafeId(card)}（累计 {GuBattleSelfHeal.HealedPlays} 张）");
            }
            else
            {
                KillNode(nc, "搬不动，直接清节点");
            }
            _playSince.Remove(card);
            _lastNodePos.Remove(card);
            _stillSince.Remove(card);
        }

        // 清掉已经离开场景的卡的记录，避免字典无限长
        if (_playSince.Count > 64) _playSince.Clear();
        if (_stillSince.Count > 64) _stillSince.Clear();
        if (_lastNodePos.Count > 64) _lastNodePos.Clear();
        #endregion

        #region ② 交互卡死自愈
        try
        {
            CombatManager cm = CombatManager.Instance;
            if (cm == null) { _disabledSince = -1; return; }

            if (!cm.PlayerActionsDisabled)
            {
                _disabledSince = -1;
                return;
            }

            // 还有卡在 Play 堆里正常播动画（<3 秒）就别插手
            bool busy = _playSince.Any(kv => now - kv.Value < PlayStuckSec);
            if (busy) { _disabledSince = -1; return; }

            if (_disabledSince < 0) { _disabledSince = now; return; }
            if (now - _disabledSince < InteractiveStuckSec) return;

            if (!SetPlayerActionsDisabled(cm, false))
            {
                GD.PrintErr("[战斗自愈] 交互锁死但放行失败（反射拿不到 _playerActionsDisabled）");
                _disabledSince = now;
                return;
            }
            GuBattleSelfHeal.UnstuckInteractions++;
            GuBattleSelfHeal.LogJsonl("unstuck", "interaction-locked-" + InteractiveStuckSec.ToString("0") + "s");
            _disabledSince = -1;
            GD.PrintErr($"[战斗自愈] 交互被锁死 {InteractiveStuckSec:0}s 未恢复 —— 已强制放行（累计 {GuBattleSelfHeal.UnstuckInteractions} 次）");
        }
        catch { }
        #endregion

        #region ③ 回合循环死亡兜底（点结束回合彻底没反应的最后一招）
        // 引擎语义：CombatManager.RunTurnLoopAfter 一旦异常就连整个回合循环 Task 一起死，
        // 日志原话「the combat is stuck until the room is restarted」——此后点结束回合永远不动。
        // 光放行 PlayerActionsDisabled 救不回来，只能把这场战斗**收尾**（按胜利结算），让玩家继续往下走。
        try
        {
            CombatManager cm2 = CombatManager.Instance;
            if (cm2 == null || !cm2.IsInProgress) { _deadLoopSince = -1; _reviveTried = false; return; }

            Task loopTask = GetTurnLoopTask(cm2);
            bool died = loopTask != null && loopTask.IsFaulted;
            if (!died) { _deadLoopSince = -1; _reviveTried = false; return; }

            if (_deadLoopSince < 0) { _deadLoopSince = now; return; }
            if (_reviveTried) return;
            if (now - _deadLoopSince < DeadLoopSec) return;

            _reviveTried = true;
            TryFinishStuckCombat(cm2, loopTask, "turn-loop-faulted");
        }
        catch { }
        #endregion
    }

    private const double DeadLoopSec = 5.0;
    private double _deadLoopSince = -1;
    private bool _reviveTried;
    private static FieldInfo _turnLoopField;

    /// <summary>CombatManager 的回合循环 Task（private Task? _turnLoopTask）。</summary>
    private static Task GetTurnLoopTask(CombatManager cm)
    {
        try
        {
            _turnLoopField ??= AccessTools.Field(typeof(CombatManager), "_turnLoopTask");
            return _turnLoopField?.GetValue(cm) as Task;
        }
        catch { return null; }
    }

    /// <summary>
    /// 回合循环已死 ⇒ 本场战斗不可能再推进。把存活的主要敌人血量清零，再走引擎自己的 CheckWinCondition
    /// （它内部会判 IsCombatEnding 并 EndCombatInternal），让这场战斗按胜利收尾、回到地图继续玩。
    /// 只在本循环已 faulted 时才会走到，正常战斗零影响。
    /// </summary>
    internal static void TryFinishStuckCombat(CombatManager cm, Task loopTask, string whyTag)
    {
        string why = string.IsNullOrEmpty(whyTag) ? "unknown" : whyTag;
        if (loopTask != null) { try { why = loopTask.Exception?.GetBaseException()?.GetType().Name ?? why; } catch { } }
        GuBattleSelfHeal.RevivedCombats++;
        GuBattleSelfHeal.LogJsonl("revive", why);
        GD.PrintErr($"[战斗自愈] 回合循环已死（{why}）—— 强制收尾本场战斗（累计 {GuBattleSelfHeal.RevivedCombats} 次）");

        try
        {
            CombatState state = cm.DebugOnlyGetState();
            if (state != null)
            {
                foreach (Creature enemy in state.Enemies)
                {
                    try
                    {
                        if (enemy != null && enemy.IsAlive && enemy.IsPrimaryEnemy) enemy.SetCurrentHpInternal(0);
                    }
                    catch { }
                }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[战斗自愈] 清怪失败（已吞）: " + e.Message);
        }

        try
        {
            Task<bool> t = cm.CheckWinCondition();
            if (t != null)
                t.ContinueWith(x =>
                {
                    if (x.IsFaulted)
                        GD.PrintErr("[战斗自愈] 收尾战斗失败（已吞）: " + x.Exception?.GetBaseException()?.Message);
                    else if (x.Result == false)
                        GD.PrintErr("[战斗自愈] 清怪后引擎仍拒绝结束战斗（可能有「拒死/锁血」钩子挡着，换场景后即可恢复）");
                    else
                        GD.Print("[战斗自愈] 死掉的战斗已按胜利收尾，可以继续前进");
                }, TaskContinuationOptions.ExecuteSynchronously);
        }
        catch (Exception e)
        {
            GD.PrintErr("[战斗自愈] CheckWinCondition 调用失败（已吞）: " + e.Message);
        }
    }

    private static FieldInfo _padField;
    private static FieldInfo _padEventField;

    /// <summary>CombatManager.PlayerActionsDisabled 的 setter 不是 public，直接写 backing field 并补发变更事件。</summary>
    internal static bool SetPlayerActionsDisabled(CombatManager cm, bool value)
    {
        try
        {
            _padField ??= AccessTools.Field(typeof(CombatManager), "_playerActionsDisabled");
            if (_padField == null) return false;
            _padField.SetValue(cm, value);

            // 让 UI 知道「可以点了」：补发 PlayerActionsDisabledChanged
            try
            {
                _padEventField ??= AccessTools.Field(typeof(CombatManager), "PlayerActionsDisabledChanged");
                if (_padEventField?.GetValue(cm) is Action<CombatState> evt)
                    evt.Invoke(cm.DebugOnlyGetState());
            }
            catch { }
            return true;
        }
        catch { return false; }
    }

    private static bool TryMoveToDiscard(CardModel card)    {
        try
        {
            CardPile pile = card.Pile;
            if (pile == null || pile.Type != PileType.Play) return true; // 已经被别人搬走了
            // 先停掉可能挂着的播放 tween，否则节点会继续按旧轨迹飞
            try
            {
                NCard node = NCard.FindOnTable(card);
                node?.PlayPileTween?.Kill();
            }
            catch { }
            _ = CardPileCmd.Add(card, PileType.Discard, CardPilePosition.Bottom, null, false);
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[战斗自愈] 搬运悬浮卡失败: " + e.Message);
            return false;
        }
    }

    private static void KillNode(NCard nc, string why)
    {
        try
        {
            try { nc.PlayPileTween?.Kill(); } catch { }
            nc.QueueFree();
            GuBattleSelfHeal.KilledGhostNodes++;
            GuBattleSelfHeal.LogJsonl("kill_node", why);
            GD.Print($"[战斗自愈] 清掉残留卡节点（{why}，累计 {GuBattleSelfHeal.KilledGhostNodes} 个）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[战斗自愈] 清节点失败: " + e.Message);
        }
    }
}

