#nullable enable
// GuPerfProbe —— 自动帧率探针（R926）
//
// 要回答的问题只有一个：帧间隔恒定 33.3ms，到底是
//   ① vsync 把 16.7~33.3ms 的真实帧时对折成了 30fps（只差几毫秒就能上 60），还是
//   ② 渲染真的需要 30ms 以上（必须砍负载）。
// 光看间隔分不出来——两种情况的间隔都是 33.3ms。
//
// 做法（与参考模组「更流畅」的对照实验同思路，但不依赖用户去设置页点开关）：
//   · 启动后先攒 ~60 秒的基线帧时（跳过前 120 帧的加载/着色器编译）；
//   · 到点后关掉 vsync、把 Engine.MaxFps 归 0，采 180 帧；
//   · 立刻把 vsync 与 MaxFps 原样还回去（只有约 3 秒的撕裂，属预期）；
//   · 把「解锁前平均 / 解锁后平均 / 真实上限 fps」写成 [性能] 两行日志。
//
// 纪律：
//   · 每次启动只跑一次（跑完置 _phase=2，永不再碰显示设置）；
//   · 用户自己开了「解除帧率锁」就不抢——那一项是常开状态，探针直接退出；
//   · 任何异常都吞掉并尽最大努力还原 vsync，绝不把游戏留在撕裂状态；
//   · 设置项 gu_perf_autoprobe 关掉＝完全不碰显示设置。
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar
{
    internal static class GuPerfProbe
    {
        private const string Tag = "[性能] ";
        private const long ArmedFrame = 3600;   // ≈60 秒（60fps 下 3600 帧）
        private const int BaseSkip = 120;       // 前 120 帧不算基线
        private const int SampleFrames = 180;   // 解锁后的采样帧数（≈3 秒）

        private static int _phase;              // 0=攒基线 / 1=采样中 / 2=结束
        private static double _preSum; private static int _preN;
        private static double _sum; private static double _min = double.MaxValue; private static int _n;
        private static int _savedMaxFps = -1;
        private static bool _restored;

        internal static void OnFrame(double ms)
        {
            if (_phase >= 2) return;
            try
            {
                if (GuModSettings.PerfUnlock) { _phase = 2; return; }   // 用户已常开解锁，不需要探
                if (!GuModSettings.PerfAutoProbe) { _phase = 2; GD.Print(Tag + "自动帧率探针已在设置页关闭"); return; }
                if (!GuModSettings.PerfMasterEnabled) { _phase = 2; return; }

                long fidx = GuPerfDiag.FrameIndex;

                if (_phase == 0)
                {
                    if (fidx > BaseSkip && ms > 0 && ms < 3000) { _preSum += ms; _preN++; }
                    if (fidx < ArmedFrame) return;

                    double preAvg = _preN > 0 ? _preSum / _preN : 0;
                    try { _savedMaxFps = Engine.MaxFps; } catch { _savedMaxFps = -1; }
                    try { DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); } catch { }
                    try { Engine.MaxFps = 0; } catch { }
                    _phase = 1;
                    GD.Print(Tag + $"自动探针：开始解除 vsync 采样 {SampleFrames} 帧（解锁前平均 {preAvg:F1}ms ≈ {Fps(preAvg):F0}fps，MaxFps 原值={_savedMaxFps}）");
                    return;
                }

                // _phase == 1：采样
                if (ms > 0 && ms < 3000)
                {
                    _sum += ms; _n++;
                    if (ms < _min) _min = ms;
                }
                if (_n < SampleFrames) return;

                Restore();
                double unAvg = _sum / _n;
                double pre = _preN > 0 ? _preSum / _preN : 0;
                double fpsPre = Fps(pre), fpsUn = Fps(unAvg);
                GD.Print(Tag + $"自动探针：解锁后平均 {unAvg:F1}ms ≈ {fpsUn:F0}fps 最短 {(_min == double.MaxValue ? 0 : _min):F1}ms（解锁前 {pre:F1}ms ≈ {fpsPre:F0}fps）");

                string verdict;
                if (fpsUn >= 55.0)
                    verdict = $"算力够：真实上限 {fpsUn:F0}fps，之前的 30fps 是 vsync 对折。下一步只需把那几帧慢的压进 16.7ms，不必砍画质";
                else if (fpsUn >= 40.0)
                    verdict = $"介于中间：真实上限 {fpsUn:F0}fps，说明每帧固定开销偏大，先减固定开销（绘制调用/贴图/Spine），不要动玩法";
                else
                    verdict = $"确实算不动：真实上限只有 {fpsUn:F0}fps，必须减负载（绘制调用/贴图/Spine）";
                GD.Print(Tag + "自动探针结论：" + verdict);
                _phase = 2;
            }
            catch { try { Restore(); } catch { } _phase = 2; }
        }

        private static void Restore()
        {
            if (_restored) return;
            _restored = true;
            try { DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Enabled); } catch { }
            try { if (_savedMaxFps >= 0) Engine.MaxFps = _savedMaxFps; } catch { }
        }

        private static double Fps(double ms) => ms > 0.001 ? 1000.0 / ms : 0;
    }
}
