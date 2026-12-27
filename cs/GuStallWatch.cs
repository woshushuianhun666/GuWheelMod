#nullable enable
// GuStallWatch —— 长帧守望（R935 · 2026-12-25）
//
// 为什么要有它：
//   日志里反复出现 `[卡顿] 加载型长帧 31465 ms | 场景=Game | 托管内存=776MB`、`33428 ms`。
//   GuPerfDiag 是在**帧结束后**才被调用，所以这种巨帧它只能记个总时长——31 秒里到底卡在
//   哪个阶段（本体资源预载 / RitsuLib / 我们自己的初始化 / GC），日志里一个字都没有。
//
// 做法：
//   · 专门开一条后台线程（IsBackground=true，优先级 BelowNormal），每 200ms 看一次主线程有没有动：
//     主线程每帧在 GuPerfDiag.OnFrame 里刷新 GuPerfDiag.PulseMsec。
//   · 一旦脉冲 900ms 不更新 ⇒ 认定主线程被卡住，之后每 1 秒落一行：
//       阻塞=Nms 帧号=F 最近分段=<GuStartupClock.CurrentName> 段内=<ms> 托管内存=..MB GC0=.. 线程=..
//   · 同时写 user://gu_stall.log（UTF-8，逐行 Flush）——主线程彻底卡死时 GD.Print 不保证可见，
//     文件是唯一可靠通道。
//   · 上限 80 行，到顶就静默，绝不让守望本身成为负担。
//   · 关法：user://gu_perf_off.txt 存在 → 整个守望不启动。
//
// 读法：
//   同一个 31 秒长帧里会看到一串「阻塞=1000/2000/…/31000ms」。看「最近分段」什么时候跳、
//   托管内存有没有台阶式增长：
//     · 分段长时间不变 + 内存缓慢涨 ⇒ 卡在该分段之后的那段加载里（多半是本体/资源）
//     · 内存台阶式暴涨 ⇒ 大对象分配/GC
//     · 分段一直在跳 ⇒ 是我们自己的初始化链，直接对号入座去优化那一段

using System;
using System.IO;
using System.Text;
using System.Threading;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuStallWatch
{
    private const string Tag = "[长帧守望] ";
    private const int TickMs = 200;
    private const int StallThresholdMs = 900;   // 低于此视为正常帧（60fps 下 54 帧）
    private const int LogEveryMs = 1000;
    // ★R942：80 → 400。实测教训（2026-12-25）：开局长帧一卡 81 秒，一秒一行就把 80 行配额吃满，
    //   后半个会话再出长帧一个字都不留。400 行约合 6.6 分钟连续阻塞，足够覆盖最坏开局。
    private const int MaxLines = 400;

    // ★R954：加载期（首帧还没到，帧号仍为 0）降频。
    //   实测 2026-12-25 15:0x：本机 843 个模组、261 个工坊条目，首帧要 3.5 分钟以上才到，
    //   这期间每秒一行「阻塞=…」既误导（看着像卡死）又吃光 400 行配额。
    //   帧号==0 时改成每 10 秒一行「加载中」，配额消耗降到 1/10；帧号>0 仍每秒一行。
    private const int LoadingLogEveryMs = 10000;

    // ★R942：首帧计时。以前只知道「卡了多久」，不知道「到底多久没进第一帧」。
    //   现在守望启动即记 t0，主线程第一次推进帧号时打一行「首帧到达」，用一条数把开局长帧量出来。
    private static long _armedAt;
    private static int _firstFrameLogged;

    private static int _started;
    private static int _lines;
    private static string _logPath = "";
    private static readonly object _fileLock = new();

    internal static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        try
        {
            if (File.Exists(ProjectSettings.GlobalizePath("user://gu_perf_off.txt"))) return;
            _logPath = ProjectSettings.GlobalizePath("user://gu_stall.log");
        }
        catch { _logPath = ""; }
        try { _armedAt = System.Environment.TickCount64; } catch { }

        try
        {
            var t = new Thread(Loop)
            {
                IsBackground = true,
                Name = "GuStallWatch",
                Priority = ThreadPriority.BelowNormal,
            };
            t.Start();
            // 武装自证：断言脚本靠这一行确认「守望真的起来了」，不靠"没出问题所以没日志"这种反证。
            GD.Print(Tag + "已武装 阈值=" + StallThresholdMs + "ms 间隔=" + LogEveryMs + "ms 上限=" + MaxLines + "行 落盘=" + (_logPath.Length > 0 ? _logPath : "(仅日志)"));
        }
        catch { }
    }

    private static void Loop()
    {
        long lastPulse = 0;
        long stallStart = 0;
        long lastLog = 0;
        try { Thread.Sleep(500); } catch { }

        while (true)
        {
            try { Thread.Sleep(TickMs); } catch { return; }

            try
            {
                long pulse = GuPerfDiag.PulseMsec;
                long now = System.Environment.TickCount64;

                if (pulse != lastPulse)
                {
                    // ★R942：第一次推进即判定「首帧到达」，把开局到首帧的耗时单独记一条数
                    if (_firstFrameLogged == 0)
                    {
                        long fi = 0;
                        try { fi = GuPerfDiag.FrameIndex; } catch { }
                        if (fi > 0)
                        {
                            _firstFrameLogged = 1;
                            long since = _armedAt > 0 ? now - _armedAt : -1;
                            Emit("首帧到达 距守望启动=" + since + "ms 帧号=" + fi);
                        }
                    }
                    // 主线程动过了：结束上一次阻塞
                    if (stallStart != 0)
                    {
                        long total = now - stallStart;
                        if (total >= StallThresholdMs * 3)   // ≥2.7s 才值得单独报一次结束
                            Emit("长帧结束 共=" + total + "ms 帧号=" + GuPerfDiag.FrameIndex);
                        stallStart = 0;
                        lastLog = 0;
                    }
                    lastPulse = pulse;
                    continue;
                }

                if (stallStart == 0) { stallStart = now; lastLog = 0; continue; }

                long stallMs = now - stallStart;
                if (stallMs < StallThresholdMs) continue;

                // ★R954：帧号 0 = 首帧还没到 = 加载期，按 10 秒节流并换措辞
                long curFrame = 0;
                try { curFrame = GuPerfDiag.FrameIndex; } catch { }
                bool loading = curFrame <= 0;
                long interval = loading ? LoadingLogEveryMs : LogEveryMs;
                if (lastLog != 0 && now - lastLog < interval) continue;

                lastLog = now;
                Emit(BuildLine(stallMs, loading));
            }
            catch { }
        }
    }

    private static string BuildLine(long stallMs, bool loading)
    {
        long frame = 0;
        string phase = "?";
        long phaseMs = 0;
        try { frame = GuPerfDiag.FrameIndex; } catch { }
        try { phase = GuStartupClock.CurrentName; } catch { }
        try { phaseMs = GuStartupClock.LastMarkMs; } catch { }

        long memMb = 0;
        int gc0 = 0, gc1 = 0, gc2 = 0, threads = 0;
        try { memMb = GC.GetTotalMemory(false) / (1024 * 1024); } catch { }
        try { gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2); } catch { }
        try { threads = System.Diagnostics.Process.GetCurrentProcess().Threads.Count; } catch { }

        var sb = new StringBuilder(160);
        sb.Append(Tag);
        // ★R954：加载期用「加载中」措辞，避免被当成运行期卡死
        sb.Append(loading ? "加载中 已等=" : "阻塞=").Append(stallMs).Append("ms");
        sb.Append(" 帧号=").Append(frame);
        sb.Append(" 最近分段=").Append(string.IsNullOrEmpty(phase) ? "(未打点)" : phase);
        sb.Append(" 分段累计=").Append(phaseMs).Append("ms");
        sb.Append(" 托管内存=").Append(memMb).Append("MB");
        sb.Append(" GC=").Append(gc0).Append('/').Append(gc1).Append('/').Append(gc2);
        sb.Append(" 线程=").Append(threads);
        // ★R947：场景名（由主线程写在 GuPerfDiag.SceneName，守望线程只读字符串，不碰 SceneTree）
        try { string sc = GuPerfDiag.SceneName; if (!string.IsNullOrEmpty(sc)) sb.Append(" 场景=").Append(sc); } catch { }
        // ★R1082：卡在哪一步——「阶段」是最近一次 Mark，「链」是同步重活的嵌套调用链。
        //   例：`阶段=主菜单底图已挂上 链=模型自检 > 图标自检@18342ms` ⇒ 图标自检自己跑了 18 秒。
        try
        {
            string mk = GuStallTrace.LastMark;
            if (!string.IsNullOrEmpty(mk))
            {
                sb.Append(" 阶段=").Append(mk);
                string ex = GuStallTrace.LastMarkExtra;
                if (!string.IsNullOrEmpty(ex)) sb.Append('(').Append(ex).Append(')');
            }
            string chain = GuStallTrace.Describe();
            sb.Append(" 链=").Append(string.IsNullOrEmpty(chain) ? "(无标记在做)" : chain);
        }
        catch { }
        return sb.ToString();
    }

    private static void Emit(string line)
    {
        if (_lines >= MaxLines) return;
        _lines++;
        try { GD.Print(line); } catch { }
        if (_logPath.Length == 0) return;
        try
        {
            lock (_fileLock)
            {
                File.AppendAllText(_logPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + System.Environment.NewLine, Encoding.UTF8);
            }
        }
        catch { }
    }
}

