// 第42轮：int32 溢出兜底补丁（★技术保护，不改任何设计数值）
//
// 【为什么必须做这一层】
//   R42 实机卡死（2026-12-14 22:31 日志，16,268 行）复现：
//     · 全场共 108 处 `System.OverflowException: Value was either too large or too small for an Int32`
//     · 其中 106 处的栈顶都是这一行：
//         at AttackIntent.GetSingleDamage(IEnumerable`1 targets, Creature owner)
//     · 两条调用路径全是**渲染/UI 刷新**，不是伤害结算：
//         ① NCreature.OnFocus() → get_HoverTips_Patch2 → GetIntentDescription
//         ② CombatStateTracker.CallCombatStateChangedDeferred → NIntent.UpdateVisuals_Patch1
//            → GuXianDaoSingleAttackIntent.GetAnimation → GetTotalDamage → GetSingleDamage
//     · 异常冒到 `CombatManager+<ExecuteEnemyTurn>d__132` / `<StartTurn>d__102` /
//       `<EndEnemyTurn>d__113` / `<RunTurnLoopAfter>d__98` 这些状态机帧
//       ⇒ 回合推进被打断 ⇒ **战斗彻底不动 = 用户看到的「卡死」**。
//
// 【本体源码逐字（gameproj/src/Core/MonsterMoves/Intents/AttackIntent.cs:84-93）】
//     public int GetSingleDamage(IEnumerable<Creature> targets, Creature owner)
//     {
//         decimal num = DamageCalc();
//         Player me = LocalContext.GetMe(owner.CombatState);
//         if (me != null)
//         {
//             num = Hook.ModifyDamage(..., DamageCalc(), ValueProp.Move, ...);
//         }
//         return Math.Max(0, (int)num);      // ★ 这里：decimal→int 无饱和，超界直接抛
//     }
//   注意 `GetSingleDamage` 是 **非虚** 方法（`public int`，不是 virtual/abstract），
//   所以子类覆写不可行（我方 `GuXianDaoSingleAttackIntent : SingleAttackIntent` 也吃这条），
//   只能在 Harmony 层拦截。
//
// 【为什么用 Prefix 全接管而不是 Postfix 改返回值】
//   异常在方法**内部**抛出，Postfix 根本执行不到（原方法已经炸了，返回值不存在）。
//   必须 Prefix 接管、自己算、自己饱和、直接 return false 跳过原方法。
//   Prefix 内部逐字复刻本体逻辑（含 Hook.ModifyDamage 的完整 11 参调用），
//   只是把最后一行的 `(int)` 换成饱和转换 —— 语义等价，唯一差别是不抛异常。
//
// 【安全出口】
//   · 命中任何异常 → return true（放行原方法），绝不因我方补丁扩大故障面
//   · 只在 `damageCalc` 存在时接管；为 null 时同样 return true
//   · 饱和值取 int.MaxValue，仍是「一招必杀」量级，玩家体验不变
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 给本体 <see cref="AttackIntent.GetSingleDamage"/> 挂饱和转换，
/// 防止「伤害数字超过 int.MaxValue」时抛 OverflowException 打断回合状态机。
/// ★ 这是崩溃防护，不是数值修改：正常战斗（伤害 &lt; 21 亿）走的分支与本体完全一致。
/// </summary>
[HarmonyPatch(typeof(AttackIntent), nameof(AttackIntent.GetSingleDamage))]
public static class GuInt32OverflowGuardPatch
{
    /// <summary>同一声明周期内只打一条日志，避免每帧刷屏。</summary>
    private static bool _logged;

    /// <returns>false = 已接管并返回安全值；true = 放行本体原方法。</returns>
    [HarmonyPrefix]
    public static bool Prefix(AttackIntent __instance, IEnumerable<Creature> targets, Creature owner,
        ref int __result)
    {
        try
        {
            if (__instance?.DamageCalc is null || owner is null) return true;

            // ① 逐字复刻本体的伤害基数读取
            decimal num = __instance.DamageCalc();

            // ② 逐字复刻本体的修正钩子（11 参，与 AttackIntent.cs:90 完全一致）
            Player me = LocalContext.GetMe(owner.CombatState);
            if (me != null)
            {
                num = Hook.ModifyDamage(
                    me.RunState,
                    me.Creature.CombatState,
                    me.Creature,
                    owner,
                    __instance.DamageCalc(),
                    ValueProp.Move,
                    null,
                    null,
                    ModifyDamageHookType.All,
                    CardPreviewMode.None,
                    out IEnumerable<AbstractModel> _);
            }

            // ③ 与本体唯一的差别：饱和转换，不抛异常
            __result = Saturate(num);

            // 一旦真的截断了，说明数值确实爆表，留一条日志便于后续排查（只打一次）
            if (!_logged && num > int.MaxValue)
            {
                _logged = true;
                GD.Print("[蛊界溢出保护] 伤害数值 " + num.ToString("F0")
                    + " 超出 Int32 上限，已饱和为 " + int.MaxValue
                    + "（防止意图刷新抛异常卡死战斗）");
            }

            return false;
        }
        catch (Exception e)
        {
            // 任何异常都放行原方法，不让补丁本身成为新的故障源
            GD.PrintErr("[蛊界溢出保护] 接管失败（放行原逻辑）: " + e.Message);
            return true;
        }
    }

    /// <summary>decimal → int 饱和转换：负数归 0，超上限取上限。</summary>
    private static int Saturate(decimal v)
    {
        if (v <= 0m) return 0;
        if (v >= int.MaxValue) return int.MaxValue;
        return (int)v;
    }
}
