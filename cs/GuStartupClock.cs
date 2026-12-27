#nullable enable
// GuStartupClock —— 启动分段计时（R930 · 2026-12-25）
//
// 为什么要有它：
//   日志里 `[卡顿] 加载型长帧 31465 ms | 场景=Game` 一直没人认领——31 秒到底花在本体资源预载、
//   RitsuLib 自注册、还是我们自己的初始化上，光看总数分不出来。同段日志里能读到的只有：
//     RitsuLib exclusive self-time total: 3981.8 ms
//     Preloading 'Common' assets... count=1000 vfx=95
//   ⇒ 本体的那两段有它自己的账，我们这一段完全没有账。
//
// 做法（刻意极简，防拖慢启动本身）：
//   · 静态 Stopwatch 从第一次 Mark 起计，之后每次 Mark 打一行 `[启动分段] <名> 累计=xx ms 段内=yy ms`。
//   · 只写日志，不做任何 IO/反射/注册；任何异常自己吞掉。
//   · 用 Interlocked 保证计时起点只取一次；多线程调用安全（预热线程也可打点）。
//   · 关法：user://gu_perf_off.txt 存在则整体静默（与其它性能开关同口径）。
//
// 读法：
//   依次比较「段内」列，谁大就是谁的锅；`累计` 用于看整条启动链的总长。

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuStartupClock
{
    private const string Tag = "[启动分段] ";
    private static readonly Stopwatch _sw = new();
    private static long _startMarked;
    private static long _lastMs;
    private static int _off = -1;

    // ★R935：给「长帧守望」线程读——主线程卡住时，至少能知道卡在哪个分段之后。
    //   只写只读字段，不加锁（字符串引用赋值在 .NET 上是原子的）。
    private static volatile string _currentName = "";
    private static long _lastMarkMs;

    /// <summary>★R935：最近一次打点的分段名（未打点为空串）。</summary>
    internal static string CurrentName => _currentName;

    /// <summary>★R935：最近一次打点时的累计毫秒。</summary>
    internal static long LastMarkMs => Interlocked.Read(ref _lastMarkMs);

    /// <summary>user://gu_perf_off.txt 存在则静默（惰性判断，只做一次）。</summary>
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

    private static void Start()
    {
        if (Interlocked.Exchange(ref _startMarked, 1) == 1) return;
        try { _sw.Start(); } catch { }
        // ★R959：记下「进程已经跑了多久」，好把首帧前的 145 秒切成
        //   「引擎启动 + 读 dll/挂 pck + 前面那些模组」与「我们之后」两截。
        try
        {
            DateTime t0 = Process.GetCurrentProcess().StartTime;
            long proc = (long)(DateTime.Now - t0).TotalMilliseconds;
            if (proc >= 0) Interlocked.Exchange(ref _procElapsedMs, proc);
        }
        catch { }
    }

    private static long _procElapsedMs = -1;

    /// <summary>打一个分段点。name 用中文短语，例如「补丁装完」。</summary>
    internal static void Mark(string name)
    {
        try
        {
            if (Off) return;
            Start();
            long now = _sw.ElapsedMilliseconds;
            long last = Interlocked.Exchange(ref _lastMs, now);
            Interlocked.Exchange(ref _lastMarkMs, now);   // ★R935：给守望线程读
            _currentName = name ?? "";                     // ★R935
            long seg = now - last;
            GD.Print(Tag + name + " 累计=" + now + "ms 段内=" + seg + "ms");
            if (last == 0 && _procElapsedMs >= 0)
                GD.Print(Tag + "★ 进程启动至今=" + _procElapsedMs + "ms（这一段是引擎起窗 + 前面那些模组读 dll/挂 pck，不在我们的分段里）");

            // ★R935：单段超 300ms 立刻单列一行 ★ 警告——翻日志时不必逐段比对，直接看到哪一段肥。
            if (seg >= 300)
            {
                GD.Print(Tag + "★ 超 300ms 段：" + name + " " + seg + "ms");
                Remember(name, seg);
            }
        }
        catch { }
    }

    // ★R935：只留最慢的 5 段（插入排序，零分配；数组固定 8 格）
    private static readonly string[] _topNames = new string[8];
    private static readonly long[] _topMs = new long[8];

    private static void Remember(string name, long ms)
    {
        try
        {
            int n = 0;
            for (int i = 0; i < _topMs.Length; i++) if (_topMs[i] > 0) n++;
            if (n < _topMs.Length && _topMs[n] == 0) { _topNames[n] = name; _topMs[n] = ms; return; }
            // 满了：找最小值替换
            int idx = 0;
            for (int i = 1; i < _topMs.Length; i++) if (_topMs[i] < _topMs[idx]) idx = i;
            if (ms > _topMs[idx]) { _topNames[idx] = name; _topMs[idx] = ms; }
        }
        catch { }
    }

    /// <summary>★R935：启动结束打一张小结——总长 + 最慢几段。一眼看出该动哪。</summary>
    internal static void Summarize()
    {
        try
        {
            if (Off) return;
            long total = _sw.ElapsedMilliseconds;
            var sb = new System.Text.StringBuilder(160);
            sb.Append(Tag).Append("小结 总长=").Append(total).Append("ms 最慢段:");
            for (int k = 0; k < 3; k++)
            {
                long best = -1; int bi = -1;
                for (int i = 0; i < _topMs.Length; i++)
                {
                    if (_topMs[i] > best) { best = _topMs[i]; bi = i; }
                }
                if (bi < 0 || best <= 0) break;
                sb.Append(" 「").Append(_topNames[bi]).Append("」").Append(best).Append("ms");
                _topMs[bi] = 0;   // 取走
            }
            GD.Print(sb.ToString());
        }
        catch { }
    }

    /// <summary>当前累计毫秒（不打印）。</summary>
    internal static long ElapsedMs
    {
        get { try { return _sw.ElapsedMilliseconds; } catch { return 0; } }
    }
}
