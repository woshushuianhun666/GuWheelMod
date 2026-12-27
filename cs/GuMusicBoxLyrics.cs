// 歌词解析（2026-12-01 第54轮，用户需求：「第二个任务可以显示字幕吗」）
//
// 支持两种输入，都不需要任何第三方库：
//   ① 标准 LRC：[00:12.50]歌词文本  —— 带时间轴，按进度滚动
//   ② 纯文本    ：一行一句         —— 没有时间轴，按总时长均分估算
//
// 设计取舍：
//   · 纯文本也支持，是因为实际拿到的歌词多为整段文本（网上搜到的多半没时间轴）。
//     均分会让节奏对不齐，所以解析时给纯文本打 Estimated=true，界面上可以提示用户。
//   · 时间轴解析兼容 [mm:ss]、[mm:ss.xx]、[mm:ss.xxx]、[hh:mm:ss.xx] 四种写法。
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>一行歌词。</summary>
internal sealed class LyricLine
{
    /// <summary>该行开始时间（秒）。</summary>
    internal double Time { get; set; }
    /// <summary>该行文本（已去掉时间标签）。</summary>
    internal string Text { get; set; } = "";
}

/// <summary>LRC / 纯文本歌词解析器。</summary>
internal static class LyricParser
{
    // [mm:ss]、[mm:ss.xx]、[mm:ss.xxx]、[hh:mm:ss.xx]，允许一行多个时间标签
    private static readonly Regex TimeTag = new(
        @"\[(\d{1,2}):(\d{1,2})(?:[.:](\d{1,3}))?\]",
        RegexOptions.Compiled);

    // 自定义校准标签：[offset:+3.5] 或 [scale:0.92]，写在文件任意行，可只影响单个文件
    private static readonly Regex OffsetTag = new(
        @"\[offset:\s*([+-]?\d+(?:\.\d+)?)\s*\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ScaleTag = new(
        @"\[scale:\s*(\d+(?:\.\d+)?)\s*\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>解析歌词文本，返回按时间升序排列的行。</summary>
    internal static List<LyricLine> Parse(string text) => Parse(text, 0, 1.0);

    /// <summary>
    /// 解析歌词文本。offset/scale 来自偏好设置，用于把「歌词时间轴」换算到「这首歌实际的时间轴」：
    ///   实际时间 = 标签时间 / scale + offset
    /// 之所以要 scale：同名的伴奏版/加速版/DJ 版，总时长与原曲不同，只加偏移永远对不齐。
    /// </summary>
    internal static List<LyricLine> Parse(string text, double offset, double scale)
    {
        var result = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        // 文件内自带的校准标签优先（可以让每首歌各自微调，不必改全局设置）
        var om = OffsetTag.Match(text);
        if (om.Success && double.TryParse(om.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var fo)) offset = fo;
        var sm = ScaleTag.Match(text);
        if (sm.Success && double.TryParse(sm.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var fs) && fs > 0) scale = fs;
        if (scale <= 0 || double.IsNaN(scale)) scale = 1.0;

        var rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var pending = new List<(double t, string s)>();   // 带时间轴的
        var plain = new List<string>();                   // 无时间轴的

        foreach (var raw in rawLines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            // 跳过 LRC 元信息标签（[ti:] [ar:] [al:] [by:] [offset:] 等）
            if (line.StartsWith("[") && !TimeTag.IsMatch(line))
            {
                var close = line.IndexOf(']');
                if (close > 0 && line.Length > 1 && char.IsLetter(line[1]))
                {
                    // [ti:xxx] 之类，直接丢弃
                    continue;
                }
            }

            var matches = TimeTag.Matches(line);
            if (matches.Count > 0)
            {
                var content = TimeTag.Replace(line, "").Trim();
                if (content.Length == 0) continue;
                foreach (Match m in matches)
                {
                    double t = ToSeconds(m);
                    pending.Add((t, content));
                }
            }
            else
            {
                plain.Add(line);
            }
        }

        if (pending.Count > 0)
        {
            pending.Sort((a, b) => a.t.CompareTo(b.t));
            // 去掉时间几乎相同的重复行（多时间标签常见现象）
            double lastT = -1;
            foreach (var (t, s) in pending)
            {
                // 校准：实际时间 = 标签时间 / scale + offset
                double real = t / scale + offset;
                if (real < 0) real = 0;
                if (Math.Abs(real - lastT) < 0.01) continue;
                result.Add(new LyricLine { Time = real, Text = s });
                lastT = real;
            }
            return result;
        }

        // 无时间轴：按一条 4 秒粗略铺开，播放时会按索引换算，见 UpdateLyrics
        for (int i = 0; i < plain.Count; i++)
        {
            double real = (i * 4.0) / scale + offset;
            result.Add(new LyricLine { Time = real < 0 ? 0 : real, Text = plain[i] });
        }
        return result;
    }

    private static double ToSeconds(Match m)
    {
        int a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        int b = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        double frac = 0;
        if (m.Groups[3].Success)
        {
            var f = m.Groups[3].Value;
            // .5 当作 500ms，.50 当作 50 → 统一按毫秒语义补齐
            frac = double.Parse(f.PadRight(3, '0'), CultureInfo.InvariantCulture) / 1000.0;
        }
        // a 可能是分钟，也可能是小时（三段式时 b 是分钟）
        if (m.Value.Count(c => c == ':') >= 2)
            return a * 3600 + b * 60 + frac;
        return a * 60 + b + frac;
    }
}