// 罪孽（Sin）体系（2026-12-13 第 66 轮，用户指正后的补实装）
//
// 【参考对象】赛尔号 seer v5.2.0（工坊 3748337761），只借思路，代码全部自研、美术一张未用。
//   源码路径：sts2mod\reference\seer\decompiled\Seer\Powers\
//     SeerSinTier.cs（工具类，Clamp/TitleOf/SyncAsync/ApplyIfMissing/RemoveIfPresent）
//     SeerSinTierPowerBase.cs（档位基类）
//     SeerSinPower.cs（层数载体，312 行）
//     SeerSinLightPower.cs / SeerSinHeavyPower.cs / SeerSinDeathPower.cs / SeerSinUnpardonablePower.cs
//   施加者：SeerMotalianMonster.JudgeAll（:1286-1350），调用点 :432（回合开始）与 :1458（禁命永囚劫）
//
// 【★为什么这一版必须做——上一版判定被用户推翻，记下来以免再犯】
//   我曾把本体系判为「层数恒 0 空壳、不移植」，理由是「唯一施加者 SeerMotalianMonster 在本工程不存在」。
//   错在把「源码类名不存在」等同于「玩法实体不存在」。实际映射关系（见 GuZunzhePassives2.cs:351 注释）：
//     盗天魔尊 ← 莫塔里安 SeerMotalian + 马尔修斯 SeerMaerxiusi + 幽蚀豹主 SeerGhostErosionLeopardLord
//   即 GuDaoTianZunMonster（GuZunzheMonsters.cs:1551，25 招 m0-m24）就是 SeerMotalianMonster 的对应实现。
//   而 GuMotalianJudgementPower（GuZunzhePassives2.cs:357）当时只写成纯标记空壳（无任何钩子）⇒ 层数才恒 0。
//   所以缺的从来不是玩法对象，是接线。
//
// 【玩法骨架（照搬源码语义）】
//   层数 1~5；每层自动同步一个「档位 Power」，档位决定增伤比例与回合惩罚：
//     1 层 → 无档位（有罪未定罪），无增伤无惩罚
//     2 层 Light    → 自己打出伤害 +10%，回合结束受 20 点固定伤害
//     3 层 Heavy    → +50%，回合开始若血不满则最大生命被压到当前生命
//     4 层 Death    → +100%，回合结束受等于最大生命的伤害
//     5 层 Unpardonable → +300%，回合结束直接处死
//   ★增伤方向：放大**持有者自己**打出去的伤害（dealer != Owner 直接返回 1m）。
//     罪孽挂在玩家身上 ⇒ 玩家一时爆发很猛，但同时在烧自己的命。
//   ★掉层条件：敌方回合结束时，若这一轮玩家一张牌都没出且层数 > 1 ⇒ 掉 1 层。
//     即「少出牌才能洗罪」，但不出牌打不死怪 —— 这是原版刻意留的张力，不要好心改掉。
//   ★★罪孽判的是「除审判者外的全体生物」，**玩家也吃层**。
//     依据 ttyl11.github.io 莫塔里安页「万劫重枷」原文，不是按反编译内部实现反推。
//     （历史错误：曾据 AllLivingCreatures() 内部调 GetTeammatesOf 推定只判同阵营，
//       导致单怪 Boss 下目标恒空、罪孽永不涨层。已改回全场口径。）
//
// 【★与源码的刻意偏差，均已核过，不是漏做】
//   1. 源码 Light 档用 `SeerFixedDamagePower.ResolveNowAsync(ctx, Owner, 20m)` 即时结算 20 点固定伤害。
//      本工程的 GuFixedDamagePower（GuZunzhePowers.cs:27）是「回合开始对敌方全体按层数结算」的
//      另一种设计，没有对应的即时静态入口。这里改用
//        CreatureCmd.Damage(ctx, Owner, 20m, ValueProp.Unpowered | ValueProp.Unblockable, Owner, null, null)
//      口径与 GuFixedDamagePower 自己的注释完全一致（不吃格挡/力量/虚弱 = 固定伤害），不是降级实现。
//   2. 源码 `CountAliveSinners()` / `SinnerPool`（12 只罪人随机召唤）不逐只移植，
//      改为单一替身：`GuMotalianJudgementPower.AfterSideTurnStart` 中
//      「场上没有罪人 → GuZunzheSummon.SpawnAsync<GuKuangManZunMonster>(45%)；
//        已有罪人 → JudgeAllExceptSelfAsync(全场除自己)」，与万铁盟约同口径。
//      依据 ttyl11.github.io 莫塔里安页：这条召唤正是驱动整套罪印的主干，不能砍。
//      （上一版以「不重复造第二套召唤」为由放弃它，导致体系空转，已纠正。）
//   3. 源码 `SaveCombatState` / `EnsureStateLoaded` / `_turnCount` 跨战斗持久化不移植：
//      那是赛尔号存档体系中「同一怪物多次遭遇累积」的设计，本工程尊者遭遇战是一次性的，
//      罪孽随战斗结束自然消失（ShouldPowerBeRemovedAfterOwnerDeath 与本体战斗清理都保证这点）。
//   4. 源码 `BindSealMove` 后半段「封印玩家 5 张随机牌 + 3 个随机遗物」
//      （SealRandomCard@:3234 / SealRandomRelic@:1735）不移植：
//      它依赖 SeerCardSealPower / SeerRelicSealPower，本工程完全没有这套基础设施
//      （只有 GuSeerAttackCardSealPower 等三类「按牌型封印」，与「按具体牌实例封印」不是一回事）。
//      按「不臆造、不生成空壳」红线留空，不假装做了。
//      该招式的**前半段四维增益**已实装，且改为源码口径：gain = 6 * (1 + 全场罪孽总层数)。
//
// 【★同日源码复核修正的四处实现错误（第一版写错，已改）】
//   A. 裁决阵营：第一版遍历 cs.Creatures（双方，正确）；中途曾误改为 GetTeammatesOf，
//      经 ttyl11.github.io 权威页核对后**已改回全场**（除自身外所有生物，含玩家）。
//      现统一走 GuSeerSinTier.JudgeAllExceptSelfAsync。
//   B. 封罪增益：第一版写死 4/3/3/3；已改为 6*(1+总层数) 的统一 gain。
//   C. 移除档位：第一版四档全摘；已改为源码的 switch 只摘当前一档（Amount 须在 base 前快照）。
//   D. SyncAsync 位置：第一版塞进 Contains 判断内；已移出（源码 @:149 在判断之外）。
//
// 【注册】本体 ModelDb.AllAbstractModelSubtypes 自动扫描模组程序集里的 PowerModel 子类，
//   不需要特性、不需要手动 Inject（手动会 DuplicateModelException）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 罪孽档位工具（对应赛尔号 <c>SeerSinTier</c>）：夹取层数、取档位称号、按层数同步档位 Power。
/// </summary>
internal static class GuSeerSinTier
{
    /// <summary>层数下界（对应 <c>SeerSinTier.Clamp</c> 的 1）。</summary>
    internal const decimal MinLevel = 1m;

    /// <summary>层数上界（对应 <c>SeerSinTier.Clamp</c> 的 5）。</summary>
    internal const decimal MaxLevel = 5m;

    /// <summary>把任意层数夹到 1~5（源码 <c>SeerSinTier.cs:281</c>：<c>level&lt;1?1:level&gt;5?5:level</c>）。</summary>
    internal static decimal Clamp(decimal level)
    {
        if (level < MinLevel) return MinLevel;
        if (level > MaxLevel) return MaxLevel;
        return level;
    }

    /// <summary>
    /// 取当前层数对应的档位称号（源码 <c>SeerSinTier.cs:268 TitleOf</c>）。
    /// 1 层没有档位，落到「未定罪」文案。
    /// </summary>
    internal static string TitleOf(decimal level)
    {
        switch ((int)Clamp(level))
        {
            case 2: return ModelDb.Power<GuSeerSinLightPower>().Title.GetFormattedText();
            case 3: return ModelDb.Power<GuSeerSinHeavyPower>().Title.GetFormattedText();
            case 4: return ModelDb.Power<GuSeerSinDeathPower>().Title.GetFormattedText();
            case 5: return ModelDb.Power<GuSeerSinUnpardonablePower>().Title.GetFormattedText();
            default: return new LocString("powers", "GU_SEER_SIN_POWER.pendingName").GetFormattedText();
        }
    }

    /// <summary>场上存在该档位就移除（对应 <c>SeerSinTier.RemoveIfPresent</c>）。</summary>
    internal static async Task RemoveIfPresent<T>(Creature owner) where T : PowerModel
    {
        if (owner is null || !owner.IsAlive) return;
        T? present = owner.GetPower<T>();
        if (present is null) return;
        try
        {
            await PowerCmd.Remove(present);
        }
        catch { /* 战斗收尾阶段移除可能抛，忽略即可：本体也会清 */ }
    }

    /// <summary>
    /// 该档位不存在时才施加（对应 <c>SeerSinTier.ApplyIfMissing</c>）。
    /// ★amount 传的是**罪孽层数**，不是 1（源码同样如此）。
    /// </summary>
    internal static async Task ApplyIfMissing<T>(Creature owner, Creature? applier, PlayerChoiceContext ctx,
        decimal amount) where T : PowerModel
    {
        if (owner is null || !owner.IsAlive) return;
        if (owner.GetPower<T>() is not null) return;
        try
        {
            await PowerCmd.Apply<T>(ctx, owner, amount, applier, null, false);
        }
        catch { }
    }

    /// <summary>
    /// 按层数把所有档位对齐（对应 <c>SeerSinTier.SyncAsync</c>）：
    /// 先把与当前层数不匹配的档位全部移除，再给匹配的那一档补上。
    /// </summary>
    internal static async Task SyncAsync(Creature? owner, decimal level, Creature? applier, PlayerChoiceContext ctx)
    {
        if (owner is null || !owner.IsAlive) return;

        decimal n = Clamp(level);

        // 第一遍：清掉所有不匹配的档位（顺序无关，源码也是四连 RemoveIfPresent）
        if (n != 2m) await RemoveIfPresent<GuSeerSinLightPower>(owner);
        if (n != 3m) await RemoveIfPresent<GuSeerSinHeavyPower>(owner);
        if (n != 4m) await RemoveIfPresent<GuSeerSinDeathPower>(owner);
        if (n != 5m) await RemoveIfPresent<GuSeerSinUnpardonablePower>(owner);

        // 第二遍：把当前档位补上（已存在则跳过，不会重复叠）
        switch (n)
        {
            case 2m: await ApplyIfMissing<GuSeerSinLightPower>(owner, applier, ctx, n); break;
            case 3m: await ApplyIfMissing<GuSeerSinHeavyPower>(owner, applier, ctx, n); break;
            case 4m: await ApplyIfMissing<GuSeerSinDeathPower>(owner, applier, ctx, n); break;
            case 5m: await ApplyIfMissing<GuSeerSinUnpardonablePower>(owner, applier, ctx, n); break;
        }
    }

    /// <summary>
    /// 审判（对应赛尔号 <c>SeerMotalianMonster.JudgeAll</c>）：
    /// **除审判者自身外的全体生物**各 +1 层罪孽。
    /// <para>
    /// ★★作用对象是「全体生物」，不是「同阵营」。依据：
    /// ttyl11.github.io 莫塔里安页「万劫重枷」条目原文 ——
    /// 「若场上没有罪人 → 召唤 1 名罪人；若已有罪人 → 对**除自身外的全体生物**执行一次审判」。
    /// 故取 <c>CombatState.Creatures</c>（双方全体），不是 <c>GetTeammatesOf</c>。
    /// </para>
    /// <para>
    /// ⚠历史教训：上一版曾按反编译 <c>AllLivingCreatures()</c> 的内部实现
    /// （<c>GetTeammatesOf</c>）推定「只判同阵营、玩家不吃层」，并据此把本方法改成
    /// 只遍历队友集，导致单怪 Boss 下目标恒空、罪孽永远不涨。已改回全场口径。
    /// </para>
    /// </summary>
    internal static async Task JudgeAllExceptSelfAsync(Creature judge, Creature? applier, decimal amount = 1m)
    {
        if (judge is null || !judge.IsAlive) return;
        ICombatState? cs = judge.CombatState;
        if (cs is null) return;

        // 先固化成 List：Apply 是 await 的，期间集合可能被改
        List<Creature> all = new();
        foreach (Creature c in cs.Creatures)
        {
            if (c is null || !c.IsAlive) continue;
            if (c == judge) continue;            // 跳过审判者自己
            all.Add(c);
        }
        if (all.Count == 0) return;

        var ctx = new ThrowingPlayerChoiceContext();
        foreach (Creature c in all)
        {
            if (!c.IsAlive) continue;
            try
            {
                await PowerCmd.Apply<GuSeerSinPower>(ctx, c, amount, applier ?? judge, null, false);
            }
            catch { /* 单个目标失败不影响其余，战斗收尾阶段会抛 */ }
        }
    }
}

/// <summary>
/// 罪孽（对应赛尔号 <c>SeerSinPower</c>）：层数 1~5 的载体。
/// <para>
/// ★层数本身不显示数字（<see cref="DisplayAmount"/> 恒 0），靠描述里的 <c>{SinName}</c>
/// 占位符显示当前档位称号 —— 这是源码的做法，也让玩家一眼看到「自己是第几等罪」。
/// </para>
/// <para>
/// ★掉层是**反直觉**的：敌方回合结束时，如果这一轮我方一张牌都没出，层数才掉 1。
/// 所以「少出牌 = 洗罪」，但不出牌就打不死 BOSS。这个张力是原版设计，不要顺手改成「每回合掉」。
/// </para>
/// </summary>
public sealed class GuSeerSinPower : PowerModel
{
    /// <summary>本回合我方出了几张牌（源码 <c>_cardsPlayedThisTurn</c> @:182）。</summary>
    private int _cardsPlayedThisTurn;

    /// <summary>我方这一轮是否真的经过了（源码 <c>_playerTurnTaken</c> @:184）。</summary>
    private bool _playerTurnTaken;

    /// <summary>本轮是否已经做过掉层判定（源码 <c>_roundChecked</c> @:186），防止一轮掉两次。</summary>
    private bool _roundChecked;

    /// <summary>隐藏本身，靠描述里的称号表达（源码 <c>Type => (PowerType)0</c> = None）。</summary>
    public override PowerType Type => PowerType.None;

    /// <summary>源码 <c>StackType => (PowerStackType)0</c> = None：层数可见但不由引擎自动 tick。</summary>
    public override PowerStackType StackType => PowerStackType.None;

    /// <summary>罪孽没有负层。</summary>
    public override bool AllowNegative => false;

    /// <summary>★不显示层数数字（源码 <c>DisplayAmount => 0</c> @:207），改由描述显示档位称号。</summary>
    public override int DisplayAmount => 0;

    /// <summary>描述里注入当前档位称号（源码 @:190-199 注入 <c>SinName</c>）。</summary>
    public override LocString Description
    {
        get
        {
            LocString loc = base.Description;
            loc.Add("SinName", GuSeerSinTier.TitleOf(Amount));
            return loc;
        }
    }

    /// <summary>刚挂上时同步一次档位（源码 <c>AfterApplied</c> @:213）。</summary>
    public override async Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        await base.AfterApplied(applier, cardSource);
        try
        {
            await GuSeerSinTier.SyncAsync(Owner, Amount, applier, new ThrowingPlayerChoiceContext());
        }
        catch { }
    }

    /// <summary>层数一变就重新对齐档位（源码 <c>AfterPowerAmountChanged</c> @:220，判 <c>power == this</c>）。</summary>
    public override async Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power,
        decimal amount, Creature? applier, CardModel? cardSource)
    {
        await base.AfterPowerAmountChanged(choiceContext, power, amount, applier, cardSource);
        if (power != this) return;
        try
        {
            await GuSeerSinTier.SyncAsync(Owner, Amount, applier, choiceContext);
        }
        catch { }
    }

    /// <summary>记我方出了几张牌（源码 <c>AfterCardPlayed</c> @:229）。</summary>
    public override Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner is null) return Task.CompletedTask;
        // 源码判据：出的牌属于持有者所在单位
        if (cardPlay.Card is not null && cardPlay.Card.Owner is not null
            && cardPlay.Card.Owner.Creature == Owner)
        {
            _cardsPlayedThisTurn++;
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// 回合开始：自己参与时复位三个计数器，并重新对齐档位（源码 <c>AfterSideTurnStart</c> @:253，状态机 @:117-175）。
    /// </summary>
    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        await base.AfterSideTurnStart(side, participants, combatState);
        if (Owner is null) return;

        // 源码 @:140-146：三个回合标记只在「参与者含自己」时复位
        if (participants is not null && participants.Contains(Owner))
        {
            _cardsPlayedThisTurn = 0;
            _playerTurnTaken = true;
            _roundChecked = false;
        }

        // ★源码 @:149 的 SyncAsync 在 Contains 判断**之外**：只要 Owner 非空就同步一次。
        // 第一版把它塞进了 Contains 内，敌方回合开始时不补同步；虽多数情况有
        // AfterPowerAmountChanged 兜着，但顺序不同会漏掉「层数在敌方回合变、档位没跟上」的窗口。
        // SyncAsync 内部自带 IsAlive 判，死亡单位会被跳过。
        try
        {
            await GuSeerSinTier.SyncAsync(Owner, Amount, Owner, new ThrowingPlayerChoiceContext());
        }
        catch { }
    }

    /// <summary>
    /// 回合结束的掉层判定（源码 <c>AfterSideTurnEnd</c> @:267，状态机 @:27-100）：
    /// 只在**敌方**回合结束时、本轮还没判过、且我方这一轮一张牌没出、层数 &gt; 1 ⇒ 掉 1 层。
    /// </summary>
    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
        IEnumerable<Creature> participants)
    {
        await base.AfterSideTurnEnd(choiceContext, side, participants);
        if (Owner is null || !Owner.IsAlive) return;

        // 只对玩家方单位生效（源码 Owner.Player != null）；怪物身上的罪孽不洗
        if (!Owner.IsPlayer) return;
        // 源码 (int)side == 2，本体 CombatSide 枚举 {None=0, Player=1, Enemy=2}
        if (side != CombatSide.Enemy) return;
        if (!_playerTurnTaken || _roundChecked) return;

        _roundChecked = true;

        if (_cardsPlayedThisTurn > 0) return;   // 出过牌 ⇒ 罪不减
        if (Amount <= 1m) return;               // 1 层是底，不再往下掉

        try
        {
            await PowerCmd.ModifyAmount(choiceContext, this, -1m, Owner, null, false);
        }
        catch { }
    }

    /// <summary>
    /// 被移除时按**被移除瞬间的层数**摘掉对应那一档（源码 <c>AfterRemoved</c> @:283-306）。
    /// <para>
    /// ★源码原样：<c>switch (SeerSinTier.Clamp(Amount)) { case 2: 摘 Light; case 3: 摘 Heavy;
    /// case 4: 摘 Death; case 1: break; default: 摘 Unpardonable }</c>。
    /// 即**只摘当前那一档**，不是四档全摘。
    /// </para>
    /// <para>
    /// ★第一版写成了四档全摘，理由是「防幽灵增伤」。但四档同时存在的唯一途径是
    /// 每次层数变化时 <see cref="GuSeerSinTier.SyncAsync"/> 都有漏摘（Add 是 await 的，
    /// 期间可能被移除），按源码只摘一档反而更安全、更贴近原意。
    /// 若真出现幽灵档，说明 SyncAsync 有 bug，应当在 SyncAsync 修，不该在这里兜。
    /// </para>
    /// <para>
    /// 注意实现顺序：<c>base.AfterRemoved</c> 之后 <c>Amount</c> 可能已被清，故先取层数再调 base。
    /// </para>
    /// </summary>
    public override async Task AfterRemoved(Creature oldOwner)
    {
        decimal snapshot = Amount;              // 必须在 base 之前取：base 之后层数可能已归零
        await base.AfterRemoved(oldOwner);
        if (oldOwner is null) return;
        try
        {
            switch ((int)GuSeerSinTier.Clamp(snapshot))
            {
                case 2:
                    await GuSeerSinTier.RemoveIfPresent<GuSeerSinLightPower>(oldOwner);
                    break;
                case 3:
                    await GuSeerSinTier.RemoveIfPresent<GuSeerSinHeavyPower>(oldOwner);
                    break;
                case 4:
                    await GuSeerSinTier.RemoveIfPresent<GuSeerSinDeathPower>(oldOwner);
                    break;
                case 1:
                    break;                      // 未定罪：本来就没档
                default:
                    await GuSeerSinTier.RemoveIfPresent<GuSeerSinUnpardonablePower>(oldOwner);
                    break;
            }
        }
        catch { }
    }

    /// <summary>持有者死亡后罪孽一并消失（源码 @:308）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => true;
}

/// <summary>
/// 罪孽档位基类（对应赛尔号 <c>SeerSinTierPowerBase</c>）。
/// <para>
/// ★增伤方向：只放大**持有者自己**打出去的、有威力的攻击（源码 <c>dealer != Owner || !IsPoweredAttack → 1m</c>）。
/// 罪孽挂在玩家身上 ⇒ 玩家越有罪，自己的攻击越狠 —— 这不是 debuff 而是「危险的交易」。
/// </para>
/// <para>
/// 每个档位靠 <see cref="Tier"/> 与当前罪孽层数比对（<see cref="MatchesCurrentTier"/>），
/// 不匹配时回合效果自动不触发，避免「摘档瞬间还吃一次惩罚」。
/// </para>
/// </summary>
public abstract class GuSeerSinTierPowerBase : PowerModel
{
    /// <summary>本档对应的罪孽层数（2/3/4/5）。</summary>
    protected abstract decimal Tier { get; }

    /// <summary>本档给持有者自己攻击的增伤百分比（源码 <c>DamageBoostPercent</c>）。</summary>
    protected virtual decimal DamageBoostPercent => 0m;

    /// <summary>档位类型统一 None（源码 <c>Type => (PowerType)0</c>），不染红不染绿。</summary>
    public override PowerType Type => PowerType.None;

    /// <summary>单实例、层数=罪孽层数（源码 <c>StackType => (PowerStackType)1</c> = Counter）。</summary>
    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    /// <summary>增伤：只作用于持有者自己打出的 powered 攻击（源码 <c>SeerSinTierPowerBase.cs:111</c>）。</summary>
    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (dealer != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;
        if (DamageBoostPercent <= 0m) return 1m;
        return 1m + DamageBoostPercent / 100m;
    }

    /// <summary>当前罪孽层数是否还落在本档（源码 <c>MatchesCurrentTier</c> @:140）。</summary>
    protected bool MatchesCurrentTier()
    {
        if (Owner is null) return false;
        GuSeerSinPower? sin = Owner.GetPower<GuSeerSinPower>();
        if (sin is null) return false;
        return GuSeerSinTier.Clamp(sin.Amount) == Tier;
    }

    /// <summary>档位的回合惩罚本体，子类覆写（源码 <c>ApplyTurnEffect</c>）。</summary>
    protected virtual Task ApplyTurnEffect(PlayerChoiceContext choiceContext) => Task.CompletedTask;

    /// <summary>
    /// 持有者所在阵营回合结束时结算惩罚（源码 <c>AfterSideTurnEnd</c> @:133）。
    /// 四连判：持有者活着 &amp; 参与者含自己 &amp; 层数仍在本档。
    /// </summary>
    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
        IEnumerable<Creature> participants)
    {
        await base.AfterSideTurnEnd(choiceContext, side, participants);
        if (Owner is null || !Owner.IsAlive) return;
        if (participants is null || !participants.Contains(Owner)) return;
        if (!MatchesCurrentTier()) return;

        try
        {
            await ApplyTurnEffect(choiceContext);
        }
        catch { }
    }

    /// <summary>持有者死亡后档位一并消失（源码 @:152）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => true;
}

/// <summary>
/// 罪孽·轻（2 层，对应赛尔号 <c>SeerSinLightPower</c>）：
/// 自己攻击 +10%，回合结束受 20 点固定伤害。
/// </summary>
public sealed class GuSeerSinLightPower : GuSeerSinTierPowerBase
{
    protected override decimal Tier => 2m;

    protected override decimal DamageBoostPercent => 10m;

    /// <summary>回合结束的固定自伤（源码 <c>ResolveNowAsync(ctx, Owner, 20m)</c>）。</summary>
    internal const decimal FixedSelfDamage = 20m;

    protected override async Task ApplyTurnEffect(PlayerChoiceContext choiceContext)
    {
        if (Owner is null || !Owner.IsAlive) return;
        // 固定伤害口径：Unpowered（不吃力量/虚弱）+ Unblockable（不吃格挡），
        // 与 GuFixedDamagePower 自己的注释一致（见文件头偏差 1）
        await CreatureCmd.Damage(choiceContext, Owner, FixedSelfDamage,
            ValueProp.Unpowered | ValueProp.Unblockable, Owner, null, null);
    }
}

/// <summary>
/// 罪孽·重（3 层，对应赛尔号 <c>SeerSinHeavyPower</c>）：
/// 自己攻击 +50%，**回合开始**若血量不满就把最大生命压到当前生命（永久掉上限，治疗也补不回）。
/// </summary>
public sealed class GuSeerSinHeavyPower : GuSeerSinTierPowerBase
{
    protected override decimal Tier => 3m;

    protected override decimal DamageBoostPercent => 50m;

    /// <summary>
    /// 覆写回合开始而非回合结束（源码 <c>SeerSinHeavyPower.cs:54-56</c>）：
    /// 四连判后 <c>CreatureCmd.SetMaxHp(Owner, Owner.CurrentHp)</c>。
    /// </summary>
    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        await base.AfterSideTurnStart(side, participants, combatState);
        if (Owner is null || !Owner.IsAlive) return;
        if (participants is null || !participants.Contains(Owner)) return;
        if (!MatchesCurrentTier()) return;

        // 源码多一条：只有血不满才压上限，满血时不动
        if (Owner.CurrentHp >= Owner.MaxHp) return;

        try
        {
            await CreatureCmd.SetMaxHp(Owner, Owner.CurrentHp);
        }
        catch { }
    }
}

/// <summary>
/// 罪孽·死（4 层，对应赛尔号 <c>SeerSinDeathPower</c>）：
/// 自己攻击 +100%，回合结束受等于**最大生命**的伤害（基本必死，靠格挡拦不住，因为是 Unpowered 伤害）。
/// </summary>
public sealed class GuSeerSinDeathPower : GuSeerSinTierPowerBase
{
    protected override decimal Tier => 4m;

    protected override decimal DamageBoostPercent => 100m;

    protected override async Task ApplyTurnEffect(PlayerChoiceContext choiceContext)
    {
        if (Owner is null || !Owner.IsAlive) return;
        // 源码 SeerSinDeathPower.cs:60 用 (ValueProp)4 = Unpowered，且伤害值 = MaxHp
        await CreatureCmd.Damage(choiceContext, Owner, Owner.MaxHp, ValueProp.Unpowered, Owner, null, null);
    }
}

/// <summary>
/// 罪孽·不可赦（5 层，对应赛尔号 <c>SeerSinUnpardonablePower</c>）：
/// 自己攻击 +300%，回合结束直接处死。这是原版的顶格惩罚，不给任何挣扎余地。
/// </summary>
public sealed class GuSeerSinUnpardonablePower : GuSeerSinTierPowerBase
{
    protected override decimal Tier => 5m;

    protected override decimal DamageBoostPercent => 300m;

    protected override async Task ApplyTurnEffect(PlayerChoiceContext choiceContext)
    {
        if (Owner is null || !Owner.IsAlive) return;
        // 源码 SeerSinUnpardonablePower.cs:50 CreatureCmd.Kill(Owner, true)
        await CreatureCmd.Kill(Owner, true);
    }
}
