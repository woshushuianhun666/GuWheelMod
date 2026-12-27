// R294 蛊真人命中特效播放器：把 pck 里的 images/vfx/*.png 逐帧序列接进出牌。
// 素材：gamejoy.AI 烘焙的 36 帧透明序列（剑气 qidao_slash / 血神子 xueshenzi_hit），R293 已并进 GuWheelMod.pck
//      （每帧一对 images/vfx/<组>/<帧>.png.import + .godot/imported/<帧>.png-<md5>.ctex）。
// 平台不给设帧率：36 帧 ≈1.7~1.8s，取 20fps 最接近原速；有效窗口来自抽帧实测（首尾整帧透明的段位裁掉）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;

namespace GuWheelMod;

/// <summary>一套特效的参数：res 目录、帧名前缀、有效窗口（1 基、含端点）、播放速度、落点与缩放。</summary>
public sealed class GuVfxDef
{
    public string Key = "";
    public string ResPath = "";
    public string Stem = "";
    public int From = 1;
    public int To = 1;
    public float Fps = 20f;
    public Vector2 Offset = new(0f, -60f);
    public float Scale = 2.2f;
}

public static class GuVfxFx
{
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static readonly GuVfxDef JianQi = new()
    {
        Key = "剑气",
        ResPath = "res://images/vfx/qidao_slash/",
        Stem = "vfx_qidao_slash_",
        From = 4, To = 29,
        Offset = new Vector2(0f, -40f),
        Scale = 2.4f,
    };

    public static readonly GuVfxDef XueShenZi = new()
    {
        Key = "血神子",
        ResPath = "res://images/vfx/xueshenzi_hit/",
        Stem = "vfx_xueshenzi_hit_",
        From = 3, To = 23,
        Offset = new Vector2(0f, -60f),
        Scale = 2.6f,
    };

    private static readonly Dictionary<string, SpriteFrames?> FrameCache = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Logged = new(StringComparer.Ordinal);
    private static int _plays;

    /// <summary>启动自检：两条序列各探一次首帧，日志一眼能看出来「在包里 / 缺」。</summary>
    public static void LogAssetSummary()
    {
        foreach (var def in new[] { JianQi, XueShenZi })
        {
            var tex = LoadFrame(def, def.From);
            Log.Info($"[GuVfx] 素材自检 {def.Key} 窗口 {def.From}-{def.To} " +
                     $"首帧={(tex is null ? "缺" : tex.GetSize().ToString())} " +
                     $"路径={def.ResPath}{def.Stem}{def.From:00}.png");
        }
    }

    /// <summary>出牌前置：按卡号/卡名关键字认这两套特效，命中就在玩家视觉节点上放一次。</summary>
    public static void CardPlayPrefix(CardModel __instance)
    {
        try
        {
            var def = Match(__instance);
            if (def is null) return;
            var creature = __instance.Owner?.Creature;
            if (creature == null || creature.IsDead) return;
            var node = creature.GetCreatureNode();
            var visuals = node?.Visuals;
            if (visuals == null || !GodotObject.IsInstanceValid(visuals)) return;
            Play(visuals, def);
        }
        catch (Exception ex)
        {
            if (Logged.Add("prefix:" + ex.Message)) Log.Warn("[GuVfx] 出牌触发失败: " + ex.Message);
        }
    }

    public static GuVfxDef? Match(CardModel card)
    {
        string id = "", title = "";
        try { id = card.Id.Entry ?? ""; } catch { }
        try { title = card.Title ?? ""; } catch { }
        string all = (id + "|" + title + "|" + card.GetType().Name).ToLowerInvariant();

        if (all.Contains("xue_shen_zi") || all.Contains("xueshenzi") || title.Contains("血神子")) return XueShenZi;
        if (all.Contains("jian_qi") || all.Contains("jianqi") || title.Contains("剑气")) return JianQi;
        return null;
    }

    /// <summary>在给定视觉节点上播一次序列，播完自己 QueueFree。返回是否真的播了。</summary>
    public static bool Play(NCreatureVisuals visuals, GuVfxDef def)
    {
        try
        {
            var frames = BuildFrames(def);
            if (frames is null) return false;
            if (visuals.GetNodeOrNull<AnimatedSprite2D>("__GuVfxSprite") is { } old && GodotObject.IsInstanceValid(old))
                old.QueueFree();   // 上一发还没收掉：换掉，不叠绘

            var asp = new AnimatedSprite2D
            {
                Name = "__GuVfxSprite",
                SpriteFrames = frames,
                Centered = true,
                Position = def.Offset,
                Scale = new Vector2(def.Scale, def.Scale),
                ZIndex = 10,
                TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            };
            visuals.AddChild(asp);
            asp.Play("fx");
            asp.AnimationFinished += () =>
            {
                try { if (GodotObject.IsInstanceValid(asp)) asp.QueueFree(); } catch { }
            };
            _plays++;
            Log.Info($"[GuVfx] 播放 {def.Key} 帧 {def.From}-{def.To}（{frames.GetFrameCount("fx")} 帧 / {def.Fps:0}fps）" +
                     $" 落点={def.Offset} 缩放={def.Scale:0.0} 累计={_plays}");
            return true;
        }
        catch (Exception ex)
        {
            if (Logged.Add("play:" + ex.Message)) Log.Warn("[GuVfx] 播放失败: " + ex.Message);
            return false;
        }
    }

    private static SpriteFrames? BuildFrames(GuVfxDef def)
    {
        if (FrameCache.TryGetValue(def.Key, out var cached)) return cached;
        var sf = new SpriteFrames();
        sf.RemoveAnimation("default");
        sf.AddAnimation("fx");
        sf.SetAnimationSpeed("fx", 1f);
        sf.SetAnimationLoop("fx", false);
        int added = 0;
        for (int i = def.From; i <= def.To; i++)
        {
            var tex = LoadFrame(def, i);
            if (tex is null) continue;
            sf.AddFrame("fx", tex, 1f / def.Fps);
            added++;
        }
        if (added == 0)
        {
            Log.Warn($"[GuVfx] {def.Key} 一帧都没载到（{def.ResPath}），停用");
            FrameCache[def.Key] = null;
            return null;
        }
        Log.Info($"[GuVfx] {def.Key} 帧集就绪 {added} 帧（{def.From}-{def.To}）@ {def.Fps:0}fps");
        FrameCache[def.Key] = sf;
        return sf;
    }

    private static Texture2D? LoadFrame(GuVfxDef def, int index)
    {
        string path = $"{def.ResPath}{def.Stem}{index:00}.png";
        try
        {
            if (!ResourceLoader.Exists(path))
            {
                if (Logged.Add("missing:" + path)) Log.Warn($"[GuVfx] 帧不在包里：{path}");
                return null;
            }
            return ResourceLoader.Load<Texture2D>(path);
        }
        catch (Exception ex)
        {
            if (Logged.Add("load:" + path)) Log.Warn($"[GuVfx] 载帧失败 {path}: {ex.Message}");
            return null;
        }
    }
}

/// <summary>补丁载体：类名要在 ModEntry 的 Group1 白名单里，否则不会被装。</summary>
[HarmonyPatch(typeof(CardModel), "OnPlayWrapper")]
public static class GuVfxFxPlayPatch
{
    [HarmonyPrefix]
    private static void Prefix(CardModel __instance) => GuVfxFx.CardPlayPrefix(__instance);
}
