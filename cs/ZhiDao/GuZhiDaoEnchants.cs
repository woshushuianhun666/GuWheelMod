#nullable enable
// 智道附魔标签 / 假意熔断 / 留意快照（2026-12-19 R530 静态准备）。
//
// 硬约束（沿用原包）：
//   · Tag 仅作布尔标记；可叠层数存卡牌侧表 ExtraData，禁止拿 Tag 当计数器。
//   · 假意惩罚熔断：负面层数 ≤3、最大生命削减累计 ≤18，超出不再叠惩罚。
//   · 留意快照：Capture 记录、Restore 回写；本骨架字段留位，真实 API 读取/回写待接。
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>智道六种附魔 Tag 常量。Tag 只做布尔标记，层数另存侧表 ExtraData。</summary>
internal static class GuZhiDaoEnchantTags
{
    public const string XinYi  = "GZ_ENCHANT_XINYI";  // 新意（ExtraData: XinYiStack）
    public const string JiaYi  = "GZ_ENCHANT_JIAYI";  // 假意
    public const string KeYi   = "GZ_ENCHANT_KEYI";   // 刻意（ExtraData: KeYiKeptTurns）
    public const string WanYi  = "GZ_ENCHANT_WANYI";  // 玩意（ExtraData: WanYiStack）
    public const string LiuYi  = "GZ_ENCHANT_LIUYI";  // 留意（指向快照）
    public const string TeYi   = "GZ_ENCHANT_TEYI";   // 特意（永久三选一）
}

/// <summary>假意 Debuff 叠加上限熔断（纯静态计算，可直接用）。</summary>
internal static class GuJiaYiPenaltyCap
{
    /// <summary>同一目标身上「假意负面」最多生效层数。</summary>
    public const int MaxPenaltyStacks = 3;

    /// <summary>单目标最大生命削减累计上限（点）。</summary>
    public const int MaxHpLossTotal = 18;

    /// <summary>把当前层数 + 拟叠加层数夹到熔断上限。</summary>
    public static int ClampStacks(int current, int add)
        => System.Math.Min(current + add, MaxPenaltyStacks);

    /// <summary>按已损失生命与拟损失生命，夹到生命削减上限内。</summary>
    public static int ClampHpLoss(int alreadyLost, int wantLoss)
    {
        int remain = System.Math.Max(0, MaxHpLossTotal - alreadyLost);
        return System.Math.Min(wantLoss, remain);
    }
}

/// <summary>
/// 留意快照。Capture 记录当前状态，Restore 回写。
/// 单槽覆盖：后一次留意覆盖前一次（原包只给一个 YiSnapshot 类）。
///
/// 本轮已接字段：当前血量 / 上限 / 格挡（读取 Creature 公开属性）。
/// 姿态 / 手牌 Id / Power 栈 / 自定义标记 / 抽牌修正读取与回写仍待 API 核对，不编假读取。
/// </summary>
internal sealed class GuYiSnapshot
{
    public int CurrentHp;
    public int MaxHp;
    public int Block;
    public string Stance = "";
    public List<string> HandIds = new();
    public Dictionary<string, int> PowerStacks = new();
    public Dictionary<string, bool> CustomMarkers = new();
    public int DrawModifier;
    public bool IsValid;

    /// <summary>单槽：最近一次留意记录的快照，执念 Restore 回写这一份。</summary>
    public static GuYiSnapshot? Current;

    /// <summary>
    /// 抓取当前状态。血量 / 上限 / 格挡已接 Creature 公开属性；
    /// 姿态 / 手牌 / Power 栈 / 标记 / 抽牌修正待 API 核对后回填，现阶段不写。
    /// </summary>
    public static GuYiSnapshot Capture(Creature? self)
    {
        var snap = new GuYiSnapshot { IsValid = false };
        if (self is null) return snap;
        try
        {
            snap.CurrentHp = (int)self.CurrentHp;
            snap.MaxHp = (int)self.MaxHp;
            snap.Block = (int)self.Block;
            snap.IsValid = true;
            Current = snap;
        }
        catch { /* 读取失败保持 IsValid=false，下游 Restore 不使用 */ }
        return snap;
    }

    /// <summary>
    /// 回写当前快照。当前血量已接（夹到新上限内）；上限/格挡/姿态/手牌/Power/标记/抽牌修正
    /// 与 Capture 同步待接，IsValid=false 时直接返回不写。
    /// </summary>
    public void Restore(Creature? self)
    {
        if (!IsValid || self is null) return;
        try
        {
            int upper = (int)self.MaxHp;
            int target = System.Math.Min(CurrentHp, upper);
            self.SetCurrentHpInternal(target);
        }
        catch { /* 回写失败不许影响本体 */ }
    }

    /// <summary>回写单槽快照（执念打出时调用）。</summary>
    public static void RestoreCurrent(Creature? self)
    {
        Current?.Restore(self);
    }
}
