// 蛊界·元素属性 Power（第 62 轮，2026-12-13）
//
// 用户需求：「元素属性你就按照我们的所有流派道痕就有多少个属性给就可以，机制可以参考赛尔号模组的
//   属性机制…这些结算机制记录你永久改变属性的元素。持有期间，于每场战斗开始时重新施加该元素。」
//
// ── 这套是怎么工作的 ──
//   36 个道 = 36 个属性，每个属性一个 Power 类（GuElement<道>Power），全部继承本文件里的基类。
//   伤害结算只写在基类一处：ModifyDamageMultiplicative。
//   倍率来源不在这里编，全部委托给 GuElementChart（26×26 表取自赛尔号源码）。
//
// ── 为什么必须「只让序号最小的那个元素结算」（这是最容易写错的地方）──
//   本体对每一个挂了 ModifyDamageMultiplicative 的 Power 都会调一次，**返回值连乘**。
//   身上同时有 3 个元素，如果每个都返回自己的倍率，结果就是 1.5×1.5×1.5 —— 完全错。
//   赛尔号的处理是：只有 (int)ElementType 最小的那个元素负责结算，其余一律返回 1.0。
//   这不是优化，是正确性前提。改动这段前先想清楚这一点。
//
// ── 三判据（逐条对照 SeerElementPower.cs）──
//   ① dealer == Owner    —— 只算自己打出去的伤害，敌人打我不吃我的属性加成
//   ② props.IsPoweredAttack() —— 只算「有威力的攻击」，中毒/反伤/直伤不吃属性克制
//   ③ 自己身上元素序号最小的那个才结算
//   守方（target）身上可能也是多属性，交给 GuElementChart.Combine 按赛尔号 MergeCoefficients 合成。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 所有元素属性 Power 的基类。子类只覆写 <see cref="Element"/> 一个成员。
/// 该挂 Buff 类型、单层、不可为负；层数不显示（元素是「有没有」而不是「几层」）。
/// </summary>
public abstract class GuElementPowerBase : PowerModel
{
    /// <summary>本 Power 代表的属性（子类覆写）。</summary>
    public abstract GuElementType Element { get; }

    /// <summary>
    /// true = 由「属性加成」遗物随机发放的临时属性；false = 玩家本命属性（封印遗物/永久变 X 系药水）。
    /// ★为什么需要这个标记：两个遗物都在 BeforeCombatStart 里动作 —
    ///   封印遗物要先 ClearElements 再挂本命属性，若属性加成遗物先执行，它随机发的属性会被一起清掉，
    ///   结果取决于遗物的枚举顺序（不可控）。有了本标记，封印遗物只清「本命」那一枚，互不干扰。
    /// </summary>
    public bool IsBonusElement { get; set; }

    /// <summary>元素对自身是增益（赛尔号同类 Power 亦为 Buff）。</summary>
    public override PowerType Type => PowerType.Buff;

    /// <summary>单层：元素只有「有/无」，不叠层。</summary>
    public override PowerStackType StackType => PowerStackType.Single;

    /// <summary>元素层数不可为负。</summary>
    public override bool AllowNegative => false;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (amount <= 0m) return 1m;
        if (Owner is null) return 1m;

        // ① 只结算自己打出去的伤害
        if (dealer != Owner) return 1m;

        // ② 只结算有威力的攻击
        if (!props.IsPoweredAttack()) return 1m;

        List<GuElementType> own;
        try { own = GuElementChart.ElementsOf(Owner); }
        catch { return 1m; }
        if (own.Count == 0) return 1m;

        // ③ 只有序号最小的那个元素负责结算，其余返回 1.0（防连乘）
        if (own[0] != Element) return 1m;

        List<GuElementType> def;
        try { def = GuElementChart.ElementsOf(target); }
        catch { return 1m; }
        if (def.Count == 0) return 1m;

        // 攻方用「身上全部元素」参与合成（赛尔号 ComputeMatchup 同口径）
        decimal mult = GuElementChart.Combine(own, def);

        // 倍率 <=0 或异常值一律回落 1.0，避免把伤害算成 0 或负数
        return mult > 0m ? mult : 1m;
    }
}

// ———————————————— 36 个具体属性 ————————————————
// 命名规则 GuElement<英文键>Power，模型 ID 由类名推导，天然不会和别的模组撞名。
// 顺序与 GuElementType 一致，便于逐个核对。

public sealed class GuElementJinPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Jin; }
public sealed class GuElementMuPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Mu; }
public sealed class GuElementShuiPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Shui; }
public sealed class GuElementYanPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Yan; }
public sealed class GuElementTuPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Tu; }
public sealed class GuElementQiPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Qi; }
public sealed class GuElementFengPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Feng; }
public sealed class GuElementLeiPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Lei; }
public sealed class GuElementBingxuePower : GuElementPowerBase { public override GuElementType Element => GuElementType.Bingxue; }

public sealed class GuElementXuePower : GuElementPowerBase { public override GuElementType Element => GuElementType.Xue; }
public sealed class GuElementGuPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Gu; }
public sealed class GuElementLiPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Li; }
public sealed class GuElementDuPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Du; }
public sealed class GuElementHunPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Hun; }
public sealed class GuElementZhiPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Zhi; }
public sealed class GuElementMengPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Meng; }

public sealed class GuElementZhenPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Zhen; }
public sealed class GuElementXingPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Xing; }
public sealed class GuElementXinPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Xin; }
public sealed class GuElementYunPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Yun; }
public sealed class GuElementLvPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Lv; }
public sealed class GuElementZhouPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Zhou; }
public sealed class GuElementYuPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Yu; }

public sealed class GuElementLianPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Lian; }
public sealed class GuElementDanPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Dan; }
public sealed class GuElementNuPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Nu; }
public sealed class GuElementShiPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Shi; }
public sealed class GuElementHuaPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Hua; }
public sealed class GuElementJianPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Jian; }
public sealed class GuElementBingPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Bing; }
public sealed class GuElementYinPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Yin; }

public sealed class GuElementRenPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Ren; }
public sealed class GuElementTianPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Tian; }
public sealed class GuElementYinyangPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Yinyang; }

public sealed class GuElementShaPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Sha; }
public sealed class GuElementJinzhiPower : GuElementPowerBase { public override GuElementType Element => GuElementType.Jinzhi; }

/// <summary>
/// 属性 ⇄ Power 类型的静态对照表：遗物/药水按序号取 Type，避免 36 段 switch。
/// 注意：这里只存 Type，实例仍必须走 ModelDb 注册（本体自动扫程序集，不要手动 Inject）。
/// </summary>
public static class GuElementPowers
{
    /// <summary>下标与 <see cref="GuElementType"/> 一致。</summary>
    public static readonly Type[] All =
    [
        typeof(GuElementJinPower), typeof(GuElementMuPower), typeof(GuElementShuiPower),
        typeof(GuElementYanPower), typeof(GuElementTuPower), typeof(GuElementQiPower),
        typeof(GuElementFengPower), typeof(GuElementLeiPower), typeof(GuElementBingxuePower),
        typeof(GuElementXuePower), typeof(GuElementGuPower), typeof(GuElementLiPower),
        typeof(GuElementDuPower), typeof(GuElementHunPower), typeof(GuElementZhiPower),
        typeof(GuElementMengPower), typeof(GuElementZhenPower), typeof(GuElementXingPower),
        typeof(GuElementXinPower), typeof(GuElementYunPower), typeof(GuElementLvPower),
        typeof(GuElementZhouPower), typeof(GuElementYuPower), typeof(GuElementLianPower),
        typeof(GuElementDanPower), typeof(GuElementNuPower), typeof(GuElementShiPower),
        typeof(GuElementHuaPower), typeof(GuElementJianPower), typeof(GuElementBingPower),
        typeof(GuElementYinPower), typeof(GuElementRenPower), typeof(GuElementTianPower),
        typeof(GuElementYinyangPower), typeof(GuElementShaPower), typeof(GuElementJinzhiPower),
    ];

    /// <summary>按属性取 Power 类型。</summary>
    public static Type Of(GuElementType e)
    {
        int i = (int)e;
        return i >= 0 && i < All.Length ? All[i] : All[0];
    }

    /// <summary>
    /// 按属性取**已注册的** Power 实例（本体 <c>ModelDb</c> 只给了泛型入口，
    /// 这里借 <c>GetId(Type)</c> + <c>GetByIdOrNull</c> 走公开路径拿到实例）。
    /// 未注册或取不到时返回 null，调用方必须判空。
    /// </summary>
    public static PowerModel? ModelOf(GuElementType e)
    {
        try
        {
            var id = ModelDb.GetId(Of(e));
            return ModelDb.GetByIdOrNull<PowerModel>(id);
        }
        catch { return null; }
    }
}
