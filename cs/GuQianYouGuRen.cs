// 「仙道杀招 前有古人」+ 助战古人单位 + 助战自动出牌驱动（2026-11-28 用户需求）。
//
// 需求（用户原话，两轮叠加）：
//   第一轮：「效果同这个模组的助战，助战打牌」——参考银狼模组「召唤角色助战 + 助战打出卡牌」。
//   第二轮（本轮，覆盖了外观口径）：「召唤助战，是召唤游玩角色，比如铁甲战士，静默猎手等，
//   在选角色界面加一个开关模组角色是否也可助战……召唤的古人血量上限和你当前游玩的角色血量上限一致。」
//   第三轮（本轮新增）：「所有仙道杀招共有机制：每打出3张牌后，将此卡牌回到手中」→ 见 GuXianDaoReturn.cs。
//
// ── 为什么用「外观转发壳」而不是银狼的影子 Player ──
// 银狼（reference\silverwolf\银狼模组-专项机制深读.md §B）造了一个影子 Player 当助战身体，代价是
// 反射私有 15 参构造 + 伪造 NetId + 互绑两个私有 backing field，而且 `Creature.IsPlayer => Player != null`
// （Creature.cs:167）会让助战被当成玩家，污染友方目标池 / LocalContext.IsMe / 历史归属 ——
// 银狼为此专门打了 NotLocalHand、NotNetworkPlayer 两个补丁。
// 我们保持 IsPlayer=false（宠物通道），只把**外观**转发过去，零补丁、零存档污染：
//   · 外观场景：MonsterModel.VisualsPath（:79，protected virtual）→ 直接拼角色同款路径。
//     本体怪物 BigDummy.cs:15 就是 `creature_visuals/defect` 这种跨角色借用，证明这条路官方就在用。
//     表达式与 CharacterModel 的 private VisualsPath（:118）逐字一致：
//     `SceneHelper.GetScenePath("creature_visuals/" + Id.Entry.ToLowerInvariant())`。
//   · 动画：MonsterModel.GenerateAnimator(MegaSprite)（:468 public virtual）
//     → 转发 CharacterModel.GenerateAnimator(MegaSprite, Creature)（:279 public virtual）。
//     角色状态名是 idle_loop / low_health_loop / relaxed_loop / die（:279-297），与怪物不同套，
//     自己手写会错，转发最稳；参数里的 Creature 用来算 IsLowHealth（≤25% 血换低血动画）。
//   · 皮肤：本体只在怪物分支调 NCreatureVisuals.SetUpSkin → model.SetupSkins()，
//     所以壳必须能覆盖 SetupSkins 并转发给"被扮演的那个怪"；角色分支本体压根不调它（角色无此方法），留空即可。
//   · 头顶名字：Creature.Name → Monster.Title（MonsterModel.cs:54 virtual）→ 我们覆盖 Title 转发
//     角色的 Title ⇒ 名字自动是"铁甲战士"，不需要任何 postfix。
//
// 血量（用户明确要求"上限 = 当前游玩角色上限"）：OnPlay 里先取 owner.Creature.MaxHp 喂进壳的
// Min/MaxInitialHp，再走官方 Wuppy.cs:132-140 的顺序 CreateCreature → SetMaxHp → SetCurrentHp → AddPet。
// ⚠ 绝对不要额外 CreatureCmd.Add：PlayerCmd.AddPet（PlayerCmd.cs:248-256）内部已经是
//   AddPetInternal + CreatureCmd.Add，提前 Add 必抛 "Creature is already in this combat"。
//
// 助战打的是**玩家自己牌堆里的真卡**（真动画、真 OnPlay、真结算），不是生成的假卡。
// 有意不做的（风险控制）：影子 Player、CardSelectorStack patch、Transpiler 改招式 IL。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 古人（助战单位）= 一个「会扮演别人」的空壳怪物。
/// 本身没有任何招式，行动就是替主人打牌；外观、名字、动画全部转发给本次扮演对象
/// （某个游玩角色，或勾选后怪物池里的某个怪）。
/// </summary>
public sealed class GuGurenPet : MonsterModel
{
    /// <summary>取不到主人血量时的保底，保证单位不会以 0 血创建（0 血会被当死亡立刻移除）。</summary>
    public const int FallbackHp = 15;

    // ---- 扮演对象（存档属性：读档后仍是同一张脸、同样的血量上限）----
    // ⚠ 必须公开属性 + setter 里 AssertMutable，本体才会把它写进存档（实证：GeneticAlgorithm.cs:22）。
    //    不能存 CharacterModel/MonsterModel 引用（模型不是可序列化对象，会炸存档），只存字符串 Id。

    /// <summary>"char" = 扮演游玩角色；"mon" = 扮演怪物池的怪。</summary>
    [SavedProperty]
    public string GuLookKind
    {
        get => _lookKind;
        set { AssertMutable(); _lookKind = value ?? ""; }
    }

    /// <summary>扮演对象的 ModelId.Entry（角色用 characters 的 entry，怪物用 monsters 的 entry）。</summary>
    [SavedProperty]
    public string GuLookEntry
    {
        get => _lookEntry;
        set { AssertMutable(); _lookEntry = value ?? ""; }
    }

    /// <summary>召唤那一刻主人（玩家单位）的生命上限，用于初值；实际血量在 OnPlay 里显式设定。</summary>
    [SavedProperty]
    public int GuHostMaxHp
    {
        get => _hostMaxHp;
        set { AssertMutable(); _hostMaxHp = value; }
    }

    private string _lookKind = "";
    private string _lookEntry = "";
    private int _hostMaxHp;

    public override int MinInitialHp => _hostMaxHp > 0 ? _hostMaxHp : FallbackHp;

    public override int MaxInitialHp => _hostMaxHp > 0 ? _hostMaxHp : FallbackHp;

    /// <summary>血量上限跟随主人：由驱动器每回合同步，这里只提供召唤当刻的初值。</summary>
    internal void SetLook(string kind, string entry, int hostMaxHp)
    {
        AssertMutable();
        _lookKind = kind;
        _lookEntry = entry;
        _hostMaxHp = hostMaxHp > 0 ? hostMaxHp : FallbackHp;
    }

    /// <summary>
    /// ★★2026-12-17 第198轮（用户：「召唤出来的角色或者怪物怎么是 NOPE 没有对应的形象」）：
    /// 本次拼出来的外观路径在磁盘上到底存不存在。
    /// <para/>
    /// 真根因（godot.log 行 110462~110697 实证）：赛尔号那批怪（风暴女神·斯蒂亚、六界神等）
    /// 的场景**不在磁盘上**，由 RitsuLib 运行时工厂补丁现造 ——
    /// <c>STS2RitsuLib...MonsterCreatureVisualsRuntimeFactoryPatch.Prefix</c>（Priority 800）、
    /// BaseLib <c>CustomCreateVisuals</c>（Priority 400）都是挂在 <c>MonsterModel.CreateVisuals</c>
    /// 上写 <c>__result</c> 的。我方按 entry 硬拼 <c>creature_visuals/&lt;entry&gt;.tscn</c>
    /// 必然打不开 ⇒ 本体 catch 后落 <c>fallback.tscn</c>（日志 <c>节点='Fallback'</c>）⇒ 玩家看到 NOPE。
    /// <para/>
    /// ⇒ 路径不存在时不再交给本体去炸（它会连带刷 ERROR + Sentry 上报），而是置本标志，
    ///   由 <c>GuGurenVisualsPatch</c> 改走「让被扮演的那个模型自己去 CreateVisuals()」——
    ///   那次调用才会经过 RitsuLib/BaseLib 的工厂补丁，拿得到真立绘。
    /// 本标志在同一次 <c>CreateVisuals()</c> 内先于 Postfix 被赋值（getter 先执行），不依赖节点名。
    /// </summary>
    internal bool GuVisualsPathMissing { get; private set; }

    /// <summary>扮演对象的模型自身（角色优先），取不到返回 null。供视觉补丁与尊者分发共用。</summary>
    internal MonsterModel? LookMonsterPublic() => LookMonster();

    /// <summary>
    /// ★★2026-12-17 第198轮（用户：「召唤出来的尊者怪物为什么没有尊者的所有 BUFF 和九转修为」）：
    /// 本次扮演的是不是十大尊者之一。
    /// <para/>
    /// 真根因：尊者 BUFF 的全部判据都只认<strong>类型</strong>——
    /// <c>GuZunzheGuard.IsZunzhe(c) =&gt; c.Monster is GuZunzheMonsterBase</c>（GuZunzheEternalGuard.cs:69）、
    /// <c>GuMonsterRank.IsZunzhe</c>（GuEconomyPatch.cs:549）同款。
    /// 而召唤体的 Monster 永远是 <c>GuGurenPet</c> 壳（GuGurenSummon.cs:50 只换字符串 <c>GuLookEntry</c>，
    /// 不换类型）⇒ 九转（<c>GuMonsterDaoHen.ZunzheTurn</c>）、尊者道痕区间（<c>RollZunzhe</c> 500000~999999999）、
    /// 登场被动全部不生效。日志实证走的是普通怪分支：
    /// <c>[蛊界修为] 怪物 GU_GUREN_PET → 1 转（玩家 1 转）</c>、<c>[蛊界怪物] GU_GUREN_PET 修为 1 转 / 道痕 100</c>。
    /// <para/>
    /// 故尊者口径必须按「扮演对象」算，而不是按壳类型算。这里只暴露事实，放行范围见 <see cref="GuGurenRules"/>。
    /// </summary>
    internal bool LookIsZunzhe
    {
        get
        {
            try { return LookMonster() is GuZunzheMonsterBase gq && gq.IsZunzhe; }
            catch { return false; }
        }
    }

    internal CharacterModel? LookCharacterPublic() => LookCharacter();

    /// <summary>扮演的那个游玩角色（找不到返回 null）。</summary>
    private CharacterModel? LookCharacter()
    {
        if (_lookKind != "char" || string.IsNullOrEmpty(_lookEntry)) return null;
        try
        {
            foreach (CharacterModel c in ModelDb.All.OfType<CharacterModel>())
                if (string.Equals(c.Id.Entry, _lookEntry, StringComparison.OrdinalIgnoreCase)) return c;
        }
        catch (Exception e) { GD.PrintErr("[古人] 查找扮演角色失败: " + e.Message); }
        return null;
    }

    /// <summary>扮演的那个怪物（找不到、或指回我们自己时返回 null —— 防自引用无限递归）。</summary>
    private MonsterModel? LookMonster()
    {
        if (_lookKind != "mon" || string.IsNullOrEmpty(_lookEntry)) return null;
        try
        {
            foreach (MonsterModel m in ModelDb.Monsters)
            {
                if (m is GuGurenPet) continue;                       // ★ 别扮演自己，否则动画无限递归
                if (ReferenceEquals(m, this)) continue;
                if (string.Equals(m.Id.Entry, _lookEntry, StringComparison.OrdinalIgnoreCase)) return m;
            }
        }
        catch (Exception e) { GD.PrintErr("[古人] 查找扮演怪物失败: " + e.Message); }
        return null;
    }

    /// <summary>
    /// 头顶名字 = 扮演对象的名字。本体取怪物名走 <c>Monster.Title</c>（MonsterModel.cs:54 virtual），
    /// 覆盖这里就够，不需要给 Creature.Name 打补丁。扮演对象被卸载时回退"古人"。
    /// </summary>
    public override LocString Title
    {
        get
        {
            CharacterModel? c = LookCharacter();
            if (c is not null) return c.Title;
            MonsterModel? m = LookMonster();
            if (m is not null) return m.Title;
            return base.Title;
        }
    }

    /// <summary>
    /// 外观场景 = 扮演对象的同款场景。角色没有公开的 VisualsPath（CharacterModel.cs:118 是 private），
    /// 但它的表达式就是 <c>creature_visuals/&lt;entry 小写&gt;</c>，与怪物默认实现同形式，照拼即可。
    /// </summary>
    protected override string VisualsPath
    {
        get
        {
            GuVisualsPathMissing = false;                 // 每次取路径先复位，避免上一场的状态残留
            string entry = _lookEntry;
            if (!string.IsNullOrEmpty(entry) && (_lookKind == "char" || _lookKind == "mon"))
            {
                string p = SceneHelper.GetScenePath("creature_visuals/" + entry.ToLowerInvariant());
                // ★第198轮：只有**真的存在**才返回。不存在就置标志走补丁，
                //   否则本体 CreateVisuals 必然抛 NullReferenceException（错误场景 = NOPE）。
                if (Godot.ResourceLoader.Exists(p)) return p;
                GuVisualsPathMissing = true;
            }
            return SafeFallbackVisualsPath();
        }
    }

    /// <summary>
    /// ★2026-12-19 R512（godot.log 末尾实证）：兜底路径**不能再返回 base.VisualsPath**。
    /// base 会按类名推出 <c>creature_visuals/gu_guren_pet.tscn</c>，而该文件**不存在**，
    /// 本体 CreateVisuals 直接抛 NRE（<c>Exception ... Falling back to error scene</c>），
    /// 表现为召唤出来只有一张 ERROR 图、且连带把整场召唤链拖进异常分支。
    /// ⇒ 退回本体一定有、且尺寸适中的 Osty 骨架；真正的立绘仍由 GuGurenVisualsPatch 的 Postfix 换掉。
    /// </summary>
    private string SafeFallbackVisualsPath()
    {
        foreach (string cand in new[] { "creature_visuals/osty", "creature_visuals/wuppy" })
        {
            try
            {
                string p = SceneHelper.GetScenePath(cand);
                if (Godot.ResourceLoader.Exists(p)) return p;
            }
            catch { }
        }
        return base.VisualsPath;
    }

    /// <summary>角色和怪的血条缩放不同，扮演大怪时血条别糊住。</summary>
    public override float HpBarSizeReduction
    {
        get
        {
            MonsterModel? m = LookMonster();
            try { if (m is not null) return m.HpBarSizeReduction; } catch { }
            return 0f;
        }
    }

    /// <summary>
    /// 皮肤：本体只在怪物分支调这条（NCreatureVisuals.SetUpSkin → model.SetupSkins），
    /// 扮演怪物时必须把皮肤设置转给那个怪，否则它的换皮/多形态外观会不对。
    /// 扮演角色时本体不会调到这里（角色没有 SetupSkins），留空即角色默认外观。
    /// </summary>
    public override void SetupSkins(MegaSprite spine, MegaSkeleton skeleton)
    {
        MonsterModel? m = LookMonster();
        if (m is not null)
        {
            try { m.SetupSkins(spine, skeleton); return; }
            catch (Exception e) { GD.PrintErr("[古人] 转发皮肤设置失败: " + e.Message); }
        }
        base.SetupSkins(spine, skeleton);
    }

    /// <summary>
    /// 动画：转发给扮演对象，因为角色与怪物是两套状态名。
    /// 角色是 idle_loop / low_health_loop / relaxed_loop / die（CharacterModel.cs:279-297），
    /// 怪物是 idle_loop / cast / attack / hurt / die（MonsterModel.cs:468-480）。
    /// 自己手写角色动画会漏掉低血分支，转发最稳。
    /// </summary>
    public override CreatureAnimator GenerateAnimator(MegaSprite controller)
    {
        try
        {
            CharacterModel? c = LookCharacter();
            if (c is not null)
            {
                Creature self = Creature;      // MonsterModel.cs:201，mutable 实例上必然已挂好
                return c.GenerateAnimator(controller, self);
            }
            MonsterModel? m = LookMonster();
            if (m is not null) return m.GenerateAnimator(controller);
        }
        catch (Exception e)
        {
            GD.PrintErr("[古人] 转发动画失败，改用空转: " + e.Message);
        }
        return FallbackAnimator(controller);
    }

    /// <summary>扮演对象已不可用（模组被卸载等）时的兜底动画，绝不让单位创建崩掉。</summary>
    private static CreatureAnimator FallbackAnimator(MegaSprite controller)
    {
        var idle = new AnimState("idle_loop", isLooping: true);
        var die = new AnimState("die");
        die.NextState = idle;
        var anim = new CreatureAnimator(idle, controller);
        anim.AddAnyState("Idle", idle);
        anim.AddAnyState("Dead", die);
        return anim;
    }

    /// <summary>
    /// 古人的招式状态机。
    /// 第 201 轮（用户：「召唤出来的怪物也要执行怪物的意图啊，也可以替玩家格挡伤害」）：
    /// 本体怪物招式抽取只遍历 <c>state.Enemies</c>（CombatManager.cs:767-773），宠物在
    /// <c>PlayerCombatState.Pets</c> 里**永远不会被 RollMove / PerformMove**
    /// ⇒ 意图与执行只能由我方 <c>GuGurenGuard</c> 在玩家回合开始自己驱动。
    /// 这里给一个「格挡」永久态：即便哪天引擎真来 RollMove，头顶也有合法意图、States 里也查得到后续态。
    /// </summary>
    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        MoveState guard = GuGurenGuard.MakeGuardMove();
        return new MonsterMoveStateMachine(new MonsterState[] { guard }, guard);
    }
}

/// <summary>
/// 「仙道杀招 前有古人」（无色·法术）。
/// 召唤一位古人助战：外观随机取一位游玩角色（勾选后可扩大到模组角色 / 怪物池怪物），
/// 生命上限 = 玩家当前角色的生命上限；此后每个玩家回合开始，古人自动替玩家打出手牌（不耗真元）。
/// 升级：费用 2 → 1。
/// 仙道杀招共有回手：本卡离场后玩家每再打出 3 张别的牌，本卡回到手牌顶端（见 GuXianDaoReturn.cs）。
/// </summary>
public sealed class GuQianYouGuRen : CardModel
{
    // ⚠ 本体 CardModel 没有"构造后改费用"这条路，费用必须通过 EnergyVar 声明
    //（本体 Adrenaline 等卡用 DynamicVars.Energy.UpgradeValueBy 升级费用，是唯一可行写法）。
    public GuQianYouGuRen() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self) { }

    private int _returnCount;
    private bool _returningToHand;

    /// <summary>回手计数器。⚠ 公开属性 + setter 里 AssertMutable，本体才会写进存档。</summary>
    [SavedProperty]
    public int GuReturnCount
    {
        get => _returnCount;
        set { AssertMutable(); _returnCount = value; }
    }

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new EnergyVar(2)
    };

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        // 召唤链只有一份实现（GuGurenSummon），抽奖的「召唤」档走同一条，避免副本漂移。
        await GuGurenSummon.SpawnAsync(base.Owner);
    }

    public override async Task AfterCardPlayedLate(PlayerChoiceContext ctx, CardPlay play)
    {
        if (_returningToHand) return;
        int counter = _returnCount;
        if (!GuXianDaoReturn.Tick(this, play, ref counter))
        {
            if (counter != _returnCount) GuReturnCount = counter;
            return;
        }
        GuReturnCount = counter;
        _returningToHand = true;
        try { await GuXianDaoReturn.ReturnAsync(this); }
        finally { _returningToHand = false; }
    }

    protected override void OnUpgrade() => base.DynamicVars.Energy.UpgradeValueBy(-1m);
}

// ⚠ 第 9 轮删除：原 GuGurenDrivePower（挂在古人身上、玩家回合开始自动替玩家打手牌）已整体移除。
// 用户判定该机制与银狼模组不符。新机制在 GuGurenCompanion.cs：影子玩家持有自己的牌库，
// 点击古人身体才替它打一张，打的是助战自己牌库里的牌，不是玩家手牌。
