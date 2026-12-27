// 十大尊者「常驻守护」BUFF 组（2026-12-02 用户需求）。
//
// ── 用户原话 ──
//   「再给尊者常驻，难以杀灭，无实体，人工制品BUFF都是999999999层数，再单独添加硬化外壳BUFF，
//     免疫并反弹暴击和死亡和灾厄和免疫并反弹异常状态。这些BUFF被移除，夺取，偷取时，玩家自动死亡。
//     这些BUFF会每回合判断在不在，不在就加回来，相关代码可以参考赛尔号。
//     参考赛尔号模组的相关代码是每回合保存BUFF的。」
//
// ── 四个 BUFF 的归属（★核对过本体源码，不重复造轮子）──
//   · 无实体  = 本体 `IntangiblePower`      （HpLost 钳到 1）
//   · 人工制品 = 本体 `ArtifactPower`        （挡负面 BUFF）
//   · 硬化外壳 = 本体 `HardenedShellPower`   （每回合限伤 + 递减层）
//   · 常驻守护 = 本文件新建 `GuZunzheEternalGuardPower`（可见的「常驻」标记 + 999999999 层）
//   前三个本体都有且赛尔号也是直接复用（SeerNightEnvoyKupapaPower 用 IntangibleStacks=99、
//   SeerFireSeedEternalPower 用 IntangibleOnApply=5），所以照抄而不自造。
//
// ── 「难以杀灭」= 每场 3 条命（用户 2026-12-02 选定口径）──
//   第 1、2 次致死拦下并满血复活，第 3 次致死才真死（共 3 条命）。
//   状态记在 Power 内部，随战斗结束清空 ⇒ 天然「每场重置」。
//   ⚠ 与既有复活型被动（GuBurningNirvanaPower / 涅槃 / 七封印 等）**串联**而非互相覆盖：
//     本体 ShouldDie 是「所有 listener 都返回 true 才死」，本 Power 只在自己的轮次放行，
//     最终由「所有复活被动都耗尽 + 本 Power 3 条命耗尽」共同决定，不会出现无敌死锁。
//
// ── 「被移除/夺取/偷取 → 玩家自动死亡」──
//   三类操作在实现上是两条路：
//     ① 移除/夺取（把 Power 移出持有者）= `PowerModel.RemoveInternal`
//     ② 偷取（层数被搬走）= `PowerCmd.ModifyAmount` 负向偏移 / `TryModifyPowerAmountReceived` 负值
//   本文件用 `GuZunzheGuardRemovalPatch` 堵 ①，用 `GuZunzheEternalGuardPower` 的
//   `TryModifyPowerAmountReceived` 拦 ②。任一路径命中都直接杀玩家。
//
// ── 「每回合检查，不在就加回来」──
//   参考赛尔号「每回合保存 BUFF」的做法：在 `AfterSideTurnStart` 里逐项核对，
//   缺失就补回 999999999。补回时用 `silent: true`，避免每回合刷日志与特效。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>尊者常驻守护体系的公共常量与工具。全静态无状态。</summary>
internal static class GuZunzheGuard
{
    /// <summary>守护层数：常驻守护 / 无实体 / 人工制品 一律 999999999。</summary>
    internal const int Layers = 999999999;

    /// <summary>硬化外壳固定 9 层（用户 2026-12-13 指定，不再跟随 999999999）。</summary>
    internal const int ShellLayers = 9;

    /// <summary>「难以杀灭」的层数（用户 2026-12-13 指定：9999999 层，可见 BUFF）。</summary>
    internal const int HardToKillLayers = 9999999;

    /// <summary>
    /// ★R936（2026-12-25 用户：「人意的星怒口牙 …… 尊者 boss 的四重守护 buff 将变为 9」）：
    /// 守护层数覆盖值。0 = 不覆盖（走原 999999999 / 9999999）；9 = 四重守护一律降到 9 层。
    ///
    /// 只覆盖**守护补挂**这条链（无实体 / 人工制品 / 常驻守护 / 难以杀灭），
    /// 不动 <see cref="Layers"/> 这个常量本身——`GuZunzheFinalLock` 有拿它当"血上限兜底值"的用法，
    /// 改常量会把那里一起改成 9 点血（事故风险），故另开一个只读属性给补挂链用。
    /// 由事件设定、由开战钩子消费、由新局钩子清零。
    /// </summary>
    internal static int LayerOverride;

    /// <summary>守护补挂实际用的层数（含人意覆盖）。</summary>
    internal static int GuardLayers => LayerOverride > 0 ? LayerOverride : Layers;

    /// <summary>「难以杀灭」实际用的层数（含人意覆盖）。</summary>
    internal static int HardToKillLayersNow => LayerOverride > 0 ? LayerOverride : HardToKillLayers;

    /// <summary>
    /// ★R957（夕模组式「对 BOSS 的强化」）：硬化外壳实际层数 = 9 + 设置里的额外层。
    /// 额外层默认 0 ⇒ 口径与之前完全一致（天意岔「尊者 BOSS 不发生任何变化」照旧成立）；
    /// 想在配置台/设置页试强化，把「三元问道·尊者强化（外壳额外层）」往上拉即可。
    /// 与削弱（LayerOverride=9）走同一根轴，两者可同时观察。
    /// </summary>
    internal static int ShellLayersNow
    {
        get
        {
            int extra = 0;
            try { extra = GuModSettings.BossShellExtra; }
            catch { extra = 0; }
            return ShellLayers + Math.Max(0, extra);
        }
    }

    /// <summary>每场战斗的命数（用户 2026-12-02 选定：每场 3 条命）。</summary>
    internal const int LivesPerCombat = 3;

    /// <summary>复活时回血比例（百分比）。</summary>
    internal const int ReviveHpPercent = 100;

    /// <summary>该生物是否为十大尊者（含召唤出来的尊者）。</summary>
    internal static bool IsZunzhe(Creature? c)
    {
        try { return c is not null && c.Monster is GuZunzheMonsterBase eg && eg.IsZunzhe; }
        catch { return false; }
    }

    /// <summary>该尊者是否还处于「不许死」状态（即还有守护 BUFF 或还有命）。</summary>
    internal static bool IsProtected(Creature? c) => IsZunzhe(c) && (c?.GetPower<GuZunzheEternalGuardPower>() is not null);

    /// <summary>取玩家的生物（用于反噬击杀）。先取快照，再交给调用方遍历。</summary>
    internal static List<Creature> AlivePlayers(Creature? self)
    {
        var list = new List<Creature>();
        try
        {
            var cs = self?.CombatState;
            if (cs is null) return list;
            foreach (var p in cs.Players)
            {
                var c = p?.Creature;
                if (c is not null && !c.IsDead) list.Add(c);
            }
        }
        catch { }
        return list;
    }

    /// <summary>
    /// 反噬：玩家触发「移除/夺取/偷取尊者守护 BUFF」时直接死亡。
    /// 用 CreatureCmd.Kill 走正式死亡管线（会正常触发死亡结算与失败判定）。
    ///
    /// ★★ 2026-12-10 误杀修复（godot.log 4986 行事故）：
    ///   原版不判施加者 ⇒ 无极搜索(Debuff)开战挂尊者、尊者自己人挂的 GuDefensePower、
    ///   系统补挂路径……任何 debuff 碰到尊者都触发"玩家触犯→全灭"。
    ///   修法：加 offender 参数（可空）。传入时**只有玩家方（IsPlayer）才反噬**；
    ///   怪物方/系统（null）施加 = 免疫但免杀。不传 offender 的旧调用
    ///   （移除守护 BUFF 那条路, Patches.cs:118）保持原"必杀"语义不变——
    ///   那条路本体签名里本来就没有施加者信息可取。
    ///   与用户 12-02 原话对齐：杀玩家的触发条件是「守护BUFF被移除/夺取/偷取」，
    ///   「施加异常状态」在你设定里是"免疫并**反弹**"，从来不是"杀"。
    /// </summary>
    internal static async Task KillOffenderAsync(Creature? self, string reason, Creature? offender = null)
    {
        try
        {
            // ★闸门：拿得到施加者时，非玩家方一律不反噬（免疫/吞掉仍然生效，只是不杀人）
            if (offender is not null && !offender.IsPlayer)
            {
                GD.Print("[蛊界尊者] " + reason + " 的施加者非玩家方（"
                         + (SafeName(offender)) + "）→ 免疫但不反噬");
                return;
            }
            foreach (var pc in GuZunzheGuard.AlivePlayers(self))
            {
                GD.PrintErr("[蛊界尊者] 玩家触犯「" + reason + "」→ 直接死亡");
                await CreatureCmd.Kill(pc, null, true);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 反噬击杀失败: " + e.Message); }
    }

    /// <summary>取生物标识用于日志（异常安全）。</summary>
    internal static string SafeName(Creature? c)
    {
        try { return c?.ModelId.Entry ?? "?"; } catch { return "?"; }
    }
}

/// <summary>
/// 尊者常驻守护（用户 2026-12-02）。
/// 承担五件事：① 每场 3 条命 ② 守护 BUFF 被夺取/偷取时反噬玩家 ③ 暴击免疫并反弹
/// ④ 灾厄免疫并反弹 ⑤ 异常状态免疫并反弹。
/// </summary>
public sealed class GuZunzheEternalGuardPower : PowerModel
{
    private sealed class Data
    {
        /// <summary>本场已用掉的命数（0 = 满命）。</summary>
        public int LivesUsed;
        /// <summary>是否正在复活演出中（期间禁止结束战斗、禁止被攻击）。</summary>
        public bool IsReviving;
    }

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>层数是资源不是层数语义，且绝不允许被负向修改（负值会被 TryModifyPowerAmountReceived 拦）。</summary>
    public override bool AllowNegative => false;

    /// <summary>持有时常驻：主人死亡也不自动移除（复活链路要靠它）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    /// <summary>主人死亡不触发 Fatal（否则复活前就被判负）。</summary>
    public override bool ShouldOwnerDeathTriggerFatal() => false;

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    /// <summary>本场命数是否已耗尽（3 条命全部用掉）。供四重判定读取。</summary>
    internal bool LivesExhausted => D.LivesUsed >= GuZunzheGuard.LivesPerCombat;

    // ══════════════════════════════════════════════════════════════
    //  ① 每场 3 条命
    // ══════════════════════════════════════════════════════════════

    public override bool ShouldDie(Creature creature)
    {
        if (creature != Owner) return true;                  // ★对其他目标一律放行，别写成全局
        // ★战斗收尾放行：否则灾厄/消亡（force=false 的 Kill）杀不动，本体重试 10 次后抛异常，
        //   表现为「怪杀不掉、点结束回合没反应」。见 GuCombatEndGate.cs 事故实录。
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;

        // ★★ 第34轮：用户指定「难以杀灭」改为 9999999 层的可见 BUFF。
        //   本体 Hook.ShouldDie 遍历监听者，**第一个返回 false 的接管复活**。
        //   若这里仍按「3 条命」抢先否决，新层数永远轮不到触发。
        //   ⇒ 有层数时把否决权让给 GuHardToKillPower（本能力返回 true = 不否决）。
        var htk = Owner?.GetPower<GuHardToKillPower>();
        if (htk is not null && htk.Amount > 0) return true;

        return D.LivesUsed >= GuZunzheGuard.LivesPerCombat;  // 3 条命耗尽才允许真死
    }

    public override bool ShouldStopCombatFromEnding() => D.IsReviving;

    /// <summary>复活演出期间禁止被继续攻击，避免「刚复活又被秒」的观感崩坏。</summary>
    public override bool ShouldAllowHitting(Creature creature)
    {
        if (creature != Owner) return true;
        return !D.IsReviving;
    }

    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (creature != Owner || Owner is null) return;
        if (D.LivesUsed >= GuZunzheGuard.LivesPerCombat) return;

        // ★★ 第34轮：同上，有「难以杀灭」层数时交由 GuHardToKillPower 演出复活，本能力不抢。
        var htk = Owner.GetPower<GuHardToKillPower>();
        if (htk is not null && htk.Amount > 0) return;

        D.IsReviving = true;
        D.LivesUsed++;

        try
        {
            decimal target = Math.Max(1m, Math.Floor(Owner.MaxHp * GuZunzheGuard.ReviveHpPercent / 100m));
            await CreatureCmd.SetCurrentHp(Owner, target);
            await GuReviveCleanse.CleanseOnReviveAsync(Owner, this);   // 复活即清负面（用户 2026-12-11）
            await GuZunzheGuardRefill.RestoreDaoHenAsync(Owner);        // ★第38轮：死亡会清掉道痕，复活后补回
            GD.Print("[蛊界尊者] " + SafeName() + " 触发「难以杀灭」第 " + D.LivesUsed
                     + "/" + GuZunzheGuard.LivesPerCombat + " 条命，回血至 " + target);
        }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 复活失败: " + e.Message); }
        finally { D.IsReviving = false; }
    }

    // ══════════════════════════════════════════════════════════════
    //  ③ 暴击免疫并反弹
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 暴击判定在本模组是 `GuCriticalStrikePower`（命中层数 ×10% 概率、1.5 倍伤害）。
    /// 它走 `ModifyDamageMultiplicative`，判定结果存在其 internal Data.IsCrit。
    /// 这里在伤害结算前读取：若打向本尊者的是暴击，则把伤害归零并反噬攻击者。
    /// </summary>
    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Owner) return 1m;
        if (dealer is null || dealer == Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        try
        {
            var crit = dealer.GetPower<GuCriticalStrikePower>();
            if (crit is null || !crit.IsCurrentlyCritical()) return 1m;

            GD.Print("[蛊界尊者] 暴击被硬化外壳免疫并反弹 → 反噬 " + SafeNameOf(dealer));
            _ = ReflectAsync(dealer);
            return 0m;                                   // 完全免伤
        }
        catch { return 1m; }
    }

    // ══════════════════════════════════════════════════════════════
    //  ④⑤ 灾厄 + 异常状态：一律免疫并反弹
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 灾厄与异常状态的统一拦截点（本体唯一入口 `Hook.ModifyPowerAmountReceived` → 本方法）。
    ///
    /// 判定顺序：
    ///   1. 不是打给本尊者的 → 放行
    ///   2. 是灾厄（<see cref="DoomPower"/>）→ 免疫，反噬施加者，层数归 0
    ///   3. 是负向层数（偷取/夺取）→ 反噬施加者，层数归 0
    ///   4. 是可见的 Debuff（异常状态）→ 免疫，反噬施加者，层数归 0
    ///   5. 其余（Buff）→ 放行
    ///
    /// ★为什么把「偷取」也放这里：偷取在本体是「负数 Apply 到新主人」，
    ///   对**原主人**表现为 `PowerCmd.ModifyAmount(-n)`，最终同样汇到这条链；
    ///   再加 `GuZunzheGuardRemovalPatch` 堵 `RemoveInternal`，两条路就都齐了。
    /// </summary>
    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target,
        decimal amount, Creature? giver, out decimal modifiedAmount)
    {
        modifiedAmount = amount;

        if (target != Owner) return false;                       // 1
        if (canonicalPower is null) return false;

        // ★★ 2026-12-10 误杀修复：下面三类"施加类"反噬**只对玩家方生效**。
        //   免疫/抹掉层数照旧执行（用户设定就是免疫），只是不再无差别杀玩家。
        //   事故根因：无极搜索是 Debuff 且开战无条件挂给怪物方 ⇒ 原版走到第 4 分支
        //   直接全灭玩家（godot.log 4986）。giver 为 null（系统施加）同样不杀。
        //   "该杀"的场景只剩：玩家主动施加，以及 Patches.cs 那条"移除守护 BUFF"路。

        // 2. 灾厄：挂上来就抹掉
        if (canonicalPower is DoomPower)
        {
            modifiedAmount = 0m;
            Strike(giver, "对尊者施加灾厄");
            return true;
        }

        // 3. 负向层数：夺取/偷取
        if (amount < 0m)
        {
            modifiedAmount = 0m;
            Strike(giver, "夺取/偷取尊者增益");
            return true;
        }

        // 4. 异常状态（可见 Debuff）
        try
        {
            if (canonicalPower.GetTypeForAmount(amount) == PowerType.Debuff && canonicalPower.IsVisible)
            {
                modifiedAmount = 0m;
                Strike(giver, "对尊者施加异常状态");
                return true;
            }
        }
        catch { }

        // ★★ 4.5 2026-12-14 第41轮（用户：「要为尊者免疫击晕和封属性和封攻击意图」）：
        //   封印类 Power 全部是 **Buff 类型**，走不到上面第 4 分支，必须在这里单拦。
        //     我方：GuSeerAttackCardSealPower / GuSeerSkillCardSealPower / GuSeerStatusCardSealPower /
        //           GuSeerBigAttackSealPower / GuSeerHeavenMartialSealPower / GuSeerPineSealPower /
        //           GuSeerQuicksandSoulSealPower（均继承 GuDaoHenBuffPowerBase → Type => Buff）
        //     赛尔号：SeerSealAttackPower（封攻击意图）/ SeerSealAttributePower（封属性）
        //           （`Type => (PowerType)0` = Buff，`IsVisibleInternal => false`）
        //   按**类型名字符串**判，不引用对方程序集 ⇒ 两边一次覆盖。
        //
        //   ★处置取舍：只免疫、不反噬击杀。理由：这两类在语义上是「控制」而不是「伤害/偷取」，
        //     且类型标为 Buff；若这里调 Strike，玩家用一张封印卡打尊者就会立刻死，
        //     惩罚过重且与用户本轮"免疫"的本意不符。要保留死亡惩罚请走第 2/3/4 分支的原有场景。
        try
        {
            if (GuZunzheControlImmunity.IsSealLike(canonicalPower.GetType().Name))
            {
                modifiedAmount = 0m;
                GD.Print("[蛊界尊者] 免疫封印（" + canonicalPower.GetType().Name + "）→ "
                    + (Owner?.Monster?.GetType().Name ?? "尊者") + "，施加方 "
                    + (giver is null ? "系统" : (giver.IsPlayer ? "玩家" : "怪物"))
                    + "，层数归 0");
                return true;
            }
        }
        catch { }

        return false;                                            // 5. Buff 放行
    }

    /// <summary>
    /// 施加类触发的统一处置：玩家**从牌里**施加 → 反噬击杀；
    /// 怪物方/系统派发/被动/自施 → 只免疫不杀人（免疫已由调用方 modifiedAmount=0 完成）。
    ///
    /// ★★ 2026-12-14 第37轮：这是「不出牌被判死」的修复点。
    ///   原来只判 `giver?.IsPlayer == true` 就杀，结果**系统派发**也把玩家判死了：
    ///   godot.log 两处都是整局 `Player 1 chose cards []`，开战第 1 回合就死。
    ///   施加者的具体来源有三类会被误判：
    ///     ① 第三方补丁改写 applier（BaseLib `SelfApplyDebuffPatch`）
    ///     ② 我方自己「以玩家 Creature 作 applier 给敌方挂状态」的系统派发
    ///        （`GuShijueSlow.cs:75` 北冥冰魄体缓慢 / `GuQiMen.cs:302-303` 奇门满盘 / `GuTianDao.cs:142`）
    ///     ③ 回合结算、遗物、被动等根本不来自卡牌的路径
    ///   ⇒ 加一道闸门 `GuZunzheCardSourceGate.FromCard`：必须**同时**满足
    ///     「施加者是玩家」+「这条链路带实体卡来源」才反噬。
    ///   验收口径（用户定）：新开一局不出牌不能死；主动给尊者上 debuff 仍然要死。
    /// </summary>
    private void Strike(Creature? giver, string reason)
    {
        if (giver?.IsPlayer == true && GuZunzheCardSourceGate.FromCard)
        {
            _ = GuZunzheGuard.KillOffenderAsync(Owner, reason, giver);
            return;
        }
        try
        {
            // 区分两种「不杀」的原因，方便实机判读：施加者不是玩家 / 是玩家但非卡牌来源。
            string why = giver?.IsPlayer == true
                ? "系统派发/被动/自施（非卡牌来源）"
                : "非玩家方（" + GuZunzheGuard.SafeName(giver) + "）";
            GD.Print("[蛊界尊者] " + reason + " 来自" + why + "→ 已免疫，不反噬");
        }
        catch { }
    }

    // ══════════════════════════════════════════════════════════════
    //  ⑥ 每回合核对：守护 BUFF 不在就加回来（参考赛尔号每回合保存 BUFF）
    // ══════════════════════════════════════════════════════════════

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null || Owner.IsDead) return;
        if (!participants.Contains(Owner)) return;

        try { await GuZunzheGuardRefill.EnsureAllAsync(Owner); }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 每回合补 BUFF 失败: " + e.Message); }
    }

    // ══════════════════════════════════════════════════════════════

    private string SafeName()
    {
        try { return Owner?.ModelId.Entry ?? "?"; } catch { return "?"; }
    }

    private static string SafeNameOf(Creature c)
    {
        try { return c.ModelId.Entry ?? "?"; } catch { return "?"; }
    }

    /// <summary>反弹伤害给攻击者：以目标最大生命的 10% 计，至少 1 点。</summary>
    private async Task ReflectAsync(Creature attacker)
    {
        try
        {
            if (attacker is null || attacker.IsDead || Owner is null) return;
            decimal dmg = Math.Max(1m, Math.Floor(Owner.MaxHp * 0.1m));
            // Unpowered = 来源是 Power/遗物类伤害；Unblockable = 无视格挡
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), attacker, dmg,
                ValueProp.Unpowered | ValueProp.Unblockable, null, null, null);
        }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 反弹伤害失败: " + e.Message); }
    }
}

/// <summary>
/// 「难以杀灭」——用户 2026-12-13 指定：9999999 层的可见 BUFF。
///
/// 与 <see cref="GuZunzheEternalGuardPower"/> 的分工：
///   · 常驻守护 负责暴击/灾厄/异常状态免疫、反噬、每回合补挂；
///   · 本 Power 只负责「 deaths 」：每被击杀一次扣 1 层并满血复活，层数清零才允许真死。
///     （旧实现是内部 3 条命、不可见；用户要求改成可显示的 9999999 层。）
///
/// ⚠ 本体 ShouldDie 是「所有 listener 都返回 true 才死」，故本类只在自己这一票上判层数，
///   常驻守护那票仍按它自己的 3 条命算，两者串联不会死锁。
/// </summary>
public sealed class GuHardToKillPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>层数是资源，不允许负向（偷取会先被 TryModifyPowerAmountReceived 拦掉）。</summary>
    public override bool AllowNegative => false;

    public override int DisplayAmount => Amount;

    // ★第 114 轮修：原写成 public override，但线上 v0.115 本体 PowerModel.IsVisibleInternal 是
    //   protected virtual（实测反编译线上 sts2.dll :166），C# 不允许放大可访问性 ⇒ CS0507 直接编译失败。
    //   本文件 mtime 20:37 晚于我方 20:36 装机，属装机后被外部改动。基类默认本就返回 true，改后语义不变。
    protected override bool IsVisibleInternal => true;

    /// <summary>主人死亡不自动移除（复活链路要靠它续命）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    /// <summary>主人死亡不触发 Fatal（否则复活前就被判负）。</summary>
    public override bool ShouldOwnerDeathTriggerFatal() => false;

    /// <summary>复活演出期间禁止被继续攻击。</summary>
    private bool _reviving;

    public override bool ShouldDie(Creature creature)
    {
        if (creature != Owner) return true;                  // ★只对本人生效
        // ★战斗收尾放行：否则灾厄/消亡（force=false 的 Kill）杀不动，
        //   本体重试 10 次后抛异常，表现为「怪杀不掉、点结束回合没反应」。
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;
        return Amount <= 0;
    }

    public override bool ShouldStopCombatFromEnding() => _reviving;

    public override bool ShouldAllowHitting(Creature creature)
    {
        if (creature != Owner) return true;
        return !_reviving;
    }

    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (creature != Owner || Owner is null) return;
        if (Amount <= 0) return;

        _reviving = true;
        try
        {
            await PowerCmd.ModifyAmount(new ThrowingPlayerChoiceContext(), this, -1m, Owner, null, true);
            decimal target = Math.Max(1m, Owner.MaxHp);
            await CreatureCmd.SetCurrentHp(Owner, target);
            await GuReviveCleanse.CleanseOnReviveAsync(Owner, this);   // 复活即清负面
            string name;
            try { name = Owner.ModelId.Entry ?? "?"; } catch { name = "?"; }
            GD.Print("[蛊界尊者] " + name + " 触发「难以杀灭」，剩余 " + Amount + " 层");
        }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 难以杀灭复活失败: " + e.Message); }
        finally { _reviving = false; }
    }
}

/// <summary>
/// 守护 BUFF 的逐项补挂：常驻守护 / 无实体 / 人工制品 / 硬化外壳。
/// 四项各自独立 try/catch，任一项失败不影响其余（同 GuMonsterDaoHen.ApplyAsync 的教训）。
/// </summary>
internal static class GuZunzheGuardRefill
{
    /// <summary>把守护全部核对一遍。硬化外壳固定 9 层，其余补到 999999999。</summary>
    internal static async Task EnsureAllAsync(Creature c)
    {
        if (c is null || c.IsDead) return;
        if (!GuZunzheGuard.IsZunzhe(c)) return;

        var ctx = new ThrowingPlayerChoiceContext();

        await EnsureAsync<GuZunzheEternalGuardPower>(ctx, c);
        await EnsureAsync<IntangiblePower>(ctx, c);
        await EnsureAsync<ArtifactPower>(ctx, c);
        // ★ 2026-12-13 用户指定：硬化外壳固定 9 层（不再跟随 999999999）。
        //   本体 HardenedShellPower 每次限伤会递减层数，9 层会被打光；
        //   existing.Amount < want 分支会在下回合自动补回 9，无需另设逻辑。
        // ★ R957：改读 ShellLayersNow（9 + 配置的额外层，默认额外 0＝仍为 9）。
        await EnsureAsync<HardenedShellPower>(ctx, c, GuZunzheGuard.ShellLayersNow);
        // ★ 2026-12-13 新增「难以杀灭」9999999 层可见 BUFF。
        // ★ R936：改读 HardToKillLayersNow（人意岔把它降到 9）。
        await EnsureAsync<GuHardToKillPower>(ctx, c, GuZunzheGuard.HardToKillLayersNow);
    }

    /// <summary>
    /// ★2026-12-17 第198轮：「前有古人」召唤体的<strong>安全守护子集</strong>。
    ///
    /// 用户要求「召唤出来的尊者怪物要有尊者的所有 BUFF」。真正的 <see cref="EnsureAllAsync"/>
    /// 第一行是 <c>if (!GuZunzheGuard.IsZunzhe(c)) return;</c>，那里**故意不改**（见 GuGurenRules
    /// 与 GuEconomyPatch.IsZunzhe 的裁定注释），所以召唤体走不到它，这里单独给一条路。
    ///
    /// 为什么不能直接调 EnsureAllAsync —— 五项里 <c>GuZunzheEternalGuardPower</c> 会把玩家打爆：
    /// 它的 Strike 分支（本文件 :360~366）在「施加者是玩家 且
    /// <c>GuZunzheCardSourceGate.FromCard</c>」时 <c>KillOffenderAsync</c> 击杀施加者，
    /// 挂到玩家自己的召唤体上 = 玩家打牌打自己宠物就当场暴毙。
    ///
    /// 于是子集只保留四项，均已逐条核过本体不惩罚攻击者：
    /// <list type="bullet">
    /// <item><description><c>IntangiblePower</c> —— 只是把受伤钳到 1（ModifyHpLostAfterOsty / ModifyDamageCap）。</description></item>
    /// <item><description><c>ArtifactPower</c> —— 只在 TryModifyPowerAmountReceived 挡可见 debuff。</description></item>
    /// <item><description><c>HardenedShellPower</c> 9 层 —— 纯限伤。</description></item>
    /// <item><description><c>GuHardToKillPower</c> 9999999 层 —— ShouldDie 首行
    /// <c>if (creature != Owner) return true;</c> 只对本人生效，且
    /// <c>GuCombatEndGate.AllowDeathForCombatEnd</c> 在战斗收尾时放行，不会把本场焊死。</description></item>
    /// </list>
    ///
    /// 同样<strong>不挂</strong>的还有：荆棘（按尊者道痕会放大到 5000~999 万，玩家 AOE 自杀）、
    /// 同生共死（溢出等量反噬玩家）、<c>GuZunzheFinalLockPower</c> / <c>GuZunzheFinalGate.Register</c>
    /// （锁死胜利条件）、<c>RefuseDetach</c> / <c>Protected</c>（导致战斗结束摘不掉人 → 下一场脏状态）。
    /// 这几项若要翻转，请用户明确一句话，不要我自己加。
    /// </summary>
    internal static async Task EnsureGurenSubsetAsync(Creature c)
    {
        if (c is null || c.IsDead) return;

        var ctx = new ThrowingPlayerChoiceContext();

        await EnsureAsync<IntangiblePower>(ctx, c);
        await EnsureAsync<ArtifactPower>(ctx, c);
        await EnsureAsync<HardenedShellPower>(ctx, c, GuZunzheGuard.ShellLayers);
        await EnsureAsync<GuHardToKillPower>(ctx, c, GuZunzheGuard.HardToKillLayers);

        GD.Print("[古人][尊者] 守护子集已补挂（无实体/人工制品/外壳" + GuZunzheGuard.ShellLayers
                 + "层/难以杀灭" + GuZunzheGuard.HardToKillLayers + "层）→ " + (c.Name ?? "?"));
    }

    /// <summary>
    /// ★2026-12-14 第38轮：复活后补回道痕体系。
    /// 根因：本体 `Creature.RemoveAllPowersAfterDeath()`（Creature.cs:672）会摘掉所有
    /// `ShouldPowerBeRemovedAfterOwnerDeath()==true` 的 Power，而修为/道痕/道痕·血气/
    /// 荆棘/同生共死/元素属性都没覆写该开关 ⇒ 死亡瞬间清空；上游 ApplyDaoHenAsync 又有
    /// `Box.DaoHenApplied`「每场只装一次」闸门，复活后不会重跑 ⇒ 用户看到「复活后没道痕」。
    /// 这里按 Box 里已固定的道痕值核对补齐（只补不减，可重复调用）。
    /// </summary>
    internal static async Task RestoreDaoHenAsync(Creature c)
    {
        try
        {
            if (c is null || c.IsDead) return;
            int turn = GuMonsterRank.Of(c);
            var (daoHen, _) = GuMonsterRank.DaoHenOf(c, out _);
            if (daoHen <= 0) return;
            await GuMonsterDaoHen.RestoreAfterReviveAsync(c, turn, daoHen);
        }
        catch (Exception e) { GD.PrintErr("[蛊界道痕自愈] 尊者补挂失败: " + e.Message); }
    }

    /// <summary>单项核对：有就补齐到满层，没有就新建。layers ≤ 0 时用默认 999999999。</summary>
    private static async Task EnsureAsync<T>(PlayerChoiceContext ctx, Creature c, int layers = -1)
        where T : PowerModel
    {
        int want = layers > 0 ? layers : GuZunzheGuard.Layers;
        try
        {
            var existing = c.GetPower<T>();
            if (existing is null)
            {
                await PowerCmd.Apply<T>(ctx, c, want, c, null, true);
                GD.Print("[蛊界尊者] 补挂 " + typeof(T).Name + " ×" + want);
                return;
            }
            if (existing.Amount < want)
            {
                await PowerCmd.ModifyAmount(ctx, existing, want - existing.Amount, c, null, true);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 补挂 " + typeof(T).Name + " 失败: " + e.Message); }
    }
}