// ─────────────────────────────────────────────────────────────
//  GuCardArtFallback —— 卡面立绘「磁盘兜底」（R836+）
//
//  日志实证（`[卡图自检]`，2026-12-24 21:59 一轮）：
//    `我方 133 张卡：小图在 0 / 缺 133；大图(PackedPng) 有 0 / 缺 133`
//    期望路径长这样：`res://images/atlases/card_atlas.sprites/you_hun_mo_zun/<entry>.tres`
//    —— 我们的 pck 里没有 `card_portraits` / 没有自建 card_atlas，本体也没有我们的 sprite，
//    所以这 133 张卡在卡组/奖励/战斗里拿到的都是引擎的 missing 占位图。
//
//  做法与遗物/Power 图标兜底完全同型（GuIconDiskFallback）：
//    · 只在「本体路径确实不存在」时接管（有图一律放行，第三方模组自己的卡不受影响）；
//    · 图来自磁盘：`mods\GuWheelMod\CardIcons\<entry 小写>.png`；
//    · 读图走 Image.LoadPngFromBuffer（到 res:// 之外只能用这条路，见 E-709 的 pck 挂载限制）；
//    · 全程 try/catch：任何异常都 return true 交回本体。
//
//  为什么改 `Portrait` 而不是 `PortraitPath`：
//    `PortraitPath` 返回的是 `.tres` 资源名，改它还得让 Godot 认得这个路径；
//    直接拦 `Portrait` 这个 Texture2D getter 最省事，而且
//    `BigPortrait` 在 `HasPortrait == false` 时正是回落 `Portrait`（本体源码 :189）。
//
//  R836 补丁 2（大图）：回落来的 `Portrait` 只有 500×380，局内放大发虚。
//    所以再加一条 `get_BigPortrait` 前缀：磁盘上有 `CardIconsBig\<entry>.jpg`
//    （1000×760，JPG 省体积，133 张约 30MB）就用它，没有就原样放行回落到小图。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuWheelMod;

[HarmonyPatch(typeof(CardModel), "get_Portrait")]
internal static class GuCardPortraitPatch
{
    private static bool Prefix(CardModel __instance, ref Texture2D __result)
    {
        try
        {
            if (__instance != null && GuCardArtDiskFallback.TryPortrait(__instance, out var tex))
            {
                __result = tex;
                return false;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[卡图兜底] Portrait 前缀异常（放行）: {e.GetType().Name} {e.Message}");
        }
        return true;
    }
}

[HarmonyPatch(typeof(CardModel), "get_BigPortrait")]
internal static class GuCardBigPortraitPatch
{
    private static bool Prefix(CardModel __instance, ref Texture2D __result)
    {
        try
        {
            if (__instance != null && GuCardArtDiskFallback.TryBigPortrait(__instance, out var tex))
            {
                __result = tex;
                return false;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[卡图兜底] BigPortrait 前缀异常（放行）: {e.GetType().Name} {e.Message}");
        }
        return true;
    }
}

internal static class GuCardArtDiskFallback
{
    private const string SubDir = "CardIcons";
    private const string SubDirBig = "CardIconsBig";

    private static readonly Dictionary<string, Texture2D?> Cache = new();
    private static readonly Dictionary<string, Texture2D?> CacheBig = new();
    private static readonly HashSet<string> Logged = new();
    private static readonly HashSet<string> LoggedBig = new();
    private static string? _modDir;

    private static string? ModDir()
    {
        if (_modDir != null)
        {
            return _modDir.Length == 0 ? null : _modDir;
        }
        try
        {
            var loc = typeof(GuCardArtDiskFallback).Assembly.Location;
            var d = string.IsNullOrEmpty(loc) ? null : Path.GetDirectoryName(loc);
            _modDir = d != null && Directory.Exists(d) ? d : "";
        }
        catch
        {
            _modDir = "";
        }
        return _modDir.Length == 0 ? null : _modDir;
    }

    private static Texture2D? LoadPng(string name)
    {
        var root = ModDir();
        if (root == null || string.IsNullOrEmpty(name))
        {
            return null;
        }
        try
        {
            string png = Path.Combine(root, SubDir, name + ".png");
            if (!File.Exists(png))
            {
                return null;
            }
            var img = new Image();
            // ★R1082：单帧里连续读几十张大图时，给长帧守望一个「正在读哪张」的坐标
            using var _st = GuZhenRenWujiGuzhenrenChar.GuStallTrace.Scope("卡图小图:" + name);
            if (img.LoadPngFromBuffer(File.ReadAllBytes(png)) != Error.Ok)
            {
                return null;
            }
            return ImageTexture.CreateFromImage(img);
        }
        catch (Exception e)
        {
            GD.Print($"[卡图兜底] 读图异常 {SubDir}/{name}: {e.GetType().Name} {e.Message}");
            return null;
        }
    }

    private static Texture2D? LoadBigJpg(string name)
    {
        var root = ModDir();
        if (root == null || string.IsNullOrEmpty(name))
        {
            return null;
        }
        try
        {
            string jpg = Path.Combine(root, SubDirBig, name + ".jpg");
            if (File.Exists(jpg))
            {
                using var _st = GuZhenRenWujiGuzhenrenChar.GuStallTrace.Scope("卡图大图:" + name);
                var im = new Image();
                if (im.LoadJpgFromBuffer(File.ReadAllBytes(jpg)) == Error.Ok)
                {
                    return ImageTexture.CreateFromImage(im);
                }
            }
            string png = Path.Combine(root, SubDirBig, name + ".png");
            if (File.Exists(png))
            {
                var ip = new Image();
                if (ip.LoadPngFromBuffer(File.ReadAllBytes(png)) == Error.Ok)
                {
                    return ImageTexture.CreateFromImage(ip);
                }
            }
            return null;
        }
        catch (Exception e)
        {
            GD.Print($"[卡图兜底] 读大图异常 {SubDirBig}/{name}: {e.GetType().Name} {e.Message}");
            return null;
        }
    }

    /// <summary>大图兜底：磁盘有 CardIconsBig 就用，没有就放行（本体回落小图）。</summary>
    internal static bool TryBigPortrait(CardModel model, out Texture2D tex)
    {
        tex = null!;
        string name;
        try
        {
            name = (model.Id.Entry ?? "").ToLowerInvariant();
        }
        catch
        {
            return false;
        }
        if (name.Length == 0)
        {
            return false;
        }
        if (CacheBig.TryGetValue(name, out var cached))
        {
            if (cached == null)
            {
                return false;
            }
            tex = cached;
            return true;
        }
        var built = LoadBigJpg(name);
        CacheBig[name] = built;
        if (built == null)
        {
            return false;
        }
        if (LoggedBig.Add(name))
        {
            GD.Print($"[卡图兜底] 磁盘大图生效：{name}（{built.GetWidth()}x{built.GetHeight()}）");
        }
        tex = built;
        return true;
    }

    /// <summary>true = 已接管（用磁盘图）；false = 放行本体。</summary>
    internal static bool TryPortrait(CardModel model, out Texture2D tex)
    {
        tex = null!;
        string name;
        try
        {
            name = (model.Id.Entry ?? "").ToLowerInvariant();
        }
        catch
        {
            return false;
        }
        if (name.Length == 0)
        {
            return false;
        }
        if (Cache.TryGetValue(name, out var cached))
        {
            if (cached == null)
            {
                return false;
            }
            tex = cached;
            return true;
        }

        bool native;
        try
        {
            native = GuZunzhePlaceholderArt.ExistsInRes(model.PortraitPath);
        }
        catch
        {
            native = true;   // 拿不到路径 ⇒ 当作有图，绝不抢
        }
        if (native)
        {
            Cache[name] = null;
            return false;
        }

        var built = LoadPng(name);
        Cache[name] = built;
        if (built == null)
        {
            return false;
        }
        if (Logged.Add(name))
        {
            GD.Print($"[卡图兜底] 磁盘立绘生效：{name}（card_atlas 无此 sprite）");
        }
        tex = built;
        return true;
    }
}
