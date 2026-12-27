// 「无极搜索」卡牌九张（2026-12-02 用户需求，选"9 张卡一一对应"）
//
// ── 卡的效果（用户未指定，本文件自行定案，已在回复里标注待确认）──
//   打出「X转无极搜索」→ 给自身挂「无极搜索·通明」，Amount = X，
//   含义：本场战斗中，档位 ≤ X 的无极搜索不再锁自己的牌（怪物侧照旧）。
//   九张卡一一对应、收益递进（一转卡只解一转，九转卡全解），
//   与"开战自动挂双方的常驻 BUFF"形成博弈：BUFF 不可清除（用户硬性要求），
//   但玩家可以用这张卡买到"本回合能出高转牌"的解，资源可被对手博弈（通明本身可被移除）。
//
// ── 为何不复用遗物那条免疫通道 ──
//   遗物（GuWujiSearchRelic）是"永久免疫对应档"，卡是"战斗内免疫 ≤ 档"，
//   两者语义不同、来源不同，分成两个判定入口，不互相覆盖。
//
// ── ★卡名带「X转」前缀的自锁矛盾（已在 GuWujiSearch.cs 修掉）──
//   GuEconomy.CardTurn 按卡名前缀「X转」解析转数 ⇒ 卡名「三转无极搜索」会被解析成 3，
//   若不把这套卡自己排除出锁区间，玩家挂三转档时这张卡也进 1..3 锁区间 ⇒ 越想破局越打不出。
//   修法在 GuWujiSearch.Locks 开头：`card is GuWujiSearchCardBase` 直接不锁（按类型不按文案）。
//
// ── 入池 ──
//   ⚠ 九张卡都必须入池：CardModel.Pool（CardModel.cs:359-378）解析不到池时直接
//   throw InvalidProgramException("Card ... is not in any card pool!")，
//   卡面配色 FrameMaterial（:346）与牌组界面都会读 ⇒ 不入池 = 一进牌组界面就崩。
//   走既有 GuColorlessInjectPatch 追加本体无色池（不自建池，自建池无人引用玩家拿不到）。
#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 「无极搜索·通明」：由九张无极搜索卡赋予，Amount = 可免疫的最高档位。
/// 与 BUFF 的区别：本 Power 是战斗内可博弈资源，**可以**被消除/移除（不加防移除补丁）。
/// </summary>
public sealed class GuWujiSearchInsightPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>取某单位当前的通明档位（0 = 没有）。</summary>
    internal static int AmountOf(Creature? c)
    {
        if (c is null) return 0;
        try
        {
            var p = c.Powers.FirstOrDefault(pw => pw is GuWujiSearchInsightPower);
            return p is null ? 0 : (int)p.Amount;
        }
        catch { return 0; }
    }
}

/// <summary>
/// 无极搜索卡牌基类。子类只声明档位 <see cref="Tier"/>。
/// 费用固定 1（与"要占一个出牌位来换解"的设计匹配），类型 Skill、稀有度 Rare。
/// </summary>
public abstract class GuWujiSearchCardBase : CardModel
{
    /// <summary>本张卡可免疫到的档位（1..9）。</summary>
    public abstract int Tier { get; }

    protected GuWujiSearchCardBase() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self) { }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            Creature? self = Owner?.Creature;
            if (self is null || !self.IsAlive) return;

            // 取最大值：先打九转卡再打一转卡不该把免疫档降回 1
            int cur = GuWujiSearchInsightPower.AmountOf(self);
            decimal want = Tier > cur ? Tier : cur;
            if (want > cur)
                await PowerCmd.Apply<GuWujiSearchInsightPower>(choiceContext, self, want, self, this, false);
            else
                GD.Print($"[无极搜索] 已有通明 {cur} 档，本卡 {Tier} 档不再降级");
        }
        catch (Exception e) { GD.PrintErr("[无极搜索] 卡牌结算失败: " + e.Message); }
    }
}

// ── 九张卡：类名即本地化键来源（GU_WUJI_SEARCH_1_CARD …），改名要同步 cards.json ──
public sealed class GuWujiSearch1Card : GuWujiSearchCardBase { public override int Tier => 1; }
public sealed class GuWujiSearch2Card : GuWujiSearchCardBase { public override int Tier => 2; }
public sealed class GuWujiSearch3Card : GuWujiSearchCardBase { public override int Tier => 3; }
public sealed class GuWujiSearch4Card : GuWujiSearchCardBase { public override int Tier => 4; }
public sealed class GuWujiSearch5Card : GuWujiSearchCardBase { public override int Tier => 5; }
public sealed class GuWujiSearch6Card : GuWujiSearchCardBase { public override int Tier => 6; }
public sealed class GuWujiSearch7Card : GuWujiSearchCardBase { public override int Tier => 7; }
public sealed class GuWujiSearch8Card : GuWujiSearchCardBase { public override int Tier => 8; }
public sealed class GuWujiSearch9Card : GuWujiSearchCardBase { public override int Tier => 9; }
