// ★R1126（2026-12-27）：把 SkinSwitcher 的**真面板**（选人界面那个皮肤切换器）挂到我们这里来。
//
// ── 用户口径 ──
//   「我的意思是MOD配置设置里拥有皮肤切换器的所有功能，就是选角色界面的那个皮肤切换器，
//     你不会直接把选人界面的皮肤切换器也挂载到MOD配置设置里吗」
//   「你在杀戮尖塔2游戏本体的设置里，也加载我们皮肤切换器的所有功能」
//
// ── 为什么用反射而不是引用 dll ──
//   引用 SkinSwitcher.dll 会把两个模组的版本绑死（它一升级我们编不过）。
//   所以这里只按**类型名**从已加载的程序集里取控件，取不到就老实说「没装」：
//   皮肤面板本身还是它自己那份实现（SkinSwitcher.UI.SkinPanelHost），我们只负责把它挂起来。
//
// ── 挂在哪 ──
//   场景树根下的独立 CanvasLayer（Layer=128，压在 RitsuLib 设置页之上）。
//   面板自带拖动标题条 + 折叠，鼠标过滤器是 Ignore（空白处点击穿透），所以设置页照常能操作。
//   ★同一个游戏进程里不会再挂第二个（有 Marker + 节点名双重守卫）。

using System;
using System.Reflection;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSkinPanelMount
{
    internal const string LayerName = "GuSkinPanelLayer";
    private const string HostName = "GuSkinPanelHost";
    private const string SkinSwitcherAssembly = "SkinSwitcher";
    private const string PanelTypeName = "SkinSwitcher.UI.SkinPanelHost";

    /// <summary>SkinSwitcher 在不在（不在就别假装能开）。</summary>
    internal static bool Available()
    {
        try { return FindPanelType() != null; } catch { return false; }
    }

    private static Type? FindPanelType()
    {
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? n = asm.GetName().Name;
            if (n != SkinSwitcherAssembly && n != "SkinSwitcher") continue;
            Type? t = asm.GetType(PanelTypeName, false);
            if (t != null) return t;
        }
        return null;
    }

    private static Node? Root()
    {
        try { return (Engine.GetMainLoop() as SceneTree)?.Root; } catch { return null; }
    }

    internal static bool Opened()
    {
        Node? root = Root();
        return root != null && root.HasNode(LayerName);
    }

    /// <summary>打开：造一个它自己的 SkinPanelHost 实例，挂到根层。返回给玩家的回显文字。</summary>
    internal static string Open()
    {
        Node? root = Root();
        if (root == null) return "找不到场景树根（不在游戏内？）";
        if (root.HasNode(LayerName)) return "已经开着了（看屏幕上方那条折叠条）";

        Type? t = FindPanelType();
        if (t == null) return "没找到 SkinSwitcher.dll —— 皮肤切换器模组没装或还没被加载";

        try
        {
            var layer = new CanvasLayer { Name = LayerName };
            layer.Layer = 128;
            root.AddChild(layer);

            object? inst = Activator.CreateInstance(t);
            if (inst is not Node host)
            {
                layer.QueueFree();
                return "建面板实例失败（类型不是 Node）";
            }
            host.Name = HostName;
            layer.AddChild(host);
            TryExpand(host);

            GD.Print("[蛊界] 已挂载 SkinSwitcher 真面板（与选人界面同一个控件）");
            return "已打开皮肤切换器面板（与选人界面同一个），拖动标题条可移动，点标题可折叠";
        }
        catch (Exception e)
        {
            try { root.GetNode(LayerName)?.QueueFree(); } catch { /* 忽略 */ }
            GD.PrintErr("[蛊界] 挂载皮肤切换器面板失败: " + e);
            return "打开失败：" + e.Message;
        }
    }

    /// <summary>关闭：撤掉我们挂在根层的那一层，不动 SkinSwitcher 自己的任何节点。</summary>
    internal static string Close()
    {
        Node? root = Root();
        if (root == null) return "找不到场景树根";
        Node? layer = root.GetNodeOrNull(LayerName);
        if (layer == null) return "面板没开着";
        layer.QueueFree();
        GD.Print("[蛊界] 已撤掉皮肤切换器面板");
        return "已关闭";
    }

    internal static string Toggle() => Opened() ? Close() : Open();

    /// <summary>
    /// 面板默认是折叠态（只有一条标题条）。这里反射点一下它的标题按钮把它展开，
    /// 免得玩家开了面板还看不到内容。取不到字段就保持折叠，不算失败。
    /// </summary>
    private static void TryExpand(Node host)
    {
        try
        {
            FieldInfo? f = host.GetType().GetField("_toggleLabel", BindingFlags.Instance | BindingFlags.NonPublic);
            if (f?.GetValue(host) is BaseButton b && GodotObject.IsInstanceValid(b))
                b.EmitSignal(BaseButton.SignalName.Pressed);
            else
                GD.Print("[蛊界] 面板已挂载，但展开按钮没找到（保持折叠，点标题条即可展开）");
        }
        catch (Exception e)
        {
            GD.Print("[蛊界] 展开面板失败（不影响使用）: " + e.Message);
        }
    }
}
