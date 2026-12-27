#nullable disable
// 食道/星道 基础设施（源自 R421 机制逆向；R429 独立库，R431 并入主工程）
// 本文件不依赖 Godot/sts2，可单独编译与自测。
using System;
using System.Collections.Generic;

namespace GuShiXing
{
    /// <summary>十二种星子（内部代号沿用逆向字段，显示名在本地化层换成我们自己的词）。</summary>
    public enum SealKind
    {
        Comet = 0,
        Meteor = 1,
        Aurora = 2,
        Dawn = 3,
        Prism = 4,
        Gemini = 5,
        Eclipse = 6,
        Lily = 7,
        Mirror = 8,
        Home = 9,
        Nova = 10,
        Wish = 11
    }

    /// <summary>19 个可显示字段的固定键名（与 SealText.Fields 对齐）。</summary>
    public static class SealFields
    {
        public const string Damage = "Damage";
        public const string Hits = "Hits";
        public const string Block = "Block";
        public const string HitBlock = "HitBlock";
        public const string Draw = "Draw";
        public const string Energy = "Energy";
        public const string Vulnerable = "Vulnerable";
        public const string SoloHits = "SoloHits";
        public const string ExtraHits = "ExtraHits";
        public const string ExtraDraw = "ExtraDraw";
        public const string FallbackDamage = "FallbackDamage";
        public const string KillBlock = "KillBlock";
        public const string RetainBlock = "RetainBlock";
        public const string CopyPercent = "CopyPercent";
        public const string DamagePerReturn = "DamagePerReturn";
        public const string Discount = "Discount";
        public const string Multiplier = "Multiplier";
        public const string Explosion = "Explosion";
        public const string KeepPercent = "KeepPercent";

        /// <summary>显示顺序（空值字段不显示）。</summary>
        public static readonly string[] All =
        {
            Damage, Hits, Block, HitBlock, Draw, Energy, Vulnerable, SoloHits, ExtraHits, ExtraDraw,
            FallbackDamage, KillBlock, RetainBlock, CopyPercent, DamagePerReturn, Discount,
            Multiplier, Explosion, KeepPercent
        };
    }

    /// <summary>一枚星子：种类 + 可显示数值字典（空值不出现在字典里）。</summary>
    public sealed class Seal
    {
        public SealKind Kind;
        public readonly Dictionary<string, int> Values = new Dictionary<string, int>(StringComparer.Ordinal);

        public Seal() { }
        public Seal(SealKind kind) { Kind = kind; }

        public int V(string key) => Values.TryGetValue(key, out int v) ? v : 0;

        public void Set(string key, int value)
        {
            if (value == 0) Values.Remove(key);
            else Values[key] = value;
        }

        public void AddTo(string key, int delta) => Set(key, V(key) + delta);

        public bool Has(string key) => Values.ContainsKey(key);

        /// <summary>按百分比放大内部数值（向上取整，与 Maths.Safe 一致）。</summary>
        public void Scale(int percent)
        {
            if (percent == 0) return;
            var keys = new List<string>(Values.Keys);
            foreach (var k in keys)
            {
                int v = Values[k];
                if (v == 0) continue;
                long num = (long)v * (100 + percent);
                Values[k] = (int)((num >= 0 ? num + 99 : num) / 100);
            }
        }

        /// <summary>遗物「回声」用的半值复制（向上取整，至少 1 点才保留）。</summary>
        public Seal HalfCopy()
        {
            var c = new Seal(Kind);
            foreach (var kv in Values)
            {
                int half = (kv.Value + 1) / 2;
                if (half != 0) c.Values[kv.Key] = half;
            }
            return c;
        }

        public Seal Clone()
        {
            var c = new Seal(Kind);
            foreach (var kv in Values) c.Values[kv.Key] = kv.Value;
            return c;
        }

        public override string ToString()
        {
            var parts = new List<string>();
            foreach (var k in SealFields.All)
                if (Values.ContainsKey(k)) parts.Add(k + "=" + Values[k]);
            return Kind + "{" + string.Join(",", parts) + "}";
        }
    }

    /// <summary>
    /// 十二种星子的固定数值表（逐条取自逆向的 Seal.Create）。
    /// 数值刻意小：1 枚星子 ≈ 1~2 伤 / 1 段，强度靠「星值+% / 扩阵 / 重演 / 复制」放大。
    /// </summary>
    public static class SealTable
    {
        public static Seal Create(SealKind kind)
        {
            var s = new Seal(kind);
            switch (kind)
            {
                case SealKind.Comet:
                    s.Set(SealFields.Damage, 2);
                    s.Set(SealFields.Hits, 1);
                    break;
                case SealKind.Meteor:
                    s.Set(SealFields.Hits, 2);
                    s.Set(SealFields.Vulnerable, 1);
                    break;
                case SealKind.Aurora:
                    s.Set(SealFields.Damage, 1);
                    s.Set(SealFields.Block, 10);
                    s.Set(SealFields.HitBlock, 2);
                    break;
                case SealKind.Dawn:
                    s.Set(SealFields.Energy, 1);
                    s.Set(SealFields.Draw, 2);
                    break;
                case SealKind.Prism:
                    s.Set(SealFields.Damage, 2);
                    s.Set(SealFields.SoloHits, 1);
                    break;
                case SealKind.Gemini:
                    s.Set(SealFields.ExtraHits, 1);
                    s.Set(SealFields.ExtraDraw, 1);
                    break;
                case SealKind.Eclipse:
                    s.Set(SealFields.FallbackDamage, 3);
                    break;
                case SealKind.Lily:
                    s.Set(SealFields.Block, 16);
                    s.Set(SealFields.KillBlock, 8);
                    s.Set(SealFields.RetainBlock, 1);
                    break;
                case SealKind.Mirror:
                    s.Set(SealFields.CopyPercent, 30);
                    break;
                case SealKind.Home:
                    s.Set(SealFields.DamagePerReturn, 1);
                    s.Set(SealFields.Discount, 1);
                    break;
                case SealKind.Nova:
                    s.Set(SealFields.Multiplier, 2);
                    s.Set(SealFields.Explosion, 1);
                    break;
                case SealKind.Wish:
                    s.Set(SealFields.KeepPercent, 30);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知星子");
            }
            return s;
        }

        public static readonly SealKind[] AllKinds = (SealKind[])Enum.GetValues(typeof(SealKind));
    }
}
