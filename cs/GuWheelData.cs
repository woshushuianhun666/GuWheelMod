// 蛊界转盘·数据层：盘/扇区/权重/联动规则。
// 权重全部照抄参考物《蛊界转盘 v1.3.1》（用户提供的本地 HTML），未抄到的项按设计需求文档补。
// 本文件不依赖任何游戏 API，纯 C#，方便单独单测。
#nullable enable
using System;
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>转盘扇区：显示文案 + 实际权重 + 颜色（RRGGBB）。</summary>
public sealed class GuSector
{
    public string Label = "";
    public double W = 1;
    public string Color = "2471A3";
    public GuSector() { }
    public GuSector(string label, double w, string color) { Label = label; W = w; Color = color; }
}

/// <summary>一个转盘。</summary>
public sealed class GuWheel
{
    public string Name = "";
    public readonly List<GuSector> Sectors = new();
    public GuWheel Add(string label, double w, string color) { Sectors.Add(new GuSector(label, w, color)); return this; }
}

/// <summary>一次开转的完整结果（6 项用户指定属性 + 附带项）。</summary>
public sealed class GuRollResult
{
    public int Age;            // 年龄（岁），寿元由此推导
    public int Life = 100;     // 寿元 = 100 - max(age,16)
    public string Tal = "C";   // 才情 E..EX
    public string Dao = "C";   // 道心 E..EX
    public string Mor = "C";   // 道德 E..SSS
    public string Apt = "丙等"; // 资质：十绝体/甲等九成九/甲等/乙等/丙等/丁等/未开窍
    public string AptBody = ""; // 十绝体具体体质名（资质=十绝体 时随机一个）
    public string Name = "";    // 玩家自取名号（仅我方存档与 HUD/叙事显示，不写本体显示名）
    public int RealmTurn = 1;  // 境界（转数）1..5
    public string RealmStage = "初阶"; // 小境界：初阶/中阶/高阶/巅峰
    public string TianYi = "微眷"; // 天意眷顾：微眷/眷顾/钟爱
    public int RerollUsed;     // 已用重抽次数
    public readonly List<string> Log = new(); // 叙事行：「▸ 盘名 →【结果】」
}

public static class GuWheelData
{
    // ===== 等级序（照抄 HTML：TAL_ORD / 道德 8 档 / 资质 7 档）=====
    public static readonly string[] TalOrd = { "E", "D", "C", "B", "A", "S", "SS", "SSS", "EX" };
    public static readonly string[] MorOrd = { "E", "D", "C", "B", "A", "S", "SS", "SSS" };
    public static readonly string[] AptOrd = { "十绝体", "甲等九成九", "甲等", "乙等", "丙等", "丁等", "未开窍" };
    public static readonly string[] TianYiOrd = { "微眷", "眷顾", "钟爱" };

    // 语义色（照抄 HTML 配色规律）：绿=好 红=差 蓝=中偏守 紫=魔 灰=中性 金=极品 橙=重伤
    public const string CGood = "1E8449", CBad = "C0392B", CMid = "2471A3",
                        CDark = "6C3483", CGray = "8C8C8C", CGold = "D4AF37", CWound = "D35400";

    /// <summary>才情/道心 9 档按好坏着色（EX 金 → E 红）。</summary>
    private static string GradeColor(int idxFromTop) => idxFromTop switch
    {
        0 => CGold, 1 => CGood, 2 => CGood, 3 => CMid, 4 => CMid, 5 => CMid, 6 => CGray, 7 => CWound, _ => CBad
    };

    private static GuWheel GradeWheel(string name, double[] wTopToBottom)
    {
        var w = new GuWheel { Name = name };
        for (int i = 0; i < wTopToBottom.Length; i++)
            w.Add(TalOrd[TalOrd.Length - 1 - i], wTopToBottom[i], GradeColor(i));
        return w;
    }

    // ===== 各盘（权重照抄 HTML v1.3.1）=====

    /// <summary>年龄盘 → 推导寿元。HTML：0岁2 8岁10 12岁14 16岁20 18岁24 21岁16 35岁8 56岁4 80岁2。</summary>
    public static GuWheel AgeWheel() => new GuWheel { Name = "年龄盘（定寿元）" }
        .Add("0 岁", 2, CBad).Add("8 岁", 10, CGood).Add("12 岁", 14, CGood).Add("16 岁", 20, CMid)
        .Add("18 岁", 24, CGood).Add("21 岁", 16, CMid).Add("35 岁", 8, CWound).Add("56 岁", 4, CBad).Add("80 岁", 2, CBad);

    /// <summary>才情盘。HTML：EX4.67 SSS7.48 SS11.21 S13.08 A18.69 B20.58 C13.08 D8.41 E2.8。</summary>
    public static GuWheel TalWheel() => GradeWheel("才情盘", new double[] { 4.67, 7.48, 11.21, 13.08, 18.69, 20.58, 13.08, 8.41, 2.8 });

    /// <summary>道心盘。HTML：EX1.82 SSS4.55 SS7.27 S12.73 A14.55 B20 C22.71 D11.82 E4.55。</summary>
    public static GuWheel DaoWheel() => GradeWheel("道心盘", new double[] { 1.82, 4.55, 7.27, 12.73, 14.55, 20, 22.71, 11.82, 4.55 });

    /// <summary>道德盘（本地人分支）。HTML：SSS0.91 SS1.82 S3.64 A5.45 B11.82 C25.45 D27.27 E23.64。</summary>
    public static GuWheel MorWheel()
    {
        double[] w = { 0.91, 1.82, 3.64, 5.45, 11.82, 25.45, 27.27, 23.64 };
        var wheel = new GuWheel { Name = "道德盘" };
        for (int i = 0; i < w.Length; i++)
            wheel.Add(MorOrd[MorOrd.Length - 1 - i], w[i], i <= 1 ? CGold : i <= 3 ? CGood : i <= 5 ? CMid : i == 6 ? CWound : CBad);
        return wheel;
    }

    /// <summary>
    /// 空窍资质盘。**用户 2026-11-25 改为七档等权均分**（各 1/7 ≈ 14.29%），
    /// 十绝体与其他资质概率相同；扇区角跨度按权重绘制，故视觉上也均分。
    /// 原 HTML 权重（十绝体2 甲等九成九6 甲等14 乙等22 丙等26 丁等28 未开窍2）已弃用。
    /// </summary>
    public static GuWheel AptWheel() => new GuWheel { Name = "空窍资质盘" }
        .Add("十绝体", 1, CGold).Add("甲等九成九", 1, CGood).Add("甲等", 1, CGood).Add("乙等", 1, CMid)
        .Add("丙等", 1, CMid).Add("丁等", 1, CGray).Add("未开窍", 1, CBad);

    // 蛊师等级盘（定境界）已按用户要求（2026-11-25）整体删除，境界固定为凡人（见 GuRollResult 默认值与属性框）。

    /// <summary>天意眷顾：HTML tianyiPick() = ri(0,2) 等权三档。</summary>
    public static GuWheel TianYiWheel() => new GuWheel { Name = "天意眷顾盘" }
        .Add("微眷", 1, CGray).Add("眷顾", 1, CGood).Add("钟爱", 1, CGold);

    // ===== 联动规则（照抄 HTML）=====

    /// <summary>才情 → 流派数量上限 capMap：EX4 / SSS·SS3 / S·A·B2 / C·D·E1。</summary>
    public static int SchoolCap(string tal) => tal switch { "EX" => 4, "SSS" => 3, "SS" => 3, "S" => 2, "A" => 2, "B" => 2, _ => 1 };

    /// <summary>才情序位（0=E .. 8=EX）。</summary>
    public static int TalIdx(string tal) { int i = Array.IndexOf(TalOrd, tal); return i < 0 ? 2 : i; }

    /// <summary>资质 → 空窍真元上限成数（设计文档 §二：十绝体十成…丁等两至三成，取中值）。</summary>
    public static double AptFraction(string apt) => apt switch
    {
        "十绝体" => 1.0, "甲等九成九" => 0.99, "甲等" => 0.85, "乙等" => 0.65, "丙等" => 0.45, "丁等" => 0.25, _ => 0.0
    };

    /// <summary>突破五转巅峰成功率（HTML）：十绝体100 甲等九成九100 甲等98 乙等85 丙等75 丁等62；天意 +0/6/12。</summary>
    public static int BreakthroughChance(string apt, string tianyi)
    {
        int b = apt switch { "十绝体" => 100, "甲等九成九" => 100, "甲等" => 98, "乙等" => 85, "丙等" => 75, "丁等" => 62, _ => 0 };
        return Math.Min(100, b + (tianyi == "钟爱" ? 12 : tianyi == "眷顾" ? 6 : 0));
    }

    /// <summary>十绝体名单（设计需求文档 §三，共 10 体；括号内为主修流派）。</summary>
    public static readonly string[] ShiJueTi =
    {
        "太日阳莽体", "古月阴荒体", "北冥冰魄体", "森海轮回体", "炎煌雷泽体",
        "万金妙华体", "大力真武体", "逍遥智心体", "厚土元央体", "宇宙大衍体"
    };

    /// <summary>十绝体一句话效果（设计需求文档 §三 摘要，游戏内实际效果见 GuWheelState 的映射）。</summary>
    public static string ShiJueTiNote(string body) => body switch
    {
        "太日阳莽体" => "每回合获得 1 层缓冲",
        "古月阴荒体" => "3 倍获得修为，本场每打出 4 张牌全场卡牌重放 +1",
        "北冥冰魄体" => "魂魄上限 +400，免疫低级寒冷",
        "森海轮回体" => "初始生命上限 +40，升转再加血",
        "炎煌雷泽体" => "免疫灼烧",
        "万金妙华体" => "购入元石 50% 概率翻倍",
        "大力真武体" => "基础攻击力提升至 5",
        "逍遥智心体" => "每回合多抽 2 张牌",
        "厚土元央体" => "战斗开始获得 20 覆甲",
        "宇宙大衍体" => "自带威力翻倍",
        _ => ""
    };

    // ===== 抽取 =====

    private static readonly Random Rng = new();

    /// <summary>加权抽取（照抄 HTML weightedPickIndex：权重累加落点）。</summary>
    public static int WeightedPick(IList<GuSector> sectors, Random? rng = null)
    {
        rng ??= Rng;
        double total = 0;
        foreach (var s in sectors) total += s.W;
        if (total <= 0) return rng.Next(sectors.Count);
        double x = rng.NextDouble() * total;
        double acc = 0;
        for (int i = 0; i < sectors.Count; i++)
        {
            acc += sectors[i].W;
            if (x < acc) return i;
        }
        return sectors.Count - 1;
    }

    public const int RerollMax = 5; // 全局共享 5 次（照抄 HTML REROLL_MAX）

    /// <summary>
    /// 一键跑完整开局流程（无 UI 时的兜底 / AUTO 快进也走这里）：
    /// 年龄→才情→道心→道德→资质→(十绝体选体)→境界→天意。叙事行格式照抄 HTML：「▸ 盘名 →【结果】」。
    /// </summary>
    public static GuRollResult RollAll(Random? rng = null)
    {
        rng ??= Rng;
        var r = new GuRollResult();

        int ai = WeightedPick(AgeWheel().Sectors, rng);
        r.Age = new[] { 0, 8, 12, 16, 18, 21, 35, 56, 80 }[ai];
        r.Life = Math.Max(1, 100 - Math.Max(r.Age, 16));
        r.Log.Add("▸ 年龄盘（定寿元） →【" + r.Age + " 岁·寿元 " + r.Life + "】");

        r.Tal = TalWheel().Sectors[WeightedPick(TalWheel().Sectors, rng)].Label;
        r.Log.Add("▸ 才情盘 →【" + r.Tal + "】");
        r.Dao = DaoWheel().Sectors[WeightedPick(DaoWheel().Sectors, rng)].Label;
        r.Log.Add("▸ 道心盘 →【" + r.Dao + "】");
        r.Mor = MorWheel().Sectors[WeightedPick(MorWheel().Sectors, rng)].Label;
        r.Log.Add("▸ 道德盘 →【" + r.Mor + "】");

        r.Apt = AptWheel().Sectors[WeightedPick(AptWheel().Sectors, rng)].Label;
        if (r.Apt == "十绝体")
        {
            r.AptBody = ShiJueTi[rng.Next(ShiJueTi.Length)];
            r.Log.Add("▸ 空窍资质盘 →【十绝体·" + r.AptBody + "】");
        }
        else r.Log.Add("▸ 空窍资质盘 →【" + r.Apt + "】");

        // 境界盘已删（2026-11-25）：不再抽境界，RealmTurn/RealmStage 保持默认值仅用于存档兼容。

        r.TianYi = TianYiWheel().Sectors[WeightedPick(TianYiWheel().Sectors, rng)].Label;
        r.Log.Add("▸ 天意眷顾盘 →【" + r.TianYi + "】");
        // 十绝体气运上限为零（设计文档 §三）：天意眷顾对十绝体不生效，记为微眷
        if (r.Apt == "十绝体") { r.TianYi = "微眷"; r.Log.Add("▸ 十绝体气运上限为零，天意眷顾归为【微眷】"); }

        r.Log.Add("基础属性落定：才情" + r.Tal + " · 道心" + r.Dao + " · 道德" + r.Mor + " · 资质" + r.Apt + "。");
        return r;
    }
}
