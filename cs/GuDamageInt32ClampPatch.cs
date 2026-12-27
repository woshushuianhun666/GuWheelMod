// ═══════════════════════════════════════════════════════════════════
//  R190：伤害结算路径的 Int32 溢出兜底（★技术保护，不改任何设计数值）
//
//  【实机事故（godot(5).log 2026-12-15，22,322 行，行 19985 逐字）】
//    [ERROR] Combat #3 turn loop died while its combat is in progress;
//            the combat is stuck until the room is restarted:
//    System.OverflowException: Value was either too large or too small for an Int32.
//       at System.Decimal.ToInt32(Decimal d)
//       at MegaCrit.Sts2.Core.Commands.CreatureCmd.GetDamageResults(
//              IRunState, ICombatState?, Creature, Decimal, ValueProp, Creature?, CardModel?, DamagePreviewTiming)
//       at MegaCrit.Sts2.Core.Commands.CreatureCmd+<Damage>d__13.MoveNext_Patch1(...)
//       at STS2RitsuLib.Combat.AttackHits.AttackHitHook.DamageAndAfterAttackHit(...)
//       at MegaCrit.Sts2.Core.Commands.Builders.AttackCommand+<ExecuteInternal>d__95.MoveNext_Patch1(...)
//       at GujieMap.GujieMapAdapter.<>c__DisplayClass14_0.<<BuildKillMove>g__OnPerform|0>d.MoveNext()
//       at XingsuMod.HumanityIntent.Run(MonsterModel monster)
//       at MegaCrit.Sts2.Core.Combat.CombatManager.ExecuteEnemyTurn(...)
//       at MegaCrit.Sts2.Core.Combat.CombatManager.RunTurnLoopAfter(Task previousTurnLoopTask)
//
//  ⇒ 用户看到的「战斗卡死、尊者不执行回合」＝**整个回合循环被这个异常炸死**。
//    本体自己写得很清楚："the combat is stuck until the room is restarted"。
//    上一条日志是 [尊者语音] MOVE:GUJIE_KILL_40831 ⇒ 正是尊者出招的那一击把它自己炸了，
//    此后尊者再无任何 move 日志（行 19983 之后全日志无该怪的招式记录）。
//
//  【为什么第 42 轮那道守卫没拦住】
//    R42 的 GuInt32OverflowGuardPatch 挂的是 AttackIntent.GetSingleDamage —— 那是
//    **意图/UI 显示路径**（hover tips、NIntent.UpdateVisuals）。
//    本次炸的是 **伤害结算路径**（CreatureCmd.GetDamageResults），两条路各有一套 (int) 强转，
//    前者管不到后者 ⇒ 同一类 bug 换了个位置第三次出现（同错误档案「同一根因换位置重演」条目）。
//
//  【溢出点（v0.115.0 反编译件 CreatureCmd.cs，方法体 494~597）】
//    :517 IntendedHpLoss   = (int)num            ← ★本次实机炸的就是这一行（栈帧落点）
//    :540 (int)amount2 == 0（wasFullyBlocked 判定）
//    :535 / :544 / :555-558 / :581-582 另有 5 处 (int)num / (int)num2
//    其中 num 来自**入参 damage**，amount2 来自 **Hook.ModifyHpLost 的返回值**
//    ⇒ 两处都可能被我方「道痕·劲大」这类翻倍类效果顶出 Int32。
//    实机场上血量已见 374970442 / 9313997（行 21229、21236），伤害上亿是常态。
//
//  【修法：两处一起钳，缺一不可】
//    ① Prefix 钳 GetDamageResults 的入参 damage（覆盖 num 那条链）；
//    ② Postfix 钳 Hook.ModifyHpLost 的返回值（覆盖 amount2 那条链）。
//    ★①必须 Prefix 改 ref 入参，不能 Postfix —— 异常在原方法**内部**抛，Postfix 执行不到。
//    ★②可以 Postfix，因为 ModifyHpLost 自己不抛（它返回 decimal，炸的是调用方）。
//
//  【上限取 1e9，不取 int.MaxValue】
//    与本体 Creature.SetMaxHpInternal（Creature.cs:516 `Math.Min((int)amount, 999999999)`）
//    以及 DynamicVar.BaseValue 的 999999999m 同一口径 ⇒ 不新造第二个上限体系。
//    10 亿仍然是一击必杀量级，玩家体验不变。
//
//  【安全出口】任何异常 ⇒ Prefix 返回 true 放行本体 / Postfix 不改值。
//    补丁本身绝不成为新的故障源。
//
//  ★★ 下面两个类名都**必须**登记进 ModEntry.cs Group1 白名单，
//     否则「装上但零触发」（第 40/51/53/34/121 轮均踩过）。
// ═══════════════════════════════════════════════════════════════════
#nullable enable
using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Hooks;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 钳住伤害结算入口 <c>CreatureCmd.GetDamageResults</c> 的入参，
/// 防止 decimal 伤害超 Int32 时方法内部 <c>(int)</c> 强转抛 OverflowException 炸掉回合循环。
/// ★只改入参、不接管逻辑：正常量级（小于 10 亿）走的是与本体完全一致的路径。
/// </summary>
[HarmonyPatch(typeof(CreatureCmd), "GetDamageResults")]
public static class GuDamageInt32ClampPatch
{
    /// <summary>与本体最大血量/道痕上限同口径（见文件头说明）。</summary>
    internal const decimal Ceiling = 1_000_000_000m;

    private static bool _logged;

    /// <returns>false 无用；始终 return true 放行本体，只是把入参钳到安全区。</returns>
    [HarmonyPrefix]
    public static bool Prefix(ref decimal damage)
    {
        try
        {
            if (damage > Ceiling)
            {
                decimal raw = damage;
                damage = Ceiling;
                if (!_logged)
                {
                    _logged = true;
                    GD.Print("[蛊界溢出保护] 伤害结算请求 " + raw.ToString("F0")
                        + " 超出 Int32，已钳到 " + Ceiling.ToString("F0")
                        + "（防止 OverflowException 把回合循环整个炸死）");
                }
            }
            else if (damage < 0m)
            {
                damage = 0m;   // 本体内部多处 (int) 后参与 ==0 判定，负数同样不该出现
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界溢出保护] 伤害钳位失败（放行原逻辑）: " + e.Message);
        }
        return true;   // 永远放行本体，本补丁只负责改入参
    }
}

/// <summary>
/// 钳住 <c>Hook.ModifyHpLost</c> 的返回值。
/// 该钩子返回值在 GetDamageResults 内部同样有 <c>(int)</c> 强转（:540 等），
/// 而我方「道痕·劲大」等翻倍类效果正是通过这个钩子生效 ⇒ 光钳入参不够。
/// 本体只有这一个重载（Hook.cs:1795），我方此前无人挂载。
/// </summary>
[HarmonyPatch(typeof(Hook), "ModifyHpLost")]
public static class GuHpLostClampPatch
{
    private static bool _logged;

    [HarmonyPostfix]
    public static void Postfix(ref decimal __result)
    {
        try
        {
            if (__result <= GuDamageInt32ClampPatch.Ceiling) return;   // 绝大多数情况：原值不动
            decimal raw = __result;
            __result = GuDamageInt32ClampPatch.Ceiling;
            if (!_logged)
            {
                _logged = true;
                GD.Print("[蛊界溢出保护] 血量削减修正后 " + raw.ToString("F0")
                    + " 超出 Int32，已钳到 " + GuDamageInt32ClampPatch.Ceiling.ToString("F0"));
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界溢出保护] 削减钳位失败（放行原值）: " + e.Message);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════
//  ★第191轮补：`Hook.ModifyDamage` —— 上一轮漏掉的第三个通道
//
//  【为什么 R190 那两道钳位没能救回「尊者多段攻击没有生效」】
//    R190 钳了两个地方：
//      ① `CreatureCmd.GetDamageResults` 的**入参** damage；
//      ② `Hook.ModifyHpLost` 的**返回值**。
//    但 `CreatureCmd.cs:309` 是另一条独立链：
//        decimal modifiedAmount = Hook.ModifyDamage(runState, combatState, originalTarget,
//                                                  dealer, amount, props, ...);
//        ...
//        decimal blockedDamage = creature.DamageBlockInternal(damageRemaining, props);
//        damageResult.IntendedHpLoss = (int)damageRemaining;
//    也就是说 `ModifyDamage` 返回的**巨值**会绕过 ①（它不是入参），
//    又还没经过 ②（它先变成 damageRemaining，减掉格挡后才轮到 ModifyHpLost）
//    ⇒ 中间这一段仍然能顶爆 `(int)damageRemaining`。
//
//  【R191 实机现场（godot.log，371,824 行）逐字】
//      `[蛊界尊者] 招式 <ID> 执行失败: Value was either too large or too small for an Int32.`
//    共 **359 处**，且**单段招与多段招一起中招**：
//      单段：HL_REVERSE_STRIKE(9)、HL_PUNISH(9)、HL_DOOMSDAY(9)、JY_SKY_WAR(5)
//      多段：KM_DOUBLE_N(21)、XX_COMBO_N_N(18)、YL_CRIT_ZERO_COMBO(6)
//    ⇒ 不是「多段逻辑写错」，而是**每一招在结算时都溢出**，
//      异常被 `GuZunzheRandomIntent.PerformCombined` 的逐段 try/catch 吞掉，
//      表现就是玩家说的「多段攻击没有生效」。
//
//  【修法】与 R190 同一口径（1e9，本体 SetMaxHpInternal 上限同值），
//    只钳上限、正常值原样返回 ⇒ 典型战斗路径与本体逐字节一致。
//    这是崩溃防护，不是数值修改（用户纪律：不自行加减数值）。
//  ⚠ 必须登记 ModEntry Group1 白名单，否则装上零触发。
// ═══════════════════════════════════════════════════════════════════
/// <summary>
/// 钳住 <c>Hook.ModifyDamage</c> 的返回值：伤害修正算出的 decimal 直接喂给
/// <c>CreatureCmd.Damage</c> 的 <c>(int)damageRemaining</c> 强转，
/// 超 Int32 就抛 OverflowException，整招被打断（R191 的 359 次失败）。
/// </summary>
[HarmonyPatch(typeof(Hook), "ModifyDamage")]
public static class GuModifyDamageClampPatch
{
    private static bool _logged;

    [HarmonyPostfix]
    public static void Postfix(ref decimal __result)
    {
        try
        {
            if (__result <= GuDamageInt32ClampPatch.Ceiling) return;   // 绝大多数情况：原值不动
            decimal raw = __result;
            __result = GuDamageInt32ClampPatch.Ceiling;
            if (!_logged)
            {
                _logged = true;
                GD.Print("[蛊界溢出保护] 伤害修正值 " + raw.ToString("F0")
                    + " 超出 Int32，已钳到 " + GuDamageInt32ClampPatch.Ceiling.ToString("F0")
                    + "（防止 (int) 强转抛异常导致整招打不出来）");
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界溢出保护] 伤害修正钳位失败（放行原值）: " + e.Message);
        }
    }
}

