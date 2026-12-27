// 蛊界·元素属性遗物与事件（第 62 轮，2026-12-13）
//
// ── 用户需求（逐字）──
//   ①「这些结算机制记录你永久改变属性的元素。持有期间，于每场战斗开始时重新施加该元素。
//      当前属性：{当前元素}。（使用「永久变 X 系」药水或庆典多味豆时自动附身）」
//   ②「属性加成：在每场战斗开始时，获得 AttributeAmount+1 个随机属性加成。战后获得等量金币。
//      （由事件决定 AttributeAmount=1/2/5）」
//
// ── 两件遗物 ──
//   GuElementSealRelic（属性转化印记）   —— 记「我是哪个属性」，每战开战重挂
//   GuElementBonusRelic（属性加成）      —— 每战随机挂 N 个元素，战后按数量给金币
//
// ── 为什么不把元素直接挂在 Player 上 ──
//   本体的 Power 只能挂在 Creature 上，且战斗结束会清空。所以「永久属性」必须存在遗物里，
//   BeforeCombatStart 时再往 Owner.Creature 身上重新 Apply —— 这正是用户说的「持有期间每战重施加」。
//
// ── 存档字段口径（踩过的坑，别改）──
//   _elementIndex 用 **1-based**（1..36），0 = 未转化。原因：[SavedProperty] 的 int 默认值是 0，
//   如果拿 0 当「金道」，老存档没有这个字段时会静默变成金道。0 必须留给「无属性」。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 属性转化印记：记录玩家「永久改变」后的元素属性，并在每场战斗开始时重新挂上。
/// 获得方式：开局自带一件；喝「永久变 X 系」药水时调用 <see cref="SetPermanentElement"/> 改属性。
/// </summary>
public sealed class GuElementSealRelic : RelicModel
{
    /// <summary>当前元素的 1-based 序号；0 = 尚未转化（无属性）。</summary>
    private int _elementIndex;

    /// <summary>
    /// 描述文案里的 {CurrentElement} 变量。**必须是同一个实例**：
    /// CanonicalVars 只在首次构造 DynamicVarSet 时求值一次，改值只能改这个字段。
    /// 实测 StringVar 在 SmartFormat 下走 ToString() 覆写，中文值能正常渲染。
    /// </summary>
    private readonly StringVar _currentElementVar = new StringVar("CurrentElement", "无");

    public override RelicRarity Rarity => RelicRarity.Starter;

    /// <summary>计数器显示元素序号（0 显示为 0 = 无）。</summary>
    public override bool ShowCounter => true;
    public override int DisplayAmount => _elementIndex;

    protected override IEnumerable<DynamicVar> CanonicalVars
    {
        get
        {
            _currentElementVar.StringValue = CurrentElementName;
            yield return _currentElementVar;
        }
    }

    /// <summary>
    /// 当前元素 1-based 序号。**0 = 无属性**，不要改成为 0-based。
    /// </summary>
    [SavedProperty]
    public int ElementIndex
    {
        get => _elementIndex;
        set
        {
            AssertMutable();
            _elementIndex = value;
            try { _currentElementVar.StringValue = CurrentElementName; } catch { }
            try { InvokeDisplayAmountChanged(); } catch { }
        }
    }

    /// <summary>当前属性（无则 null）。</summary>
    public GuElementType? CurrentElement =>
        _elementIndex >= 1 && _elementIndex <= GuElementChart.Count
            ? (GuElementType)(_elementIndex - 1)
            : null;

    /// <summary>当前属性中文名，未转化时返回「无」（属性说明里 {当前元素} 的取值）。</summary>
    public string CurrentElementName =>
        CurrentElement is { } e ? GuElementChart.NameOf(e) : "无";

    /// <summary>
    /// 设定永久元素（药水/庆典多味豆调用）。传 null = 清除元素。
    /// </summary>
    public void SetPermanentElement(GuElementType? element)
    {
        ElementIndex = element is { } e ? (int)e + 1 : 0;
        // 战斗中也立刻换上，不必等下一场
        try { ReplaceElementOnOwner(); } catch { }
    }

    /// <summary>
    /// 把 Owner 身上的**本命**元素换掉后挂上当前元素（非战斗期调用无副作用）。
    /// ★第64轮修：这里只清「本命」那一枚（ClearPrimaryElements），不碰「属性加成」遗物发的随机属性，
    ///   否则两件遗物的 BeforeCombatStart 谁先谁后会导致随机属性被抹掉。
    /// </summary>
    private void ReplaceElementOnOwner()
    {
        var creature = Owner?.Creature;
        if (creature is null) return;
        GuElementChart.ClearPrimaryElements(creature);
        if (CurrentElement is not { } e) return;
        var model = GuElementPowers.ModelOf(e);
        if (model is null) return;
        // ★2026-12-14 第39轮：本命属性挂完之后核对一次「道痕互斥」说明条。
        //   不能直接 `_ = SyncAsync(...)`——上面那句 Apply 是 fire-and-forget，
        //   同步执行到 SyncAsync 时实例可能还没进 Powers，会数错元素个数。
        //   所以把两步串在同一个异步链上。
        _ = ApplyElementThenSyncAsync(creature, model);
    }

    /// <summary>挂本命属性 → 再核对互斥说明条（顺序有保证）。</summary>
    private static async Task ApplyElementThenSyncAsync(Creature creature, PowerModel model)
    {
        try
        {
            var ctx = new ThrowingPlayerChoiceContext();
            // ★2026-12-20 R531：ModelOf 给的是 ModelDb 里的 canonical 实例（IsMutable==false），
            //   PowerCmd.Apply 进门先 AssertMutable ⇒ 抛 CanonicalModelException（同 GuMonsterDaoHen.cs:537 那个坑）。
            await PowerCmd.Apply(ctx, model.ToMutable(), creature, 1m, creature, null, true);
            await GuDaoHenExclusivePower.SyncAsync(creature);
        }
        catch { }
    }

    public override Task BeforeCombatStart()
    {
        ReplaceElementOnOwner();
        return Task.CompletedTask;
    }
}

/// <summary>
/// 属性加成：每场战斗开始时获得 <see cref="AttributeAmount"/>+1 个随机元素属性，战斗结束按数量给金币。
/// AttributeAmount 由事件决定（1 / 2 / 5）。
/// </summary>
public sealed class GuElementBonusRelic : RelicModel
{
    private int _attributeAmount = 1;

    /// <summary>描述里的 {BonusCount}（= AttributeAmount+1，本场会拿到的属性个数）。</summary>
    private readonly IntVar _bonusCountVar = new IntVar("BonusCount", 2m);

    /// <summary>描述里的 {GoldPerAttribute}（每个属性折算的金币）。</summary>
    private readonly IntVar _goldPerAttrVar = new IntVar("GoldPerAttribute", 10m);

    public override RelicRarity Rarity => RelicRarity.Uncommon;

    public override bool ShowCounter => true;
    /// <summary>显示「本场会拿到的元素个数」= AttributeAmount + 1（与文案一致）。</summary>
    public override int DisplayAmount => _attributeAmount + 1;

    /// <summary>每多一个属性，战后给多少金币。</summary>
    public const int GoldPerAttribute = 10;

    protected override IEnumerable<DynamicVar> CanonicalVars
    {
        get
        {
            _bonusCountVar.BaseValue = _attributeAmount + 1;
            _goldPerAttrVar.BaseValue = GoldPerAttribute;
            yield return _bonusCountVar;
            yield return _goldPerAttrVar;
        }
    }

    /// <summary>事件设定的档位（1 / 2 / 5）。</summary>
    [SavedProperty]
    public int AttributeAmount
    {
        get => _attributeAmount;
        set
        {
            AssertMutable();
            _attributeAmount = Math.Clamp(value, 0, 36);
            // BaseValue 的 setter 内部会调 ResetToBase()，连带刷新 PreviewValue，悬停文案随即更新
            try { _bonusCountVar.BaseValue = _attributeAmount + 1; } catch { }
            try { InvokeDisplayAmountChanged(); } catch { }
        }
    }

    public override async Task BeforeCombatStart()
    {
        var creature = Owner?.Creature;
        if (creature is null) return;

        // ★第64轮修：先清掉上一场发的随机属性。否则每场只在"已有同属性"时跳过，
        //   属性会一场比一场多（1→2→3…），克制倍率越叠越离谱。
        //   只清 IsBonusElement 的，不碰封印遗物的本命属性。
        try { GuElementChart.ClearBonusElements(creature); } catch { }

        int total = _attributeAmount + 1;
        if (total <= 0) return;

        var rng = Owner?.RunState?.Rng?.CombatTargets;
        if (rng is null) return;

        for (int i = 0; i < total; i++)
        {
            var element = (GuElementType)rng.NextInt(GuElementChart.Count);
            // 已经有同一属性就不重复挂（元素是「有/无」，重复无意义）
            if (GuElementChart.ElementsOf(creature).Contains(element)) continue;
            var model = GuElementPowers.ModelOf(element);
            if (model is null) continue;
            // ★2026-12-20 R531 致命修复：这里是**整场战斗卡死**的根因。
            //   `ModelOf` 返回 canonical（IsMutable==false），PowerCmd.Apply 进门 AssertMutable
            //   ⇒ CanonicalModelException 冒到 Hook.BeforeCombatStart 之外
            //   ⇒ 本体打印 "Combat #1 turn loop died while its combat is in progress; the combat is stuck"
            //   ⇒ 手牌一张都发不出来（用户报「没有牌发放给我，我出不了牌」）。
            //   同坑已在 GuMonsterDaoHen.cs:537 修过一次，这处漏了。
            PowerModel mutable = model.ToMutable();
            await PowerCmd.Apply(new ThrowingPlayerChoiceContext(), mutable, creature, 1m, creature, null, true);
            // 打上「随机加成」标记，供封印遗物与本遗物下一场区分清理范围
            try
            {
                foreach (var p in creature.Powers)
                {
                    if (p is GuElementPowerBase ep && ep.Element == element) ep.IsBonusElement = true;
                }
            }
            catch { }
        }
        try { Flash(); } catch { }
        // ★2026-12-14 第39轮：随机属性发完后核对「道痕互斥」说明条。
        //   这里是可以 await 的（BeforeCombatStart 就是 async），所以直接等，
        //   保证战斗开始时面板上一定已经能看到这条。
        await GuDaoHenExclusivePower.SyncAsync(creature);
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        try
        {
            int gold = (_attributeAmount + 1) * GoldPerAttribute;
            if (gold > 0 && Owner is not null)
            {
                _ = PlayerCmd.GainGold(gold, Owner, false);
                Flash();
            }
        }
        catch { }
        return Task.CompletedTask;
    }
}
