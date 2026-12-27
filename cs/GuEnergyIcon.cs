using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 能量图标槽（<see cref="GuCharArt.SlotEnergyIcon"/>）。
///
/// <para>本体没有"能量图标属性"这种东西 —— <c>NEnergyCounter</c> 里只有 <c>Label</c>、
/// <c>%Layers</c>、<c>%RotationLayers</c>、两个粒子容器，没有任何 Texture 字段。
/// 所以这个槽只能走"进场景后遍历节点、把 TextureRect / Sprite2D 的贴图换掉"这条路。</para>
///
/// <para>默认关，原因有二：① <c>%Layers</c> 里到底是几层、每层是什么（光晕 / 环 / 底片）只有实机才知道；
/// ② 我们的立绘形状和能量球不一样，换上可能很难看。所以第一次开的时候会把节点树打到日志里，
/// 拿着日志就能判断该换哪一层、或者这槽根本不值得做。</para>
/// </summary>
internal static class GuEnergyIcon
{
    private const string LogTag = "[角色美术·能量图标] ";
    private const int MaxDepth = 4;

    private static readonly Dictionary<string, Texture2D?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Warned = new(StringComparer.OrdinalIgnoreCase);

    internal static bool Enabled => GuModSettings.GetBool(GuModSettings.CharArtEnergyIconKey, false);

    /// <summary>接管一个能量计数器。命中返回换掉的节点数。</summary>
    internal static int TryApply(Node? counter, string? idEntry)
    {
        if (!Enabled) return 0;
        if (counter == null || !GodotObject.IsInstanceValid(counter)) return 0;

        string role = GuCharArt.NormalizeRoleKey(idEntry);
        if (role.Length == 0) return 0;

        Texture2D? tex = Resolve(role);
        if (tex == null) return 0;

        // 第一次开的时候把节点树打出来 —— 这槽没法靠读代码判断该换哪一层，只能实机看
        if (Warned.Add("dump:" + role))
            Dump(counter, 0);

        // 本体 tscn 结构（R785 读 gameproj/scenes/combat/energy_counters/*.tscn 确认，不再是猜）：
        //   Layers
        //   ├─ Layer1            (TextureRect, 静止, orb_layer_1)
        //   ├─ RotationLayers
        //   │   ├─ Layer2        (TextureRect, 旋转, orb_layer_2)
        //   │   └─ Layer3        (TextureRect, 旋转, orb_layer_3)
        //   ├─ Layer4            (TextureRect, 静止, orb_layer_4)
        //   └─ Layer5            (TextureRect, 静止, orb_layer_5)
        // 之前递归把所有层都换成同一张图 → 五重叠加，一定糊。
        // 正确做法：只换最底层 Layer1，压成半透明当染色，上面四层（含两圈旋转）保持本体。
        int replaced = 0;
        Control? layers = counter.GetNodeOrNull<Control>("%Layers");
        if (layers != null) replaced += TintMainLayer(layers, tex);

        if (replaced > 0 && Warned.Add("apply:" + role))
            GD.Print(LogTag + role + " 换掉 " + replaced + " 个贴图节点（" + tex.GetWidth() + "×" + tex.GetHeight() + "）");

        return replaced;
    }

    /// <summary>
    /// 只给最底层 Layer1 换图并压成半透明染色。上面 4 层保持本体，
    /// 能量球还是本体的立体结构，只是主色换成了角色主题色。
    /// </summary>
    private static int TintMainLayer(Node layers, Texture2D tex)
    {
        int n = 0;
        foreach (Node child in layers.GetChildren())
        {
            if (child is TextureRect tr && tr.Name.ToString() == "Layer1")
            {
                tr.Texture = tex;
                tr.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
                tr.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
                tr.Modulate = new Color(1f, 1f, 1f, 0.62f);
                n++;
            }
        }
        return n;
    }

    private static int ReplaceIn(Node root, Texture2D tex)
    {
        int n = 0;
        foreach (Node child in root.GetChildren())
        {
            try
            {
                if (child is TextureRect tr)
                {
                    tr.Texture = tex;
                    tr.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
                    tr.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
                    n++;
                }
                else if (child is Sprite2D sp)
                {
                    sp.Texture = tex;
                    n++;
                }
            }
            catch (Exception e)
            {
                if (Warned.Add("node:" + child.Name)) GD.PrintErr(LogTag + "换 " + child.Name + " 失败：" + e.Message);
            }
            n += ReplaceIn(child, tex);
        }
        return n;
    }

    /// <summary>把整棵节点树打成一行行日志（一次性）。看类型、名字、当前贴图尺寸。</summary>
    private static void Dump(Node node, int depth)
    {
        if (depth > MaxDepth) return;
        try
        {
            foreach (Node child in node.GetChildren())
            {
                string extra = child switch
                {
                    TextureRect tr => " texture=" + (tr.Texture is Texture2D t1 ? t1.GetWidth() + "×" + t1.GetHeight() : "null")
                                      + " expand=" + tr.ExpandMode + " stretch=" + tr.StretchMode,
                    Sprite2D sp2 => " texture=" + (sp2.Texture is Texture2D t2 ? t2.GetWidth() + "×" + t2.GetHeight() : "null"),
                    _ => "",
                };
                GD.Print(LogTag + new string('·', depth) + " [" + depth + "] " + child.GetClass()
                         + " name=" + child.Name + extra);
                Dump(child, depth + 1);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "dump 失败：" + e.Message);
        }
    }

    /// <summary>json 的 energyicon 槽 → <c>icon:</c> / <c>file:</c> / <c>res://</c> 三前缀加载。</summary>
    private static Texture2D? Resolve(string role)
    {
        string? p = GuCharArt.TryGet(role, GuCharArt.SkinOf(role), GuCharArt.SlotEnergyIcon);
        if (string.IsNullOrEmpty(p)) return null;
        p = GuCharArt.Normalize(p);
        if (Cache.TryGetValue(p, out Texture2D? cached)) return cached;

        Texture2D? tex = null;
        try
        {
            if (p.StartsWith("res://", StringComparison.Ordinal))
            {
                if (ResourceLoader.Exists(p)) tex = GD.Load<Texture2D>(p);
            }
            else
            {
                // 按实际前缀切，不写死 5（"icon:" / "file:" 都恰好 5 字符只是巧合）
                int sc = p.IndexOf(':');
                string body = sc >= 0 ? p.Substring(sc + 1) : p;
                string fp = p.StartsWith("icon:", StringComparison.Ordinal)
                    ? Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "mods", "GuWheelMod", "char_icons", body)
                    : p.StartsWith("file:", StringComparison.Ordinal) ? body : p;

                if (File.Exists(fp))
                {
                    Image? img = Image.LoadFromFile(fp);
                    if (img != null) tex = ImageTexture.CreateFromImage(img);
                }
                else if (Warned.Add(p))
                {
                    GD.PrintErr(LogTag + "文件不存在：" + fp);
                }
            }
        }
        catch (Exception e)
        {
            if (Warned.Add("load:" + p)) GD.PrintErr(LogTag + "加载失败 " + p + "：" + e.Message);
        }

        Cache[p] = tex;
        return tex;
    }

    internal static void Invalidate()
    {
        Cache.Clear();
        Warned.Clear();
    }
}

/// <summary>
/// 能量计数器进场景后接管：<c>NEnergyCounter._Ready</c> 里刚 GetNode 完，节点树已成形。
/// <c>_player</c> 是 private，用 Harmony 字段引用读。
/// </summary>
[HarmonyPatch(typeof(NEnergyCounter), "_Ready")]
internal static class GuEnergyIconPatch
{
    private static readonly AccessTools.FieldRef<NEnergyCounter, Player> PlayerRef =
        AccessTools.FieldRefAccess<NEnergyCounter, Player>("_player");

    private static void Postfix(NEnergyCounter __instance)
    {
        try
        {
            if (__instance == null) return;
            Player? p = PlayerRef(__instance);
            GuEnergyIcon.TryApply(__instance, p?.Character?.Id.Entry);
        }
        catch (Exception e)
        {
            GD.PrintErr("[角色美术·能量图标] 补丁异常（已忽略）：" + e.Message);
        }
    }
}
