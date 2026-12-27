// R645（2026-12-21）篝火过场演出：把云主机气道工程里的 5 段 .ogv 搬进本模组播放。
//
// 素材来源：/home/user/Doubao/chats/9698858176620802/气道/QiDao_Mod/Art/Cinematic/
// 已落在 res://GuWheelMod/campfire/cinematic/ 下（.ogv 不需要 .import，Godot 4 直接按原始文件读）。
//
// 与气道原版的三处差异：
//   1. 入口不再是「进火堆自动播」，而是点「与小狐仙交谈」时先播（用户点了才播，不打断刷塔节奏）；
//   2. 播放列表改由本模组自己的 campfire_cinematic.json 决定，缺文件该段自动跳过；
//   3. 音轨用 AudioStreamOggVorbis.LoadFromBuffer 从 pck 里直接读原始字节，绕开 .import。
//
// 关键事实：Godot 4 的 VideoStreamPlayer **不输出视频内嵌音轨**，所以每段视频旁边配一个同前缀的
// _audio.ogg，用 AudioStreamPlayer 同步播；右键跳过时一起停，避免"画面停了声音还在"。
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>篝火过场演出：按 json 顺序连播 .ogv，右键随时跳过。</summary>
internal partial class GuCampfireCinematic : CanvasLayer
{
    private const string DataPath = "res://GuWheelMod/campfire/campfire_cinematic.json";
    private const string VideoDir = "res://GuWheelMod/campfire/cinematic/";

    private static readonly string[] FallbackOrder =
    {
        "cine_01_daai.ogv",
        "cine_02_leisure.ogv",
        "cine_03_kitsune.ogv",
        "cine_04_lv0.ogv",
        "cine_05_mmexport.ogv",
    };

    private readonly List<string> _queue = new();
    private int _index;
    private VideoStreamPlayer? _player;
    private AudioStreamPlayer? _audio;
    private Label? _title;
    private Action? _onFinished;
    private bool _finished;

    /// <summary>能不能播：至少有一段存在才值得弹演出层。</summary>
    internal static bool HasAny()
    {
        try
        {
            foreach (var p in BuildQueue()) return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙][过场] 探测失败: " + e.Message);
        }
        return false;
    }

    /// <summary>播放整段演出；已看过则不播，直接回调。</summary>
    internal static void Play(Node root, Action? onFinished, bool force = false)
    {
        GuCampfireState.EnsureLoaded();
        if (!force && GuCampfireState.CinematicSeen)
        {
            onFinished?.Invoke();
            return;
        }

        var view = new GuCampfireCinematic { Name = "GuXiaohuxianCinematic", Layer = 140 };
        view._onFinished = onFinished;
        root.AddChild(view);
    }

    private static List<string> BuildQueue()
    {
        var q = new List<string>();
        try
        {
            if (FileAccess.FileExists(DataPath))
            {
                using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(DataPath));
                if (doc.RootElement.TryGetProperty("segments", out var segs))
                {
                    foreach (var s in segs.EnumerateArray())
                    {
                        var file = s.TryGetProperty("file", out var f) ? (f.GetString() ?? "") : "";
                        if (string.IsNullOrEmpty(file)) continue;
                        var p = VideoDir + file;
                        if (ResourceLoader.Exists(p)) q.Add(p);
                    }
                }
                if (q.Count > 0) return q;
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙][过场] 序列配置解析失败，改用内置顺序: " + e.Message);
        }

        foreach (var n in FallbackOrder)
        {
            var p = VideoDir + n;
            if (ResourceLoader.Exists(p)) q.Add(p);
        }
        return q;
    }

    public override void _Ready()
    {
        foreach (var p in BuildQueue()) _queue.Add(p);
        BuildUi();

        if (_queue.Count == 0)
        {
            GD.Print("[小狐仙][过场] 一段视频都没找到，直接进对话");
            Finish();
            return;
        }
        GD.Print("[小狐仙][过场] 开始播放 " + _queue.Count + " 段");
        PlayIndex(0);
    }

    private void BuildUi()
    {
        var back = new ColorRect { Color = new Color(0f, 0f, 0f, 1f) };
        back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(back);

        _player = new VideoStreamPlayer { Name = "Player", Expand = true };
        _player.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _player.Finished += OnSegmentFinished;
        AddChild(_player);

        _audio = new AudioStreamPlayer { Name = "CinematicAudio", VolumeDb = -6f };
        AddChild(_audio);

        _title = new Label { Name = "Title", Text = "" };
        _title.AddThemeFontSizeOverride("font_size", 20);
        _title.AddThemeColorOverride("font_color", new Color(1f, 0.9f, 0.75f));
        _title.Position = new Vector2(48, 30);
        AddChild(_title);

        var hint = new Label { Name = "SkipHint", Text = "右键跳过演出" };
        hint.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        hint.Position = new Vector2(-240, -80);
        hint.AddThemeFontSizeOverride("font_size", 22);
        hint.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 0.95f));
        hint.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 1f));
        hint.AddThemeConstantOverride("outline_size", 8);
        AddChild(hint);
    }

    private void PlayIndex(int i)
    {
        _index = i;
        if (_index >= _queue.Count)
        {
            Finish();
            return;
        }

        var path = _queue[_index];
        var shortName = path.Substring(path.LastIndexOf('/') + 1);
        if (_title != null) _title.Text = (_index + 1) + "/" + _queue.Count + "　" + shortName;

        try
        {
            var stream = ResourceLoader.Load<VideoStream>(path);
            if (stream is null)
            {
                GD.PrintErr("[小狐仙][过场] 第 " + (_index + 1) + " 段加载为空，跳过: " + shortName);
                PlayIndex(_index + 1);
                return;
            }
            if (_player != null)
            {
                _player.Stream = stream;
                _player.Play();
            }
            PlayAudioFor(path);
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙][过场] 第 " + (_index + 1) + " 段播放失败，跳过: " + e.Message);
            PlayIndex(_index + 1);
        }
    }

    private void PlayAudioFor(string videoPath)
    {
        try
        {
            if (_audio is null) return;
            var audioPath = videoPath.Substring(0, videoPath.Length - 4) + "_audio.ogg";
            if (!FileAccess.FileExists(audioPath)) return;

            var bytes = FileAccess.GetFileAsBytes(audioPath);
            if (bytes is null || bytes.Length == 0) return;

            var s = AudioStreamOggVorbis.LoadFromBuffer(bytes);
            if (s is null)
            {
                GD.PrintErr("[小狐仙][过场] 音轨解码失败: " + audioPath);
                return;
            }
            _audio.Stream = s;
            _audio.Play();
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙][过场] 音轨播放失败（画面不受影响）: " + e.Message);
        }
    }

    private void OnSegmentFinished()
    {
        try { _audio?.Stop(); } catch { /* 段间静音 */ }
        if (_finished) return;
        PlayIndex(_index + 1);
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is not InputEventMouseButton mb) return;
        if (!mb.Pressed || mb.ButtonIndex != MouseButton.Right) return;
        SkipAll();
        GetViewport().SetInputAsHandled();
    }

    internal void SkipAll()
    {
        if (_finished) return;
        _queue.Clear();
        Finish();
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;

        try { _player?.Stop(); } catch { /* 已释放 */ }
        try { _audio?.Stop(); } catch { /* 同上 */ }

        GuCampfireState.MarkCinematicSeen();
        GD.Print("[小狐仙][过场] 演出结束，进入对话");

        var cb = _onFinished;
        _onFinished = null;
        QueueFree();
        cb?.Invoke();
    }
}
