// ─────────────────────────────────────────────────────────────────────────────
//  主菜单过场：气道素材（第 322 轮，2026-12-18）
//
//  ── 用户原话 ──
//    「就用这个气道包的当主菜单过场和底图了，另一个暂时不用」
//    （359 包 `投递包_359_主菜单bug素材_音视频图片_20261217.zip` 里的 `气道/`）
//
//  ── 事实（359 包 说明.md ＋ 实测）──
//    · `气道_过场视频_intro.webm` 1920×1080 VP9，28.70 s。**webm 从来不在 qidao.pck 里**，
//      气道自己的 `MainMenuIntro.Play` 每次都打「未找到片头素材，跳过」。
//    · Godot 4 的 VideoStreamPlayer 只吃 `.ogv`（Theora），webm/mp4 一律静默 null。
//      ⇒ 想让这段片子在游戏里真的播出来，必须先转码，再把文件放进**某个 pck**。
//    · 气道是别家 pck（413 MB），改它要整包重写；本模组 pck 里已有 `gujie_battlebg/video/nianlun_bg.ogv`
//      （72 MB，同一套「裸 ogv 入 pck」的做法），所以走本模组自己的包。
//
//  ── 做法 ──
//    · 素材入包路径：`res://gujie_mainmenu/intro.ogv`（1280×720 theora + vorbis，28.68 s，15.7 MB）
//      转码命令：ffmpeg -i intro.webm -vf scale=1280:720:flags=lanczos
//                       -c:v libtheora -q:v 8 -c:a libvorbis -q:a 5 -ar 48000 intro.ogv
//    · 挂载点：`MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu._Ready` 后置
//      （与 GuMenuFix 的过场「出场」兜底同一处；反射挂，不进 Group1/2 白名单）。
//    · 画面：自建 CanvasLayer(128) → 全屏黑底 ColorRect（挡住菜单，鼠标事件吃掉）
//      ＋ VideoStreamPlayer（Expand，音量 -4 dB，取自气道 mainmenu.json 的 intro_volume_db）。
//    · 跳过：开播 0.8 s 后检测到任意按键/鼠标就淡出；播完（Finished）自动淡出并释放。
//    · BGM：过场期间把本体 BGM 压到 0，淡出时恢复（同 GuBattleBackdrop 的记账写法）。
//    · 每进程只播一次：从主菜单进游戏、读档退回主菜单时不再重放（避免每次回菜单都被挡 28 秒）。
//    · 底图由**本类** EnsureBackdrop 铺（见下），不再指望气道那个 CanvasLayer(-1)。
//
//  ── 第 331 轮补的两件（2026-12-18）──
//    · 底图：气道挂的 CanvasLayer(-1) 被本体 canvas 0 的背景永久盖住 ⇒ 改在 MainMenuBg 里
//      BgContainer 之后插 TextureRect（`res://gujie_mainmenu/bg.png`）。
//    · 主菜单配乐：气道 mainmenu.json 里写着 `bgm=menu_bgm.ogg`，但该文件从来不存在
//      ⇒ 自己补一轨 `res://gujie_mainmenu/menu_bgm.ogg`（90 s 循环，AI 原创，无版权负担），
//      期间把本体 BGM 压 0，离开主菜单时还原。
//
//  ── 开关 ──
//    环境变量 `GU_MENU_INTRO=0` 关掉过场、`GU_MENU_BGM=0` 关掉配乐（不删文件、不改代码）。
// ─────────────────────────────────────────────────────────────────────────────
using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Saves;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuMainMenuIntro
{
    private const string HarmonyId = "GuWheelMod.MainMenuIntro";
    private const string Root = "res://gujie_mainmenu/";
    private const string VideoRel = "intro.ogv";
    private const string LayerName = "GuMainMenuIntroLayer";

    /// <summary>主菜单配乐（第 331 轮补，气道 mainmenu.json 里那个从不存在的 menu_bgm.ogg）。</summary>
    private const string BgmRel = "menu_bgm.ogg";
    private const string BgmNode = "GuMainMenuBgm";
    private const float BgmDb = -10f;

    /// <summary>气道 mainmenu.json 的 intro_volume_db 实测值。</summary>
    private const float VolumeDb = -4f;

    /// <summary>开播后这段时间内不响应跳过，避免「进菜单的那一下回车」直接把片子吃掉。</summary>
    private const double SkipGuardSeconds = 0.8;

    private const double PollSeconds = 0.1;
    private const double FadeSeconds = 0.45;

    private static bool _installed;
    private static bool _playedThisLaunch;
    private static bool _warnedMissing;

    private static bool _bgmMuted;
    private static float _bgmBefore = -1f;
    private static AudioStreamPlayer? _bgmPlayer;
    private static bool _bgmWarned;

    internal static void EnsureInstalled()
    {
        if (_installed) return;
        _installed = true;
        try
        {
            var t = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu");
            if (t == null)
            {
                Log.Warn("[蛊界主菜单过场] 未找到 NMainMenu 类型，过场跳过（不影响其它功能）");
                return;
            }
            var m = AccessTools.Method(t, "_Ready");
            if (m == null)
            {
                Log.Warn("[蛊界主菜单过场] NMainMenu._Ready 签名变了，过场跳过（不影响其它功能）");
                return;
            }
            var postfix = new HarmonyMethod(typeof(GuMainMenuIntro).GetMethod(
                nameof(ReadyPostfix), BindingFlags.NonPublic | BindingFlags.Static));
            new Harmony(HarmonyId).Patch(m, postfix: postfix);
            Log.Info("[蛊界主菜单过场] 已挂 NMainMenu._Ready 后置（气道 intro.ogv / 音量 " + VolumeDb + " dB）");
        }
        catch (Exception e)
        {
            Log.Error("[蛊界主菜单过场] 挂载失败（跳过，不影响其它功能）: " + e.Message);
        }
    }

    private static void ReadyPostfix(object __instance)
    {
        try
        {
            if (__instance is not Node host || !GodotObject.IsInstanceValid(host)) return;
            if (host.HasNode(LayerName)) return;
            if (EnvOn("GU_MM_DUMP", false)) DumpTree(host);
            EnsureBackdrop(host);

            string vpath = Root + VideoRel;
            bool wantIntro = EnvOn("GU_MENU_INTRO", true);
            bool willPlayIntro = wantIntro && ResourceLoader.Exists(vpath) && !_playedThisLaunch;
            EnsureBgm(host, willPlayIntro);

            if (!wantIntro) return;
            if (!ResourceLoader.Exists(vpath))
            {
                if (!_warnedMissing)
                {
                    _warnedMissing = true;
                    Log.Info("[蛊界主菜单过场] 包内没有 " + vpath + "，本次不播（补包即复活，不用改代码）");
                }
                return;
            }
            if (_playedThisLaunch)
            {
                Log.Info("[蛊界主菜单过场] 本次启动已播过，回主菜单不再重放");
                return;
            }
            _playedThisLaunch = true;
            Play(host, vpath);
        }
        catch (Exception e)
        {
            Log.Warn("[蛊界主菜单过场] 出场异常（跳过）: " + e.Message);
        }
    }

    // ── 底图：气道那张「水墨十一尊者群像」──
    //   气道自己的 MainMenuBackdrop 挂出来的是 CanvasLayer(Layer=-1)，而本体的云海背景
    //   画在 canvas 0 上（MainMenu/MainMenuBg/BgContainer），Layer=-1 永远压在它后面 ⇒ 实机看不到
    //   （第 322 轮日志：`主菜单底图已挂上 … 层=-1`，截图为本体橙色云海）。
    //   这里不碰别家节点：在 MainMenuBg 里、BgContainer 之后插一张 TextureRect，
    //   绘制顺序就是「本体背景之上、按钮（MainMenu 的后续子节点）之下」。
    private const string BackdropRel = "bg.png";
    private const string BackdropNode = "GuMainMenuBackdrop";

    private static void EnsureBackdrop(Node host)
    {
        try
        {
            if (host.HasNode("MainMenuBg/" + BackdropNode)) return;
            string path = Root + BackdropRel;
            // 注意：pck 里的裸 png 没有 .import 映射，ResourceLoader.Exists 会返回 false
            //（第 331 轮实测：R330 那次「底图已挂上」其实从未发生，被这道闸门拦死了）。
            // 裸文件用 FileAccess.FileExists 判存在，再用 Image.LoadFromFile 读（这条通路本来就可读裸 png）。
            bool exists = false;
            try { exists = FileAccess.FileExists(path); } catch (Exception) { }
            if (!exists)
            {
                Log.Info("[蛊界主菜单过场] 包内没有底图 " + path + "（底图仍用气道模组自己的，或本体背景）");
                return;
            }
            var img = Image.LoadFromFile(path);
            if (img == null || img.GetWidth() <= 0)
            {
                Log.Warn("[蛊界主菜单过场] 底图读不出来：" + path);
                return;
            }

            var holder = host.GetNodeOrNull<Control>("MainMenuBg");
            if (holder == null)
            {
                Log.Warn("[蛊界主菜单过场] 未见 MainMenuBg 节点，底图跳过");
                return;
            }

            Rect2 vr = holder.GetViewportRect();
            Vector2 size = vr.Size.X > 1f && vr.Size.Y > 1f ? vr.Size : new Vector2(1920f, 1080f);

            var rect = new TextureRect
            {
                Name = BackdropNode,
                Texture = ImageTexture.CreateFromImage(img),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            rect.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
            rect.Position = Vector2.Zero;
            rect.Size = size;
            holder.AddChild(rect);
            // BgContainer 是 MainMenuBg 的第 0 个子节点；排在它后面就等于压在本体背景之上
            holder.MoveChild(rect, holder.GetChildCount() - 1);
            Log.Info("[蛊界主菜单过场] 底图已挂上（" + path + "，" + size + "，宿主=" + holder.Name + "，序号=" + rect.GetIndex() + "）");
        }
        catch (Exception e)
        {
            Log.Warn("[蛊界主菜单过场] 底图挂载失败（继续播放过场）: " + e.Message);
        }
    }

    // ── 主菜单配乐：气道 mainmenu.json 写着 bgm=menu_bgm.ogg，但文件从来不存在 ──
    //   自己补一轨（90 s 循环、AI 原创）。放 pck 里裸 ogg，用 AudioStreamOggVorbis.LoadFromFile
    //   直读（不走 .import 映射，所以不需要 .oggvorbisstr 导入产物）。
    //   过场期间压到 -80 dB，过场结束再升到 BgmDb；本体 BGM 全程压 0，离开主菜单时还原。
    private static void EnsureBgm(Node host, bool willPlayIntro)
    {
        try
        {
            if (!EnvOn("GU_MENU_BGM", true)) return;
            if (GodotObject.IsInstanceValid(_bgmPlayer)) return;

            string path = Root + BgmRel;
            AudioStreamOggVorbis? stream = null;
            try { stream = AudioStreamOggVorbis.LoadFromFile(path); }
            catch (Exception e) { Log.Warn("[蛊界主菜单配乐] LoadFromFile 失败: " + e.Message); }
            if (stream == null)
            {
                try
                {
                    byte[] bytes = FileAccess.GetFileAsBytes(path);
                    if (bytes != null && bytes.Length > 0) stream = AudioStreamOggVorbis.LoadFromBuffer(bytes);
                }
                catch (Exception e) { Log.Warn("[蛊界主菜单配乐] LoadFromBuffer 失败: " + e.Message); }
            }
            if (stream == null)
            {
                if (!_bgmWarned)
                {
                    _bgmWarned = true;
                    Log.Info("[蛊界主菜单配乐] 包内没有可用的 " + path + "（或不是 vorbis ogg），本次不出声，其余照常");
                }
                return;
            }

            stream.Loop = true;
            var player = new AudioStreamPlayer
            {
                Name = BgmNode,
                Stream = stream,
                VolumeDb = willPlayIntro ? -80f : BgmDb,
            };
            host.AddChild(player);
            player.Play();
            _bgmPlayer = player;
            host.TreeExiting += OnMenuExiting;
            MuteBgm();
            Log.Info("[蛊界主菜单配乐] 已起播 " + path + "（循环 " + stream.GetLength().ToString("0.0") + " s，"
                     + (willPlayIntro ? "过场期间静音，播完升到 " + BgmDb : BgmDb + "") + " dB，GU_MENU_BGM=0 可关）");
        }
        catch (Exception e)
        {
            Log.Warn("[蛊界主菜单配乐] 起播失败（继续，不影响画面）: " + e.Message);
        }
    }

    private static void OnMenuExiting()
    {
        try
        {
            if (GodotObject.IsInstanceValid(_bgmPlayer))
            {
                _bgmPlayer!.Stop();
                _bgmPlayer.QueueFree();
            }
        }
        catch (Exception) { }
        _bgmPlayer = null;
        RestoreBgm();
    }

    private static void FadeBgmTo(float db, double sec)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(_bgmPlayer)) return;
            var tw = _bgmPlayer!.CreateTween();
            tw.TweenProperty(_bgmPlayer, "volume_db", db, sec);
        }
        catch (Exception e) { Log.Warn("[蛊界主菜单配乐] 淡入失败: " + e.Message); }
    }

    private static void DumpTree(Node host)
    {
        try
        {
            Log.Info("[蛊界主菜单过场][dump] host=" + host.Name + " class=" + host.GetClass()
                     + " children=" + host.GetChildCount());
            int i = 0;
            foreach (var c in host.GetChildren())
            {
                string extra = "";
                if (c is CanvasLayer cl) extra = " layer=" + cl.Layer;
                if (c is CanvasItem ci) extra += " z=" + ci.ZIndex + " visible=" + ci.Visible;
                if (c is Control ctl) extra += " size=" + ctl.Size + " anchors=" + ctl.AnchorLeft + "," + ctl.AnchorTop;
                Log.Info("[蛊界主菜单过场][dump]   #" + i + " " + c.Name + " [" + c.GetClass() + "]" + extra);
                i++;
                int j = 0;
                foreach (var g in c.GetChildren())
                {
                    string e2 = "";
                    if (g is CanvasItem g2) e2 += " z=" + g2.ZIndex;
                    if (g is Control gc) e2 += " size=" + gc.Size;
                    Log.Info("[蛊界主菜单过场][dump]       #" + j + " " + g.Name + " [" + g.GetClass() + "]" + e2);
                    j++;
                    if (j >= 8) break;
                }
                if (i >= 16) break;
            }
        }
        catch (Exception e) { Log.Warn("[蛊界主菜单过场][dump] 失败: " + e.Message); }
    }

    private static void Play(Node host, string vpath)
    {
        var stream = ResourceLoader.Load<VideoStream>(vpath);
        if (stream == null)
        {
            Log.Warn("[蛊界主菜单过场] 视频加载返回 null（不是 ogv / 文件损坏）: " + vpath);
            return;
        }

        var layer = new CanvasLayer { Name = LayerName, Layer = 128 };
        host.AddChild(layer);

        // 黑底：既遮住菜单，也吃掉鼠标事件（过场中点菜单会误触「继续游戏」）
        var black = new ColorRect
        {
            Name = "GuMainMenuIntroBlack",
            Color = Colors.Black,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        black.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(black);

        var player = new VideoStreamPlayer
        {
            Name = "GuMainMenuIntroVideo",
            Stream = stream,
            Expand = true,
            VolumeDb = VolumeDb,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        player.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(player);

        player.Finished += () =>
        {
            Log.Info("[蛊界主菜单过场] 播放完毕，淡出");
            Close(layer);
        };

        MuteBgm();
        player.Play();
        Log.Info("[蛊界主菜单过场] 开播：" + vpath + "（" + stream.GetClass() + "，可按键/点击跳过）");
        StartSkipWatcher(layer, player);
        if (EnvOn("GU_MM_SHOT", false)) StartShotTimer(host);
    }

    // ── 取证：GU_MM_SHOT=<目录> 时在 3s / 12s / 34s 各存一张视口截图 ──
    //    （本机 CU 被暂停、前台窗口抢不过浏览器，只能让游戏自己存图）
    private static void StartShotTimer(Node host)
    {
        if (Engine.GetMainLoop() is not SceneTree tree)
        {
            Log.Warn("[蛊界主菜单过场][shot] 主循环不是 SceneTree，存图跳过");
            return;
        }
        foreach (var (delay, name) in new[] { (3.0, "intro3"), (12.0, "intro12"), (34.0, "menu_after") })
        {
            var t = tree.CreateTimer(delay, true, false, false);
            if (t == null) continue;
            t.Timeout += () =>
            {
                try
                {
                    string dir = System.Environment.GetEnvironmentVariable("GU_MM_SHOT") ?? "";
                    if (dir.Length == 0) return;
                    var img = host.GetViewport()?.GetTexture()?.GetImage();
                    if (img == null) { Log.Warn("[蛊界主菜单过场][shot] 取不到视口图"); return; }
                    string path = System.IO.Path.Combine(dir, "shot_godot_" + name + ".png");
                    img.SavePng(path);
                    Log.Info("[蛊界主菜单过场][shot] 已存 " + path + " " + img.GetWidth() + "x" + img.GetHeight());
                }
                catch (Exception e) { Log.Warn("[蛊界主菜单过场][shot] 失败: " + e.Message); }
            };
        }
    }

    private static void StartSkipWatcher(CanvasLayer layer, VideoStreamPlayer player)
    {
        if (Engine.GetMainLoop() is not SceneTree tree) return;
        double elapsed = 0;

        void Tick()
        {
            if (!GodotObject.IsInstanceValid(layer)) return;
            if (layer.HasMeta("closed")) return;
            if (!GodotObject.IsInstanceValid(player) || !player.IsPlaying())
            {
                Close(layer);
                return;
            }
            if (elapsed >= SkipGuardSeconds && Input.IsAnythingPressed())
            {
                Log.Info("[蛊界主菜单过场] 检测到按键/点击，跳过（已播 " + elapsed.ToString("0.0") + " s）");
                Close(layer);
                return;
            }
            var timer = tree.CreateTimer(PollSeconds, true, false, false);
            if (timer == null) return;
            elapsed += PollSeconds;
            timer.Timeout += Tick;
        }

        Tick();
    }

    private static void Close(CanvasLayer layer)
    {
        if (!GodotObject.IsInstanceValid(layer)) return;
        if (layer.HasMeta("closed")) return;
        layer.SetMeta("closed", true);

        // 自有配乐在播时：本体 BGM 保持压 0（等离开主菜单再还原），只把我们的配乐升上来
        if (GodotObject.IsInstanceValid(_bgmPlayer)) FadeBgmTo(BgmDb, 1.2);
        else RestoreBgm();
        try
        {
            var tw = layer.CreateTween();
            foreach (var child in layer.GetChildren())
            {
                if (child is CanvasItem ci) tw.Parallel().TweenProperty(ci, "modulate:a", 0.0, FadeSeconds);
            }
            tw.TweenCallback(Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(layer)) layer.QueueFree();
            }));
        }
        catch (Exception e)
        {
            Log.Warn("[蛊界主菜单过场] 淡出失败，直接释放: " + e.Message);
            layer.QueueFree();
        }
    }

    // ── BGM：压到 0，淡出时恢复（与 GuBattleBackdrop 同款记账，避免把用户音量写死）──
    private static void MuteBgm()
    {
        try
        {
            var mgr = NAudioManager.Instance;
            if (mgr == null) return;
            if (_bgmBefore < 0f)
            {
                try { _bgmBefore = SaveManager.Instance.SettingsSave.VolumeBgm; }
                catch (Exception) { _bgmBefore = -1f; }
            }
            mgr.SetBgmVol(0f);
            _bgmMuted = true;
        }
        catch (Exception e)
        {
            Log.Warn("[蛊界主菜单过场] 压 BGM 失败（继续播放）: " + e.Message);
        }
    }

    private static void RestoreBgm()
    {
        if (!_bgmMuted) return;
        _bgmMuted = false;
        try
        {
            float v = _bgmBefore;
            if (v < 0f)
            {
                try { v = SaveManager.Instance.SettingsSave.VolumeBgm; } catch (Exception) { v = 0.7f; }
            }
            NAudioManager.Instance?.SetBgmVol(v);
            _bgmBefore = -1f;
        }
        catch (Exception e)
        {
            Log.Warn("[蛊界主菜单过场] 恢复 BGM 失败: " + e.Message);
        }
    }

    private static bool EnvOn(string key, bool fallback)
    {
        try
        {
            string? s = System.Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrWhiteSpace(s)) return fallback;
            s = s.Trim();
            return !(s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase)
                     || s.Equals("off", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception) { return fallback; }
    }
}