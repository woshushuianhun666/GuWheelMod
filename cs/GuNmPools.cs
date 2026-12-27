// 无名杀全量台词池（第 197 轮，2026-12-16）
//
// ── 为什么不生成 .g.cs ──
//   全量 8735 条（1726 个系列）如果编成 C# 常量数组，源码要 1 MB 级、每次增删都要重编译。
//   改成**运行期读表**：`<模组目录>\Voice\_nm_pool.tsv`，UTF-8，制表符分隔，四列：
//       series \t kind \t text \t audio
//   - series：`无名杀·<武将>` 或 `无名杀·通用`（人设锁系列用）
//   - kind  ：`MOVE`（出招/被指向）或 `DEATH`（阵亡）
//   - text  ：台词原文（无名杀 src\character\**\voices.js 里的一字未改文本）
//   - audio ：相对 Voice 目录的路径，不带后缀，如 `nm/wushen1`
//   文件不在 → 只打一行日志，不影响三国杀池与战斗。
//
// ── 音频格式 ──
//   mp3 原样拷贝（Voice\nm\*.mp3），由 GuVoice 走 AudioStreamMP3 播；不再转 wav（省 1.5 GB）。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>无名杀全量台词表：运行期从 Voice\_nm_pool.tsv 读入。</summary>
internal static class GuNmPools
{
    private static List<GuSgPools.Row>? _rows;

    internal static List<GuSgPools.Row> All()
    {
        if (_rows is not null) return _rows;
        var list = new List<GuSgPools.Row>();
        _rows = list;
        try
        {
            var root = GuVoice.VoiceRoot();
            if (root is null) return list;
            string path = Path.Combine(root, "_nm_pool.tsv");
            if (!File.Exists(path))
            {
                GD.Print("[无名杀语音] 没有数据表（跳过，可放 _nm_pool.tsv 到 Voice 目录）: " + path);
                return list;
            }
            int bad = 0;
            foreach (var line in File.ReadLines(path, Encoding.UTF8))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var c = line.Split('\t');
                if (c.Length < 4 || c[2].Length == 0 || c[3].Length == 0) { bad++; continue; }
                list.Add(new GuSgPools.Row(c[0], c[1], c[2], c[3]));
            }
            GD.Print("[无名杀语音] 数据表载入 " + list.Count + " 条" + (bad > 0 ? ("（跳过畸形行 " + bad + "）") : ""));
        }
        catch (Exception e)
        {
            GD.PrintErr("[无名杀语音] 读表失败（已忽略）: " + e.Message);
        }
        return list;
    }
}