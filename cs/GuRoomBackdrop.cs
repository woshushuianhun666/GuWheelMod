// R648（2026-12-22）场景背景切换器：战斗 / 商店 / 宝箱（休息处沿用 GuRestBackdrop）。
//
// ── 用户口径 ──
//   「我们的模组皮肤切换器要实现这个程序里的所有美术资源和动画切换匹配的功能，
//     包括战斗背景切换还有商店背景切换还有事件背景，宝箱等等背景切换。
//     我们MOD配置设置里也加入这个皮肤切换器的所有功能。」
//
// ── 实测结构（本体 pck scenes/rooms/*.tscn + 反编译件 src/Core/Nodes/Rooms/*.cs）──
//   · 战斗 NCombatRoom（_Ready L349）：BgContainer 在 CombatSceneContainer 下，
//     原版背景由 SetUpBackground() **战斗开始之后**才 AddChild（NCombatRoom.cs:444-452），
//     时序晚于 _Ready ⇒ 只插自己的图不够，必须同时把后进来的原版背景藏掉（ChildEnteredTree）。
//     另外 BgContainer 是 anchors_preset=8 的居中 Control，size 不是全屏，
//     往里塞 FullRect 子节点会变成 46px 宽的一条 ⇒ 战斗/商店/宝箱的图一律挂到**房间根节点**
//     （根是 anchors_preset=15 全屏 Control），尺寸才正确。
//   · 商店 NMerchantRoom（NStandardMerchantRoom 继承，_Ready 先 base._Ready()）：
//     SceneContainer/BgContainer 里只有商人 SpineSprite + 火堆粒子，本身没有背景图
//     ⇒ 根节点第 0 层插一张图即可，**不隐藏任何东西**，商人照旧画在图上。
//   · 宝箱 NTreasureRoom（_Ready L208）：根下第一个子节点是全屏黑 ColorRect，Chest 在其上
//     ⇒ 插到 index 1：图盖住黑底，宝箱仍在上层。
//   · 事件 NEventRoom：根下只有 EventContainer（事件自己的场景自带整屏背景），盖层会被它整个挡住，
//     所以事件背景**不走盖层**，走 SkinSwitcher 的 kind=overlay 按 res://images/events/*.png 逐张替换。
//
// ── 安全边界 ──
//   只在 _Ready 的 Postfix 里加一个 TextureRect（MouseFilter=Ignore），不改节点树已有结构、
//   不改数值、不读模型，整段 try/catch；配置 mode=off 时一行都不执行。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>房间背景盖层：战斗 / 商店 / 宝箱。图池与休息处共用 GuRestBackdrop.SceneNames。</summary>
internal static class GuRoomBackdrop
{
    internal const string Battle = "battle";
    internal const string Shop = "shop";
    internal const string Treasure = "treasure";
    internal const string Event = "event";

    /// <summary>每个类别独立的轮换游标（-1 = 还没走过）。</summary>
    private static readonly Dictionary<string, int> Cursor = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>顺时针轮换用的全局序号：让不同房间之间也尽量不撞同一张图。</summary>
    private static int _globalCursor;

    internal static string Mode(string kind) => GuModSettings.BdMode(kind);

    internal static bool Enabled(string kind) =>
        !string.Equals(Mode(kind), "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>取该类别本轮要用的图（fixed=fixed_first 固定第一张；rotate=依次轮换）。</summary>
    internal static string? Pick(string kind)
    {
        var scenes = GuRestBackdrop.SceneNames;
        if (scenes.Length == 0) return null;

        string mode = Mode(kind);
        if (string.Equals(mode, "fixed", StringComparison.OrdinalIgnoreCase))
        {
            string first = GuRestBackdrop.PoolDir + "/" + scenes[0];
            return CanLoad(first) ? first : null;
        }

        if (!Cursor.TryGetValue(kind, out int c)) c = _globalCursor;
        for (int i = 0; i < scenes.Length; i++)
        {
            c = (c + 1) % scenes.Length;
            string path = GuRestBackdrop.PoolDir + "/" + scenes[c];
            if (!CanLoad(path)) continue;
            Cursor[kind] = c;
            _globalCursor = c;
            return path;
        }
        return null;
    }

    internal static bool CanLoad(string? res)
    {
        if (string.IsNullOrEmpty(res)) return false;
        try { return GD.Load<Texture2D>(res!) is not null; }
        catch { return false; }
    }

    /// <summary>
    /// 往房间根节点插一张全屏背景图。
    /// </summary>
    /// <param name="room">房间根 Control（NCombatRoom / NMerchantRoom / NTreasureRoom）。</param>
    /// <param name="kind">类别键。</param>
    /// <param name="insertIndex">插到第几层（战斗/商店 0；宝箱 1，让图盖住黑 ColorRect 又在宝箱下面）。</param>
    /// <param name="hideNodePath">要隐藏的原版背景节点路径（战斗传 BgContainer 下的 Background 容器名，可空）。</param>
    internal static void Apply(Control room, string kind, int insertIndex, string? bgContainerPath = null)
    {
        if (room is null || !GodotObject.IsInstanceValid(room)) return;
        if (!Enabled(kind)) return;

        string nodeName = "GuBackdrop_" + kind;
        if (room.GetNodeOrNull<Control>(nodeName) is not null) return;   // 已经铺过

        string? res = Pick(kind);
        if (res is null)
        {
            GD.PrintErr("[场景背景] " + kind + "：图池里没有可加载的图，保持原版背景");
            return;
        }

        var tex = LoadTex(res);
        if (tex is null) return;

        var rect = new TextureRect
        {
            Name = nodeName,
            Texture = tex,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        room.AddChild(rect);
        int idx = Math.Clamp(insertIndex, 0, Math.Max(0, room.GetChildCount() - 1));
        room.MoveChild(rect, idx);

        // 战斗：原版背景晚于本补丁加入，已加的要藏、后加的也要藏
        if (!string.IsNullOrEmpty(bgContainerPath))
        {
            var bgc = room.GetNodeOrNull<Control>(bgContainerPath!);
            if (bgc is not null) HideAllIn(bgc);
        }

        GD.Print("[场景背景] " + kind + " = " + res + "（插入第 " + idx + " 层）");
    }

    /// <summary>把容器里现有子节点全置不可见，并挂上监听把后加入的也藏掉。</summary>
    private static void HideAllIn(Control container)
    {
        foreach (Node child in container.GetChildren())
            if (child is Control c) c.Visible = false;

        try
        {
            string ownerName = container.Name.ToString();
            container.ChildEnteredTree += (Node n) =>
            {
                try
                {
                    if (!GodotObject.IsInstanceValid(n)) return;
                    if (n is Control c && c.Name.ToString() != "GuBackdrop_battle") c.Visible = false;
                }
                catch { /* 场景树正在拆，忽略 */ }
            };
        }
        catch (Exception e)
        {
            GD.PrintErr("[场景背景] 监听 " + container.Name + " 失败：" + e.Message);
        }
    }

    /// <summary>
    /// ★R756：把事件房自带的背景节点压淡（只压背景，不碰按钮与文字）。
    /// 事件场景由不同事件各写各的，节点名不统一，所以按名字关键字递归找（深度 ≤ 4）：
    /// 命中 bg / background / backdrop 且是 CanvasItem 的才动。一个都没命中也安全——只是看不到效果。
    /// </summary>
    internal static void DimEventBackdrop(Control room, float alpha)
    {
        if (room is null || !GodotObject.IsInstanceValid(room)) return;

        int dimmed = 0;
        var q = new Queue<(Node node, int depth)>();
        q.Enqueue((room, 0));
        while (q.Count > 0)
        {
            var (node, depth) = q.Dequeue();
            if (depth > 4) continue;

            foreach (Node child in node.GetChildren())
            {
                if (!GodotObject.IsInstanceValid(child)) continue;

                string n = child.Name.ToString().ToLowerInvariant();
                bool looksBackdrop = n.Contains("background") || n.Contains("backdrop")
                                     || n == "bg" || n.StartsWith("bg_") || n.EndsWith("_bg");
                if (looksBackdrop && child is CanvasItem ci)
                {
                    var c = ci.Modulate;
                    ci.Modulate = new Color(c.R, c.G, c.B, alpha);
                    dimmed++;
                }
                q.Enqueue((child, depth + 1));
            }
        }

        GD.Print("[场景背景] event：自带背景压淡 " + dimmed + " 个节点到 " + (int)(alpha * 100) + "%");
    }

    private static Texture2D? LoadTex(string res)
    {
        try { return GD.Load<Texture2D>(res); }
        catch (Exception e)
        {
            GD.PrintErr("[场景背景] 载入失败: " + res + " -> " + e.Message);
            return null;
        }
    }
}

// ── 补丁：商店 / 宝箱 / 事件 各铺一张底图 ─────────────────────
//
// ★战斗背景**不在本文件**：战斗早就有专门的 GuBattleBackdrop（R176，五域静图按幕轮换 +
//   年轮视频 + BGM 压制，挂 NCombatRoom.SetUpBackground 的 Postfix），
//   本文件只负责它没覆盖到的商店与宝箱；战斗侧的启停由 GuBattleBackdrop.Attach 读 bd_battle 决定。

/// <summary>商店房间：根第 0 层铺图，不动商人与火堆。</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom), "_Ready", new Type[0])]
internal static class GuShopBackdropPatch
{
    [HarmonyPostfix]
    private static void AfterReady(MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom __instance)
    {
        try
        {
            GuRoomBackdrop.Apply(__instance, GuRoomBackdrop.Shop, 0);
        }
        catch (Exception e)
        {
            GD.PrintErr("[场景背景] 商店铺图失败: " + e.Message);
        }
    }
}

/// <summary>宝箱房间：根第 1 层铺图（0 层是原版全屏黑 ColorRect）。</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Rooms.NTreasureRoom), "_Ready", new Type[0])]
internal static class GuTreasureBackdropPatch
{
    [HarmonyPostfix]
    private static void AfterReady(MegaCrit.Sts2.Core.Nodes.Rooms.NTreasureRoom __instance)
    {
        try
        {
            GuRoomBackdrop.Apply(__instance, GuRoomBackdrop.Treasure, 1);
        }
        catch (Exception e)
        {
            GD.PrintErr("[场景背景] 宝箱铺图失败: " + e.Message);
        }
    }
}

/// <summary>
/// 事件房间（★R756 新增）：事件场景自带整屏背景，直接盖层会把它和文字一起挡掉。
/// 做法是「垫底 + 压淡」：我们的图放最底层，事件自带的背景节点 alpha 压到 25%，
/// 于是仙窍图成为主视觉、文字与选项照旧可读。找不到背景节点就只垫底，不做任何破坏性改动。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom), "_Ready", new Type[0])]
internal static class GuEventBackdropPatch
{
    [HarmonyPostfix]
    private static void AfterReady(MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom __instance)
    {
        try
        {
            GuRoomBackdrop.Apply(__instance, GuRoomBackdrop.Event, 0);
            GuRoomBackdrop.DimEventBackdrop(__instance, 0.25f);
        }
        catch (Exception e)
        {
            GD.PrintErr("[场景背景] 事件铺图失败: " + e.Message);
        }
    }
}
