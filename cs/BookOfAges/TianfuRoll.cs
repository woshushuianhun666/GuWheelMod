using System;
using System.Collections.Generic;

namespace Baishishu.Tianfu
{
    /// <summary>TianfuTier.tierName(double) 的复刻：kongqiaoD 值域 → 显示名。</summary>
    public static class TianfuTier
    {
        public const double Jia = 2.0;
        public const double YiA = 1.0;
        public const double YiB = 4.0;
        public const double Sijue = 3.0;
        public const double BingLo = 5.0;
        public const double BingHi = 7.0;
        public const double DingLo = 8.0;
        public const double DingHi = 10.0;

        public static string TierName(double t)
        {
            if (t == Jia) return "甲";
            if (t == YiA || t == YiB) return "乙";
            if (t == Sijue) return "十绝体";
            if (t >= BingLo && t <= BingHi) return "丙";
            if (t >= DingLo && t <= DingHi) return "丁";
            // Java: dcmpl(t, 0.0) → NaN 得 -1，ifgt(>0) 不跳 → 「未开窍」
            if (!(t > 0.0)) return "未开窍";
            return "无";
        }
    }

    /// <summary>java.util.Random 的 48 位 LCG 复刻（供 TianfuRoll 逐位对拍）。</summary>
    public interface IRand
    {
        int NextInt(int bound);
        double NextDouble();
    }

    public sealed class JavaRandom48 : IRand
    {
        private const long Multiplier = 0x5DEECE66DL;
        private const long Addend = 0xBL;
        private const long Mask = (1L << 48) - 1;

        private long _seed;

        public JavaRandom48(long seed) { _seed = (seed ^ Multiplier) & Mask; }

        private int Next(int bits)
        {
            _seed = (_seed * Multiplier + Addend) & Mask;
            return (int)((ulong)_seed >> (48 - bits));
        }

        public int NextInt(int bound)
        {
            if (bound <= 0) throw new ArgumentException("bound must be positive");
            if ((bound & -bound) == bound) return (int)((bound * (long)Next(31)) >> 31);
            int bits, val;
            do
            {
                bits = Next(31);
                val = bits % bound;
            } while (bits - val + (bound - 1) < 0);
            return val;
        }

        public double NextDouble()
        {
            return (((long)Next(26) << 27) + Next(27)) / (double)(1L << 53);
        }
    }

    /// <summary>TianfuRoll 依赖的外部表与判定，抽出来以便脱离游戏对拍。</summary>
    public interface IRollPool
    {
        IReadOnlyList<PoolSpec> TalentSpecs();
        IReadOnlyList<PoolSpec> Bodies();
        IReadOnlyList<PoolSpec> Sijues();
        IReadOnlyList<PoolSpec> Entries();
        IReadOnlyList<PoolSpec> Malice();
        bool IsAvailable(string id);
        bool IsAptitudeTier(string id);
        int TalentCost(string id);
    }

    /// <summary>TianfuRoll.generate 的复刻：按预算 roll 一整套天赋、十绝体与体质。</summary>
    public static class TianfuRoll
    {
        public const int MaxRolls = 3;
        public const int MaxSteps = 64;
        public const double BodyChance = 0.7;
        public const int NegativeCap = 24;
        public const int WeightBase = 18;

        public static int WeightOf(int cost)
        {
            if (cost < 0) return 1;
            return Math.Max(1, WeightBase - cost);
        }

        public static int CostOf(string id, IRollPool pool)
        {
            var s = TianfuPool.ById(BuildPoolIndex(pool), id);
            if (s != null) return s.Cost;
            var t = pool.TalentCost(id);
            return t;
        }

        private static Dictionary<string, PoolSpec> _idxCache;
        private static IRollPool _idxOwner;

        private static Dictionary<string, PoolSpec> BuildPoolIndex(IRollPool pool)
        {
            if (!ReferenceEquals(_idxOwner, pool) || _idxCache == null)
            {
                // 顺序与 TianfuPool.BY_ID 的注册序一致：BODIES → ENTRIES → SIJUES → JIYUANS → malice。
                // 这里 TalentSpecs() 充当 Java 的 TianfuTalents.specs()（ENTRIES 之后追加那一批）。
                var all = new List<PoolSpec>();
                all.AddRange(pool.Bodies());
                all.AddRange(pool.TalentSpecs());
                all.AddRange(pool.Sijues());
                all.AddRange(pool.Entries());
                all.AddRange(pool.Malice());
                _idxCache = TianfuPool.BuildById(all, new List<PoolSpec>());
                _idxOwner = pool;
            }
            return _idxCache;
        }

        public static int NegativeGrant(IReadOnlyList<string> chosen, IRollPool pool)
        {
            int sum = 0;
            foreach (var id in chosen)
            {
                int c = CostOf(id, pool);
                if (c < 0) sum += -c;
            }
            return sum;
        }

        public static int NetCost(IReadOnlyList<string> chosen, IRollPool pool)
        {
            int sum = 0;
            foreach (var id in chosen) sum += CostOf(id, pool);
            return sum;
        }

        public static bool HasAnchor(IReadOnlyList<string> chosen, IRollPool pool)
        {
            var idx = BuildPoolIndex(pool);
            foreach (var id in chosen)
            {
                if (pool.IsAptitudeTier(id)) return true;
                var s = TianfuPool.ById(idx, id);
                if (s == null) continue;
                if (s.Kind == PoolKind.SIJUE || s.Kind == PoolKind.JIYUAN) return true;
            }
            return false;
        }

        public static List<PoolSpec> Affordable(IReadOnlyList<PoolSpec> list, int left, IRollPool pool)
        {
            var res = new List<PoolSpec>();
            foreach (var s in list)
            {
                if (!pool.IsAvailable(s.Id)) continue;
                if (s.Cost < 0 || s.Cost <= left) res.Add(s);
            }
            return res;
        }

        public static PoolSpec Pick(IReadOnlyList<PoolSpec> list, IRand rnd)
        {
            return list[rnd.NextInt(list.Count)];
        }

        public static PoolSpec Weighted(IReadOnlyList<PoolSpec> list, IRand rnd)
        {
            int sum = 0;
            foreach (var s in list) sum += WeightOf(s.Cost);
            int r = rnd.NextInt(sum);
            foreach (var s in list)
            {
                r -= WeightOf(s.Cost);
                if (r < 0) return s;
            }
            return list[list.Count - 1];
        }

        public static List<string> Generate(int budget, IRollPool pool, IRand rnd)
        {
            var output = new List<string>();
            int left = budget;
            bool bodyGiven = false;

            var talents = new List<PoolSpec>();
            foreach (var s in pool.TalentSpecs())
                if (!pool.IsAptitudeTier(s.Id)) talents.Add(s);

            var aff = Affordable(talents, left, pool);
            var sij = Affordable(pool.Sijues(), left, pool);
            bool hasSijue = sij.Count > 0;
            int total = (hasSijue ? 1 : 0) + aff.Count;

            string id = null;
            if (total > 0)
            {
                int r = rnd.NextInt(total);
                if (hasSijue && r == 0)
                {
                    id = Pick(sij, rnd).Id;
                    bodyGiven = true;
                }
                else
                {
                    int idx = hasSijue ? r - 1 : r;
                    id = aff[idx].Id;
                }
            }

            if (id != null)
            {
                output.Add(id);
                left -= CostOf(id, pool);
            }

            if (!bodyGiven && left >= 3 && rnd.NextDouble() < BodyChance)
            {
                var bods = Affordable(pool.Bodies(), left, pool);
                if (bods.Count > 0)
                {
                    var b = Pick(bods, rnd);
                    output.Add(b.Id);
                    left -= b.Cost;
                }
            }

            var stage2 = new List<PoolSpec>(pool.Entries());
            stage2.AddRange(pool.Malice());

            for (int i = 0; i < MaxSteps; i++)
            {
                var cand = new List<PoolSpec>();
                foreach (var s in stage2)
                {
                    if (!pool.IsAvailable(s.Id)) continue;
                    if (output.Contains(s.Id)) continue;
                    if (s.Cost < 0)
                    {
                        if (NegativeGrant(output, pool) + (-s.Cost) <= NegativeCap) cand.Add(s);
                    }
                    else
                    {
                        if (s.Cost <= left) cand.Add(s);
                    }
                }
                if (cand.Count == 0) break;
                var chosen = Weighted(cand, rnd);
                output.Add(chosen.Id);
                left -= chosen.Cost;
            }

            return output;
        }
    }
}
