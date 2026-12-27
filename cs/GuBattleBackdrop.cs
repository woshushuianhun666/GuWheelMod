// ─────────────────────────────────────────────────────────────────────────────
//  战斗背景：五域静图（全池轮换）+ 年轮动态背景视频（第176轮，2026-12-15）
//
//  ── 用户需求 ──
//    「这个年轮的视频挂到战斗场景中……五域地图的背景图片也做进去」
//    「一个地域所有图片都要有，轮换完了就重复，不是各抽6张」
//    「把战斗BGM关闭了就可以，使用方源和大爱仙尊的时候」
//
//  ── 做法 ──
//    接管 NCombatRoom.SetUpBackground(IRunState state)：本体在这里
//      Background = Encounter.CreateBackground(...); BgContainer.AddChildSafely(Background);
//    之后（Postfix）把自建两层挂到 Background 节点里。Background 是 NCombatBackground(Control)，
//    它在 BgContainer 里、战斗单位在别的容器里 ⇒ 我们加的子节点盖住原版图层、但仍在角色身后。
//      层1  五域静图   TextureRect（Image.LoadFromFile + ImageTexture）—— 按幕对应域，域内全池轮换
//      层2  年轮视频   VideoStreamPlayer（VideoStreamTheora，Godot 4 只认 .ogv）
//
//    「方源 / 大爱仙尊」时（config.voiceCharacters 命中）：
//      · 用带原声的 nianlun_voice.ogv
//      · 把 BGM 音量按下去（NAudioManager.SetBgmVol(0)，记下用户设置值），
//        视频节点 TreeExiting 时恢复 —— 靠"节点被战斗房一起释放"这个时机，不依赖别的钩子。
//
//  ── 开关 ──
//    环境变量 GU_BATTLE_BG=0 关静图；GU_BATTLE_VIDEO=0 关视频；GU_BATTLE_MUTE_BGM=0 不压 BGM。
//    配置 res://gujie_battlebg/config.json（随 GuWheelMod.pck 发行）。
//    配置用 System.Text.Json 解析（Godot Variant 是结构体，不适合当通用容器）。
//
//  ⚠ 已登记 ModEntry.cs 的 Group1 白名单。
// ─────────────────────────────────────────────────────────────────────────────
using System;
using System.Collections.Generic;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.SetUpBackground))]
internal static class GuBattleBackdropPatch
{
    [HarmonyPostfix]
    private static void Postfix(NCombatRoom __instance, IRunState state)
    {
        try
        {
            GuBattleBackdrop.Attach(__instance, state);
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod][战斗背景] 挂载异常：" + e.Message);
        }
    }
}

/// <summary>五域战斗背景（静图全池轮换 + 年轮视频 / 大爱方源带原声并压 BGM）。</summary>
internal static class GuBattleBackdrop
{
    private const string ConfigPath = "res://gujie_battlebg/config.json";
    private const string Root = "res://gujie_battlebg/";
    private const string StillNode = "GuBattleBackdropStill";
    private const string VideoNode = "GuBattleBackdropVideo";

    private static readonly string[] VoiceTokens = { "daai", "fangyuan", "fangyuancharacter" };

    private static JsonDocument? _doc;
    private static bool _tried;
    private static int _combat;
    private static bool _videoMissingLogged;
    private static bool _entryLogged;

    // BGM 压制记账：只有当真压过才恢复，避免把用户音量写成 1.0
    private static bool _bgmMuted;
    private static float _bgmVolumeBefore = -1f;

    internal static void Attach(NCombatRoom room, IRunState state)
    {
        // R648：设置页「战斗背景」选「关闭」时整段跳过（保留原版幕背景）。
        //   rotate / fixed 在战斗侧等价于「开」—— 战斗有自己按幕选域 + 域内全池轮换的逻辑。
        if (string.Equals(GuModSettings.BdMode("battle"), "off", StringComparison.OrdinalIgnoreCase)) return;

        var bg = room?.Background;
        if (bg == null) return;
        if (bg.GetNodeOrNull<Node>(StillNode) != null || bg.GetNodeOrNull<Node>(VideoNode) != null) return;

        bool stillOn = EnvOn("GU_BATTLE_BG", true);
        bool videoOn = EnvOn("GU_BATTLE_VIDEO", true);
        bool muteOn = EnvOn("GU_BATTLE_MUTE_BGM", true);
        if (!stillOn && !videoOn) return;

        var doc = Config();
        int act = SafeAct(state);
        _combat++;

        bool voiceChar = IsVoiceCharacter(state);
        GD.Print("[GuWheelMod][战斗背景] 第 " + _combat + " 场 act=" + act + " 带原声角色=" + voiceChar
                 + " 静图=" + stillOn + " 视频=" + videoOn);

        // 方源 / 大爱仙尊：视频是主画面，静图让位（否则整屏视频要么盖住静图、要么被静图盖住）
        string plannedVideo = "";
        if (videoOn)
        {
            plannedVideo = voiceChar ? Str(doc, "videoVoice") : "";
            if (plannedVideo.Length == 0) plannedVideo = Str(doc, "video");
            if (plannedVideo.Length == 0) plannedVideo = Root + "video/nianlun_bg.ogv";
        }
        bool willVideo = videoOn && plannedVideo.Length > 0 && ResourceLoader.Exists(plannedVideo);
        bool skipStill = willVideo && voiceChar;

        if (stillOn && !skipStill)
        {
            try
            {
                string rel = PickStill(doc, act);
                if (rel.Length > 0)
                {
                    var img = Image.LoadFromFile(Root + rel);
                    if (img != null && img.GetWidth() > 0)
                    {
                        var rect = new TextureRect
                        {
                            Name = StillNode,
                            Texture = ImageTexture.CreateFromImage(img),
                            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                            MouseFilter = Control.MouseFilterEnum.Ignore,
                        };
                        // ⚠ 不能靠 FullRect 锚点：BgContainer 在 combat_room.tscn 里是全 0 偏移的
                        //   0×0 Control（原版背景的图层都按世界坐标另行摆放），父节点宽高为 0 时
                        //   铺满锚点只会得到 0×0 的节点 —— 画面全无、视频却照常出声（R177 实机症状）。
                        //   所以这里显式给尺寸，并以父节点中心为基准居中。
                        rect.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
                        Vector2 size = ScreenSize(bg);
                        rect.Size = size;
                        rect.Position = -size * 0.5f;
                        PlaceBackdrop(bg, rect);
                        InstallSharp(rect);
                    }
                    else
                    {
                        GD.PrintErr("[GuWheelMod][战斗背景] 静图读不出：" + Root + rel);
                    }
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[GuWheelMod][战斗背景] 静图失败：" + e.Message);
            }
        }

        if (videoOn)
        {
            try
            {
                string vpath = voiceChar ? Str(doc, "videoVoice") : "";
                if (vpath.Length == 0) vpath = Str(doc, "video");
                if (vpath.Length == 0) vpath = Root + "video/nianlun_bg.ogv";

                if (!ResourceLoader.Exists(vpath) && voiceChar)
                {
                    GD.Print("[GuWheelMod][战斗背景] 原声版缺失，退回静音版");
                    vpath = Str(doc, "video");
                    if (vpath.Length == 0) vpath = Root + "video/nianlun_bg.ogv";
                    voiceChar = false;
                }

                if (ResourceLoader.Exists(vpath))
                {
                    var stream = ResourceLoader.Load<VideoStream>(vpath);
                    if (stream != null)
                    {
                        var player = new VideoStreamPlayer
                        {
                            Name = VideoNode,
                            Stream = stream,
                            Expand = true,
                            Loop = true,
                            MouseFilter = Control.MouseFilterEnum.Ignore,
                        };
                        player.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
                        Vector2 vsize = ScreenSize(bg);
                        player.Size = vsize;
                        player.Position = -vsize * 0.5f;
                        PlaceBackdrop(bg, player, bg.GetNodeOrNull<Control>(StillNode));
                        InstallSharp(player);

                        if (voiceChar && muteOn) MuteBgmLater();

                        // 战斗房释放时把这个节点一起带走 ⇒ 在 TreeExiting 里恢复 BGM
                        player.TreeExiting += RestoreBgm;

                        player.Play();
                        GD.Print("[GuWheelMod][战斗背景] 视频开播：" + vpath);
                    }
                    else
                    {
                        GD.PrintErr("[GuWheelMod][战斗背景] 视频加载返回 null：" + vpath);
                    }
                }
                else if (!_videoMissingLogged)
                {
                    _videoMissingLogged = true;
                    GD.Print("[GuWheelMod][战斗背景] 视频资源不存在（跳过）：" + vpath);
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[GuWheelMod][战斗背景] 视频失败：" + e.Message);
            }
        }
    }

    // ── 锐化：源图 1920×1080 拉满 2560 宽窗口会发软，实时做一道 unsharp mask ──────
    //     shader 用 C# 内联生成（不落 .gdshader 文件，免得再往 mods 里塞资源）。
    private const string SharpCode = @"
shader_type canvas_item;
uniform float strength = 0.85;
void fragment() {
    vec4 c = texture(TEXTURE, UV);
    vec2 px = TEXTURE_PIXEL_SIZE;
    vec3 blur = (texture(TEXTURE, UV + vec2(px.x, 0.0)).rgb
               + texture(TEXTURE, UV - vec2(px.x, 0.0)).rgb
               + texture(TEXTURE, UV + vec2(0.0, px.y)).rgb
               + texture(TEXTURE, UV - vec2(0.0, px.y)).rgb) * 0.25;
    vec3 sharp = c.rgb + strength * (c.rgb - blur);
    COLOR = vec4(clamp(sharp, vec3(0.0), vec3(1.0)), c.a);
}
";

    private static void InstallSharp(CanvasItem node)
    {
        if (!EnvOn("GU_BATTLE_SHARP", true)) return;
        try
        {
            var shader = new Shader { Code = SharpCode };
            float strength = 0.85f;
            try
            {
                var envStr = System.Environment.GetEnvironmentVariable("GU_BATTLE_SHARP");
                if (!string.IsNullOrEmpty(envStr))
                {
                    float parsed;
                    if (float.TryParse(envStr, System.Globalization.NumberStyles.Float,
                                       System.Globalization.CultureInfo.InvariantCulture, out parsed))
                        strength = Math.Clamp(parsed, 0f, 3f);
                }
            }
            catch (Exception) { }
            var mat = new ShaderMaterial { Shader = shader };
            mat.SetShaderParameter("strength", strength);
            node.Material = mat;
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod][战斗背景] 锐化材质失败（退化为原样显示）：" + e.Message);
        }
    }

    // ── 挂载位置：放进 CombatSceneContainer、紧跟 BgContainer 之后 ────────────
    //    为什么不挂在 Background 里：Background 的父容器 BgContainer 只是 0×0 的空壳，
    //    在它下面画的层与角色不在同一个绘制序列里，会出现"背景盖住角色"。
    //    插到场景层里（BgContainer 之后、角色/怪物容器之前）就稳定是"原版背景之上、角色身后"。
    private static void PlaceBackdrop(Control bg, Control node, Control? prev = null)
    {
        try
        {
            var holder = bg.GetParent();       // BgContainer
            var scene = holder?.GetParent();    // CombatSceneContainer
            if (holder != null && scene is Control shell)
            {
                int idx = holder.GetIndex() + 1;
                shell.AddChild(node);
                // 后加的图层要排在先加的之后（视频压在静图上面），否则静图会把视频盖住
                if (prev != null && prev.GetParent() == shell) idx = prev.GetIndex() + 1;
                shell.MoveChild(node, idx);

                float sx = Math.Abs(shell.Scale.X) < 0.01f ? 1f : Math.Abs(shell.Scale.X);
                float sy = Math.Abs(shell.Scale.Y) < 0.01f ? 1f : Math.Abs(shell.Scale.Y);
                Vector2 size = ScreenSize(bg);
                node.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
                node.Position = Vector2.Zero;
                node.Size = new Vector2(size.X / sx, size.Y / sy);
                GD.Print("[GuWheelMod][战斗背景] 挂载到场景层 序号=" + idx
                         + " 尺寸=" + node.Size + " 场景缩放=" + shell.Scale);
                return;
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod][战斗背景] 场景层挂载失败，退回原容器：" + e.Message);
        }
        bg.AddChild(node);
    }

    // ── 覆盖屏幕的尺寸：BgContainer 自身是 0×0，只能用视口可见矩形 ─────────
    private static Vector2 ScreenSize(Control bg)
    {
        try
        {
            var r = bg.GetViewportRect().Size;
            if (r.X > 1f && r.Y > 1f) return r;
        }
        catch (Exception) { }
        return new Vector2(1920f, 1080f);
    }

    // ── BGM：压到 0，记原值；恢复走 TreeExiting ───────────────────────────
    private static void MuteBgmLater()
    {
        try
        {
            var mgr = NAudioManager.Instance;
            if (mgr == null) return;
            if (_bgmVolumeBefore < 0f)
            {
                try { _bgmVolumeBefore = SaveManager.Instance.SettingsSave.VolumeBgm; }
                catch (Exception) { _bgmVolumeBefore = -1f; }
            }
            mgr.SetBgmVol(0f);
            _bgmMuted = true;
            GD.Print("[GuWheelMod][战斗背景] 战斗 BGM 已静音（原音量 " + _bgmVolumeBefore + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod][战斗背景] 压 BGM 失败：" + e.Message);
        }
    }

    private static void RestoreBgm()
    {
        if (!_bgmMuted) return;
        _bgmMuted = false;
        try
        {
            float v = _bgmVolumeBefore;
            if (v < 0f)
            {
                try { v = SaveManager.Instance.SettingsSave.VolumeBgm; } catch (Exception) { v = 0.7f; }
            }
            NAudioManager.Instance?.SetBgmVol(v);
            _bgmVolumeBefore = -1f;
            GD.Print("[GuWheelMod][战斗背景] 战斗 BGM 已恢复（" + v + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod][战斗背景] 恢复 BGM 失败：" + e.Message);
        }
    }

    // ── 角色判定：方源 / 大爱仙尊 ─────────────────────────────────────────
    private static bool IsVoiceCharacter(IRunState state)
    {
        try
        {
            var players = state?.Players;
            if (players == null || players.Count == 0) return false;
            var entry = players[0].Character?.Id.Entry ?? "";
            if (!_entryLogged)
            {
                _entryLogged = true;
                GD.Print("[GuWheelMod][战斗背景] 当前角色 Id.Entry = " + entry);
            }
            string norm = entry.ToLowerInvariant().Replace("_", "").Replace("-", "");
            foreach (var t in VoiceTokens)
            {
                if (norm.Contains(t)) return true;
            }
            // 兜底：配置里的 voiceCharacters 也参与匹配
            var doc = Config();
            if (doc == null) return false;
            if (!doc.RootElement.TryGetProperty("voiceCharacters", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return false;
            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.String) continue;
                string cand = (el.GetString() ?? "").ToLowerInvariant().Replace("_", "");
                if (cand.Length > 0 && norm.Contains(cand)) return true;
            }
            return false;
        }
        catch (Exception) { return false; }
    }

    private static bool EnvOn(string key, bool fallback)
    {
        try
        {
            var v = System.Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrEmpty(v)) return fallback;
            v = v.Trim().ToLowerInvariant();
            return !(v == "0" || v == "false" || v == "off");
        }
        catch (Exception) { return fallback; }
    }

    private static int SafeAct(IRunState state)
    {
        try { return state?.CurrentActIndex ?? 0; }
        catch (Exception) { return 0; }
    }

    private static JsonDocument? Config()
    {
        if (_tried) return _doc;
        _tried = true;
        try
        {
            if (!FileAccess.FileExists(ConfigPath))
            {
                GD.PrintErr("[GuWheelMod][战斗背景] 缺配置 " + ConfigPath);
                return null;
            }
            var text = FileAccess.GetFileAsString(ConfigPath);
            if (string.IsNullOrWhiteSpace(text)) return null;
            _doc = JsonDocument.Parse(text);
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod][战斗背景] 配置解析失败：" + e.Message);
            _doc = null;
        }
        return _doc;
    }

    private static string Str(JsonDocument? doc, string key)
    {
        try
        {
            if (doc != null && doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                return v.GetString() ?? "";
        }
        catch (Exception) { }
        return "";
    }

    private static string PickStill(JsonDocument? doc, int act)
    {
        try
        {
            if (doc == null) return "";
            if (!doc.RootElement.TryGetProperty("regions", out var regions) || regions.ValueKind != JsonValueKind.Array)
                return "";

            JsonElement? hit = null, first = null;
            var all = new List<JsonElement>();
            foreach (var region in regions.EnumerateArray())
            {
                if (region.ValueKind != JsonValueKind.Object) continue;
                all.Add(region);
                first ??= region;
                bool match = false;
                if (region.TryGetProperty("act", out var acts) && acts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in acts.EnumerateArray())
                    {
                        if (a.ValueKind == JsonValueKind.Number && a.GetInt32() == act) { match = true; break; }
                    }
                }
                if (match) { hit = region; break; }
            }
            // 十四幕后段（act ≥ 4）配置里没有对应 act，按幕次在域池里循环挑，避免全挤在第一域
            JsonElement? r = hit ?? (all.Count > 0 ? all[act % all.Count] : first);
            if (r == null) return "";
            var re = r.Value;

            if (!re.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array || files.GetArrayLength() == 0)
                return "";

            int n = files.GetArrayLength();
            int idx = (_combat - 1) % n;   // 全池按场次轮换，轮完再从头
            string rel = files[idx].GetString() ?? "";
            string display = re.TryGetProperty("display", out var dn) && dn.ValueKind == JsonValueKind.String ? dn.GetString() ?? "" : "";
            GD.Print("[GuWheelMod][战斗背景] 域=" + display + " 取图 " + (idx + 1) + "/" + n + " → " + rel);
            return rel;
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod][战斗背景] 选图失败：" + e.Message);
            return "";
        }
    }
}
