// 「命败」改怪物攻击意图的两个执行件（2026-11-28）。
//
//   GuMingBaiEdit       —— 改**显示**：反射换 MoveState.Intents，让怪物头顶数字等于玩家设定的值。
//   GuMingBaiAttackPatch —— 改**实际伤害**：在 AttackCommand.Execute 执行前反射写它的私有字段。
//
// 为什么必须两条腿（子代理交叉验证本体代码后的确定结论，工作笔记 §八 17 条）：
//   怪物出招时，伤害数值来自**招式方法里当场求值的属性**（例：Axebot.cs:121 用 OneTwoDamage 属性），
//   经 DamageCmd.Attack(decimal) → new AttackCommand(damagePerHit) 存进 readonly 字段
//   _damagePerHit（AttackCommand.cs:39），Execute 在 :663 用它结算；
//   而 MoveState.Intents 只被意图 UI 读取（GetIntentLabel / GetSingleDamage）。
//   ⇒ 只换 Intents = 纯骗面板，实打还是原值。所以必须同时写 Execute 里的字段。
//
// 与银狼的差异（有意简化）：
//   银狼用 Harmony Transpiler 把招式 IL 里唯一的 FromMonster 换成自家方法，拿到
//   「哪条招式产生哪个 command」的精确绑定（HackingAttackBinding.cs:412-421）。
//   我们不打 Transpiler（风险高：每个怪每个招都要改 IL），改为在 Execute Prefix 里
//   按「攻击者就是这只怪 + 本场该怪有编辑记录」匹配，并按该招攻击意图的出现顺序依次消费。
//   ⇒ 已知局限：若某怪一招内有多个攻击点、或带条件/延迟攻击，可能错配到相邻意图。
//     银狼正是为解这个问题才上 Transpiler。这里如实写明，不假装没有。
//
// 还原：编辑只在**当前这一招**有效。本体换招（RollMove / SetMoveImmediate）或出招结束
//   （PerformMove）时把 Intents 快照写回、清掉编辑记录，和银狼的 finally Clear 等价。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>改意图显示（反射写 private set 的 Intents）。</summary>
public static class GuMingBaiEdit
{
    private static readonly PropertyInfo? IntentsProp =
        AccessTools.Property(typeof(MoveState), "Intents");

    private static readonly PropertyInfo? DamageCalcProp =
        AccessTools.Property(typeof(AttackIntent), "DamageCalc");

    /// <summary>首次编辑某怪某招时存原始意图数组，之后所有改写都以它为基准重算。</summary>
    internal static void Snapshot(Creature target, MoveState move)
    {
        if (GuMingBaiRules.Snapshots.TryGetValue(target, out _)) return;   // 只存第一次
        AbstractIntent[] orig = move.Intents?.ToArray() ?? Array.Empty<AbstractIntent>();
        GuMingBaiRules.Snapshots.Add(target, new GuMingBaiSnap(move, orig));
    }

    /// <summary>
    /// 把某槽位的攻击意图换成"显示新值"的新意图。照银狼：
    /// new MultiAttackIntent(0, hits) + DamageCalc 闭包 = 原始值 + delta。
    /// 只有一段时用 SingleAttackIntent，避免把单段攻击显示成 x1 的多段。
    /// </summary>
    internal static void ApplyIntentDisplay(Creature target, int slot, (int DmgDelta, int Hits) edit)
    {
        if (target.Monster is null || IntentsProp is null) return;
        MoveState? move = target.Monster.NextMove;
        if (move is null) return;
        if (!GuMingBaiRules.Snapshots.TryGetValue(target, out var snap) || snap.Move != move) return;
        if (slot < 0 || slot >= snap.Original.Length || snap.Original[slot] is not AttackIntent orig) return;

        int hits = Math.Clamp(edit.Hits <= 0 ? (orig.Repeats <= 0 ? 1 : orig.Repeats) : edit.Hits, 1, 20);
        int delta = edit.DmgDelta;

        // 基准 = 快照里的原始 DamageCalc（不是当前那个已被我们换过的）
        Func<decimal> baseCalc = orig.DamageCalc ?? (() => 0m);
        Func<decimal> calc = () => baseCalc.Invoke() + delta;

        AttackIntent repl = hits <= 1
            ? new SingleAttackIntent(calc)
            : new MultiAttackIntent(0, hits);
        DamageCalcProp?.SetValue(repl, calc);

        AbstractIntent[] arr = snap.Original.ToArray();
        arr[slot] = repl;
        IntentsProp.SetValue(move, arr);
    }

    /// <summary>把某只怪的意图恢复成原始快照，并清空它的编辑记录。</summary>
    internal static void Clear(Creature target)
    {
        if (!GuMingBaiRules.Snapshots.TryGetValue(target, out var snap)) return;
        try { if (target.Monster?.NextMove == snap.Move) IntentsProp?.SetValue(snap.Move, snap.Original); }
        catch { }
        GuMingBaiRules.AttackEdits.Remove(target);
        GuMingBaiRules.Snapshots.Remove(target);
        GuMingBaiAttackPatch.ResetCursor(target);
    }

    /// <summary>刷怪物头顶意图 UI（照银狼 NCombatRoom.GetCreatureNode(...).RefreshIntents()）。</summary>
    /// <remarks>
    /// ⚠ 第 32 轮：必须先用 target.Monster 判空。
    /// 命败面板能改**玩家自己**的血量/格挡/金币/元石，结算末尾 GuMingBai.cs:312 会无条件
    /// 回调本方法；而 NCreature.RefreshIntents → UpdateIntent 内部直接
    /// `throw new InvalidOperationException("Only valid on monsters.")`
    /// （本体 MonsterModel.cs 的 monster 专有成员同样只对怪物开放）。
    /// 日志实证：8935 / 8952 两条 InvalidOperationException 就是这条路径。
    /// </remarks>
    internal static void RefreshUi(Creature target)
    {
        if (target.Monster is null) return;
        NCreature? node = NCombatRoom.Instance?.GetCreatureNode(target);
        if (node is not null) TaskHelper.RunSafely(node.RefreshIntents());
    }
}

/// <summary>面板刷新入口（把 UI 与意图重绘收在一处，供卡与面板调用）。</summary>
internal static class GuMingBaiUi
{
    internal static Task Refresh(Creature target)
    {
        GuMingBaiEdit.RefreshUi(target);
        return Task.CompletedTask;
    }
}

/// <summary>
/// 让"面板数字 = 实际打出的伤害"：在 AttackCommand.Execute 真正结算前，
/// 反射写私有 _damagePerHit / _hitCount（本体 AttackCommand.cs:39 / :53，Execute 在 :663 / :556 读它们）。
/// </summary>
[HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.Execute))]
public static class GuMingBaiAttackPatch
{
    private static readonly FieldInfo? RawDamage =
        AccessTools.Field(typeof(AttackCommand), "_damagePerHit");
    private static readonly FieldInfo? HitCount =
        AccessTools.Field(typeof(AttackCommand), "_hitCount");
    private static readonly FieldInfo? CalcVar =
        AccessTools.Field(typeof(AttackCommand), "_calculatedDamageVar");

    /// <summary>已写过的 command，防同一命令被重复放大。</summary>
    private static readonly HashSet<AttackCommand> Patched = new();

    /// <summary>该怪本场已消费到第几个攻击意图槽位（多段攻击按顺序对齐）。</summary>
    private static readonly Dictionary<Creature, int> Cursor = new();

    internal static void ResetCursor(Creature c) => Cursor.Remove(c);

    [HarmonyPrefix]
    private static void Before(AttackCommand __instance)
    {
        try
        {
            Creature? atk = __instance.Attacker;
            if (atk is null) return;
            if (!GuMingBaiRules.AttackEdits.TryGetValue(atk, out var map) || map.Count == 0) return;
            if (!GuMingBaiRules.Snapshots.TryGetValue(atk, out var snap)) return;
            if (atk.Monster?.NextMove != snap.Move) return;         // 换招了，编辑作废
            if (Patched.Contains(__instance)) return;
            Patched.Add(__instance);

            // 该招里的攻击意图槽位，按出现顺序
            int[] slots = Enumerable.Range(0, snap.Original.Length)
                .Where(i => snap.Original[i] is AttackIntent).ToArray();
            if (slots.Length == 0) return;

            Cursor.TryGetValue(atk, out int cur);
            int slot = cur < slots.Length ? slots[cur] : slots[^1];
            Cursor[atk] = cur + 1;

            if (!map.TryGetValue(slot, out var edit)) return;
            if (snap.Original[slot] is not AttackIntent orig) return;

            // 用 CalculatedDamageVar 的招式会忽略 _damagePerHit（本体 AttackCommand.cs:44 注释），
            // 这类招式我们不改伤害只改次数，避免"以为改了其实没改"。
            object? calcVar = CalcVar?.GetValue(__instance);

            if (edit.DmgDelta != 0 && RawDamage is not null && calcVar is null)
            {
                object? raw = RawDamage.GetValue(__instance);
                if (raw is decimal d) RawDamage.SetValue(__instance, Math.Max(0m, d + edit.DmgDelta));
            }
            if (edit.Hits > 0 && HitCount is not null)
                HitCount.SetValue(__instance, Math.Clamp(edit.Hits, 1, 20));
        }
        catch (Exception e) { GD.PrintErr("[命败] 攻击改写失败: " + e.Message); }
    }

    /// <summary>出招结束就把编辑清掉（编辑只作用于当前这一招）。</summary>
    [HarmonyPostfix]
    private static void After(AttackCommand __instance) => Patched.Remove(__instance);
}

/// <summary>
/// 换招 → 还原意图显示与编辑记录。
///
/// ⚠ 这里**故意不做**「PerformMove 后还原」（银狼是三件套，我们只打两个 Prefix），原因实测如下：
///   本体 MonsterModel.PerformMove 是 `async Task`（MonsterModel.cs:440），
///   Harmony 的 postfix 在方法**同步返回 Task 时**就执行，不会等 await 链跑完；
///   而攻击结算发生在 `await move.PerformMove(targets)`（:456）里面。
///   ⇒ 若挂 PerformMove postfix，会在攻击真正结算**之前**就把 AttackEdits 清空，
///     GuMingBaiAttackPatch 的 Prefix 随即查不到编辑记录 → 面板改了、实打没改（必现缺陷）。
///
///   换招才是编辑该失效的时刻，而本体换招只有两条路，都被 Prefix 覆盖：
///     · Creature.PrepareForNextTurn（Creature.cs:546，每回合给怪重摇）→ MonsterModel.RollMove
///     · 剧情/机制强推招 → MonsterModel.SetMoveImmediate
///   所以编辑的有效期 = 「到这只怪下一次换招为止」，符合"改这一招"的语义，也不会有残留。
/// </summary>
public static class GuMingBaiRestorePatch
{
    [HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.SetMoveImmediate))]
    public static class SetMove
    {
        [HarmonyPrefix]
        public static void Pre(MonsterModel __instance) => Restore(__instance);
    }

    [HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.RollMove))]
    public static class Roll
    {
        [HarmonyPrefix]
        public static void Pre(MonsterModel __instance) => Restore(__instance);
    }

    internal static void Restore(MonsterModel monster)
    {
        try
        {
            Creature? c = monster.Creature;
            if (c is null) return;
            if (!GuMingBaiRules.AttackEdits.TryGetValue(c, out _)) return;
            GuMingBaiEdit.Clear(c);
            GuMingBaiEdit.RefreshUi(c);
        }
        catch (Exception e) { GD.PrintErr("[命败] 意图还原失败: " + e.Message); }
    }
}
