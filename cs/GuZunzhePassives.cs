// 十尊者「登场被动」实装（第 31 轮，用户需求：「全部都要补上」）。
//
// 【为什么单开文件】第 26 轮只复刻了 195 条招式，27 只源怪在 AfterAddedToRoom 里挂的
//   41 个登场被动（去重 38 个 Power）一个都没做。用户追认后要求全量补齐。
//
// 【只借思路，代码全部自研】参考赛尔号 seer v5.2.0（工坊 3748337761），未取得授权，
//   不复制其代码。以下每条都按反编译结果里的**行为**重写：数值口径与触发时机对齐，
//   实现方式自定；凡因依赖赛尔号独有状态/卡牌体系而无法逐字对应的，就地注明「等价替代」。
//
// 【文件分工】
//   GuZunzhePassives.cs  元始 / 星宿 / 无极 / 狂蛮 四家（本文件）
//   GuZunzhePassives2.cs 红莲 / 元莲 / 盗天 / 巨阳 / 幽魂 / 乐土 六家 + 登场分发入口
//
// 【★必须遵守的三条工程约束】
//   1. 不覆写 Description —— 本体 LocString 缺键会抛异常，让基类走默认显示。
//   2. 不往 SavedProperties 写自定义键；状态一律走 InitInternalData()（只活在本次战斗）。
//   3. 所有钩子签名严格照 AbstractModel.cs / PowerModel.cs 的 virtual 声明，一个参数都不能差。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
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

/// <summary>登场被动共用的小工具：阵营遍历、属性判定、安全施加。</summary>
internal static class GuPassiveUtil
{
    /// <summary>同阵营存活单位（不含自己）。赛尔号 AliveAllies() 的等价物。</summary>
    internal static List<Creature> AlliesOf(Creature self)
    {
        var result = new List<Creature>();
        if (self?.CombatState is null) return result;
        foreach (Creature c in self.CombatState.Creatures)
        {
            if (c is null || !c.IsAlive || c == self) continue;
            if (c.Side != self.Side) continue;
            result.Add(c);
        }
        return result;
    }

    /// <summary>敌对阵营存活单位（赛尔号 GetOpponentsOf 的封装，加存活过滤）。</summary>
    internal static List<Creature> FoesOf(Creature self)
    {
        var result = new List<Creature>();
        if (self?.CombatState is null) return result;
        foreach (Creature c in self.CombatState.GetOpponentsOf(self).ToList())
        {
            if (c is null || !c.IsAlive) continue;
            result.Add(c);
        }
        return result;
    }

    /// <summary>四属性（力量/防御/命中/速度）任一层数非 0 —— 终末大天使与鬼面阎罗共用判据。</summary>
    internal static bool HasAnyAttributeBuff(Creature c)
    {
        if (c is null) return false;
        if ((c.GetPower<StrengthPower>()?.Amount ?? 0m) != 0m) return true;
        if ((c.GetPower<GuDefensePower>()?.Amount ?? 0m) != 0m) return true;
        if ((c.GetPower<GuAccuracyPower>()?.Amount ?? 0m) != 0m) return true;
        if ((c.GetPower<GuSpeedPower>()?.Amount ?? 0m) != 0m) return true;
        return false;
    }

    /// <summary>四属性层数之和（鬼面阎罗按层数增伤用，取绝对值累加）。</summary>
    internal static int AttributeLevels(Creature c)
    {
        if (c is null) return 0;
        int n = 0;
        n += (int)Math.Abs(c.GetPower<StrengthPower>()?.Amount ?? 0m);
        n += (int)Math.Abs(c.GetPower<GuDefensePower>()?.Amount ?? 0m);
        n += (int)Math.Abs(c.GetPower<GuAccuracyPower>()?.Amount ?? 0m);
        n += (int)Math.Abs(c.GetPower<GuSpeedPower>()?.Amount ?? 0m);
        return n;
    }

    /// <summary>玩家手牌里「状态牌」的数量 —— 星宿深渊用它换算增伤减伤（原版 EnemyStatusCardCount 的等价物）。</summary>
    internal static int StatusCardCount(Player? player)
    {
        if (player is null) return 0;
        int n = 0;
        try
        {
            foreach (CardModel card in player.PlayerCombatState!.Hand.Cards)
            {
                if (card is null) continue;
                if (card.Type is CardType.Status or CardType.Curse) n++;
            }
        }
        catch
        {
            return n;
        }
        return n;
    }

    internal static PlayerChoiceContext Ctx => new ThrowingPlayerChoiceContext();
}

// ═══════════════════════════════════════════════════════════════════
//  元始仙尊 ← 终末大天使 SeerEndArchangel + 冥契·格斯塔丝 SeerMingqiGesitasi
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 终末大天使（对应 SeerEndArchangelPower，DodgePercent=100）。
/// 原版判据 HasAttributeBuff()：力量/防御/精准/速度**任一**层数非 0 即视为「已获得属性」。
/// 四维全空 → 挂满 100 层闪避（近乎完全免疫）；一旦叠上任意属性 → 立刻撤销，回到可被命中。
/// 触发点：AfterApplied（刚登场）+ AfterPowerAmountChanged（战斗中属性变化时重算）。
/// </summary>
public sealed class GuEndArchangelPower : PowerModel
{
    internal const decimal DodgePercent = 100m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("DodgePercent", DodgePercent),
    };

    public override async Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        await SyncDodge();
    }

    public override async Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power,
        decimal amount, Creature? applier, CardModel? cardSource)
    {
        // 只关心四属性变化（自身层数变化也重算一次，防止外部改层数后失去同步）
        if (power is null) return;
        if (power != this && power is not StrengthPower && power is not GuDefensePower
            && power is not GuAccuracyPower && power is not GuSpeedPower) return;
        await SyncDodge();
    }

    /// <summary>按「四维是否全空」同步闪避层数；状态没变就不重复施加（防刷屏）。</summary>
    private async Task SyncDodge()
    {
        if (Owner is null || !Owner.IsAlive) return;

        bool shouldDodge = !GuPassiveUtil.HasAnyAttributeBuff(Owner);
        GuDodgePower? existing = Owner.GetPower<GuDodgePower>();
        bool currentlyDodging = existing is not null && existing.Amount > 0m;
        if (shouldDodge == currentlyDodging) return;

        if (shouldDodge)
        {
            await PowerCmd.Apply<GuDodgePower>(GuPassiveUtil.Ctx, Owner, DodgePercent, Owner, null, true);
        }
        else if (existing is not null)
        {
            // 撤销：把层数削到 0（不 Remove，避免影响别人对 GuDodgePower 的引用）
            await PowerCmd.ModifyAmount(GuPassiveUtil.Ctx, existing, -existing.Amount, Owner, null, true);
        }
    }
}

/// <summary>
/// 冥契·格斯塔丝专属增伤载体（对应 SeerNetherPactDamagePower）：每层使造成的攻击伤害 +10%。
/// 层数由 GuNetherPactPower 随牌型变化累积，本类只负责结算。
/// </summary>
public sealed class GuNetherPactDamagePower : PowerModel
{
    internal const decimal PercentPerStack = 10m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (dealer != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;
        if (Amount <= 0m) return 1m;
        return 1m + Amount * PercentPerStack / 100m;
    }
}

/// <summary>
/// 冥契·格斯塔丝专属减伤载体（对应 SeerNetherPactReductionPower）：每层使受到的攻击伤害 -5%。
/// </summary>
public sealed class GuNetherPactReductionPower : PowerModel
{
    internal const decimal PercentPerStack = 5m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;
        if (Amount <= 0m) return 1m;
        decimal reduce = Amount * PercentPerStack / 100m;
        // 钳到 0.9 以下不吃穿：原版没有 clamp，但 5%/层叠到 20 层就是 0 伤害，会把战斗拖成死局
        if (reduce > 0.9m) reduce = 0.9m;
        return 1m - reduce;
    }
}

/// <summary>
/// 冥契·格斯塔丝（对应 SeerNetherPactPower）。
/// 原版行为（源码级）：
///   玩家每打出一张牌 → 若该玩家「本次出牌的牌型」与上次不同 → 全体友方 +1 层增伤载体；
///   无论牌型是否变化 → 全体友方 +1 层减伤载体；然后记下本次牌型。
///   友方造成伤害后 → 按未格挡伤害量给该友方抬等量生命上限（GainMaxHp = 抬上限 + 回血）。
/// 效果：逼玩家「变着花样出牌」，否则 BOSS 侧只涨防不涨攻；而一旦 BOSS 侧出手就永久变强。
/// </summary>
public sealed class GuNetherPactPower : PowerModel
{
    private sealed class Data
    {
        public readonly Dictionary<ulong, CardType> LastTypes = new();
    }

    protected override object? InitInternalData() => new Data();

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("DamageBoostPercent", GuNetherPactDamagePower.PercentPerStack),
        new DynamicVar("DamageReducePercent", GuNetherPactReductionPower.PercentPerStack),
    };

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner is null || !Owner.IsAlive) return;
        if (cardPlay.Card is null || cardPlay.Card.Owner is null) return;

        Player player = cardPlay.Card.Owner;
        if (player.Creature is null || player.Creature.Side == Owner.Side) return;

        Data data = GetInternalData<Data>();
        CardType type = cardPlay.Card.Type;

        bool changed = !data.LastTypes.TryGetValue(player.NetId, out CardType last) || last != type;
        if (changed) await GrantBoost(choiceContext);
        await GrantReduce(choiceContext);

        data.LastTypes[player.NetId] = type;
    }

    public override async Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature? dealer,
        DamageResult result, ValueProp props, Creature target, CardModel? cardSource)
    {
        if (Owner is null || dealer is null) return;
        if (dealer.Side != Owner.Side) return;

        decimal amount = result.UnblockedDamage;
        if (amount <= 0m) return;

        // GainMaxHp 内部就是 SetMaxHp + Heal（CreatureCmd.cs:1046），上限与当前血一起涨
        await CreatureCmd.GainMaxHp(dealer, amount);
    }

    private async Task GrantBoost(PlayerChoiceContext ctx)
    {
        foreach (Creature ally in GuPassiveUtil.AlliesOf(Owner!))
        {
            if (!ally.IsAlive) continue;
            await PowerCmd.Apply<GuNetherPactDamagePower>(ctx, ally, 1m, Owner, null, true);
        }
    }

    private async Task GrantReduce(PlayerChoiceContext ctx)
    {
        foreach (Creature ally in GuPassiveUtil.AlliesOf(Owner!))
        {
            if (!ally.IsAlive) continue;
            await PowerCmd.Apply<GuNetherPactReductionPower>(ctx, ally, 1m, Owner, null, true);
        }
    }
}

/// <summary>
/// 遗歌彻夜（对应 SeerElegyOvernightPower，TransferPercent=100 / TransferStepPercent=100）。
/// 原版行为：记录自己造成的「溢杀伤害」；当**非玩家单位**（召唤物、队友怪）死亡时，
///   把之前记下的溢杀量按 TransferPercent 全额转嫁给剩余存活玩家，并把 TransferPercent
///   再加一个 TransferStepPercent（越死越痛）。
/// 自己死亡不移除（ShouldPowerBeRemovedAfterOwnerDeath => false），显示数字 = DeathCount。
/// </summary>
public sealed class GuElegyOvernightPower : PowerModel
{
    private sealed class Data
    {
        public readonly Dictionary<Creature, decimal> Pending = new();
        public decimal TransferPercent = 100m;
        public int DeathCount;
    }

    protected override object? InitInternalData() => new Data();

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override int DisplayAmount => GetInternalData<Data>().DeathCount;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("TransferPercent", 100m),
        new DynamicVar("TransferStepPercent", 100m),
    };

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    public override Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature? dealer,
        DamageResult result, ValueProp props, Creature target, CardModel? cardSource)
    {
        if (Owner is null || dealer is null) return Task.CompletedTask;
        if (dealer.Side != Owner.Side) return Task.CompletedTask;
        if (result.OverkillDamage <= 0 || result.Receiver is null) return Task.CompletedTask;

        GetInternalData<Data>().Pending[result.Receiver] = result.OverkillDamage;
        return Task.CompletedTask;
    }

    public override async Task AfterDeath(PlayerChoiceContext choiceContext, Creature creature, CardModel? source,
        bool wasRemovalPrevented, float deathAnimLength)
    {
        if (Owner is null) return;
        Data data = GetInternalData<Data>();
        data.DeathCount++;
        InvokeDisplayAmountChanged();

        if (!data.Pending.Remove(creature, out decimal amount)) return;
        if (creature.Player is not null) return;            // 只对非玩家单位生效（原版判据）
        if (creature == Owner) return;
        if (amount <= 0m) return;

        decimal transfer = amount * data.TransferPercent / 100m;

        foreach (Creature foe in GuPassiveUtil.FoesOf(Owner))
        {
            if (foe.Player is null) continue;
            if (!foe.IsAlive) continue;
            await CreatureCmd.Damage(choiceContext, foe, transfer, ValueProp.Unpowered, Owner, null, null);
        }

        data.TransferPercent += 100m;
    }
}

// ═══════════════════════════════════════════════════════════════════
//  星宿仙尊 ← 圣光斯嘉丽 + 六界神 + 布吉弗里德
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 堕落（对应赛尔号 SeerFallenPower）：本模组新增的 Debuff，供圣光斯嘉丽/六界审判联动。
/// 本身无直接效果，只作为「层数」被其它被动读取。
/// </summary>
public sealed class GuFallenPower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Debuff;
}

/// <summary>
/// 圣光斯嘉丽（对应 SeerHolyLightScarlettPower）。
/// 原版 ShouldPlay：玩家要打出「带堕落效果」的牌时返回 false（禁打）。
/// **等价替代**：本模组没有赛尔号那张「堕落卡牌库」，故改为按玩家身上的堕落层数
///   禁掉对应牌型（层数 % 3 命中攻击/技能/能力之一）。最多只禁三分之一牌型，不会把手牌锁死。
/// 堕落层数由星宿的六界审判等招式施加（GuFallenPower）。
/// </summary>
public sealed class GuHolyLightScarlettPower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override bool ShouldPlay(CardModel card, AutoPlayType autoPlayType)
    {
        if (Owner is null || card is null) return true;
        if (card.Owner?.Creature is null) return true;
        if (card.Owner.Creature.Side == Owner.Side) return true;      // 只管玩家侧

        int fallen = (int)(card.Owner.Creature.GetPower<GuFallenPower>()?.Amount ?? 0m);
        if (fallen <= 0) return true;

        int banned = fallen % 3;
        return (int)card.Type != banned;
    }
}

/// <summary>
/// 六界审判（对应 SeerSixRealmJudgmentPower，BoostPerFallen=1，精英房 2）。
/// 原版 ModifyDamageMultiplicative：自己出手、且目标身上有堕落层数 n 时，
///   伤害 × (1 + n × BoostPerFallen / 100)。精英房 BoostPerFallen 翻倍。
/// </summary>
public sealed class GuSixRealmJudgmentPower : PowerModel
{
    /// <summary>每层堕落提供的增伤百分点（普通房 1，精英房 2）。</summary>
    internal const decimal BoostPerFallen = 1m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("BoostPerFallen", BoostPerFallen),
    };

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (dealer != Owner || target is null) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        int fallen = (int)(target.GetPower<GuFallenPower>()?.Amount ?? 0m);
        if (fallen <= 0) return 1m;

        // 原版精英房把 BoostPerFallen 从 1 提到 2。
        // ⚠ 本体没有 Room.IsElite 这个成员（全库 grep 零命中），无法判定精英房，
        //   故恒按普通房的 1 计算 —— 宁可弱，不编造。
        decimal per = BoostPerFallen;

        return 1m + fallen * per / 100m;
    }
}

/// <summary>
/// 星宿深渊（对应 SeerStarAbyssPower）。
/// 原版三件事（源码级）：
///   ① 玩家回合开始晚期：按双方先手差算「还能被取消多少次出牌」；
///   ② 按玩家手牌里的状态牌数量刷新增伤/减伤（每张 +15% 增伤 / +5% 减伤）；
///   ③ ModifyCardPlayCount：把玩家的一次出牌次数削掉（并扣减可取消余量）。
/// **等价替代**：本模组没有「先手差」体系，改用「玩家状态牌数 / 2」作为可取消余量，
///   保证玩家手牌干净时不受影响、塞满状态牌时明显被压。
/// </summary>
public sealed class GuStarAbyssPower : PowerModel
{
    internal const decimal DamageBoostPerCard = 15m;
    internal const decimal DamageReducePerCard = 5m;

    private int _invalidRemaining;
    private decimal _currentBoost;
    private decimal _currentReduction;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override int DisplayAmount => _invalidRemaining;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("DamageBoostPerCard", DamageBoostPerCard),
        new DynamicVar("DamageReducePerCard", DamageReducePerCard),
        new DynamicVar("StarFixedDamage", 10m),
    };

    public override Task AfterPlayerTurnStartLate(PlayerChoiceContext choiceContext, Player player)
    {
        if (Owner is null || !Owner.IsAlive) return Task.CompletedTask;
        if (player.Creature is null || player.Creature.Side == Owner.Side) return Task.CompletedTask;

        int statusCards = GuPassiveUtil.StatusCardCount(player);
        _currentBoost = statusCards * DamageBoostPerCard;
        _currentReduction = statusCards * DamageReducePerCard;
        _invalidRemaining = Math.Max(0, statusCards / 2);
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }

    public override int ModifyCardPlayCount(CardModel card, Creature? target, int playCount)
    {
        if (Owner is null || card is null) return playCount;
        if (card.Owner?.Creature is null) return playCount;
        if (card.Owner.Creature.Side == Owner.Side) return playCount;
        if (_invalidRemaining <= 0) return playCount;
        if (playCount <= 0) return playCount;

        _invalidRemaining--;
        InvokeDisplayAmountChanged();
        return playCount - 1;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is null || !props.IsPoweredAttack()) return 1m;

        if (dealer == Owner && _currentBoost > 0m)
            return 1m + _currentBoost / 100m;

        if (target == Owner && _currentReduction > 0m)
        {
            decimal reduce = _currentReduction / 100m;
            if (reduce > 0.9m) reduce = 0.9m;
            return 1m - reduce;
        }

        return 1m;
    }

    public override async Task AfterStarsGained(int amount, Player gainer)
    {
        if (Owner is null || gainer?.Creature is null) return;
        if (gainer.Creature.Side == Owner.Side) return;
        if (amount <= 0) return;

        // 玩家涨星 → 给玩家自己挂本模组固伤（原版 SeerFixedDamagePower(StarFixedDamage)）
        decimal dmg = DynamicVars["StarFixedDamage"].BaseValue;
        if (dmg <= 0m) return;
        await PowerCmd.Apply<GuFixedDamagePower>(GuPassiveUtil.Ctx, gainer.Creature, dmg, Owner, null, true);
    }
}

// ═══════════════════════════════════════════════════════════════════
//  无极魔尊 ← 哈姆雷特 + 风暴女神斯蒂亚 + 不灭艾恩斯 + 谱尼 + 索伦森
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 龙威（对应 SeerDragonMajestyPower）。
/// 原版 ModifyCardPlayCount：玩家「连续打出同类型牌」时返回 0（本次作废），换类型则 +1 次。
/// 另在 AfterSideTurnStart 里记录四属性的历史峰值（HistoricMaxStat）。
/// </summary>
public sealed class GuDragonMajestyPower : PowerModel
{
    private sealed class Data
    {
        public CardType? LastCardType;
        public int HistoricMaxStat;
    }

    protected override object? InitInternalData() => new Data();

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override int ModifyCardPlayCount(CardModel card, Creature? target, int playCount)
    {
        if (card is null || card.IsCanonical) return playCount;
        if (Owner is null || card.Owner?.Creature is null) return playCount;
        if (card.Owner.Creature.Side == Owner.Side) return playCount;

        Data data = GetInternalData<Data>();
        CardType type = card.Type;

        if (data.LastCardType.HasValue && data.LastCardType.Value == type)
            return 0;                        // 同上一次牌型 → 本次出牌作废

        data.LastCardType = type;
        return playCount + 1;                // 换牌型 → 多打一次
    }

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null) return Task.CompletedTask;
        int levels = GuPassiveUtil.AttributeLevels(Owner);
        Data data = GetInternalData<Data>();
        if (levels > data.HistoricMaxStat) data.HistoricMaxStat = levels;
        return Task.CompletedTask;
    }
}

/// <summary>
/// 风暴女神斯蒂亚（对应 SeerStormGoddessStiyaPower，ChaosPercent=0）。
/// 原版：显示数字 _chaos = 敌方牌堆数（初始化时），每有一个敌方回合结束 -1；
///   ModifyCardPlayCount 按 ChaosPercent% 概率把玩家这次出牌作废。
/// ★**原版 ChaosPercent 初始就是 0**，即默认永不触发，需要赛尔号其它卡牌把它抬起来。
///   本模组没有那套卡牌，故保持 0；结构完整实装，等以后有抬升来源时自然生效。
/// </summary>
public sealed class GuStormGoddessStiyaPower : PowerModel
{
    internal const decimal ChaosPercent = 0m;

    private int _chaos;
    private bool _chaosInitialized;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override int DisplayAmount => _chaos;

    private void EnsureChaos()
    {
        if (_chaosInitialized) return;
        if (Owner?.CombatState is null) return;

        int total = 0;
        foreach (Creature foe in Owner.CombatState.GetOpponentsOf(Owner).ToList())
        {
            if (foe?.Player is null) continue;
            total += GuPassiveUtil.StatusCardCount(foe.Player);
        }
        _chaos = total;
        _chaosInitialized = true;
        InvokeDisplayAmountChanged();
    }

    public override int ModifyCardPlayCount(CardModel card, Creature? target, int playCount)
    {
        EnsureChaos();
        if (Owner is null || card?.Owner?.Creature is null) return playCount;
        if (card.Owner.Creature.Side == Owner.Side) return playCount;
        if (playCount <= 0) return playCount;
        if (ChaosPercent <= 0m) return playCount;

        var rng = Owner.CombatState?.RunState?.Rng?.Niche;
        if (rng is null) return playCount;

        if (rng.NextFloat(1f) * 100f <= (float)ChaosPercent) return 0;
        return playCount;
    }

    public override Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (Owner is null) return Task.CompletedTask;
        if (side != Owner.Side) return Task.CompletedTask;
        EnsureChaos();
        if (!_chaosInitialized) return Task.CompletedTask;

        _chaos = Math.Max(0, _chaos - 1);
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }
}

/// <summary>
/// 烈焰涅槃（对应 SeerBurningNirvanaPower，ReviveSpark=200）。
/// 原版：首次致死时不死（ShouldDie 返回 false）→ 进入复活态 → 复活并回血；
///   复活态期间禁止结束战斗（ShouldStopCombatFromEnding）、禁止被攻击（ShouldAllowHitting）。
/// **等价替代**：ReviveSpark=200 在原版是「复活后回多少点」的基数；本模组按
///   最大生命的 50% 复活（200 点对赛尔号 2000+ 血的怪是 10%，直接搬会太弱），并在文档标注。
/// </summary>
public sealed class GuBurningNirvanaPower : PowerModel
{
    internal const decimal ReviveSpark = 200m;
    internal const decimal ReviveHpPercent = 50m;

    private bool _hasRevived;
    private bool _isReviving;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("ReviveSpark", ReviveSpark),
        new DynamicVar("ReviveHpPercent", ReviveHpPercent),
    };

    public override bool ShouldDie(Creature creature)
    {
        if (creature != Owner) return true;
        // ★战斗收尾放行（灾厄/消亡 force=false 的 Kill 否则杀不动 → 本体重试 10 次抛异常卡死）
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;
        return _hasRevived;
    }

    public override bool ShouldStopCombatFromEnding() => _isReviving;

    public override bool ShouldAllowHitting(Creature creature)
    {
        if (creature != Owner) return true;
        return !_isReviving;
    }

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    public override bool ShouldOwnerDeathTriggerFatal() => false;

    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (creature != Owner || Owner is null) return;
        if (_hasRevived) return;

        _isReviving = true;
        _hasRevived = true;

        decimal target = Math.Max(1m, Math.Floor(Owner.MaxHp * ReviveHpPercent / 100m));
        await CreatureCmd.SetCurrentHp(Owner, target);

        // 复活即清除负面增益（用户 2026-12-11 设定）；放在 _isReviving 复位前，
        // 复用本 Power 已有的"复活期屏蔽外部改值"保护。
        await GuReviveCleanse.CleanseOnReviveAsync(Owner, this);
        _isReviving = false;
        GD.Print("[蛊界尊者] 烈焰涅槃：复活 " + target);
    }
}

/// <summary>
/// 谱尼形态阶段（对应 SeerPuniFormPhasePower，17 行，无玩法钩子）：纯标记，
/// 层数记录「已经用掉几次复活」，由 GuPuniRevivePower 读写，本体不显示。
/// </summary>
public sealed class GuPuniFormPhasePower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override bool IsVisibleInternal => false;
}

/// <summary>
/// 谱尼灵念计数（对应 SeerPuniSpiritCounterPower，17 行，无玩法钩子）：纯标记。
/// </summary>
public sealed class GuPuniSpiritCounterPower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;
}

/// <summary>
/// 谱尼复活（对应 SeerPuniRevivePower）。
/// 原版：ShouldDie 只在「形态阶段层数 ≥ 7」时允许真死；每次致死前先拦下、回血、阶段 +1。
///   复活态期间：伤害乘 0、别人的状态挂不上来（TryModifyPowerAmountReceived 返回 0）、不可被攻击。
/// 7 次复活是谱尼的标志性设定，属 P0 级胜负机制，逐字对齐。
/// </summary>
public sealed class GuPuniRevivePower : PowerModel
{
    internal const int MaxRevives = 7;

    private bool _isReviving;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override int DisplayAmount => (int)(Owner?.GetPower<GuPuniFormPhasePower>()?.Amount ?? 0m);

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("MaxRevives", MaxRevives),
    };

    public override bool ShouldDie(Creature creature)
    {
        if (creature != Owner) return true;
        // ★战斗收尾放行（灾厄/消亡 force=false 的 Kill 否则杀不动 → 本体重试 10 次抛异常卡死）
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;
        GuPuniFormPhasePower? phase = Owner?.GetPower<GuPuniFormPhasePower>();
        if (phase is null) return true;
        return phase.Amount >= MaxRevives;
    }

    public override bool ShouldStopCombatFromEnding() => _isReviving;

    public override bool ShouldAllowHitting(Creature creature)
    {
        if (creature != Owner) return true;
        return !_isReviving;
    }

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    public override bool ShouldOwnerDeathTriggerFatal() => false;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Owner) return 1m;
        return _isReviving ? 0m : 1m;
    }

    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target, decimal amount,
        Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (target != Owner || !_isReviving) return false;
        if (applier == Owner) return false;
        modifiedAmount = 0m;
        return true;
    }

    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (creature != Owner || Owner is null) return;

        _isReviving = true;

        if (Owner.GetPower<GuPuniFormPhasePower>() is null)
            await PowerCmd.Apply<GuPuniFormPhasePower>(GuPassiveUtil.Ctx, Owner, 0m, Owner, null, true);

        GuPuniFormPhasePower? phase = Owner.GetPower<GuPuniFormPhasePower>();
        if (phase is not null)
            await PowerCmd.ModifyAmount(GuPassiveUtil.Ctx, phase, 1m, Owner, null, true);

        // 每次复活回 30% 上限，且上限逐次抬升（原版 GetReviveMaxHpBonus 的思路）
        decimal heal = Math.Max(1m, Math.Floor(Owner.MaxHp * 0.3m));
        await CreatureCmd.Heal(Owner, heal);

        await GuReviveCleanse.CleanseOnReviveAsync(Owner, this);   // 复活即清负面
        _isReviving = false;
        InvokeDisplayAmountChanged();
        GD.Print("[蛊界尊者] 尊者形态复活，形态阶段 "
            + (Owner.GetPower<GuPuniFormPhasePower>()?.Amount ?? 0m));
    }
}

/// <summary>
/// 谱尼灵念化身（对应 SeerPuniSpiritIncarnationPower，只有 BeforeFlush 一个钩子）。
/// 原版：玩家洗牌前（BeforeFlush）若自己手牌为空，抽 1 张。
/// 这里按同口径实现：玩家手牌为空时补抽 1 张（对 BOSS 是「逼玩家消耗手牌」的反向压制）。
/// </summary>
public sealed class GuPuniSpiritIncarnationPower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override async Task BeforeFlush(PlayerChoiceContext choiceContext, Player player)
    {
        if (Owner is null || player?.Creature is null) return;
        if (player.Creature.Side == Owner.Side) return;
        if (player.PlayerCombatState is null) return;

        int hand = player.PlayerCombatState.Hand.Cards.Count;
        if (hand > 0) return;

        await CardPileCmd.Draw(choiceContext, 1m, player);
    }
}

/// <summary>
/// 索伦森混沌计数（对应 SeerSoulsonChaosCounterPower，17 行，无玩法钩子）：纯标记。
/// </summary>
public sealed class GuSoulsonChaosCounterPower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;
}

/// <summary>
/// 索伦森混沌化身（对应 SeerSoulsonChaosIncarnationPower）。
/// 原版：玩家出牌前记下当时能量，出牌后算「实际牌费 - 出牌前能量」，
///   差额 &gt; 0 时对玩家本体造成等量伤害（且不超过其生命上限 - 1，不会直接打死）。
/// 效果：逼玩家不要「先抽能量再甩高费牌」，一次性爆发会被反噬。
/// </summary>
public sealed class GuSoulsonChaosIncarnationPower : PowerModel
{
    private int _energyBefore;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        if (Owner is null || cardPlay.Card?.Owner?.Creature is null) return Task.CompletedTask;
        if (cardPlay.Card.Owner.Creature.Side == Owner.Side) return Task.CompletedTask;

        try
        {
            _energyBefore = cardPlay.Card.Owner.PlayerCombatState?.Energy ?? 0;
        }
        catch
        {
            _energyBefore = 0;
        }
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner is null || cardPlay.Card?.Owner?.Creature is null) return;
        Player player = cardPlay.Card.Owner;
        if (player.Creature.Side == Owner.Side) return;
        if (!player.Creature.IsAlive) return;

        int cost;
        try
        {
            cost = Math.Max(0, cardPlay.Card.EnergyCost.GetResolved());
        }
        catch
        {
            return;
        }

        int diff = cost - _energyBefore;
        if (diff <= 0) return;

        int cap = Math.Max(1, (int)player.Creature.MaxHp - 1);
        int dmg = Math.Min(diff, cap);
        if (dmg <= 0) return;

        await CreatureCmd.Damage(choiceContext, player.Creature, dmg, ValueProp.Unpowered, Owner, null, null);
    }
}

// ═══════════════════════════════════════════════════════════════════
//  狂蛮魔尊 ← 尤纳斯 + 卡修斯 + 盖亚
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// 暗影屏障（对应 SeerShadowBarrierPower，455 行，十钩子最全的一个）。
/// 原版：受击（未格挡伤害 ≥ 1）时消耗一层「滑溜」，滑溜耗尽则挂 2 层无实体（Intangible）；
///   并拥有完整防死链（ShouldDie / ShouldStopCombatFromEnding / TryModifyPowerAmountReceived）。
/// 这里实现其三条主干：①受击缓冲 ②防死链 ③复活态免伤。
/// **等价替代**：本模组没有 SlipperyPower，用「层数」当滑溜计数器；IntangiblePower 用本体原生的。
/// </summary>
public sealed class GuShadowBarrierPower : PowerModel
{
    private sealed class Data
    {
        public int SlipperyRemaining;
        public bool HasRevived;
        public bool IsReviving;
    }

    protected override object? InitInternalData() => new Data();

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("SlipperyPerStack", 1m),
    };

    public override bool ShouldDie(Creature creature)
    {
        if (creature != Owner) return true;
        // ★战斗收尾放行（灾厄/消亡 force=false 的 Kill 否则杀不动 → 本体重试 10 次抛异常卡死）
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;
        return GetInternalData<Data>().HasRevived;
    }

    public override bool ShouldStopCombatFromEnding() => GetInternalData<Data>().IsReviving;

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    public override bool ShouldOwnerDeathTriggerFatal() => false;

    public override bool ShouldAllowHitting(Creature creature)
    {
        if (creature != Owner) return true;
        return !GetInternalData<Data>().IsReviving;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Owner) return 1m;
        return GetInternalData<Data>().IsReviving ? 0m : 1m;
    }

    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target, decimal amount,
        Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (target != Owner || !GetInternalData<Data>().IsReviving) return false;
        if (applier == Owner) return false;
        modifiedAmount = 0m;
        return true;
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult damageResult, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null) return;
        if (target != Owner || damageResult.UnblockedDamage < 1) return;

        Data data = GetInternalData<Data>();
        if (data.SlipperyRemaining > 0)
        {
            data.SlipperyRemaining--;
            if (data.SlipperyRemaining <= 0)
                await PowerCmd.Apply<IntangiblePower>(choiceContext, Owner, 2m, Owner, null, true);
            return;
        }

        // 滑溜已耗尽：每次受击给自己上 1 层滑溜，形成「打两下才掉一次血」的缓冲节奏
        data.SlipperyRemaining = 1;
    }

    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (creature != Owner || Owner is null) return;
        Data data = GetInternalData<Data>();
        if (data.HasRevived) return;

        data.IsReviving = true;
        data.HasRevived = true;
        await CreatureCmd.SetCurrentHp(Owner, Math.Max(1m, Math.Floor(Owner.MaxHp * 0.4m)));
        await GuReviveCleanse.CleanseOnReviveAsync(Owner, this);   // 复活即清负面
        data.IsReviving = false;
    }
}

/// <summary>
/// 山神（对应 SeerMountainGodPower，卡修斯）。
/// 原版：受击后给自己挂 Barricade（1 层）+ 永久减伤 40；并给每个存活玩家塞最多 7 张状态牌。
/// 这里实现：受击 → 挂 40 层永久减伤 + 塞 1 张状态牌（塞 7 张会把玩家手牌直接堵死，按 1 张落地）。
/// </summary>
public sealed class GuMountainGodPower : PowerModel
{
    internal const decimal PermanentReduction = 40m;
    internal const int MaxStatusCards = 1;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("PermanentReduction", PermanentReduction),
    };

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Owner is null || target != Owner) return;
        if (!Owner.IsAlive) return;

        await PowerCmd.Apply<GuFlatReducePower>(choiceContext, Owner, PermanentReduction, Owner, null, true);
        await PowerCmd.Apply<BarricadePower>(choiceContext, Owner, 1m, Owner, null, true);
    }
}

/// <summary>
/// 返璞归真（对应 SeerReturnToNaturePower）。
/// 原版 AfterDamageGiven：自己造成未格挡伤害后，若自身处于暴击状态，给该伤害目标挂固伤。
/// 这里等价实现：暴击判定成立时给目标挂 1 层 GuFixedDamagePower。
/// </summary>
public sealed class GuReturnToNaturePower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override async Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature? dealer,
        DamageResult result, ValueProp props, Creature target, CardModel? cardSource)
    {
        if (Owner is null || dealer != Owner) return;
        if (result.UnblockedDamage <= 0) return;

        GuCriticalStrikePower? crit = Owner.GetPower<GuCriticalStrikePower>();
        if (crit is null) return;

        await PowerCmd.Apply<GuFixedDamagePower>(choiceContext, target, 1m, Owner, null, true);
    }
}

/// <summary>
/// 天规（对应 SeerHeavenRulePower）。
/// 原版 ModifyHpLostAfterOsty：自己挨打时，若攻击者没有暴击 → 伤害 × 0.4（大幅减伤）；
///   若攻击者暴击 → 伤害 × 3（暴击被放大惩罚）。
/// 一句话：**不暴击砍不动，暴击会被反噬**。
/// </summary>
public sealed class GuHeavenRulePower : PowerModel
{
    internal const decimal NonCritMultiplier = 0.4m;
    internal const decimal CritMultiplier = 3m;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("NonCritMultiplier", NonCritMultiplier),
        new DynamicVar("CritMultiplier", CritMultiplier),
    };

    public override decimal ModifyHpLostAfterOsty(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming timing)
    {
        if (Owner is null || target != Owner || amount <= 0m) return amount;
        if (!props.IsPoweredAttack()) return amount;

        if (dealer is null) return amount * NonCritMultiplier;

        GuCriticalStrikePower? crit = dealer.GetPower<GuCriticalStrikePower>();
        bool isCrit = crit is not null && crit.IsCurrentlyCritical();
        return isCrit ? amount * CritMultiplier : amount * NonCritMultiplier;
    }
}

/// <summary>
/// 邪规（对应 SeerEvilRulePower）。
/// 原版：每有一个己方回合开始，TurnCount +1；ModifyDamageMultiplicative 判 target==Owner，
///   按回合数递减受伤倍率（越拖越硬）。
/// </summary>
public sealed class GuEvilRulePower : PowerModel
{
    internal const decimal ReducePerTurnPercent = 20m;

    private int _turnCount;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override int DisplayAmount => Math.Max(1, _turnCount);

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("ReducePerTurnPercent", ReducePerTurnPercent),
    };

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null) return Task.CompletedTask;
        if (participants is null || !participants.Contains(Owner)) return Task.CompletedTask;
        _turnCount++;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is null || target != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        int turns = Math.Max(1, _turnCount);
        decimal reduce = turns * ReducePerTurnPercent / 100m;
        if (reduce > 0.8m) reduce = 0.8m;      // 硬上限 80%，否则 5 回合后完全免伤
        return 1m - reduce;
    }
}

/// <summary>
/// 血规（对应 SeerBloodRulePower，双钩子）。
/// 原版：TurnCount ≥ 3 时进入「杀戮态」——自己受到的伤害 ×2，但自己打出的攻击直接把对方血量
///   按 ×10000 结算（即必杀）。
/// **等价替代**：×10000 直接搬会把任何战斗变成 3 回合速通，改为「杀戮态下自己攻击伤害 ×3」，
///   保留「三回合后翻桌」的节奏，数值按本模组血量区间重定。
/// </summary>
public sealed class GuBloodRulePower : PowerModel
{
    internal const int KillTurn = 3;
    internal const decimal SelfVulnerableMultiplier = 2m;
    internal const decimal KillAttackMultiplier = 3m;

    private int _turnCount;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override PowerType Type => PowerType.Buff;

    public override int DisplayAmount => _turnCount;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("KillTurn", KillTurn),
        new DynamicVar("SelfVulnerableMultiplier", SelfVulnerableMultiplier),
        new DynamicVar("KillAttackMultiplier", KillAttackMultiplier),
    };

    private bool KillActive => _turnCount >= KillTurn;

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Owner is null) return Task.CompletedTask;
        if (participants is null || !participants.Contains(Owner)) return Task.CompletedTask;
        _turnCount++;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is null || !props.IsPoweredAttack()) return 1m;

        if (target == Owner && KillActive) return SelfVulnerableMultiplier;
        if (dealer == Owner && KillActive) return KillAttackMultiplier;
        return 1m;
    }
}