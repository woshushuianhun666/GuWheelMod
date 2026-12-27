// ─────────────────────────────────────────────────────────────
//  GuModelDbAudit —— 「怪物到底登记上了没有」的进幕实测（R744）
//
//  为什么要有它：E-656 记的那类假阴性（启动期 diag 打「收录=False」，其实只是 ModelDb 还没扫完）
//  让「静默少怪」根本看不出来 —— 少 30 只和少 300 只在日志里长得一模一样。
//  这里在**第一次真正用到池子时**（进蛊界第 2 幕以后）把三个池子的可解析数打出来：
//    荒兽 N/511、人物 N/475、修士 N/54
//  缺了就列前 8 个取不到的类名，直接指名道姓。
//
//  成本：一次性 1040 次字典查询，只在第一次触发时跑，之后 _done 直接短路。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuModelDbAudit
{
    private static int _done;

    internal static void RunOnce(string trigger)
    {
        if (Interlocked.Exchange(ref _done, 1) == 1) return;
        try
        {
            var miss = new List<string>();
            int b = Count(GuBeastRegistry.MonsterTypes, "荒兽", miss);
            int p = Count(GuPersonRegistry.MonsterTypes, "人物", miss);
            int s = Count(GuSeer54Registry.MonsterTypes, "修士", miss);
            int bt = GuBeastRegistry.MonsterTypes.Length;
            int pt = GuPersonRegistry.MonsterTypes.Length;
            int st = GuSeer54Registry.MonsterTypes.Length;

            GD.Print("[模型自检] 实测（" + trigger + "）：荒兽 " + b + "/" + bt
                     + "、人物 " + p + "/" + pt + "、修士 " + s + "/" + st
                     + "，合计 " + (b + p + s) + "/" + (bt + pt + st));

            bool menu = trigger != null && trigger.Contains("主菜单");
            if (menu && b + p + s < bt + pt + st)
            {
                // 主菜单期 ModelDb 可能只扫了一部分：不写「取不到」的假清单，也不消耗标记。
                GD.Print("[模型自检] 主菜单期只解析到 " + (b + p + s) + " 只（装载未完成，属正常）⇒ 进幕时以那一刻为准");
                Interlocked.Exchange(ref _done, 0);
                return;
            }

            // ★R764：主菜单快照可能撞上「ModelDb 还没扫完」的时机（E-656 同一类假阴性）。
            //   一个都取不到 ⇒ 不消耗一次性标记，让进幕那次（真正可信的时机）再打一遍。
            if (b + p + s == 0)
            {
                // ★R769：主菜单那次「取不到」是正常时机（还没进 Act），不该刷 ERROR 吓人；
                //   进幕那次取不到才是真问题（E-656 同族）。
                bool atMenu = trigger != null && trigger.Contains("主菜单");
                string msg = "[模型自检] 此刻 ModelDb 仍空（时机过早，非缺注册）⇒ 本次不算数，进幕时会重测";
                if (atMenu) GD.Print(msg + "（主菜单时机，属正常）");
                else GD.PrintErr(msg);
                Interlocked.Exchange(ref _done, 0);
                return;
            }

            if (miss.Count > 0)
            {
                int show = Math.Min(8, miss.Count);
                string head = string.Join("、", miss.GetRange(0, show));
                GD.PrintErr("[模型自检] 有 " + miss.Count + " 只取不到 ModelDb（前 " + show + "：" + head
                            + (miss.Count > show ? " …" : "") + "）⇒ 这些怪在本局抽不到，按 E-656 处置段查注册");
            }
        }
        catch (Exception e) { GD.PrintErr("[模型自检] 失败：" + e.Message); }
    }

    private static int Count(Type[] types, string tag, List<string> miss)
    {
        int ok = 0;
        foreach (var t in types)
        {
            try
            {
                if (ModelDb.GetByIdOrNull<MonsterModel>(ModelDb.GetId(t)) is not null) ok++;
                else miss.Add(tag + ":" + t.Name);
            }
            catch { miss.Add(tag + ":" + t.Name); }
        }
        return ok;
    }
}
