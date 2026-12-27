// 尊者「四重胜利判定 + 锁血」体系（2026-12-02 用户需求）。
//
// ── 用户原话 ──
//   「再加入银狼中反造物主的四重判定游戏胜利机制……是昔连的反造物主四重判断游戏胜利机制，把这个锁血机制也加上」
//
// ── 采用哪套范式（已核实）──
//   用户澄清是**昔涟**（崩坏星穹铁道 Cyrene，工坊 3831217152）的 `Cyrene.Bosses.AntimakerBoss`
//   「反造物主·流溢之恨」，不是银狼（银狼里只有造物主事件的反应动画，无同名实体）。
//   范式文档：`sts2mod\reference\cyrene\昔涟模组-Boss胜利判定替换范式.md`（307 行，已逐节读完）。
//
// ── 昔涟原版的核心（三段）──
//   ① 判据：`VictoryUnlocked => Phase==2 && (_victoryUnlocked || Creature.MaxHp <= 1)`
//      打法不是「打死」，而是**把生命上限削到 1**；血量 999999999 只是视觉填充。
//   ② 锁存：`MaxHpChanged` 事件里一旦 `newHp <= 1` 就置 `_victoryUnlocked = true`，**不可逆**。
//      不锁存的话，兜底 `HealInternal(MaxHp)` + `SetMaxHpInternal(999999999)` 会把胜利刷掉。
//   ③ 防绕过 5 守卫：直胜(EndCombatInternal) / 硬杀(KillWithoutCheckingWinCondition) /
//      逃逸(Escape) / 拆 Power(RemoveInternal) / 一阶段抬压上限(SetMaxHpInternal)。
//
// ── 我方「四重判定」的落地口径 ──
//   昔涟是「二阶段 + 上限 ≤ 1」两重；用户要四重，按「四道锁全部攻破才算胜利」设计，
//   四条全部满足才 `VictoryUnlocked`（缺一条都打不死，且会被拒绝演出复活）：
//
//     第一重：无实体被破     —— 尊者身上已无 `IntangiblePower`
//     第二重：人工制品被破   —— 尊者身上已无 `ArtifactPower`
//     第三重：硬化外壳被破   —— 尊者身上已无 `HardenedShellPower`
//     第四重：三条命全部耗尽 —— `GuZunzheEternalGuardPower` 已用满 3 条命
//
//   ⚠ 四重与「每回合补 BUFF」是有意对冲的：
//     正常流程下守护 BUFF 每回合都会补满，玩家**无法**靠常规手段凑齐四重；
//     真正能推进的只有「把上限削到 1」这条独立进度条 —— 这正是昔涟的锁血观感。
//     换言之：四重判定是「允许死亡的前置闸门」，上限 ≤ 1 是「实际胜利开关」。
//
// ── 与既有代码的关系 ──
//   `GuZunzheEternalGuardPower` 已实现「3 条命」与 `ShouldDie`。
//   本文件只补「第四重之外的三条 + 上限锁血 + 五道守卫」，不重复实现寿命。
#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 尊者终极锁血：把「打死」换成「把生命上限削到 1」，并叠加四重闸门。
/// 由 <see cref="GuZunzheMonsterBase"/> 在登场时挂上（见下方 Gate 说明）。
/// </summary>
public sealed class GuZunzheFinalLockPower : PowerModel
{
    /// <summary>胜利状态锁存位（不可逆）。</summary>
    private bool _victoryLatched;

    /// <summary>拒绝演出的重入保护（玩家连招会重复触发）。</summary>
    private Task? _restoring;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    public override bool ShouldOwnerDeathTriggerFatal() => false;

    /// <summary>
    /// 四重判定是否全部达成。
    /// 前三重看 BUFF 在不在，第四重看命数是否耗尽。
    ///
    /// ★★ 用户 2026-12-02 明确选定：「就是要无敌，不用管打赢」。
    ///   因此**守护 BUFF 全在时本属性恒为 false** ⇒ ShouldDie 永远返回 false ⇒ 尊者打不死。
    ///   三条命与「削上限到 1」只是万一守护被外力剥掉时的后备保险，不是正常击杀路线。
    ///   若日后想要「可被击败」，把这里的 noIntangible/noArtifact/noShell 判据删除即可。
    /// </summary>
    internal bool FourfoldUnlocked
    {
        get
        {
            var c = Owner;
            if (c is null) return false;
            try
            {
                bool noIntangible = c.GetPower<IntangiblePower>() is null;              // 第一重
                bool noArtifact   = c.GetPower<ArtifactPower>()   is null;              // 第二重
                // 第三重：硬化外壳。用户 2026-12-13 指定固定 9 层，本体会逐次限伤递减，
                //   打光后可能「层数为 0 但未被移除」⇒ 必须同时把 Amount <= 0 算作已破。
                var shell = c.GetPower<HardenedShellPower>();
                bool noShell = shell is null || shell.Amount <= 0;

                // 第四重：命数耗尽。用户 2026-12-13 改为「难以杀灭 9999999 层」，
                //   故以 GuHardToKillPower 的层数为准（守护 Power 不在了也视为耗尽）。
                var htk = c.GetPower<GuHardToKillPower>();
                bool livesGone = htk is null || htk.Amount <= 0;

                return noIntangible && noArtifact && noShell && livesGone;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// 最终胜利判据：四重闸门全破即算胜利。任一时刻达成就永久锁存。
    ///
    /// ★★ 第183轮（用户裁定「就是要拦死」的连带修正，必须成对看）：
    ///   原判据＝「四重全破 **且** 生命上限 ≤ 1」，把"削上限到 1"当实际胜利开关
    ///   （昔涟原版 `Phase==2 && MaxHp<=1` 的无阶段等价写法，见 GuZunzheMonsters.cs:499-500）。
    ///   本轮按用户裁定在守卫四把**上限下调一律钳回当前上限**
    ///   （照昔涟 `AntimakerInfiniteMaxHpPatch`「抬/压上限强制 amount = MaxHp」的整段钳法），
    ///   于是 `MaxHp <= 1` **永远不可能成立** ⇒ 判据恒 false ⇒
    ///   `ShouldStopCombatFromEnding() => !VictoryUnlocked` 恒 true
    ///   ⇒ **尊者战斗会被彻底焊死，只能靠本轮「杀满 99 次→坏结局→切层」离开**。
    ///   ⇒ 故去掉「上限 ≤ 1」这一项，胜利改由四重闸门单独决定。
    ///   ★ 这**不会**让尊者变得容易击败：本文件 :76-79 已记录用户 2026-12-02 裁定
    ///     「就是要无敌，不用管打赢」⇒ 守护 BUFF 全在时 `FourfoldUnlocked` 本就恒 false。
    /// </summary>
    public bool VictoryUnlocked
    {
        get
        {
            if (_victoryLatched) return true;                       // 锁存后不可逆
            if (Owner is null) return false;
            bool ok = FourfoldUnlocked;                             // 四重未破 → 不判胜
            if (ok && !_loggedFourfold)
            {
                _loggedFourfold = true;
                GD.Print("[蛊界尊者] 四重闸门全破 → 胜利判据达成"
                         + "（血量上限下调通道已封堵，胜利不再依赖削上限到 1）");
            }
            return ok;
        }
    }

    /// <summary>四重破尽只打一次日志，避免每帧刷屏。</summary>
    private bool _loggedFourfold;

    /// <summary>上限变动时锁存（只记标志位，**不负责重绘血条**——那是表现层的事）。</summary>
    internal void OnOwnerMaxHpChanged(int oldHp, int newHp)
    {
        try
        {
            // ★第183轮：锁存条件从「newHp<=1 且四重全破」改为「四重全破即锁存」，
            //   因为削上限通道已被守卫四整段拦死，newHp<=1 不再可达。
            if (FourfoldUnlocked) _victoryLatched = true;
        }
        catch { }
    }

    // ── 三个 override 就是全部判据（昔涟原版写法）──

    /// <summary>未解锁 → 不许死；★对非自己目标一律返回 true，否则场上别的怪也打不死。
    ///
    /// ★ 第34轮：本体 `Hook.ShouldDie` 遍历监听者，**第一个返回 false 的接管复活**。
    ///   若本能力抢先否决，「难以杀灭 9999999 层」就永远轮不到扣层。
    ///   ⇒ 有层数时先让位（返回 true = 不否决），层数耗尽后本能力重新兜底。
    /// </summary>
    public override bool ShouldDie(Creature creature)
    {
        if (creature != Owner) return true;

        var htk = Owner?.GetPower<GuHardToKillPower>();
        if (htk is not null && htk.Amount > 0) return true;   // 让位给「难以杀灭」

        return VictoryUnlocked;
    }

    /// <summary>未解锁 → 战斗不许结束。</summary>
    public override bool ShouldStopCombatFromEnding() => !VictoryUnlocked;

    /// <summary>被「救回」时演拒绝戏（回满血 + 抬上限兜底）。</summary>
    public override Task AfterPreventingDeath(Creature creature)
        => creature != Owner ? Task.CompletedTask : RestoreForbiddenVictory();

    /// <summary>拒绝演出入口，带重入保护。</summary>
    public Task RestoreForbiddenVictory()
    {
        if (VictoryUnlocked) return Task.CompletedTask;
        if (_restoring is { IsCompleted: false }) return _restoring;
        return _restoring = RestoreCore();

        async Task RestoreCore()
        {
            try
            {
                var c = Owner;
                if (c is null || VictoryUnlocked) return;
                if (c.CombatState is null) return;
                var rm = RunManager.Instance;
                if (rm is not null && (rm.IsAbandoned || rm.IsCleaningUp)) return;

                // 上限被打空先托底，避免除零/负上限
                if (c.MaxHp <= 0) c.SetMaxHpInternal(GuZunzheGuard.Layers);
                await CreatureCmd.SetCurrentHp(c, Math.Max(1, c.MaxHp));

                // ★★2026-12-14 第40轮：拒绝演出时把四件守护 BUFF 重新挂回去。
                //   控制台 `win` / Loadout 2 的第一步就是 RemoveAllPowersInternalExcept() 把 Power 摘光，
                //   原来只回血不补 BUFF ⇒ 拦下这一刀之后下一刀仍然没有守护。
                //   `EnsureAllAsync` 只补缺不重加，可安全重复调用。
                try { await GuZunzheGuardRefill.EnsureAllAsync(c); }
                catch (Exception e2) { GD.PrintErr("[蛊界尊者] 拒绝演出补守护失败: " + e2.Message); }

                GD.Print("[蛊界尊者] 拒绝死亡：四重闸门未破，满血站起");
            }
            catch (Exception e) { GD.PrintErr("[蛊界尊者] 拒绝演出失败: " + e.Message); }
        }
    }
}

/// <summary>
/// 挂载 + 防绕过守卫。
/// 挂载点在 <see cref="GuZunzheMonsterBase.AfterAddedToRoom"/>（改一处覆盖十位尊者）。
/// </summary>
internal static class GuZunzheFinalGate
{
    /// <summary>
    /// 本场战斗里「确认登场过」的尊者登记表（引用相等）。
    /// ★★2026-12-14 第40轮新增：控制台某些路径会让 `creature.Monster` 变空或类型不符，
    ///   原来 `if (!(creature.Monster is GuZunzheMonsterBase)) return false;` 一旦命中就直接放行。
    ///   ⇒ 改成「是尊者基类 **或** 曾在本场登记过」双判据，把这条缺口堵上。
    /// </summary>
    private static readonly System.Collections.Generic.List<Creature> _seen =
        new System.Collections.Generic.List<Creature>();

    /// <summary>尊者在登场时登记（只需调用一次，重复调用幂等）。</summary>
    internal static void Register(Creature? c)
    {
        try
        {
            if (c is null) return;
            lock (_seen)
            {
                for (int i = 0; i < _seen.Count; i++)
                    if (ReferenceEquals(_seen[i], c)) return;
                _seen.Add(c);
            }
        }
        catch { }
    }

    /// <summary>该生物是否登记过（引用相等，不按名字比对）。</summary>
    private static bool IsRegistered(Creature? c)
    {
        if (c is null) return false;
        try
        {
            lock (_seen)
            {
                for (int i = 0; i < _seen.Count; i++)
                {
                    var old = _seen[i];
                    if (ReferenceEquals(old, c)) return true;
                    // 清理已经离场的旧引用，防止表无限增长
                    if (old is null) { _seen.RemoveAt(i); i--; }
                }
            }
        }
        catch { }
        return false;
    }

    /// <summary>该生物是否是「尚未解锁胜利」的尊者（守卫的拦截对象）。
    ///
    /// ★★ 第34轮修正（关键）：原实现要求 `GuZunzheFinalLockPower` 必须还在身上，
    ///   而控制台 `win` 的第一步就是 `RemoveAllPowersInternalExcept()` 把全部 Power 摘光，
    ///   Loadout 2 也会在你没注意时改 Power ⇒ **锁血 Power 一旦丢失，所有守卫集体放行**。
    ///   ⇒ 现改为：只看「是不是尊者 + 战斗内 + 非拆除态」；锁血 Power 缺失时**保守视为未解锁**，
    ///     宁可多护一次，也不能被一个摘 Power 的动作打开缺口。
    /// ★★ 第40轮再加固：判据从「Monster 类型」放宽到「类型 **或** 本场登记过」，
    ///   并在日志里区分是哪条判据命中，便于实机核对控制台路径到底走到哪。
    /// </summary>
    internal static bool Protects(Creature? creature)
    {
        try
        {
            if (creature is null) return false;

            // 双判据：类型符合，或者本场登记过
            bool byType = creature.Monster is GuZunzheMonsterBase zt && zt.IsZunzhe;
            bool byReg = IsRegistered(creature);
            if (!byType && !byReg) return false;

            if (creature.CombatState is null) return false;
            var rm = RunManager.Instance;
            if (rm is not null && (rm.IsCleaningUp || rm.IsAbandoned)) return false;

            // 锁血 Power 在 → 以它的胜利开关为准（正常路径）。
            var lockPw = creature.GetPower<GuZunzheFinalLockPower>();
            if (lockPw is not null) return !lockPw.VictoryUnlocked;

            // 锁血 Power 不在 → 保守视为「胜利未解锁」，继续保护。
            return true;
        }
        catch { return false; }
    }

    /// <summary>取该生物身上的锁血 Power（守卫用）。</summary>
    internal static GuZunzheFinalLockPower? LockOf(Creature? c)
    {
        try { return c?.GetPower<GuZunzheFinalLockPower>(); }
        catch { return null; }
    }

    /// <summary>
    /// 锁血 Power 已被摘光时的就地自救（2026-12-14 第40轮）。
    /// 做的三件事与 <see cref="GuZunzheFinalLockPower.RestoreForbiddenVictory"/> 一致，
    /// 只是不依赖那只 Power 还在身上：
    ///   ① 上限托底（≤0 会被硬杀短路）② 回满血 ③ 把四件守护 BUFF 与锁血 Power 重新挂回去。
    /// </summary>
    internal static Task SelfRescueAsync(Creature? c)
    {
        if (c is null) return Task.CompletedTask;
        return SelfRescueCore(c);

        static async Task SelfRescueCore(Creature c)
        {
            try
            {
                if (c.CombatState is null) return;
                var rm = RunManager.Instance;
                if (rm is not null && (rm.IsCleaningUp || rm.IsAbandoned)) return;

                if (c.MaxHp <= 0) c.SetMaxHpInternal(GuZunzheGuard.Layers);
                await CreatureCmd.SetCurrentHp(c, Math.Max(1, c.MaxHp));

                try { await GuZunzheGuardRefill.EnsureAllAsync(c); }
                catch (Exception e) { GD.PrintErr("[蛊界尊者] 自救补守护失败: " + e.Message); }

                try
                {
                    if (c.GetPower<GuZunzheFinalLockPower>() is null)
                    {
                        await PowerCmd.Apply<GuZunzheFinalLockPower>(
                            new ThrowingPlayerChoiceContext(), c, 1, c, null, true);
                        GD.Print("[蛊界尊者] 自救：四重锁血已重新挂上");
                    }
                }
                catch (Exception e) { GD.PrintErr("[蛊界尊者] 自救补锁血失败: " + e.Message); }

                GD.Print("[蛊界尊者] 自救完成：满血站起（锁血能力曾被摘除）");
            }
            catch (Exception e) { GD.PrintErr("[蛊界尊者] 自救异常: " + e.Message); }
        }
    }

    /// <summary>
    /// 场上是否还有「受保护且尚未解锁胜利」的尊者。
    ///
    /// ★ 第34轮新增：遍历 `combat.Enemies` 而**不是** `HittableEnemies` ——
    ///   复活演出期间 `ShouldAllowHitting=false` 会让尊者从 Hittable 列表里消失，
    ///   用后者会把「正在复活」的尊者漏掉。
    /// </summary>
    internal static bool AnyProtectedAlive(CombatManager? mgr)
    {
        try
        {
            var combat = mgr?.DebugOnlyGetState();
            if (combat is null) return false;
            foreach (var e in combat.Enemies)
            {
                if (e is null) continue;
                if (Protects(e)) return true;
            }
            return false;
        }
        catch { return false; }
    }
}

/// <summary>
/// 守卫一：不判胜负的硬杀（秒杀、移除类卡牌）。
/// 昔涟同款：命中就换成「拒绝演出」，不报错不弹窗。
/// ⚠ 本体签名是 `(Creature, CardModel?, bool force, int recursion = 0)` 四参数，
///   这里全部列出以精确匹配，避免 Harmony 因重载/可选参数而挑错方法。
/// </summary>
[HarmonyPatch(typeof(CreatureCmd), "KillWithoutCheckingWinCondition")]
internal static class GuZunzheKillGuardPatch
{
    private static bool Prefix(Creature creature, CardModel? cardSource, bool force, int recursion, ref Task __result)
    {
        try
        {
            if (!GuZunzheFinalGate.Protects(creature)) return true;
            var pw = GuZunzheFinalGate.LockOf(creature);

            // ★★2026-12-14 第40轮：原来这里 `if (pw is null) return true;` —— 控制台 win /
            //   Loadout 2 的第一步就是把 Power 摘光，锁血 Power 一没就整条守卫放行。
            //   现在改成：锁血 Power 不在时自己演一次拒绝（托底上限 + 满血 + 重挂守护），照样拦下。
            if (pw is null)
            {
                GD.Print("[蛊界尊者] 拦下硬杀（" + SafeEntry(creature) + "）→ 锁血能力已被摘，就地自救");
                __result = GuZunzheFinalGate.SelfRescueAsync(creature);
                return false;
            }

            GD.Print("[蛊界尊者] 拦下硬杀（" + SafeEntry(creature) + "，force=" + force + "）→ 拒绝演出");
            __result = pw.RestoreForbiddenVictory();
            return false;
        }
        catch { return true; }
    }

    private static string SafeEntry(Creature c)
    {
        try { return c.ModelId.Entry ?? "?"; } catch { return "?"; }
    }
}

/// <summary>
/// 守卫二：直接结束战斗（直胜路径，根本不走死亡流程）。
///
/// ★★ 第34轮修正（关键）：原实现只挂了 `EndCombatInternal` 的**无参重载**，
///   但实测本体 `CheckWinCondition()` 走的是**私有重载** `EndCombatInternal(CombatTurnState)`
///   （`CombatManager.cs:1377`），无参版本全库无调用点 ⇒ 原来的守卫等于没挂。
///   ⇒ 现改为直接拦 `CheckWinCondition`（`CombatManager.cs:1465`，公开方法，所有控制台命令
///     / 外部模组都汇到这里），返回 `false` = 「本场战斗还没结束」。
/// </summary>
[HarmonyPatch(typeof(CombatManager), nameof(CombatManager.CheckWinCondition), new Type[0])]
internal static class GuZunzheWinCheckGuardPatch
{
    private static bool Prefix(CombatManager __instance, ref Task<bool> __result)
    {
        try
        {
            if (GuZunzheFinalGate.AnyProtectedAlive(__instance))
            {
                GD.Print("[蛊界尊者] 拦下胜利判定（守护未破，战斗不许结束）");
                __result = Task.FromResult(false);
                return false;
            }
            return true;
        }
        catch { return true; }
    }
}

/// <summary>
/// 守卫二·补：直接结束战斗（直胜路径，根本不走死亡流程）。
/// 保留对无参 `EndCombatInternal` 的拦截，防本体其他路径调用。
/// `EndCombatInternal` 有两个重载，按参数数精确匹配无参那个。
/// </summary>
[HarmonyPatch(typeof(CombatManager), "EndCombatInternal", new Type[0])]
internal static class GuZunzheDirectVictoryGuardPatch
{
    private static bool Prefix(CombatManager __instance, ref Task __result)
    {
        try
        {
            if (GuZunzheFinalGate.AnyProtectedAlive(__instance))
            {
                GD.Print("[蛊界尊者] 拦下直接结束战斗（胜利条件未满足）");
                __result = Task.CompletedTask;
                return false;
            }
            return true;
        }
        catch { return true; }
    }
}

// 守卫三「拆固有 Power」已**合并进 GuZunzheGuardRemovalPatch**（见 GuZunzheGuardPatches.cs）。
// 原因：Harmony 在同一方法上挂两个 Prefix 需要 `[HarmonyPriority]` 才不会互相覆盖，
//       与其依赖优先级行为，不如合成一个补丁用类型判断分工 —— 行为确定、易排查。
// 现分工：GuZunzheGuardRemovalPatch 同时保护「四件守护 BUFF」与「GuZunzheFinalLockPower」。

/// <summary>
/// 守卫四：锁住生命上限，防止「一上来就被抬/压上限」直接跳过四重闸门。
///
/// 规则（★★ 第183轮按用户裁定改为「双向都钳死」）：
///   · 把上限往上抬 → 一律钳回当前上限（第119轮定向放行的两条我方自身逻辑除外）。
///   · 把上限往下压 → **也一律钳回当前上限**（用户裁定「就是要拦死」，
///     照昔涟反造物主 `AntimakerInfiniteMaxHpPatch` 的整段钳法，控制台改上限彻底无效）。
/// ⚠ 第34轮补充：本体硬杀逻辑里有一条 `creature.MaxHp <= 0` 的短路判据
///   （`CreatureCmd.cs` 内 `if (force || creature.MaxHp <= 0 || Hook.ShouldDie(...))`），
///   一旦有人把上限压到 0，就会**完全跳过 ShouldDie 防死钩子**直接被判定死亡。
///   ⇒ 所以放行路径里仍保留「下限钉在 1」这条兜底。
/// ⚠ 连带后果：削上限通道被封 ⇒ 胜利判据不能再要求 `MaxHp <= 1`
///   （已同步改，见本文件 `VictoryUnlocked` 处注释），否则尊者战斗永远结束不了。
/// ⚠ 必须放行「清理中/已放弃」，否则退不出战斗。
/// ⚠ 本方法是**同一方法唯一**的 Prefix，禁止再建第二个 `SetMaxHpInternal` 补丁
///   （两个 Prefix 会互相覆盖，见 :443-446 记录）。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.SetMaxHpInternal))]
internal static class GuZunzheMaxHpLockPatch
{

    private static bool Prefix(Creature __instance, ref decimal amount)
    {
        try
        {
            if (!GuZunzheFinalGate.Protects(__instance)) return true;

            // ★第119轮定向放行：本方法只收得到一个数字，分不出"谁在抬"，
            //   所以由调用方显式开闸（见 GuMaxHpRaisePass）。开闸的只有两处我方自身逻辑：
            //   道痕生命（道痕/2，GuMonsterDaoHen.cs）与同生共死涨上限（GuTongShengPower.cs）。
            //   不在此列的抬上限（敌方增益、尊者自身愈战愈勇被动等）仍照旧钳死。
            if (GuMaxHpRaisePass.IsOpenFor(__instance)) return true;

            // 抬上限 → 钳回当前上限
            if (amount > __instance.MaxHp) amount = __instance.MaxHp;

            // ★★★ 第183轮（用户裁定）：血量上限**下调一律拦死**。
            //   用户原话：「我用控制台能修改尊者体力上限为1也修复一下」
            //             ＋「就是要拦死，你看一下昔涟模组的反造物主四重判定的相关机制和代码」
            //
            // 口径来源＝昔涟「反造物主」的第五道守卫 `AntimakerInfiniteMaxHpPatch`
            //   （昔涟模组-Boss胜利判定替换范式.md 表内逐字）：
            //     「**一阶段抬/压上限**：`Phase==1 && HpDisplay==2 && amount < MaxHp`
            //       时强制 `amount = MaxHp`（一阶段上限纹丝不动）」
            //   ⇒ 昔涟就是**整段钳回**，不是"按比例放行"。我先前自创的「单次最多削 50%」
            //     步进钳制已按用户裁定作废。
            //
            // 昔涟的门槛是 `Phase == 1`；我方没有阶段（GuZunzheMonsters.cs:499-500 注释：
            //   「昔涟原版是 Phase == 2 && Creature.MaxHp <= 1，我们没有换阶段」），
            //   我方对应的门槛是 `GuZunzheFinalGate.Protects()` ＝「四重闸门未破」，
            //   它已在上方第一行判过 ⇒ 走到这里就等于"昔涟的一阶段"，抬压都钳死。
            //
            // ⚠ 连带后果（已同步处理，见 VictoryUnlocked 处注释）：
            //   削上限通道被封 ⇒ 胜利判据不能再要求 `MaxHp <= 1`，
            //   否则 `ShouldStopCombatFromEnding()` 会恒为 true、尊者战斗永远结束不了。
            if (amount < __instance.MaxHp)
            {
                GD.Print("[蛊界尊者] 拦下一次血量上限下调：请求 " + amount
                         + " → 保持 " + __instance.MaxHp
                         + "（四重闸门未破，上限纹丝不动；控制台/外部改动一律无效）");
                amount = __instance.MaxHp;
                return true;
            }

            // 兜底：任何路径都不允许上限 ≤ 0，否则本体会走 `MaxHp <= 0` 硬杀短路，
            // 完全跳过 Hook.ShouldDie 的防死钩子（第34轮实证）。
            if (amount < 1m) amount = 1m;

            return true;
        }
        catch { return true; }
    }
}

/// <summary>
/// 守卫四的「定向放行闸」（第119轮，修「尊者血量没按道痕一半上涨」）。
///
/// ── 为什么需要它 ──
///   守卫四挂在 <see cref="Creature.SetMaxHpInternal"/>，而本体给血量加成走的正是
///   `CreatureCmd.GainMaxHp` → `SetMaxHp` → `SetMaxHpInternal`（CreatureCmd.cs:1061-1072 / 1113-1123）。
///   该钩子只能收到一个目标数字，**分辨不出是「我方道痕给的 2.2 亿血」还是「别的什么花招」**，
///   于是胜利解锁前的道痕生命被整段钳回原值，日志照打「生命 +223912861」但一滴没进。
///
/// ── 口径 ──
///   默认关闭（＝守卫四照旧全拦）。只有明确知道自己该被放行的调用方，在调用前后
///   <see cref="Open"/> / <see cref="Close"/> 一次；当前只有两处：
///     · 道痕生命 = 道痕/2（GuMonsterDaoHen.cs ApplyDaoHenAsync ③）
///     · 同生共死受伤涨上限（GuTongShengPower.cs AfterDamageReceived ②）
///   压上限通道不受本闸影响（守卫四仍允许压，下限钉 1），胜利进度条完整保留。
///
/// ⚠ ThreadStatic 够用是因为 Godot 战斗逻辑跑在主线程，且本体 SetMaxHp 在调用
///   SetMaxHpInternal **之前没有任何 await**（CreatureCmd.cs:1113-1116）⇒ 不会跨线程丢标记。
///   残余风险：Open 到 Close 之间若有 await 挂起（Heal 的缩放等待），期间主线程恰好
///   给同一只尊者抬上限也会被放行 —— 那同样是给它加血，不破坏四重闸门与胜利判据，可接受。
/// </summary>
internal static class GuMaxHpRaisePass
{
    [ThreadStatic] private static Creature? _target;

    /// <summary>开闸：接下来对 <paramref name="creature"/> 的抬上限允许通过守卫四。</summary>
    internal static void Open(Creature creature) => _target = creature;

    /// <summary>关闸。必须在 finally 里调用，否则闸会一直开着。</summary>
    internal static void Close() => _target = null;

    /// <summary>当前是否正为该生物开闸（引用相等，不按名字比对）。</summary>
    internal static bool IsOpenFor(Creature? creature)
        => creature is not null && ReferenceEquals(_target, creature);
}