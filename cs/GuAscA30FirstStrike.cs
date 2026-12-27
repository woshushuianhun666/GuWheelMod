// ─────────────────────────────────────────────────────────────────────────────
//  进阶难度 A30「终焉先手」（R172 第 3 步，2026-12-15，档位 LvFinalPreempt = 30）
//
//  效果：从第四幕起，战斗一开始**敌方先动一整个回合**，玩家才拿到第一个真正回合。
//
//  ── 手法来源与实证 ──
//  照抄赛尔号 `SeerA30FirstStrikePatch`（已在其模组内实机跑通的同款实现）：
//    `reference\seer\monster-study\decompiled-clean\seer.Ascension.SeerAscensionPatches.decompiled.cs:451-487`
//  骨架 = 挂 `Hook.BeforeCombatStart` 的 Postfix，直接写 `combatState.CurrentSide = CombatSide.Enemy`，
//  再替敌方 `PrepareForNextTurn` ＋ `Monster.OnSideSwitch()`。
//
//  ── 为什么时机是对的（三处本体实证）──
//  1) `Hook.BeforeCombatStart(IRunState, ICombatState?)`（`Hook.cs:362` public static async Task，
//     实测**仅此一个重载**）唯一调用点在 `CombatManager.cs:631`，位置：
//         :629 IsInProgress=true → :630 IsStarting=false → **:631 Hook.BeforeCombatStart**
//         → :633 CombatBegan → :645 CustomScaledWait → **:647 await StartTurn(turnState)**
//         → :649 AwaitTurnEndAndSwitchSides → :650 while(IsLive){ ... }
//     ⇒ 在 Postfix 里改 side，**第一次 StartTurn(:647) 就会走敌方分支**，正是我们要的先手。
//  2) `StartTurn`（:715-882）只**读** `CurrentSide` 不写它；敌方分支（:868-881）＝
//     `IsEnemyTurnStarted=true → WaitForUnpause → CheckWinCondition → ExecuteEnemyTurn`。
//     `ExecuteEnemyTurn`（:1503-1536）逐个 `PerformIntent()` 后，末尾 **:1535 调 EndEnemyTurn**；
//     `EndEnemyTurn`（:1139-1160）在 **:1155 调 SwitchSides** ⇒ 回合尾必然回切玩家
//     ⇒ **不存在"敌方回合无限重复"**。
//  3) 也不会卡死：`SwitchSides`（:1982-2019）的 `if (CurrentSide==Player && !hasExtra)` 分支
//     把 side 写回 Player 并 `RoundNumber++`（:1999/:2008）。
//     而紧跟其后的 `AwaitTurnEndAndSwitchSides`（:672-713）：
//         :678 `if (CurrentSide != Player) return null;`  → 敌方回合尾已回切 Player，会通过；
//         :689 `if (EndTurnSignalSource == null || BeginEnemyTurnSignalSource == null) return null;`
//         ⇒ 开局从没进过玩家分支（那两个 TCS 只在玩家回合 :759-760 里 new），
//           所以第一次到 :649 时**两个信号源都是 null**（`CombatTurnState.cs:80/:87` 是
//           nullable 属性、构造时不初始化）⇒ 直接 return null，**不会 await 一个永不完成的任务**。
//     另外 `WaitForUnpause`（:2080-2088）等的是 `CombatManager.IsPaused`（:99），
//     而 `:618 RunManager.Instance.ActionExecutor.Pause()` 是**另一个对象的另一个暂停**；
//     `CombatManager.IsPaused` 只由暂停菜单置 true（:2029/:2040）⇒ 战斗开局它是 false
//     ⇒ 敌方分支的 `WaitForUnpause` 立即通过，**不会卡在"等玩家点结束回合"**。
//
//  ── 本体原生流程里敌方意图是谁掷的（这是必须自己 PrepareForNextTurn 的原因）──
//  `StartTurn` 玩家分支 **:767-773**：`if (!isExtraPlayerTurn) foreach (enemy in Enemies)
//  enemy.PrepareForNextTurn(PlayerCreatures);`
//  ⇒ 敌方招式是在**玩家回合开头**为"下一个敌方回合"预备的。我方把第一回合抢成敌方时，
//  玩家回合还没跑过 ⇒ 敌方**没有预备好的 Move**，`PerformIntent` 会空转。
//  ⇒ 补丁里必须自己补一次 `PrepareForNextTurn`（`Creature.cs:563` 实测 **public void**，
//  不是 async ⇒ 可在 Postfix 里同步调；内部会 `Monster.RollMove` ＋ `RefreshIntents`，
//  所以玩家能看见被放大后的意图数字）。
//  `MonsterModel.OnSideSwitch()`（`MonsterModel.cs:505` public，内部 `AssertMutable()` ＋
//  `SpawnedThisTurn = false`）也照赛尔号一并调，避免"刚上场就当本回合已行动"。
//
//  ── 我方比赛尔号多做的一步：回合计数回退补偿（见文件末 BeforeSideTurnStart 补丁）──
//  `SwitchSides` 回切玩家时会 `RoundNumber++`（:2008）**并**给每个玩家 `IncrementTurnNumber()`
//  （:2010-2013）⇒ 玩家拿到的第一个真回合，`RoundNumber`＝2、`PlayerCombatState.TurnNumber`＝2。
//  后果（实测消费点）：
//    · `CombatManager.SetupPlayerTurn`（:908-954）里 **`TurnNumber == 1`** 才做的
//      Innate 卡 `MoveToTopInternal` ／ `ShouldStartAtBottomOfDrawPile` 卡沉底 ⇒ **全部踩空**；
//    · `PlatingPower.cs:51` 之类 `combatState.RoundNumber > 1` 的"第一回合免疫"判定会**当成非第一回合**；
//    · `:762-766` 横幅因 `num > 1` 会多弹一次「第 2 回合」。
//  赛尔号没有处理这个错位（它照抄了本体默认行为）。我方补一次回退：挂在
//  `Hook.BeforeSideTurnStart`（`Hook.cs:1207` public static，玩家在 :748 调用，**位置正好在
//  SwitchSides 之后、:762 读 TurnNumber 之前**）Postfix，只对我方触发过先手的那一场生效一次。
//  `RoundNumber` 是 `ICombatState` 的 `int { get; set; }`（:60）⇒ 可直接写；
//  `PlayerCombatState.TurnNumber` 是 `private set`（`PlayerCombatState.cs:40`，只有
//  `IncrementTurnNumber()` 这一个 public 递增口，**没有任何递减口**）⇒ 只能反射写自动属性
//  backing field。反射拿不到就只回退 RoundNumber 并打日志，不抛。
//
//  ── 已知且接受的副作用（如实记录，未实机）──
//  · 玩家第一个真回合开始前**手里一张牌也没有**（初始手牌在 SetupPlayerTurn 里才发），
//    所以"受击触发抽牌／打牌"类效果在这一回合会踩空 —— 这是先手机制的固有语义，不修。
//  · 先手期间敌方吃到的 `Hook.BeforeSideTurnStart(Enemy)` 等钩子会照常触发，等价于
//    "战斗多打一个敌方回合"，与 A28 数值压制叠加后第 4~5 幕会明显变难。
//  · 幕门槛沿用赛尔号口径 `CurrentActIndex >= 3`（＝第四幕起；`IRunState.cs:29-31` 注明 Act 1 是 0）。
//  · 尊者（无极魔尊等）**不做豁免**：先手对玩家更难，源表未写豁免；如需豁免，
//    在本补丁的 `ShouldSkip` 里接 `GuWheelMod.GuZunzheScaleExempt.ShouldScale` 即可（一行）。
//
//  ⚠ 状态：**已编译 · 未装机 · 未实机**。验收只看日志 `[蛊界难度] A30 终焉先手命中` 与
//     `A30 先手回合计数已回退`，以及"敌方在玩家之前先出手一次"这一可见事实。
// ─────────────────────────────────────────────────────────────────────────────

using System.Reflection;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Runs;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// A30 的共用台账：记住"哪一场战斗是我方造成先手的"，供回合计数回退补偿一次性使用。
/// 用 ConditionalWeakTable ⇒ 战斗状态销毁后台账自动失效，不会跨场残留。
/// </summary>
internal static class GuAscA30FirstStrike
{
    internal const string Tag = "[蛊界难度]";

    /// <summary>赛尔号口径：第四幕起（Act 4 ⇒ CurrentActIndex == 3）。</summary>
    internal const int MinActIndex = 3;

    /// <summary>玩家回合数的 backing field 名（自动属性 + private set，无递减口，只能反射）。</summary>
    internal const string TurnNumberBackingField = "<TurnNumber>k__BackingField";

    private static readonly ConditionalWeakTable<ICombatState, object> Armed = new();

    /// <summary>标记这场战斗由我方造成先手（幂等）。</summary>
    internal static void Arm(ICombatState? combatState)
    {
        if (combatState == null)
        {
            return;
        }
        try
        {
            if (!Armed.TryGetValue(combatState, out _))
            {
                Armed.Add(combatState, new object());
            }
        }
        catch (Exception ex)
        {
            Log.Warn(Tag + " A30 先手台账写入异常（不影响先手本身）: " + ex.Message, 2);
        }
    }

    /// <summary>取出并清除标记：返回 true 表示"这一场的先手是我方造成的，需要回退回合计数"。</summary>
    internal static bool ConsumeArmed(ICombatState? combatState)
    {
        if (combatState == null)
        {
            return false;
        }
        try
        {
            if (Armed.TryGetValue(combatState, out _))
            {
                Armed.Remove(combatState);
                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Warn(Tag + " A30 先手台账读取异常，按未触发处理: " + ex.Message, 2);
        }
        return false;
    }

    /// <summary>
    /// 把玩家回合数回退 1（只用于抵消我方先手多出来的那次递增）。
    /// 反射失败就放弃这一步并打日志 —— RoundNumber 的回退仍然独立生效。
    /// </summary>
    internal static void RollBackPlayerTurnNumbers(ICombatState? combatState)
    {
        try
        {
            if (combatState?.Players == null)
            {
                return;
            }
            FieldInfo? field = AccessTools.Field(typeof(PlayerCombatState), TurnNumberBackingField);
            if (field == null)
            {
                Log.Warn(Tag + " A30 找不到玩家回合数 backing field，跳过回合数回退（RoundNumber 仍已回退）", 2);
                return;
            }
            foreach (Player player in combatState.Players)
            {
                PlayerCombatState? pcs = player?.PlayerCombatState;
                if (pcs == null)
                {
                    continue;
                }
                object? raw = field.GetValue(pcs);
                if (raw is int n && n > 1)
                {
                    field.SetValue(pcs, n - 1);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn(Tag + " A30 玩家回合数回退异常，按不回退处理: " + ex.Message, 2);
        }
    }
}

/// <summary>
/// A30 主补丁：战斗开始前把"当前行动方"改写成敌方，并替敌方预备好这一回合的招式。
/// </summary>
[HarmonyPatch(typeof(Hook), "BeforeCombatStart")]
internal static class GuAscA30FirstStrikePatch
{
    /// <summary>Priority(200)＝High：跑在本体其它监听者的 BeforeCombatStart 之后（照赛尔号）。</summary>
    [HarmonyPriority(200)]
    private static void Postfix(IRunState runState, ICombatState? combatState)
    {
        try
        {
            if (combatState == null)
            {
                return;
            }
            if (!GuDifficulty.Has(GuDifficulty.LvFinalPreempt))
            {
                return;
            }
            if (runState == null || runState.CurrentActIndex < GuAscA30FirstStrike.MinActIndex)
            {
                return;
            }

            IReadOnlyList<Creature> targets = combatState.PlayerCreatures;
            if (targets == null || targets.Count == 0)
            {
                targets = combatState.Players
                    .Select((Player p) => p?.Creature)
                    .Where((Creature? c) => c != null)
                    .Select((Creature? c) => c!)
                    .ToList();
            }

            combatState.CurrentSide = CombatSide.Enemy;

            int armed = 0;
            foreach (Creature? enemy in combatState.Enemies)
            {
                if (enemy == null || !enemy.IsAlive || enemy.Monster == null)
                {
                    continue;
                }
                enemy.PrepareForNextTurn(targets);
                enemy.Monster.OnSideSwitch();
                armed++;
            }

            GuAscA30FirstStrike.Arm(combatState);

            Log.Info(GuAscA30FirstStrike.Tag + " A30 终焉先手命中: 第 " + (runState.CurrentActIndex + 1)
                + " 幕，已把首个回合判给敌方并为 " + armed + " 只怪预备招式（玩家第一回合从第 2 计数回退为第 1）");
        }
        catch (Exception ex)
        {
            // 先手失败绝不能连累战斗启动：side 若已写成功则敌方仍会先动，但没预备招式（会空转一回合）。
            Log.Error(GuAscA30FirstStrike.Tag + " A30 终焉先手异常，按尽力结果继续: " + ex);
        }
    }
}

/// <summary>
/// A30 补偿补丁：抵消先手多推的一格回合计数，让玩家真正的第一个回合仍是「第 1 回合」。
///
/// 挂点时序（全部实证）：`ExecuteEnemyTurn:1535 → EndEnemyTurn:1155 SwitchSides(RoundNumber++/
/// IncrementTurnNumber) → 回合循环 :654 await StartTurn → :748 Hook.BeforeSideTurnStart(Player)
/// → :762 读 TurnNumber 决定横幅 → :805 SetupPlayerTurn（用 TurnNumber==1 处理 Innate/沉底）`。
/// ⇒ BeforeSideTurnStart 是「SwitchSides 之后、读 TurnNumber 之前」唯一干净的 public 挂点。
/// （`SwitchSides` 本体是 private 且参数是 internal 的 CombatTurnState，不能这样直接挂 —— 错误 62 的坑。）
/// </summary>
[HarmonyPatch(typeof(Hook), "BeforeSideTurnStart")]
internal static class GuAscA30RoundCountFixPatch
{
    private static void Postfix(ICombatState combatState, CombatSide side)
    {
        try
        {
            if (side != CombatSide.Player)
            {
                return;
            }
            if (!GuDifficulty.Has(GuDifficulty.LvFinalPreempt))
            {
                return;
            }
            if (!GuAscA30FirstStrike.ConsumeArmed(combatState))
            {
                return;   // 不是我方造成的先手 ⇒ 一个字都不改
            }

            int before = combatState.RoundNumber;
            if (before > 1)
            {
                combatState.RoundNumber = before - 1;
            }
            GuAscA30FirstStrike.RollBackPlayerTurnNumbers(combatState);

            Log.Info(GuAscA30FirstStrike.Tag + " A30 先手回合计数已回退: RoundNumber " + before
                + "→" + combatState.RoundNumber + "，玩家回合数同步回退，首回合 Innate/沉底整理可正常生效");
        }
        catch (Exception ex)
        {
            Log.Warn(GuAscA30FirstStrike.Tag + " A30 回合计数回退异常，按原计数继续: " + ex.Message, 2);
        }
    }
}
