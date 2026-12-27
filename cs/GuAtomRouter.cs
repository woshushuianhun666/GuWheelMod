// 路线 B · #173 运行时路由（编译级，未接实机 Hook 补丁）。
//
// 路由职责：Hook 触发时按 HookKey + Form 分发到叠加框架已有通路；未命中原子走原本体
// 副本链（GuRelicOverlay.EnsureCopy）回退；单件路由失败独立隔离记日志，不拖垮整链。
//
// 通路族对齐现有 GuRelicOverlay 静态方法签名：
//   RunAsync            事件通知（无返回值回填，copy.Xxx()）
//   ModifyXxx           透传数值 / 加乘复合（本体副本方法，加法/乘法/透传链）
//   RunSync             集合原地改（副本直改引用集合）
//   ChainPassThroughGeneric 泛型透传（result = fn(copy, current)）
//   ChainAnd            AND 阻止（任一副本 false 即阻止，out blocker）
//   ChainOr             OR 触发（任一副本 true 即触发，out source）
//   ModifyHpLostChain   四段分段（Before/AfterOsty × Normal/Late）
//   ModifyOutOverride   TryModify out 覆盖（Normal→Late 全量）
//   TryReplaceDefaultRoomRewards 奖励替换
//   ModifyText          文本透传（仅文案，不回填数值）
#nullable enable
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>路由判定结果（#173）。</summary>
internal readonly struct AtomRoute
{
    /// <summary>通路族（对齐上方 Channel 命名）。</summary>
    public string Channel { get; }
    /// <summary>叠加框架 / 本体副本方法名（HookKey 归一后）。</summary>
    public string OverlayMethod { get; }
    /// <summary>命中的原子；空表表示无路由原子，走原本体副本链回退。</summary>
    public IReadOnlyList<AtomDef> Atoms { get; }

    public AtomRoute(string channel, string overlayMethod, IReadOnlyList<AtomDef> atoms)
    {
        Channel = channel; OverlayMethod = overlayMethod; Atoms = atoms;
    }

    /// <summary>是否有可路由原子；false ⇒ 回退 EnsureCopy 克隆链。</summary>
    public bool HasAtoms => Atoms.Count > 0;

    /// <summary>该族通路在叠加框架是否有已落地方法；false ⇒ 回退 EnsureCopy 副本链。</summary>
    public bool HasOverlayMethod => GuAtomRouter.HasChannelOverlayMethod(Channel);
}

/// <summary>Hook 键 → 叠加框架分发方法/通路名归一（权威源 _atom_dir_map.json called 段）。</summary>
internal static class GuAtomRouter
{
    /// <summary>HookKey → 首方法（目录 called 段首个非 Log 方法）；事件通知 HookKey 与方法名同形。</summary>
    private static readonly Dictionary<string, string> HookOverlay = new(System.StringComparer.Ordinal)
    {
        ["AfterActEntered"] = "AfterActEntered", ["AfterArrowDislodged"] = "AfterArrowDislodged",
        ["AfterArrowImpaled"] = "AfterArrowImpaled", ["AfterArrowShot"] = "AfterArrowShot",
        ["AfterAttack"] = "AfterAttack", ["AfterAutoPostPlayPhaseEntered"] = "AfterAutoPostPlayPhaseEntered",
        ["AfterAutoPrePlayPhaseEntered"] = "AfterAutoPrePlayPhaseEntered", ["AfterBlockBroken"] = "AfterBlockBroken",
        ["AfterBlockCleared"] = "AfterBlockCleared", ["AfterBlockGained"] = "AfterBlockGained",
        ["AfterCardChangedPiles"] = "AfterCardChangedPiles", ["AfterCardDiscarded"] = "AfterCardDiscarded",
        ["AfterCardDrawn"] = "AfterCardDrawn", ["AfterCardEnteredCombat"] = "AfterCardEnteredCombat",
        ["AfterCardExhausted"] = "AfterCardExhausted", ["AfterCardGeneratedForCombat"] = "AfterCardGeneratedForCombat",
        ["AfterCardPlayed"] = "AfterCardPlayed", ["AfterCombatEnd"] = "AfterCombatEnd",
        ["AfterCombatVictory"] = "AfterCombatVictory", ["AfterCreatureAddedToCombat"] = "AfterCreatureAddedToCombat",
        ["AfterCurrentHpChanged"] = "AfterCurrentHpChanged", ["AfterDamageGiven"] = "AfterDamageGiven",
        ["AfterDamageReceived"] = "AfterDamageReceived", ["AfterDeath"] = "AfterDeath",
        ["AfterDiedToDoom"] = "AfterDiedToDoom", ["AfterEnergyReset"] = "AfterEnergyReset",
        ["AfterEnergySpent"] = "AfterEnergySpent", ["AfterFlush"] = "AfterFlush",
        ["AfterForge"] = "AfterForge", ["AfterGoldGained"] = "AfterGoldGained",
        ["AfterHandEmptied"] = "AfterHandEmptied", ["AfterItemPurchased"] = "AfterItemPurchased",
        ["AfterMapGenerated"] = "AfterMapGenerated", ["AfterModifyingBlockAmount"] = "AfterModifyingBlockAmount",
        ["AfterModifyingCardPlayCount"] = "AfterModifyingCardPlayCount", ["AfterModifyingCardRewardOptions"] = "AfterModifyingCardRewardOptions",
        ["AfterModifyingDamageAmount"] = "AfterModifyingDamageAmount", ["AfterModifyingEnergyGain"] = "AfterModifyingEnergyGain",
        ["AfterModifyingGoldGained"] = "AfterModifyingGoldGained", ["AfterModifyingHandDraw"] = "AfterModifyingHandDraw",
        ["AfterModifyingHpLostAfterOsty"] = "AfterModifyingHpLostAfterOsty", ["AfterModifyingHpLostBeforeOsty"] = "AfterModifyingHpLostBeforeOsty",
        ["AfterModifyingOrbPassiveTriggerCount"] = "AfterModifyingOrbPassiveTriggerCount", ["AfterModifyingPowerAmountGiven"] = "AfterModifyingPowerAmountGiven",
        ["AfterModifyingPowerAmountReceived"] = "AfterModifyingPowerAmountReceived", ["AfterModifyingRewards"] = "AfterModifyingRewards",
        ["AfterOrbChanneled"] = "AfterOrbChanneled", ["AfterOrbEvoked"] = "AfterOrbEvoked",
        ["AfterOstyRevived"] = "AfterOstyRevived", ["AfterPlayerTurnStart"] = "AfterPlayerTurnStart",
        ["AfterPotionDiscarded"] = "AfterPotionDiscarded", ["AfterPotionProcured"] = "AfterPotionProcured",
        ["AfterPotionUsed"] = "AfterPotionUsed", ["AfterPowerAmountChanged"] = "AfterPowerAmountChanged",
        ["AfterPreventingBlockClear"] = "AfterPreventingBlockClear", ["AfterPreventingDeath"] = "AfterPreventingDeath",
        ["AfterPreventingDraw"] = "AfterPreventingDraw", ["AfterRestSiteHeal"] = "AfterRestSiteHeal",
        ["AfterRestSiteSmith"] = "AfterRestSiteSmith", ["AfterRewardTaken"] = "AfterRewardTaken",
        ["AfterRoomEntered"] = "AfterRoomEntered", ["AfterShuffle"] = "AfterShuffle",
        ["AfterSideTurnEnd"] = "AfterSideTurnEnd", ["AfterSideTurnStart"] = "AfterSideTurnStart",
        ["AfterStarsGained"] = "AfterStarsGained", ["AfterStarsSpent"] = "AfterStarsSpent",
        ["AfterSummon"] = "AfterSummon", ["AfterTakingExtraTurn"] = "AfterTakingExtraTurn",
        ["BeforeActEntered"] = "BeforeActEntered", ["BeforeAttack"] = "BeforeAttack",
        ["BeforeBlockGained"] = "BeforeBlockGained", ["BeforeCardAutoPlayed"] = "BeforeCardAutoPlayed",
        ["BeforeCardPlayed"] = "BeforeCardPlayed", ["BeforeCardRemoved"] = "BeforeCardRemoved",
        ["BeforeCombatRewardOffered"] = "BeforeCombatRewardOffered", ["BeforeCombatStart"] = "BeforeCombatStart",
        ["BeforeDamageReceived"] = "BeforeDamageReceived", ["BeforeDeath"] = "BeforeDeath",
        ["BeforeFlush"] = "BeforeFlush", ["BeforeHandDraw"] = "BeforeHandDraw",
        ["BeforePotionUsed"] = "BeforePotionUsed", ["BeforePowerAmountChanged"] = "BeforePowerAmountChanged",
        ["BeforeRoomEntered"] = "BeforeRoomEntered", ["BeforeSideTurnEnd"] = "BeforeSideTurnEnd",
        ["BeforeSideTurnStart"] = "BeforeSideTurnStart",
        // 透传 / 复合 / 集合 / 特权 / 分段通路
        // 数值返回值族：Overlay 同名方法（ModifyXxx 兜底族），补丁直调 + Executor.Apply 叠加。
        ["ModifyDamage"] = "ModifyDamage", ["ModifyBlock"] = "ModifyBlock",
        ["ModifyEnergyGain"] = "ModifyEnergyGain", ["ModifyGoldGained"] = "ModifyGoldGained",
        ["ModifyHandDraw"] = "ModifyHandDraw", ["ModifyMaxEnergy"] = "ModifyMaxEnergy",
        ["ModifyPowerAmountGiven"] = "ModifyPowerAmountGiven",
        ["ModifyRestSiteHealAmount"] = "ModifyRestSiteHealAmount",
        ["ModifyAttackHitCount"] = "ChainPassThroughGeneric", ["ModifyCardPlayCount"] = "ChainPassThroughGeneric",
        ["ModifyCardPlayResultLocation"] = "ChainPassThroughGeneric", ["ModifyCardRewardCreationOptions"] = "ChainPassThroughGeneric",
        ["ModifyCardRewardUpgradeOdds"] = "ChainPassThroughGeneric", ["ModifyGeneratedMap"] = "ChainPassThroughGeneric",
        ["ModifyMerchantCardPool"] = "ChainPassThroughGeneric", ["ModifyMerchantCardRarity"] = "ChainPassThroughGeneric",
        ["ModifyMerchantPrice"] = "ChainPassThroughGeneric", ["ModifyNextEvent"] = "ChainPassThroughGeneric",
        ["ModifyOddsIncreaseForUnrolledRoomType"] = "ChainPassThroughGeneric", ["ModifyOrbPassiveTriggerCount"] = "ChainPassThroughGeneric",
        ["ModifyOrbValue"] = "ChainPassThroughGeneric", ["ModifyPreBlockDamageTarget"] = "ChainPassThroughGeneric",
        ["ModifySummonAmount"] = "ChainPassThroughGeneric", ["ModifyUnblockedDamageTarget"] = "ChainPassThroughGeneric",
        ["ModifyUnknownMapPointRoomTypes"] = "ChainPassThroughGeneric", ["ModifyXValue"] = "ChainPassThroughGeneric",
        ["ModifyCardRewardAlternatives"] = "RunSync", ["ModifyKeywordsInCombat"] = "RunSync",
        ["ModifyMerchantCardCreationResults"] = "RunSync", ["ModifyRestSiteHealRewards"] = "RunSync",
        ["ModifyRestSiteOptions"] = "RunSync", ["ModifyRewards"] = "RunSync", ["ModifyShuffleOrder"] = "RunSync",
        ["TryModifyCardRewardOptions"] = "RunSync",
        ["ModifyHpLost"] = "ModifyHpLostChain",
        ["ShouldAddToDeck"] = "ChainAnd", ["ShouldAfflict"] = "ChainAnd", ["ShouldAllowAncient"] = "ChainAnd",
        ["ShouldAllowHitting"] = "ChainAnd", ["ShouldAllowMerchantCardRemoval"] = "ChainAnd", ["ShouldAllowTargeting"] = "ChainAnd",
        ["ShouldClearBlock"] = "ChainAnd", ["ShouldCreatureBeRemovedFromCombatAfterDeath"] = "ChainAnd", ["ShouldDie"] = "ChainAnd",
        ["ShouldDisableRemainingRestSiteOptions"] = "ChainAnd", ["ShouldDraw"] = "ChainAnd", ["ShouldEtherealTrigger"] = "ChainAnd",
        ["ShouldFlush"] = "ChainAnd", ["ShouldGainStars"] = "ChainAnd", ["ShouldGenerateTreasure"] = "ChainAnd",
        ["ShouldPlay"] = "ChainAnd", ["ShouldPlayerResetEnergy"] = "ChainAnd", ["ShouldPowerBeRemovedOnDeath"] = "ChainAnd",
        ["ShouldProceedToNextMapPoint"] = "ChainAnd", ["ShouldProcurePotion"] = "ChainAnd",
        ["ShouldAllowFreeTravel"] = "ChainOr", ["ShouldAllowSelectingMoreCardRewards"] = "ChainOr", ["ShouldForcePotionReward"] = "ChainOr",
        ["ShouldPayExcessEnergyCostWithStars"] = "ChainOr", ["ShouldRefillMerchantEntry"] = "ChainOr",
        ["ShouldStopCombatFromEnding"] = "ChainOr", ["ShouldTakeExtraTurn"] = "ChainOr",
        // TryModify out 覆盖（HookKey ≠ 本体方法名，别名归一）
        ["ModifyEnergyCostInCombat"] = "ModifyEnergyCost", ["ModifyStarCost"] = "ModifyStarCost",
        ["ModifyCardBeingAddedToDeck"] = "ModifyCardBeingAddedToDeck", ["ModifyPowerAmountReceived"] = "ModifyPowerAmountReceived",
        // 奖励替换 / 文本透传
        ["TryReplaceDefaultRoomRewards"] = "TryReplaceDefaultRoomRewards",
        ["ModifyExtraRestSiteHealText"] = "ModifyExtraRestSiteHealText", ["ModifyExtraRestSiteMendText"] = "ModifyExtraRestSiteMendText"
    };

    /// <summary>HookKey 归一到叠加框架方法名；无别名时原样返回。</summary>
    internal static string ResolveOverlayMethod(string hookKey)
        => HookOverlay.TryGetValue(hookKey, out var m) ? m : hookKey;

    /// <summary>方法名 → 通路族（按叠加框架现有方法签名归类）。</summary>
    internal static string ChannelOfMethod(string method) => method switch
    {
        "ChainAnd" => "ChainAnd",
        "ChainOr" => "ChainOr",
        "RunSync" => "RunSync",
        "ChainPassThroughGeneric" => "ChainPassThroughGeneric",
        "ModifyHpLostChain" => "ModifyHpLostChain",
        "TryReplaceDefaultRoomRewards" => "TryReplaceDefaultRoomRewards",
        "ModifyExtraRestSiteHealText" or "ModifyExtraRestSiteMendText" => "ModifyText",
        _ => "ModifyXxx"
    };

    /// <summary>按形态选定通路族（骨架映射，供接线对照；与 ChannelOfMethod 互为校验）。</summary>
    internal static string ChannelOfForm(string form) => form switch
    {
        "事件通知" => "RunAsync",
        "透传数值" => "ModifyXxx",
        "加法复合" => "ModifyXxx",
        "乘法复合" => "ModifyXxx",
        "乘法复合·系数" => "ModifyXxx",
        "四段分段" => "ModifyHpLostChain",
        "文本透传" => "ModifyText",
        "集合原地改" => "RunSync",
        "AND 阻止" => "ChainAnd",
        "OR 触发" => "ChainOr",
        "对象透传" => "ChainPassThroughGeneric",
        "TryModify out 覆盖" => "ModifyOutOverride",
        "奖励替换" => "TryReplaceDefaultRoomRewards",
        _ => "Unknown"
    };

    // ── 族 → 叠加框架已落地 Overlay 方法名对照（#173 对接骨架；实机回填回调时按此查签名）──
    // 方法签名以 GuRelicOverlay 对应方法为准；未落地族/无原子 ⇒ 回退 EnsureCopy 副本链。
    private static readonly Dictionary<string, string[]> ChannelOverlayMethods = new(System.StringComparer.Ordinal)
    {
        // 事件通知：逐 Hook 一个 Task After* 方法（见 GuRelicOverlay After* 系列），无单一通用方法名。
        ["RunAsync"] = System.Array.Empty<string>(),
        ["ModifyXxx"] = new[] { "ModifyDamage", "ModifyBlock", "ModifyPowerAmountGiven", "ModifyPowerAmountReceived" },
        ["ChainPassThroughGeneric"] = new[] { "ChainPassThroughGeneric" },
        ["RunSync"] = new[] { "RunSync" },
        ["ChainAnd"] = new[] { "ChainAnd" },
        ["ChainOr"] = new[] { "ChainOr" },
        ["ModifyHpLostChain"] = new[] { "ModifyHpLost" },
        ["ModifyOutOverride"] = new[] { "ModifyEnergyCost", "ModifyStarCost", "ModifyCardBeingAddedToDeck", "ModifyPowerAmountReceived" },
        ["TryReplaceDefaultRoomRewards"] = new[] { "TryReplaceDefaultRoomRewards" },
        ["ModifyText"] = new[] { "ModifyExtraRestSiteHealText", "ModifyExtraRestSiteMendText" },
    };

    /// <summary>该族通路在叠加框架是否有已落地方法（false ⇒ 回退 EnsureCopy 副本链）。</summary>
    internal static bool HasChannelOverlayMethod(string channel)
        => ChannelOverlayMethods.ContainsKey(channel);

    /// <summary>取族已落地方法名；未落地返回空数组。</summary>
    internal static string[] OverlayMethodsForChannel(string channel)
        => ChannelOverlayMethods.TryGetValue(channel, out var ms) ? ms : System.Array.Empty<string>();

    // ── 绑定层（#173 绑定表；#174 快照序列化这份结构）──────────────────────
    // R704 扩域：绑定表 key = "<Kind>|<TypeId>"，遗物/卡牌/Power 三域分键共存。

    private static string Key(AtomOwnerKind kind, string typeId) => ((int)kind) + "|" + typeId;

    private static readonly Dictionary<string, AtomBinding> Bindings = new(System.StringComparer.Ordinal);

    internal static void SetBinding(AtomBinding binding) => Bindings[Key(binding.Kind, binding.RelicTypeId)] = binding;

    internal static AtomBinding? GetBinding(AtomOwnerKind kind, string typeId)
        => Bindings.TryGetValue(Key(kind, typeId), out var b) ? b : null;

    /// <summary>遗物域旧重载（R704 前调用点不变）。</summary>
    internal static AtomBinding? GetBinding(string relicTypeId) => GetBinding(AtomOwnerKind.Relic, relicTypeId);

    internal static IReadOnlyCollection<AtomBinding> AllBindings => Bindings.Values;

    /// <summary>该 Hook 是否有可路由原子。</summary>
    internal static bool HasRoutableAtoms(string hookKey) => GuAtomCatalog.ForHook(hookKey).Count > 0;

    /// <summary>
    /// 路由判定：取挂在该 Hook 上的原子，归一通路族与方法名。
    /// 无原子 ⇒ Atoms 空，调用方回退 GuRelicOverlay 的本体副本链（EnsureCopy 克隆链）。
    /// </summary>
    internal static AtomRoute Route(string hookKey)
    {
        var atoms = GuAtomCatalog.ForHook(hookKey);
        var method = ResolveOverlayMethod(hookKey);
        var channel = ChannelOfMethod(method);
        return new AtomRoute(channel, method, atoms);
    }

    internal static void ClearBindings() => Bindings.Clear();

    /// <summary>战后清三域在场桶（避免下一局/无战斗态 fail-closed 误拦；未建桶域保持 fail-open）。</summary>
    internal static void ClearHeld() => _held.Clear();

    // ── 持有白名单（R618）：③「所有遗物分词条」开全量后，只有真在手上的遗物其词条才生效 ──
    // R704 扩域：白名单按对象域分桶（遗物持有 / 卡牌在场 / Power 在场）；未建桶的域不拦（老存档/异常保持原行为）。
    private static readonly Dictionary<AtomOwnerKind, HashSet<string>> _held = new();

    internal static void SetHeld(AtomOwnerKind kind, IEnumerable<string> names)
    {
        if (names is null) { _held.Remove(kind); return; }
        _held[kind] = new HashSet<string>(names, System.StringComparer.Ordinal);
    }

    /// <summary>遗物域旧重载（R704 前调用点不变）。</summary>
    internal static void SetHeld(IEnumerable<string> names) => SetHeld(AtomOwnerKind.Relic, names);

    /// <summary>遗物域在场类型名（R704 前调用点不变）。</summary>
    internal static IReadOnlyCollection<string> HeldNames
        => _held.TryGetValue(AtomOwnerKind.Relic, out var h)
            ? (IReadOnlyCollection<string>)h
            : System.Array.Empty<string>();

    /// <summary>没建该域白名单（老存档/异常）时不拦，保持原行为。</summary>
    internal static bool IsHeld(AtomOwnerKind kind, string typeId)
        => !_held.TryGetValue(kind, out var h) || h.Contains(typeId);

    /// <summary>遗物域旧重载（R704 前调用点不变）。</summary>
    internal static bool IsHeld(string relicTypeId) => IsHeld(AtomOwnerKind.Relic, relicTypeId);
}
