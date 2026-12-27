// ─────────────────────────────────────────────────────────────
//  GuForkLoc —— 岔路选项「按幕报名」的运行时本地化注入（2026-12-23）
//
//  为什么要做：十四幕的幕名就是「五域 + 九天」，可岔路里的第 2 个选项原本是一句
//  固定的「入蛊界舆图」，玩家点下去并不知道这一脚踩进哪一域/哪一重天。
//  幕名既然已经定成 14 个域名天名（中洲…黑天），选项就必须把幕名念出来。
//
//  为什么不在 pck 里写死 13×2 条键：loc 表是 948MB 整包里的扁平 json，
//  改一次要重排整包；而 LocManager.GetTable(..).MergeWith(..) 是本体公开 API
//  （GuLocInject 已在用，探针可验），代价接近 0，且能直接复用 GuCampaign 的幕名表。
//
//  ⚠ 玩家可见文案禁写别家模组名；本文件只描述蛊界自己的域与天。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Localization;

namespace GuWheelMod;

/// <summary>岔路选项文案：把「第 N 幕 · 域/天名」注入 events 表（幂等）。</summary>
internal static class GuForkLoc
{
    private const string Tag = "[岔路loc] ";

    /// <summary>探针键：存在即说明这批键已补过（取第 2 幕，岔路最早会用到的那一幕）。</summary>
    private const string ProbeKey = "GU_FORK_ACT2_GU.title";

    /// <summary>该幕在岔路里「入蛊界舆图」选项的本地化键；注入失败/越界时退回通用键。</summary>
    public static string GuOptionKey(int slot)
    {
        try
        {
            EnsureInjected();
            string key = KeyOf(slot + 1, "GU");
            return LocString.Exists("events", key + ".title") ? key : "GU_FORK_ANY_GU";
        }
        catch
        {
            return "GU_FORK_ANY_GU";
        }
    }

    /// <summary>该幕「原定之路」选项的本地化键（带原版幕名，如「原定之路 · 蔓生」）。</summary>
    public static string OrigOptionKey(int slot)
    {
        try
        {
            EnsureInjected();
            string key = KeyOf(slot + 1, "ORIG");
            return LocString.Exists("events", key + ".title") ? key : "GU_FORK_ANY_ORIG";
        }
        catch
        {
            return "GU_FORK_ANY_ORIG";
        }
    }

    private static string KeyOf(int actNo, string kind) => "GU_FORK_ACT" + actNo + "_" + kind;

    /// <summary>原版借壳幕的中文名（取不到就退回「原版该幕」，绝不让选项变成空串）。</summary>
    private static string VanillaName(int slot)
    {
        try
        {
            string t = GuCampaign.TemplateForSlot(slot).Title.GetFormattedText();
            return string.IsNullOrWhiteSpace(t) ? "原版该幕" : t.Trim();
        }
        catch
        {
            return "原版该幕";
        }
    }

    /// <summary>幂等注入；LocManager 未就绪就直接返回，下次生成选项时再补。</summary>
    public static void EnsureInjected()
    {
        try
        {
            LocManager? lm = LocManager.Instance;
            if (lm is null) return;
            if (LocString.Exists("events", ProbeKey)) return;

            Dictionary<string, string> table = Build();
            lm.GetTable("events").MergeWith(table);
            GD.Print(Tag + "补 " + table.Count + " 条岔路键（第 2~14 幕各一条），生效="
                     + LocString.Exists("events", ProbeKey));
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "注入失败: " + e.GetType().Name + " " + e.Message);
        }
    }

    private static Dictionary<string, string> Build()
    {
        var d = new Dictionary<string, string>();
        // 岔路只会在第 2~14 幕（0 基槽位 1~13）开，故从 1 开始。
        for (int slot = 1; slot < GuCampaign.TotalActs; slot++)
        {
            int actNo = slot + 1;
            string name = GuCampaign.ActNameOfSlot(slot);
            string key = KeyOf(actNo, "GU");

            d[key + ".title"] = "入蛊界舆图 · 第" + Num(actNo) + "幕 · " + name;
            d[key + ".description"] =
                "此幕落在五域九天舆图上的「" + name + "」：" + Flavor(slot)
                + "沿用本幕美术、音乐与怪物，另赠 1 枚元石。";

            string ok = KeyOf(actNo, "ORIG");
            string vanilla = VanillaName(slot);
            d[ok + ".title"] = "原定之路 · " + vanilla;
            d[ok + ".description"] =
                "此幕走本体的原版安排（" + vanilla + "），不换成蛊界幕。下一幕结束时仍会再问一次。";
        }
        return d;
    }

    /// <summary>每一域/每一重天的一句设定（照用户给的权威口径写，不加戏）。</summary>
    private static string Flavor(int slot)
    {
        switch (slot)
        {
            case 1: return "五域中央，地势平坦、灵气充裕，是人族核心，门派林立、综合最强。";
            case 2: return "山丘、丛林与沼泽交错，气候湿润，万蛊发源之地，土系蛊修最多。";
            case 3: return "草原与冰雪覆地，家族部落成群，民风彪悍。";
            case 4: return "沙漠戈壁连天，绿洲稀少、资源匮乏，商路反倒最发达。";
            case 5: return "汪洋辽阔，岛屿星罗棋布，水道蛊修众多，厮杀反倒少些。";
            case 6: return "太古九重之一，天色纯白，最上最净的一重。";
            case 7: return "太古九重之一，赤色如焚；后被强者打碎，碎片散落五域。";
            case 8: return "太古九重之一，橙色如暮；后被强者打碎，碎片散落五域。";
            case 9: return "太古九重之一，黄色如土；后被强者打碎，碎片散落五域。";
            case 10: return "太古九重之一，绿色如林；后被强者打碎，碎片散落五域。";
            case 11: return "太古九重之一，青色如渊；后被强者打碎，碎片散落五域。";
            case 12: return "太古九重之一，蓝色如海；后被强者打碎，碎片散落五域。";
            case 13: return "太古九重之一，紫色如霞；后被强者打碎，碎片散落五域。";
            case 14: return "太古九重最下一重，终被并入幽天，镇运天宫悬于此。";
            default: return "五域九天之上的一处所在。";
        }
    }

    /// <summary>1..14 的中文数字（幕序用，避免玩家看到「第 11 幕」这种阿拉伯数字混排）。</summary>
    private static string Num(int n)
    {
        string[] digits = { "零", "一", "二", "三", "四", "五", "六", "七", "八", "九" };
        if (n <= 0) return "零";
        if (n < 10) return digits[n];
        if (n == 10) return "十";
        if (n < 20) return "十" + digits[n - 10];
        return digits[n / 10] + "十" + (n % 10 == 0 ? "" : digits[n % 10]);
    }
}
