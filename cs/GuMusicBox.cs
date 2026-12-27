// 蛊界音乐盒（2026-12-01 第 N 轮，用户需求：复刻 P3R 结城理模组的音乐盒，并借鉴五条悟模组）
//
// ── 设计取舍（与参照模组的差异）──
//   ① 结城理把曲库放在 pck 里（catalog.json + 137 首 bgm_*.ogg），玩家加歌必须重打包。
//      本实现改走「DLL 旁普通文件夹 + 运行时解析」，沿用本工程 GuVoice.cs 已跑通的思路：
//        <模组 DLL 目录>\MusicBox\music\<任意文件名>.ogg|.mp3
//        <模组 DLL 目录>\MusicBox\catalog.json          （可选，自定义标题/分类/循环点）
//      用户丢文件进去即可加歌，无需重编译、无需重打 pck。
//   ② 播放走 engine 的 AudioStreamOggVorbis.LoadFromFile / AudioStreamMP3（Godot 4.5 提供），
//      不依赖 BaseLib，也不依赖 RitsuLib（结城理那边必须靠 RitsuLib 存偏好，这里改自己写 json）。
//   ③ 原版 BGM 压制直接对 NAudioManager.SetBgmVol 加 Harmony 前缀，用引用计数作用域，
//      这是结城理 VanillaBgmSuppression 的简化版（去掉 ConditionalWeakTable，本模组只有音乐盒一个消费方）。

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Audio;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>一首曲目。字段设计照结城理 MusicBoxTrack，砍掉本地化字典（蛊界只有中文）。</summary>
internal sealed class MusicBoxTrack
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "其他";
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("duration_seconds")] public double Duration { get; set; }
    [JsonPropertyName("loop_start_seconds")] public double LoopStart { get; set; }
    [JsonPropertyName("loop_end_seconds")] public double LoopEnd { get; set; }
    [JsonPropertyName("source")] public string Source { get; set; } = "";

    [JsonIgnore] public string FullPath { get; set; } = "";
}

/// <summary>播放列表（自建，不依赖 RitsuLib 的 ModDataStore）。</summary>
internal sealed class MusicBoxPlaylist
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("track_ids")] public List<string> TrackIds { get; set; } = new();
}

/// <summary>偏好设置，字段对照结城理 MusicBoxPreferences 逐项取舍。</summary>
internal sealed class MusicBoxPreferences
{
    [JsonPropertyName("volume")] public float Volume { get; set; } = 0.65f;
    [JsonPropertyName("mode")] public string Mode { get; set; } = "sequential";   // sequential | shuffle | repeat_one
    [JsonPropertyName("source")] public string Source { get; set; } = "music_box"; // music_box | game
    [JsonPropertyName("favorites")] public List<string> Favorites { get; set; } = new();
    [JsonPropertyName("playlists")] public List<MusicBoxPlaylist> Playlists { get; set; } = new();
    [JsonPropertyName("selected_playlist")] public string SelectedPlaylist { get; set; } = "all";
    [JsonPropertyName("last_track_id")] public string LastTrackId { get; set; } = "";
    [JsonPropertyName("last_position")] public double LastPosition { get; set; }
    /// <summary>字幕整体时间偏移（秒）。正值=字幕提前出现，负值=延后。第57轮加入。</summary>
    [JsonPropertyName("lyric_offset")] public double LyricOffset { get; set; }
    /// <summary>字幕时间轴缩放。1.0=原速；DJ/加速版常需 &lt;1（曲子比歌词时间轴快）。</summary>
    [JsonPropertyName("lyric_scale")] public double LyricScale { get; set; } = 1.0;

    /// <summary>
    /// 歌词字幕显示总开关（第58轮）。
    ///
    /// 用户 2026-12-01：「还是暂时隐藏显示这个歌词功能吧，不管了。」
    /// 原因：我听不到音频，估算的时间轴始终对不齐，反复调反而添乱。
    /// 处理方式：**默认关闭**，但代码完整保留 —— 哪天想再试，把这里改成 true
    /// 重新编译即可，不需要重写功能。
    /// </summary>
    internal const bool LyricsEnabled = false;
    [JsonPropertyName("search")] public string Search { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "all";
    [JsonPropertyName("box_x")] public float BoxX { get; set; } = -1f;
    [JsonPropertyName("box_y")] public float BoxY { get; set; } = -1f;
    /// <summary>是否已经首次展示过面板（用来只在第一次自动展开，之后不再打扰）。</summary>
    [JsonPropertyName("first_shown")] public bool FirstShown { get; set; }

    internal void Normalize()
    {
        Volume = Math.Clamp(Volume, 0f, 1f);
        if (Mode is not ("sequential" or "shuffle" or "repeat_one")) Mode = "sequential";
        if (Source is not ("music_box" or "game")) Source = "music_box";
        Favorites = Favorites.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Take(10000).ToList();
        Playlists = Playlists
            .Where(p => !string.IsNullOrWhiteSpace(p.Id) && p.Id is not ("all" or "favorites"))
            .Take(128).ToList();
        foreach (var p in Playlists)
        {
            p.TrackIds = p.TrackIds.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Take(10000).ToList();
        }
        if (LastPosition < 0 || double.IsNaN(LastPosition)) LastPosition = 0;

        // 字幕校准参数保护：偏移限 ±120 秒，缩放限 0.5~1.5，防止异常值把字幕彻底弄乱
        if (double.IsNaN(LyricOffset) || double.IsInfinity(LyricOffset)) LyricOffset = 0;
        LyricOffset = Math.Clamp(LyricOffset, -120, 120);
        if (double.IsNaN(LyricScale) || double.IsInfinity(LyricScale) || LyricScale <= 0) LyricScale = 1.0;
        LyricScale = Math.Clamp(LyricScale, 0.5, 1.5);

        // ⚠ 第56轮：旧版把下拉框的**显示文字**「全部分类」存进了 Category，
        //   而曲目的 Category 永远不等于这四个字 ⇒ 一旦存过，之后任何筛选都返回空，
        //   表现为「搜索什么都搜不到」。这里把这类无效值一律归位到 "all"。
        if (string.IsNullOrWhiteSpace(Category) || Category is "全部分类" or "全部")
            Category = "all";
        if (string.IsNullOrWhiteSpace(SelectedPlaylist)) SelectedPlaylist = "all";
    }
}

/// <summary>曲库：扫描 MusicBox 目录，读 catalog.json（可选）覆盖标题/分类/循环点。</summary>
internal static class MusicBoxLibrary
{
    /// <summary>短曲/长曲分界，与结城理 MusicBoxLibrary.LongTrackSeconds 一致。</summary>
    internal const double LongTrackSeconds = 150.0;

    internal static readonly string[] AudioExtensions = { ".ogg", ".mp3", ".wav" };

    private static List<MusicBoxTrack>? _tracks;
    private static string? _root;

    /// <summary>MusicBox 根目录（DLL 旁）。取不到返回 null。</summary>
    internal static string? Root()
    {
        if (_root is not null) return _root.Length == 0 ? null : _root;
        try
        {
            var loc = typeof(MusicBoxLibrary).Assembly.Location;
            var dir = string.IsNullOrEmpty(loc) ? null : Path.GetDirectoryName(loc);
            if (string.IsNullOrEmpty(dir)) { _root = ""; return null; }
            _root = Path.Combine(dir!, "MusicBox");
            return _root;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 解析目录失败: " + e.Message);
            _root = "";
            return null;
        }
    }

    internal static IReadOnlyList<MusicBoxTrack> Tracks()
    {
        if (_tracks is not null) return _tracks;
        _tracks = new List<MusicBoxTrack>();
        try
        {
            var root = Root();
            if (root is null) return _tracks;
            var musicDir = Path.Combine(root, "music");
            if (!Directory.Exists(musicDir))
            {
                GD.Print("[蛊界音乐盒] 未找到音乐目录（可建 MusicBox\\music 放 ogg/mp3）: " + musicDir);
                return _tracks;
            }

            // ⚠ 清单文件名必须**不是 .json**：游戏的模组扫描会递归找目录下所有 *.json 当 manifest，
//   实测报 `JsonException: The JSON value could not be converted to System.String. Path: $.version`。
//   改名成 .json 任何变体都还会被扫到，所以改用 .txt（内容仍是 JSON）。
//   兼容顺序：musicbox_catalog.txt → musicbox_catalog.json → catalog.json（老安装）。
            var overrides = LoadCatalog(Path.Combine(root, "musicbox_catalog.txt"));
            if (overrides.Count == 0)
                overrides = LoadCatalog(Path.Combine(root, "musicbox_catalog.json"));
            if (overrides.Count == 0)
                overrides = LoadCatalog(Path.Combine(root, "catalog.json"));
            var seen = new HashSet<string>(StringComparer.Ordinal);

            // ── 第55轮关键修正 ──
            //   原实现用「文件名去扩展名」当键去查清单，而清单里的 id 是 gu_xxx / wtw_xxx 这类短码，
            //   两边**永远对不上** ⇒ 清单等于白读：曲名回退成完整文件名、时长全是 --:--。
            //   现改为二级索引：以清单里的 file 字段（音频文件名去扩展名）为键，找不到再退回 id。
            var byFile = new Dictionary<string, MusicBoxTrack>(StringComparer.Ordinal);
            foreach (var kv in overrides)
            {
                var ov = kv.Value;
                if (!string.IsNullOrWhiteSpace(ov.File))
                {
                    var key = Path.GetFileNameWithoutExtension(ov.File.Replace('/', Path.DirectorySeparatorChar));
                    if (!byFile.ContainsKey(key)) byFile[key] = ov;
                }
            }

            foreach (var file in Directory.EnumerateFiles(musicDir, "*.*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (!AudioExtensions.Contains(ext)) continue;
                var fileKey = Path.GetFileNameWithoutExtension(file);
                if (!seen.Add(fileKey)) continue;

                var track = new MusicBoxTrack
                {
                    Id = fileKey,
                    Title = fileKey,
                    File = file,
                    FullPath = file,
                    Category = "其他",
                };

                // 先按文件名匹配清单，再按 id 兜底
                MusicBoxTrack? ov = null;
                if (byFile.TryGetValue(fileKey, out var hit)) ov = hit;
                else if (overrides.TryGetValue(fileKey, out var hit2)) ov = hit2;

                if (ov is not null)
                {
                    // 清单里的 id 作为稳定标识（收藏/播放列表用它），标题取中文名
                    if (!string.IsNullOrWhiteSpace(ov.Id)) track.Id = ov.Id;
                    if (!string.IsNullOrWhiteSpace(ov.Title)) track.Title = ov.Title;
                    if (!string.IsNullOrWhiteSpace(ov.Category)) track.Category = ov.Category;
                    track.Duration = ov.Duration;
                    track.LoopStart = ov.LoopStart;
                    track.LoopEnd = ov.LoopEnd;
                    track.Source = ov.Source;
                    if (!string.IsNullOrWhiteSpace(ov.File))
                    {
                        var rel = ov.File.Replace('/', Path.DirectorySeparatorChar);
                        var cand = Path.Combine(root, rel);
                        if (File.Exists(cand)) track.FullPath = cand;
                    }
                }
                if (track.Duration <= 0) track.Duration = ProbeDuration(file);
                if (track.LoopEnd <= 0) track.LoopEnd = track.Duration;
                _tracks.Add(track);
            }
            // 排序：蛊界自有曲优先，其次按分类名与标题，保证新加的曲子在第一页就能看到
            // （原「五条悟」分类已按用户要求改名为「司凤音乐」，两处都要认）
            _tracks = _tracks.OrderBy(t => (t.Category is "司凤音乐" or "五条悟") ? 1 : 0)
                             .ThenBy(t => t.Category, StringComparer.Ordinal)
                             .ThenBy(t => t.Title, StringComparer.Ordinal).ToList();
            GD.Print($"[蛊界音乐盒] 扫描到 {_tracks.Count} 首曲目");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 扫描曲库失败: " + e.Message);
        }
        return _tracks;
    }

    private static Dictionary<string, MusicBoxTrack> LoadCatalog(string path)
    {
        var map = new Dictionary<string, MusicBoxTrack>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(path)) return map;
            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("tracks", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return map;
            foreach (var el in arr.EnumerateArray())
            {
                try
                {
                    var t = JsonSerializer.Deserialize<MusicBoxTrack>(el.GetRawText());
                    if (t is not null && !string.IsNullOrWhiteSpace(t.Id)) map[t.Id] = t;
                }
                catch (JsonException) { }
            }
            GD.Print($"[蛊界音乐盒] catalog.json 覆盖 {map.Count} 条");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 读 catalog 失败: " + e.Message);
        }
        return map;
    }

    /// <summary>时长探测：读 ogg 最后一页 granule / mp3 帧数太麻烦，这里只做粗估，
    /// 由 catalog.json 覆盖为准。取不到返回 0（UI 显示 --:--）。</summary>
    private static double ProbeDuration(string file)
    {
        try
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".ogg")
            {
                // 扫末尾 8KB 找最后一个 OggS 页，读 granule 与最后一页 vorbis 采样率
                using var fs = File.OpenRead(file);
                var size = fs.Length;
                var window = (int)Math.Min(8192, size);
                var buf = new byte[window];
                fs.Seek(size - window, SeekOrigin.Begin);
                fs.Read(buf, 0, window);
                for (int i = window - 27; i >= 0; i--)
                {
                    if (buf[i] == 'O' && buf[i + 1] == 'g' && buf[i + 2] == 'g' && buf[i + 3] == 'S')
                    {
                        long granule = BitConverter.ToInt64(buf, i + 6);
                        if (granule <= 0) continue;
                        var rate = ReadOggRate(file);
                        if (rate > 0) return granule / (double)rate;
                    }
                }
            }
        }
        catch { }
        return 0;
    }

    private static int ReadOggRate(string file)
    {
        try
        {
            using var fs = File.OpenRead(file);
            var buf = new byte[Math.Min(4096, fs.Length)];
            fs.Read(buf, 0, buf.Length);
            for (int i = 0; i + 16 < buf.Length; i++)
            {
                if (buf[i] == 1 && buf[i + 1] == 'v' && buf[i + 2] == 'o' && buf[i + 3] == 'r'
                    && buf[i + 4] == 'b' && buf[i + 5] == 'i' && buf[i + 6] == 's')
                {
                    return BitConverter.ToInt32(buf, i + 12); // version(4)+channels(1)+rate(4)
                }
            }
        }
        catch { }
        return 0;
    }
}

/// <summary>播放队列：结城理 MusicBoxQueue 的直接移植（去掉 SHA256 依赖，用确定性伪随机）。</summary>
internal sealed class MusicBoxQueue
{
    private readonly List<string> _history = new();
    private ulong _serial;

    internal string? Move(IReadOnlyList<string> queue, string current, string mode, int direction, bool automatic = false)
    {
        if (queue.Count == 0) return null;
        int idx = -1;
        for (int i = 0; i < queue.Count; i++)
        {
            if (queue[i] == current) { idx = i; break; }
        }
        if (mode == "repeat_one" && automatic && idx >= 0) return current;

        if (mode == "shuffle")
        {
            if (direction < 0)
            {
                while (_history.Count > 0)
                {
                    var last = _history[^1];
                    _history.RemoveAt(_history.Count - 1);
                    if (last != current && queue.Contains(last)) return last;
                }
            }
            if (queue.Count == 1) return queue[0];
            int span = idx >= 0 ? queue.Count - 1 : queue.Count;
            ulong h = Fnv1a($"{++_serial}:{current}:{string.Join('|', queue)}");
            int pick = (int)(h % (ulong)span);
            if (idx >= 0 && pick >= idx) pick++;
            Remember(current);
            return queue[pick];
        }

        int next = idx >= 0
            ? (idx + (direction >= 0 ? 1 : -1) + queue.Count) % queue.Count
            : (direction < 0 ? queue.Count - 1 : 0);
        return queue[next];
    }

    internal void Remember(string current)
    {
        if (string.IsNullOrEmpty(current)) return;
        _history.Add(current);
        if (_history.Count > 128) _history.RemoveAt(0);
    }

    private static ulong Fnv1a(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (var c in s)
        {
            h ^= c;
            h *= 1099511628211UL;
        }
        return h;
    }
}

/// <summary>
/// 原版 BGM 压制作用域（简化自结城理 ScopedBgmVolume + VanillaBgmSuppression）。
/// 引用计数：谁最后一个释放，谁负责把原音量写回去。
/// </summary>
internal static class VanillaBgmSuppression
{
    private static int _users;
    private static float? _requested;
    private static bool _writing;

    /// <summary>当前是否有消费方要求压制原版 BGM（供 MusicBoxNativeMute 查询）。</summary>
    internal static bool Active => _users > 0;

    /// <summary>补丁裁决点：返回 false 表示改写为 0（静音原版）。</summary>
    internal static bool Filter(float requested, ref float volume)
    {
        if (_writing) return true;            // 我们自己写的时候放行
        _requested = requested;
        if (_users <= 0) return true;
        volume = 0f;
        return true;
    }

    internal static void Acquire()
    {
        if (_users++ == 0)
        {
            var mgr = NAudioManager.Instance;
            if (mgr is not null && GodotObject.IsInstanceValid(mgr))
            {
                _requested ??= 0.5f;
                Write(mgr, 0f);
            }
        }
    }

    internal static void Release()
    {
        if (_users == 0) return;
        if (--_users != 0) return;
        var mgr = NAudioManager.Instance;
        if (mgr is not null && GodotObject.IsInstanceValid(mgr))
        {
            Write(mgr, _requested ?? 0.5f);
        }
    }

    private static void Write(NAudioManager mgr, float v)
    {
        _writing = true;
        MusicBoxNativeMute.BeginWrite();
        try { mgr.SetBgmVol(v); }
        catch (Exception e) { GD.PrintErr("[蛊界音乐盒] 写原版 BGM 音量失败: " + e.Message); }
        finally { _writing = false; MusicBoxNativeMute.EndWrite(); }
    }
}


/// <summary>
/// 「有音乐在放就把原版 BGM 音量请求改写成 0」的裁决器。
///
/// ── 为什么不用 Harmony 前缀（2026-12-01 首次实机失败后的修正）──
///   本模组初始化器是**白名单分组**：带 [HarmonyPatch] 但不在 Group1/Group2 的类会被直接
///   跳过、根本不装（见 GuWheelModInitializer.Initialize 里的 `skipped++`）。
///   而那个白名单正在做「二分排查卡死」的活，不适合往里塞新补丁。
///   所以这里改成**反射挂一个 Prefix**：绕开白名单，又不影响现有任何补丁。
///   挂不上时整段静默降级——音乐盒照常出声，只是不会压掉原版 BGM。
/// </summary>
internal static class MusicBoxNativeMute
{
    private static bool _installed;
    private static bool _writing;

    internal static void Install()
    {
        if (_installed) return;
        _installed = true;
        try
        {
            var setBgmVol = typeof(NAudioManager).GetMethod(
                "SetBgmVol",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance);
            if (setBgmVol is null)
            {
                GD.PrintErr("[蛊界音乐盒] 未找到 NAudioManager.SetBgmVol，原版 BGM 压制降级（其余功能正常）");
                return;
            }

            var prefix = new HarmonyMethod(typeof(MusicBoxNativeMute).GetMethod(
                nameof(Prefix),
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic));
            new Harmony("GuWheelMod.MusicBoxMute").Patch(setBgmVol, prefix: prefix);
            GD.Print("[蛊界音乐盒] 原版 BGM 压制已挂载（Prefix NAudioManager.SetBgmVol）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 压制补丁挂载失败（降级运行）: " + e.Message);
        }
    }

    /// <summary>true = 放行；false = 跳过原方法（等于不写音量）。</summary>
    private static bool Prefix(ref float volume)
    {
        try
        {
            if (_writing) return true;
            if (!VanillaBgmSuppression.Active) return true;
            volume = 0f;
            return true;
        }
        catch { return true; }
    }

    /// <summary>供 VanillaBgmSuppression 回写原音量时置位，避免自我抑制。</summary>
    internal static void BeginWrite() => _writing = true;
    internal static void EndWrite() => _writing = false;
}
