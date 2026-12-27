// ─────────────────────────────────────────────────────────────────────────────
//  战斗收尾闸门（2026-12-11 修复「灾厄/消亡杀不死敌人 → 卡在结束回合」）
//
//  ── 事故实录（godot.log 2026-12-11 16:37，行 5544 → 6017 → 5735）──
//    5544  [奇门] 九宫满盘：…2 个敌人各获最大体力 1/8 的消亡与灾厄，清盘重来
//    6017    at DoomPower.DoomKill(IReadOnlyList`1 creatures)
//    6018    at DoomPower.BeforeSideTurnEnd(...)          ← 回合结束结算灾厄
//    5735  [ERROR] InvalidOperationException: Combat is ending, but something is
//          continually preventing the last creature from being killed!
//          at CreatureCmd.KillWithoutCheckingWinCondition(...)  ×10 层递归
//
//  ── 根因（本体源码级，gameproj\src\Core）──
//    · DoomPower.DoomKill 调的是 `CreatureCmd.Kill(creature, null)`，**force = false**
//      （DoomPower.cs:52）。消亡 DemisePower 同理，都不带 force。
//    · CreatureCmd.cs:612 的判定是
//          if (force || creature.MaxHp <= 0 || Hook.ShouldDie(...))
//      ⇒ 不带 force 时，能不能死**完全取决于 Hook.ShouldDie**。
//    · Hook.cs:2334-2343 的聚合方式：`IterateHookListeners` 里**只要有任何一个**
//      ShouldDie 返回 false，整体就返回 false（并把该模型记为 preventer）。
//      ⇒ 一只怪身上挂着「天道化身（一律拒死）」，灾厄/消亡/战斗收尾硬清就全部杀不动。
//    · 本体杀不动不是放弃，而是带 recursion 重试，到 `recursion >= 10`
//      （CreatureCmd.cs:667-669）**抛异常终止收尾** ⇒ 表现为「怪没死、结束回合没反应」。
//
//  ── 修法 ──
//    所有「拒绝死亡」的效果，在**战斗已经在收尾/已结束**时必须放行。
//    理由：拒死的用途是「不许被打法绕过」，不是「不许这场结束」；收尾阶段再拒，
//    换来的不是强度而是本体抛异常、玩家卡死。
//    这与无极搜索防移除补丁的闸门是同一个道理（见 project_gujie_mod 记忆：
//    「防移除必须放行战斗收尾，两刀都要先判 IsEnding / IsOverOrEnding」）——
//    同一类 bug 换了个位置又出现一次。
//
//  ── 不加这个闸门的一处例外 ──
//    `GuZunzheFinalLock`（尊者四重锁血）**故意**不拦这个口子：
//    它另有 `ShouldStopCombatFromEnding() => !VictoryUnlocked`，
//    没解锁时根本不会让战斗进入收尾，所以不存在上面那条递归死锁；
//    若在这里放行，反而会破坏「四道锁全破才算胜利」的设计。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuCombatEndGate
{
    /// <summary>
    /// 战斗已进入收尾或已结束 ⇒ 所有一切「拒绝死亡」的效果必须放行，否则本体重试 10 次后
    /// 抛 InvalidOperationException，战斗结束流程中断（玩家表现为卡在结束回合）。
    /// 取不到 CombatManager 时按「不放行」处理（保守：宁可少放行，也不在正常战斗中误放行）。
    /// </summary>
    internal static bool AllowDeathForCombatEnd
    {
        get
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                if (cm is null) return false;
                return cm.IsOverOrEnding;   // IsEnding || !IsInProgress（本体 CombatManager.cs:222）
            }
            catch { return false; }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  ★2026-12-15 第190轮：新增**第二个**闸门，专给「死亡之后还要往战场加东西」的效果用。
    //
    //  【为什么上面那道闸不能直接拿来拦分裂】
    //    AllowDeathForCombatEnd 的本意是「收尾时不许拒死」（见本文件头部事故实录），
    //    但它顺带把**已经在进行的分裂**也一起取消了 ⇒ 用户报的现象：
    //      「怪物被灾厄和消亡杀死不会分裂」。
    //    链路：灾厄 DoomPower.DoomKill 走 Kill(force:false)（DoomPower.cs:52）先把血清 0
    //      ⇒ 此刻怪**还没被移出 Enemies**（移除在 CreatureCmd.cs:756-763）
    //      ⇒ CombatManager.IsCombatEnding 已真 ⇒ IsOverOrEnding 真
    //      ⇒ ShouldDie 正确放行死亡（这条**必须保留**，否则本体重试 10 次抛异常）
    //      ⇒ 本体走真死亡分支回调 AfterDeath(wasRemovalPrevented:false)（CreatureCmd.cs:751）
    //      ⇒ 我方 GuTianDao.AfterDeath 被本闸门早退 ⇒ 分裂没了。
    //    伤害杀死能分裂，是因为那一发打完战斗还没进收尾，闸门还没开（实机 9790/9793 行有分裂日志）。
    //
    //  【这条新闸的口径】只在**这场真的不在了**（没有战斗 / 回合循环已结束）时才拦加怪。
    //    IsEnding 那一段（正在收尾动画）**不拦** —— 官方自己就是这么干的：
    //    InfestedPower.AfterDeath（InfestedPower.cs:21-36）在死亡回调里直接
    //    `await CreatureCmd.Add(wriggler, ...)` 往战场塞繁育体，且它自己还
    //    `ShouldStopCombatFromEnding() => true`（:51）。⇒ 收尾窗口内建怪是本体认可的做法。
    //  【取不到 CombatManager 时按「已结束」处理】＝保守，绝不因取不到而乱加怪。
    //    （与上面那道闸相反，因为上面是"放行死亡"这种偏安全的方向，这里是"往战场加东西"。）
    // ─────────────────────────────────────────────────────────────────────────
    internal static bool CombatTrulyOver
    {
        get
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                if (cm is null) return true;
                return !cm.IsInProgress;   // 本体 CombatManager.cs:167
            }
            catch { return true; }
        }
    }
}
