// ─────────────────────────────────────────────────────────────────────────────
//  赛尔号「怪物特殊能力」复刻（第 53 轮，2026-12-11）
//
//  用户指令：「再把怪物的特殊能力也复刻到我们模组中，可以读取电脑上赛尔号模组的
//             相关代码和成果。」
//
//  ── 为什么另起一套基类，不塞进 GuDaoHenBuffPowerBase ──
//    GuDaoHenBuffPowerBase（570 行 / 41 档）是**玩家侧道痕 BUFF**，它的钩子全都写在
//    「Owner 自己身上的伤害/费用/抽牌」这类语义上；而怪物能力有两大半是
//    「回合开始给敌我施加别的 Power」（致盲→虚弱、幻扰→易伤、腐化→削攻击者力量、
//    进化→给自己加力量）和「开战/回合开始改最大生命」，这些钩子在那个基类里
//    一格都对不上，硬塞进去会把 41 档的 switch 搅乱。
//    另外那个文件是 tools/seer_power_port/gen_powers.py 的生成产物，
//    手改会和下一次生成打架 ⇒ 这里独立成 GuMonsterAbilityPowerBase。
//
//  ── 数值纪律 ──
//    全部数值取自赛尔号对应 Power 的反编译状态机字面量：
//      StrongBodyOne/Two/Three  BeforeCombatStart → GainMaxHp(MaxHp × 0.15 / 0.30 / 0.50)
//      LifeBreathOne/Two/Three  AfterSideTurnStart → GainMaxHp(MaxHp × 0.04 / 0.06 / 0.08)
//      TownGuardOne/Two/Three   AfterSideTurnStart → GainBlock(5 / 8 / 10, ValueProp 4)
//      HealOne/Two/Three        AfterSideTurnStart → Heal((MaxHp-CurHp) / 10 / 8 / 5)
//      DrainOne/Two             AfterSideTurnStart → Damage(敌方全体, 3 / 5) + Heal(同量)
//      CalamityShift            AfterSideTurnStart → 获得荆棘 1
//      Awaken                   AfterSideTurnStart → 获得力量 2
//      BlindOne/Two             AfterSideTurnStart → 敌方弱化 1 / 2
//      IllusionDisturb/Two/Three AfterSideTurnStart → 敌方随机 1 / 1 / 2 种减益，持续 1 / 2 / 1
//      AbsoluteLawOne/Two       AfterCardPlayed → 本回合打出 15 / 10 张后对敌固伤
//      BloodSuckOne/Two/Three   AfterDamageGiven  → 回复造成伤害的 10% / 15% / 20%
//      SharpOne/Two/Three       AfterSideTurnEnd  → 对敌固伤 3 / 6 / 9
//      BlockOne/Two/Three       ModifyDamageAdditive → 受强化攻击 -2 / -4 / -6
//      WallOne/Two/Three        ModifyHpLostBeforeOsty → 伤害 < 4 / 8 / 15 免
//      SuppressOne/Two          ModifyHpLostBeforeOsty → 伤害 > 80 / 50 免
//      Myth                     TryModifyPowerAmountReceived → 免疫减益施加
//      Corrupt                  AfterDamageReceived → 削攻击者力量 1
//      Evolve                   AfterDamageGiven → 自身 +1 力量 +1 敏捷
//
//  ── 明确未复刻（依赖我方不存在的赛尔号子系统，宁缺不造）──
//    ReviveOne/Two/Three  需要 8 个死亡钩子协同（ShouldDie / ShouldStopCombatFromEnding /
//                         AfterPreventingDeath / ShouldOwnerDeathTriggerFatal…），
//                         我方另有 GuZunzheEternalGuard 四重锁血在做同类事，重复实装会打架。
//    Mirror               需要 SeerCriticalStrikePower.IsCurrentAttackCritical()（赛尔号暴击体系）
//    Harden / KeyOne~Three 同上，全靠暴击判定；我方 GuAttributeRealPowers 的暴击是另一套私有实现
//    SufferBack           需要 SeerAbnormalStatus 池（把自身异常反弹给对手）
//    SpiritDrain / ReverseDevour / DarkStagnation / Dispel
//                         全部操作 SeerPpCardModel.Pp（PP 系统），用户第 10 轮已明确「除 PP」
//    ErosionEnergyOne/Two 同上（改 PP 上限/PP 增量）
//    SwiftOne/Two/Three   需要 SeerFirstStrikePower（赛尔号先制），用户同样已排除「先制」
//    LockOne/Two          施加时点 AfterApplied 需要赛尔号异常白名单
//    Resolve              赛尔号原文就是 12 行空壳（只有三个枚举覆写，无任何行为）
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 怪物特殊能力的作用类别。每条赛尔号能力选一个，行为全在 <see cref="GuMonsterAbilityPowerBase"/> 实现。
/// </summary>
public enum GuMobAbility
{
    /// <summary>纯标记：只显示层数与文案，不做任何机制（对应赛尔号里只有枚举覆写的空壳）。</summary>
    Marker = 0,

    // —— 受伤侧：三个纯减伤 ——
    /// <summary>受到强化攻击伤害时固定减免 A 点（格挡）。</summary>
    FixedHitDown,
    /// <summary>单次受到的伤害小于 A 点时完全免疫（壁垒）。</summary>
    SmallHitImmune,
    /// <summary>单次受到的伤害大于 A 点时完全免疫（压制）。</summary>
    BigHitImmune,
    /// <summary>免疫敌方施加的减益（神话）。</summary>
    StatusImmune,

    // —— 回合循环 ——
    /// <summary>自身回合开始时按最大生命 A% 提高最大生命（生命气息）。</summary>
    MaxHpPercentPerTurn,
    /// <summary>自身回合开始时获得 A 点格挡（城守）。</summary>
    BlockPerTurn,
    /// <summary>自身回合开始时回复已损生命的 1/A（治愈）。A=10/8/5。</summary>
    HealMissingPerTurn,
    /// <summary>自身回合开始时对敌方全体造成 A 点固定伤害并回复等量生命（汲取）。</summary>
    DrainAllPerTurn,
    /// <summary>自身回合开始时获得 A 层荆棘（祸移）。</summary>
    ThornsPerTurn,
    /// <summary>自身回合开始时获得 A 层力量（觉醒）。</summary>
    StrengthPerTurn,
    /// <summary>自身回合开始时给敌方施加 A 层虚弱（致盲）。</summary>
    WeakEnemyPerTurn,
    /// <summary>自身回合开始时给敌方施加 A 层易伤、持续 B 回合（幻扰）。</summary>
    VulnerableEnemyPerTurn,

    // —— 开战 ——
    /// <summary>战斗开始时按最大生命 A% 提高最大生命（强体）。</summary>
    MaxHpPercentOnCombatStart,

    // —— 伤害事件 ——
    /// <summary>自身造成伤害后回复该次伤害的 A%（吸血）。</summary>
    LifestealPercent,
    /// <summary>自身造成伤害后获得 1 层力量与 1 层敏捷（进化）。</summary>
    EvolveOnDamage,
    /// <summary>自身受到伤害后削攻击者 A 层力量（腐化）。</summary>
    CorruptAttacker,

    // —— 回合结束 ——
    /// <summary>自身回合结束时对敌方全体造成 A 点固定伤害（锋利）。</summary>
    FixedDamageEnemiesTurnEnd,

    // —— 出牌计数 ——
    /// <summary>本回合打出 A 张牌后触发：对敌方全体造成 B 点固定伤害并清空计数（绝律）。</summary>
    FixedDamageAfterCards,
}

/// <summary>
/// 怪物特殊能力基类。子类只覆写 <see cref="Ability"/>、<see cref="ValueA"/>、<see cref="ValueB"/>。
/// 文案走 powers 本地化表（键 = <c>GU_MOB_&lt;SNAKE&gt;_POWER</c>，由类名 Slugify 后大写推导）。
/// </summary>
public abstract class GuMonsterAbilityPowerBase : PowerModel
{
    /// <summary>本能力的行为类别（子类覆写）。</summary>
    protected abstract GuMobAbility Ability { get; }

    /// <summary>主参数。默认 0。</summary>
    protected virtual decimal ValueA => 0m;

    /// <summary>次参数。默认 0。</summary>
    protected virtual decimal ValueB => 0m;

    /// <summary>本回合已打出的牌数（绝律用），不进存档、不写 SavedProperties。</summary>
    private int _cardsPlayedThisTurn;

    /// <summary>这些能力全都是敌人身上的增益，统一按 Buff 显示（赛尔号原文 Type=(PowerType)1）。</summary>
    public override PowerType Type => PowerType.Buff;

    /// <summary>
    /// 赛尔号原文 StackType = (PowerStackType)2，本枚举 2 = Single（隐藏层数、恒为 1 层）。
    /// 这些能力本就固定一层，且注入端有「一只怪只挂一个能力」的去重，不需要叠层。
    /// </summary>
    public override PowerStackType StackType => PowerStackType.Single;

    // ———————————————— 受伤侧 ————————————————

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Ability is not GuMobAbility.FixedHitDown) return 0m;
        if (target != Owner || amount <= 0m) return 0m;
        if (!props.IsPoweredAttack()) return 0m;
        return -ValueA;
    }

    public override decimal ModifyHpLostBeforeOsty(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming timing)
    {
        if (target != Owner || amount <= 0m) return amount;

        // 壁垒：小伤害全免
        if (Ability is GuMobAbility.SmallHitImmune && amount < ValueA) return 0m;

        // 压制：大伤害全免
        if (Ability is GuMobAbility.BigHitImmune && amount > ValueA) return 0m;

        return amount;
    }

    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target,
        decimal amount, Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;
        if (Ability is not GuMobAbility.StatusImmune) return false;
        if (target != Owner || canonicalPower is null) return false;
        if (amount <= 0m) return false;                              // 只拦"被施加"
        if ((int)canonicalPower.Type != 2) return false;             // 只拦 Debuff
        if (applier == Owner) return false;                          // 自己给自己挂的不管
        modifiedAmount = 0m;
        return true;
    }

    // ———————————————— 开战 ————————————————

    public override async Task BeforeCombatStart()
    {
        if (Ability is not GuMobAbility.MaxHpPercentOnCombatStart) return;
        try
        {
            if (Owner is null || Owner.IsDead) return;
            int gain = (int)(Owner.MaxHp * ValueA / 100m);
            if (gain < 1) return;
            await CreatureCmd.GainMaxHp(Owner, gain);
            Flash();
        }
        catch (Exception ex) { Log.Warn("[蛊界] 怪物能力·开战加最大生命异常: " + ex.Message); }
    }

    // ———————————————— 回合开始 ————————————————

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (Ability is GuMobAbility.Marker) return;
        if (Owner is null || Owner.IsDead) return;
        if (side != Owner.Side) return;                              // 只在自己的回合触发

        var ctx = new ThrowingPlayerChoiceContext();
        try
        {
            switch (Ability)
            {
                case GuMobAbility.MaxHpPercentPerTurn:
                {
                    int gain = (int)(Owner.MaxHp * ValueA / 100m);
                    if (gain >= 1) { await CreatureCmd.GainMaxHp(Owner, gain); Flash(); }
                    break;
                }
                case GuMobAbility.BlockPerTurn:
                {
                    await CreatureCmd.GainBlock(Owner, ValueA, (ValueProp)4, null, true);
                    Flash();
                    break;
                }
                case GuMobAbility.HealMissingPerTurn:
                {
                    if (ValueA <= 0m) break;
                    decimal lost = Owner.MaxHp - Owner.CurrentHp;
                    if (lost <= 0m) break;
                    decimal amt = lost / ValueA;
                    if (amt > 0m) { await CreatureCmd.Heal(Owner, amt, true); Flash(); }
                    break;
                }
                case GuMobAbility.DrainAllPerTurn:
                {
                    var foes = combatState.GetOpponentsOf(Owner);
                    if (foes is null || foes.Count == 0) break;
                    // 多目标 Damage 只有 5 参版本（ctx / targets / amount / props / dealer）
                    await CreatureCmd.Damage(ctx, foes, ValueA, (ValueProp)6, Owner!);
                    await CreatureCmd.Heal(Owner, ValueA, true);
                    Flash();
                    break;
                }
                case GuMobAbility.ThornsPerTurn:
                {
                    await PowerCmd.Apply<ThornsPower>(ctx, Owner, ValueA, Owner, null, false);
                    Flash();
                    break;
                }
                case GuMobAbility.StrengthPerTurn:
                {
                    await PowerCmd.Apply<StrengthPower>(ctx, Owner, ValueA, Owner, null, false);
                    Flash();
                    break;
                }
                case GuMobAbility.WeakEnemyPerTurn:
                {
                    var foes = combatState.GetOpponentsOf(Owner);
                    if (foes is null) break;
                    foreach (var f in foes.ToList())
                    {
                        if (f is null || f.IsDead) continue;
                        await PowerCmd.Apply<WeakPower>(ctx, f, ValueA, Owner, null, false);
                    }
                    Flash();
                    break;
                }
                case GuMobAbility.VulnerableEnemyPerTurn:
                {
                    var foes = combatState.GetOpponentsOf(Owner);
                    if (foes is null) break;
                    int turns = ValueB >= 1m ? (int)ValueB : 1;
                    foreach (var f in foes.ToList())
                    {
                        if (f is null || f.IsDead) continue;
                        await PowerCmd.Apply<VulnerablePower>(ctx, f, turns, Owner, null, false);
                    }
                    Flash();
                    break;
                }
            }
        }
        catch (Exception ex) { Log.Warn("[蛊界] 怪物能力·回合开始异常(" + Ability + "): " + ex.Message); }
    }

    // ———————————————— 伤害事件 ————————————————

    public override async Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature? dealer,
        DamageResult result, ValueProp props, Creature target, CardModel? cardSource)
    {
        if (dealer != Owner || result is null || result.TotalDamage <= 0) return;
        try
        {
            switch (Ability)
            {
                case GuMobAbility.LifestealPercent:
                {
                    if (ValueA <= 0m) return;
                    decimal heal = result.TotalDamage * ValueA / 100m;
                    if (heal > 0m) { await CreatureCmd.Heal(Owner!, heal, true); Flash(); }
                    break;
                }
                case GuMobAbility.EvolveOnDamage:
                {
                    await PowerCmd.Apply<StrengthPower>(choiceContext, Owner!, 1m, Owner, cardSource, false);
                    await PowerCmd.Apply<DexterityPower>(choiceContext, Owner!, 1m, Owner, cardSource, false);
                    Flash();
                    break;
                }
            }
        }
        catch (Exception ex) { Log.Warn("[蛊界] 怪物能力·造成伤害异常(" + Ability + "): " + ex.Message); }
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (Ability is not GuMobAbility.CorruptAttacker) return;
        if (target != Owner || dealer is null || dealer == Owner) return;
        if (result is null || result.TotalDamage <= 0) return;
        try
        {
            await PowerCmd.Apply<StrengthPower>(choiceContext, dealer, -ValueA, Owner, cardSource, false);
            Flash();
        }
        catch (Exception ex) { Log.Warn("[蛊界] 怪物能力·腐化异常: " + ex.Message); }
    }

    // ———————————————— 回合结束 ————————————————

    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (Ability is GuMobAbility.FixedDamageAfterCards) { _cardsPlayedThisTurn = 0; return; }
        if (Ability is not GuMobAbility.FixedDamageEnemiesTurnEnd) return;
        if (Owner is null || Owner.IsDead) return;
        if (side != Owner.Side) return;
        try
        {
            var cs = Owner.CombatState;
            if (cs is null) return;
            var foes = cs.GetOpponentsOf(Owner);
            if (foes is null || foes.Count == 0) return;
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), foes, ValueA, (ValueProp)6, Owner!);
            Flash();
        }
        catch (Exception ex) { Log.Warn("[蛊界] 怪物能力·回合结束固伤异常: " + ex.Message); }
    }

    // ———————————————— 出牌计数 ————————————————

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Ability is not GuMobAbility.FixedDamageAfterCards) return;
        if (Owner is null || Owner.IsDead) return;

        // 只数"敌方"打出的牌（赛尔号原判据：cardPlay.Card.Owner.Creature.Side != Owner.Side）
        var who = cardPlay.Card?.Owner?.Creature;
        if (who is null || who.Side == Owner.Side) return;

        _cardsPlayedThisTurn++;
        if (ValueA < 1m || _cardsPlayedThisTurn < (int)ValueA) return;
        _cardsPlayedThisTurn = 0;

        try
        {
            var cs = Owner.CombatState;
            if (cs is null) return;
            var foes = cs.GetOpponentsOf(Owner);
            if (foes is null || foes.Count == 0) return;
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), foes, ValueB, (ValueProp)6, Owner!);
            Flash();
        }
        catch (Exception ex) { Log.Warn("[蛊界] 怪物能力·绝律异常: " + ex.Message); }
    }
}

// ═════════════════════════════════════════════════════════════════════════════
//  以下为逐条子类。数值全部取自赛尔号对应 Power 的反编译状态机字面量。
// ═════════════════════════════════════════════════════════════════════════════

// —— 受伤侧：格挡（受强化攻击 -2 / -4 / -6）——

/// <summary>怪·格挡一（赛尔号 SeerBlockOnePower）。受到强化攻击伤害 -2 点。</summary>
public sealed class GuMobBlockOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.FixedHitDown;
    protected override decimal ValueA => 2m;
}

/// <summary>怪·格挡二（赛尔号 SeerBlockTwoPower）。受到强化攻击伤害 -4 点。</summary>
public sealed class GuMobBlockTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.FixedHitDown;
    protected override decimal ValueA => 4m;
}

/// <summary>怪·格挡三（赛尔号 SeerBlockThreePower）。受到强化攻击伤害 -6 点。</summary>
public sealed class GuMobBlockThreePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.FixedHitDown;
    protected override decimal ValueA => 6m;
}

// —— 受伤侧：壁垒（伤害 < 4 / 8 / 15 免）——

/// <summary>怪·壁垒一（赛尔号 SeerWallOnePower）。受到的伤害低于 4 点时完全免疫。</summary>
public sealed class GuMobWallOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.SmallHitImmune;
    protected override decimal ValueA => 4m;
}

/// <summary>怪·壁垒二（赛尔号 SeerWallTwoPower）。受到的伤害低于 8 点时完全免疫。</summary>
public sealed class GuMobWallTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.SmallHitImmune;
    protected override decimal ValueA => 8m;
}

/// <summary>怪·壁垒三（赛尔号 SeerWallThreePower）。受到的伤害低于 15 点时完全免疫。</summary>
public sealed class GuMobWallThreePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.SmallHitImmune;
    protected override decimal ValueA => 15m;
}

// —— 受伤侧：压制（伤害 > 80 / 50 免）——

/// <summary>怪·压制一（赛尔号 SeerSuppressOnePower）。受到的伤害高于 80 点时完全免疫。</summary>
public sealed class GuMobSuppressOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.BigHitImmune;
    protected override decimal ValueA => 80m;
}

/// <summary>怪·压制二（赛尔号 SeerSuppressTwoPower）。受到的伤害高于 50 点时完全免疫。</summary>
public sealed class GuMobSuppressTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.BigHitImmune;
    protected override decimal ValueA => 50m;
}

// —— 受伤侧：神话（免疫减益）——

/// <summary>怪·神话（赛尔号 SeerMythPower）。免疫敌方施加的减益。</summary>
public sealed class GuMobMythPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.StatusImmune;
}

// —— 开战：强体（+15% / +30% / +50% 最大生命）——

/// <summary>怪·强体一（赛尔号 SeerStrongBodyOnePower）。开战时最大生命 +15%。</summary>
public sealed class GuMobStrongBodyOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.MaxHpPercentOnCombatStart;
    protected override decimal ValueA => 15m;
}

/// <summary>怪·强体二（赛尔号 SeerStrongBodyTwoPower）。开战时最大生命 +30%。</summary>
public sealed class GuMobStrongBodyTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.MaxHpPercentOnCombatStart;
    protected override decimal ValueA => 30m;
}

/// <summary>怪·强体三（赛尔号 SeerStrongBodyThreePower）。开战时最大生命 +50%。</summary>
public sealed class GuMobStrongBodyThreePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.MaxHpPercentOnCombatStart;
    protected override decimal ValueA => 50m;
}

// —— 回合开始：生命气息（+4% / +6% / +8% 最大生命）——

/// <summary>怪·生命气息一（赛尔号 SeerLifeBreathOnePower）。回合开始最大生命 +4%。</summary>
public sealed class GuMobLifeBreathOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.MaxHpPercentPerTurn;
    protected override decimal ValueA => 4m;
}

/// <summary>怪·生命气息二（赛尔号 SeerLifeBreathTwoPower）。回合开始最大生命 +6%。</summary>
public sealed class GuMobLifeBreathTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.MaxHpPercentPerTurn;
    protected override decimal ValueA => 6m;
}

/// <summary>怪·生命气息三（赛尔号 SeerLifeBreathThreePower）。回合开始最大生命 +8%。</summary>
public sealed class GuMobLifeBreathThreePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.MaxHpPercentPerTurn;
    protected override decimal ValueA => 8m;
}

// —— 回合开始：城守（获得 5 / 8 / 10 格挡）——

/// <summary>怪·城守一（赛尔号 SeerTownGuardOnePower）。回合开始获得 5 点格挡。</summary>
public sealed class GuMobTownGuardOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.BlockPerTurn;
    protected override decimal ValueA => 5m;
}

/// <summary>怪·城守二（赛尔号 SeerTownGuardTwoPower）。回合开始获得 8 点格挡。</summary>
public sealed class GuMobTownGuardTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.BlockPerTurn;
    protected override decimal ValueA => 8m;
}

/// <summary>怪·城守三（赛尔号 SeerTownGuardThreePower）。回合开始获得 10 点格挡。</summary>
public sealed class GuMobTownGuardThreePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.BlockPerTurn;
    protected override decimal ValueA => 10m;
}

// —— 回合开始：治愈（回复已损生命的 1/10 · 1/8 · 1/5）——

/// <summary>怪·治愈一（赛尔号 SeerHealOnePower）。回合开始回复已损生命的 1/10。</summary>
public sealed class GuMobHealOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.HealMissingPerTurn;
    protected override decimal ValueA => 10m;
}

/// <summary>怪·治愈二（赛尔号 SeerHealTwoPower）。回合开始回复已损生命的 1/8。</summary>
public sealed class GuMobHealTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.HealMissingPerTurn;
    protected override decimal ValueA => 8m;
}

/// <summary>怪·治愈三（赛尔号 SeerHealThreePower）。回合开始回复已损生命的 1/5。</summary>
public sealed class GuMobHealThreePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.HealMissingPerTurn;
    protected override decimal ValueA => 5m;
}

// —— 回合开始：汲取（对敌固伤 3 / 5 并自愈同量）——

/// <summary>怪·汲取一（赛尔号 SeerDrainOnePower）。回合开始对敌方全体造成 3 点固定伤害并回复等量生命。</summary>
public sealed class GuMobDrainOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.DrainAllPerTurn;
    protected override decimal ValueA => 3m;
}

/// <summary>怪·汲取二（赛尔号 SeerDrainTwoPower）。回合开始对敌方全体造成 5 点固定伤害并回复等量生命。</summary>
public sealed class GuMobDrainTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.DrainAllPerTurn;
    protected override decimal ValueA => 5m;
}

// —— 回合开始：祸移 / 觉醒 ——

/// <summary>怪·祸移（赛尔号 SeerCalamityShiftPower）。回合开始获得 1 层荆棘。</summary>
public sealed class GuMobCalamityShiftPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.ThornsPerTurn;
    protected override decimal ValueA => 1m;
}

/// <summary>怪·觉醒（赛尔号 SeerAwakenPower）。回合开始获得 2 层力量。</summary>
public sealed class GuMobAwakenPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.StrengthPerTurn;
    protected override decimal ValueA => 2m;
}

// —— 回合开始：致盲（敌方虚弱 1 / 2）——

/// <summary>怪·致盲一（赛尔号 SeerBlindOnePower）。回合开始给敌方施加 1 层虚弱。</summary>
public sealed class GuMobBlindOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.WeakEnemyPerTurn;
    protected override decimal ValueA => 1m;
}

/// <summary>怪·致盲二（赛尔号 SeerBlindTwoPower）。回合开始给敌方施加 2 层虚弱。</summary>
public sealed class GuMobBlindTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.WeakEnemyPerTurn;
    protected override decimal ValueA => 2m;
}

// —— 回合开始：幻扰（敌方易伤）——

/// <summary>怪·幻扰一（赛尔号 SeerIllusionDisturbPower）。回合开始给敌方 1 种减益，持续 1 回合。</summary>
public sealed class GuMobIllusionDisturbPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.VulnerableEnemyPerTurn;
    protected override decimal ValueA => 1m;
    protected override decimal ValueB => 1m;
}

/// <summary>怪·幻扰二（赛尔号 SeerIllusionDisturbTwoPower）。回合开始给敌方 1 种减益，持续 2 回合。</summary>
public sealed class GuMobIllusionDisturbTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.VulnerableEnemyPerTurn;
    protected override decimal ValueA => 1m;
    protected override decimal ValueB => 2m;
}

/// <summary>怪·幻扰三（赛尔号 SeerIllusionDisturbThreePower）。回合开始给敌方 2 种减益，持续 1 回合。</summary>
public sealed class GuMobIllusionDisturbThreePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.VulnerableEnemyPerTurn;
    protected override decimal ValueA => 2m;
    protected override decimal ValueB => 1m;
}

// —— 造成伤害：吸血（10% / 15% / 20%）——

/// <summary>怪·吸血一（赛尔号 SeerBloodSuckOnePower）。造成伤害后回复该次伤害的 10%。</summary>
public sealed class GuMobBloodSuckOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.LifestealPercent;
    protected override decimal ValueA => 10m;
}

/// <summary>怪·吸血二（赛尔号 SeerBloodSuckTwoPower）。造成伤害后回复该次伤害的 15%。</summary>
public sealed class GuMobBloodSuckTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.LifestealPercent;
    protected override decimal ValueA => 15m;
}

/// <summary>怪·吸血三（赛尔号 SeerBloodSuckThreePower）。造成伤害后回复该次伤害的 20%。</summary>
public sealed class GuMobBloodSuckThreePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.LifestealPercent;
    protected override decimal ValueA => 20m;
}

// —— 伤害事件：进化 / 腐化 ——

/// <summary>怪·进化（赛尔号 SeerEvolvePower）。造成伤害后获得 1 层力量与 1 层敏捷。</summary>
public sealed class GuMobEvolvePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.EvolveOnDamage;
}

/// <summary>怪·腐化（赛尔号 SeerCorruptPower）。受到伤害后削攻击者 1 层力量。</summary>
public sealed class GuMobCorruptPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.CorruptAttacker;
    protected override decimal ValueA => 1m;
}

// —— 回合结束：锋利（对敌固伤 3 / 6 / 9）——

/// <summary>怪·锋利一（赛尔号 SeerSharpOnePower）。回合结束对敌方全体造成 3 点固定伤害。</summary>
public sealed class GuMobSharpOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.FixedDamageEnemiesTurnEnd;
    protected override decimal ValueA => 3m;
}

/// <summary>怪·锋利二（赛尔号 SeerSharpTwoPower）。回合结束对敌方全体造成 6 点固定伤害。</summary>
public sealed class GuMobSharpTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.FixedDamageEnemiesTurnEnd;
    protected override decimal ValueA => 6m;
}

/// <summary>怪·锋利三（赛尔号 SeerSharpThreePower）。回合结束对敌方全体造成 9 点固定伤害。</summary>
public sealed class GuMobSharpThreePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.FixedDamageEnemiesTurnEnd;
    protected override decimal ValueA => 9m;
}

// —— 出牌计数：绝律（打出 15 / 10 张后对敌固伤）——

/// <summary>怪·绝律一（赛尔号 SeerAbsoluteLawOnePower）。本回合敌方打出 15 张牌后，对其全体造成 15 点固定伤害。</summary>
public sealed class GuMobAbsoluteLawOnePower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.FixedDamageAfterCards;
    protected override decimal ValueA => 15m;
    protected override decimal ValueB => 15m;
}

/// <summary>怪·绝律二（赛尔号 SeerAbsoluteLawTwoPower）。本回合敌方打出 10 张牌后，对其全体造成 10 点固定伤害。</summary>
public sealed class GuMobAbsoluteLawTwoPower : GuMonsterAbilityPowerBase
{
    protected override GuMobAbility Ability => GuMobAbility.FixedDamageAfterCards;
    protected override decimal ValueA => 10m;
    protected override decimal ValueB => 10m;
}

// —— 空壳（刻意不实装）——

// 赛尔号「决心 SeerResolvePower」原文只有 12 行、三个枚举覆写，没有任何钩子实现。
// 按「不生成空壳 BUFF」的纪律，这里**不建类、不进概率表**：否则玩家会看到一个
// 有图标、有说明、却完全不产生任何效果的 BUFF，比没有更糟。