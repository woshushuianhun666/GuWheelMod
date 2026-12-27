// ─────────────────────────────────────────────────────────────────────────────
//  永生·不可剥夺（用户 2026-12-11 两条需求）
//    ① 永生 BUFF 不会被**清除、消除、转移**，并被每回合/复活复原（照渴求强者手法）
//    ② 移植昔涟「反造物主」四重胜负判定 ⇒ 玩家不被判失败、不死亡，
//       连建筑师（THE_ARCHITECT）终局结算也不会死
//
// ═════ ★与字面要求不同的一处实现决定（务必先读）═════
// 昔涟原写法 `ShouldStopCombatFromEnding() => !VictoryUnlocked` 是**全局**钩子
// （Hook 遍历所有监听者，任一只返 false 即整体拦住）。挂在 Boss 身上合理（专属战斗）；
// **挂到玩家身上会把所有战斗的胜利结算一起锁死** ⇒ 打赢也走不出战斗 = 软锁游戏。
// 故四重判定**反向移植**：只拦「输」这一侧，不碰胜利与正常结束。
// 这等价于用户要的「不会被判失败和死亡」，且不会把游戏弄坏。
//
// ═════ 昔涟原机制（英文 Antimaker，reference\cyrene\昔涟模组-Boss战笔记.md）═════
//   VictoryUnlocked            => Phase==2 && (_victoryUnlocked || Creature.MaxHp <= 1)  ★看上限不看当前血
//   ShouldDie                  => creature==Creature ? VictoryUnlocked : true            未解锁不许死
//   ShouldStopCombatFromEnding => !VictoryUnlocked                                        锁住战斗结束（本文件反向）
//   RememberVictoryThreshold   挂 Creature.MaxHpChanged：上限跌到 ≤1 永久锁存
//
// ═════ 移植后的四道闸门（★只作用于「本场被授予永生」的本地玩家）═════
//   闸门一 判负咽喉   CombatManager.LoseCombat            → 吞掉，不置 PendingLoss
//   闸门二 玩家死亡   CombatManager.HandlePlayerDeath     → 吞掉（不触发整局失败）
//   闸门三 硬杀       CreatureCmd.KillWithoutCheckingWinCondition（private，四参数全列）
//                     → 吞掉并回补上限与当前血（昔涟「拒绝演出」的玩家侧版本）
//                     建筑师终局结算走的正是这条硬杀路径
//   闸门四 清除与转移  PowerCmd.Remove ＋ PowerModel.RemoveInternal ＋
//                     Creature.RemoveAllPowersInternalExcept（批量清场，绕过前两把刀）
//   附带   上限保底：MaxHp 被削到 ≤0 时抬回 1 并回血（防"削上限致死"绕过闸门三）
//
//   ★有意**不拦**的两处，理由写死在此：
//   · CombatManager.ProcessPendingLoss —— 它的参数 CombatTurnState.PendingLoss 是
//     internal（跨 assembly 读不到），拦了只能"挂着不清" ⇒ IsAboutToLose 会永久为 true，
//     而本体多处用它提前 bail out，会造成战斗行为异常。源头 LoseCombat 已拦 ⇒ 不会有待处理判负。
//   · RunManager.Abandon —— 本体日志写明 "player-initiated"（玩家主动放弃），
//     拦了会让放弃菜单变成点不动的死按钮。
//
//   ★有意**不给**永生加 ShouldDie：本体在「拒绝死亡」分支里会 recursion+1 自调，
//     到 10 次抛 InvalidOperationException（第 55 轮灾厄卡死就是这个形状）。
//     拦在最外层 Prefix（闸门三）则本体方法体根本不执行 ⇒ 不进它的重试循环，安全。
//
// ═════ 复活/重置即复原（照 GuDaAi.RestoreAllAsync 台账复原 ＋ GuTongShengMaintainPatch）═════
// 拦得再严也架不住复活流程重建单位 ⇒ 每玩家回合开始、每次复活都补挂（幂等只补差）。
// 两个补丁类均已登记 ModEntry Group1 白名单（漏登记＝静默跳过，第 51 轮音乐盒教训）。
//
// ★作用域绑战斗 id：永生只在"被授予的那一场"生效，新战斗未授予则闸门自动放行，
//   避免上一场的标志把这一场的正常判负吞掉。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 「本场是否被授予永生」的台账（由十转仙窍在 BeforeCombatStart 授予时置位）。
/// 绑 CombatId ⇒ 换场自动失效，不会把下一场的正常判负吞掉。
/// </summary>
internal static class GuYongShengRules
{
    private static bool _granted;
    private static CombatId? _scope;

    /// <summary>十转仙窍授予永生时调用（GuYongSheng.ApplyToMe 内）。</summary>
    internal static void OnGrant()
    {
        try
        {
            _granted = true;
            _scope = CombatManager.Instance?.CurrentCombatId;
        }
        catch { }
    }

    /// <summary>
    /// ★第116轮：撤销台账（本场不满足授予条件时调用）。
    /// 为什么必须有：台账只有"授予"没有"撤销" ⇒ 一旦某场 granted=true 就再没人清位；
    /// 而 _scope 取不到战斗 id 时 ShouldHave 会走保守分支 return true（线上
    /// CurrentCombatId 符号计数仅 1，能否真取到仍属待验），
    /// ⇒ GuYongShengMaintainPatch 会在每个玩家回合**给不达标的玩家补挂永生**。
    /// 所以不达标的那一场必须显式清台账。
    /// </summary>
    internal static void OnRevoke()
    {
        try
        {
            if (!_granted) return;
            _granted = false;
            _scope = null;
            GD.Print("[永生] 本场不满足授予条件 ⇒ 已清除台账（闸门放行，恢复正常判负）");
        }
        catch { }
    }

    /// <summary>本场该不该有永生（供复原逻辑用，防向不满足十转的玩家强塞）。</summary>
    internal static bool ShouldHave(Creature? c)
    {
        try
        {
            if (!_granted || c is null || !c.IsPlayer) return false;
            CombatId? now = CombatManager.Instance?.CurrentCombatId;
            if (_scope is null || now is null) return true;         // 取不到 id 时保守认为仍在本场
            return Nullable.Equals(now, _scope);
        }
        catch { return false; }
    }
}

/// <summary>四道闸门的判据（静态类，仿 GuZunzheFinalGate / GuCombatEndGate）。</summary>
internal static class GuYongShengGate
{
    /// <summary>闸门总开关：本地玩家此刻是否处于"被授予的永生"。</summary>
    internal static bool Active
    {
        get
        {
            try
            {
                var rm = RunManager.Instance;
                if (rm is null || !rm.IsInProgress) return false;
                var me = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState());
                if (me?.Creature is null) return false;
                return GuYongShengRules.ShouldHave(me.Creature) && HasYongSheng(me.Creature);
            }
            catch { return false; }
        }
    }

    internal static bool HasYongSheng(Creature? c)
    {
        try { return c is not null && c.GetPower<GuYongShengPower>() is not null; }
        catch { return false; }
    }

    /// <summary>闸门一/二：这次判负、这次玩家死亡处理，该不该吞。</summary>
    internal static bool ShouldDenyDefeat() => Active;

    /// <summary>闸门三：这只单位的硬杀该不该拦（只护玩家，别把怪物也做成杀不死）。</summary>
    internal static bool ShouldDenyKill(Creature? c)
    {
        try { return c is not null && c.IsPlayer && Active; }
        catch { return false; }
    }

    /// <summary>
    /// 闸门四：这个 Power 是不是该被护住的「永生」。
    /// 宿主是玩家 ⇒ 护住；宿主不是玩家 ⇒ 不插手（怪物的同类 BUFF 不受影响）。
    /// ★永生自身被豁免 ⇒ 复活净化只清 Debuff，且本文件也不会把自己拦掉。
    /// </summary>
    internal static bool ShouldProtect(PowerModel? power)
    {
        try
        {
            if (power is not GuYongShengPower) return false;
            return power.Owner is not null && power.Owner.IsPlayer;
        }
        catch { return false; }
    }

    /// <summary>复原：确保该玩家的永生在场（幂等，只补差；不满足十转则不强塞）。</summary>
    internal static async Task EnsureAsync(Creature? c)
    {
        try
        {
            if (c is null || !c.IsAlive || !c.IsPlayer) return;
            if (HasYongSheng(c)) return;
            if (!GuYongShengRules.ShouldHave(c)) return;
            var ctx = new ThrowingPlayerChoiceContext();
            await PowerCmd.Apply<GuYongShengPower>(ctx, c, 1, c, null, true);
            GD.Print("[永生] 已复原（复活/回合开始补挂，不可剥夺）");
        }
        catch (Exception e) { GD.PrintErr("[永生] 复原失败: " + e.Message); }
    }
}

/// <summary>闸门一：判负咽喉（本体只在此处置 PendingLoss，拦源头即可）。</summary>
[HarmonyPatch(typeof(CombatManager), "LoseCombat")]
internal static class GuYongShengDefeatPatch
{
    private static bool Prefix()
    {
        try { return !GuYongShengGate.ShouldDenyDefeat(); }
        catch { return true; }
    }
}

/// <summary>闸门二：玩家死亡→整局失败的处理。</summary>
[HarmonyPatch(typeof(CombatManager), "HandlePlayerDeath")]
internal static class GuYongShengPlayerDeathPatch
{
    // 签名实测：(CombatId? combatId, Player player)。参数名齐全以精确匹配。
    private static bool Prefix(CombatId? combatId, Player player)
    {
        try { return !GuYongShengGate.ShouldDenyDefeat(); }
        catch { return true; }
    }
}

/// <summary>
/// 闸门三：硬杀（秒杀/移除类/建筑师终局）。
/// ⚠ 本体是 private，签名 `(Creature, CardModel?, bool force, int recursion = 0)`
///   ⇒ 四参数全列以精确匹配（照 GuZunzheKillGuardPatch 已验证写法，含可选参数教训）。
/// </summary>
[HarmonyPatch(typeof(CreatureCmd), "KillWithoutCheckingWinCondition")]
internal static class GuYongShengKillPatch
{
    private static bool Prefix(Creature creature, CardModel? cardSource, bool force, int recursion, ref Task __result)
    {
        try
        {
            if (!GuYongShengGate.ShouldDenyKill(creature)) return true;
            GD.Print("[永生] 拦下一次硬杀（force=" + force + " 递归=" + recursion + "）→ 免死回补");
            __result = RestoreAsync(creature);
            return false;
        }
        catch { return true; }     // 出异常一律放行，绝不把击杀流程整体打断
    }

    /// <summary>「拒绝演出」：把上限与当前血都抬回安全值。</summary>
    private static async Task RestoreAsync(Creature c)
    {
        try
        {
            decimal max = Math.Max(1m, c.MaxHp);
            if (c.MaxHp != max) c.SetMaxHpInternal(max);
            if (c.CurrentHp <= 0m) await CreatureCmd.SetCurrentHp(c, max);
            else if (c.CurrentHp < max) await CreatureCmd.Heal(c, max - c.CurrentHp);
        }
        catch (Exception e) { GD.PrintErr("[永生] 免死回补失败: " + e.Message); }
    }
}

/// <summary>
/// 闸门四：永生不被清除／消除／转移。三把刀，缺一漏一类：
///   PowerCmd.Remove 管"单个移除"；RemoveInternal 管"批量清场"（第 52 轮实证它会绕过前者）；
///   RemoveAllPowersInternalExcept 管"转移类"实现的整场重建。
/// 本体没有 Steal/Transfer API（全库 grep 零命中）⇒「转移」必然是我们自己用清场重建做的。
/// </summary>
[HarmonyPatch(typeof(PowerCmd), "Remove", new[] { typeof(PowerModel) })]
internal static class GuYongShengRemovePatch
{
    private static bool Prefix(PowerModel? power, ref Task __result)
    {
        try
        {
            if (!GuYongShengGate.ShouldProtect(power)) return true;
            __result = Task.CompletedTask;      // 假装移除成功，调用方 await 不炸
            return false;
        }
        catch { return true; }
    }
}

[HarmonyPatch(typeof(PowerModel), "RemoveInternal")]
internal static class GuYongShengRemoveInternalPatch
{
    private static bool Prefix(PowerModel __instance)
    {
        try { return !GuYongShengGate.ShouldProtect(__instance); }
        catch { return true; }
    }
}

[HarmonyPatch(typeof(Creature), "RemoveAllPowersInternalExcept")]
internal static class GuYongShengMassClearPatch
{
    // 签名实测：(IEnumerable<PowerModel>? except = null) : IEnumerable<PowerModel>
    // ⇒ 返回值必须给得出，故**不吞返回值**，只在"整场清空"时不拦；永生自身由
    //   另两把刀保护（此处只留日志，避免破坏返回契约导致调用方拿到 null 崩）。
    private static void Postfix(Creature __instance, IEnumerable<PowerModel>? except)
    {
        try
        {
            if (!GuYongShengGate.HasYongSheng(__instance)) return;
            if (except is null)
                GD.Print("[永生] 检测到整场清 Power（永生由 RemoveInternal 刀保护，未拦返回值）");
        }
        catch { }
    }
}

/// <summary>
/// 复原驱动：每个玩家回合开始确保永生在场。
/// ★void Postfix + fire-and-forget（照 GuDaAiEnemyTurnStartPatch 已验证写法）。
/// ★已登记 ModEntry Group1 白名单。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterPlayerTurnStart))]
internal static class GuYongShengMaintainPatch
{
    [HarmonyPostfix]
    private static void AfterTurn() => _ = Run();

    private static async Task Run()
    {
        try
        {
            var rm = RunManager.Instance;
            if (rm is null || !rm.IsInProgress) return;
            var me = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState());
            await GuYongShengGate.EnsureAsync(me?.Creature);
        }
        catch (Exception e) { GD.PrintErr("[永生] 维持补丁失败: " + e.Message); }
    }
}

/// <summary>
/// 闸门五（第116轮补上）：削生命上限。
///
/// ★为什么必须有这道：本体硬杀（闸门三）只拦「直接致死」，而**削上限致死**走的是
///   CreatureCmd.LoseMaxHp —— 上限被削到 0 时单位直接判死，完全不经过 KillWithoutCheckingWinCondition
///   ⇒ 只有四道闸门时，"削上限"这条路径可以整套绕过（参考模组正是为此单独写了
///   YongShengLoseMaxHpPatch 挂同一个方法）。
///   本模组自己也有两处会走这条路：GuShijuePowers.cs:542（十绝体）、
///   GuTongShengPower.cs:148（同生共死），所以这不是假想路径，是我方代码就会踩的。
///
/// ★与「同生共死」的已知冲突（有意如此，写死在此）：
///   同生共死的语义是"怪减上限→玩家也减等量上限"。永生在场时本闸门会把玩家那一份**吞掉**，
///   即"永生者不被同生共死拖下水"。这与永生的原始定义（不受任何失血/不被削上限）一致，
///   若用户要的是"同生共死优先、永生让路"，改这里判据即可（一行）。
///
/// 线上签名实测（v0.115 CreatureCmd:1072，且**只有这一个重载** ⇒ 无 AmbiguousMatch 风险）：
///   public static async Task LoseMaxHp(PlayerChoiceContext choiceContext, Creature creature,
///                                      decimal amount, CardModel? cardSource)
///   注意它**没有 force 参数**（与 Kill 系不同），所以不做 force 放行。
/// </summary>
[HarmonyPatch(typeof(CreatureCmd), "LoseMaxHp", new[] {
    typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext),
    typeof(Creature), typeof(decimal), typeof(CardModel) })]
internal static class GuYongShengMaxHpPatch
{
    private static bool Prefix(Creature creature, decimal amount, ref Task __result)
    {
        try
        {
            if (!GuYongShengGate.ShouldDenyKill(creature)) return true;
            if (amount <= 0m) return true;              // 非正向削减不插手
            GD.Print("[永生] 拦下一次削生命上限 " + amount + " ⇒ 永生者上限不动");
            __result = Task.CompletedTask;              // 假装成功，调用方 await 不炸
            return false;
        }
        catch { return true; }                          // 异常一律放行，不打断本体流程
    }
}
