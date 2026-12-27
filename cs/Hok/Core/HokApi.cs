using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core
{
    /// <summary>
    /// ★ 唯一的游戏 API 接触点。角色/装备/UI 逻辑一律不直接碰游戏类型。
    /// 真机编译报错时，只改这一个文件（对照 references/sts2-api-notes.md 第 3 节）。
    ///
    /// 假定 API（与气道 NuEngine 同款推断）：
    ///   Creature.GetPowerStack(string) / AddPower&lt;T&gt;(int,bool) / RemovePower(string)
    ///   Player 的金币：Gold 属性（读写）
    /// </summary>
    public static class HokApi
    {
        private const BindingFlags F = BindingFlags.Public | BindingFlags.Instance;
        private static bool _powerReflect;

        // ───────── 运行时抓手（★2026-12-16 反射实测纠正）─────────
        //  CombatManager.Instance 存在，但它的成员里 **没有 Player、也没有 Enemies**
        //  （实测成员表：Instance / IsPaused / IsInProgress / CurrentCombatId / History / StateTracker …）。
        //  所以旧代码 `CombatManager.Instance.Player` 恒为 null →
        //    ① 金币恒 0 → 商店里每件装备都判「金币不足」，点了没反应；
        //    ② Enemies() 恒空 → 怪物装备分不到。
        //  真正能拿到「我」的只有 LocalContext.GetMe(IRunState/ICombatState)，而它需要 runState，
        //  只有开战挂点（Hook.BeforeCombatStart）里才有 —— 所以在那里把 Player 抓下来存住。
        public static object CurrentPlayer { get; private set; }

        /// <summary>
        /// 是否处于战斗中。
        /// ★R313 修「主菜单还挂着装备栏」：原来这是个纯标志位，只有 Hook.BeforeCombatStart/AfterCombatEnd
        ///   两条补丁维护；只要 AftCombatEnd 那条没命中（换层/退出/读档/直接回主菜单都不走它），
        ///   标志就永远停在 true，HUD 于是跟到主菜单还显示。
        ///   现在改成**先问引擎真值**：CombatManager.IsInProgress（0.115 实测存在该成员），
        ///   拿不到才退回标志位（老行为，不会比原来更差）。
        /// </summary>
        public static bool InCombat
        {
            get
            {
                var live = QueryCombatInProgress();
                return live ?? _combatFlag;
            }
        }

        private static bool _combatFlag;

        /// <summary>引擎侧「战斗进行中」真值；反射失败返回 null（调用方退回标志位）。</summary>
        public static bool? QueryCombatInProgress()
        {
            try
            {
                var t = CombatManagerType();
                if (t == null) return null;                       // 类型都找不到＝反射不可用，交给标志位
                var mgr = t.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                if (mgr == null) return false;                     // ★类型在、实例没有＝肯定不在战斗里
                var pi = mgr.GetType().GetProperty("IsInProgress", F);
                if (pi == null || !pi.CanRead) return null;        // 有实例没属性＝不确定，退回标志位
                return Convert.ToBoolean(pi.GetValue(mgr));
            }
            catch { return null; }
        }

        /// <summary>CombatManager 类型解析（三段兜底，见 CombatManager() 注释）。</summary>
        private static Type CombatManagerType()
        {
            var t = Type.GetType("MegaCrit.Sts2.Core.Combat.CombatManager, sts2")
                 ?? Type.GetType("MegaCrit.Sts2.Core.Combat.CombatManager, MegaCrit.Sts2.Core");
            if (t == null)
            {
                try { t = typeof(Creature).Assembly.GetType("MegaCrit.Sts2.Core.Combat.CombatManager"); } catch { }
            }
            if (t == null)
            {
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { t = a.GetType("MegaCrit.Sts2.Core.Combat.CombatManager"); } catch { }
                    if (t != null) break;
                }
            }
            return t;
        }

        /// <summary>开战补丁抓到本地玩家后调用。</summary>
        public static void CaptureCombat(object player)
        {
            if (player == null) return;
            CurrentPlayer = player;
            _combatFlag = true;
        }

        /// <summary>战斗结束：清战斗标记（引擎真值拿不到时的唯一依据）。</summary>
        public static void ReleaseCombat() => _combatFlag = false;

        /// <summary>把任意对象尽量还原成「带 Gold 的那个 Player」：Creature.Player → Player 本身。</summary>
        public static object PlayerOf(object o)
        {
            if (o == null) return null;
            try
            {
                var pi = o.GetType().GetProperty("Player", F);
                if (pi != null && pi.CanRead)
                {
                    var v = pi.GetValue(o);
                    if (v != null) return v;
                }
            }
            catch { /* 没有 Player 属性就是它自己 */ }
            return o;
        }

        // ───────── 金币 ─────────
        public static int GetGold(object player)
        {
            if (player == null) return 0;
            player = PlayerOf(player);
            var p = player.GetType().GetProperty("Gold", F);
            if (p != null && p.CanRead) return Convert.ToInt32(p.GetValue(player) ?? 0);
            var f = player.GetType().GetField("Gold", F);
            if (f != null) return Convert.ToInt32(f.GetValue(player) ?? 0);
            return 0;
        }

        public static bool SpendGold(object player, int amount)
        {
            if (amount <= 0) return true;
            int cur = GetGold(player);
            if (cur < amount) return false;
            return SetGold(player, cur - amount);
        }

        public static bool AddGold(object player, int amount) =>
            SetGold(player, GetGold(player) + amount);

        private static bool SetGold(object player, int value)
        {
            if (player == null) return false;
            player = PlayerOf(player);
            var p = player.GetType().GetProperty("Gold", F);
            if (p != null && p.CanWrite) { p.SetValue(player, value); return true; }
            var f = player.GetType().GetField("Gold", F);
            if (f != null) { f.SetValue(player, value); return true; }
            // 兜底：PlayerCmd 之类的静态方法
            foreach (var t in player.GetType().Assembly.GetTypes())
            {
                if (!t.Name.Contains("PlayerCmd")) continue;
                var m = t.GetMethod("SetGold", BindingFlags.Public | BindingFlags.Static);
                if (m != null) { m.Invoke(null, new object[] { player, value }); return true; }
            }
            return false;
        }

        // ───────── Power ─────────
        //
        // ★0.115 移植说明：
        //   原版按字符串 id 反射 Creature.GetPowerStack(id)；0.115 的 PowerModel 没有
        //   `PowerModel(string id)` 构造，id 由类名派生、类型本身才是真身份。
        //   所以五个自研状态改成「字符串 → Type」映射后按类型找，不再依赖本体有没有那个方法。
        //   施加走本体公开 API：PowerCmd.Apply<T>(ctx, creature, amount, applier, null, silent)，
        //   ctx 用 ThrowingPlayerChoiceContext（我方 GuAttributeRealPowers 同款，不需要真实战斗上下文）。

        private static readonly Dictionary<string, Type> PowerTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            [Powers.HokChainPower.PowerId] = typeof(Powers.HokChainPower),
            [Powers.HokSlowPower.PowerId] = typeof(Powers.HokSlowPower),
            [Powers.HokArmorBreakPower.PowerId] = typeof(Powers.HokArmorBreakPower),
            [Powers.HokBleedPower.PowerId] = typeof(Powers.HokBleedPower),
            [Powers.HokDeathImmunePower.PowerId] = typeof(Powers.HokDeathImmunePower),
        };

        public static int Stack(Creature c, string id)
        {
            if (c == null || string.IsNullOrEmpty(id)) return 0;
            if (PowerTypes.TryGetValue(id, out var t))
            {
                foreach (var p in c.Powers)
                    if (p is not null && p.GetType() == t) return (int)p.Amount;
                return 0;
            }
            // 非我方状态：先试本体方法，再退回按 Id 字符串遍历
            if (!_powerReflect)
            {
                try
                {
                    var m = c.GetType().GetMethod("GetPowerStack", F, null, new[] { typeof(string) }, null);
                    if (m != null) return Convert.ToInt32(m.Invoke(c, new object[] { id }) ?? 0);
                    _powerReflect = true;
                }
                catch { _powerReflect = true; }
            }
            if (c.GetType().GetProperty("Powers", F)?.GetValue(c) is IEnumerable ps)
            {
                foreach (var o in ps)
                {
                    var pid = o.GetType().GetProperty("Id", F)?.GetValue(o) as string;
                    if (pid == id)
                        return Convert.ToInt32(o.GetType().GetProperty("Amount", F)?.GetValue(o) ?? 0);
                }
            }
            return 0;
        }

        private static bool _addPowerWarned;

        public static void AddPower<T>(Creature c, int amount, bool silent = false) where T : PowerModel, new()
        {
            if (c == null || amount == 0) return;
            try
            {
                _ = PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), c, amount, c, null, silent);
            }
            catch (Exception e)
            {
                if (!_addPowerWarned)
                {
                    _addPowerWarned = true;
                    HokLog.Warn("[HokEquip] 施加状态失败（只报一次）：" + e.Message);
                }
            }
        }

        public static void RemovePower(Creature c, string id)
        {
            if (c == null || string.IsNullOrEmpty(id)) return;
            try
            {
                if (PowerTypes.TryGetValue(id, out var t))
                {
                    foreach (var p in c.Powers.ToArray())
                        if (p is not null && p.GetType() == t)
                            _ = PowerCmd.Remove(p);
                    return;
                }
                c.GetType().GetMethod("RemovePower", F, null, new[] { typeof(string) }, null)
                    ?.Invoke(c, new object[] { id });
            }
            catch (Exception e)
            {
                HokLog.Warn("[HokEquip] 移除状态失败：" + e.Message);
            }
        }

        // ───────── 玩家 ─────────

        // ★R860：CombatManager() 原来每次调用都做 Type.GetType(两个候选名) + 可能遍历全部程序集，
        //   而它被 HokBootstrap._Process 每帧经 HokEconomy.Tick → LocalPlayer() 打一次（菜单里也打）。
        //   60fps 下等于每秒上百次字符串解析型反射。这里把"类型 + Instance 属性"解析一次、永久缓存；
        //   只保留 GetValue(null) 这一步（必须每次取，实例会换）。
        private static bool s_mgrResolved;
        private static System.Reflection.PropertyInfo? s_instProp;

        private static void ResolveCombatManager()
        {
            if (s_mgrResolved) return;
            s_mgrResolved = true;
            try
            {
                var t = Type.GetType("MegaCrit.Sts2.Core.Combat.CombatManager, sts2")
                     ?? Type.GetType("MegaCrit.Sts2.Core.Combat.CombatManager, MegaCrit.Sts2.Core");
                if (t == null)
                {
                    try { t = typeof(Creature).Assembly.GetType("MegaCrit.Sts2.Core.Combat.CombatManager"); } catch { }
                }
                if (t == null)
                {
                    foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        try { t = a.GetType("MegaCrit.Sts2.Core.Combat.CombatManager"); } catch { }
                        if (t != null) break;
                    }
                }
                s_instProp = t?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            }
            catch { s_instProp = null; }
        }

        public static object CombatManager()
        {
            // ★R313 真凶：这里原来写 `Type.GetType("...CombatManager, MegaCrit.Sts2.Core")`，
            //   但 0.115 里那个程序集的 assembly 名是 **sts2**（sts2.dll），不是 MegaCrit.Sts2.Core，
            //   于是 Type.GetType 永远返回 null → QueryCombatInProgress() 永远 null → InCombat 退回旧标志位
            //   → 主菜单照样挂着装备栏（用户两次反馈「还在」）。Enemies() 同一条路径，等于敌装系统也一直空。
            //   改成三段兜底：先按真实汇编名，再按旧名，最后遍历已加载程序集；再失败就从 Creature 所在程序集取。
            // ★R860：解析结果缓存（见 ResolveCombatManager）。
            try
            {
                ResolveCombatManager();
                return s_instProp?.GetValue(null);
            }
            catch { return null; }
        }

        /// <summary>当前战斗的敌人列表（事件桥与装备分配都要用）。</summary>
        public static Creature[] Enemies()
        {
            var mgr = CombatManager();
            if (mgr == null) return System.Array.Empty<Creature>();

            // CombatManager 上没有 Enemies 属性（实测），按常见名字挨个试，全没有就返回空
            foreach (var name in new[] { "Enemies", "Creatures", "AllCreatures", "CombatCreatures" })
            {
                object list = null;
                try { list = mgr.GetType().GetProperty(name, F)?.GetValue(mgr); } catch { }
                if (list is not System.Collections.IEnumerable en) continue;
                var result = new List<Creature>();
                foreach (var o in en) if (o is Creature c) result.Add(c);
                if (result.Count > 0) return result.ToArray();
            }
            return System.Array.Empty<Creature>();
        }

        /// <summary>
        /// 本地玩家（带 Gold 的 Player）。
        /// ★顺序：开战补丁抓到的 Player → CombatManager 上叫 Player/LocalPlayer/Me 的属性 → null。
        ///   旧实现只查 CombatManager.Player，而该属性在 0.115 并不存在，导致玩家/金币恒为 null/0。
        /// </summary>
        // ★R860：这几个名字数组原来每次调用都 new 一次（每帧 → 每秒 60 个小数组垃圾），改为静态；
        //   属性解析结果按类型缓存，命中后只做一次 GetValue。
        private static readonly string[] PlayerPropNames = { "Player", "LocalPlayer", "Me" };
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, System.Reflection.PropertyInfo?> PlayerPropCache = new();

        public static object LocalPlayer()
        {
            if (CurrentPlayer != null) return CurrentPlayer;

            var inst = CombatManager();
            if (inst == null) return null;
            var t = inst.GetType();
            if (!PlayerPropCache.TryGetValue(t, out var cached))
            {
                System.Reflection.PropertyInfo? found = null;
                foreach (var name in PlayerPropNames)
                {
                    try
                    {
                        var pi = t.GetProperty(name, F);
                        if (pi != null && pi.CanRead) { found = pi; break; }
                    }
                    catch { }
                }
                PlayerPropCache[t] = found;
                cached = found;
            }
            if (cached is null) return null;
            try { return cached.GetValue(inst); } catch { return null; }
        }
    }
}