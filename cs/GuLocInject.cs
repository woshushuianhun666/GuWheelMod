// ─────────────────────────────────────────────────────────────
//  GuLocInject —— pck 缺键的运行时补漏（R584 · 2026-12-20）
//
//  来历：用 04_工具\核验_loc键覆盖.py 把「代码声明了模型类」与「pck 里 loc 表有没有对应标题键」
//  做了一次全量对账，查出 7 个类在装机 pck 里**连 title 带 description 全缺**：
//      powers: GU_BO_LI_GU_POWER / GU_SHI_JIN_GU_POWER / GU_XI_SHA_POWER /
//              GU_XIAO_HUO_HOU_GU_POWER / GU_YI_SHI_TONG_REN_POWER / GU_ZHI_FU_GU_POWER
//      relics: GU_TIAN_DAO_RELIC
//  缺键的后果不是报错，而是**静默回落**：玩家看到 `GU_BO_LI_GU_POWER` 这种 Entry 当名字、描述空白
//  —— 与"怪物名显示成代码"同一类症状（E-530）。
//
//  为什么用运行时注入而不是改 pck：loc 键是 `.title`/`.description` 扁平表，改 pck 要重排 784MB
//  整包；而 MergeWith 是本体公开 API（GuMonsterLoc 已在用，探针可验），代价接近 0。
//
//  ⚠ 玩家可见文案禁写别家模组名（本文件描述一律只写效果）。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Localization;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>补 pck 里缺失的 title/description 键（幂等，切语言后自动重注入）。</summary>
internal static class GuLocInject
{
    private const string Tag = "[loc补漏] ";

    /// <summary>探针键：任一存在即说明这张表已经补过。</summary>
    private const string ProbePower = "GU_BO_LI_GU_POWER.title";
    private const string ProbeRelic = "GU_TIAN_DAO_RELIC.title";

    private static readonly Dictionary<string, string> Powers = new()
    {
        ["GU_BO_LI_GU_POWER.title"] = "搏力蛊",
        ["GU_BO_LI_GU_POWER.description"] = "受到伤害掉血后，获得 2 点力量，随后本能力移除（每场战斗仅一次）。",
        ["GU_BO_LI_GU_POWER.flavor"] = "力从痛中来，一拳换一拳。",

        ["GU_SHI_JIN_GU_POWER.title"] = "拾金蛊",
        ["GU_SHI_JIN_GU_POWER.description"] = "受到伤害掉血后，获得 8 枚金币，随后本能力移除（每场战斗仅一次）。",
        ["GU_SHI_JIN_GU_POWER.flavor"] = "血落之处，财气自生。",

        ["GU_XI_SHA_POWER.title"] = "溪纱",
        ["GU_XI_SHA_POWER.description"] = "受到伤害后，获得 8 点格挡，随后本能力移除（每场战斗仅一次）。",
        ["GU_XI_SHA_POWER.flavor"] = "水过留纱，伤过留甲。",

        ["GU_XIAO_HUO_HOU_GU_POWER.title"] = "火猴蛊",
        ["GU_XIAO_HUO_HOU_GU_POWER.description"] = "受到伤害掉血后，获得 1 点力量，随后本能力移除（每场战斗仅一次）。",
        ["GU_XIAO_HUO_HOU_GU_POWER.flavor"] = "怒火一起，猴性难驯。",

        ["GU_YI_SHI_TONG_REN_POWER.title"] = "一视同仁",
        ["GU_YI_SHI_TONG_REN_POWER.description"] = "受到伤害掉血后，抽 2 张牌，随后本能力移除（每场战斗仅一次）。",
        ["GU_YI_SHI_TONG_REN_POWER.flavor"] = "刀不分贵贱，血不问出身。",

        ["GU_ZHI_FU_GU_POWER.title"] = "蛰肤蛊",
        ["GU_ZHI_FU_GU_POWER.description"] = "受到伤害掉血后，获得 10 点格挡，随后本能力移除（每场战斗仅一次）。",
        ["GU_ZHI_FU_GU_POWER.flavor"] = "皮厚一寸，命长一分。",

        // ── 覆盖两条含"无来源占位符"的 smartDescription（R585 用 核验_描述占位符.py 查出）──
        // 引擎：SmartDescription 直接 new LocString("powers", Entry + ".smartDescription")，
        // 不像 Description 那样被类里的 loc.Add("X", ...) 补变量 ⇒ 模板里写 {Tier} / {OwnerName}
        // 会在渲染时找不到 selector（日志 "No source extension could handle the selector"），
        // 玩家看到的是花括号原文。MergeWith 是"直接覆盖"语义（LocTable.MergeWith 内部 _translations[key]=value），
        // 所以这里直接给无占位符版本。
        ["GU_DA_AI_JIA_SHEN_POWER.smartDescription"] =
            "[gold]大爱加身[/gold]：该敌修受大爱所摄。\n"
            + "· 力量／最大生命／覆甲按层数叠加\n"
            + "· 所受增益尽数翻倍\n"
            + "· [blue]驱散无效[/blue]：敌方回合起讫各复原一次\n"
            + "层数见图标上的数字。",
        ["GU_DAO_HEN_JIN_DA_POWER.smartDescription"] =
            "每回合获得等同于当前道痕数量一半的[gold]力量[/gold]、[gold]速度[/gold]、[gold]命中[/gold]、"
            + "[gold]暴击[/gold]、[gold]闪避[/gold]、[gold]防御[/gold]、[gold]永久增伤[/gold]与"
            + "[gold]永久减伤[/gold]，然后将道痕数量翻倍，并给予所有玩家等同于道痕数量一半的道痕。",
    };

    private static readonly Dictionary<string, string> Relics = new()
    {
        ["GU_TIAN_DAO_RELIC.title"] = "天道·仙道杀招",
        ["GU_TIAN_DAO_RELIC.description"] = "右键开启或关闭「仙道杀招」改造。",
        ["GU_TIAN_DAO_RELIC.flavor"] = "天道无情，杀招有名。",

        // ★2026-12-21：蛊界书阁（新增遗物必须先补 loc，否则玩家看到的是 GU_NOVEL_RELIC 这种 Entry，见 E-530）
        ["GU_NOVEL_RELIC.title"] = "蛊界书阁",
        ["GU_NOVEL_RELIC.description"] =
            "左右键打开书阁读书。可翻页、跳章、全书检索、书签、调字号、夜读，退出自动记进度。",
        ["GU_NOVEL_RELIC.flavor"] = "读破万卷，方知蛊道。",
    };

    /// <summary>幂等注入；LocManager 未就绪时直接返回，等下一次调用。</summary>
    internal static void EnsureInjected()
    {
        try
        {
            LocManager? lm = LocManager.Instance;
            if (lm is null) return;

            // ★R663：赛尔 920 全量复刻 893 件的 relics 键（生成文件 GuSeerAllLoc.g.cs）
            try { GuSeerAllLoc.EnsureInjected(); } catch (Exception se) { GD.PrintErr("[赛尔全量loc] 挂接失败: " + se.Message); }

            // ★R1121b：启动期主动探一次 seer 遗物图标，把「补丁到底有没有被调用、返回的是什么」
            //   写进日志，免得每次都要人肉打开图鉴才知道修没修好。
            try { GuWheelMod.GuIconDiskFallback.ProbeSeerIcons(); } catch (Exception pe) { GD.PrintErr("[遗物图标][探针] 失败: " + pe.Message); }

            bool powerOk = LocString.Exists("powers", ProbePower);
            bool relicOk = LocString.Exists("relics", ProbeRelic);
            // ★2026-12-21：老探针只覆盖"首批补漏"，新增键要自己的探针，
            //   否则老键已在盘时直接 return，新加的整批键永远补不上。
            bool novelOk = LocString.Exists("relics", "GU_NOVEL_RELIC.title");
            if (powerOk && relicOk && novelOk) return;

            if (!powerOk) lm.GetTable("powers").MergeWith(Powers);
            if (!relicOk || !novelOk) lm.GetTable("relics").MergeWith(Relics);

            GD.Print(Tag + "补 " + Powers.Count + " 条 powers 键 / " + Relics.Count + " 条 relics 键"
                     + "，生效=" + (LocString.Exists("powers", ProbePower) && LocString.Exists("relics", ProbeRelic)
                                  && LocString.Exists("relics", "GU_NOVEL_RELIC.title")));
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "注入失败: " + e.GetType().Name + " " + e.Message);
        }
    }
}
