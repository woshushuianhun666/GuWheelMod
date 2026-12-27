// GuCardRegistrationAudit.cs —— 我方卡类型「有没有注册进 ModelDb」的主菜单自检 + 主动补注册（R836）
//
// 为什么需要它（E-746 实证）：
//   `ModelDb.Init` 只注册启动扫描那一刻拿到的 `AllAbstractModelSubtypes`；某个卡类如果没被算进去，
//   卡池里看得见它、但 `ModelDb.Card<T>()` 取不到，取卡处就抛「未登记的卡类型」——玩家侧表现为
//   「奖励/牌堆里永远没有这张卡」，日志只有一行取卡失败，极难归因。
//   本自检把这件事提前到主菜单：扫一遍我方全部卡类型 → 统计已注册/未注册 → 未注册的当场
//   `ModelDb.Inject(Type)`（本体源码注释原文「Should only be used in tests and mods.」）→ 再统计一遍。
//
// 日志口径（接日志时按这几条 Grep）：
//   `[卡注册自检] 我方卡类型 N 张：已注册 X / 补注册 Y / 仍缺 Z`
//   `[卡注册自检] 仍缺：<类名>,…`（Z>0 才打）

#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuCardRegistrationAudit
{
    private const string Tag = "[卡注册自检] ";
    private static bool _done;

    internal static void RunOnce()
    {
        if (_done) return;
        _done = true;

        var all = new List<Type>();
        void Add(Type[] arr)
        {
            foreach (var t in arr)
            {
                if (t != null && !all.Contains(t)) all.Add(t);
            }
        }

        try
        {
            Add(GuShiXingAttach.EatDaoCards);
            Add(GuShiXingAttach.StarDaoCards);
            Add(GuShiXingAttach.StarDaoStarterCards);
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "取卡组失败: " + e.GetType().Name + " " + e.Message);
            return;
        }

        int regBefore = 0;
        var missing = new List<Type>();
        foreach (var t in all)
        {
            try
            {
                if (ModelDb.Contains(t)) regBefore++;
                else missing.Add(t);
            }
            catch { missing.Add(t); }
        }

        int injected = 0;
        var failed = new List<string>();
        foreach (var t in missing)
        {
            try
            {
                ModelDb.Inject(t);
                if (ModelDb.Contains(t)) injected++;
                else failed.Add(t.Name + "(注入后仍无)");
            }
            catch (Exception e)
            {
                failed.Add(t.Name + "(" + e.GetType().Name + ")");
            }
        }

        int still = all.Count - regBefore - injected;
        GD.Print($"{Tag}我方卡类型 {all.Count} 张：已注册 {regBefore} / 补注册 {injected} / 仍缺 {still}");
        if (still > 0)
        {
            GD.PrintErr(Tag + "仍缺：" + string.Join(", ", failed));
        }
        else if (missing.Count > 0)
        {
            GD.Print(Tag + "补注册名单：" + string.Join(", ", missing.ConvertAll(t => t.Name)));
        }
    }
}
