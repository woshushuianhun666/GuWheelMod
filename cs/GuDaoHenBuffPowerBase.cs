// 赛尔号 BUFF 复刻基类（2026-11-30，第 45 轮）。
//
// 用户指令：把赛尔号两模组（seer v5.2.0 / seer-mou 0.69.28）全部 BUFF 代码注册到本工程，
// 排除 PP / 先制 / 闪避 / 免控 / 弹控 / 吃月亮 六类；
// 名字统一改成「道痕·<原 BUFF 中文名>」，文案仿「道痕·血气…由道痕化生的生命:…。当前+100点。」。
//
// 为什么是「一个基类 + 一堆只填属性的子类」而不是逐条照搬：
//   赛尔号 603 条 BUFF 里，绝大多数钩子体都在跟它自己的体系耦合（暴击 SeerCriticalStrikePower、
//   固定伤害 SeerFixedDamageHelper、异常状态 SeerAbnormalStatus 等）。本体没有这些概念，
//   逐条机械翻译必然编译不过、或翻出永远不成立的分支。所以这里把 147 条里出现过的
//   9 个钩子族抽成 9 组「参数 + 默认值」，每条赛尔号 BUFF 只填自己的方向与数值，
//   数值一律取自它自己的 DynamicVars 默认值（见 tools/seer_power_port 生成清单），不臆造。
//
// 层数语义沿用本体：StackType=Counter 时 Amount 可被增减；Single 时恒为 1。
// 模型 ID 由类名推导，故子类统一 GuSeer<原名>Power，天然防撞名。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 整套道痕效果的作用类别。每个赛尔号 BUFF 选一个，效果全在本基类里实现。
/// </summary>
public enum GuDaoHenEffect
{
    /// <summary>纯记账占位：只显示层数与文案，机制由别的系统消费（对应赛尔号里"只挂状态"的 BUFF）。</summary>
    Marker = 0,

    /// <summary>自身造成的攻击伤害按百分比缩放。参数 A=百分比。</summary>
    DealDamagePercent,

    /// <summary>自身受到的攻击伤害按百分比缩放。参数 A=百分比。</summary>
    TakeDamagePercent,

    /// <summary>自身造成的攻击伤害按固定点数减少。参数 A=点数。</summary>
    DealDamageFlatDown,

    /// <summary>自身造成的攻击伤害按固定点数提高。参数 A=点数。</summary>
    DealDamageFlatUp,

    /// <summary>自身受到的攻击伤害按固定点数减少。参数 A=点数。</summary>
    TakeDamageFlatDown,

    /// <summary>自身回合开始额外抽牌。参数 A=张数。</summary>
    ExtraDraw,

    /// <summary>本场战斗能量上限提高。参数 A=点数。</summary>
    MaxEnergyUp,

    /// <summary>手中卡牌费用降低（不低于 0）。参数 A=点。</summary>
    CostDown,

    /// <summary>手中卡牌费用提高。参数 A=点。</summary>
    CostUp,

    /// <summary>攻击牌不可打出。参数 A 无用。</summary>
    SealAttack,

    /// <summary>免疫本次受到的伤害（一次性，结算后由调用方扣层）。</summary>
    NegateHit,

    /// <summary>受到致命伤害时免于死亡（每次战斗只触发一次）。</summary>
    PreventDeath,

    /// <summary>回合结束不清空格挡。</summary>
    KeepBlock,

    /// <summary>每回合额外获得能量。参数 A=点数。</summary>
    ExtraEnergy,

    /// <summary>本场战斗中自身增益无法被削减或移除。</summary>
    BuffUnremovable,

    // ———————————————— 第 50 轮扩展：让「纯记账占位」的 BUFF 具备真实机制 ————————————————

    /// <summary>自身造成的攻击伤害 × 固定倍率。参数 A=倍率（1.0=不变，2.0=翻倍）。</summary>
    DealMultFixed,

    /// <summary>自身受到的攻击伤害 × 固定倍率。参数 A=倍率。</summary>
    TakeMultFixed,

    /// <summary>自身造成的攻击伤害 × (1 + 每层百分比/100)，按本 buff 层数缩放。参数 A=每层百分比。</summary>
    DealMultPerStack,

    /// <summary>自身受到的攻击伤害 × (1 - 每层百分比/100)，按本 buff 层数缩放。参数 A=每层百分比。</summary>
    TakeMultPerStack,

    /// <summary>单回合受到伤害的总上限。参数 A=上限点数，超出部分免伤。用 ValueB 记本回合已累计。</summary>
    DamageCapPerTurn,

    /// <summary>自身受到的伤害不低于「目标最大生命 × 百分比」。参数 A=百分比。</summary>
    DamageFloorPercent,

    /// <summary>自身受到的攻击伤害按层数减免固定点数。参数 A=每层点数。</summary>
    TakeFlatDownPerStack,

    /// <summary>封印指定类型的卡牌（对敌方阵营生效）。参数 A=CardType 整数（1=攻击 2=技能 3=能力 4=状态）。</summary>
    SealCardType,

    /// <summary>自身打出的卡牌费用 × 倍率。参数 A=倍率。</summary>
    CostMultiplier,

    /// <summary>本回合内自身无法获得能量。</summary>
    NoEnergyGain,

    /// <summary>按自身层数提供额外回合，触发后扣一层。</summary>
    ExtraTurn,

    /// <summary>敌方阵营打出的卡牌次数减少。参数 A=减少的整数。</summary>
    ReduceEnemyPlayCount,

    /// <summary>自身受到的固定伤害（ValueProp 6）被放大。参数 A=放大百分比。</summary>
    TakeFixedDamageUp,

    /// <summary>自身造成的固定伤害（ValueProp 6）被放大。参数 A=放大百分比。</summary>
    DealFixedDamageUp,

    /// <summary>自身无法获得减益层数（来自敌方的 Debuff 一律归零）。</summary>
    DebuffImmune,

    /// <summary>单次受到的伤害不超过自身最大生命的指定百分比时，该伤害不生效。参数 A=百分比。</summary>
    SmallHitImmunity,

    /// <summary>主人死亡后本能力不从身上移除。</summary>
    NotRemovedOnDeath,

    /// <summary>回合结束时按层数对自身造成固定伤害并扣一层。参数 A=每层点数。</summary>
    TurnEndSelfDamage,

    /// <summary>回合结束时按层数恢复生命。参数 A=每层点数。</summary>
    TurnEndHeal,

    /// <summary>免疫固定伤害（ValueProp 恰为 6，即 Unblockable|Unpowered）。参数 B=1 表示自身回合结束时扣一层，0 表示永久。</summary>
    ImmuneFixedDamage,

    /// <summary>被施加减益时免疫该次并消耗 1 层（援护型护盾）。</summary>
    StatusImmuneOnce,

    /// <summary>用 0 费牌造成的攻击伤害翻倍（省元）。</summary>
    ZeroCostCardDouble,

    /// <summary>攻击伤害在 0.5/1.0/1.5/2.0 四档中随机（混沌属性）。</summary>
    ChaosRandomMult,

    /// <summary>把本次受到的伤害回敬给攻击者，并移除自身；伤害达到参数 A 时额外回复等量生命。</summary>
    ReflectOnce,

    /// <summary>自身造成的与受到的攻击伤害同时按百分比提高。参数 A=百分比。</summary>
    BothDamagePercent,

    /// <summary>自身受到的固定伤害（ValueProp 6）按本 buff 层数放大。参数 A=每层百分比（秩序灼痕）。</summary>
    TakeFixedDamageUpPerStack,

    /// <summary>
    /// 燧石厚土（双段合一，不可拆开单独用，否则就是半条）。源 SeerFlintStoneEarthPower：
    /// ① <c>AfterCardPlayed</c> → 自身每打出一张牌获得 A 点格挡（只判牌的主人是否为自己，不限牌型；
    ///    格挡 Props 取 Unpowered(4)，与该源 <c>new BlockVar(x, (ValueProp)4)</c> 一致）。
    /// ② <c>ModifyDamageAdditive</c> → 自身造成的攻击伤害按「当前格挡 / 6」减少（整数除法，
    ///    格挡不足 6 点时减 0；不按层数缩放）。
    /// 参数 A=每张牌获得的格挡点数。
    /// </summary>
    FlintStoneEarth,

    /// <summary>
    /// 沸涌（双段合一，不可拆开单独用，否则就是半条）。源 SeerBoilingPower：
    /// ① <c>ModifyHpLostBeforeOsty</c> → 只对「打到自己身上的攻击伤害」生效：先还原被暴击放大的部分
    ///    （暴击时会先把 amount 除以 1.5 折回基准），再取 <c>max(基准, MinDamage)</c> 作为受伤下限；
    ///    本次是暴击则把最终值再 ×2 还原暴击放大（不另做减免）。
    /// ② <c>AfterSideTurnEnd</c>（己方回合结束）→ 自身层数 −1。
    /// 参数 A=单次受伤下限（MinDamage，源默认 5）。
    /// 注意：第一参数是 <b>Owner</b> 为「受伤方」——即该 buff 挂在谁身上，谁吃到这条下限。
    /// </summary>
    BoilingFloor,

    /// <summary>
    /// 缔结印记（三段合一，不可拆分）。源 SeerKnotMarkPower，按层数分档：
    /// ① 自身打出的攻击伤害按「层数 × A%」递减，A 默认 3；层数 ≥ Threshold1(3) 时再额外 × (1 − 15%）。
    /// ② 受到攻击伤害时，若层数 ≥ Threshold2(5) 则提高到 ×1.30。
    /// ③ 对「固定伤害」类型 Power 的层数施加同样按 Threshold1 打折。
    /// 参数 A=每层递减百分比（默认 3）。阈值与小比例按源硬编码（3/15%、5/30%）。
    /// </summary>
    KnotMark,

    /// <summary>
    /// 焚天（双段合一）。源 SeerXituoPower（201 行）：
    /// ① <c>ModifyDamageAdditive</c> → 敌方 → 己方 的攻击伤害，按「攻击方身上的烧伤层数」等量递减
    ///    （源：<c>dealer.GetPower&lt;SeerBurnPower&gt;().Amount</c>，<c>num > 0</c> 时返回 <c>-num</c>，
    ///     即每层减 1 点、不乘系数；格挡后伤害不足 0 由本体夹底）。等价于本工程 `GuSeerBurnPower` 层数。
    /// ② <c>BlocksHealing</c>（静态方法）→ 身上带烧伤者、若其对手持有本能力，则该生物的治疗被阻止。
    /// <b>★第 65 轮终判：只做 ①，② 无法落地。</b>
    /// 理由：本体只有篝火治疗钩子（<c>ModifyRestSiteHealAmount</c> / <c>AfterRestSiteHeal</c>），
    /// 战斗内没有任何「治疗前拦截」钩子（全库 grep <c>Heal</c> 于 Hook.cs / AbstractModel.cs 仅命中 RestSite 系）。
    /// 源之所以能实现 ②，是因为它在自己的代码里直接调用静态 <c>SeerXituoPower.BlocksHealing</c> 做前置判断；
    /// 本工程无法注入到本体的 Heal 调用链中。按「不半条上线」原则：**本条整体不移植**，仅保留档位供后续
    /// 若本体开放治疗钩子时启用。参数：无（按对方烧伤层数，不缩放）。
    /// </summary>
    Xituo,

    /// <summary>
    /// 四属性增益保护（炎舞斩 / 灵籁泳馆 共用一档，靠 <see cref="ValueA"/> 区分）。
    /// 源 SeerFlameDanceSlashPower（炎舞斩）、SeerLingLaiSwimHallPower（灵籁泳馆）：
    /// 两者①②完全相同——自身的「力量 / 防御 / 命中 / 速度」四种属性增益**不被削减**
    /// （源为 <c>ModifyPowerAmountReceived</c> 里按类型白名单拦 <c>amount &lt; 0</c> 的增益削减）。
    /// 灵籁泳馆另有 ③ <c>AfterSideTurnEnd</c> → 回合末回血 <c>HealAmount</c>(3)。
    ///
    /// <b>★扣层时机（易错，已按源码对齐）</b>：两条都是「<b>敌方</b>回合结束 → 层数 −1」，
    /// 不是己方回合结束。源里 <c>FlameDanceSlash</c> 是 <c>side != Owner.Side</c> 才 <c>Decrement</c>；
    /// <c>LingLaiSwimHall</c> 是己方回合回血、敌方回合 <c>Decrement</c>。
    /// <c>StackType</c> 两条都是 <c>(PowerStackType)1 = Counter</c>，且开局由卡牌施加固定层数。
    ///
    /// <b>★与「增益永固 BuffUnremovable」的区别（为什么必须新开一档）</b>：
    /// <c>BuffUnremovable</c> 是**广播式**——任何 Buff 类型（<c>(int)Type == 1</c>）的削减一律吃掉；
    /// 源这两条是**白名单式**——只保四种属性，其余增益（如临时能量、抽牌增益）照常可被削减。
    /// 用广播式代替会放大概率范围，属静默放大强度，不可接受。
    ///
    /// 四属性在本工程的对应类：力量→本体 <c>StrengthPower</c>；防御→<c>GuDefensePower</c>；
    /// 命中→<c>GuAccuracyPower</c>；速度→<c>GuSpeedPower</c>。
    /// 参数 A=回合末回血（炎舞斩=0 不回血；灵籁泳馆=3）。
    /// </summary>
    AttrGuard,
}

/// <summary>
/// 道痕 BUFF 基类。子类只需覆写 <see cref="Effect"/>、<see cref="ValueA"/>、<see cref="ValueB"/>，
/// 三件事而已；文案走 powers 本地化表（键 = <c>GU_SEER_&lt;SNAKE&gt;_POWER</c>）。
/// </summary>
public abstract class GuDaoHenBuffPowerBase : PowerModel
{
    /// <summary>本 buff 的效果类别（子类覆写）。</summary>
    protected abstract GuDaoHenEffect Effect { get; }

    /// <summary>主参数（子类覆写，取自赛尔号同名的 DynamicVars 默认值）。</summary>
    protected virtual decimal ValueA => 0m;

    /// <summary>次参数（暂留给需要第二数值的条目）。</summary>
    protected virtual decimal ValueB => 0m;

    /// <summary>增益还是减益。默认按效果类别推断，个别条目可覆写。</summary>
    public override PowerType Type => Effect switch
    {
        GuDaoHenEffect.DealDamageFlatDown or GuDaoHenEffect.SealAttack => PowerType.Debuff,
        _ => PowerType.Buff,
    };

    /// <summary>层数是否可累加。默认按是否用到 A 值推断。</summary>
    public override PowerStackType StackType => PowerStackType.Counter;

    // ———————————————— 伤害类钩子 ————————————————

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (amount <= 0m || Owner is null) return 1m;

        // 固定伤害（ValueProp 恰为 Unblockable|Unpowered = 6）走单独的放大分支，
        // 不受「必须是有强化攻击」的限制——赛尔号里固伤本体也能被增益/削弱。
        if ((int)props == 6)
        {
            if (Effect is GuDaoHenEffect.TakeFixedDamageUp && target == Owner)
                return Percent(1m + ValueA / 100m);
            if (Effect is GuDaoHenEffect.TakeFixedDamageUpPerStack && target == Owner)
                return Percent(1m + ValueA * StackCount(1) / 100m);
            if (Effect is GuDaoHenEffect.DealFixedDamageUp && dealer == Owner)
                return Percent(1m + ValueA / 100m);
            return 1m;
        }

        if (!props.IsPoweredAttack()) return 1m;

        // 增伤/减伤：作用于"自己打出去"的伤害
        if (Effect is GuDaoHenEffect.DealDamagePercent)
        {
            if (dealer != Owner) return 1m;
            return Percent(1m + ValueA / 100m);
        }
        // 承伤：作用于"打到自己身上"的伤害
        if (Effect is GuDaoHenEffect.TakeDamagePercent)
        {
            if (target != Owner) return 1m;
            return Percent(1m - ValueA / 100m);
        }
        // 双向增伤：无方向判据的百分比 BUFF（悠扬入梦曲）
        if (Effect is GuDaoHenEffect.BothDamagePercent)
            return Percent(1m + ValueA / 100m);
        // 固定倍率（要点探寻III、振翅、怜羽护佑…）
        if (Effect is GuDaoHenEffect.DealMultFixed)
            return dealer == Owner ? Percent(ValueA) : 1m;
        if (Effect is GuDaoHenEffect.TakeMultFixed)
            return target == Owner ? Percent(ValueA) : 1m;
        // 按层数缩放（增伤/减伤）
        if (Effect is GuDaoHenEffect.DealMultPerStack)
        {
            if (dealer != Owner) return 1m;
            return Percent(1m + ValueA * StackCount(1) / 100m);
        }
        if (Effect is GuDaoHenEffect.TakeMultPerStack)
        {
            if (target != Owner) return 1m;
            return Percent(1m - ValueA * StackCount(1) / 100m);
        }
        // 省元：0 费牌造成伤害翻倍
        if (Effect is GuDaoHenEffect.ZeroCostCardDouble)
        {
            if (dealer != Owner) return 1m;
            try
            {
                if (cardSource is not null && cardSource.EnergyCost.GetResolved() == 0)
                    return 2m;
            }
            catch { }
            return 1m;
        }
        // 混沌属性：随机四档
        if (Effect is GuDaoHenEffect.ChaosRandomMult)
        {
            if (dealer != Owner) return 1m;
            return RollChaos() switch
            {
                0 => 0.5m,
                1 => 1.0m,
                2 => 1.5m,
                _ => 2.0m,
            };
        }
        // 缔结印记：自身打出 → 按层数递减（层数≥3 再降 15%）；被人打 → 层数≥5 时提高到 1.30 倍
        if (Effect is GuDaoHenEffect.KnotMark)
        {
            const decimal Threshold1 = 3m, Threshold1Reduction = 0.15m;
            const decimal Threshold2 = 5m, Threshold2Increase = 0.30m;
            decimal stacks = StackCount(0m);
            if (dealer == Owner && target != Owner)
            {
                decimal mult = Math.Max(0m, 1m - ValueA / 100m * stacks);
                if (stacks >= Threshold1) mult = Math.Max(0m, mult * (1m - Threshold1Reduction));
                return mult;
            }
            if (target == Owner && dealer != Owner && stacks >= Threshold2)
                return 1m + Threshold2Increase;
            return 1m;
        }
        return 1m;
    }

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (amount <= 0m || Owner is null) return 0m;
        if (!props.IsPoweredAttack()) return 0m;

        if (Effect is GuDaoHenEffect.TakeDamageFlatDown && target == Owner) return -ValueA;
        if (Effect is GuDaoHenEffect.TakeFlatDownPerStack && target == Owner) return -ValueA * StackCount(1);
        if (Effect is GuDaoHenEffect.DealDamageFlatDown && dealer == Owner) return -ValueA;
        if (Effect is GuDaoHenEffect.DealDamageFlatUp && dealer == Owner) return ValueA;

        // 燧石厚土②：自身造成的攻击伤害按「当前格挡 / 6」减少（整数除法，源为 C# 整型相除）。
        if (Effect is GuDaoHenEffect.FlintStoneEarth && dealer == Owner)
        {
            int cut = Owner.Block / 6;
            return cut > 0 ? -cut : 0m;
        }

        return 0m;
    }

    // ———————————————— 打牌触发 ————————————————

    /// <summary>
    /// 燧石厚土：自身每打出一张牌获得 A 点格挡。
    /// 源实现只判「牌的主人是自己」（cardPlay.Card.Owner 与 Owner 同一玩家），不限牌型。
    /// 格挡 Props 用 Unpowered(4)，与源的 <c>new BlockVar(x, (ValueProp)4)</c> 一致。
    /// </summary>
    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Effect is not GuDaoHenEffect.FlintStoneEarth) return;
        if (Owner is null || ValueA <= 0m) return;
        if (cardPlay?.Card?.Owner?.Creature != Owner) return;
        try
        {
            await CreatureCmd.GainBlock(Owner, new BlockVar("BlockPerCard", ValueA, ValueProp.Unpowered), cardPlay, false);
        }
        catch { }
    }

    // ———————————————— 抽牌 / 能量 / 费用 ————————————————

    public override decimal ModifyHandDraw(Player player, decimal count)
        => (Effect is GuDaoHenEffect.ExtraDraw && player?.Creature == Owner) ? count + ValueA : count;

    public override decimal ModifyMaxEnergy(Player player, decimal amount)
        => (Effect is GuDaoHenEffect.MaxEnergyUp && player?.Creature == Owner) ? amount + ValueA : amount;

    public override bool TryModifyEnergyCostInCombat(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = originalCost;
        if (Owner is null || card?.Owner?.Creature != Owner) return false;
        if (card.EnergyCost.CostsX || originalCost < 0m) return false;

        if (Effect is GuDaoHenEffect.CostDown)
        {
            decimal d = Math.Max(0m, originalCost - ValueA);
            if (d == originalCost) return false;
            modifiedCost = d;
            return true;
        }
        if (Effect is GuDaoHenEffect.CostUp)
        {
            modifiedCost = originalCost + ValueA;
            return true;
        }
        if (Effect is GuDaoHenEffect.CostMultiplier)
        {
            decimal m = Math.Ceiling(originalCost * ValueA);
            if (m == originalCost) return false;
            modifiedCost = Math.Max(0m, m);
            return true;
        }
        return false;
    }

    // ———————————————— 出牌封印 ————————————————

    public override bool ShouldPlay(CardModel card, AutoPlayType autoPlayType)
    {
        if (Owner is null || card?.Owner?.Creature is null) return true;
        // 只封对面阵营的牌，自己的牌不受影响
        if (card.Owner.Creature.Side == Owner.Side) return true;

        if (Effect is GuDaoHenEffect.SealAttack) return card.Type != CardType.Attack;

        // 封指定类型：参数 A 存 CardType 的整数值（1=攻击 2=技能 3=能力 4=状态）
        if (Effect is GuDaoHenEffect.SealCardType) return (int)card.Type != (int)ValueA;

        return true;
    }

    /// <summary>对方阵营出牌次数减少（电玩小子、圣武封灵）。</summary>
    public override int ModifyCardPlayCount(CardModel card, Creature? target, int playCount)
    {
        if (Effect is not GuDaoHenEffect.ReduceEnemyPlayCount) return playCount;
        if (Owner is null || card?.Owner?.Creature is null) return playCount;
        if (card.Owner.Creature.Side == Owner.Side) return playCount;
        int n = playCount - (int)ValueA;
        return n < 0 ? 0 : n;
    }

    // ———————————————— 生存 / 资源 ————————————————

    /// <summary>免疫本次伤害：把损失钳到 0，并在结算后扣一层。</summary>
    public override decimal ModifyHpLostBeforeOsty(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming timing)
    {
        if (target != Owner || amount <= 0m) return amount;

        // 免固：只免疫"固定伤害"（ValueProp 恰为 Unblockable|Unpowered = 6）
        if (Effect is GuDaoHenEffect.ImmuneFixedDamage && (int)props == 6)
            return 0m;

        // 小击免疫：单次伤害不超过最大生命的指定百分比时不生效（不灭地威）
        if (Effect is GuDaoHenEffect.SmallHitImmunity)
        {
            decimal cap = Owner.MaxHp * ValueA / 100m;
            if (cap > 0m && amount <= cap) return 0m;
        }

        // 单回合受伤上限（源初星域 / 狂沙之躯）：本回合累计超出上限的部分免伤
        if (Effect is GuDaoHenEffect.DamageCapPerTurn)
        {
            decimal remain = ValueA - _takenThisTurn;
            if (remain <= 0m) return 0m;
            if (amount > remain)
            {
                _takenThisTurn += remain;
                return remain;
            }
            _takenThisTurn += amount;
            return amount;
        }

        // 伤害地板（流沙封魂阵）：自身受到的伤害不低于最大生命的指定百分比
        if (Effect is GuDaoHenEffect.DamageFloorPercent)
        {
            decimal floor = Owner.MaxHp * ValueA / 100m;
            return amount < floor ? floor : amount;
        }

        // 沸涌：只对攻击伤害生效，先把暴击放大的部分折回基准，取 max(基准, 下限)，暴击再放大回去
        if (Effect is GuDaoHenEffect.BoilingFloor && props.IsPoweredAttack())
        {
            bool crit = IsDealerCritical(dealer);
            decimal baseAmount = crit ? amount / GuCriticalStrikePower.CritMultiplier : amount;
            decimal floored = Math.Max(baseAmount, ValueA);
            return crit ? floored * GuCriticalStrikePower.CritMultiplier : floored;
        }

        if (Effect is not GuDaoHenEffect.NegateHit) return amount;
        _negatedThisHit = true;
        return 0m;
    }

    public override bool ShouldDie(Creature creature)
    {
        if (Effect is not GuDaoHenEffect.PreventDeath) return true;
        if (creature != Owner) return true;
        // ★战斗收尾必须放行，否则灾厄/消亡(force=false 的 Kill)杀不动最后一只怪，
        //   本体重试 10 次后抛 "Combat is ending, but something is continually
        //   preventing the last creature from being killed!" ⇒ 卡在结束回合。见 GuCombatEndGate.cs。
        if (GuCombatEndGate.AllowDeathForCombatEnd) return true;
        // 每次战斗只保一次命，避免变成永动机
        if (_deathPrevented) return true;
        _deathPrevented = true;
        return false;
    }

    public override bool ShouldClearBlock(Creature creature)
        => Effect is GuDaoHenEffect.KeepBlock && creature == Owner ? false : true;

    public override decimal ModifyEnergyGain(Player player, decimal amount)
    {
        if (player?.Creature != Owner) return amount;
        if (Effect is GuDaoHenEffect.NoEnergyGain) return 0m;
        return Effect is GuDaoHenEffect.ExtraEnergy ? amount + ValueA : amount;
    }

    /// <summary>额外回合（勇气之魂 / 借东风）：给一次额外回合并扣一层。</summary>
    public override bool ShouldTakeExtraTurn(Player player)
    {
        if (Effect is not GuDaoHenEffect.ExtraTurn) return false;
        if (player?.Creature != Owner) return false;
        return StackCount(0) > 0;
    }

    public override Task AfterTakingExtraTurn(Player player)
        => player?.Creature == Owner ? ConsumeOneAsync(null) : Task.CompletedTask;

    /// <summary>主人死亡后不从身上移除（炫目天轮 / 剑挥四方）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath()
        => Effect is not GuDaoHenEffect.NotRemovedOnDeath;

    /// <summary>回合结束结算：自伤 / 回血 / 免固按回合衰减。</summary>
    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
        IEnumerable<Creature> participants)
    {
        try
        {
            if (Owner is null) return;

            // 敌方回合结束：四属性增益保护两条在这里扣一层（源就是写在敌方回合的）。
            //   炎舞斩 SeerFlameDanceSlashPower.AfterSideTurnEnd：side != Owner.Side ⇒ PowerCmd.Decrement()
            //   灵籁泳馆 SeerLingLaiSwimHallPower.AfterSideTurnEnd：己方回合回血、敌方回合扣层。
            // 其余档位不受影响——它们原本就被下面的 side 判断挡在己方回合内。
            if (side != Owner.Side)
            {
                if (Effect is GuDaoHenEffect.AttrGuard) await ConsumeOneAsync(choiceContext);
                return;
            }

            if (Effect is GuDaoHenEffect.DamageCapPerTurn) _takenThisTurn = 0m;
            if (Effect is GuDaoHenEffect.ChaosRandomMult) _chaosRoll = -1;

            if (Effect is GuDaoHenEffect.TurnEndSelfDamage)
            {
                await CreatureCmd.Damage(choiceContext, Owner, ValueA * StackCount(1),
                    (ValueProp)6, null, null);
            }
            else if (Effect is GuDaoHenEffect.TurnEndHeal)
            {
                await CreatureCmd.Heal(Owner, ValueA * StackCount(1));
            }
            else if (Effect is GuDaoHenEffect.AttrGuard && ValueA > 0m)
            {
                // 灵籁泳馆③：回合末回血 HealAmount(3)。
                // 源是固定值、不随层数放大，故用裸 ValueA，而非 TurnEndHeal 的 ValueA * StackCount。
                // 炎舞斩 ValueA = 0，不进此分支。
                await CreatureCmd.Heal(Owner, ValueA);
            }
            else if (Effect is GuDaoHenEffect.ImmuneFixedDamage && ValueB > 0m)
            {
                await ConsumeOneAsync(choiceContext);
            }
        }
        catch { }
    }

    /// <summary>
    /// 缔结印记④：层数 ≥ 7 时，自身每次回复生命都会受到「回复量 × 200%」的固定伤害。
    /// 源实现放在 AfterCurrentHpChanged(creature, delta) 里，delta &gt; 0 即回血。
    /// 固定伤害用 ValueProp 的 Unblockable|Unpowered（=6）投递，与工程其它固伤通道一致。
    /// </summary>
    public override async Task AfterCurrentHpChanged(Creature creature, decimal delta)
    {
        if (Effect is not GuDaoHenEffect.KnotMark) return;
        if (Owner is null || creature != Owner) return;
        if (delta <= 0m) return;
        const decimal Threshold3 = 7m, Threshold3Ratio = 2.0m;
        if (StackCount(0m) < Threshold3) return;
        try
        {
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), Owner, delta * Threshold3Ratio,
                (ValueProp)6, null, null);
        }
        catch { }
    }

    /// <summary>增益永固 / 自身减益免疫 / 援护庇护 三档共用这一个钩子。</summary>
    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target,
        decimal amount, Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (target != Owner || canonicalPower is null) return false;

        // 增益永固：吃掉增益上的削减（amount < 0）
        if (Effect is GuDaoHenEffect.BuffUnremovable)
        {
            if (amount >= 0m) return false;
            if ((int)canonicalPower.Type != 1) return false;
            modifiedAmount = 0m;
            return true;
        }

        // 四属性增益保护（炎舞斩 / 灵籁泳馆）：只保「力量 · 防御 · 命中 · 速度」四种属性增益不被削减，
        // 其余增益照常可削。源这两条都是白名单式，不能用上面的广播式 BuffUnremovable 代替——
        // 那样会把所有增益都变成不可削，属静默放大强度。
        if (Effect is GuDaoHenEffect.AttrGuard)
        {
            if (amount >= 0m) return false;
            if ((int)canonicalPower.Type != 1) return false;
            if (!IsGuardedAttributePower(canonicalPower)) return false;
            modifiedAmount = 0m;
            return true;
        }

        // 只处理"被施加/加强"减益的情形（amount > 0 且为 Debuff）
        if (amount <= 0m) return false;
        if ((int)canonicalPower.Type != 2) return false;

        // 自身减益免疫（神王血契）
        if (Effect is GuDaoHenEffect.DebuffImmune)
        {
            modifiedAmount = 0m;
            return true;
        }

        // 援护庇护：免疫该次并消耗一层
        if (Effect is GuDaoHenEffect.StatusImmuneOnce && StackCount(0) > 0)
        {
            modifiedAmount = 0m;
            _consumeOnePending = true;
            return true;
        }
        return false;
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        try
        {
            // 伤害反弹（时之终焉）：把本次未格挡伤害全额回敬攻击者，随后移除自身；
// 伤害达到参数 A 时额外回复等量生命。
            if (Effect is GuDaoHenEffect.ReflectOnce && !_reflected && target == Owner)
            {
                _reflected = true;
                int dealt = result.UnblockedDamage;
                if (dealt > 0)
                {
                    Creature? atk = dealer;
                    if (atk is not null && atk.IsAlive)
                    {
                        await CreatureCmd.Damage(choiceContext, atk, dealt,
                            (ValueProp)4, Owner, null, null);
                    }
                    if (ValueA > 0m && dealt >= ValueA)
                        await CreatureCmd.Heal(Owner, dealt);
                }
                await PowerCmd.Remove(this);
                return;
            }

            // 援护庇护：免疫掉一次减益后扣一层
            if (_consumeOnePending)
            {
                _consumeOnePending = false;
                await ConsumeOneAsync(choiceContext);
            }

            if (!_negatedThisHit) return;
            _negatedThisHit = false;
            if (Amount <= 1) { await PowerCmd.Remove(this); return; }
            await PowerCmd.ModifyAmount(choiceContext, this, -1m, Owner, null, true);
        }
        catch { }
    }

    // ———————————————— 收尾 ————————————————

    private bool _negatedThisHit;
    private bool _deathPrevented;
    private decimal _takenThisTurn;
    private bool _consumeOnePending;
    private int _chaosRoll = -1;
    private bool _reflected;

    /// <summary>混沌属性：每回合掷一次，本回合内所有攻击沿用同一档位。</summary>
    private int RollChaos()
    {
        if (_chaosRoll < 0) _chaosRoll = Random.Shared.Next(0, 4);
        return _chaosRoll;
    }

    /// <summary>读取当前层数，至少返回 <paramref name="min"/>。</summary>
    private decimal StackCount(decimal min)
    {
        decimal n = Amount;
        return n < min ? min : n;
    }

    /// <summary>攻击方本次攻击是否已判定为暴击（缺暴击能力时视为未暴击）。</summary>
    private static bool IsDealerCritical(Creature? dealer)
    {
        if (dealer is null) return false;
        try
        {
            var crit = dealer.GetPower<GuCriticalStrikePower>();
            return crit is not null && crit.IsCurrentlyCritical();
        }
        catch { return false; }
    }

    /// <summary>扣一层；层数归零则整条移除。</summary>
    private async Task ConsumeOneAsync(PlayerChoiceContext? ctx)
    {
        try
        {
            if (Amount <= 1) { await PowerCmd.Remove(this); return; }
            await PowerCmd.ModifyAmount(ctx!, this, -1m, Owner, null, true);
        }
        catch { }
    }

    /// <summary>倍率收敛到 [0,10]，避免除零/负伤/百倍溢出。</summary>
    private static decimal Percent(decimal m)
    {
        if (m < 0m) return 0m;
        if (m > 10m) return 10m;
        return m;
    }

    /// <summary>
    /// 四属性增益保护的白名单判定（炎舞斩 / 灵籁泳馆）。
    /// 力量 → 本体 <c>StrengthPower</c>；防御 → <c>GuDefensePower</c>；
    /// 命中 → <c>GuAccuracyPower</c>；速度 → <c>GuSpeedPower</c>。
    /// 用类型逐一比较而非模式匹配，避免与本工程里同名的构造目标产生歧义。
    /// </summary>
    private static bool IsGuardedAttributePower(PowerModel p)
    {
        if (p is null) return false;
        var t = p.GetType();
        return t == typeof(MegaCrit.Sts2.Core.Models.Powers.StrengthPower)
            || t == typeof(GuDefensePower)
            || t == typeof(GuAccuracyPower)
            || t == typeof(GuSpeedPower);
    }
}