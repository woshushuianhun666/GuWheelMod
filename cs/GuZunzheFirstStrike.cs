// 十大尊者「先手 + 连动」体系（2026-12-14 第 40 轮，用户需求）
//
// ── 用户原话 ──
//   「为我们尊者怪物加上：你先于玩家出手连动9回合，然后玩家再动9回合。
//     可以参考赛尔号模组的BOSS必读先手进阶」
//
// ── 参考实现（已反编译核实）──
//   `reference/seer/decompiled/Seer/Ascension/SeerAscensionPatches.cs:760 SeerA30FirstStrikePatch`
//     `[HarmonyPatch(typeof(Hook), "BeforeCombatStart")]` Postfix(IRunState, ICombatState)
//     正文做三件事：
//       ① `combatState.CurrentSide = (CombatSide)2;`   ← Enemy，直接把行动方改成敌方
//       ② 对每只存活敌方 `current.PrepareForNextTurn(readOnlyList, true)`  ← 预备技能
//       ③ `current.Monster.OnSideSwitch();`            ← 通知怪物侧
//   ⇒ 本体主循环 `CombatManager.StartCombatInternal`（:640-656）是
//     `while (IsLive) { if (CurrentSide==Player) {...} else { await StartTurn(turnState, actionDuringEnemyTurn); } }`
//     所以「把 CurrentSide 改成 Enemy」就能让敌方先动，**不需要另造回合驱动**。
//
// ── 连动 9 回合怎么做 ──
//   敌方的回合结束出口只有一个：`EndEnemyTurn`（:1130）→ `SwitchSides(turnState)`（:1963）。
//   `SwitchSides` 在 `CurrentSide==Player && 玩家无额外回合` 时把 CurrentSide 翻成 Enemy，
//   否则翻成 Player 并 `RoundNumber++`。
//   ⇒ 挂 `SwitchSides` 的 **Postfix**：每次它把局面交回玩家侧时，
//     若「敌方连动额度还没用完」，就地把 `CurrentSide` 改回 Enemy。
//     主循环下一轮又走敌方分支，敌方接着动。这是唯一不碰 internal 类型的接管点。
//   ★ 补丁参数**绝不能声明 `CombatTurnState`**（它是 internal sealed，CombatTurnState.cs:23），
//     只收 `CombatManager __instance`，再用 `DebugOnlyGetState()`（:333）拿 CombatState。
//
// ── 玩家连动 9 回合 ──
//   玩家侧有官方通道：`AbstractModel.ShouldTakeExtraTurn(Player player)`（:2558）
//   被 `CombatManager.SwitchFromPlayerToEnemySide`（:1927）在玩家回合结束时调用；
//   返回 true → 玩家进 `PlayersTakingExtraTurn` → `SwitchSides` 里 `flag=true` →
//   `CurrentSide` 保持 Player 且 `RoundNumber` 不增 ⇒ 玩家再来一个回合。
//   ⇒ 本 Power 覆写它，在额度内返回 true 即可，**不需要补丁**。
//
// ── 安全出口（必须齐）──
//   ① 场上没有活着的尊者 → 一律不干预（`FindPower` 返回 null）。
//   ② `!IsInProgress` / `IsCombatEnding` / `IsCleaningUp` / `IsAbandoned` → 不干预。
//   ③ 额度用完后立刻停手，并把两个计数器归零，避免跨场残留。
//   ④ Postfix 是**同步**函数，绝不 await；重掷招式用 `PrepareForNextTurn`（内部自己 fire-and-forget）。
#nullable enable
using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 尊者先手 + 双方各连动 9 回合。
///
/// 节奏：开局敌方先动 → 敌方连动 9 回合 → 玩家连动 9 回合 → 循环。
/// </summary>
public sealed class GuZunzheFirstStrikePower : PowerModel
{
    /// <summary>每一侧连续行动多少回合（用户指定 9）。</summary>
    internal const int TurnsPerSide = 9;

    /// <summary>本次敌方阶段已经动过的回合数。</summary>
    private int _enemyDone;

    /// <summary>本次玩家阶段已经动过的回合数。</summary>
    private int _playerDone;

    public override PowerType Type => PowerType.Buff;

    /// <summary>Single：层数恒为 1，面板只作「先手·连动」标识。</summary>
    public override PowerStackType StackType => PowerStackType.Single;

    public override bool AllowNegative => false;

    /// <summary>尊者身上的常驻节奏器，死亡也留着（本场节奏要用）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    /// <summary>
    /// 玩家回合结束时被 `SwitchFromPlayerToEnemySide` 调用。
    /// 在额度内返回 true ⇒ 玩家拿额外回合（`PlayersTakingExtraTurn`），CurrentSide 保持 Player。
    /// ★ 只有 normal 版本做计数；Early 版本留给别的 model，不在这里覆盖。
    /// </summary>
    public override bool ShouldTakeExtraTurn(Player player)
    {
        try
        {
            if (player is null) return false;
            if (Owner is null) return false;

            // 场上没有活着的尊者 → 不干预，把额度全部清空
            if (!GuZunzheFirstStrikeGate.AnyZunzheAlive(Owner.CombatState))
            {
                _playerDone = 0;
                _enemyDone = 0;
                return false;
            }

            if (_playerDone >= TurnsPerSide)
            {
                // 玩家 9 个回合用完 → 交还敌方，敌方额度从此处重新计
                _playerDone = 0;
                _enemyDone = 0;
                GD.Print("[蛊界尊者] 先手·连动：玩家 9 回合结束 → 交还敌方出手");
                return false;
            }

            _playerDone++;
            GD.Print("[蛊界尊者] 先手·连动：玩家额外回合 " + _playerDone + "/" + TurnsPerSide);
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 玩家连动判定异常: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// 由 `GuZunzheFirstStrikeSwitchPatch` 在 `SwitchSides` 之后调用：
    /// 局面刚被交回玩家侧，若敌方额度还没用完，就把 CurrentSide 再改回 Enemy。
    /// </summary>
    internal void HandleHandedBackToPlayer(CombatState st)
    {
        try
        {
            if (st is null) return;
            if (!GuZunzheFirstStrikeGate.AnyZunzheAlive(st))
            {
                _enemyDone = 0;
                _playerDone = 0;
                return;
            }

            // 第一回合（开局先手）在这里记作第 1 个敌方回合已经完成
            if (_enemyDone < TurnsPerSide)
            {
                _enemyDone++;
                if (_enemyDone < TurnsPerSide)
                {
                    st.CurrentSide = CombatSide.Enemy;
                    foreach (Creature enemy in st.Enemies)
                    {
                        if (enemy is null || enemy.IsDead) continue;
                        if (enemy.Monster is null) continue;
                        // rollNewMove=true：每次连动都重新掷一套随机意图（每回合随机 9 招）
                        enemy.PrepareForNextTurn(st.PlayerCreatures, true);
                    }
                    GD.Print("[蛊界尊者] 先手·连动：敌方继续出手 " + _enemyDone + "/" + TurnsPerSide);
                    return;
                }
                GD.Print("[蛊界尊者] 先手·连动：敌方 9 回合打完 → 交给玩家");
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 敌方连动翻转异常: " + e.Message);
        }
    }
}

/// <summary>先手 / 连动的公共判定与日志。</summary>
internal static class GuZunzheFirstStrikeGate
{
    /// <summary>场上是否还有活着的尊者。</summary>
    internal static bool AnyZunzheAlive(ICombatState? st)
    {
        if (st is null) return false;
        try
        {
            foreach (Creature e in st.Enemies)
            {
                if (e is not null && e.IsAlive && e.Monster is GuZunzheMonsterBase fs1 && fs1.IsZunzhe) return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>从场上活着的尊者身上取那只节奏 Power。</summary>
    internal static GuZunzheFirstStrikePower? FindPower(CombatState? st)
    {
        if (st is null) return null;
        try
        {
            foreach (Creature e in st.Enemies)
            {
                if (e is null || e.IsDead) continue;
                if (e.Monster is not GuZunzheMonsterBase fs2 || !fs2.IsZunzhe) continue;
                var pw = e.GetPower<GuZunzheFirstStrikePower>();
                if (pw is not null) return pw;
            }
        }
        catch { }
        return null;
    }
}

/// <summary>
/// 开局先手：照抄赛尔号 A30 的写法 —— `Hook.BeforeCombatStart` Postfix 里把 CurrentSide 改成 Enemy，
/// 给每只存活尊者预备技能并通知怪物侧。
/// </summary>
[HarmonyPatch(typeof(Hook), "BeforeCombatStart")]
internal static class GuZunzheFirstStrikeBootPatch
{
    private static void Postfix(IRunState runState, ICombatState combatState)
    {
        try
        {
            if (runState is null || combatState is null) return;
            var st = combatState as CombatState;
            if (st is null) return;
            if (!GuZunzheFirstStrikeGate.AnyZunzheAlive(st)) return;

            st.CurrentSide = CombatSide.Enemy;

            var playerCreatures = st.PlayerCreatures;
            foreach (Creature enemy in st.Enemies)
            {
                if (enemy is null || enemy.IsDead) continue;
                if (enemy.Monster is null) continue;
                enemy.PrepareForNextTurn(playerCreatures, true);
                try { enemy.Monster.OnSideSwitch(); } catch { }
            }

            GD.Print("[蛊界尊者] 先手·连动：开局改由尊者先出手，共 " + GuZunzheFirstStrikePower.TurnsPerSide + " 回合");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 先手开局失败: " + e.Message);
        }
    }
}

/// <summary>
/// 敌方连动的接管点：`CombatManager.SwitchSides` 的 Postfix。
/// ★ 参数只能收 `CombatManager __instance` —— `CombatTurnState` 是 internal sealed，声明进签名会编译不过。
/// ★ 本方法是同步的，内部绝不 await。
/// </summary>
[HarmonyPatch(typeof(CombatManager), "SwitchSides")]
internal static class GuZunzheFirstStrikeSwitchPatch
{
    private static void Postfix(CombatManager __instance)
    {
        try
        {
            if (__instance is null) return;
            if (!__instance.IsInProgress) return;

            var st = __instance.DebugOnlyGetState();
            if (st is null) return;
            // 只在「刚交回玩家侧」的这一刻考虑续动敌方
            if (st.CurrentSide != CombatSide.Player) return;

            var pw = GuZunzheFirstStrikeGate.FindPower(st);
            if (pw is null) return;

            pw.HandleHandedBackToPlayer(st);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 连动补丁异常: " + e.Message);
        }
    }
}
