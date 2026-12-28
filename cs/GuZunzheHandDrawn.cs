// 蛊界·尊者「手绘序列帧」视觉接线（2026-12-13 第 113 轮新增）。
//
// ── 需求 ──
// GuZunzheMonsters.cs 里十个尊者怪物，视觉是**借用本体 Spine 骨骼场景**。
// 现拿到一套手绘序列帧（daai/dameng/honglian/juyang/wuji/xingxiu/youhun 七套，
// 每套 6 个动作 idle/attack1/attack2/hurt/cast/ult），要让尊者怪物在战斗里用它动起来。
//
// ── ★两条卡住的本体事实（v0.114 反编译实证，v0.115 同源）──
// (1) 本体强转视觉根节点类型：
//       MonsterModel.cs:286  `PreloadManager.Cache.GetScene(VisualsPath).Instantiate<NCreatureVisuals>()`
//     而豆包七套 tscn 的根节点是**裸 Node2D，没挂 NCreatureVisuals 脚本**
//     （本体每个 creature_visuals/*.tscn 根节点都挂 res://src/Core/Nodes/Combat/NCreatureVisuals.cs）。
//     ⇒ 把 VisualsPath 直接指过去 → Instantiate 抛异常 → 走 catch 回退**错误占位图**，
//       比现在（能借到骨骼、能动）更差。所以**不能靠改路径**，必须自己造合法节点。
// (2) 本体战斗动画是 **Spine 专属**：
//       NCreature.cs:569   `if (HasSpineAnimation) { _spineAnimator = Entity.Monster.GenerateAnimator(...); }`
//       NCreature.cs:935   `SetAnimationTrigger(t) => _spineAnimator?.SetTrigger(t);`
//       NCreatureVisuals.cs:218 `HasSpineAnimation => SpineBody != null`，:261 仅当节点是 SpineSprite 才建 MegaSprite
//     ⇒ AnimatedSprite2D 时 _spineAnimator 为 null，**本体一帧都不会播**（不崩，但除 autoplay 的 idle 外全程静止）。
//     ⇒ 所以除了造节点，还必须 patch SetAnimationTrigger 把触发名翻译成帧动画名。
//
// ── 本文件的做法（两个补丁）──
//   A. patch MonsterModel.CreateVisuals 的 Postfix：命中且资源可用时，用代码 new 一个合法
//      NCreatureVisuals，按豆包场景原样数值挂 AnimatedSprite2D + Bounds + 三个 Marker，替换返回值。
//      返回前**自查 `%Visuals` 能否解析**（NCreatureVisuals._Ready:253 用 GetNode("%Visuals")，
//      解析不了会在那儿抛异常），解析不了就原样返回、继续用骨骼。
//   B. patch NCreature.SetAnimationTrigger 的 Postfix：只对「无 Spine 且是我们尊者」的节点生效，
//      把 Idle/Attack/Hit/Cast/Dead 翻译成 idle/attack1↔attack2/hurt/cast/hurt。
//
// ── 为什么不会影响别的怪 ──
// 本体碰 Spine 处都有保护（NCombatUi.cs:395 判 HasSpineAnimation；CreatureCmd.cs:971 只在 IsPlayer 分支；
// SetScaleAndHue / UpdatePhobiaMode 内部判 SpineBody != null；DoomPower.cs:169 判 SpineAnimation.IsValid），
// 非 Spine 节点只会静默跳过。补丁 B 第一行就 `if (HasSpineAnimation) return;`，骨骼怪一行都不执行。
//
// ── 回退与开关 ──
// 存档目录放 guwheel_zunzhe_hd.txt 写 off 可整体退回本体骨骼（不用重编译）；
// 资源不在包内、动作缺失、% 解析失败，任一情况都自动回退骨骼。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>尊者怪物 → 手绘序列帧 的映射、视觉节点构建与动画翻译。</summary>
internal static class GuZunzheHandDrawn
{
    /// <summary>七套 SpriteFrames 在 pck 里的位置（豆包工程 sprites\ 目录，导出后路径不变）。</summary>
    private const string FramesDir = "res://sprites/";
    private const string FramesSuffix = "_sprites.tres";

    /// <summary>怪物类名 → 手绘角色基名。没列上的怪物继续借本体骨骼（保持现状）。
    /// 豆包另有 daai / dameng 两套，等对应怪物类注册好后加进本表即可。</summary>
    private static readonly Dictionary<string, RoleVisual> RoleByMonster = new()
    {
        { "GuXingXiuZunMonster",  new RoleVisual("xingxiu",  -205.1156f, -596.1174f, 0.801233f, 155.4f) },
        { "GuWuJiZunMonster",     new RoleVisual("wuji",     -205.5163f, -596.1174f, 0.801233f, 193.5f) },
        { "GuHongLianZunMonster", new RoleVisual("honglian", -205.2000f, -595.2000f, 0.800000f, 192.4f) },
        { "GuJuYangZunMonster",   new RoleVisual("juyang",   -205.5163f, -596.1174f, 0.801233f, 191.9f) },
        { "GuYouHunZunMonster",   new RoleVisual("youhun",   -205.9169f, -596.1174f, 0.801233f, 177.1f) },
        // 2026-12-14：补上此前「有怪物类无手绘」的五位（帧从 DLL 旁 ZunzheFrames\<role> 读，见 TryLoadDiskFrames）
        { "GuLeTuZunMonster",     new RoleVisual("letu",     -205.5163f, -596.1174f, 0.801233f, 193.5f) },
        { "GuDaoTianZunMonster",  new RoleVisual("daotian",  -205.5163f, -596.1174f, 0.801233f, 193.5f) },
        { "GuKuangManZunMonster", new RoleVisual("kuangman", -205.5163f, -596.1174f, 0.801233f, 193.5f) },
        { "GuYuanLianZunMonster", new RoleVisual("yuanlian", -205.5163f, -596.1174f, 0.801233f, 193.5f) },
        { "GuYuanShiZunMonster",  new RoleVisual("yuanshi",  -205.5163f, -596.1174f, 0.801233f, 193.5f) },
    };

    /// <summary>
    /// ★R321（2026-12-18）：赛尔 54 只一次性登记。
    /// 类名 `Tian_3914` → role `tian_3914`；摆放参数沿用尊者那套（同一画布尺度），
    /// 帧到了由 TryLoadDiskFrames 从 DLL 旁 ZunheFrames&lt;role&gt; 接管，没到就继续借本体骨骼。
    /// 这样 SkinSwitcher 认的 meta `gu_hd_role` 里就有 54 个真实 slug，不用改它的代码。
    /// </summary>
    static GuZunzheHandDrawn()
    {
        const float X = -205.5163f, Y = -596.1174f, S = 0.801233f, HW = 193.5f;
        foreach (string slug in GuSeer54Registry.Slugs)
        {
            int us = slug.IndexOf('_');
            if (us <= 0 || us >= slug.Length - 1) continue;
            string cls = char.ToUpperInvariant(slug[0]) + slug.Substring(1, us - 1) + slug.Substring(us);
            if (RoleByMonster.ContainsKey(cls)) continue;
            RoleByMonster[cls] = new RoleVisual(slug, X, Y, S, HW);
        }
    }

    /// <summary>一套手绘视觉的摆放参数，数值逐条抄自豆包 *_visuals.tscn。</summary>
    /// <param name="Role">基名。</param>
    /// <param name="X">贴图节点 x。</param>
    /// <param name="Y">贴图节点 y。</param>
    /// <param name="Scale">贴图缩放。</param>
    /// <param name="HalfWidth">Bounds 左右半宽（offset_left = -此值, offset_right = +此值）。</param>
    internal record RoleVisual(string Role, float X, float Y, float Scale, float HalfWidth);

    /// <summary>
    /// 本体触发名 → 手绘动作名。本体只有这五个触发点（NCreature.SetAnimationTrigger 的调用方），
    /// 外加 Revive。手绘有 idle/attack1/attack2/hurt/cast/ult/death。
    /// ★R758：Dead 改成优先 death（对齐 Sts2CharForge 动画页 7 槽里的「死亡」），
    ///        资源没有 death 时按 <see cref="FallbackChain"/> 退回 hurt，再没有就 idle —— 不会变成"卡在上一帧"。
    /// </summary>
    private static readonly Dictionary<string, string> ClipByTrigger = new()
    {
        { "Idle",   "idle"  },
        { "Hit",    "hurt"  },
        { "Attack", "atk"   },   // 特殊值：attack1 / attack2 轮换
        { "Cast",   "cast"  },
        { "Dead",   "death" },
        { "Revive", "idle"  },
    };

    /// <summary>
    /// 缺帧时的退路。CharForge 的 7 个动作槽是 idle/attack/cast/hurt/death/campfire/shop，
    /// 我们这边帧集可能只做了前几个，所以每一档都要能给出一条"退到哪"的链。
    /// campfire / shop 不在战斗触发点上（休息处与商店走立绘叠加），列在这里只为了让 clips 配置能命中同一个名字。
    /// </summary>
    private static string[] FallbackChain(string clip) => clip switch
    {
        "death"            => new[] { "death", "hurt", "idle" },
        "hurt"             => new[] { "hurt", "idle" },
        "cast"             => new[] { "cast", "attack1", "attack2", "idle" },
        "attack1"          => new[] { "attack1", "attack", "attack2", "idle" },
        "attack2"          => new[] { "attack2", "attack", "attack1", "idle" },
        "campfire" or "shop" => new[] { clip, "idle" },
        _                  => new[] { clip, "idle" },
    };

    private static int _attackFlip;
    private static readonly Dictionary<string, bool> FramesExistCache = new();
    private static bool? _enabled;

    private static bool Enabled
    {
        get
        {
            if (_enabled.HasValue) return _enabled.Value;
            _enabled = true;
            try
            {
                string p = "user://guwheel_zunzhe_hd.txt";
                if (Godot.FileAccess.FileExists(p))
                {
                    using var f = Godot.FileAccess.Open(p, Godot.FileAccess.ModeFlags.Read);
                    string? txt = f?.GetAsText();
                    if (txt != null && txt.Trim().StartsWith("off", StringComparison.OrdinalIgnoreCase))
                    {
                        _enabled = false;
                        Log.Info("[尊者手绘] 开关文件为 off，全部尊者继续用本体骨骼。");
                    }
                }
            }
            catch (Exception ex) { Log.Error("[尊者手绘] 读开关失败，按开启处理: " + ex.Message); }
            return _enabled.Value;
        }
    }

    /// <summary>该怪物类是否配了手绘（不看资源在不在）。</summary>
    internal static bool HasRole(Type? monsterType)
        => monsterType != null && RoleByMonster.ContainsKey(monsterType.Name);

    /// <summary>
    /// 把本体触发名翻成该怪可用的手绘动作名；资源里没有这个动作时返回 null（保持当前动画）。
    /// </summary>
    internal static string? ClipFor(NCreatureVisuals? visuals, string trigger)
    {
        try
        {
            if (visuals == null || string.IsNullOrEmpty(trigger)) return null;
            if (!visuals.HasMeta(MetaRole)) return null;
            string? role = visuals.GetMeta(MetaRole).AsString();
            if (string.IsNullOrEmpty(role)) return null;

            string clip;
            if (trigger == "Attack")
            {
                _attackFlip ^= 1;
                clip = _attackFlip == 0 ? "attack1" : "attack2";
            }
            else if (!ClipByTrigger.TryGetValue(trigger, out clip!)) return null;

            var sprite = visuals.GetNodeOrNull<AnimatedSprite2D>("%Visuals");
            var frames = sprite?.SpriteFrames;
            if (frames == null) return null;
            // ★R758：按退路链找第一个真实存在的动作；全都没有返回 null（保持当前动画）
            foreach (string cand in FallbackChain(clip))
                if (!string.IsNullOrEmpty(cand) && frames.HasAnimation(cand)) return cand;
            return null;
        }
        catch { return null; }
    }

    /// <summary>挂在我们造出来的 NCreatureVisuals 上，标记它属于哪个手绘角色。</summary>
    internal const string MetaRole = "gu_hd_role";

    // ★R756 动作槽参数用：三个 meta 挂在 AnimatedSprite2D 上
    internal const string BaseOffMeta = "gu_base_off";       // 构造时的 Offset（世界单位 / 缩放）
    internal const string BaseScaleMeta = "gu_base_scale";   // 构造时的 Scale
    internal const string TwActiveMeta = "gu_tw_active";     // 当前几何是否被动作槽改过

    /// <summary>可游玩角色 ID（AbstractModel.Id.Entry 小写）→ 手绘角色基名。
    /// ★第 114 轮加：尊者**游玩角色**原本全是铁甲战士，真因是豆包那份 ExampleMod.dll 里
    ///   CharacterVisualsFallbackPatch 在「缺 res://scenes/creature_visuals/&lt;id&gt;.tscn」时
    ///   主动把 __result 改成 ironclad（全机 pck 里确实没有这些角色的立绘场景，已实测）。
    ///   角色侧走 CharacterModel.CreateVisuals（与怪物侧 MonsterModel.CreateVisuals 是两个方法），
    ///   故单独补一次。没列上的角色保持铁甲战士不动。
    ///
    /// ★★坐标是**玩家侧口径**，不能抄怪物侧：本体 ironclad.tscn 实测（从 SlayTheSpire2.pck 取出原文件）
    ///   Bounds 半宽 121 / offset_top -278、CenterPos=(4,-168)、IntentPos=(30,-310)、
    ///   Visuals scale=0.28 / position=(5,-19)。怪物侧是半宽~190 / top -525 / scale 0.80。
    ///   帧图实测 512×768。scale 先按 512*0.28≈143 宽这个量级取，比铁甲战士略大；实机若偏再调本表。
    ///   X/Y 是「贴图左上角」坐标（AnimatedSprite2D Centered=false），
    ///   取 X=-72 让 512*scale 水平居中于 0，Y 让脚部落在 0 附近（对齐骨骼脚底）。</summary>
    private static readonly Dictionary<string, string> RoleByCharacterId = new()
    {
        { "xingxiu_xian_zun_character",  "xingxiu"  },
        { "wuji_mo_zun_character",       "wuji"     },
        { "honglian_mo_zun_character",   "honglian" },
        { "juyang_xian_zun_character",   "juyang"   },
        { "youhun_mo_zun_character",     "youhun"   },
        { "daai_xian_zun_character",     "daai"     },
        // 2026-12-14：补上此前未映射的五位（帧从 DLL 旁 ZunzheFrames\<role> 读，见 TryLoadDiskFrames）
        { "yuan_shi_xian_zun_character", "yuanshi"  },
        { "kuangman_mo_zun_character",   "kuangman" },
        { "yuanlian_xian_zun_character", "yuanlian" },
        { "daotian_mo_zun_character",    "daotian"  },
        { "letu_xian_zun_character",     "letu"     },
        // 2026-12-27：补上炼天（mods\GuWheelMod\ZunzheFrames\liantian 早已有 36 帧 + fx，
        //   此前只是白名单漏了它，导致手绘永不接管、只能靠 SkinSwitcher 的通路）。
        { "lian_tian_mo_zun_character",  "liantian" },
    };

    /// <summary>玩家侧一套视觉的摆放参数（口径见上表注释）。</summary>
    private static readonly RoleVisual CharacterVisual = new("?", -72f, -215f, 0.28f, 121f);

    /// <summary>该可游玩角色是否配了手绘（按角色 ID）。</summary>
    internal static bool HasRoleById(string? idEntry)
        => !string.IsNullOrEmpty(idEntry) && RoleByCharacterId.ContainsKey(idEntry.ToLowerInvariant());

    /// <summary>按角色 ID 构建手绘视觉；未映射返回 null。</summary>
    internal static NCreatureVisuals? BuildById(string? idEntry)
    {
        if (string.IsNullOrEmpty(idEntry)) return null;
        if (!RoleByCharacterId.TryGetValue(idEntry.ToLowerInvariant(), out string? role)) return null;
        // ★R1068（2026-12-27）手绘给模型皮肤让位：
        //   SkinSwitcher 换骨架的 SpineSkinSwap 有硬闸 —— 立绘节点必须是 SpineSprite，否则「跳过」。
        //   手绘会把整个 visuals 换成 SpriteFrames 的 Sprite2D，于是「换模型」对手绘角色一律失效。
        //   所以：该角色在皮肤面板上选的是 kind=spine 的皮肤时，这里直接不接管，把 SpineSprite 留给 SkinSwitcher。
        try
        {
            if (GuSkinDoctor.ChosenSkinKind(idEntry) == "spine")
            {
                Log.Info("[尊者手绘] 角色 " + idEntry + " 选了骨架皮肤（kind=spine），手绘让位，交给 SkinSwitcher 换骨架");
                return null;
            }
        }
        catch (Exception ex) { Log.Warn("[尊者手绘] 查皮肤类型失败（仍按手绘处理）: " + ex.Message); }
        return BuildCore(CharacterVisual with { Role = role }, "角色 " + idEntry, isCharacter: true);
    }

    internal static NCreatureVisuals? Build(Type monsterType)
    {
        if (monsterType == null) return null;
        if (!RoleByMonster.TryGetValue(monsterType.Name, out RoleVisual? rv)) return null;
        return BuildCore(rv, monsterType.Name, isCharacter: false);
    }

    // ── 玩家侧（可游玩角色）几何参数 ─────────────────────────────
    // 口径来源：本体 scenes/creature_visuals/ironclad.tscn（从 SlayTheSpire2.pck 实读）
    //   Visuals: position=(5,-19) scale=0.28   Bounds: 半宽121 / top -278
    //   CenterPos=(4,-168)  IntentPos=(30,-310)
    // 帧图实测 512×768。ironclad 骨骼 scale 0.28 不代表帧图 scale 0.28，
    // 故**纵向落位按帧图实际高度自动算**（图底贴 y=0），不写死；scale 可在存档目录覆盖。
    // 调参不用重编译：在存档目录放 guwheel_zunzhe_char.txt，内容如
    //   scale=0.5  x=0  footY=0  halfWidth=150  boundsTop=-300
    private const float IroncladBoundsTop = -278f;
    private static readonly Dictionary<string, float> _charCfg = new();
    private static bool _charCfgRead;

    private static void ReadCharCfg()
    {
        if (_charCfgRead) return;
        _charCfgRead = true;
        try
        {
            const string p = "user://guwheel_zunzhe_char.txt";
            if (!Godot.FileAccess.FileExists(p)) return;
            using var f = Godot.FileAccess.Open(p, Godot.FileAccess.ModeFlags.Read);
            string? txt = f?.GetAsText();
            if (string.IsNullOrEmpty(txt)) return;
            foreach (string raw in txt.Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line[..eq].Trim();
                if (float.TryParse(line[(eq + 1)..].Trim(),
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float v))
                    _charCfg[k] = v;
            }
            Log.Info("[尊者手绘] 读到角色调参 " + _charCfg.Count + " 项: " + txt.Replace("\n", " ").Trim());
        }
        catch (Exception ex) { Log.Warn("[尊者手绘] 角色调参文件读取失败，用默认值: " + ex.Message); }
    }

    private static float CharCfg(string key, float def)
    {
        ReadCharCfg();
        return _charCfg.TryGetValue(key, out float v) ? v : def;
    }

    /// <summary>量一套帧图的高度（用于自动纵向落位）；量不到返回 0。</summary>
    private static float MeasureFrameHeight(SpriteFrames frames)
    {
        try
        {
            if (!frames.HasAnimation("idle") || frames.GetFrameCount("idle") == 0) return 0f;
            return frames.GetFrameTexture("idle", 0)?.GetHeight() ?? 0f;
        }
        catch { return 0f; }
    }

    // ── 磁盘帧回落（2026-12-14）──────────────────────────────────
    //   GuZhenRen.pck 只烘了七套（daai/dameng/honglian/juyang/wuji/xingxiu/youhun）；
    //   其余尊者（乐土/盗天/狂蛮/元莲/元始）的 36 帧放磁盘：
    //     <DLL 所在目录>\ZunzheFrames\<role>\<action>_<NN>.png
    //   与 GuVoice 的 Voice\<name>.wav 同一套「DLL 旁裸文件」约定，换帧不用重导 pck。
    //   文件名兼容 <role>_<action>_<NN>.png 与 <action>_<NN>.png。
    private static readonly Dictionary<string, SpriteFrames?> DiskFramesCache = new();

    private static string? DiskFramesRoot()
    {
        try
        {
            string loc = typeof(GuZunzheHandDrawn).Assembly.Location;
            if (string.IsNullOrEmpty(loc)) return null;
            string? dir = Path.GetDirectoryName(loc);
            if (string.IsNullOrEmpty(dir)) return null;
            return Path.Combine(dir!, "ZunzheFrames");
        }
        catch { return null; }
    }

    // ── ★R1155：帧的第二来源 —— 装机 SkinSwitcher 的皮肤包 ──────────────
    //   人物池 475 位的 role 是 SkinSwitcher 的皮肤 slug（例：xsz_4529），原装帧在
    //     mods\SkinSwitcher\data\skins\<role>_hand\frames\*.png
    //   我们此前只把 66 套复制进 ZunzheFrames\<role>，其余 441 位查不到帧
    //   ⇒ 回退本体骨骼（蛊界第 2 幕里那两只就成了本体怪的皮——玩家报「用了奥提斯的皮肤」）。
    //   这里补一条回退链：ZunzheFrames\<role> → 各皮肤包 <role>_hand\frames。
    private static List<string>? _skinRoots;
    private static List<string> SkinRoots()
    {
        if (_skinRoots is not null) return _skinRoots;
        var roots = new List<string>();
        try
        {
            string loc = typeof(GuZunzheHandDrawn).Assembly.Location;
            string? mods = Path.GetDirectoryName(Path.GetDirectoryName(loc ?? ""));
            if (!string.IsNullOrEmpty(mods))
            {
                string p0 = Path.Combine(mods!, "SkinSwitcher", "data", "skins");
                if (Directory.Exists(p0)) roots.Add(p0);
                // 同级模组自带的 data\skins（皮肤包独立成 mod 时）
                try
                {
                    foreach (string d in Directory.EnumerateDirectories(mods!))
                    {
                        string p = Path.Combine(d, "data", "skins");
                        if (Directory.Exists(p) && !roots.Contains(p)) roots.Add(p);
                    }
                }
                catch { }
                // Steam 工坊订阅版：steamapps\workshop\content\2868840\<id>\data\skins
                try
                {
                    string? game = Path.GetDirectoryName(mods!);
                    string? steamapps = Path.GetDirectoryName(game ?? "");
                    if (!string.IsNullOrEmpty(steamapps))
                    {
                        string ws = Path.Combine(steamapps!, "workshop", "content", "2868840");
                        if (Directory.Exists(ws))
                            foreach (string d in Directory.EnumerateDirectories(ws))
                            {
                                string p = Path.Combine(d, "data", "skins");
                                if (Directory.Exists(p) && !roots.Contains(p)) roots.Add(p);
                            }
                    }
                }
                catch { }
            }
        }
        catch { }
        _skinRoots = roots;
        if (roots.Count == 0) Log.Warn("[尊者手绘] 未发现皮肤包目录，人物池只能借本体骨骼");
        else Log.Info("[尊者手绘] 皮肤包目录 " + roots.Count + " 个");
        return roots;
    }

    private static SpriteFrames? TryLoadDiskFrames(string role)
    {
        if (DiskFramesCache.TryGetValue(role, out SpriteFrames? cached)) return cached;
        SpriteFrames? sf = null;
        try
        {
            var cands = new List<string>();
            string? root = DiskFramesRoot();
            if (root != null) cands.Add(Path.Combine(root, role));
            foreach (string sr in SkinRoots())
            {
                cands.Add(Path.Combine(sr, role + "_hand", "frames"));
                cands.Add(Path.Combine(sr, role, "frames"));
                cands.Add(Path.Combine(sr, role + "_hand"));
                cands.Add(Path.Combine(sr, role));
            }
            foreach (string dir in cands)
            {
                if (!Directory.Exists(dir)) continue;
                sf = BuildFramesFromDir(dir, role);
                if (sf != null) { Log.Info("[尊者手绘] 帧目录命中 " + role + " → " + dir); break; }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[尊者手绘] 磁盘帧 " + role + " 构建失败: " + ex.Message);
        }
        if (sf == null) Log.Warn("[尊者手绘] 磁盘帧目录不可用: " + role);
        DiskFramesCache[role] = sf;
        return sf;
    }

    private static SpriteFrames? BuildFramesFromDir(string dir, string role)
    {
        var groups = new Dictionary<string, List<(int Idx, string File)>>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.EnumerateFiles(dir, "*.png", SearchOption.TopDirectoryOnly))
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            if (stem.StartsWith(role + "_", StringComparison.OrdinalIgnoreCase)) stem = stem.Substring(role.Length + 1);
            int cut = stem.LastIndexOf('_');
            if (cut <= 0) continue;
            if (!int.TryParse(stem.Substring(cut + 1), out int idx)) continue;
            string action = stem.Substring(0, cut);
            if (!groups.TryGetValue(action, out List<(int Idx, string File)>? list))
            {
                list = new List<(int, string)>();
                groups[action] = list;
            }
            list.Add((idx, file));
        }
        if (groups.Count == 0) return null;

        var sf = new SpriteFrames();
        foreach (KeyValuePair<string, List<(int Idx, string File)>> kv in groups)
        {
            string action = kv.Key;
            kv.Value.Sort((a, b) => a.Idx.CompareTo(b.Idx));
            if (!sf.HasAnimation(action)) sf.AddAnimation(action);
            foreach (var item in kv.Value)
            {
                Image? img = Image.LoadFromFile(item.File);
                if (img == null) { Log.Warn("[尊者手绘] 读不出图片: " + item.File); continue; }
                try { if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8); } catch { }
                sf.AddFrame(action, ImageTexture.CreateFromImage(img), 1.0f);
            }
            bool isIdle = action.Equals("idle", StringComparison.OrdinalIgnoreCase);
            bool isUlt = action.Equals("ult", StringComparison.OrdinalIgnoreCase);
            sf.SetAnimationSpeed(action, isUlt ? 10.0 : 12.0);
            sf.SetAnimationLoop(action, isIdle);
        }
        if (sf.HasAnimation("default")) sf.RemoveAnimation("default");
        if (!sf.HasAnimation("idle"))
        {
            // ★R1158：皮肤包缺 idle 段时不再整只丢回本体骨骼（实测唯一一例：RW_0170 白沧水 role=bcs_4273，
            //   该皮肤只出了 attack1 的 125 张帧，skin.json 里写的 idle/attack2 磁盘上没有）。
            //   口径：拿第一个有帧的段的首帧当静态待机 —— 还是我方美术，只是不动。
            string[] names = sf.GetAnimationNames();
            if (names.Length == 0) return null;
            string first = names[0];
            SpriteFrames idleOnly = new SpriteFrames();
            if (sf.GetFrameCount(first) > 0) idleOnly.AddFrame("idle", sf.GetFrameTexture(first, 0), 1.0f);
            if (idleOnly.GetFrameCount("idle") == 0) return null;
            idleOnly.SetAnimationLoop("idle", true);
            Log.Warn("[尊者手绘] 磁盘帧集 " + role + " 无 idle 段，用 " + first + " 首帧当静态待机");
            return idleOnly;
        }
        Log.Info("[尊者手绘] 磁盘帧集 " + role + " 已构建：" + sf.GetAnimationNames().Length + " 段");
        return sf;
    }

    private static NCreatureVisuals? BuildCore(RoleVisual rv, string tag, bool isCharacter)
    {
        try
        {
            if (!Enabled) return null;

            string res = FramesDir + rv.Role + FramesSuffix;
            if (!FramesExistCache.TryGetValue(res, out bool exist))
            {
                // ★不能用 FileAccess.FileExists：导出到 pck 后，包内实际条目是
                //   sprites/<role>_sprites.tres.remap，真身在 .godot/exported/<id>/export-*-<role>_sprites.res，
                //   FileExists("res://sprites/x.tres") 会返回 false ⇒ 直接放弃换模型（实测 GuZhenRen.pck 就是这个结构）。
                //   ResourceLoader.Exists 会走 remap 解析，才是导出环境下的正确判法；两者取或，兼容开发期直接跑工程。
                exist = ResourceLoader.Exists(res) || Godot.FileAccess.FileExists(res);
                FramesExistCache[res] = exist;
                Log.Info("[尊者手绘] " + tag + " 帧资源 " + res + (exist ? " 可用" : " 不可用，试磁盘帧目录"));
            }

            SpriteFrames? frames = exist ? GD.Load<SpriteFrames>(res) : null;
            if (frames == null || !frames.HasAnimation("idle"))
            {
                // ★回落（2026-12-14）：GuZhenRen.pck 只烘了七套；其余尊者从 DLL 旁的裸 PNG 目录构建：
                //   <DLL 目录>\ZunzheFrames\<role>\<action>_<NN>.png
                frames = TryLoadDiskFrames(rv.Role);
                if (frames != null) Log.Info("[尊者手绘] " + tag + " 帧源 → 磁盘目录 ZunzheFrames/" + rv.Role);
            }
            if (frames == null || !frames.HasAnimation("idle"))
            {
                Log.Warn("[尊者手绘] " + res + " 加载为空、磁盘帧目录也不可用，继续用本体骨骼。");
                return null;
            }

            var root = new NCreatureVisuals();
            root.SetMeta(MetaRole, rv.Role);

            // ── 贴图本体（豆包场景里 unique_name_in_owner=true，本体 _Ready 用 %Visuals 取）──
            float sx = rv.X, sy = rv.Y, ssc = rv.Scale;

            if (isCharacter)
            {
                // 玩家侧：scale/x/脚底线全部可在存档目录 guwheel_zunzhe_char.txt 覆盖，
                // 默认 scale=0.5（帧图 512×768 ⇒ 显示约 256×384，量级接近本体角色）；
                // 纵向**按帧图实际高度自动算**：图底贴 footY（默认 0 = 对齐骨骼脚底），
                // 这样不必事先知道图高就能落位，也避免手填数值把角色顶飞。
                ssc = CharCfg("scale", 0.5f);
                sx = CharCfg("x", 0f);
                float footY = CharCfg("footY", 0f);
                float texH = MeasureFrameHeight(frames);
                sy = texH > 0f ? footY - texH * ssc : CharCfg("y", -384f);
                Log.Info($"[尊者手绘] {tag} 角色几何 scale={ssc} x={sx} 图高={texH} → 贴图 y={sy} footY={footY}");
            }

            // ★R648/R649：每角色视觉覆盖（x / y / scale / halfWidth），**玩家侧与怪物侧都生效**。
            //   查找：user://guwheel_zunzhe_visual.json（优先）→ res://GuWheelMod/zunzhe_visual.json（兜底）。
            //   玩家侧在 txt 全局值之上再按角色覆盖一次，所以可以只调某一个尊者而不动全局。
            if (GuZunzheVisualOverride.TryGet(rv.Role, GuSkinBridge.GetSelected(rv.Role), out GuVisualOverride ov))
            {
                if (ov.X is float ox) sx = ox;
                if (ov.Y is float oy) sy = oy;
                if (ov.Scale is float os) ssc = os;
                if (ov.HalfWidth is float ohw) rv = rv with { HalfWidth = ohw };
                Log.Info($"[尊者视觉] {rv.Role}{(isCharacter ? "(角色)" : "(怪物)")} 覆盖生效 x={sx} y={sy} scale={ssc} halfWidth={rv.HalfWidth}");
            }
            // ★2026-12-19 修复「模型出场景外」：SkinSwitcher 帧皮 FitOverlay 只改 Offset/Scale，
            //   并假定 Visuals 的 Position=(0,0)、脚底贴在节点原点。原先这里用 Position=(sx,sy)+Offset=(0,0)
            //   落位，被套皮肤后 Position 残留 (-205.5,-596.1) 把整只立绘顶到场景左上外。
            //   改成数学等价的写法：Position=0，把 (sx,sy) 折进 Offset=(sx/ssc, sy/ssc)——
            //   没套皮肤时画面与原来一致；套皮肤时 FitOverlay 重置 Offset/Scale 后正好落回脚底原点。
            var sprite = new AnimatedSprite2D
            {
                Name = "Visuals",
                Position = Vector2.Zero,
                Offset = Math.Abs(ssc) > 1e-6f ? new Vector2(sx / ssc, sy / ssc) : Vector2.Zero,
                Scale = new Vector2(ssc, ssc),
                Centered = false,               // 豆包场景 centered 默认 false
                SpriteFrames = frames,
                Autoplay = "idle",              // 豆包场景 autoplay="idle"
            };
            root.AddChild(sprite);
            sprite.SetOwner(root);              // 必须先设 owner 再设 unique，Godot 4 无 owner 会报错
            sprite.SetUniqueNameInOwner(true);

            // ★R756：把构造出来的基础几何记进 meta，动作槽换装时按「基础 + 动作增量」重算，
            //   这样切回没有配置的动作也能精确复位（不用再猜 sx/sy/ssc 在闭包里还活着）。
            sprite.SetMeta(BaseOffMeta, sprite.Offset);
            sprite.SetMeta(BaseScaleMeta, ssc);
            sprite.SetMeta(TwActiveMeta, false);

            // ── 受击判定框（本体 _Ready:256 GetNode<Control>("%Bounds")，必需）──
            // ★玩家侧与怪物侧口径不同，见 CharacterGeom 注释，这里分两套。
            float boundsTop = isCharacter ? IroncladBoundsTop : -525.2f;
            var bounds = new Control
            {
                Name = "Bounds",
                OffsetLeft = -rv.HalfWidth,
                OffsetTop = boundsTop,
                OffsetRight = rv.HalfWidth,
                OffsetBottom = 0f,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            root.AddChild(bounds);
            bounds.SetOwner(root);
            bounds.SetUniqueNameInOwner(true);

            // ── 三个定位点（本体 _Ready:257-258 必需 IntentPos/CenterPos；TalkPos 可选）──
            if (isCharacter)
            {
                // 数值逐条抄自本体 scenes/creature_visuals/ironclad.tscn（从 SlayTheSpire2.pck 取出实读）
                AddMarker(root, "IntentPos", new Vector2(30f, -310f));
                AddMarker(root, "CenterPos", new Vector2(4f, -168f));
                AddMarker(root, "TalkPos", new Vector2(56f, -330f));
            }
            else
            {
                AddMarker(root, "IntentPos", new Vector2(rv.X, -545.2f));
                AddMarker(root, "CenterPos", new Vector2(rv.X, -779.2f));
                AddMarker(root, "TalkPos", new Vector2(rv.X + 56f, -664.8f));
            }

            // ── 特效挂点：本体 FormVfxHolder 用 %FormVfx，缺失时 AddFormVfx 会抛异常。
            //    豆包场景本身没有这个节点，这里补上，比豆包原版更稳。──
            var formVfx = new Control { Name = "FormVfx" };
            root.AddChild(formVfx);
            formVfx.SetOwner(root);
            formVfx.SetUniqueNameInOwner(true);

            // ── ★返回前自检：NCreatureVisuals._Ready:253-258 全靠 % 取节点，
            //    运行时代码造的树里 % 能不能解析必须实测，解析不了绝不能交出去。──
            if (root.GetNodeOrNull<AnimatedSprite2D>("%Visuals") == null
                || root.GetNodeOrNull<Control>("%Bounds") == null
                || root.GetNodeOrNull<Marker2D>("%IntentPos") == null
                || root.GetNodeOrNull<Marker2D>("%CenterPos") == null)
            {
                Log.Error("[尊者手绘] 自检失败：%Visuals/%Bounds 无法解析，放弃手绘、继续用本体骨骼。");
                root.QueueFree();
                return null;
            }

            Log.Info("[尊者手绘] " + tag + " 已换用 " + rv.Role + " 手绘序列帧。");
            return root;
        }
        catch (Exception ex)
        {
            Log.Error("[尊者手绘] 构建失败（继续用本体骨骼）: " + ex.Message);
            return null;
        }
    }

    private static void AddMarker(NCreatureVisuals root, string name, Vector2 pos)
    {
        var m = new Marker2D { Name = name, Position = pos };
        root.AddChild(m);
        m.SetOwner(root);
        m.SetUniqueNameInOwner(true);
    }
}

/// <summary>
/// 补丁 A：本体在 MonsterModel.CreateVisuals() 里 Instantiate&lt;NCreatureVisuals&gt;，
/// 我们命中时把它造的东西换成手绘版本。基类方法、子类未覆写 ⇒ 十个尊者都会经过这里。
/// 失败/未命中时 __result 原样保留（= 借用的本体骨骼），行为与改动前完全一致。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), "CreateVisuals")]
internal static class GuZunzheHandDrawnVisualsPatch
{
    [HarmonyPostfix]
    private static void After(MonsterModel __instance, ref NCreatureVisuals __result)
    {
        try
        {
            if (__instance == null) return;

            // ★第 114 轮加：第 113 轮那局根本没打到尊者（只打了 SLUDGE_SPINNER_WEAK / SEAPUNK_NORMAL），
            // 所以 0 条日志属正常，无法判定接线对错。这里对**所有蛊界系怪物**无条件记一行真实类名，
            // 用来一次分清三种情况：①压根没进这个补丁 ②进了但类名和映射表键对不上 ③命中并替换成功。
            string probe = __instance.GetType().Name;
            if (probe.StartsWith("Gu", StringComparison.Ordinal))
            {
                Log.Info($"[尊者手绘][探测] CreateVisuals 收到怪物类={probe} " +
                         $"已配手绘={GuZunzheHandDrawn.HasRole(__instance.GetType())} " +
                         $"原视觉={__result?.GetType().Name ?? "null"}");
            }

            if (!GuZunzheHandDrawn.HasRole(__instance.GetType())) return;

            NCreatureVisuals? built = GuZunzheHandDrawn.Build(__instance.GetType());
            if (built != null) __result = built;
        }
        catch (Exception ex)
        {
            Log.Error("[尊者手绘] 视觉补丁异常（保留骨骼）: " + ex.Message);
        }
    }
}

/// <summary>
/// 补丁 B：本体只会喊 SetAnimationTrigger(名字)，真正播放在 _spineAnimator 里；
/// 手绘怪没有它（NCreature.cs:569 的 if 把生成整段跳过），所以在这里补播。
/// 第一行就放行所有骨骼怪，其余内部全 try/catch，任何失败都不影响战斗。
/// </summary>
[HarmonyPatch(typeof(NCreature), "SetAnimationTrigger")]
internal static class GuZunzheHandDrawnAnimPatch
{
    /// <summary>★R785：技能特效自己的交替位（攻击第一次播 attack1、第二次播 attack2）。</summary>
    private static int _fxFlip;

    [HarmonyPostfix]
    private static void After(NCreature __instance, string trigger)
    {
        try
        {
            if (__instance == null) return;
            if (__instance.HasSpineAnimation) return;           // 骨骼怪由本体自己播，绝不插手

            var visuals = __instance.Visuals;
            if (visuals == null) return;

            var sprite = visuals.GetNodeOrNull<AnimatedSprite2D>("%Visuals");
            if (sprite == null) return;                          // 不是手绘节点，放过

            string? clip = GuZunzheHandDrawn.ClipFor(visuals, trigger);
            if (clip == null) return;

            // ★R756：动作槽参数（每动作独立的 缩放 / X偏移 / Y偏移 / 速度），json 里 "clips" 段。
            //   几何三项只在显式配置时才动——套了 SkinSwitcher 皮肤时几何以皮肤的 FitOverlay 为准，
            //   我们不去覆盖它；速度（SpeedScale）与皮肤无关，永远按配置生效。
            GuClipTweak? tw = null;
            if (visuals.HasMeta(GuZunzheHandDrawn.MetaRole))
            {
                string twRole = visuals.GetMeta(GuZunzheHandDrawn.MetaRole).AsString();
                tw = GuZunzheVisualOverride.TryGetClip(twRole, GuSkinBridge.GetSelected(twRole), clip);
            }

            if (sprite.Animation == clip && sprite.IsPlaying() && sprite.Frame == 0 && tw == null) return;
            sprite.Stop();
            sprite.Play(clip);

            try
            {
                bool hasGeom = tw != null && (tw.X.HasValue || tw.Y.HasValue || tw.Scale.HasValue);
                bool touched = sprite.HasMeta(GuZunzheHandDrawn.TwActiveMeta)
                               && sprite.GetMeta(GuZunzheHandDrawn.TwActiveMeta).AsBool();

                if (hasGeom)
                {
                    float bs = sprite.HasMeta(GuZunzheHandDrawn.BaseScaleMeta)
                        ? (float)sprite.GetMeta(GuZunzheHandDrawn.BaseScaleMeta).AsDouble()
                        : sprite.Scale.X;
                    Vector2 bo = sprite.HasMeta(GuZunzheHandDrawn.BaseOffMeta)
                        ? sprite.GetMeta(GuZunzheHandDrawn.BaseOffMeta).AsVector2()
                        : sprite.Offset;

                    float sc = bs * (tw!.Scale ?? 1f);
                    if (Math.Abs(sc) < 1e-6f) sc = bs;
                    sprite.Scale = new Vector2(sc, sc);
                    // Offset 是「缩放前单位」，世界位移要除以最终缩放
                    sprite.Offset = new Vector2(bo.X + (tw.X ?? 0f) / sc,
                                                bo.Y + (tw.Y ?? 0f) / sc);
                    sprite.SetMeta(GuZunzheHandDrawn.TwActiveMeta, true);
                }
                else if (touched)
                {
                    // 上一个动作改过几何、这个动作没配 → 精确复位到构造值
                    if (sprite.HasMeta(GuZunzheHandDrawn.BaseScaleMeta))
                    {
                        float bs = (float)sprite.GetMeta(GuZunzheHandDrawn.BaseScaleMeta).AsDouble();
                        sprite.Scale = new Vector2(bs, bs);
                    }
                    if (sprite.HasMeta(GuZunzheHandDrawn.BaseOffMeta))
                        sprite.Offset = sprite.GetMeta(GuZunzheHandDrawn.BaseOffMeta).AsVector2();
                    sprite.SetMeta(GuZunzheHandDrawn.TwActiveMeta, false);
                }

                sprite.SpeedScale = tw?.Speed ?? 1f;
            }
            catch (Exception ex)
            {
                Log.Warn("[尊者视觉] 动作槽参数应用失败（忽略）: " + ex.Message);
            }

            // ★R651：各角色帧资源只有 idle / attack1 / attack2 三套，hurt / death 没有独立帧。
            //   不生成新美术，改用「零资源演出」把四个动作拉开视觉差别：
            //   受击 = 提亮闪两下；死亡 = 侧倒 + 淡出；复活 = 复位。
            switch (trigger)
            {
                case "Hit":    FlashHit(sprite);  break;
                case "Dead":   DyingFade(sprite); break;
                case "Revive": ResetLook(sprite); break;
                case "Cast":   CastGlow(sprite);  break;
            }

            // ★R649 技能特效槽：<DLL 旁>\ZunzheFrames\<role>\fx\<clip>\*.png
            //   没有配置就自动跳过；有就挂一个临时 AnimatedSprite2D 播一次后自毁。
            // ★R785：fx 的 clip 与角色帧动作必须解耦。角色帧目录只有 idle/attack1/attack2，
            //   ClipFor 又要先过 SpriteFrames.HasAnimation 这一关，所以拿到 clip 去查 fx 目录
            //   永远查不到 cast。这里改成按 trigger 直接定 fx 目录名。
            if (visuals.HasMeta(GuZunzheHandDrawn.MetaRole))
            {
                string fxRole = visuals.GetMeta(GuZunzheHandDrawn.MetaRole).AsString();
                string? fxClip = trigger switch
                {
                    "Attack" => (_fxFlip ^= 1) == 0 ? "attack1" : "attack2",
                    "Cast"   => "cast",
                    _        => null,
                };
                if (fxClip != null) GuZunzheFx.Play(visuals, fxRole, fxClip);
                else if (clip != null) GuZunzheFx.Play(visuals, fxRole, clip);
            }
        }
        catch (Exception ex)
        {
            Log.Error("[尊者手绘] 播放异常（忽略，不影响战斗）: " + ex.Message);
        }
    }

    /// <summary>
    /// 施法：56 个人物/怪物只有 idle/attack1/attack2 三套帧，没有 cast 帧，
    /// 施法时会回退到 attack1，看上去和普通攻击一模一样。
    /// 这里给「没有 cast 帧」的角色补一次金光提亮，把施法和攻击拉开。
    /// 9 位尊者自带 cast 帧，直接跳过不叠。
    /// 只动 modulate，不碰 position / scale / offset，避免和动作槽参数打架。
    /// </summary>
    private static void CastGlow(AnimatedSprite2D sp)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(sp)) return;
            SpriteFrames? sf = sp.SpriteFrames;
            if (sf != null && sf.HasAnimation("cast")) return;
            var gold = new Color(2.05f, 1.78f, 1.18f, 1f);
            var tw = sp.CreateTween();
            sp.Modulate = gold;
            tw.TweenProperty(sp, "modulate", Colors.White, 0.34)
              .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
            tw.TweenCallback(Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(sp)) sp.Modulate = new Color(1.55f, 1.42f, 1.10f, 1f);
            }));
            tw.TweenProperty(sp, "modulate", Colors.White, 0.30)
              .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        }
        catch { }
    }

    /// <summary>受击：modulate 提亮成偏红高光，闪两下（不动资源、不动位置）。</summary>
    private static void FlashHit(AnimatedSprite2D sp)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(sp)) return;
            var hot = new Color(2.6f, 1.35f, 1.35f, 1f);
            var tw = sp.CreateTween();
            sp.Modulate = hot;
            tw.TweenProperty(sp, "modulate", Colors.White, 0.16);
            tw.TweenCallback(Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(sp)) sp.Modulate = hot;
            }));
            tw.TweenProperty(sp, "modulate", Colors.White, 0.22);
        }
        catch { }
    }

    /// <summary>死亡：向一侧倒下 + 淡出，停在地面。</summary>
    private static void DyingFade(AnimatedSprite2D sp)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(sp)) return;
            var tw = sp.CreateTween();
            tw.SetParallel(true);
            tw.TweenProperty(sp, "rotation", sp.Rotation + 1.35f, 1.15)
              .SetDelay(0.12).SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
            tw.TweenProperty(sp, "modulate:a", 0.0f, 1.15).SetDelay(0.12);
            tw.Chain().TweenCallback(Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(sp)) sp.Stop();
            }));
        }
        catch { }
    }

    /// <summary>复活：把受击/死亡留下的 modulate、rotation 复位。</summary>
    private static void ResetLook(AnimatedSprite2D sp)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(sp)) return;
            sp.Modulate = Colors.White;
            sp.Rotation = 0f;
        }
        catch { }
    }
}

/// <summary>
/// 补丁 C（第 114 轮）：**可游玩角色**侧换手绘模型。
///
/// 真因链（全部实测，不是推测）：
/// 1) 尊者游玩角色（CHARACTER.DAOTIAN_MO_ZUN_CHARACTER 等）由豆包那份 ExampleMod.dll 注册；
/// 2) 该 dll 内 GuZhenRen.Patches.CharacterVisualsFallbackPatch 补了 CharacterModel.get_VisualsPath，
///    规则是「res://scenes/creature_visuals/&lt;角色id&gt;.tscn 不存在 ⇒ 返回 ironclad.tscn」；
/// 3) 实测扫遍游戏本体 pck + 全部 12 个 mod pck：尊者角色的立绘场景**一个都没有**
///    （本体 130 条里无 zun 相关，mod 侧只有 wujimozun.tscn / wujimozun_pet.tscn），
///    ⇒ 该条件恒成立 ⇒ 所有尊者角色显示铁甲战士。
/// 4) 本体 CharacterModel.cs:269 CreateVisuals() 直接用 VisualsPath 实例化，
///    与怪物侧 MonsterModel.CreateVisuals 是**两个不同方法**，所以我方原怪物侧补丁对角色完全无效。
///
/// 为什么用 VeryLate postfix 而不是抢先 prefix：
///   豆包那个补丁自己带 HarmonyPriority(800) 且会写 __result；同方法上多个 prefix 时，
///   Harmony 不会因为我的 prefix 返回 false 就停止调用它的 prefix，__result 会被它覆盖回 ironclad。
///   放在 postfix 且优先级最低 ⇒ 一定在所有 prefix（含豆包）之后执行，最后一步覆盖，最稳。
///
/// 未列上映射的角色（原初/狂蛮/ yuanlian/letu/道天 等）没有对应帧资源，保持铁甲战士不变。
/// </summary>
[HarmonyPatch(typeof(CharacterModel), "CreateVisuals")]
internal static class GuZunzheHandDrawnCharacterPatch
{
    [HarmonyPostfix]
    // 不需要抢优先级：豆包那条补丁挂的是 CharacterModel.get_VisualsPath（改**路径**），
    // 与本补丁（挂 CreateVisuals）不是同一方法，不存在先后之争；
    // 它把路径改成 ironclad → 本体实例化出铁甲战士 → 本 postfix 再把返回值整个换掉。
    private static void After(CharacterModel __instance, ref NCreatureVisuals __result)
    {
        try
        {
            if (__instance == null) return;
            string? id = ((AbstractModel)__instance).Id.Entry;
            if (!GuZunzheHandDrawn.HasRoleById(id)) return;

            NCreatureVisuals? built = GuZunzheHandDrawn.BuildById(id);
            if (built != null) __result = built;
        }
        catch (Exception ex)
        {
            Log.Error("[尊者手绘] 角色视觉补丁异常（保留原模型）: " + ex.Message);
        }
    }
}
