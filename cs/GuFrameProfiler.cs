// 蛊界·每帧自耗测量（R866 新增）
//
// ── 为什么要有它 ──
// R860 用外部帧探针拿到了"整帧有多慢"（60 秒窗口平均 55.9 ms、>100ms 40 帧），
// 但分不清慢在**渲染/引擎**还是慢在**我们自己的每帧代码**。没有这个区分，
// 下一步就只能靠猜（改一堆地方，靠体感判断有没有变好），这正是要避免的。
//
// 做法：把本模组所有会每帧跑的 _Process / _Draw 出口用 Stopwatch 时间戳包起来，
// 每 60 秒把「各点位累计耗时 / 调用次数 / 单次峰值」按总耗时排序打一行日志。
//   · 总耗时占比高 ⇒ 是我们自己拖的，直接优化那个点位；
//   · 全部点位加起来远小于整帧 ⇒ 慢在引擎/资源/GPU，不该继续在 C# 里找。
//
// 开销：Stopwatch.GetTimestamp() 是 ~20ns 级，每帧每点位两次，可忽略；
//       汇总每 60 秒一次，且只在前 240 次（4 小时）内打印，之后自动静音。
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuFrameProfiler
{
    private sealed class Stat
    {
        internal double TotalMs;
        internal int Count;
        internal double MaxMs;
    }

    private const long WindowMs = 60000;
    private const int MaxPrints = 240;      // 4 小时后不再打印，避免长跑日志膨胀

    private static readonly Dictionary<string, Stat> _m = new(StringComparer.Ordinal);
    private static long _winStart = Stopwatch.GetTimestamp();
    private static int _prints;

    /// <summary>开始计时；返回 0 表示未启用（调用方不必分支）。</summary>
    internal static long B() => Stopwatch.GetTimestamp();

    /// <summary>结束计时并累加到 key。t0 为 0 时直接返回。</summary>
    internal static void E(string key, long t0)
    {
        if (t0 == 0) return;
        long t1 = Stopwatch.GetTimestamp();
        if (t1 <= t0) return;
        double ms = (t1 - t0) * 1000.0 / Stopwatch.Frequency;

        if (_m.TryGetValue(key, out var s))
        {
            s.TotalMs += ms;
            s.Count++;
            if (ms > s.MaxMs) s.MaxMs = ms;
        }
        else
        {
            _m[key] = new Stat { TotalMs = ms, Count = 1, MaxMs = ms };
        }
    }

    /// <summary>每帧调一次（由帧探针驱动）。到点就打一行并按总耗时排序。</summary>
    internal static void MaybeFlush()
    {
        try
        {
            if (_prints >= MaxPrints) { _m.Clear(); return; }
            long now = Stopwatch.GetTimestamp();
            double elapsedMs = (now - _winStart) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs < WindowMs) return;

            if (_m.Count == 0)
            {
                // ★R867：一个窗口没有任何采样，也要留一行证据——
                //   否则日志里"没有 [自耗]"既可能是点位没跑，也可能是代码没生效，无法区分。
                GD.Print("[自耗] 60s 无采样（当前界面没有法阵/阵图/HUD 在跑；帧统计仍正常）");
                _prints++;
                _winStart = now;
                return;
            }

            var list = new List<KeyValuePair<string, Stat>>(_m);
            list.Sort((a, b) => b.Value.TotalMs.CompareTo(a.Value.TotalMs));

            var sb = new StringBuilder(256);
            sb.Append("[自耗] 60s 本模组每帧代码耗时 TOP");
            int n = Math.Min(8, list.Count);
            double grand = 0;
            foreach (var kv in list) grand += kv.Value.TotalMs;

            for (int i = 0; i < n; i++)
            {
                var kv = list[i];
                sb.Append(" | ").Append(kv.Key)
                  .Append(' ').Append(kv.Value.TotalMs.ToString("F0")).Append("ms")
                  .Append('/').Append(kv.Value.Count).Append("次 均")
                  .Append((kv.Value.TotalMs / Math.Max(1, kv.Value.Count)).ToString("F2"))
                  .Append("ms 峰").Append(kv.Value.MaxMs.ToString("F1"));
            }
            sb.Append(" | 合计 ").Append(grand.ToString("F0")).Append("ms");

            // ★R866：把同一窗口的"整帧总时长"一并打出来 ⇒ 一眼判断该继续优化自己还是转向引擎/资源。
            try
            {
                GuPerfDiag.WindowSnapshot(out int frames, out double frameSumMs, out _);
                if (frames > 0 && frameSumMs > 0)
                {
                    double pct = grand / frameSumMs * 100.0;
                    sb.Append(" | 整帧 ").Append(frames).Append("帧 ")
                      .Append(frameSumMs.ToString("F0")).Append("ms 本模组占")
                      .Append(pct.ToString("F1")).Append('%');
                }
            }
            catch { }

            GD.Print(sb.ToString());
            _prints++;
            _m.Clear();
            _winStart = now;
        }
        catch { }
    }
}
