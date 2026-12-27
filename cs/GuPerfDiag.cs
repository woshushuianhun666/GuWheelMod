#nullable enable
// GuPerfDiag —— 长帧（卡顿）轻量诊断（R845）
//
// 对应「更流畅的杀戮尖塔2」里的「崩溃诊断 / 卡顿日志」这一类**纯观测**项。
// 目的只有一个：出问题时能在 godot.log 里看到「哪一帧卡了多久、当时在哪个场景」，
// 而不是靠玩家口述。设计上刻意做得极轻、极力不刷屏：
//
//   · 阈值 120 ms（60fps 下 7 帧以上），低于此一律不记；
//   · 启动后前 300 帧（加载资源、编译着色器）不记，避免开局一大片假报警；
//   · 单帧 > 3000 ms 按「加载/切场景」处理，只记一行且不计入卡顿计数；
//   · 同一条日志冷却 5 秒，整局最多 60 条，写满即停（不再产生任何 IO）；
//   · 只读，不改任何游戏状态；异常一律吞掉，绝不因为诊断把游戏搞崩。
//
// 日志标签：[卡顿]
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar
{
    internal static class GuPerfDiag
    {
        private const string Tag = "[卡顿] ";
        private const double ThresholdMs = 120.0;
        private const double LoadFrameMs = 800.0;   // ★R927：3000→800。实测启动有 2 帧 ≥3000ms、另有 2199ms 一帧，
                                                    //   而 3000 的阈值把它们全漏掉了（日志里只剩"最长=2199ms"这一半证据）。
                                                    //   降到 800：加载型巨帧会各自单独成行（场景 + 内存 + 第几次），
                                                    //   并且仍从平均帧时里剔除，不会污染 60 秒均值。
        private const int WarmupFrames = 300;
        private const int MaxLines = 60;
        private const long CooldownMs = 5000;

        private static int _frames;
        private static int _lines;
        private static long _lastLogTicks;
        private static long _totalMs;
        private static int _totalHits;

        // ── ★R860：60 秒滚动窗口帧统计（给「更流畅」做前后对比用的量化指标）──
        private const long WindowMs = 60000;
        private static long _winStartTicks;
        private static int _winFrames;
        private static double _winSumMs;
        private static double _winMaxMs;
        private static int _over17, _over33, _over50, _over100;

        /// <summary>★R884：最近一帧的帧间隔（ms），供装饰层降频判断用。</summary>
        internal static double LastFrameMs { get; private set; }

        /// <summary>★R884：帧序号（每帧 +1），供装饰层按"帧"而不是按"调用次数"降半频。</summary>
        internal static long FrameIndex { get; private set; }

        /// <summary>★R935：主线程心跳（每帧刷一次 Time.GetTicksMsec）。
        /// 后台守望线程 GuStallWatch 只看这一位是否在动——不动就是主线程被卡住了。</summary>
        internal static long PulseMsec;

    // ★R947：当前场景名（主线程每 16 帧刷一次；给长帧守望线程读，避免它自己去碰 SceneTree）
    internal static volatile string SceneName = "";

        /// <summary>★R866：把当前 60 秒窗口的帧数/累计帧时/加载型帧数暴露给自耗榜，用来算"本模组占整帧多少"。</summary>
        internal static void WindowSnapshot(out int frames, out double sumMs, out int loads)
        {
            frames = _winFrames;
            sumMs = _winSumMs;
            loads = _winLoad;
        }

        // ── ★R867：解除帧率锁（诊断用设置项）──────────────────────────────
        // 每 2 秒（约 120 帧）看一次设置，状态变了才动手，避免每帧碰引擎 API。
        // 开：vsync 关 + MaxFps 归 0；关：vsync 恢复 Enabled。
        private static int _unlockTick;
        private static int _unlockApplied = -1;   // -1 未知 / 0 未解 / 1 已解
        private static string _unlockLast = "";

        private static void MaybeApplyUnlock()
        {
            try
            {
                if ((++_unlockTick % 120) != 0) return;

                bool want = false;
                string err = "";
                try { want = GuModSettings.PerfUnlock; } catch (Exception e) { err = e.GetType().Name; }

                int state = want ? 1 : 0;
                if (state != _unlockApplied)
                {
                    if (want)
                    {
                        try { DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); }
                        catch (Exception e) { err = e.GetType().Name; }
                        try { Engine.MaxFps = 0; } catch { }
                        _unlockApplied = 1;
                        _unlockLast = "已关闭 vsync 并把帧率上限归 0（会撕裂，属预期）";
                    }
                    else
                    {
                        if (_unlockApplied == 1)
                        {
                            try { DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Enabled); } catch { }
                            _unlockLast = "已恢复 vsync";
                        }
                        _unlockApplied = 0;
                    }
                    if (_unlockLast.Length > 0)
                        GD.Print("[性能] 解除帧率锁：" + _unlockLast + (err.Length > 0 ? "（部分失败：" + err + "）" : ""));
                }
            }
            catch { }
        }

        internal static void OnFrame(double ms)
        {
            try
            {
                LastFrameMs = ms;               // ★R884：给装饰层降频用（GuFramePace）
                FrameIndex++;                   // ★R884：帧序号
                PulseMsec = (long)Time.GetTicksMsec();   // ★R935：给长帧守望线程的心跳
                if ((FrameIndex & 15) == 0) { try { var _cs = ((SceneTree)Engine.GetMainLoop())?.CurrentScene; SceneName = (_cs != null && GodotObject.IsInstanceValid(_cs)) ? _cs.Name.ToString() : ""; } catch { } }   // ★R947：场景名，供长帧归因
                if (FrameIndex == 240) { try { GuJitWarmup.NotifyStartupDone(); } catch { } }   // ★R928：启动完成再开热
                GuModLoadTimer.MaybeDump(FrameIndex);   // ★R1087：启动基本完成时打「每个模组加载耗时」排行
                RollWindow(ms);
                GuFrameProfiler.MaybeFlush();   // ★R866：本模组自身的每帧耗时榜（60 秒一行）
                MaybeApplyUnlock();             // ★R867：「解除帧率锁」开关落地
                GuPerfProbe.OnFrame(ms);        // ★R926：自动帧率探针（启动约 60 秒后做一次对照）
                GuWheelMod.GuIconDiskFallback.ProbeSeerIcons();   // ★R1121b：遗物图标探针（自带门控，跑成功一次即停）
                // ★R927：加载型巨帧优先于预热窗口——实测 2 帧 ≥3000ms 全落在前 300 帧里，
                //   原逻辑直接 return，等于把最该看的证据吞掉了。现在加载型照记（带「启动期」标记）。
                bool isLoad = ms >= LoadFrameMs;
                if (_frames < WarmupFrames) { _frames++; if (!isLoad) return; }
                else _frames++;
                if (_lines >= MaxLines) return;
                if (ms < ThresholdMs) return;

                long now = (long)Time.GetTicksMsec();
                if (!isLoad && now - _lastLogTicks < CooldownMs) return;
                _lastLogTicks = now;

                string scene = "?";
                try { scene = Engine.GetMainLoop() as SceneTree is { CurrentScene: { } cs } ? cs.Name : "?"; }
                catch { }

                long memMb = GC.GetTotalMemory(false) / (1024 * 1024);
                int gc0 = GC.CollectionCount(0);
                if (isLoad)
                {
                    // ★R927：带上「第几帧」和 GC 次数——启动期巨帧要分清是「资源加载」还是「托管堆 GC」。
                    // ★R935：再带上最近一个启动分段名——31 秒那帧结束时会立刻告诉我们它落在哪一段之后。
                    string seg = "";
                    try { seg = GuStartupClock.CurrentName; } catch { }
                    GD.Print(Tag + $"加载型长帧 {ms:F0} ms | 场景={scene} | 托管内存={memMb}MB | 帧号={_frames} GC0={gc0}"
                             + (string.IsNullOrEmpty(seg) ? "" : " | 之前分段=" + seg + "(" + GuStartupClock.LastMarkMs + "ms)"));
                }
                else
                {
                    _totalHits++;
                    _totalMs += (long)ms;
                    GD.Print(Tag + $"长帧 {ms:F0} ms | 场景={scene} | 托管内存={memMb}MB | 第{_totalHits}次");
                }
                _lines++;
                if (_lines == MaxLines)
                    GD.Print(Tag + $"已达 {MaxLines} 条上限，停止记录（累计 {_totalHits} 次长帧，均值 {(_totalHits > 0 ? _totalMs / _totalHits : 0)} ms）");
            }
            catch { }
        }

        /// <summary>60 秒一行：平均帧时 / 最长帧 / 掉帧档位计数 / 场景名 / 最慢三帧。
        /// 用途是给"更流畅"做前后对比——换一版 dll 后同一场景的 >50ms 计数应当下降。</summary>
        private static void RollWindow(double ms)
        {
            long now = (long)Time.GetTicksMsec();
            if (_winStartTicks == 0) { _winStartTicks = now; return; }
            // ★R860：加载/挂起型巨帧（≥3000ms，例如最小化后回来、切场景加载）单独计数，
            //   不再并进平均帧时——否则一个 44 秒的挂起就能把"平均 20ms"抬成"平均 51ms"，指标失真。
            if (ms >= LoadFrameMs)
            {
                _winLoad++;
                if (now - _winStartTicks >= WindowMs) FlushWindow(now, ms);
                return;
            }
            _winFrames++;
            _winSumMs += ms;
            _winSumSq += ms * ms;
            if (ms < _winMinMs) _winMinMs = ms;
            if (ms < 16.7) _bFast++;
            else if (ms < 20.0) _b167++;
            else if (ms < 25.0) _b20++;
            else if (ms < 33.4) _b25++;
            else if (ms < 50.0) _b33++;
            else if (ms < 100.0) _b50++;
            else _bHi++;
            if (ms > _winMaxMs) _winMaxMs = ms;
            if (ms > 16.7) _over17++;
            if (ms > 33) _over33++;
            if (ms > 50) _over50++;
            if (ms > 100) _over100++;

            // 只保留前三大帧（K=3，插入排序，零分配）
            if (ms > _top1) { _top3 = _top2; _top2 = _top1; _top1 = ms; _top3t = _top2t; _top2t = _top1t; _top1t = now; }
            else if (ms > _top2) { _top3 = _top2; _top2 = ms; _top3t = _top2t; _top2t = now; }
            else if (ms > _top3) { _top3 = ms; _top3t = now; }

            if (now - _winStartTicks < WindowMs) return;
            FlushWindow(now, 0);
        }

        private static void FlushWindow(long now, double lastMs)
        {
            if (_winFrames <= 0 && _winLoad <= 0) { _winStartTicks = now; return; }
            string scene = "?";
            try { scene = Engine.GetMainLoop() as SceneTree is { CurrentScene: { } cs } ? cs.Name : "?"; }
            catch { }
            double avg = _winFrames > 0 ? _winSumMs / _winFrames : 0;
            GD.Print(Tag + $"帧统计 60s 帧数={_winFrames} 平均={avg:F1}ms 最长={_winMaxMs:F0}ms "
                     + ">16.7ms=" + _over17 + " >33ms=" + _over33 + " >50ms=" + _over50 + " >100ms=" + _over100
                     + " 加载型=" + _winLoad
                     + " | 场景=" + scene);
            // ★R860：把引擎自己的 Performance 计数器一并打出来——只靠我们测的帧间隔无法区分
            //   "脚本(process)慢" 和 "渲染慢/被 vsync 卡住"，这两列能直接分辨。
            try
            {
                double fps = Performance.GetMonitor(Performance.Monitor.TimeFps);
                double proc = Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0;
                double phys = Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000.0;
                double objs = Performance.GetMonitor(Performance.Monitor.ObjectCount);
                double res = Performance.GetMonitor(Performance.Monitor.ObjectResourceCount);
                double nodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
                double statMb = Performance.GetMonitor(Performance.Monitor.MemoryStatic) / 1048576.0;
                double statMaxMb = Performance.GetMonitor(Performance.Monitor.MemoryStaticMax) / 1048576.0;
                GD.Print(Tag + $"  └ 引擎 FPS={fps:F0} 进程={proc:F1}ms 物理={phys:F1}ms 对象={objs:F0} 节点={nodes:F0} 资源={res:F0} 静态内存={statMb:F0}/{statMaxMb:F0}MB");
            }
            catch { }
            // ★R860：托管内存与这一窗口内的 GC 次数——100ms 级顿挫最常见的成因就是 GC。
            try
            {
                int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
                long memMb = GC.GetTotalMemory(false) / (1024 * 1024);
                GD.Print(Tag + $"  └ 托管内存={memMb}MB GC0=+{gc0 - _gc0} GC1=+{gc1 - _gc1} GC2=+{gc2 - _gc2}");
                _gc0 = gc0; _gc1 = gc1; _gc2 = gc2;
            }
            catch { }
            // ★R925：帧时分布 + 判读。只用间隔分不清"vsync 对折"和"真算不动"（两者都是 33.3ms），
            //   但最短帧能分：有帧跑进 18ms ⇒ 算力够、是限帧器压着；最短帧也 ≥30ms ⇒ 真算不动。
            if (_winFrames > 0)
            {
                double minMs = _winMinMs == double.MaxValue ? 0 : _winMinMs;
                double var = _winSumSq / _winFrames - avg * avg;
                double sd = var > 0 ? Math.Sqrt(var) : 0;
                double fastPct = 100.0 * _bFast / _winFrames;
                GD.Print(Tag + $"  └ 帧时分布 最短={minMs:F1}ms 标准差={sd:F1}ms ≤16.7ms={fastPct:F0}%"
                         + $" | <16.7={_bFast} 16.7~20={_b167} 20~25={_b20} 25~33.4={_b25} 33.4~50={_b33} 50~100={_b50} ≥100={_bHi}");
                string verdict;
                if (minMs >= 30.0 && sd < 8.0)
                    verdict = "限帧器锁死：最短帧也在 30ms 以上且抖动小，间隔由 vsync/帧率上限决定，真实算力上限看不出来（开「解除帧率锁」才看得到）";
                else if (fastPct >= 50.0)
                    verdict = "算力够：过半帧能进 16.7ms，慢的是少数帧，继续按点位找那几帧（不是整体负载问题）";
                else if (minMs < 20.0)
                    verdict = "算力够但被拖累：有帧能进 20ms 以内，多数帧却更慢，属于每帧固定开销偏大（先看自耗榜占整帧多少）";
                else
                    verdict = "真算不动：最短帧也进不了 20ms，需要减负载（绘制调用/贴图/Spine），不是限帧器的问题";
                GD.Print(Tag + "  └ 判读=" + verdict);
                try
                {
                    _drawCalls = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
                    _prims = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1000;
                    _vidMemMb = (int)(Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576.0);
                    _texMemMb = (int)(Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed) / 1048576.0);
                    GD.Print(Tag + $"  └ 渲染 绘制调用={_drawCalls} 图元={_prims}k 显存={_vidMemMb}MB 纹理={_texMemMb}MB");
                }
                catch { }
            }
            // 最慢三帧单独一行，带"这一帧离窗口结束多久"（ms），方便对应到具体操作
            if (_top1 >= 50)
                GD.Print(Tag + $"  └ 最慢三帧 {_top1:F0}ms(-{now - _top1t}ms) "
                         + (_top2 >= 1 ? $"{_top2:F0}ms(-{now - _top2t}ms) " : "")
                         + (_top3 >= 1 ? $"{_top3:F0}ms(-{now - _top3t}ms)" : ""));

            _winStartTicks = now;
            _winFrames = 0; _winSumMs = 0; _winMaxMs = 0;
            _winSumSq = 0; _winMinMs = double.MaxValue;
            _bFast = _b167 = _b20 = _b25 = _b33 = _b50 = _bHi = 0;
            _over17 = _over33 = _over50 = _over100 = 0;
            _top1 = _top2 = _top3 = 0;
            _top1t = _top2t = _top3t = 0;
            _winLoad = 0;
        }

        private static double _top1, _top2, _top3;
        private static long _top1t, _top2t, _top3t;
        private static int _winLoad;
        private static int _gc0, _gc1, _gc2;

        // ── ★R925：帧时直方图（判「限帧器锁死」还是「负载真的重」）──
        // 只用帧间隔判断不出 30fps 是"vsync 对折"还是"算不动"：两者间隔都是 33.3ms。
        // 但**最短帧**能区分——只要有一帧跑进 18ms，说明算力够、是限帧器在压；
        // 若最短帧也在 30ms 以上，就是真·算不动，得继续砍负载（或开解锁看真实上限）。
        private static double _winMinMs = double.MaxValue;
        private static double _winSumSq;
        private static int _bFast, _b167, _b20, _b25, _b33, _b50, _bHi;
        private static int _drawCalls, _prims, _vidMemMb, _texMemMb;
    }
}
