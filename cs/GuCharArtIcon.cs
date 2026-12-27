// R758（2026-12-23）角色美术 8 槽位 · 挂点：顶部头像（topicon）+ 地图标记（mapmarker）。
//
// ── 挂点从哪来的（反编译本体 CharacterModel.cs，不是猜）──
//   L120  private string IconTexturePath        => ui/top_panel/character_icon_<id>.png
//   L122  public  Texture2D IconTexture         => Cache.GetTexture2D(IconTexturePath)          ★顶部头像
//   L184  protected virtual string MapMarkerPath => packed/map/icons/map_marker_<id>.png
//   L186  public  CompressedTexture2D MapMarker  => Cache.GetCompressedTexture2D(MapMarkerPath)  ★地图标记
//
//   两个都是"属性 getter 直接返回一张贴图"，Harmony 在 get_ 方法上挂 Postfix 就能换，
//   不用碰任何节点结构，也不用造场景。剩下那些是**场景路径**（能量球 / 商店立绘 / 篝火立绘），
//   换它们得另做 tscn 包，属独立工程，本文件不碰。
//
// ── 角色键：Id.Entry 是长名，必须归一（★R758 二审纠正，此前这段注释是错的）──
//   本体 `CharacterModel.Id.Entry` 返回的是 `wuji_mo_zun_character` / `yuan_shi_xian_zun_character`
//   这种长名，**不是** `wuji` 这种 slug。而 char_art.json 的键、SkinSwitcher 的 target、
//   ZunzheFrames 的目录名三边都是 slug。
//   所以这里拿到 Id.Entry 后一律交给 `GuCharArt.TryGet`，由它内部 `NormalizeRoleKey()` 归一：
//   小写 → 去 `_xian_zun_character`/`_mo_zun_character`/`_character` 后缀 → 去下划线。
//   （原注释写"四边同一口径不需要映射表"是错的，实测会导致 10 张图一个都不生效。）
//
// ── 安全边界（三条，都是必须的）──
//   1. 没配 → 一行都不改，直接返回本体原值。
//   2. 配了但图 load 不到 → 打一次日志 + 返回本体原值（**绝不能返回 null**，否则 HUD 头像 / 地图图标会变成空白块）。
//   3. 补丁自己抛异常 → catch 掉，保留本体原值。换皮失败最多是不换，绝不能把游戏搞崩。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuCharArtIcon
{
    private const string LogTag = "[角色美术·贴图] ";

    // ★R758：磁盘头像前缀。icon:wuji.png → <exe目录>\mods\GuWheelMod\char_icons\wuji.png
    private const string IconScheme = "icon:";

    // ★R758：任意绝对路径前缀。file:E:\...\idle_01.png
    //   没有这一支时，json 里配 file: 的槽会静默加载失败（ResolveSlot 只认 icon: 和 res://）。
    private const string FileScheme = "file:";

    // 已加载的纹理缓存：同一张图反复 patch 调用只 load 一次
    private static readonly Dictionary<string, Texture2D?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Warned = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>顶部头像槽（保留旧名，调用方不必改）。</summary>
    internal static Texture2D? Resolve(string? role)
        => ResolveSlot(role, GuCharArt.SlotTopIcon, GuModSettings.CharArtTopIconKey);

    /// <summary>
    /// ★R834：诊断「这个槽为什么没换」，只给日志用，不参与任何决策。
    /// 起因：实机日志只有一句「未换（开关关 / json 无该槽 / 文件缺失）」，三种原因揉在一起，
    /// 排查时只能靠猜。这里把三条分别判出来，并在「无该槽」时把试过的候选键一起打出来。
    /// </summary>
    internal static string WhyMissing(string? role, string slot, string switchKey)
    {
        try
        {
            if (string.IsNullOrEmpty(role)) return "角色名为空";
            if (!GuModSettings.GetBool(switchKey, true)) return "开关 " + switchKey + " 已关";
            string? path = GuCharArt.TryGet(role, GuCharArt.SkinOf(role), slot);
            if (string.IsNullOrEmpty(path))
                return "json 无该槽（候选键 " + string.Join("/", GuCharArt.CandidateKeys(role)) + "）";
            string p = GuCharArt.Normalize(path);
            if (p.StartsWith(IconScheme, StringComparison.Ordinal))
            {
                string nm = p.Substring(IconScheme.Length);
                string dir = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "mods", "GuWheelMod", "char_icons");
                string fp = Path.IsPathRooted(nm) ? nm : Path.Combine(dir, nm);
                return File.Exists(fp) ? "有图且存在（不应走到这）" : "文件缺失：" + fp;
            }
            if (p.StartsWith(FileScheme, StringComparison.Ordinal))
            {
                string fp = p.Substring(FileScheme.Length);
                return File.Exists(fp) ? "有图且存在（不应走到这）" : "文件缺失：" + fp;
            }
            return "有图（" + p + "）但加载失败或被开关拦下";
        }
        catch (Exception e)
        {
            return "诊断异常：" + e.GetType().Name + " " + e.Message;
        }
    }

    /// <summary>
    /// 通用：取某角色某槽位的贴图。开关关着 / 没配 / load 失败都返回 null（= 沿用本体）。
    /// </summary>
    internal static Texture2D? ResolveSlot(string? role, string slot, string switchKey)
    {
        try
        {
            if (string.IsNullOrEmpty(role) || string.IsNullOrEmpty(slot)) return null;
            if (!GuModSettings.GetBool(switchKey, true)) return null;

            string? path = GuCharArt.TryGet(role, GuCharArt.SkinOf(role), slot);
            if (string.IsNullOrEmpty(path)) return null;
            path = GuCharArt.Normalize(path);

            if (Cache.TryGetValue(path, out Texture2D? cached)) return cached;

            Texture2D? tex = null;
            try
            {
                // ★R758：icon: 前缀 = 磁盘头像（mods\GuWheelMod\char_icons\*.png）。
                //   顶部头像位是 256×256 方图，直接从立绘裁头生成，不可能预先打进 pck。
                if (path.StartsWith(IconScheme, StringComparison.Ordinal))
                {
                    string nm = path.Substring(IconScheme.Length);
                    string dir = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "mods", "GuWheelMod", "char_icons");
                    string fp = Path.IsPathRooted(nm) ? nm : Path.Combine(dir, nm);
                    if (File.Exists(fp))
                    {
                        var img = Image.LoadFromFile(fp);
                        if (img != null) tex = ImageTexture.CreateFromImage(img);
                    }
                    else if (Warned.Add(path))
                        GD.PrintErr(LogTag + "磁盘头像不存在：" + fp);
                }
                // ★R758：file: 前缀 = 任意绝对路径（ZunzheFrames 的 512×768 idle 帧等）。
                //   没这一支的话，json 里配 file: 的 selectportrait 会静默加载不到。
                else if (path.StartsWith(FileScheme, StringComparison.Ordinal))
                {
                    string fp = path.Substring(FileScheme.Length);
                    if (File.Exists(fp))
                    {
                        var img = Image.LoadFromFile(fp);
                        if (img != null) tex = ImageTexture.CreateFromImage(img);
                    }
                    else if (Warned.Add(path))
                        GD.PrintErr(LogTag + "文件不存在：" + fp);
                }
                else if (ResourceLoader.Exists(path))
                {
                    tex = GD.Load<Texture2D>(path);
                }
            }
            catch (Exception e)
            {
                if (Warned.Add(path)) GD.PrintErr(LogTag + "load 抛异常 " + path + "：" + e.Message);
            }

            if (tex == null && Warned.Add(path))
                GD.PrintErr(LogTag + "找不到图，沿用本体原图：" + path
                            + "（实际位置 " + Godot.ProjectSettings.GlobalizePath(path) + "）");

            Cache[path] = tex;
            return tex;
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "解析失败：" + e.Message);
            return null;
        }
    }

    /// <summary>自检用：某个角色是否配了某槽。</summary>
    internal static bool Has(string? role, string slot)
        => !string.IsNullOrEmpty(role) && !string.IsNullOrEmpty(GuCharArt.TryGet(role, GuCharArt.SkinOf(role), slot));

    /// <summary>
    /// 某个提示串是否第一次出现（true = 第一次，可以打日志）。
    /// 用于 getter 补丁里那种「每次被调用都会走到」的位置，避免逐帧刷屏。
    /// </summary>
    internal static bool WarnOnce(string key) => Warned.Add(key);

    /// <summary>丢掉缓存（改完 json 热重载用）。</summary>
    internal static void Invalidate() { Cache.Clear(); Warned.Clear(); }
}

/// <summary>
/// 顶部栏头像：本体 `<c>public Texture2D IconTexture => Cache.GetTexture2D(…)</c>` 是无参 getter，
/// Harmony 里方法名 <c>get_IconTexture</c>，Postfix 直接改返回值。
/// </summary>
[HarmonyPatch(typeof(CharacterModel), "get_IconTexture")]
internal static class GuCharArtIconPatch
{
    private const string LogTag = "[角色美术·头像] ";

    private static void Postfix(CharacterModel __instance, ref Texture2D __result)
    {
        try
        {
            if (__instance == null) return;
            string role;
            try { role = __instance.Id.Entry ?? ""; } catch { return; }
            Texture2D? mine = GuCharArtIcon.Resolve(role);
            if (mine != null) __result = mine;
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "补丁异常（已忽略，保留原图）：" + e.Message);
        }
    }
}

/// <summary>
/// 描边图标：本体 `public Texture2D IconOutlineTexture => Cache.GetTexture2D(…)`，
/// 返回类型是 <see cref="Texture2D"/>（不是 CompressedTexture2D），所以 ImageTexture 塞得进去。
/// 消费点：图鉴 <c>NBestiary</c>、远古对话 <c>NAncientDialogueLine</c>、多人投票 <c>NMultiplayerVoteContainer</c>。
/// ★R786 起改用独立开关 <c>ca_outline</c>（此前借用 ca_topicon，导致关掉顶部头像会连带停掉描边）。
/// </summary>
[HarmonyPatch(typeof(CharacterModel), "get_IconOutlineTexture")]
internal static class GuCharArtOutlinePatch
{
    private const string LogTag = "[角色美术·描边图标] ";

    private static void Postfix(CharacterModel __instance, ref Texture2D __result)
    {
        try
        {
            if (__instance == null) return;
            string role;
            try { role = __instance.Id.Entry ?? ""; } catch { return; }
            Texture2D? mine = GuCharArtIcon.ResolveSlot(role, GuCharArt.SlotOutline, GuModSettings.CharArtOutlineKey);
            if (mine != null)
            {
                __result = mine;
                if (GuCharArtIcon.WarnOnce("outline:" + role))
                    GD.Print(LogTag + role + " 已换描边图");
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "补丁异常（已忽略，保留原图）：" + e.Message);
        }
    }
}

/// <summary>
/// 地图标记：本体 `public CompressedTexture2D MapMarker => Cache.GetCompressedTexture2D(…)`。
/// 只有确实拿到 <see cref="CompressedTexture2D"/> 才替换 —— 类型不符宁可不动，
/// 因为调用方按 CompressedTexture2D 使用，塞别的子类型可能在别处崩。
/// </summary>
[HarmonyPatch(typeof(CharacterModel), "get_MapMarker")]
internal static class GuCharArtMapMarkerPatch
{
    private const string LogTag = "[角色美术·地图标记] ";

    private static void Postfix(CharacterModel __instance, ref CompressedTexture2D __result)
    {
        try
        {
            if (__instance == null) return;
            string role;
            try { role = __instance.Id.Entry ?? ""; } catch { return; }
            Texture2D? mine = GuCharArtIcon.ResolveSlot(role, GuCharArt.SlotMapMarker, GuModSettings.CharArtMapMarkerKey);
            if (mine is CompressedTexture2D ctex) { __result = ctex; return; }
            if (mine == null) return;
            // ★R758：属性侧永远接不住 ImageTexture（返回类型是 CompressedTexture2D，不是它的子类）。
            //   mapmarker 的实际接管在消费端 GuCharArtMapMarkerNodePatch（NMapMarker.Initialize）。
            //   这里只提示一次，避免 get_MapMarker 每帧被调用把日志刷爆。
            if (GuCharArtIcon.WarnOnce("mm-prop:" + role))
                GD.Print(LogTag + role + " 的图不是 CompressedTexture2D（" + mine.GetType().Name
                         + "），属性侧放行；改由 NMapMarker.Initialize 接管");
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "补丁异常（已忽略，保留原图）：" + e.Message);
        }
    }
}

/// <summary>
/// 选人界面立绘：本体 `public CompressedTexture2D CharacterSelectIcon => ResourceLoader.Load&lt;CompressedTexture2D&gt;(packed/character_select/char_select_&lt;id&gt;.png)`。
/// 这是选人按钮/选人页上那个角色大图。配了 selectportrait 就换成我们的图。
/// 注意：SkinSwitcher 的 `selectportrait` 皮肤也在同一位置生效 —— 两边都开时**我们优先**
/// （因为这是我们自己设置页里显式打开的开关），要交还给 SkinSwitcher 把 ca_selectportrait 关掉即可。
/// </summary>
[HarmonyPatch(typeof(CharacterModel), "get_CharacterSelectIcon")]
internal static class GuCharArtSelectPortraitPatch
{
    private const string LogTag = "[角色美术·选人立绘] ";

    private static void Postfix(CharacterModel __instance, ref CompressedTexture2D __result)
    {
        try
        {
            if (__instance == null) return;
            string role;
            try { role = __instance.Id.Entry ?? ""; } catch { return; }
            Texture2D? mine = GuCharArtIcon.ResolveSlot(role, GuCharArt.SlotSelectPortrait, GuModSettings.CharArtSelectPortraitKey);
            if (mine is CompressedTexture2D ctex) __result = ctex;
            // ★R787：这里必然拿不到 CompressedTexture2D（icon:/file: 载入的是 ImageTexture），
            //   真正生效的是消费端 GuCharArtSelectIconNode（改 NCharacterSelectButton._icon.Texture）。
            //   原实现每帧每角色刷一行日志，实测 honglian/youhun 各刷 2 次；改为 WarnOnce 只提一次。
            else if (mine != null && GuCharArtIcon.WarnOnce("selportrait-notctex:" + role))
                GD.Print(LogTag + role + " 的图不是 CompressedTexture2D（" + mine.GetType().Name + "），属性侧不换；由选人按钮消费端接管");
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "补丁异常（已忽略，保留原图）：" + e.Message);
        }
    }
}
