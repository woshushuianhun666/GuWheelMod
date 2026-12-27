using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuWheelMod;

/// <summary>
/// R790：角色预加载路径过滤。
/// `CharacterModel.AssetPathsCharacterSelect` / `AssetPaths` 是按角色 id 拼出来的一串固定路径
/// （`char_select_&lt;id&gt;.png`、`char_select_&lt;id&gt;_locked.png`、`char_select_bg_&lt;id&gt;.tscn`、
/// `character_icon_&lt;id&gt;.png`、`..._transition_mat.tres` …）。自制角色没有那些文件时，
/// 开局 `AssetLoadingSession` 会逐个刷
/// `No loader found for resource:` + `Threaded load status Failed … falling back to sync load`，
/// 而美术本来由各模组的运行时补丁自己贴（`AssetCache`/getter 前缀），这些路径注定永远加载不到。
/// 这里在取列表时就把「包内确实不存在」的路径剔掉，附带把每个角色的缺图清单打一行日志（便于盘点）。
/// 只删除路径，不删除任何视觉表现：本来加载失败也是空。
/// </summary>
internal static class GuCharAssetFilter
{
    private static readonly Dictionary<string, IEnumerable<string>> Cache = new();
    private static readonly HashSet<string> Logged = new();

    internal static IEnumerable<string> Filter(CharacterModel? model, string kind, IEnumerable<string>? paths)
    {
        if (model == null || paths == null)
        {
            return paths ?? Array.Empty<string>();
        }
        string entry;
        try
        {
            entry = model.Id.Entry;
        }
        catch
        {
            return paths;
        }
        if (string.IsNullOrEmpty(entry))
        {
            return paths;
        }
        string key = entry + "|" + kind;
        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }
        List<string> list;
        try
        {
            list = paths as List<string> ?? new List<string>(paths);
        }
        catch (Exception e)
        {
            GD.Print($"[角色素材] {entry}/{kind} 枚举失败（原样交回）: {e.GetType().Name} {e.Message}");
            return paths;
        }
        List<string>? drop = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i];
            bool exists;
            try
            {
                exists = GuZunzhePlaceholderArt.ExistsInRes(p);
            }
            catch
            {
                exists = true;
            }
            if (!exists)
            {
                // 缺图时先问「有没有能顶上的」：真美术 / 本体同类资源（creature_visuals、能量球、
                // 卡牌拖尾、过场材质、地图标记）。能顶就换成那条——预加载照样把兜底图烘热，
                // 且永远不会去碰不存在的路径。顶不上才剔掉（美术由运行时补丁自己贴的，如角色小图）。
                string? sub = null;
                try
                {
                    if (GuZunzhePlaceholderArt.TryRedirectPreload(p, out var np)
                        && !string.Equals(np, p, StringComparison.Ordinal)
                        && GuZunzhePlaceholderArt.ExistsInRes(np))
                    {
                        sub = np;
                    }
                }
                catch
                {
                    sub = null;
                }
                if (sub != null)
                {
                    if (seen.Add(sub))
                    {
                        list[i] = sub;
                        continue;
                    }
                    list.RemoveAt(i);
                    i--;
                    continue;
                }
                (drop ??= new List<string>()).Add(p);
            }
            else if (!seen.Add(p))
            {
                list.RemoveAt(i);
                i--;
            }
        }
        if (drop == null || drop.Count == 0)
        {
            Cache[key] = list;
            return list;
        }
        foreach (var d in drop)
        {
            list.Remove(d);
        }
        var result = (IEnumerable<string>)list;
        Cache[key] = result;
        if (Logged.Add(key))
        {
            var sb = new StringBuilder();
            sb.Append($"[角色素材] {entry}（{kind}）：预加载剔除 {drop.Count} 条包内不存在的路径");
            foreach (var d in drop)
            {
                sb.Append(" | ").Append(Short(d));
            }
            GD.Print(sb.ToString());
        }
        return result;
    }

    private static string Short(string p)
    {
        int idx = p.LastIndexOf('/');
        return idx >= 0 && idx < p.Length - 1 ? p.Substring(idx + 1) : p;
    }
}

[HarmonyPatch(typeof(CharacterModel), "get_AssetPathsCharacterSelect")]
internal static class GuCharAssetFilterCharSelectPatch
{
    private static void Postfix(CharacterModel __instance, ref IEnumerable<string> __result)
    {
        try
        {
            __result = GuCharAssetFilter.Filter(__instance, "选人", __result);
        }
        catch (Exception e)
        {
            GD.Print($"[角色素材] 选人列表过滤异常（放行）: {e.GetType().Name} {e.Message}");
        }
    }
}

[HarmonyPatch(typeof(CharacterModel), "get_AssetPaths")]
internal static class GuCharAssetFilterRunPatch
{
    private static void Postfix(CharacterModel __instance, ref IEnumerable<string> __result)
    {
        try
        {
            __result = GuCharAssetFilter.Filter(__instance, "局内", __result);
        }
        catch (Exception e)
        {
            GD.Print($"[角色素材] 局内列表过滤异常（放行）: {e.GetType().Name} {e.Message}");
        }
    }
}
