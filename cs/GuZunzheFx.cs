// R649（2026-12-22）尊者技能特效槽：给每套「帧皮皮肤」配自己的攻击/施法特效。
//
// ── 为什么自己写 ──
//   用户：「我们的皮肤切换器不就可以实现吗，替换模型和皮肤还有特效动画等」
//   SkinSwitcher 的 frames schema 只有 SpriteFrames，没有特效槽；而帧皮通路本来就在我们手上，
//   所以特效这条直接做成我们自己的约定，不去动别人的 schema。
//
// ── 目录约定（裸文件，和 ZunzheFrames 同一套「DLL 旁直接读盘」）──
//   <DLL 目录>\ZunzheFrames\<角色 slug>\fx\<动作>\000.png 001.png ...
//   <DLL 目录>\ZunzheFrames\<角色 slug>\fx\<动作>\meta.json      （可选）
//
//   动作键与帧动画同名：attack1 / attack2 / cast / hurt / death / attack
//   （idle 不放特效——它是常驻循环，挂了会一直闪）
//
//   meta.json 全部字段可缺，缺省值见下：
//     { "fps": 18, "scale": 1.0, "x": 0, "y": -300, "loop": false, "z": 200 }
//       fps   播放帧率
//       scale 整体缩放
//       x / y 相对怪物脚底原点的偏移（负 y 向上，默认 -300 约等于躯干高度中部）
//       loop  是否循环（一般 false，播一次自动销毁）
//       z     ZIndex，压住立绘
//
// ── 行为 ──
//   切片后只在**被触发的那一刻**加载并挂一个临时 AnimatedSprite2D，播完自动 QueueFree；
//   同一动作重复触发会先拆掉上一个，绝不叠加。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using System.Text.Json;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuZunzheFx
{
    /// <summary>idle 是常驻循环，挂特效没有意义，直接不认。</summary>
    private static readonly HashSet<string> Banned = new(StringComparer.OrdinalIgnoreCase) { "idle" };

    private sealed class FxSpec
    {
        internal SpriteFrames? Frames;
        internal float Scale = 1f;
        internal float X;
        internal float Y = -300f;
        internal bool Loop;
        internal int Z = 200;
    }

    private static readonly Dictionary<string, FxSpec?> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static string? Root()
    {
        try
        {
            string loc = typeof(GuZunzheFx).Assembly.Location;
            if (string.IsNullOrEmpty(loc)) return null;
            string? dir = System.IO.Path.GetDirectoryName(loc);
            return string.IsNullOrEmpty(dir) ? null : System.IO.Path.Combine(dir!, "ZunzheFrames");
        }
        catch { return null; }
    }

    /// <summary>在 visuals 上播一次某个动作的特效；没有配置就什么都不做。</summary>
    internal static void Play(Node visuals, string role, string clip)
    {
        try
        {
            if (visuals == null || string.IsNullOrEmpty(role) || string.IsNullOrEmpty(clip)) return;
            if (Banned.Contains(clip)) return;
            if (!visuals.IsInsideTree()) return;
            if (!GuModSettings.FxEnabled) return;      // 设置页「技能特效」关掉时彻底不介入

            FxSpec? spec = Get(role, clip);
            if (spec?.Frames == null) return;

            string nodeName = "GuFx_" + clip;
            visuals.GetNodeOrNull<Node>(nodeName)?.QueueFree();   // 同动作重触发：先拆旧的

            var spr = new AnimatedSprite2D
            {
                Name = nodeName,
                SpriteFrames = spec.Frames,
                Centered = true,
                Position = new Vector2(spec.X, spec.Y),
                Scale = new Vector2(spec.Scale, spec.Scale),
                ZIndex = spec.Z,
                Animation = "play",
            };
            visuals.AddChild(spr);
            spr.Play("play");
            if (!spec.Loop)
                spr.AnimationFinished += () => { if (GodotObject.IsInstanceValid(spr)) spr.QueueFree(); };
            Log.Info($"[尊者特效] {role} 播放 {clip}（{spec.Frames.GetFrameCount("play")} 帧 @ {spec.Frames.GetAnimationSpeed("play")}fps）");
        }
        catch (Exception ex)
        {
            Log.Warn("[尊者特效] 播放失败（忽略，不影响战斗）: " + ex.Message);
        }
    }

    /// <summary>当前角色选中的皮肤 id（读 SkinSwitcher 的选择文件，按角色缓存一次）。</summary>
    private static readonly Dictionary<string, string> SkinCache = new(StringComparer.OrdinalIgnoreCase);

    private static string SkinOf(string role)
    {
        if (SkinCache.TryGetValue(role, out string? hit)) return hit ?? "";
        string v = "";
        try { v = GuSkinBridge.GetSelected(role) ?? ""; } catch { v = ""; }
        SkinCache[role] = v;
        return v;
    }

    private static FxSpec? Get(string role, string clip)
    {
        string skin = SkinOf(role);
        string key = role + "|" + skin + "|" + clip;
        if (Cache.TryGetValue(key, out FxSpec? hit)) return hit;

        FxSpec? spec = null;

        // ① 皮肤自带特效优先：mods\SkinSwitcher\data\skins\<skinId>\fx\<clip>\
        //    这样换皮肤（重启后）连特效一起换，才是完整的「皮肤带特效」。
        if (skin.Length > 0)
        {
            try
            {
                string dir = System.IO.Path.Combine(GuSkinBridge.DataDir, "skins", skin, "fx", clip);
                if (System.IO.Directory.Exists(dir)) spec = Build(dir);
                if (spec != null)
                    Log.Info($"[尊者特效] 皮肤 {skin} 自带 {clip}：{spec.Frames!.GetFrameCount("play")} 帧");
            }
            catch (Exception ex) { Log.Warn("[尊者特效] 皮肤特效读取失败 " + skin + "/" + clip + ": " + ex.Message); }
        }

        // ② 角色通用特效兜底：ZunzheFrames\<role>\fx\<clip>\
        if (spec == null)
        {
            try
            {
                string? root = Root();
                if (root != null)
                {
                    string dir = System.IO.Path.Combine(root, role, "fx", clip);
                    if (System.IO.Directory.Exists(dir))
                    {
                        spec = Build(dir);
                        if (spec != null)
                            Log.Info($"[尊者特效] 载入 {role}/{clip}：{spec.Frames!.GetFrameCount("play")} 帧");
                    }
                }
            }
            catch (Exception ex) { Log.Warn("[尊者特效] 载入失败 " + key + ": " + ex.Message); }
        }

        Cache[key] = spec;
        return spec;
    }

    private static FxSpec? Build(string dir)
    {
        var spec = new FxSpec();

        // ── meta.json ──
        string meta = System.IO.Path.Combine(dir, "meta.json");
        if (System.IO.File.Exists(meta))
        {
            try
            {
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(meta));
                JsonElement r = doc.RootElement;
                if (r.TryGetProperty("scale", out var v) && v.ValueKind == JsonValueKind.Number) spec.Scale = (float)v.GetDouble();
                if (r.TryGetProperty("x", out v) && v.ValueKind == JsonValueKind.Number) spec.X = (float)v.GetDouble();
                if (r.TryGetProperty("y", out v) && v.ValueKind == JsonValueKind.Number) spec.Y = (float)v.GetDouble();
                if (r.TryGetProperty("loop", out v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)) spec.Loop = v.GetBoolean();
                if (r.TryGetProperty("z", out v) && v.ValueKind == JsonValueKind.Number) spec.Z = v.GetInt32();
                int fps = 18;
                if (r.TryGetProperty("fps", out v) && v.ValueKind == JsonValueKind.Number) fps = Math.Max(1, v.GetInt32());
                spec.Frames = LoadFrames(dir, fps, spec.Loop);
                return spec.Frames == null ? null : spec;
            }
            catch (Exception ex) { Log.Warn("[尊者特效] meta.json 解析失败 " + meta + ": " + ex.Message); }
        }

        spec.Frames = LoadFrames(dir, 18, false);
        return spec.Frames == null ? null : spec;
    }

    private static SpriteFrames? LoadFrames(string dir, int fps, bool loop)
    {
        var files = new List<string>(System.IO.Directory.GetFiles(dir, "*.png"));
        if (files.Count == 0) return null;
        files.Sort(StringComparer.OrdinalIgnoreCase);   // 000/001/... 与 a_1/a_10/a_2 都能保持稳定顺序

        var sf = new SpriteFrames();
        if (sf.HasAnimation("play")) sf.RemoveAnimation("play");
        sf.AddAnimation("play");
        sf.SetAnimationSpeed("play", fps);
        sf.SetAnimationLoop("play", loop);

        int ok = 0;
        foreach (string f in files)
        {
            try
            {
                Image? img = Image.LoadFromFile(f);
                if (img == null) continue;
                sf.AddFrame("play", ImageTexture.CreateFromImage(img));
                ok++;
            }
            catch { /* 单帧坏了不影响整套 */ }
        }
        if (ok == 0) return null;
        return sf;
    }
}
