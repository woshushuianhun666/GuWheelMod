// ─────────────────────────────────────────────────────────────
//  GuAscLocPatch —— 进阶（难度档位）文案运行时回写（#65 · 2026-12-25；R1086 全面改名 · 2026-12-27）
//
//  问题：我方 pck 的 ascension.json 是静态表，切语言时由本体 LoadTablesFromPath 载入；
//    第三方进阶模组（seer）挂在 LocManager.SetLanguageInternal Postfix，用 LocTable.MergeWith
//    把同一套 LEVEL_11~30 键的标题/描述后写覆盖。同键后写 ⇒ 我方档位文案被盖掉。
//
//  做法：与 seer 同一挂点（SetLanguageInternal Postfix），本模组内标 Priority.Last（=0，
//    本版 Harmony 数值越小越后跑），在 seer 之后最后 MergeWith 回写我方 zhs 文案。
//    纯文案回写，不碰战斗判定与数值；非 zh 语言不写（我方暂无英文进阶文案，不往 eng 局塞中文）。
//
//  ★R1086 改名纪律（用户 2026-12-27 明令）：「我们模组的进阶名称不要和赛尔号模组的进阶名称文本一样」。
//    ⇒ 第 11~30 阶标题与描述全部重起（蛊道语汇），机制与档位顺序逐格对齐赛尔号原表（见 GuDifficulty.cs）。
//    本文件的字典与 godot/GuWheelMod/localization/zhs/ascension.json **必须逐字一致**（双源维护），
//    后者是 pck 静态源，前者是运行时兜底（防第三方后写覆盖）。改一边必须改另一边。
//
//  局限：三 mod 同装时同一 LEVEL_xx 只能显示一套文案；回写只保证我方在本模组优先级下最后写，
//    换加载顺序仍可能翻转，根治见方案文档 §5 P2（私有化进阶等级 / 键名命名空间化）。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>进阶档位标题/描述回写到本体 ascension 表（幂等，失败不外抛）。</summary>
[HarmonyPatch(typeof(LocManager), "SetLanguageInternal")]
[HarmonyPriority(Priority.Last)]
internal static class GuAscLocPatch
{
    private const string Tag = "[进阶文案] ";

    /// <summary>我方进阶档位 zhs 文案（与 localization/zhs/ascension.json 双源同步）。</summary>
    private static readonly Dictionary<string, string> Zhs = new()
    {
        ["LEVEL_11.title"] = "第十一阶·异种启窍",
        ["LEVEL_11.description"] = "荒野生灵被蛊气浸透，开始自己启窍。它们不再只靠爪牙，而会借用道痕之力：格挡、回血、削防、封招、唤灾，任何一种都可能突然降临。\n原生凶兽获得特殊能力的概率提升。",
        ["LEVEL_12.title"] = "第十二阶·灵药枯竭",
        ["LEVEL_12.description"] = "灵材渐绝，炼丹者手中余药无几。\n战斗结束后的药剂掉落率下降四成。",
        ["LEVEL_13.title"] = "第十三阶·旧怨催生",
        ["LEVEL_13.description"] = "曾被你斩过的凶兽，以更扭曲的形态爬回人间。\n原生凶兽获得特殊能力的概率翻倍，且触发更早、更频繁。",
        ["LEVEL_14.title"] = "第十四阶·蛊材腾贵",
        ["LEVEL_14.description"] = "蛊界灵材被囤在少数人手里，价钱一日三涨。\n商店里每一件蛊界遗物的售价额外上浮三成。",
        ["LEVEL_15.title"] = "第十五阶·宿怨汹汹",
        ["LEVEL_15.description"] = "越往深处，旧敌越不肯认输。前三幕的原生凶兽开场即蓄势，力量与护甲随幕数递增。\n第一幕 力量 +4、护甲 +2；第二幕 力量 +6、护甲 +3；第三幕 力量 +10、护甲 +5；第四幕起不再追加。",
        ["LEVEL_16.title"] = "第十六阶·赏赐粗劣",
        ["LEVEL_16.description"] = "天地馈赠越发稀薄，珍贵的蛊虫与杀招再难落入囊中。\n战斗卡牌奖励的稀有度整体下滑：抽到稀有牌时有一半被贬为上品，抽到上品牌时有六成被贬为凡品。",
        ["LEVEL_17.title"] = "第十七阶·箱箧多虚",
        ["LEVEL_17.description"] = "斩杀巢穴首领者，竟常常空手而归。\n精英战胜利后有 30% 概率不再掉落遗物；踏入藏宝之室时有 30% 概率发现箱中空空。",
        ["LEVEL_18.title"] = "第十八阶·璞玉难成",
        ["LEVEL_18.description"] = "灵材不济，成器之路被断。\n战斗获得的卡牌不再有升级机会，落入囊中的全是未经琢磨的凡胎。",
        ["LEVEL_19.title"] = "第十九阶·双雄镇界",
        ["LEVEL_19.description"] = "每一幕的尽头不再只有一位首领，而是两位同时镇守。\n第二首领自本阶起启用——注意治疗与药剂的消耗会翻倍。",
        ["LEVEL_20.title"] = "第二十阶·元石枯脉",
        ["LEVEL_20.description"] = "仙元石的矿脉被抽干，地上再无余财可拾。\n战斗胜利后的金币奖励降至原来的六成。",
        ["LEVEL_21.title"] = "第二十一阶·遗宝加征",
        ["LEVEL_21.description"] = "行商的后台换了个更贪的主人，凡是天地生养的古物一律加税。\n商店里每一件原生遗物的售价额外上涨 75 金币（蛊界遗物另计，见第十四阶）。",
        ["LEVEL_22.title"] = "第二十二阶·珍器蒙尘",
        ["LEVEL_22.description"] = "遗物之灵也在衰败，曾经的神物如今黯淡无光。\n遗物稀有度整体下移：稀有遗物有一半降为上品，上品遗物有四分之一降为凡品；商人自定的稀有货同样会被贬档。",
        ["LEVEL_23.title"] = "第二十三阶·残息难续",
        ["LEVEL_23.description"] = "天地压着你的一口气，抽牌每回合都续不上。\n每回合少抽 4 张牌（至少仍抽 1 张）。",
        ["LEVEL_24.title"] = "第二十四阶·先贤薄泽",
        ["LEVEL_24.description"] = "先古遗泽只剩残息。\n先古之民提供的治疗只恢复你已损失生命的一半。",
        ["LEVEL_25.title"] = "第二十五阶·开局缠咒",
        ["LEVEL_25.description"] = "厄运自开局便缠上你，甩不脱。\n开局牌组中被额外塞入一张随机诅咒。",
        ["LEVEL_26.title"] = "第二十六阶·天恩渐薄",
        ["LEVEL_26.description"] = "天道的赏赐越来越薄，连瓶中余药都留不住。\n战斗胜利后的药水奖励有 40% 概率直接消失（与第十二阶的掉率下调叠加）。",
        ["LEVEL_27.title"] = "第二十七阶·道痕蚀退",
        ["LEVEL_27.description"] = "道痕渐钝，已成之器也在倒退。\n每进入新的一幕，牌组中已升级的卡牌会被降级（第二幕 2 张、第三幕 3 张、第四幕 4 张）。",
        ["LEVEL_28.title"] = "第二十八阶·蛊气暴沸",
        ["LEVEL_28.description"] = "天地蛊气翻腾不定，凶兽体内的异能彻底失控。\n原生凶兽的异能概率在此再翻一倍；与第十三阶同时生效时，累计约为基础的 4 倍。",
        ["LEVEL_29.title"] = "第二十九阶·三界同劫",
        ["LEVEL_29.description"] = "一界之极尚有更上，幕后的目光从不只有一双。\n每一幕尽头将同时镇守三位首领，第三首领紧随第二首领之后现身。",
        ["LEVEL_30.title"] = "第三十阶·终局抢机",
        ["LEVEL_30.description"] = "蛊道尽头，首领不再等你布阵。\n自第三幕起，战斗开始时首领抢先行动一整回合，随后才轮到你。",
    };

    private static void Postfix()
    {
        try
        {
            LocManager? lm = LocManager.Instance;
            if (lm is null) return;
            // 我方暂无英文进阶文案，非 zh 局不回写，避免把中文塞进英文局。
            if (lm.Language is null || !lm.Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return;

            LocTable? table = lm.GetTable("ascension");
            if (table is null) return;
            table.MergeWith(Zhs);
        }
        catch (Exception ex)
        {
            Log.Warn(Tag + "进阶文案回写失败: " + ex.Message, 2);
        }
    }
}
