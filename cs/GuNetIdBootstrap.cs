// 启动钩子：等 net ID 表就绪后，替第三方模组补注册它们的自定义 SavedProperty 键。
//
// ★★2026-11-30 第46轮。为什么需要延迟：
//   `ModelIdSerializationCache` 的两张私有映射表在 `ModelIdSerializationCache.Init()`
//   （OneTimeInitialization.cs:82，紧跟 `ModelDb.Init()` 之后）才建立。
//   模组 Initialize 早于它运行，此时 `_propertyNameToNetIdMap` 还是 null ⇒ 反射取到 null，
//   注册会静默失败。所以挂一个 Node 到场景树，逐帧重试，注册成功即自拆。
//
// 解决的问题（日志实证 godot.log:2345）：
//   `System.ArgumentException: SavedProperty name MultiEnchantmentMergedStackAmounts
//      could not be mapped to any net ID!`
//   → 动作收尾算校验和时抛异常 → ActionExecutor 把动作置无效
//   → **战斗结束不了、房间前进不了、控制台也打不开**（动作队列整条死掉）。
#nullable enable
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>挂一个轻量节点，逐帧尝试补注册第三方键，成功即自拆。</summary>
internal static class GuNetIdBootstrap
{
    internal static void Attach()
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root is null)
            {
                GD.PrintErr("[蛊界网络] 无场景树，改为立即尝试注册");
                GuNetIdRegistrar.RegisterKnownThirdPartyKeys();
                return;
            }
            var probe = new GuNetIdProbe();
            probe.Name = "GuNetIdProbe";
            tree.Root.CallDeferred(Node.MethodName.AddChild, probe);
            GD.Print("[蛊界网络] 第三方键注册钩子已挂载（等待 net ID 表就绪）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界网络] 注册钩子挂载失败: " + e.Message); }
    }
}

/// <summary>逐帧探测 net ID 表是否就绪；就绪即补注册并自我移除。</summary>
public sealed partial class GuNetIdProbe : Node
{
    private int _frames;

    public override void _Process(double delta)
    {
        _frames++;
        try
        {
            // ★必须确认**全部**第三方键都注册好（第46轮只查了一个，
            //   结果 MultiEnchantmentOrderData 漏网，进游戏照样出不了牌）。
            if (!GuNetIdRegistrar.AllThirdPartyReady())
                GuNetIdRegistrar.RegisterKnownThirdPartyKeys();

            if (GuNetIdRegistrar.AllThirdPartyReady())
            {
                GD.Print("[蛊界网络] 全部第三方键注册成功（第 " + _frames + " 帧，共 "
                         + GuNetIdRegistrar.ThirdPartyKeys.Length + " 个）");
                QueueFree();
                return;
            }
            if (_frames > 600)   // 约 10 秒兜底
            {
                GD.PrintErr("[蛊界网络] 注册探测超时（600 帧），仍有第三方键缺失");
                QueueFree();
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界网络] 注册探测异常: " + e.Message);
            QueueFree();
        }
    }
}