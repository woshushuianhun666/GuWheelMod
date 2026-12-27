// ★★ 第117轮（2026-12-13）：把「胜负判定」守卫接到本体**真正调用**的那个重载上。
//
// ── 为什么必须新写这一层（反编译线上 sts2.dll v0.115 实证，非推测）──
// 本体的 CombatManager 里 `CheckWinCondition` 有**两个**重载：
//
//   CM2.cs:1476  public  async Task<bool> CheckWinCondition()
//                  └─ :1483  return await CheckWinCondition(turnState);   // 只是转发壳子
//   CM2.cs:1490  private async Task<bool> CheckWinCondition(CombatTurnState turnState)
//                  └─ 真正干活的：PendingLoss→ProcessPendingLoss；
//                     IsCombatEnding→await EndCombatInternal(turnState)
//
//   而**全库调用点实测**（grep 反编译件 CM2.cs）：
//     :860 / :877 / :1154 / :1529 / :1672 / :1693 / :1705  ← 7 处**全部**是
//     `CheckWinCondition(turnState)`，即**私有带参重载**；
//     公开无参版本体内部**零调用点**。
//
//   ⇒ 我方 `GuZunzheWinCheckGuardPatch` 用
//     `[HarmonyPatch(typeof(CombatManager), nameof(CombatManager.CheckWinCondition), new Type[0])]`
//     精确锁在**无参公开版**上 ⇒ 就算登记进白名单、补丁真装上了，
//     也**一次都不会触发** ⇒「胜负判定提前结束」依然拦不住。
//
//   这与**第34轮**栽过的坑是同一个（当时的注释还在 GuZunzheFinalLock.cs:281-285：
//   「实测本体走私有重载 EndCombatInternal(CombatTurnState)，无参版本全库无调用点
//     ⇒ 原来的守卫等于没挂」）——第34轮靠改用 CheckWinCondition 绕过了死重载，
//   但**没意识到 CheckWinCondition 自己也是同样的双重载结构**。同一个坑换了个方法重演。
//
// ── 为什么用反射补挂，而不是再写一个 [HarmonyPatch] 类 ──
// `CombatTurnState` 是本体程序集里的 **internal sealed class**（CTS.cs:21，
//   namespace MegaCrit.Sts2.Core.Combat），我方独立 assembly **无法 `typeof` 它**，
//   所以没法在属性里写 `new[] { typeof(CombatTurnState) }` 精确锁定私有重载。
//   ⇒ 只能在运行时反射拿到 MethodInfo，再用 Harmony.Patch 手工挂 Prefix。
//
//   ⚠ 不能图省事写成「只给方法名不给参数类型数组」——那样 Harmony 会把
//   **两个**同名重载全patch上，公开无参版被拦后会直接返回 false，
//   而它本来就是转发壳子，等于多加一层无意义的短路，还会让日志重复。
//
// ── 安全出口（必须保留，否则战斗永远退不出去）──
//   ① 玩家侧「即将战败」（PendingLoss 非空 ⇒ CombatManager.IsAboutToLose）一律**放行**。
//      私有重载第一件事就是 ProcessPendingLoss；把它一起吞掉会让待处理的战败悬空，
//      而且「挡战败」另有 GuYongSheng 那一套专门闸门，不在这里越权。
//   ② 本体认为「战斗已经结束/正在结束」⇒ 放行（收尾期合法摘人）。
//   ③ 判据异常 ⇒ 放行本体流程（catch 里 return true）。
#nullable enable
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 反射补挂层：把胜负判定 Prefix 挂到 <c>CombatManager.CheckWinCondition(CombatTurnState)</c>。
/// 由 <c>ModEntry.Initialize</c> 在 RestoreGroup&gt;=1 时调用 <see cref="Install"/>。
/// </summary>
internal static class GuZunzheWinCheckPrivatePatch
{
    private const string TurnStateTypeName = "MegaCrit.Sts2.Core.Combat.CombatTurnState";

    private static bool _installed;

    /// <summary>幂等安装：重复调用只装一次。</summary>
    internal static void Install(Harmony harmony)
    {
        if (_installed) return;

        try
        {
            var cmType = typeof(CombatManager);
            var turnStateType = cmType.Assembly.GetType(TurnStateTypeName, throwOnError: false);
            if (turnStateType is null)
            {
                GD.PrintErr("[蛊界尊者] 胜负锁补挂失败：本体里找不到 " + TurnStateTypeName
                            + "（版本可能已改结构）→ 本轮不补挂，改用公开重载兜底");
                return;
            }

            var target = AccessTools.Method(cmType, "CheckWinCondition",
                new[] { turnStateType })
                ?? cmType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                          .FirstOrDefault(m => m.Name == "CheckWinCondition"
                                               && m.GetParameters().Length == 1
                                               && m.GetParameters()[0].ParameterType == turnStateType);
            if (target is null)
            {
                GD.PrintErr("[蛊界尊者] 胜负锁补挂失败：找不到私有重载 CheckWinCondition("
                            + turnStateType.Name + ")");
                return;
            }

            var prefix = new HarmonyMethod(typeof(GuZunzheWinCheckPrivatePatch),
                nameof(PrefixPrivate));
            harmony.Patch(target, prefix: prefix);
            _installed = true;

            // 每次加载都打一行，实机排查「锁到底挂上没有」不用再猜。
            GD.Print("[蛊界尊者] 胜负锁已补挂到本体真正调用的私有重载 CheckWinCondition("
                     + turnStateType.Name + ")");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 胜负锁补挂异常（已跳过，不影响其他补丁）: " + e.Message);
        }
    }

    /// <summary>
    /// 私有重载的前置守卫：场上还有「受保护且胜利未解锁」的尊者 ⇒ 本场战斗不许结束。
    /// 只声明用到的形参（Harmony 按名字注入），不接 CombatTurnState 以免依赖 internal 类型。
    /// </summary>
    private static bool PrefixPrivate(CombatManager __instance, ref Task<bool> __result)
    {
        try
        {
            if (__instance is null) return true;

            // 安全出口①：玩家侧战败正在排队 → 放行，让本体正常处理。
            if (__instance.IsAboutToLose) return true;

            // 安全出口②：本体已认定战斗结束/正在结束 → 放行，别把收尾卡住。
            if (__instance.IsOverOrEnding) return true;

            if (!GuZunzheFinalGate.AnyProtectedAlive(__instance)) return true;

            GD.Print("[蛊界尊者] 拦下胜利判定（守护未破，战斗不许结束）");
            __result = Task.FromResult(false);
            return false;
        }
        catch
        {
            return true;                                    // 异常一律放行本体流程
        }
    }
}
