// 「一转杀道杀蛊」（2026-11-28 用户需求）。
//
// ── ★★ 第 8 轮用户修正（2026-11-28，优先级最高，覆盖本文件下方一切旧说法）──
// 用户原话：「一转杀道杀蛊并不是杀招，把杀招代码和回手代码去掉，然后再覆盖」
//   ⇒ ① **本卡不属于「仙道杀招」系列**：卡名去掉「仙道杀招」前缀（本地化 cards.json 同步改），
//        也不接入 GuXianDaoReturn（本卡从第 7 轮起就没接入，见下方「共有机制」一节原说明；
//        现在把"系列归属"的说法一并清掉）。
//   ② **删除"打出后回到手牌"**：OnPlay 末尾的 CardPileCmd.Add(Hand) 已删 ⇒ 本卡打出后正常进弃牌堆。
//   ③ 保留不变：5 点伤害 / 自扣 6 点生命 / 击杀敌人 +6 最大生命 / 整局每打出一次三项成长 /
//        稀有卡 / 幽魂魔尊十张初始牌。
// ⚠ 本文件下方注释里所有"回手""仙道杀招"字样均为第 7 轮及以前的**旧设计记录**，只作历史保留，
//   以本块为准（已逐处标注）。
//
// ── 以下为最初立项时的原始需求记录 ──
// 用户原话：
//   「初始牌 一转杀道杀蛊 造成5点伤害，扣除自身6点生命，击杀敌人时增加6点最大体力。
//     打出后回到手牌。整局游戏中此牌每打出一次，所有杀蛊伤害+1，扣血-1。增加最大体力+1.
//     参考赛尔号模组中卡牌歔歔证道难 PP: 3/3 造成3点伤害，扣除自身10点生命。打出后回到手牌。
//     整局游戏中此牌每打出一次，伤害+1，扣血-1。的代码」
//   追加澄清：「体力时最大生命值」⇒「最大体力」= 最大生命值（MaxHp），不是能量。
//   后半段「PP: 3/3 …」是参考卡欷歔证道难自己的文案，不是第二张卡（已核对本地化）。
//
// ── 参考件已逐字读过 ──
// reference\seer\decompiled\Seer\Cards\SeerSighTaoDifficulty.cs（欷歔证道难真身，SEER_CARD_SEER_SIGH_TAO_DIFFICULTY）。
// 借的 4 条核心手法：
//   1) 成长不存"当前值"，存"打出次数"：[SavedProperty] int PlayCount，setter 里重算 DynamicVars.BaseValue
//      ⇒ 卡面数字与 tooltip 插值自动跟着变，不需要自写 UI。
//   2) 打出后把次数回写到 DeckVersion（牌组里那张真身），否则成长出战斗就丢。
//      （实证：CardModel.cs:1010 public CardModel? DeckVersion）
//   3) 扣血减到负数自动转治疗（参考件原样：HpLoss>=0 走 Damage，否则 Heal(-v)）。
//   4) 打出后回手 —— ★第 8 轮用户已要求删除，见文件顶部修正块，此处仅作历史记录。
// 有意不抄的：参考件继承 SeerPpCardModel（PP 次数体系），我们没有 PP，直接继承本体 CardModel。
//
// ── 本卡新增的两处本体接口（源码级核实，见 工作笔记-一转杀道杀蛊.md）──
//   · 击杀判定：DamageResult.WasTargetKilled（Entities\Creatures\DamageResult.cs:112，public bool，
//     注释明写"被复活也算 true"）。AttackCommand.Execute 返回 Task<AttackCommand>，
//     结果从 AttackCommand.Results（IEnumerable<List<DamageResult>>，:149）取 ⇒ 不需要自己比血量，
//     也不需要 patch 死亡流程。
//   · 最大生命成长：CreatureCmd.GainMaxHp(Creature, decimal)（Commands\CreatureCmd.cs:915，public）
//     本体遗物/休息点大量在用（CookRestSiteOption +5、Mango、BlitzMerchantFullHealAndMaxHpEntry +6）。
//     ⚠ 绝对不要直接调 SetMaxHpInternal —— 不弹跳字、不走 MaxHpChanged 链路。
//
// ── 与「每打出3张回手」共有机制的关系（★第 8 轮：本卡已不属仙道杀招系列）──
// 本卡从立项起就**没有接入** GuXianDaoReturn.Tick（GuXianDaoReturn.cs，阈值 3），
// 两套计数本来互不干涉：共有回手机制用 GuReturnCount，本卡的整局成长用 GuPlayCount。
// 它被打出时，仍会被其它仙道杀招卡自己的 AfterCardPlayedLate 计入它们的 3 张计数
// —— 那是对方的钩子，不需要我们配合。
// ⚠ 旧注释里"本卡是打出即回手"已不成立：回手代码第 8 轮按用户要求删除。
//
// ── 2026-11-28 用户规则修正（覆盖此前的"仙道＝仙道杀招"命名约定）──
// 用户原话：「一转杀道杀蛊，所有效果只对这个唯一ID 的卡牌生效，不会和其他几转杀道蛊卡牌有关联」。
// ⇒ 本卡的成长只作用于**这个唯一 ID 的卡**，不做任何"共享注册表 / 静态计数 / 按卡名匹配
//   同类卡（几转杀道蛊）"的跨卡联动；文案同步去掉"所有杀蛊卡牌"字样，改成只说"此牌"。
// ⚠ BeforeCombatStart 的同名对齐**必须保留**（曾一度判断要删，理由错了）：
//   "这个唯一ID 的卡牌"包含同一张卡的多份副本，而幽魂魔尊初始卡组就是**十张同名卡**，
//   不对齐会出现"打过 3 次的那张 8 伤、旁边那张还 5 伤"的同屏不一致。
//   对齐只在 <c>is GuYiZhuanShaGu</c>（同一唯一 ID）之间进行，按类型匹配而非按卡名匹配，
//   因此"其他几转杀道蛊"即使卡名相近也绝不会被带进来。
//
// 未实机验证项：击杀后 GainMaxHp 的跳字表现、多张此牌时的次数对齐、扣血转治疗的动画。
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
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 一转杀道杀蛊：5 点伤害 / 自扣 6 点生命 / 击杀敌人 +6 最大生命值，
/// 整局每打出一次 → 伤害 +1、扣血 −1、击杀奖励 +1。初始牌（见 GuStartingDeckPatch）。
/// ★第 8 轮用户修正：本卡**不是仙道杀招**，且**没有"打出后回手"**（原第 5 步已删，打出后正常进弃牌堆）。
/// </summary>
public sealed class GuYiZhuanShaGu : CardModel
{
    // ==== 卡面数值（改平衡只动这里）====
    private const decimal BaseDamage = 5m;
    private const decimal BaseHpLoss = 6m;
    private const decimal BaseMaxHpGain = 6m;
    private const decimal DamageIncrement = 1m;
    private const decimal HpLossDecrement = 1m;
    private const decimal MaxHpGainIncrement = 1m;

    // 卡面变量名，和文案里的 {Damage} {HpLoss} {MaxHpGain} 一一对应。
    private const string HpLossKey = "HpLoss";
    private const string MaxHpGainKey = "MaxHpGain";
    private const string DamageIncrementKey = "DamageIncrement";
    private const string HpLossDecrementKey = "HpLossDecrement";
    private const string MaxHpGainIncrementKey = "MaxHpGainIncrement";

    private int _playCount;

    /// <summary>
    /// 1 费攻击牌，需要选一个敌人。
    /// 稀有度 = <see cref="CardRarity.Rare"/>（2026-11-28 用户指定"一转杀道杀蛊是稀有卡"）。
    /// 稀有度只影响卡面配色与奖励抽取权重，不影响它能否进初始卡组（初始入组见 GuStartingDeckPatch）。
    /// </summary>
    public GuYiZhuanShaGu() : base(1, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        // 伤害变量要带 ValueProp，本体攻击卡用 Move（=招式伤害）。
        new DamageVar(BaseDamage, ValueProp.Move),
        new DynamicVar(HpLossKey, BaseHpLoss),
        new DynamicVar(MaxHpGainKey, BaseMaxHpGain),
        new DynamicVar(DamageIncrementKey, DamageIncrement),
        new DynamicVar(HpLossDecrementKey, HpLossDecrement),
        new DynamicVar(MaxHpGainIncrementKey, MaxHpGainIncrement),
    };

    /// <summary>
    /// 整局（本局 run 内，跨战斗）已打出次数。
    /// ⚠ 必须公开属性 + setter 里 AssertMutable，本体才会把它写进存档（实证 GeneticAlgorithm.cs:22）。
    /// 重算三个数值放在 setter 里 ⇒ 读档后本体回填这个属性时数值自动恢复，不需要额外 hook。
    /// </summary>
    [SavedProperty]
    public int GuPlayCount
    {
        get => _playCount;
        set
        {
            AssertMutable();
            ApplyCount(value);
        }
    }

    /// <summary>
    /// 把次数写进本实例并重算三个卡面数值。
    /// ★2026-11-29 用户第 2 条修正：「每打出一次，**所有**一转杀道杀蛊的数值都变化，而不是只有打出的那张」。
    ///   原来只更新打出实例 + 牌组真身，其余副本要在下次出牌前 SyncFromDeckVersion 才跟上，
    ///   表现就是"打了一张，手里另一张还显示旧值"。现在抽出这个公共写入口，
    ///   由 <see cref="GuYiZhuanShaGuSync"/> 在每次出牌后遍历玩家全牌区统一调用。
    /// ⚠ 这里**刻意不走 GuPlayCount 的 setter**：setter 会 AssertMutable，
    ///   牌组里的真身（DeckVersion）在战斗中通常仍可变，但保险起见直接写字段再重算，
    ///   避免某张副本被本体标成不可变时整轮同步抛异常中断（try/catch 只记日志）。
    /// </summary>
    internal void ApplyCount(int value)
    {
        _playCount = value;
        // 参考件原样：不做人为下限，扣血减到负数由 OnPlay 转成治疗（见下）。
        DynamicVars["Damage"].BaseValue = BaseDamage + value * DamageIncrement;
        DynamicVars[HpLossKey].BaseValue = BaseHpLoss - value * HpLossDecrement;
        DynamicVars[MaxHpGainKey].BaseValue = BaseMaxHpGain + value * MaxHpGainIncrement;
    }

    // ==== 供同步层用的只读口径（改平衡时不需要动）====
    internal int RawCount => _playCount;

    /// <summary>单个实例重算后刷一次卡面（数字与 tooltip 插值都来自 DynamicVars）。</summary>
    private void RefreshCardFace()
    {
        // ★本体没有 RecalculateValues（那是 EnchantmentModel 的方法）。
        //   卡牌侧的正确口径是 DynamicVarSet.RecalculateForUpgradeOrEnchant()（DynamicVarSet.cs:147），
        //   本体 CardModel.cs:2321 自己也是这么刷的，幂等。
        //   失败不影响数值本身，只影响即时显示，故吞掉异常。
        try { DynamicVars.RecalculateForUpgradeOrEnchant(); } catch { }
    }

    /// <summary>给同步层用：把本实例对齐到次数并刷新卡面。</summary>
    internal void SyncTo(int count)
    {
        if (_playCount == count) { RefreshCardFace(); return; }
        ApplyCount(count);
        RefreshCardFace();
    }

    /// <summary>
    /// 从牌组里的真身同步次数。
    /// ⚠ 幽魂魔尊开局就有十张同名卡 ⇒ 战斗中的十个实例各有一份 GuPlayCount，
    ///   打出其中一张会把它和牌组真身加到 1，但**其余九张手上/抽牌堆里的实例仍是旧值**，
    ///   表现为"刚打过一张，手里另一张还显示 5 伤"。每次出牌前从牌组真身回读即可消除。
    ///   牌组真身一定是最大值（每次出牌都会把次数写回它，见 OnPlay 第 4 步），所以只需回读。
    /// </summary>
    private void SyncFromDeckVersion()
    {
        if (DeckVersion is GuYiZhuanShaGu deckCard && deckCard._playCount > _playCount)
            GuPlayCount = deckCard._playCount;
    }

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        SyncFromDeckVersion();

        Creature? me = Owner?.Creature;
        if (me is null || me.IsDead) return;

        // ---- 1. 攻击 ----
        // 目标取玩家本次选中的敌人；理论上 AnyEnemy 保证非空，兜底再用卡自身记录的当前目标。
        Creature? target = play.Target ?? CurrentTarget;
        if (target is not null && !target.IsDead)
        {
            AttackCommand attack = DamageCmd.Attack(DynamicVars["Damage"].BaseValue)
                .FromCard(this, null)
                .Targeting(target)
                .WithHitFx("vfx/vfx_attack_slash", null, null);
            await attack.Execute(ctx);

            // ---- 2. 击杀敌人 → 增加最大生命值 ----
            if (KilledEnemy(attack))
            {
                decimal gain = DynamicVars[MaxHpGainKey].BaseValue;
                if (gain > 0m) await CreatureCmd.GainMaxHp(me, gain);
            }
        }

        // ---- 3. 扣除自身生命（减到负数后变治疗，参考件原样）----
        decimal hpLoss = DynamicVars[HpLossKey].BaseValue;
        if (hpLoss >= 0m)
        {
            // 有意与参考件的 (ValueProp)14 不同：不带 Move 位，避免被别的模组的
            // "受到的招式伤害加成"二次放大扣血量。Unblockable = 不能被护甲格挡，
            // Unpowered = 不算遗物/药水来源（自伤不该再被"技能伤害"类效果加成）。
            await CreatureCmd.Damage(ctx, me, hpLoss,
                ValueProp.Unblockable | ValueProp.Unpowered, this, null);
        }
        else
        {
            await CreatureCmd.Heal(me, -hpLoss, true);
        }

        // ---- 4. 整局次数 +1，并同步回牌组里的真身（否则出战斗就丢成长）----
        GuPlayCount = _playCount + 1;
        if (DeckVersion is GuYiZhuanShaGu deckCard) deckCard.GuPlayCount = _playCount;

        // ---- 4b. 本场杀蛊计数 +1；满 8 张则本场所有同名卡免费（用户 2026-11-29 第32轮需求）----
        //   ★为什么放这里（OnPlay 末尾）而不是 BeforeAttack：
        //     用户口径是「每打出 8 张杀蛊」，按"打出结算成功"计数最贴近语义；
        //     放在 OnPlay 末尾也保证打出的这张本身不会因为刚满 8 而把自己这一击变成 0 费后出错。
        try { GuYiZhuanShaGuCombat.OnPlayed(Owner); } catch (Exception e)
        { GD.PrintErr("[一转杀道杀蛊] 本场免费计数失败: " + e.Message); }

        // ---- 5.（已删除）原「打出后回到手牌」----
        // 2026-11-28 第 8 轮用户要求：「一转杀道杀蛊并不是杀招，把杀招代码和回手代码去掉」。
        // 原代码为：await CardPileCmd.Add(this, PileType.Hand, CardPilePosition.Bottom, null, false);
        // 删除后本卡打出后按本体默认流程进弃牌堆；整局成长仍靠第 4 步的次数累计，不受影响。
    }

    /// <summary>
    /// 本次攻击是否打死过敌人。只看 WasTargetKilled，且要求受体是敌方
    /// （本体可能把伤害转移给第三方，比如 Osty 代受，不能因此白送最大生命）。
    /// </summary>
    private static bool KilledEnemy(AttackCommand attack)
    {
        try
        {
            foreach (List<DamageResult> hit in attack.Results)
            {
                foreach (DamageResult r in hit)
                {
                    if (!r.WasTargetKilled) continue;
                    if (r.Receiver is { IsEnemy: true }) return true;
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[一转杀道杀蛊] 击杀判定异常: " + e.Message); }
        return false;
    }

    /// <summary>
    /// 把本局所有**同名（同一唯一 ID）**副本对齐到最大次数。
    /// 幽魂魔尊初始卡组就是十张此牌（见 GuStartingDeckPatch.StartingCopies），
    /// 不对齐会出现"打过几次的那张已经 8 伤、旁边那张还 5 伤"的同屏不一致。
    /// ⚠ 只按 CLR 类型匹配 ⇒ 天然只认这一个唯一 ID，"其他几转杀道蛊"即使卡名相近也不会被带进来
    ///   （2026-11-28 用户规则：所有效果只对这个唯一ID 的卡牌生效）。
    /// ⚠ 真源必须是**牌组里的卡**（GuPlayCount 是存档属性，跟着牌组进存档），
    ///   绝对不要用静态字段当共享真源：静态值不随本局结束清零 ⇒ 新开一局会继承上一局的次数，
    ///   直接表现为"新开局第一张牌就是 5 伤 1 扣血"（2026-11-28 自查时发现并改掉）。
    /// </summary>
    public override Task BeforeCombatStart()
    {
        try
        {
            int best = _playCount;
            var deck = Owner?.Deck;
            if (deck is not null)
            {
                foreach (CardModel c in deck.Cards)
                {
                    if (c is GuYiZhuanShaGu other && other._playCount > best) best = other._playCount;
                }
            }
            if (best != _playCount) GuPlayCount = best;

            // ★2026-11-29 第32轮（用户需求）：「每打出 8 张杀蛊，本场战斗打出此牌免费」。
            //   本场计数每场清零（不是整局），所以放在 BeforeCombatStart 重置。
            // ★第33轮补充：本体**不清** `EndOfCombat` 修饰器（LocalCostModifierExpiration.EndOfCombat=0
            //   是枚举默认值，CardEnergyCost 里只有 EndOfTurn/WhenPlayed 的清理代码），
            //   所以每场开战必须先主动清掉上一场可能残留的「免费」标记，否则会跨场永久免费。
            GuYiZhuanShaGuCombat.Reset();
            GuYiZhuanShaGuCombat.ClearLeftover(Owner);
        }
        catch (Exception e) { GD.PrintErr("[一转杀道杀蛊] 次数对齐异常: " + e.Message); }
        return Task.CompletedTask;
    }

    /// <summary>
    /// 升级（用户未指定升级效果，取本体攻击卡最常见的口径：基础伤害 +1）。
    /// 用 UpgradeValueBy 而不是动 BaseValue ⇒ 与整局成长互不干扰（读档重算 BaseValue 时升级加成仍保留）。
    /// </summary>
    protected override void OnUpgrade() => DynamicVars["Damage"].UpgradeValueBy(1m);
}
