#nullable enable
// 性能/兼容补丁复刻（R570 · 2026-12-20）
//
// 来源：创意工坊 3840328728「综合模组优化 / Smoother StS2」（Sts2PerfCompatFix 1.0.0，作者 Marisa666）。
// 该模组共 191 个 .cs，其中约 187 个是给 7 个第三方模组做的**定点兼容适配器**
// （SpirePoker 尖塔扑克 / RegentCardsAnimeRework 摄政卡动画 / ClaudeFool / Merchant2CuteII /
//   GensokyoSpire 幻想乡尖塔 / QuickRestart / CombatSolver），装了那些模组才生效，与我们无关，未搬。
//
// 本文件只复刻两条**与第三方模组无关**的通用优化：
//   ① ExclusiveFullscreen：无边框全屏 → 独占全屏，少一层桌面 DWM 合成（仅 Windows）。
//   ② LabelMetrics：卡牌/提示文本「这行字超没超框」的测量结果按**帧**缓存，
//      同一帧内同 (文本,字体,字号,字距,换行,尺寸) 不重复测量。
//      原模组用 Transpiler 把 MegaLabelHelper.IsTooBig 的调用点整体换掉；这里同样换，但按方法名匹配，不做 IL 指纹校验。
//
// 开关：在 user:// 下建空文件 `gu_perf_off.txt` 可整体关闭这两条。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuPerfFix
{
    internal const string OffFileName = "gu_perf_off.txt";
    private const string Tag = "[性能优化] ";

    internal static bool Disabled
    {
        get
        {
            try
            {
                if (!GuModSettings.PerfMasterEnabled) return true;      // ★R842：设置页/配置台总开关
                return Godot.FileAccess.FileExists("user://" + OffFileName);
            }
            catch { return false; }
        }
    }

    // ───────────────────────── ① 独占全屏 ─────────────────────────

    private static bool _fsTried;
    private static bool _fsFailed;

    internal static void ScheduleExclusiveFullscreen()
    {
        try
        {
            if (_fsTried || _fsFailed || Disabled) return;
            if (!GuModSettings.PerfExclusiveFullscreenEnabled) return;   // ★R842：独占全屏单独可关
            if (!OperatingSystem.IsWindows()) return;
            Callable.From(new Action(ApplyExclusiveFullscreen)).CallDeferred();
        }
        catch (Exception e) { GD.PrintErr(Tag + "独占全屏调度失败: " + e.Message); }
    }

    private static void ApplyExclusiveFullscreen()
    {
        if (_fsTried) return;
        _fsTried = true;
        bool switched = false;
        try
        {
            if (Disabled) return;
            if (DisplayServer.GetName() != "Windows") return;
            if (DisplayServer.WindowGetMode(0) != DisplayServer.WindowMode.Fullscreen) return;   // 只从「无边框全屏」升级
            if (DisplayServer.GetWindowList().Length != 1) return;                                // 多窗口不动

            int screen = DisplayServer.WindowGetCurrentScreen(0);
            Vector2I winSize = DisplayServer.WindowGetSize(0);
            if (screen < 0 || screen >= DisplayServer.GetScreenCount()) return;
            if (winSize.X <= 0 || winSize.Y <= 0) return;
            if (winSize != DisplayServer.ScreenGetSize(screen)) return;                            // 窗口不等于满屏，不动

            switched = true;
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.ExclusiveFullscreen, 0);

            if (DisplayServer.WindowGetMode(0) != DisplayServer.WindowMode.ExclusiveFullscreen)
                throw new InvalidOperationException("独占模式不可用");
            if (DisplayServer.WindowGetCurrentScreen(0) != screen || DisplayServer.WindowGetSize(0) != winSize)
                throw new InvalidOperationException("屏幕或分辨率被改动");

            switched = false;
            GD.Print(Tag + "独占全屏已启用（屏幕 " + screen + " / " + winSize.X + "x" + winSize.Y + "）");
        }
        catch (Exception e)
        {
            if (switched)
            {
                try
                {
                    if (DisplayServer.WindowGetMode(0) != DisplayServer.WindowMode.Fullscreen)
                        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen, 0);
                }
                catch (Exception e2) { GD.PushWarning(Tag + "独占全屏回滚失败: " + e.Message + " / " + e2.Message); }
            }
            _fsFailed = true;
            GD.PushWarning(Tag + "独占全屏本次会话禁用: " + e.Message);
        }
    }

    // ─────────────────── ② Label「超框」测量：同帧缓存 ───────────────────

    private struct Slot
    {
        internal ulong Frame;
        internal ulong Font;
        internal string? Text;
        internal Vector2 Size;
        internal int Px;
        internal float Spacing;
        internal bool Wrap;
        internal bool Result;
    }

    private static readonly Slot[] Slots = new Slot[2048];   // 2 的幂，取低位散列
    private static int _seen;
    private static int _hit;

    /// <summary>
    /// 与 MegaLabelHelper.IsTooBig 同签名，命中则直接返回本帧上一次的结论。
    /// 正确性依据：同一渲染帧内字体与渲染设置不变，同参数测量结果必然相同。
    /// </summary>
    public static bool TooBigCached(TextParagraph scratch, string text, Font font, int px, float spacing, bool wrap, Vector2 size)
    {
        if (text is null || text.Length > 160 || font is null)
            return MegaLabelHelper.IsTooBig(scratch, text, font, px, spacing, wrap, size);

        ulong fontId = font.GetInstanceId();
        ulong frame = Engine.GetProcessFrames();
        int h = HashCode.Combine(text, fontId, px, spacing, wrap, size) & (Slots.Length - 1);
        ref Slot s = ref Slots[h];

        if (s.Frame == frame && s.Font == fontId && s.Px == px && s.Spacing == spacing && s.Wrap == wrap
            && s.Size == size && string.Equals(s.Text, text, StringComparison.Ordinal))
        {
            _hit++;
            return s.Result;
        }

        bool r = MegaLabelHelper.IsTooBig(scratch, text, font, px, spacing, wrap, size);
        s.Frame = frame; s.Font = fontId; s.Text = text; s.Px = px; s.Spacing = spacing; s.Wrap = wrap; s.Size = size; s.Result = r;
        _seen++;
        return r;
    }

    internal static void DumpLabelStats()
    {
        if (_seen == 0 && _hit == 0) return;
        GD.Print(Tag + "文本测量 测量=" + _seen + " 复用=" + _hit);
    }
}

// ───────────────────────── 补丁 ─────────────────────────

/// <summary>NGame.ApplyDisplaySettings() 之后尝试切独占全屏（与本体设置项一致，改分辨率/全屏也会再走一次）。</summary>
[HarmonyPatch]
public static class GuExclusiveFullscreenPatch
{
    private static MethodBase? TargetMethod()
    {
        try
        {
            Type? t = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.NGame");
            return t?.GetMethod("ApplyDisplaySettings",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, Type.EmptyTypes, null);
        }
        catch { return null; }
    }

    [HarmonyPostfix]
    public static void Postfix()
    {
        // ★R860：这是一个必定在主线程、且游戏已成型时才走到的早期入口，顺手把帧探针挂上，
        //   这样长帧诊断从主菜单起就有效（模组初始化时 SceneTree.Root 往往还没就绪）。
        try { GuCombatPerf.EnsureProbeAtStartup(); } catch { }
        GuPerfFix.ScheduleExclusiveFullscreen();
    }
}

/// <summary>MegaLabel.AdjustFontSize() 里的 IsTooBig 调用换成同帧缓存版。</summary>
[HarmonyPatch]
public static class GuLabelMetricsPatch
{
    private static MethodBase? TargetMethod()
    {
        try
        {
            // ★R845：不再用 AccessTools.TypeByName 撞运气（它会拿到第一个同名类型，可能根本是别的程序集里的副本，
            //   那一份 AdjustFontSize 里没有 IsTooBig 调用，于是"替换 0 处"）。这里显式优先取 sts2.dll 里的类型。
            Type? t = null;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type? cand = null;
                try { cand = asm.GetType("MegaCrit.Sts2.addons.mega_text.MegaLabel", false); } catch { }
                if (cand is null) continue;
                if (string.Equals(asm.GetName().Name, "sts2", StringComparison.OrdinalIgnoreCase)) { t = cand; break; }
                t ??= cand;
            }
            return t?.GetMethod("AdjustFontSize",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, Type.EmptyTypes, null);
        }
        catch { return null; }
    }

    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo? repl = AccessTools.Method(typeof(GuPerfFix), nameof(GuPerfFix.TooBigCached));
        var outp = new List<CodeInstruction>();
        int swapped = 0;
        foreach (CodeInstruction ins in instructions)
        {
            if (repl is not null
                && ins.opcode == OpCodes.Call
                && ins.operand is MethodInfo mi
                && mi.Name == "IsTooBig"
                // ★R845：不再死认 DeclaringType 名字（本体换命名就全废），改按签名认：
                //   7 个参数、首参 TextParagraph —— 与 TooBigCached 完全同形才能安全顶替。
                && mi.GetParameters().Length == 7
                && mi.GetParameters()[0].ParameterType.Name == "TextParagraph")
            {
                var neo = new CodeInstruction(OpCodes.Call, repl);
                neo.labels.AddRange(ins.labels);
                neo.blocks.AddRange(ins.blocks);
                outp.Add(neo);
                swapped++;
                continue;
            }
            outp.Add(ins);
        }
        GD.Print("[性能优化] 文本测量缓存挂载点替换 " + swapped + " 处");
        if (swapped == 0)
        {
            // ★R845：命中 0 处时把现场打出来，别再靠猜
            try
            {
                var sb = new System.Text.StringBuilder("[性能优化] 未命中现场: ");
                int shown = 0;
                foreach (CodeInstruction ins in outp)
                {
                    if (ins.operand is MethodInfo m2 && m2.Name == "IsTooBig")
                    {
                        sb.Append("[").Append(m2.DeclaringType?.FullName).Append(".IsTooBig/参数")
                          .Append(m2.GetParameters().Length).Append("/opcode=").Append(ins.opcode.Name).Append("] ");
                        if (++shown >= 4) break;
                    }
                }
                if (shown == 0) sb.Append("整段里没有 IsTooBig 调用（本体可能换了测量入口）");
                GD.Print(sb.ToString());
            }
            catch { }
        }
        return outp;
    }
}
