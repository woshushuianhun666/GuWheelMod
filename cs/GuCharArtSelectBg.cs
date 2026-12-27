// R758（2026-12-23）角色美术 8 槽位 · 挂点：选人界面整屏背景（selectbg）—— 这是第 4 个接通的槽。
//
// ── 挂点从哪来的（反编译本体，不是猜）──
//   CharacterModel.cs  L162
//       public string CharacterSelectBg => SceneHelper.GetScenePath("screens/char_select/char_select_bg_" + Id.Entry.ToLowerInvariant());
//     ← 注意返回的是 **string 场景路径**，不是 PackedScene，所以不能像 IconTexture 那样直接换纹理。
//   NCharacterSelectScreen.cs  L730 / L851
//       Control child = PreloadManager.Cache.GetScene(player.Character.CharacterSelectBg).Instantiate<Control>();
//       _bgContainer.AddChildSafely(child);
//     ← 真正的加载发生在 AssetCache.GetScene(string path)。
//
//   所以挂点选 **AssetCache.GetScene 的 Postfix**：
//   路径里含 `char_select_bg_<id>` 时，查该角色的 selectbg 槽；配了图就把返回值换成
//   我们运行时构造的 PackedScene（Control + 铺满的 TextureRect）。
//   这样既不用造 .tscn 文件、也不用重打 pck，更不动别人的 schema。
//
// ── 三个安全边界（照抄 GuCharArtIcon 的纪律）──
//   1. 没配 → 一次都不改，`__result` 保持本体场景。
//   2. 开关关着 → 同上。
//   3. 构造失败 / load 不到 → 打一次日志，返回 null 不动本体。
//   另外：结果按 path 缓存，同一角色反复切只会 Pack 一次。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuCharArtSelectBg
{
    private const string LogTag = "[角色美术·选人背景] ";
    private const string IconScheme = "icon:";
    private const string FileScheme = "file:";

    private static readonly Dictionary<string, Texture2D?> TexCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, PackedScene?> SceneCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Warned = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>三种协议（res:// / icon: / file:）统一加载成 Texture2D。</summary>
    internal static Texture2D? LoadTex(string? res)
    {
        if (string.IsNullOrEmpty(res)) return null;
        if (TexCache.TryGetValue(res!, out Texture2D? cached)) return cached;

        Texture2D? tex = null;
        try
        {
            if (res!.StartsWith(IconScheme, StringComparison.Ordinal) || res.StartsWith(FileScheme, StringComparison.Ordinal))
            {
                // 按实际前缀长度切，别依赖 "icon:" 与 "file:" 恰好都是 5 个字符（改 scheme 名就会错位）
                int colon = res.IndexOf(':');
                string body = colon >= 0 ? res.Substring(colon + 1) : res;
                string fp = body;
                if (!Path.IsPathRooted(fp))
                {
                    fp = Path.Combine(
                        Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".",
                        "mods", "GuWheelMod", "char_icons", body);
                }
                if (File.Exists(fp))
                {
                    Image? img = Image.LoadFromFile(fp);
                    if (img != null) tex = ImageTexture.CreateFromImage(img);
                }
                else if (Warned.Add(res)) GD.PrintErr(LogTag + "文件不存在：" + fp);
            }
            else if (ResourceLoader.Exists(res))
            {
                tex = GD.Load<Texture2D>(res);
            }
        }
        catch (Exception e)
        {
            if (Warned.Add(res)) GD.PrintErr(LogTag + "load 失败 " + res + "：" + e.Message);
        }

        if (tex == null && Warned.Add(res))
            GD.PrintErr(LogTag + "找不到图，沿用本体背景：" + res);

        TexCache[res] = tex;
        return tex;
    }

    /// <summary>
    /// 运行时构造「铺满 + 等比裁切」的背景场景。用 <c>PackedScene.Pack</c>，
    /// 不需要 .tscn 文件，也不需要 pck。
    /// </summary>
    internal static PackedScene? Build(string? res)
    {
        if (string.IsNullOrEmpty(res)) return null;
        if (SceneCache.TryGetValue(res!, out PackedScene? cached)) return cached;

        PackedScene? ps = null;
        try
        {
            Texture2D? tex = LoadTex(res);
            if (tex != null)
            {
                var root = new Control { Name = "GuSelectBg" };
                root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                root.MouseFilter = Control.MouseFilterEnum.Ignore;

                var tr = new TextureRect
                {
                    Name = "Img",
                    Texture = tex,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                };
                tr.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                tr.MouseFilter = Control.MouseFilterEnum.Ignore;

                root.AddChild(tr);
                tr.Owner = root;          // ← 不设 Owner，Pack 出来不含子节点
                // ★Godot 4 C#：Pack 是**实例方法**（不是静态），要先 new 一个 PackedScene
                var packer = new PackedScene();
                Error err = packer.Pack(root);
                if (err == Error.Ok && packer.CanInstantiate()) ps = packer;
                else GD.PrintErr(LogTag + "Pack 失败：" + err);
                root.QueueFree();         // 包完立刻销毁临时节点
                if (ps != null) GD.Print(LogTag + "已构造背景场景 " + res);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "构造场景失败：" + e.Message);
        }

        SceneCache[res!] = ps;
        return ps;
    }

    /// <summary>丢掉缓存（改完 json 热重载用）。</summary>
    internal static void Invalidate()
    {
        TexCache.Clear();
        SceneCache.Clear();
        Warned.Clear();
    }
}

/// <summary>
/// 接管 <c>AssetCache.GetScene("…/char_select_bg_&lt;id&gt;.tscn")</c>：
/// 若该角色在 guwheel_char_art.json 里配了 selectbg，返回我们自己 Pack 的背景场景。
/// </summary>
[HarmonyPatch(typeof(AssetCache), nameof(AssetCache.GetScene))]
internal static class GuCharArtSelectBgPatch
{
    private const string LogTag = "[角色美术·选人背景] ";
    private const string Marker = "char_select_bg_";

    private static bool _logged;

    private static void Postfix(string path, ref PackedScene __result)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return;

            int i = path.LastIndexOf(Marker, StringComparison.Ordinal);
            if (i < 0) return;   // 不是选人背景，一行不做

            if (!GuModSettings.GetBool(GuModSettings.CharArtSelectBgKey, true)) return;

            string id = path.Substring(i + Marker.Length);
            if (id.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
                id = id.Substring(0, id.Length - 5);
            if (id.Length == 0) return;

            string? res = GuCharArt.TryGet(id, GuCharArt.SkinOf(id), GuCharArt.SlotSelectBg);
            if (string.IsNullOrEmpty(res)) return;

            PackedScene? ps = GuCharArtSelectBg.Build(res);
            if (ps is null) return;

            __result = ps;
            if (!_logged)
            {
                _logged = true;
                GD.Print(LogTag + "已接管选人背景 " + id + " → " + res);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "出错（沿用本体背景）：" + e.Message);
        }
    }
}
