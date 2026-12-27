#nullable enable
// GuFramePace —— 装饰层降频（R884 新增）
//
// ── 为什么 ──
// R866 那版的实测（godot.log）：脚本 process 只占 4.0ms/帧，帧间隔恒定 33.3ms，
// 而游戏自己的设置里 `"fps_limit": 60`、显示器 60Hz ⇒ 33.3ms 是 vsync 把
// 16.7~33.3ms 的真实帧时对折成 30fps。也就是说**只差一点点就能到 60**。
// 这几毫秒最可能花在本模组的装饰层上：三套法阵 + 周天星斗 HUD 每帧都在
// Advance + QueueRedraw，等于每帧都要重新提交一批 2D 绘制命令（2560×1600、4MP）。
//
// ── 做法 ──
// 把"装饰动画的更新频率"和"渲染帧率"解耦：
//   · 帧时已经很快（≤ FastFrameMs，即已经跑到 ~60fps）⇒ 装饰层每 2 帧更新一次（30Hz）。
//     缓慢自转的圆环在 60fps 下按 30Hz 走，肉眼几乎看不出；但每帧少提交一次绘制。
//   · 帧时本来就慢（> FastFrameMs）⇒ 不降频，免得 30fps 再被砍成 15Hz 出现卡顿感。
// 判据来自 GuPerfDiag 每帧测到的帧间隔（LastFrameMs），不额外测量。
//
// 只影响"画得漂亮不漂亮"，不影响任何数值、命中、逻辑。

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuFramePace
{
    /// <summary>帧时低于这个值就认为"已经在接近 60fps"，装饰层可以降半频。</summary>
    private const double FastFrameMs = 20.0;

    /// <summary>装饰层这一帧要不要 Update/Draw。
    /// ★注意用"帧序号"判断（GuPerfDiag.FrameIndex），不是按调用次数——
    /// 一帧里有 4 个装饰点位来问，必须得到同一个答案，否则同帧内有的盘动有的不动。</summary>
    internal static bool DecoDue()
    {
        double ms = GuPerfDiag.LastFrameMs;
        if (ms <= 0 || ms > FastFrameMs) return true;   // 没有读数或本来就慢 ⇒ 不降频
        return (GuPerfDiag.FrameIndex & 1) == 0;
    }
}
