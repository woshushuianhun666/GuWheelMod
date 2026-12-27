// 蛊界·元素属性事件（第 62 轮，2026-12-13）
//
// ── 用户需求（逐字）──
//   「属性加成：在每场战斗开始时，获得 AttributeAmount+1 个随机属性加成。战后获得等量金币。
//     （由事件决定 AttributeAmount=1/2/5）」
//
// ── 这个事件干什么 ──
//   给玩家「属性加成」遗物（GuElementBonusRelic），并按选项把 AttributeAmount 定成 1 / 2 / 5。
//   四档与赛尔号 SeerAttributeInflation 同级，但**货币换成本方已有体系**：
//     ① 动手抢（免费 + 掉血 25）        → AttributeAmount = 1
//     ② 免费试用（免费，无代价）        → 见下方「为什么没有这一档」
//     ③ 小付（20 元石）                 → AttributeAmount = 2
//     ④ 全押（200 元石）                → AttributeAmount = 5
//
// ── 为什么砍掉「免费试用」那一档 ──
//   赛尔号把「免费得 1 档」和「掉血得 1 档」并列，但两者 AttributeAmount 都是 1，
//   免费那档严格优于「动手抢」⇒ 有理性的玩家永远不会选「动手抢」，那档就成死选项。
//   本事件把最低档（=1）统一放到「动手抢」，代价是掉 25 点血，符合原版精神且无死选项。
//
// ── 为什么货币用元石而不是金币 ──
//   赛尔号用的是 TitanSpirit / SeerBean 两种专属货币，我方没有。金币在蛊界里由战斗大量产出、
//   数量级失控（第 62 轮实测战后一次上百），拿金币当定价会让"贵"这个语义失效。
//   元石是蛊界自有的稀缺货币（GuEconomy.YuanShi），且已有 TrySpend 的成熟写法 ⇒ 用元石。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 属性灌顶：把「属性加成」遗物按档位塞给玩家。
/// 档位只有三种取值：1 / 2 / 5（与用户口径一致）。
/// </summary>
public sealed class GuElementAttributeEvent : EventModel
{
    /// <summary>「动手抢」档：掉这么多血，换 AttributeAmount = 1。</summary>
    public const decimal BeatThemUpHpCost = 25m;

    /// <summary>「小付」档的元石价，换 AttributeAmount = 2。</summary>
    public const int SmallPayYuanShi = 20;

    /// <summary>「全押」档的元石价，换 AttributeAmount = 5。</summary>
    public const int AllInYuanShi = 200;

    /// <summary>单人事件（不共享给队友）。理由：遗物是发给个人手上的。</summary>
    public override bool IsShared => false;

    /// <summary>所有幕都可能出现。</summary>
    public override bool IsAllowed(IRunState runState) => true;

    protected override IReadOnlyList<EventOption> GenerateInitialOptions()
    {
        return new List<EventOption>
        {
            new(this, BeatThemUp, InitialOptionKey("BEAT_THEM_UP")),
            new(this, SmallPay,  InitialOptionKey("SMALL_PAY")),
            new(this, AllIn,     InitialOptionKey("ALL_IN")),
        };
    }

    /// <summary>
    /// 收尾文案走 events 表 <c>&lt;ID&gt;.pages.&lt;NAME&gt;.description</c>。
    /// ⚠ 后缀不能省：本体 events.json 的 675 个 page 键里没有裸 <c>.pages.X</c>，只有
    ///   <c>.pages.X.description</c> / <c>.options.Y.title|description</c> / <c>.selectionScreenPrompt</c>。
    /// </summary>
    private LocString Page(string name) => L10NLookup(Id.Entry + ".pages." + name + ".description");

    // ── ① 动手抢：掉 25 血，白得 1 档 ──
    private async Task BeatThemUp()
    {
        try
        {
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), Owner!.Creature, BeatThemUpHpCost,
                ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
        }
        catch (Exception e) { Godot.GD.PrintErr("[蛊界元素] 事件掉血失败: " + e.Message); }
        await GrantBonus(1);
        SetEventFinished(Page("BEAT_THEM_UP"));
    }

    // ── ② 小付：20 元石 → 2 档 ──
    private async Task SmallPay()
    {
        if (GuEconomy.YuanShi < SmallPayYuanShi)
        {
            SetEventFinished(Page("NOT_ENOUGH_CURRENCY"));
            return;
        }
        GuEconomy.YuanShi -= SmallPayYuanShi;
        RefreshEconomy();
        await GrantBonus(2);
        SetEventFinished(Page("SMALL_PAY"));
    }

    // ── ③ 全押：200 元石 → 5 档 ──
    private async Task AllIn()
    {
        if (GuEconomy.YuanShi < AllInYuanShi)
        {
            SetEventFinished(Page("NOT_ENOUGH_CURRENCY"));
            return;
        }
        GuEconomy.YuanShi -= AllInYuanShi;
        RefreshEconomy();
        await GrantBonus(5);
        SetEventFinished(Page("ALL_IN"));
    }

    /// <summary>扣费后落盘并刷新遗物计数器（Save 是 public，Notify 是 internal，同类库里不能直接点出来）。</summary>
    private static void RefreshEconomy()
    {
        try
        {
            GuEconomy.Save();
            GuCurrencyRelics.RefreshAll();
        }
        catch (Exception e) { Godot.GD.PrintErr("[蛊界元素] 元石扣费刷新失败: " + e.Message); }
    }

    /// <summary>
    /// 发「属性加成」遗物，并把 AttributeAmount 定成指定档。
    /// ⚠ 必须先 ToMutable() 再改字段：ModelDb.Relic&lt;T&gt;() 返回的是**原型单例**，
    ///   直接改会污染所有后续对局（赛尔号同样先 ToMutable 再赋值）。
    /// ⚠ 玩家已持有这件遗物时不重复发，改为把已有那件的档位抬到 max(现有, 目标)，
    ///   否则会出现两件同 ID 遗物 / 后一件被丢弃的歧义。
    /// </summary>
    private async Task GrantBonus(int amount)
    {
        try
        {
            var owner = Owner;
            if (owner is null) return;

            // 已经拿过：只抬档位，不发第二件
            foreach (var r in owner.Relics)
            {
                if (r is GuElementBonusRelic existing)
                {
                    if (amount > existing.AttributeAmount) existing.AttributeAmount = amount;
                    return;
                }
            }

            var relic = (GuElementBonusRelic)ModelDb.Relic<GuElementBonusRelic>().ToMutable();
            relic.AttributeAmount = amount;
            await RelicCmd.Obtain(relic, owner, -1);
        }
        catch (Exception e) { Godot.GD.PrintErr("[蛊界元素] 事件发放属性加成遗物失败: " + e.Message); }
    }

    /// <summary>
    /// 动态变量：让文案能引用具体数值（[blue]{BeatThemUpHpCost}[/blue] 等）。
    /// 键名与 events.json 里的 {…} 占位符必须逐字一致。
    /// </summary>
    protected override IEnumerable<MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar> CanonicalVars
    {
        get
        {
            // ⚠ 三个变量名必须与 events.json 里的 {…} 占位符逐字一致。
            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.DamageVar(
                "BeatThemUpHpCost", BeatThemUpHpCost, ValueProp.Unblockable | ValueProp.Unpowered);
            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.GoldVar("SmallPayYuanShi", SmallPayYuanShi);
            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.GoldVar("AllInYuanShi", AllInYuanShi);
        }
    }
}
