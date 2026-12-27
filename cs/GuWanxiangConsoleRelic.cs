// 蛊界万象·控制台 遗物（R1027）
//
// 【为什么要有这件遗物】
//   用户口径：「不是有蛊界万象控制台这个遗物，你倒是给我发放这个遗物啊」。
//   实际现状：GuWanxiang 是独立模组，面板靠 F1 开合，**它自己没注册任何遗物**；
//   我方 1999 条遗物里也只有「蛊界配置台」这一件面板类遗物。所以玩家在遗物栏里
//   找不到任何能点开万象控制台的东西——本类就是补这个缺口。
//
// 【怎么打开】
//   优先反射调 GuWanxiang.UI.WanxiangPanel 的静态 Instance/Current + SetOpen，
//   拿到面板就真开；拿不到（模组没装/面板还没建）就退化为日志提示「按 F1」，
//   绝不抛异常——遗物点击链一旦抛异常会连带整条遗物栏输入失效（第 22/37 轮坑）。
//
// 【美术】
//   复用已随包发布的 gu_config_relic 图标，不新增贴图、不重导导入缓存。
#nullable enable
using System;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 蛊界万象·控制台：开局自带，左键或右键点击打开 <c>GuWanxiang</c> 的万象面板。
/// </summary>
public sealed class GuWanxiangConsoleRelic : RelicModel
{
    /// <summary>
    /// R1028：把遗物补到玩家身上（幂等，已持有直接返回）。
    ///
    /// 【为什么要这条通道】
    ///   StarterRelicTypes 只在**开局组建初始遗物**时生效，老存档/已进行中的局面拿不到。
    ///   用户连着两轮催「你倒是给我发放这个遗物」，所以补一条任意房间都能落地的幂等补发：
    ///   进房间（AfterRoomEntered）与走本心岔（ApplySelf）各调一次，谁先到谁发。
    /// </summary>
    internal static void EnsureGranted(IRunState? runState)
    {
        try
        {
            Player? me = runState is null ? null : LocalContext.GetMe(runState);
            if (me is null) return;

            var id = ModelDb.GetId(typeof(GuWanxiangConsoleRelic));
            if (me.GetRelicById(id) is not null) return;   // 已有，不重复发

            var proto = ModelDb.Relic<GuWanxiangConsoleRelic>();
            if (proto is null) { GD.PrintErr("[万象遗物] 取不到遗物原型，未发放。"); return; }

            _ = RelicCmd.Obtain(proto.ToMutable(), me);
            GD.Print("[万象遗物] 已发放「蛊界万象·控制台」到遗物栏。");
        }
        catch (Exception e)
        {
            GD.PrintErr("[万象遗物] 补发遗物失败（不影响存档）: " + e.GetType().Name + " " + e.Message);
        }
    }
    public override RelicRarity Rarity => RelicRarity.Starter;

    /// <summary>复用配置台图标，避免为一件遗物再补新美术。</summary>
    protected override string IconBaseName => "gu_config_relic";

    public override bool ShowCounter => false;

    // ── 打开万象面板（纯反射，跨程序集，失败静默）──

    private const string PanelTypeName = "GuWanxiang.UI.WanxiangPanel";
    private const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags AnyInst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    internal static void TogglePanel(Node? holder)
    {
        try
        {
            Type? panel = FindPanelType();
            if (panel is null)
            {
                GD.Print("[万象遗物] 未找到 GuWanxiang 面板类型（该模组可能没装或没加载），请按 F1 手动打开。");
                return;
            }

            object? inst = GetPanelInstance(panel);
            if (inst is null)
            {
                // 面板懒加载：先催它挂到 root 上（静态方法名按 GuWanxiang 现版本：EnsureAttached / TryAttachToRoot）
                InvokeStaticNoArg(panel, "EnsureAttached");
                InvokeStaticNoArg(panel, "TryAttachToRoot");
                inst = GetPanelInstance(panel);
            }

            if (inst is null)
            {
                GD.Print("[万象遗物] 万象面板尚未创建，请按 F1 打开。");
                return;
            }

            bool open = ReadIsOpen(panel, inst);

            var setOpen = panel.GetMethod("SetOpen", AnyInst, null, new[] { typeof(bool) }, null);
            if (setOpen is not null)
            {
                setOpen.Invoke(inst, new object[] { !open });
                GD.Print("[万象遗物] 万象面板 " + (open ? "已关闭" : "已打开") + "。");
                return;
            }

            // 退路：面板带 Toggle 实例方法
            var toggle = panel.GetMethod("Toggle", AnyInst, null, Type.EmptyTypes, null);
            if (toggle is not null)
            {
                toggle.Invoke(inst, null);
                GD.Print("[万象遗物] 万象面板已切换。");
                return;
            }

            GD.Print("[万象遗物] 面板没有可用的开合方法，请按 F1 打开。");
        }
        catch (Exception e)
        {
            GD.PrintErr("[万象遗物] 打开万象面板失败（不影响其它遗物）: " + e.GetType().Name + " " + e.Message);
        }
    }

    private static Type? FindPanelType()
    {
        var direct = Type.GetType(PanelTypeName + ", GuWanxiang", false);
        if (direct is not null) return direct;

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var t = asm.GetType(PanelTypeName, false);
                if (t is not null) return t;
            }
            catch { }
        }
        return null;
    }

    private static object? GetPanelInstance(Type panel)
    {
        foreach (var name in new[] { "Instance", "Current" })
        {
            try
            {
                var pi = panel.GetProperty(name, AnyStatic);
                if (pi?.GetValue(null) is object o) return o;
            }
            catch { }
        }
        foreach (var name in new[] { "_inst", "_instance", "Inst" })
        {
            try
            {
                var fi = panel.GetField(name, AnyStatic);
                if (fi?.GetValue(null) is object o) return o;
            }
            catch { }
        }
        return null;
    }

    private static bool ReadIsOpen(Type panel, object inst)
    {
        try
        {
            var pi = panel.GetProperty("IsOpen", AnyInst);
            if (pi?.GetValue(inst) is bool b) return b;
        }
        catch { }
        return false;
    }

    private static void InvokeStaticNoArg(Type panel, string name)
    {
        try
        {
            var m = panel.GetMethod(name, AnyStatic, null, Type.EmptyTypes, null);
            m?.Invoke(null, null);
        }
        catch { }
    }
}