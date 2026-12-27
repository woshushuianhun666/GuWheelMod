// 蛊界·「永久变 X 系」药水（第 62 轮，2026-12-13）
//
// 用户需求：「使用「永久变 X 系」药水或庆典多味豆时自动附身」
// 用户拍板：**36 个专用药水**（否决了"一瓶药水弹出选择器"的通用方案）。
//
// ── 一瓶药水干三件事 ──
//   ① 把玩家身上已有的元素清干净
//   ② 挂上新元素 Power
//   ③ 把「属性转化印记」遗物的永久记录改成新元素（这样下一场战斗开始时还会重挂）
//
// ── 为什么必须改遗物，而不是只挂 Power ──
//   Power 挂的是一次性状态，战后清空。用户要的是「永久改变」⇒ 真身存在遗物里，
//   战斗开始由遗物重新施加。所以药水是"改遗物 + 当场生效"两步，缺一不可。
//
// ── 药水可用时机 ──
//   Usage = AnyTime：用户没说限定战斗内，且"永久变属性"这种仪式感操作放在战斗外更合理。
//   若遗物不在身上（玩家没带印记），退化为"只挂本次战斗的属性"，不报错。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 「永久变 X 系」药水基类。子类只覆写 <see cref="Element"/> 与 <see cref="EntryKey"/>。
/// 36 瓶药水共用同一套生效逻辑，避免 36 份复制粘贴里出现 1 份写错。
/// </summary>
public abstract class GuElementPotionBase : PotionModel
{
    /// <summary>本药水指向的属性（子类覆写）。</summary>
    protected abstract GuElementType Element { get; }

    public override PotionRarity Rarity => PotionRarity.Event;

    public override PotionUsage Usage => PotionUsage.AnyTime;

    /// <summary>只作用于自己，不需要选目标。</summary>
    public override TargetType TargetType => TargetType.Self;

    public override bool CanBeGeneratedInCombat => true;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        var self = Owner?.Creature;
        if (self is null) return;

        // ① 清掉身上现有元素
        GuElementChart.ClearElements(self);

        // ② 当场挂上新元素
        var model = GuElementPowers.ModelOf(Element);
        if (model is not null)
            // ★2026-12-20 R531：ModelOf 给 canonical，Apply 会 AssertMutable 抛 CanonicalModelException（喝药水必崩）。
            await PowerCmd.Apply(new ThrowingPlayerChoiceContext(), model.ToMutable(), self, 1m, self, null, true);

        // ③ 写进遗物（永久生效 + 每战重挂）
        TrySetPermanent(Element);
    }

    /// <summary>找到玩家身上的转化印记并改属性；玩家没带就静默跳过。</summary>
    private void TrySetPermanent(GuElementType element)
    {
        try
        {
            var owner = Owner;
            if (owner is null) return;
            foreach (var relic in owner.Relics)
            {
                if (relic is GuElementSealRelic seal)
                {
                    seal.SetPermanentElement(element);
                    return;
                }
            }
        }
        catch { }
    }
}

// ———————————————— 36 瓶 ————————————————
// 类名 GuElementPotion<键>，与 GuElementPowers 的键一一对应。

public sealed class GuElementPotionJin : GuElementPotionBase { protected override GuElementType Element => GuElementType.Jin; }
public sealed class GuElementPotionMu : GuElementPotionBase { protected override GuElementType Element => GuElementType.Mu; }
public sealed class GuElementPotionShui : GuElementPotionBase { protected override GuElementType Element => GuElementType.Shui; }
public sealed class GuElementPotionYan : GuElementPotionBase { protected override GuElementType Element => GuElementType.Yan; }
public sealed class GuElementPotionTu : GuElementPotionBase { protected override GuElementType Element => GuElementType.Tu; }
public sealed class GuElementPotionQi : GuElementPotionBase { protected override GuElementType Element => GuElementType.Qi; }
public sealed class GuElementPotionFeng : GuElementPotionBase { protected override GuElementType Element => GuElementType.Feng; }
public sealed class GuElementPotionLei : GuElementPotionBase { protected override GuElementType Element => GuElementType.Lei; }
public sealed class GuElementPotionBingxue : GuElementPotionBase { protected override GuElementType Element => GuElementType.Bingxue; }

public sealed class GuElementPotionXue : GuElementPotionBase { protected override GuElementType Element => GuElementType.Xue; }
public sealed class GuElementPotionGu : GuElementPotionBase { protected override GuElementType Element => GuElementType.Gu; }
public sealed class GuElementPotionLi : GuElementPotionBase { protected override GuElementType Element => GuElementType.Li; }
public sealed class GuElementPotionDu : GuElementPotionBase { protected override GuElementType Element => GuElementType.Du; }
public sealed class GuElementPotionHun : GuElementPotionBase { protected override GuElementType Element => GuElementType.Hun; }
public sealed class GuElementPotionZhi : GuElementPotionBase { protected override GuElementType Element => GuElementType.Zhi; }
public sealed class GuElementPotionMeng : GuElementPotionBase { protected override GuElementType Element => GuElementType.Meng; }

public sealed class GuElementPotionZhen : GuElementPotionBase { protected override GuElementType Element => GuElementType.Zhen; }
public sealed class GuElementPotionXing : GuElementPotionBase { protected override GuElementType Element => GuElementType.Xing; }
public sealed class GuElementPotionXin : GuElementPotionBase { protected override GuElementType Element => GuElementType.Xin; }
public sealed class GuElementPotionYun : GuElementPotionBase { protected override GuElementType Element => GuElementType.Yun; }
public sealed class GuElementPotionLv : GuElementPotionBase { protected override GuElementType Element => GuElementType.Lv; }
public sealed class GuElementPotionZhou : GuElementPotionBase { protected override GuElementType Element => GuElementType.Zhou; }
public sealed class GuElementPotionYu : GuElementPotionBase { protected override GuElementType Element => GuElementType.Yu; }

public sealed class GuElementPotionLian : GuElementPotionBase { protected override GuElementType Element => GuElementType.Lian; }
public sealed class GuElementPotionDan : GuElementPotionBase { protected override GuElementType Element => GuElementType.Dan; }
public sealed class GuElementPotionNu : GuElementPotionBase { protected override GuElementType Element => GuElementType.Nu; }
public sealed class GuElementPotionShi : GuElementPotionBase { protected override GuElementType Element => GuElementType.Shi; }
public sealed class GuElementPotionHua : GuElementPotionBase { protected override GuElementType Element => GuElementType.Hua; }
public sealed class GuElementPotionJian : GuElementPotionBase { protected override GuElementType Element => GuElementType.Jian; }
public sealed class GuElementPotionBing : GuElementPotionBase { protected override GuElementType Element => GuElementType.Bing; }
public sealed class GuElementPotionYin : GuElementPotionBase { protected override GuElementType Element => GuElementType.Yin; }

public sealed class GuElementPotionRen : GuElementPotionBase { protected override GuElementType Element => GuElementType.Ren; }
public sealed class GuElementPotionTian : GuElementPotionBase { protected override GuElementType Element => GuElementType.Tian; }
public sealed class GuElementPotionYinyang : GuElementPotionBase { protected override GuElementType Element => GuElementType.Yinyang; }

public sealed class GuElementPotionSha : GuElementPotionBase { protected override GuElementType Element => GuElementType.Sha; }
public sealed class GuElementPotionJinzhi : GuElementPotionBase { protected override GuElementType Element => GuElementType.Jinzhi; }

/// <summary>
/// 蛊界药水池。36 瓶「永久变 X 系」全部登记在这里。
/// ⚠ 池子必须被 ModelDb.AllPotionPools / AllPotions 收录，否则药水既抽不到、
///   鼠标移上去也会因取不到池而抛异常（与遗物同坑，见 GuRelicRegisterPatch 注释）。
/// </summary>
public sealed class GuElementPotionPool : PotionPoolModel
{
    public override string EnergyColorName => "wujimozun";

    public override Color LabOutlineColor => StsColors.red;

    protected override IEnumerable<PotionModel> GenerateAllPotions() =>
    [
        ModelDb.Potion<GuElementPotionJin>(), ModelDb.Potion<GuElementPotionMu>(),
        ModelDb.Potion<GuElementPotionShui>(), ModelDb.Potion<GuElementPotionYan>(),
        ModelDb.Potion<GuElementPotionTu>(), ModelDb.Potion<GuElementPotionQi>(),
        ModelDb.Potion<GuElementPotionFeng>(), ModelDb.Potion<GuElementPotionLei>(),
        ModelDb.Potion<GuElementPotionBingxue>(),
        ModelDb.Potion<GuElementPotionXue>(), ModelDb.Potion<GuElementPotionGu>(),
        ModelDb.Potion<GuElementPotionLi>(), ModelDb.Potion<GuElementPotionDu>(),
        ModelDb.Potion<GuElementPotionHun>(), ModelDb.Potion<GuElementPotionZhi>(),
        ModelDb.Potion<GuElementPotionMeng>(),
        ModelDb.Potion<GuElementPotionZhen>(), ModelDb.Potion<GuElementPotionXing>(),
        ModelDb.Potion<GuElementPotionXin>(), ModelDb.Potion<GuElementPotionYun>(),
        ModelDb.Potion<GuElementPotionLv>(), ModelDb.Potion<GuElementPotionZhou>(),
        ModelDb.Potion<GuElementPotionYu>(),
        ModelDb.Potion<GuElementPotionLian>(), ModelDb.Potion<GuElementPotionDan>(),
        ModelDb.Potion<GuElementPotionNu>(), ModelDb.Potion<GuElementPotionShi>(),
        ModelDb.Potion<GuElementPotionHua>(), ModelDb.Potion<GuElementPotionJian>(),
        ModelDb.Potion<GuElementPotionBing>(), ModelDb.Potion<GuElementPotionYin>(),
        ModelDb.Potion<GuElementPotionRen>(), ModelDb.Potion<GuElementPotionTian>(),
        ModelDb.Potion<GuElementPotionYinyang>(),
        ModelDb.Potion<GuElementPotionSha>(), ModelDb.Potion<GuElementPotionJinzhi>(),
    ];
}
