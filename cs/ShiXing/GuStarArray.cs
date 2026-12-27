#nullable disable
// 食道/星道 基础设施（源自 R421 机制逆向；R429 独立库，R431 并入主工程）
// 本文件不依赖 Godot/sts2，可单独编译与自测。
using System;
using System.Collections.Generic;

namespace GuShiXing
{
    /// <summary>
    /// 星阵本体（对应 BattleState 的阵区字段）：
    ///   默认 3 处星位，ExtraSlots 由「星域骤起」类牌临时加；
    ///   满阵自动发动：TakeArray() 取走前 Slots 枚并清空 ExtraSlots，写 LastArray，Arrays++。
    /// </summary>
    public sealed class StarArray
    {
        public const int DefaultSlots = 3;

        /// <summary>
        /// 点亮一枚星时的演出钩子（R624）：HUD 订阅它播「点燃」动画。
        /// 参数 = (点亮的那枚, 本次凑满了几阵)。本层仍是纯数据，不引用 Godot。
        /// </summary>
        public static event Action<Seal, int> SealLit;
        /// <summary>阵被清空（换战斗/重置）时通知 HUD 收摊。</summary>
        public static event Action Cleared;

        public int ExtraSlots;
        public readonly List<Seal> Array = new List<Seal>();
        public readonly List<Seal> LastArray = new List<Seal>();
        /// <summary>已满但尚未结算的阵（一张牌可一次凑多阵）。</summary>
        public readonly List<List<Seal>> Pending = new List<List<Seal>>();

        /// <summary>已完成阵数（「被发现了！」按这个累计 +%）。</summary>
        public int Arrays;
        /// <summary>全局印值 +% 。</summary>
        public int SealPercent;
        /// <summary>只加下一枚的 +% 。</summary>
        public int NextSealPercent;

        public int Slots => DefaultSlots + Math.Max(0, ExtraSlots);
        public bool Ready => Array.Count >= Slots;

        /// <summary>
        /// 点亮一枚印：缩放到当前百分比 → 入阵 → 满阵入待结算队列。
        /// 返回本次凑满了几个阵（0 表示还没满）。
        /// </summary>
        public int Add(Seal seal)
        {
            if (seal == null) throw new ArgumentNullException(nameof(seal));
            seal.Scale(SealPercent + NextSealPercent);
            NextSealPercent = 0;
            Array.Add(seal);

            int completed = 0;
            while (Ready)
            {
                Pending.Add(TakeArray());
                completed++;
            }
            try { SealLit?.Invoke(seal, completed); } catch { /* 演出失败绝不影响结算 */ }
            return completed;
        }

        /// <summary>取走前 Slots 枚（克隆），清空 ExtraSlots，写 LastArray。</summary>
        public List<Seal> TakeArray()
        {
            var taken = new List<Seal>();
            int n = Math.Min(Array.Count, Slots);
            for (int i = 0; i < n; i++) taken.Add(Array[i].Clone());
            Array.RemoveRange(0, n);
            ExtraSlots = 0;
            LastArray.Clear();
            LastArray.AddRange(taken);
            Arrays++;
            return taken;
        }

        public void AddSlots(int n) => ExtraSlots += Math.Max(0, n);

        /// <summary>把现有繁星立刻结算一次（星陨蛊）：不管满没满，取前 Slots 枚入待结算队列。</summary>
        public int Flush()
        {
            if (Array.Count == 0) return 0;
            Pending.Add(TakeArray());
            return 1;
        }
        public void EnhanceNext(int percent) => NextSealPercent += percent;

        public void Clear()
        {
            Array.Clear();
            Pending.Clear();
            ExtraSlots = 0;
            NextSealPercent = 0;
            try { Cleared?.Invoke(); } catch { }
        }
    }

    /// <summary>结算目标侧（黑洞要吃格挡、红超巨星打全体、击杀统计）。</summary>
    public interface IArrayTarget
    {
        /// <summary>场上是否只剩一个敌人。</summary>
        bool SingleEnemy { get; }

        /// <summary>取当前目标的格挡（黑洞用）。</summary>
        int TargetBlock { get; }

        /// <summary>把目标格挡打掉（黑洞用）。</summary>
        void LoseTargetBlock(int amount);

        /// <summary>是否装备了「星红超巨星」类遗物（红超巨星 +2 段 +8 挡）。</summary>
        bool HasPrismRelic { get; }
    }

    /// <summary>一个阵的结算结果。</summary>
    public sealed class ArrayResult
    {
        public int Damage;
        public int Hits = 1;
        public int Block;
        public int HitBlock;
        public int Vulnerable;
        public int Energy;
        public int Draw;
        public bool AllEnemies;
        public int Explosion;
        public int EclipseDamage;
        public int KillBlock;
        public bool RetainBlock;
        /// <summary>被「黑矮星」保留下来的星子（写回下一阵）。</summary>
        public readonly List<Seal> Kept = new List<Seal>();
        /// <summary>逐印结算的记录，便于演出与日志。</summary>
        public readonly List<string> Trace = new List<string>();

        public int TotalDamage => Damage * Math.Max(0, Hits);
    }

    /// <summary>
    /// 阵结算聚合（对应 ResolveArray 的主链）：
    ///   damage = BaseDamage + ΣV(Damage)
    ///   hits   = 1 + ΣV(Hits) + (单敌 ? ΣV(SoloHits) : 0) + ΣV(ExtraHits)
    ///   block / hitBlock / vulnerable 累加
    ///   Energy / Draw 立即生效
    ///   Eclipse 吃目标格挡转伤（无格挡用 FallbackDamage）
    ///   Nova 连乘伤害；Prism 全体 + 遗物 +2 段 +8 挡；Mirror 复制阵内另一枚（按 CopyPercent）
    ///   Wish 按 KeepPercent 保留
    /// </summary>
    public static class ArcanaResolver
    {
        public static ArrayResult Resolve(IReadOnlyList<Seal> seals, int baseDamage, IArrayTarget target)
        {
            var r = new ArrayResult { Damage = Math.Max(0, baseDamage) };
            if (seals == null || seals.Count == 0) return r;

            bool single = target != null && target.SingleEnemy;
            int eclipseDamage = 0;
            int mirrorPercentBest = 0;
            Seal mirrorSource = null;

            for (int i = 0; i < seals.Count; i++)
            {
                Seal s = seals[i];
                switch (s.Kind)
                {
                    case SealKind.Eclipse:
                    {
                        int block = target != null ? Math.Max(0, target.TargetBlock) : 0;
                        if (block > 0)
                        {
                            target.LoseTargetBlock(block);
                            eclipseDamage += block;
                            r.Trace.Add("Eclipse 吃格挡 " + block);
                        }
                        else
                        {
                            int fb = s.V(SealFields.FallbackDamage);
                            eclipseDamage += fb;
                            r.Trace.Add("Eclipse 无格挡→" + fb);
                        }
                        // 黑洞本身也让"单段伤害"多打一段，走 damage 累加
                        r.Damage += s.V(SealFields.Damage);
                        r.Hits += s.V(SealFields.Hits);
                        break;
                    }
                    case SealKind.Prism:
                        r.AllEnemies = true;
                        r.Damage += s.V(SealFields.Damage);
                        if (single) r.Hits += s.V(SealFields.SoloHits);
                        if (target != null && target.HasPrismRelic)
                        {
                            r.Hits += 2;
                            r.Block += 8;
                            r.Trace.Add("Prism 遗物 +2段 +8挡");
                        }
                        break;
                    case SealKind.Nova:
                    {
                        r.Damage += s.V(SealFields.Damage);
                        r.Hits += s.V(SealFields.Hits);
                        int mult = Math.Max(1, s.V(SealFields.Multiplier));
                        r.Damage *= mult;
                        r.Explosion += s.V(SealFields.Explosion);
                        r.Trace.Add("Nova ×" + mult);
                        break;
                    }
                    case SealKind.Mirror:
                    {
                        int pct = s.V(SealFields.CopyPercent);
                        if (pct > mirrorPercentBest)
                        {
                            mirrorPercentBest = pct;
                            for (int j = 0; j < seals.Count; j++)
                            {
                                if (seals[j].Kind != SealKind.Mirror && seals[j].Kind != SealKind.Wish)
                                {
                                    mirrorSource = seals[j];
                                    break;
                                }
                            }
                        }
                        r.Trace.Add("Mirror 候选 " + pct + "%");
                        break;
                    }
                    case SealKind.Wish:
                        r.Kept.Add(s.Clone());
                        r.Trace.Add("Wish 保留");
                        break;
                    case SealKind.Gemini:
                        r.Damage += s.V(SealFields.Damage);
                        r.Hits += s.V(SealFields.Hits);
                        break;
                    default:
                        r.Damage += s.V(SealFields.Damage);
                        r.Hits += s.V(SealFields.Hits);
                        break;
                }

                // 通用累加（所有种类的公共字段都吃一次，避免特判漏字段）
                if (s.Kind != SealKind.Prism) { /* 已在分支内处理 */ }
                r.Block += s.V(SealFields.Block);
                r.HitBlock += s.V(SealFields.HitBlock);
                r.Vulnerable += s.V(SealFields.Vulnerable);
                r.Energy += s.V(SealFields.Energy);
                r.Draw += s.V(SealFields.Draw);
                r.KillBlock += s.V(SealFields.KillBlock);
                if (s.V(SealFields.RetainBlock) > 0) r.RetainBlock = true;
            }

            // 中子星：按其 CopyPercent 复制阵内另一枚的数值
            if (mirrorSource != null && mirrorPercentBest > 0)
            {
                int pct = mirrorPercentBest;
                r.Damage += Scale(mirrorSource.V(SealFields.Damage), pct);
                r.Hits += Scale(mirrorSource.V(SealFields.Hits), pct);
                r.Block += Scale(mirrorSource.V(SealFields.Block), pct);
                r.HitBlock += Scale(mirrorSource.V(SealFields.HitBlock), pct);
                r.Vulnerable += Scale(mirrorSource.V(SealFields.Vulnerable), pct);
                r.Draw += Scale(mirrorSource.V(SealFields.Draw), pct);
                r.Energy += Scale(mirrorSource.V(SealFields.Energy), pct);
                r.Trace.Add("Mirror 复制 " + mirrorSource.Kind + " " + pct + "%");
            }

            // 黑洞转伤：并入伤害，且至少保底 1 段
            if (eclipseDamage > 0)
            {
                r.Damage += eclipseDamage;
                r.EclipseDamage = eclipseDamage;
            }

            return r;
        }

        private static int Scale(int value, int percent)
        {
            if (value == 0 || percent == 0) return 0;
            long num = (long)value * percent;
            return (int)((num >= 0 ? num + 99 : num) / 100);
        }
    }
}
