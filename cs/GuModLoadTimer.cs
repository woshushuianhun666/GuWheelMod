#nullable enable
// GuModLoadTimer —— 每个模组「加载花了多少毫秒」的计量表（R1087 · 2026-12-27）
//
// 为什么要它（实测病根）：
//   本机装了 800+ 个模组，`gu_stall.log` 连续几个会话都是「帧号=0/1，阻塞 101~116 秒」，
//   而我们自己的初始化（RitsuLib 自报）只有 4~5 秒。也就是说启动那 100 多秒，
//   绝大部分花在**别人的** dll 加载 / 初始化上，可日志里一个字都没有——只能靠猜。
//
// 做法：
//   · Harmony 前缀/后缀挂在 MegaCrit.Sts2.Core.Modding.ModManager.TryLoadMod(Mod)
//     上，逐个模组量耗时（这是本体唯一的「一个模组 = 一次调用」入口）。
//   · 结果只存在内存里，等游戏跑到第 240 帧（启动基本完成）时统一打一张排行表：
//       [模组计时] TOP 序号 id/名字 毫秒
//     另存一份到 user://gu_modload_times.txt，方便跨会话对比。
//   · 只读不改：前后缀都只记时间，永不替换返回值，永不动本体状态；异常全吞。
//   · 关法：user://gu_perf_off.txt 存在则整体静默（与 GuPerfDiag / GuStartupClock 同口径）。
//
// 读法：
//   表首几名就是"启动凶手"。想快点启动，就在模组设置里把首几名里用不上的关掉；
//   关掉后同一张表应当整体变小——这也是"真修好了"的唯一证据（不是"我感觉快了"）。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuModLoadTimer
{
    private const string Tag = "[模组计时] ";
    private const int DumpFrame = 240;      // 与 GuJitWarmup 的"启动完成"同帧附近
    private const double MinMsToLog = 30;   // 低于此的单条不单独打，只计总数

    private static long _seq;
    private static int _off = -1;
    private static int _dumped;
    private static readonly Dictionary<string, double> _ms = new();
    private static readonly List<string> _order = new();
    private static double _totalMs;
    private static int _count;

    private static bool Off
    {
        get
        {
            if (_off >= 0) return _off == 1;
            bool off = false;
            try { off = File.Exists(ProjectSettings.GlobalizePath("user://gu_perf_off.txt")); } catch { }
            _off = off ? 1 : 0;
            return off;
        }
    }

    /// <summary>前缀：记起始时刻（TryLoadMod 是串行的，一个静态槽就够）。</summary>
    internal static void OnEnter() { try { _seq = Stopwatch.GetTimestamp(); } catch { } }

    /// <summary>后缀：算出这个模组花了多久，落到内存表。</summary>
    internal static void OnExit(Mod? mod)
    {
        try
        {
            if (Off) return;
            long end = Stopwatch.GetTimestamp();
            if (_seq == 0) return;
            double ms = (end - _seq) * 1000.0 / Stopwatch.Frequency;
            _seq = 0;
            if (ms < 0) return;

            string id = "?";
            try
            {
                string? mid = mod?.manifest?.id;
                string? name = mod?.manifest?.name;
                id = !string.IsNullOrEmpty(mid) ? mid! : (name ?? "?");
                if (!string.IsNullOrEmpty(name) && name != id) id = id + "/" + name;
            }
            catch { }
            // 同一个 id 可能被多次调用（extra_dlls / 重试），累加
            if (_ms.TryGetValue(id, out double old)) { _ms[id] = old + ms; }
            else { _ms[id] = ms; _order.Add(id); }
            _totalMs += ms;
            _count++;
            if (ms >= MinMsToLog) GD.Print(Tag + id + " " + ms.ToString("F0") + "ms");
        }
        catch { }
    }

    /// <summary>启动基本完成后打一张排行表（只在第 DumpFrame 帧跑一次）。</summary>
    internal static void MaybeDump(long frameIndex)
    {
        try
        {
            if (frameIndex != DumpFrame) return;
            if (System.Threading.Interlocked.Exchange(ref _dumped, 1) == 1) return;
            if (Off) return;
            if (_order.Count == 0) { GD.Print(Tag + "没有采到任何模组加载时长（可能本体走了别的入口）"); return; }

            var list = new List<KeyValuePair<string, double>>(_order.Count);
            foreach (var k in _order) list.Add(new KeyValuePair<string, double>(k, _ms[k]));
            list.Sort((a, b) => b.Value.CompareTo(a.Value));

            GD.Print(Tag + "共计量 " + _count + " 次加载 / " + list.Count + " 个模组 / 合计 " + _totalMs.ToString("F0") + "ms");
            var sb = new StringBuilder(4096);
            sb.AppendLine("共计量 " + _count + " 次加载 / " + list.Count + " 个模组 / 合计 " + _totalMs.ToString("F0") + "ms");
            int top = Math.Min(25, list.Count);
            for (int i = 0; i < top; i++)
            {
                string line = (i + 1) + ". " + list[i].Key + " " + list[i].Value.ToString("F0") + "ms";
                GD.Print(Tag + line);
                sb.AppendLine(line);
            }
            // 全量落盘，表只打前 25
            for (int i = top; i < list.Count; i++) sb.AppendLine((i + 1) + ". " + list[i].Key + " " + list[i].Value.ToString("F0") + "ms");
            try
            {
                string p = ProjectSettings.GlobalizePath("user://gu_modload_times.txt");
                File.WriteAllText(p, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
        catch { }
    }
}

[HarmonyPatch]
internal static class GuModLoadTimerPatch
{
    [HarmonyPrepare]
    private static bool Prepare()
    {
        try { return AccessTools.Method(typeof(ModManager), "TryLoadMod") != null; }
        catch { return false; }
    }

    [HarmonyTargetMethod]
    private static System.Reflection.MethodBase? Target()
    {
        try { return AccessTools.Method(typeof(ModManager), "TryLoadMod"); }
        catch { return null; }
    }

    private static void Prefix() { GuModLoadTimer.OnEnter(); }

    private static void Postfix(Mod __0)
    {
        try { GuModLoadTimer.OnExit(__0); } catch { }
    }
}
