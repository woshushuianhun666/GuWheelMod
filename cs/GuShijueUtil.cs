// 十绝体·共用小工具（2026-11-28）。
// 手牌取法集中在这里：GuYanhuangBurnPower / GuShiyangSnakeskinPower 等多个状态类都要用，
// 写在各自类里会重复且跨类访问不到（C# 私有静态成员不共享）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuShijueUtil
{
    /// <summary>当前手牌（取不到返回空表，绝不抛）。</summary>
    internal static List<CardModel> Hand(Player player)
    {
        try { return PileType.Hand.GetPile(player).Cards.ToList(); }
        catch { return new List<CardModel>(); }
    }

    /// <summary>局内随机整数（优先玩家专用随机流，同种子可复现）。</summary>
    internal static int Rnd(Player? player, int maxExclusive)
    {
        if (maxExclusive <= 1) return 0;
        try
        {
            var rng = player?.RunState?.Rng?.Niche;
            if (rng is not null) return rng.NextInt(maxExclusive);
        }
        catch { }
        return new Random().Next(maxExclusive);
    }
}
