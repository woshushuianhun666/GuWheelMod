// 王者荣耀装备图标加载（0.115 移植版）
//
// ── 为什么不用 res:// ──
//   原版把 Art/Items 打进自己的 pck，靠 res:// 加载；我们这套模组是「dll 旁普通文件夹」
//   部署（Voice / ZunzheFrames / MusicBox 都是这么干的），改图不用重打包 300MB 的 pck。
//   所以这里改成 Image.LoadFromFile 直接读磁盘 PNG，和我们 GuBattleBackdrop 同一套做法。
//
//   候选顺序：<dll 目录>\Art\Items\<id>.png → res:// 三条老路径（万一以后打进 pck）
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar.Hok.UI;

/// <summary>图标加载。全失败返回 null，UI 退化成纯文字格子，不影响功能。</summary>
public static class HokIcons
{
    private static readonly Dictionary<string, Texture2D?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static string? _artRoot;

    /// <summary>Art\Items 目录（dll 旁）。取不到返回 null。</summary>
    private static string? ArtRoot()
    {
        if (_artRoot is not null) return _artRoot.Length == 0 ? null : _artRoot;
        try
        {
            var loc = typeof(HokIcons).Assembly.Location;
            if (string.IsNullOrEmpty(loc)) { _artRoot = ""; return null; }
            var dir = Path.GetDirectoryName(loc);
            if (string.IsNullOrEmpty(dir)) { _artRoot = ""; return null; }
            _artRoot = Path.Combine(dir, "Art", "Items");
            return _artRoot;
        }
        catch { _artRoot = ""; return null; }
    }

    private static readonly string[] Templates =
    {
        "res://Art/Items/{0}.png",
        "res://mods/GuWheelMod/Art/Items/{0}.png",
    };

    public static Texture2D? Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (Cache.TryGetValue(id, out var hit)) return hit;

        Texture2D? tex = null;

        // ① 磁盘优先（改图免重打包）
        try
        {
            var root = ArtRoot();
            if (root is not null)
            {
                string p = Path.Combine(root, id + ".png");
                if (File.Exists(p))
                {
                    var img = Image.LoadFromFile(p);
                    if (img is not null && !img.IsEmpty()) tex = ImageTexture.CreateFromImage(img);
                }
            }
        }
        catch { /* 读不到就走 res:// 兜底 */ }

        // ② res:// 兜底
        if (tex is null)
        {
            foreach (var t in Templates)
            {
                try
                {
                    string p = string.Format(t, id);
                    if (!ResourceLoader.Exists(p)) continue;
                    tex = GD.Load<Texture2D>(p);
                    if (tex is not null) break;
                }
                catch { }
            }
        }

        Cache[id] = tex;
        return tex;
    }
}