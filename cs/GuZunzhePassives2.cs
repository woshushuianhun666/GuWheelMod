// 十尊者「登场被动」实装 · 第二批（第 31 轮，用户需求：「全部都要补上」）。
//
// 【本文件覆盖】红莲 / 元莲 / 盗天 / 巨阳 / 幽魂 / 乐土 六家的 15 个 Power，
//   外加登场分发入口 GuZunzhePassiveLoader —— 十位尊者在 AfterAddedToRoom 里
//   按自己那张源怪的被动清单，把对应 Power 全部挂上。
//
// 【只借思路，代码全部自研】参考赛尔号 seer v5.2.0（工坊 3748337761），未取得授权，
//   不复制其代码。每条按反编译结果里的**行为**重写：数值口径与触发时机对齐；
//   凡因依赖赛尔号独有状态/卡牌体系而无法逐字对应的，就地注明「等价替代」。
//
// 【★必须遵守的三条工程约束】（同 GuZunzhePassives.cs）
//   1. 不覆写 Description —— 本体 LocString 缺键会抛异常，让基类走默认显示。
//   2. 不往 SavedProperties 写自定义键；状态一律走 InitInternalData()（只活在本次战斗）。
//   3. 所有钩子签名严格照 AbstractModel.cs / PowerModel.cs 的 virtual 声明。
//
// 【与工程里 GuSeerPowers.g.cs 的关系】那份是「赛尔号 BUFF 道痕化」的通用占位表，
//   同名类（如 GuSeerReverseSoulPetefidePower）只有 Marker 记账、没有真实机制。
//   本文件用的是 Gu* 前缀的另一套类，专供十尊者登场挂载，两者互不冲突。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

// ═══════════════════════════════════════════════════════════════════
//  红莲魔尊 ← 逆魂·佩忒菲 SeerReverseSoulPetefide + 鬼面阎罗 SeerGhostFaceYama
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 逆魂·佩忒菲（对应 SeerReverseSoulPetefidePower，DebuffTurns=9）。
/// 原版两件事：
///   ① 每回合按序给每个敌人轮换挂「疲劳 / 恐惧 / 石化」各 DebuffTurns 层；
///   ② ShouldClearBlock：**只清别人的格挡，自己的格挡保留**（越打越硬）。
/// 等价替代：疲劳/恐惧/石化三种赛尔号专属状态本模组没有，
///   改挂本体的 Weak（虚弱，攻击伤害 ×0.75）/ Frail（脆弱，格挡 ×0.75）/ Slow（迟缓）。
/// </summary>
public sealed class GuReverseSoulPetefidePower : PowerModel
{
    internal const decimal DebuffTurns = 9m;

    private int _rotation;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("DebuffTurns", DebuffTurns),
    };

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null || side != Owner.Side) return;

        List<Creature> foes = GuPassiveUtil.FoesOf(Owner);
        if (foes.Count == 0) return;

        var ctx = GuPassiveUtil.Ctx;
        foreach (Creature enemy in foes)
        {
            switch (_rotation % 3)
            {
                case 0:
                    await PowerCmd.Apply<WeakPower>(ctx, enemy, DebuffTurns, Owner, null, false);
                    break;
                case 1:
                    await PowerCmd.Apply<FrailPower>(ctx, enemy, DebuffTurns, Owner, null, false);
                    break;
                default:
                    await PowerCmd.Apply<SlowPower>(ctx, enemy, DebuffTurns, Owner, null, false);
                    break;
            }
        }
        _rotation++;
    }

    /// <summary>原版：只有「不是自己」的格挡才会被回合清理掉 —— 自己留甲。</summary>
    public override bool ShouldClearBlock(Creature creature) => creature != Owner;
}

/// <summary>
/// 鬼面阎罗（对应 SeerGhostFaceYamaPower，BoostPerLevel=20）。
/// 原版：ModifyDamageMultiplicative 判 dealer==Owner，按 Owner 身上四维层数之和 × BoostPerLevel% 增伤。
/// 即「四维叠得越高，出手越疼」。
/// </summary>
public sealed class GuGhostFaceYamaPower : PowerModel
{
    internal const decimal BoostPerLevel = 20m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("BoostPerLevel", BoostPerLevel),
    };

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is null || dealer != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        int levels = GuPassiveUtil.AttributeLevels(Owner);
        if (levels <= 0) return 1m;

        return 1m + levels * BoostPerLevel / 100m;
    }
}

// ═══════════════════════════════════════════════════════════════════
//  元莲仙尊 ← 玉灵·可莉雅 SeerYulingKeliya + 阿克希亚 SeerAxe + 伽马星魂 SeerGammaStarSoul
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 玉灵·可莉雅（对应 SeerYulingKeliyaPower，387 行，八钩子）。
/// 原版三件事：
///   ① BeforeDamageReceived：把本次伤害与 100 取小作为「复活概率」，掷一次 runRng.Niche 决定 _willRevive；
///   ② 防死链：ShouldDie 返 !_willRevive；ShouldStopCombatFromEnding 返 IsReviving；
///      ModifyDamageMultiplicative 在复活中返 0；TryModifyPowerAmountReceived 在复活中清零；
///      ShouldAllowHitting 在复活中返 false；
///   ③ 每回合给自己人挂 SeerPermanentDamageBoostPower(800)。
/// 等价替代：
///   - 复活概率照抄（1~100%，掷骰用 Player.RunState.Rng.Niche），但一击致死时基本必活 ——
///     这是原版设计意图（33 血小怪硬抗），保留。
///   - PermanentDamageBoost 800 层在本模组等于「无敌」，改为按 40 层永久增伤挂给友方，
///     与本工程 GuMountainGodPower 的 40 层永久减伤口径对称。
/// </summary>
public sealed class GuYulingKeliyaPower : PowerModel
{
    internal const decimal PermanentBoost = 40m;

    private sealed class Data
    {
        public bool WillRevive;
        public bool IsReviving;
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    public override Task BeforeDamageReceived(PlayerChoiceContext choiceContext, Creature target, decimal amount,
        ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner) return Task.CompletedTask;

        Data d = D;
        d.WillRevive = false;
        if (amount <= 0m) return Task.CompletedTask;

        decimal chance = Math.Clamp(amount, 0m, 100m);
        try
        {
            var rng = Owner.Player?.RunState?.Rng?.Niche;
            if (rng is null) return Task.CompletedTask;
            d.WillRevive = rng.NextFloat(1f) * 100f <= (float)chance;
        }
        catch
        {
            d.WillRevive = false;
        }
        return Task.CompletedTask;
    }

    /// <summary>复活瞬间：补一半血，并把状态位复位（原版复活后同样清 _willRevive）。</summary>
    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (Owner is null || creature != Owner) return;

        Data d = D;
        d.IsReviving = true;
        await CreatureCmd.SetCurrentHp(Owner, Math.Max(1m, Math.Floor(Owner.MaxHp * 0.5m)));
        await GuReviveCleanse.CleanseOnReviveAsync(Owner, this);   // 复活即清负面
        d.IsReviving = false;
        d.WillRevive = false;
        GD.Print("[蛊界尊者] 玉灵·可莉雅：复活");
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is null || target != Owner) return 1m;
        return D.IsReviving ? 0m : 1m;
    }

    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target, decimal amount,
        Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (Owner is null || target != Owner || !D.IsReviving) return false;
        modifiedAmount = 0m;
        return true;
    }

    public override bool ShouldAllowHitting(Creature creature)
    {
        if (Owner is null) return true;
        if (creature != Owner) return true;
        return !D.IsReviving;
    }

    public override bool ShouldDie(Creature creature)
    {
        if (Owner is null || creature != Owner) return true;
        // ★战斗收尾放行（灾厄/消亡 force=false 的 Kill 否则杀不动 → 本体重试 10 次抛异常卡死）
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;
        return !D.WillRevive;
    }

    public override bool ShouldStopCombatFromEnding() => D.IsReviving;

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    public override bool ShouldOwnerDeathTriggerFatal() => false;

    /// <summary>每回合给全体友方（含自己）挂永久增伤，越打越疼。</summary>
    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null || side != Owner.Side) return;

        var ctx = GuPassiveUtil.Ctx;
        foreach (Creature ally in GuPassiveUtil.AlliesOf(Owner))
        {
            if (ally is null || !ally.IsAlive) continue;
            await PowerCmd.Apply<GuDamageBoostPower>(ctx, ally, PermanentBoost, Owner, null, false);
        }
    }
}

/// <summary>
/// 阿克希亚冰甲（对应 SeerIceArmorPower，152 行，两钩子）。
/// 原版：AfterDamageReceived 判 target==Owner → 首次受击挂冰甲状态（IceArmorTriggered 只触发一次），
///   并把「极寒点」一次性效果也跟着触发（ExtremeIcePointTriggered 只触发一次）。
/// 等价替代：冰甲 = 立即获得 1 层 Intangible（下次受伤减为 0）+ 1 层 Buffer（抵挡一次负面），
///   各只触发一次 —— 相当于这场战斗前两下免伤。
/// </summary>
public sealed class GuIceArmorPower : PowerModel
{
    private sealed class Data
    {
        public bool IceArmorTriggered;
        public bool ExtremeIcePointTriggered;
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner) return;

        Data d = D;
        var ctx = GuPassiveUtil.Ctx;

        if (!d.IceArmorTriggered)
        {
            d.IceArmorTriggered = true;
            await PowerCmd.Apply<IntangiblePower>(ctx, Owner, 1m, Owner, null, true);
            GD.Print("[蛊界尊者] 冰甲：首次受击触发");
            return;
        }

        if (!d.ExtremeIcePointTriggered)
        {
            d.ExtremeIcePointTriggered = true;
            await PowerCmd.Apply<BufferPower>(ctx, Owner, 1m, Owner, null, true);
            GD.Print("[蛊界尊者] 极寒点：二次受击触发");
        }
    }
}

/// <summary>
/// 伽马星魂（对应 SeerGammaStarSoulPower，189 行）。
/// 原版：ModifyDamageMultiplicative 判 target==Owner 且来袭是敌方 powered 攻击 →
///   若攻击方**本次攻击判定为暴击**，则把 amount 记进 _pendingReflect 并把本次伤害归 0；
///   伤害全部结束后 AfterDamageReceived 把 _pendingReflect 反弹给攻击方。
/// 即「你敢暴击我，我就免伤并原样弹回去」。
/// </summary>
public sealed class GuGammaStarSoulPower : PowerModel
{
    private decimal _pendingReflect;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    private static bool IsAttackCritical(Creature? dealer)
    {
        if (dealer is null) return false;
        GuCriticalStrikePower? crit = dealer.GetPower<GuCriticalStrikePower>();
        return crit is not null && crit.IsCurrentlyCritical();
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is null || target != Owner) return 1m;
        if (dealer is null || dealer == Owner || dealer.Side == Owner.Side) return 1m;
        if (!props.IsPoweredAttack()) return 1m;
        if (!IsAttackCritical(dealer)) return 1m;

        _pendingReflect = amount;
        return 0m;
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null) return;
        if (_pendingReflect <= 0m) return;

        decimal refund = _pendingReflect;
        _pendingReflect = 0m;

        if (dealer is null || dealer.IsDead) return;
        await CreatureCmd.Damage(GuPassiveUtil.Ctx, dealer, refund, ValueProp.Unpowered, Owner, null, null);
        GD.Print("[蛊界尊者] 伽马星魂：暴击反弹 " + refund);
    }
}

// ═══════════════════════════════════════════════════════════════════
//  盗天魔尊 ← 莫塔里安 SeerMotalian + 马尔修斯 SeerMaerxiusi + 幽蚀豹主 SeerGhostErosionLeopardLord
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 万劫重枷（对应赛尔号 <c>SeerMotalianJudgementPower</c>）。
/// <para>
/// 原版该 Power 文件本身只有 26 行、无玩法钩子，玩法在 <c>SeerMotalianMonster</c> 的回合逻辑里。
/// 本工程把这条特性集中到本 Power 上实现，口径依据 ttyl11.github.io 莫塔里安页：
/// **自身回合开始时 —— 若场上没有罪人则召唤 1 名罪人；若已有罪人，则对「除自身外的全体生物」
/// 执行一次审判（罪印 +1 级）**。
/// </para>
/// <para>
/// 降级不在本类：玩家一整轮一张牌都不打时罪印 −1 级，由
/// <c>GuSeerSinPower.AfterSideTurnEnd</c> 自行处理。
/// </para>
/// <para>
/// ⚠「罪人」用哪个怪物类属设计取舍：本工程暂无赛尔号那套「前三层单体精英按幕缩放」的罪人池，
/// 暂借 <c>GuKuangManZunMonster</c> 以 45% 生命登场（与 <c>WangIronPactMove</c> 万铁盟约同口径）。
/// </para>
/// </summary>
public sealed class GuMotalianJudgementPower : PowerModel
{
    /// <summary>罪人登场生命百分比（沿用万铁盟约的 45%）。</summary>
    internal const int SinnerHpPercent = 45;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        await base.AfterSideTurnStart(side, participants, combatState);

        if (Owner is null || !Owner.IsAlive) return;
        if (side != Owner.Side) return;          // 只在自己的回合开始时结算
        if (Owner.Monster is null) return;

        try
        {
            if (!GuZunzheSummon.AlreadySummoned<GuKuangManZunMonster>(Owner.Monster))
            {
                // 场上没有罪人 → 召唤一名
                await GuZunzheSummon.SpawnAsync<GuKuangManZunMonster>(Owner.Monster, SinnerHpPercent);
            }
            else
            {
                // 已有罪人 → 对除自身外的全体生物审判一次
                await GuSeerSinTier.JudgeAllExceptSelfAsync(Owner, Owner);
            }
        }
        catch { /* 回合钩子内不抛，避免中断整场结算 */ }
    }
}

/// <summary>
/// 马尔修斯三形态（对应 SeerMaerxiusiPower，1220 行，九钩子，全场最重）。
/// 原版五变量：FortressReduction=50 / FortressBlock=100 / SpeedAttributeGain=8 /
///   DestructionBoost=80 / DestructionAttackBonus=50。
/// 三形态行为：
///   - 坚壁 Fortress：敌方回合开始给自己 GainBlock(FortressBlock=100)；
///     切换进坚壁时挂 SeerPermanentDamageReductionPower(50)。
///   - 速度 Speed：自己攻击时挂 SeerFirstStrikePower(2)；切换进速度时四维各 +8。
///   - 毁灭 Destruction：自己 powered 攻击时给目标 Strength/SeerSpeed/SeerDefense/SeerAccuracy 各 -2；
///     切换进毁灭时挂 SeerPermanentDamageBoostPower(80)；形态增伤 +DestructionAttackBonus=50%。
///   死亡且未复活过 → 随机切形态复活到 40% 血（SeerReviveGuard 在胜利房不触发）。
/// 等价替代：
///   - PermanentDamageReduction(80)/PermanentDamageBoost(80) 在本模组等于无敌，
///     统一压到 20 层（与「每形态都拿一点永久 buff」的意图对齐，不破坏可通关性）。
///   - 胜利房判据本体没有 SeerReviveGuard，改为「复活一次」上限即可。
///   - 形态切换掷骰用 RunState.Rng.Niche。
/// </summary>
public sealed class GuMaerxiusiPower : PowerModel
{
    internal enum Form
    {
        Fortress = 0,
        Speed = 1,
        Destruction = 2,
    }

    internal const decimal FortressBlock = 100m;
    internal const decimal SpeedAttributeGain = 8m;
    internal const decimal DestructionAttackBonus = 50m;
    internal const decimal PermanentShift = 20m;

    private sealed class Data
    {
        public Form CurrentForm = Form.Fortress;
        public bool HasRevived;
        public bool IsReviving;
        public decimal SpeedFirstStrikeThisTurn;
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override int DisplayAmount => (int)D.CurrentForm + 1;

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    // ---------- 形态增益 ----------

    /// <summary>敌方回合开始：坚壁形态下自己 GgainBlock(100)。</summary>
    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null || Owner.IsDead) return;
        if (side == Owner.Side) return;
        if (D.CurrentForm != Form.Fortress) return;

        await CreatureCmd.GainBlock(Owner, FortressBlock, (ValueProp)0, null, false);
    }

    /// <summary>速度形态：自己出手前挂 2 层先手（本模组 GuFirstStrikeCostPower 的正层＝加费）。</summary>
    public override async Task BeforeAttack(AttackCommand command)
    {
        if (Owner is null || Owner.IsDead) return;
        if (command.Attacker != Owner) return;
        if (D.CurrentForm != Form.Speed) return;

        await PowerCmd.Apply<GuFirstStrikeCostPower>(GuPassiveUtil.Ctx, Owner, 2m, Owner, null, false);
    }

    /// <summary>毁灭形态：自己 powered 攻击命中后，给目标四维各 -2。</summary>
    public override async Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature dealer,
        DamageResult result, ValueProp props, Creature target, CardModel? cardSource)
    {
        if (Owner is null || Owner.IsDead || dealer != Owner) return;
        if (!props.IsPoweredAttack()) return;
        if (target is null || !target.IsAlive || target.Side == Owner.Side) return;
        if (D.CurrentForm != Form.Destruction) return;

        var ctx = GuPassiveUtil.Ctx;
        await PowerCmd.Apply<StrengthPower>(ctx, target, -2m, Owner, null, false);
        await PowerCmd.Apply<GuSpeedPower>(ctx, target, -2m, Owner, null, false);
        await PowerCmd.Apply<GuDefensePower>(ctx, target, -2m, Owner, null, false);
        await PowerCmd.Apply<GuAccuracyPower>(ctx, target, -2m, Owner, null, false);
    }

    /// <summary>毁灭形态增伤：自己 powered 攻击 +50%。</summary>
    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is null) return 1m;
        if (target == Owner && D.IsReviving) return 0m;
        if (D.CurrentForm != Form.Destruction) return 1m;
        if (dealer != Owner || !props.IsPoweredAttack()) return 1m;
        return 1m + DestructionAttackBonus / 100m;
    }

    // ---------- 复活链 ----------

    public override decimal ModifyHpLostAfterOsty(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming timing)
    {
        if (Owner is null || target != Owner) return amount;
        return D.IsReviving ? 0m : amount;
    }

    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target, decimal amount,
        Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (Owner is null || target != Owner || !D.IsReviving) return false;
        modifiedAmount = 0m;
        return true;
    }

    public override bool ShouldAllowHitting(Creature creature)
    {
        if (Owner is null || creature != Owner) return true;
        return !D.IsReviving;
    }

    public override bool ShouldDie(Creature creature)
    {
        if (Owner is null || creature != Owner) return true;
        // ★战斗收尾放行（灾厄/消亡 force=false 的 Kill 否则杀不动 → 本体重试 10 次抛异常卡死）
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;
        if (D.HasRevived) return true;
        return false;
    }

    public override bool ShouldStopCombatFromEnding() => D.IsReviving;

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    public override bool ShouldOwnerDeathTriggerFatal() => false;

    /// <summary>复活：随机切一个新形态，回到 40% 血，并把该形态的永久增益补上。</summary>
    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (Owner is null || creature != Owner) return;

        Data d = D;
        d.IsReviving = true;
        d.HasRevived = true;

        Form next = d.CurrentForm;
        try
        {
            var rng = Owner.Player?.RunState?.Rng?.Niche
                      ?? Owner.CombatState?.RunState?.Rng?.Niche;
            if (rng is not null)
            {
                var forms = new[] { Form.Fortress, Form.Speed, Form.Destruction };
                Form picked = forms[rng.NextInt(forms.Length)];
                if (picked != d.CurrentForm) next = picked;
            }
        }
        catch
        {
            next = d.CurrentForm == Form.Fortress ? Form.Speed : Form.Fortress;
        }

        d.CurrentForm = next;
        await CreatureCmd.SetCurrentHp(Owner, Math.Max(1m, Math.Floor(Owner.MaxHp * 0.4m)));
        await ApplyFormGift(next);
        // 清负面放在形态增益补发之后：形态增益是正面增益，本就不会被清，
        // 但放后面可确保"复活带来的新增益"绝不会被本次净化波及。
        await GuReviveCleanse.CleanseOnReviveAsync(Owner, this);
        d.IsReviving = false;

        GD.Print("[蛊界尊者] 马尔修斯：复活并切换形态 " + next);
    }

    /// <summary>切换形态时的永久增益（本模组压到 20 层，见类注释）。</summary>
    private async Task ApplyFormGift(Form form)
    {
        if (Owner is null) return;
        var ctx = GuPassiveUtil.Ctx;
        switch (form)
        {
            case Form.Fortress:
                await PowerCmd.Apply<GuFlatReducePower>(ctx, Owner, PermanentShift, Owner, null, false);
                break;
            case Form.Speed:
                await PowerCmd.Apply<StrengthPower>(ctx, Owner, SpeedAttributeGain, Owner, null, false);
                await PowerCmd.Apply<GuDefensePower>(ctx, Owner, SpeedAttributeGain, Owner, null, false);
                await PowerCmd.Apply<GuAccuracyPower>(ctx, Owner, SpeedAttributeGain, Owner, null, false);
                await PowerCmd.Apply<GuSpeedPower>(ctx, Owner, SpeedAttributeGain, Owner, null, false);
                break;
            default:
                await PowerCmd.Apply<GuDamageBoostPower>(ctx, Owner, PermanentShift, Owner, null, false);
                break;
        }
    }
}

/// <summary>
/// 幽蚀豹主（对应 SeerGhostErosionLeopardLordPower，159 行，DoubleChance=0）。
/// 原版：BeforeAttack 时按 DoubleChance% 掷骰决定 _willDouble；
///   ModifyDamageMultiplicative 若 _willDouble 且 powered 攻击 → 倍率 ×2（本次攻击打两倍）。
///   配套一个计数：统计敌方弃牌堆 + 抽牌堆的总牌数（用于别处展示，不改伤害）。
/// 原版 DoubleChance 默认 0 ⇒ 机制存在但默认不触发。为让被动有实感，
///   这里按「敌方牌堆越薄越容易翻倍」换算：chance = clamp(20 - 敌方牌堆/10, 0, 20)。
///   ⚠ 这是本模组的等价替代，不是原版数值。
/// </summary>
public sealed class GuGhostErosionLeopardLordPower : PowerModel
{
    private sealed class Data
    {
        public bool WillDouble;
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    /// <summary>敌方两家牌堆（抽牌堆 + 弃牌堆）总牌数。</summary>
    private int EnemyPileCount()
    {
        if (Owner?.CombatState is null) return 0;
        int n = 0;
        try
        {
            foreach (Creature foe in Owner.CombatState.GetOpponentsOf(Owner).ToList())
            {
                Player? p = foe?.Player;
                if (p is null) continue;
                n += p.PlayerCombatState?.DrawPile?.Cards?.Count ?? 0;
                n += p.PlayerCombatState?.DiscardPile?.Cards?.Count ?? 0;
            }
        }
        catch
        {
            return n;
        }
        return n;
    }

    public override Task BeforeAttack(AttackCommand command)
    {
        Data d = D;
        d.WillDouble = false;

        if (Owner is null || command.Attacker != Owner) return Task.CompletedTask;
        if (!command.DamageProps.IsPoweredAttack()) return Task.CompletedTask;

        decimal chance = Math.Clamp(20m - EnemyPileCount() / 10m, 0m, 20m);
        if (chance <= 0m) return Task.CompletedTask;

        try
        {
            var rng = Owner.CombatState?.RunState?.Rng?.CombatTargets;
            if (rng is null) return Task.CompletedTask;
            d.WillDouble = rng.NextFloat(1f) * 100f <= (float)chance;
        }
        catch
        {
            d.WillDouble = false;
        }
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is null || dealer != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;
        return D.WillDouble ? 2m : 1m;
    }
}

// ═══════════════════════════════════════════════════════════════════
//  巨阳仙尊 ← 冥狱龙兽 SeerHellDragonBeast + 圣战·瑞尔斯 SeerHolyWarRuiersi
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 冥狱龙兽（对应 SeerHellDragonBeastPower，61 行，无玩法钩子）：
/// 只有 CardsPerSkill=15 / ExtraSkillCount=0 两个变量，纯标记。
/// 这里保留两个 DynamicVar，让悬停卡片能显示数值，机制为占位。
/// </summary>
public sealed class GuHellDragonBeastPower : PowerModel
{
    internal const decimal CardsPerSkill = 15m;
    internal const decimal ExtraSkillCount = 0m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("CardsPerSkill", CardsPerSkill),
        new DynamicVar("ExtraSkillCount", ExtraSkillCount),
    };
}

/// <summary>
/// 圣战·瑞尔斯（对应 SeerHolyWarRuiersiPower，170 行，ReflectDivisor=6）。
/// 原版 AfterDamageReceived：判 target==Owner → 把对方造成的伤害 / 6 反弹给攻击方；
///   同时给自己回同样的量（所以是「以伤养伤」：反伤 + 自愈）。
/// </summary>
public sealed class GuHolyWarRuiersiPower : PowerModel
{
    internal const decimal ReflectDivisor = 6m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("ReflectDivisor", ReflectDivisor),
    };

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner) return;
        if (dealer is null || dealer.IsDead || dealer == Owner) return;

        decimal taken = result.UnblockedDamage;
        if (taken <= 0m) return;

        decimal refund = Math.Floor(taken / ReflectDivisor);
        if (refund <= 0m) return;

        var ctx = GuPassiveUtil.Ctx;
        await CreatureCmd.Damage(ctx, dealer, refund, ValueProp.Unpowered, Owner, null, null);
        await CreatureCmd.Heal(Owner, refund, true);
    }
}

// ═══════════════════════════════════════════════════════════════════
//  幽魂魔尊 ← 燃魂巨兽 SeerSoulBurningBeast + 白罗归地 SeerBailuoguidi + 不死地·萨瑞卡 SeerImmortalEarthSarika
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// ★燃魂巨兽（对应 SeerSoulBurningBeastPower，123 行）—— 用户点名的第一套。
/// 原版 AfterCardPlayed（源码 SeerSoulBurningBeastPower.cs:22-98）：
///   条件 Owner 存活、出牌者不是敌方之外的、且 `owner.Creature.Side != Owner.Side`（**只对玩家出牌响应**）→
///   `num2 = cardPlay.Card.DynamicVars.Values.Sum(v => v.IntValue)`（把这张牌的**所有变量数值加起来**）→
///   `num2 > 0` 时 `CreatureCmd.GainMaxHp(Owner, num2)`。
///   ⚠ GainMaxHp 内部是 SetMaxHp + Heal（CreatureCmd.cs:915-926），
///     所以**体力上限与当前生命同时上涨** —— 与用户描述完全一致。
/// 本实现逐字对齐：玩家每打一张牌，巨兽就把该牌 DynamicVars 之和加到自己的上限与当前血。
/// 唯一护栏：单张牌最多 +60（防止某些牌变量叠加异常导致一击上天），并打日志便于实测核对。
/// </summary>
public sealed class GuSoulBurningBeastPower : PowerModel
{
    internal const decimal MaxGainPerCard = 60m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner is null || Owner.IsDead) return;
        if (cardPlay?.Card?.Owner?.Creature is null) return;
        // 只对「非己方」出牌响应（原版 owner.Creature.Side != Owner.Side）
        if (cardPlay.Card.Owner.Creature.Side == Owner.Side) return;

        int gain = 0;
        try
        {
            foreach (DynamicVar v in cardPlay.Card.DynamicVars.Values)
            {
                if (v is null) continue;
                gain += v.IntValue;
            }
        }
        catch
        {
            return;
        }
        if (gain <= 0) return;

        decimal amount = Math.Min(gain, MaxGainPerCard);
        await CreatureCmd.GainMaxHp(Owner, amount);
        GD.Print("[蛊界尊者] 燃魂巨兽：玩家出牌 " + cardPlay.Card.GetType().Name + " → 上限+" + amount);
    }
}

/// <summary>
/// 白罗归地·四网（对应 SeerFourNetsPower，109 行，四计数变量）。
/// 原版四个 DynamicVar 记账：EnergySpent / CardCount / ElapsedSeconds / HpLoss。
///   钩子：AfterEnergySpent 累加能量；AfterCardPlayed 累加牌数；AfterCurrentHpChanged 累加掉血量；
///   AfterSideTurnStart 把 ElapsedSeconds 按回合推进，并在 HpLoss 超过链式上限时给惩罚。
/// 本实现只保留前三个可判定计数（ElapsedSeconds 改按本方回合 +1），
///   HpLoss 累计到 40 的整数倍时给玩家 1 层 Weak（原版的惩罚依赖 seer 专属链式变量，此处等价替代）。
/// </summary>
public sealed class GuFourNetsPower : PowerModel
{
    internal const decimal HpLossPenaltyStep = 40m;

    private sealed class Data
    {
        public decimal EnergySpent;
        public int CardCount;
        public int Turns;
        public decimal HpLoss;
        public int PenaltyPaid;
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("EnergySpent", 0m),
        new DynamicVar("CardCount", 0m),
        new DynamicVar("ElapsedSeconds", 0m),
        new DynamicVar("HpLoss", 0m),
    };

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    public override Task AfterEnergySpent(CardModel card, int amount)
    {
        if (amount <= 0) return Task.CompletedTask;
        Data d = D;
        d.EnergySpent += amount;
        DynamicVars["EnergySpent"].BaseValue = d.EnergySpent;
        return Task.CompletedTask;
    }

    public override Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner is null || cardPlay?.Card?.Owner?.Creature is null) return Task.CompletedTask;
        if (cardPlay.Card.Owner.Creature.Side == Owner.Side) return Task.CompletedTask;
        Data d = D;
        d.CardCount++;
        DynamicVars["CardCount"].BaseValue = d.CardCount;
        return Task.CompletedTask;
    }

    public override Task AfterCurrentHpChanged(Creature creature, decimal delta)
    {
        if (Owner is null || creature != Owner || delta >= 0m) return Task.CompletedTask;
        Data d = D;
        d.HpLoss += Math.Abs(delta);
        DynamicVars["HpLoss"].BaseValue = d.HpLoss;
        return Task.CompletedTask;
    }

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null || side != Owner.Side) return;

        Data d = D;
        d.Turns++;
        DynamicVars["ElapsedSeconds"].BaseValue = d.Turns * 5m;   // 原版按真实秒数，这里按回合计（5 秒/回合）

        int shouldPay = (int)Math.Floor(d.HpLoss / HpLossPenaltyStep);
        if (shouldPay <= d.PenaltyPaid) return;

        int pay = shouldPay - d.PenaltyPaid;
        d.PenaltyPaid = shouldPay;

        var ctx = GuPassiveUtil.Ctx;
        foreach (Creature foe in GuPassiveUtil.FoesOf(Owner))
            await PowerCmd.Apply<WeakPower>(ctx, foe, pay, Owner, null, false);
    }
}

/// <summary>
/// 万鬼同悲（对应 SeerAllGhostDeathPower，518 行，AfterCardPlayed + AfterCardDrawn）。
/// 原版两件事：
///   ① 玩家打出「鬼」类牌（卡牌基类 SeerGhost）时计数；
///   ② AfterCardDrawn：玩家手牌达到上限时 → 巨兽（Owner）自尽（CreatureCmd.Kill(Owner, false)）。
///   即「你敢把牌抽满，我就用命换你节奏」。
/// 等价替代：本模组没有 SeerGhost 卡牌族，只保留第 ② 条 —— 手牌抽满即自尽；
///   为避免一击秒掉 BOSS 本体，这里把「自尽」改成「掉 50% 最大生命」（原版是 Kill）。
/// </summary>
public sealed class GuAllGhostDeathPower : PowerModel
{
    private sealed class Data
    {
        public int GhostCardsPlayed;
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    public override Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner is null || cardPlay?.Card?.Owner?.Creature is null) return Task.CompletedTask;
        if (cardPlay.Card.Owner.Creature.Side == Owner.Side) return Task.CompletedTask;
        Data d = D;
        d.GhostCardsPlayed++;
        return Task.CompletedTask;
    }

    public override async Task AfterCardDrawn(PlayerChoiceContext choiceContext, CardModel card, bool fromHandDraw)
    {
        if (Owner is null || Owner.IsDead || !Owner.IsAlive) return;
        if (card?.Owner?.PlayerCombatState is null) return;
        // 只在「敌方玩家」抽牌时响应
        if (card.Owner.Creature is null || card.Owner.Creature.Side == Owner.Side) return;

        int hand = card.Owner.PlayerCombatState.Hand.Cards.Count;
        if (hand < CardPile.MaxCardsInHand) return;

        decimal loss = Math.Max(1m, Math.Floor(Owner.MaxHp * 0.5m));
        await CreatureCmd.Damage(GuPassiveUtil.Ctx, Owner, loss,
            ValueProp.Unpowered | ValueProp.Unblockable, Owner, null, null);
        GD.Print("[蛊界尊者] 万鬼同悲：玩家手牌抽满 → 自损 " + loss);
    }
}

/// <summary>
/// 不死地·萨瑞卡（对应 SeerImmortalEarthSarikaPower，277 行，六钩子，ThresholdPercent=5）。
/// 原版判死逻辑（这是它最难的一处）：
///   - AfterDamageGiven：只要挨打的不是自己，就把「本次造成伤害」记进 _lastDamage；
///   - ShouldDie：creature==Owner 时返回 `_lastDamage <= MaxHp * ThresholdPercent / 100`；
///     即「上一击伤害 ≤ 5% 上限 → 直接判死（小伤致死），否则不判死」。
///   - 配合 ShouldOwnerDeathTriggerFatal=>false、ShouldStopCombatFromEnding=>IsReviving 做防死链。
/// 本实现逐字对齐这三个钩子 + AfterPreventingDeath 回到 30% 血。
/// ⚠ 这是个双刃剑被动：玩家用大招（>5% 上限）反而杀不死它，只能用刮痧慢慢磨。
/// </summary>
public sealed class GuImmortalEarthSarikaPower : PowerModel
{
    internal const decimal ThresholdPercent = 5m;

    private sealed class Data
    {
        public decimal LastDamage;
        public bool IsReviving;
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("ThresholdPercent", ThresholdPercent),
    };

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    // 记为「这是谁打出去的伤害」：原版 AfterDamageGiven 里 dealer 就是自己，target 是别人
    public override Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature dealer, DamageResult result,
        ValueProp props, Creature target, CardModel? cardSource)
    {
        if (Owner is null || target == Owner) return Task.CompletedTask;
        if (dealer != Owner) return Task.CompletedTask;

        Data d = D;
        d.LastDamage = result.TotalDamage;
        return Task.CompletedTask;
    }

    public override bool ShouldDie(Creature creature)
    {
        if (Owner is null || creature != Owner) return true;
        // ★战斗收尾放行（灾厄/消亡 force=false 的 Kill 否则杀不动 → 本体重试 10 次抛异常卡死）
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;
        decimal threshold = Owner.MaxHp * ThresholdPercent / 100m;
        return D.LastDamage <= threshold;
    }

    public override bool ShouldStopCombatFromEnding() => D.IsReviving;

    public override bool ShouldOwnerDeathTriggerFatal() => false;

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (Owner is null || creature != Owner) return;

        Data d = D;
        d.IsReviving = true;
        await CreatureCmd.SetCurrentHp(Owner, Math.Max(1m, Math.Floor(Owner.MaxHp * 0.3m)));
        d.LastDamage = 0m;
        await GuReviveCleanse.CleanseOnReviveAsync(Owner, this);   // 复活即清负面
        d.IsReviving = false;
        GD.Print("[蛊界尊者] 不死地·萨瑞卡：小伤致死被判死，回收 30%");
    }
}

// ═══════════════════════════════════════════════════════════════════
//  乐土仙尊 ← 不死地·萨瑞卡（共用）+ 复仇先锋 SeerAvengerVanguard
//              + 正义之盾·凯普特 SeerJusticeShieldKaipte
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 复仇先锋（对应 SeerAvengerVanguardPower，64 行，BlockedDamage=0）。
/// 原版：AfterDamageReceived 判 target==Owner → 把 BlockedDamage 累加进 BlockedDamageThisTurn，
///   并同步到 DynamicVars 显示；敌方回合开始清零（每回合重算）。
/// 即「这回合我被格挡了多少，面板上就显示多少」——为别的形态/招式提供数值。
/// 这里除了记账，再加一层实感：累计格挡 ≥ 30 时给攻击者 1 层 Weak（原版由别的系统消费该计数）。
/// </summary>
public sealed class GuAvengerVanguardPower : PowerModel
{
    internal const decimal PunishThreshold = 30m;

    private sealed class Data
    {
        public decimal BlockedDamageThisTurn;
        public bool Punished;
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("BlockedDamage", 0m),
    };

    protected override object InitInternalData() => new Data();

    private Data D => GetInternalData<Data>();

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner) return;

        decimal blocked = result.BlockedDamage;
        if (blocked <= 0m) return;

        Data d = D;
        d.BlockedDamageThisTurn += blocked;
        DynamicVars["BlockedDamage"].BaseValue = d.BlockedDamageThisTurn;

        if (d.Punished || d.BlockedDamageThisTurn < PunishThreshold) return;
        if (dealer is null || dealer.IsDead || dealer == Owner) return;

        d.Punished = true;
        await PowerCmd.Apply<WeakPower>(GuPassiveUtil.Ctx, dealer, 1m, Owner, null, false);
    }

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null || side == Owner.Side) return Task.CompletedTask;
        Data d = D;
        d.BlockedDamageThisTurn = 0m;
        d.Punished = false;
        DynamicVars["BlockedDamage"].BaseValue = 0m;
        return Task.CompletedTask;
    }
}

/// <summary>
/// 正义之盾·凯普特（对应 SeerJusticeShieldKaiptePower，184 行）。
/// 原版两件事：
///   ① ShouldClearBlock：只清别人的格挡，**自己的格挡跨回合保留**（与逆魂·佩忒菲同款）；
///   ② AfterSideTurnStart（己方回合开始）：把「敌方全体当前格挡之和」加到自己身上（以守为攻）。
/// </summary>
public sealed class GuJusticeShieldKaiptePower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override bool ShouldClearBlock(Creature creature) => creature != Owner;

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null || Owner.IsDead) return;
        if (side != Owner.Side) return;

        decimal sum = 0m;
        foreach (Creature foe in GuPassiveUtil.FoesOf(Owner))
        {
            if (foe is null || !foe.IsAlive) continue;
            sum += foe.Block;
        }
        if (sum <= 0m) return;

        await CreatureCmd.GainBlock(Owner, sum, (ValueProp)0, null, false);
        GD.Print("[蛊界尊者] 正义之盾：吸取敌方格挡 " + sum);
    }
}

// ═══════════════════════════════════════════════════════════════════
//  登场分发入口
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 十尊者登场被动分发器。
/// 每只尊者在 `GuZunzheMonsterBase.AfterAddedToRoom()` 末尾调一次
/// `await GuZunzhePassiveLoader.ApplyAll(this);`，这里按类型把该尊者的
/// 源怪被动全部挂上（数量与 `源怪被动清单.md` 逐条对齐）。
/// </summary>
internal static class GuZunzhePassiveLoader
{
    /// <summary>按尊者实体类型分发全部登场被动。</summary>
    internal static Task ApplyAll(MonsterModel monster) => ApplyAllTo(monster?.Creature, monster);

    /// <summary>
    /// ★2026-12-17 第198轮：把「挂给谁」和「按哪张尊者的清单挂」拆开。
    ///
    /// 原来只有 <see cref="ApplyAll"/>，目标恒等于 <c>monster.Creature</c>，
    /// 于是「前有古人」永远拿不到登场被动 —— 它的 <c>Monster</c> 类型恒为 <c>GuGurenPet</c> 壳，
    /// 只会落到 <c>default: return;</c>（用户报「召唤出来的尊者怪物没有尊者的所有 BUFF」的第二条根因）。
    ///
    /// 现在召唤侧可以传 <c>ApplyAllTo(召唤体, 被扮演的尊者模型)</c>：
    /// 被动全部落在<strong>召唤体</strong>身上，清单按<strong>扮演对象</strong>选。
    /// 注意这些被动是尊者「源怪」自带的机制（燃魂巨兽、四方网、圣光等），
    /// 作用对象都是宿主自身或敌方，不含「反噬出牌玩家」那类，故对召唤体安全。
    /// </summary>
    internal static async Task ApplyAllTo(Creature? target, MonsterModel? role)
    {
        if (target is null || role is null) return;
        Creature self = target;
        var ctx = GuPassiveUtil.Ctx;

        // 通用计数：十尊者共有的源怪被动（每尊按清单只挂自己那些）
        async Task A<T>(decimal amount = 1m) where T : PowerModel
        {
            try
            {
                await PowerCmd.Apply<T>(ctx, self, amount, self, null, true);
            }
            catch (Exception e)
            {
                GD.PrintErr("[蛊界尊者] 挂载 " + typeof(T).Name + " 失败: " + e.Message);
            }
        }

        switch (role)
        {
            // ---------- 元始仙尊：终末大天使 + 冥契·格斯塔丝 ----------
            case GuYuanShiZunMonster:
                await A<GuEndArchangelPower>();
                await A<GuNetherPactPower>();
                await A<GuElegyOvernightPower>();
                break;

            // ---------- 星宿仙尊：圣光·斯卡莱特 + 六界神 + 不羁·弗利德 ----------
            case GuXingXiuZunMonster:
                await A<GuHolyLightScarlettPower>();
                await A<GuSixRealmJudgmentPower>();
                await A<GuStarAbyssPower>();
                break;

            // ---------- 无极魔尊：哈姆雷特 + 风暴女神·斯蒂亚 + 不灭·艾恩斯 + 谱尼 + 索伦森 ----------
            case GuWuJiZunMonster:
                await A<GuDragonMajestyPower>();
                await A<GuStormGoddessStiyaPower>();
                await A<GuBurningNirvanaPower>();
                await A<GuPuniRevivePower>();
                await A<GuPuniSpiritCounterPower>();
                await A<GuPuniFormPhasePower>();
                await A<GuPuniSpiritIncarnationPower>();
                await A<GuSoulsonChaosCounterPower>(0m);      // 原版层数传 0m
                await A<GuSoulsonChaosIncarnationPower>();
                break;

            // ---------- 狂蛮魔尊：尤纳斯 + 卡修斯 + 盖亚 ----------
            case GuKuangManZunMonster:
                await A<GuShadowBarrierPower>();
                await A<GuMountainGodPower>();
                await A<GuReturnToNaturePower>();
                await A<GuCriticalStrikePower>();
                await A<GuHeavenRulePower>();
                await A<GuEvilRulePower>();
                await A<GuBloodRulePower>();
                break;

            // ---------- 红莲魔尊：逆魂·佩忒菲 + 鬼面阎罗 ----------
            case GuHongLianZunMonster:
                await A<GuReverseSoulPetefidePower>();
                await A<GuGhostFaceYamaPower>();
                break;

            // ---------- 元莲仙尊：玉灵·可莉雅 + 阿克希亚 + 伽马星魂 ----------
            case GuYuanLianZunMonster:
                await A<GuYulingKeliyaPower>();
                await A<GuIceArmorPower>();
                await A<GuGammaStarSoulPower>();
                break;

            // ---------- 盗天魔尊：莫塔里安 + 马尔修斯 + 幽蚀豹主 ----------
            case GuDaoTianZunMonster:
                await A<GuMotalianJudgementPower>();
                await A<GuMaerxiusiPower>();
                await A<GuGhostErosionLeopardLordPower>();
                break;

            // ---------- 巨阳仙尊：冥狱龙兽 + 圣战·瑞尔斯 ----------
            case GuJuYangZunMonster:
                await A<GuHellDragonBeastPower>();
                await A<GuHolyWarRuiersiPower>();
                break;

            // ---------- 幽魂魔尊：燃魂巨兽 + 白罗归地 + 不死地·萨瑞卡 ----------
            case GuYouHunZunMonster:
                await A<GuSoulBurningBeastPower>();     // ★用户点名第一套
                await A<GuFourNetsPower>();
                await A<GuAllGhostDeathPower>();
                await A<GuImmortalEarthSarikaPower>();
                break;

            // ---------- 乐土仙尊：不死地·萨瑞卡 + 复仇先锋 + 正义之盾·凯普特 + 索伦森 ----------
            case GuLeTuZunMonster:
                await A<GuImmortalEarthSarikaPower>();
                await A<GuAvengerVanguardPower>();
                await A<GuJusticeShieldKaiptePower>();
                await A<GuSoulsonChaosCounterPower>(0m);
                await A<GuSoulsonChaosIncarnationPower>();
                break;

            default:
                return;
        }

        // ★第198轮：改成同时打「清单来源」和「挂载目标」，召唤体走这条路时能一眼看出挂给了谁。
        GD.Print("[蛊界尊者] " + role.GetType().Name + " 登场被动已挂载 → " + (self.Name ?? self.ModelId.Entry));
    }
}