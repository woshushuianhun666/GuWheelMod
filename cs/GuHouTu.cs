// 厚土元央体·负面效果（用户 2026-11-27 数值）：
//   战斗结束时额外损失 6 点体力（按当前生命扣，永远留 ≥1 血不致死，见 GuEcoCombatEndPatch）；
//   并随机使卡组中一张牌**降级或者升级**（各 50%）：
//     · 降级 → 优先选已升级的牌
//     · 升级 → 优先选可升级且未升级的牌（排除状态/诅咒/任务牌）
//     · 没有可以降级的卡牌时 → 往牌组中加入一张「愧疚」
//   修为达到六转时负面整体移除（由调用方判断 Rank < 6）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuHouTuCurse
{
    /// <param name="ordinaryCurse">true → 无可降级时塞「凡庸」（宇宙大衍体设定）；false → 塞「愧疚」。</param>
    internal static async Task PickAndApply(Player p, bool ordinaryCurse = false)
    {
        try
        {
            var deck = p.Deck?.Cards;
            if (deck is null || deck.Count == 0) return;
            var rng = p.RunState?.Rng?.CombatCardGeneration;
            string tag = ordinaryCurse ? "宇宙大衍体" : "十绝体";

            bool downgrade = (rng?.NextBool() ?? new Random().Next(2) == 0);
            if (downgrade)
            {
                var upgraded = deck.Where(c => c.IsUpgraded).ToList();
                if (upgraded.Count > 0)
                {
                    var pick = upgraded[(rng?.NextInt(upgraded.Count) ?? new Random().Next(upgraded.Count))];
                    CardCmd.Downgrade(pick);
                    GD.Print("[" + tag + "] 负面：「" + pick.Title + "」被降级");
                    return;
                }
                // 没有可降级的牌 → 塞一张诅咒牌（大衍体=凡庸，其余=愧疚）
                CardModel? curse;
                if (ordinaryCurse)
                    curse = await CardPileCmd.AddCurseToDeck<MegaCrit.Sts2.Core.Models.Cards.Normality>(p);
                else
                    curse = await CardPileCmd.AddCurseToDeck<MegaCrit.Sts2.Core.Models.Cards.Guilty>(p);
                GD.Print("[" + tag + "] 负面：无可降级卡牌 → 牌组加入「"
                    + (curse?.Title ?? (ordinaryCurse ? "凡庸" : "愧疚")) + "」");
                return;
            }

            var upgradable = deck.Where(c => c.IsUpgradable
                && c.Type != CardType.Curse && c.Type != CardType.Status && c.Type != CardType.Quest).ToList();
            if (upgradable.Count > 0)
            {
                var pick = upgradable[(rng?.NextInt(upgradable.Count) ?? new Random().Next(upgradable.Count))];
                CardCmd.Upgrade(pick, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None);
                GD.Print("[" + tag + "] 负面：「" + pick.Title + "」被强制升级");
            }
            else
            {
                // 没有可升级的牌 → 降级一张已升级的（都动不了才什么都不做）
                var upgraded = deck.Where(c => c.IsUpgraded).ToList();
                if (upgraded.Count > 0)
                {
                    var pick = upgraded[(rng?.NextInt(upgraded.Count) ?? new Random().Next(upgraded.Count))];
                    CardCmd.Downgrade(pick);
                    GD.Print("[" + tag + "] 负面：「" + pick.Title + "」被降级");
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 卡组升降级失败: " + e.Message); }
    }
}
