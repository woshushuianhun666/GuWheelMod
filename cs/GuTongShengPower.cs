// ─────────────────────────────────────────────────────────────────────────────
//  同生共死（用户 2026-12-11 新增 BUFF）—— 挂在怪物身上
//
//  效果：
//   ① 怪物「生命上限被削」时 → 所有玩家同步削等量上限（玩家保底留 1 上限）
//   ② 怪物「受到伤害」时     → 怪物涨等量上限**并回复等量生命**
//   ③ 普通怪：3 个敌方回合后消失
//   ④ 精英 / BOSS：永不消失；被驱散/净化抹掉也会在下一个敌方回合补挂回来
//
//  ── 参考实现（用户点名）──
//   · ②照 `GuSoulBurningBeastPower`（燃魂巨兽 / SeerSoulBurningBeastPower）：
//     用 `CreatureCmd.GainMaxHp` —— 内部是 SetMaxHp + Heal（CreatureCmd.cs:915-926），
//     **上限与当前血同时上涨**，正是"受伤涨等量上限+回血"。封顶方式（用户 2026-12-11 改）：
//     不再用单次常量，而是照昔涟 RemembranceRules.Multiplier 的 `Math.Pow(2, Clamp(x,0,95))`
//     思路做 2^95 累计封顶；且本体 SetMaxHpInternal 有硬钳 `Math.Min((int)amount, 999999999)`
//     （Creature.cs:499）⇒ 实际封顶 = min(2^95, 999999999 - 当前上限)，**涨不动的溢出部分
//     按等量反噬玩家**（见 ② 的 DamagePlayersAsync）。
//   · ④照 GuDaAi（渴求强者）的 RestoreAllAsync：静态补丁每敌方回合遍历补挂，
//     不依赖 BUFF 自身还活着。挂载写法照 GuDaAiBook.cs:127-135 的
//     `[HarmonyPatch(Hook.AfterSideTurnStart)]` + **void Postfix + `_ = Run()`**
//     （同步 postfix 里 fire-and-forget，是本模组已验证的安全模式）。
//
//  ── ★精英/BOSS 判据（不能想当然）──
//   本体**没有** Room.IsElite / CombatSide.Monster（全库核实：CombatSide 只有
//   None/Player/Enemy，见 CombatSide.cs）。可行判据 = `EncounterModel.RoomType`
//   （EncounterModel.cs:52 抽象属性；战斗中经 Owner.CombatState.Encounter 取，
//   ICombatState.cs:70）。RoomType 在 MegaCrit.Sts2.Core.Rooms。
//
//  ── ★玩家保底为何必须有（实测过本体才写）──
//   CreatureCmd.LoseMaxHp（:939-958）在 newMax < CurrentHp 时**会用 Unblockable
//   伤害把当前血打到新上限** ⇒ 不保底的话同生共死会直接把玩家打死（判负失控）。
//   故削到"上限与当前血都至少留 1"为止，多余部分不削。
//
//  ── ①为何用事件而非钩子 ──
//   AbstractModel 没有"上限变化"钩子，只有 Creature.MaxHpChanged 事件
//   （Creature.cs:332 event Action<int,int>?，参数 old,new）。本模组
//   GuZunzheFinalLock 用过同一事件。AfterApplied += / AfterRemoved -=，
//   handler 只对 newHp<oldHp 反应 ⇒ ②的上涨不会再触发①（无自环）；
//   玩家身上没有本 BUFF，削玩家也不会回灌怪物（无回环）。
//
//  ── 装载 ──
//   静态补丁 GuTongShengMaintainPatch **已登记进 ModEntry Group1 白名单**
//   （不登记会被静默跳过——第 51 轮音乐盒的教训）。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 同生共死。挂在怪物身上：怪削上限→玩家等量削（保底 1）；怪受伤→怪涨等量上限并回血。
/// 普通怪 3 个敌方回合后消失；精英/BOSS 不消失且被抹掉会补挂。
/// </summary>
public sealed class GuTongShengPower : PowerModel
{
    /// <summary>普通怪存活敌方回合数。</summary>
    internal const int NormalRounds = 3;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    private sealed class Data
    {
        public int RoundsLeft = NormalRounds;
        public bool Subscribed;
    }

    protected override object InitInternalData() => new Data();
    private Data D => GetInternalData<Data>();

    // ═════════ ① 上限联动：订阅 Owner 的 MaxHpChanged ═════════

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        Subscribe();
        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        Unsubscribe();
        return Task.CompletedTask;
    }

    private void Subscribe()
    {
        try
        {
            if (D.Subscribed || Owner is null) return;
            Owner.MaxHpChanged += OnOwnerMaxHpChanged;
            D.Subscribed = true;
        }
        catch (Exception e) { GD.PrintErr("[同生共死] 订阅上限事件失败: " + e.Message); }
    }

    private void Unsubscribe()
    {
        try
        {
            if (!D.Subscribed || Owner is null) return;
            Owner.MaxHpChanged -= OnOwnerMaxHpChanged;
            D.Subscribed = false;
        }
        catch { }
    }

    private void OnOwnerMaxHpChanged(int oldHp, int newHp)
    {
        try
        {
            if (_raising) return;                  // ★②正在涨上限，本次变化不是"被削"，不反噬玩家
            int cut = oldHp - newHp;
            if (cut <= 0) return;                  // 只反应上限被削；②的上涨不触发（防自环）
            _ = CutPlayersMaxHpAsync(cut);         // 同步事件里 fire-and-forget（既有安全模式）
        }
        catch (Exception e) { GD.PrintErr("[同生共死] 上限同步失败: " + e.Message); }
    }

    private async Task CutPlayersMaxHpAsync(int cut)
    {
        try
        {
            if (Owner?.CombatState is null) return;
            var ctx = new ThrowingPlayerChoiceContext();
            foreach (Creature pc in Owner.CombatState.PlayerCreatures.ToList())
            {
                if (pc is null || pc.IsDead) continue;
                // ★保底：LoseMaxHp 会用不可格挡伤害把血打到新上限（CreatureCmd.cs:951-954），
                //   不保底会直接打死玩家 ⇒ 上限与当前血都至少留 1，削不满就少削。
                decimal floor = Math.Max(1m, pc.CurrentHp);          // 不产生致死溢出
                decimal target = Math.Max(floor, pc.MaxHp - cut);
                decimal actual = pc.MaxHp - target;
                if (actual <= 0m) continue;
                await CreatureCmd.LoseMaxHp(ctx, pc, actual, null);
            }
            GD.Print("[同生共死] 怪物上限-" + cut + " → 玩家同步削上限（各保底≥1）");
        }
        catch (Exception e) { GD.PrintErr("[同生共死] 玩家削上限失败: " + e.Message); }
    }

    /// <summary>
    /// ★涨过 2^95 之后不再涨上限，溢出部分改为对玩家造成等量伤害（用户 2026-12-11）。
    /// 照昔涟 RemembranceRules.Multiplier 的思路：Math.Pow(2.0, Math.Clamp(x, 0, 95))，
    /// 指数卡 95 是为了**防 double 溢出**（2^1024 会变 Infinity）。
    /// 实际生效封顶还要与本体自身硬钳取小，见 EffectiveGainCap。
    /// </summary>
    internal const double GainCapPowBase = 2.0;
    internal const int GainCapPowExponent = 95;

    /// <summary>本体 SetMaxHpInternal 的硬钳（Creature.cs:499 Math.Min((int)amount, 999999999)）。</summary>
    internal const int EngineMaxHpClamp = 999999999;

    /// <summary>
    /// 2^95 = 3.96e28 远超 int（2.1e9），直接当封顶会溢出。所以实际封顶 =
    /// min(2^95, 本体硬钳 - 当前上限)，即"涨到本体能容纳的极限为止"，
    /// 超出部分按用户要求转为对玩家的等量伤害。
    /// </summary>
    internal static decimal EffectiveGainCap(int currentMaxHp)
    {
        decimal powCap = (decimal)Math.Pow(GainCapPowBase, GainCapPowExponent);
        int room = EngineMaxHpClamp - currentMaxHp;
        if (room < 0) room = 0;
        return Math.Min(powCap, (decimal)room);
    }

    /// <summary>本次涨上限进行中（★防自环：涨上限会触发 MaxHpChanged，①会把它误读成"怪被削上限"）。</summary>
    private bool _raising;

    // ═════════ ② 受伤涨上限+回血（照燃魂巨兽 GainMaxHp）；涨爆后溢出转玩家伤害 ═════════

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner || Owner.IsDead) return;
        decimal dealt;
        try { dealt = result.TotalDamage; } catch { return; }
        if (dealt <= 0m) return;

        // ── 涨上限段：加 _raising 闸门 ──
        // GainMaxHp → SetMaxHp → SetMaxHpInternal 会触发 MaxHpChanged；
        // 本 Power 的 OnOwnerMaxHpChanged 只认"上限变小"，正常涨不会误触发，
        // 但本体 SetMaxHpInternal 同时做 `CurrentHp = Math.Min(CurrentHp, MaxHp)`，
        // 任何边界情况都可能导致 MaxHp 被夹小 ⇒ 用闸门彻底杜绝"怪涨上限反而去削玩家"。
        decimal cap = EffectiveGainCap(Owner.MaxHp);
        decimal gain = Math.Min(dealt, cap);
        decimal overflow = dealt - gain;                   // ★涨爆的部分
        if (gain > 0m)
        {
            _raising = true;
            // ★第119轮：给守卫四开定向放行（闸见 GuZunzheFinalLock.cs 末尾）。
            //   尊者在胜利解锁前涨上限同样会被钳成 0，这里开了才涨得动；finally 必关。
            GuMaxHpRaisePass.Open(Owner);
            try
            {
                // GainMaxHp 内部 = SetMaxHp + Heal ⇒ 上限与当前血同时上涨（燃魂巨兽同款）
                await CreatureCmd.GainMaxHp(Owner, gain);
            }
            catch (Exception e) { GD.PrintErr("[同生共死] 涨上限失败: " + e.Message); }
            finally { _raising = false; GuMaxHpRaisePass.Close(); }
        }

        // ── 溢出反噬：涨不动了，就按等量打到玩家身上 ──
        if (overflow > 0m)
        {
            GD.Print("[同生共死] " + SafeName() + " 已达上限增幅极限(" + EngineMaxHpClamp
                     + ")，溢出 " + overflow + " → 反噬玩家");
            await DamagePlayersAsync(choiceContext, overflow);
        }
        else
        {
            GD.Print("[同生共死] " + SafeName() + " 受伤 " + dealt + " → 上限&生命 +" + gain);
        }
    }

    /// <summary>把溢出量对每个玩家造成等量伤害（Unpowered，避免再被本 BUFF 或其它增伤放大）。</summary>
    private async Task DamagePlayersAsync(PlayerChoiceContext ctx, decimal amount)
    {
        try
        {
            if (Owner?.CombatState is null || amount <= 0m) return;
            foreach (Creature pc in Owner.CombatState.PlayerCreatures.ToList())   // ★快照
            {
                if (pc is null || pc.IsDead) continue;
                await CreatureCmd.Damage(ctx, pc, amount, ValueProp.Unpowered, Owner, null, null);
            }
        }
        catch (Exception e) { GD.PrintErr("[同生共死] 溢出反噬失败: " + e.Message); }
    }

    // ═════════ ③ 普通怪 3 回合倒计时（实例钩子，无需白名单）═════════

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null || side != CombatSide.Enemy) return;      // CombatSide 只有 None/Player/Enemy
        if (IsEliteOrBoss(Owner)) { Subscribe(); return; }          // 精英/BOSS 不倒计时；兜底重订阅
        D.RoundsLeft--;
        if (D.RoundsLeft <= 0)
        {
            GD.Print("[同生共死] " + SafeName() + " 满 " + NormalRounds + " 回合，效果消失");
            await PowerCmd.Remove(this);
        }
    }

    /// <summary>精英/BOSS 判据：EncounterModel.RoomType（本体无 Room.IsElite，见文件头）。</summary>
    internal static bool IsEliteOrBoss(Creature? c)
    {
        try
        {
            RoomType? rt = c?.CombatState?.Encounter?.RoomType;
            return rt == RoomType.Elite || rt == RoomType.Boss;
        }
        catch { return false; }
    }

    private string SafeName()
    {
        try { return Owner?.Name ?? "?"; } catch { return "?"; }
    }
}

/// <summary>
/// ④ 维持/补挂（照 GuDaAiBook.cs:127-135 已验证写法：void Postfix + fire-and-forget）。
/// 每个敌方回合开始，给"精英/BOSS 且当前没有本 BUFF"的怪补挂 ⇒ 被驱散/复活净化抹掉
/// 也会在下一回合回来。普通怪不补（让它按 3 回合自然消失）。
/// ★已登记 ModEntry Group1 白名单，否则被静默跳过。
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuTongShengMaintainPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterSide(IReadOnlyList<Creature> participants)
    {
        // 形参按名取自被 patch 的 Hook.AfterSideTurnStart（只声明需要的即可，
        // GuDaAiEnemyTurnStartPatch 同法）。★不用 CombatManager.State —— 本体没有该属性。
        _ = Run(participants);
    }

    private static async Task Run(IReadOnlyList<Creature> participants)
    {
        try
        {
            if (participants is null) return;
            var ctx = new ThrowingPlayerChoiceContext();
            foreach (Creature c in participants.ToList())      // ★快照，防遍历中被改
            {
                if (c is null || !c.IsAlive || !c.IsMonster || c.IsPet) continue;
                // ★★2026-12-14 第41轮：怪物增益总开关。
                //   「同生共死」是我方给精英/BOSS 加的伤害均摊机制，属"给怪物加的 BUFF"范畴；
                //   关掉后普通怪回到原版（只有玩家自己那一份保留，本就由遗物发起）。
                //   「尊者不受设置影响」⇒ 尊者一律放行。
                if (!GuModSettings.MonsterBuffsActive() && !GuZunzheGuard.IsZunzhe(c)) continue;
                if (GuTongShengPower.IsEliteOrBoss(c) && c.GetPower<GuTongShengPower>() is null)
                {
                    await PowerCmd.Apply<GuTongShengPower>(ctx, c, GuTongShengPower.NormalRounds, c, null, true);
                    GD.Print("[同生共死] 精英/BOSS 补挂：" + (c.Name ?? "?"));
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[同生共死] 维持补丁失败: " + e.Message); }
    }
}
