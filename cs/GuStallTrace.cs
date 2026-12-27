#nullable enable
// GuStallTrace —— 长帧「卡在谁身上」的调用链取证（R1082 · 2026-12-27）
//
// 为什么要有它（实测病根）：
//   `gu_stall.log` 能告诉我们「卡了 26.7 秒、帧号 1457」，但说不出一秒里到底停在哪。
//   2026-12-27 03:02:22 那次：`[卡顿] 加载型长帧 26990 ms | 场景=Game | 帧号=1458`，
//   紧接着才是 `Preloading 'Common' assets... count=850` 与 `time_elapsed=7,334ms`，
//   剩下的 ~19 秒是谁的账，日志里一个字都没有。而同窗口 `资源=2372→7374`（+5002）、
//   `纹理=1014MB→1668MB`（+654MB），说明有东西在**一帧里**同步读了一大批图。
//
// 做法（刻意做成"零分配、可被别的线程读"）：
//   · 主线程在重活外面包一层 `using var _ = GuStallTrace.Scope("名字")`，
//     进入时把名字写进固定长度数组（不分配、不锁），退出时深度减一。
//   · 守望线程（GuStallWatch，后台）随时可以读这份数组 → 阻塞那一刻的调用链就抓到了。
//     .NET 里引用赋值是原子的，字符串数组按槽位写不会撕裂，够用。
//   · 另外提供 `Mark("阶段名")`：只记"最近一个阶段"，给没有嵌套关系的线性流程用。
//   · 关法：user://gu_perf_off.txt 存在则整体静默（与 GuPerfDiag / GuStartupClock 同口径）。
//
// 读法：
//   `gu_stall.log` 里 `阻塞=… 阶段=<最近一次 Mark> 链=<a > b > c @1234ms>`，
//   链尾就是阻塞时正在跑的那一层，`@` 后是这一层已经跑了多久。

using System;
using System.IO;
using System.Text;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuStallTrace
{
    private const int Cap = 32;                 // 链深度上限，超了只记省略号
    private static readonly string?[] _names = new string?[Cap];
    private static readonly long[] _at = new long[Cap];
    private static volatile int _depth;
    private static volatile string _lastMark = "";
    private static volatile string _lastMarkExtra = "";
    private static int _off = -1;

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

    /// <summary>最近一次 Mark 的阶段名（给守望线程读，不抛异常）。</summary>
    internal static string LastMark { get { try { return _lastMark; } catch { return ""; } } }

    /// <summary>最近一次 Mark 的附加信息（比如件数/字节数）。</summary>
    internal static string LastMarkExtra { get { try { return _lastMarkExtra; } catch { return ""; } } }

    /// <summary>打一个"阶段"点：只记最近一个，用于线性流程定位。</summary>
    internal static void Mark(string name, string extra = "")
    {
        try
        {
            if (Off) return;
            _lastMark = name ?? "";
            _lastMarkExtra = extra ?? "";
        }
        catch { }
    }

    /// <summary>进入一个重活作用域。用 `using var _ = GuStallTrace.Scope("xxx");`。</summary>
    internal static ScopeToken Scope(string name)
    {
        try
        {
            if (Off) return default;
            int d = _depth;
            if (d < Cap)
            {
                _names[d] = name;
                _at[d] = (long)Time.GetTicksMsec();
                _depth = d + 1;             // 先写内容再抬深度，读方要么看到旧深度、要么看到完整一层
            }
            else
            {
                _depth = Cap;               // 溢出标记：链尾显示 …
            }
        }
        catch { }
        return default;
    }

    internal readonly struct ScopeToken : IDisposable
    {
        public void Dispose()
        {
            try { if (_depth > 0) _depth--; } catch { }
        }
    }

    /// <summary>给守望线程用：把当前调用链拼成一行（不含换行，最坏几十字节）。</summary>
    internal static string Describe()
    {
        try
        {
            int d = _depth;
            if (d <= 0) return "";
            if (d > Cap) d = Cap;
            long now = (long)Time.GetTicksMsec();
            var sb = new StringBuilder(160);
            for (int i = 0; i < d; i++)
            {
                string? n = _names[i];
                if (string.IsNullOrEmpty(n)) continue;
                if (sb.Length > 0) sb.Append(" > ");
                sb.Append(n);
                long at = _at[i];
                if (at > 0 && now >= at) sb.Append('@').Append(now - at).Append("ms");
            }
            if (_depth > Cap) sb.Append(" > …");
            return sb.ToString();
        }
        catch { return ""; }
    }
}
