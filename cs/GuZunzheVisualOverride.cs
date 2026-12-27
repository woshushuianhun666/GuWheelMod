// R648（2026-12-22）尊者视觉覆盖：每角色独立的 x / y / scale / halfWidth。
// R756（2026-12-23）扩到「动作槽」：每个动作还能单独调 x / y / scale / speed。
//
// ── 为什么加这个 ──
//   用户：「我们的皮肤切换器不就可以实现吗，替换模型和皮肤还有特效动画等」
//   对——位置与缩放本来就捏在**我们自己**的 RoleVisual 里
//   （`new RoleVisual("wuji", -205.5163f, -596.1174f, 0.801233f, 193.5f)` 里第二三个数
//   就是 X偏移 / Y偏移），只是硬编码在表里，调一个数就要重编译。
//   这里把四个数搬进 json：改文件即生效（重启游戏），不用动 SkinSwitcher 的 schema，
//   也不用重编 dll。
//
// ── 两级查找（先 user 后 res）──
//   1) user://guwheel_zunzhe_visual.json     ← 玩家/我调参用，不进包，改完重启即刻生效
//   2) res://GuWheelMod/zunzhe_visual.json   ← 随模组发行的默认值
//   两级都是「按角色键覆盖」语义，没写的键沿用 RoleByMonster 里的硬编码值。
//
// ── 格式 ──
//   { "wuji": { "x": -205.5, "y": -596.1, "scale": 0.80, "halfWidth": 193.5,
//               "clips": {
//                 "idle":    { "speed": 0.8 },
//                 "attack1": { "x": 12, "y": -8, "scale": 1.06, "speed": 1.4 },
//                 "cast":    { "scale": 1.12, "speed": 1.2 },
//                 "hurt":    { "y": 6 }
//               } } }
//   全局四个字段都可缺；clips 里每个动作的四个字段也都可缺（缺 = 用基础几何 / speed 1）。
//   动作名：idle / attack1 / attack2 / cast / hurt（另有别名 attack = 两个攻击共享、* = 所有动作兜底）。
//
// ── ★R673：按皮肤分别覆盖 ──
//   {"<角色>#<皮肤id>": { "x": ..., "y": ..., "scale": ..., "clips": {...} }}
//   查找顺序＝角色级打底 → 皮肤级逐字段覆盖；皮肤 id 取自 SkinSwitcher 当前选择。
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>单个动作槽的参数（都可空 = 沿用基础几何 / 速度 1）。</summary>
internal sealed class GuClipTweak
{
    internal float? X;
    internal float? Y;
    internal float? Scale;
    internal float? Speed;

    /// <summary>把 <paramref name="src"/> 里非空的字段盖到本实例上。</summary>
    internal GuClipTweak Merge(GuClipTweak src) => new()
    {
        X = src.X ?? X,
        Y = src.Y ?? Y,
        Scale = src.Scale ?? Scale,
        Speed = src.Speed ?? Speed,
    };
}

/// <summary>单个角色的视觉覆盖（都可空 = 沿用硬编码）。</summary>
internal sealed class GuVisualOverride
{
    internal float? X;
    internal float? Y;
    internal float? Scale;
    internal float? HalfWidth;

    /// <summary>★R756：动作名 → 参数。键支持 idle / attack1 / attack2 / cast / hurt / attack / *。</summary>
    internal Dictionary<string, GuClipTweak>? Clips;
}

internal static class GuZunzheVisualOverride
{
    private const string UserPath = "user://guwheel_zunzhe_visual.json";
    private const string ResPath = "res://GuWheelMod/zunzhe_visual.json";

    private static Dictionary<string, GuVisualOverride>? _map;
    private static bool _loaded;

    private static Dictionary<string, GuVisualOverride> Map
    {
        get
        {
            if (_loaded) return _map!;
            _loaded = true;
            _map = new Dictionary<string, GuVisualOverride>(StringComparer.OrdinalIgnoreCase);

            // 先 res（默认），再 user（覆盖）
            LoadInto(_map, ResPath);
            LoadInto(_map, UserPath);

            if (_map.Count > 0)
                GD.Print("[尊者视觉] 读到 " + _map.Count + " 个角色覆盖：" + string.Join(",", _map.Keys));
            return _map;
        }
    }

    private static void LoadInto(Dictionary<string, GuVisualOverride> map, string path)
    {
        try
        {
            if (!Godot.FileAccess.FileExists(path))
            {
                // 没文件也打一行绝对路径：玩家不用猜 user:// 落到哪，照这个路径放 json 即可。
                GD.Print("[尊者视觉] 未找到 " + path + "（实际位置：" + Godot.ProjectSettings.GlobalizePath(path) + "）");
                return;
            }
            string txt = Godot.FileAccess.GetFileAsString(path);
            if (string.IsNullOrWhiteSpace(txt)) return;

            using var doc = JsonDocument.Parse(txt);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            foreach (JsonProperty p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Object) continue;
                var ov = new GuVisualOverride
                {
                    X = Num(p.Value, "x"),
                    Y = Num(p.Value, "y"),
                    Scale = Num(p.Value, "scale"),
                    HalfWidth = Num(p.Value, "halfWidth"),
                    Clips = ParseClips(p.Value),
                };
                map[p.Name] = ov;
            }
            GD.Print("[尊者视觉] 已载入 " + path);
        }
        catch (Exception e)
        {
            GD.PrintErr("[尊者视觉] 读 " + path + " 失败：" + e.Message);
        }
    }

    /// <summary>解析 "clips": { "attack1": { "scale": 1.06, ... } }。</summary>
    private static Dictionary<string, GuClipTweak>? ParseClips(JsonElement root)
    {
        if (!root.TryGetProperty("clips", out JsonElement clipsEl)) return null;
        if (clipsEl.ValueKind != JsonValueKind.Object) return null;

        var dict = new Dictionary<string, GuClipTweak>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty cp in clipsEl.EnumerateObject())
        {
            if (cp.Value.ValueKind != JsonValueKind.Object) continue;
            dict[cp.Name] = new GuClipTweak
            {
                X = Num(cp.Value, "x"),
                Y = Num(cp.Value, "y"),
                Scale = Num(cp.Value, "scale"),
                Speed = Num(cp.Value, "speed"),
            };
        }
        return dict.Count > 0 ? dict : null;
    }

    private static float? Num(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out JsonElement v)) return null;
        if (v.ValueKind != JsonValueKind.Number) return null;
        try { return (float)v.GetDouble(); }
        catch { return null; }
    }

    /// <summary>取某角色（slug）的覆盖；没有返回 false。</summary>
    internal static bool TryGet(string role, out GuVisualOverride ov)
        => TryGet(role, null, out ov);

    /// <summary>
    /// ★R673：两级覆盖。先取角色级（<c>"wuji"</c>）打底，再用皮肤级（<c>"wuji#zun_sel_wuji"</c>）
    /// 逐字段覆盖——这样同一个角色换不同皮肤可以各调各的 X/Y/缩放，互不牵连。
    /// 皮肤 id 传空时只走角色级，行为与老版本完全一致。
    /// </summary>
    internal static bool TryGet(string role, string? skinId, out GuVisualOverride ov)
    {
        ov = new GuVisualOverride();
        if (string.IsNullOrEmpty(role)) return false;

        bool any = false;
        if (Map.TryGetValue(role, out GuVisualOverride? baseOv))
        {
            ov = Merge(ov, baseOv);
            any = true;
        }
        if (!string.IsNullOrEmpty(skinId)
            && Map.TryGetValue(role + "#" + skinId, out GuVisualOverride? skinOv))
        {
            ov = Merge(ov, skinOv);
            any = true;
        }
        return any;
    }

    /// <summary>把 <paramref name="src"/> 里非空的字段盖到 <paramref name="dst"/> 上。</summary>
    private static GuVisualOverride Merge(GuVisualOverride dst, GuVisualOverride src) => new()
    {
        X = src.X ?? dst.X,
        Y = src.Y ?? dst.Y,
        Scale = src.Scale ?? dst.Scale,
        HalfWidth = src.HalfWidth ?? dst.HalfWidth,
        Clips = src.Clips ?? dst.Clips,
    };

    /// <summary>
    /// ★R756：取某动作的覆盖参数。查找阶梯（后者盖前者）：
    ///   角色级 "*" → 角色级基名（attack1 → attack）→ 角色级精确名
    ///   → 皮肤级 "*" → 皮肤级基名 → 皮肤级精确名
    /// 全部没有返回 null（调用方按基础几何播，零开销）。
    /// </summary>
    internal static GuClipTweak? TryGetClip(string role, string? skinId, string clip)
    {
        if (string.IsNullOrEmpty(role) || string.IsNullOrEmpty(clip)) return null;
        if (Map.Count == 0) return null;

        // ★R758：CharForge 的 7 槽名字（idle/attack/cast/hurt/death/campfire/shop）与我们内部名对齐。
        // 用户 json 里写 "death"、"attack"、"idle" 这类 CharForge 口径的名字，也要能命中。
        string canonical = clip.ToLowerInvariant() switch
        {
            "dead" or "die" or "death"          => "death",
            "campfire" or "rest" or "bonfire"   => "campfire",
            "shop" or "store" or "merchant"     => "shop",
            "atk" or "attack"                   => "attack1",
            "hit" or "hurt" or "damage"         => "hurt",
            "casting" or "cast"                 => "cast",
            _                                   => clip,
        };

        // attack1 / attack2 → attack（两个攻击共用的兜底键）
        string baseName = canonical;
        int i = canonical.Length - 1;
        while (i >= 0 && char.IsDigit(canonical[i])) i--;
        if (i < canonical.Length - 1) baseName = canonical.Substring(0, i + 1);

        var result = new GuClipTweak();
        bool any = false;

        void Take(Dictionary<string, GuClipTweak>? dict)
        {
            if (dict == null) return;
            foreach (string key in new[] { "*", baseName, canonical, clip })
            {
                if (!dict.TryGetValue(key, out GuClipTweak? t)) continue;
                result = result.Merge(t);
                any = true;
            }
        }

        if (Map.TryGetValue(role, out GuVisualOverride? b)) Take(b.Clips);
        if (!string.IsNullOrEmpty(skinId) && Map.TryGetValue(role + "#" + skinId, out GuVisualOverride? s)) Take(s.Clips);

        return any ? result : null;
    }
}
