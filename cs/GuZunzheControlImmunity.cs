// 尊者「免疫击晕 + 免疫封印（封属性 / 封攻击意图）」（2026-12-14 第41轮 用户需求原文：
//   「要为尊者免疫击晕和封属性和封攻击意图」）
//
// 【与第40轮的区分，别搞混】
//   第40轮（R40②）是**调研**赛尔号模组「击晕 / 封非攻击意图 / 封攻击意图」怎么实现，
//   参考卡牌「千秋龙威」「跪地求饶」，目的是让尊者**获得**这些控制能力。
//   第41轮（本轮）方向相反：让尊者**免疫**这些控制效果。
//
// ────────────────── 免疫击晕：为什么只能拦 StunInternal ──────────────────
// 全本体 3867 个 .cs 逐行检索 `StunInternal|CreatureCmd.Stun|new StunIntent` 的结果：
//   · `Creature.StunInternal(Func<IReadOnlyList<Creature>,Task> stunMove, string? nextMoveId)`
//     （Core/Entities/Creatures/Creature.cs:524，`public void`）—— **唯一真正落地击晕的方法**
//   · 唯一内部调用点：`CreatureCmd.cs:1014 creature.StunInternal(Wrapper, nextMoveId)`
//   · 另外 19 处全是 `await CreatureCmd.Stun(...)`（Whistle 卡、AsleepPower、BurrowedPower、
//     FlutterPower、ImbalancedPower、PlowPower、RavenousPower、ShriekPower、SlumberPower…）
//   ⇒ Harmony Prefix 拦 `Creature.StunInternal` 一处即全覆盖；且拦在方法入口，
//     顺带绕过首行 `if (Monster == null) throw new InvalidOperationException("Can't stun a player.")`
//     这条会直接抛异常的路径（游戏内若误对玩家调用不会炸）。
//
// 补充证据：grep 本体 `Hook.cs` / `AbstractModel.cs` 里的 `Stun|Seal|Disable`
//   **只命中 `ShouldDisableRemainingRestSiteOptions` 等无关项** ⇒ **本体不存在击晕免疫钩子**，
//   所以必须走 Harmony，纯 Power 做不到。
//
// ────────────────── 免疫封印：为什么放在 EternalGuard 的判定链里 ──────────────────
// 我方与赛尔号的封印类**全部是 Buff 类型**：
//   · 我方（GuSeerPowers.g.cs，均继承 GuDaoHenBuffPowerBase → Type => Buff）：
//       GuSeerAttackCardSealPower / GuSeerSkillCardSealPower / GuSeerStatusCardSealPower /
//       GuSeerBigAttackSealPower / GuSeerHeavenMartialSealPower / GuSeerPineSealPower /
//       GuSeerQuicksandSoulSealPower
//   · 赛尔号：SeerSealAttackPower / SeerSealAttributePower（`Type => (PowerType)0` = Buff，
//       `IsVisibleInternal => false`）
//   ⇒ 走「可见 Debuff 才免疫」那条分支判不出来（它们是 Buff、且多半不可见），
//     必须在 `GuZunzheEternalGuardPower.TryModifyPowerAmountReceived` 里**单独加一条**：
//     按 `GetType().Name` 含 "Seal" 判，命中即 `modifiedAmount = 0` 并返回 true。
//   ⇒ 用**类型名字符串**判的关键好处：不需要引用赛尔号程序集，
//     既覆盖我方 GuSeer*SealPower，也覆盖对方的 SeerSeal*Power。
//
//   该分支已并入 GuZunzheEternalGuard.cs，本文件只负责**击晕**这一半 + 公共判定工具。
#nullable enable
using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>尊者「控制免疫」公共判定。供击晕补丁与守护判定链共用。</summary>
internal static class GuZunzheControlImmunity
{
    /// <summary>
    /// 这是不是一条「封印 / 封属性 / 封攻击意图」类的 Power。
    /// 按类型名关键字判（不引用外部程序集），命中即视为需要免疫的控制类效果。
    /// </summary>
    internal static bool IsSealLike(string? typeName)
    {
        if (string.IsNullOrEmpty(typeName)) return false;
        // Seal 覆盖：我方 GuSeer*SealPower、赛尔号 SeerSealAttackPower / SeerSealAttributePower、
        //           任何第三方 *SealIntent / *SealPower
        if (typeName!.IndexOf("Seal", StringComparison.Ordinal) >= 0) return true;
        // 同义控制类（防第三方换个词）：封印/沉默/禁用
        if (typeName.IndexOf("Silence", StringComparison.Ordinal) >= 0) return true;
        if (typeName.IndexOf("Disable", StringComparison.Ordinal) >= 0) return true;
        return false;
    }

    /// <summary>目标是不是「该免疫控制的尊者」。</summary>
    internal static bool ShouldImmunize(Creature? c)
    {
        try { return GuZunzheGuard.IsZunzhe(c); }
        catch { return false; }
    }
}

/// <summary>
/// 免疫击晕：拦 `Creature.StunInternal` 的方法入口，尊者直接跳过整个击晕流程。
///
/// 为什么是 Prefix 返回 false（而不是 Postfix 撤销）：
///   `StunInternal` 内部是 `Monster.SetMoveImmediate(new MoveState("STUNNED", ...))`，
///   一旦执行完，意图已经被改成 STUNNED，Postfix 再改回去要重建原意图、还要重刷 UI，
///   极易留下脏状态（`Creature.IsStunned => Monster?.NextMove.Id == "STUNNED"` 会被判真）。
///   拦在入口 = 意图根本没被改过，最干净。
///
/// 安全出口：
///   · 只拦 `IsZunzhe` 的怪；玩家与其他怪物照常被击晕（本体玩家侧首行本来就会抛异常，不受影响）
///   · 补丁体整体 try/catch：任何异常都 return true（放行原方法），绝不因我方判定失败而卡住游戏
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.StunInternal))]
public static class GuZunzheStunImmunePatch
{
    /// <returns>false = 跳过原方法（免疫生效）；true = 正常击晕。</returns>
    [HarmonyPrefix]
    public static bool Prefix(Creature __instance)
    {
        try
        {
            if (!GuZunzheControlImmunity.ShouldImmunize(__instance)) return true;
            GD.Print("[蛊界尊者] 免疫击晕 → " + (__instance?.Monster?.GetType().Name ?? "尊者"));
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 免疫击晕判定异常（放行原逻辑）: " + e.Message);
            return true;
        }
    }
}
