// 尊者守护体系的防绕过补丁（2026-12-02）。
//
// 用户需求里有两块需要 Harmony 层拦截，Power 自己做不到：
//
//  ① 「这些BUFF被移除，夺取，偷取时，玩家自动死亡」
//     Power 内部只能拦「层数变化」（TryModifyPowerAmountReceived），
//     但「整条移除」走的是 PowerModel.RemoveInternal，那条路根本不问 Power 的意见。
//     ⇒ GuZunzheGuardRemovalPatch 挂 RemoveInternal，命中就反噬玩家并吞掉移除。
//
//  ② 「规避三国杀一将成名的扫荡，怪物会逃跑，尊者免疫这个设定」
//     一将成名的扫荡实现是 SweepModePatch：判定成功后对每只敌人调
//     `CreatureCmd.Escape(enemy)` 把怪移出战斗，然后按逃跑数量折金币。
//     我们要的效果是：尊者不吃这一套 —— 逃逸被拦下，扫荡对尊者无效。
//     ⇒ GuZunzheEscapeImmunePatch 挂 CreatureCmd.Escape，尊者直接放行（不执行）。
//
// ── 借鉴来源（都是思路，不是复制）──
//   昔涟 AntimakerEncounterPatches：`Protects(creature)` + `return false` 跳过原逻辑，
//   并对 IsCleaningUp / IsAbandoned 放行，否则退不出战斗。
//   这里沿用同一套守卫形状，避免「留在半截状态」。
#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// ★★ 2026-12-14 第37轮：判死误杀的根因闸门 —— 「这一层 Power 变化到底是不是从玩家牌里打出来的」。
///
/// 【事故】godot.log 两处：整局 `Player 1 chose cards []`（一张牌都没出），
///   开战第 1 回合就 `[蛊界尊者] 玩家触犯「对尊者施加异常状态」→ 直接死亡`。
///   对照组同日志 `:7080` 是怪物自施，被正确判成「非玩家方 → 已免疫」。
///
/// 【为什么原来会误判】`GuZunzheEternalGuardPower.Strike` 只判 `giver?.IsPlayer == true`。
///   而 `giver`（= applier）会被第三方补丁改写（BaseLib 的 `SelfApplyDebuffPatch`
///   会走 `WrappedApplyTask` 换掉 applier），且我方**自己**也有多处
///   「以玩家 Creature 作 applier 给敌方挂状态」的系统派发：
///     · `GuShijueSlow.cs:75`  北冥冰魄体给全体敌人上缓慢（applier = 玩家）
///     · `GuQiMen.cs:302/:303` 奇门满盘给敌人上消亡/灾厄（applier = 玩家）
///     · `GuTianDao.cs:142`    天道改造给敌人挂（applier = 玩家）
///   这些都不是「玩家出牌」，却被判成了「玩家触犯规则」。
///
/// 【本闸门】本体 `PowerCmd.Apply`(非泛型，第 105 行) 与 `PowerCmd.ModifyAmount`(第 219 行)
///   是**所有**层数变化的唯一收口，两者签名里都带 `cardSource`。
///   `PowerModel.TryModifyPowerAmountReceived` 的签名**没有** `cardSource`
///   （见 `GuZunzheEternalGuard.cs:272`），所以只能在 Cmd 层把这个事实记下来，
///   让 Power 钩子来问。用 `AsyncLocal` 而不是静态字段：异步链路可能并发，
///   静态字段会串台。
/// </summary>
internal static class GuZunzheCardSourceGate
{
    private static readonly System.Threading.AsyncLocal<bool> _fromCard = new();

    /// <summary>当前这条施加链路是否带「实体卡来源」。</summary>
    internal static bool FromCard => _fromCard.Value;

    /// <summary>Prefix 记入（包在 try 里，任何异常都不影响本体）。</summary>
    internal static void Enter(CardModel? cardSource) => _fromCard.Value = cardSource is not null;

    /// <summary>Finalizer 复位，避免污染后续链路。</summary>
    internal static void Reset() => _fromCard.Value = false;
}

/// <summary>
/// ★★ 2026-12-14 第37轮：挂 `PowerCmd.Apply` 与 `PowerCmd.ModifyAmount`，记录卡源事实。
/// 两个都必须挂：`Apply` 在「目标已有同类实例」时会**转调** `ModifyAmount`（PowerCmd.cs:116-121），
/// 只挂 `Apply` 会漏掉「叠层」这条最常见的路径（偷取、削层都走它）。
/// </summary>
/// ★★ 2026-12-14 第39轮：`PowerCmd.Apply` 有**三个**重载，不指定签名会 Ambiguous 整类跳过。
///   实测（`gameproj/src/Core/Commands/PowerCmd.cs`）：
///     · :36  泛型 `Apply<T>(ctx, IEnumerable<Creature>? targets, decimal, Creature?, CardModel?, bool)`
///     · :71  泛型 `Apply<T>(ctx, Creature target, decimal, Creature?, CardModel?, bool)`
///     · :105 非泛型 `Apply(ctx, PowerModel, Creature, decimal, Creature?, CardModel?, bool silent=false)` ← 要拦的就是这个
///   日志证据：`补丁类失败（已跳过）: GuZunzheCardSourceApplyPatch → Ambiguous match`
///   ⇒ 必须用 Types 显式命中非泛型那个（泛型重载没有 PowerModel 形参）。
[HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.Apply),
    new Type[]
    {
        typeof(PlayerChoiceContext), typeof(PowerModel), typeof(Creature),
        typeof(decimal), typeof(Creature), typeof(CardModel), typeof(bool)
    })]
internal static class GuZunzheCardSourceApplyPatch
{
    private static void Prefix(CardModel? cardSource) => GuZunzheCardSourceGate.Enter(cardSource);

    private static void Finalizer() => GuZunzheCardSourceGate.Reset();
}

/// <summary>同上，覆盖「层数增减」路径（偷取 / 夺取 / 削减）。</summary>
[HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.ModifyAmount))]
internal static class GuZunzheCardSourceModifyPatch
{
    private static void Prefix(CardModel? cardSource) => GuZunzheCardSourceGate.Enter(cardSource);

    private static void Finalizer() => GuZunzheCardSourceGate.Reset();
}

/// <summary>守护体系的统一守卫判据（同昔涟 Protects 形状）。</summary>
internal static class GuZunzheGuardGate
{
    /// <summary>战斗是否处于「清理中/已放弃」——这两种状态一律放行，否则退不出战斗。</summary>
    internal static bool IsTearingDown
    {
        get
        {
            try
            {
                var rm = RunManager.Instance;
                return rm is not null && (rm.IsCleaningUp || rm.IsAbandoned);
            }
            catch { return true; }
        }
    }

    /// <summary>该生物是否要享受守护（尊者 + 战斗内 + 非拆除态 + 未死）。</summary>
    internal static bool Protected(Creature? c)
        => c is not null
           && !IsTearingDown
           && GuZunzheGuard.IsZunzhe(c)
           && c.IsAlive
           && c.CombatState is not null
           && !c.IsDead;

    /// <summary>
    /// 收尾期豁免：本体在「战斗结束/清理/生物已死」时会把 Power 全量摘掉，
    /// 那时绝不能拦，否则残留 Power、战斗退不出去。
    /// ★这是昔涟文档自查清单第 9 条（清理与放弃状态必须放行）的落地。
    /// </summary>
    internal static bool InTeardown(Creature? c)
    {
        try
        {
            if (c is null) return true;
            if (c.IsDead) return true;
            if (c.CombatState is null) return true;
            var rm = RunManager.Instance;
            return rm is not null && (rm.IsCleaningUp || rm.IsAbandoned);
        }
        catch { return true; }
    }

    /// <summary>
    /// 是否要拒绝「把这只尊者从战斗里摘出去/注销掉」。
    ///
    /// 与 <see cref="InTeardown"/> 的区别：这里**不把 `IsDead` 当放行理由**的反面 ——
    /// 恰好相反，只要尊者还是「活着的、胜利尚未解锁的尊者」，就算它这一刻血量被打空，
    /// 也不许被摘走（否则外部模组先把血清零再摘人，就等于绕过全部防死钩子）。
    /// 收尾态（清理中/已放弃/掉出战斗）仍然放行，否则退不出战斗。
    /// </summary>
    internal static bool RefuseDetach(Creature? c)
    {
        try
        {
            if (c is null) return false;
            if (!GuZunzheGuard.IsZunzhe(c)) return false;
            var rm = RunManager.Instance;
            if (rm is not null && (rm.IsCleaningUp || rm.IsAbandoned)) return false;
            if (c.CombatState is null) return false;

            // ★★第117轮（关键安全出口，反编译线上 sts2.dll 实证）：
            //   本体正常收尾走 CombatManager.Reset(graceful:true)
            //     → CancelCombat()：_turnState = null
            //     → DetachCreatures()：对**每只**生物调 RemoveCreature(item, state)
            //                          + state.RemoveCreature(item)（CM2.cs:1286-1297）
            //   这条**合法**路径发生时，RunManager 既不是 CleaningUp 也不是 Abandoned
            //   （打完一场正常战斗不会），而生物自己的 CombatState 也未必已清 ⇒
            //   只看上面两条会把收尾摘人一并吞掉 ⇒ 生物没被 detach ⇒ 下一场脏状态。
            //   ⇒ 必须再用本体自己推荐的信号放行：
            //     CombatManager.IsOverOrEnding（CM2.cs:223，本体注释原话：
            //     "you should usually use this instead of IsEnding / !IsInProgress"）
            //   收尾时 _turnState 已为 null ⇒ IsInProgress=false ⇒ IsOverOrEnding=true ⇒ 放行。
            //   而外部模组在战斗**进行中**硬摘尊者时 IsOverOrEnding=false ⇒ 照样拦住。
            var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
            if (cm is not null && cm.IsOverOrEnding) return false;
            // 胜利已解锁 → 正常可被清走
            if (!GuZunzheFinalGate.Protects(c)) return false;
            return true;
        }
        catch { return false; }
    }
}

/// <summary>
/// 「守护 BUFF 被移除 → 玩家死亡」的拦截层。
///
/// 打 PowerModel.RemoveInternal：本体 PowerCmd.Remove / Remove&lt;T&gt; 最终都会走到它，
/// 且它是**同步**方法（PowerModel.cs:580），Prefix 返回 false 即可干净吞掉。
///
/// ★只拦四件守护 BUFF，不拦尊者身上其他 Power：
///   否则尊者的招式会互相拆台（例如谱尼式形态切换要 Remove 旧 Power）。
/// </summary>
[HarmonyPatch(typeof(PowerModel), nameof(PowerModel.RemoveInternal))]
internal static class GuZunzheGuardRemovalPatch
{
    private static bool Prefix(PowerModel __instance)
    {
        try
        {
            if (__instance is null) return true;
            var owner = __instance.Owner as Creature;

            // ★收尾豁免优先：战斗清理/生物已死/已放弃时一律放行，
            //   否则本体「全量摘 Power」会被吞，战斗退不出去。
            if (GuZunzheGuardGate.InTeardown(owner)) return true;
            if (!GuZunzheGuardGate.Protected(owner)) return true;

            // 只保护这四件守护 BUFF + 锁血 Power（合并原 GuZunzheInnatePowerGuardPatch）
            bool isGuardBuff = __instance is GuZunzheEternalGuardPower
                            or MegaCrit.Sts2.Core.Models.Powers.IntangiblePower
                            or MegaCrit.Sts2.Core.Models.Powers.ArtifactPower
                            or MegaCrit.Sts2.Core.Models.Powers.HardenedShellPower
                            // ★第 34 轮：新增「难以杀灭」9999999 层，同样属于必须常驻的守护 BUFF。
                            or GuHardToKillPower;
            bool isLockPower = __instance is GuZunzheFinalLockPower;
            if (!isGuardBuff && !isLockPower) return true;

            if (isLockPower)
            {
                // 锁血被拆 = 绕开四重闸门，直接吞掉
                GD.PrintErr("[蛊界尊者] 试图拆除锁血 Power → 已吞掉");
                return false;
            }

            GD.PrintErr("[蛊界尊者] 有人试图移除 " + owner!.ModelId.Entry
                        + " 的 " + __instance.GetType().Name + " → 反噬玩家，移除被吞掉");
            _ = GuZunzheGuard.KillOffenderAsync(owner, "移除尊者常驻守护 " + __instance.GetType().Name);
            return false;                                  // 吞掉移除
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 守护移除拦截异常（已放行）: " + e.Message);
            return true;
        }
    }
}

/// <summary>
/// 「尊者不被强行移出战斗」的拦截层。
///
/// ★★ 第34轮新增（Loadout 2「杀死所有怪物」能杀尊者的**真正根因**）：
///   实测该模组（工坊 3756859747，`Loadout.dll`）的杀怪流程是
///   `KillEnemiesAsync` → `CreatureCmd.Kill(enemy, force:false)`，
///   若杀不死（尊者触发守护），它会**直接调 `RemoveEnemyFromCombat`**：
///     ① `CombatManager.RemoveCreature(enemy)`            —— 注销生物
///     ② `combatState.RemoveCreature(enemy, unattach:true)` —— 从敌方列表摘掉，且禁止再加回
///   两步都**不看 IsAlive、不问 ShouldDie、不给任何防死钩子机会**。
///   ⇒ 尊者视图被删、列表被摘 ⇒ 场上无敌 ⇒ 胜利判定通过。
///
/// 这里拦住这两个「摘除」入口。收尾态（清理中/已放弃/已死非战斗）一律放行，
/// 否则战斗退不出去。
/// </summary>
[HarmonyPatch(typeof(CombatState), nameof(CombatState.RemoveCreature))]
internal static class GuZunzheDetachGuardPatch
{
    private static bool Prefix(CombatState __instance, Creature creature, bool unattach)
    {
        try
        {
            if (creature is null) return true;
            if (!GuZunzheGuardGate.RefuseDetach(creature)) return true;
            GD.PrintErr("[蛊界尊者] 拦下把 " + GuZunzheGuard.SafeName(creature)
                        + " 移出战斗的尝试（unattach=" + unattach + "）→ 已吞掉");
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// 同上，拦 `CombatManager.RemoveCreature`。两个入口在该模组里是**连续调用**的，必须都堵。
///
/// ★★ 2026-12-14 第37轮修复：原来只写 `[HarmonyPatch(typeof(CombatManager), nameof(...))]`
///   没给参数类型，而本体有两个同名重载
///     `public void RemoveCreature(Creature creature)`            （:1445）
///     `private void RemoveCreature(Creature creature, CombatState state)`（:1454）
///   ⇒ Harmony 抛 `Ambiguous match for HarmonyMethod[... args=undefined]`，**整类被跳过**
///   （godot.log :832 逐字）。也就是说这个守卫自登记以来一次都没生效过。
///   现在显式锁到单参公开版。
/// </summary>
[HarmonyPatch(typeof(CombatManager), nameof(CombatManager.RemoveCreature), new Type[] { typeof(Creature) })]
internal static class GuZunzheRemoveCreatureGuardPatch
{
    private static bool Prefix(Creature creature)
    {
        try
        {
            if (creature is null) return true;
            if (!GuZunzheGuardGate.RefuseDetach(creature)) return true;
            GD.PrintErr("[蛊界尊者] 拦下注销 " + GuZunzheGuard.SafeName(creature)
                        + " 的尝试 → 已吞掉");
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// 「尊者免疫扫荡/逃跑」的拦截层。
///
/// 一将成名的扫荡对每只敌人调 `CreatureCmd.Escape`，本体把它移出战斗即算「跑掉」。
/// 尊者不该被这样清场 ⇒ 命中就跳过原逻辑，让它留在场上。
///
/// ⚠ 必须保留安全出口：清理中/已放弃/非尊者/已死 一律放行，
///   否则战斗永远结束不了（昔涟文档第八节第 9 条自查项）。
/// </summary>
[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.Escape))]
internal static class GuZunzheEscapeImmunePatch
{
    private static bool Prefix(Creature creature, ref Task __result)
    {
        try
        {
            if (!GuZunzheGuardGate.Protected(creature)) return true;

            GD.Print("[蛊界尊者] " + creature.ModelId.Entry + " 免疫逃离/扫荡，留在场上");
            __result = Task.CompletedTask;                 // 什么都不做，优雅返回
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 逃逸拦截异常（已放行）: " + e.Message);
            return true;
        }
    }
}