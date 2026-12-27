// 寿元耗尽·强制判死（用户 2026-11-27 要求：「F9 面板中的寿元只要为0，就会直接死亡判定游戏失败，
// 加强这个优先级」）。
//
// 原状况：
//   · 楼层结算只把寿元夹到 0（GuEcoFloorAdvancePatch 注释写明「只记录，不做处决」）；
//   · 只有等敌人把血量打死时，AfterShouldDie 看到寿元<=0 才「不复活」→
//     玩家可以在寿元 0 的状态下继续爬塔，等于惩罚没落地。
//
// 现规则：
//   1) 任何时刻寿元 ≤ 0 → **立刻强制致死** → 本体走战败/游戏失败流程；
//   2) 优先级最高：复活遗物（被天意做局了）、仙胎蛊、升仙兜底**全部不得豁免**
//      —— 走 CreatureCmd.Kill(force: true)，本体在 force 分支里直接跳过 ShouldDie 询问，
//      我们的复活拦截补丁（挂在 ShouldDie 上）因此根本不会被调用；
//   3) 不能在「正在致死结算里」再调 Kill（会递归），所以用 Pending 标记 + 安全时机执行：
//      回合开始 / 进入房间 两处安全点补执行。
//
// 本体依据（gameproj\src\Core\Commands\CreatureCmd.cs）：
//   · Kill(creatures, cardSource, force) → KillWithoutCheckingWinCondition：
//     `if (force || creature.MaxHp <= 0 || Hook.ShouldDie(...))` → force 直接判定死亡；
//   · 外层 Kill 收尾：全部玩家死亡 → LoseCombat() + RunManager.OnEnded(isVictory:false)
//     + NRun.ShowGameOverScreen() → 即「游戏失败」画面。
#nullable enable
using System;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuShouYuanDeath
{
    /// <summary>寿元已耗尽但当前时机不安全（正在致死结算中），等下一个安全点执行。</summary>
    internal static bool Pending;

    /// <summary>本轮是否已执行过判死（防重入、防重复触发）。</summary>
    private static bool _done;

    /// <summary>寿元是否已耗尽（供 UI/其他补丁提示用）。</summary>
    internal static bool Exhausted => GuEconomy.ShouYuan <= 0;

    /// <summary>扣完寿元后调用：为 0 立即判死；时机不安全则记 Pending。</summary>
    internal static void Check(string why, bool safeNow = true)
    {
        try
        {
            if (GuEconomy.ShouYuan > 0 || _done) return;

            // ★第 59 轮（用户 2026-12-11）：「寿蛊殆尽」不再是游戏失败，而是**进入下一轮回**。
            //   接管条件全在 GuEndless.TryEnterNextLoop 内部判（开关/角色/对局状态），
            //   返回 false 表示没接管（比如无尽模式关了）⇒ 退回原来的强制判死。
            if (GuEndless.Enabled)
            {
                if (!safeNow) { Pending = true; return; }
                if (GuEndless.TryEnterNextLoop(why)) return;
            }

            GD.Print("[寿元] 寿元归零（来源：" + why + "）→ 判定游戏失败");
            if (!safeNow) { Pending = true; return; }
            _ = KillNow(why);
        }
        catch (Exception e) { GD.PrintErr("[寿元] 判死检查失败: " + e.Message); }
    }

    /// <summary>安全时机（回合开始/进入房间）补执行待处理判死。</summary>
    internal static void RunPending()
    {
        if (!Pending) return;
        Pending = false;
        Check("待处理（上回合寿元耗尽）");
    }

    private static async System.Threading.Tasks.Task KillNow(string why)
    {
        try
        {
            if (_done) return;
            var rm = RunManager.Instance;
            if (rm is null || !rm.IsInProgress || rm.IsGameOver) return;
            Player? p = LocalContext.GetMe(rm.DebugOnlyGetState());
            if (p is null || !GuWheelChars.IsWuji(p)) return;
            Creature? c = p.Creature;
            if (c is null || c.IsDead) { _done = true; return; }

            _done = true;                       // 只判一次，避免异步重入
            GD.Print("[寿元] 执行强制死亡（" + why + "，绕过一切复活兜底）");
            await CreatureCmd.Kill(c, (MegaCrit.Sts2.Core.Models.CardModel?)null, force: true);
            GD.Print("[寿元] 已判定身死道消 → 游戏失败");
        }
        catch (Exception e)
        {
            _done = false;
            GD.PrintErr("[寿元] 强制死亡失败: " + e.Message);
        }
    }

    /// <summary>新局复位（由 GuEcoNewRunPatch 调用）。</summary>
    internal static void Reset() { Pending = false; _done = false; }
}
