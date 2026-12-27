#nullable disable
// 食道/星道 基础设施（源自 R421 机制逆向；R429 独立库，R431 并入主工程）
// 本文件不依赖 Godot/sts2，可单独编译与自测。
using System;
using System.Collections.Generic;

namespace GuShiXing
{
    /// <summary>
    /// 一份「待用增幅」。对应露露卡 FoodBoost(Amount/Uses/Remaining/Spend)。
    /// 语义：Amount 是份量，Uses 是可用次数，可花总额 = Amount*Uses。
    /// </summary>
    public sealed class FoodBoost
    {
        public int Amount;
        public int Uses;

        public FoodBoost() { }
        public FoodBoost(int amount, int uses = 1) { Amount = amount; Uses = uses; }

        public int Remaining => Math.Max(0, Amount) * Math.Max(0, Uses);

        /// <summary>扣除 points，返回实际扣掉的点数（不足则扣到 0 为止）。</summary>
        public int Spend(int points)
        {
            int rem = Remaining;
            int take = Math.Min(rem, Math.Max(0, points));
            if (take <= 0) return 0;
            int left = rem - take;
            Amount = left;
            Uses = left > 0 ? 1 : 0;
            return take;
        }

        public FoodBoost Clone() => new FoodBoost(Amount, Uses);
    }

    /// <summary>待用增幅池（战斗级）。顺序扣费，逐份 Spend。</summary>
    public sealed class BoostPool
    {
        private readonly List<FoodBoost> _entries = new List<FoodBoost>();

        public IReadOnlyList<FoodBoost> Entries => _entries;
        public int Count => _entries.Count;

        public int Remaining
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < _entries.Count; i++) sum += _entries[i].Remaining;
                return sum;
            }
        }

        public void Add(int amount, int uses = 1)
        {
            if (amount <= 0) return;
            _entries.Add(new FoodBoost(amount, uses));
        }

        public void AddBoost(FoodBoost b)
        {
            if (b == null || b.Remaining <= 0) return;
            _entries.Add(b);
        }

        /// <summary>按顺序扣费，返回实际扣除总量。</summary>
        public int Spend(int points)
        {
            int need = Math.Max(0, points);
            int did = 0;
            for (int i = 0; i < _entries.Count && need > 0; i++)
            {
                int got = _entries[i].Spend(need);
                need -= got;
                did += got;
            }
            // 清零项移出，避免池无限膨胀
            for (int i = _entries.Count - 1; i >= 0; i--)
                if (_entries[i].Remaining <= 0) _entries.RemoveAt(i);
            return did;
        }

        public void Clear() => _entries.Clear();

        public BoostPool Clone()
        {
            var p = new BoostPool();
            for (int i = 0; i < _entries.Count; i++) p._entries.Add(_entries[i].Clone());
            return p;
        }
    }

    /// <summary>
    /// 一次出牌的增幅上下文。核心即露露卡 PlayModifier.Apply 的六步：
    ///  1 数值 v 先加 Flat（本场累积强化）
    ///  2 可用总额 b = 待用 + 附着
    ///  3 门槛：spent + b &lt; 5 → 一点不加（余量保留）
    ///  4 加值 = min(v, spent + b) → 最多翻倍
    ///  5 本牌扣费 = max(5, 本牌最大实际增量)，同一次出牌里多项共享（第二项起不再重复扣）
    ///  6 结果 = (v + 加值) * (100+Percent)/100
    /// 三条铁律：每张至少「扣」5；不足 5 点「一点不加」；扣的是最大增量不是总和。
    /// </summary>
    public sealed class PlayBoostContext
    {
        public const int MinPoints = 5;

        public BoostPool Pool = new BoostPool();
        public BoostPool Attached = new BoostPool();
        /// <summary>本场累积强化（对应 PermanentFlat）。</summary>
        public int Flat;
        /// <summary>百分比加成，只给自动打出类使用（0=不加成）。</summary>
        public int Percent;
        /// <summary>是否真的扣费；逐个数值只做展示时可设 false。</summary>
        public bool AllowSpend = true;

        private int _spent;
        public int Spent => _spent;

        public int Available
        {
            get { return Pool.Remaining + Attached.Remaining; }
        }

        public void Reset()
        {
            _spent = 0;
        }

        /// <summary>对单个数值应用增幅（六步算法本体）。</summary>
        public int Apply(int value)
        {
            int v = Math.Max(0, value) + Flat;
            if (v <= 0) return v;

            int b = Available;
            if (_spent + b < MinPoints) return v;          // 不足 5 点不触发

            int add = Math.Min(v, _spent + b);            // 最多翻倍
            if (!AllowSpend) return v + add;

            int charge = Math.Max(MinPoints, add);         // 每张至少扣 5
            int toSpend = charge - _spent;                 // 同一次出牌共享
            if (toSpend > 0)
            {
                int need = toSpend;
                int got = Pool.Spend(need);
                need -= got;
                if (need > 0) Attached.Spend(need);
            }
            _spent = Math.Max(_spent, charge);

            int result = v + add;
            return Percent > 0 ? result * (100 + Percent) / 100 : result;
        }
    }

    /// <summary>增幅数值工具：供给量、可增幅白名单。</summary>
    public static class BoostMath
    {
        // 含这些子串的键不吃增幅（照露露卡 Runtime.EligibleNumber 的排除表）
        private static readonly string[] Excluded =
        {
            "threshold", "maxslots", "cost", "price", "turn", "look", "slots", "limit", "nutrition"
        };

        public static bool IsEligible(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string k = key.ToLowerInvariant();
            for (int i = 0; i < Excluded.Length; i++)
                if (k.Contains(Excluded[i])) return false;
            return true;
        }

        /// <summary>
        /// 吃一张牌给多少点：
        ///   产物牌（有 Nutrition）→ 直接取牌面滋味；
        ///   普通牌 → 取其可增幅数值最大值，减半并向上取整（至少 1）。
        /// </summary>
        public static int SupplyOf(int? nutrition, IReadOnlyDictionary<string, int> numbers)
        {
            if (nutrition.HasValue) return Math.Max(1, nutrition.Value);

            int max = 0;
            if (numbers != null)
            {
                foreach (var kv in numbers)
                {
                    if (!IsEligible(kv.Key)) continue;
                    if (kv.Value > max) max = kv.Value;
                }
            }
            max = Math.Max(max, 1);
            return (max + 1) / 2;   // ceil(N/2)
        }
    }
}
