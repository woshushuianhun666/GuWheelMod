#nullable enable
// 食道 · 待用增幅的数据桥（R431 并入主工程）
//
// 设计口径（照 R421 逆向）：
//   增幅不是"一张牌上的临时 buff"，而是**战斗级的一个池**：吃牌往里加，出牌时按六步算法扣。
//   所以桥必须活到整场战斗结束，不能挂在某张牌上。
//
// 谁在用它：
//   食道/星道的卡牌实现（还没写）→ 出牌前 BeginCardPlay()，取值时 Boost(v)，
//   吃完调用 EatCard/EatCardSpec 加池，出牌后 SyncAsync(...) 把池值同步成 Power 层数。
//
// 现在已接的只有"数据 + 显示"：池、阵、上下文、快照都在；牌堆真正"回手/回堆"的动作
//   （ReturnTicket → CardPileCmd）**还没接**，见交接单"未完成项"。
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GuShiXing;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 食道/星道的战斗级状态桥。全部是纯数据（GuShiXing 命名空间），
/// 游戏对象只在 <see cref="SyncAsync"/> 里出现一次。
/// </summary>
public static class GuShiXingBridge
{
    /// <summary>待用增幅池（战斗级）。</summary>
    public static BoostPool Pool { get; } = new BoostPool();

    /// <summary>附着在某张手牌上的增幅（"留给最喜欢的一口"那类）。</summary>
    public static BoostPool Attached { get; } = new BoostPool();

    /// <summary>一次出牌的增幅上下文（六步算法在这里）。</summary>
    public static PlayBoostContext Ctx { get; } = new PlayBoostContext();

    /// <summary>星阵（星位/满阵/重演）。</summary>
    public static StarArray Array { get; } = new StarArray();

    /// <summary>食用账本（防重吃 + 回返票据）。</summary>
    public static EatService Eat { get; } = new EatService();

    static GuShiXingBridge()
    {
        Ctx.Pool = Pool;
        Ctx.Attached = Attached;
    }

    public static int BoostRemaining => Pool.Remaining;

    /// <summary>战斗开始/结束：把池、阵、上下文全部归零（只清战斗级，不动跨战斗数据）。</summary>
    public static void ResetCombat()
    {
        try
        {
            Pool.Clear();
            Attached.Clear();
            Ctx.Flat = 0;
            Ctx.Percent = 0;
            Ctx.Reset();

            Array.Array.Clear();
            Array.Pending.Clear();
            Array.LastArray.Clear();
            Array.ExtraSlots = 0;
            Array.NextSealPercent = 0;
            Array.Arrays = 0;
            Array.SealPercent = 0;

            // R461：卜计数与卜队列也按战斗清（标记本身挂在卡实例上，换战斗换克隆自然不带）
            GuFortune.ResetCombat();
            GuEatReturn.ResetCombat();
        }
        catch (Exception e) { GD.PrintErr("[食道·桥] 重置失败: " + e.Message); }
    }

    /// <summary>一次出牌开始：重置"已花额度"（同一次出牌内多项共享扣费靠它）。</summary>
    public static void BeginCardPlay() => Ctx.Reset();

    /// <summary>对单个数值应用增幅（六步算法）。卡牌实现里每个可增幅数值各调一次。</summary>
    public static int Boost(int value) => Ctx.Apply(value);

    /// <summary>吃牌加池，返回加完之后的池剩余（便于日志/断言）。</summary>
    public static int AddBoost(int points)
    {
        Pool.Add(points);
        return Pool.Remaining;
    }

    /// <summary>
    /// 吃一张牌：算供给 → 进池 → 进回返票据（产物牌会被调用方直接消耗，不建票据）。
    /// 返回本次供给点数；0 表示这张已经被吃过（防重吃）。
    /// </summary>
    public static int EatCard(GuCardSpec spec, bool consume, int currentTurn, ReturnMode mode = ReturnMode.DrawPile)
        => Eat.Eat(spec, Pool, consume, currentTurn, mode);

    /// <summary>
    /// 把池值同步成 Power 层数（显示用）。剩余 0 时移除 Power。
    /// 只在真正出牌/吃牌后调用，避免每帧扫。
    /// </summary>
    public static async Task SyncAsync(PlayerChoiceContext? ctx, Creature? owner, CardModel? source = null)
    {
        if (owner is null) return;
        try
        {
            int rem = Pool.Remaining;
            GuShiXingAmplifyPower? power = owner.GetPower<GuShiXingAmplifyPower>();

            if (rem <= 0)
            {
                if (power is not null) await PowerCmd.Remove(power);
                return;
            }

            if (power is null)
            {
                if (ctx is null) return;
                await PowerCmd.Apply<GuShiXingAmplifyPower>(ctx, owner, rem, owner, source, false);
            }
            else
            {
                power.SetAmount(rem, false);
            }
        }
        catch (Exception e) { GD.PrintErr("[食道·桥] 增幅显示同步失败: " + e.Message); }
    }
}
