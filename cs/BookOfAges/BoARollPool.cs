// ─────────────────────────────────────────────────────────────────────────────
//  BoARollPool —— 把「百世书·天命」的四张池表接成 TianfuRoll 要的 IRollPool（R1031）
//
//  池子真值来自复刻件 TianfuPool（Bodies 20 / HardcodedEntries 11 / Sijues 11 / Jiyuans 4）
//  + BoAData.Talents（115 条：103 基础 + 12 恶意）。合起来 ENTRIES = 11 + 115 = 126 条，
//  与 V3 文档「ENTRIES 实际 126 条」口径一致。
//
//  IsAvailable 只判「本世是否已持有」，不判天下大同那套跨世规则 —— 跨世解锁是 V3 文档里
//  的进阶项，本轮先把「本世可买/可掷」这条主线打通。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using Baishishu.Tianfu;

namespace GuZhenRenWujiGuzhenrenChar;

internal sealed class BoARollPool : IRollPool
{
    internal static readonly BoARollPool I = new();

    private static List<PoolSpec>? _talentSpecs;
    private static List<PoolSpec>? _malice;
    private static List<PoolSpec>? _entries;

    /// <summary>115 条天赋 → PoolSpec（tizhi 恒 0，quality/cost 取数据表）。</summary>
    public IReadOnlyList<PoolSpec> TalentSpecs()
    {
        if (_talentSpecs is not null) return _talentSpecs;
        var list = new List<PoolSpec>(BoAData.Talents.Count);
        foreach (var t in BoAData.Talents)
            list.Add(TianfuPool.Entry(t.Id, t.Name, t.Quality, t.Cost, t.Desc));
        _talentSpecs = list;
        return list;
    }

    /// <summary>12 条恶意（cost &lt; 0，买它反而返点）。</summary>
    public IReadOnlyList<PoolSpec> Malice()
    {
        if (_malice is not null) return _malice;
        var list = new List<PoolSpec>();
        foreach (var t in BoAData.Talents)
            if (t.Cost < 0) list.Add(TianfuPool.Entry(t.Id, t.Name, t.Quality, t.Cost, t.Desc));
        _malice = list;
        return list;
    }

    /// <summary>ENTRIES = 11 硬编码 + 115 天赋 = 126。</summary>
    public IReadOnlyList<PoolSpec> Entries()
    {
        if (_entries is not null) return _entries;
        _entries = TianfuPool.BuildEntries(TalentSpecs());
        return _entries;
    }

    public IReadOnlyList<PoolSpec> Bodies() => TianfuPool.Bodies;

    public IReadOnlyList<PoolSpec> Sijues() => TianfuPool.Sijues;

    /// <summary>本世未持有即可选。</summary>
    public bool IsAvailable(string id) => !BoAState.Has(id);

    /// <summary>空窍档（丁/丙/乙/甲等）—— 抽卡阶段把它们当「锚」，见 TianfuRoll.HasAnchor。</summary>
    public bool IsAptitudeTier(string id)
        => id.StartsWith("v2_apt_", StringComparison.Ordinal);

    /// <summary>单条价格（负面为负）。查不到给 0，绝不抛。</summary>
    public int TalentCost(string id)
    {
        var t = BoAData.Talent(id);
        return t?.Cost ?? 0;
    }

    // ── UI 用的小工具（面板/日志要中文名，不想在两处各写一套）──

    internal static string NameOf(string id)
    {
        try
        {
            var t = BoAData.Talent(id);
            if (t is not null) return t.Name;
            var p = BoAData.Pool(id);
            if (p is not null) return p.Name;
            // 池表里还有 TianfuPool 硬编码的 11 条 + 十绝体 + 机缘，BoAData.Pools 已含全部 46 条，
            // 这里再兜一遍 TianfuPool，防 BoAData 将来只留天赋。
            var s = TianfuPool.ById(Index(), id);
            if (s is not null) return s.Name;
        }
        catch { }
        return id;
    }

    internal static int CostOf(string id)
    {
        var t = BoAData.Talent(id);
        if (t is not null) return t.Cost;
        var p = BoAData.Pool(id);
        if (p is not null) return p.Cost;
        return 0;
    }

    internal static PoolSpec? Spec(string id)
    {
        try { return TianfuPool.ById(Index(), id); } catch { return null; }
    }

    private static Dictionary<string, PoolSpec>? _idx;
    private static Dictionary<string, PoolSpec> Index()
    {
        if (_idx is not null) return _idx;
        var all = new List<PoolSpec>();
        all.AddRange(I.Bodies());
        all.AddRange(I.TalentSpecs());
        all.AddRange(I.Sijues());
        all.AddRange(I.Entries());
        all.AddRange(I.Malice());
        _idx = TianfuPool.BuildById(all, new List<PoolSpec>());
        return _idx;
    }
}
