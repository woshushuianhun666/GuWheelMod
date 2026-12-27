// ─────────────────────────────────────────────────────────────
//  GuPersonRank —— 人物池修为（R672）
//
//  用户口径（2026-12-22）：「这些怪物修为也是固定六转到八转的」。
//  ★荒兽池教训：修为写死成表里的死值（2~8 转混着），玩家看到的和写的不一样。
//  这里不写死：Fnv1a(类名 | 本局种子) % 3 + 6 ⇒ 6/7/8 三档，
//  同一局同一只永远同一个转数（不会每帧抖），换局/换种子立刻变。
//
//  骨骼回退：皮肤 role 在装机皮肤目录里找不到时，用「类名 MD5 → 本体骨骼表」稳定分配，
//  不依赖任何外部模组资源（任何环境都能显示）。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuPersonRank
{
    /// <summary>★R673：模型首次装载即打一行自检日志（注册数 / 常驻池 / 道痕档位 / 注入范围），
    /// 免得又出现「写完了没人验证」的荒兽池老问题。</summary>
    static GuPersonRank() => GuPersonDiag.Boot();
    /// <summary>本体骨骼（与荒兽池同一批借用目标，全部来自本体，绝不指向外部模组）。</summary>
    private static readonly string[] FallbackScenes =
    {
        "aeonglass", "the_kin", "vantom", "lagavulin_matriarch", "kaiser_crab", "soul_fysh",
        "knowledge_demon", "test_subject", "waterfall_giant", "architect", "zapbot", "guardbot",
        "nibbit", "myte", "tunneler", "chomper", "owl_magistrate", "frog_knight", "phrog_parasite",
        "byrdpip", "mawler", "osty", "turret_operator", "fabricator", "calcified_cultist",
        "ceremonial_beast", "decimillipede", "fossil_stalker", "globe_head", "kin_priest",
        "louse_progenitor", "magi_knight", "noisebot", "stabbot", "axebot", "sewer_clam",
        "two_tailed_rat", "wriggler", "snapping_jaxfruit", "spiny_toad", "fogmog", "fat_gremlin",
        "thieving_hopper", "devoted_sculptor", "the_forgotten", "the_adversary_mk_three",
    };

    private static ulong _runSeed;
    private static bool _seedTried;

    /// <summary>本局种子（取不到就 0，退回纯类名哈希 —— 仍是稳定的六~八转）。</summary>
    private static ulong RunSeed()
    {
        if (_seedTried) return _runSeed;
        _seedTried = true;
        try
        {
            var st = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
            var rng = st?.GetType().GetProperty("Rng")?.GetValue(st);
            object? raw = rng?.GetType().GetProperty("Seed")?.GetValue(rng);
            _runSeed = raw switch
            {
                ulong u => u,
                long l => unchecked((ulong)l),
                int i => unchecked((ulong)i),
                _ => 0UL,
            };
        }
        catch { _runSeed = 0; }
        return _runSeed;
    }

    /// <summary>6~8 转：同一局稳定，换局即变。</summary>
    internal static int Roll(string cls)
    {
        ulong h = 1469598103934665603UL;
        foreach (char c in cls) { h ^= (byte)c; h *= 1099511628211UL; }
        ulong seed = RunSeed();
        for (int k = 0; k < 8; k++)
        {
            h ^= (seed >> (k * 8)) & 0xFF;
            h *= 1099511628211UL;
        }
        int v = (int)(h % 3UL);
        return GuPersonData.RankMin + Math.Min(v, GuPersonData.RankMax - GuPersonData.RankMin);
    }

    private static readonly Dictionary<string, string> _fallbackCache = new(StringComparer.Ordinal);

    /// <summary>没有皮肤时按「类名 MD5」稳定分到一只本体骨骼。</summary>
    internal static string FallbackScene(string cls)
    {
        lock (_fallbackCache)
        {
            if (_fallbackCache.TryGetValue(cls, out var cached)) return cached;
            string pick;
            try
            {
                byte[] md5 = MD5.HashData(Encoding.UTF8.GetBytes(cls));
                int idx = (int)(BitConverter.ToUInt32(md5, 0) % (uint)FallbackScenes.Length);
                pick = FallbackScenes[idx];
            }
            catch { pick = "aeonglass"; }
            _fallbackCache[cls] = pick;
            return pick;
        }
    }
}