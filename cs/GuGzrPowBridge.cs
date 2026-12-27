// GuGzrPowBridge —— 上游《蛊真人》(工坊 3781723792 / GuZhenRen.dll) Power 反射桥（R946）
//
// 目的：用户 2026-12-25 明令「碰到 buff/Power/状态 类代码，先查本机已学过/复刻过的资料
//   （refgzr 反编译源码、类名清单），有现成真对象就走反射桥复用，禁止先自建空壳」。
//   本文件就是那把桥：不编译期引用 GuZhenRen.dll，运行时从 AppDomain 里找到它已经被加载的那份
//   程序集，按类型名反射取 PowerModel 子类，再反射调本体 PowerCmd.Apply<T>
//   —— 跑的是上游自己的那段代码，层数/触发条件/数值迭代永远与上游同步。
//
// 复用前提（已用本体反编译 sts2.decompiled.cs 取证，勿凭记忆改）：
//   PowerCmd.Apply<T>(ctx,target,amount,applier,card,silent)
//     → 内部 ModelDb.Power<T>() 取规范实例（220480 行）
//     → 该类型必须已注册进 ModelDb，否则 ModelDb 抛 InvalidOperationException。
//   上游每个 Power 类都带 [RegisterPower]（例：GuZhenRen\Powers\CaoMangPower.cs），
//   只要上游模组装着并加载成功，它们就都在 ModelDb 里 → Apply 直接可用。
//   所以本桥自带 Audit()：把「上游 Power 类数 / 已注册可复用 / 未注册需自建」一次报清楚，
//   以后写任何效果前先看这一行，就知道该复用还是该自建。
//
// 关掉用法（要验证「没装上游也能跑」时）：user://guwheel_gzrpow_off.txt 存在即视为不可用。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;

namespace GuWheelMod;

internal static class GuGzrPowBridge
{
    /// <summary>上游程序集里用来探活的一个稳定基类（有它 = 上游已加载）。</summary>
    private const string CanaryType = "GuZhenRen.Powers.AbstractDaoHenPower";

    private static bool _probed;
    private static DateTime _lastProbe = DateTime.MinValue;
    private static Assembly? _asm;
    private static string _asmName = "";
    private static Dictionary<string, Type>? _byShort;
    private static Dictionary<string, Type>? _byFull;
    private static MethodInfo? _applyOne;
    private static MethodInfo? _applyMany;
    private static readonly HashSet<string> Warned = new();

    /// <summary>上游 GuZhenRen 程序集是否可用（一次探测，之后走缓存；判失败 60 秒后才重试）。</summary>
    internal static bool Available
    {
        get { Probe(); return _asm is not null; }
    }

    internal static string AssemblyName
    {
        get { Probe(); return _asmName; }
    }

    private static bool ForcedOff
    {
        get
        {
            try
            {
                string p = ProjectSettings.GlobalizePath("user://guwheel_gzrpow_off.txt");
                return System.IO.File.Exists(p);
            }
            catch { return false; }
        }
    }

    private static void Probe()
    {
        if (_probed) return;
        if (DateTime.UtcNow - _lastProbe < TimeSpan.FromSeconds(60)) return;
        _lastProbe = DateTime.UtcNow;
        try
        {
            if (ForcedOff)
            {
                _probed = true;
                _asmName = "(已按 user://guwheel_gzrpow_off.txt 关闭)";
                GD.Print("[GzrPow桥] 已被开关关闭，不复用上游 Power。");
                return;
            }
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (a.IsDynamic) continue;
                    var t = a.GetType(CanaryType, false);
                    if (t is null) continue;
                    _asm = a;
                    _asmName = a.GetName().Name ?? "";
                    _probed = true;
                    GD.Print("[GzrPow桥] 已接上上游程序集：" + _asmName
                             + "（" + (t.Assembly.GetTypesSafe().Count(x => IsPowerClass(x))) + " 个 Power 类）");
                    return;
                }
                catch { /* 单个程序集取类型失败不影响其它 */ }
            }
        }
        catch (Exception e)
        {
            GD.Print("[GzrPow桥] 探测异常（不影响游戏）：" + e.GetType().Name + " " + e.Message);
        }
    }

    private static bool IsPowerClass(Type t)
    {
        try
        {
            return t is { IsClass: true, IsAbstract: false } && typeof(PowerModel).IsAssignableFrom(t);
        }
        catch { return false; }
    }

    private static List<Type> GetTypesSafe(this Assembly a)
    {
        try { return a.GetTypes().ToList(); }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t is not null).Select(t => t!).ToList();
        }
        catch { return new List<Type>(); }
    }

    private static void BuildIndex()
    {
        if (_byShort is not null) return;
        var shortMap = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        var fullMap = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        var asm = _asm;
        if (asm is null) { _byShort = shortMap; _byFull = fullMap; return; }
        foreach (var t in asm.GetTypesSafe())
        {
            if (!IsPowerClass(t)) continue;
            fullMap[t.FullName ?? t.Name] = t;
            // 同名冲突时保留先到的，并记一条日志（上游理论上不会重名）
            if (!shortMap.ContainsKey(t.Name)) shortMap[t.Name] = t;
        }
        _byShort = shortMap;
        _byFull = fullMap;
    }

    /// <summary>按短类名（CaoMangPower）或全名（GuZhenRen.Powers.CaoMangPower）解析上游 Power 类型。</summary>
    internal static Type? ResolvePower(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        Probe();
        if (_asm is null) return null;
        BuildIndex();
        if (_byFull!.TryGetValue(name, out var t1)) return t1;
        if (_byShort!.TryGetValue(name, out var t2)) return t2;
        return null;
    }

    private static void CacheMethods()
    {
        if (_applyOne is not null && _applyMany is not null) return;
        foreach (var m in typeof(PowerCmd).GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if (m.Name != "Apply" || !m.IsGenericMethodDefinition) continue;
            var ps = m.GetParameters();
            if (ps.Length != 6) continue;
            if (ps[1].ParameterType == typeof(Creature)) _applyOne ??= m;
            else if (ps[1].ParameterType == typeof(IEnumerable<Creature>)) _applyMany ??= m;
        }
    }

    /// <summary>把上游 Power 挂到单个目标。amount&lt;0 表示按负层施加。返回是否真的挂上。</summary>
    internal static async Task<bool> ApplyToOneAsync(string powerName, Creature target, decimal amount, Creature? applier)
    {
        var t = ResolvePower(powerName);
        if (t is null || target is null) { WarnOnce(powerName); return false; }
        CacheMethods();
        if (_applyOne is null) return false;
        try
        {
            var mi = _applyOne.MakeGenericMethod(t);
            var task = mi.Invoke(null, new object?[]
            {
                new ThrowingPlayerChoiceContext(), target, amount, applier, null, false
            }) as Task;
            if (task is not null) await task;
            return true;
        }
        catch (Exception e)
        {
            var inner = e is TargetInvocationException tie && tie.InnerException is not null ? tie.InnerException : e;
            WarnOnce(powerName + " ! " + inner.GetType().Name + " " + inner.Message);
            return false;
        }
    }

    /// <summary>目标身上是否已经有这个上游 Power（按类型名比，非泛型，避免拿不到 T）。</summary>
    internal static bool HasPower(Creature target, string powerName)
    {
        try
        {
            var t = ResolvePower(powerName);
            if (t is null || target is null) return false;
            foreach (var p in target.Powers)
            {
                if (p is not null && p.GetType() == t) return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>目标身上这个上游 Power 的层数（没有则 0）。</summary>
    internal static decimal AmountOf(Creature target, string powerName)
    {
        try
        {
            var t = ResolvePower(powerName);
            if (t is null || target is null) return 0m;
            foreach (var p in target.Powers)
            {
                if (p is not null && p.GetType() == t) return p.Amount;
            }
        }
        catch { }
        return 0m;
    }

    private static void WarnOnce(string key)
    {
        if (!Warned.Add(key)) return;
        GD.Print("[GzrPow桥] 取不到上游 Power：" + key + "（上游未装 / 类名改 / 未注册，已跳过，不影响游戏）");
    }

    // ── 实调自测（默认不跑，按需开）──
    //   开法：mods 目录或 user:// 下建 gu_gzrpow_selftest.txt，第一行写上游 Power 短类名（例：DingKongPower）。
    //   作用：战斗开始时给玩家挂 1 层（silent），读回层数，再立刻移除，最后打一行结论。
    //   为什么要有：本桥的「已注册 / 泛型绑定」是静态可证，但公开汇报里要说「真跑过」，
    //   就得有一次真实的 PowerCmd.Apply 落账；默认关闭，避免影响正常游玩。
    private static bool _selfTested;

    internal static void SelfTestFromFile()
    {
        if (_selfTested) return;
        string path = UserFile("gu_gzrpow_selftest.txt");
        if (!System.IO.File.Exists(path)) return;
        string name = "";
        var names = new List<string>();
        try
        {
            foreach (var ln in System.IO.File.ReadAllLines(path))
            {
                var raw = ln.Trim();
                if (raw.Length == 0 || raw.StartsWith("#")) continue;
                // 支持一行多个：`YouLongPower,ZiAiPower`
                foreach (var piece in raw.Split(new[] { ',', '，', ';', '；', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = piece.Trim();
                    if (p.Length > 0 && !names.Contains(p) && names.Count < 32) names.Add(p);
                }
            }
        }
        catch (Exception e)
        {
            GD.Print("[GzrPow桥] 读自测开关失败：" + e.GetType().Name + " " + e.Message);
            return;
        }
        if (names.Count == 0) return;
        name = names[0];
        _selfTested = true;
        _ = SelfTestManyAsync(names);
        _ = name;
    }

    /// <summary>自测开关里可以写多个类名，逐个挂 1 层再摘掉，一次性把多张卡的桥路验通。</summary>
    private static async Task SelfTestManyAsync(List<string> names)
    {
        GD.Print("[GzrPow桥] 自测开始：开关里给了 " + names.Count + " 个类名");
        var report = new List<string>
        {
            "# GzrPow 自测报告 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            "# 口径：对本局玩家挂 1 层该上游 Power → 读回是否挂上、层数多少 → 再移除。"
                + "「调用=成功 挂后=True」才算这条桥真的通。",
        };
        int ok = 0, bad = 0;
        for (int i = 0; i < names.Count; i++)
        {
            string line;
            try { line = await SelfTestAsync(names[i]); }
            catch (Exception e) { line = names[i] + "：异常 " + e.GetType().Name + " " + e.Message; }
            if (line.Contains("调用=成功") && line.Contains("挂后=True")) ok++;
            else bad++;
            report.Add(line);
        }
        report.Add("# 合计 " + names.Count + " 条：通 " + ok + " / 未通 " + bad);
        GD.Print("[GzrPow桥] 自测结束：" + names.Count + " 个类名跑完（通 " + ok + " / 未通 " + bad + "）");
        try
        {
            string path = UserFile("gu_gzrpow_selftest_result.txt");
            System.IO.File.WriteAllLines(path, report);
            GD.Print("[GzrPow桥] 自测报告已写：" + path);
        }
        catch (Exception e)
        {
            GD.Print("[GzrPow桥] 自测报告写失败（无碍）：" + e.GetType().Name + " " + e.Message);
        }
    }

    private static async Task<string> SelfTestAsync(string name)
    {
        try
        {
            Creature? me = null;
            try
            {
                var st = CombatManager.Instance?.DebugOnlyGetState();
                me = st?.Players.Select(p => p?.Creature).FirstOrDefault(c => c is not null);
            }
            catch (Exception e)
            {
                GD.Print("[GzrPow桥] 自测取玩家失败：" + e.GetType().Name + " " + e.Message);
            }
            if (me is null)
            {
                GD.Print("[GzrPow桥] 自测跳过：战斗里拿不到玩家实体。");
                return name + "：跳过（拿不到玩家实体）";
            }
            var t = ResolvePower(name);
            if (t is null)
            {
                GD.Print("[GzrPow桥] 自测失败：解析不到上游类 " + name);
                return name + "：失败（解析不到上游类）";
            }
            bool before = HasPower(me, name);
            bool applied = await ApplyToOneAsync(name, me, 1m, me);
            bool after = HasPower(me, name);
            decimal amt = AmountOf(me, name);
            string line = name + "：调用=" + (applied ? "成功" : "失败")
                          + " 挂前=" + before + " 挂后=" + after + " 层数=" + amt;
            GD.Print("[GzrPow桥] 自测 " + line);
            if (after)
            {
                try
                {
                    // 必须选非泛型 Remove(PowerModel) 重载：PowerCmd 还有一个泛型 Remove<T>(Creature)，
                    // 泛型方法 ContainsGenericParameters=true，late-bound Invoke 会抛 InvalidOperationException，
                    // 导致自测挂上的 Power 摘不掉、残留在玩家身上（开场面板冒出一堆 BUFF）。
                    var mi = typeof(PowerCmd).GetMethods(BindingFlags.Public | BindingFlags.Static)
                        .FirstOrDefault(m => m.Name == "Remove" && !m.IsGenericMethod
                            && m.GetParameters().Length == 1
                            && typeof(PowerModel).IsAssignableFrom(m.GetParameters()[0].ParameterType));
                    var target = me.Powers.FirstOrDefault(p => p is not null && p.GetType() == t);
                    if (mi is not null && target is not null)
                    {
                        await (mi.Invoke(null, new object?[] { target }) as Task ?? Task.CompletedTask);
                        GD.Print("[GzrPow桥] 自测收尾：已移除，剩余层数=" + AmountOf(me, name));
                    }
                }
                catch (Exception e)
                {
                    GD.Print("[GzrPow桥] 自测移除失败（无碍）：" + e.GetType().Name + " " + e.Message);
                }
            }
            return line;
        }
        catch (Exception e)
        {
            GD.Print("[GzrPow桥] 自测异常（无碍）：" + e.GetType().Name + " " + e.Message);
            return name + "：异常 " + e.GetType().Name + " " + e.Message;
        }
    }

    /// <summary>
    /// 一次性对账：上游 Power 类有几个、其中几个已注册进 ModelDb（= 可被 Apply 直接复用）、
    /// 几个没注册（= 真要自己实现才有）。写进日志并落一份 txt，供后续写效果前先查。
    /// </summary>
    internal static void Audit(bool verbose = false)
    {
        try
        {
            Probe();
            if (_asm is null)
            {
                GD.Print("[GzrPow桥] 上游未接上（GuZhenRen.dll 未加载），本次对账跳过。");
                return;
            }
            BuildIndex();
            var upstream = _byShort!.Values.Distinct().ToList();
            var registered = new HashSet<Type>();
            try
            {
                foreach (var m in ModelDb.All)
                {
                    if (m is PowerModel) registered.Add(m.GetType());
                }
            }
            catch (Exception e)
            {
                GD.Print("[GzrPow桥] 读 ModelDb 失败：" + e.GetType().Name + " " + e.Message);
            }
            var ok = upstream.Where(registered.Contains).ToList();
            var no = upstream.Where(t => !registered.Contains(t)).ToList();
            // 干跑绑定：把每个类型试绑到 PowerCmd.Apply<T>（只 MakeGenericMethod，不 Invoke，零副作用），
            // 用来说明「不只是名字对上了，泛型通路也真能成立」。
            int bind = 0;
            CacheMethods();
            if (_applyOne is not null)
            {
                foreach (var t in ok)
                {
                    try { if (_applyOne.MakeGenericMethod(t) is not null) bind++; }
                    catch { }
                }
            }
            GD.Print("[GzrPow桥] 上游 Power 类 " + upstream.Count + " 个：可复用(已注册) " + ok.Count
                     + " / 需自建(未注册) " + no.Count + " / 泛型绑定成功 " + bind + "　程序集=" + _asmName);
            // 名单核对：GuGzrPowNames（生成的常量表）里的每个名字是否都能真解析到类型。
            // 这是把「拼错类名只会在运行时打一行警告」变成「每次开局自证名单与上游同步」的那道闸。
            var miss = new List<string>();
            foreach (var n in GuGzrPowNames.All)
            {
                if (ResolvePower(n) is null) miss.Add(n);
            }
            GD.Print("[GzrPow桥] 名单核对：" + GuGzrPowNames.All.Length + " 条中解析成功 "
                     + (GuGzrPowNames.All.Length - miss.Count) + " 条，未命中 " + miss.Count + " 条"
                     + (miss.Count == 0 ? "（常量表与上游完全同步）" : "（前 10：" + string.Join("、", miss.Take(10)) + "）"));
            var upstreamNames = new HashSet<string>(upstream.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
            var onlyInTable = GuGzrPowNames.All.Where(n => !upstreamNames.Contains(n)).ToList();
            if (onlyInTable.Count > 0)
            {
                GD.Print("[GzrPow桥] 名单里上游已不存在（应重跑 _gen_gzrpow_names.py）：" + string.Join("、", onlyInTable.Take(10)));
            }
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("# 上游 GuZhenRen Power 复用对账　生成 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("# 程序集 " + _asmName + "；上游 Power 类 " + upstream.Count
                          + "；已注册可复用 " + ok.Count + "；未注册 " + no.Count);
            sb.AppendLine("# 口径：可复用 = 该类已在 ModelDb 里（上游 [RegisterPower] 生效），本桥 Apply 直接跑上游代码。");
            sb.AppendLine("# 名单核对：" + GuGzrPowNames.All.Length + " 条常量中未命中 " + miss.Count
                          + (miss.Count > 0 ? "（" + string.Join("、", miss.Take(20)) + "）" : ""));
            sb.AppendLine("复用\t类名");
            foreach (var t in upstream.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
            {
                sb.AppendLine((registered.Contains(t) ? "可复用" : "需自建") + "\t" + t.Name);
            }
            string path = UserFile("gu_gzrpow_audit.txt");
            System.IO.File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(false));
            GD.Print("[GzrPow桥] 对账清单已写：" + path);
            if (verbose)
            {
                if (ok.Count > 0)
                {
                    GD.Print("[GzrPow桥] 可复用示例（前 20）：" + string.Join("、", ok.Take(20).Select(t => t.Name)));
                }
                if (no.Count > 0)
                {
                    GD.Print("[GzrPow桥] 未注册（前 20）：" + string.Join("、", no.Take(20).Select(t => t.Name)));
                }
            }
        }
        catch (Exception e)
        {
            GD.Print("[GzrPow桥] 对账失败（不影响游戏）：" + e.GetType().Name + " " + e.Message);
        }
    }

    // ── 战斗开局兜底对账 ──
    //   为什么还要这一道：主菜单那条路（GuIconAudit.RunOnce → Audit）依赖主菜单 _Ready 与
    //   ModelDb 初始化时序，实测有整整一局一次都没跑出来（R953 首装机局就是这么空掉的）。
    //   战斗开始时 ModelDb 必然已就绪、且这是玩家真在玩的状态，所以在这里补一次「只跑一次」的对账。
    private static bool _combatAudited;

    // ★R963（2026-12-25 17:2x，实机取证）：主菜单那条对账路（GuIconAudit.RunOnce → Audit）
    //   在本次启动里**一行都没打出来**（日志只有 Available 触发的「已接上上游程序集」），
    //   而 `GuColorlessInjectPatch` 这条卡池注入路是每局都真跑的。
    //   所以把「只跑一次的对账」挂到这条已验证会跑的路径上，别再把实机证据押在时序不稳的菜单钩子上。
    private static int _lazyAudited;

    /// <summary>借卡池注入这个「确定会跑」的时机，把上游 Power 对账与名单核对补跑一次。</summary>
    internal static void AuditOnceLazy()
    {
        if (System.Threading.Interlocked.Exchange(ref _lazyAudited, 1) == 1) return;
        try { Audit(verbose: true); }
        catch (Exception e) { GD.Print("[GzrPow桥] 懒对账异常（无碍）：" + e.GetType().Name + " " + e.Message); }
    }

    internal static void EnsureAuditedInCombat()
    {
        if (_combatAudited) return;
        _combatAudited = true;
        try { Audit(verbose: true); }
        catch (Exception e) { GD.Print("[GzrPow桥] 战斗内对账异常（无碍）：" + e.GetType().Name + " " + e.Message); }
    }

    /// <summary>
    /// 把一条「首打」证据同时追加到 user://gu_gzrpow_firstplay.txt。
    /// 为什么不能只打日志：godot.log 每次启动都会被重写，证据过一夜就没了；这个文件是累积的。
    /// </summary>
    internal static void AppendFirstPlay(string line)
    {
        try
        {
            string path = UserFile("gu_gzrpow_firstplay.txt");
            string stamp = DateTime.Now.ToString("MM-dd HH:mm:ss");
            System.IO.File.AppendAllText(path, "[" + stamp + "] " + line + "\n");
        }
        catch { }
    }

    private static string UserFile(string name)
    {
        try { return ProjectSettings.GlobalizePath("user://" + name); }
        catch
        {
            string dir = System.IO.Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "SlayTheSpire2");
            try { System.IO.Directory.CreateDirectory(dir); } catch { }
            return System.IO.Path.Combine(dir, name);
        }
    }
}


// ── 战斗开始信号（自测开关用；默认无开关文件时零开销）──
[HarmonyPatch(typeof(Hook), "BeforeCombatStart")]
public static class GuGzrPowSelfTestPatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        try { GuGzrPowBridge.EnsureAuditedInCombat(); }
        catch (Exception e) { GD.Print("[GzrPow桥] 对账入口异常（无碍）：" + e.GetType().Name + " " + e.Message); }
        try { GuGzrPowBridge.SelfTestFromFile(); }
        catch (Exception e) { GD.Print("[GzrPow桥] 自测入口异常（无碍）：" + e.GetType().Name + " " + e.Message); }
    }
}

