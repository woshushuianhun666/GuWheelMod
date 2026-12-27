// 十大尊者「杀玩家计数 → 满血复活 → 达阈值推进下一层」体系
// （2026-12-14 第 40 轮首装；2026-12-15 第 183 轮按用户新口径重写计数与阈值）
//
// ── 用户原话（第 40 轮）──
//   「尊者怪物杀死玩家9~99次时候会让玩家自动前进下一层，
//     （玩家触发坏结局，成为尊者怪物的辛苦奴隶）加文本就可以」
//   「尊者每次杀死玩家会让玩家满血复活」
//
// ── 用户原话（第 183 轮，本轮口径，优先级更高）──
//   「尊者击杀你多少次都可以」
//   「改成每个尊者击杀99次就会自动给出坏结局，不用等你回合结束才自动前进下一层」
//   「并且显示你被击杀了多少次，还有尊者的伤害」
//   ⇒ ① 击杀次数**不设总上限**；② 阈值改成 **每位尊者各自 99 次**；
//     ③ 达标后**立刻**弹坏结局并切层，不等回合/本场结束。
//
// ── 为什么挂在「尊者身上」而不是玩家身上 ──
//   `Hook.ShouldDie` 遍历的是 `runState.IterateHookListeners(combatState)`，
//   而 `CombatState.IterateHookListeners()` 会把**双方所有生物身上的 Powers**
//   全部加进列表（CombatState.cs:423-440：`list.AddRange(creature.Powers)`，
//   `_allies` 与 `_enemies` 都遍历）。
//   ⇒ 尊者身上的 Power 同样能被玩家的判死流程看到，`ShouldDie(playerCreature)` 有效。
//
// ── 复活怎么做（复用本体自己的「防死」通道，不自己造）──
//   `CreatureCmd.KillWithoutCheckingWinCondition`（CreatureCmd.cs:664-677）：
//     `if (force || MaxHp <= 0 || Hook.ShouldDie(...))` → 真死
//     `else` → `Hook.AfterDeath(wasRemovalPrevented: true)` + `Hook.AfterPreventingDeath(preventer, creature)`
//   ⇒ 只要本 Power 的 `ShouldDie` 对玩家返回 false：
//     ① 玩家不会被真死、不会被摘钩子（`DeactivateHooks`）、不会走 `LoseCombat`；
//     ② 本 Power 的 `AfterPreventingDeath` 会被本体回调，在那里回满血即可。
//   ★ 必须 `ShouldStopCombatFromEnding() => true`，否则「全员 0 血」时战斗仍会被判负。
//
// ── ★★ 第 183 轮根因：为什么旧的 `_killCount` 做不到「每个尊者各 99」 ──
//   `Hook.ShouldDie`（Hook.cs:2350-2370）遍历监听者，**第一个**返回 false 的就被
//   当成 preventer 并结束遍历；`Hook.AfterPreventingDeath`（:1107-1114）也**只回调
//   那一个** preventer。
//   ⇒ 十位尊者并存时，永远只有遍历顺序最前那位被回调，其余九位 `_killCount` 恒为 0，
//     "每位尊者各自计满 99" 在旧结构下不可能实现。
//   ⇒ 改为：由「真正打死玩家的那位尊者」在 `AfterDamageGiven` 里**自己上报**台账。
//     可行性已核实时序：`CreatureCmd.cs:438` 先 `await Hook.AfterDamageGiven(...)`，
//     `:440` 才用 `result.WasTargetKilled` 分流，`:457` 才真正 `Kill(...)`
//     ⇒ 进钩子时 `DamageResult.WasTargetKilled`（DamageResult.cs:112）已可用。
//   ⇒ 台账（`GuZunzheKillTracker`）按尊者对象引用分桶，故能真正做到各算各的 99。
//
// ── 两条击杀通道都要上报，且互斥不会重复计数 ──
//   ① 伤害型：本文件 `AfterDamageGiven` 判 `result.WasTargetKilled`。
//   ② 秒杀型：`GuZunzheInstantKill` 走 `CreatureCmd.Kill()`，**不产生 DamageResult**，
//      所以 ① 看不到它 ⇒ 由秒杀方在 `Kill()` 之前自己调 `ReportKill(...)`。
//      两者互斥：秒杀只在「目标尚未死」时触发（InstantKill 自己判 `target.IsDead`）。
//
// ── 达标后为什么仍把「切层」放在 AfterPreventingDeath 而不是上报现场 ──
//   上报点（伤害结算中）复活演出还没跑；若当场 `EnterAct`，玩家可能带着 0 血进下一层。
//   ⇒ 上报现场只做两件事：弹坏结局文本（用户要的"立刻给结果"）＋ 置全场静态标记；
//     随后本体必然回调 `AfterPreventingDeath` → 复活演出 `await` 完成后 → 立即换幕。
//     全程不等回合结束、不等 `AfterCombatEnd`。
//   ★ 换幕手法照我方实机跑通的无尽模式（GuEndless.RunLoopAsync）：
//     `TaskHelper.RunSafely` 入队 → 等一帧 → `EnterAct(cur+1)`；
//     本体内部会 `ExitCurrentRooms()` → `CombatRoom.Exit` → `CombatManager.Reset(graceful:true)`，
//     把压在栈里的战斗房间连同回合循环一起正常终止，**不走判负**。
//   ★ 第 121 轮旧教训仍生效：达标后必须放开 `ShouldStopCombatFromEnding`（`_advanceDone`），
//     否则本场永不结束 → 尊者能杀几百次也不推进（实机曾数到 717 次）。
#nullable enable
using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 尊者「每位尊者各杀玩家 99 次 → 玩家触发坏结局 → 立刻自动前进下一层」
/// ＋「每次击杀后玩家满血复活（次数不设上限）」。
/// </summary>
public sealed class GuZunzheKillPlayerCyclePower : PowerModel
{
    /// <summary>
    /// 触发坏结局所需击杀次数。
    /// ★ 第 183 轮用户口径：「改成每个尊者击杀99次就会自动给出坏结局」
    ///   ⇒ 从第 40 轮的 9 改为 **99**，且口径是**每位尊者各自**计满，不是全场合计。
    /// </summary>
    internal const int KillThreshold = 99;

    /// <summary>
    /// ★ 第 183 轮：达标标记改为**全场静态**。
    /// 十位尊者并存时"任一位满 99 就切层"是全场唯一结果，放实例字段会出现
    /// "每个实例各自 pending、各自想切一次"的歧义。
    /// </summary>
    private static bool _advancePending;

    /// <summary>切层全局只执行一次（多个尊者实例的收尾钩子都会尝试触发）。</summary>
    private static bool _advanceDone;

    /// <summary>本场是否已经为「本尊者」打过日志首报（避免每段伤害都刷日志）。</summary>
    private bool _reportedOnce;

    /// <summary>上次同步到面板的本尊者击杀数，用于少刷层数。</summary>
    private int _shownCount = -1;

    public override PowerType Type => PowerType.Buff;

    /// <summary>Counter：层数＝**本尊者**已击杀次数，面板上直接看得到各自进度。</summary>
    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    /// <summary>尊者身上的常驻标记，死亡也不摘（本场计数要用）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    /// <summary>
    /// 玩家还站得住就还没到判负的时刻。
    /// ★ 第 121 轮修正：坏结局已经生效后必须放开，否则本场永远结束不了，
    ///   于是「本场结束后才切层」永远等不到 → 尊者可以杀玩家几百次也不推进（实机 717 次）。
    /// </summary>
    public override bool ShouldStopCombatFromEnding() => !_advanceDone;

    /// <summary>
    /// ★ 第 121 轮：换幕完成后（`_advanceDone`）本能力才放开「判死接管」。
    ///   换幕**过程中**必须继续拦住判死 —— 否则 FadeOut/收尾窗口里尊者再补一刀会把整局判负，
    ///   坏结局反而变成真失败。
    /// </summary>
    private static bool Released => _advanceDone;

    /// <summary>本场战斗开始时清全场静态标记（由 HUD 装配补丁在战斗房间离场时调）。</summary>
    internal static void ResetCombatFlags()
    {
        _advancePending = false;
        _advanceDone = false;
    }

    /// <summary>
    /// 玩家死不死由本能力接管：只要场上还有活着的尊者，就不许玩家真死。
    /// ★ 自己的死亡一律放行（`creature != 玩家的 Creature` 时返回 true），
    ///   否则会把场上别的怪也一起保护住。
    /// </summary>
    public override bool ShouldDie(Creature creature)
    {
        try
        {
            if (creature is null) return true;
            if (!creature.IsPlayer) return true;
            if (Released) return true;   // ★ 第121轮：坏结局已生效 → 不再接管，让换幕能收尾
            var cs = creature.CombatState;
            if (cs is null) return true;

            // 场上没有活着的尊者了 → 不再接管（玩家可以正常死，避免卡死）
            bool anyZunzhe = false;
            foreach (var e in cs.Enemies)
            {
                if (e is not null && e.IsAlive && e.Monster is GuZunzheMonsterBase kc && kc.IsZunzhe) { anyZunzhe = true; break; }
            }
            if (!anyZunzhe) return true;

            return false;   // 接管：不许死，走复活演出
        }
        catch { return true; }
    }

    /// <summary>
    /// ★★ 第 183 轮新增：击杀归属上报点。
    ///
    /// 只有「打死玩家的那位尊者」自己会走到计数里，所以每位尊者各算各的 99 次。
    /// 时序依据：CreatureCmd.cs:438 先回调本钩子，:440 才按 WasTargetKilled 分流，
    /// :457 才真正 Kill ⇒ 此刻 `result.WasTargetKilled` 已是可靠的致死证据。
    /// </summary>
    public override Task AfterDamageGiven(
        PlayerChoiceContext choiceContext,
        Creature? dealer,
        DamageResult result,
        ValueProp props,
        Creature target,
        CardModel? cardSource)
    {
        try
        {
            if (result is null || target is null) return Task.CompletedTask;

            // 只关心「打在玩家身上」的伤害，用于累计伤害展示。
            if (!target.IsPlayer) return Task.CompletedTask;

            long dmg = (long)Math.Max(0L, (double)result.UnblockedDamage);
            if (dmg > 0L) GuZunzheKillTracker.NoteDamage(dmg);

            // 不是这一刀打死的就是不计数。
            if (!result.WasTargetKilled) return Task.CompletedTask;

            var owner = Owner;
            // 必须是本人造成的致死（否则中毒/反伤/别人补刀会记到错误尊者头上）。
            if (owner is null || !ReferenceEquals(dealer, owner)) return Task.CompletedTask;

            ReportKill(owner);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 击杀上报异常(伤害通道): " + e.Message);
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// ★★ 第 183 轮：统一的击杀上报入口（伤害通道与秒杀通道共用）。
    /// 秒杀走 `CreatureCmd.Kill()` 不产生 DamageResult，故由秒杀方在 Kill 之前调本方法。
    /// </summary>
    internal static void ReportKill(Creature? killer)
    {
        try
        {
            // ★R199-E4（2026-12-19）：本场坏结局已经挂上 ⇒ 同一帧里后续的击杀上报一律早退。
            //   原实现只靠下面的 `!_advancePending` 挡住"重复弹横幅"，但**计数、HUD 重绘、
            //   GD.Print 三件事照样每击杀跑一遍**；实机 99 次达标后到真正切层之间还会再进若干次，
            //   表现为「100/99、101/99…」与同一帧反复重画。
            //   早退只冻结**计数与展示**：坏结局本身（横幅 + 切层）已在置位那一次挂好，
            //   复活链走 AfterPreventingDeath 不经本方法，故不受影响。
            if (_advancePending || _advanceDone) return;

            int mine = GuZunzheKillTracker.NoteKill(killer, KillThreshold);

            GD.Print("[蛊界尊者] 击杀玩家：" + SafeNameStatic(killer) + " 第 " + mine
                     + " 次（该尊者阈值 " + KillThreshold + "，全场累计 "
                     + GuZunzheKillTracker.TotalPlayerKills + " 次）→ 满血复活");

            // 每位尊者各自满 99 → 立刻弹坏结局 + 置全场标记（复活演出跑完后即刻切层）。
            if (mine >= KillThreshold && !_advancePending && !_advanceDone)
            {
                _advancePending = true;
                GD.Print("[蛊界尊者] 玩家触发坏结局：成为尊者怪物的辛苦奴隶 ——「"
                         + SafeNameStatic(killer) + "」已杀满 " + mine + " 次，立刻自动前进下一层");
                GuZunzheBadEndingNotice.Show();
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 击杀上报异常: " + e.Message);
        }
    }

    /// <summary>
    /// 被救回时：满血复活 ＋ 补道痕 ＋ 若已达标则**立刻**换幕。
    /// 本体只对「真正成为 preventer 的那个监听者」回调本方法（Hook.cs:AfterPreventingDeath 内 Contains 判断），
    /// ⇒ 这里不会再重复计数（计数已全部交给 <see cref="ReportKill"/>）。
    /// </summary>
    public override async Task AfterPreventingDeath(Creature creature)
    {
        try
        {
            if (creature is null || !creature.IsPlayer) return;
            var cs = creature.CombatState;
            if (cs is null) return;

            // ★ 第183轮：面板层数改读台账里「本尊者自己」的次数，各尊者各自显示进度。
            try
            {
                int mine = GuZunzheKillTracker.KillCountOf(Owner);
                if (mine != _shownCount)
                {
                    _shownCount = mine;
                    // ★ `PowerModel.Amount` 的 setter 是 private（PowerModel.cs:192），
                    //   外部只能走 public 的 `SetAmount(int, bool silent)`（:547）。
                    SetAmount(mine, silent: true);
                }
                if (!_reportedOnce)
                {
                    _reportedOnce = true;
                    GD.Print("[蛊界尊者] 生死轮回生效：" + SafeNameStatic(Owner)
                             + " 已被救回，玩家满血复活（次数不设上限）");
                }
            }
            catch { /* 面板刷新失败不影响复活 */ }

            // 满血复活：上限为 0 的极端情形先托底，避免 SetCurrentHp 除零/负数
            decimal max = creature.MaxHp;
            if (max <= 0m)
            {
                try { creature.SetMaxHpInternal(1m); max = 1m; } catch { max = 1m; }
            }
            await CreatureCmd.SetCurrentHp(creature, max);

            // 复活后把道痕补回去（第 38 轮问题：`RemoveAllPowersAfterDeath` 会清掉道痕类 Power）
            // ★ `RestoreAfterReviveAsync(Creature c, int turn, int daoHen)`（GuMonsterDaoHen.cs:326），
            //   三个参数缺一不可，且 `daoHen <= 0` 时函数内部直接 return。
            try
            {
                Player? p = creature.Player;
                if (p is not null)
                {
                    int turn = GuMonsterRank.Of(creature);
                    var (daoHen, _) = GuMonsterRank.DaoHenOf(creature, out _);
                    if (daoHen > 0) await GuMonsterDaoHen.RestoreAfterReviveAsync(creature, turn, daoHen);
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[蛊界尊者] 复活补道痕失败: " + e.Message);
            }

            // ★★ 第183轮：复活演出已跑完 → 立刻换幕（不等回合、不等 AfterCombatEnd）。
            if (_advancePending && !_advanceDone)
            {
                _advanceDone = true;   // 先占坑，防多实例重入
                GD.Print("[蛊界尊者] 玩家已成奴隶 → 立刻自动前进下一层（不等回合结束）");
                TaskHelper.RunSafely(AdvanceAfterBadEndingAsync());
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 击杀计数钩子异常: " + e.Message);
        }
    }

    /// <summary>
    /// ★ 坏结局达标后**立刻**换幕，不依赖 `AfterCombatEnd`。
    ///
    /// 手法照我方实机跑通的无尽模式（GuEndless.RunLoopAsync）：
    ///   ① 只入队，不在判死回调栈里直接换幕（`TaskHelper.RunSafely`）；
    ///   ② 等一帧，让当前这刀的伤害结算与复活演出先跑完（`AwaitFrameAsync`）；
    ///   ③ 再 `EnterAct` —— 本体内部会 `ExitCurrentRooms()` → `CombatRoom.Exit` →
    ///      `CombatManager.Reset(graceful:true)`（已反编译核实），把压在栈里的战斗房间
    ///      连同回合循环一起正常终止，**不走判负**，玩家带着满血进下一层。
    /// </summary>
    private static async Task AdvanceAfterBadEndingAsync()
    {
        try
        {
            await AwaitOneFrameAsync();

            var rm = RunManager.Instance;
            if (rm is null)
            {
                GD.PrintErr("[蛊界尊者] 坏结局切层放弃：取不到 RunManager");
                return;
            }
            var runState = rm.DebugOnlyGetState();
            if (runState is null)
            {
                GD.PrintErr("[蛊界尊者] 坏结局切层放弃：取不到对局状态");
                return;
            }

            int cur = runState.CurrentActIndex;
            int total = runState.Acts?.Count ?? 0;
            if (total > 0 && cur >= total - 1)
            {
                GD.Print("[蛊界尊者] 已在最后一幕（" + cur + "/" + (total - 1)
                         + "），坏结局不再推进：成为尊者怪物的辛苦奴隶，于此长眠");
                return;
            }

            GD.Print("[蛊界尊者] 坏结局生效 → 自动前进下一层（" + cur + " → " + (cur + 1) + "）");
            try { NMapScreen.Instance?.SetTravelEnabled(true); } catch { }
            await rm.EnterAct(cur + 1);
            GD.Print("[蛊界尊者] 已进入下一层（第 " + (cur + 1) + " 幕），玩家成为尊者的辛苦奴隶");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 坏结局切层失败: " + e.Message);
        }
    }

    /// <summary>等一帧（与 GuEndless.AwaitFrameAsync 同一手法，避免在结算栈里清屏炸界面）。</summary>
    private static async Task AwaitOneFrameAsync()
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree is not null)
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        catch { await Task.Yield(); }
    }

    /// <summary>
    /// 兜底：若本场因别的原因先结束了，这里补一次切层；静态 `_advanceDone` 保证全程只切一次。
    /// </summary>
    public override async Task AfterCombatEnd(CombatRoom room)
    {
        try
        {
            if (!_advancePending || _advanceDone) return;
            _advanceDone = true;
            GD.Print("[蛊界尊者] 本场先结束了 → 走兜底路径推进下一层");
            await AdvanceAfterBadEndingAsync();
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 坏结局切层失败: " + e.Message);
        }
    }

    private static string SafeNameStatic(Creature? c)
    {
        try
        {
            if (c is null) return "尊者";
            return string.IsNullOrWhiteSpace(c.Name) ? "尊者" : c.Name;
        }
        catch { return "尊者"; }
    }
}

/// <summary>
/// 坏结局文本提示（用户：「加文本就可以」）。
///
/// 用本体现成的 `NCommonBanner`（Core/Nodes/CommonUi，注释里写明 "This is set to public for modders"）：
/// 场景里若是新实例就 AddChildSafely 进当前场景根，然后在下一帧把 label 设成坏结局文本并播入场动画。
/// ⚠ 任何一步失败都只打日志，绝不抛给战斗流程。
/// </summary>
internal static class GuZunzheBadEndingNotice
{
    internal const string Title = "坏结局 · 辛苦奴隶";

    /// <summary>★ 第183轮：阈值 9 → 99，文案同步改「九十九次」。</summary>
    internal const string Body =
        "你已死在同一位尊者手下九十九次。\n" +
        "九十九次复生，九十九次被同一只手按回泥里 —— 这一次，你终于不再是挑战者。\n" +
        "你成了尊者的辛苦奴隶：日复一日搬运道痕，替他养蛊、替他数命。\n" +
        "前方那一层不是新的征程，只是又一块更远的田。";

    internal static void Show()
    {
        try
        {
            GD.Print("===== " + Title + " =====");
            foreach (string line in Body.Split('\n')) GD.Print(line);
            GD.Print("=====================");

            var tree = Engine.GetMainLoop() as SceneTree;
            var scene = tree?.CurrentScene;
            if (scene is null) return;

            // 复用一个单例节点，避免重复弹多层
            var holder = scene.GetNodeOrNull<Godot.Node>("GuZunzheBadEndingHolder");
            if (holder is null)
            {
                holder = new Godot.Node { Name = "GuZunzheBadEndingHolder" };
                scene.AddChild(holder);
            }

            var banner = new MegaCrit.Sts2.Core.Nodes.CommonUi.NCommonBanner();
            holder.AddChild(banner);
            banner.AnimateIn();
            try
            {
                if (banner.label is not null) banner.label.Text = Title + "\n" + Body;
            }
            catch { }

            // 8 秒后自毁，不挡操作
            var timer = holder.GetTree()?.CreateTimer(8.0);
            if (timer is not null)
            {
                timer.Timeout += () =>
                {
                    try { banner.AnimateOut(); } catch { }
                };
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 坏结局文本显示失败（不影响切层）: " + e.Message);
        }
    }
}
