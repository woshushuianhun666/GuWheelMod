#nullable enable
// GuPreloadMissingFilter —— 预载队列里「根本不存在的选人图」前置剔除（R1087 · 2026-12-27）
//
// ── 现象（godot.log 实测，每局 31 条 ERROR）──
//   ERROR: Cannot open file 'res://scenes/screens/char_select/char_select_bg_emperor_armor_character.tscn'
//   ERROR: No loader found for resource: res://images/packed/character_select/char_select_emperor_armor_character.png
//   ERROR: No loader found for resource: .../char_select_emperor_armor_character_locked.png
//   ERROR: No loader found for resource: res://images/ui/top_panel/character_icon_emperor_armor_character.png
//   WARN : Threaded load status Failed for ... falling back to sync load
//
// ── 为什么 R1021 的护栏没挡住 ──
//   `GuCharSelectAssetGuard` 拦的是 `AssetCache.GetScene` / `get_CharacterSelectIcon` 这些**取用**入口，
//   而这一批报错来自**预载器** `MegaCrit.Sts2.Core.Assets.AssetLoadingSession`
//   （构造函数把路径塞进 `_toLoad`，`ProcessLoadingQueue` 直接 `ResourceLoader.LoadThreadedRequest`）。
//   这条路完全不经过 AssetCache，所以护栏一次都没触发（实测 5 个会话里
//   `[选人资源护栏]` 命中数恒为 0 —— 这就是"补丁在、但没落在真实事件路径上"，见 E-880 同型坑）。
//
// ── 做法（只减不加、只对一个命名族生效）──
//   Harmony 前缀挂在 `AssetLoadingSession(string, IEnumerable<string>, cache, assetCache)` 构造上，
//   把入参路径表**换成过滤后的新表**：只丢掉「命中下面 3 个命名族 且 `ResourceLoader.Exists` 为假」的路径。
//   其它任何路径一律原样保留。
//
//   · 只对命中命名族的路径做 Exists 探测（不整表全探），把代价压到最低；
//     有剔除时打一行 `[预载剔除]`。全程 try/catch，探测异常按"存在"处理（宁可照旧报错也不误删）。
//   · 不改变任何已存在资源的行为：本体六职业的图在 pck 里，Exists 为真 ⇒ 原样预载。
//   · 关法：user://gu_preload_filter_off.txt 存在则整体不生效。
//
// 读法：日志里出现 `[预载剔除] 丢 N 条`，且 `No loader found for resource` / `Cannot open file` 归零 = 生效。

using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuPreloadMissingFilter
{
    internal const string Tag = "[预载剔除] ";

    private static readonly string[] Markers =
    {
        "res://scenes/screens/char_select/char_select_bg_",
        "res://images/packed/character_select/char_select_",
        "res://images/ui/top_panel/character_icon_",
    };

    private static int _off = -1;
    private static int _dropped;
    private static int _probed;

    private static bool Off
    {
        get
        {
            if (_off >= 0) return _off == 1;
            bool off = false;
            try { off = File.Exists(ProjectSettings.GlobalizePath("user://gu_preload_filter_off.txt")); } catch { }
            _off = off ? 1 : 0;
            return off;
        }
    }

    private static bool IsCharSelectFamily(string p)
    {
        for (int i = 0; i < Markers.Length; i++)
            if (p.StartsWith(Markers[i], StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>返回过滤后的表；没有要丢的就返回原引用（零变化）。</summary>
    internal static IEnumerable<string> Filter(IEnumerable<string>? paths)
    {
        if (paths == null) return Array.Empty<string>();
        try
        {
            if (Off) return paths;

            // 先落一份缓冲：同一枚举器只跑一遍，避免"边遍历边补表"那种容易漏项的写法
            var all = paths as IList<string> ?? new List<string>(paths);
            int dropped = 0;
            List<string>? kept = null;
            for (int i = 0; i < all.Count; i++)
            {
                string p = all[i];
                if (string.IsNullOrEmpty(p)) continue;

                bool drop = false;
                if (IsCharSelectFamily(p))
                {
                    _probed++;
                    try { drop = !ResourceLoader.Exists(p); } catch { drop = false; }
                }

                if (drop)
                {
                    if (kept == null)
                    {
                        kept = new List<string>(all.Count);
                        for (int j = 0; j < i; j++)
                            if (!string.IsNullOrEmpty(all[j])) kept.Add(all[j]);
                    }
                    dropped++;
                    continue;
                }
                kept?.Add(p);
            }

            if (kept == null || dropped == 0) return paths;

            _dropped += dropped;
            GD.Print(Tag + "丢 " + dropped + " 条（选人/顶栏缺图）累计=" + _dropped + " 探测=" + _probed);
            return kept;
        }
        catch { return paths; }
    }
}

[HarmonyPatch(typeof(AssetLoadingSession), MethodType.Constructor,
    new[] { typeof(string), typeof(IEnumerable<string>), typeof(System.Collections.Concurrent.ConcurrentDictionary<string, Resource>), typeof(AssetCache) })]
internal static class GuPreloadMissingFilterPatch
{
    private static void Prefix(ref IEnumerable<string> __1)
    {
        try { __1 = GuPreloadMissingFilter.Filter(__1); } catch { }
    }
}
