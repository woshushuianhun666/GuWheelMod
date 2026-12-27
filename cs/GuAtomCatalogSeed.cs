// 路线 B · #171 目录灌录：Hook 形态目录 → 可实例化 AtomDef 种子（自动生成，勿手改条目）。
//
// 数值口径：baseValue=0 / conditionTag=无条件 / tier=weak 均为**待标定占位**；
// 槽位按 Hook 语义推断，透传 Generic 无固定槽位先归「无（通知型）」。标定在 #172 实机数值复核后回填。
// 权威源：_atom_dir_map.json（154 Hook）。
#nullable enable
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>原子目录种子：把 Hook 形态目录灌进 GuAtomCatalog 注册表（#171→#173）。</summary>
internal static class GuAtomCatalogSeed
{
    private static readonly (string Id, string Hook, string Form, string Slot)[] Seeds =
    {
        ("atom_BeforeCombatStart", "BeforeCombatStart", "事件通知", "无（通知型）"),
        ("atom_AfterCombatEnd", "AfterCombatEnd", "事件通知", "无（通知型）"),
        ("atom_AfterRoomEntered", "AfterRoomEntered", "事件通知", "无（通知型）"),
        ("atom_AfterSideTurnStart", "AfterSideTurnStart", "事件通知", "无（通知型）"),
        ("atom_AfterSideTurnEnd", "AfterSideTurnEnd", "事件通知", "无（通知型）"),
        ("atom_AfterCardPlayed", "AfterCardPlayed", "事件通知", "无（通知型）"),
        ("atom_ModifyEnergyGain", "ModifyEnergyGain", "透传数值", "能量获取"),
        ("atom_ModifyGoldGained", "ModifyGoldGained", "乘法复合", "金币"),
        ("atom_ModifyHandDraw", "ModifyHandDraw", "透传数值", "抽牌数"),
        ("atom_ModifyMaxEnergy", "ModifyMaxEnergy", "透传数值", "最大能量"),
        ("atom_ModifyDamage", "ModifyDamage", "加法复合", "伤害"),
        ("atom_ModifyBlock", "ModifyBlock", "加法复合", "格挡"),
        // 乘区段（路 A 绝对系数：≥1 增伤/增挡，<1 减伤；链相乘，放开负向乘区）
        ("atom_ModifyDamage_Mul", "ModifyDamage", "乘法复合·系数", "伤害倍率"),
        ("atom_ModifyDamage_Reduce", "ModifyDamage", "乘法复合·系数", "减伤倍率"),
        ("atom_ModifyBlock_Mul", "ModifyBlock", "乘法复合·系数", "格挡倍率"),
        ("atom_BeforeSideTurnStart", "BeforeSideTurnStart", "事件通知", "无（通知型）"),
        ("atom_AfterPlayerTurnStart", "AfterPlayerTurnStart", "事件通知", "无（通知型）"),
        ("atom_BeforeHandDraw", "BeforeHandDraw", "事件通知", "无（通知型）"),
        ("atom_BeforeSideTurnEnd", "BeforeSideTurnEnd", "事件通知", "无（通知型）"),
        ("atom_AfterDamageReceived", "AfterDamageReceived", "事件通知", "无（通知型）"),
        ("atom_AfterCombatVictory", "AfterCombatVictory", "事件通知", "无（通知型）"),
        ("atom_BeforeCardPlayed", "BeforeCardPlayed", "事件通知", "无（通知型）"),
        ("atom_AfterCardDiscarded", "AfterCardDiscarded", "事件通知", "无（通知型）"),
        ("atom_AfterCardExhausted", "AfterCardExhausted", "事件通知", "无（通知型）"),
        ("atom_AfterCardDrawn", "AfterCardDrawn", "事件通知", "无（通知型）"),
        ("atom_ModifyPowerAmountGiven", "ModifyPowerAmountGiven", "加法复合", "Power层数"),
        ("atom_ModifyPowerAmountReceived", "ModifyPowerAmountReceived", "TryModify out 覆盖", "Power层数"),
        ("atom_ModifyRestSiteHealAmount", "ModifyRestSiteHealAmount", "透传数值", "回血"),
        ("atom_ShouldAllowHitting", "ShouldAllowHitting", "AND 阻止", "无（通知型）"),
        ("atom_ShouldClearBlock", "ShouldClearBlock", "AND 阻止", "无（通知型）"),
        ("atom_ShouldCreatureBeRemovedFromCombatAfterDeath", "ShouldCreatureBeRemovedFromCombatAfterDeath", "AND 阻止", "无（通知型）"),
        ("atom_ShouldEtherealTrigger", "ShouldEtherealTrigger", "AND 阻止", "无（通知型）"),
        ("atom_ShouldFlush", "ShouldFlush", "AND 阻止", "无（通知型）"),
        ("atom_ShouldGainStars", "ShouldGainStars", "AND 阻止", "无（通知型）"),
        ("atom_ShouldPlay", "ShouldPlay", "AND 阻止", "无（通知型）"),
        ("atom_ShouldPlayerResetEnergy", "ShouldPlayerResetEnergy", "AND 阻止", "无（通知型）"),
        ("atom_ShouldDraw", "ShouldDraw", "AND 阻止", "无（通知型）"),
        ("atom_ShouldAllowTargeting", "ShouldAllowTargeting", "AND 阻止", "无（通知型）"),
        ("atom_ShouldAddToDeck", "ShouldAddToDeck", "AND 阻止", "无（通知型）"),
        ("atom_ShouldDisableRemainingRestSiteOptions", "ShouldDisableRemainingRestSiteOptions", "AND 阻止", "无（通知型）"),
        ("atom_ShouldGenerateTreasure", "ShouldGenerateTreasure", "AND 阻止", "无（通知型）"),
        ("atom_ShouldProcurePotion", "ShouldProcurePotion", "AND 阻止", "无（通知型）"),
        ("atom_ShouldProceedToNextMapPoint", "ShouldProceedToNextMapPoint", "AND 阻止", "无（通知型）"),
        ("atom_ShouldAllowMerchantCardRemoval", "ShouldAllowMerchantCardRemoval", "AND 阻止", "无（通知型）"),
        ("atom_ShouldDie", "ShouldDie", "AND 阻止", "无（通知型）"),
        ("atom_ShouldPayExcessEnergyCostWithStars", "ShouldPayExcessEnergyCostWithStars", "OR 触发", "无（通知型）"),
        ("atom_ShouldStopCombatFromEnding", "ShouldStopCombatFromEnding", "OR 触发", "无（通知型）"),
        ("atom_ShouldTakeExtraTurn", "ShouldTakeExtraTurn", "OR 触发", "无（通知型）"),
        ("atom_ShouldAllowFreeTravel", "ShouldAllowFreeTravel", "OR 触发", "无（通知型）"),
        ("atom_ShouldAfflict", "ShouldAfflict", "AND 阻止", "无（通知型）"),
        ("atom_ShouldAllowAncient", "ShouldAllowAncient", "AND 阻止", "无（通知型）"),
        ("atom_ShouldAllowSelectingMoreCardRewards", "ShouldAllowSelectingMoreCardRewards", "OR 触发", "无（通知型）"),
        ("atom_ShouldRefillMerchantEntry", "ShouldRefillMerchantEntry", "OR 触发", "无（通知型）"),
        ("atom_ShouldForcePotionReward", "ShouldForcePotionReward", "OR 触发", "无（通知型）"),
        ("atom_ShouldPowerBeRemovedOnDeath", "ShouldPowerBeRemovedOnDeath", "AND 阻止", "无（通知型）"),
        ("atom_ModifyAttackHitCount", "ModifyAttackHitCount", "对象透传", "无（通知型）"),
        ("atom_ModifyCardPlayCount", "ModifyCardPlayCount", "对象透传", "无（通知型）"),
        ("atom_ModifyOrbPassiveTriggerCount", "ModifyOrbPassiveTriggerCount", "对象透传", "无（通知型）"),
        ("atom_ModifyCardRewardUpgradeOdds", "ModifyCardRewardUpgradeOdds", "对象透传", "无（通知型）"),
        ("atom_ModifyMerchantPrice", "ModifyMerchantPrice", "对象透传", "无（通知型）"),
        ("atom_ModifyOrbValue", "ModifyOrbValue", "加法复合", "Orb值"),
        ("atom_ModifySummonAmount", "ModifySummonAmount", "加法复合", "召唤量"),
        ("atom_ModifyXValue", "ModifyXValue", "对象透传", "无（通知型）"),
        ("atom_ModifyMerchantCardPool", "ModifyMerchantCardPool", "对象透传", "无（通知型）"),
        ("atom_ModifyMerchantCardRarity", "ModifyMerchantCardRarity", "对象透传", "无（通知型）"),
        ("atom_ModifyNextEvent", "ModifyNextEvent", "对象透传", "无（通知型）"),
        ("atom_ModifyOddsIncreaseForUnrolledRoomType", "ModifyOddsIncreaseForUnrolledRoomType", "对象透传", "无（通知型）"),
        ("atom_ModifyUnblockedDamageTarget", "ModifyUnblockedDamageTarget", "对象透传", "伤害"),
        ("atom_ModifyPreBlockDamageTarget", "ModifyPreBlockDamageTarget", "对象透传", "伤害"),
        ("atom_ModifyEnergyCostInCombat", "ModifyEnergyCostInCombat", "TryModify out 覆盖", "无（通知型）"),
        ("atom_ModifyStarCost", "ModifyStarCost", "TryModify out 覆盖", "星级费减免"),
        ("atom_ModifyKeywordsInCombat", "ModifyKeywordsInCombat", "集合原地改", "无（通知型）"),
        ("atom_ModifyRestSiteOptions", "ModifyRestSiteOptions", "集合原地改", "无（通知型）"),
        ("atom_ModifyRestSiteHealRewards", "ModifyRestSiteHealRewards", "集合原地改", "无（通知型）"),
        ("atom_ModifyRewards", "ModifyRewards", "集合原地改", "无（通知型）"),
        ("atom_ModifyCardBeingAddedToDeck", "ModifyCardBeingAddedToDeck", "TryModify out 覆盖", "无（通知型）"),
        ("atom_ModifyCardPlayResultLocation", "ModifyCardPlayResultLocation", "对象透传", "无（通知型）"),
        ("atom_ModifyCardRewardCreationOptions", "ModifyCardRewardCreationOptions", "对象透传", "无（通知型）"),
        ("atom_ModifyGeneratedMap", "ModifyGeneratedMap", "对象透传", "无（通知型）"),
        ("atom_ModifyUnknownMapPointRoomTypes", "ModifyUnknownMapPointRoomTypes", "对象透传", "无（通知型）"),
        ("atom_ModifyCardRewardAlternatives", "ModifyCardRewardAlternatives", "集合原地改", "无（通知型）"),
        ("atom_TryModifyCardRewardOptions", "TryModifyCardRewardOptions", "集合原地改", "无（通知型）"),
        ("atom_ModifyMerchantCardCreationResults", "ModifyMerchantCardCreationResults", "集合原地改", "无（通知型）"),
        ("atom_ModifyShuffleOrder", "ModifyShuffleOrder", "集合原地改", "无（通知型）"),
        ("atom_ModifyHpLost", "ModifyHpLost", "四段分段", "伤害"),
        // 减伤点数（负加法 + 钳 0）：BeforeOsty 段减点，v 存负值，落值 Max(0, result)
        ("atom_ModifyHpLost_Reduce", "ModifyHpLost", "加法复合", "减伤点数"),
        ("atom_AfterDeath", "AfterDeath", "事件通知", "无（通知型）"),
        ("atom_AfterPotionUsed", "AfterPotionUsed", "事件通知", "无（通知型）"),
        ("atom_AfterRestSiteHeal", "AfterRestSiteHeal", "事件通知", "无（通知型）"),
        ("atom_AfterRestSiteSmith", "AfterRestSiteSmith", "事件通知", "无（通知型）"),
        ("atom_AfterRewardTaken", "AfterRewardTaken", "事件通知", "无（通知型）"),
        ("atom_AfterShuffle", "AfterShuffle", "事件通知", "无（通知型）"),
        ("atom_AfterStarsGained", "AfterStarsGained", "事件通知", "无（通知型）"),
        ("atom_AfterStarsSpent", "AfterStarsSpent", "事件通知", "无（通知型）"),
        ("atom_AfterSummon", "AfterSummon", "事件通知", "无（通知型）"),
        ("atom_AfterActEntered", "AfterActEntered", "事件通知", "无（通知型）"),
        ("atom_AfterBlockCleared", "AfterBlockCleared", "事件通知", "无（通知型）"),
        ("atom_AfterBlockGained", "AfterBlockGained", "事件通知", "无（通知型）"),
        ("atom_AfterCardEnteredCombat", "AfterCardEnteredCombat", "事件通知", "无（通知型）"),
        ("atom_AfterCreatureAddedToCombat", "AfterCreatureAddedToCombat", "事件通知", "无（通知型）"),
        ("atom_AfterCurrentHpChanged", "AfterCurrentHpChanged", "事件通知", "无（通知型）"),
        ("atom_AfterGoldGained", "AfterGoldGained", "事件通知", "无（通知型）"),
        ("atom_AfterEnergyReset", "AfterEnergyReset", "事件通知", "无（通知型）"),
        ("atom_AfterEnergySpent", "AfterEnergySpent", "事件通知", "无（通知型）"),
        ("atom_AfterBlockBroken", "AfterBlockBroken", "事件通知", "无（通知型）"),
        ("atom_AfterCardGeneratedForCombat", "AfterCardGeneratedForCombat", "事件通知", "无（通知型）"),
        ("atom_AfterDiedToDoom", "AfterDiedToDoom", "事件通知", "无（通知型）"),
        ("atom_AfterHandEmptied", "AfterHandEmptied", "事件通知", "无（通知型）"),
        ("atom_AfterOstyRevived", "AfterOstyRevived", "事件通知", "无（通知型）"),
        ("atom_AfterPotionDiscarded", "AfterPotionDiscarded", "事件通知", "无（通知型）"),
        ("atom_AfterPotionProcured", "AfterPotionProcured", "事件通知", "无（通知型）"),
        ("atom_AfterForge", "AfterForge", "事件通知", "无（通知型）"),
        ("atom_AfterTakingExtraTurn", "AfterTakingExtraTurn", "事件通知", "无（通知型）"),
        ("atom_AfterCardChangedPiles", "AfterCardChangedPiles", "事件通知", "无（通知型）"),
        ("atom_AfterItemPurchased", "AfterItemPurchased", "事件通知", "无（通知型）"),
        ("atom_AfterMapGenerated", "AfterMapGenerated", "事件通知", "无（通知型）"),
        ("atom_AfterPreventingDraw", "AfterPreventingDraw", "事件通知", "无（通知型）"),
        ("atom_AfterOrbChanneled", "AfterOrbChanneled", "事件通知", "无（通知型）"),
        ("atom_AfterOrbEvoked", "AfterOrbEvoked", "事件通知", "无（通知型）"),
        ("atom_AfterPowerAmountChanged", "AfterPowerAmountChanged", "事件通知", "无（通知型）"),
        ("atom_AfterPreventingBlockClear", "AfterPreventingBlockClear", "事件通知", "无（通知型）"),
        ("atom_AfterPreventingDeath", "AfterPreventingDeath", "事件通知", "无（通知型）"),
        ("atom_AfterArrowDislodged", "AfterArrowDislodged", "事件通知", "无（通知型）"),
        ("atom_AfterArrowImpaled", "AfterArrowImpaled", "事件通知", "无（通知型）"),
        ("atom_AfterArrowShot", "AfterArrowShot", "事件通知", "无（通知型）"),
        ("atom_AfterAttack", "AfterAttack", "事件通知", "无（通知型）"),
        ("atom_AfterDamageGiven", "AfterDamageGiven", "事件通知", "无（通知型）"),
        ("atom_AfterFlush", "AfterFlush", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingBlockAmount", "AfterModifyingBlockAmount", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingCardPlayCount", "AfterModifyingCardPlayCount", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingCardRewardOptions", "AfterModifyingCardRewardOptions", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingDamageAmount", "AfterModifyingDamageAmount", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingEnergyGain", "AfterModifyingEnergyGain", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingGoldGained", "AfterModifyingGoldGained", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingHandDraw", "AfterModifyingHandDraw", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingHpLostBeforeOsty", "AfterModifyingHpLostBeforeOsty", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingHpLostAfterOsty", "AfterModifyingHpLostAfterOsty", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingOrbPassiveTriggerCount", "AfterModifyingOrbPassiveTriggerCount", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingPowerAmountGiven", "AfterModifyingPowerAmountGiven", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingPowerAmountReceived", "AfterModifyingPowerAmountReceived", "事件通知", "无（通知型）"),
        ("atom_AfterModifyingRewards", "AfterModifyingRewards", "事件通知", "无（通知型）"),
        ("atom_BeforeActEntered", "BeforeActEntered", "事件通知", "无（通知型）"),
        ("atom_BeforeAttack", "BeforeAttack", "事件通知", "无（通知型）"),
        ("atom_BeforeBlockGained", "BeforeBlockGained", "事件通知", "无（通知型）"),
        ("atom_BeforeCardAutoPlayed", "BeforeCardAutoPlayed", "事件通知", "无（通知型）"),
        ("atom_BeforeCardRemoved", "BeforeCardRemoved", "事件通知", "无（通知型）"),
        ("atom_BeforeCombatRewardOffered", "BeforeCombatRewardOffered", "事件通知", "无（通知型）"),
        ("atom_BeforeDamageReceived", "BeforeDamageReceived", "事件通知", "无（通知型）"),
        ("atom_BeforeDeath", "BeforeDeath", "事件通知", "无（通知型）"),
        ("atom_BeforeFlush", "BeforeFlush", "事件通知", "无（通知型）"),
        ("atom_BeforePotionUsed", "BeforePotionUsed", "事件通知", "无（通知型）"),
        ("atom_BeforePowerAmountChanged", "BeforePowerAmountChanged", "事件通知", "无（通知型）"),
        ("atom_BeforeRoomEntered", "BeforeRoomEntered", "事件通知", "无（通知型）"),
        ("atom_AfterAutoPostPlayPhaseEntered", "AfterAutoPostPlayPhaseEntered", "事件通知", "无（通知型）"),
        ("atom_AfterAutoPrePlayPhaseEntered", "AfterAutoPrePlayPhaseEntered", "事件通知", "无（通知型）"),
        ("atom_ModifyExtraRestSiteHealText", "ModifyExtraRestSiteHealText", "文本透传", "无（通知型）"),
        ("atom_ModifyExtraRestSiteMendText", "ModifyExtraRestSiteMendText", "文本透传", "无（通知型）"),
        ("atom_TryReplaceDefaultRoomRewards", "TryReplaceDefaultRoomRewards", "奖励替换", "无（通知型）"),
    };

    /// <summary>注册全部种子原子；重复 AtomId 由注册表覆盖。</summary>
    internal static void Seed()
    {
        foreach (var s in Seeds)
            GuAtomCatalog.Register(new AtomDef(s.Id, s.Hook, s.Form, s.Slot, 0.0, "无条件", "weak",
                ActionArgsFor(s.Form)));
    }

    /// <summary>
    /// #192 骨架：按形态给出动作参数占位键（值为空字符串，待 #172/#194 标定后回填）。
    /// 数值族不承载动作参数；非数值族先占位，避免回调层找不到参数落点。
    /// </summary>
    private static Dictionary<string, Variant> ActionArgsFor(string form)
    {
        var args = new Dictionary<string, Variant>(StringComparer.Ordinal);
        switch (form)
        {
            case "事件通知": args["actionId"] = ""; break;
            case "AND 阻止": args["blockCondition"] = ""; break;
            case "OR 触发": args["triggerCondition"] = ""; break;
            case "对象透传": args["targetObject"] = ""; break;
            case "集合原地改": args["targetKeys"] = ""; break;
            case "四段分段": args["segments"] = ""; break;
            case "文本透传": args["textKey"] = ""; break;
            case "奖励替换": args["rewardTarget"] = ""; break;
            case "TryModify out 覆盖": args["outField"] = ""; break;
            // 透传数值 / 加法复合 / 乘法复合：数值族，无动作参数。
        }
        return args;
    }

    /// <summary>种子条目数（不含注册后动态追加）。</summary>
    internal static int SeedCount => Seeds.Length;
}
