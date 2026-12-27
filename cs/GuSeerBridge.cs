// GuSeerBridge —— 跨模组反射桥（R624）
//
// 目的：让本模组的怪物能"原样获得"外部异兽模组（seer）怪物的 Power。
//   · 不编译期引用 seer.dll（本工程 csproj 不引它，避免"外部模组没装就编译失败/启动崩"）；
//   · 运行时从 AppDomain 里找已经加载的 seer 程序集，按类名反射取 Power 类型，
//     再反射调 PowerCmd.Apply<T> —— 也就是说**跑的是异兽模组自己的那份代码**，
//     效果和异兽怪物身上挂的一模一样（燃魂巨兽加体力上限、终末大天使闪避……）。
//   · 外部未装 / 类名改了 → 打一行日志 + 返回 false，绝不抛到调用方。
//
// 为什么不用"每条招式都手写一份等价实现"：外部 758 个 Power、512 条招式，
//   手抄会把它们的迭代（作者改数值/改 hook）全部丢失，且必然抄错；
//   反射挂原类 = 永远与外部同步。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSeerBridge
{
    private static bool _probed;
    private static DateTime _lastProbe = DateTime.MinValue;
    private static int _missCount;
    private static Assembly? _asm;
    private static string _asmName = "";
    private static readonly Dictionary<string, Type?> TypeCache = new();
    private static MethodInfo? _applyOne;
    private static MethodInfo? _applyMany;
    private static readonly HashSet<string> _warned = new();

    /// <summary>异兽模组程序集是否可用（一次探测，之后走缓存）。</summary>
    internal static bool Available
    {
        get { Probe(); return _asm is not null; }
    }

    internal static string AssemblyName
    {
        get { Probe(); return _asmName; }
    }

    /// <summary>给原招式通路用：拿到当前生效的那份程序集（可能是自带的，也可能是外部已装的）。</summary>
    internal static Assembly? LoadedAssembly
    {
        get { Probe(); return _asm; }
    }

    /// <summary>强制只用内嵌后备（验证"没装外部模组也能跑"用）：user://guwheel_seer_embed_force.txt 内容为 1。</summary>
    internal static bool ForceEmbed
    {
        get
        {
            try
            {
                foreach (var p in new[]
                {
                    ProjectSettings.GlobalizePath("user://guwheel_seer_embed_force.txt"),
                    System.IO.Path.Combine(OS.GetUserDataDir(), "guwheel_seer_embed_force.txt"),
                })
                {
                    if (string.IsNullOrEmpty(p) || !System.IO.File.Exists(p)) continue;
                    return System.IO.File.ReadAllText(p).Trim() == "1";
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[异兽桥] 读内嵌强制开关失败: " + e.Message);
            }
            return false;
        }
    }

    private static bool _resolveHooked;
    private static bool _dumped;

    /// <summary>诊断：把共享依赖的"版本 / 所在 ALC / 落盘位置"打出来（依赖版本错位是 TypeLoadException 的根因）。</summary>
#if !WORKSHOP_BUILD
    // ★R914 工坊合规：这段诊断代码从未被调用，但会把 AssemblyLoadContext 引用带进元数据，
    //   有被审核扫描器误判 rule 3（运行时加载程序集）的风险，工坊版直接不编。
    private static void DumpDeps()
    {
        if (_dumped) return;
        _dumped = true;
        try
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                var n = a.GetName();
                if (n.Name is null) continue;
                if (!n.Name.StartsWith("STS2-RitsuLib", StringComparison.OrdinalIgnoreCase) && n.Name != "sts2") continue;
                var alc = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(a);
                GD.Print("[异兽桥诊断] " + n.Name + " v" + n.Version + " alc=" + (alc?.Name ?? "-")
                         + " loc=" + (string.IsNullOrEmpty(a.Location) ? "(空)" : a.Location));
            }
        }
        catch { }
    }
#endif

    /// <summary>从嵌入资源起一份自带程序集（不落盘、与外部模组装没装无关）。成功返回 true。</summary>
    private static bool TryLoadEmbedded()
    {
#if WORKSHOP_BUILD
        // ★R863 工坊合规构建：不加载嵌入程序集（MegaCrit rule 3 禁运行时加载 DLL）
        return false;
#else
        if (_asm is not null && _asmName.EndsWith("（内嵌）", StringComparison.Ordinal)) return true;
        try
        {
            // ★关键：内嵌程序集由"外部模组各自的 ALC"加载，它的依赖（STS2-RitsuLib.Runtime 0.6.18 等）
            //   不在默认 ALC 的探测路径里 → 直接 Assembly.Load(byte[]) 会 FileNotFoundException。
            //   这里挂一次性 AssemblyResolve，把请求按**简单名**回指到 AppDomain 里已加载的那一份，
            //   sts2/GodotSharp/RitsuLib 因此保持同一个类型实例（泛型约束不会因跨 ALC 而失效）。
            if (!_resolveHooked)
            {
                _resolveHooked = true;
                AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
                {
                    try
                    {
                        string? want = new AssemblyName(e.Name).Name;
                        if (string.IsNullOrEmpty(want)) return null;

                        // ① 共享核心程序集一律回指"我们正在用的那一份"，否则跨 ALC 的同名类型不兼容
                        //   （症状：TypeLoadException "... does not have an implementation"）。
                        var sts2 = typeof(PowerModel).Assembly;
                        if (string.Equals(sts2.GetName().Name, want, StringComparison.OrdinalIgnoreCase)) return sts2;
                        var godot = typeof(Godot.Node).Assembly;
                        if (string.Equals(godot.GetName().Name, want, StringComparison.OrdinalIgnoreCase)) return godot;

                        // ② RitsuLib 系列：外部程序集编译时对的是 0.6.18，游戏里可能有多份（0.6.18 / 0.6.23 / api-compat）。
                        //    取"版本 >= 0.6.18 且最低"的那份，避免高版本删接口导致的 TypeLoadException
                        //    （症状：Method 'get_Owner' / 'get_Type' does not have an implementation）。
                        if (want.StartsWith("STS2-RitsuLib", StringComparison.OrdinalIgnoreCase))
                        {
                            var min = new Version(0, 6, 18);
                            Assembly? pick = null;
                            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                            {
                                if (!string.Equals(a.GetName().Name, want, StringComparison.OrdinalIgnoreCase)) continue;
                                var v = a.GetName().Version ?? new Version(0, 0);
                                if (v < min) continue;
                                if (pick is null || v < pick.GetName().Version) pick = a;
                            }
                            if (pick is not null) return pick;
                        }

                        // ③ 其余按简单名，取版本最高的那份（多 ALC 常有多份）
                        Assembly? best = null;
                        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            if (!string.Equals(a.GetName().Name, want, StringComparison.OrdinalIgnoreCase)) continue;
                            if (best is null || a.GetName().Version > best.GetName().Version) best = a;
                        }
                        return best;
                    }
                    catch { }
                    return null;
                };
            }

            var self = typeof(GuSeerBridge).Assembly;
            foreach (var res in new[] { "GuWheelMod.Embed.seer.dll", "seer.dll" })
            {
                using var st = self.GetManifestResourceStream(res);
                if (st is null) continue;
                var buf = new byte[st.Length];
                int got = 0;
                while (got < buf.Length)
                {
                    int n = st.Read(buf, got, buf.Length - got);
                    if (n <= 0) break;
                    got += n;
                }
                // ★R627 关键：不能 Assembly.Load(byte[]) —— 那会落进 Default ALC，sts2/RitsuLib 绑定不上，
                //   症状是 TypeLoadException "does not have an implementation"。
                //   正确姿势（与外部 loader 完全一致）：先落盘，再用**我们自己的 ALC** LoadFromAssemblyPath，
                //   这样依赖解析走我们模组那条已经能解析 sts2 / RitsuLib 的链路。
                string tmp = System.IO.Path.Combine(OS.GetUserDataDir(), "guwheel_embed_runtime.dll");
                System.IO.File.WriteAllBytes(tmp, buf);
                var alc = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(typeof(GuSeerBridge).Assembly)
                          ?? System.Runtime.Loader.AssemblyLoadContext.Default;
                var a = alc.LoadFromAssemblyPath(tmp);
                Type? probe = null;
                try { probe = a.GetType("seer.Powers.SeerSoulBurningBeastPower", false); }
                catch (Exception ge) { GD.PrintErr("[异兽桥] GetType 抛错: " + ge.GetType().Name + " " + ge.Message); }
                if (probe is null)
                {
                    // 定位真因：把 LoaderExceptions 前几条打出来（依赖版本绑不上会在这暴露）
                    try
                    {
                        var all = a.GetTypes();
                        GD.PrintErr("[异兽桥] 内嵌程序集类型加载异常：GetTypes 只拿到 " + all.Length + " 个");
                    }
                    catch (ReflectionTypeLoadException rex)
                    {
                        var msg = string.Join(" | ", (rex.LoaderExceptions ?? Array.Empty<Exception>())
                            .Where(x => x is not null).Take(4).Select(x => x!.GetType().Name + ": " + x.Message));
                        GD.PrintErr("[异兽桥] 内嵌程序集依赖装载失败：" + msg);
                    }
                    catch (Exception te) { GD.PrintErr("[异兽桥] GetTypes 抛错: " + te.GetType().Name + " " + te.Message); }
                }
                if (probe is null)
                {
                    GD.PrintErr("[异兽桥] 内嵌资源 " + res + " 不是目标程序集，跳过");
                    continue;
                }
                _asm = a;
                _asmName = (a.GetName().Name ?? "seer") + "（内嵌）";
                GD.Print("[异兽桥] 已启用内嵌后备程序集（" + buf.Length + " B）");
                // 真探针：确认能从自带的这份里解析出具体 Power 类型（只判"程序集非空"是假验证）
                foreach (var nm in new[] { "SeerSoulBurningBeastPower", "SeerEndArchangelPower", "SeerAccuracyPower" })
                {
                    Type? pt = null;
                    try { pt = a.GetType("seer.Powers." + nm, false); } catch { }
                    GD.Print("[异兽桥] 探针 " + nm + " → " + (pt is null ? "解析失败" : "OK " + pt.FullName));
                }
                return true;
            }
            GD.PrintErr("[异兽桥] 嵌入资源里没找到目标程序集");
        }
        catch (Exception e)
        {
            GD.PrintErr("[异兽桥] 内嵌后备加载失败: " + e.GetType().Name + " " + e.Message);
        }
#endif
        return false;
    }

    private static void Probe()
    {
        bool force = ForceEmbed;
        if (_asm is not null && !force) return;
        if (force && _asm is not null && _asmName.EndsWith("（内嵌）", StringComparison.Ordinal)) return;

        // ★R627：默认就优先用**我们自带的那一份**（行为固定、不受玩家装的外部版本影响）；
        //   自带那份起不来时才回退去找 AppDomain / 磁盘上外部已装的。
        //   force=1 时若自带起不来就直接放弃，不再回退（用于"没装外部"的验收）。
        if (_asm is null || force)
        {
            _missCount++;
            if (TryLoadEmbedded())
            {
                GD.Print("[异兽桥] 已接上异兽程序集（" + _asmName + "）· 自带" + (force ? "（强制）" : ""));
                return;
            }
            if (force) { GD.PrintErr("[异兽桥] 自带程序集加载失败，按强制开关不再回退"); return; }
        }

        // 失败也允许重探（外部模组可能比本模组晚加载），5 秒节流避免刷日志。
        if (_probed && (DateTime.UtcNow - _lastProbe).TotalSeconds < 5) return;
        _probed = true;
        _lastProbe = DateTime.UtcNow;
        bool quiet = _missCount++ > 0;   // 第二次起不再重复打"未发现"
        try
        {
            // ① 最可靠：在已加载程序集里找"能解析出 seer.Powers.* 类型"的那个
            //    （外部模组可能由 Loader 从 compat\版本\ 加载，程序集名不一定是 seer）
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (a.GetType("seer.Powers.SeerPowerBase", false) is not null
                        || a.GetType("seer.Powers.SeerSoulBurningBeastPower", false) is not null)
                    {
                        _asm = a;
                        _asmName = a.GetName().Name ?? "";
                        break;
                    }
                }
                catch { }
            }

            // ② 按名兜底
            if (_asm is null)
            {
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string n;
                    try { n = a.GetName().Name ?? ""; } catch { continue; }
                    if (n.Equals("seer", StringComparison.OrdinalIgnoreCase) || n.StartsWith("seer.", StringComparison.OrdinalIgnoreCase))
                    {
                        _asm = a; _asmName = n; break;
                    }
                }
            }

            // ③ 尚未加载：从游戏目录 mods 与 Steam 工坊目录尝试 LoadFrom
            //    ★R863 工坊合规构建：整段禁用（MegaCrit rule 3 禁运行时 LoadFrom 任意 dll）。
            //    外部异兽模组若已由游戏 Loader 加载，走 ①②「已加载程序集」通路即可，不受影响。
#if !WORKSHOP_BUILD
            if (_asm is null)
            {
                var cands = new List<string>();
                void Scan(string root)
                {
                    try
                    {
                        if (string.IsNullOrEmpty(root) || !System.IO.Directory.Exists(root)) return;
                        foreach (var f in System.IO.Directory.GetFiles(root, "seer.dll", System.IO.SearchOption.AllDirectories))
                            cands.Add(f);
                    }
                    catch { }
                }
                Scan(System.IO.Path.Combine(AppContext.BaseDirectory, "mods"));
                Scan(@"E:\Users\15821\Desktop\steamapps\workshop\content\2868840");

                foreach (var c in cands)
                {
                    try
                    {
                        var a = Assembly.LoadFrom(c);
                        if (a.GetType("seer.Powers.SeerPowerBase", false) is not null)
                        {
                            _asm = a; _asmName = a.GetName().Name ?? ""; break;
                        }
                    }
                    catch { }
                }
            }
#endif

            if (_asm is not null)
                GD.Print("[异兽桥] 已接上异兽程序集（" + _asmName + "）");
            else if (!quiet)
                GD.Print("[异兽桥] 暂未发现异兽模组程序集，将在下次使用时重试");
        }
        catch (Exception e)
        {
            if (!quiet) GD.PrintErr("[异兽桥] 探测失败: " + e.Message);
        }
    }

    /// <summary>按类名（"SeerSoulBurningBeastPower" 或全名"seer.Powers.Xxx"）取 Power 类型。</summary>
    internal static Type? ResolvePower(string nameOrFull)
    {
        Probe();
        if (_asm is null || string.IsNullOrWhiteSpace(nameOrFull)) return null;
        if (TypeCache.TryGetValue(nameOrFull, out var cached)) return cached;

        Type? t = null;
        try
        {
            if (nameOrFull.Contains('.'))
                t = _asm.GetType(nameOrFull, false);
            if (t is null)
            {
                t = _asm.GetType("seer.Powers." + nameOrFull, false)
                    ?? _asm.GetType("Seer.Powers." + nameOrFull, false);
            }
            if (t is null)
            {
                // 兜底：全程序集按短名搜一次（缓存结果）
                t = _asm.GetTypes().FirstOrDefault(x =>
                    x.Name == nameOrFull && typeof(PowerModel).IsAssignableFrom(x));
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[异兽桥] 解析 Power 失败 " + nameOrFull + ": " + e.Message);
        }
        if (t is not null && !typeof(PowerModel).IsAssignableFrom(t))
        {
            GD.PrintErr("[异兽桥] " + nameOrFull + " 不是 PowerModel，忽略");
            t = null;
        }
        TypeCache[nameOrFull] = t;
        return t;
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

    /// <summary>把异兽 Power 挂到单个目标（自己或某个敌人）。amount&lt;0 表示按负层施加（破防类）。</summary>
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
            GD.PrintErr("[异兽桥] 挂 " + powerName + " 到目标失败: " + e.GetBaseException().Message);
            return false;
        }
    }

    /// <summary>把异兽 Power 挂到一组成员（给玩家方上状态用）。</summary>
    internal static async Task<bool> ApplyToManyAsync(string powerName, IEnumerable<Creature> targets, decimal amount, Creature? applier)
    {
        var t = ResolvePower(powerName);
        if (t is null || targets is null) { WarnOnce(powerName); return false; }
        var list = targets.Where(c => c is not null && c.IsAlive).ToList();
        if (list.Count == 0) return false;
        CacheMethods();
        if (_applyMany is null) return false;
        try
        {
            var mi = _applyMany.MakeGenericMethod(t);
            var task = mi.Invoke(null, new object?[]
            {
                new ThrowingPlayerChoiceContext(), list, amount, applier, null, false
            }) as Task;
            if (task is not null) await task;
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[异兽桥] 群体挂 " + powerName + " 失败: " + e.GetBaseException().Message);
            return false;
        }
    }

    /// <summary>按名字判断能否解析（数据侧校验用）。</summary>
    internal static bool CanResolve(string powerName) => ResolvePower(powerName) is not null;

    private static void WarnOnce(string name)
    {
        if (!_warned.Add(name)) return;
        GD.PrintErr("[异兽桥] 无法解析 Power：" + name + "（外部模组未装或类名已变），本条跳过");
    }
}
