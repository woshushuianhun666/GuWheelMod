#nullable enable
// 战斗期资源与运行时优化（R578 · 2026-12-20）
//
// 对应「综合模组优化 / Sts2PerfCompatFix」里被判定"需要自建体系才能搬"的那几条，
// 这里用最小自持实现落地，不依赖它任何代码：
//
//   ① CombatTextureReuse  → 战斗期贴图保活：hook AssetCache.LoadAsset(string)，
//      战斗期间把已加载的 CompressedTexture2D 用 Godot Array 持住，战斗结束整体释放。
//      目的：避免同一张图在战斗里被 GC 释放后反复 ResourceLoader 重载（贴图重建是明显卡顿源）。
//      阈值照原模组：单张 ≤1024×1024、最多 32 张、估算总量 ≤8 MB。
//
//   ② PreloadGcThrottle   → 战斗期 GC 延迟模式：战斗开始把 GCSettings.LatencyMode 设为
//      SustainedLowLatency（推迟 2 代 GC），结束恢复 Interactive。加 60 秒上限，超时自动恢复，
//      避免长战斗把内存顶爆。不主动 GC.Collect。
//
//   ③ CombatPerfTracker / FrameStatsTracker / ClrGcMonitor → 战斗帧统计：
//      战斗期间按帧采样，战斗结束打一行汇总（帧数 / 平均帧时 / 最长帧 / Gen0-2 回收次数）。
//      纯观测，用于验证上面两条到底有没有生效。
//
// 开关：user://gu_perf_off.txt 存在则三条全关（与 GuPerfFix 共用同一个开关）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>战斗期贴图保活 + GC 延迟模式 + 帧统计。</summary>
internal static class GuCombatPerf
{
    private const string Tag = "[战斗优化] ";
    private const int MaxTex = 32;
    private const int MaxTexBytes = 8 * 1024 * 1024;
    private const int MaxSidePx = 1024;
    private static readonly TimeSpan GcModeCap = TimeSpan.FromSeconds(60);

    private static bool Off
    {
        get
        {
            try { return Godot.FileAccess.FileExists("user://" + GuPerfFix.OffFileName); }
            catch { return false; }
        }
    }

    // ── 贴图保活 ──
    private static Godot.Collections.Array? _hold;
    private static readonly HashSet<ulong> Held = new();
    private static int _holdBytes;
    private static int _reused;

    // ── 状态 ──
    private static bool _inCombat;
    private static bool _gcLatched;
    private static DateTime _gcSince;

    /// <summary>★R928：只读给后台预热线程用——战斗中让位，不做新任务。</summary>
    internal static bool InCombat => _inCombat;

    // ── 帧统计 ──
    private static long _frames;
    private static double _sumMs;
    private static double _maxMs;
    private static int _gc0, _gc1, _gc2;

    internal static void BeginCombat()
    {
        if (Off) return;
        EnsureProbe();
        _inCombat = true;
        _frames = 0; _sumMs = 0; _maxMs = 0;
        _gc0 = GC.CollectionCount(0); _gc1 = GC.CollectionCount(1); _gc2 = GC.CollectionCount(2);
        TryLatchGc();
    }

    internal static void EndCombat()
    {
        if (!_inCombat) return;
        _inCombat = false;
        ReleaseTextures();
        ReleaseGc();
        DumpStats();
    }

    /// <summary>由帧补丁每帧调用。</summary>
    internal static void OnFrame(double dtMs)
    {
        if (!_inCombat) return;
        _frames++;
        _sumMs += dtMs;
        if (dtMs > _maxMs) _maxMs = dtMs;
        if (_gcLatched && DateTime.UtcNow - _gcSince > GcModeCap) ReleaseGc();
    }

    // ── 帧探针挂载（沿用 DaoAutoMapBootstrap 的 CallDeferred(AddChild) 范式）──
    private static bool _probeAttached;

    /// <summary>★R860：启动期就挂帧探针（原来只在战斗开始时挂，导致菜单/地图/选牌的长帧一条都看不到）。
    /// 幂等；挂上后每帧都会调用 GuCombatPerf.OnFrame，但 OnFrame/GuPerfDiag 各自有自己的门控。</summary>
    internal static void EnsureProbeAtStartup() => EnsureProbe();

    internal static void EnsureProbe()
    {
        if (_probeAttached) return;
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root is null) return;
            var probe = new GuCombatFrameProbe { Name = "GuCombatFrameProbe" };
            tree.Root.CallDeferred(Node.MethodName.AddChild, probe);
            _probeAttached = true;
            GD.Print(Tag + "帧探针已挂载（自启动起，覆盖菜单/地图/战斗）");
        }
        catch (Exception e) { GD.PrintErr(Tag + "帧探针挂载失败: " + e.Message); }
    }

    // ── ① 贴图保活 ──
    internal static void Observe(string? path, Resource? res)
    {
        if (!_inCombat || Off) return;
        if (path is null || res is not CompressedTexture2D tex) return;
        if (!path.StartsWith("res://", StringComparison.Ordinal)) return;
        if (!GodotObject.IsInstanceValid(tex) || tex.ResourceLocalToScene) return;
        if (tex.ResourcePath != path) return;

        ulong id = tex.GetInstanceId();
        if (Held.Contains(id)) { _reused++; return; }
        if (Held.Count >= MaxTex) return;

        int w = tex.GetWidth(), h = tex.GetHeight();
        if (w <= 0 || h <= 0 || w > MaxSidePx || h > MaxSidePx) return;
        int charge = w * h * 6;
        if (charge <= 0 || _holdBytes + charge > MaxTexBytes) return;
        if (ResourceLoader.GetCachedRef(path) != tex) return;   // 只保"缓存里确实登记着"的那份

        try
        {
            _hold ??= new Godot.Collections.Array();
            Variant v = Variant.From(tex);
            try { _hold.Add(v); } finally { v.Dispose(); }
            Held.Add(id);
            _holdBytes += charge;
        }
        catch (Exception e) { GD.PrintErr(Tag + "贴图保活失败: " + e.Message); }
    }

    private static void ReleaseTextures()
    {
        var hold = _hold;
        _hold = null;
        try
        {
            if (hold is not null)
            {
                hold.Dispose();
                GD.Print(Tag + "贴图保活释放 " + Held.Count + " 张 / " + (_holdBytes / 1024) + " KB（复用命中 " + _reused + " 次）");
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + "贴图释放异常: " + e.Message); }
        Held.Clear();
        _holdBytes = 0;
        _reused = 0;
    }

    // ── ② GC 延迟模式 ──
    private static void TryLatchGc()
    {
        try
        {
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
            _gcLatched = true;
            _gcSince = DateTime.UtcNow;
        }
        catch (Exception e) { GD.PrintErr(Tag + "GC 延迟模式设置失败: " + e.Message); }
    }

    private static void ReleaseGc()
    {
        if (!_gcLatched) return;
        _gcLatched = false;
        try { GCSettings.LatencyMode = GCLatencyMode.Interactive; }
        catch (Exception e) { GD.PrintErr(Tag + "GC 模式恢复失败: " + e.Message); }
    }

    // ── ③ 帧统计 ──
    private static void DumpStats()
    {
        if (_frames <= 0) return;
        GD.Print(Tag + "战斗帧统计 帧数=" + _frames
                 + " 平均=" + (_sumMs / _frames).ToString("F2") + "ms"
                 + " 最长=" + _maxMs.ToString("F2") + "ms"
                 + " GC0=" + (GC.CollectionCount(0) - _gc0)
                 + " GC1=" + (GC.CollectionCount(1) - _gc1)
                 + " GC2=" + (GC.CollectionCount(2) - _gc2));
        // ★R845：文本测量缓存的命中率跟着战斗一起结算，否则这两个计数器永远看不见
        GuPerfFix.DumpLabelStats();
        // ★R860：钩子容量替换点的真实调用次数与平均耗时（证明那段代码真的被走到，不是只"挂上了"）
        GuHookCapacityPatch.DumpStats();
    }
}

// ── 战斗开始/结束 ──
// 注：本体 Hook 没有 AfterCombatStart（编译期确认），用 BeforeCombatStart 作开场信号；
//     Postfix 不接收原方法参数，避免重载签名不匹配。

[HarmonyPatch(typeof(Hook), "BeforeCombatStart")]
public static class GuCombatPerfStartPatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        try { GuCombatPerf.BeginCombat(); }
        catch (Exception e) { GD.PrintErr("[战斗优化] 开始异常: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
public static class GuCombatPerfEndPatch
{
    [HarmonyPostfix]
    public static void Postfix(ICombatState? combatState)
    {
        try { GuCombatPerf.EndCombat(); }
        catch (Exception e) { GD.PrintErr("[战斗优化] 结束异常: " + e.Message); }
    }
}

// ── ① AssetCache.LoadAsset 观察 ──

[HarmonyPatch]
public static class GuCombatTextureObservePatch
{
    private static MethodBase? TargetMethod()
    {
        try
        {
            Type? t = AccessTools.TypeByName("MegaCrit.Sts2.Core.Assets.AssetCache");
            return t?.GetMethod("LoadAsset",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, new[] { typeof(string) }, null);
        }
        catch { return null; }
    }

    [HarmonyPostfix]
    public static void Postfix(string __0, Resource __result)
    {
        try { GuCombatPerf.Observe(__0, __result); }
        catch { }
    }
}

// ── ③ 每帧采样（挂在 SceneTree.process_frame，用 Godot 自己的帧信号，不需要 patch 本体方法）──

public partial class GuCombatFrameProbe : Node
{
    private ulong _lastUsec;

    public override void _Process(double delta)
    {
        try
        {
            ulong now = Time.GetTicksUsec();
            if (_lastUsec != 0)
            {
                double ms = (now - _lastUsec) / 1000.0;
                GuCombatPerf.OnFrame(ms);
                GuPerfDiag.OnFrame(ms);   // ★R845：长帧诊断（自带阈值/冷却/上限，纯观测）
            }
            _lastUsec = now;
        }
        catch { }
    }
}
