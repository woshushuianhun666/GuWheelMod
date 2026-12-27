// 十绝体·塞牌拦截（2026-11-26）。
// 炎煌雷泽体「免疫灼烧状态牌」：往玩家牌堆生成灼伤牌时直接拦下。
// 落点 CardPileCmd.AddGeneratedCardToCombat —— 本体所有「塞负面牌」都走这里
// （灾劫的灼骨/眩晕/虚空也走它，所以免疫对灾劫同样生效）。
#nullable enable
using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.AddGeneratedCardToCombat))]
public static class GuBodyStuffBlockPatch
{
    [HarmonyPrefix]
    private static bool BeforeStuff(CardModel card, PileType newPileType, Player? creator)
    {
        try
        {
            if (card is null || creator is null) return true;
            if (!GuWheelChars.IsWuji(creator)) return true;
            // 炎煌雷泽体：免疫灼烧
            if (card is MegaCrit.Sts2.Core.Models.Cards.Burn && GuBody.Has(creator, "炎煌雷泽体"))
            {
                GD.Print("[十绝体] 炎煌雷泽体：免疫灼烧，拦下一张灼伤牌");
                return false;   // 跳过原方法，牌不入堆
            }
            return true;
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 塞牌拦截失败: " + e.Message); return true; }
    }
}
