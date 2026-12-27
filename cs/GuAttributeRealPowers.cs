// 蛊界四属性真 BUFF（2026-11-29 用户需求：注册与赛尔号相同的 BUFF 表与代码效果）。
//
// 【本轮定位】上一版把「命中→百分比增伤、速度→固定减伤」当实装，那是语义映射不是等价移植，
//   用户已否决。本文件实装四项属性各自的**真效果**：
//     力量 = 本体 StrengthPower（赛尔号自己也没造类，四连第一项直接用它）
//     防御 = GuDefensePower      每层使受到的攻击伤害 -1 点（受伤前扣点，非乘区）
//     命中 = GuAccuracyPower     正层每层 +10% 暴击；负层每层给攻击目标 +5% 闪避
//     速度 = GuSpeedPower        玩家正层多抽再弃半数；怪物正层按最大生命 5%/层拿格挡；负层给对方
//   另加命中派生的两个载体：GuCriticalStrikePower（暴击）、GuDodgePower（闪避）。
//
// 【参考对象】赛尔号 seer v5.2.0（工坊 3748337761）。只借思路，代码全部自研、美术一张未用。
//   数值全部取自其源码字面量（见 sts2mod\工作笔记-四属性真BUFF实装.md §一）：
//     暴击率 10%/层、闪避率 5%/层、暴击倍率 1.5、格挡 5% 最大生命/层、弃牌取 Floor(层数/2)。
//
// 【与赛尔号的两处实现差异，必须诚实标注】
//   1) 它靠 RitsuLib 的 [RegisterPower(Inherit=true)] 与 [RegisterSingleton]+HookedSingletonModel
//      注册 Power 和全局驱动器。本模组没装 RitsuLib：
//        · Power 注册走本体 ModelDb.AllAbstractModelSubtypes 自动扫描（不加任何特性，加了会撞 ID）；
//        · 速度的「跨单位汇总」部分本体 Power 钩子做不到（钩子只对持有者触发），
//          改用 Harmony 对 Hook.AfterSideTurnStart / Hook.AfterPlayerTurnStart 打 Postfix，
//          见本文件末尾 GuSpeedDriverPatch。效果等价，落点不同。
//   2) 手牌上限它取 RitsuLibFramework.GetMaxHandSize；本模组取本体 CardPile.MaxCardsInHand
//      （已被既有 GuHandLimitPatch 的 Postfix 抬过，天然含抽奖/十绝体加成）。
//
// 【伤害管线落点】（本体已核实）
//   CreatureCmd.Damage：加算/乘区 → 格挡吸收 → ModifyHpLost(BeforeOsty) → 实际掉血。
//   ⇒ GuDefensePower 走 ModifyHpLostBeforeOsty（AbstractModel.cs:1763），是**格挡之后**再扣点，
//     与赛尔号 SeerDefensePower 完全同落点；GuFlatReducePower（既有硬甲）走 ModifyDamageAdditive，
//     是格挡之前，两者不同层、可叠加，互不冲突。
//   ⇒ 暴击/闪避走 ModifyDamageMultiplicative（AbstractModel.cs:1654），在格挡之前乘倍率/乘 0。
//
// 【掷骰时机】Hook.BeforeAttack 每次攻击调一次（AttackCommand.cs:555），随后按 hitCount 循环。
//   ⇒ 多段攻击共用同一次判定，与赛尔号一致（它也在 BeforeAttack 掷、AfterAttack 复位）。
//   RNG 统一走 Owner.CombatState.RunState.Rng.CombatTargets（本体 CacophonyPower.cs:30 同通道）。
#nullable enable
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Hooks;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 防御：每有一层，受到的攻击伤害降低 1 点（格挡吸收之后再扣，最低扣到 0）。
/// 允许负层 = 破防，每层使受到的攻击伤害 +1 点。
/// 只对「有威力的攻击」生效，中毒/反伤/遗物伤害这类不受影响（与本体口径一致）。
/// </summary>
public sealed class GuDefensePower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => Amount < 0 ? PowerType.Debuff : PowerType.Buff;

    /// <summary>允许负层，这是「减属性」能落地的前提。</summary>
    public override bool AllowNegative => true;

    public override decimal ModifyHpLostBeforeOsty(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming timing)
    {
        if (target != Owner) return amount;
        if (!props.IsPoweredAttack()) return amount;
        if (Amount == 0) return amount;

        // Math.Max 防减穿：正层最多把伤害压到 0，不会变成回血
        return Math.Max(0m, amount - Amount);
    }
}

/// <summary>
/// 命中：正层每层使自身暴击率 +10%；负层每层使其攻击目标的闪避率 +5%。
/// 本身不直接改伤害，靠两个载体 Power 结算：
///   正层 → 给自己挂 1 层 GuCriticalStrikePower（只确保存在，不叠层）；
///   负层 → 给所有对手挂 GuDodgePower 并立刻归零（真实闪避值由攻击者负命中实时换算）。
/// </summary>
public sealed class GuAccuracyPower : PowerModel
{
    /// <summary>每层命中提供的暴击率（百分点）。</summary>
    internal const decimal CritPercentPerStack = 10m;

    /// <summary>每层负命中给对手提供的闪避率（百分点）。</summary>
    internal const decimal DodgePercentPerStack = 5m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => Amount < 0 ? PowerType.Debuff : PowerType.Buff;

    public override bool AllowNegative => true;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("CritPercentPerStack", CritPercentPerStack),
        new DynamicVar("DodgePercentPerStack", DodgePercentPerStack),
    };

    public override async Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        await SyncCarriers();
    }

    public override async Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power,
        decimal amount, Creature? applier, CardModel? cardSource)
    {
        if (power != this) return;
        await SyncCarriers();
    }

    /// <summary>按当前正负，确保对应的载体挂在正确的单位上。</summary>
    private async Task SyncCarriers()
    {
        try
        {
            if (Owner is null || !Owner.IsAlive) return;

            // 正层：自己身上有暴击引擎就够了，层数固定 1（概率由命中层数实时算）
            if (Amount > 0 && Owner.GetPower<GuCriticalStrikePower>() is null)
            {
                await PowerCmd.Apply<GuCriticalStrikePower>(new ThrowingPlayerChoiceContext(),
                    Owner, 1m, Owner, null, false);
            }

            // 负层：给所有对手挂闪避载体，挂完立刻置 0 —— 载体只负责显示与结算，
            // 真实闪避值在 GuDodgePower 里按攻击者的负命中实时换算，不写死在层数上。
            if (Amount < 0 && Owner.CombatState is not null)
            {
                foreach (var foe in Owner.CombatState.GetOpponentsOf(Owner).ToList())
                {
                    if (foe is null || !foe.IsAlive) continue;
                    if (foe.GetPower<GuDodgePower>() is not null) continue;

                    await PowerCmd.Apply<GuDodgePower>(new ThrowingPlayerChoiceContext(),
                        foe, 1m, null, null, true);
                    foe.GetPower<GuDodgePower>()?.SetAmount(0, false);
                }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界命中] 载体同步失败: " + e.Message);
        }
    }
}

/// <summary>
/// 暴击（命中的载体）：有「命中层数 × 10%」的概率造成 1.5 倍伤害，概率封顶 100%。
/// 每次攻击各掷一次，不消耗层数；多段攻击共用同一次判定。
/// 层数本身恒为 1，界面上显示的数字是当前暴击率。
/// </summary>
public sealed class GuCriticalStrikePower : PowerModel
{
    /// <summary>暴击伤害倍率。</summary>
    internal const decimal CritMultiplier = 1.5m;

    private sealed class Data
    {
        public AttackCommand? Pending;
        public bool IsCrit;
    }

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>图标数字显示当前暴击率，而不是恒为 1 的层数。</summary>
    public override int DisplayAmount => (int)CurrentCritChance();

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("CritChance", 0m),
    };

    /// <summary>
    /// 描述里的 {CritChance} 要显示实时暴击率。
    /// 本体 HoverTips 走 DynamicVars.AddTo（PowerModel.cs:389），所以在这里刷新基础值。
    /// </summary>
    public override LocString Description
    {
        get
        {
            DynamicVars["CritChance"].BaseValue = CurrentCritChance();
            return base.Description;
        }
    }

    protected override object InitInternalData() => new Data();

    /// <summary>当前暴击率（百分点），由持有者的命中层数实时换算，封顶 100。</summary>
    internal decimal CurrentCritChance()
    {
        if (Owner is null) return 0m;
        decimal acc = Owner.GetPower<GuAccuracyPower>()?.Amount ?? 0;
        if (acc <= 0m) return 0m;
        return Math.Min(acc * GuAccuracyPower.CritPercentPerStack, 100m);
    }

    /// <summary>
    /// 本次攻击是否已判定为暴击（由 BeforeAttack 掷骰写 Data.IsCrit，
    /// 供外部 Power 在结算伤害时读取，见 GuHeavenRulePower / GuReturnToNaturePower）。
    /// </summary>
    internal bool IsCurrentlyCritical() => GetInternalData<Data>().IsCrit;

    public override Task BeforeAttack(AttackCommand command)
    {
        var d = GetInternalData<Data>();
        d.Pending = null;
        d.IsCrit = false;

        if (command.Attacker != Owner) return Task.CompletedTask;
        if (!command.DamageProps.IsPoweredAttack()) return Task.CompletedTask;

        decimal chance = CurrentCritChance();
        if (chance <= 0m) return Task.CompletedTask;

        var rng = Owner?.CombatState?.RunState?.Rng?.CombatTargets;
        if (rng is null) return Task.CompletedTask;

        d.Pending = command;
        d.IsCrit = rng.NextFloat(1f) * 100f <= (float)chance;
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (dealer != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        var d = GetInternalData<Data>();
        if (d.Pending is null || !d.IsCrit) return 1m;

        // 同一次攻击的多段/多目标共用判定；来源牌不同说明已经换攻击了，不复用
        if (cardSource is not null && d.Pending.ModelSource is not null && cardSource != d.Pending.ModelSource)
            return 1m;

        return CritMultiplier;
    }

    public override Task AfterAttack(PlayerChoiceContext choiceContext, AttackCommand command)
    {
        var d = GetInternalData<Data>();
        if (command != d.Pending) return Task.CompletedTask;
        d.Pending = null;
        d.IsCrit = false;
        return Task.CompletedTask;
    }
}

/// <summary>
/// 闪避（命中的载体）：有「自身层数 + 攻击者负命中层数 × 5%」的概率完全闪避一次攻击（伤害归零）。
/// 概率钳在 0~100。挂在被攻击方身上；由负命中方在挂上时置 0，真实值实时换算。
/// </summary>
public sealed class GuDodgePower : PowerModel
{
    private sealed class Data
    {
        public AttackCommand? Pending;
        public bool WillDodge;
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => Amount < 0 ? PowerType.Debuff : PowerType.Buff;

    public override bool AllowNegative => true;

    /// <summary>图标数字显示当前闪避率（自身层数部分），负命中换算部分在描述里说明。</summary>
    public override int DisplayAmount => (int)Math.Clamp(CurrentDodgeChance(), 0m, 100m);

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("DodgeChance", 0m),
    };

    /// <summary>描述里的 {DodgeChance} 显示自身层数部分（攻击者负命中部分在文案里另行说明）。</summary>
    public override LocString Description
    {
        get
        {
            DynamicVars["DodgeChance"].BaseValue = CurrentDodgeChance();
            return base.Description;
        }
    }

    protected override object InitInternalData() => new Data();

    /// <summary>当前闪避率（百分点）。无攻击者上下文时只算自身层数。</summary>
    internal decimal CurrentDodgeChance(Creature? attacker = null)
    {
        decimal self = Math.Max(0, Amount);
        decimal fromFoe = 0m;
        if (attacker is not null)
        {
            decimal acc = attacker.GetPower<GuAccuracyPower>()?.Amount ?? 0;
            if (acc < 0m) fromFoe = -acc * GuAccuracyPower.DodgePercentPerStack;
        }
        return Math.Clamp(self + fromFoe, 0m, 100m);
    }

    public override Task BeforeAttack(AttackCommand command)
    {
        var d = GetInternalData<Data>();
        d.Pending = null;
        d.WillDodge = false;

        var attacker = command.Attacker;
        if (attacker is null || Owner is null) return Task.CompletedTask;
        if (attacker == Owner) return Task.CompletedTask;
        if (attacker.Side == Owner.Side) return Task.CompletedTask;   // 同阵营不闪避
        if (!command.DamageProps.IsPoweredAttack()) return Task.CompletedTask;

        decimal chance = CurrentDodgeChance(attacker);
        if (chance <= 0m) return Task.CompletedTask;

        var rng = Owner.CombatState?.RunState?.Rng?.CombatTargets;
        if (rng is null) return Task.CompletedTask;

        d.Pending = command;
        d.WillDodge = rng.NextFloat(1f) * 100f <= (float)chance;
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        var d = GetInternalData<Data>();
        if (d.Pending is null || !d.WillDodge) return 1m;
        if (dealer is not null && d.Pending.Attacker is not null && dealer != d.Pending.Attacker) return 1m;
        if (cardSource is not null && d.Pending.ModelSource is not null && cardSource != d.Pending.ModelSource)
            return 1m;

        return 0m;   // 完全闪避：伤害乘 0
    }

    public override Task AfterAttack(PlayerChoiceContext choiceContext, AttackCommand command)
    {
        var d = GetInternalData<Data>();
        if (command != d.Pending) return Task.CompletedTask;
        d.Pending = null;
        d.WillDodge = false;
        return Task.CompletedTask;
    }
}

/// <summary>
/// 速度：
///   ① 玩家持有正层 → 每回合多抽「层数」张牌（ModifyHandDraw），随后手选弃掉其中半数；
///   ② 怪物持有正层 → 敌方回合开始，每层获得自身最大生命 5% 的格挡；
///   ③ 负层 → 对方全体视为获得等量层数（实时换算，不真的给对方挂 Power）。
/// 抽牌部分写在 Power 里（本体钩子够用）；弃牌与格挡涉及跨单位汇总，由 GuSpeedDriverPatch 驱动。
/// </summary>
public sealed class GuSpeedPower : PowerModel
{
    /// <summary>怪物每层速度提供的格挡 = 最大生命的这个比例。</summary>
    internal const decimal BlockPercentPerStack = 5m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => Amount < 0 ? PowerType.Debuff : PowerType.Buff;

    public override bool AllowNegative => true;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("BlockPercentPerStack", BlockPercentPerStack),
    };

    public override decimal ModifyHandDraw(Player player, decimal count)
    {
        if (Owner is null) return count;

        // 玩家自己持有：正层多抽
        if (Owner.IsPlayer)
        {
            if (player != Owner.Player) return count;
            if (Amount <= 0) return count;
            return count + Amount;
        }

        // 怪物持有负层：等量层数让对手（玩家）多抽
        if (Amount >= 0) return count;
        return count + Math.Abs(Amount);
    }
}

/// <summary>
/// 速度的跨单位驱动器。
///
/// 为什么不用 Power 自带钩子：本体 AfterSideTurnStart / AfterPlayerTurnStart 只对**持有该 Power 的单位**
/// 触发（ArcheryPower.cs:21 等都是 participants.Contains(Owner) 的写法），
/// 而速度的两条效果都要「汇总一方全体、作用于另一方全体」，Power 钩子覆盖不到。
/// 赛尔号用 RitsuLib 的单例框架解决，本模组没这个依赖，改用 Harmony 全局 Postfix，效果等价。
///
/// ⚠ 两个补丁都全程 try/catch：任何一处失败只丢速度效果，不影响回合流程。
/// </summary>
internal static class GuSpeedDriver
{
    /// <summary>取某单位的速度层数（没有则 0）。</summary>
    internal static decimal AmountOf(Creature? c)
    {
        try { return c?.GetPower<GuSpeedPower>()?.Amount ?? 0m; }
        catch { return 0m; }
    }

    /// <summary>汇总一组单位的负速度层数绝对值（「负层给对方全体」的实时换算）。</summary>
    internal static decimal NegativeSum(IEnumerable<Creature?> list)
    {
        decimal sum = 0m;
        if (list is null) return sum;
        foreach (var c in list)
        {
            decimal a = AmountOf(c);
            if (a < 0m) sum += Math.Abs(a);
        }
        return sum;
    }

    /// <summary>
    /// 敌方回合开始：每只可被攻击的敌人按 Floor(最大生命 × 5% × 有效层数) 拿格挡。
    /// 有效层数 = 自身正层 + 玩家方负速度层数之和。
    /// </summary>
    internal static async Task EnemyBlock(ICombatState? cs)
    {
        if (cs is null) return;
        if (CombatManager.Instance.IsOverOrEnding) return;

        decimal fromPlayers = NegativeSum(cs.Players.Select(p => p?.Creature));
        foreach (var enemy in cs.HittableEnemies.ToList())
        {
            if (enemy is null || !enemy.IsAlive) continue;

            decimal stacks = Math.Max(0m, AmountOf(enemy)) + fromPlayers;
            if (stacks <= 0m) continue;

            decimal block = Math.Floor(enemy.MaxHp * GuSpeedPower.BlockPercentPerStack / 100m * stacks);
            // ★2026-12-13 第68轮：原先这里 `if (block <= 0m) continue;` ⇒ 低血怪 + 1 层时
            //   Floor(MaxHp*5%) == 0，整条速度效果**静默归零**，用户实测就是"全属性速度没生效"。
            //   改为保底 1 点：只要有效层数 > 0 就一定有可见效果。
            if (block <= 0m) block = 1m;

            await CreatureCmd.GainBlock(enemy, block, ValueProp.Move, null, false);
            GD.Print("[蛊界速度] " + enemy.Name + " +" + stacks + " 层 ⇒ 格挡 +" + block
                     + "（上限 " + enemy.MaxHp + "）");
        }
    }

    /// <summary>
    /// 玩家回合开始：按 Floor((自身正层 + 敌方负层之和) / 2) 手选弃牌，
    /// 上限为手牌上限的一半（整数除法），再与当前手牌数取小。
    /// </summary>
    internal static async Task PlayerDiscard(ICombatState? cs, PlayerChoiceContext ctx, Player? player)
    {
        if (cs is null || player?.Creature is null || ctx is null) return;
        if (CombatManager.Instance.IsOverOrEnding) return;
        if (player.PlayerCombatState is null) return;

        decimal stacks = Math.Max(0m, AmountOf(player.Creature)) + NegativeSum(cs.HittableEnemies);
        int want = (int)Math.Floor(stacks / 2m);
        if (want <= 0) return;

        int cap = CardPile.MaxCardsInHand / 2;          // 已含 GuHandLimitPatch 的加成
        if (want > cap) want = cap;

        int handCount = player.PlayerCombatState.Hand.Cards.Count;
        if (want > handCount) want = handCount;
        if (want <= 0) return;

        // source 必须是持有速度的那个 Power 实例（选牌界面据此显示来源提示）
        var source = player.Creature.GetPower<GuSpeedPower>();
        if (source is null) return;

        var prefs = new CardSelectorPrefs(CardSelectorPrefs.DiscardSelectionPrompt, want, want)
        {
            Cancelable = false,
        };
        var picked = (await CardSelectCmd.FromHandForDiscard(ctx, player, prefs, null, source)).ToList();
        if (picked.Count == 0) return;

        await CardCmd.Discard(ctx, picked);
    }
}

/// <summary>敌方回合开始 → 怪物速度格挡。</summary>
/// <remarks>
/// ⚠ 2026-11-29 修复（日志 godot.log:320）：原先 Postfix 写成 `private static Task AfterSide(..., Task __result)`
/// 并 `await original;`，Harmony **不接受 Postfix 返回 Task / 注入 Task __result**（Task 不是 ref 参数，
/// 且返回值签名不匹配），装上即 "Patching exception"，补丁统计里的 2 个失败就是它和下面的 PlayerTurn 版。
/// 本模组内已有正确范例：GuEconomyPatch 的 GuEcoTurnStartPatch 是 `void Postfix(Player player)`。
/// 现改为 void + fire-and-forget（`_ = ...`），不再等待原方法。
/// </remarks>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
public static class GuSpeedSideTurnPatch
{
    [HarmonyPostfix]
    private static void AfterSide(ICombatState combatState, CombatSide side)
    {
        if (side != CombatSide.Enemy) return;
        _ = Run(combatState);
    }

    private static async Task Run(ICombatState combatState)
    {
        try { await GuSpeedDriver.EnemyBlock(combatState); }
        catch (Exception e) { GD.PrintErr("[蛊界速度] 怪物格挡失败: " + e.Message); }
    }
}

/// <summary>玩家回合开始 → 速度弃牌。</summary>
/// <remarks>⚠ 2026-11-29 同 GuSpeedSideTurnPatch：改 void Postfix + fire-and-forget（日志 godot.log:368）。</remarks>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
public static class GuSpeedPlayerTurnPatch
{
    [HarmonyPostfix]
    private static void AfterTurn(ICombatState combatState, PlayerChoiceContext choiceContext, Player player)
        => _ = Run(combatState, choiceContext, player);

    private static async Task Run(ICombatState combatState, PlayerChoiceContext choiceContext, Player player)
    {
        try { await GuSpeedDriver.PlayerDiscard(combatState, choiceContext, player); }
        catch (Exception e) { GD.PrintErr("[蛊界速度] 弃牌失败: " + e.Message); }
    }
}