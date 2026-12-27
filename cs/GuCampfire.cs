// R643（2026-12-21）篝火 · 小狐仙地灵交互台词系统（GuWheelMod 版）。
//
// 来历：这套东西最早做在气道（QiDao_Mod）工程里 ——
//   src/Fx/CampfireCompanion.cs / CampfireDialogue.cs / CampfireCinematic.cs / CampfireState.cs
//   数据 Art/Data/campfire_dialogue.json（7 节点双分支）、Art/Cinematic/cine_03_kit_0*.ogg（4 段配音）。
//   本轮按用户「我们篝火和小狐仙地灵交互台词系统」的要求搬进本模组，做了三处**刻意的改动**：
//
//   ① 入口不再用「全屏探测 + F9」：气道那版靠 SceneTree.NodeAdded 猜篝火节点，命中率未知。
//      本模组已有实证可用的官方路子 —— Hook.ModifyRestSiteOptions 注入 RestSiteOption
//      （GuLianRestSiteOption 已实机验证），所以这里挂一个「与小狐仙交谈」火堆选项，
//      与「炼蛊」并列，点开即对话。**不消耗火堆行动次数**（OnSelect 返回 false）。
//   ② 不搬视频演出：气道那 5 段 .ogv 合计 68MB，且本工程已有 155MB 战斗背景 + 142MB 视频不在树上
//      （历史坑：--export-pack 会抹掉它们）。先做台词 + 配音，视频留作后续单开一轮。
//   ③ 立绘/背景音走本模组自己的 pck：立绘 res://images/xianqiao/campfire_01.png
//      （本轮新导入的 ctex），配音 res://GuWheelMod/campfire/voice/*.ogg
//      （用 AudioStreamOggVorbis.LoadFromBuffer 直接吃 pck 内原始字节，**不依赖 .import 导入产物**）。
//
// ★奖励：气道版留了个 CampfireRewardSink 的空壳（不敢猜加卡 API）。这里不猜 ——
//   直接发本模组**已有且已实机验证**的经济：仙元石 +1（GuEconomy.AddYuanShi），并刷计数器。
//   一次性判定写在 user://guwheel_campfire.json，来几次火堆都只发一次。
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

// ─────────────────────────────────────────────────────────────
//  一、本地化（火堆按钮文案）
// ─────────────────────────────────────────────────────────────

internal static class GuCampfireLoc
{
    internal const string OptionId = "gu_xiaohuxian";

    private static bool _done;

    private static readonly Dictionary<string, string> Keys = new()
    {
        ["OPTION_gu_xiaohuxian.name"] = "与小狐仙交谈",
        ["OPTION_gu_xiaohuxian.description"] = "地灵小狐仙守在火边。陪她说说话——不占用休息与锻造的次数。",
        ["OPTION_gu_xiaohuxian.descriptionDisabled"] = "地灵小狐仙守在火边。",
    };

    internal static bool Ready => _done;

    internal static void EnsureInjected()
    {
        if (_done) return;
        try
        {
            var lm = LocManager.Instance;
            if (lm is null) return;
            if (!LocString.Exists("rest_site_ui", "OPTION_gu_xiaohuxian.name"))
                lm.GetTable("rest_site_ui").MergeWith(Keys);
            _done = LocString.Exists("rest_site_ui", "OPTION_gu_xiaohuxian.name");
            GD.Print("[小狐仙] 火堆文案注入 生效=" + _done);
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 文案注入失败（本轮不挂入口）: " + e.Message);
        }
    }
}

// ─────────────────────────────────────────────────────────────
//  二、火堆入口
// ─────────────────────────────────────────────────────────────

internal sealed class GuCampfireRestOption : RestSiteOption
{
    internal GuCampfireRestOption(Player owner) : base(owner) { }

    public override string OptionId => GuCampfireLoc.OptionId;

    /// <summary>小狐仙立绘直接当按钮图标（本轮新导入的 ctex，不新增素材）。</summary>
    internal const string IconResPath = "res://images/xianqiao/campfire_01.png";

    public override IEnumerable<string> AssetPaths => new List<string> { IconResPath };

    public override bool IsEnabled
    {
        get
        {
            try { return GuCampfireData.Loaded || GuCampfireData.Load(); }
            catch { return false; }
        }
    }

    /// <summary>★返回 false ⇒ 本体不扣火堆行动次数（同 GuLianRestSiteOption 的语义）。</summary>
    public override async Task<bool> OnSelect()
    {
        try
        {
            await Task.Yield();

            // 首次交谈：先播 5 段过场演出（右键可跳），演完自动开对话；
            // 已看过 / 没素材 / 播放失败：直接开对话，绝不卡在这里。
            GuCampfireState.EnsureLoaded();
            if (!GuCampfireState.CinematicSeen && GuCampfireCinematic.HasAny())
            {
                var root = (Engine.GetMainLoop() as SceneTree)?.Root;
                if (root is not null)
                {
                    GD.Print("[小狐仙] 火堆入口点开：先播过场（不消耗火堆行动次数）");
                    GuCampfireCinematic.Play(root, GuCampfirePanel.OpenAuto);
                    return false;
                }
            }

            GuCampfirePanel.OpenAuto();
            GD.Print("[小狐仙] 火堆入口点开（不消耗火堆行动次数）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 打开对话失败: " + e.Message);
            try { GuCampfirePanel.OpenAuto(); } catch { /* 兜底也失败就放弃 */ }
        }
        return false;
    }

    public override Task DoLocalPostSelectVfx(CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>往火堆选项里挂「与小狐仙交谈」。与炼蛊入口同一分发器，互不干扰。</summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.ModifyRestSiteOptions),
    new[] { typeof(IRunState), typeof(Player), typeof(ICollection<RestSiteOption>) })]
internal static class GuCampfireRestInjectPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void AfterModify(IRunState runState, Player player, ICollection<RestSiteOption> options)
    {
        try
        {
            if (player is null || options is null) return;
            GuCampfireLoc.EnsureInjected();
            if (!GuCampfireLoc.Ready) return;
            if (!GuCampfireData.Loaded && !GuCampfireData.Load()) return;

            foreach (RestSiteOption o in options)
                if (string.Equals(o?.OptionId, GuCampfireLoc.OptionId, StringComparison.Ordinal)) return;

            options.Add(new GuCampfireRestOption(player));
            GD.Print("[小狐仙] 火堆入口已挂上（当前选项数 " + options.Count + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 火堆入口挂载失败（不影响原版火堆）: " + e.Message);
        }
    }
}

/// <summary>给小狐仙入口换图标（其余选项原样放行）。Icon 是非虚属性，只能 Prefix。</summary>
[HarmonyLib.HarmonyPatch(typeof(RestSiteOption), "get_Icon")]
internal static class GuCampfireIconPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool BeforeIcon(RestSiteOption __instance, ref Texture2D? __result)
    {
        try
        {
            if (__instance is null) return true;
            if (!string.Equals(__instance.OptionId, GuCampfireLoc.OptionId, StringComparison.Ordinal)) return true;
            var tex = GD.Load<Texture2D>(GuCampfireRestOption.IconResPath);
            if (tex is null) return true;
            __result = tex;
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 图标替换失败（交回本体）: " + e.Message);
            return true;
        }
    }
}

// ─────────────────────────────────────────────────────────────
//  三、对话数据
// ─────────────────────────────────────────────────────────────

internal static class GuCampfireData
{
    internal const string JsonPath = "res://GuWheelMod/campfire/campfire_dialogue.json";
    internal const string VoiceDir = "res://GuWheelMod/campfire/voice/";

    internal sealed class Opt
    {
        public string Text = "";
        public string Reply = "";
        public string Next = "";
        public string Flag = "";
        public bool EndsDialog;
    }

    internal sealed class Node
    {
        public string Id = "";
        public string Text = "";
        public readonly List<Opt> Options = new();
        /// <summary>配音段落 id（wake/wound/miss/comfort），空则沿用上一段。</summary>
        public string Cue = "";
    }

    internal static bool Loaded { get; private set; }
    internal static string Speaker = "地灵小狐仙";
    internal static string Entry = "n1";
    internal static readonly Dictionary<string, Node> Nodes = new(StringComparer.OrdinalIgnoreCase);

    internal static bool Load()
    {
        if (Loaded) return true;
        try
        {
            if (!FileAccess.FileExists(JsonPath))
            {
                GD.PrintErr("[小狐仙] 对话数据不存在: " + JsonPath);
                return false;
            }
            using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(JsonPath));
            var root = doc.RootElement;
            if (root.TryGetProperty("speaker", out var sp)) Speaker = sp.GetString() ?? Speaker;
            if (root.TryGetProperty("entry", out var en)) Entry = en.GetString() ?? Entry;
            if (!root.TryGetProperty("nodes", out var arr)) return false;

            foreach (var e in arr.EnumerateArray())
            {
                var n = new Node
                {
                    Id = Str(e, "id"),
                    Text = Str(e, "text"),
                    Cue = Str(e, "cue"),
                };
                if (e.TryGetProperty("options", out var opts))
                {
                    foreach (var o in opts.EnumerateArray())
                    {
                        n.Options.Add(new Opt
                        {
                            Text = Str(o, "text"),
                            Reply = Str(o, "reply"),
                            Next = Str(o, "next"),
                            Flag = Str(o, "flag"),
                            EndsDialog = o.TryGetProperty("endsDialog", out var ed) && ed.ValueKind == JsonValueKind.True,
                        });
                    }
                }
                if (!string.IsNullOrEmpty(n.Id)) Nodes[n.Id] = n;
            }
            Loaded = Nodes.Count > 0;
            GD.Print("[小狐仙] 对话已载入：" + Nodes.Count + " 节点，入口=" + Entry);
            return Loaded;
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 对话解析失败: " + e.Message);
            return false;
        }
    }

    private static string Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

    /// <summary>节点 → 配音段落。空 cue 时按节点 id 兜底（兼容老数据）。</summary>
    internal static string CueFor(string nodeId)
    {
        if (Nodes.TryGetValue(nodeId, out var n) && !string.IsNullOrEmpty(n.Cue)) return n.Cue;
        return nodeId switch
        {
            "n1" or "n2" => "wake",
            "n3" or "n6" => "miss",
            "n4" => "wound",
            "n5" or "n7" => "comfort",
            _ => "wake",
        };
    }
}

// ─────────────────────────────────────────────────────────────
//  四、状态存档（一次性奖励）
// ─────────────────────────────────────────────────────────────

internal static class GuCampfireState
{
    private const string SavePath = "user://guwheel_campfire.json";

    private static bool _loaded;
    internal static bool RewardTaken { get; private set; }

    /// <summary>过场演出是否已看过（看过就不再自动播，避免每次进火堆都播一遍）。</summary>
    internal static bool CinematicSeen { get; private set; }

    internal static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!FileAccess.FileExists(SavePath)) return;
            using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(SavePath));
            var root = doc.RootElement;
            RewardTaken = root.TryGetProperty("rewardTaken", out var t) && t.ValueKind == JsonValueKind.True;
            CinematicSeen = root.TryGetProperty("cinematicSeen", out var c) && c.ValueKind == JsonValueKind.True;
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 存档读取失败（按未领处理）: " + e.Message);
        }
    }

    private static void Save()
    {
        try
        {
            using var f = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write);
            f?.StoreString("{\n  \"rewardTaken\": " + (RewardTaken ? "true" : "false")
                           + ",\n  \"cinematicSeen\": " + (CinematicSeen ? "true" : "false") + "\n}\n");
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 存档写入失败: " + e.Message);
        }
    }

    internal static void MarkRewardTaken()
    {
        EnsureLoaded();
        RewardTaken = true;
        Save();
    }

    internal static void MarkCinematicSeen()
    {
        EnsureLoaded();
        if (CinematicSeen) return;
        CinematicSeen = true;
        Save();
    }
}

// ─────────────────────────────────────────────────────────────
//  五、对话面板
// ─────────────────────────────────────────────────────────────

internal partial class GuCampfirePanel : CanvasLayer
{
    private const string PortraitPath = "res://images/xianqiao/campfire_01.png";

    private static GuCampfirePanel? _instance;

    private Label _speaker = null!;
    private Label _text = null!;
    private VBoxContainer _options = null!;
    private TextureRect _portrait = null!;
    private AudioStreamPlayer _voice = null!;
    private Label _hint = null!;

    private GuCampfireData.Node? _current;
    private string _currentCue = "";
    /// <summary>当前是否停在"选项回应"态（此时只显示一个「继续」按钮）。</summary>
    private bool _showingReply;
    private string _pendingNext = "";
    private bool _pendingEnds;

    internal static void OpenAuto()
    {
        try
        {
            if (_instance is not null && IsInstanceValid(_instance)) { _instance.Visible = true; return; }
            if (!GuCampfireData.Loaded && !GuCampfireData.Load()) return;
            var layer = new GuCampfirePanel { Name = "GuCampfirePanel", Layer = 128 };
            var root = Engine.GetMainLoop() as SceneTree;
            root?.Root.AddChild(layer);
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 面板创建失败: " + e.Message);
        }
    }

    private static bool IsInstanceValid(GodotObject? o) => o is not null && GodotObject.IsInstanceValid(o);

    public override void _Ready()
    {
        _instance = this;
        BuildUi();
        // 首节点 = 入口节点；JSON 里若给 startOn 就用它
        GoTo(GuCampfireData.Entry);
    }

    public override void _ExitTree()
    {
        if (_instance == this) _instance = null;
    }

    // ---- UI ----

    private void BuildUi()
    {
        var backdrop = new ColorRect
        {
            Color = new Color(0.02f, 0.02f, 0.04f, 0.72f),
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(backdrop);

        var panel = new PanelContainer { Name = "Panel" };
        panel.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        panel.OffsetTop = -360;
        panel.OffsetBottom = -24;
        panel.OffsetLeft = 120;
        panel.OffsetRight = -120;
        AddChild(panel);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 18);
        panel.AddChild(row);

        _portrait = new TextureRect
        {
            Name = "Portrait",
            CustomMinimumSize = new Vector2(230, 0),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        try
        {
            var tex = GD.Load<Texture2D>(PortraitPath);
            if (tex is not null) _portrait.Texture = tex;
        }
        catch (Exception e) { GD.PrintErr("[小狐仙] 立绘加载失败: " + e.Message); }
        row.AddChild(_portrait);

        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 8);
        row.AddChild(right);

        _speaker = new Label { Text = GuCampfireData.Speaker };
        _speaker.AddThemeFontSizeOverride("font_size", 22);
        _speaker.AddThemeColorOverride("font_color", new Color(0.95f, 0.85f, 0.55f));
        right.AddChild(_speaker);

        _text = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        _text.AddThemeFontSizeOverride("font_size", 19);
        right.AddChild(_text);

        _options = new VBoxContainer();
        _options.AddThemeConstantOverride("separation", 6);
        right.AddChild(_options);

        _hint = new Label { Text = "ESC 结束对话 · 不消耗火堆行动次数" };
        _hint.AddThemeFontSizeOverride("font_size", 13);
        _hint.AddThemeColorOverride("font_color", new Color(0.7f, 0.7f, 0.75f));
        right.AddChild(_hint);

        _voice = new AudioStreamPlayer { Name = "Voice", VolumeDb = -8f };
        AddChild(_voice);
    }

    private void ClearOptions()
    {
        foreach (var c in _options.GetChildren()) { c.QueueFree(); }
    }

    private Button AddButton(string text, Action act)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(0, 38) };
        b.AddThemeFontSizeOverride("font_size", 18);
        b.Pressed += () => { try { act(); } catch (Exception e) { GD.PrintErr("[小狐仙] 按钮回调失败: " + e.Message); } };
        _options.AddChild(b);
        return b;
    }

    // ---- 流程 ----

    private void GoTo(string nodeId)
    {
        if (string.IsNullOrEmpty(nodeId) || !GuCampfireData.Nodes.TryGetValue(nodeId, out var node))
        {
            Finish();
            return;
        }
        _current = node;
        _showingReply = false;
        _text.Text = node.Text;
        ClearOptions();
        foreach (var opt in node.Options)
        {
            var captured = opt;
            AddButton(opt.Text, () => Choose(captured));
        }
        if (node.Options.Count == 0)
            AddButton("……", Finish);

        PlayCue(GuCampfireData.CueFor(node.Id));
    }

    private void Choose(GuCampfireData.Opt opt)
    {
        if (opt.EndsDialog || string.IsNullOrEmpty(opt.Next))
        {
            // 末节点：先显示回应，再结束
            if (!string.IsNullOrEmpty(opt.Reply))
            {
                _text.Text = "「" + opt.Reply + "」";
                _showingReply = true;
                _pendingNext = "";
                _pendingEnds = true;
                ClearOptions();
                AddButton("继续", Finish);
                return;
            }
            Finish();
            return;
        }

        if (!string.IsNullOrEmpty(opt.Reply))
        {
            _text.Text = "「" + opt.Reply + "」";
            _showingReply = true;
            _pendingNext = opt.Next;
            _pendingEnds = false;
            ClearOptions();
            AddButton("继续", () => GoTo(_pendingNext));
            return;
        }

        GoTo(opt.Next);
    }

    private void PlayCue(string cue)
    {
        if (string.IsNullOrEmpty(cue) || cue == _currentCue) return;
        _currentCue = cue;
        try
        {
            var path = GuCampfireData.VoiceDir + "cine_03_kit_" + cue + ".ogg";
            var map = new Dictionary<string, string>
            {
                ["wake"] = GuCampfireData.VoiceDir + "cine_03_kit_01_wake.ogg",
                ["wound"] = GuCampfireData.VoiceDir + "cine_03_kit_02_wound.ogg",
                ["miss"] = GuCampfireData.VoiceDir + "cine_03_kit_03_miss.ogg",
                ["comfort"] = GuCampfireData.VoiceDir + "cine_03_kit_04_comfort.ogg",
            };
            if (map.TryGetValue(cue, out var real)) path = real;

            if (!FileAccess.FileExists(path)) { GD.PrintErr("[小狐仙] 配音缺失: " + path); return; }
            var bytes = FileAccess.GetFileAsBytes(path);
            var stream = AudioStreamOggVorbis.LoadFromBuffer(bytes);
            if (stream is null) { GD.PrintErr("[小狐仙] 配音解码失败: " + path); return; }
            _voice.Stream = stream;
            _voice.Play();
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 配音播放失败（不打断对话）: " + e.Message);
        }
    }

    private void Finish()
    {
        try { _voice?.Stop(); } catch { }

        try
        {
            GuCampfireState.EnsureLoaded();
            if (!GuCampfireState.RewardTaken)
            {
                GuEconomy.AddYuanShi(1);
                GuCurrencyRelics.RefreshAll();
                GuCampfireState.MarkRewardTaken();
                GD.Print("[小狐仙] 首次交谈奖励：元石 +1（现 " + GuEconomy.YuanShi + "）");
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[小狐仙] 发放奖励失败: " + e.Message);
        }

        QueueFree();
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape)
        {
            Finish();
            GetViewport().SetInputAsHandled();
        }
    }
}
