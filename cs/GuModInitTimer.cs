#nullable enable
// GuModInitTimer —— 各模组 Initialize 计时（R945 · 2026-12-25）＋ 整包装载计时（R951）
//
// 为什么要有它（证据链）：
//   长帧守望连续 6 个会话都是「帧号=0，阻塞 81~185 秒」，而我方初始化只要 9 秒左右。
//   2026-12-25 13:36 对卡住的进程抓了全量托管栈（dotnet-dump，3.5GB dump），
//   主线程栈顶是：
//        seer.ModInitializer.Initialize()
//          → HarmonyLib.PatchClassProcessor.Patch()
//          → PatchFunctions.UpdateWrapper → PatchTools.DetourMethod
//          → MonoMod.Core ... CompileMethod → RuntimeHelpers.CompileMethod
//          → 外层 MegaCrit.Sts2.Core.Modding.ModManager.CallModInitializer / TryLoadMod
//   即：开局巨帧是**别的模组**在自己的 Initialize 里批量装 Harmony 补丁，
//   每个补丁都要 MonoMod 现场 JIT 编译一个 detour 壳子，一个接一个串行编译。
//
//   单点栈说明"那一刻"卡在哪，不说明各模组各占多少秒。所以本轮加这个计时器：
//   把 ModManager.CallModInitializer(Type) 包一层，逐模组打「开始 / 结束 + 用时」。
//
//   R948 装机后（14:19 那一局）拿到真账：27 个模组合计 32,766ms，
//   唯一 ★超3秒 的是 ExampleMod 22,473ms；seer.Loader 只有 1,037ms。
//   ⇒「单点栈 ≠ 总账」，这个计时器要长期留着。
//
//   R951：只量 Initialize 会漏掉「读程序集 + 挂 pck」的成本（大 pck 很可能就是
//   130 秒里剩下的那截）。所以再把 ModManager.TryLoadMod 包一层，逐模组打
//   「装载总 = Initialize + 读包/挂载」三分账。
//
// 注意：
//   · 本计时器只覆盖**我方 Initialize 返回之后**才初始化的模组（本体按顺序逐个调用）。
//     我方自己的耗时由 GuStartupClock 单独记，两者互补。
//   · 只读、纯日志，不改任何行为；异常一律吞掉并记一行。
//   · 关法：user://gu_perf_off.txt 存在 ⇒ 不安装。

using System;
using System.Diagnostics;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuModInitTimer
{
    private const string Tag = "[模组初始化计时] ";
    private static readonly Stopwatch Sw = new();
    private static string _curAsm = "";
    private static string _curType = "";
    private static int _seq;
    private static long _allStart;

    // ★R951：逐个模组的「整包装载」计时（含读程序集 / 挂 pck / 跑 Initialize）
    private static long _loadT0;
    private static long _initSum;
    private static int _loadSeq;
    private static readonly string[] NameKeys = { "Name", "Id", "ModId", "DisplayName", "FolderName" };
    private static string _curModName = "";

    internal static void Install(Harmony harmony)
    {
        try
        {
            // user://gu_perf_off.txt 总开关（与性能层其它件一致）
            try
            {
                string off = ProjectSettings.GlobalizePath("user://gu_perf_off.txt");
                if (!string.IsNullOrEmpty(off) && System.IO.File.Exists(off))
                {
                    GD.Print(Tag + "gu_perf_off.txt 存在，跳过安装");
                    return;
                }
            }
            catch { }

            MethodInfo? m = typeof(ModManager).GetMethod(
                "CallModInitializer",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null)
            {
                GD.Print(Tag + "找不到 ModManager.CallModInitializer，跳过");
                return;
            }

            MethodInfo pre = typeof(GuModInitTimer).GetMethod(nameof(Pre), BindingFlags.Static | BindingFlags.NonPublic)!;
            MethodInfo post = typeof(GuModInitTimer).GetMethod(nameof(Post), BindingFlags.Static | BindingFlags.NonPublic)!;
            harmony.Patch(m, new HarmonyMethod(pre), new HarmonyMethod(post));

            // ★R951：再挂一层 TryLoadMod —— 它包含「读程序集 + 挂 pck + 调 Initialize」三件事，
            //   只量 Initialize 会漏掉大 pck 的挂载成本（这正是 130 秒里剩下的那截）。
            MethodInfo? tl = typeof(ModManager).GetMethod(
                "TryLoadMod",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tl != null)
            {
                MethodInfo pre2 = typeof(GuModInitTimer).GetMethod(nameof(Pre2), BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo post2 = typeof(GuModInitTimer).GetMethod(nameof(Post2), BindingFlags.Static | BindingFlags.NonPublic)!;
                harmony.Patch(tl, new HarmonyMethod(pre2), new HarmonyMethod(post2));
                GD.Print(Tag + "已武装：逐个模组 Initialize 计时 + 整包装载计时");
            }
            else
            {
                GD.Print(Tag + "找不到 ModManager.TryLoadMod，只量 Initialize");
            }

            _allStart = System.Environment.TickCount64;
        }
        catch (Exception ex)
        {
            GD.Print(Tag + "安装失败（不影响本体）: " + ex.Message);
        }
    }

    private static void Pre(Type initializerType)
    {
        try
        {
            _seq++;
            _curType = initializerType?.Name ?? "?";
            _curAsm = initializerType?.Assembly.GetName().Name ?? "?";
            Sw.Restart();
            GD.Print(Tag + "▶ #" + _seq + " " + _curAsm + " :: " + _curType);
        }
        catch { }
    }

    private static void Post(Type initializerType, bool __result)
    {
        try
        {
            Sw.Stop();
            long ms = Sw.ElapsedMilliseconds;
            _initSum += ms;                       // ★R951：给外层 TryLoadMod 用
            long all = _allStart > 0 ? System.Environment.TickCount64 - _allStart : -1L;
            string lvl = ms >= 3000 ? "  ★超3秒" : (ms >= 800 ? "  !超800ms" : "");
            GD.Print(Tag + "⏹ #" + _seq + " " + _curAsm + " 用时=" + ms + "ms ok=" + __result
                     + " 累计=" + all + "ms" + lvl);
        }
        catch { }
    }

    // ★R951：整包装载计时（TryLoadMod 外层）
    private static void Pre2(object mod)
    {
        try
        {
            _loadSeq++;
            _loadT0 = System.Environment.TickCount64;
            _initSum = 0;
            _curModName = ModNameOf(mod);
        }
        catch { }
    }

    private static void Post2(object mod)
    {
        try
        {
            long total = _loadT0 > 0 ? System.Environment.TickCount64 - _loadT0 : -1L;
            long other = total >= 0 ? total - _initSum : -1L;
            string lvl = total >= 3000 ? "  ★超3秒" : "";
            GD.Print(Tag + "⧗ #" + _loadSeq + " " + _curModName + " 装载总=" + total
                     + "ms（Initialize=" + _initSum + "ms，读包+挂载=" + other + "ms）" + lvl);
        }
        catch { }
    }

    private static string ModNameOf(object? mod)
    {
        if (mod == null) return "?";
        try
        {
            Type t = mod.GetType();
            // ★R964：本体 Mod 类型没有 Name 属性（实测 ⧗ 全是 "Mod"），名字在
            //   `public ModManifest? manifest` 字段里；再不行用 path 的末级目录名。
            object? manifest = null;
            try
            {
                FieldInfo? fi = t.GetField("manifest", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fi != null) manifest = fi.GetValue(mod);
                else
                {
                    PropertyInfo? pi = t.GetProperty("manifest", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (pi != null) manifest = pi.GetValue(mod);
                }
            }
            catch { }
            if (manifest != null)
            {
                Type mt = manifest.GetType();
                foreach (string k in NameKeys)
                {
                    try
                    {
                        PropertyInfo? pi = mt.GetProperty(k, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (pi != null && pi.PropertyType == typeof(string) && pi.GetValue(manifest) is string s1 && s1.Length > 0) return s1;
                        FieldInfo? fi2 = mt.GetField(k, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (fi2 != null && fi2.FieldType == typeof(string) && fi2.GetValue(manifest) is string s2 && s2.Length > 0) return s2;
                    }
                    catch { }
                }
            }
            foreach (string k in NameKeys)
            {
                PropertyInfo? pi = t.GetProperty(k, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (pi == null || pi.PropertyType != typeof(string)) continue;
                if (pi.GetValue(mod) is string s && s.Length > 0) return s;
            }
            try
            {
                FieldInfo? pf = t.GetField("path", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (pf != null && pf.GetValue(mod) is string p && p.Length > 0)
                {
                    string leaf = System.IO.Path.GetFileName(p.TrimEnd('\\', '/'));
                    if (leaf.Length > 0) return leaf;
                }
            }
            catch { }
            return t.Name;
        }
        catch { return "?"; }
    }
}
