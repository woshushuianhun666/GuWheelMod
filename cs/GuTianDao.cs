// 蛊界·天道 · 仙道杀招改造（2026-12-01 新增）。
//
// 用户需求：
//   「天道·仙道杀招改造 遗物和 BUFF，再加一个右键遗物可以随时开启关闭的选项。
//     效果参考银狼中的繁育机制相关代码，复刻到我们模组中，所有怪物，所有幕，每一层。」
//
// ── 银狼「繁育」到底做了什么（逐条对照，见 reference\silverwolf 的 PropagationPower）──
//   ① 给场上的敌人挂 PropagationPower，并记下它的原始生命上限；
//   ② 锁血：Damage 结算到「当前血 - 1」就截断（ModifyHpLostAfterOstyLate），
//      所以它永远打不死，只会停在 1 点血；
//   ③ ShouldDie 一律返回 false（只在自己分裂时放行），即「拒绝死亡」；
//   ④ 血量掉到 1 之后，运行时把自定义 MoveState 塞进状态机（States[id] = move），
//      再 SetMoveImmediate(该招, true) 强制它下回合执行；
//   ⑤ 那招的内容 = 把自己杀掉 + 生成 2 个残血子体（新 CreatureCmd.Add(CreateCreature(...))）。
//   ⇒ 归纳：**打不死 → 掉到 1 血 → 强制分裂 → 变成两个**。
//
// ── 本文件的复刻方式（针对「所有怪物、所有幕、每一层」做了三处改造）──
//   ① 对象从「某只特定 Boss」扩到**全部敌人**：每场战斗开场遍历敌方，逐个挂上；
//   ② 「哪一层」扩到**所有幕所有层**：用「战斗开始」钩子而不是楼层钩子，自然覆盖每一层；
//   ③ 「分裂」不新增怪物模型（那要给每只怪都注册子体，不现实），改成
//      **在原有回合里额外执行一次攻击**，伤害 = 该怪物意图伤害 × 系数 ——
//      视觉与手感上就是「打不死、越打越凶」，机制骨架与银狼完全同源。
//
// ── 为什么不硬搬 CreateCreature ──
// 银狼能分裂是因为它的子体是**自家注册的怪物**（DecimillipedeSegmentFront 等）。
// 给「任意怪物」凭空造子体要复制 MonsterModel 的 CanonicalInstance 并注册进战斗，
// 一旦战斗槽位/意图表对不上就会静默崩战斗（历史上踩过）。所以本轮先做**稳定的那一半**：
// 锁血 + 拒死 + 掉到 1 血触发强化。分裂若要真做，必须单独立项实测。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>天道·仙道杀招改造 的全局规则与开关。</summary>
internal static class GuTianDaoRules
{
    /// <summary>配置键：右键遗物开关（默认开）。</summary>
    internal const string Key = "tiandao_sz";

    /// <summary>冷却：同一只怪物在多少回合内不会再次因低血触发强化。</summary>
    internal const int CooldownTurns = 1;

    /// <summary>是否启用（遗物开关 + 配置开关都开才生效）。</summary>
    internal static bool Enabled => GuModSettings.GetBool(Key, true);

    /// <summary>
    /// ★2026-12-11 实测事故：原来这里是个 bool 闸门 _armedThisCombat，只在 OnCombatStart 复位，
    ///   而 OnCombatStart **全工程没有任何调用点**，OnCombatEnd 又只挂在伏鹤面板路径上。
    ///   ⇒ 第一场打完如果没走到那条清理，之后每一场都在 _armedThisCombat 处静默早退，
    ///     表现就是「天道/分裂从此永久失效」。
    /// 现改成**记战场实例**：闸门值是当前这场 CombatState 的引用，换一场（引用变了）自动重新布置，
    /// 不依赖任何"战斗结束"接线，永不卡死。
    /// </summary>
    private static MegaCrit.Sts2.Core.Combat.ICombatState? _armedIn;

    internal static void OnCombatStart()
    {
        _armedIn = null;
        GuSplitTracker.ResetCombat();   // ★分裂次数每场重算
    }

    internal static void OnCombatEnd()
    {
        _armedIn = null;
        // ★实测：OnCombatStart 目前**没有任何调用点**（grep 全工程只命中定义本身），
        //   可靠接线点只有本函数（被 GuFuheBoard.cs:544 调用）。故此处也清一次，双保险：
        //   无论走哪条路，下一场都从 0 开始计，不会因上一场撑满上限而永久失效。
        GuSplitTracker.ResetCombat();
    }

    /// <summary>
    /// 给场上所有敌人挂上「天道」BUFF。每场战斗只做一次。
    /// 用户要求「所有怪物，所有幕，每一层」⇒ 挂在战斗开始，而不是某层某幕。
    ///
    /// ★2026-12-11 实测「日志里一条 [天道] 都没有」的两条根因，一并修掉：
    ///  ① **原来从 `me.Creature.CombatState` 取战场**——NCombatUi.Activate 触发时机可能还没
    ///    给角色节点赋 CombatState，于是 `state is null` 静默 return，连日志都不打。
    ///    ⇒ 改为**直接用补丁入参的 CombatState**（本体 NCombatUi.Activate 的 Postfix 本来就带它，
    ///      与同文件 GuWheelPatch 里 GuWheelBodyPowers.ApplyAsync(me, state) 同一口径），
    ///      取不到再退回 `me.Creature.CombatState`。
    ///  ② **闸门改成比对战场实例**（见 _armedIn），换一场自动重开，不再依赖无调用点的复位。
    ///  ③ 三个早退分支全部补打印：以后再出问题，日志能直接指出卡在哪一条。
    /// </summary>
    internal static void ArmAll(Player? me, MegaCrit.Sts2.Core.Combat.CombatState? stateArg = null)
    {
        try
        {
            if (!Enabled)
            {
                GD.Print("[天道] 未布置：配置开关关闭（键 " + Key + "）");
                return;
            }

            MegaCrit.Sts2.Core.Combat.ICombatState? state = stateArg;
            if (state is null)
            {
                try { state = me?.Creature?.CombatState; } catch { state = null; }
            }
            if (state is null)
            {
                GD.PrintErr("[天道] 未布置：拿不到 CombatState（入参与 Creature 都为空）");
                return;
            }
            if (ReferenceEquals(_armedIn, state))
            {
                GD.Print("[天道] 本场已布置过，跳过");
                return;
            }

            if (me is null)
            {
                GD.PrintErr("[天道] 未布置：本地玩家为空");
                return;
            }

            _armedIn = state;
            // PowerCmd.Apply 需要 PlayerChoiceContext，这里建一个"系统发起"的上下文
            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.HookPlayerChoiceContext(
                me, MegaCrit.Sts2.Core.Context.LocalContext.NetId ?? 0UL,
                MegaCrit.Sts2.Core.Entities.Multiplayer.GameActionType.Combat);

            int n = 0;
            foreach (Creature foe in AllFoes(state, me.Creature))
            {
                if (foe is null || foe.IsDead) continue;
                if (foe.Monster is null) continue;
                try
                {
                    if (!foe.HasPower<GuTianDaoPower>()) n++;
                    _ = PowerCmd.Apply<GuTianDaoPower>(ctx, foe, 1m, me.Creature, null, true);
                }
                catch (Exception e) { GD.PrintErr("[天道] 给 " + foe.Name + " 挂 BUFF 失败: " + e.Message); }
            }
            GD.Print("[天道] 本场战斗已给 " + n + " 个敌人挂上「仙道杀招改造」（锁血 + 拒死）");
        }
        catch (Exception e) { GD.PrintErr("[天道] 布置失败: " + e.Message); }
    }

    /// <summary>取全部存活敌方，与 GuXianDaoShaZhao 同一口径（优先 HittableEnemies）。</summary>
    internal static List<Creature> AllFoes(ICombatState state, Creature me)
    {
        try
        {
            var list = state.HittableEnemies?.Where(c => c is not null && !c.IsDead).ToList();
            if (list is not null && list.Count > 0) return list;
        }
        catch { }
        try
        {
            var list = state.GetOpponentsOf(me)?.Where(c => c is not null && !c.IsDead).ToList();
            if (list is not null) return list;
        }
        catch { }
        return new List<Creature>();
    }
}

/// <summary>
/// 天道·仙道杀招改造 BUFF —— 挂在**敌人**身上。
///
/// 对照银狼 PropagationPower 的三条硬核钩子：
///   · <see cref="ModifyHpLostAfterOstyLate"/>：把致命伤害截到「留 1 血」；
///   · <see cref="ShouldDie"/>：一律拒绝死亡（自己分裂/被强制清场时放行）；
///   · <see cref="AfterCurrentHpChanged"/>：血掉到 1 → 立刻布下强化。
///
/// ⚠ 这三处都是**本体留的正规扩展点**，不需要打补丁改别人的代码，也不碰 Description 枚举，
///   是风险最低的做法（对照：本工程 GuDaoHenBuffPowerBase 就用了同样的 ShouldDie 覆写）。
/// </summary>
public sealed class GuTianDaoPower : PowerModel
{
    /// <summary>是否正在执行「分裂/强化」结算，期间放行死亡与伤害。</summary>
    private bool _resolving;

    /// <summary>
    /// ★2026-12-13 新增：是否已经「布下分裂」。银狼 PropagationPower 用同名字段防重入。
    /// 分裂进行中必须让 ShouldDie 放行、让锁血与低血触发闭嘴，否则
    /// 母体杀不掉、子体又各自再触发一轮。
    /// </summary>
    private bool _splitting;

    /// <summary>上一次触发强化的回合号，用于冷却。</summary>
    private int _lastTriggerTurn = -99;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>
    /// 银狼那招的关键：把这次掉血截到「最多扣到剩 1 血」，所以**永远打不死**。
    /// 只看自己、只对正数伤害生效，与 PropagationPower 完全一致。
    /// </summary>
    public override decimal ModifyHpLostAfterOstyLate(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming timing)
    {
        try
        {
            if (target != Owner) return amount;
            if (_resolving || _splitting) return amount;
            if (amount <= 0m) return amount;
            decimal room = Owner.CurrentHp - 1m;
            if (room < 0m) room = 0m;
            return Math.Min(amount, room);
        }
        catch { return amount; }
    }

    /// <summary>
    /// 拒绝死亡。
    ///
    /// ★2026-12-13 重写（对照银狼 PropagationPower.ShouldDie ＋本体 CreatureCmd.cs:612/665-677）
    /// 本体判定是 `if (force || MaxHp<=0 || Hook.ShouldDie(...))`：我们返回 false 就进
    /// 「拦住死亡」分支 —— 本体随后调 AfterDeath(wasRemovalPrevented:true) 与
    /// AfterPreventingDeath，然后 **若 IsDead 仍为真就带 recursion 重试 Kill，到 10 层抛
    /// InvalidOperationException**。所以"拒死"必须配一个"把血拉回 1"的动作（见
    /// <see cref="AfterPreventingDeath"/>），否则要么血量停在 0 直接抛异常，
    /// 要么永远没有下一次触发点 ⇒ 表现为「怪没分裂、也没打死」。
    /// 放行死亡的三种情形：自己正在分裂／战斗已收尾／本场分裂次数已封顶。
    /// </summary>
    public override bool ShouldDie(Creature creature)
    {
        if (creature != Owner) return true;
        if (_resolving || _splitting) return true;
        // ★战斗收尾必须放行：灾厄/消亡走 CreatureCmd.Kill(creature, null)（force=false），
        //   这里一律返回 false 会让本体重试 10 次后抛
        //   "Combat is ending, but something is continually preventing the last creature from being killed!"
        //   ⇒ 表现为「怪杀不掉、点结束回合没反应」。详见 GuCombatEndGate.cs 事故实录。
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;
        // 分裂已封顶 ⇒ 不再拒死，让这只怪正常阵亡（否则收尾同样会撞上面那条递归异常）
        if (!GuSplitTracker.Allow()) return true;
        return false;
    }

    /// <summary>
    /// ★★2026-12-13 补上缺失的主入口：本体拦住死亡之后该干什么。
    ///
    /// 银狼繁育真正的触发点是这个钩子（reference\silverwolf\decompiled\
    /// Silverwolf.SilverwolfCode.Character\PropagationPower.cs:301 → 内部先
    /// `CreatureCmd.SetCurrentHp(Owner, 1m)` 再 Arm()），**不是** AfterCurrentHpChanged。
    /// 我方上一轮只做了 AfterCurrentHpChanged（"血量掉到 1 才分裂"），而实战中伤害几乎都是
    /// 从 >1 直接砸到 0（过量伤害），根本不会在 1 血上产生一次血量变动 ⇒ 一条日志都没有。
    ///
    /// 本体侧的依据（gameproj\src\Core\Commands\CreatureCmd.cs:665-677）：
    ///   else { if (recursion >= 10) throw ...;
    ///          await Hook.AfterDeath(..., wasRemovalPrevented: true, 0f);
    ///          await Hook.AfterPreventingDeath(runState, combatState, preventer, creature);
    ///          if (creature.IsDead) await KillWithoutCheckingWinCondition(..., recursion + 1); }
    /// ⇒ 拦住死亡时 Creature 的 CurrentHp 已经被 LoseHpInternal 清成 0（IsDead 为真），
    ///   本体会**立刻重试杀**。所以这里必须先把血拉回 1：
    ///   · SetCurrentHp 内部会把 IsDead 清零（CreatureCmd.cs:891-908，还会播复活动画），
    ///     并**主动再发一次 AfterCurrentHpChanged** ⇒ 我方低血分支顺路就布下分裂；
    ///   · IsDead 变假 ⇒ 上面那条 `if (creature.IsDead)` 不成立，递归到此终止，不会抛异常。
    /// </summary>
    public override async Task AfterPreventingDeath(Creature creature)
    {
        try
        {
            if (creature != Owner) return;
            if (_resolving || _splitting) return;
            if (Owner.Monster is null) return;
            if (GuCombatEndGate.AllowDeathForCombatEnd) return;   // 收尾期不救，让它正常阵亡
            if (!GuSplitTracker.Allow()) return;                  // 封顶了也不救

            GD.Print("[天道] " + Owner.Name + " 死亡被拦住 —— 拉回 1 血并布下分裂");
            await MegaCrit.Sts2.Core.Commands.CreatureCmd.SetCurrentHp(Owner, 1m);

            // SetCurrentHp 只在「数值真的变了」时才发 AfterCurrentHpChanged；
            // 兜底直接布一次（Arm 内有 _splitting / 1 血 / 封顶 三重幂等判定，不会重复分裂）
            Arm(Owner);
        }
        catch (Exception e) { GD.PrintErr("[天道] 拦死后续处理失败: " + e.Message); }
    }

    /// <summary>血量变化后检查是否已到 1 血，是则布下强化。</summary>
    public override Task AfterCurrentHpChanged(Creature creature, decimal delta)
    {
        try
        {
            if (creature != Owner) return Task.CompletedTask;
            if (_resolving || _splitting || Owner.IsDead) return Task.CompletedTask;
            if (Owner.CurrentHp != 1m) return Task.CompletedTask;

            // ★2026-12-11 修：本 BUFF 挂在**怪物**身上，而怪物Creature.Player 恒为 null
            //   （Creature.cs:103 `public Player? Player { get; }`，只有己方/宠物才有值），
            //   原来 SafeTurn 取不到就回 0 ⇒ turn 永远等于 0，第一次触发把 _lastTriggerTurn
            //   置成 0 之后，0-0=0 < 1 冷却 ⇒ **同一只怪此后永远不再触发**。
            //   现改为：取不到真实回合数就返回 -1，此时**跳过冷却判定**，
            //   防套娃交给 GuSplitTracker 的每场封顶（默认 6 次）＋子体不挂天道兜底。
            int turn = SafeTurn();
            if (turn >= 0)
            {
                if (turn - _lastTriggerTurn < GuTianDaoRules.CooldownTurns) return Task.CompletedTask;
                _lastTriggerTurn = turn;
            }
            Arm(creature);
        }
        catch (Exception e) { GD.PrintErr("[天道] 低血触发失败: " + e.Message); }
        return Task.CompletedTask;
    }

    /// <summary>
    /// ★★2026-12-13 第二条入口：**怪被直接打死**时也要分裂。
    ///
    /// 实测（godot.log 2026-12-13 17:05）：本场给 1 个敌人挂上 BUFF 成功，但**分裂零触发、
    /// 连"被打到 1 血"的打印都没有** ⇒ 锁血那条路在实战中没接住（伤害从 >1 直接砸到 0，
    /// 不会在 1 血上产生一次血量变动）。所以除了 <see cref="AfterPreventingDeath"/>，
    /// 还必须照**本体自己的官方范式** InfestedPower.AfterDeath
    /// （gameproj\src\Core\Models\Powers\InfestedPower.cs:21-36）在死亡之后生娃：
    /// 本体在 CreatureCmd.cs:626 用 `wasRemovalPrevented: false` 分发到这里，
    /// 且此刻母体的死亡流程已在进行中，我们只管把子体 Add 进去。
    /// 与繁育同源的三条判据：只认自己、`wasRemovalPrevented` 为假（拦死那条走别的钩子）、
    /// 不在自己正分裂时重入。
    /// </summary>
    public override async Task AfterDeath(
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext choiceContext,
        Creature target, CardModel? source, bool wasRemovalPrevented, float deathAnimLength)
    {
        try
        {
            if (target != Owner) return;
            if (_splitting || _resolving)
            {
                GD.Print("[天道] 分裂跳过：" + Owner.Name + " 正在分裂/结算中");
                return;
            }
            if (wasRemovalPrevented)
            {
                GD.Print("[天道] 分裂跳过：拦死分支（走 AfterPreventingDeath）");
                return;
            }
            if (Owner.Monster is null) return;
            // ★2026-12-15 第190轮（用户：「怪物被灾厄和消亡杀死不会分裂，修复一下」）：
            //   原来这里用的是 AllowDeathForCombatEnd（= IsOverOrEnding），
            //   而灾厄 DoomPower.DoomKill 走 Kill(force:false) 先把血清 0 时，
            //   怪**还没被移出 Enemies**（移除在 CreatureCmd.cs:756-763）⇒ 那一刻 IsCombatEnding
            //   已经为真 ⇒ 闸门开着 ⇒ 分裂被取消 ⇒ 只有正常伤害打死才分裂。
            //   改用 CombatTrulyOver：只在"这场真的不在了"时才不加怪，收尾动画窗口照官方
            //   InfestedPower.cs:21-36（死亡回调里直接 await CreatureCmd.Add）继续建子体。
            //   ⚠ 上面 ShouldDie 里那条 AllowDeathForCombatEnd 放行**不许动**，
            //     那是防本体重试 10 次抛 InvalidOperationException 的命门（见 GuCombatEndGate 头部实录）。
            if (GuCombatEndGate.CombatTrulyOver)
            {
                // 控制台/秒杀把场上最后一只杀掉时，战斗已判结束 ⇒ 这里必须早退，
                // 否则在 "Combat is ending" 状态里加怪会把本体卡死（见 GuCombatEndGate 头部实录）。
                GD.Print("[天道] 分裂跳过：" + Owner.Name + " 阵亡时战斗已结束（收尾期不加怪）");
                return;
            }
            if (!GuSplitTracker.Allow())
            {
                GD.Print("[天道] 分裂跳过：本场已分裂 " + GuSplitTracker.Used + "/" + GuSplitTracker.MaxPerCombat + " 次（封顶）");
                return;
            }

            GD.Print("[天道] " + Owner.Name + " 阵亡 —— 走 AfterDeath 分裂（母体已死）");
            await SplitAsync(Owner, parentAlreadyDead: true);
        }
        catch (Exception e) { GD.PrintErr("[天道] AfterDeath 分裂失败: " + e.Message); }
    }

    /// <summary>
    /// 取"当前第几回合"。取不到返回 <c>-1</c>（调用方据此跳过冷却判定，不能当 0 用）。
    /// 本体没有 ICombatState.Turn，回合数只在玩家的 PlayerCombatState.TurnNumber 上，
    /// 所以怪物要从 RunManager 拿本地玩家（与同文件 StrikeBackAsync 同一写法）。
    /// </summary>
    private int SafeTurn()
    {
        try
        {
            int t = Owner.Player?.PlayerCombatState?.TurnNumber ?? -1;
            if (t >= 0) return t;
        }
        catch { }
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            if (rm is not null && rm.IsInProgress)
            {
                var me = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState());
                int t = me?.PlayerCombatState?.TurnNumber ?? -1;
                if (t >= 0) return t;
            }
        }
        catch { }
        return -1;
    }

    /// <summary>
    /// 布下「仙道杀招改造」这一招（对照银狼的 Arm()）。
    /// 与银狼唯一的差别：那招的内容不是"杀自己造子体"，而是**立刻再补一刀**。
    /// </summary>
    /// <summary>
    /// 掉到 1 血后的处置。
    /// ★2026-12-11 用户实测反馈"怪物死亡没有分裂成两个"——本文件当初只做了锁血+拒死+补一刀，
    ///   分裂被当成"以后再说"（见文件头 ③ 与"为什么不硬搬 CreateCreature"）。本轮照
    ///   **本体自己的官方范式**补上真分裂：`InfestedPower.AfterDeath`
    ///   （gameproj\src\Core\Models\Powers\InfestedPower.cs:21-36）——
    ///   `ModelDb 取原型 → ToMutable() → CreatureCmd.Add(model, CombatState, side, slot)`，
    ///   与银狼繁育同源（银狼那步就是 CreateCreature + CreatureCmd.Add）。
    ///   优先分裂；分裂不可行（槽位/封顶/已收尾）时才退回原来的"补一刀"，保证不丢手感。
    /// </summary>
    private void Arm(Creature self)
    {
        try
        {
            var mon = self.Monster;
            if (mon is null) return;
            if (self.IsDead) return;
            if (_splitting) return;   // ★已在分裂中，不重复布招（AfterPreventingDeath 与低血钩子会各来一次）

            if (GuSplitTracker.Allow() && GuCombatEndGate.AllowDeathForCombatEnd == false)
            {
                GD.Print("[天道] " + self.Name + " 被打到 1 血 —— 执行分裂（一分为二）");
                _ = SplitAsync(self);
                return;
            }

            GD.Print("[天道] " + self.Name + " 被打到 1 血 —— 仙道杀招改造触发（拒绝死亡，补一刀兜底）");
            _ = StrikeBackAsync(self);
        }
        catch (Exception e) { GD.PrintErr("[天道] 布招失败: " + e.Message); }
    }

    /// <summary>
    /// 真分裂：生成 2 只残血子体，然后母体退场（照银狼"杀自己造子体"的语义）。
    ///
    /// ★四条防事故：
    ///  ① 先 await Cmd.Delay 再动战场——本方法由 AfterCurrentHpChanged（伤害管线中途）
    ///    触发，`_ =` 会同步跑到第一个 await，不先让出就会在结算中途改战场；
    ///  ② 克隆**原型**（ModelDb.GetByIdOrNull）而不是 self.Monster——战斗实例的
    ///    MaxHp/意图状态已被本场改造过，直接克隆会把"1 血"一起带过去（银狼繁育记的是
    ///    原始上限，同一个道理）；取不到原型才退回克隆战斗实例；
    ///  ③ 槽位：Encounter.Slots 多数遭遇是空表（EncounterModel.cs:172 默认 Array.Empty），
    ///    GetNextSlot 会返回空串 ⇒ 退回 null，交给引擎默认站位（**视觉是否重叠待实机确认**）；
    ///  ④ 每场分裂次数封顶（GuSplitTracker）＋战斗收尾不再加怪，防"无限分裂"与收尾期改战场。
    /// 全程 try/catch，任何一步失败都只是"这次没分裂成"，绝不中断战斗。
    /// </summary>
    /// <param name="parentAlreadyDead">
    /// ★2026-12-13：母体是从 <see cref="AfterDeath"/> 这条路进来的（已经被打死、绕过了锁血），
    /// 此时不能按"还活着"来早退，末尾也不必再杀一次。
    /// </param>
    private async Task SplitAsync(Creature self, bool parentAlreadyDead = false)
    {
        // ★防重入：从此刻起 ShouldDie 放行、锁血闭嘴、低血触发闭嘴
        //   （银狼 PropagationPower 全程用 _splitting 做同一件事）
        _splitting = true;
        try
        {
            var state = self.CombatState;
            var mon = self.Monster;
            if (state is null || mon is null)
            {
                // ★第202轮：原来这里静默 return，一条日志都没有 ⇒ 现场只看到「执行分裂」
                //   却查不到为什么没出子体。零日志＝无证据，一律补打印。
                GD.PrintErr("[天道] 分裂中止：" + self.Name + " 取不到战斗状态或怪物模型"
                            + "（state=" + (state is null ? "null" : "ok")
                            + " mon=" + (mon is null ? "null" : "ok") + "）");
                GuSplitTracker.Noted();
                return;
            }

            // ① 让出当前结算：先播完掉血表现，再改战场（也避开伤害管线中途改集合）
            // ★本体**没有 Cmd.Delay**，只有 Cmd.CustomScaledWait(快, 标准, ignoreCombatEnd)
            //   （Cmd.cs:69）。
            // ★★2026-12-15 第190轮修正：原来传的是 true，**语义与当时的注释正好相反**。
            //   本体判定是 `ignoreCombatEnd || !CombatManager.Instance.IsEnding`（Cmd.cs:38/:71），
            //   即 ignoreCombatEnd=true ⇒「就算收尾也照样等」；false 才是「收尾时跳过等待」。
            //   ⇒ 改回 false：
            //     · 正常伤害杀死（IsEnding 为 false）：条件为真 ⇒ **照旧等待，行为完全不变**；
            //     · 灾厄/消亡走进 AfterDeath（收尾窗口）：条件为假 ⇒ 跳过等待立即建子体，
            //       不在死亡流水线里挂一个 0.35 秒的真实定时器（AfterDeath 的 body 会被
            //       Hook 层 await ⇒ 真等就会拖住死亡流程）。
            await MegaCrit.Sts2.Core.Commands.Cmd.CustomScaledWait(0.15f, 0.35f, false);

            // ★第190轮：同上，换用 CombatTrulyOver，理由见 AfterDeath 处注释。
            if (GuCombatEndGate.CombatTrulyOver)
            {
                // ★第202轮：原来静默 return ⇒ 现场只有「执行分裂」没有下文，无从定罪。
                GD.Print("[天道] 分裂跳过：" + self.Name + " 等待期间本场已结束（不加怪）");
                GuSplitTracker.Noted();
                return;
            }

            // ★★第202轮（用户：「怪物被灾厄和消亡杀死不会分裂」的**真凶**）：
            //   上面那句 await 期间，我们为了改战场已经把 ShouldDie 放行（_splitting=true），
            //   而本体拦死那条路本来就带着「IsDead 为真就重试击杀」的尾巴
            //   （CreatureCmd.cs:665-677）⇒ 母体就在这 0.35 秒里**真的死了**。
            //   旧写法 `if (self.IsDead && !parentAlreadyDead) return;` 于是静默早退：
            //     现场表现＝有「被打到 1 血 —— 执行分裂」、有「分裂跳过：正在分裂/结算中」
            //     （母体真死时 AfterDeath 被 _splitting 挡掉），但**永远没有「分裂出 N 只子体」**。
            //   灾厄/消亡走 Kill(force:false) ⇒ 正好命中这条拦死分支 ⇒
            //   表现为「普通攻击补刀能分裂，被灾厄/消亡打死就不分裂」。
            //   ⇒ 母体是在我们自己手里死的，就按「母体已死」继续分：子体照建，
            //     末尾不再补刀（parentAlreadyDead=true 会跳过 Kill），也不会让死亡流程二次进入。
            if (self.IsDead && !parentAlreadyDead)
            {
                parentAlreadyDead = true;
                GD.Print("[天道] " + self.Name + " 在分裂等待期间真的阵亡 —— 按母体已死继续分裂");
            }

            // ② 取原型作克隆源
            //   ★类型在 Models 下（MonsterModel.cs 就在 gameproj\src\Core\Models\ 根，
            //     不是 Models\Monsters——那边只有各怪物子类，别凭直觉写）。
            MegaCrit.Sts2.Core.Models.MonsterModel? proto = null;
            try
            {
                proto = MegaCrit.Sts2.Core.Models.ModelDb.GetByIdOrNull<
                    MegaCrit.Sts2.Core.Models.MonsterModel>(self.ModelId);
            }
            catch { proto = null; }
            if (proto is null) proto = mon;

            // ③ ★2026-12-13 第68轮：站位不再指望槽位。
            //   根因（源码级，详见 sts2mod\诊断-子体重叠与全属性速度-第68轮-20261213.md §8.1）：
            //   · 本体 NCombatRoom.AddCreature:555 只在 **SlotName != null** 时才给落点，
            //     为 null 时节点完全不摆位 ⇒ 停在 _enemyContainer 原点 ⇒ 全叠一起；
            //   · 普通遭遇战没声明 SlotNames，EncounterModel.GetNextSlot(:241) 无空槽时返回
            //     **string.Empty** ⇒ 老代码 `if (!string.IsNullOrEmpty(s))` 过滤成 null；
            //   · 也不能硬塞假槽名：EncounterSlots == null 时本体 :559 直接 throw。
            //   ⇒ 照银狼做法（SwarmDisasterPositionPatch.cs:7 同挂 NCombatRoom.AddCreature）：
            //     CreateCreature 先建对象 → 登记期望站位 → CreatureCmd.Add(单参) 入场
            //     → GuSplitAddCreaturePatch 的 Postfix 里做避让落位。
            Vector2 parentPos = Vector2.Zero;
            bool hasPos = false;
            try
            {
                var pNode = self.GetCreatureNode();
                if (pNode is not null) { parentPos = pNode.GlobalPosition; hasPos = true; }
            }
            catch { }

            int made = 0;
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    var child = proto.ToMutable();
                    // 签名已核实：CombatState.cs:240 / ICombatState.cs:138
                    //   public Creature CreateCreature(MonsterModel monster, CombatSide side, string? slot)
                    var creature = state.CreateCreature(child, self.Side, null);
                    if (creature is null) continue;
                    // i==0 先往左探，i==1 先往右（银狼 CreateChild 的 Side 同写法）
                    GuSplitPlacement.Register(creature, parentPos, hasPos, (i == 0) ? -1 : 1);
                    // ★单参重载 CreatureCmd.cs:54 是 `public static async Task Add(Creature creature)`，
                    //   await 之后是 void ⇒ 不能 `var c = await Add(...)`（实测 CS0815）。
                    //   入场后的实体就是 CreateCreature 返回的 creature 本身。
                    await MegaCrit.Sts2.Core.Commands.CreatureCmd.Add(creature);
                    var c = creature;
                    made++;
                    // 子体残血：各自上限的一半（照繁育"半血子体"的手感）
                    try
                    {
                        decimal half = Math.Max(1m, Math.Floor(c.MaxHp / 2m));
                        if (c.CurrentHp > half)
                            await MegaCrit.Sts2.Core.Commands.CreatureCmd.SetCurrentHp(c, half);
                    }
                    catch { }
                    // 子体不再挂天道（ArmAll 只在开战挂）⇒ 只会分裂一代，不会无限套娃
                }
                catch (Exception e) { GD.PrintErr("[天道] 生成子体失败: " + e.Message); }
            }

            if (made == 0)
            {
                // ★失败也要记账：不记账会让这只怪一直停在 1 血反复重试（ShouldDie 仍拦死），
                //   靠每场封顶计数保证最多试 MaxPerCombat 次后正常阵亡，
                //   绝不出现"杀不掉的怪"。
                GuSplitTracker.Noted();
                GD.PrintErr("[天道] 两只子体都没生出来，计入次数后退回补一刀（本场已用 "
                            + GuSplitTracker.Used + "/" + GuSplitTracker.MaxPerCombat + "）");
                await StrikeBackAsync(self);
                return;
            }

            GuSplitTracker.Noted();
            GD.Print("[天道] " + self.Name + " 分裂出 " + made + " 只子体（本场第 "
                     + GuSplitTracker.Used + "/" + GuSplitTracker.MaxPerCombat + " 次）");
            GuSplitShout.Shout(self, "分裂");

            // 母体退场：force=true 绕过一切防死（含我们自己的 ShouldDie），
            // 与我方 GuAscension.cs:100 / GuChengZunTribulation.cs:228 同一写法。
            // ★AfterDeath 路线进来时母体已经死了，本体紧接着自己会把它移出场（CreatureCmd.cs:628-636），
            //   再补一刀会让死亡流程二次进入。
            if (!parentAlreadyDead)
            {
                _resolving = true;
                try { await MegaCrit.Sts2.Core.Commands.CreatureCmd.Kill(self, null, true); }
                finally { _resolving = false; }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[天道] 分裂失败: " + e.Message);
        }
        finally
        {
            // ★三种出口（早退／正常／异常）都必须复位，否则：
            //   _splitting 卡 true ⇒ ShouldDie 永久放行 ⇒ 这只怪"防死"失效；
            //   _resolving 卡 true ⇒ 锁血永久失效。
            _resolving = false;
            _splitting = false;
        }
    }

    /// <summary>
    /// 低血反击：把这只怪物当前意图的伤害再打一遍（不打牌、不消耗能量）。
    /// 用 try/catch 全包，任何一步失败都只是"这次没加成"，绝不中断战斗。
    /// </summary>
    private async Task StrikeBackAsync(Creature self)
    {
        try
        {
            var state = self.CombatState;
            if (state is null) return;
            // ICombatState 没有 Player 属性 ⇒ 从 RunManager 取本地玩家
            // （与 GuFuDi.LocalMe 同一写法）。
            Player? local = null;
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                if (rm is not null && rm.IsInProgress)
                    local = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState());
            }
            catch { }
            var target = local?.Creature;
            if (target is null || target.IsDead) return;

            int dmg = EstimateIntentDamage(self);
            if (dmg <= 0) dmg = 3;   // 兜底：意图读不到就给一点固定伤害，保证"改造"有手感

            GD.Print("[天道] " + self.Name + " 补充一击，伤害 " + dmg);
            await CreatureCmd.Damage(null, target, dmg, ValueProp.Move, self);
        }
        catch (Exception e) { GD.PrintErr("[天道] 补充一击失败: " + e.Message); }
    }

    /// <summary>
    /// 估算该怪物「当前意图」的伤害。
    /// 判据来自银狼骇入那条经验：意图是运行时从现有状态反射推导出来的，不同类型字段不同，
    /// 所以这里用反射逐项试，读不到就返回 0（上层有兜底）。
    /// </summary>
    private static int EstimateIntentDamage(Creature self)
    {
        try
        {
            object? intents = self.Monster?.NextMove?.Intents;
            if (intents is null) return 0;

            var list = intents as System.Collections.IEnumerable;
            if (list is null) return 0;

            int best = 0;
            foreach (object? it in list)
            {
                if (it is null) continue;
                int v = ReadInt(it, "Damage") ?? 0;
                int times = ReadInt(it, "HitCount") ?? ReadInt(it, "Hits") ?? 1;
                if (times < 1) times = 1;
                int total = v * times;
                if (total > best) best = total;
            }
            return best;
        }
        catch { return 0; }
    }

    private static int? ReadInt(object obj, string name)
    {
        try
        {
            var p = obj.GetType().GetProperty(name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (p is null) return null;
            object? v = p.GetValue(obj);
            if (v is int i) return i;
            if (v is decimal d) return (int)d;
            if (v is float f) return (int)f;
            return null;
        }
        catch { return null; }
    }
}

/// <summary>
/// 天道·仙道杀招改造 遗物。右键开/关（对照用户「加一个右键遗物可以随时开启关闭的选项」）。
/// </summary>
public sealed class GuTianDaoRelic : RelicModel
{
    /// <summary>★初始遗物：开局就在身上，与其他功能遗物一致。</summary>
    public override RelicRarity Rarity => RelicRarity.Starter;

    public override bool ShowCounter => true;

    /// <summary>遗物角标：开 = 1，关 = 0，玩家一眼可辨。</summary>
    public override int DisplayAmount => GuTianDaoRules.Enabled ? 1 : 0;
}