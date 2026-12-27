// 「仙道杀招」系列的共有回手机制（2026-11-28 用户需求）。
//
// 用户原话：「所有仙道杀招共有机制：每打出3张牌后，将此卡牌回到手中，
// 这个回手机制可参考赛尔号模组中卡牌邪龙勿用，唏嘘证道难的代码」
//
// 参考来源已逐字读过：reference/seer/decompiled/Seer/Cards/SeerEvilDragonUnused.cs
// （邪龙勿用 = SEER_CARD_SEER_EVIL_DRAGON_UNUSED）。它回手部分的原始骨架是
// `override AfterCardPlayedLate` + 一串门闸 + `_returningToHand` 防重入 + `CardPileCmd.Add(card, Hand, Top)`。
//
// 已核实的本体事实（照抄依据，见工作笔记第十六节）：
//   · `AbstractModel.AfterCardPlayedLate(ctx, cardPlay)` 是 public virtual（AbstractModel.cs:528），
//     由 `Hook.AfterCardPlayed` **第二轮**遍历调用（Hook.cs:322-333）；遍历集合
//     `CombatState.IterateHookListeners()`（CombatState.cs:423-480）**包含玩家全部牌堆里的卡**
//     （AllPiles 逐堆逐卡 AddRange）⇒ **卡躺在弃牌堆里也能收到这个钩子**，回手才成立。
//   · `PileType` 全集（Core/Entities/Cards/PileType.cs）：None=0 Draw=1 **Hand=2** Discard=3
//     Exhaust=4 **Play=5** Deck=6。邪龙判的是 `!=2 && !=5`，即"不在手牌、也不在正在打出的 Play 堆"，
//     原样保留 —— Play 堆里回手会把正在结算的牌弹回手上，必崩。
//   · `CardPileCmd.Add(CardModel, PileType, CardPilePosition, AbstractModel?, bool)`
//     （CardPileCmd.cs:323）邪龙传的是 `(Hand, Top, null, false)`，位置用 Top ⇒ 回手后进手牌顶端。
//   · `CardModel.Pile`（CardModel.cs:417）是 `CardPile?`，靠"哪个牌堆包含我"现算，所以必须先判 null。
//   · 计数器要能活过存读档：本体卡的同类做法是 `[SavedProperty]` 公开属性 + setter 里
//     `AssertMutable()`（GeneticAlgorithm.cs:22 / Dowsing.cs:30 / Guilty.cs:25 三处实证）。
//
// 差异点（有意为之）：邪龙勿用是"打出其他牌就回手"（每张都回），用户要的是**每 3 张才回一次**，
// 所以多一个计数器；计数只统计**别人的牌 / 不是自己这张**，且本卡躺在手上时不计数（没意义），
// 回手当场清零。本卡自己被打出时也清零（重新开始数 3 张）。
//
// 未实机验证：回手动画表现、以及与「前有古人」代打同时出牌时的计数节奏，需实机看一次。
#nullable enable
using System;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 仙道杀招共有的「每打出 3 张牌后回手」计数器与门闸。
/// 每张仙道杀招卡自己持有计数整数（存档属性）与防重入布尔（不存档），把逻辑集中在这里。
/// </summary>
internal static class GuXianDaoReturn
{
    /// <summary>攒够几张牌回手一次。</summary>
    internal const int Threshold = 3;

    /// <summary>卡面描述里统一用的说法，改数值时记得同步本地化。</summary>
    internal const string TextHint = "每打出{Count}张牌后，回到手中";

    /// <summary>
    /// 推进计数并回答"这张现在该不该回手"。会就地修改 counter。
    /// 返回 true = 调用方应立即执行 <see cref="ReturnAsync"/>（并自己负责防重入标记）。
    /// </summary>
    /// <param name="self">这张仙道杀招卡自身</param>
    /// <param name="play">刚被打出的那张牌</param>
    /// <param name="ownerCreatureSameAsSelfOwner">由调用方传的 Owner 校验结果，省得重复取 Owner</param>
    /// <param name="counter">本卡已攒的"其它牌打出数"</param>
    internal static bool Tick(CardModel self, CardPlay play, ref int counter)
    {
        try
        {
            // 战斗已经打完/正在收尾时不要再动牌堆（邪龙同款门闸，避免结算尾部把牌塞进已销毁的牌堆）
            CombatManager cm = CombatManager.Instance;
            if (cm is null || cm.IsOverOrEnding) return false;

            // 出牌者必须是同一位玩家，且这位玩家的单位还在
            if (self.Owner is null) return false;
            if (self.Owner.Creature is null || self.Owner.Creature.IsDead) return false;
            if (play is null) return false;
            if (play.Card is null) return false;
            if (!ReferenceEquals(play.Card.Owner, self.Owner)) return false;

            if (ReferenceEquals(play.Card, self))
            {
                // 自己刚被打出去：重新数，不该立刻回手（否则等于"打出即回手"）
                counter = 0;
                return false;
            }

            // 躺在手上 / 正在被结算的牌不计数也不回手
            CardPile? pile = self.Pile;
            if (pile is null) return false;
            if (pile.Type == PileType.Hand || pile.Type == PileType.Play) return false;

            counter++;
            if (counter < Threshold) return false;
            counter = 0;
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙道杀招] 回手计数异常: " + e.Message);
            return false;
        }
    }

    /// <summary>把手牌顶上的位置让给这张卡。邪龙勿用同款调用参数（Hand / Top / null / 不跳过动画）。</summary>
    internal static async System.Threading.Tasks.Task ReturnAsync(CardModel self)
    {
        try
        {
            await CardPileCmd.Add(self, PileType.Hand, CardPilePosition.Top, null, false);
        }
        catch (Exception e) { GD.PrintErr("[仙道杀招] 回手失败: " + e.Message); }
    }

}
