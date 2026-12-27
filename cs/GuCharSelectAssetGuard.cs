// R1021（2026-12-26）选人界面资源护栏 —— 消除 "The requested file could not be read" 红字
//
// ── 用户报的现象 ──
//   游戏里弹/刷一句：The requested file could not be read, typically due to permission
//   problems that have occurred after a reference to a file was acquired.
//
// ── 实证定位（godot.log 09:24 局，10116 行）──
//   ERROR: Cannot open file 'res://scenes/screens/char_select/char_select_bg_emperor_armor_character.tscn'
//   ERROR: Failed loading resource: res://scenes/screens/char_select/char_select_bg_emperor_armor_character.tscn
//   ERROR: No loader found for resource: res://images/packed/character_select/char_select_emperor_armor_character.png
//   ERROR: No loader found for resource: res://images/packed/character_select/char_select_emperor_armor_character_locked.png
//   ERROR: No loader found for resource: res://images/ui/top_panel/character_icon_emperor_armor_character.png
//   这 18 条 ERROR 里绝大多数都指向同一个角色 emperor_armor_character；那句子正是 Godot
//   FileAccess 打不开文件时报的文案（ERR_FILE_CANT_READ），不是权限问题，是**文件不存在**。
//
// ── 为什么会有这个缺口（不是漏装箱，是约定）──
//   本体 CharacterModel.cs：
//     L162  CharacterSelectBg            => "res://scenes/screens/char_select/char_select_bg_" + Id.Entry + ".tscn"
//     L166  CharacterSelectIconPath      => "images/packed/character_select/char_select_" + Id.Entry + ".png"
//     L170  CharacterSelectLockedIconPath=> "images/packed/character_select/char_select_" + Id.Entry + "_locked.png"
//     L120  IconTexturePath              => "images/ui/top_panel/character_icon_" + Id.Entry + ".png"
//   原版六职业在 SlayTheSpire2.pck 里各有一套（实测只有 defect/fool/ironclad/necrobinder/regent/silent
//   六个 char_select_bg_*.tscn）。我们 48 个自建角色一个都没有，靠 char_art.json 的 selectbg 槽
//   后置替换 —— 但那是 **Postfix**，等于「先让本体去 load 一个不存在的文件、报完错，再把结果换掉」。
//   emperor_armor_character 连 char_art.json 的槽都没配，Postfix 直接 return，于是错就留在了界面上。
//
// ── 做法：把「先报错后兜底」改成「前置拦截、根本不 load」──
//   1. AssetCache.GetScene 前置：路径含 char_select_bg_ 且文件不存在 → 配了图就现搭场景，
//      没配图就给它一个铺满的深色 Control（等价于「这块没有专属背景」，但不报错、不抛 AssetLoadException）。
//   2. CharacterModel.get_CharacterSelectIcon / get_CharacterSelectLockedIcon 前置：
//      路径不存在 → 直接给 null（TextureRect 允许 null，按钮由 GuCharArtSelectIconNode 接管）。
//   3. AssetCache.GetTexture2D 前置：只拦 top_panel/character_icon 一族，缺失给 null。
//   存在的路径一律 return true 走本体原逻辑，原版角色与已配图角色行为零变化。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSelectAssetFallback
{
    internal const string Tag = "[选人资源护栏] ";

    private static readonly HashSet<string> Once = new(StringComparer.OrdinalIgnoreCase);
    private static PackedScene? _emptyBg;
    private static int _takeoverCount;

    internal static int TakeoverCount => _takeoverCount;

    /// <summary>
    /// 缺背景时的兜底场景：铺满的深色 Control。刻意不做成纯黑 —— 选人界面底色偏暖，
    /// 纯黑会像「界面没加载出来」，压一层 #14141a 更像「这个角色没配专属背景」。
    /// </summary>
    internal static PackedScene EmptyBg()
    {
        if (_emptyBg != null) return _emptyBg;
        var root = new Control { Name = "GuEmptySelectBg" };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.MouseFilter = Control.MouseFilterEnum.Ignore;

        var fill = new ColorRect { Name = "Fill", Color = new Color(0.08f, 0.08f, 0.10f, 1f) };
        fill.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        fill.MouseFilter = Control.MouseFilterEnum.Ignore;
        root.AddChild(fill);
        fill.Owner = root;

        var pk = new PackedScene();
        Error err = pk.Pack(root);
        bool ok = err == Error.Ok && pk.CanInstantiate();
        root.QueueFree();
        if (!ok)
        {
            GD.PrintErr(Tag + "兜底背景 Pack 失败：" + err);
            _emptyBg = new PackedScene();   // 至少不是 null，避免调用方 Instantiate 空引用
            return _emptyBg;
        }
        _emptyBg = pk;
        return _emptyBg;
    }

    internal static void NoteOnce(string what)
    {
        if (Once.Add(what)) GD.Print(Tag + what);
        _takeoverCount++;
    }
}

/// <summary>选人背景：前置拦截不存在的 char_select_bg_*.tscn。</summary>
[HarmonyPatch(typeof(AssetCache), nameof(AssetCache.GetScene))]
internal static class GuCharSelectBgMissingGuard
{
    private const string Marker = "char_select_bg_";
    private static bool _logged;

    private static bool Prefix(string path, ref PackedScene __result)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return true;

            int i = path.LastIndexOf(Marker, StringComparison.Ordinal);
            if (i < 0) return true;                  // 不是选人背景，一行不做

            if (ResourceLoader.Exists(path)) return true;   // 本体/我们 pck 里真有 → 走原逻辑

            string id = path.Substring(i + Marker.Length);
            if (id.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
                id = id.Substring(0, id.Length - 5);
            if (id.Length == 0) return true;

            PackedScene? ps = null;
            try
            {
                string? res = GuCharArt.TryGet(id, GuCharArt.SkinOf(id), GuCharArt.SlotSelectBg);
                if (!string.IsNullOrEmpty(res)) ps = GuCharArtSelectBg.Build(res);
            }
            catch (Exception e)
            {
                GD.PrintErr(GuSelectAssetFallback.Tag + "取配置图失败（" + id + "）：" + e.Message);
            }

            bool usedOwnArt = ps != null;
            ps ??= GuSelectAssetFallback.EmptyBg();

            __result = ps;
            if (!_logged || usedOwnArt)
            {
                _logged = true;
                GuSelectAssetFallback.NoteOnce(
                    "选人背景 " + id + " 本体无 .tscn，已用" + (usedOwnArt ? "角色配图" : "深色底") + "接管（不再触发资源加载报错）");
            }
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr(GuSelectAssetFallback.Tag + "背景护栏出错（放行本体）：" + e.Message);
            return true;
        }
    }
}

/// <summary>选人立绘 / 锁定立绘：路径不存在就直接给 null，不去 load。</summary>
internal static class GuCharSelectIconGuardCore
{
    private static readonly MethodInfo? IconPathGetter =
        AccessTools.PropertyGetter(typeof(CharacterModel), "CharacterSelectIconPath");
    private static readonly MethodInfo? LockedPathGetter =
        AccessTools.PropertyGetter(typeof(CharacterModel), "CharacterSelectLockedIconPath");

    internal static bool Guard(CharacterModel inst, bool locked, ref CompressedTexture2D __result)
    {
        try
        {
            MethodInfo? getter = locked ? LockedPathGetter : IconPathGetter;
            if (getter == null || inst == null) return true;
            if (getter.Invoke(inst, null) is not string p || p.Length == 0) return true;
            if (ResourceLoader.Exists(p)) return true;

            __result = null!;
            GuSelectAssetFallback.NoteOnce((locked ? "锁定立绘" : "选人立绘") + "缺失，已置空跳过加载：" + p);
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr(GuSelectAssetFallback.Tag + "立绘护栏出错（放行本体）：" + e.Message);
            return true;
        }
    }
}

[HarmonyPatch(typeof(CharacterModel), "get_CharacterSelectIcon")]
internal static class GuCharSelectIconMissingGuard
{
    private static bool Prefix(CharacterModel __instance, ref CompressedTexture2D __result)
        => GuCharSelectIconGuardCore.Guard(__instance, false, ref __result);
}

[HarmonyPatch(typeof(CharacterModel), "get_CharacterSelectLockedIcon")]
internal static class GuCharSelectLockedIconMissingGuard
{
    private static bool Prefix(CharacterModel __instance, ref CompressedTexture2D __result)
        => GuCharSelectIconGuardCore.Guard(__instance, true, ref __result);
}

/// <summary>顶部头像（IconTexture → AssetCache.GetTexture2D）：只拦 character_icon 一族。</summary>
[HarmonyPatch(typeof(AssetCache), nameof(AssetCache.GetTexture2D))]
internal static class GuTopPanelCharIconMissingGuard
{
    private const string Marker = "/top_panel/character_icon";

    private static bool Prefix(string path, ref Texture2D __result)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return true;
            if (!path.Contains(Marker, StringComparison.Ordinal)) return true;
            if (ResourceLoader.Exists(path)) return true;

            __result = null!;
            GuSelectAssetFallback.NoteOnce("顶部头像缺失，已置空跳过加载：" + path);
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr(GuSelectAssetFallback.Tag + "顶部头像护栏出错（放行本体）：" + e.Message);
            return true;
        }
    }
}