#nullable disable
// 沉睡类 Power 归属怪族守卫（R1072 / 2026-12-27 / 错号 E-937）
//
// ── 现场（用户 godot.log 实证，不是猜）──
//   [ERROR] Combat #1 turn loop died while its combat is in progress; the combat is stuck
//       until the room is restarted:
//       System.InvalidCastException: Unable to cast object of type
//         'MegaCrit.Sts2.Core.Models.Monsters.SludgeSpinner'
//         to type 'MegaCrit.Sts2.Core.Models.Monsters.LagavulinMatriarch'.
//     at MegaCrit.Sts2.Core.Models.Powers.AsleepPower.AfterDamageReceived(...)
//     at MegaCrit.Sts2.Core.Models.Powers.DemisePower.AfterSideTurnEnd(...)   ← 敌方回合结束时结算
//   另一条（同一根因，只是从玩家侧触发）：
//     at ...AsleepPower.AfterDamageReceived ← GuTongShengPower.AfterDamageReceived
//   现场还看到： [守常驻] AsleepPower 被降层 2→1（owner=SLUDGE_SPINNER …）
//     ⇒ 有别的模组把本体「沉睡(AsleepPower)」挂到了淤泥旋螺身上。
//
// ── 根因 ──
//   本体 AsleepPower / SlumberPower 是**只给某一只怪用**的 Power，方法体里直接硬转：
//     AsleepPower.AfterDamageReceived : (LagavulinMatriarch)base.Owner.Monster
//     AsleepPower.AfterSideTurnEnd    : (LagavulinMatriarch)base.Owner.Monster
//     SlumberPower.AfterDamageReceived: (SlumberingBeetle)base.Owner.Monster
//     SlumberPower.AfterSideTurnEnd   : (SlumberingBeetle)base.Owner.Monster
//   一旦这个 Power 出现在**别的怪**身上（第三方模组/仙元抽奖/全遗物动作会这么做），
//   每次受伤、每次敌方回合结束都抛 InvalidCastException：
//     · 抛在 Hook 链里 ⇒ 上层 await 的 Task faulted ⇒ 战斗回合循环 Task 死
//       ⇒ 「点结束回合没反应」「出牌后卡住」，日志原话 the combat is stuck until the room is restarted。
//
// ── 修法（只碰「不属于这只怪的沉睡 Power」，不改任何数值/规则）──
//   给这 4 个方法挂 Prefix：Owner.Monster 不是该 Power 指定的怪时，跳过本体（本体那段一定是崩的），
//   改成本模组的等效兜底：
//     · 伤害后：直接移除这个无处安放的沉睡 Power（避免它一直挂在身上、每次挨打都崩）；
//     · 回合结束：自减 1 层，减到 0 移除（等价于本体的「睡醒」流程，只是没有唤醒动画/招式）。
//   Owner.Monster 正好是 LagavulinMatriarch / SlumberingBeetle 时 **原样放行**，本体行为一字不改。
//
// 说明：本文件不注册任何 [HarmonyPatch] 类，全部由 Attach(harmony) 手工挂，
//       因此不需要进 ModEntry 的 Group1/Group2 白名单。
#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>本体「沉睡」类 Power 被挂到非原属怪身上时的强转崩溃守卫。</summary>
internal static class GuVanillaPowerCastGuard
{
    internal static int Patched;
    internal static int Failed;
    internal static int GuardedHits;

    private static int _logged;

    // ★R1077（2026-12-27）：把守卫从「沉睡两个」扩到**本体所有把 Owner.Monster 硬转成某只怪的 Power**。
    //   取证：_decomp_sts2\...\Models\Powers 下 grep `(X)Owner.Monster` 只剩这 5 个文件：
    //     AsleepPower(4 处)/SlumberPower(2 处) —— 上面单独写了带语义兜底的 Prefix；
    //     FlutterPower.AfterDamageReceived→ThievingHopper、RavenousPower.AfterDeath→CorpseSlug、
    //     ShriekPower.AfterDamageReceived→TerrorEel —— 这三个只是状态开关/自晕，跳过不影响玩家侧结算。
    //   这些 Power 一旦被挂到**别的怪**身上（第三方模组/仙元抽奖/全遗物动作/守常驻回灌都会这么干），
    //   每次 Hook 触发都抛 InvalidCastException ⇒ 回合循环 Task 死 ⇒ 点结束回合没反应（现场 E-940）。
    private static readonly (Type power, string method, Type monster)[] Extras =
    {
        (typeof(FlutterPower),  nameof(PowerModel.AfterDamageReceived), typeof(ThievingHopper)),
        (typeof(RavenousPower), nameof(PowerModel.AfterDeath),          typeof(CorpseSlug)),
        (typeof(ShriekPower),   nameof(PowerModel.AfterDamageReceived), typeof(TerrorEel)),
    };

    private static readonly Dictionary<string, Type> _expect = new();

    internal static void Attach(Harmony harmony)
    {
        int ok = 0, fail = 0;
        try
        {
            ok += Try(harmony, typeof(AsleepPower), "AfterDamageReceived", nameof(Prefix_AsleepDamage), ref fail);
            ok += Try(harmony, typeof(AsleepPower), "AfterSideTurnEnd", nameof(Prefix_AsleepSideTurnEnd), ref fail);
            ok += Try(harmony, typeof(SlumberPower), "AfterDamageReceived", nameof(Prefix_SlumberDamage), ref fail);
            ok += Try(harmony, typeof(SlumberPower), "AfterSideTurnEnd", nameof(Prefix_SlumberSideTurnEnd), ref fail);
            foreach (var (power, method, monster) in Extras)
                ok += TryGeneric(harmony, power, method, monster, ref fail);
            Patched = ok;
            Failed = fail;
            GD.Print($"[怪族守卫] 沉睡类 Power 归属守卫已挂 {ok} 处（失败 {fail}）—— AsleepPower/SlumberPower 在非原属怪身上不再强转崩溃");
        }
        catch (Exception e)
        {
            GD.PrintErr("[怪族守卫] 挂载异常（已吞）: " + e.Message);
        }
    }

    private static int Try(Harmony harmony, Type type, string methodName, string prefixName, ref int fail)
    {
        try
        {
            var target = AccessTools.Method(type, methodName);
            if (target == null)
            {
                fail++;
                GD.PrintErr($"[怪族守卫] 找不到方法 {type.Name}.{methodName}");
                return 0;
            }
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GuVanillaPowerCastGuard), prefixName));
            return 1;
        }
        catch (Exception e)
        {
            fail++;
            GD.PrintErr($"[怪族守卫] 挂 {type.Name}.{methodName} 失败: {e.Message}");
            return 0;
        }
    }

    private static int TryGeneric(Harmony harmony, Type type, string methodName, Type monster, ref int fail)
    {
        try
        {
            var target = AccessTools.Method(type, methodName);
            if (target == null)
            {
                fail++;
                GD.PrintErr($"[怪族守卫] 找不到方法 {type.Name}.{methodName}");
                return 0;
            }
            _expect[type.Name + "." + methodName] = monster;
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(GuVanillaPowerCastGuard), nameof(Prefix_AnyWrongMonster)));
            return 1;
        }
        catch (Exception e)
        {
            fail++;
            GD.PrintErr($"[怪族守卫] 挂 {type.Name}.{methodName} 失败: {e.Message}");
            return 0;
        }
    }

    /// <summary>通用前缀：本体硬转的那只怪和实际 owner 不一致 ⇒ 跳过本体（本体那段必定抛强转）。</summary>
    private static bool Prefix_AnyWrongMonster(PowerModel __instance, MethodBase __originalMethod, ref Task __result)
    {
        try
        {
            if (__instance == null || __originalMethod == null) return true;
            var key = __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name;
            if (!_expect.TryGetValue(key, out var expected) || expected == null) return true;
            var monster = __instance.Owner?.Monster;
            if (monster is not null && expected.IsInstanceOfType(monster)) return true;
            __result = Task.CompletedTask;
            NoteHit(__instance, expected.Name, "跳过（非原属怪）");
            return false;
        }
        catch
        {
            return true;
        }
    }

    // ───────────────────── 四个 Prefix ─────────────────────
    // 返回 false = 跳过本体（本体必然在非原属怪身上崩），并用 __result 给出等效 Task。

    private static bool Prefix_AsleepDamage(PowerModel __instance, Creature target, DamageResult result, ref Task __result)
    {
        if (OwnerIs<LagavulinMatriarch>(__instance)) return true;
        __result = Task.CompletedTask;
        if (target == __instance.Owner && result.UnblockedDamage != 0)
            _ = DropAsync(__instance, "AsleepPower");
        return false;
    }

    private static bool Prefix_AsleepSideTurnEnd(PowerModel __instance, ref Task __result)
    {
        if (OwnerIs<LagavulinMatriarch>(__instance)) return true;
        __result = TickAsync(__instance, "AsleepPower");
        return false;
    }

    private static bool Prefix_SlumberDamage(PowerModel __instance, Creature target, DamageResult result, ref Task __result)
    {
        if (OwnerIs<SlumberingBeetle>(__instance)) return true;
        __result = Task.CompletedTask;
        if (target == __instance.Owner && result.UnblockedDamage != 0)
            _ = TickAsync(__instance, "SlumberPower");
        return false;
    }

    private static bool Prefix_SlumberSideTurnEnd(PowerModel __instance, ref Task __result)
    {
        if (OwnerIs<SlumberingBeetle>(__instance)) return true;
        __result = TickAsync(__instance, "SlumberPower");
        return false;
    }

    // ───────────────────── 兜底实现 ─────────────────────

    private static bool OwnerIs<T>(PowerModel power) where T : MonsterModel
    {
        try { return power != null && power.Owner?.Monster is T; }
        catch { return false; }
    }

    /// <summary>睡着但本体里没有这只怪：直接摘掉这个 Power（不摘就每次挨打都崩一次）。</summary>
    private static async Task DropAsync(PowerModel power, string tag)
    {
        try
        {
            if (power == null) return;
            NoteHit(power, tag, "伤害后移除");
            await PowerCmd.Remove(power);
        }
        catch (Exception e)
        {
            GD.PrintErr($"[怪族守卫] {tag} 移除失败（已吞）: {e.Message}");
        }
    }

    /// <summary>睡着但本体里没有这只怪：按本体节奏自减，减到 0 移除（没有唤醒招式可用）。</summary>
    private static async Task TickAsync(PowerModel power, string tag)
    {
        try
        {
            if (power == null) return;
            NoteHit(power, tag, "回合结束自减");
            if (power.Amount <= 1) { await PowerCmd.Remove(power); return; }
            await PowerCmd.Decrement(power);
            if (power.Amount <= 0 && power.Owner != null) await PowerCmd.Remove(power);
        }
        catch (Exception e)
        {
            GD.PrintErr($"[怪族守卫] {tag} 自减失败（已吞）: {e.Message}");
        }
    }

    private static void NoteHit(PowerModel power, string tag, string what)
    {
        GuardedHits++;
        var ownerName = "?";
        try { ownerName = power.Owner?.Monster?.GetType().Name ?? "?"; } catch { }
        if (_logged < 8)
        {
            _logged++;
            GD.Print($"[怪族守卫] {tag} 挂在非原属怪 {ownerName} 上 —— 已接管（{what}，累计 {GuardedHits} 次）");
        }
        try
        {
            GuBattleSelfHeal.LogJsonl("cast_guard", tag + "@" + ownerName + ":" + what);
        }
        catch { }
    }
}
