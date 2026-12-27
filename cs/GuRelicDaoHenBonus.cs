// R386 · 通用道痕词条（2026-12-18 用户口径）。
//
// 【规则】每件蛊类遗物绑定其配对卡牌的道属（X 道）；每打出一张 X 道卡牌，永久获得该道道痕。
// 【数值】按遗物稀有度档位：普通 10 / 罕见 20 / 稀有 30 / 远古 40（Event=20，Shop/Starter/None=10）；
//         稀有度每升一档 +10。
// 【豁免】系统 / 功能 / 货币 / 面板型遗物不绑道属——不进下面的映射表即自动豁免，
//         含：被道痕本、养蛊囊、成尊劫、配置台、道痕谱、属性加成/印记、空窍、手册、奇门盘、
//             天道、天意侵蚀、天意做局、无极搜索 1~9、仙凡有别、爬塔献祭、仙窍产出/福地、仙元石、元石。
// 【落点】统一挂 Hook.AfterCardPlayed Postfix，遍历持有遗物查道属匹配；道痕 API 复用现役 GuDaoHen。
// 【闸门】复用被道痕口径：跳过自动打出、跳过连击非末张、归属本地玩家。
#nullable enable
using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuRelicDaoHenRules
{
    /// <summary>遗物类型 → 绑定道属（配对卡牌的道）。未收录即豁免。</summary>
    private static readonly Dictionary<Type, string> SchoolByRelic = new()
    {
        // ── 第一批 16 仙蛊（定稿配对表卡牌道属）──
        [typeof(GuWanWoDaShouYinRelic)] = "力道",
        [typeof(GuJunZiRuZhuRelic)] = "律道",
        [typeof(GuFangBeiGuRelic)] = "律道",
        [typeof(GuYiShiTongRenRelic)] = "律道",
        [typeof(GuLiangBianGuRelic)] = "律道",
        [typeof(GuJinZhongTuTengRelic)] = "金道",
        [typeof(GuXiShaRelic)] = "水道",
        [typeof(GuFenMingTuRelic)] = "智道",
        [typeof(GuYiJianZongHengRelic)] = "剑道",
        [typeof(GuQiShaHongGuangRelic)] = "金道",
        [typeof(GuZhongShengJieKuRelic)] = "土道",
        [typeof(GuFuRenXinGuRelic)] = "毒道",
        [typeof(GuQiSiHuiShenGuRelic)] = "人道",
        [typeof(GuCaiFuGuRelic)] = "人道",
        [typeof(GuXueMai2GuRelic)] = "血道",
        [typeof(GuDingLiRelic)] = "力道",

        // ── 第二批 11 件（改名映射表卡牌道属）──
        [typeof(GuGangJingGuRelic)] = "金道",
        [typeof(GuBoGeGuRelic)] = "天道",
        [typeof(GuJieLiGuRelic)] = "律道",
        [typeof(GuMaErGuRelic)] = "变化道",
        [typeof(GuBoBiGuRelic)] = "运道",
        [typeof(GuJingYanChongGuRelic)] = "土道",
        [typeof(GuKaSangGuRelic)] = "运道",
        [typeof(GuKunLunGuRelic)] = "力道",
        [typeof(GuMoShiDiLuRelic)] = "血道",
        [typeof(GuXiaoHuoHouGuRelic)] = "人道",
        [typeof(GuSanJiaoShouGuRelic)] = "运道",

        // ── 第四批 6 件（R660，赛尔 S1 待骨架首批落地）──
        [typeof(GuDuHunGuRelic)] = "魂道",
        [typeof(GuDuoShiGuRelic)] = "力道",
        [typeof(GuQingHuiGuRelic)] = "光道",
        [typeof(GuWeiYanGuRelic)] = "炎道",
        [typeof(GuJuQiGuRelic)] = "气道",
        [typeof(GuFuShengHuPoGuRelic)] = "运道",

        // ── 第二批 10 件（类注释道属）──
        [typeof(GuLieYiGuRelic)] = "金道",
        [typeof(GuShiLiGuRelic)] = "力道",
        [typeof(GuCuiXueGuRelic)] = "血道",
        [typeof(GuChuZhangGuRelic)] = "律道",
        [typeof(GuJiPiGuRelic)] = "毒道",
        [typeof(GuXunJiaGuRelic)] = "金道",
        [typeof(GuZhiFuGuRelic)] = "水道",
        [typeof(GuBoLiGuRelic)] = "力道",
        [typeof(GuShiJinGuRelic)] = "人道",
        [typeof(GuYuanMingGuRelic)] = "人道",
    };

    /// <summary>稀有度 → 档位（基础档 1；每升一档 +10 道痕）。</summary>
    private static int Tier(RelicRarity r) => r switch
    {
        RelicRarity.Common => 1,
        RelicRarity.Uncommon => 2,
        RelicRarity.Rare => 3,
        RelicRarity.Ancient => 4,
        RelicRarity.Event => 2,
        _ => 1,   // Starter / Shop / None 兜底 1 档
    };

    /// <summary>单次命中该道道痕数值（10 × 档位）。</summary>
    internal static int GainPerHit(RelicRarity r) => 10 * Tier(r);

    /// <summary>遗物绑定道属；豁免遗物返回 null。</summary>
    internal static string? SchoolOf(RelicModel relic)
    {
        if (relic is null) return null;
        var t = relic.GetType();
        if (SchoolByRelic.TryGetValue(t, out var s)) return s;
        // ★R663：赛尔 920 全量复刻 893 件的道属由效果引擎表提供（GuSeerAllEngine.DaoOf）
        return GuSeerAllEngine.DaoOf(t);
    }

    /// <summary>出牌结算：持有遗物道属与打出卡牌道属一致时，永久加对应道道痕。</summary>
    internal static void OnCardPlayed(Player? p, CardPlay cardPlay)
    {
        if (p?.Relics is null || cardPlay?.Card is null) return;
        if (cardPlay.IsAutoPlay) return;
        if (!cardPlay.IsLastInSeries) return;
        if (!ReferenceEquals(cardPlay.Player, p) && !LocalContext.IsMe(cardPlay.Player)) return;

        string? cardSchool = GuDaoHen.SchoolOf(cardPlay.Card);
        if (string.IsNullOrEmpty(cardSchool)) return;

        foreach (var relic in p.Relics)
        {
            if (relic is null) continue;
            string? relicSchool = SchoolOf(relic);
            if (string.IsNullOrEmpty(relicSchool)) continue;
            if (!string.Equals(cardSchool, relicSchool, StringComparison.Ordinal)) continue;

            int gain = GainPerHit(relic.Rarity);
            GuDaoHen.Add(relicSchool, gain);
            GD.Print("[通用道痕] " + relic.Id.Entry + " 打出 " + cardSchool + " 牌 → " + relicSchool + " 道痕 +" + gain);
        }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuRelicDaoHenCardPlayPatch
{
    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try
        {
            Player? p = cardPlay?.Player;
            GuRelicDaoHenRules.OnCardPlayed(p, cardPlay!);
        }
        catch (Exception e) { GD.PrintErr("[通用道痕] 出牌结算失败: " + e.Message); }
    }
}
