// ─────────────────────────────────────────────────────────────
//  GuBeastPassive —— 荒兽池的「常驻机制」派发（R670）
//
//  背景：GuSeerPassiveInject 是按**类名**去 GuSeerData.PassivePacks 查常驻包的，
//        荒兽池的类名是 Bs_0001…，那里当然查不到 ⇒ 上一版荒兽出手时**一条常驻都没有**。
//  本文件补上：把所有可用常驻条目汇成一个池，按「类名 + 修为」稳定抽签。
//  规则：rank ≥ 7 抽 2 条，否则 1 条；同一只怪每局、每次进场都抽到同一组（不抖）。
//  脱敏：只打印条数与编号，不打印外部 Power 名。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuBeastPassive
{
    private static string[]? _pool;

    /// <summary>本体通用件：本地已有等价实现，抽到也挂不上（GuSeerPassiveInject 会跳过），故池里先剔掉。</summary>
    private static readonly HashSet<string> Generic = new(StringComparer.Ordinal)
    {
        "StrengthPower", "DexterityPower", "ThornsPower", "RegenPower", "IntangiblePower",
        "WeakPower", "VulnerablePower", "FrailPower", "NoDrawPower", "BufferPower",
        "DoomPower", "DemisePower", "RitualPower", "TPower", "PlatingPower",
    };

    /// <summary>所有可用常驻条目（形如 "XxxPower:1"），去重并按序排列，保证跨平台稳定。</summary>
    internal static string[] Pool
    {
        get
        {
            if (_pool is not null) return _pool;
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var row in GuSeerData.PassivePacks)
            {
                if (string.IsNullOrEmpty(row)) continue;
                int bar = row.IndexOf('|');
                if (bar < 0 || bar + 1 >= row.Length) continue;
                foreach (var part in row[(bar + 1)..].Split(','))
                {
                    string p = part.Trim();
                    if (p.Length == 0) continue;
                    int colon = p.IndexOf(':');
                    string bare = colon > 0 ? p[..colon] : p;
                    if (Generic.Contains(bare)) continue;
                    set.Add(p);
                }
            }
            _pool = new List<string>(set).ToArray();
            Godot.GD.Print("[荒兽池] 常驻池 " + _pool.Length + " 条（来自我方常驻条目总表）");
            return _pool;
        }
    }

    /// <summary>给某只荒兽定它的常驻包（稳定，不随局/场变化）。池为空时返回 null。</summary>
    internal static IReadOnlyList<string>? PackFor(string cls, int rank)
    {
        var pool = Pool;
        if (pool.Length == 0) return null;

        int count = rank >= 7 ? 2 : 1;
        if (count > pool.Length) count = pool.Length;

        // Fnv1a(类名 | 修为)
        ulong h = 1469598103934665603UL;
        foreach (char c in cls) { h ^= (byte)c; h *= 1099511628211UL; }
        h ^= (ulong)(uint)rank;
        h *= 1099511628211UL;

        int step = 7919 % pool.Length;
        if (step <= 0) step = 1;

        var picked = new List<string>(count);
        int idx = (int)(h % (ulong)pool.Length);
        for (int guard = 0; guard < pool.Length && picked.Count < count; guard++)
        {
            string cand = pool[idx];
            if (!picked.Contains(cand)) picked.Add(cand);
            idx = (idx + step) % pool.Length;
        }
        return picked;
    }
}
