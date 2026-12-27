using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// ============================================================================
// TianfuTalents 复刻层（V3.21）
// 覆盖：Op 枚举 41 / Fx·Talent·TalentFieldCap 记录 / 聚合器 / 字段写入原语 /
//       applyOnce 六分支 / 封顶链 / 资质快照 / 道痕体系 / 原生可用性
// 语义来源：TianfuTalents.class 51.4KB / 90 方法 / clinit 4586 B
// 对拍：vectors_talents.json（由 talents_ref.py 按同语义生成期望值）
// ============================================================================

namespace Baishishu.Tianfu
{
    /// <summary>TianfuTalents$Op —— 41 项，ordinal 必须逐位对齐 Java 定义顺序。</summary>
    public enum TalentOp
    {
        HEALTH_MULT = 0, ATTACK_MULT = 1, SPEED_MULT = 2, ATTACK_SPEED_MULT = 3,
        JUMP_FLAT = 4, KNOCKBACK_FLAT = 5, FALL_FLAT = 6, MOB_EFFECT = 7,
        FIELD_MULT = 8, FIELD_ADD = 9, DAOHEN = 10, DAOHEN_ALL = 11, DAOHEN_MAIN = 12,
        REGEN_HP_5S = 13, REGEN_ZY = 14, REGEN_NT = 15, XIULIAN = 16, BREAKTHROUGH = 17,
        LIANGU = 18, GU_CD = 19, SHAZHAO_CD = 20, CRIT_CHANCE = 21, CRIT_DAMAGE = 22,
        DODGE = 23, LEECH = 24, REDUCTION = 25, REFLECT = 26, OUT_FULL = 27, OUT_LOW = 28,
        ON_HIT_EFFECT = 29, ADAPTIVE = 30, COUNTER = 31, UNDYING = 32, AURA = 33,
        REDUCTION_PHYS = 34, REDUCTION_MAGIC = 35, FALL_REDUCE = 36,
        APTITUDE_SET = 37, V2_APTITUDE_LOCK = 38, V2_LUCK_ZERO = 39, V2_LIFESPAN_SCAR = 40
    }

    public sealed class TalentFx
    {
        public TalentOp Op { get; }
        public string Arg { get; }
        public double A { get; }
        public double B { get; }
        public TalentFx(TalentOp op, string arg, double a, double b)
        { Op = op; Arg = arg; A = a; B = b; }
    }

    public sealed class TalentDef
    {
        public string Id { get; }
        public string Name { get; }
        public string Quality { get; }
        public int Cost { get; }
        public string Desc { get; }
        public IReadOnlyList<TalentFx> Fx { get; }
        public TalentDef(string id, string name, string quality, int cost, string desc,
                         IReadOnlyList<TalentFx> fx)
        { Id = id; Name = name; Quality = quality; Cost = cost; Desc = desc; Fx = fx; }
    }

    public sealed class TalentFieldCap
    {
        public double Mult { get; }
        public double Add { get; }
        public TalentFieldCap(double mult, double add) { Mult = mult; Add = add; }
    }

    public readonly struct TalentAttrs
    {
        public readonly double HealthMult, AttackMult, SpeedMult, AttackSpeedMult,
                             JumpFlat, KnockbackFlat, FallFlat;
        public TalentAttrs(double h, double a, double s, double asp, double j, double k, double f)
        { HealthMult = h; AttackMult = a; SpeedMult = s; AttackSpeedMult = asp;
          JumpFlat = j; KnockbackFlat = k; FallFlat = f; }
    }

    /// <summary>玩家字段读写视图：键名→double。TryAdd 的失败语义由写入层返回 bool 表达。</summary>
    public interface IFieldStore
    {
        bool Has(string key);
        double Get(string key);
        void Set(string key, double v);
    }

    public sealed class DictFieldStore : IFieldStore
    {
        private readonly Dictionary<string, double> _m = new(StringComparer.Ordinal);
        public DictFieldStore() { }
        public DictFieldStore(IEnumerable<KeyValuePair<string, double>> init)
        { foreach (var kv in init) _m[kv.Key] = kv.Value; }
        public bool Has(string key) => _m.ContainsKey(key);
        public double Get(string key) => _m.TryGetValue(key, out var v) ? v : double.NaN;
        public void Set(string key, double v) => _m[key] = v;
        public IDictionary<string, double> Raw => _m;
    }

    public static class TianfuTalents
    {
        public const double HealthCap = 4.0;
        public const double RegenZyCap = 3.0;
        public const string AmpKey = "amp:";
        public const string OriginPrefix = "origin:";
        public const string MainDaohenPrefix = "maindao:";
        public const string DaohenPrefix = "daohen_";
        public const string DahenPrefix = "dahen_";
        public const string DaohenTotalKey = "daohen_zong";
        public const string AptitudeField = "kongqiao";
        public const string AptPrevKey = "v2_apt_prev";

        public static readonly IReadOnlyDictionary<string, TalentFieldCap> FieldCaps =
            new Dictionary<string, TalentFieldCap>(StringComparer.Ordinal)
            {
                ["qiyun_shangxian"] = new TalentFieldCap(3.0, 0.0),
                ["zuida_hunpo"] = new TalentFieldCap(3.0, 0.0),
                ["hunpochengzaijixian"] = new TalentFieldCap(3.0, 0.0),
                ["shouyuan"] = new TalentFieldCap(0.0, 300.0),
            };

        // ---------------- 聚合器 ----------------

        /// <summary>owned：按传入 Set 的迭代序，逐个 BY_ID 查表，未知 id 跳过。</summary>
        public static List<TalentDef> Owned(IEnumerable<string> set,
                                            IReadOnlyDictionary<string, TalentDef> byId)
        {
            var outp = new List<TalentDef>();
            foreach (var id in set)
            {
                byId.TryGetValue(id, out var t);
                if (t != null) outp.Add(t);
            }
            return outp;
        }

        /// <summary>sum：只累加 A()，忽略 B()；未知 id 静默跳过；顺序 = Set 迭代序。</summary>
        public static double Sum(IEnumerable<string> set, TalentOp op,
                                 IReadOnlyDictionary<string, TalentDef> byId)
        {
            double acc = 0.0;
            foreach (var id in set)
            {
                if (!byId.TryGetValue(id, out var t) || t == null) continue;
                foreach (var fx in t.Fx)
                {
                    if (fx.Op != op) continue;
                    acc += fx.A;
                }
            }
            return acc;
        }

        /// <summary>first：绝对值最大（严格 >，相等保留先出现）；flag==0 取 A()，否则取 B()；空集 0.0。</summary>
        public static double FirstMaxAbs(IEnumerable<string> set, TalentOp op, int flag,
                                         IReadOnlyDictionary<string, TalentDef> byId)
        {
            double best = 0.0;
            bool has = false;
            foreach (var t in Owned(set, byId))
            {
                foreach (var fx in t.Fx)
                {
                    if (fx.Op != op) continue;
                    double v = flag == 0 ? fx.A : fx.B;
                    if (!has || Math.Abs(v) > Math.Abs(best))
                    {
                        best = v;
                        has = true;
                    }
                }
            }
            return has ? best : 0.0;
        }

        /// <summary>真·首个匹配（undying / aura）：返回 [A,B]，无匹配 null。</summary>
        public static double[] FirstMatchPair(IEnumerable<string> set, TalentOp op,
                                              IReadOnlyDictionary<string, TalentDef> byId)
        {
            foreach (var t in Owned(set, byId))
            {
                foreach (var fx in t.Fx)
                {
                    if (fx.Op != op) continue;
                    return new[] { fx.A, fx.B };
                }
            }
            return null;
        }

        /// <summary>onHitEffects：收集全部 ON_HIT_EFFECT，顺序 = owned 顺序。</summary>
        public static List<TalentFx> OnHitEffects(IEnumerable<string> set,
                                                  IReadOnlyDictionary<string, TalentDef> byId)
        {
            var outp = new List<TalentFx>();
            foreach (var t in Owned(set, byId))
                foreach (var fx in t.Fx)
                    if (fx.Op == TalentOp.ON_HIT_EFFECT) outp.Add(fx);
            return outp;
        }

        /// <summary>bestReflect：A*B 最大者；判空只看 p&gt;0；乘积相等用 &gt; 保留先出现。</summary>
        public static double[] BestReflect(IEnumerable<string> set,
                                           IReadOnlyDictionary<string, TalentDef> byId)
        {
            double p = 0.0, m = 0.0;
            foreach (var t in Owned(set, byId))
            {
                foreach (var fx in t.Fx)
                {
                    if (fx.Op != TalentOp.REFLECT) continue;
                    if (fx.A * fx.B > p * m) { p = fx.A; m = fx.B; }
                }
            }
            return p > 0.0 ? new[] { p, m } : null;
        }

        /// <summary>regenZy：唯一带夹紧的取值器 min(3.0, sum)。</summary>
        public static double RegenZy(IEnumerable<string> set, IReadOnlyDictionary<string, TalentDef> byId)
            => Math.Min(RegenZyCap, Sum(set, TalentOp.REGEN_ZY, byId));

        // 13 个无夹紧的 sum 取值器（与 Java 逐一同义）
        public static double RegenNt(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.REGEN_NT, b);
        public static double RegenHp5s(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.REGEN_HP_5S, b);
        public static double Xiulian(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.XIULIAN, b);
        public static double Breakthrough(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.BREAKTHROUGH, b);
        public static double Liangu(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.LIANGU, b);
        public static double GuCd(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.GU_CD, b);
        public static double ShazhaoCd(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.SHAZHAO_CD, b);
        public static double CritChance(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.CRIT_CHANCE, b);
        public static double CritDamage(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.CRIT_DAMAGE, b);
        public static double Dodge(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.DODGE, b);
        public static double Leech(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.LEECH, b);
        public static double Reduction(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.REDUCTION, b);
        public static double PhysicalReduction(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.REDUCTION_PHYS, b);
        public static double MagicReduction(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.REDUCTION_MAGIC, b);
        public static double FallReduce(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.FALL_REDUCE, b);
        public static double OutFull(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.OUT_FULL, b);
        public static double OutLow(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => Sum(s, TalentOp.OUT_LOW, b);

        public static double AdaptivePer(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => FirstMaxAbs(s, TalentOp.ADAPTIVE, 0, b);
        public static int AdaptiveCap(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => JavaRound(FirstMaxAbs(s, TalentOp.ADAPTIVE, 1, b));
        public static double CounterBonus(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => FirstMaxAbs(s, TalentOp.COUNTER, 0, b);
        public static int CounterTicks(IEnumerable<string> s, IReadOnlyDictionary<string, TalentDef> b)
            => JavaRound(FirstMaxAbs(s, TalentOp.COUNTER, 1, b));

        /// <summary>attrs：0–3 乘 (1+a)（基 1.0），4–6 加 a（基 0.0）。</summary>
        public static TalentAttrs Attrs(IEnumerable<string> set, IReadOnlyDictionary<string, TalentDef> byId)
        {
            double a0 = 1, a1 = 1, a2 = 1, a3 = 1, a4 = 0, a5 = 0, a6 = 0;
            foreach (var t in Owned(set, byId))
            {
                foreach (var fx in t.Fx)
                {
                    switch ((int)fx.Op)
                    {
                        case 0: a0 *= (1.0 + fx.A); break;
                        case 1: a1 *= (1.0 + fx.A); break;
                        case 2: a2 *= (1.0 + fx.A); break;
                        case 3: a3 *= (1.0 + fx.A); break;
                        case 4: a4 += fx.A; break;
                        case 5: a5 += fx.A; break;
                        case 6: a6 += fx.A; break;
                        default: break;
                    }
                }
            }
            return new TalentAttrs(a0, a1, a2, a3, a4, a5, a6);
        }

        // ---------------- 字段写入原语 ----------------

        /// <summary>Java Math.round = floor(x + 0.5)，返回 long→int 截断。</summary>
        public static int JavaRound(double x) => (int)Math.Floor(x + 0.5);

        /// <summary>tryAdd：v==0→false；qiyun_shangxian 负值夹 0；字段缺失→false。</summary>
        public static bool TryAdd(IFieldStore pv, string name, double v)
        {
            if (v == 0.0) return false;
            if (!pv.Has(name)) return false;
            double nv = pv.Get(name) + v;
            if (string.Equals(name, "qiyun_shangxian", StringComparison.Ordinal) && nv < 0.0)
                nv = 0.0;
            pv.Set(name, nv);
            return true;
        }

        /// <summary>add：v==0 静默返回；tryAdd 失败抛 IllegalStateException。</summary>
        public static void Add(IFieldStore pv, string name, double v)
        {
            if (v == 0.0) return;
            if (!TryAdd(pv, name, v))
                throw new InvalidOperationException("本体字段无法写入: " + name);
        }

        /// <summary>multiply：k==1 静默；字段缺失抛异常（与 tryAdd 的 false 不同）。</summary>
        public static void Multiply(IFieldStore pv, string name, double k)
        {
            if (k == 1.0) return;
            if (!pv.Has(name))
                throw new InvalidOperationException("本体字段无法修改: " + name);
            pv.Set(name, pv.Get(name) * k);
        }

        /// <summary>divide：三重保护（k==1 / k 非有限或近零 / 旧值近零），异常静默吞。</summary>
        public static void Divide(IFieldStore pv, string name, double k)
        {
            if (k == 1.0) return;
            if (!double.IsFinite(k) || Math.Abs(k) < 1e-6) return;
            if (!pv.Has(name)) return;
            double cur = pv.Get(name);
            if (Math.Abs(cur) < 1e-6) return;
            pv.Set(name, cur / k);
        }

        /// <summary>subtract：tryAdd(-v)，返回值丢弃 → 永不抛。</summary>
        public static void Subtract(IFieldStore pv, string name, double v)
            => TryAdd(pv, name, -v);

        /// <summary>addPaired：主字段 += v；若字段含 '_' 且 'daohen_'+sub 存在，再 += v/10。</summary>
        public static void AddPaired(IFieldStore pv, string name, double v)
        {
            Add(pv, name, v);
            int i = name.IndexOf('_');
            if (i < 0) return;
            string sub = name.Substring(i + 1);
            double d = v / 10.0;
            if (TryAdd(pv, DaohenPrefix + sub, d)) return;
            TryAdd(pv, sub, d);
        }

        /// <summary>subtractPaired：与 addPaired 同构，主字段走 -v。</summary>
        public static void SubtractPaired(IFieldStore pv, string name, double v)
        {
            Add(pv, name, -v);
            int i = name.IndexOf('_');
            if (i < 0) return;
            string sub = name.Substring(i + 1);
            double d = -v / 10.0;
            if (TryAdd(pv, DaohenPrefix + sub, d)) return;
            TryAdd(pv, sub, d);
        }

        /// <summary>daohenFields：双前缀收集、排除 daohen_zong、要求 double 类型。</summary>
        public static List<string> DaohenFields(IEnumerable<(string name, bool isDouble)> fields)
        {
            var outp = new List<string>();
            foreach (var (name, isDouble) in fields)
            {
                if (!(name.StartsWith(DaohenPrefix, StringComparison.Ordinal)
                      || name.StartsWith(DahenPrefix, StringComparison.Ordinal))) continue;
                if (string.Equals(name, DaohenTotalKey, StringComparison.Ordinal)) continue;
                if (!isDouble) continue;
                outp.Add(name);
            }
            return outp;
        }

        public static void AllDaohen(IFieldStore pv, double amount, IEnumerable<string> daohenFields)
        {
            foreach (var f in daohenFields) AddPaired(pv, f, amount);
        }

        public static string MainDaohenKey(string talentId) => MainDaohenPrefix + talentId;

        public static bool RequiresMainDao(TalentDef t)
        {
            if (t == null) return false;
            foreach (var fx in t.Fx)
                if (fx.Op == TalentOp.DAOHEN_MAIN) return true;
            return false;
        }

        // ---------------- 封顶链 ----------------

        public static double LimitFor(string key, double v)
        {
            if (!FieldCaps.TryGetValue(key, out var cap)) return double.MaxValue;
            double lim = double.MaxValue;
            if (cap.Mult > 0.0 && v > 0.0) lim = Math.Min(lim, v * cap.Mult);
            if (cap.Add > 0.0) lim = Math.Min(lim, v + cap.Add);
            return lim;
        }

        public static Dictionary<string, double> SnapshotCapped(IFieldStore pv)
        {
            var m = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var k in FieldCaps.Keys) m[k] = pv.Has(k) ? pv.Get(k) : double.NaN;
            return m;
        }

        public static void ClampField(IFieldStore pv, string key, IReadOnlyDictionary<string, double> snap)
        {
            if (!FieldCaps.ContainsKey(key)) return;
            if (!snap.TryGetValue(key, out var refv)) return;
            if (!double.IsFinite(refv)) return;
            double lim = LimitFor(key, refv);
            if (lim == double.MaxValue) return;
            double cur = pv.Has(key) ? pv.Get(key) : double.NaN;
            if (double.IsFinite(cur) && cur > lim) pv.Set(key, lim);
        }

        public static void ClampAllCapped(IFieldStore pv, IReadOnlyDictionary<string, double> snap)
        {
            foreach (var k in FieldCaps.Keys) ClampField(pv, k, snap);
        }

        // ---------------- 效果应用 ----------------

        /// <summary>applyOnce 的写入分支集合（ordinal）。</summary>
        public static readonly int[] ApplyWrites = { 8, 9, 10, 11, 12, 37 };

        /// <summary>
        /// applyOnce：遍历 owned(set) 的 fx，只对 8/9/10/11/12/37 六个 op 写字段，
        /// 末尾统一 ClampAllCapped。setAptitude / applyMainDaohen 通过委托注入外部依赖。
        /// </summary>
        public static void ApplyOnce(
            IFieldStore pv,
            IEnumerable<string> set,
            IReadOnlyDictionary<string, TalentDef> byId,
            Action<int> setAptitude,
            Action<string, TalentFx> applyMainDaohen,
            IEnumerable<string> daohenFields)
        {
            var snap = SnapshotCapped(pv);
            foreach (var t in Owned(set, byId))
            {
                foreach (var fx in t.Fx)
                {
                    switch ((int)fx.Op)
                    {
                        case 8: Multiply(pv, fx.Arg, 1.0 + fx.A); break;
                        case 9: Add(pv, fx.Arg, fx.A); break;
                        case 10: AddPaired(pv, fx.Arg, fx.A); break;
                        case 11: AllDaohen(pv, fx.A, daohenFields); break;
                        case 12: applyMainDaohen?.Invoke(t.Id, fx); break;
                        case 37: setAptitude?.Invoke(JavaRound(fx.A)); break;
                        default: break;
                    }
                }
            }
            ClampAllCapped(pv, snap);
        }

        // ---------------- 原生可用性 ----------------

        /// <summary>modLoadedFor：null/无冒号/minecraft/guzhenren → true；未知命名空间查 mod 表；异常→true。</summary>
        public static bool ModLoadedFor(string arg, Func<string, bool> isLoaded)
        {
            if (arg == null) return true;
            int i = arg.IndexOf(':');
            if (i < 0) return true;
            string ns = arg.Substring(0, i);
            if (string.Equals(ns, "minecraft", StringComparison.Ordinal)
                || string.Equals(ns, "guzhenren", StringComparison.Ordinal)) return true;
            try { return isLoaded != null && isLoaded(ns); }
            catch { return true; }
        }

        /// <summary>available：NATIVE_UNAVAILABLE 命中→false；任一 MOB_EFFECT 的 mod 未载→false。</summary>
        public static bool Available(TalentDef t, ISet<string> nativeUnavailable, Func<string, bool> isLoaded)
        {
            if (nativeUnavailable != null && nativeUnavailable.Contains(t.Id)) return false;
            foreach (var fx in t.Fx)
            {
                if (fx.Op != TalentOp.MOB_EFFECT) continue;
                if (!ModLoadedFor(fx.Arg, isLoaded)) return false;
            }
            return true;
        }

        /// <summary>isAvailable：与 available 相同的首闸；未知 id 返回 true（反常设计，照抄）。</summary>
        public static bool IsAvailable(string id, IReadOnlyDictionary<string, TalentDef> byId,
                                       ISet<string> nativeUnavailable, Func<string, bool> isLoaded)
        {
            if (nativeUnavailable != null && nativeUnavailable.Contains(id)) return false;
            if (!byId.TryGetValue(id, out var t) || t == null) return true;
            return Available(t, nativeUnavailable, isLoaded);
        }

        public const string DefaultUnavailableReason = "所需附属或对应效果当前不可用，仅保留历史记录";

        public static string UnavailableReason(string id, IReadOnlyDictionary<string, string> nativeUnavailable)
        {
            if (nativeUnavailable != null && nativeUnavailable.TryGetValue(id, out var r) && r != null)
                return r;
            return DefaultUnavailableReason;
        }
    }
}
