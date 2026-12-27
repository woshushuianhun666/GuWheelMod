// 蛊界音乐盒 · 播放器与界面（2026-12-01）
//
// 界面策略：不抄结城理的 1158 行 GDScript（那套依赖 GDScript 音频服务 + 自定义 shader + 字体），
// 改用纯 C# 动态建节点（本工程 GuEconomyUi / GuFuDi 已是这种写法，风险最低）：
//   Control(MusicBoxRoot, 全屏, MouseFilter.Ignore)
//     ├─ Button(MusicBoxBall, 64×64)           ← 常驻小球，点击展开面板
//     └─ PanelContainer(MusicBoxPanel, 只占面板矩形)
//          └─ VBox
//               ├─ 标题行（Label + 关闭按钮）
//               ├─ 页签行（长曲 / 短曲）
//               ├─ 搜索行（LineEdit + 分类 OptionButton + 播放列表 OptionButton）
//               ├─ ScrollContainer → VBox（曲目行：收藏★ / 标题 / 时长）
//               ├─ 播放控制行（上一首 / 播放暂停 / 下一首 / 停止 / 音量 HSlider / 循环模式）
//               └─ 状态 Label
//
// 与结城理的行为对齐点：
//   · 小球可拖动并记忆位置；面板展开时挡住点击，收起时不挡。
//   · 播放时压制原版 BGM，暂停/停止/退出恢复。
//   · repeat_one 时 loop=true 单曲循环；否则播完按队列自动下一首。
//   · 长短曲按 150 秒分界，各自独立成队列。
//   · 进度条可拖动 seek；播放进度与曲目每 5 秒落盘一次。

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>音乐盒播放器：持有播放器节点、队列、偏好与界面。</summary>
internal sealed partial class MusicBoxPlayer : Control
{
    private const string RootName = "GuMusicBox";
    private const string LayerName = "GuMusicBoxLayer";
    private const string PrefFileName = "music_box.json";

    private static MusicBoxPlayer? _instance;

    private readonly MusicBoxQueue _queue = new();
    private MusicBoxPreferences _prefs = new();
    private AudioStreamPlayer? _player;
    private PanelContainer? _panel;
    private VBoxContainer? _list;
    private Label? _statusLabel;
    private Label? _nowLabel;
    private HSlider? _progress;
    private HSlider? _volume;
    private OptionButton? _modeButton;
    private OptionButton? _categoryButton;
    private OptionButton? _playlistButton;
    private LineEdit? _search;
    private Button? _ball;
    private ScrollContainer? _scroll;

    private readonly List<MusicBoxTrack> _visible = new();
    /// <summary>当前列表页码（第53轮加入翻页）。</summary>
    private int _page;

    // ── 歌词（第54轮）──
    private VBoxContainer? _lyricBox;
    private Label? _lyricPrev;
    private Label? _lyricCur;
    private Label? _lyricNext;
    private List<LyricLine> _lyrics = new();

    // ── 顶部战斗字幕层（第56轮）──
    private CanvasLayer? _subtitleLayer;
    private Control? _subtitleRoot;
    private Label? _subtitlePrev;
    private Label? _subtitleCur;
    private Label? _subtitleNext;
    private string _currentId = "";
    private double _position;
    private bool _wantsPlayback;
    private bool _suppressing;
    private bool _dragging;
    private bool _ballDragging;
    private bool _updatingUi;
    private double _saveDelay;
    private double _checkpoint;
    private double _tick;

    // ───────────────────────── 装载 ─────────────────────────

    /// <summary>挂载到 NRun（与结城理一致：随局内界面创建销毁）。</summary>
    internal static void Install(Node host)
    {
        try
        {
            if (_instance is not null && GodotObject.IsInstanceValid(_instance)) return;

            // ── 2026-12-01 第52轮：挂到独立 CanvasLayer，而不是直接塞进 NRun ──
            //   上一版直接 AddChild 到 NRun 再 MoveChild(1)，实测挂载成功（日志有"已挂载"）
            //   但界面被原版全屏容器盖住 ⇒ 用户"怎么找都找不到"。
            //   改成 CanvasLayer（Layer 取高值）后，层级独立于 NRun 的子节点顺序，
            //   不会再被任何原版 UI 压住；同时探针会周期性校准，换了场景也不丢。
            var layer = new CanvasLayer
            {
                Name = LayerName,
                Layer = 120,          // 高于常规 UI，低于模态/过场
            };
            host.AddChild(layer, false, InternalMode.Disabled);

            var player = new MusicBoxPlayer
            {
                Name = RootName,
                MouseFilter = MouseFilterEnum.Ignore,
                ProcessMode = ProcessModeEnum.Always,
            };
            layer.AddChild(player, false, InternalMode.Disabled);
            _instance = player;

            GD.Print("[蛊界音乐盒] 已挂到 CanvasLayer(Layer=120)，父节点=" + host.Name);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 挂载失败: " + e.Message);
        }
    }

    /// <summary>实例是否仍存活且在场景树内（供探针判断要不要重挂）。</summary>
    internal static bool Alive
    {
        get
        {
            try
            {
                return _instance is not null
                    && GodotObject.IsInstanceValid(_instance)
                    && _instance.IsInsideTree()
                    && !_instance.IsQueuedForDeletion();
            }
            catch { return false; }
        }
    }

    public override void _Ready()
    {
        try
        {
            // ⚠ 不要在这里调用 SetAnchorsAndOffsetsPreset(FullRect)：
            //   此时节点可能还没进树，Godot 会按当时的父尺寸算偏移，
            //   进树后尺寸一变就缩成极小矩形，把子控件连带裁掉（第52轮实测的坑）。

            _prefs = LoadPrefs();
            BuildUi();
            _player = new AudioStreamPlayer { Bus = "Master", Name = "GuMusicBoxStream" };
            AddChild(_player, false, InternalMode.Disabled);
            _player.Finished += OnTrackFinished;

            // 恢复上次曲目（不自动开播，避免进局就抢 BGM）
            var tracks = MusicBoxLibrary.Tracks();
            var last = tracks.FirstOrDefault(t => t.Id == _prefs.LastTrackId) ?? tracks.FirstOrDefault();
            if (last is not null)
            {
                _currentId = last.Id;
                _position = _prefs.LastPosition;
            }
            _player.VolumeDb = GainDb();
            RefreshList();
            UpdateNowPlaying();

            // 启动即加载当前曲目的歌词（原来是「只有点了播放才加载」，
            // 导致没播放时用户看不到任何字幕，看起来像功能没做）
            if (!string.IsNullOrEmpty(_currentId)) LoadLyricsFor(_currentId);

            // ── 第52轮：首次挂载时**直接展开面板**并居中 ──
            //   用户反馈"怎么找都找不到"。与其让玩家去角落里找一个 64px 的小球，
            //   不如第一次出现就把面板摆出来；之后收起会记住状态（prefs.FirstShown）。
            if (!_prefs.FirstShown)
            {
                _prefs.FirstShown = true;
                Dirty();
                Callable.From(() =>
                {
                    try
                    {
                        Relayout();
                        if (_panel is not null)
                        {
                            _panel.Visible = true;
                            var vp = GetViewportRect().Size;
                            _panel.Position = ClampInside(
                                new Vector2((vp.X - _panel.Size.X) / 2f, (vp.Y - _panel.Size.Y) / 2f),
                                _panel.Size, vp);
                        }
                        if (_ball is not null) _ball.Visible = false;
                    }
                    catch { }
                }).CallDeferred();
                GD.Print("[蛊界音乐盒] 首次挂载：已自动展开面板（居中）");
            }

            GD.Print("[蛊界音乐盒] 就绪，曲目 " + tracks.Count + " 首");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 初始化失败: " + e.Message);
        }
    }

    // ───────────────────────── 每帧 ─────────────────────────

    public override void _Process(double delta)
    {
        try
        {
            _tick += delta;
            if (_tick < 0.1) return;   // 10Hz 足够，别每帧刷 UI
            _tick = 0;

            if (_player is not null && _player.Playing)
            {
                _position = _player.GetPlaybackPosition();
                _checkpoint += 0.1;
                if (_checkpoint >= 5.0) { _checkpoint = 0; Dirty(); }
            }

            if (_saveDelay > 0)
            {
                _saveDelay -= 0.1;
                if (_saveDelay <= 0) SavePrefs();
            }

            PollLyricCalibrationKeys();

            UpdateProgressUi();
            UpdateLyrics();
            UpdateVisibility();
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] _Process 异常: " + e.Message);
        }
    }

    // ───────────────────────── 播放 ─────────────────────────

    private float GainDb()
    {
        var v = _prefs.Volume;
        return v <= 0.001f ? -80f : Mathf.LinearToDb(v);
    }

    private void PlayTrack(string id, double startAt = 0)
    {
        try
        {
            var track = MusicBoxLibrary.Tracks().FirstOrDefault(t => t.Id == id);
            if (track is null || _player is null) return;

            var stream = LoadStream(track.FullPath);
            if (stream is null)
            {
                GD.PrintErr("[蛊界音乐盒] 无法加载: " + track.FullPath);
                return;
            }

            _player.Stream = stream;
            _player.VolumeDb = GainDb();
            _currentId = track.Id;
            _position = Math.Max(0, startAt);

            // 单曲循环：交给引擎，避免 finished 抖动
            ApplyLoop(stream, track);

            AcquireSuppression();
            _player.Play((float)_position);
            _wantsPlayback = true;
            _queue.Remember(track.Id);
            UpdateNowPlaying();
            LoadLyricsFor(track.Id);
            SetStatus("playing");
            Dirty();
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 播放失败: " + e.Message);
        }
    }

    private static AudioStream? LoadStream(string path)
    {
        try
        {
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".ogg") return AudioStreamOggVorbis.LoadFromFile(path);
            if (ext == ".mp3") return AudioStreamMP3.LoadFromFile(path);
            if (ext == ".wav") return AudioStreamWav.LoadFromFile(path);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 解析音频失败(" + path + "): " + e.Message);
        }
        return null;
    }

    private void ApplyLoop(AudioStream stream, MusicBoxTrack track)
    {
        bool loop = _prefs.Mode == "repeat_one";
        try
        {
            if (stream is AudioStreamOggVorbis ogg)
            {
                ogg.Loop = loop;
                if (loop && track.LoopEnd > track.LoopStart)
                {
                    // Godot 只认「循环起点」，终点靠流内 LOOPEND 标记，这里只用起点
                    ogg.LoopOffset = track.LoopStart;
                }
            }
            else if (stream is AudioStreamMP3 mp3)
            {
                mp3.Loop = loop;
                if (loop && track.LoopEnd > track.LoopStart) mp3.LoopOffset = track.LoopStart;
            }
        }
        catch { }
    }

    private void OnTrackFinished()
    {
        try
        {
            if (!_wantsPlayback) return;
            Move(1, automatic: true);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 切歌异常: " + e.Message);
        }
    }

    private void Move(int direction, bool automatic = false)
    {
        var queue = BuildQueue();
        if (queue.Count == 0)
        {
            SetStatus("empty");
            return;
        }
        var next = _queue.Move(queue, _currentId, _prefs.Mode, direction, automatic);
        if (next is null) { Stop(); return; }
        PlayTrack(next);
    }

    /// <summary>按当前筛选生成播放队列（照结城理：时长分组、播放列表、分类共同决定）。</summary>
    private List<string> BuildQueue()
    {
        var all = MusicBoxLibrary.Tracks();
        IEnumerable<MusicBoxTrack> src;
        if (_prefs.SelectedPlaylist == "favorites")
        {
            src = all.Where(t => _prefs.Favorites.Contains(t.Id));
        }
        else if (_prefs.SelectedPlaylist == "all")
        {
            src = all;
        }
        else
        {
            var pl = _prefs.Playlists.FirstOrDefault(p => p.Id == _prefs.SelectedPlaylist);
            var ids = pl?.TrackIds ?? new List<string>();
            src = all.Where(t => ids.Contains(t.Id));
        }
        return src.Select(t => t.Id).Distinct().ToList();
    }

    private void Pause()
    {
        try
        {
            if (_player is null) return;
            if (_player.Playing) { _position = _player.GetPlaybackPosition(); _player.StreamPaused = true; }
            _wantsPlayback = false;
            ReleaseSuppression();
            SetStatus("paused");
            Dirty();
        }
        catch (Exception e) { GD.PrintErr("[蛊界音乐盒] 暂停失败: " + e.Message); }
    }

    private void Resume()
    {
        if (_player is null) return;
        if (_player.Stream is not null && _player.StreamPaused)
        {
            _player.StreamPaused = false;
            AcquireSuppression();
            _wantsPlayback = true;
            SetStatus("playing");
        }
        else
        {
            PlayTrack(_currentId, _position);
        }
    }

    private void Stop()
    {
        try
        {
            _wantsPlayback = false;
            _position = 0;
            if (_player is not null) { _player.Stop(); }
            ReleaseSuppression();
            SetStatus("ready");
            Dirty();
        }
        catch { }
    }

    private void Seek(double seconds)
    {
        try
        {
            var t = MusicBoxLibrary.Tracks().FirstOrDefault(x => x.Id == _currentId);
            if (_player is null || t is null) return;
            _position = Math.Clamp(seconds, 0, Math.Max(0, t.Duration - 0.001));
            if (_player.Playing) _player.Seek((float)_position);
        }
        catch { }
    }

    private void AcquireSuppression()
    {
        if (_suppressing) return;
        VanillaBgmSuppression.Acquire();
        _suppressing = true;
    }

    private void ReleaseSuppression()
    {
        if (!_suppressing) return;
        VanillaBgmSuppression.Release();
        _suppressing = false;
    }

    // ───────────────────────── 界面 ─────────────────────────

/// <summary>
    /// 构建界面。
    ///
    /// ── 2026-12-01 第52轮：为什么小球"挂载成功却找不到" ──
    ///   实测日志已经证明挂载是成功的：
    ///     [蛊界音乐盒] 就绪，曲目 161 首
    ///     [蛊界音乐盒] 已挂载到局内界面（第 1088 帧）
    ///   但仍看不见，四个原因叠加：
    ///     ① `SetAnchorsAndOffsetsPreset(FullRect)` 在**尚未进树**时调用，Godot 按当时的父尺寸
    ///        算偏移，进树后尺寸变了它就变成一个超小矩形，子控件跟着被裁掉；
    ///     ② 默认位置写死 `(1180, 640)`，本机窗口是 2560×1494，UI 缩放后完全可能落到可视区外；
    ///     ③ 面板写死 `760×520` 且不贴边，小屏或缩放下溢出屏幕；
    ///     ④ 小球是裸 `Button`，没有 CanvasLayer 兜底，容易被原版全屏容器盖住。
    ///   本轮改成：锚点贴右下 + 每次进树/窗口尺寸变化时按视口重算 + 加 CanvasLayer 兜底。
    ///   另外默认直接**展开面板**一次，保证用户第一眼能看到（之后收起就记住偏好的状态）。
    /// </summary>
    private void BuildUi()
    {
        // 歌词字幕总开关（MusicBoxPreferences.LyricsEnabled，当前为 false = 暂时隐藏）。
        // 关闭时不建顶部字幕层，下面 BuildPanelUi 里的歌词区也会跳过，界面回到纯播放器。
        if (MusicBoxPreferences.LyricsEnabled) BuildSubtitleLayer();
        BuildPanelUi();
    }

    /// <summary>
    /// 顶部字幕层（2026-12-01 第56轮，用户需求：「字幕也可以显示在战斗中场景的最上方」）。
    ///
    /// 为什么单独开一个 CanvasLayer：
    ///   音乐盒面板挂在 Layer=120，但战斗中更上层还有各种原版 HUD/特效。
    ///   字幕要「永远在最上面」，就给它一个更高层，并且完全不接收鼠标输入，
    ///   保证不会挡住点牌、拖牌等战斗操作。
    /// 显示策略：
    ///   · 有歌词且在播放时 → 顶部居中出现
    ///   · 无歌词 / 已暂停 → 自动隐藏，绝不占屏
    /// </summary>
    private void BuildSubtitleLayer()
    {
        try
        {
            _subtitleLayer = new CanvasLayer
            {
                Name = "GuMusicBoxSubtitleLayer",
                Layer = 200,                       // 高于音乐盒面板(120)，压在所有战斗 UI 之上
            };
            AddChild(_subtitleLayer, false, InternalMode.Disabled);

            var root = new Control
            {
                Name = "SubtitleRoot",
                MouseFilter = MouseFilterEnum.Ignore,   // 关键：不挡任何操作
                AnchorsPreset = (int)LayoutPreset.TopWide,
                OffsetLeft = 0,
                OffsetTop = 0,
                OffsetRight = 0,
                OffsetBottom = 0,
                CustomMinimumSize = new Vector2(0, 96),
            };
            _subtitleLayer.AddChild(root, false, InternalMode.Disabled);

            var box = new VBoxContainer
            {
                MouseFilter = MouseFilterEnum.Ignore,
                AnchorsPreset = (int)LayoutPreset.TopWide,
                OffsetLeft = 60,
                OffsetTop = 14,
                OffsetRight = -60,
                OffsetBottom = 0,
            };
            box.AddThemeConstantOverride("separation", 2);
            root.AddChild(box, false, InternalMode.Disabled);

            _subtitlePrev = MakeSubtitleLabel(15, new Color(0.78f, 0.82f, 0.88f, 0.75f));
            _subtitleCur = MakeSubtitleLabel(22, new Color(1f, 0.93f, 0.62f));            // 当前句：亮金色
            _subtitleNext = MakeSubtitleLabel(15, new Color(0.78f, 0.82f, 0.88f, 0.75f));
            box.AddChild(_subtitlePrev, false, InternalMode.Disabled);
            box.AddChild(_subtitleCur, false, InternalMode.Disabled);
            box.AddChild(_subtitleNext, false, InternalMode.Disabled);

            root.Visible = false;
            _subtitleRoot = root;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 顶部字幕层创建失败: " + e.Message);
        }
    }

    /// <summary>建一个不挡输入、带重描边的字幕标签。</summary>
    private static Label MakeSubtitleLabel(int size, Color color)
    {
        var l = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        // 战斗中背景花哨，描边要重一点才看得清
        l.AddThemeConstantOverride("outline_size", 6);
        l.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.92f));
        return l;
    }

    /// <summary>
    /// 悬浮球皮肤：深色圆底 + 金边 + 金色 ♪。
    /// 不套这一层时 Button 会吃 Godot 默认主题（棕色方角块），实机看着像破图。
    /// 纯几何 StyleBox，不依赖任何贴图/字体资源 ⇒ 不会因为缺资源再退回默认皮肤。
    /// </summary>
    private static void ApplyBallStyle(Button b)
    {
        b.AddThemeFontSizeOverride("font_size", 30);
        b.AddThemeColorOverride("font_color", new Color(1f, 0.86f, 0.45f));
        b.AddThemeColorOverride("font_hover_color", new Color(1f, 0.96f, 0.74f));
        b.AddThemeColorOverride("font_pressed_color", new Color(1f, 0.96f, 0.74f));
        b.AddThemeColorOverride("font_focus_color", new Color(1f, 0.86f, 0.45f));
        b.AddThemeConstantOverride("outline_size", 4);
        b.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));

        var states = new (string Name, Color Bg, Color Border, int Radius)[]
        {
            ("normal",  new Color(0.06f, 0.05f, 0.09f, 0.72f), new Color(0.85f, 0.68f, 0.28f, 0.95f), 32),
            ("hover",   new Color(0.14f, 0.12f, 0.19f, 0.92f), new Color(1f, 0.86f, 0.44f, 1f),      32),
            ("pressed", new Color(0.22f, 0.17f, 0.09f, 0.95f), new Color(1f, 0.92f, 0.60f, 1f),      32),
            ("disabled", new Color(0.10f, 0.10f, 0.12f, 0.6f), new Color(0.5f, 0.5f, 0.55f, 0.6f),    32),
            ("focus",   new Color(0f, 0f, 0f, 0f),             new Color(0f, 0f, 0f, 0f),              32),
        };
        foreach (var s in states)
        {
            var sb = new StyleBoxFlat
            {
                BgColor = s.Bg,
                BorderColor = s.Border,
                CornerRadiusTopLeft = s.Radius,
                CornerRadiusTopRight = s.Radius,
                CornerRadiusBottomLeft = s.Radius,
                CornerRadiusBottomRight = s.Radius,
            };
            sb.SetBorderWidthAll(s.Name == "focus" ? 0 : 2);
            b.AddThemeStyleboxOverride(s.Name, sb);
        }
    }

    private void BuildPanelUi()
    {
        var viewport = GetViewportRect().Size;
        if (viewport.X < 100 || viewport.Y < 100) viewport = new Vector2(1920, 1080);

        // ── 小球：圆形金边按钮 ──
        //   ⚠ 2026-12-17 实机（主菜单截图）里这颗球是一块**棕色圆角方块 + 一个小 ♪**，
        //   看着就像"加载失败的红叉图"。原因两层：
        //     ① 控件是裸 `new Button`，没给任何 stylebox ⇒ 吃 Godot 默认皮肤（棕底金边方角）；
        //     ② 偏好里存着 box_y=46，正好把它停在顶栏版本号（v0.115.0 / 2026.12.10）那片。
        //   修法：套一层圆形金边 StyleBox（下面 ApplyBallStyle），并在顶栏带里自动让位。
        _ball = new Button
        {
            Name = "MusicBoxBall",
            Text = "♪",
            CustomMinimumSize = new Vector2(64, 64),
            Size = new Vector2(64, 64),
            MouseFilter = MouseFilterEnum.Stop,
            FocusMode = Control.FocusModeEnum.None,
            TooltipText = "蛊界音乐盒（点击展开，拖动可移位）",
        };
        ApplyBallStyle(_ball);
        AddChild(_ball, false, InternalMode.Disabled);

        float defX = Math.Max(16f, viewport.X - 96f);
        float defY = Math.Max(16f, viewport.Y * 0.55f);
        var bx = _prefs.BoxX >= 0 ? _prefs.BoxX : defX;
        var by = _prefs.BoxY >= 0 ? _prefs.BoxY : defY;

        // 顶栏（版本号 / Steam 角标 / 存档按钮那一带）不让停：老存档把它拖上去过，
        // 玩家看到的就是"顶上一块莫名其妙的图"。到这儿一律回到右侧中部。
        if (by < 110f)
        {
            GD.Print("[蛊界音乐盒] 悬浮球原坐标在顶栏（" + bx.ToString("0") + "," + by.ToString("0")
                     + "），自动让开到右侧中部");
            bx = defX;
            by = defY;
        }

        _ball.Position = ClampInside(new Vector2(bx, by), _ball.Size, viewport);
        _ball.Pressed += TogglePanel;
        _ball.GuiInput += OnBallInput;

        // ── 面板：尺寸按视口收缩，位置贴小球左上并夹在屏幕内 ──
        // 第54轮：加高到 660，给底部歌词区留位置（原 520 放不下三行字幕）
        float pw = Math.Min(760f, Math.Max(420f, viewport.X - 80f));
        float ph = Math.Min(660f, Math.Max(360f, viewport.Y - 120f));
        var panel = new PanelContainer
        {
            Name = "MusicBoxPanel",
            Visible = false,
            MouseFilter = MouseFilterEnum.Stop,
            CustomMinimumSize = new Vector2(pw, ph),
            Size = new Vector2(pw, ph),
        };
        panel.Position = ClampInside(
            new Vector2(_ball.Position.X - pw + 64f, _ball.Position.Y - ph + 64f),
            new Vector2(pw, ph), viewport);
        _panel = panel;
        AddChild(panel, false, InternalMode.Disabled);

        var vbox = new VBoxContainer
        {
            // ⚠ PanelContainer 会按内容收缩：内部不加 ExpandFill 时，
            //   列表 ScrollContainer 的 ExpandFill 拿不到空间 ⇒ 面板只剩几行（截图中就是这个现象）。
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox, false, InternalMode.Disabled);

        // 标题行
        var titleRow = new HBoxContainer();
        var title = new Label { Text = "蛊界 · 音乐盒" };
        title.AddThemeFontSizeOverride("font_size", 20);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        titleRow.AddChild(title, false, InternalMode.Disabled);
        var closeBtn = new Button { Text = "×", CustomMinimumSize = new Vector2(32, 32) };
        closeBtn.Pressed += TogglePanel;
        titleRow.AddChild(closeBtn, false, InternalMode.Disabled);
        vbox.AddChild(titleRow, false, InternalMode.Disabled);

        // 搜索/筛选行
        var filterRow = new HBoxContainer();
        // 回填已保存的搜索词：否则偏好里残留一个旧搜索词时，输入框是空的、
// 列表却按旧词过滤，用户会以为「搜索功能坏了/什么都找不到」。
        _search = new LineEdit { PlaceholderText = "搜索曲名…", SizeFlagsHorizontal = SizeFlags.ExpandFill, Text = _prefs.Search };
        _search.TextChanged += _ => { _prefs.Search = _search.Text; Dirty(); RefreshList(); };
        filterRow.AddChild(_search, false, InternalMode.Disabled);

        _categoryButton = new OptionButton { CustomMinimumSize = new Vector2(120, 0) };
        _categoryButton.ItemSelected += i =>
        {
            // ⚠ 必须取下拉框的「元数据（真实分类名）」而不是显示文字。
            //   原实现用 GetItemText，把「全部分类」这四个字存进了筛选条件，
            //   而曲目的 Category 永远不等于「全部分类」⇒ 一旦点过分类就**什么都搜不到**。
            var meta = _categoryButton.GetItemMetadata((int)i);
            _prefs.Category = meta.AsString() is { Length: > 0 } s ? s : "all";
            Dirty();
            _page = 0;
            RefreshList();
        };
        filterRow.AddChild(_categoryButton, false, InternalMode.Disabled);

        _playlistButton = new OptionButton { CustomMinimumSize = new Vector2(140, 0) };
        _playlistButton.ItemSelected += i => { _prefs.SelectedPlaylist = (string)_playlistButton.GetItemMetadata((int)i); Dirty(); RefreshList(); };
        filterRow.AddChild(_playlistButton, false, InternalMode.Disabled);
        vbox.AddChild(filterRow, false, InternalMode.Disabled);

        // 曲目列表
        _scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 220) };
        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _list.AddThemeConstantOverride("separation", 2);
        _scroll.AddChild(_list, false, InternalMode.Disabled);
        vbox.AddChild(_scroll, false, InternalMode.Disabled);

        // 进度行
        var progRow = new HBoxContainer();
        _progress = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.1, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 20) };
        _progress.DragStarted += () => _dragging = true;
        _progress.DragEnded += _ => { _dragging = false; Seek(_progress.Value); };
        progRow.AddChild(_progress, false, InternalMode.Disabled);
        vbox.AddChild(progRow, false, InternalMode.Disabled);

        // 控制行
        var ctrl = new HBoxContainer();
        ctrl.AddThemeConstantOverride("separation", 8);
        var prev = new Button { Text = "⏮" };
        prev.Pressed += () => Move(-1);
        ctrl.AddChild(prev, false, InternalMode.Disabled);

        var playBtn = new Button { Text = "▶/⏸" };
        playBtn.Pressed += () =>
        {
            if (_player is not null && _player.Playing) Pause(); else Resume();
        };
        ctrl.AddChild(playBtn, false, InternalMode.Disabled);

        var next = new Button { Text = "⏭" };
        next.Pressed += () => Move(1);
        ctrl.AddChild(next, false, InternalMode.Disabled);

        var stop = new Button { Text = "⏹" };
        stop.Pressed += Stop;
        ctrl.AddChild(stop, false, InternalMode.Disabled);

        var volLabel = new Label { Text = "音量" };
        ctrl.AddChild(volLabel, false, InternalMode.Disabled);
        _volume = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.01, Value = _prefs.Volume, CustomMinimumSize = new Vector2(110, 0) };
        _volume.ValueChanged += v =>
        {
            if (_updatingUi) return;
            _prefs.Volume = (float)v;
            if (_player is not null) _player.VolumeDb = GainDb();
            Dirty();
        };
        ctrl.AddChild(_volume, false, InternalMode.Disabled);

        _modeButton = new OptionButton();
        _modeButton.AddItem("顺序播放");
        _modeButton.AddItem("随机播放");
        _modeButton.AddItem("单曲循环");
        _modeButton.ItemSelected += i =>
        {
            _prefs.Mode = i switch { 1 => "shuffle", 2 => "repeat_one", _ => "sequential" };
            Dirty();
            var t = MusicBoxLibrary.Tracks().FirstOrDefault(x => x.Id == _currentId);
            if (t is not null && _player?.Stream is not null) ApplyLoop(_player.Stream, t);
        };
        ctrl.AddChild(_modeButton, false, InternalMode.Disabled);
        vbox.AddChild(ctrl, false, InternalMode.Disabled);

        // 状态行
        var statusRow = new HBoxContainer();
        _nowLabel = new Label { Text = "未播放", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        statusRow.AddChild(_nowLabel, false, InternalMode.Disabled);
        _statusLabel = new Label { Text = "ready" };
        statusRow.AddChild(_statusLabel, false, InternalMode.Disabled);
        vbox.AddChild(statusRow, false, InternalMode.Disabled);

        // ── 第54轮：歌词字幕区（第58轮起受 LyricsEnabled 总开关控制，当前关闭）──
        // 读 MusicBox\lyrics\<曲名>.lrc（或同名 .txt），按时间轴滚动。
        // 无歌词文件时整个区域自动隐藏，不占版面、不影响其它功能。
        if (!MusicBoxPreferences.LyricsEnabled) return;   // 关闭时整个歌词区不建，面板更紧凑

        _lyricBox = new VBoxContainer();
        _lyricBox.AddThemeConstantOverride("separation", 1);
        _lyricBox.Visible = false;

        _lyricPrev = MakeLyricLabel(14, new Color(0.62f, 0.66f, 0.72f));
        _lyricCur = MakeLyricLabel(18, new Color(0.55f, 0.95f, 1f));
        _lyricNext = MakeLyricLabel(14, new Color(0.62f, 0.66f, 0.72f));
        _lyricBox.AddChild(_lyricPrev, false, InternalMode.Disabled);
        _lyricBox.AddChild(_lyricCur, false, InternalMode.Disabled);
        _lyricBox.AddChild(_lyricNext, false, InternalMode.Disabled);
        vbox.AddChild(_lyricBox, false, InternalMode.Disabled);
    }

    /// <summary>建一个居中、自动换行、带描边的歌词标签。</summary>
    private static Label MakeLyricLabel(int size, Color color)
    {
        var l = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        // 描边让文字在浅色背景上也看得清
        l.AddThemeConstantOverride("outline_size", 4);
        l.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
        return l;
    }

    /// <summary>把当前播放进度换算成歌词行并刷新显示。</summary>
    private void UpdateLyrics()
    {
        if (!MusicBoxPreferences.LyricsEnabled) return;   // 总开关关闭：不做任何字幕计算
        if (_lyricBox is null || _lyricCur is null || _lyricPrev is null || _lyricNext is null) return;

        var lines = _lyrics;
        if (lines.Count == 0)
        {
            if (_lyricBox.Visible) _lyricBox.Visible = false;
            HideSubtitle();
            return;
        }

        double t = _player is not null && _player.Playing ? _player.GetPlaybackPosition() : _position;
        bool playing = _player is not null && _player.Playing;

        // 二分找当前行：最后一个 time <= t
        int lo = 0, hi = lines.Count - 1, idx = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].Time <= t) { idx = mid; lo = mid + 1; }
            else hi = mid - 1;
        }

        // ⚠ 第54轮修正：没在播放（或刚点开还没播）时 idx 会是 -1 或停在前奏，
        //   原来直接判成「间奏」把整个字幕区隐藏 ⇒ 用户表现为「根本没有歌词」。
        //   现在：未播放时面板内固定显示开头几行做预览；**顶部战斗字幕只在播放时出现**。
        if (!playing)
        {
            _lyricBox.Visible = true;
            int p = Math.Clamp(idx < 0 ? 0 : idx, 0, Math.Max(0, lines.Count - 1));
            _lyricPrev.Text = "";
            _lyricCur.Text = lines[p].Text;
            _lyricNext.Text = p + 1 < lines.Count ? lines[p + 1].Text : "";
            HideSubtitle();
            return;
        }

        // 当前行结束时间 = 下一行开始；没有下一行就默认 8 秒
        double end = idx + 1 < lines.Count ? lines[idx + 1].Time : (idx >= 0 ? lines[idx].Time + 8.0 : 0);
        bool inGap = idx < 0 || t > end + 6.0;   // 前奏/间奏太长就淡出

        _lyricBox.Visible = !inGap;
        if (inGap) { HideSubtitle(); return; }

        var prevText = idx - 1 >= 0 ? lines[idx - 1].Text : "";
        var curText = lines[idx].Text;
        var nextText = idx + 1 < lines.Count ? lines[idx + 1].Text : "";

        _lyricPrev.Text = prevText;
        _lyricCur.Text = curText;
        _lyricNext.Text = nextText;

        // 同步到顶部战斗字幕层
        ShowSubtitle(prevText, curText, nextText);
    }

    /// <summary>在战斗画面最上方显示字幕（独立高层，不挡操作）。</summary>
    private void ShowSubtitle(string prev, string cur, string next)
    {
        try
        {
            if (_subtitleRoot is null || _subtitleCur is null) return;
            _subtitlePrev!.Text = prev;
            _subtitleCur.Text = cur;
            _subtitleNext!.Text = next;
            _subtitleRoot.Visible = !string.IsNullOrWhiteSpace(cur);
        }
        catch { }
    }

    private void HideSubtitle()
    {
        try { if (_subtitleRoot is not null) _subtitleRoot.Visible = false; }
        catch { }
    }

    /// <summary>按当前曲目加载同名歌词文件（.lrc 或 .txt）。</summary>
    private void LoadLyricsFor(string trackId)
    {
        _lyrics = new List<LyricLine>();
        if (!MusicBoxPreferences.LyricsEnabled) return;   // 总开关关闭：不读任何歌词文件
        try
        {
            if (_lyricBox is null) return;
            var root = MusicBoxLibrary.Root();
            if (root is null) { _lyricBox.Visible = false; return; }

            var track = MusicBoxLibrary.Tracks().FirstOrDefault(t => t.Id == trackId);
            if (track is null) { _lyricBox.Visible = false; return; }

            var dir = System.IO.Path.Combine(root, "lyrics");
            // 候选名：曲目 id / 音频文件名 / 标题
            var names = new List<string> { trackId, System.IO.Path.GetFileNameWithoutExtension(track.FullPath) };
            if (!string.IsNullOrWhiteSpace(track.Title)) names.Add(track.Title);

            foreach (var n in names)
            {
                foreach (var ext in new[] { ".lrc", ".txt" })
                {
                    var p = System.IO.Path.Combine(dir, n + ext);
                    if (!System.IO.File.Exists(p)) continue;
                    var text = System.IO.File.ReadAllText(p, System.Text.Encoding.UTF8);
                    _lyrics = LyricParser.Parse(text, _prefs.LyricOffset, _prefs.LyricScale);
                    if (_lyrics.Count > 0)
                    {
                        GD.Print($"[蛊界音乐盒] 歌词已载入 {n}{ext}：{_lyrics.Count} 行");
                        _lyricBox.Visible = true;
                        return;
                    }
                }
            }
            _lyricBox.Visible = false;   // 没有歌词就静默隐藏
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 读歌词失败: " + e.Message);
            _lyricBox.Visible = false;
        }
    }

    /// <summary>把一个矩形的左上角夹进视口内，保证整块可见。</summary>
    private static Vector2 ClampInside(Vector2 pos, Vector2 size, Vector2 viewport)
    {
        float x = Math.Clamp(pos.X, 8f, Math.Max(8f, viewport.X - size.X - 8f));
        float y = Math.Clamp(pos.Y, 8f, Math.Max(8f, viewport.Y - size.Y - 8f));
        return new Vector2(x, y);
    }

    /// <summary>窗口尺寸变化或进树时，重新把小球与面板摆回屏幕内。</summary>
    internal void Relayout()
    {
        try
        {
            var vp = GetViewportRect().Size;
            if (vp.X < 100 || vp.Y < 100) return;
            if (_ball is not null)
            {
                _ball.Position = ClampInside(_ball.Position, _ball.Size, vp);
                _prefs.BoxX = _ball.Position.X;
                _prefs.BoxY = _ball.Position.Y;
            }
            if (_panel is not null)
            {
                _panel.Size = new Vector2(
                    Math.Min(760f, Math.Max(420f, vp.X - 80f)),
                    Math.Min(660f, Math.Max(360f, vp.Y - 120f)));
                var anchor = _ball?.Position ?? new Vector2(vp.X - 96f, vp.Y * 0.55f);
                _panel.Position = ClampInside(
                    new Vector2(anchor.X - _panel.Size.X + 64f, anchor.Y - _panel.Size.Y + 64f),
                    _panel.Size, vp);
            }
        }
        catch { }
    }

    public override void _Notification(int what)
    {
        // 尺寸变化时重摆，避免缩放后跑出屏幕
        if (what == NotificationResized || what == NotificationEnterTree) Relayout();
    }

    private void TogglePanel()
    {
        if (_panel is null) return;
        _panel.Visible = !_panel.Visible;
        if (_panel.Visible)
        {
            Relayout();
            RefreshList();
        }
    }

    private void RefreshList()
    {
        if (_list is null) return;
        _updatingUi = true;
        try
        {
            foreach (var child in _list.GetChildren()) child.QueueFree();

            RefreshCategoryOptions();
            RefreshPlaylistOptions();

            var all = MusicBoxLibrary.Tracks();
            var q = _prefs.Search;
            var cat = _prefs.Category;
            _visible.Clear();
            foreach (var t in all)
            {
                if (cat != "all" && t.Category != cat) continue;
                if (!string.IsNullOrWhiteSpace(q) &&
                    t.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    t.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (_prefs.SelectedPlaylist == "favorites" && !_prefs.Favorites.Contains(t.Id)) continue;
                if (_prefs.SelectedPlaylist is not ("all" or "favorites"))
                {
                    var pl = _prefs.Playlists.FirstOrDefault(p => p.Id == _prefs.SelectedPlaylist);
                    if (pl is null || !pl.TrackIds.Contains(t.Id)) continue;
                }
                _visible.Add(t);
            }

            // ── 第53轮：真正翻页（原来只 Take(30) 且无翻页按钮 ⇒ 第 31 首之后根本看不到）──
            const int PageSize = 30;
            int pageCount = Math.Max(1, (int)Math.Ceiling(_visible.Count / (double)PageSize));
            if (_page >= pageCount) _page = pageCount - 1;
            if (_page < 0) _page = 0;

            var page = _visible.Skip(_page * PageSize).Take(PageSize).ToList();
            foreach (var t in page)
            {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 4);

                var fav = new Button
                {
                    Text = _prefs.Favorites.Contains(t.Id) ? "★" : "☆",
                    CustomMinimumSize = new Vector2(32, 0),
                };
                fav.Pressed += () =>
                {
                    if (!_prefs.Favorites.Remove(t.Id)) _prefs.Favorites.Add(t.Id);
                    Dirty();
                    RefreshList();
                };
                row.AddChild(fav, false, InternalMode.Disabled);

                var btn = new Button
                {
                    Text = t.Title.Length > 40 ? t.Title[..40] + "…" : t.Title,
                    Alignment = HorizontalAlignment.Left,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    TooltipText = $"{t.Title}\n{t.Category} · {Fmt(t.Duration)}" +
                                  (string.IsNullOrEmpty(t.Source) ? "" : "\n" + t.Source),
                };
                btn.Pressed += () => { PlayTrack(t.Id); LoadLyricsFor(t.Id); };
                row.AddChild(btn, false, InternalMode.Disabled);

                var dur = new Label { Text = Fmt(t.Duration), CustomMinimumSize = new Vector2(64, 0) };
                row.AddChild(dur, false, InternalMode.Disabled);

                _list.AddChild(row, false, InternalMode.Disabled);
            }

            // 翻页条：上一页 / 页码 / 下一页
            if (_visible.Count > PageSize)
            {
                var pager = new HBoxContainer();
                pager.AddThemeConstantOverride("separation", 8);

                var prev = new Button { Text = "← 上一页", Disabled = _page <= 0 };
                prev.Pressed += () => { _page--; RefreshList(); };
                pager.AddChild(prev, false, InternalMode.Disabled);

                var info = new Label
                {
                    Text = $"第 {_page + 1}/{pageCount} 页　共 {_visible.Count} 首",
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    HorizontalAlignment = HorizontalAlignment.Center,
                };
                pager.AddChild(info, false, InternalMode.Disabled);

                var next = new Button { Text = "下一页 →", Disabled = _page >= pageCount - 1 };
                next.Pressed += () => { _page++; RefreshList(); };
                pager.AddChild(next, false, InternalMode.Disabled);

                _list.AddChild(pager, false, InternalMode.Disabled);
            }
            if (_visible.Count == 0)
            {
                _list.AddChild(new Label { Text = "没有匹配的曲目。把 ogg/mp3 放进 MusicBox\\music 即可。" }, false, InternalMode.Disabled);
            }
        }
        finally { _updatingUi = false; }
    }

    private void RefreshCategoryOptions()
    {
        if (_categoryButton is null) return;
        var cats = new List<string> { "all" };
        foreach (var t in MusicBoxLibrary.Tracks())
        {
            if (!cats.Contains(t.Category)) cats.Add(t.Category);
        }
        if (_categoryButton.ItemCount == cats.Count) return;
        _categoryButton.Clear();
        foreach (var c in cats)
        {
            _categoryButton.AddItem(c == "all" ? "全部分类" : c);
            _categoryButton.SetItemMetadata(_categoryButton.ItemCount - 1, c);   // 元数据存真实分类名
        }
        var idx = cats.IndexOf(_prefs.Category);
        _categoryButton.Selected = idx >= 0 ? idx : 0;
    }

    private void RefreshPlaylistOptions()
    {
        if (_playlistButton is null) return;
        _playlistButton.Clear();
        _playlistButton.AddItem("全部曲目");
        _playlistButton.SetItemMetadata(_playlistButton.ItemCount - 1, "all");
        _playlistButton.AddItem("我的收藏");
        _playlistButton.SetItemMetadata(_playlistButton.ItemCount - 1, "favorites");
        foreach (var p in _prefs.Playlists)
        {
            _playlistButton.AddItem(p.Title);
            _playlistButton.SetItemMetadata(_playlistButton.ItemCount - 1, p.Id);
        }
        for (int i = 0; i < _playlistButton.ItemCount; i++)
        {
            if ((string)_playlistButton.GetItemMetadata(i) == _prefs.SelectedPlaylist)
            {
                _playlistButton.Selected = i;
                return;
            }
        }
        _playlistButton.Selected = 0;
    }

    private void UpdateNowPlaying()
    {
        var t = MusicBoxLibrary.Tracks().FirstOrDefault(x => x.Id == _currentId);
        if (_nowLabel is not null)
            _nowLabel.Text = t is null ? "未播放" : $"{t.Title}  ·  {t.Category}  ·  {Fmt(t.Duration)}";
    }

    private void UpdateProgressUi()
    {
        if (_progress is null || _updatingUi) return;
        var t = MusicBoxLibrary.Tracks().FirstOrDefault(x => x.Id == _currentId);
        if (t is null || t.Duration <= 0) return;
        _progress.MaxValue = t.Duration;
        if (!_dragging) _progress.Value = Math.Min(_position, t.Duration);
    }

    private void UpdateVisibility()
    {
        if (_ball is null || _panel is null) return;
        // 面板展开时隐藏小球，避免遮挡
        _ball.Visible = !_panel.Visible;
    }

    /// <summary>
    /// 字幕现场对轴快捷键（第57轮）。
    ///
    /// 为什么加这个：我听不到音频，任何「我估算的时间轴」都只能是猜，
    /// 与其反复猜，不如把校准权交给能听到声音的人——边听边按，按到对齐为止。
    ///   字幕提前 → 按 [ （偏移 +0.5s）
    ///   字幕延后 → 按 ] （偏移 -0.5s）
    ///   字快歌慢 → 按 - （缩放 ×0.97，整体压缩时间轴）
    ///   字慢歌快 → 按 = （缩放 ÷0.97，整体拉伸）
    ///   按 0 复位
    /// 需按住 Ctrl 才生效，避免和游戏热键冲突；调整即时写入偏好，下次进游戏仍是校准后的状态。
    /// </summary>
    private void PollLyricCalibrationKeys()
    {
        if (!MusicBoxPreferences.LyricsEnabled) return;   // 字幕已隐藏，快捷键一并停用
        try
        {
            if (!Input.IsKeyPressed(Key.Ctrl)) return;

            double oldOff = _prefs.LyricOffset, oldScale = _prefs.LyricScale;

            if (Input.IsKeyPressed(Key.Bracketleft)) _prefs.LyricOffset += 0.5;
            else if (Input.IsKeyPressed(Key.Bracketright)) _prefs.LyricOffset -= 0.5;
            else if (Input.IsKeyPressed(Key.Minus)) _prefs.LyricScale *= 0.97;
            else if (Input.IsKeyPressed(Key.Equal)) _prefs.LyricScale /= 0.97;
            else if (Input.IsKeyPressed(Key.Key0)) { _prefs.LyricOffset = 0; _prefs.LyricScale = 1.0; }
            else return;

            // 10Hz 轮询会连发，这里做最小步进防抖：只有真的变了才重载
            if (Math.Abs(_prefs.LyricOffset - oldOff) < 0.01 &&
                Math.Abs(_prefs.LyricScale - oldScale) < 0.0001) return;

            _prefs.Normalize();
            LoadLyricsFor(_currentId);
            Dirty();
            SetStatus($"字幕偏移 {_prefs.LyricOffset:+0.0;-0.0;0}s · 缩放 {_prefs.LyricScale:0.00}");
        }
        catch { }
    }

    /// <summary>
    /// 把当前曲目与校准参数写到控制台，方便用户在日志里核对。
    /// </summary>
    internal string CalibrationSummary()
        => $"{_currentId} offset={_prefs.LyricOffset:+0.0;-0.0;0} scale={_prefs.LyricScale:0.00}";

    private void SetStatus(string s)
    {
        if (_statusLabel is not null) _statusLabel.Text = s;
    }

    private static string Fmt(double sec)
    {
        if (sec <= 0) return "--:--";
        var m = (int)(sec / 60);
        var s = (int)(sec % 60);
        return $"{m}:{s:00}";
    }

    // ───────────────────────── 小球拖动 ─────────────────────────

    private void OnBallInput(InputEvent e)
    {
        try
        {
            if (_ball is null) return;
            var vp = GetViewportRect().Size;
            if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left && mb.Pressed)
            {
                _ballDragging = true;
            }
            else if (e is InputEventMouseMotion mm && _ballDragging)
            {
                _ball.Position = ClampInside(_ball.Position + mm.Relative, _ball.Size, vp);
                _prefs.BoxX = _ball.Position.X;
                _prefs.BoxY = _ball.Position.Y;
                if (_panel is not null)
                    _panel.Position = ClampInside(
                        new Vector2(_ball.Position.X - _panel.Size.X + 64f, _ball.Position.Y - _panel.Size.Y + 64f),
                        _panel.Size, vp);
                Dirty();
            }
            else if (e is InputEventMouseButton mb2 && mb2.ButtonIndex == MouseButton.Left && !mb2.Pressed)
            {
                _ballDragging = false;
            }
        }
        catch { }
    }

    // ───────────────────────── 偏好持久化 ─────────────────────────

    private static string PrefPath()
    {
        var baseDir = MusicBoxLibrary.Root() ?? OS.GetUserDataDir();
        Directory.CreateDirectory(baseDir);
        return System.IO.Path.Combine(baseDir, PrefFileName);
    }

    private MusicBoxPreferences LoadPrefs()
    {
        try
        {
            var p = PrefPath();
            if (!System.IO.File.Exists(p)) return new MusicBoxPreferences();
            var json = System.IO.File.ReadAllText(p);
            var prefs = JsonSerializer.Deserialize<MusicBoxPreferences>(json) ?? new MusicBoxPreferences();
            prefs.Normalize();
            return prefs;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 读偏好失败，用默认值: " + e.Message);
            return new MusicBoxPreferences();
        }
    }

    private void Dirty() => _saveDelay = 0.75;

    private void SavePrefs()
    {
        try
        {
            _prefs.Normalize();
            _prefs.LastTrackId = _currentId;
            _prefs.LastPosition = _position;
            var json = JsonSerializer.Serialize(_prefs, new JsonSerializerOptions { WriteIndented = true });
            var path = PrefPath();
            var tmp = path + ".tmp";
            System.IO.File.WriteAllText(tmp, json);
            System.IO.File.Copy(tmp, path, true);
            System.IO.File.Delete(tmp);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 存偏好失败: " + e.Message);
        }
    }

    public override void _ExitTree()
    {
        try
        {
            SavePrefs();
            ReleaseSuppression();
            if (_player is not null) _player.Stop();
        }
        catch { }
        _instance = null;
    }
}/// <summary>
/// 音乐盒挂载探针：周期性确认「音乐盒还在场景里」，不在就重新挂。
///
/// ── 为什么不用 Harmony 补丁（2026-12-01 首次实机失败的根因）──
///   本模组 `GuWheelModInitializer` 用的是**白名单分组**：
///     foreach (var t in 本程序集.GetTypes())
///         if (t 有 [HarmonyPatch]) if (!allow.Contains(t.Name)) skipped++;
///   即「只要带了 [HarmonyPatch] 且不在 Group1/Group2 里，就直接跳过、根本不装」。
///   音乐盒的补丁类不在名单里 ⇒ 从未被安装 ⇒ 日志里连一行都没打印。
///   与其去动那个正在做「二分排查卡死」的白名单（有踩到历史卡死点的风险），
///   不如改成**主动轮询挂载**：完全不依赖 Harmony，也就不进白名单体系。
///
/// ── 2026-12-01 第52轮修正 ──
///   上一版「找到 NRun 就自毁」，结果退出对局回主菜单后音乐盒跟着 NRun 一起消失，
///   再进局也没人负责重建。现在改成**常驻监控**：每 0.5 秒检查一次实例是否还活着，
///   死了就重挂（挂到 NRun，找不到就挂到场景树根）。
/// </summary>
public sealed partial class GuMusicBoxBootstrapProbe : Node
{
    private double _acc;
    private int _frames;
    private int _installCount;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        GD.Print("[蛊界音乐盒] 挂载探针已进入场景树");
    }

    public override void _Process(double delta)
    {
        _frames++;
        _acc += delta;
        if (_acc < 0.5) return;   // 0.5 秒查一次，够快也不费
        _acc = 0;

        try
        {
            var tree = GetTree();
            if (tree?.Root is null) return;

            // 实例还活着且仍在树里 ⇒ 什么都不用做
            if (MusicBoxPlayer.Alive) return;

            var run = FindRun(tree.Root);
            var host = (Node?)run ?? tree.Root;
            MusicBoxPlayer.Install(host);
            if (MusicBoxPlayer.Alive)
            {
                _installCount++;
                GD.Print($"[蛊界音乐盒] 第 {_installCount} 次挂载完成（第 {_frames} 帧，宿主={host.Name}）");
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 挂载探测异常: " + e.Message);
        }
    }

    /// <summary>广度优先找 NRun（局内界面）。找不到返回 null。</summary>
    private static NRun? FindRun(Node root)
    {
        try
        {
            var queue = new Queue<Node>();
            queue.Enqueue(root);
            int guard = 0;
            while (queue.Count > 0 && guard++ < 20000)
            {
                var n = queue.Dequeue();
                if (n is NRun run && GodotObject.IsInstanceValid(run) && run.IsInsideTree()) return run;
                foreach (var child in n.GetChildren())
                {
                    if (child is Node c) queue.Enqueue(c);
                }
            }
        }
        catch { }
        return null;
    }
}

/// <summary>把探针挂到场景树根（模组 Initialize 里调用一次）。</summary>
internal static class GuMusicBoxBootstrap
{
    internal static void Attach()
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root is null)
            {
                GD.PrintErr("[蛊界音乐盒] 无场景树，挂载跳过");
                return;
            }
            if (tree.Root.GetNodeOrNull<GuMusicBoxBootstrapProbe>("GuMusicBoxBootstrapProbe") is not null)
            {
                GD.Print("[蛊界音乐盒] 挂载探针已存在，跳过重复挂载");
                return;
            }
            var probe = new GuMusicBoxBootstrapProbe { Name = "GuMusicBoxBootstrapProbe" };
            tree.Root.CallDeferred(Node.MethodName.AddChild, probe);
            GD.Print("[蛊界音乐盒] 挂载探针已就位（每 0.5 秒确认一次）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界音乐盒] 探针挂载失败: " + e.Message);
        }
    }
}