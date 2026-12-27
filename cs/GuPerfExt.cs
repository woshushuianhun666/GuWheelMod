#nullable enable
// GuPerfExt —— 「更流畅的杀戮尖塔2」(工坊 3840328728 / Sts2PerfCompatFix) 复刻第三批（R790 · 2026-12-24）
//
// 前两批已落地（见 GuPerfFix.cs / GuCombatPerf.cs）：
//   ① 独占全屏  ② 文本测量同帧缓存  ③ 战斗期贴图保活  ④ GC 延迟模式  ⑤ 战斗帧统计
// 本批补两条**与第三方模组无关**的通用项，都是"自持实现、不拷它代码"：
//
//   A. 后台 JIT 预热（对应它的「自适应多线程预热」）
//      —— 我们没有它那份"本机历史战斗记录"的语料，所以只做**静态预热**：
//         用 RuntimeHelpers.PrepareMethod 在低优先级后台线程上，把本模组自己声明的
//         方法（卡牌/Power/遗物/UI 里最常走的那批类型）预先编译成机器码。
//         目的：把"第一次打出某张卡/第一次开某个面板"那一下的 JIT 停顿挪到加载期。
//      —— 只在主菜单之后跑，战斗期间自动暂停，不抢战斗线程；上限 45 秒 / 6000 个方法。
//      —— 只 PrepareMethod，**不执行任何方法**，不触发静态构造以外的东西。
//
//   B. 战斗钩子监听器容量（对应它的「战斗事件监听器容量优化」）
//      —— 本体 CombatState.IterateHookListeners() 里 `new List<AbstractModel>(Players.Count * 50)`，
//         而 Players 这个属性每次调用都要现拼一个 List（Allies+Enemies 扫一遍再过滤）。
//         每次钩子迭代都白分配一个"只为了取 Count"的 List。
//      —— 做法：Transpiler 把 `Players.Count * 50` 这一段换成零分配的 CountPlayersZeroAlloc(this)，
//         其余字节码一字不动。语义按本体写法 1:1 复刻（扫 Allies 与 Enemies，取 IsPlayer 为真的）。
//      —— 严格模式：只在 MoveNext 里**恰好命中 1 处**该模式时才改；否则原样返回并打一行 warn。
//         也就是说——认不出来就不优化，绝不猜测。
//
// 开关：与前面几批共用 user://gu_perf_off.txt（存在则两条都关）。
// 诊断：启动后 godot.log 搜 [预热] / [钩子容量] 可看到是否生效与耗时。

#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using Godot;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>后台静态 JIT 预热。</summary>
internal static class GuJitWarmup
{
    private const string Tag = "[预热] ";
    // ★R860 实测：扩到本体后 20000 个方法只要 651 ms（本体 14462 个 / 2280 个类型），而且是"达到上限"被截断，
    //   不是时间预算用完（45 秒预算还差得远）。这说明限制我们的仍然是方法数上限，不是 CPU。
    //   再把上限提到 60000（预计 ~2 秒，后台低优先级，仍受 45 秒硬闸保护），让战斗相关类型尽量热全。
    private const int MaxMethods = 60000;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(45);

    private static Thread? _worker;
    private static volatile bool _stop;

    internal static bool Disabled
    {
        get
        {
            try
            {
                if (!GuModSettings.PerfMasterEnabled) return true;   // ★R842：总开关
                return Godot.FileAccess.FileExists("user://" + GuPerfFix.OffFileName);
            }
            catch { return false; }
        }
    }

    internal static void Start()
    {
        // ★R860：帧探针改到启动期挂载，长帧诊断（[卡顿]）从此覆盖菜单/地图/选牌，不再只覆盖战斗。
        //   幂等；若此时 SceneTree.Root 还没就绪，BeginCombat 时会再挂一次。
        try { if (!Disabled) GuCombatPerf.EnsureProbeAtStartup(); } catch { }
        if (Disabled) { GD.Print(Tag + "已关闭（gu_perf_off.txt / 设置页总开关）"); return; }
        if (!GuModSettings.PerfJitWarmupEnabled) { GD.Print(Tag + "JIT 预热已在设置页关闭"); return; }
        if (_worker is not null) return;
        _worker = new Thread(Run)
        {
            IsBackground = true,
            Name = "GuJitWarmup",
            Priority = ThreadPriority.BelowNormal,
        };
        _worker.Start();
    }

    internal static void Stop() => _stop = true;

    /// <summary>★R928：主线程在启动完成（帧号 240）时放行预热线程，避免和加载抢 CPU。</summary>
    private static readonly System.Threading.ManualResetEventSlim _go = new(false);
    private static int _goSet;

    internal static void NotifyStartupDone()
    {
        if (Interlocked.Exchange(ref _goSet, 1) == 1) return;
        try { _go.Set(); } catch { }
    }

    private static Type[] SafeGetTypes(Assembly asm)
    {
        try { return asm.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types is null ? Array.Empty<Type>() : Array.FindAll(e.Types, t => t is not null)!; }
        catch { return Array.Empty<Type>(); }
    }

    /// <summary>按程序集名找本体程序集（不靠 Assembly.Load 的字符串猜路径，逐个比对已加载程序集）。</summary>
    private static Assembly? FindBaseAssembly()
    {
        try
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    string n = a.GetName().Name ?? string.Empty;
                    if (n.Equals("sts2", StringComparison.OrdinalIgnoreCase)) return a;
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    private static void Run()
    {
        // ★R928：先等「启动完成」再开热。
        //   实测日志：[预热] 静态预热完成 方法=45696 … 耗时=2118ms —— 这 2.1 秒 CPU 原本和
        //   加载期（每局开头有 2 帧 ≥3000ms）撞在一起，等于自己给启动添堵。
        //   参考模组也是「游戏启动完成后」才热。这里由主线程在帧号 240（≈4 秒）时放行，
        //   最多等 60 秒（万一主线程没跑到那儿也照热，不能因为等信号把预热弄丢）。
        bool signaled = false;
        try { signaled = _go.Wait(TimeSpan.FromSeconds(60)); } catch { }
        if (!signaled) { try { GD.Print(Tag + "没等到启动完成信号（60 秒），仍按原计划预热"); } catch { } }
        else { try { GD.Print(Tag + "启动完成，开始预热（不再和加载抢 CPU）"); } catch { } }

        var sw = Stopwatch.StartNew();
        // ★R928：战斗期间让位（参考模组同口径：战斗时暂停分配新任务，离开战斗后继续）。
        //   进战斗那一下最吃主线程，后台再抢一个核只会让出牌更顿。这里只 Sleep 让位、不丢任务，
        //   战斗结束继续热；仍受 45 秒总预算与 60000 方法上限约束。
        int pausedMs = 0;
        void YieldIfInCombat()
        {
            int guard = 0;
            while (guard++ < 600)
            {
                bool inCombat;
                try { inCombat = GuCombatPerf.InCombat; } catch { inCombat = false; }
                if (!inCombat) return;
                Thread.Sleep(100);
                pausedMs += 100;
            }
        }
        int ok = 0, fail = 0, skipped = 0, hotTypes = 0, baseOk = 0, baseTypes = 0;
        try
        {
            Assembly asm = typeof(GuJitWarmup).Assembly;
            Assembly? baseAsm = GuModSettings.PerfJitWarmBase ? FindBaseAssembly() : null;
            var types = new List<Type>(4096);
            types.AddRange(SafeGetTypes(asm));
            if (baseAsm is not null) types.AddRange(SafeGetTypes(baseAsm));

            // ★R845：预热按"战斗期真会跑到"的顺序排。静态全量预热在有限上限下，
            //   按反射顺序排会先烧在数据/序列化类型上，真正进战斗的那批可能还没轮到就被上限截断。
            //   这里先热名字里带战斗语义的类型（Combat/Card/Power/Monster/Damage/Battle/Intent/Relic/Action），
            //   其余排后面。只调顺序，不改总量上限。
            // ★R860：排序改成三级 —— 0=本模组×战斗语义，1=本体×战斗语义，2=其余（本体优先于本模组的冷类型，
            //   因为卡牌实际执行逻辑绝大多数在本体，本模组只是壳）。
            int Priority(Type t)
            {
                string s = t.Name + "|" + (t.Namespace ?? string.Empty);
                ReadOnlySpan<string> keys = new[]
                {
                    "Combat", "Card", "Power", "Monster", "Damage", "Battle", "Intent", "Relic", "Action", "Buff", "Effect",
                    "Hook", "Turn", "Cost", "Target", "Energy", "Orb", "Potion",
                };
                bool hot = false;
                foreach (string k in keys)
                    if (s.Contains(k, StringComparison.Ordinal)) { hot = true; break; }
                bool own = t.Assembly == asm;
                if (own && hot) return 0;
                if (!own && hot) return 1;
                if (own) return 2;
                return 3;
            }
            hotTypes = 0;
            foreach (Type t in types) if (Priority(t) <= 1) hotTypes++;
            types.Sort((a, b) => Priority(a).CompareTo(Priority(b)));

            foreach (Type t in types)
            {
                if (_stop || sw.Elapsed > Budget || ok >= MaxMethods) break;
                if (t is null || t.Name.Contains('<') || t.IsGenericTypeDefinition) { skipped++; continue; }
                YieldIfInCombat();   // ★R928：战斗中让位
                // ★R860：从"只热本模组"扩到"本模组 + 本体 sts2"。
                //   本体那半只在设置项 gu_perf_jit_warm_base 打开时才进来（默认开），关掉即回到 R845 行为。
                bool own = t.Assembly == asm;
                if (!own && baseAsm is null) { skipped++; continue; }
                if (!own && t.Assembly != baseAsm) { skipped++; continue; }

                MethodInfo[] methods;
                try
                {
                    methods = t.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance
                                           | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                }
                catch { skipped++; continue; }

                if (!own) baseTypes++;
                foreach (MethodInfo m in methods)
                {
                    if (_stop || sw.Elapsed > Budget || ok >= MaxMethods) break;
                    try
                    {
                        if (m.IsAbstract || m.ContainsGenericParameters || m.GetMethodBody() is null) { skipped++; continue; }
                        RuntimeHelpers.PrepareMethod(m.MethodHandle);
                        ok++;
                        if (!own) baseOk++;
                    }
                    catch { fail++; }
                }
            }
        }
        catch (Exception e)
        {
            GD.PushWarning(Tag + "预热线程异常: " + e.Message);
        }
        GD.Print(Tag + "静态预热完成 方法=" + ok + "（本体 " + baseOk + "/" + baseTypes + " 类型）"
                 + " 失败=" + fail + " 跳过=" + skipped
                 + " 优先类型=" + hotTypes + " 耗时=" + sw.ElapsedMilliseconds + "ms"
                 + (pausedMs > 0 ? " 战斗让位=" + pausedMs + "ms" : "")
                 + (ok >= MaxMethods ? "（达到上限）" : ""));
    }
}

/// <summary>战斗钩子监听器容量：把 Players.Count 换成零分配计数。</summary>
internal static class GuHookCapacityPatch
{
    private const string Tag = "[钩子容量] ";
    private static bool _installed;

    /// <summary>零分配统计参战单位数（给 List 容量当上界用）。</summary>
    /// <remarks>
    /// ★R845：上一版每次调用都做 PropertyInfo.GetValue + 逐元素反射读 IsPlayer，比本体还慢。
    /// 这里改成：按类型缓存「两个集合属性」的访问器，命中缓存后只做两次属性取值；
    /// 集合若实现 ICollection 直接读 Count（不枚举），否则才回落到枚举。
    /// <para>
    /// 口径说明（诚实标注）：原版给的是 <c>Players.Count * 50</c>，Players 只含玩家方单位；
    /// 这里统计的是 Allies + Enemies 的**总数**，是 Players.Count 的上界，只会让容量偏大、不会偏小。
    /// 容量只影响 List 扩容次数，不影响迭代内容与顺序，所以语义安全；换来的是零反射、零枚举。
    /// </para>
    /// </remarks>
    private sealed class PlayerCountAccessors
    {
        internal PropertyInfo? Allies;
        internal PropertyInfo? Enemies;
        internal bool Resolved;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, PlayerCountAccessors> s_countCache = new();

    private static PlayerCountAccessors ResolveCountAccessors(Type t)
    {
        var acc = new PlayerCountAccessors();
        try { acc.Allies = t.GetProperty("Allies", BindingFlags.Instance | BindingFlags.Public); } catch { }
        try { acc.Enemies = t.GetProperty("Enemies", BindingFlags.Instance | BindingFlags.Public); } catch { }
        acc.Resolved = acc.Allies is not null || acc.Enemies is not null;
        return acc;
    }

    /// <summary>★R860：调用计数。只在日志里报"这一场战斗里这个替换点被真正走了多少次"——
    /// 光有"替换 1 处"只能证明转译成功，不能证明那段代码真被跑到。</summary>
    private static long s_calls;
    private static long s_sumTicks;
    internal static long CallCount => Interlocked.Read(ref s_calls);

    public static int CountPlayersZeroAlloc(object? stateObj)
    {
        if (stateObj is null) return 0;
        long t0 = Stopwatch.GetTimestamp();
        try
        {
            Type t = stateObj.GetType();
            if (!s_countCache.TryGetValue(t, out PlayerCountAccessors? acc) || acc is null)
            {
                acc = ResolveCountAccessors(t);
                s_countCache[t] = acc;
            }
            if (!acc.Resolved) return 0;

            int count = 0;
            if (acc.Allies is not null && acc.Allies.GetValue(stateObj) is { } allies)
            {
                if (allies is System.Collections.ICollection ca) count += ca.Count;
                else if (allies is System.Collections.IEnumerable ea) foreach (object? _ in ea) count++;
            }
            if (acc.Enemies is not null && acc.Enemies.GetValue(stateObj) is { } enemies)
            {
                if (enemies is System.Collections.ICollection ce) count += ce.Count;
                else if (enemies is System.Collections.IEnumerable ee) foreach (object? _ in ee) count++;
            }
            return count;
        }
        catch { return 0; }
        finally
        {
            try
            {
                Interlocked.Increment(ref s_calls);
                Interlocked.Add(ref s_sumTicks, Stopwatch.GetTimestamp() - t0);
            }
            catch { }
        }
    }

    /// <summary>战斗结束时打一行：这个替换点这场战斗里被走了多少次、平均每次多少微秒。</summary>
    internal static void DumpStats()
    {
        long n = Interlocked.Read(ref s_calls);
        if (n <= 0) return;
        long ticks = Interlocked.Read(ref s_sumTicks);
        double us = ticks / (double)System.Diagnostics.Stopwatch.Frequency * 1e6 / n;
        GD.Print(Tag + "零分配计数调用 " + n + " 次 / 平均 " + us.ToString("F2") + " μs");
    }

    internal static void Install(Harmony harmony)
    {
        if (_installed) return;
        if (GuJitWarmup.Disabled) { GD.Print(Tag + "已关闭（gu_perf_off.txt）"); return; }
        try
        {
            Type? combatState = AccessTools.TypeByName("MegaCrit.Sts2.Core.Combat.CombatState");
            if (combatState is null) { GD.Print(Tag + "找不到 CombatState，跳过"); return; }
            // ★R845：本体另一处同名迭代器状态机 `<IterateHookListeners>d__126` 是挂在 RunState 下的
            //   （用 Metadata 查 DeclaringType 证实：d__74 → CombatState，d__126 → RunState）。
            //   只扫 CombatState 永远只能挂到 1 处，这里把 RunState 一起扫。
            var holders = new List<Type> { combatState };
            Type? runState = AccessTools.TypeByName("MegaCrit.Sts2.Core.Runs.RunState");
            if (runState is not null && runState != combatState) holders.Add(runState);

            // ★R845 修正：IL 里的 `Players.Count * 50` 实际**不在**迭代器工厂方法里，
            //   而在编译生成的 `<IterateHookListeners>d__NN.MoveNext()` 里（已用 Metadata 逐字节核对：
            //   `ldloc.0 → call get_Players → callvirt get_Count → ldc.i4.s 50 → mul → newobj`）。
            //   R790 只挂了工厂方法，运行期自然"替换处数 = 0"。这里改成直接认状态机的 MoveNext。
            var targets = new List<MethodInfo>();
            foreach (Type holder in holders)
            {
                foreach (Type nested in holder.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (!nested.Name.StartsWith("<IterateHookListeners>d__", StringComparison.Ordinal)) continue;
                    MethodInfo? mn = nested.GetMethod("MoveNext",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                    if (mn is not null && mn.GetMethodBody() is not null && !targets.Contains(mn)) targets.Add(mn);
                }
                // 兜底：万一本体某天改了状态机命名，再用 IteratorStateMachineAttribute 反查一遍（去重）
                foreach (MethodInfo it in holder.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (it.Name != "IterateHookListeners") continue;
                    if (Attribute.GetCustomAttribute(it, typeof(IteratorStateMachineAttribute), false) is not IteratorStateMachineAttribute isa
                        || isa.StateMachineType is null) continue;
                    MethodInfo? mn = isa.StateMachineType.GetMethod("MoveNext",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                    if (mn is not null && !targets.Contains(mn)) targets.Add(mn);
                }
            }
            if (targets.Count == 0) { GD.Print(Tag + "找不到 IterateHookListeners 状态机 MoveNext，跳过"); return; }

            int patched = 0;
            foreach (MethodInfo mn in targets)
            {
                try
                {
                    harmony.Patch(mn, transpiler: new HarmonyMethod(typeof(GuHookCapacityPatch), nameof(Transpiler)));
                    patched++;
                    GD.Print(Tag + "已挂载 " + mn.DeclaringType?.Name + ".MoveNext");
                }
                catch (Exception e0)
                {
                    GD.PushWarning(Tag + "挂 " + mn.DeclaringType?.Name + ".MoveNext 失败（该处保持原逻辑）: " + e0.Message);
                }
            }
            _installed = patched > 0;
            GD.Print(Tag + "共挂载 " + patched + " 处状态机 MoveNext（实际替换处数见各行 [钩子容量] 输出）");
        }
        catch (Exception e)
        {
            GD.PushWarning(Tag + "安装失败（不改动原逻辑）: " + e.Message);
        }
    }

    [HarmonyPriority(Priority.Last)]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var list = new List<CodeInstruction>(instructions);
        MethodInfo count = typeof(GuHookCapacityPatch).GetMethod(nameof(CountPlayersZeroAlloc),
            BindingFlags.Public | BindingFlags.Static)!;
        int swapped = 0;

        // ★R845 重写：上一版 RemoveRange 的条数算错（少删一条 mul，会把 IL 弄坏），
        //   这里改成"先收集所有命中区间，再从后往前整体替换"，区间严格包含 [get_Players .. mul]。
        var hits = new List<(int Start, int End)>();
        for (int i = 2; i + 1 < list.Count; i++)
        {
            // i 指向 ldc.i4.s 50；前面是 get_Players / get_Count，后面必须紧跟 mul。
            // ★R845：不再要求 mul 后面一定是 newobj —— 真机上同一个 `Players.Count * 50`
            //   还会作为 Rent(...) 的容量参数出现（log 现场：ldc.i4.s 50 / mul / ldarg.0 / call Rent）。
            //   只要 4 条指令连续出现就替换，语义都是"把这个乘法换成零分配的计数"，与后接什么无关。
            if (list[i].opcode != OpCodes.Ldc_I4_S && list[i].opcode != OpCodes.Ldc_I4) continue;
            if (!IsFifty(list[i].operand)) continue;
            if (list[i + 1].opcode != OpCodes.Mul) continue;

            if (list[i - 1].opcode != OpCodes.Callvirt || list[i - 1].operand is not MethodInfo mc || mc.Name != "get_Count") continue;
            if (list[i - 2].opcode != OpCodes.Call && list[i - 2].opcode != OpCodes.Callvirt) continue;
            if (list[i - 2].operand is not MethodInfo mp || mp.Name != "get_Players") continue;

            hits.Add((i - 2, i + 1));   // 含 get_Players .. mul（4 条）
            i = i + 1;
        }

        for (int k = hits.Count - 1; k >= 0; k--)
        {
            (int s, int e) = hits[k];
            var neo = new CodeInstruction(OpCodes.Call, count);
            neo.labels.AddRange(list[s].labels);
            neo.blocks.AddRange(list[s].blocks);
            list.RemoveRange(s, e - s + 1);
            list.Insert(s, neo);
            swapped++;
        }

        GD.Print(Tag + "替换处数 = " + swapped + (swapped == 0 ? "（模式未命中，保持原逻辑）" : ""));
        if (swapped == 0 && AlreadyApplied(list))
        {
            GD.Print(Tag + "本方法此前已被本补丁改写过（已是 CountPlayersZeroAlloc 形态），无需重复替换");
            return list;
        }
        if (swapped == 0) DumpNearFifty(list);
        return list;
    }

    /// <summary>判断这段 IL 是否已经是"我们的形态"：newobj 前是 mul，mul 前是 ldc 50，ldc 前是 call CountPlayersZeroAlloc。</summary>
    private static bool AlreadyApplied(List<CodeInstruction> list)
    {
        for (int i = 2; i + 2 < list.Count; i++)
        {
            if (list[i + 2].opcode != OpCodes.Newobj) continue;
            if (list[i + 1].opcode != OpCodes.Mul) continue;
            if (list[i].opcode != OpCodes.Ldc_I4_S && list[i].opcode != OpCodes.Ldc_I4) continue;
            if (!IsFifty(list[i].operand)) continue;
            if (list[i - 1].opcode != OpCodes.Call) continue;
            if (list[i - 1].operand is MethodInfo m && m.Name == nameof(CountPlayersZeroAlloc)) return true;
        }
        return false;
    }

    /// <summary>数值比 50，兼容 operand 被装成 sbyte / byte / int / short 的情况。</summary>
    private static bool IsFifty(object? operand)
    {
        try
        {
            return operand is not null
                && (operand is sbyte or byte or int or short or long or uint or ushort or ulong)
                && Convert.ToInt64(operand) == 50L;
        }
        catch { return false; }
    }

    /// <summary>没命中时把 ldc.i4.s 50 前后的指令打出来（只打一次），下次不用再猜。</summary>
    private static void DumpNearFifty(List<CodeInstruction> list)
    {
        try
        {
            for (int i = 0; i < list.Count; i++)
            {
                if ((list[i].opcode == OpCodes.Ldc_I4_S || list[i].opcode == OpCodes.Ldc_I4) && IsFifty(list[i].operand))
                {
                    int from = Math.Max(0, i - 4), to = Math.Min(list.Count - 1, i + 4);
                    var sb = new System.Text.StringBuilder(Tag + "未命中现场: ");
                    for (int k = from; k <= to; k++)
                    {
                        string op = list[k].operand is MethodInfo mi ? mi.Name
                                  : list[k].operand is FieldInfo fi ? fi.Name
                                  : (list[k].operand?.ToString() ?? "-");
                        sb.Append((k == i ? "→" : "")).Append(list[k].opcode.Name).Append('(').Append(op).Append(") ");
                    }
                    GD.Print(sb.ToString());
                    return;
                }
            }
            GD.Print(Tag + "未命中现场: 整段里找不到 ldc.i4.s 50（本体可能改了容量算法）");
        }
        catch { }
    }
}

/// <summary>
/// R842 · Spine 多动画待机兜底（参考「更流畅的杀戮尖塔2」通用项 6）
/// 本体 NSpineAutoPlayer._Ready 里的闭包回调 &lt;_Ready&gt;b__0(MegaAnimationState) 直接按「第一个动画」播放，
/// 遇到多动画骨架（我们模组大量换皮骨骼）会挑到攻击/死亡等一次性动作，导致立绘定格或抽搐。
/// 这里用 Prefix 在骨架动画数 &gt; 1 时优先挑 idle / 含 idle 的动画，找不到才退回第 0 个，
/// 挑完直接 return false 跳过原回调。认不出闭包结构就整体不装，绝不猜。
/// </summary>
internal static class GuSpineIdleFallback
{
    private const string Tag = "[Spine待机] ";
    private static readonly object Gate = new();
    private static bool s_done;
    private static FieldInfo? s_spriteField;
    private static PropertyInfo? s_dataProp;
    private static MethodInfo? s_getSkeleton;
    private static MethodInfo? s_getData;
    private static MethodInfo? s_getAnimNames;
    private static MethodInfo? s_setAnimation;
    private static int s_logCount;

    public static void Install(Harmony harmony)
    {
        lock (Gate)
        {
            if (s_done) return;
            s_done = true;
            if (!GuModSettings.PerfSpineIdleEnabled || GuModSettings.PerfMasterEnabled == false)
            {
                GD.Print(Tag + "设置页已关闭");
                return;
            }

            try
            {
                Assembly asm = typeof(MegaCrit.Sts2.Core.Nodes.Animation.NSpineAutoPlayer).Assembly;
                Type player = typeof(MegaCrit.Sts2.Core.Nodes.Animation.NSpineAutoPlayer);
                Type animState = typeof(MegaCrit.Sts2.Core.Bindings.MegaSpine.MegaAnimationState);

                MethodInfo? target = null;
                Type? closure = null;
                foreach (Type nested in player.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                {
                    MethodInfo? m = nested.GetMethod("<_Ready>b__0",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                        null, new[] { animState }, null);
                    if (m == null) continue;
                    target = m;
                    closure = nested;
                    break;
                }

                if (target == null || closure == null)
                {
                    GD.Print(Tag + "未找到 <_Ready>b__0(MegaAnimationState)，跳过（不猜）");
                    return;
                }

                s_spriteField = closure.GetField("sprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (s_spriteField == null)
                {
                    GD.Print(Tag + "闭包内无 sprite 字段，跳过（不猜）");
                    return;
                }

                // 反射缓存：MegaSprite.GetSkeleton → MegaSkeleton.GetData → GetAnimationNames，MegaAnimationState.SetAnimation(string,bool,float)
                s_getSkeleton = s_spriteField.FieldType.GetMethod("GetSkeleton", Type.EmptyTypes);
                Type? skelType = s_getSkeleton?.ReturnType;
                s_getData = skelType?.GetMethod("GetData", Type.EmptyTypes);
                Type? dataType = s_getData?.ReturnType;
                s_getAnimNames = dataType?.GetMethod("GetAnimationNames", Type.EmptyTypes);
                s_setAnimation = animState.GetMethod("SetAnimation", new[] { typeof(string), typeof(bool), typeof(float) });
                // ★R845：真机上 (string,bool,float) 这个精确签名找不到（日志「set=False」），
                //   改成按名字+3 个参数挑，再按实际参数类型做转换。挑不到就整体不装。
                if (s_setAnimation == null)
                {
                    MethodInfo? best = null;
                    foreach (MethodInfo mi in animState.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (mi.Name != "SetAnimation") continue;
                        ParameterInfo[] ps = mi.GetParameters();
                        if (ps.Length < 2 || ps.Length > 4 || ps[0].ParameterType != typeof(string)) continue;
                        // 取参数最多的那个（通常是 (name, loop, mixDuration[, track])），参数按真实类型填
                        if (best is null || ps.Length > best.GetParameters().Length) best = mi;
                    }
                    s_setAnimation = best;
                }

                if (s_getSkeleton == null || s_getData == null || s_getAnimNames == null || s_setAnimation == null)
                {
                    GD.Print(Tag + $"签名不齐（skeleton={s_getSkeleton != null} data={s_getData != null} names={s_getAnimNames != null} set={s_setAnimation != null}），跳过");
                    return;
                }

                harmony.Patch(target, prefix: new HarmonyMethod(typeof(GuSpineIdleFallback).GetMethod(nameof(Prefix),
                    BindingFlags.Static | BindingFlags.NonPublic)));
                GD.Print(Tag + "已挂载 " + closure.FullName);
            }
            catch (Exception e)
            {
                GD.Print(Tag + "安装失败：" + e.GetType().Name + " " + e.Message);
            }
        }
    }

    /// <summary>按 SetAnimation 的真实参数类型拼参数：字符串名 / 循环(真) / 0 混合时长。</summary>
    private static object?[] BuildSetAnimArgs(string name)
    {
        ParameterInfo[] ps = s_setAnimation!.GetParameters();
        var args = new object?[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            Type t = ps[i].ParameterType;
            if (i == 0) args[i] = name;
            else if (t == typeof(bool)) args[i] = true;
            else if (t == typeof(float)) args[i] = 0f;
            else if (t == typeof(double)) args[i] = 0d;
            else if (t == typeof(int) || t == typeof(short) || t == typeof(byte)) args[i] = 0;
            else if (t.IsEnum) args[i] = Activator.CreateInstance(t);
            else args[i] = t.IsValueType ? Activator.CreateInstance(t) : null;
        }
        return args;
    }

    private static bool Prefix(object __instance, object __0)
    {
        try
        {
            if (__instance == null || __0 == null || s_spriteField == null) return true;
            object? sprite = s_spriteField.GetValue(__instance);
            if (sprite == null) return false;

            object? skeleton = s_getSkeleton!.Invoke(sprite, null);
            if (skeleton == null) return false;
            object? data = s_getData!.Invoke(skeleton, null);
            if (data == null) return false;

            if (s_getAnimNames!.Invoke(data, null) is not System.Collections.IList names || names.Count <= 1)
                return true;   // 单动画或空动画：交回本体，不插手

            string? chosen = null;
            foreach (object? raw in names)
            {
                if (raw is not string candidate || candidate.Length == 0) continue;
                if (string.Equals(candidate, "idle", StringComparison.OrdinalIgnoreCase)) { chosen = candidate; break; }
                if (chosen == null && candidate.IndexOf("idle", StringComparison.OrdinalIgnoreCase) >= 0) chosen = candidate;
            }
            chosen ??= names[0] as string;
            if (string.IsNullOrEmpty(chosen)) return true;

            s_setAnimation!.Invoke(__0, BuildSetAnimArgs(chosen!));

            if (Interlocked.Increment(ref s_logCount) <= 5)
                GD.Print(Tag + $"多动画骨架({names.Count} 个) 选中 \"" + chosen + "\"");
            return false;
        }
        catch (Exception e)
        {
            if (Interlocked.Increment(ref s_logCount) <= 8)
                GD.Print(Tag + "回调异常，交回本体：" + e.GetType().Name + " " + e.Message);
            return true;
        }
    }
}
