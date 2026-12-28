// 蛊界·十大尊者专属怪物（第 25 轮，用户需求）。
//
// 需求原话：「参考赛尔号模组…怪物的意图代码，尤其是 BOSS 精灵王、谱尼、索伦森的，
//   …全部怪物的意图，出招，代码，机制施加状态，做出我们模组的专属怪物十大尊者意图出招」
//   「尊者形象怪物形象自由从网上寻找，哪个方便制作立体的怪物形象，不是贴图的就可以」
//
// 【参考对象】赛尔号 seer v5.2.0（工坊 3748337761）。**只借思路，代码全部自研、美术一张未用。**
//   可借手法（源码级核对，见 research-monster\施工依据-十大尊者怪物.md §二）：
//     · 谱尼 SeerPuniMonster 用「形态阶段 + 每回合重掷主招」做 BOSS 节奏；
//     · 索伦森 SeerSoulsonMonster 2468 HP / 8 招 / 连击状态机，是 BOSS 体量的上限参照；
//     · 意图只负责显示，数值硬编码在 Move 方法里（我们照这个分工）。
//   ⚠ 赛尔号全部继承 RitsuLib 的 ModMonsterTemplate；**本模组不引 RitsuLib**，
//     一律继承本体 MonsterModel（同 GuMonsterEnhance.cs 的 GuYaoShouMonster 已验证写法）。
//
// 【★立体形象：零下载方案】用户要求「不是贴图」，即要骨骼动画而非静态 png。
//   本体自带 130 个 Spine 骨骼场景（gameproj\scenes\creature_visuals\*.tscn），
//   MonsterModel.GenerateAnimator 的默认实现（MonsterModel.cs:468）已为通用骨骼绑好
//   idle_loop / cast / attack / hurt / die 五态，**只要 VisualsPath 指向现成场景即可立体动起来**。
//   因此十尊者各借一个气质相近的本体骨骼场景，不下载、不外发、不产美术资产（最省 token）。
//
// 【机制施加状态】全部复用本体既有 Power，不自造重复轮子：
//     格挡 → CreatureCmd.GainBlock           回血 → CreatureCmd.Heal
//     力量 → StrengthPower                   荆棘/因果反伤 → ThornsPower
//     虚弱 → WeakPower                       易伤 → VulnerablePower
//     脆弱 → FrailPower                      少抽 → NoDrawPower
//     每回合回血 → RegenPower                每回合加力量 → RitualPower
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 十大尊者怪物公共基类：统一视觉借用、攻击/格挡/回血/上状态的公共写法。
/// 只做三件基类本就要做的事（VisualsPath / GenerateMoveStateMachine / AfterAddedToRoom），
/// 不覆写 GenerateAnimator —— 直接吃 MonsterModel.cs:468 的默认五态骨骼动画。
/// </summary>
public abstract class GuZunzheMonsterBase : MonsterModel
{
    /// <summary>
    /// ★R530（2026-12-19 用户需求）：本类还派生了一批**不是尊者**的怪物（赛尔 54 只「六~八转修士」）。
    ///   它们只是复用这里的视觉/骨骼借用手法，**不许**继承尊者的专属件 ——
    ///   四重锁血 / 常驻守护 / 秒杀 / 击杀玩家循环 / 先手九动 / 道痕·劲大 / 尊者被动全量。
    ///   派生类覆写为 false 即可整段跳过（AfterAddedToRoom 里早退），
    ///   全库的「尊者判据」也一律改走本属性，不要再写 `is GuZunzheMonsterBase`。
    /// </summary>
    public virtual bool IsZunzhe => true;

    /// <summary>借用的本体骨骼场景名（不含路径与扩展名），见 gameproj\scenes\creature_visuals\。</summary>
    protected abstract string SpineScene { get; }

    /// <summary>
    /// 默认走本体骨骼场景；找不到时基类会回退 fallback 场景（MonsterModel.cs:290-299），不会崩。
    /// ★2026-12-13 第113轮：手绘序列帧**不在这里改路径**。
    ///   豆包那七套 tscn 的根节点是**裸 Node2D，没挂 NCreatureVisuals 脚本**，
    ///   而本体是 `Instantiate&lt;NCreatureVisuals&gt;`（MonsterModel.cs:286）强转，
    ///   路径直接指过去会抛异常 → 回退错误占位图（比现在还差）。
    ///   故改由 GuZunzheHandDrawn.cs 里 patch CreateVisuals，用代码构建视觉节点，本行保持借骨骼不变，
    ///   同时它还是 AssetPaths 的预载目标，手绘不可用时就是完整回退路径。
    /// ★R1157（2026-12-28）：路径前过一道骨骼名守卫。本体 128 个真场景里没有的名字
    ///   （kaiser_crab / the_kin / stabbot 三个实测不存在）会让本体静默回退 osty 占位 ——
    ///   玩家看到的就是「我们的怪变成奥提斯」。四个池子（尊者/赛尔54/人物/荒兽）都走这条 VisualsPath，改一处全池生效。
    /// </summary>
    protected override string VisualsPath => SceneHelper.GetScenePath("creature_visuals/" + GuSceneGuard.Resolve(SpineScene));

    /// <summary>
    /// ★自己写动画状态机，不直接用 MonsterModel.GenerateAnimator 的默认实现。
    /// 原因：默认实现（MonsterModel.cs:468）硬绑 "idle_loop"/"cast"/"attack"/"hurt"/"die" 五个名字，
    ///   而**各部骨骼的动画命名并不统一**（SpectralKnight 只有 attack_sword/attack_flame，
    ///   PhantasmalGardener 的施法叫 buff，TheForgotten 的叫 debuff，SlitheringStrangler 叫 constrict）。
    ///   名字对不上时 CreatureAnimator.cs:92 只打一行 Log.Warn 然后不动 —— 不崩，但模型会僵住。
    /// 这里改成「按优先级探测真实存在的动画名」，十个场景都能动，且一个 Warn 都不会出。
    /// </summary>
    public override CreatureAnimator GenerateAnimator(MegaSprite controller)
    {
        var idle   = new AnimState(Pick(controller, "idle_loop", "idle", "loop"), isLooping: true);
        var cast   = new AnimState(Pick(controller, "cast", "buff", "debuff", "constrict", "shrill", "attack", "idle_loop"));
        var attack = new AnimState(Pick(controller, "attack", "attack_sword", "attack_heavy", "attack_defend", "attack_multi", "idle_loop"));
        var hurt   = new AnimState(Pick(controller, "hurt", "hurt_extended", "idle_loop"));
        var die    = new AnimState(Pick(controller, "die", "plow_end_die", "idle_loop"));

        cast.NextState = idle;
        attack.NextState = idle;
        hurt.NextState = idle;

        var animator = new CreatureAnimator(idle, controller);
        animator.AddAnyState("Idle", idle);
        animator.AddAnyState("Cast", cast);
        animator.AddAnyState("Attack", attack);
        animator.AddAnyState("Dead", die);
        animator.AddAnyState("Hit", hurt);
        return animator;
    }

    /// <summary>返回第一个真实存在的动画名；全都没有时退回 fallback。</summary>
    private static string Pick(MegaSprite controller, params string[] candidates)
    {
        foreach (string name in candidates)
        {
            try { if (controller.HasAnimation(name)) return name; }
            catch { /* 骨骼尚未就绪时探测会抛，忽略继续试下一个 */ }
        }
        return candidates.Length > 0 ? candidates[^1] : "idle_loop";
    }

    // ── 公共动作：四个小工具，避免每位尊者重复十行样板 ──

    /// <summary>对单个存活目标打一次伤害（走攻击动画 + 命中特效）。</summary>
    protected async Task HitOnce(int damage, string hitFx = "vfx/vfx_attack_slash")
    {
        await DamageCmd.Attack(damage)
            .FromMonster(this)
            .WithAttackerAnim("Attack", 0.2f)
            .WithHitFx(hitFx)
            .Execute(null);
    }

    /// <summary>
    /// 多段攻击。★用本体原生 `WithHitCount`（AttackCommand.cs:494），不要自己 for 循环：
    ///   · 循环写法会给每段都起一次完整攻击流程（动画反复重播、AfterAttack 钩子反复触发）；
    ///   · WithHitCount 是同一个攻击上下文内连打 n 次，配 OnlyPlayAnimOnce 动画只播一遍
    ///     —— 这正是本部 Axebot.OneTwoMove / BowlbugSilk 的标准写法。
    ///
    /// ★第191轮补：**逐段回退兜底**。
    ///   本体 `AttackCommand.ExecuteInternal` 是一个 `for` 循环里连调 `CreatureCmd.Damage`，
    ///   **任意一段抛异常 ⇒ 整个 for 立刻中断 ⇒ 后面所有段全部丢失**，
    ///   异常再冒到 `GuZunzheRandomIntent.PerformCombined` 的 try/catch 被吞掉
    ///   ⇒ 玩家看到的正是「多段攻击没有生效」（R191 现场 359 条执行失败）。
    ///   现在：先走本体原生整段路径；万一仍然抛，就退化成逐段单独打、逐段 try/catch，
    ///   保证「打得出的段照样打出去」，不会一段异常连累全部。
    /// </summary>
    protected async Task HitMulti(int damage, int repeat, string hitFx = "vfx/vfx_attack_slash")
    {
        if (repeat <= 0) return;

        try
        {
            await DamageCmd.Attack(damage)
                .WithHitCount(repeat)
                .FromMonster(this)
                .WithAttackerAnim("Attack", 0.25f)
                .WithHitFx(hitFx)
                .OnlyPlayAnimOnce()
                .Execute(null);
            return;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 多段攻击整体失败，改逐段兜底（" + repeat + " 段 × " + damage
                + "）: " + e.GetType().Name + " " + e.Message);
        }

        // ── 回退：逐段独立打，单段失败不影响其余段 ──
        int landed = 0;
        for (int i = 0; i < repeat; i++)
        {
            try
            {
                if (!base.Creature.IsAlive) break;
                await DamageCmd.Attack(damage)
                    .FromMonster(this)
                    .WithAttackerAnim("Attack", 0.2f)
                    .WithHitFx(hitFx)
                    .Execute(null);
                landed++;
            }
            catch (Exception e)
            {
                GD.PrintErr("[蛊界尊者] 多段兜底第 " + (i + 1) + "/" + repeat + " 段失败: "
                    + e.GetType().Name + " " + e.Message);
            }
        }
        GD.Print("[蛊界尊者] 多段兜底完成：成功 " + landed + "/" + repeat + " 段");
    }

    /// <summary>给自己加格挡（ValueProp.Move 与本体怪物自保口径一致）。</summary>
    protected async Task GuardSelf(int amount)
    {
        if (!base.Creature.IsAlive) return;
        await CreatureCmd.TriggerAnim(base.Creature, "Cast", 0.4f);
        await CreatureCmd.GainBlock(base.Creature, amount, ValueProp.Move, null);
    }

    /// <summary>给自己回血。</summary>
    protected async Task HealSelf(int amount)
    {
        if (!base.Creature.IsAlive) return;
        await CreatureCmd.TriggerAnim(base.Creature, "Cast", 0.5f);
        await CreatureCmd.Heal(base.Creature, amount);
    }

    /// <summary>给自己叠本体 Power（力量/荆棘等）。</summary>
    protected async Task BuffSelf<T>(int amount) where T : PowerModel
    {
        if (!base.Creature.IsAlive) return;
        await CreatureCmd.TriggerAnim(base.Creature, "Cast", 0.4f);
        await PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), base.Creature, amount, base.Creature, null);
    }

    /// <summary>给玩家方每个存活目标上状态。targets 由本体传入，可能是多人局的多个玩家。</summary>
    protected async Task DebuffPlayers<T>(IReadOnlyList<Creature> targets, int amount) where T : PowerModel
    {
        if (targets is null || amount <= 0) return;
        // 先 ToList 固化：PowerCmd.Apply 是 await 的，期间集合可能被改（同 GuAttributeBoost 的教训）
        var list = targets.Where(t => t.IsAlive).ToList();
        if (list.Count == 0) return;
        await PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), list, amount, base.Creature, null);
    }

    /// <summary>
    /// 给玩家方「破防」——即把 GuDefensePower 按**负层**施加。
    /// ⚠ 不能直接传负数进 DebuffPlayers：那个方法有 `amount &lt;= 0` 早退。
    /// ⚠ 更不能传正数：GuDefensePower 正层是「持有者受到的攻击伤害 −1/层」的**减伤 buff**，
    ///   给玩家施正层等于 BOSS 替玩家挡刀（第 30 轮查出的方向性缺陷 B）。
    /// 负层才是破防：GuAttributePowers.cs:106 走 `-stacks` 分支，玩家每层多受 1 点。
    /// </summary>
    protected async Task BreakPlayersDefense(IReadOnlyList<Creature> targets, int amount)
    {
        if (targets is null || amount <= 0) return;
        var list = targets.Where(t => t.IsAlive).ToList();
        if (list.Count == 0) return;
        await PowerCmd.Apply<GuDefensePower>(new ThrowingPlayerChoiceContext(), list, -amount, base.Creature, null, true);
    }

    /// <summary>
    /// 统一的开局挂初始状态钩子。子类覆写并调用 base 即可。
    /// 注意：本钩子无 PlayerChoiceContext，统一用 ThrowingPlayerChoiceContext（本体惯例）。
    /// </summary>
    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();

        // ★R530：非尊者派生类（赛尔 54 只修士）到此为止 —— 下面全是尊者专属件。
        if (!IsZunzhe)
        {
            GD.Print("[蛊界尊者] " + GetType().Name + " 非尊者（IsZunzhe=false），跳过锁血/秒杀/生死轮回/先手九动/劲大/尊者被动");
            return;
        }
        GD.Print($"[蛊界尊者] {GetType().Name} 登场");

        // 第 31 轮：按「源怪登场被动清单」挂载（27 只源怪 41 个实例，去重 38 个 Power）。
        // 见 GuZunzhePassives.cs / GuZunzhePassives2.cs 与 research-monster\源怪被动清单.md。
        try
        {
            await GuZunzhePassiveLoader.ApplyAll(this);
        }
        catch (Exception e)
        {
            GD.PrintErr($"[蛊界尊者] {GetType().Name} 被动挂载失败: {e.Message}");
        }

        // ★2026-12-02：常驻守护 + 四重锁血（用户需求）。
        //   四项守护各 999999999 层，开战即挂；之后由 GuZunzheEternalGuardPower
        //   在每回合开始时逐项核对补回（参考赛尔号的每回合保存 BUFF）。
        //   挂载失败绝不影响战斗继续 —— 每件独立 try/catch。
        try
        {
            if (base.Creature is not null)
            {
                await GuZunzheGuardRefill.EnsureAllAsync(base.Creature);

                // ★★2026-12-14 第40轮：登记进「硬杀守卫」名册。
                //   为什么需要：GuZunzheFinalGate.Protects 原先只认 creature.Monster is GuZunzheMonsterBase，
                //   一旦某条路径把 Monster 置空或换了类型，守卫就直接放行（控制台杀全敌 force=true 即绕过 ShouldDie）。
                //   登记是幂等的，重复登场不会重复累积。
                GuZunzheFinalGate.Register(base.Creature);

                if (base.Creature.GetPower<GuZunzheFinalLockPower>() is null)
                {
                    await PowerCmd.Apply<GuZunzheFinalLockPower>(
                        new ThrowingPlayerChoiceContext(), base.Creature, 1, base.Creature, null, true);
                    GD.Print($"[蛊界尊者] {GetType().Name} 挂上四重锁血");
                }

                // ★订阅上限变更用于「锁存胜利」。
                //   PowerModel 没有 AfterAddedToRoom 钩子，所以订阅放在怪物侧；
                //   GuZunzheFinalLockPower.OnOwnerMaxHpChanged 内部自带去重判断，
                //   重复订阅也不会重复锁存（_victoryLatched 是幂等的）。
                try
                {
                    var lockPw = base.Creature.GetPower<GuZunzheFinalLockPower>();
                    if (lockPw is not null)
                    {
                        base.Creature.MaxHpChanged -= lockPw.OnOwnerMaxHpChanged;
                        base.Creature.MaxHpChanged += lockPw.OnOwnerMaxHpChanged;
                    }
                }
                catch (Exception e2)
                {
                    GD.PrintErr($"[蛊界尊者] 上限变更订阅失败: {e2.Message}");
                }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr($"[蛊界尊者] {GetType().Name} 守护/锁血挂载失败: {e.Message}");
        }

        // ★★2026-12-14 第40轮：三项新能力（每件独立 try/catch，挂不上绝不阻塞战斗）。
        //   ① 秒杀：只要是尊者就带，基础 1%，每段攻击 +1%（用户需求⑦）。
        //   ② 杀玩家循环：杀掉玩家 → 满血复活 → 累计到阈值 → 坏结局 + 自动前进下一层（需求④⑤）。
        //   ③ 先手连动：敌方先手 + 双方各连动 9 回合（需求③）。
        try
        {
            if (base.Creature is not null)
            {
                if (base.Creature.GetPower<GuZunzheInstantKillPower>() is null)
                {
                    await PowerCmd.Apply<GuZunzheInstantKillPower>(
                        new ThrowingPlayerChoiceContext(), base.Creature, 1, base.Creature, null, true);
                    GD.Print($"[蛊界尊者] {GetType().Name} 挂上秒杀（基础 {GuZunzheInstantKillPower.BaseChancePercent}%，每段 +{GuZunzheInstantKillPower.PerHitChancePercent}%）");
                }
            }
        }
        catch (Exception e3)
        {
            GD.PrintErr($"[蛊界尊者] {GetType().Name} 秒杀挂载失败: {e3.Message}");
        }

        try
        {
            if (base.Creature is not null)
            {
                if (base.Creature.GetPower<GuZunzheKillPlayerCyclePower>() is null)
                {
                    await PowerCmd.Apply<GuZunzheKillPlayerCyclePower>(
                        new ThrowingPlayerChoiceContext(), base.Creature, 1, base.Creature, null, true);
                    GD.Print($"[蛊界尊者] {GetType().Name} 挂上击杀玩家循环（阈值 {GuZunzheKillPlayerCyclePower.KillThreshold} 次）");
                }
            }
        }
        catch (Exception e4)
        {
            GD.PrintErr($"[蛊界尊者] {GetType().Name} 击杀循环挂载失败: {e4.Message}");
        }

        try
        {
            if (base.Creature is not null)
            {
                if (base.Creature.GetPower<GuZunzheFirstStrikePower>() is null)
                {
                    await PowerCmd.Apply<GuZunzheFirstStrikePower>(
                        new ThrowingPlayerChoiceContext(), base.Creature, 1, base.Creature, null, true);
                    GD.Print($"[蛊界尊者] {GetType().Name} 挂上先手连动（每侧 {GuZunzheFirstStrikePower.TurnsPerSide} 回合）");
                }
            }
        }
        catch (Exception e5)
        {
            GD.PrintErr($"[蛊界尊者] {GetType().Name} 先手连动挂载失败: {e5.Message}");
        }

        // ★★2026-12-14 第41轮：所有尊者共有的成长型 BUFF「道痕·劲大」。
        //   用户原话：「你每回合获得你当前道痕数量一半的力量和速度和命中和暴击和闪避和防御和
        //   永久增伤和永久减伤，然后将你当前道痕数量翻倍，并给予所有玩家你道痕数量一半的道痕。」
        //   结算逻辑全在 GuDaoHenJinDaPower 里（AfterSideTurnStart 每回合一次），此处只负责挂上。
        try
        {
            if (base.Creature is not null)
            {
                if (base.Creature.GetPower<GuDaoHenJinDaPower>() is null)
                {
                    await PowerCmd.Apply<GuDaoHenJinDaPower>(
                        new ThrowingPlayerChoiceContext(), base.Creature, 1, base.Creature, null, true);
                    GD.Print($"[蛊界尊者] {GetType().Name} 挂上道痕·劲大（每回合道痕半量换八属性 + 道痕翻倍）");
                }
            }
        }
        catch (Exception e6)
        {
            GD.PrintErr($"[蛊界尊者] {GetType().Name} 道痕·劲大挂载失败: {e6.Message}");
        }
    }
}
// ═══════════════════════════════════════════════════════════════════
//  十大尊者招式全量实装（第 26 轮）
//  每位尊者的招式数 = 其对应赛尔号怪物全部 MoveState 之和（共 176 招）。
//  招式 ID / 中文名 / 意图类型与数值均取自赛尔号源码 GenerateMoveStateMachine()；
//  赛尔号专属 Power 无法直接引用，按语义等价映射到本体 Power。
// ═══════════════════════════════════════════════════════════════════


// ───────────────────────────────────────────────────────────────────
//  元始仙尊：16 招（HP 355-365，骨骼 waterfall_giant）
// ───────────────────────────────────────────────────────────────────
public sealed class GuYuanShiZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 355;
    public override int MaxInitialHp => 365;

    protected override string SpineScene => "waterfall_giant";

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("YS_FATE_RESTART_MOVE", FateRestartMove, new GuXianDaoSingleAttackIntent(40, 1));
        var m1 = new MoveState("YS_TIME_END_MOVE", TimeEndMove, new GuXianDaoSingleAttackIntent(30, 2));
        var m2 = new MoveState("YS_HOLY_PILGRIM_MOVE", HolyPilgrimMove, new GuXianDaoSingleAttackIntent(36, 3));
        var m3 = new MoveState("YS_RETURN_PATH_MOVE", ReturnPathMove, new GuXianDaoSingleAttackIntent(20, 4));
        var m4 = new MoveState("YS_COMBO_PILGRIM_RETURN_MOVE", ComboPilgrimReturnMove, new GuXianDaoSingleAttackIntent(36, 5), new GuXianDaoSingleAttackIntent(20, 5));
        var m5 = new MoveState("YS_COMBO_FATE_TIME_MOVE", ComboFateTimeMove, new GuXianDaoSingleAttackIntent(40, 6), new GuXianDaoSingleAttackIntent(30, 6));
        var m6 = new MoveState("YS_RANDOM_DOUBLE_MOVE", RandomDoubleMove, new GuXianDaoUnknownIntent(7));
        var m7 = new MoveState("YS_DIRGE_BURIAL_MOVE", DirgeBurialMove, new GuXianDaoSingleAttackIntent(26, 8));
        var m8 = new MoveState("YS_SOUL_FERRY_MOVE", SoulFerryMove, new GuXianDaoSingleAttackIntent(40, 9), new GuZunzheSummonIntent("YUAN_LIAN"));
        var m9 = new MoveState("YS_ELEGY_OVERNIGHT_MOVE", ElegyOvernightMove, new GuXianDaoBuffIntent(10));
        var m10 = new MoveState("YS_NIGHT_DYE_MOVE", NightDyeMove, new GuXianDaoDebuffIntent(11));
        var m11 = new MoveState("YS_LONELY_MOON_MOVE", LonelyMoonMove, new GuXianDaoSingleAttackIntent(25, 12));
        var m12 = new MoveState("YS_OPENING_FERRY_LONELY_MOVE", OpeningFerryLonelyMove, new GuXianDaoSingleAttackIntent(40, 13), new GuXianDaoSingleAttackIntent(25, 13));
        var m13 = new MoveState("YS_DUO_DIRGE_FERRY_MOVE", DuoDirgeFerryMove, new GuXianDaoSingleAttackIntent(26, 14), new GuXianDaoSingleAttackIntent(40, 14));
        var m14 = new MoveState("YS_DUO_DIRGE_LONELY_MOVE", DuoDirgeLonelyMove, new GuXianDaoSingleAttackIntent(26, 15), new GuXianDaoSingleAttackIntent(25, 15));
        var m15 = new MoveState("YS_DUO_FERRY_LONELY_MOVE", DuoFerryLonelyMove, new GuXianDaoSingleAttackIntent(40, 16), new GuXianDaoSingleAttackIntent(25, 16));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m8;
        m8.FollowUpState = m9;
        m9.FollowUpState = m10;
        m10.FollowUpState = m11;
        m11.FollowUpState = m12;
        m12.FollowUpState = m13;
        m13.FollowUpState = m14;
        m14.FollowUpState = m15;
        m15.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, m13, m14, m15 }, m0);
    }

    /// <summary>终末·命轨重启（大天使直击）</summary>
    private async Task FateRestartMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40);
    }

    /// <summary>终末·时之彼端（时间停滞→虚弱）</summary>
    private async Task TimeEndMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(30); await DebuffPlayers<WeakPower>(targets, 1);
    }

    /// <summary>圣临巡礼（圣光直击）</summary>
    private async Task HolyPilgrimMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(36);
    }

    /// <summary>归途（打完回身自守）</summary>
    private async Task ReturnPathMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(20); await GuardSelf(10);
    }

    /// <summary>圣临巡礼·归途（双技连击）</summary>
    private async Task ComboPilgrimReturnMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(36); await HitOnce(20);
    }

    /// <summary>命轨重启·时之彼端（双技连击+虚弱）</summary>
    private async Task ComboFateTimeMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40); await HitOnce(30); await DebuffPlayers<WeakPower>(targets, 1);
    }

    /// <summary>随机双技（随机双段）</summary>
    private async Task RandomDoubleMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(8, 2);
    }

    /// <summary>王·悲音尽葬（输掉的血化作力量）</summary>
    private async Task DirgeBurialMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(26); await BuffSelf<StrengthPower>(2);
    }

    /// <summary>王·魂渡契灵（契灵直击 + 召唤契约者）</summary>
    private async Task SoulFerryMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40);
        // 对应赛尔号「冥契·格斯塔丝」的召唤：随机召一名契约者助战（同阵营）。
        if (!GuZunzheSummon.AlreadySummoned<GuYuanLianZunMonster>(this))
            await GuZunzheSummon.SpawnAsync<GuYuanLianZunMonster>(this, 40);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 1);
    }

    /// <summary>遗歌彻夜（彻夜长歌蓄力）</summary>
    private async Task ElegyOvernightMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3);
        await BuffSelf<GuAccuracyPower>(8);
        await BuffSelf<GuDefensePower>(8);
        await BuffSelf<GuSpeedPower>(8);
    }

    /// <summary>染夜天妖（染夜易伤）</summary>
    private async Task NightDyeMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<VulnerablePower>(targets, 2);
        await BuffSelf<GuAccuracyPower>(3);
        await BuffSelf<GuDefensePower>(3);
        await BuffSelf<GuEatMoonPower>(4);
        await BuffSelf<GuSpeedPower>(3);
        await BuffSelf<StrengthPower>(3);
    }

    /// <summary>伶仃孤月（孤月直击）</summary>
    private async Task LonelyMoonMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(25);
    }

    /// <summary>魂渡契灵·伶仃孤月（开场双技）</summary>
    private async Task OpeningFerryLonelyMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40); await HitOnce(25);
    }

    /// <summary>悲音尽葬·魂渡契灵（双技+力量）</summary>
    private async Task DuoDirgeFerryMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(26); await HitOnce(40); await BuffSelf<StrengthPower>(1);
    }

    /// <summary>悲音尽葬·伶仃孤月（双技连击）</summary>
    private async Task DuoDirgeLonelyMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(26); await HitOnce(25);
    }

    /// <summary>魂渡契灵·伶仃孤月·双（双技+虚弱）</summary>
    private async Task DuoFerryLonelyMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40); await HitOnce(25); await DebuffPlayers<WeakPower>(targets, 1);
    }

    // ───────────────────────────────────────────────────────────────
    //  胜利判定替换（昔涟 AntimakerBoss 范式，与红莲同一套六件套）
    //    第 1 层 判据：HP 上限被压到 1 才算解锁（不是 HP 归零）
    //    第 2 层 状态位：一旦满足就锁存，不因回血回退
    //    第 3 层 三 override：ShouldDie / ShouldStopCombatFromEnding / AfterPreventingDeath
    //  第 33 轮补齐：此前只有红莲有这套，元始按用户要求「都需要」补上。
    // ───────────────────────────────────────────────────────────────

    /// <summary>
    /// ★第 1 层·判据：上限被打到 1 才允许死亡。
    /// 昔涟原版是 `Phase == 2 && Creature.MaxHp <= 1`，我们没有换阶段，
    /// 所以只用存活 + 上限判据即等价（少了 Phase 门槛，其余一字不改）。
    /// </summary>
    public bool VictoryUnlocked
    {
        get
        {
            try
            {
                if (base.Creature is null) return false;
                if (_victoryUnlocked) return true;      // 第 2 层：已锁存直接放行
                return base.Creature.MaxHp <= 1;
            }
            catch { return false; }
        }
    }

    /// <summary>第 2 层·状态位：只锁存、不重绘。一旦解锁永不回退。</summary>
    private bool _victoryUnlocked;

    /// <summary>第 2 层配套：监听上限变化来置位（等价昔涟 RememberVictoryThreshold）。</summary>
    private void RememberVictoryThreshold()
    {
        try
        {
            if (_victoryUnlocked || base.Creature is null) return;
            if (base.Creature.MaxHp <= 1)
            {
                _victoryUnlocked = true;
                GD.Print("[蛊界尊者] 元始仙尊 VictoryUnlocked：上限已压到 1，允许死亡");
            }
        }
        catch { /* 战斗中单位可能已被移除，忽略 */ }
    }

    /// <summary>第 3 层·① 只有自己血条见底且已解锁才真死；其他单位照常。</summary>
    public override bool ShouldDie(Creature creature)
    {
        if (creature == base.Creature) return VictoryUnlocked;
        return true;
    }

    /// <summary>第 3 层·② 未解锁时拖住战斗不许结束（等价昔涟 ShouldStopCombatFromEnding）。</summary>
    public override bool ShouldStopCombatFromEnding() => !VictoryUnlocked;

    /// <summary>第 3 层·③ 被拦下死亡后的补演：昔涟做的是「拒绝演出」，我们只做轻量复位不演出。</summary>
    public override Task AfterPreventingDeath(Creature creature)
    {
        if (creature != base.Creature) return Task.CompletedTask;
        try
        {
            // 与红莲同一口径：每次被违规击杀就削掉当前上限的 1/8，最少削 1。
            // 元始上限 355-365，约 6~8 次拦死即可解锁，既保留层次感又保证本血量量级能打赢。
            if (base.Creature is not null && base.Creature.MaxHp > 1)
            {
                int cut = Math.Max(1, base.Creature.MaxHp / 8);
                int next = Math.Max(1, base.Creature.MaxHp - cut);
                _ = CreatureCmd.SetMaxHp(base.Creature, next);
                _ = CreatureCmd.SetCurrentHp(base.Creature, next);
                GD.Print("[蛊界尊者] 元始仙尊挡下违规击杀，壳削到上限 " + next + "（还需 "
                    + Math.Max(0, CalcLayersLeft(next)) + " 层解锁）");
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 元始胜判复位失败: " + e.Message); }
        return Task.CompletedTask;
    }

    /// <summary>估算还需被拦几次才能把上限压到 1（纯日志用途，不参与判定）。</summary>
    private static int CalcLayersLeft(int maxHp)
    {
        int layers = 0;
        while (maxHp > 1 && layers < 64)
        {
            maxHp -= Math.Max(1, maxHp / 8);
            layers++;
        }
        return layers;
    }

    /// <summary>第 1 层配套：进战斗时订阅上限变化即可（不轮询）。</summary>
    /// <remarks>
    /// ⚠ 首行必须 await base.AfterAddedToRoom()：
    /// 基类那个会调 GuZunzhePassiveLoader.ApplyAll(this) 挂登场被动，
    /// 漏掉这一行元始就一条被动都没有（第 31 轮的红莲覆写同样处理）。
    /// </remarks>
    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        try
        {
            if (base.Creature is not null)
                base.Creature.MaxHpChanged += OnMaxHpChanged;
        }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 元始订阅上限变化失败: " + e.Message); }
    }

    private void OnMaxHpChanged(int oldHp, int newHp) => RememberVictoryThreshold();

    /// <summary>退场时取消订阅（昔涟 AntimakerBoss.cs:1853 同款，配对 AfterAddedToRoom 的 += ）。</summary>
    public override void BeforeRemovedFromRoom()
    {
        try
        {
            if (base.Creature is not null)
                base.Creature.MaxHpChanged -= OnMaxHpChanged;
        }
        catch { /* 单位已被销毁，忽略 */ }
        base.BeforeRemovedFromRoom();
    }
}


// ───────────────────────────────────────────────────────────────────
//  星宿仙尊：16 招（HP 335-345，骨骼 the_obscura）
// ───────────────────────────────────────────────────────────────────
public sealed class GuXingXiuZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 335;
    public override int MaxInitialHp => 345;

    protected override string SpineScene => "the_obscura";

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("XX_HEAVEN_PRAYER_MOVE", HeavenPrayerMove, new GuXianDaoSingleAttackIntent(33, 1));
        var m1 = new MoveState("XX_NEON_MOVE", NeonMove, new GuXianDaoMultiAttackIntent(6, 6, 2));
        var m2 = new MoveState("XX_LIGHT_DANCE_MOVE", LightDanceMove, new GuXianDaoBuffIntent(3));
        var m3 = new MoveState("XX_SOUL_SHINE_MOVE", SoulShineMove, new GuXianDaoBuffIntent(4));
        var m4 = new MoveState("XX_SOUL_BRILLIANCE_MOVE", SoulBrillianceMove, new GuXianDaoBuffIntent(5));
        var m5 = new MoveState("XX_RADIANT_WORLD_MOVE", RadiantWorldMove, new GuXianDaoBuffIntent(6));
        var m6 = new MoveState("XX_HEAVEN_SWORD_MOVE", HeavenSwordMove, new GuXianDaoSingleAttackIntent(54, 7));
        var m7 = new MoveState("XX_AURORA_BREAK_MOVE", AuroraBreakMove, new GuXianDaoMultiAttackIntent(6, 6, 8));
        var m8 = new MoveState("XX_SWORD_WAVE_MOVE", SwordWaveMove, new GuXianDaoSingleAttackIntent(48, 9));
        // ⚠ 第 33 轮缺陷 A 修正：源版 SeerBujifulideMonster.cs:3149-3155 的攻槽意图数组为
        //   [0] LightDustIntent(50) / [1] SeerDynamicMultiAttackIntent(9, 动态段数) /
        //   [2] SeerNamedSingleAttackIntent(36) / [3] SeerNamedSingleAttackIntent(40)
        // 且 LightDustIntent 本身就是 SeerNamedSingleAttackIntent 的子类（同文件 :38），
        // 而 RealmCollapseMove 的状态机里确有 Damage 结算（:1874 TaskAwaiter<IEnumerable<DamageResult>>）。
        // 故这四招原本就都是攻击招，此前写成 Buff/Debuff 才是走形。
        var m9 = new MoveState("XX_LIGHT_DUST_MOVE", LightDustMove, new GuXianDaoSingleAttackIntent(50, 10));
        // 段数依据：源版 RealmCollapseIntentHits（:2971-2977）= FirstStrikeDiffFor(player) + 5，
        // FirstStrikeDiffFor（:3087-3090）取 Math.Max(0, ...) ⇒ 下限恒为 5 段。
        // 本模组没有先手值体系，取源版下限 5 段，每段 9 ⇒ 保底 45。
        var m10 = new MoveState("XX_REALM_COLLAPSE_MOVE", RealmCollapseMove, new GuXianDaoMultiAttackIntent(9, 5, 11));
        var m11 = new MoveState("XX_ALIEN_RESONANCE_MOVE", AlienResonanceMove, new GuXianDaoSingleAttackIntent(36, 12));
        var m12 = new MoveState("XX_HEAVEN_PUNISH_MOVE", HeavenPunishMove, new GuXianDaoSingleAttackIntent(40, 13));
        var m13 = new MoveState("XX_ORIGIN_STARFIELD_MOVE", OriginStarfieldMove, new GuXianDaoBuffIntent(14));
        // 源版益槽三个意图（:3156-3161）全部是 SeerPuniNamedBuffIntent（增益），
        // 故余温之辰、天叶领域在头顶应显示增益图标，此前误写成治疗/格挡。
        var m14 = new MoveState("XX_WARMTH_MOMENT_MOVE", WarmthMomentMove, new GuXianDaoBuffIntent(15));
        var m15 = new MoveState("XX_HEAVEN_LEAF_MOVE", HeavenLeafMove, new GuXianDaoBuffIntent(16));
        // 弗里德的 12 个两两组合招（4 攻 × 3 增益，源文件为 for(4)x for(3) 闭包生成）
        // 第二条意图一律 BuffIntent：源版 array2[0..2] 三个全是 SeerPuniNamedBuffIntent。
        var c0 = new MoveState("XX_COMBO_0_0_MOVE", Combo00Move, new GuXianDaoSingleAttackIntent(50, 17), new GuXianDaoBuffIntent(17));
        var c1 = new MoveState("XX_COMBO_0_1_MOVE", Combo01Move, new GuXianDaoSingleAttackIntent(50, 18), new GuXianDaoBuffIntent(18));
        var c2 = new MoveState("XX_COMBO_0_2_MOVE", Combo02Move, new GuXianDaoSingleAttackIntent(50, 19), new GuXianDaoBuffIntent(19));
        var c3 = new MoveState("XX_COMBO_1_0_MOVE", Combo10Move, new GuXianDaoMultiAttackIntent(9, 5, 20), new GuXianDaoBuffIntent(20));
        var c4 = new MoveState("XX_COMBO_1_1_MOVE", Combo11Move, new GuXianDaoMultiAttackIntent(9, 5, 21), new GuXianDaoBuffIntent(21));
        var c5 = new MoveState("XX_COMBO_1_2_MOVE", Combo12Move, new GuXianDaoMultiAttackIntent(9, 5, 22), new GuXianDaoBuffIntent(22));
        var c6 = new MoveState("XX_COMBO_2_0_MOVE", Combo20Move, new GuXianDaoSingleAttackIntent(36, 23), new GuXianDaoBuffIntent(23));
        var c7 = new MoveState("XX_COMBO_2_1_MOVE", Combo21Move, new GuXianDaoSingleAttackIntent(36, 24), new GuXianDaoBuffIntent(24));
        var c8 = new MoveState("XX_COMBO_2_2_MOVE", Combo22Move, new GuXianDaoSingleAttackIntent(36, 25), new GuXianDaoBuffIntent(25));
        var c9 = new MoveState("XX_COMBO_3_0_MOVE", Combo30Move, new GuXianDaoSingleAttackIntent(40, 26), new GuXianDaoBuffIntent(26));
        var c10 = new MoveState("XX_COMBO_3_1_MOVE", Combo31Move, new GuXianDaoSingleAttackIntent(40, 27), new GuXianDaoBuffIntent(27));
        var c11 = new MoveState("XX_COMBO_3_2_MOVE", Combo32Move, new GuXianDaoSingleAttackIntent(40, 28), new GuXianDaoBuffIntent(28));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m8;
        m8.FollowUpState = m9;
        m9.FollowUpState = m10;
        m10.FollowUpState = m11;
        m11.FollowUpState = m12;
        m12.FollowUpState = m13;
        m13.FollowUpState = m14;
        m14.FollowUpState = m15;
        m15.FollowUpState = c0;
        c0.FollowUpState = c1;
        c1.FollowUpState = c2;
        c2.FollowUpState = c3;
        c3.FollowUpState = c4;
        c4.FollowUpState = c5;
        c5.FollowUpState = c6;
        c6.FollowUpState = c7;
        c7.FollowUpState = c8;
        c8.FollowUpState = c9;
        c9.FollowUpState = c10;
        c10.FollowUpState = c11;
        c11.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, m13, m14, m15,
                c0, c1, c2, c3, c4, c5, c6, c7, c8, c9, c10, c11 }, m0);
    }

    /// <summary>王·天堂祈祷（祈祷重击）</summary>
    private async Task HeavenPrayerMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(33);
        await BuffSelf<GuFixedDamagePower>(2);
    }

    /// <summary>漫天尽霓虹（霓虹六段）</summary>
    private async Task NeonMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(6, 6);
    }

    /// <summary>光舞天倾（光舞蓄力护身）</summary>
    private async Task LightDanceMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3); await GuardSelf(12);
        await BuffSelf<GuAccuracyPower>(3);
        await BuffSelf<GuDefensePower>(3);
        await BuffSelf<GuEatMoonPower>(4);
        await BuffSelf<GuSpeedPower>(3);
    }

    /// <summary>魂耀九州（魂光反照）</summary>
    private async Task SoulShineMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<ThornsPower>(5);
        await BreakPlayersDefense(targets, 2);
    }

    /// <summary>魂之璀璨（璀璨双buff）</summary>
    private async Task SoulBrillianceMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2); await BuffSelf<ThornsPower>(3);
        await BuffSelf<GuAccuracyPower>(6);
        await BuffSelf<GuDefensePower>(6);
        await BuffSelf<GuEatMoonPower>(4);
        await BuffSelf<GuSpeedPower>(6);
    }

    /// <summary>光灵耀世（耀世自愈）</summary>
    private async Task RadiantWorldMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<RegenPower>(5);
        await BuffSelf<GuDebuffImmunePower>(5);
    }

    /// <summary>天辉斩魔剑（斩魔重剑）</summary>
    private async Task HeavenSwordMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(54);
    }

    /// <summary>万仞极光破（极光六段）</summary>
    private async Task AuroraBreakMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(6, 6);
        await BuffSelf<StrengthPower>(6);
    }

    /// <summary>剑挥四方（四方剑气）</summary>
    private async Task SwordWaveMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(48);
    }

    /// <summary>王·亿光星尘（星尘蓄势）</summary>
    private async Task LightDustMove(IReadOnlyList<Creature> targets)
    {
        // 第 33 轮缺陷 A 修正：源版此招唯一一句就是 DamageCmd.Attack(50m)
        // （SeerBujifulideMonster.cs 状态机 _003CLightDustMove_003Ed__62），
        // 此前漏了这一下 50 伤害。原有两条自增益源版没有，但已入账，保留不动。
        await HitOnce(50);
        await BuffSelf<StrengthPower>(4);
        await BuffSelf<GuFixedDamagePower>(2);
    }

    /// <summary>领域崩坏（领域压制）</summary>
    private async Task RealmCollapseMove(IReadOnlyList<Creature> targets)
    {
        // 第 33 轮缺陷 A 修正：源版是「按先手差定段数、每段 Damage(9)」的攻击招
        // （SeerBujifulideMonster.cs:1870-1915 结算循环），段数下限 5（:2971-2977）。
        // 此前只写了四条 debuff、零伤害，头顶却是攻击意图，故补齐。
        await HitMulti(9, 5);
        await DebuffPlayers<VulnerablePower>(targets, 2); await DebuffPlayers<WeakPower>(targets, 2);
        await BreakPlayersDefense(targets, 3);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 5);
    }

    /// <summary>异星共振（共振三段）</summary>
    private async Task AlienResonanceMove(IReadOnlyList<Creature> targets)
    {
        // 第 33 轮缺陷 A 修正：源版是一次 Attack(36)（状态机 _003CAlienResonanceMove_003Ed__68），
        // 不是 9×3 三段；此前写成多段属结构性走形。
        await HitOnce(36);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 3);
    }

    /// <summary>天诛地罚（天罚重击）</summary>
    private async Task HeavenPunishMove(IReadOnlyList<Creature> targets)
    {
        // 第 33 轮缺陷 A 修正：源版实打 40（状态机 _003CHeavenPunishMove_003Ed__69 内 Attack(40m)），
        // 此前写 44 大于意图，属数值不符。
        await HitOnce(40);
    }

    /// <summary>源初星域（星域蓄力）</summary>
    private async Task OriginStarfieldMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3); await GuardSelf(15);
        await BuffSelf<GuAccuracyPower>(10);
        await BuffSelf<GuDefensePower>(10);
        await BuffSelf<GuSpeedPower>(10);
    }

    /// <summary>余温之辰（余温自愈）</summary>
    private async Task WarmthMomentMove(IReadOnlyList<Creature> targets)
    {
        await HealSelf(20);
        await BreakPlayersDefense(targets, 4);
        await BuffSelf<GuEatMoonPower>(4);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 1);
    }

    /// <summary>天叶领域（天叶护体）</summary>
    private async Task HeavenLeafMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(24);
    }

    // —— 弗里德两两组合招：源文件 for(4) 攻 × for(3) 增益，先攻后增益 ——

    private async Task Combo00Move(IReadOnlyList<Creature> targets) { await LightDustMove(targets); await OriginStarfieldMove(targets); }
    private async Task Combo01Move(IReadOnlyList<Creature> targets) { await LightDustMove(targets); await WarmthMomentMove(targets); }
    private async Task Combo02Move(IReadOnlyList<Creature> targets) { await LightDustMove(targets); await HeavenLeafMove(targets); }
    private async Task Combo10Move(IReadOnlyList<Creature> targets) { await RealmCollapseMove(targets); await OriginStarfieldMove(targets); }
    private async Task Combo11Move(IReadOnlyList<Creature> targets) { await RealmCollapseMove(targets); await WarmthMomentMove(targets); }
    private async Task Combo12Move(IReadOnlyList<Creature> targets) { await RealmCollapseMove(targets); await HeavenLeafMove(targets); }
    private async Task Combo20Move(IReadOnlyList<Creature> targets) { await AlienResonanceMove(targets); await OriginStarfieldMove(targets); }
    private async Task Combo21Move(IReadOnlyList<Creature> targets) { await AlienResonanceMove(targets); await WarmthMomentMove(targets); }
    private async Task Combo22Move(IReadOnlyList<Creature> targets) { await AlienResonanceMove(targets); await HeavenLeafMove(targets); }
    private async Task Combo30Move(IReadOnlyList<Creature> targets) { await HeavenPunishMove(targets); await OriginStarfieldMove(targets); }
    private async Task Combo31Move(IReadOnlyList<Creature> targets) { await HeavenPunishMove(targets); await WarmthMomentMove(targets); }
    private async Task Combo32Move(IReadOnlyList<Creature> targets) { await HeavenPunishMove(targets); await HeavenLeafMove(targets); }
}


// ───────────────────────────────────────────────────────────────────
//  无极魔尊：36 招（HP 350-360，骨骼 spectral_knight）
// ───────────────────────────────────────────────────────────────────
public sealed class GuWuJiZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 350;
    public override int MaxInitialHp => 360;

    protected override string SpineScene => "spectral_knight";

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("WJ_DRAGON_DESTROYER_MOVE", DragonDestroyerMove, new GuXianDaoSingleAttackIntent(39, 1));
        var m1 = new MoveState("WJ_DRAGON_WILL_MOVE", DragonWillMove, new GuXianDaoBuffIntent(2));
        var m2 = new MoveState("WJ_DRAGON_WAVE_MOVE", DragonWaveMove, new GuXianDaoMultiAttackIntent(7, 5, 3));
        var m3 = new MoveState("WJ_EVADE_MOVE", EvadeMove, new GuXianDaoDefendIntent(4));
        var m4 = new MoveState("WJ_DOOMSDAY_ELEGY_MOVE", DoomsdayElegyMove, new GuXianDaoSingleAttackIntent(58, 5));
        var m5 = new MoveState("WJ_WORLD_STORM_MOVE", WorldStormMove, new GuXianDaoMultiAttackIntent(12, 4, 6));
        var m6 = new MoveState("WJ_SAD_WIND_MOVE", SadWindMove, new GuXianDaoDefendIntent(7));
        var m7 = new MoveState("WJ_STORM_HEART_MOVE", StormHeartMove, new GuXianDaoBuffIntent(8));
        var m8 = new MoveState("WJ_SAD_WIND_COMBO_MOVE", SadWindComboMove, new GuXianDaoDefendIntent(9));
        var m9 = new MoveState("WJ_BURN_WORLD_MOVE", BurnWorldMove, new GuXianDaoSingleAttackIntent(35, 10));
        var m10 = new MoveState("WJ_FIERCE_WIND_MOVE", FierceWindMove, new GuXianDaoSingleAttackIntent(46, 11));
        var m11 = new MoveState("WJ_FLAME_CORE_MOVE", FlameCoreMove, new GuXianDaoBuffIntent(12), new GuXianDaoDefendIntent(12));
        var m12 = new MoveState("WJ_ORDER_ASSIST_MOVE", OrderAssistMove, new GuXianDaoSingleAttackIntent(40, 13));
        var m13 = new MoveState("WJ_ALL_EVIL_SUBDUED_MOVE", AllEvilSubduedMove, new GuXianDaoSingleAttackIntent(30, 14));
        var m14 = new MoveState("WJ_OPENING_MOVE", OpeningMove, new GuXianDaoBuffIntent(15));
        var m15 = new MoveState("WJ_ORDER_ASSIST_ALL_EVIL_MOVE", OrderAssistAllEvilMove, new GuXianDaoSingleAttackIntent(40, 16), new GuXianDaoSingleAttackIntent(30, 16));
        var m16 = new MoveState("WJ_FLAME_CORE_ALL_EVIL_MOVE", FlameCoreAllEvilMove, new GuXianDaoBuffIntent(17), new GuXianDaoSingleAttackIntent(30, 17), new GuXianDaoDefendIntent(17));
        var m17 = new MoveState("WJ_FIERCE_WIND_ALL_EVIL_MOVE", FierceWindAllEvilMove, new GuXianDaoSingleAttackIntent(46, 18), new GuXianDaoSingleAttackIntent(30, 18));
        var m18 = new MoveState("WJ_BURN_WORLD_ALL_EVIL_MOVE", BurnWorldAllEvilMove, new GuXianDaoSingleAttackIntent(35, 19), new GuXianDaoSingleAttackIntent(30, 19));
        var m19 = new MoveState("WJ_NOTHINGNESS_MOVE", NothingnessMove, new GuXianDaoBuffIntent(20));
        var m20 = new MoveState("WJ_ELEMENT_MOVE", ElementMove, new GuXianDaoBuffIntent(21));
        var m21 = new MoveState("WJ_ENERGY_MOVE", EnergyMove, new GuXianDaoMultiAttackIntent(8, 3, 22));
        var m22 = new MoveState("WJ_LIFE_MOVE", LifeMove, new GuXianDaoHealIntent(23));
        var m23 = new MoveState("WJ_REINCARNATION_MOVE", ReincarnationMove, new GuXianDaoBuffIntent(24));
        var m24 = new MoveState("WJ_ETERNITY_MOVE", EternityMove, new GuXianDaoDefendIntent(25));
        var m25 = new MoveState("WJ_HOLINESS_MOVE", HolinessMove, new GuXianDaoBuffIntent(26));
        var m26 = new MoveState("WJ_FINAL_COMBO_MOVE", FinalComboMove, new GuXianDaoSingleAttackIntent(30, 27), new GuXianDaoSingleAttackIntent(30, 27));
        var m27 = new MoveState("WJ_UNKNOWN_MOVE", UnknownMove, new GuXianDaoBuffIntent(28));
        var m28 = new MoveState("WJ_SPIRIT_SORROW_MOVE", SpiritSorrowMove, new GuXianDaoSingleAttackIntent(36, 29));
        var m29 = new MoveState("WJ_FALLEN_WORLD_MOVE", FallenWorldMove, new GuXianDaoBuffIntent(30));
        var m30 = new MoveState("WJ_DEMISE_MOVE", DemiseMove, new GuXianDaoDebuffIntent(31));
        var m31 = new MoveState("WJ_SILENCE_MOVE", SilenceMove, new GuXianDaoSingleAttackIntent(28, 32));
        var m32 = new MoveState("WJ_WORLD_REQUIEM_MOVE", WorldRequiemMove, new GuXianDaoMultiAttackIntent(7, 4, 33));
        var m33 = new MoveState("WJ_EVIL_DESCENT_MOVE", EvilDescentMove, new GuXianDaoDebuffIntent(34));
        var m34 = new MoveState("WJ_EVIL_FLASH_MOVE", EvilFlashMove, new GuXianDaoSingleAttackIntent(47, 35));
        var m35 = new MoveState("WJ_SOULSON_COMBO_MOVE", SoulsonComboMove, new GuXianDaoMultiAttackIntent(9, 4, 36), new GuZunzheSummonIntent("YOU_HUN"));
        // 谱尼的 7 个组合招（主招 + 子招轮转：圣光四维 / 虚空七连 / 千光 77）
        var p0 = new MoveState("WJ_NOTHINGNESS_COMBO_MOVE", PuniNothingnessCombo, new GuXianDaoBuffIntent(37));
        var p1 = new MoveState("WJ_ELEMENT_COMBO_MOVE", PuniElementCombo, new GuXianDaoBuffIntent(38));
        var p2 = new MoveState("WJ_ENERGY_COMBO_MOVE", PuniEnergyCombo, new GuXianDaoMultiAttackIntent(8, 3, 39));
        var p3 = new MoveState("WJ_LIFE_COMBO_MOVE", PuniLifeCombo, new GuXianDaoHealIntent(40));
        var p4 = new MoveState("WJ_REINCARNATION_COMBO_MOVE", PuniReincarnationCombo, new GuXianDaoBuffIntent(41));
        var p5 = new MoveState("WJ_ETERNITY_COMBO_MOVE", PuniEternityCombo, new GuXianDaoDefendIntent(42));
        var p6 = new MoveState("WJ_HOLINESS_COMBO_MOVE", PuniHolinessCombo, new GuXianDaoBuffIntent(43));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m8;
        m8.FollowUpState = m9;
        m9.FollowUpState = m10;
        m10.FollowUpState = m11;
        m11.FollowUpState = m12;
        m12.FollowUpState = m13;
        m13.FollowUpState = m14;
        m14.FollowUpState = m15;
        m15.FollowUpState = m16;
        m16.FollowUpState = m17;
        m17.FollowUpState = m18;
        m18.FollowUpState = m19;
        m19.FollowUpState = m20;
        m20.FollowUpState = m21;
        m21.FollowUpState = m22;
        m22.FollowUpState = m23;
        m23.FollowUpState = m24;
        m24.FollowUpState = m25;
        m25.FollowUpState = m26;
        m26.FollowUpState = m27;
        m27.FollowUpState = m28;
        m28.FollowUpState = m29;
        m29.FollowUpState = m30;
        m30.FollowUpState = m31;
        m31.FollowUpState = m32;
        m32.FollowUpState = m33;
        m33.FollowUpState = m34;
        m34.FollowUpState = m35;
        m35.FollowUpState = p0;
        p0.FollowUpState = p1;
        p1.FollowUpState = p2;
        p2.FollowUpState = p3;
        p3.FollowUpState = p4;
        p4.FollowUpState = p5;
        p5.FollowUpState = p6;
        p6.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, m13, m14, m15, m16, m17, m18, m19, m20, m21, m22, m23, m24, m25, m26, m27, m28, m29, m30, m31, m32, m33, m34, m35,
                p0, p1, p2, p3, p4, p5, p6 }, m0);
    }

    /// <summary>龙之毁灭（龙威重击）</summary>
    private async Task DragonDestroyerMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(39);
    }

    /// <summary>龙之意志（龙志蓄力）</summary>
    private async Task DragonWillMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3);
        await BuffSelf<GuAccuracyPower>(1);
        await BuffSelf<GuDefensePower>(4);
        await BuffSelf<GuSpeedPower>(3);
    }

    /// <summary>龙之波（龙波五段）</summary>
    private async Task DragonWaveMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(7, 5);
    }

    /// <summary>闪避（闪身自保）</summary>
    private async Task EvadeMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(20);
        await BuffSelf<StrengthPower>(2);
    }

    /// <summary>X·末日挽歌（末日重击）</summary>
    private async Task DoomsdayElegyMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(58);
        await BuffSelf<GuFixedDamagePower>(30);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 1);
    }

    /// <summary>灭世飓风（飓风四段）</summary>
    private async Task WorldStormMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(12, 4);
    }

    /// <summary>悲风寂寥（悲风护体）</summary>
    private async Task SadWindMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(22);
        await BuffSelf<GuAccuracyPower>(7);
        await BuffSelf<GuDefensePower>(7);
        await BuffSelf<GuSpeedPower>(7);
        await BuffSelf<StrengthPower>(7);
    }

    /// <summary>风暴之心（风暴双buff）</summary>
    private async Task StormHeartMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3); await BuffSelf<ThornsPower>(4);
        await BuffSelf<GuDebuffImmunePower>(4);
    }

    /// <summary>悲风寂寥·连（悲风连击）</summary>
    private async Task SadWindComboMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(22); await DebuffPlayers<WeakPower>(targets, 1);
    }

    /// <summary>王·焚世烈焰（焚世附带蓄力）</summary>
    private async Task BurnWorldMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(35); await BuffSelf<StrengthPower>(1);
    }

    /// <summary>王·酷烈风息（酷烈一击）</summary>
    private async Task FierceWindMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(46);
    }

    /// <summary>火焰精核（精核蓄力+护体）</summary>
    private async Task FlameCoreMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2); await GuardSelf(18);
        await BuffSelf<GuAccuracyPower>(3);
        await BuffSelf<GuDefensePower>(3);
        await BuffSelf<GuEatMoonPower>(4);
        await BuffSelf<GuSpeedPower>(3);
    }

    /// <summary>秩序之助（秩序打击）</summary>
    private async Task OrderAssistMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40);
    }

    /// <summary>诸邪皆伏（镇压诸邪）</summary>
    private async Task AllEvilSubduedMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(30); await DebuffPlayers<WeakPower>(targets, 1);
        await BuffSelf<GuFixedDamagePower>(1);
    }

    /// <summary>开场（开场蓄力）</summary>
    private async Task OpeningMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2);
    }

    /// <summary>秩序之助·诸邪皆伏（双技镇压）</summary>
    private async Task OrderAssistAllEvilMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40); await HitOnce(30); await DebuffPlayers<WeakPower>(targets, 1);
    }

    /// <summary>火焰精核·诸邪皆伏（蓄力+打击+护体）</summary>
    private async Task FlameCoreAllEvilMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2); await HitOnce(30); await GuardSelf(18);
    }

    /// <summary>酷烈风息·诸邪皆伏（双技连击）</summary>
    private async Task FierceWindAllEvilMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(46); await HitOnce(30);
    }

    /// <summary>焚世烈焰·诸邪皆伏（双技+蓄力）</summary>
    private async Task BurnWorldAllEvilMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(35); await HitOnce(30); await BuffSelf<StrengthPower>(1);
    }

    /// <summary>虚无（虚无免伤）</summary>
    private async Task NothingnessMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<IntangiblePower>(1);
    }

    /// <summary>元素（元素蓄力）</summary>
    private async Task ElementMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3);
    }

    /// <summary>能量（能量三段）</summary>
    private async Task EnergyMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(8, 3);
    }

    /// <summary>生命（生命自愈）</summary>
    private async Task LifeMove(IReadOnlyList<Creature> targets)
    {
        await HealSelf(24);
    }

    /// <summary>轮回（轮回再生）</summary>
    private async Task ReincarnationMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<RegenPower>(8);
    }

    /// <summary>永恒（永恒不动）</summary>
    private async Task EternityMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(25); await BuffSelf<StrengthPower>(2);
    }

    /// <summary>圣洁（圣洁反照）</summary>
    private async Task HolinessMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<ThornsPower>(6);
    }

    /// <summary>圣灵魔闪光（圣灵闪光+易伤）</summary>
    private async Task FinalComboMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(30); await HitOnce(30); await DebuffPlayers<VulnerablePower>(targets, 2);
        await BuffSelf<GuFixedDamagePower>(37);
        await BuffSelf<StrengthPower>(7);
        await BuffSelf<GuDefensePower>(7);
        await BuffSelf<GuAccuracyPower>(7);
        await BuffSelf<GuSpeedPower>(7);
    }

    /// <summary>???（未知强化）</summary>
    private async Task UnknownMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(5);
    }

    /// <summary>灵之殇（灵殇重击）</summary>
    private async Task SpiritSorrowMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(36);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 1);
    }

    /// <summary>堕世（堕世双buff）</summary>
    private async Task FallenWorldMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3); await BuffSelf<RegenPower>(6);
    }

    /// <summary>消亡（消亡压制）</summary>
    private async Task DemiseMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<WeakPower>(targets, 2); await DebuffPlayers<FrailPower>(targets, 2);
        await BuffSelf<GuAccuracyPower>(7);
        await BuffSelf<GuDefensePower>(7);
        await BuffSelf<GuSpeedPower>(7);
        await BuffSelf<StrengthPower>(7);
    }

    /// <summary>寂灭（寂灭少抽）</summary>
    private async Task SilenceMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(28); await DebuffPlayers<NoDrawPower>(targets, 1);
        await BuffSelf<GuFixedDamagePower>(2);
    }

    /// <summary>灭世挽歌（挽歌四段）</summary>
    private async Task WorldRequiemMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(7, 4);
    }

    /// <summary>邪灵降世（邪灵易伤）</summary>
    private async Task EvilDescentMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<VulnerablePower>(targets, 2);
    }

    /// <summary>邪灵魔闪光（魔闪重击）</summary>
    private async Task EvilFlashMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(47);
    }

    /// <summary>混沌连击（混沌连击 + 召唤混沌仆从）</summary>
    private async Task SoulsonComboMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(9, 4); await DebuffPlayers<WeakPower>(targets, 1);
        // 对应赛尔号「索伦森」的 SummonRandomMinion：随机召一名混沌仆从助战。
        if (!GuZunzheSummon.AlreadySummoned<GuYouHunZunMonster>(this))
            await GuZunzheSummon.SpawnAsync<GuYouHunZunMonster>(this, 50);
    }

    // —— 谱尼组合招：源文件 CreateComboMoveState，主招 + _subMoveIndex%3 子招轮转 ——
    // 子招三选一：圣光（四维各 7）、虚空裂隙（7×7）、千光（77 单发）。
    // 这里用 _puniSub 计数复刻轮转（赛尔号是实例字段，我方可放在 Boss 上按出招次序推进）。

    private int _puniSub;

    /// <summary>组合招子招轮转：0=圣光四维 1=虚空裂隙 2=千光</summary>
    private async Task PuniSubMove(IReadOnlyList<Creature> targets)
    {
        switch (_puniSub % 3)
        {
            case 0:
                await BuffSelf<StrengthPower>(7);
                await BuffSelf<GuDefensePower>(7);
                await BuffSelf<GuAccuracyPower>(7);
                await BuffSelf<GuSpeedPower>(7);
                break;
            case 1:
                await HitMulti(7, 7);
                break;
            default:
                await HitOnce(77);
                break;
        }
        _puniSub++;
    }

    private async Task PuniNothingnessCombo(IReadOnlyList<Creature> targets) { await NothingnessMove(targets); await PuniSubMove(targets); }
    private async Task PuniElementCombo(IReadOnlyList<Creature> targets) { await ElementMove(targets); await PuniSubMove(targets); }
    private async Task PuniEnergyCombo(IReadOnlyList<Creature> targets) { await EnergyMove(targets); await PuniSubMove(targets); }
    private async Task PuniLifeCombo(IReadOnlyList<Creature> targets) { await LifeMove(targets); await PuniSubMove(targets); }
    private async Task PuniReincarnationCombo(IReadOnlyList<Creature> targets) { await ReincarnationMove(targets); await PuniSubMove(targets); }
    private async Task PuniEternityCombo(IReadOnlyList<Creature> targets) { await EternityMove(targets); await PuniSubMove(targets); }
    private async Task PuniHolinessCombo(IReadOnlyList<Creature> targets) { await HolinessMove(targets); await PuniSubMove(targets); }
}


// ───────────────────────────────────────────────────────────────────
//  狂蛮魔尊：20 招（HP 400-415，骨骼 ceremonial_beast）
// ───────────────────────────────────────────────────────────────────
public sealed class GuKuangManZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 400;
    public override int MaxInitialHp => 415;

    protected override string SpineScene => "ceremonial_beast";

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("KM_DARK_GATE_MOVE", DarkGateMove, new GuXianDaoSingleAttackIntent(18, 1));
        var m1 = new MoveState("KM_DARK_CORE_MOVE", DarkCoreMove, new GuXianDaoBuffIntent(2));
        var m2 = new MoveState("KM_SHADOW_BLADE_MOVE", ShadowBladeMove, new GuXianDaoMultiAttackIntent(5, 3, 3));
        var m3 = new MoveState("KM_DARK_GATE_CORE_MOVE", DarkGateCoreMove, new GuXianDaoSingleAttackIntent(18, 4), new GuXianDaoBuffIntent(4));
        var m4 = new MoveState("KM_DARK_GATE_BLADE_MOVE", DarkGateBladeMove, new GuXianDaoSingleAttackIntent(18, 5), new GuXianDaoMultiAttackIntent(5, 3, 5));
        var m5 = new MoveState("KM_CORE_BLADE_MOVE", CoreBladeMove, new GuXianDaoBuffIntent(6), new GuXianDaoMultiAttackIntent(5, 3, 6));
        var m6 = new MoveState("KM_BREAK_SHARP_CHARGE_MOVE", BreakSharpChargeMove, new GuXianDaoSingleAttackIntent(75, 7));
        var m7 = new MoveState("KM_BOUNDARY_CURSE_MOVE", BoundaryCurseMove, new GuXianDaoDebuffIntent(8));
        var m8 = new MoveState("KM_EARTH_TREASURE_MOVE", EarthTreasureMove, new GuXianDaoBuffIntent(9));
        var m9 = new MoveState("KM_EARTH_TREASURE_COMBO_MOVE", EarthTreasureComboMove, new GuXianDaoBuffIntent(10), new GuXianDaoSingleAttackIntent(60, 10));
        var m10 = new MoveState("KM_ROCK_BREAKING_MOVE", RockBreakingMove, new GuXianDaoSingleAttackIntent(16, 11));
        var m11 = new MoveState("KM_INDESTRUCTIBLE_SPIRIT_MOVE", IndestructibleSpiritMove, new GuXianDaoBuffIntent(12));
        var m12 = new MoveState("KM_SUN_MOON_INJURY_MOVE", SunMoonInjuryMove, new GuXianDaoSingleAttackIntent(12, 13));
        var m13 = new MoveState("KM_DREAM_SHATTER_MOVE", DreamShatterMove, new GuXianDaoMultiAttackIntent(4, 4, 14));
        var m14 = new MoveState("KM_DOUBLE_23_MOVE", Double23Move, new GuXianDaoSingleAttackIntent(16, 15), new GuXianDaoBuffIntent(15));
        var m15 = new MoveState("KM_DOUBLE_24_MOVE", Double24Move, new GuXianDaoSingleAttackIntent(16, 16), new GuXianDaoSingleAttackIntent(12, 16));
        var m16 = new MoveState("KM_DOUBLE_25_MOVE", Double25Move, new GuXianDaoSingleAttackIntent(16, 17), new GuXianDaoMultiAttackIntent(4, 4, 17));
        var m17 = new MoveState("KM_DOUBLE_34_MOVE", Double34Move, new GuXianDaoBuffIntent(18), new GuXianDaoSingleAttackIntent(12, 18));
        var m18 = new MoveState("KM_DOUBLE_35_MOVE", Double35Move, new GuXianDaoBuffIntent(19), new GuXianDaoMultiAttackIntent(4, 4, 19));
        var m19 = new MoveState("KM_DOUBLE_45_MOVE", Double45Move, new GuXianDaoSingleAttackIntent(12, 20), new GuXianDaoMultiAttackIntent(4, 4, 20));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m8;
        m8.FollowUpState = m9;
        m9.FollowUpState = m10;
        m10.FollowUpState = m11;
        m11.FollowUpState = m12;
        m12.FollowUpState = m13;
        m13.FollowUpState = m14;
        m14.FollowUpState = m15;
        m15.FollowUpState = m16;
        m16.FollowUpState = m17;
        m17.FollowUpState = m18;
        m18.FollowUpState = m19;
        m19.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, m13, m14, m15, m16, m17, m18, m19 }, m0);
    }

    /// <summary>暗黑之门（暗门打击）</summary>
    private async Task DarkGateMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(18);
    }

    /// <summary>暗黑之核（暗核蓄力）</summary>
    private async Task DarkCoreMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3);
    }

    /// <summary>暗影之刃（影刃三段）</summary>
    private async Task ShadowBladeMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(5, 3);
    }

    /// <summary>暗黑之门·暗黑之核（打击+蓄力）</summary>
    private async Task DarkGateCoreMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(18); await BuffSelf<StrengthPower>(3);
    }

    /// <summary>暗黑之门·暗影之刃（打击+三段）</summary>
    private async Task DarkGateBladeMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(18); await HitMulti(5, 3);
    }

    /// <summary>暗黑之核·暗影之刃（蓄力+三段）</summary>
    private async Task CoreBladeMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3); await HitMulti(5, 3);
    }

    /// <summary>破锐怒冲（怒冲重击）</summary>
    private async Task BreakSharpChargeMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(75);
    }

    /// <summary>结界诅咒（结界虚弱）</summary>
    private async Task BoundaryCurseMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<WeakPower>(targets, 2);
    }

    /// <summary>地藏秘能（地藏反照）</summary>
    private async Task EarthTreasureMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<ThornsPower>(6);
        await BuffSelf<GuAccuracyPower>(2);
        await BuffSelf<GuDefensePower>(2);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 2);
        await BuffSelf<GuSpeedPower>(2);
        await BuffSelf<IntangiblePower>(2);
        await BuffSelf<StrengthPower>(2);
    }

    /// <summary>地藏秘能·崩山震地拳（反照+重拳）</summary>
    private async Task EarthTreasureComboMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<ThornsPower>(6); await HitOnce(60);
    }

    /// <summary>石破天惊（石破一击）</summary>
    private async Task RockBreakingMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(16);
        await BuffSelf<GuSpeedPower>(2);
    }

    /// <summary>不灭斗气（斗气蓄力）</summary>
    private async Task IndestructibleSpiritMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2); await GuardSelf(10);
        await BuffSelf<GuAccuracyPower>(2);
        await BuffSelf<GuDefensePower>(2);
        await BuffSelf<GuSpeedPower>(2);
    }

    /// <summary>日月皆伤（日月易伤）</summary>
    private async Task SunMoonInjuryMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(12); await DebuffPlayers<VulnerablePower>(targets, 1);
    }

    /// <summary>碎梦吟（碎梦四段）</summary>
    private async Task DreamShatterMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(4, 4);
    }

    /// <summary>石破天惊·不灭斗气（打击+斗气）</summary>
    private async Task Double23Move(IReadOnlyList<Creature> targets)
    {
        await HitOnce(16); await BuffSelf<StrengthPower>(2); await GuardSelf(10);
    }

    /// <summary>石破天惊·日月皆伤（双技+易伤）</summary>
    private async Task Double24Move(IReadOnlyList<Creature> targets)
    {
        await HitOnce(16); await HitOnce(12); await DebuffPlayers<VulnerablePower>(targets, 1);
    }

    /// <summary>石破天惊·碎梦吟（单段+四段）</summary>
    private async Task Double25Move(IReadOnlyList<Creature> targets)
    {
        await HitOnce(16); await HitMulti(4, 4);
    }

    /// <summary>不灭斗气·日月皆伤（斗气+打击）</summary>
    private async Task Double34Move(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2); await GuardSelf(10); await HitOnce(12);
    }

    /// <summary>不灭斗气·碎梦吟（斗气+四段）</summary>
    private async Task Double35Move(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2); await GuardSelf(10); await HitMulti(4, 4);
    }

    /// <summary>日月皆伤·碎梦吟（打击+四段+易伤）</summary>
    private async Task Double45Move(IReadOnlyList<Creature> targets)
    {
        await HitOnce(12); await HitMulti(4, 4); await DebuffPlayers<VulnerablePower>(targets, 1);
    }
}


// ───────────────────────────────────────────────────────────────────
//  红莲魔尊：8 招（HP 330-340，骨骼 bygone_effigy）
//  ★胜利判定替换：照抄昔涟 AntimakerBoss「流溢之恨」三层范式
//    （见 reference\cyrene\昔涟模组-Boss胜利判定替换范式.md）
//    第 1 层 判据：HP 上限被压到 1 才算解锁（不是 HP 归零）
//    第 2 层 状态位：一旦满足就锁存，不因回血回退
//    第 3 层 三 override：ShouldDie / ShouldStopCombatFromEnding / AfterPreventingDeath
//    防绕过：上限只能被外部推进，本体自愈不会把上限推回去（见 ClampRegen）
// ───────────────────────────────────────────────────────────────────
public sealed class GuHongLianZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 330;
    public override int MaxInitialHp => 340;

    protected override string SpineScene => "bygone_effigy";

    /// <summary>
    /// ★第 1 层·判据：上限被打到 1 才允许死亡。
    /// 昔涟原版是 `Phase == 2 && Creature.MaxHp <= 1`，我们没有换阶段，
    /// 所以只用存活 + 上限判据即等价（少了 Phase 门槛，其余一字不改）。
    /// </summary>
    public bool VictoryUnlocked
    {
        get
        {
            try
            {
                if (base.Creature is null) return false;
                if (_victoryUnlocked) return true;      // 第 2 层：已锁存直接放行
                return base.Creature.MaxHp <= 1;
            }
            catch { return false; }
        }
    }

    /// <summary>第 2 层·状态位：只锁存、不重绘。一旦解锁永不回退。</summary>
    private bool _victoryUnlocked;

    /// <summary>第 2 层配套：监听上限变化来置位（等价昔涟 RememberVictoryThreshold）。</summary>
    private void RememberVictoryThreshold()
    {
        try
        {
            if (_victoryUnlocked || base.Creature is null) return;
            if (base.Creature.MaxHp <= 1)
            {
                _victoryUnlocked = true;
                GD.Print("[蛊界尊者] 红莲魔尊 VictoryUnlocked：上限已压到 1，允许死亡");
            }
        }
        catch { /* 战斗中单位可能已被移除，忽略 */ }
    }

    /// <summary>第 3 层·① 只有自己血条见底且已解锁才真死；其他单位照常。</summary>
    public override bool ShouldDie(Creature creature)
    {
        if (creature == base.Creature) return VictoryUnlocked;
        return true;
    }

    /// <summary>第 3 层·② 未解锁时拖住战斗不许结束（等价昔涟 ShouldStopCombatFromEnding）。</summary>
    public override bool ShouldStopCombatFromEnding() => !VictoryUnlocked;

    /// <summary>第 3 层·③ 被拦下死亡后的补演：昔涟做的是「拒绝演出」，我们只做轻量复位不演出。</summary>
    public override Task AfterPreventingDeath(Creature creature)
    {
        if (creature != base.Creature) return Task.CompletedTask;
        try
        {
            // ★为什么是「每次削 1/8」而不是昔涟原版的「每次 +1」：
            //   昔涟的 Boss 上限是 403501（史莱姆式巨量壳），+1 走 thousands 次才有意义；
            //   我们的红莲上限只有 330-340，若照抄 +1/-1，玩家要打空血 330 次才解锁，等于不可通关。
            //   故改成「每次被违规击杀就削掉当前上限的 1/8，最少削 1」，约 6~8 次拦死即可解锁，
            //   层次感保留（每次都明显掉一截壳），又保证本模组血量量级下真能打赢。
            if (base.Creature is not null && base.Creature.MaxHp > 1)
            {
                int cut = Math.Max(1, base.Creature.MaxHp / 8);
                int next = Math.Max(1, base.Creature.MaxHp - cut);
                _ = CreatureCmd.SetMaxHp(base.Creature, next);
                _ = CreatureCmd.SetCurrentHp(base.Creature, next);
                GD.Print("[蛊界尊者] 红莲魔尊挡下违规击杀，壳削到上限 " + next + "（还需 "
                    + Math.Max(0, CalcLayersLeft(next)) + " 层解锁）");
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 红莲胜判复位失败: " + e.Message); }
        return Task.CompletedTask;
    }

    /// <summary>估算还需被拦几次才能把上限压到 1（纯日志用途，不参与判定）。</summary>
    private static int CalcLayersLeft(int maxHp)
    {
        int layers = 0;
        while (maxHp > 1 && layers < 64)
        {
            maxHp -= Math.Max(1, maxHp / 8);
            layers++;
        }
        return layers;
    }

    /// <summary>第 1 层配套：每帧不用轮询，进战斗时订阅上限变化即可。</summary>
    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        try
        {
            if (base.Creature is not null)
                base.Creature.MaxHpChanged += OnMaxHpChanged;
        }
        catch (Exception e) { GD.PrintErr("[蛊界尊者] 红莲订阅上限变化失败: " + e.Message); }
    }

    private void OnMaxHpChanged(int oldHp, int newHp) => RememberVictoryThreshold();

    /// <summary>退场时取消订阅（昔涟 AntimakerBoss.cs:1853 同款，配对 AfterAddedToRoom 的 += ）。</summary>
    public override void BeforeRemovedFromRoom()
    {
        try
        {
            if (base.Creature is not null)
                base.Creature.MaxHpChanged -= OnMaxHpChanged;
        }
        catch { /* 单位已被销毁，忽略 */ }
        base.BeforeRemovedFromRoom();
    }

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("HL_SOUL_LAMP_MOVE", SoulLampMove, new GuXianDaoBuffIntent(1));
        var m1 = new MoveState("HL_STONE_GUARD_MOVE", StoneGuardMove, new GuXianDaoBuffIntent(2));
        var m2 = new MoveState("HL_FALLEN_WORD_SOUL_MOVE", FallenWordSoulMove, new GuXianDaoSingleAttackIntent(40, 3));
        var m3 = new MoveState("HL_REVERSE_STRIKE_MOVE", ReverseStrikeMove, new GuXianDaoSingleAttackIntent(36, 4));
        var m4 = new MoveState("HL_DOOMSDAY_MOVE", DoomsdayMove, new GuXianDaoSingleAttackIntent(50, 5));
        var m5 = new MoveState("HL_PUNISH_MOVE", PunishMove, new GuXianDaoSingleAttackIntent(40, 6));
        var m6 = new MoveState("HL_CHAOS_SOUL_MOVE", ChaosSoulMove, new GuXianDaoBuffIntent(7));
        var m7 = new MoveState("HL_CALAMITY_MOVE", CalamityMove, new GuXianDaoBuffIntent(8));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7 }, m0);
    }

    /// <summary>锁魂灯（锁魂蓄力）</summary>
    private async Task SoulLampMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3);
        await BuffSelf<GuAccuracyPower>(3);
        await BreakPlayersDefense(targets, 4);
        await BuffSelf<GuEatMoonPower>(4);
        await BuffSelf<GuSpeedPower>(3);
    }

    /// <summary>石鬼守护（石鬼护体）</summary>
    private async Task StoneGuardMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(20); await BuffSelf<ThornsPower>(4);
    }

    /// <summary>堕语噬亡魂（噬魂吸血）</summary>
    private async Task FallenWordSoulMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40); await HealSelf(10);
    }

    /// <summary>逆势裂地决（裂地重击）</summary>
    private async Task ReverseStrikeMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(36);
    }

    /// <summary>天谴·末日无生（末日重击）</summary>
    private async Task DoomsdayMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(50);
    }

    /// <summary>天罚·泯灭之锋（泯灭一击）</summary>
    private async Task PunishMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40);
        await BreakPlayersDefense(targets, 4);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 2);
    }

    /// <summary>乱世残魂（残魂再生）</summary>
    private async Task ChaosSoulMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<RegenPower>(8);
        await BuffSelf<GuAccuracyPower>(7);
        await BuffSelf<GuDefensePower>(7);
        await BuffSelf<GuSpeedPower>(7);
        await BuffSelf<StrengthPower>(7);
    }

    /// <summary>天灾初现（天灾蓄势）</summary>
    private async Task CalamityMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(4); await GuardSelf(12);
    }
}


// ───────────────────────────────────────────────────────────────────
//  元莲仙尊：14 招（HP 345-355，骨骼 phantasmal_gardener）
// ───────────────────────────────────────────────────────────────────
public sealed class GuYuanLianZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 345;
    public override int MaxInitialHp => 355;

    protected override string SpineScene => "phantasmal_gardener";

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("YL_SPIRIT_HEAL_MOVE", SpiritHealMove, new GuXianDaoSingleAttackIntent(48, 1));
        var m1 = new MoveState("YL_DREAM_SONG_MOVE", DreamSongMove, new GuXianDaoMultiAttackIntent(6, 6, 2));
        var m2 = new MoveState("YL_TREE_NURTURE_MOVE", TreeNurtureMove, new GuXianDaoBuffIntent(3));
        var m3 = new MoveState("YL_FLOWER_SHELTER_MOVE", FlowerShelterMove, new GuXianDaoDefendIntent(4));
        var m4 = new MoveState("YL_DOUBLE_RANDOM_MOVE", DoubleRandomMove, new GuXianDaoUnknownIntent(5));
        var m5 = new MoveState("YL_EXTREME_ICE_POINT_MOVE", ExtremeIcePointMove, new GuXianDaoSingleAttackIntent(22, 6));
        var m6 = new MoveState("YL_ICE_SEAL_MOVE", IceSealMove, new GuXianDaoDebuffIntent(7));
        var m7 = new MoveState("YL_ICE_ARROW_MOVE", IceArrowMove, new GuXianDaoMultiAttackIntent(6, 4, 8));
        var m8 = new MoveState("YL_ICE_STORM_MOVE", IceStormMove, new GuXianDaoSingleAttackIntent(20, 9));
        var m9 = new MoveState("YL_TEN_FOLD_DIMENSION_MOVE", TenFoldDimensionMove, new GuXianDaoMultiAttackIntent(5, 10, 10));
        var m10 = new MoveState("YL_DEMON_STEEL_MOVE", DemonSteelMove, new GuXianDaoSingleAttackIntent(30, 11));
        var m11 = new MoveState("YL_GAMMA_AWAKENING_MOVE", GammaAwakeningMove, new GuXianDaoBuffIntent(12));
        var m12 = new MoveState("YL_SPACE_DRIFT_MOVE", SpaceDriftMove, new GuXianDaoBuffIntent(13));
        var m13 = new MoveState("YL_CRIT_ZERO_COMBO_MOVE", CritZeroComboMove, new GuXianDaoMultiAttackIntent(5, 10, 14));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m8;
        m8.FollowUpState = m9;
        m9.FollowUpState = m10;
        m10.FollowUpState = m11;
        m11.FollowUpState = m12;
        m12.FollowUpState = m13;
        m13.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, m13 }, m0);
    }

    /// <summary>灵觉愈苍生（愈人亦自愈）</summary>
    private async Task SpiritHealMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(48); await HealSelf(12);
    }

    /// <summary>悠扬入梦曲（入梦六段）</summary>
    private async Task DreamSongMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(6, 6);
    }

    /// <summary>树灵滋养（树灵滋养）</summary>
    private async Task TreeNurtureMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<RegenPower>(8);
        await BuffSelf<GuAccuracyPower>(5);
        await BuffSelf<GuSpeedPower>(5);
        await BuffSelf<StrengthPower>(5);
    }

    /// <summary>花灵庇护（花灵护体）</summary>
    private async Task FlowerShelterMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(26);
    }

    /// <summary>复生双技（复生双段）</summary>
    private async Task DoubleRandomMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(7, 2); await HealSelf(8);
    }

    /// <summary>极度冰点（冰点脆化）</summary>
    private async Task ExtremeIcePointMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(22); await DebuffPlayers<FrailPower>(targets, 2);
    }

    /// <summary>冰封（冰封压制）</summary>
    private async Task IceSealMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<WeakPower>(targets, 2); await DebuffPlayers<NoDrawPower>(targets, 1);
        await BuffSelf<GuSpeedPower>(2);
        await BuffSelf<StrengthPower>(2);
    }

    /// <summary>玄冰箭（冰箭四段）</summary>
    private async Task IceArrowMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(6, 4);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 1);
    }

    /// <summary>冰天雪地（冰雪易伤）</summary>
    private async Task IceStormMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(20); await DebuffPlayers<VulnerablePower>(targets, 2);
    }

    /// <summary>魂·十重次元（十重次元）</summary>
    private async Task TenFoldDimensionMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(5, 10);
        await BuffSelf<GuAccuracyPower>(5);
    }

    /// <summary>魔钢碎魂击（碎魂重击）</summary>
    private async Task DemonSteelMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(30);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 2);
    }

    /// <summary>伽玛觉醒（觉醒蓄力）</summary>
    private async Task GammaAwakeningMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(4);
        await BuffSelf<GuAccuracyPower>(5);
        await BuffSelf<GuDefensePower>(5);
        await BuffSelf<GuSpeedPower>(5);
    }

    /// <summary>空间游离（游离免伤）</summary>
    private async Task SpaceDriftMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<IntangiblePower>(1);
        await BuffSelf<DexterityPower>(10);
        await BuffSelf<GuDefensePower>(2);
        await BuffSelf<GuSpeedPower>(2);
        await BuffSelf<StrengthPower>(2);
    }

    /// <summary>魂·十重次元·终（次元+易伤）</summary>
    private async Task CritZeroComboMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(5, 10); await DebuffPlayers<VulnerablePower>(targets, 2);
    }
}


// ───────────────────────────────────────────────────────────────────
//  盗天魔尊：25 招（HP 315-325，骨骼 slithering_strangler）
// ───────────────────────────────────────────────────────────────────
public sealed class GuDaoTianZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 315;
    public override int MaxInitialHp => 325;

    protected override string SpineScene => "slithering_strangler";

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("DT_LIFE_PRISON_MOVE", LifePrisonMove, new GuXianDaoSingleAttackIntent(64, 1), new GuZunzheSummonIntent("KUANG_MAN"));
        var m1 = new MoveState("DT_DUST_CURSE_MOVE", DustCurseMove, new GuXianDaoSingleAttackIntent(50, 2));
        var m2 = new MoveState("DT_BIND_SEAL_MOVE", BindSealMove, new GuXianDaoBuffIntent(3));
        var m3 = new MoveState("DT_SPIRIT_SEAL_MOVE", SpiritSealMove, new GuXianDaoDefendIntent(4));
        var m4 = new MoveState("DT_PURGATORY_MOVE", PurgatoryMove, new GuXianDaoMultiAttackIntent(6, 8, 5));
        var m5 = new MoveState("DT_SOUL_CALM_MOVE", SoulCalmMove, new GuXianDaoHealIntent(6));
        var m6 = new MoveState("DT_VERDICT_MOVE", VerdictMove, new GuXianDaoSingleAttackIntent(32, 7));
        var m7 = new MoveState("DT_FORCED_COMBO_MOVE", ForcedComboMove, new GuXianDaoBuffIntent(8), new GuXianDaoDefendIntent(8));
        var m8 = new MoveState("DT_BIND_SEAL_COMBO_MOVE", BindSealComboMove, new GuXianDaoDefendIntent(9), new GuXianDaoMultiAttackIntent(6, 4, 9));
        var m9 = new MoveState("DT_DUST_BREAK_COMBO_MOVE", DustBreakComboMove, new GuXianDaoSingleAttackIntent(50, 10), new GuXianDaoMultiAttackIntent(6, 4, 10));
        var m10 = new MoveState("DT_WANG_UNITY_MOVE", WangUnityMove, new GuXianDaoBuffIntent(11));
        var m11 = new MoveState("DT_METAL_STORM_MOVE", MetalStormMove, new GuXianDaoSingleAttackIntent(40, 12));
        var m12 = new MoveState("DT_ORIGIN_POWER_MOVE", OriginPowerMove, new GuXianDaoBuffIntent(13));
        var m13 = new MoveState("DT_SPEED_PHANTOM_MOVE", SpeedPhantomMove, new GuXianDaoDebuffIntent(14));
        var m14 = new MoveState("DT_INNOVATION_MOVE", InnovationMove, new GuXianDaoSingleAttackIntent(30, 15));
        var m15 = new MoveState("DT_WANG_LIGHT_MOVE", WangLightMove, new GuXianDaoMultiAttackIntent(20, 3, 16));
        var m16 = new MoveState("DT_WANG_IRON_PACT_MOVE", WangIronPactMove, new GuXianDaoSingleAttackIntent(45, 17), new GuZunzheSummonIntent("KUANG_MAN"));
        var m17 = new MoveState("DT_WANG_DEATH_LIGHT_MOVE", WangDeathLightMove, new GuXianDaoSingleAttackIntent(55, 18));
        var m18 = new MoveState("DT_REVIVED_TURN_MOVE", RevivedTurnMove, new GuXianDaoMultiAttackIntent(10, 3, 19));
        var m19 = new MoveState("DT_LEOPARD_SLASH_MOVE", LeopardSlashMove, new GuXianDaoMultiAttackIntent(7, 4, 20));
        var m20 = new MoveState("DT_SHATTER_CLAW_MOVE", ShatterClawMove, new GuXianDaoSingleAttackIntent(38, 21));
        var m21 = new MoveState("DT_DARK_CLOUD_MOVE", DarkCloudMove, new GuXianDaoBuffIntent(22));
        var m22 = new MoveState("DT_TREMBLE_SOUL_MOVE", TrembleSoulMove, new GuXianDaoDebuffIntent(23));
        var m23 = new MoveState("DT_COMBO_DARK_LEOPARD_MOVE", ComboDarkLeopardMove, new GuXianDaoBuffIntent(24), new GuXianDaoMultiAttackIntent(7, 4, 24));
        var m24 = new MoveState("DT_COMBO_TREMBLE_SHATTER_MOVE", ComboTrembleShatterMove, new GuXianDaoDebuffIntent(25), new GuXianDaoSingleAttackIntent(38, 25));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m8;
        m8.FollowUpState = m9;
        m9.FollowUpState = m10;
        m10.FollowUpState = m11;
        m11.FollowUpState = m12;
        m12.FollowUpState = m13;
        m13.FollowUpState = m14;
        m14.FollowUpState = m15;
        m15.FollowUpState = m16;
        m16.FollowUpState = m17;
        m17.FollowUpState = m18;
        m18.FollowUpState = m19;
        m19.FollowUpState = m20;
        m20.FollowUpState = m21;
        m21.FollowUpState = m22;
        m22.FollowUpState = m23;
        m23.FollowUpState = m24;
        m24.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, m13, m14, m15, m16, m17, m18, m19, m20, m21, m22, m23, m24 }, m0);
    }

    /// <summary>
    /// 禁命永囚劫（永囚重击）：打 64 → 召唤一名罪人 → 裁决全场加罪。
    /// <para>
    /// ★对应赛尔号 <c>SeerMotalianMonster.LifePrisonMove</c>（去噪源码 @:320-329）三步：
    /// <c>DamageCmd.Attack(64m)</c> → <c>SummonSinner(ctx)</c> → <c>JudgeAll(ctx)</c>。
    /// </para>
    /// <para>
    /// ★第 2 步（召唤）本轮补上。此前以「不重复造第二套召唤」为由省略，
    /// 导致罪人永不登场、罪印体系缺一半主干。现借 <c>GuKuangManZunMonster</c>（45% 生命）作罪人，
    /// 与 <c>WangIronPactMove</c> 万铁盟约同口径。
    /// </para>
    /// </summary>
    private async Task LifePrisonMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(64);
        try
        {
            if (base.Creature.Monster is not null &&
                !GuZunzheSummon.AlreadySummoned<GuKuangManZunMonster>(base.Creature.Monster))
            {
                await GuZunzheSummon.SpawnAsync<GuKuangManZunMonster>(base.Creature.Monster, 45);
            }
        }
        catch { /* 召唤失败不阻断后续裁决 */ }
        await JudgeAll();
    }

    /// <summary>
    /// 裁决（对应赛尔号 <c>SeerMotalianMonster.JudgeAll</c>）：**除自身外的全体生物**各 +1 层罪孽。
    /// <para>
    /// ★★作用对象已按 ttyl11.github.io 莫塔里安页权威口径修正为「全体生物」（含玩家）。
    /// 上一版按反编译 <c>AllLivingCreatures()</c> 的内部实现推定为「只判同阵营」，
    /// 导致单怪 Boss 下目标恒空、罪孽永不涨层。详见
    /// <see cref="GuSeerSinTier.JudgeAllExceptSelfAsync"/> 的注释。
    /// </para>
    /// </summary>
    private async Task JudgeAll()
    {
        await GuSeerSinTier.JudgeAllExceptSelfAsync(base.Creature, base.Creature);
    }

    /// <summary>尘沙结天咒（结咒脆化）</summary>
    private async Task DustCurseMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(50); await DebuffPlayers<FrailPower>(targets, 2);
        await BuffSelf<GuFixedDamagePower>(3);
    }

    /// <summary>
    /// 禁缚悼文（悼文蓄力）：四维齐涨，涨幅由**全场罪孽总层数**决定。
    /// <para>
    /// ★对应赛尔号 <c>SeerMotalianMonster.BindSealMove</c>（状态机 @:471-740）：
    /// 先 <c>TriggerAnim("Cast", 0.5f)</c>，再遍历 <c>AllLivingCreatures()</c> 把每个单位的
    /// <c>SeerSinPower.Amount</c> 累加成 <c>num2</c>，然后
    /// <c>gain = 6 * (1 + num2)</c>，把**同一个 gain** 依次加给
    /// <c>StrengthPower</c> → <c>SeerDefensePower</c> → <c>SeerAccuracyPower</c> → <c>SeerSpeedPower</c>。
    /// </para>
    /// <para>
    /// ★第一版写死成「力量+4、命中/防御/速度各+3」，漏了这条正反馈：罪孽越多，怪物四维越强。
    /// 现已按源码改成统一 gain。0 层时 gain = 6（源码空场也是 6，不是 4）。
    /// </para>
    /// <para>
    /// ★源码后半段还有「封印玩家 5 张随机牌 + 3 个随机遗物」（<c>SealRandomCard</c>@:3234 /
    /// <c>SealRandomRelic</c>），依赖 <c>SeerCardSealPower</c> / <c>SeerRelicSealPower</c>
    /// 与本工程完全缺失的卡牌/遗物封印基础设施。按「不臆造」红线**不实装**，
    /// 已在 <c>GuSeerSinPowers.cs</c> 文件头「偏差 2」留档，不假装做了。
    /// </para>
    /// </summary>
    private async Task BindSealMove(IReadOnlyList<Creature> targets)
    {
        if (!base.Creature.IsAlive) return;

        await CreatureCmd.TriggerAnim(base.Creature, "Cast", 0.5f);

        // 全场罪孽总层数（源码 num2）。先固化集合，避免遍历中被 Apply 改动。
        decimal totalSin = 0m;
        ICombatState? cs = base.Creature.CombatState;
        if (cs is not null)
        {
            foreach (Creature c in cs.Creatures)
            {
                if (c is null || !c.IsAlive) continue;
                try { totalSin += c.GetPowerAmount<GuSeerSinPower>(); } catch { }
            }
        }

        decimal gain = 6m * (1m + totalSin);

        await BuffSelf<StrengthPower>((int)gain);
        await BuffSelf<GuAccuracyPower>((int)gain);
        await BuffSelf<GuDefensePower>((int)gain);
        await BuffSelf<GuSpeedPower>((int)gain);
    }

    /// <summary>伏灵罪印（罪印护体）</summary>
    private async Task SpiritSealMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(24); await DebuffPlayers<WeakPower>(targets, 1);
        await BuffSelf<GuEatMoonPower>(4);
    }

    /// <summary>黯狱责罚（黯狱八段）</summary>
    private async Task PurgatoryMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(6, 8);
        await BuffSelf<StrengthPower>(1);
    }

    /// <summary>此方镇魂（镇魂自愈）</summary>
    private async Task SoulCalmMove(IReadOnlyList<Creature> targets)
    {
        await HealSelf(40);
    }

    /// <summary>彼方断罪（断罪一击）</summary>
    private async Task VerdictMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(32);
        await BuffSelf<GuFixedDamagePower>(2);
    }

    /// <summary>禁缚悼文·伏灵罪印（蓄力+护体）</summary>
    private async Task ForcedComboMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(4); await GuardSelf(24);
    }

    /// <summary>伏灵罪印·连（护体+四段）</summary>
    private async Task BindSealComboMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(24); await HitMulti(6, 4);
    }

    /// <summary>尘沙结天咒·连（重击+四段）</summary>
    private async Task DustBreakComboMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(50); await HitMulti(6, 4);
    }

    /// <summary>王·异甲同心（异甲双buff）</summary>
    private async Task WangUnityMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3); await BuffSelf<ThornsPower>(5);
    }

    /// <summary>王·金属风暴（金属风暴）</summary>
    private async Task MetalStormMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(40);
    }

    /// <summary>源生动力（源生蓄力）</summary>
    private async Task OriginPowerMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2);
    }

    /// <summary>极速幻影（幻影虚弱）</summary>
    private async Task SpeedPhantomMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<WeakPower>(targets, 2);
    }

    /// <summary>革新初探（革新打击）</summary>
    private async Task InnovationMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(30);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 1);
    }

    /// <summary>王·擎天之光（擎天三段）</summary>
    private async Task WangLightMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(20, 3);
    }

    /// <summary>王·钢铁契约（契约重击+护体+召唤罪人）</summary>
    private async Task WangIronPactMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(45); await GuardSelf(15);
        // 对应赛尔号「莫塔里安」的 SummonSinner：从罪人池里随机召一名助战。
        if (!GuZunzheSummon.AlreadySummoned<GuKuangManZunMonster>(this))
            await GuZunzheSummon.SpawnAsync<GuKuangManZunMonster>(this, 45);
    }

    /// <summary>王·破坏死光（死光重击）</summary>
    private async Task WangDeathLightMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(55);
    }

    /// <summary>复活后连击（复活连击）</summary>
    private async Task RevivedTurnMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(10, 3);
    }

    /// <summary>猎豹霸天斩（霸天四段）</summary>
    private async Task LeopardSlashMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(7, 4);
    }

    /// <summary>粉碎灭魂爪（灭魂爪击）</summary>
    private async Task ShatterClawMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(38);
    }

    /// <summary>黯云之境（黯云蓄力+免伤）</summary>
    private async Task DarkCloudMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3); await BuffSelf<IntangiblePower>(1);
        await BuffSelf<GuAccuracyPower>(5);
        await BuffSelf<GuDefensePower>(5);
        await BuffSelf<GuSpeedPower>(5);
    }

    /// <summary>颤心惊魂（惊魂压制）</summary>
    private async Task TrembleSoulMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<WeakPower>(targets, 2); await DebuffPlayers<FrailPower>(targets, 2);
    }

    /// <summary>黯云之境·猎豹霸天斩（蓄力+四段）</summary>
    private async Task ComboDarkLeopardMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3); await HitMulti(7, 4);
    }

    /// <summary>颤心惊魂·粉碎灭魂爪（脆化+爪击）</summary>
    private async Task ComboTrembleShatterMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<FrailPower>(targets, 2); await HitOnce(38);
    }
}


// ───────────────────────────────────────────────────────────────────
//  巨阳仙尊：9 招（HP 370-380，骨骼 the_adversary_mk_one）
// ───────────────────────────────────────────────────────────────────
public sealed class GuJuYangZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 370;
    public override int MaxInitialHp => 380;

    protected override string SpineScene => "the_adversary_mk_one";

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("JY_DRAGON_DIVE_MOVE", DragonDiveMove, new GuXianDaoSingleAttackIntent(60, 1));
        var m1 = new MoveState("JY_DESTROY_FORMATION_MOVE", DestroyFormationMove, new GuXianDaoMultiAttackIntent(7, 4, 2));
        var m2 = new MoveState("JY_DRAGON_REVERSE_SCALE_MOVE", DragonReverseScaleMove, new GuXianDaoBuffIntent(3));
        var m3 = new MoveState("JY_CAGE_PRISON_MOVE", CagePrisonMove, new GuXianDaoDebuffIntent(4));
        var m4 = new MoveState("JY_TURN_ONE_MOVE", TurnOneMove, new GuXianDaoUnknownIntent(5));
        var m5 = new MoveState("JY_HEAVEN_MARTIAL_MOVE", HeavenMartialMove, new GuXianDaoSingleAttackIntent(45, 6));
        var m6 = new MoveState("JY_SKY_WAR_MOVE", SkyWarMove, new GuXianDaoMultiAttackIntent(15, 3, 7));
        var m7 = new MoveState("JY_SKY_POWER_MOVE", SkyPowerMove, new GuXianDaoDefendIntent(8));
        var m8 = new MoveState("JY_HOLY_SPIRIT_MOVE", HolySpiritMove, new GuXianDaoBuffIntent(9));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m8;
        m8.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7, m8 }, m0);
    }

    /// <summary>八荒魔龙潜（魔龙重潜）</summary>
    private async Task DragonDiveMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(60);
    }

    /// <summary>销毁破古阵（破阵四段）</summary>
    private async Task DestroyFormationMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(7, 4);
    }

    /// <summary>龙之逆鳞（逆鳞反照）</summary>
    private async Task DragonReverseScaleMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<ThornsPower>(8);
        await BuffSelf<GuAccuracyPower>(2);
        await BuffSelf<GuDefensePower>(2);
        await BuffSelf<GuSpeedPower>(2);
        await BuffSelf<StrengthPower>(2);
    }

    /// <summary>桎梏牢笼（牢笼少抽）</summary>
    private async Task CagePrisonMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<NoDrawPower>(targets, 2);
    }

    /// <summary>桎梏牢笼·乱技（乱技双段）</summary>
    private async Task TurnOneMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(8, 2);
    }

    /// <summary>斗·圣灵天武（天武重击）</summary>
    private async Task HeavenMartialMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(45);
    }

    /// <summary>极天战威决（战威三段）</summary>
    private async Task SkyWarMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(15, 3);
    }

    /// <summary>斗天之力（斗天护体）</summary>
    private async Task SkyPowerMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(24); await BuffSelf<StrengthPower>(2);
        await BuffSelf<GuAccuracyPower>(2);
        await BuffSelf<GuDefensePower>(2);
        await BuffSelf<GuEatMoonPower>(3);
        await BuffSelf<GuSpeedPower>(2);
    }

    /// <summary>圣天之灵（圣灵蓄势）</summary>
    private async Task HolySpiritMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(5);
        await BuffSelf<GuDebuffImmunePower>(5);
    }
}


// ───────────────────────────────────────────────────────────────────
//  幽魂魔尊：15 招（HP 350-360，骨骼 the_forgotten）
// ───────────────────────────────────────────────────────────────────
public sealed class GuYouHunZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 350;
    public override int MaxInitialHp => 360;

    protected override string SpineScene => "the_forgotten";

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("YH_BEAST_DEVOUR_MOVE", BeastDevourMove, new GuXianDaoSingleAttackIntent(35, 1));
        var m1 = new MoveState("YH_TEN_THOUSAND_SOULS_MOVE", TenThousandSoulsMove, new GuXianDaoSingleAttackIntent(36, 2));
        var m2 = new MoveState("YH_EVIL_SUMMON_MOVE", EvilSummonMove, new GuXianDaoDebuffIntent(3));
        var m3 = new MoveState("YH_FOX_FIRE_MOVE", FoxFireMove, new GuXianDaoDebuffIntent(4));
        var m4 = new MoveState("YH_RUIN_KILL_MOVE", RuinKillMove, new GuXianDaoSingleAttackIntent(44, 5));
        var m5 = new MoveState("YH_CRUEL_MOVE", CruelMove, new GuXianDaoMultiAttackIntent(4, 4, 6));
        var m6 = new MoveState("YH_BLOOD_PUPPET_MOVE", BloodPuppetMove, new GuXianDaoDebuffIntent(7));
        var m7 = new MoveState("YH_GHOST_SCAR_MOVE", GhostScarMove, new GuXianDaoDebuffIntent(8));
        var m8 = new MoveState("YH_CORPSE_WALK_MOVE", CorpseWalkMove, new GuXianDaoSingleAttackIntent(30, 9));
        var m9 = new MoveState("YH_GHOST_DOMAIN_MOVE", GhostDomainMove, new GuXianDaoBuffIntent(10));
        var m10 = new MoveState("YH_HUNDRED_GHOSTS_MOVE", HundredGhostsMove, new GuXianDaoMultiAttackIntent(6, 5, 11));
        var m11 = new MoveState("YH_HEAVEN_EARTH_ROCK_MOVE", HeavenEarthRockMove, new GuXianDaoSingleAttackIntent(30, 12));
        var m12 = new MoveState("YH_QUICKSAND_MOVE", QuicksandMove, new GuXianDaoSingleAttackIntent(45, 13));
        var m13 = new MoveState("YH_FIGHTING_SPIRIT_MOVE", FightingSpiritMove, new GuXianDaoBuffIntent(14));
        var m14 = new MoveState("YH_EARTH_SHATTER_MOVE", EarthShatterMove, new GuXianDaoBuffIntent(15), new GuXianDaoDefendIntent(15));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m8;
        m8.FollowUpState = m9;
        m9.FollowUpState = m10;
        m10.FollowUpState = m11;
        m11.FollowUpState = m12;
        m12.FollowUpState = m13;
        m13.FollowUpState = m14;
        m14.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, m13, m14 }, m0);
    }

    /// <summary>狂兽吞天噬（吞天吸血）</summary>
    private async Task BeastDevourMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(35); await HealSelf(10);
        await BuffSelf<GuFixedDamagePower>(2);
        await BuffSelf<StrengthPower>(2);
    }

    /// <summary>万魂灭（万魂重击）</summary>
    private async Task TenThousandSoulsMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(36);
        await BreakPlayersDefense(targets, 2);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 3);
    }

    /// <summary>恶灵召唤（恶灵易伤）</summary>
    private async Task EvilSummonMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<VulnerablePower>(targets, 2);
        await BuffSelf<GuAccuracyPower>(8);
        await BuffSelf<GuDefensePower>(8);
        await BuffSelf<GuSpeedPower>(8);
        await BuffSelf<StrengthPower>(8);
    }

    /// <summary>幽冥狐火（狐火虚弱）</summary>
    private async Task FoxFireMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<WeakPower>(targets, 2);
        await BreakPlayersDefense(targets, 4);
        await BuffSelf<GuFixedDamagePower>(3);
    }

    /// <summary>蔑天行·戾杀（戾杀重击）</summary>
    private async Task RuinKillMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(44);
        await BuffSelf<GuFixedDamagePower>(3);
    }

    /// <summary>蔑天行·残虐（残虐四段）</summary>
    private async Task CruelMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(4, 4);
    }

    /// <summary>血海行傀（血海脆化）</summary>
    private async Task BloodPuppetMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<FrailPower>(targets, 2);
        await BuffSelf<GuAccuracyPower>(3);
        await BuffSelf<GuDefensePower>(3);
        await BuffSelf<GuFixedDamagePower>(44);
        await BuffSelf<GuSpeedPower>(3);
        await BuffSelf<StrengthPower>(3);
    }

    /// <summary>冥灾鬼烙（鬼烙双压）</summary>
    private async Task GhostScarMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<WeakPower>(targets, 2); await DebuffPlayers<VulnerablePower>(targets, 1);
    }

    /// <summary>尸走魂嚎（魂嚎附带蓄力）</summary>
    private async Task CorpseWalkMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(30); await BuffSelf<StrengthPower>(1);
    }

    /// <summary>鬼域统领（鬼域双buff）</summary>
    private async Task GhostDomainMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(4); await BuffSelf<ThornsPower>(4);
        await DebuffPlayers<GuFirstStrikeCostPower>(targets, 4);
    }

    /// <summary>百鬼出行（百鬼五段）</summary>
    private async Task HundredGhostsMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(6, 5);
    }

    /// <summary>X·天罡碎岩（碎岩一击）</summary>
    private async Task HeavenEarthRockMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(30);
    }

    /// <summary>流沙封魂阵（封魂重击）</summary>
    private async Task QuicksandMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(45); await DebuffPlayers<WeakPower>(targets, 1);
    }

    /// <summary>斗志激昂（斗志蓄力）</summary>
    private async Task FightingSpiritMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3);
        await BuffSelf<GuAccuracyPower>(2);
        await BuffSelf<GuDefensePower>(2);
        await BuffSelf<GuSpeedPower>(2);
    }

    /// <summary>撼地之力（撼地蓄力+护体）</summary>
    private async Task EarthShatterMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2); await GuardSelf(20);
        await BuffSelf<GuFixedDamagePower>(30);
    }
}


// ───────────────────────────────────────────────────────────────────
//  乐土仙尊：17 招（HP 375-385，骨骼 the_insatiable）
// ───────────────────────────────────────────────────────────────────
public sealed class GuLeTuZunMonster : GuZunzheMonsterBase
{
    public override int MinInitialHp => 375;
    public override int MaxInitialHp => 385;

    protected override string SpineScene => "the_insatiable";

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var m0 = new MoveState("LT_HEAVEN_EARTH_ROCK_MOVE", HeavenEarthRockMove, new GuXianDaoSingleAttackIntent(30, 1));
        var m1 = new MoveState("LT_QUICKSAND_MOVE", QuicksandMove, new GuXianDaoSingleAttackIntent(45, 2));
        var m2 = new MoveState("LT_FIGHTING_SPIRIT_MOVE", FightingSpiritMove, new GuXianDaoBuffIntent(3));
        var m3 = new MoveState("LT_EARTH_SHATTER_MOVE", EarthShatterMove, new GuXianDaoBuffIntent(4), new GuXianDaoDefendIntent(4));
        var m4 = new MoveState("LT_AVENGER_VANGUARD_MOVE", AvengerVanguardMove, new GuXianDaoSingleAttackIntent(35, 5));
        var m5 = new MoveState("LT_IRON_ARMOR_BREAK_MOVE", IronArmorBreakMove, new GuXianDaoSingleAttackIntent(25, 6));
        var m6 = new MoveState("LT_JUSTICE_SHIELD_MOVE", JusticeShieldMove, new GuXianDaoBuffIntent(7));
        var m7 = new MoveState("LT_HOPE_GUARD_MOVE", HopeGuardMove, new GuXianDaoDefendIntent(8));
        var m8 = new MoveState("LT_HIGH_BLOCK_COMBO_MOVE", HighBlockComboMove, new GuXianDaoBuffIntent(9), new GuXianDaoDefendIntent(9));
        var m9 = new MoveState("LT_SPIRIT_SORROW_MOVE", SpiritSorrowMove, new GuXianDaoSingleAttackIntent(36, 10));
        var m10 = new MoveState("LT_FALLEN_WORLD_MOVE", FallenWorldMove, new GuXianDaoBuffIntent(11));
        var m11 = new MoveState("LT_DEMISE_MOVE", DemiseMove, new GuXianDaoDebuffIntent(12));
        var m12 = new MoveState("LT_SILENCE_MOVE", SilenceMove, new GuXianDaoSingleAttackIntent(28, 13));
        var m13 = new MoveState("LT_WORLD_REQUIEM_MOVE", WorldRequiemMove, new GuXianDaoMultiAttackIntent(7, 4, 14));
        var m14 = new MoveState("LT_EVIL_DESCENT_MOVE", EvilDescentMove, new GuXianDaoDebuffIntent(15));
        var m15 = new MoveState("LT_EVIL_FLASH_MOVE", EvilFlashMove, new GuXianDaoSingleAttackIntent(47, 16));
        var m16 = new MoveState("LT_SOULSON_COMBO_MOVE", SoulsonComboMove, new GuXianDaoMultiAttackIntent(9, 4, 17), new GuZunzheSummonIntent("YOU_HUN"));

        m0.FollowUpState = m1;
        m1.FollowUpState = m2;
        m2.FollowUpState = m3;
        m3.FollowUpState = m4;
        m4.FollowUpState = m5;
        m5.FollowUpState = m6;
        m6.FollowUpState = m7;
        m7.FollowUpState = m8;
        m8.FollowUpState = m9;
        m9.FollowUpState = m10;
        m10.FollowUpState = m11;
        m11.FollowUpState = m12;
        m12.FollowUpState = m13;
        m13.FollowUpState = m14;
        m14.FollowUpState = m15;
        m15.FollowUpState = m16;
        m16.FollowUpState = m0;

        return new MonsterMoveStateMachine(
            new MonsterState[] { m0, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, m13, m14, m15, m16 }, m0);
    }

    /// <summary>X·天罡碎岩（碎岩一击）</summary>
    private async Task HeavenEarthRockMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(30);
    }

    /// <summary>流沙封魂阵（封魂重击）</summary>
    private async Task QuicksandMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(45); await DebuffPlayers<WeakPower>(targets, 1);
    }

    /// <summary>斗志激昂（斗志蓄力）</summary>
    private async Task FightingSpiritMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3);
    }

    /// <summary>撼地之力（撼地蓄力+护体）</summary>
    private async Task EarthShatterMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(2); await GuardSelf(20);
    }

    /// <summary>X·复仇先锋（复仇先锋）</summary>
    private async Task AvengerVanguardMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(35);
    }

    /// <summary>玄铁破甲击（破甲脆化）</summary>
    private async Task IronArmorBreakMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(25); await DebuffPlayers<FrailPower>(targets, 2);
        await BuffSelf<DexterityPower>(3);
        await BuffSelf<GuDefensePower>(3);
    }

    /// <summary>正义圣盾（圣盾反照）</summary>
    private async Task JusticeShieldMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<ThornsPower>(6); await GuardSelf(15);
        await BuffSelf<GuAccuracyPower>(3);
        await BuffSelf<GuDefensePower>(3);
        await BuffSelf<GuSpeedPower>(3);
        await BuffSelf<StrengthPower>(3);
    }

    /// <summary>希望守护（希望护体）</summary>
    private async Task HopeGuardMove(IReadOnlyList<Creature> targets)
    {
        await GuardSelf(30);
        await BuffSelf<GuFixedDamagePower>(3);
    }

    /// <summary>正义圣盾·连（圣盾连守）</summary>
    private async Task HighBlockComboMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<ThornsPower>(6); await GuardSelf(22);
    }

    /// <summary>灵之殇（灵殇重击）</summary>
    private async Task SpiritSorrowMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(36);
    }

    /// <summary>堕世（堕世双buff）</summary>
    private async Task FallenWorldMove(IReadOnlyList<Creature> targets)
    {
        await BuffSelf<StrengthPower>(3); await BuffSelf<RegenPower>(6);
    }

    /// <summary>消亡（消亡压制）</summary>
    private async Task DemiseMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<WeakPower>(targets, 2); await DebuffPlayers<FrailPower>(targets, 2);
    }

    /// <summary>寂灭（寂灭少抽）</summary>
    private async Task SilenceMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(28); await DebuffPlayers<NoDrawPower>(targets, 1);
    }

    /// <summary>灭世挽歌（挽歌四段）</summary>
    private async Task WorldRequiemMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(7, 4);
    }

    /// <summary>邪灵降世（邪灵易伤）</summary>
    private async Task EvilDescentMove(IReadOnlyList<Creature> targets)
    {
        await DebuffPlayers<VulnerablePower>(targets, 2);
    }

    /// <summary>邪灵魔闪光（魔闪重击）</summary>
    private async Task EvilFlashMove(IReadOnlyList<Creature> targets)
    {
        await HitOnce(47);
    }

    /// <summary>混沌连击（混沌连击）</summary>
    private async Task SoulsonComboMove(IReadOnlyList<Creature> targets)
    {
        await HitMulti(9, 4); await DebuffPlayers<WeakPower>(targets, 1);
    }
}
