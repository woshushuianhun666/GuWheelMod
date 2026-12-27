// ─────────────────────────────────────────────────────────────────────────────
//  尊者美术兜底：**先认真美术，再谈占位**（第145轮，2026-12-14 深夜续修）
//
//  ── 这一轮改了世界观 ──
//    R144 的做法是「路径认得出就一律造占位图」。实机日志证明它救活了 TopBar（不再卡死），
//    但也把**本来就有真美术的幽魂**盖成了紫色占位块 —— 因为资产名和角色 Id 对不上：
//      角色 Id.Entry   = youhun_mo_zun_character   ⇒ 期望 .../character_icons/youhun_mo_zun_character_icon
//      YouHunMoZun.pck = you_hun_mo_zun_*          ⇒ 实际 .../character_icons/you_hun_mo_zun_icon
//    把全部 pck 索引按「去掉下划线的字母串」对齐后可以确认（04_工具\pcktool\find_zunzhe_slugs.py）：
//      youhun_mo_zun_character → you_hun_mo_zun   （YouHunMoZun.pck，整套：icon/立绘/能量珠/转场/拖尾）
//      wuji_mo_zun_character   → wujimozun        （ExampleMod.pck，同上整套）
//      其余九位                → 任何 pck 里都没有（qidao.pck 只带数据与文案）
//    所以本轮第一优先动作变成**路径翻译**：翻译成功就走本体加载器读真资源，一个字都不改；
//    翻译失败的九位才落回占位图 / 本体通用资源。R144 的占位逻辑全部保留在后面兜底。
//
//  ── 三级兜底（依次尝试）──
//    ① 真美术：把路径里的 <entry> 换成真实 slug（you_hun_mo_zun / wujimozun），
//       `ResourceLoader.Exists` 探到就改 `ref path` 放行本体加载器。
//    ② 本体通用资源：立绘 → creature_visuals/ironclad.tscn，能量珠 → ironclad_energy_counter.tscn，
//       拖尾 → card_trail_ironclad.tscn，转场材质 → ironclad_transition_mat.tres。
//       （只为「不炸」，美术是别人的，日志里会写清楚。）
//    ③ 占位图：角色小图场景现场造；顶栏头像 / 地图标记 / 战绩头像 / 能量图标读 `ZunzheIcons\` 的 PNG。
//
//  ── 拦哪几个方法（全部 declarative，不走 TargetMethod 反射查找）──
//    AssetCache.GetScene(string)              ← 角色小图、立绘、能量珠、拖尾、卡面拖尾
//    AssetCache.GetTexture2D(string)          ← 顶栏头像、地图标记（Texture2D 版）
//    AssetCache.GetCompressedTexture2D(string)← MapMarker（CompressedTexture2D 版，占位用 Portable 子类）
//    AssetCache.GetMaterial(string)           ← 选人转场材质
//    AssetCache.LoadAsset(string)             ← 总漏斗（含 GetAsset<T> 内联路径），只做路径翻译
//    ⚠ R144 的 `GuPlaceholderAssetPatch`（拦 private GetAsset(string)）实机装不上：
//      `AccessTools.Method(typeof(AssetCache),"GetAsset",new[]{typeof(string)})` 撞上
//      `GetAsset(string)` 私有 + `GetAsset<TS>(string)` 泛型两个同名同参 ⇒ TargetMethod 抛异常，
//      整个补丁类被跳过（log 623 行）。本轮拆成上面几个**无歧义**的公有方法，全部声明式挂载。
// ─────────────────────────────────────────────────────────────────────────────
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;

namespace GuWheelMod;

/// <summary>
/// 尊者美术：路径翻译优先，占位图兜底。拦 AssetCache 的取资源方法。
/// </summary>
internal static class GuZunzhePlaceholderArt
{
    private const string IconSceneDir = "res://scenes/ui/character_icons/";
    private const string TopPanelIconPrefix = "res://images/ui/top_panel/character_icon_";
    private const string MapMarkerPrefix = "res://images/packed/map/icons/map_marker_";
    private const string RunHistoryPrefix = "res://images/ui/run_history/";
    private const string QidaoEnergyIcon = "res://images/packed/energy_icons/energy_qidao.png";

    /// <summary>十一位尊者的角色模型 Id.Entry（取自 godot.log 里 character_icon_*.png 的实际文件名）。</summary>
    private static readonly HashSet<string> Entries = new(StringComparer.OrdinalIgnoreCase)
    {
        "yuan_shi_xian_zun_character",
        "xingxiu_xian_zun_character",
        "wuji_mo_zun_character",
        "kuangman_mo_zun_character",
        "honglian_mo_zun_character",
        "yuanlian_xian_zun_character",
        "daotian_mo_zun_character",
        "juyang_xian_zun_character",
        "youhun_mo_zun_character",
        "letu_xian_zun_character",
        "daai_xian_zun_character",
    };

    /// <summary>
    /// entry → 真实资源 slug（第三方 mod 里现成的整套美术，命名比 Id.Entry 少个 `_character`、
    /// 下划线位置也不同）。这张表是用 `find_zunzhe_slugs.py` 扫全部 pck 得出来的，不是猜的。
    /// 表里没有的 entry ⇒ 该角色在任何包里都没有角色美术，只能走本体兜底 / 占位图。
    /// </summary>
    private static readonly Dictionary<string, string> RealSlug = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youhun_mo_zun_character"] = "you_hun_mo_zun",   // YouHunMoZun.pck
        ["wuji_mo_zun_character"] = "wujimozun",          // ExampleMod.pck
    };

    /// <summary>战绩头像路径段 → 角色 entry。</summary>
    private static readonly Dictionary<string, string> BossToEntry = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gu_yuan_shi_zun_boss"] = "yuan_shi_xian_zun_character",
        ["gu_xing_xiu_zun_boss"] = "xingxiu_xian_zun_character",
        ["gu_wu_ji_zun_boss"] = "wuji_mo_zun_character",
        ["gu_kuang_man_zun_boss"] = "kuangman_mo_zun_character",
        ["gu_hong_lian_zun_boss"] = "honglian_mo_zun_character",
        ["gu_yuan_lian_zun_boss"] = "yuanlian_xian_zun_character",
        ["gu_dao_tian_zun_boss"] = "daotian_mo_zun_character",
        ["gu_ju_yang_zun_boss"] = "juyang_xian_zun_character",
        ["gu_you_hun_zun_boss"] = "youhun_mo_zun_character",
        ["gu_le_tu_zun_boss"] = "letu_xian_zun_character",
        ["gu_da_ai_zun_boss"] = "daai_xian_zun_character",
    };

    private static string? _artDir;
    private static bool _dirResolved;

    private static readonly Dictionary<string, Texture2D?> TextureCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, PackedScene?> SceneCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>路径 → 翻译结果（含「探过、没有」的否定结果，避免每帧刷 ResourceLoader.Exists）。</summary>
    private static readonly Dictionary<string, string?> RedirectCache =
        new(StringComparer.Ordinal);

    private static readonly HashSet<string> RedirectLogged = new(StringComparer.Ordinal);

    // ── 路径识别 ────────────────────────────────────────────────────────────

    /// <summary>res://scenes/ui/character_icons/&lt;entry&gt;_icon(.tscn) → entry，认得才返回。</summary>
    internal static string? EntryFromIconScenePath(string path)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith(IconSceneDir, StringComparison.Ordinal))
        {
            return null;
        }
        var name = path.Substring(IconSceneDir.Length);
        if (name.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
        {
            name = name.Substring(0, name.Length - 5);
        }
        if (!name.EndsWith("_icon", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var entry = name.Substring(0, name.Length - 5);
        return Entries.Contains(entry) ? entry : null;
    }

    /// <summary>把各种缺件图片路径翻成 (entry, 用哪张图)；认不得返回 false。</summary>
    internal static bool TryResolveTexture(string path, out string entry, out string artFile)
    {
        entry = string.Empty;
        artFile = string.Empty;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        // 气道能量珠：本体/所有 mod 都没有这张图（find_zunzhe_slugs.py 已证），只能占位。
        if (path.StartsWith(QidaoEnergyIcon, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("res://images/packed/energy_icons/energy_qidao", StringComparison.OrdinalIgnoreCase))
        {
            entry = "qidao";
            artFile = "energy_qidao.png";
            return true;
        }

        if (path.StartsWith(TopPanelIconPrefix, StringComparison.Ordinal))
        {
            var name = stripExt(path.Substring(TopPanelIconPrefix.Length));
            var outline = name.EndsWith("_outline", StringComparison.OrdinalIgnoreCase);
            if (outline)
            {
                name = name.Substring(0, name.Length - 8);
            }
            if (!Entries.Contains(name))
            {
                return false;
            }
            entry = name;
            artFile = (outline ? "outline_" : "icon_") + name + ".png";
            return true;
        }

        if (path.StartsWith(MapMarkerPrefix, StringComparison.Ordinal))
        {
            var name = stripExt(path.Substring(MapMarkerPrefix.Length));
            if (!Entries.Contains(name))
            {
                return false;
            }
            entry = name;
            artFile = "marker_" + name + ".png";
            return true;
        }

        if (path.StartsWith(RunHistoryPrefix, StringComparison.Ordinal))
        {
            var name = stripExt(path.Substring(RunHistoryPrefix.Length));
            if (name.EndsWith("_outline", StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - 8);
            }
            if (!BossToEntry.TryGetValue(name, out var mapped))
            {
                return false;
            }
            entry = mapped;
            artFile = "boss_" + name + ".png";
            return true;
        }

        return false;
    }

    private static string stripExt(string file)
    {
        var dot = file.LastIndexOf('.');
        return dot > 0 ? file.Substring(0, dot) : file;
    }

    // ── 路径翻译（本轮的正文）────────────────────────────────────────────────

    /// <summary>
    /// 把「角色 Id 拼出来的路径」翻译成「包里真实的路径」。
    /// 命中①真美术或②本体通用资源就返回 true 并给出新路径；都不行返回 false（交给占位图）。
    /// 只认 res:// 下含十一尊者 entry 的路径，其余一律不动。
    /// </summary>
    internal static bool TryRedirect(string path, out string redirected)
    {
        redirected = path;
        if (string.IsNullOrEmpty(path) || !path.StartsWith("res://", StringComparison.Ordinal))
        {
            return false;
        }
        // ★第155轮（2026-12-15）：气道把能量图标命名成 energy_qidao.png，但包里没有这张图，
        //   而每次能量变化（打一张牌）都会重新取一次 → 每张牌一条 "Error loading resource"，
        //   表现为「打一张牌卡一下」。这里直接翻译成本体现成的能量球贴图，彻底不再报错。
        if (path.IndexOf("/energy_icons/energy_", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            const string energyFallback = "res://images/ui/combat/energy_counters/silent/silent_orb_layer_1.png";
            if (ExistsInRes(energyFallback))
            {
                redirected = energyFallback;
                NoteRedirect(path, energyFallback, "本体能量图标");
                return true;
            }
        }

        if (RedirectCache.TryGetValue(path, out var cached))
        {
            if (cached == null)
            {
                return false;
            }
            redirected = cached;
            return true;
        }

        string? hit = null;
        foreach (var e in Entries)
        {
            if (path.IndexOf(e, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                hit = e;
                break;
            }
        }
        if (hit == null)
        {
            // ★R1039（E-910）：`scenes/vfx/card_trail_hong_lian_mo_zun.tscn` 这类「尊者名 + 下划线」
            //   路径不匹配 Entries（Entries 里是 honglian_mo_zun_character，路径里是 hong_lian_mo_zun），
            //   以前直接放行 → 本体 AssetCache 加载失败 → NCardTrailVfx.Create 返回 null →
            //   打出任意一张牌就 NullReferenceException 整局崩掉。
            //   这里对**不存在**的 `vfx/card_trail_*` 统一翻译成本体现成的铁甲拖尾，只救缺失、不碰真资源。
            if (path.IndexOf("/vfx/card_trail_", StringComparison.OrdinalIgnoreCase) >= 0
                && !ExistsInRes(path)
                && TryVanillaFallback(path, out var trailFallback)
                && ExistsInRes(trailFallback))
            {
                redirected = trailFallback;
                RedirectCache[path] = trailFallback;
                NoteRedirect(path, trailFallback, "本体通用资源");
                return true;
            }
            // 不是尊者路径：不缓存（路径空间太大），直接放行。
            return false;
        }

        foreach (var slug in SlugsFor(hit))
        {
            var cand = ReplaceIgnoreCase(path, hit, slug);
            if (string.Equals(cand, path, StringComparison.Ordinal))
            {
                continue;
            }
            if (ExistsInRes(cand))
            {
                redirected = cand;
                RedirectCache[path] = cand;
                NoteRedirect(path, cand, "真美术");
                return true;
            }
        }

        if (TryVanillaFallback(path, out var vb) && ExistsInRes(vb))
        {
            redirected = vb;
            RedirectCache[path] = vb;
            NoteRedirect(path, vb, "本体通用资源");
            return true;
        }

        RedirectCache[path] = null;
        return false;
    }

    private static IEnumerable<string> SlugsFor(string entry)
    {
        if (RealSlug.TryGetValue(entry, out var real))
        {
            yield return real;
        }
        var stem = entry.EndsWith("_character", StringComparison.OrdinalIgnoreCase)
            ? entry.Substring(0, entry.Length - 10)
            : entry;
        yield return stem;                        // youhun_mo_zun / wuji_mo_zun
        yield return stem.Replace("_", string.Empty); // youhunmozun / wujimozun
    }

    private static string ReplaceIgnoreCase(string src, string find, string repl)
    {
        var idx = src.IndexOf(find, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return src;
        }
        return src.Substring(0, idx) + repl + src.Substring(idx + find.Length);
    }

    /// <summary>按路径类别给本体现成资源（只为不炸；美术是别人的）。</summary>
    private static bool TryVanillaFallback(string path, out string fallback)
    {
        fallback = string.Empty;
        if (path.IndexOf("/creature_visuals/", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            fallback = "res://scenes/creature_visuals/ironclad.tscn";
            return true;
        }
        if (path.IndexOf("/combat/energy_counters/", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            fallback = "res://scenes/combat/energy_counters/ironclad_energy_counter.tscn";
            return true;
        }
        if (path.IndexOf("/vfx/card_trail_", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            fallback = "res://scenes/vfx/card_trail_ironclad.tscn";
            return true;
        }
        if (path.IndexOf("/materials/transitions/", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            fallback = "res://materials/transitions/ironclad_transition_mat.tres";
            return true;
        }
        // 地图标记吃的是 CompressedTexture2D：`PortableCompressedTexture2D` 在 4.5 只继承 Texture2D，
        // 强转不过去（编译期就报 CS0029），所以这一条只能借本体现成的标记图，不能给运行时贴图。
        if (path.IndexOf("/map/icons/map_marker_", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            fallback = "res://images/packed/map/icons/map_marker_ironclad.png";
            return true;
        }
        return false;
    }

    /// <summary>
    /// res:// 下某个路径到底能不能被加载。导出包里 `.tscn` 会变成 `.scn` + `.tscn.remap`，
    /// `.png` 会变成 `.ctex` + `.png.import`，所以主路径探不到时要把这些后缀都试一遍。
    /// </summary>
    internal static bool ExistsInRes(string path)
    {
        try
        {
            string[] probes;
            if (path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                // R790：补上导出包真实落盘名（`.tscn`→`.scn`、`.tres`→`.res`、`.png`→`.ctex`）。
                // 只探 `path` / `.remap` / `.import` 时，某些经 remap 的路径会被判成「不存在」，
                // 一旦被判错就会把**本来存在**的图换成兜底图（R790 第一版就是这么误伤铁甲立绘的）。
                string stem = path.Substring(0, path.Length - (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? 4 : 5));
                probes = new[]
                {
                    path,
                    path + ".remap",
                    path + ".import",
                    stem + ".scn",
                    stem + ".scn.remap",
                    stem + ".res",
                    stem + ".res.remap",
                    stem + ".ctex",
                    stem + ".ctex.import",
                };
            }
            else
            {
                probes = new[]
                {
                    path,
                    path + ".tscn",
                    path + ".tres",
                    path + ".png",
                    path + ".tscn.remap",
                    path + ".tres.remap",
                    path + ".png.import",
                    path + ".scn",
                    path + ".res",
                    path + ".ctex",
                };
            }
            foreach (var p in probes)
            {
                if (ResourceLoader.Exists(p))
                {
                    return true;
                }
                if (Godot.FileAccess.FileExists(p))
                {
                    return true;
                }
            }
        }
        catch (Exception e)
        {
            GD.Print($"[尊者美术] 探测路径异常 {path}: {e.GetType().Name} {e.Message}");
        }
        return false;
    }

    private static void NoteRedirect(string from, string to, string kind)
    {
        if (RedirectLogged.Add(from))
        {
            GD.Print($"[尊者美术] {kind}: {from} → {to}");
        }
    }

    // ── 预加载流水线兜底（R762）──────────────────────────────────────────────
    //   `AssetCache.GetTexture2D` 那层只兜「按需取图」；开局把全体角色图标/能量图标
    //   预加载时走的是 `AssetLoadingSession`（sts2.dll 里线程加载 + 失败回退同步加载），
    //   完全绕开 AssetCache ⇒ ivan 图不在包里就一路刷
    //   `Failed to load resource synchronously: res://images/packed/energy_icons/energy_*.png`
    //   （实测 energy_guzhenren / energy_mengdao / character_icon_*_fang_yuan_character 各 8 条）。
    //   这里在**会话构造**时就把「包里没有」的路径换成包里现成的兜底图，只动两个前缀，
    //   存在的一律不碰；换不到就原样放行（由本体照旧报错，行为不比现在差）。

    private const string VanillaEnergyIcon = "res://images/ui/combat/energy_counters/silent/silent_orb_layer_1.png";
    private const string VanillaTopPanelIcon = "res://images/ui/top_panel/character_icon_ironclad.png";
    private const string VanillaTopPanelOutline = "res://images/ui/top_panel/character_icon_ironclad_outline.png";
    private const string VanillaCharSelectIcon = "res://images/packed/character_select/char_select_ironclad.png";
    private const string VanillaCharSelectLocked = "res://images/packed/character_select/char_select_ironclad_locked.png";
    private const string VanillaCharSelectBg = "res://scenes/screens/char_select/char_select_bg_ironclad.tscn";

    /// <summary>预加载路径翻译：先认真美术/本体通用资源，再不济换成本体现成的同类图。</summary>
    internal static bool TryRedirectPreload(string path, out string redirected)
    {
        redirected = path;
        if (string.IsNullOrEmpty(path) || !path.StartsWith("res://", StringComparison.Ordinal))
        {
            return false;
        }
        bool energy = path.IndexOf("/energy_icons/energy_", StringComparison.OrdinalIgnoreCase) >= 0;
        bool topIcon = path.IndexOf("/top_panel/character_icon_", StringComparison.OrdinalIgnoreCase) >= 0;
        bool selIcon = path.IndexOf("/packed/character_select/char_select_", StringComparison.OrdinalIgnoreCase) >= 0;
        bool selBg = path.IndexOf("/screens/char_select/char_select_bg_", StringComparison.OrdinalIgnoreCase) >= 0;
        bool special = energy || topIcon || selIcon || selBg;
        bool generic = !special && TryVanillaFallback(path, out _);
        if (!special && !generic)
        {
            return false;
        }
        // 包里真有这张图 ⇒ 一个字节都不改。**这条必须在任何兜底之前**：
        // R790 第一版把「本体同类资源」分支放在这条上面，结果 `creature_visuals/ironclad.tscn`、
        // 红宝石突袭者等**本来就存在**的路径全被换成了铁甲战士立绘（日志 14291–14296 实证）。
        if (ExistsInRes(path))
        {
            return false;
        }
        if (TryRedirect(path, out var np)
            && !string.Equals(np, path, StringComparison.Ordinal)
            && ExistsInRes(np))
        {
            redirected = np;
            return true;
        }
        if (generic)
        {
            // 战斗立绘 / 能量球 / 卡牌拖尾 / 过场材质 / 地图标记：换成本体现成的同类资源。
            if (TryVanillaFallback(path, out var vb) && ExistsInRes(vb))
            {
                redirected = vb;
                NoteRedirect(path, vb, "预加载·本体同类资源");
                return true;
            }
            return false;
        }
        bool outline = topIcon && path.IndexOf("_outline", StringComparison.OrdinalIgnoreCase) >= 0;
        bool locked = selIcon && path.IndexOf("_locked", StringComparison.OrdinalIgnoreCase) >= 0;
        string fallback = energy ? VanillaEnergyIcon
            : selBg ? VanillaCharSelectBg
            : selIcon ? (locked ? VanillaCharSelectLocked : VanillaCharSelectIcon)
            : outline ? VanillaTopPanelOutline
            : VanillaTopPanelIcon;
        if (!ExistsInRes(fallback))
        {
            return false;
        }
        redirected = fallback;
        NoteRedirect(path, fallback, energy ? "预加载·能量图标兜底"
            : selBg ? "预加载·选人背景兜底"
            : selIcon ? "预加载·选人立绘兜底"
            : "预加载·顶栏图标兜底");
        return true;
    }

    /// <summary>整批路径过一遍预加载翻译；没有一条能换就原样返回，绝不新建列表。</summary>
    internal static IEnumerable<string> RedirectPreloadPaths(IEnumerable<string> paths)
    {
        if (paths == null)
        {
            return Array.Empty<string>();
        }
        List<string> list;
        try
        {
            list = paths as List<string> ?? new List<string>(paths);
        }
        catch (Exception e)
        {
            GD.Print($"[尊者美术] 预加载路径枚举报错（原样交回本体）: {e.GetType().Name} {e.Message}");
            return paths;
        }
        List<string>? copy = null;
        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i];
            try
            {
                if (TryRedirectPreload(p, out var np) && !string.Equals(np, p, StringComparison.Ordinal))
                {
                    copy ??= new List<string>(list);
                    copy[i] = np;
                }
            }
            catch (Exception e)
            {
                GD.Print($"[尊者美术] 预加载翻译异常（跳过该路径）: {e.GetType().Name} {e.Message}");
            }
        }
        return copy ?? paths;
    }

    // ── 资源构造 ────────────────────────────────────────────────────────────

    /// <summary>按 entry 造一个顶栏/选人可用的角色小图场景（Control + 撑满的 TextureRect）。</summary>
    internal static PackedScene? BuildIconScene(string entry)
    {
        if (SceneCache.TryGetValue(entry, out var cached))
        {
            return cached;
        }

        PackedScene? scene = null;
        Control? root = null;
        try
        {
            root = new Control { Name = "Icon" };
            root.CustomMinimumSize = new Vector2(96f, 96f);
            root.MouseFilter = Control.MouseFilterEnum.Ignore;

            var tex = GetArt("icon_" + entry + ".png");
            if (tex != null)
            {
                var rect = new TextureRect
                {
                    Name = "Art",
                    Texture = tex,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                root.AddChild(rect);
                rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                rect.Owner = root;
            }
            else
            {
                // 连占位图都读不到时给一块纯色，至少不是空白洞。
                var color = new ColorRect { Name = "Art", Color = new Color(0.16f, 0.09f, 0.24f) };
                root.AddChild(color);
                color.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                color.Owner = root;
            }

            var packed = new PackedScene();
            var err = packed.Pack(root);
            if (err == Error.Ok)
            {
                scene = packed;
            }
            else
            {
                GD.Print($"[尊者占位图] Pack 失败 {entry}: {err}");
                packed.Dispose();
            }
        }
        catch (Exception e)
        {
            GD.Print($"[尊者占位图] 造场景异常 {entry}: {e.GetType().Name} {e.Message}");
            scene = null;
        }
        finally
        {
            root?.Free();
        }

        SceneCache[entry] = scene;
        if (scene != null)
        {
            GD.Print($"[尊者占位图] 角色小图已兜底: {entry}");
        }
        return scene;
    }

    /// <summary>按文件名从 ZunzheIcons 目录取一张纹理（带缓存，读不到返回 null）。</summary>
    internal static Texture2D? GetArt(string artFile)
    {
        if (TextureCache.TryGetValue(artFile, out var cached))
        {
            return cached;
        }

        Texture2D? tex = null;
        try
        {
            var dir = ArtDir();
            var full = string.IsNullOrEmpty(dir) ? string.Empty : Path.Combine(dir!, artFile);
            if (!string.IsNullOrEmpty(full) && File.Exists(full))
            {
                var img = new Image();
                var err = img.LoadPngFromBuffer(File.ReadAllBytes(full));
                if (err == Error.Ok)
                {
                    tex = ImageTexture.CreateFromImage(img);
                }
                else
                {
                    GD.Print($"[尊者占位图] PNG 解析失败 {artFile}: {err}");
                }
                img.Dispose();
            }
        }
        catch (Exception e)
        {
            GD.Print($"[尊者占位图] 读图异常 {artFile}: {e.GetType().Name} {e.Message}");
            tex = null;
        }

        TextureCache[artFile] = tex;
        return tex;
    }

    private static readonly HashSet<string> ServedPaths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>同一条贴图路径只在第一次兜底时打日志，避免整局刷屏。</summary>
    internal static void NoteTextureServed(string path, string entry, string artFile)
    {
        if (ServedPaths.Add(path))
        {
            GD.Print($"[尊者占位图] 贴图已兜底: {entry} ← {artFile}");
        }
    }

    private static string? ArtDir()
    {
        if (_dirResolved)
        {
            return _artDir;
        }
        _dirResolved = true;
        try
        {
            var loc = typeof(GuZunzhePlaceholderArt).Assembly.Location;
            var dir = Path.GetDirectoryName(loc);
            _artDir = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir!, "ZunzheIcons");
            GD.Print($"[尊者占位图] 图库目录: {_artDir ?? "(未知)"} 存在={(!string.IsNullOrEmpty(_artDir) && Directory.Exists(_artDir))}");
        }
        catch (Exception e)
        {
            GD.Print($"[尊者占位图] 定位图库异常: {e.GetType().Name} {e.Message}");
            _artDir = null;
        }
        return _artDir;
    }
}

/// <summary>`AssetCache.GetScene(string)` —— 角色小图 / 战斗立绘 / 能量珠 / 卡牌拖尾。</summary>
[HarmonyPatch(typeof(AssetCache), nameof(AssetCache.GetScene))]
internal static class GuPlaceholderIconScenePatch
{
    private static bool Prefix(ref string path, ref PackedScene __result)
    {
        try
        {
            if (GuZunzhePlaceholderArt.TryRedirect(path, out var np)
                && !string.Equals(np, path, StringComparison.Ordinal))
            {
                path = np;          // 有真美术：改路径，交给本体加载器
                return true;
            }

            var entry = GuZunzhePlaceholderArt.EntryFromIconScenePath(path);
            if (entry == null)
            {
                return true;
            }
            var scene = GuZunzhePlaceholderArt.BuildIconScene(entry);
            if (scene == null)
            {
                return true;
            }
            __result = scene!;
            return false;
        }
        catch (Exception e)
        {
            GD.Print($"[尊者美术] GetScene 拦截异常（放行本体）: {e.GetType().Name} {e.Message}");
            return true;
        }
    }
}

/// <summary>`AssetCache.GetTexture2D(string)` —— 顶栏头像、部分地图标记。</summary>
[HarmonyPatch(typeof(AssetCache), nameof(AssetCache.GetTexture2D))]
internal static class GuPlaceholderTexturePatch
{
    private static bool Prefix(ref string path, ref Texture2D __result)
    {
        try
        {
            if (GuZunzhePlaceholderArt.TryRedirect(path, out var np)
                && !string.Equals(np, path, StringComparison.Ordinal))
            {
                path = np;
                return true;
            }
            if (!GuZunzhePlaceholderArt.TryResolveTexture(path, out var entry, out var artFile))
            {
                return true;
            }
            var tex = GuZunzhePlaceholderArt.GetArt(artFile);
            if (tex == null)
            {
                return true;
            }
            __result = tex!;
            GuZunzhePlaceholderArt.NoteTextureServed(path, entry, artFile);
            return false;
        }
        catch (Exception e)
        {
            GD.Print($"[尊者美术] GetTexture2D 拦截异常（放行本体）: {e.GetType().Name} {e.Message}");
            return true;
        }
    }
}

/// <summary>
/// `AssetCache.GetCompressedTexture2D(string)` —— CharacterModel.MapMarker 这条路，**只做路径翻译**。
/// 不在这里塞占位图：调用方是 `(CompressedTexture2D)GetAsset(path)` 硬转，
/// 而运行时现造的 `ImageTexture` / `PortableCompressedTexture2D` 在 4.5 都转不过去（直接 InvalidCastException）。
/// 翻译不到真美术时由 TryRedirect 的「本体通用标记图」兜到 map_marker_ironclad.png。
/// </summary>
[HarmonyPatch(typeof(AssetCache), nameof(AssetCache.GetCompressedTexture2D))]
internal static class GuPlaceholderCompressedPatch
{
    private static bool Prefix(ref string path)
    {
        try
        {
            if (GuZunzhePlaceholderArt.TryRedirect(path, out var np)
                && !string.Equals(np, path, StringComparison.Ordinal))
            {
                path = np;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[尊者美术] GetCompressedTexture2D 拦截异常（放行本体）: {e.GetType().Name} {e.Message}");
        }
        return true;
    }
}

/// <summary>`AssetCache.GetMaterial(string)` —— 选人转场材质（`*_transition_mat.tres`）。</summary>
[HarmonyPatch(typeof(AssetCache), nameof(AssetCache.GetMaterial))]
internal static class GuPlaceholderMaterialPatch
{
    private static bool Prefix(ref string path)
    {
        try
        {
            if (GuZunzhePlaceholderArt.TryRedirect(path, out var np)
                && !string.Equals(np, path, StringComparison.Ordinal))
            {
                path = np;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[尊者美术] GetMaterial 拦截异常（放行本体）: {e.GetType().Name} {e.Message}");
        }
        return true;
    }
}

/// <summary>
/// `AssetCache.LoadAsset(string)`（private 总漏斗）—— 只做路径翻译，不造资源。
/// 这样 `GetAsset&lt;T&gt;` 泛型壳（可能被 JIT 内联到看不见 GetScene 的地方）、
/// 以及任何我们没单独拦的取资源入口，都能拿到真实路径。
/// ⚠ 这里**不能**返回占位资源：调用方会 `(CompressedTexture2D)` 之类强转，强转错类型比缺件更糟。
/// </summary>
[HarmonyPatch]
internal static class GuPlaceholderLoadRedirectPatch
{
    private static MethodBase? TargetMethod()
    {
        try
        {
            // LoadAsset(string) 在 AssetCache 里只有一个同名重载（GetAsset 才有泛型孪生），无歧义。
            var m = AccessTools.Method(typeof(AssetCache), "LoadAsset", new[] { typeof(string) });
            if (m == null)
            {
                GD.Print("[尊者美术] 未找到 AssetCache.LoadAsset(string)，总漏斗翻译未生效（不影响前四个入口）");
            }
            return m;
        }
        catch (Exception e)
        {
            GD.Print($"[尊者美术] 定位 LoadAsset 失败（已跳过，不影响前四个入口）: {e.GetType().Name} {e.Message}");
            return null;
        }
    }

    private static bool Prefix(ref string path)
    {
        try
        {
            if (GuZunzhePlaceholderArt.TryRedirect(path, out var np)
                && !string.Equals(np, path, StringComparison.Ordinal))
            {
                path = np;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[尊者美术] LoadAsset 拦截异常（放行本体）: {e.GetType().Name} {e.Message}");
        }
        return true;
    }
}

/// <summary>
/// `AssetLoadingSession` 构造 —— 开局预加载（线程加载）这条路的补丁。
/// 它绕开 `AssetCache` 直接 `ResourceLoader.LoadThreadedRequest`，所以上面五个入口都兜不到：
/// 包里没有 `energy_*.png` / `top_panel/character_icon_*.png` 时，每张图各刷一条
/// `Failed to load resource synchronously`，玩家侧表现为能量球/顶栏头像空白。
/// 这里只在**构造**那一刻整批换路径（缺图才换，换不到放行），进程里只跑几次，不在每帧。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Assets.AssetLoadingSession))]
[HarmonyPatch(MethodType.Constructor)]
[HarmonyPatch(new[]
{
    typeof(string),
    typeof(IEnumerable<string>),
    typeof(System.Collections.Concurrent.ConcurrentDictionary<string, Resource>),
    typeof(AssetCache),
})]
internal static class GuPlaceholderPreloadPatch
{
    private static void Prefix(ref IEnumerable<string> paths)
    {
        try
        {
            paths = GuZunzhePlaceholderArt.RedirectPreloadPaths(paths);
        }
        catch (Exception e)
        {
            GD.Print($"[尊者美术] 预加载兜底异常（原样交回本体）: {e.GetType().Name} {e.Message}");
        }
    }
}