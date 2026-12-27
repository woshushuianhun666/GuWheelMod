// 仙窍产出（用户 2026-11-26 任务2）。
// 六转成仙后，**每一幕每前进一层发一次仙元**，按用户给的平衡表：
//
//   转数  仙元  单颗折算青提   基准颗数/层  每层实际颗数
//   六转  青提        1            5           5.9
//   七转  红枣      100            6           7.0
//   八转  白荔    1 万            8           9.4
//   九转  黄杏  100 万           10          11.7
//
// 发放口径：**按「每层实际颗数」发本转仙元**（5.9/7.0/9.4/11.7），
// 小数部分累积到下次（避免每层取整长期少发）。
// 账本统一折算成「青提当量」保存，便于跨转比较与后续消耗。
#nullable enable
using System;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>仙元账本（青提当量，long 防溢出）。</summary>
internal static class GuXianYuan
{
    /// <summary>累计仙元（折算成青提当量）。</summary>
    internal static long QingTi;
    /// <summary>小数颗数累积（每转独立累积，转数变化时清零）。</summary>
    private static double _frac;
    private static int _fracRank = -1;

    /// <summary>本转仙元名。</summary>
    internal static string NameOf(int rank) => rank switch
    {
        6 => "青提", 7 => "红枣", 8 => "白荔", 9 => "黄杏", _ => "—",
    };

    /// <summary>单颗折算青提当量。</summary>
    internal static long RateOf(int rank) => rank switch
    {
        6 => 1L, 7 => 100L, 8 => 10_000L, 9 => 1_000_000L, _ => 0L,
    };

    /// <summary>每层实际颗数（用户表格）。</summary>
    internal static double PerFloorOf(int rank) => rank switch
    {
        6 => 5.9, 7 => 7.0, 8 => 9.4, 9 => 11.7, _ => 0.0,
    };

    /// <summary>发一次仙元；返回本次发放的本转颗数（0=未发）。</summary>
    internal static int Grant(int rank)
    {
        double per = PerFloorOf(rank);
        long rate = RateOf(rank);
        if (per <= 0 || rate <= 0) return 0;

        if (_fracRank != rank) { _frac = 0; _fracRank = rank; }
        _frac += per;
        int whole = (int)Math.Floor(_frac);
        if (whole <= 0) return 0;
        _frac -= whole;

        // 防溢出：青提当量用 long，九转每层 11.7 颗 ×100 万，长期也不会爆
        QingTi += (long)whole * rate;
        // 用户 2026-11-27：福地每“月”产出多少颗仙元，就给多少枚仙元石
        GuEconomy.AddXianYuanShi(whole, "福地产出" + NameOf(rank) + "仙元 " + whole + " 颗");
        GuEconomy.Notify();
        return whole;
    }

    /// <summary>按当前转数把青提当量换算成本转颗数（显示用，向下取整）。</summary>
    internal static long DisplayCount(int rank)
    {
        long rate = RateOf(rank);
        return rate <= 0 ? QingTi : QingTi / rate;
    }

    internal static void Reset() { QingTi = 0; _frac = 0; _fracRank = -1; }
}

/// <summary>
/// 遗物「仙窍产出」：六转成仙后每前进一层发一次仙元（按转数查表）。
/// 计数器显示**本转仙元颗数**；未升仙时显示 0。
/// </summary>
public sealed class GuXianQiaoChanChuRelic : RelicModel
{
    private long _saved;

    public override RelicRarity Rarity => RelicRarity.Ancient;
    public override bool ShowCounter => true;
    public override int DisplayAmount =>
        (int)Math.Min(int.MaxValue, GuXianYuan.DisplayCount(GuEconomy.Rank));

    /// <summary>随存档保存仙元总量（青提当量）。</summary>
    /// ⚠ 本体 [SavedProperty] 只接受 int / int[] / 枚举 / 枚举[] / ModelId / bool / string / 卡牌类型，
    /// **不接受 long**——写成 long 会让写档抛 JsonException、整局开局直接中断
    /// （2026-11-26 godot.log:21907/21950 定位）。
    /// 内存账本仍用 long 防溢出，存档口径钳在 int 范围（约 21 亿青提当量，九转也够用）。
    [SavedProperty]
    public int SavedQingTi
    {
        get => (int)Math.Clamp(_saved, 0L, int.MaxValue);
        set { AssertMutable(); _saved = Math.Max(0L, value); GuXianYuan.QingTi = _saved; }
    }

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        try
        {
            // 2026-11-29：判据统一为「六转」（不用 Ascended 内存标记，读档后它为 false 会误拦）
            if (!GuFuDi.Unlocked) return Task.CompletedTask;   // 六转成仙后才产出
            int rank = GuEconomy.Rank;
            if (rank < 6) return Task.CompletedTask;
            int n = GuXianYuan.Grant(rank);
            if (n > 0)
            {
                SavedQingTi = (int)Math.Min(int.MaxValue, GuXianYuan.QingTi);
                Flash();
                GD.Print("[仙窍产出] 第 " + (MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState()?.TotalFloor ?? 0)
                    + " 层 → " + GuXianYuan.NameOf(rank) + "仙元 +" + n + " 颗（累计青提当量 " + GuXianYuan.QingTi + "）");
            }
        }
        catch (Exception e) { GD.PrintErr("[仙窍产出] 发放失败: " + e.Message); }
        return Task.CompletedTask;
    }
}
