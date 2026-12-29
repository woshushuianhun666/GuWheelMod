// 蛊界转盘·独立模组入口：不依赖任何角色模组，只 patch 本体。
// 角色识别走 GuWheelChars（默认 wujimozun，可用 user://guwheel_chars.json 改名单）。
//
// ★★2026-11-29 第27轮「分组恢复」机制（用户：「分组慢慢恢复测试吧」）。
//   第26轮安全模式（只注册模型、不装补丁）实测可正常进入并游玩 ⇒ 卡死根因＝某组 Harmony 补丁。
//   本轮起用**白名单分组**逐组恢复：RestoreGroup 决定装哪一组补丁，其余保持停用。
//     0 = 安全模式（不装任何补丁，干净可玩基线）
//     1 = 战斗/经济/开局/房间/商店/幕逻辑（不含选角路径、不含卡牌描述/附魔/道属建表）← 当前
//     2 = 道痕/附魔/卡牌描述组（CardModel.*、MutableClone、DaoAutoMap 引导、道属卡面）
//     3 = 选角路径组（初始遗物/助战面板/遗物池/无色注入/初始牌组/RitsuLib 桥）← 最后，逐个二分
//   每改一组重新编译安装、实测一次；若某组恢复后卡死，即肇事组，再在该组内二分。
#nullable enable
namespace GuWheelMod;

[ModInitializer(nameof(Initialize))]
public static class GuWheelModInitializer
{
    /// <summary>当前恢复组。0=安全模式；1=战斗/经济；2=道痕/附魔；3=选角路径。</summary>
    private const int RestoreGroup = 3;

    /// <summary>
    /// 初始遗物发放独立开关（2026-11-29 第28轮）。
    /// 用户实测幽魂魔尊没有初始遗物 ⇒ 没仙窍 ⇒ 修为/经济全废。此项必须开。
    /// 它只 Patch CharacterModel.StartingRelics 的 getter，不动选角 UI，风险远低于助战面板。
    /// </summary>
    private const bool RestoreStartRelics = true;

    // ── 第 1 组：战斗/经济/开局/房间/商店/幕逻辑（不在选角渲染路径上）──
    private static readonly System.Collections.Generic.HashSet<string> Group1 = new()
    {
        // ★2026-12-20 R570：复刻「综合模组优化」(工坊 3840328728) 的两条通用项——
        //   独占全屏（NGame.ApplyDisplaySettings 后）、文本测量同帧缓存（MegaLabel.AdjustFontSize Transpiler）。
        //   都不碰模型枚举与选角渲染，归第 1 组；漏登记会被扫描器静默 skip。
        "GuExclusiveFullscreenPatch", "GuLabelMetricsPatch",
        // ★2026-12-20 R578：复刻「综合模组优化」的战斗期三条（贴图保活 / GC 延迟模式 / 帧统计）。
        //   前两条只在战斗期生效并自动收尾（60 秒上限），第三条纯只读采样；都不碰模型枚举与选角渲染。
        "GuCombatPerfStartPatch", "GuCombatPerfEndPatch", "GuCombatTextureObservePatch",
        // ★2026-12-15 第163轮：卡框材质缺失兜底（点牌组闪退）
        "GuCharacterSelectIconSafePatch", "GuCharacterSelectLockedIconSafePatch", "GuTransitionMaterialSafePatch",
        "GuCardFrameMaterialSafePatch",
        // ★2026-12-16 第239轮：选人「出发」ObjectDisposedException（转场材质已释放）⇒ 开局被整个打断。
        //   前缀里先把 *_transition_mat 这条路的缓存换成可用材质，本体那句 GetMaterial/SetMaterial 才不会炸。
        "GuTransitionRepairFadeOutPatch", "GuTransitionRepairFadeInPatch",
        // ★2026-12-15 第156轮：尊者能量盘运行时自建 + energy_qidao 图标改道
        "GuEnergyCounterSafePatch","GuEnergyIconPathPatch",
        // ★2026-12-15 第158轮：战斗背景（五域静图 + 年轮视频）挂到 NCombatRoom.SetUpBackground
        "GuBattleBackdropPatch",
        // ★2026-12-20 R567 补登：元石计数器 HUD 挂 NTopBar.Initialize Postfix（R 经济 UI 层，
        //   内部 try/catch，缺节点只少一个计数器）；Seer54 遭遇注入挂 ActModel.AllEncounters getter，
        //   开关型默认关（需 user://guwheel_seer54_on.txt 才注入），不登记 = 静默 skip。
        "GuEcoUiPatch", "GuSeer54EncounterPatch",
        // ★2026-12-26 R1059 补登（审计_补丁登记.ps1 报唯一真漏）：本体设置界面第五个 tab「皮肤调节」
        //   挂 NSettingsTabManager._Ready Postfix，纯表现层、全程 try/catch、失败只记一行日志，
        //   漏登记 = allow.Contains 判 false = 皮肤调节页从未出现过（三端同源缺的正是本体这一端，E-924）。
        "GuSkinTabPatch",
        // ★2026-12-28 R1148 补登（千问 R1145 新建 GuSkinPanelTab.cs，审计_补丁登记.ps1 报唯一真漏）：
        //   本体设置界面第六个 tab「皮肤切换器」挂 NSettingsTabManager._Ready Postfix，把选人界面那份
        //   真面板（SkinSwitcher.UI.SkinPanelHost）的折叠条挂进本体设置。纯表现层、全程 try/catch、
        //   失败只记一行日志。漏登记 = allow.Contains 判 false = 该 tab 永不出现（同 R1059/E-924 同型坑）。
        "GuSkinPanelTabPatch",
        // ★2026-12-20 R567 补登：战斗优化（贴图保活 + GC 延迟 + 帧统计，Hook AfterCombatStart/End，
        //   AssetCache.LoadAsset 反射观察，纯观测/保活，开关 user://gu_perf_off.txt）；食用怪物
        //   （Hook.AfterCombatEnd，尸体→食道道痕+随机遗物，开关 gu_eat_monster_off.txt）。
        //   均为 R569/R578 落地后漏登记，静默 skip；内部全 try/catch，归第 1 组。
        //   ★R763 去重：上面 R578 那段已经登记过同样三个名字（HashSet 会去重，但重复登记会掩盖
        //     「名字拼错」的排查——selfcheck.py 现在把重复当问题报）。
        "GuEatMonsterPatch",
        // ★2026-12-25 R963 续五：上游复用卡自测入口（Hook.BeforeCombatStart Postfix）。
        //   不登记 = 被白名单静默 skip，22:00 前实测过一次进战斗却一行「自测」日志都没有，
        //   根因就是这里漏登（补丁类带 [HarmonyPatch] 但不在 Group1/2/3）。内部全 try/catch。
        "GuGzrPowSelfTestPatch",
        // ★R1195c：战场领域乘数（Hook.ModifyDamage Postfix）。默认 Enabled=false 时第一行就 return，
        //   但**带 [HarmonyPatch] 不登记就会被白名单静默 skip** —— 登记了才谈得上"开了就生效"。
        "GuZhanChangDamagePatch",
        // ★R1201：进阶 30 被读档校验夹回 10（Progress parse: MaxAscension (30) exceeds allowed (10), clamping）。
        //   补丁类带 [HarmonyPatch] 不登记 = 被白名单静默 skip，登记了才生效。
        "GuAscKeepClampPatch",
        "GuZhanChangTurnPatch",
        "GuZhanChangCombatEndPatch",
        "GuNianTouCardPlayedPatch",
        "GuNianTouCombatEndPatch",
        // ★R1197g：耐久层接线（GuChongNaiJiu.Enabled 默认 false ⇒ 接上但不改手感）
        "GuChongNaiJiuCardPlayedPatch",
        // ★2026-12-20 R579：怪物名运行时注入（54 修士 + 10 尊者 + 古人/蛊化兽）。
        //   修「怪物名字显示成 TIAN_3914 这种代码/英文」：走 LocTable.MergeWith，不动 pck；
        //   开场再注入一次，覆盖切语言重建表的情况。内部全 try/catch，归第 1 组。
        "GuMonsterLocPatch",
        // ★2026-12-17 第294轮：gamejoy 两套命中特效（剑气 / 血神子）出牌触发
        "GuVfxFxPlayPatch",
        // ★2026-12-20 R564：卡面倾斜 + 反光带（CardTilt）。挂 NCard.UpdateVisuals/Reload/UpdateTypePlaque 的
        //   Postfix，内部全 try/catch 且缺节点只少一个反光面；着色器 res://GuZhenRen/ui/card-tilt/card-foil.gdshader
        //   已在包内。开关：CardTiltSettings.Enabled（false 时整卡回正）。漏登记 = 静默 skip。
        "CardTiltPatch",
        // ★2026-12-15 第164轮：**停用** 大爱过滤。它在 NCharacterSelectScreen.UpdateRandomCharacterVisibility
//   处引发 32 次 NRE（随机角色位持有被滤掉的 entry）⇒ 点「标准游戏」进不去选人界面。
//   文件保留，等改成"只从 UI 列表剔除、不动 AllCharacters"后再开。
        // "GuHideDaaiPatch",
        // 经济/转盘/开局/战斗
        "GuEcoNewRunPatch","GuEcoTurnStartPatch","GuEcoCardPlayedPatch","GuEcoStarEnergyPatch",
        // ★2026-12-19 R497：路线 B #174 读档建档桥（RunManager.SetUpSavedSingleplayer Postfix），
        //   开局/存档逻辑、非选角渲染路径，归第 1 组；漏登记会被扫描器静默 skip（同第51轮音乐盒）。
        "GuAtomLoadRunPatch",
        // ★2026-12-19 R501：路线 B #174 联机随从建档桥（SetUpSavedMultiplayer Postfix），同归第 1 组。
        "GuAtomLoadMultiplayerPatch",
        // ★2026-12-17 第201轮：前有古人（召唤体站位/缩放/意图/替主人格挡）+ 仙道杀招下回合能量兑现。
        //   两者都只挂 Hook.AfterPlayerTurnStart 的 Postfix，内部 try/catch 且只认本地玩家，
        //   不碰模型枚举与选角渲染路径 ⇒ 归第 1 组。
        //   ⚠ 漏登记的后果与第51轮音乐盒同型：dll 装了、日志一行都没有、用户看到"没修"。
        "GuGurenGuardTurnPatch","GuXianDaoEnergyPatch","GuGurenAbsorbPatch",
        // ★2026-12-19 R540：智道出牌/回合末分派 Hook（杀意累加、新意全局增殖、刻意保留计数）。
        //   只挂 Hook.AfterCardPlayed / Hook.AfterSideTurnEnd 的 Postfix，只认本地玩家，归第 1 组；
        //   漏登记会被扫描器静默 skip（dll 装了、日志一行都没有，等同未接线）。
        // ⚠2026-12-20 R582 复核：R540 这两组落地的类在 cs\ZhiDao\ 子目录里（GuZhiDaoHook.cs / GuZhiRenDingRelic.cs），
        //   不是死串。审计脚本曾因只扫 cs\ 顶层而误判"类不存在"——已改为递归扫描，勿再按顶层 grep 下结论。
        "GuZhiDaoHook","GuZhiDaoTurnEndPatch",
        // ★2026-12-19 R540：人定胜天五钩子（出牌/进层/奖励/药水累加天意人意）。同归第 1 组，漏登记会被静默 skip。
        "GuRenDingCardPlayedPatch","GuRenDingRoomEnteredPatch","GuRenDingRewardTakenPatch","GuRenDingPotionProcuredPatch",
        "GuEcoGoldPatch","GuEcoCombatEndPatch","GuEcoEnergyCarryPatch","GuCurrencyRelicEnsurePatch",
        "GuEcoFloorAdvancePatch","GuEcoDeathBlockPatch","GuEcoVictoryXpPatch","GuEcoDamagePatch",
        "GuEcoMonsterRankPatch","GuEcoMonsterAttrStartPatch","GuShopYuanShiPatch","GuShopEnoughGoldPatch",
        "GuWheelNewRunPatch","GuWheelCombatPatch",
        // 四属性速度/十绝体增伤/商店/星 cap/体质
        "GuSpeedSideTurnPatch","GuSpeedPlayerTurnPatch","GuShijueDamageScalePatch",
        // ★2026-12-13 第68轮：分裂子体避让摆位（漏装＝三只子体叠在同一点，用户实测「复活位置都重叠了」）。
        //   挂 NCombatRoom.AddCreature 的 Postfix，只对本次生成的子体生效，不动本体开战排布。
        "GuSplitAddCreaturePatch",
        // ★2026-12-14 第38轮：战斗结束清空摆位登记表（对应 Loadout 2 的 ClearCombatState 做法）
        "GuSplitCombatEndClearPatch",
        // ★2026-12-18 用户定案：劲大的翻倍/分成只在战斗内有效，战斗结束原额减回。
        //   挂 Hook.AfterCombatEnd；漏登记＝道痕照样暴涨，账本一行都不会有回滚日志。
        "GuDaoHenJinDaRevertPatch",
        // ★2026-12-15 第183轮：尊者击杀「大数字 HUD」装配（你被击杀 N 次 / 尊者累计伤害）。
        //   与上面摆位补丁同一挂载体（NCombatRoom.AddCreature / _ExitTree），已实机验证可用。
        //   漏装后果＝台账照跑但屏幕上看不到数字（用户明确要"显示出来"）。
        "GuZunzheKillHudAttachPatch", "GuZunzheKillHudDetachPatch",
    // ★R861 补登（审计_补丁登记 实跑报「疑似真漏 1」）：GuCardPortraitPatch 是卡图磁盘回落的 getter 拦截，
    //   不登记 = allow.Contains(t.Name) 判 false = 一次都没装过，卡图缺图时一律空白。内部 try/catch、纯表现层 ⇒ 第 1 组。
    "GuCardPortraitPatch",
    // ★R863 补登（同一文件 R861 之后新加的姐妹补丁，审计复跑又报「疑似真漏 1」）：
    //   GuCardBigPortraitPatch 拦 CardModel.get_BigPortrait，卡图放大预览的磁盘回落；不登记则大图一律空白。
    //   与 GuCardPortraitPatch 同性质（内部 try/catch、纯表现层）⇒ 同样第 1 组。
    "GuCardBigPortraitPatch",
    // ★R1087 补登（2026-12-27）：审计同类漏登三处——
    //   ① GuTopPanelCharIconMissingGuard：R1021 那张「选人资源护栏」表里唯一没登记的一个，
    //      结果顶栏角色图标（images/ui/top_panel/character_icon_*.png）缺图时照样走本体 load → 红字，
    //      而同一文件另外三个护栏都登记了——典型的"半个护栏生效"。
    //   ② GuPreloadMissingFilterPatch：预载器 AssetLoadingSession 构造前置剔除不存在的选人图
    //      （护栏拦的是取用入口，拦不到预载器，见文件头注释与 E-880）。
    //   ③ GuModLoadTimerPatch：逐个模组量加载耗时（纯观测，启动后第 240 帧打排行表）。
    //   三者内部全 try/catch、都不改机制数值，归第 1 组。
    "GuTopPanelCharIconMissingGuard", "GuPreloadMissingFilterPatch", "GuModLoadTimerPatch",
        "GuShopHalfPricePatch","GuGoldDoublePatch","GuMasterForgeStarCapPatch",
        "GuBodyStuffBlockPatch","GuBodyObtainCostPatch","GuSenghaiHpPatch","GuBodyDrawPatch",
        // 道痕永久化(进房间自愈,不建表)/备置战斗/仙胎/命败/助战选牌/手牌上限/岔路幕
        "GuDaoHenPermanentPatch","GuBenchBoostCombatStartPatch","GuBenchBoostCreatureAddedPatch",
        "GuBenchBoostDamagePatch","GuBenchInsertIndexPatch","GuBenchCombatEntryPatch","GuBenchRoomPatch",
        "GuXianTaiObtainPatch","GuXianTaiKillPatch","GuMingBaiAttackPatch","GuMingBaiRestorePatch",
        "SetMove","Roll","GuGurenShadowSelectorPatch","GuHandLimitPatch",
        "GuForkEnterActPatch","GuForkActPathPatch","GuForkBackgroundAssetsPatch",
        // ★2026-11-29 第28轮补入（第27轮漏装，导致用户实测三个问题）：
        //   GuXianQiaoKeyPatch  → 升仙后 F10 开福地面板（用户：「右键仙窍无法打开福地」）
        //   GuBenchDeckScreenPatch → 卡组界面挂备置交互层（用户：「卡牌备置效果无法实现」）
        //   两者都只挂输入/卡组界面，不在选角渲染路径，归第 1 组无风险。
        "GuXianQiaoKeyPatch","GuBenchDeckScreenPatch",
        // ★2026-11-29 第38轮：**右键分发补丁从来没进过白名单**。
        //   用户实测「右键成尊劫没有反应」＝根因在此：GuEcoRelicRightClickPatch
        //   挂 NClickableControl._GuiInput，负责所有蛊界遗物的左右键分流
        //   （元石/仙元石/手册/道痕谱/奇门盘/仙窍福地/成尊劫）。
        //   之前分组恢复时漏掉它，故所有遗物点击全部退回本体行为＝无反应。
        "GuEcoRelicRightClickPatch",
        // ★2026-11-29 第43轮：天意侵蚀 + 天道代打（参考赛尔号「混沌化身 / 魔君接管」全部代码）。
        //   侵蚀计数由遗物「每打出 1 张牌 +9」累积，每跨过 99 层触发：
        //   天道代打（自动打出手牌，优先高费）+ 天道化身（常驻到战斗结束）+ 抽 9 张 + 3 点能量。
        //   三个补丁都只挂 Hook.xxx 的 Postfix 且内部 try/catch，不碰模型枚举，归第 1 组无风险。
        "GuTianYiCardPlayedPatch","GuTianYiTurnStartPatch","GuTianYiCombatStartPatch",
        // ★2026-11-29 第44轮：「要大爱是吧，要仙尊是吧！」= 渴求强者换名版（难度系统，独立于天意侵蚀）。
        //   开战加压 / 新怪补压 / 敌方回合首尾复原 / 战斗结束清快照 / 战后按层加码奖励。
        //   全部只挂 Hook.xxx 的 Postfix 且内部 try/catch，不碰模型枚举，归第 1 组无风险。
        "GuDaAiCombatStartPatch","GuDaAiCreatureAddedPatch",
        "GuDaAiEnemyTurnStartPatch","GuDaAiEnemyTurnEndPatch","GuDaAiCombatEndPatch",
        "GuDaAiRewardPatch",
        // ★2026-11-29 第25轮（本轮）：十大尊者 BOSS 进入最后一幕的 BOSS 池。
        //   只挂 ActModel.GenerateAllEncounters 的 Postfix（往列表追加），
        //   内部有重入闸门 + try/catch + 幂等判断，不碰选角界面与模型枚举，归第 1 组。
        "GuZunzheEncounterPatch",
        // ★R1165（2026-12-28）：敌人名字条兜底 + 取证。
        //   本体名字条只认 `Creature.Name`（→ Monster.Title → monsters/<Entry>.name），
        //   取到空串或原始键时名字条就是空的；本补丁只改返回值、只打一行日志，不碰布局/可见性，归第 1 组。
        "GuMonsterNameFallbackPatch",
        // ★2026-11-30 第47轮：**遗物栏整理（折叠隐藏 + 排序）**，参考工坊 RelicFold(3747600443)
        //   与 DixieRelicSort(3779056963)。用户需求：「参考遗物折叠隐藏 MOD 的代码，为我们模组也制作这个功能」。
        //   七个补丁全在 UI 层：零模型枚举、零数值、不读 Description、不碰选角渲染路径 ⇒ 归第 1 组。
        //     GuRelicFoldPatch           NGlobalUi.Initialize —— 注入折叠按钮（每开一局调一次）
        //     GuRelicSortPatch           NRelicInventory.Add —— MoveChild 重排（不碰模型层）
        //     GuRelicHotkeyPatch         NGame._Input —— Ctrl+R 折叠 / Ctrl+T 切排序 / Ctrl+Shift+R 复位
        //     GuRelicForceShowPatch      ShowImmediately —— 折叠态立刻重新藏回
        //     GuRelicForceAnimShowPatch  AnimShow —— 同上（本体获得遗物时会强制显示遗物栏）
        //     GuRelicSubmenuPush/PopPatch NSubmenuStack —— 有子菜单时藏按钮，免得浮在设置面板上
        //   ⚠ 与 GuXianYuanShiAnchorPatch 共用 NRelicInventory.Add 落点：仙元石先被 reparent 去金币容器，
        //     排序时按 GetParent()==inv 过滤，不会把已挪走的节点拽回遗物栏。
        "GuRelicFoldPatch","GuRelicSortPatch","GuRelicHotkeyPatch",
        "GuRelicForceShowPatch","GuRelicForceAnimShowPatch",
        "GuRelicSubmenuPushPatch","GuRelicSubmenuPopPatch",
        // ★2026-12-02「无极搜索」三个补丁。**必须逐个登记**：上面 `allow.Contains(t.Name)`
        //   会把"带 [HarmonyPatch] 但不在 Group1/Group2"的类直接跳过（第51轮音乐盒就是
        //   这个原因——装了 dll 却一行日志都没有）。
        //     GuWujiSearchCombatStartPatch      Hook.BeforeCombatStart Postfix —— 开战给玩家+怪物双方挂
        //     GuWujiSearchRemovePatch           PowerCmd.Remove Prefix —— 拦单摘与逐个清除
        //     GuWujiSearchRemoveInternalPatch   PowerModel.RemoveInternal Prefix —— 拦批量清理(绕过上面那条)
        //   禁牌本身**不需要补丁**：Power 覆写 AbstractModel.ShouldPlay 即生效
        //   （CombatState.IterateHookListeners 内有 list.AddRange(creature.Powers)）。
        //   三者都只挂 Hook/Command 层、内部 try/catch、不枚举模型、不读 Description ⇒ 归第 1 组。
        "GuWujiSearchCombatStartPatch","GuWujiSearchRemovePatch","GuWujiSearchRemoveInternalPatch",
        // ★2026-12-02 十大尊者「常驻守护 / 无敌 / 四重锁血」六个补丁。
        //   与上一批同样的理由：不在本表里就完全不会安装（第51轮音乐盒踩过）。
        //     GuZunzheGuardRemovalPatch        PowerModel.RemoveInternal Prefix —— 守护 BUFF 被移除→反噬玩家；
        //                                      同时保护锁血 Power（原 InnatePowerGuard 已合并进来，
        //                                      避免同一方法挂两个 Prefix 互相覆盖）
        //     GuZunzheEscapeImmunePatch        CreatureCmd.Escape Prefix —— 免疫扫荡/逃跑（针对一将成名扫荡）
        //     GuZunzheKillGuardPatch           CreatureCmd.KillWithoutCheckingWinCondition —— 拦硬杀
        //     GuZunzheDirectVictoryGuardPatch  CombatManager.EndCombatInternal —— 拦直胜
        //     GuZunzheMaxHpLockPatch           Creature.SetMaxHpInternal —— 拦抬上限
        //   ⚠ 全部只挂 Command/Hook/Model 层、内部 try/catch、带收尾豁免 ⇒ 归第 1 组。
        "GuZunzheGuardRemovalPatch","GuZunzheEscapeImmunePatch",
        "GuZunzheKillGuardPatch","GuZunzheDirectVictoryGuardPatch",
        "GuZunzheMaxHpLockPatch",
        // ★★★2026-12-13 第35轮：**第34轮新增的三个守卫补丁从来没登记过** ⇒
        //   `allow.Contains(t.Name)` 判 false → 直接 continue → 一次都没装过。
        //   这是"装了但没生效"的第三次踩坑（第40/51/53 轮均同因）。
        //     GuZunzheWinCheckGuardPatch       CombatManager.CheckWinCondition() Prefix —— 拦胜利判定（真实链路）
        //     GuZunzheDetachGuardPatch         CombatState.RemoveCreature Prefix —— 拦"先血清零再摘人"
        //     GuZunzheRemoveCreatureGuardPatch CombatManager.RemoveCreature Prefix —— 拦注销
        //   三者只挂 CombatManager/CombatState 层、内部 try/catch、带 RefuseDetach 收尾豁免 ⇒ 归第 1 组。
        "GuZunzheWinCheckGuardPatch","GuZunzheDetachGuardPatch","GuZunzheRemoveCreatureGuardPatch",
        // ★★★2026-12-14 第37轮：判死误杀的卡源闸门。
        //   事故：整局一张牌没出（`Player 1 chose cards []`），开战第 1 回合就被判
        //   「玩家触犯『对尊者施加异常状态』→ 直接死亡」。根因是 `Strike` 只判 `giver.IsPlayer`，
        //   而 applier 会被第三方补丁改写，我方自己也有多处「以玩家作 applier 给敌方挂状态」的
        //   系统派发（十绝体缓慢 / 奇门满盘 / 天道改造）。
        //   修法：`PowerModel.TryModifyPowerAmountReceived` 签名里**没有** cardSource，
        //   只能在 `PowerCmd` 层把这个事实记下来供 Power 钩子查询 ⇒ 挂两个 Prefix：
        //     GuZunzheCardSourceApplyPatch   PowerCmd.Apply        （主路）
        //     GuZunzheCardSourceModifyPatch  PowerCmd.ModifyAmount （叠层/偷取/削减路；
        //                                    Apply 在目标已有同类实例时会转调它，只挂 Apply 会漏）
        //   两者都只写 AsyncLocal + Finalizer 复位，不改返回值 ⇒ 归第 1 组。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34 轮均踩过）。
        "GuZunzheCardSourceApplyPatch","GuZunzheCardSourceModifyPatch",
        // ★2026-12-13 第35轮：每回合「随机 9 意图 + 固定召唤」。
        //   挂 MonsterModel.RollMove 的 Postfix —— 掷招后整体替换本回合 NextMove。
        //   RollMove 全库只有两个调用入口，恰好覆盖「登场首招」与「每回合换招」：
        //     CombatManager.cs:1187  AfterCreatureAdded（登场首招）
        //     Creature.cs:551        PrepareForNextTurn（CombatManager.cs:765 每玩家回合开始逐个调）
        //   Creature.cs:553-557 在 RollMove 之后立刻 RefreshIntents ⇒ 时序天然对齐。
        //   ⚠ 不走 Creature.PrepareForNextTurn Prefix：那条管不到登场首招，
        //     会让第一回合只显示原招式（本轮自我否决路线）。
        //   只对 GuZunzheMonsterBase 生效，内部 try/catch ⇒ 归第 1 组。
        //   ⚠ 不登记在这里 = 一次都不会装（本轮刚踩过）。
        "GuZunzheRandomIntentPatch",
        // ★★★2026-12-14 第40轮：尊者「先手 + 双方各连动 9 回合」。
        //   ⚠ 与上面同理：不登记进本表 = 一次都不会装。
        //     GuZunzheFirstStrikeBootPatch     Hook.BeforeCombatStart Postfix —— 开战把行动方改成 Enemy
        //                                      （照赛尔号 A30 正文：设 CurrentSide=Enemy 即可让怪物先手，
        //                                        主循环 while(turnState.IsLive) 会自己按 CurrentSide 分派）
        //     GuZunzheFirstStrikeSwitchPatch   CombatManager.SwitchSides Postfix —— 玩家回合交回时再翻转回敌方续手
        //                                      （SwitchSides 是 private，Harmony 按名匹配不受访问级别限制）
        //     玩家侧的额外回合走官方 AbstractModel.ShouldTakeExtraTurn(Player)，不需要补丁。
        //   两者都同步、不 await、内部 try/catch、只对场上存活的 GuZunzheMonsterBase 生效 ⇒ 归第 1 组。
        "GuZunzheFirstStrikeBootPatch","GuZunzheFirstStrikeSwitchPatch",
        // ★★★2026-12-14 第41轮：尊者「免疫击晕」（用户：「要为尊者免疫击晕和封属性和封攻击意图」）。
        //   本体**没有**击晕免疫钩子（grep Hook.cs/AbstractModel.cs 的 Stun|Seal|Disable 只命中
        //   ShouldDisableRemainingRestSiteOptions 等无关项），必须走 Harmony。
        //   拦 `Creature.StunInternal`（Creature.cs:524，全库唯一真正落地击晕的方法，
        //   CreatureCmd.cs:1014 是它唯一内部调用点；其余 19 处都是 await CreatureCmd.Stun）。
        //   Prefix 返回 false 直接跳过 ⇒ 意图根本不会被改成 STUNNED，最干净的免疫方式。
        //   只对 GuZunzheMonsterBase 生效、内部 try/catch、异常放行原逻辑 ⇒ 归第 1 组。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34 轮均踩过这个坑）。
        //   封印类（封属性/封攻击意图）不需要补丁：已并入
        //   GuZunzheEternalGuardPower.TryModifyPowerAmountReceived 的第 4.5 分支（按类型名含 Seal 判）。
        "GuZunzheStunImmunePatch",
        // ★第42轮：int32 溢出兜底（GuInt32OverflowGuard.cs）。
        //   拦本体 AttackIntent.GetSingleDamage（AttackIntent.cs:84，**非虚方法**，子类无法覆写）。
        //   原实现末行 `return Math.Max(0, (int)num)` 无饱和：伤害超 21.47 亿即抛
        //   OverflowException，而调用它的两条路都是渲染刷新（hover tips / UpdateVisuals），
        //   异常顺着 CombatManager.<ExecuteEnemyTurn> 冒泡 ⇒ **战斗彻底卡死**（R42 实机 108 次）。
        //   Prefix 全接管 + 饱和转换，内部逐字复刻本体的 Hook.ModifyDamage 11 参调用，
        //   语义与原方法一致，唯一差别是不再抛异常。异常一律放行原逻辑 ⇒ 归第 1 组。
        //   ⚠ 不登记在这里 = 装了也一次不生效（第40/51/53/34 轮均踩过）。
        "GuInt32OverflowGuardPatch",
        // ★2026-12-15 第190轮：**伤害结算路径**的同源溢出兜底（R42 那道只管意图/UI 显示路径）。
        //   实机 godot(5).log:19985 —— CreatureCmd.GetDamageResults 内 (int)num 抛
        //   OverflowException，本体原话 "the combat is stuck until the room is restarted"
        //   ⇒ 回合循环被炸死 = 用户看到的「战斗卡死、尊者不执行回合」。
        //   故：①Prefix 钳 GetDamageResults 入参 damage；②Postfix 钳 Hook.ModifyHpLost 返回值
        //   （同一方法体内另有一条由该钩子喂进来的 (int) 强转，光钳入参不够）。
        //   上限取 1e9，与本体 SetMaxHpInternal / DynamicVar 同一口径。异常一律放行本体。
        //   ⚠ 不登记在这里 = 装了也一次不生效。
        "GuDamageInt32ClampPatch",
        "GuHpLostClampPatch",
        // ★第191轮补：`Hook.ModifyDamage` 是上面两个钳位的**漏网通道**。
        //   CreatureCmd.cs:309 `modifiedAmount = Hook.ModifyDamage(...)` 返回的巨值
        //   既不是 GetDamageResults 的入参、又还没轮到 ModifyHpLost，
        //   中间直接喂 `(int)damageRemaining` ⇒ R191 现场 359 条「招式执行失败」的真正落点。
        //   单段招与多段招一起中招即证明与"多段逻辑"无关，是结算数值溢出。
        //   上限沿用 R190 的 1e9（与本体 SetMaxHpInternal 同口径），正常值原样放行 ⇒ 第 1 组。
        "GuModifyDamageClampPatch",
        // ★2026-12-11 同生共死的维持/补挂补丁（用户新增 BUFF 第④条：精英/BOSS 每回合保持、
        //   被驱散或复活净化抹掉后自动加回来）。只挂 Hook.AfterSideTurnStart 的 Postfix，
        //   void + fire-and-forget（照 GuDaAiEnemyTurnStartPatch 写法），形参取 participants
        //   （不用不存在的 CombatManager.State）⇒ 归第 1 组。
        //   ⚠ 不登记进本表会被**静默跳过**（第 51 轮音乐盒教训）。
        "GuTongShengMaintainPatch",
        // ★2026-12-11 第53轮：赛尔号「怪物特殊能力」注入（40 项，见 GuMonsterAbilityPatch.cs）。
        //   只挂 Hook.BeforeSideTurnStart 的 Postfix，内部 try/catch + 能力默认关闭，
        //   不枚举模型、不读 Description、不碰选角渲染路径 ⇒ 归第 1 组。
        //   ⚠ 同样：不登记在这里，dll 装了也一行日志都没有。
        "GuMonsterAbilityPatch",
        // ★2026-12-11 第54轮：赛尔号「进阶难度体系 A1-A30」复刻（门槛常量见 GuDifficulty.cs）。
        //   说明：本体 AscensionLevel 枚举只有 0~10，全部判定走 IRunState.AscensionLevel 整数比较。
        //   ① 上限解锁 5 个（把选角/读档/通关三处上限从 10 抬到 20）：
        //      GetMaxAllowed 一处即可救活 RunState.FromSerializable→ClampToMode 的读档链路。
        //      ⚠ ProgressState.ClampCharacterStatsFields 刻意不接管（字面量 10 改不了、整方法风险大），
        //        改由「通关时 Increment 直接把上限写到 20」绕过；副作用是解锁进度界面仍显示 10，
        //        但实际可选到 20 —— 这是有意的取舍，见 GuAscensionCapPatch.cs 头注释。
        //   ② 难度项 11 个：只挂 Odds/Hook/Rewards 的 Postfix，内部 try/catch，
        //      不改任何 public static 概率字段（避免跨局污染，第 22 轮教训）⇒ 全部归第 1 组。
        //   ⚠ 不登记在这里，dll 装了也一行日志都没有（第 40/51/53 轮三次踩坑）。
        "GuAscCapGetMaxAllowedPatch","GuAscCapClampPatch",
        "GuAscCapIncrementSinglePatch","GuAscCapIncrementMultiPatch",
        "GuAscCapPanelPatch",
        "GuAscCapCharStatsClampPatch",
        // ★R1211（2026-12-29）：选角后大厅档位取证 + 补齐（本体
        //   SetSingleplayerAscensionAfterCharacterChanged 之后打真值，并把被压低的档位补回）。
        "GuAscCapSelectDiagnosePatch",
        // ★R1213（2026-12-29 21:34）：用户手选档位记忆 + preferred 守卫。
        //   本体 SetAscensionInternal(sync) 每次都调 UpdatePreferredAscension 把 preferred 写成
        //   「当前大厅档位」⇒「点满 30 → 换角色 → 换回来/直接开始」时 30 被 10 覆盖（21:27 日志实证）。
        //   ① SyncAscensionChange Postfix 记下玩家真点过的值（按角色）；
        //   ② UpdatePreferredAscension Prefix 写 preferred 前先把大厅档位补回记忆值（只抬不降）。
        "GuAscCapSyncAscensionRecordPatch",
        "GuAscCapPreferredGuardPatch",
        // ★R1114（2026-12-27）：进局前的 Min(Ascension, MaxAscension) 闸门。
        //   用户实测「面板选进阶 30，进局与左上角头像都是 10」，根因是存档读取把
        //   MaxAscension/PreferredAscension 砍回 10（日志 6 条 exceeds allowed (10), clamping），
        //   BeginRunLocally 再拿 10 去 Min。取角色统计时把上限放到 30（开关关则不动）。
        "GuAscCapStatsGetterPatch",
        // ★R1161（2026-12-28）：BeginRunLocally 的 Min 正面拦截。
        //   实测 godot2026-12-28T21.01.05.log：面板点到 30（L11373-11376 preferred 29/30），
        //   进局仍是 Ascension: 10（L11383）—— 那一刻角色统计 MaxAscension 已回落到 10。
        //   Prefix 在方法体前把选中档位写进该角色 MaxAscension，Min 两侧对齐 ⇒ 进局即 30。
        "GuAscCapBeginRunLocalPatch",
        // ★R1162（2026-12-28）：中文控制台桥——接管「ModelDb 没就绪就写死 54 卡/8 怪预设表」那一步，
        //   让控制台里能看到/使用我们 14 幕的幕内怪物与尊者怪物（实体补丁在 GuConsoleBridge.cs，
        //   因为目标是第三方模组类型，只能手工 Patch；这里登记的只是挂在本体 NDevConsole._Ready 的入口）。
        "GuConsoleBridgeDevConsoleReady",
        // ★R1115（2026-12-27）：多人局共享上限 StartRunLobby.UpdateMaxSharedAscension。
        //   原版取 Players.Min(各自 MaxMultiplayerAscension)，单人链的补丁完全覆盖不到，
        //   所以多人房选 30 也会回到 10。Postfix 在全员模组端时抬到 30 并还原房主档位。
        "GuAscCapSharedMpPatch",
        // ★#65（2026-12-25）：进阶档位文案运行时回写，与 seer 同挂 SetLanguageInternal Postfix，
        //   Priority.Last 最后 MergeWith，避免我方 LEVEL_11~30 标题/描述被第三方后写覆盖。
        "GuAscLocPatch",
        "GuAscA12PotionPatch","GuAscA15NemesisPatch","GuAscA16RarityPatch",
        // ★R1086（2026-12-27）：复刻赛尔号原表 A14/A20/A23/A26 四项（我方名称全部重起，见文件头）：
        //   A14 蛊材腾贵＝MerchantRelicEntry.CalcCost 第二个 Postfix，只涨**我方遗物** +30%
        //     （本体遗物 +75 归 A21，两条用 IsOwnRelic 分界，不会二次加价）；
        //   A20 元石枯脉＝GoldReward.Populate ⇒ Amount ×0.6（构造期 Amount=-1 不能改，
        //     且事件/卡牌金币不走 GoldReward，故只影响战后金币奖励）；
        //   A23 残息难续＝Hook.ModifyHandDraw，每回合 -4 张、保底 1 张（原表是禁切精灵，
        //     我方无该体系 ⇒ 映射为手牌资源受限，绝不抽成空手）；
        //   A26 天恩渐薄＝RewardsSet.GenerateRewardsFor，40% 确定性抹掉 PotionReward
        //     （遗物归 A17、金币归 A20，互不重叠）。
        "GuAscA14RelicMarkupPatch","GuAscA20GoldDroughtPatch",
        "GuAscA23FirstTurnCurbPatch","GuAscA26GraceFadePatch",
        // ★R1086b（2026-12-27）：「更嚎的体验」（工坊 3748889938）复刻第一批：
        //   每幕血量倍率＝Creature.ScaleMonsterHpForMultiplayer Postfix（SP 下本体体因 playerCount!=1
        //     早退，但 Postfix 照跑，且 actIndex 直接由参数给到，0 基）；
        //   更好的商店删牌＝MerchantCardRemovalEntry.DoCardRemoval Prefix（牌组 ≤25 直接返回 false）。
        "GuHaoActHpPatch","GuHaoShopRemovalGatePatch",
        "GuAscA17EliteRelicPatch","GuAscA17EmptyChestPatch","GuAscA18NoUpgradePatch",
        "GuAscA19TwinBossPatch","GuAscA22RelicRarityPatch","GuAscA24AncientHalfPatch",
        "GuAscA25StartingCursePatch","GuAscA27SkillDecayPatch",
        // ★2026-12-15 R172：珍宝贬抑第二入口（调用方自带稀有度的那条路不走 RollRarity）。
        //   与 GuAscA22RelicRarityPatch 同闸门 LvRelicDebase，只做稀有度降档、不限定候选池
        //   （限定"只要原生"会在原生池抽干后被引擎回退成头冠废遗物，见补丁头实测记录）。
        "GuAscA22RelicRaritySecondEntryPatch",
        // ★2026-12-15 R172 第3步低风险批（档位常量见 GuDifficulty.cs，文案见 ascension.json LEVEL_21/22/24）：
        //   A21 蛊材高价＝只挂 MerchantRelicEntry.CalcCost（基类是 abstract 挂不到，
        //     药水/删卡是兄弟实现，源表只涨遗物价 ⇒ 不能挂基类误伤）；
        //   A22 货架凋零＝保留格子数量、把某一格 Model 置 null，走本体已有的"售罄隐藏"分支，
        //     ⚠不走 Hook.ShouldRefillMerchantEntry —— 本体默认根本不补货，拦它零效果；
        //   A24 药瓶封量＝挂 Player.AddToMaxPotionCount（唯一"增大"入口），
        //     读档走 SetMaxPotionCountInternal、本体A4减槽走 Subtract ⇒ 都不经本补丁，
        //     所以不需要"非读档期"条件（实测 LoadingPlayer 在本体与我方代码里都不存在）。
        "GuAscA21RelicPricePatch","GuAscA22ShopWitherPatch","GuAscA24PotionSealPatch",
        // ★2026-12-15 R172 第3步 A23 永生诅咒（禁合法删卡，档位 LvEternalCurse=23）：
        //   两处出口各堵一个，全用本体官方钩子，不反射内部成员 ——
        //     商店＝Hook.ShouldAllowMerchantCardRemoval Postfix⇒false，本体 MerchantInventory.cs:156
        //       自己把 CardRemovalEntry.SetUsed()（本体 Hoarder.cs:27 就是这个通道）；
        //     营地＝CookRestSiteOption.get_IsEnabled Postfix⇒false（Cook 是 sealed 且自己覆写
        //       IsEnabled ⇒ 必须挂派生类型，挂基类会把 Heal/Smith 一起灰掉）。
        //   ★刻意**不**拦 CardPileCmd.RemoveFromDeck —— 那是玩家主动删卡的公共出口，
        //     拦它会把营地/商店/控制台三条合法路径一起吞掉；也刻意**不**封控制台。
        //   ★闸门用本体已序列化的 IRunState.TotalFloor（累计层数），不自建计数器
        //     （ExtraRunFields 四个字段全是写死的，没有给 mod 的扩展位）。
        "GuAscA23NoMerchantRemovalPatch","GuAscA23NoCookRemovalPatch",
        // ★2026-12-15 R172 第3步 A28 数值压制（档位 LvStatCrush=28，倍率用银狼源表原值不加钳位）：
        //   血量＝Creature.ScaleMonsterHpForMultiplayer Postfix（本体该方法 `if(playerCount!=1)`
        //     ⇒ 单人局本体整段不跑，倍率必须由我方自己乘，不能指望"在本体结果上再乘"）；
        //   伤害＝Hook.ModifyDamage Postfix，四道早退（previewMode!=None / hookType 不含
        //     Multiplicative / dealer 非敌方 / 排除名单）⇒ 已逐调用点证实不会双乘、
        //     也不会出现"意图数字比真实伤害小"。
        //   ★分档用本体自己的 EncounterModel.RoomType（ActModel.cs:154/159/164 就是这么筛
        //     普通/精英/首领）⇒ 不需要银狼那套 CWT 怪物类型集缓存。
        //   ★前置硬条件已具备：两处第一道判据都问 GuZunzheScaleExempt.ShouldScale（第1步交付）。
        "GuAscA28StatCrushHpPatch","GuAscA28StatCrushDamagePatch",
        // ★2026-12-15 R172 第3步 A30 终焉先手（档位 LvFinalPreempt=30，手法照抄赛尔号
        //   SeerA30FirstStrikePatch，其同款实现已在赛尔号模组内实机跑通）：
        //   主补丁＝Hook.BeforeCombatStart Postfix（Hook.cs:362 实测单重载，调用点
        //     CombatManager.cs:631 正好在第一次 StartTurn(:647) 之前）⇒ 写
        //     CurrentSide=Enemy 后首个回合直接走敌方分支；敌方招式原本是在玩家回合开头
        //     (:767-773) 才预备的 ⇒ 必须自己 PrepareForNextTurn＋Monster.OnSideSwitch。
        //   ★不会卡死/不会无限敌方回合（两条都已逐行证伪）：ExecuteEnemyTurn:1535→
        //     EndEnemyTurn:1155 必调 SwitchSides 回切玩家；而紧随的
        //     AwaitTurnEndAndSwitchSides(:672) 在 :689 见两个信号源为 null 即 return，
        //     不会 await 永不完成的任务；WaitForUnpause 等的是 CombatManager.IsPaused
        //     (只由暂停菜单置真) ≠ :618 的 ActionExecutor.Pause()。
        //   补偿补丁＝Hook.BeforeSideTurnStart Postfix：SwitchSides 回切时会把
        //     RoundNumber/玩家 TurnNumber 各多推一格 ⇒ 本体 SetupPlayerTurn 的
        //     `TurnNumber==1` 首回合特例（Innate 置顶/沉底整理）会踩空 ⇒ 我方在
        //     :748（SwitchSides 之后、:762 读 TurnNumber 之前）回退一格。
        //     （SwitchSides 本身是 private＋参数是 internal CombatTurnState ⇒ 不能直接挂，错误62。）
        //   ⚠已知固有副作用：玩家第一个真回合前 0 张手牌（初始手牌在 SetupPlayerTurn 才发），
        //     "受击触发抽牌/打牌"类效果在该回合会落空 —— 先手机制的固有语义，不修。
        "GuAscA30FirstStrikePatch","GuAscA30RoundCountFixPatch",
        // ★2026-12-15 R172 第3步 A29 三界归寂（档位 LvThreeRealms=29，七项里风险最高，单独最后做）：
        //   本体 ActMap.cs:21 的 SecondBossMapPoint 是 `virtual => null`（无 backing field），
        //     **没有任何第三首领设施** ⇒ 第三点只能 CWT 侧挂＋三处透出补丁（getter/GetPoint/HasPoint）。
        //   透出补丁必须三个类各挂：ActMap 上的 virtual 会被 StandardActMap:71/SavedActMap:22 的
        //     override 覆盖 ⇒ 挂基类拦不到派生。
        //   GetPoint 有两个重载(int,int)与(MapCoord) ⇒ 必须显式给参数类型，否则 Ambiguous 静默漏装（错误62）。
        //   ★我方比赛尔号多做的两步（都是"永久卡死玩家"级）：
        //     ①点亮第三王节点：本体 RecalculateTravelability(NMapScreen.cs:928) 点亮第二王后
        //       立即 return(:951) ⇒ 我方事后塞进字典的第三点永远点不亮 ⇒ 看得见点不动 ⇒
        //       配合拦通关就是把整局焊死。NMapPoint.State 是 public(:220) ⇒ 渲染补丁里自己置 Travelable。
        //     ②拦通关 targetCount 用**实际建成的王点数**而非配置数：本幕 AllBossEncounters
        //       池不足时按配置数 3 要求 ⇒ 玩家永远打不满 ⇒ 永远进不了下一幕。
        //   ★照抄会炸的两处已改：NBossMapPoint.Create 本体是 4 参(NBossMapPoint.cs:163)，
        //     赛尔号用 3 参（旧版）⇒ CS1501；第 3 参 bossEncounter 不能传 null，因 _Ready 直接
        //     解引用 BossNodeSpineResource ⇒ 挑不到首领遇就**不建节点**只打 Warn。
        //   ⚠有意裁剪：不接背景延长（第三王 Y≈-2322 可能在原背景可视区外）、不做顶栏第三图标、
        //     不用 RitsuLib 存档（读档靠 SetMap/RemoveStale 两个 Prefix 重新 Ensure）。
        "GuAscA29SecondBossActMapPatch","GuAscA29SecondBossStandardPatch","GuAscA29SecondBossSavedPatch",
        "GuAscA29GetPointPatch","GuAscA29GetPointCoordPatch","GuAscA29HasPointPatch",
        "GuAscA29CreateRoomPatch","GuAscA29BlockProceedPatch","GuAscA29SetMapPatch","GuAscA29RemoveStalePatch",
        // ★2026-12-13 第62轮：元素属性系统（36 属性 + 转化印记 + 属性加成 + 36 瓶药水）。
        //   只挂 ModelDb 三个药水池 getter 的 Postfix，内部 try/catch，
        //   不枚举模型、不读 Description、不碰选角渲染路径 ⇒ 归第 1 组。
        //   ⚠ 不登记在这里，36 瓶药水既抽不到、悬停也会取不到池而抛异常。
        "GuElementPotionPoolsPatch","GuElementAllPotionPoolsPatch","GuElementAllPotionsPatch",
        // ★2026-12-13 第62轮：元素属性事件的入池补丁（挂 ModelDb.AllEvents getter 的 Postfix）。
        //   同为纯追加 + try/catch，不读文案、不碰渲染 ⇒ 第 1 组。
        //   ⚠ 不登记 ⇒ 事件永远抽不到（模型库能取到，但不在任何池里）。
        "GuElementEventPoolPatch",
        // ★2026-12-13 用户点名「全部实装」的两个补丁。两者一直都在源码里，
        //   但**从未登记进白名单** ⇒ `allow.Contains(t.Name)` 判 false ⇒ 一次都没装过。
        //   这就是用户说的「遗物栏 Add 拦截没生效」的根因（不是逻辑写错，是压根没加载）。
        //     GuXianYuanShiAnchorPatch     NRelicInventory.Add 的 Postfix —— 仙元石遗物节点
        //                                  Reparent 到顶栏金币容器旁，并把 MouseFilter 设 Stop
        //                                  独占悬停（否则会同时弹金币的"高塔货币"提示）。
        //                                  只在 Add 时动 UI 节点，不枚举模型、不读 Description。
        //     GuRelicPoolDiagnosticPatch   RelicModel.Pool getter 的 **Finalizer** —— 纯探针：
        //                                  **不赋值 __result、不赋值 __exception**，异常照旧向上抛，
        //                                  只在日志打一条带调用栈的「不在任何掉落池」记录。
        //                                  不改任何游戏行为，故归第 1 组；出问题时可据此直接定位。
        "GuXianYuanShiAnchorPatch","GuRelicPoolDiagnosticPatch",
        // ★2026-12-14 第124轮：蛊界遗物「真正进池、能掉落 + 可重复获得」（用户点名要求）。
        //   第37轮之前只挂 GenerateAllRelics 的 Postfix，那只解决「悬停取池不崩」；
        //   本体抽奖走的是 RelicGrabBag（开局快照 + 只认 Common/Uncommon/Rare/Shop 四档），
        //   我方 Starter/Event/Ancient 全被过滤 ⇒ 一件也掉不出来。三个补丁：
        //     GuRelicBagPopulatePatch  RelicGrabBag.Populate(Player,Rng) Postfix —— 按稀有度映射把
        //                              全部蛊界遗物（含初始遗物）补进袋子
        //     GuRelicStackablePatch    RelicModel.get_IsStackable Postfix —— 我方遗物一律可叠，
        //                              否则 Obtain 会把它从袋子里摘掉，「一局只能见一次」
        //     GuRelicReaddPatch        RelicCmd.Obtain Postfix —— 获得后回填一件 canonical，可再抽到
        //   三者只碰袋子私有字典 / 是一个 getter / 一个命令的 Postfix，内部全 try/catch，
        //   不读 Description、不枚举选角渲染路径 ⇒ 归第 1 组。
        "GuRelicBagPopulatePatch","GuRelicStackablePatch","GuRelicReaddPatch",
        // ★R599 本体叠加真发放层配套（2026-12-25 #66 三查补登记）：初始遗物快照 / 叠加遗物
        //   隐藏图标 / 读档清理半套。源码在 GuRelicBorrow.cs，此前编译进 dll 但漏进白名单被静默 skip。
        "GuRelicStartingSnapshotPatch","GuRelicHideBorrowedPatch",
        "GuRelicHideBorrowedRemovePatch","GuRelicBorrowLoadPatch",
        // ★2026-12-13 第115轮：「流派境界战前注入」用户实测「战前按流派发 BUFF 没生效」。
        //   根因与上一条同源：源码一直在、dll 也一直在包里，但**从未登记进白名单** ⇒
        //   `allow.Contains(t.Name)` 判 false ⇒ 一次都没安装过（日志里连一行都没有）。
        //   它只挂 Hook.BeforeCombatStart 的 Postfix，内部全 try/catch，不枚举模型、
        //   不读 Description、不碰选角渲染路径 → 与已登记的 GuWujiSearchCombatStartPatch
        //   同一挂载点、同一写法（那条已实机验证可用）⇒ 归第 1 组。
        "GuLiuPaiBuffPatch",
        // ★2026-12-13 第116轮：「永世不屈（永生）整套零触发」用户实测：挡战败、挡死亡、
        //   挡杀怪判胜、挡 BUFF 被清除 —— 四类拦截行为全无。
        //   根因与上两条**完全同源且更严重**，共四条（逐条实证，非推测）：
        //     ① 下面这批类**一个都没登记** ⇒ `allow.Contains(t.Name)` 判 false ⇒ 7 个补丁
        //        一次都没安装过（不是逻辑写错，是压根没加载）。
        //     ② GuYongSheng.ApplyToMe 原写法只挂 BUFF、**从不调 GuYongShengRules.OnGrant()**
        //        ⇒ _granted 恒 false ⇒ ShouldHave 恒 false ⇒ Gate.Active 恒 false
        //        ⇒ 四个 Prefix 全部 return true 放行。即使 buff 挂上也一次都不拦。（已修）
        //     ③ ApplyToMe 在本模组 cs/ 内**零调用方**；唯一调用方是未装机的外部空窍链
        //        （已装模组 dll 内无 GuChainBridge 符号）⇒ 授予入口是死路。
        //        故新增 GuYongShengGrantPatch 由本模组自己每场开战授予。
        //     ④ 缺「削生命上限」那道闸门（参考模组有此道）：上限被削到 0 直接判死，
        //        不经过 KillWithoutCheckingWinCondition ⇒ 可整套绕过。故新增 GuYongShengMaxHpPatch。
        //   这 9 个类只挂 CombatManager / CreatureCmd / PowerCmd / PowerModel / Creature /
        //   Hook 的固定方法，全部内部 try/catch、异常一律 return true 放行本体流程，
        //   不枚举模型、不读 Description、不碰选角渲染路径 ⇒ 归第 1 组。
        "GuYongShengGrantPatch","GuYongShengDefeatPatch","GuYongShengPlayerDeathPatch",
        "GuYongShengKillPatch","GuYongShengRemovePatch","GuYongShengRemoveInternalPatch",
        "GuYongShengMassClearPatch","GuYongShengMaintainPatch","GuYongShengMaxHpPatch",
        // ★R675（用户：BUFF 会慢慢消失 → 所有怪物都要有常驻 power 无论怎样）：
        //   四个类挂 PowerCmd.Remove(PowerModel) / PowerModel.RemoveInternal / PowerModel.SetAmount /
        //   Creature.RemoveAllPowersInternalExcept / Hook.AfterSideTurnStart，全内部 try/catch、
        //   异常一律放行本体、不改数值语义（只拦我们记账过的那些 Power）、不枚举模型 ⇒ 归第 1 组。
        //   ⚠ 不登记 = 一次都不会装（第40/51/53/34/139/675 轮同一个坑）。
        "GuMonsterBuffGuardRemovePatch","GuMonsterBuffGuardRemoveInternalPatch",
        "GuMonsterBuffGuardAmountPatch","GuMonsterBuffGuardTurnPatch","GuMonsterBuffGuardMassClearPatch",
        // ★R676：记账面放大 —— PowerModel.ApplyInternal 的 Postfix，任何怪身上任何正面增益都记一笔。
        "GuMonsterBuffGuardSnapshotPatch",
        // ★2026-12-14 第125轮：尊者语音气泡（用户点名：卡牌指向尊者 / 尊者出招 都要冒方框+语音）。
        //   三个类分别挂 Hook.BeforeCardPlayed / MonsterModel.PerformMove / Hook.BeforeDeath，
        //   全内部 try/catch、异常一律不冒泡（NativeAOT 下异常路径易 AV），
        //   不枚举模型、不读 Description、不碰选角渲染路径 ⇒ 归第 1 组。
        "GuBossVoiceCardPatch","GuBossVoiceMovePatch","GuBossVoiceDeathPatch",
        // ★2026-12-14 第139轮：**「点继续卡死」回归**（R106 的同一坑第二次发作）。
        //   现场：`NTopBar.Initialize` 取幽魂魔尊角色小图 `character_icons/youhun_mo_zun_character_icon.tscn`
        //   抛 AssetLoadException ⇒ `NGlobalUi.Initialize` 五步顺序执行在第一步就断
        //   ⇒ `NMapScreen._runState` 恒 null ⇒ 每次「继续」都
        //   `Hook.ShouldProceedToNextMapPoint(null)` NRE ⇒ 事件房间点继续必卡。
        //   R106 当年的 `CharacterModel.Icon` 兜底 + `ShouldProceedToNextMapPoint` 前缀
        //   在这一轮重构里**丢了**（cs/ 里 QGW_ 前缀 0 命中），故本轮重建两道闸：
        //     GuGlobalUiSafeInitPatch  NGlobalUi.Initialize Prefix —— 五步各自 try/catch，
        //                              缺图只跳过 TopBar，MapScreen 照常拿到 runState
        //     GuProceedGatePatch       Hook.ShouldProceedToNextMapPoint Prefix —— runState 为 null
        //                              直接放行；监听器 null/抛异常一律跳过，不让它炸到调用方
        //   两者都只挂 UI 启动与一个只读 hook、内部全 try/catch、不改数值、不枚举模型 ⇒ 归第 1 组。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34/139 轮均踩过）。
        "GuGlobalUiSafeInitPatch","GuProceedGatePatch",
        // ★2026-12-14 第145轮：**先认真美术，再谈占位**。
        //   R144 的 `GuPlaceholderAssetPatch`（拦 private `AssetCache.GetAsset(string)`）实机根本没装上：
        //   `AccessTools.Method(...,"GetAsset",new[]{typeof(string)})` 撞上 `GetAsset(string)` 私有 +
        //   `GetAsset<TS>(string)` 泛型两个同名同参 ⇒ TargetMethod 抛异常、整个补丁类被跳过（log 623 行），
        //   所以 top_panel / map_marker / run_history 那批贴图一个都没兜住。
        //   本轮改成五个**无歧义公有方法 + 声明式挂载**，并且第一动作是**路径翻译**：
        //     幽魂 Id.Entry = youhun_mo_zun_character，包里真美术叫 you_hun_mo_zun_*（YouHunMoZun.pck）
        //     无极 Id.Entry = wuji_mo_zun_character，包里真美术叫 wujimozun_*（ExampleMod.pck）
        //   翻译成功就改 `ref path` 走本体加载器 → 看到的是真立绘，不是紫色占位块。
        //     GuPlaceholderIconScenePatch     GetScene                立绘/小图/能量珠/拖尾
        //     GuPlaceholderTexturePatch       GetTexture2D            顶栏头像/地图标记
        //     GuPlaceholderCompressedPatch    GetCompressedTexture2D  MapMarker（PortableCompressed 占位）
        //     GuPlaceholderMaterialPatch      GetMaterial             选人转场材质
        //     GuPlaceholderLoadRedirectPatch  LoadAsset(string)       总漏斗，只翻译不造资源
        //   五个都只读路径/本地 PNG、内部全 try/catch、认不得的一律 return true 放行 ⇒ 归第 1 组。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34/139/143/144 轮均踩过）。
        "GuPlaceholderIconScenePatch","GuPlaceholderTexturePatch","GuPlaceholderCompressedPatch",
        "GuPlaceholderMaterialPatch","GuPlaceholderLoadRedirectPatch",
        // ★R762（2026-12-24）：开局预加载（`AssetLoadingSession` 构造，sts2.dll 内线程加载）
        //   完全绕开上面五个 AssetCache 入口 ⇒ 包里没有 energy_guzhenren / energy_mengdao /
        //   character_icon_*_fang_yuan_character 时，每条各刷一条 "Failed to load resource synchronously"，
        //   玩家侧是能量球/顶栏头像空白。该补丁只在构造时整批换路径，缺图才换、换不到放行 ⇒ 第 1 组。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34/139/143/144 轮均踩过）。
        "GuPlaceholderPreloadPatch",
        // ★R763（2026-12-24）：第三方 DixieRelicSort 的 `Reorder` 没有「还在不在本栏」的判定，
        //   我们挪去金币旁的仙元石 holder 仍留在 `_relicNodes` 里 ⇒ 整局 128 条
        //   `ERROR: Child is not a child of this node.`。该 Prefix 只在发现「有节点已不是本栏子节点」时
        //   跳过对方这一轮重排（排序由我们自己的 GuRelicSortPatch 接管），对方未安装则整类不装 ⇒ 第 1 组。
        "GuDixieRelicSortGuardPatch",
        // ★2026-12-16 第197轮：火堆「炼蛊」六道（合炼/逆炼/升炼/平炼/残炼/炼己）。
        //   GuLianRestSiteInjectPatch  Postfix Hook.ModifyRestSiteOptions(IRunState,Player,ICollection)
        //     —— 本体 RestSiteOption.Generate 末尾固定调这个分发器，往集合里加一个我方入口；
        //     只在进火堆那一刻跑，不读 Description、不建表、不枚举模型，且本地化没注入成功时
        //     干脆不加（避免基类 Title 找键抛 LocException），风险等同上面那批 ⇒ 归第 1 组。
        //   GuLianRestSiteIconPatch    Prefix  RestSiteOption.get_Icon（非虚属性，只能 Harmony）
        //     —— 只认我方 OptionId，其余选项原样 return true 放行；图用包里已实存的
        //     res://images/relics/gu_tian_dao_relic.png，不新增素材、不重导 pck。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34/139/143/144 轮均踩过）。
        "GuLianRestSiteInjectPatch","GuLianRestSiteIconPatch",
        // ★2026-12-16 第197c轮：六法「每次进炉限一次」的次数重置。
        //   GuLianQuotaResetPatch Postfix NRestSiteRoom._Ready()（无参，override void）
        //     —— 只清一张进程级 HashSet 并刷我方面板按钮文案，不读模型、不建表、不枚举，
        //     内部全 try/catch ⇒ 归第 1 组。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34/139/143/144 轮均踩过）。
        "GuLianQuotaResetPatch",
        // ★R341 · 十六件仙蛊/杀招复刻遗物的战斗触发分派（开场/回合末/击杀/战后/获得/减伤）。
        //   与 GuBenchBoost* / GuXianTaiKillPatch 同口径：只在持有判定后发命令，内部全 try/catch，
        //   不读 Description、不建表、不枚举模型 ⇒ 归第 1 组。漏登记＝编译过但一次都不挂。
        "GuXianGuCombatStartPatch","GuXianGuSideTurnEndPatch","GuXianGuAfterDeathPatch",
        "GuXianGuCombatEndPatch","GuXianGuObtainPatch","GuXianGuDingLiPatch",
        // ★R363 后 · 第二批赛尔复刻遗物分派（开战/回合末/获得），同口径只持有判定后发命令 ⇒ 第 1 组。
        "GuSeerCombatStartPatch","GuSeerSideTurnEndPatch","GuSeerObtainPatch",
        // ★R371 · 第三批复刻遗物分派（开战/回合开始/回合末/受伤修正/获得），同口径 ⇒ 第 1 组。
        "GuSeer2CombatStartPatch","GuSeer2SideTurnStartPatch","GuSeer2SideTurnEndPatch",
        "GuSeer2ModifyDamagePatch","GuSeer2ObtainPatch",
        // ★R660 第四批复刻遗物分派（2026-12-25 #66 三查补登记）：回合末/回合开始/抽牌数/获得/进房。
        //   源码在 GuSeerRelicHooks2.cs，此前编译进 dll 但漏进白名单被静默 skip；内部全 try/catch。
        "GuSeer3SideTurnEndPatch","GuSeer3SideTurnStartPatch","GuSeer3HandDrawPatch",
        "GuSeer3ObtainPatch","GuSeer3RoomEnteredPatch",
        // ★R943（2026-12-25）：蛊虫类遗物「受到伤害后 → 每次体力值变化时」的口径统一——
        //   GuSeerHpChangedPatch  Postfix Hook.AfterCurrentHpChanged(IRunState,ICombatState?,Creature,decimal)
        //     —— 蛰肤/搏力/拾金/火猴四件从「开场挂一次性 Power、掉血后自移除」改成
        //     每次体力值变化（掉血/回血都算）直接结算；四个效果都不改生命值，不自激；
        //     内部 _inRun 防重入 + 全 try/catch ⇒ 归第 1 组。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34/139/143/144 轮均踩过）。
        "GuSeerHpChangedPatch",
        // ★R626 阶段B · 能力牌遗物统一开战分派（总开关默认关，关闭不分派）；同口径只持有判定后调 ApplyEffect ⇒ 第 1 组。
        "GuAbilityRelicCombatStartPatch",
        // ★R643（2026-12-21）：仙窍美术入游戏 + 火堆背景轮换 + 篝火小狐仙台词。
        //   GuXianQiaoRestBackdropPatch  Postfix NRestSiteRoom._Ready()（无参）
        //     —— 只在 Postfix 里往 BgContainer 第 0 层塞一张 TextureRect、把原幕背景 control 置不可见，
        //     不接管 CreateRestSiteBackground（那个返回的 Control 必须带 %RestSiteLighting，本体硬取），
        //     不改数值、不读模型、内部全 try/catch ⇒ 归第 1 组。与 GuLianQuotaResetPatch 同方法双 Postfix，互不干扰。
        //   GuCampfireRestInjectPatch    Postfix Hook.ModifyRestSiteOptions(IRunState,Player,ICollection)
        //     —— 与炼蛊入口同一个分发器，往集合里加「与小狐仙交谈」一项；本地化没注入成功就不加 ⇒ 第 1 组。
        //   GuCampfireIconPatch          Prefix  RestSiteOption.get_Icon（非虚属性，只能 Harmony）
        //     —— 只认我方 OptionId，其余原样放行；图标用 res://images/xianqiao/campfire_01.png ⇒ 第 1 组。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34/139/143/144 轮均踩过）。
        "GuXianQiaoRestBackdropPatch","GuCampfireRestInjectPatch","GuCampfireIconPatch",
        // ★R648（2026-12-22）：场景背景切换器——商店 / 宝箱各一个 _Ready Postfix。
        //   只在房间根节点插一个 MouseFilter=Ignore 的 TextureRect，不改已有结构、不碰数值、
        //   整段 try/catch，与 GuXianQiaoRestBackdropPatch 同口径 ⇒ 第 1 组。
        //   （战斗背景由既有的 GuBattleBackdropPatch 负责，见上方第 47 行附近的登记。）
        "GuShopBackdropPatch","GuTreasureBackdropPatch",
        // ★R758（2026-12-24 · 致命漏登记修复）：角色美术 8 槽位的 4 个挂点此前**一个都没登记**，
        //   allow 白名单过滤后全被 skipped —— 配图写得再对、键归一改得再准，游戏里一行都不执行。
        //   四个 Postfix 都只是「读 json → 返回/替换纹理」，内部全 try/catch，缺图就返回原值 ⇒ 第 1 组。
        //     GuCharArtIconPatch            Postfix CharacterModel.get_IconTexture
        //     GuCharArtMapMarkerPatch       Postfix CharacterModel.get_MapMarker（类型闸：非 CompressedTexture2D 一律放行）
        //     GuCharArtSelectPortraitPatch  Postfix CharacterModel.get_CharacterSelectIcon
        //     GuCharArtSelectBgPatch        Postfix AssetCache.GetScene（只认 char_select_bg_ 前缀，其余原样返回）
        "GuCharArtIconPatch","GuCharArtMapMarkerPatch",
        "GuCharArtSelectPortraitPatch","GuCharArtSelectBgPatch",
        // ★R758（2026-12-24）选人立绘的消费端通路：属性侧 get_CharacterSelectIcon 返回
        //   CompressedTexture2D，ImageTexture 塞不进去（实机日志已证实被拒）；改在
        //   NCharacterSelectButton.Init 的 Postfix 覆盖 _icon.Texture（TextureRect.Texture 是 Texture2D）。
        "GuCharArtSelectIconNodePatch",
        // ★R758（2026-12-24）第 9 槽：描边图标 get_IconOutlineTexture（return Texture2D，
        //   不是 CompressedTexture2D，所以 ImageTexture 塞得进去）。消费点：图鉴 / 远古对话 / 多人投票。
        "GuCharArtOutlinePatch",
        // ★R758（2026-12-24）mapmarker 的真正生效路径：属性侧只能返回 CompressedTexture2D，
        //   我们的 ImageTexture 塞不进去；改在消费端 NMapMarker.Initialize 覆盖 TextureRect.Texture。
        //   只改 ExpandMode/StretchMode 与 Texture 三个可见属性，内部全 try/catch ⇒ 第 1 组。
        "GuCharArtMapMarkerNodePatch",
        // ★R788 补登记：GuCharAssetFilter.cs 的两个预加载路径过滤 Postfix（R790 旁路新增，原本没进白名单
        //   ⇒ 一次都不会装，「No loader found for resource」噪声照旧）。只从 AssetPaths* 列表里剔掉包内
        //   确实不存在的路径，不删任何视觉表现、内部全 try/catch、枚举失败/读不到 id 一律原样交回 ⇒ 第 1 组。
        //     GuCharAssetFilterCharSelectPatch  Postfix CharacterModel.get_AssetPathsCharacterSelect
        //     GuCharAssetFilterRunPatch         Postfix CharacterModel.get_AssetPaths
        "GuCharAssetFilterCharSelectPatch","GuCharAssetFilterRunPatch",
        // ★R790（2026-12-24）遗物图标磁盘兜底：GuRelicIconPatch Prefix RelicModel.get_Icon。
        //   本体 9 件遗物在 relic_atlas 里没有 sprite（20 条 Missing sprite 实证），
        //   只在 atlas 那条 .tres 确实不存在时才用 mods\GuWheelMod\RelicIcons\<name>.png 顶上，
        //   atlas 存在/磁盘没图 ⇒ 原样放行，内部全 try/catch ⇒ 第 1 组。
        "GuRelicIconPatch","GuRelicIconOutlinePatch","GuPowerIconPatch","GuRelicBigIconPatch",
        // ★R1121b：atlas 加载器层的 seer 直供（唯一能压住「预载/整页预取」路径的那一道）。
        "GuRelicAtlasSpritePatch",
        // ★R758（2026-12-24）同批修复：事件房背景 bd_event 的挂点也一直没登记。
        //   GuEventBackdropPatch Postfix NEventRoom._Ready（或同类），只往场景里垫一层 TextureRect
        //   并把事件自带背景 Modulate.A 压到 0.25，不碰按钮与文字，内部全 try/catch ⇒ 第 1 组。
        //   R756 做了这个功能、配置项也双端同源，但补丁从未装上 —— 玩家开 bd_event 没有任何变化。
        "GuEventBackdropPatch",
        // ★R758（2026-12-24）静态立绘槽（SlotStatic）—— 篝火 / 商店 里的角色立绘。
        //   本体这两处是 Spine 骨骼（NRestSiteCharacter / NMerchantCharacter），骨骼数据换不了，
        //   做法是「隐藏 SpineSprite 节点 + 叠一张自己的 Sprite2D」。默认关（ca_static=false），
        //   因为高度/XY 需要用实机画面调；关着时 TryApply 第一行就 return，零开销。
        //   两个 Patch 内部全 try/catch，出任何异常都不影响场景正常加载 ⇒ 第 1 组。
        "GuRestSiteStandPatch","GuMerchantStandPatch",
        // ★R758（2026-12-24）能量图标槽（SlotEnergyIcon）。NEnergyCounter 没有 Texture 字段，
        //   只能进场景后遍历 %Layers / %RotationLayers 换 TextureRect / Sprite2D 的贴图。
        //   默认关；首次开启会打节点树日志。内部全 try/catch ⇒ 第 1 组。
        "GuEnergyIconPatch",
        // ★R938（2026-12-25 合并千问叉树新增）：赛尔系遗物引擎 21 个挂点，从落地起一直没进白名单。
        //   实机证据：启动行「补丁类: 成功 250 / 失败 0 / 停用 196」，日志里 GuSeerAll 字样 0 命中
        //   ⇒ 全部被 allow.Contains 静默 skip ⇒「每场战斗首次 / 开战 / 受到伤害后」等触发从没真跑过。
        //   均为只挂 Hook.After* Postfix、内部 try/catch、只对持有该遗物的本地玩家生效 ⇒ 第 1 组。
        "GuSeerAllCombatStartPatch","GuSeerAllCardGeneratedPatch","GuSeerAllTurnStartPatch",
        "GuSeerAllTurnEndPatch","GuSeerAllCardPlayedPatch","GuSeerAllCardRemovedPatch",
        "GuSeerAllMerchantCardsPatch","GuSeerAllMerchantPricePatch","GuSeerAllHandEmptiedPatch",
        "GuSeerAllObtainPatch","GuSeerAllDamagePatch","GuSeerAllHpLostPatch",
        "GuSeerAllCombatEndPatch","GuSeerAllRoomEnteredPatch","GuSeerAllPotionPatch",
        "GuSeerAllRestHealPatch","GuSeerAllRestSmithPatch","GuSeerAllExhaustPatch",
        "GuSeerAllDiscardPatch","GuSeerAllHpChangedPatch","GuSeerAllShufflePatch",
        "GuSeerAllDmgModPatch",
        // ★R959/#420 克隆牌（2026-12-25 #66 三查补登记）：添牌入组时补一张克隆，ThreadStatic 防自复制。
        "GuSeerAllDupDeckAddPatch",
        // ★R936（2026-12-25）：三元问道「必读事件」+ 里程碑 + 加点复原，六件套。
        //   ⚠ 漏登记 = 事件永远抽不到、里程碑永远不结算、加点永远不复原（静默 skip 坑）。
        "GuThreePathsForcePatch","GuThreePathsMilestonePatch","GuThreePathsCombatPatch",
        "GuThreePathsRestoreAfterCombatPatch","GuThreePathsRestoreOnRoomPatch","GuThreePathsResetPatch",
        // ★R1004b（2026-12-26 / 豆包）：读档还原补丁 —— 读档走 RunManager.SetUpSavedSingleplayer，
        //   不经 StartNewSingleplayerRun，故 Reset 家族兜不住；漏登记 = 读档后三元状态永不清零/永不还原。
        "GuThreePathsLoadPatch",
        // ★R936 追加：天意 / 人意 两件遗物的 buff 分派（全走同一份发放代码）。
        "GuSanYuanCardPlayedPatch","GuSanYuanRoomEnteredPatch",
        "GuSanYuanRewardTakenPatch","GuSanYuanPotionProcuredPatch",
        // R1153：开战保底挂「天意/人意」BUFF（事件房没有战斗态，选完岔当场不会有图标，靠这条在开战时补上）。
        // 不登记 = allow.Contains 判 false = 静默 skip，BUFF 永远不会出现（E-987 同型坑）。
        "GuSanYuanCombatStartPatch",
        // ★R966（2026-12-25）：三元问道**立绘**兜底。事件本身早就能抽到（godot.log 21101
        //   「必读触发：本局第一次事件已替换为三元问道」），但 res://images/events/gu_three_paths_event.png
        //   不在包里 ⇒ 预加载失败 ⇒ NEventLayout.InitializeVisuals 抛 AssetLoadException
        //   ⇒ 整间事件被换回随机事件（21130/23135），玩家看到的就是「这个事件从来没出现」。
        //   本补丁只 Postfix EventModel 的私有 getter get_InitialPortraitPath，且只认自己那条路径。
        //   ⚠ 不登记 = 一次都不会装（同第40/51/53/34/139/143/144 轮坑）。
        "GuThreePathsPortraitPatch",
        // ★R1020（2026-12-26 / 豆包）：实战两条真阻塞。
        //   GuRelicRemoveGuardPatch —— 空窍链晋升 Replace 遗物时，别家补丁在
        //     NRelicInventory.Remove 里 First() 找不到条目抛 InvalidOperationException，
        //     异常沿 AfterCombatVictory → EndCombatInternal 上抛 ⇒ 「战斗结束」链断 ⇒ 点前进无反应。
        //   GuEcoCombatFlagResetPatch —— 上一条异常会一并带走 Hook.AfterCombatEnd，
        //     使 _bodyStartedThisCombat 卡在 true ⇒ 下一场战斗所有「开战类效果」不再发放
        //     （抽奖的永久无实体/缓冲/荆棘、十绝体、奇门盘、灾劫全线静默失效）。
        "GuRelicRemoveGuardPatch","GuEcoCombatFlagResetPatch",
        // ★R1021（2026-12-26 / 豆包）：选人界面的资源缺口从「先报错后兜底」改成「前置拦截」。
        //   本体 CharacterModel 按 Id.Entry 拼 4 个资源路径，自建角色一个都没有；
        //   emperor_armor_character 连 char_art.json 的槽都没配 ⇒ godot.log 里那一串
        //   「Cannot open file char_select_bg_emperor_armor_character.tscn」以及用户看到的
        //   「The requested file could not be read…」（Godot FileAccess 的 ERR_FILE_CANT_READ 文案）
        //   就是这个缺口。四条都是「文件不存在才接管」，存在的路径一律放行，原版角色零影响。
        //     GuCharSelectBgMissingGuard          Prefix AssetCache.GetScene（char_select_bg_*）
        //     GuCharSelectIconMissingGuard        Prefix CharacterModel.get_CharacterSelectIcon
        //     GuCharSelectLockedIconMissingGuard  Prefix CharacterModel.get_CharacterSelectLockedIcon
        //     GuTopPanelCharIconMissingGuard      Prefix AssetCache.GetTexture2D（top_panel/character_icon*）
        "GuCharSelectBgMissingGuard","GuCharSelectIconMissingGuard",
        "GuCharSelectLockedIconMissingGuard","GuTopPanelCharIconMissingGuard",
        // ★R1022（2026-12-26 / 豆包）：遗物栏「插入越界」——107 次「结束回合/前进卡死」的真源头。
        //   本体 NRelicInventory.OnRelicObtained 用「Relics.IndexOf(relic)」当插入下标，而
        //   GuRelicHideBorrowedPatch 会让借来的遗物跳过建节点 ⇒ _relicNodes.Count < Relics.Count
        //   ⇒ 空窍链晋升（RelicCmd.Replace → Obtain）时 Insert(index) 越界抛
        //   ArgumentOutOfRangeException，异常沿 AfterCombatVictory → EndCombatInternal 上抛，
        //   战斗结束链断掉：结束回合不响应、没有奖励页、点前进没反应。
        //   Prefix 把越界 index 钳到 _relicNodes.Count（等价追加末尾），只影响图标排列顺序。
        "GuRelicAddIndexGuardPatch",
    };

    // ── 第 2 组：道痕/附魔/卡牌描述（会读 Description / 建表，风险中）──
    private static readonly System.Collections.Generic.HashSet<string> Group2 = new()
    {
        "GuMultiEnchantDescPatch","GuMultiEnchantPlayPatch","GuMultiEnchantDrawnPatch",
        "GuMultiEnchantPlayedPatch","GuMultiEnchantDiscardedPatch","GuMultiEnchantExhaustedPatch",
        "GuMultiEnchantReplayPatch","GuMultiEnchantSavePatch","GuMultiEnchantLoadPatch",
        "GuMultiEnchantClonePatch","GuMultiEnchantBlockPatch","GuMultiEnchantDamagePatch",
        "GuMultiEnchantCombatEndPatch",
        // 2026-12-25 R1012（豆包）：蛊道纪事（冒险日志）两个补丁之前从未登记 ⇒ allow.Contains
        // 判 false ⇒ 一次都没装过，日志永远是空的。只挂 Hook.AfterCardPlayed 与
        // PlayerCmd.GainGold 的 Postfix，内部全 try/catch、只追加文本行，风险与 GuFuheCardPlayedPatch 同级。
        "GuJournalCardPlayedPatch","GuJournalGainGoldPatch",
        // 2026-12-26 R1014 第 2 步（豆包）：药水/商店/战斗结算/休息处四条记录线。
        // 全是 Hook 的 Postfix，只读状态 + 追加文本行，内部全 try/catch，不改任何玩法数值。
        "GuJournalPotionProcuredPatch","GuJournalPotionUsedPatch","GuJournalPotionDiscardedPatch",
        "GuJournalItemPurchasedPatch","GuJournalCombatVictoryPatch","GuJournalRestSiteHealPatch",
        // 本体没有 event-option 钩子，直接挂 EventOption.Chosen() 的 Postfix（签名已用 sts2.dll 元数据转储核过）。
        "GuJournalEventOptionPatch",
        "GuDaoHenCardLabelPatch","GuYiZhuanShaGuSyncPatch",
        // 2026-12-27（豆包）：本命蛊卡面标签。与 GuDaoHenCardLabelPatch 挂同一个
        // GetDescriptionForPile(3 参) 方法，只往卡面追加一行「本命蛊 · X道」，不碰数值。
        // 漏登记 = allow.Contains 判 false = 一次都不装（本工程老坑，见上面各条）。
        "GuBenMingGuLabelPatch",
        // 2026-12-27 第二版（豆包）：本命蛊「查询卡牌界面」。复刻三国杀一将成名（工坊 3782162360）
        // SearchableCardSelectPatch 的做法：Harmony Postfix 挂 NSimpleCardSelectScreen._Ready，
        // 注入搜索框 + 类型/道属筛选（grid.SetCards 重排）。只在 GuBenMingGuSearchPatch.Enabled
        // 打开时注入（仅本命蛊选择屏），其余原版选牌屏一律不动；内部全 try/catch。
        // 漏登记 = allow.Contains 判 false = 一次都不装（本工程老坑）。
        "GuBenMingGuSearchPatch",
        // 2026-12-27 R1015（豆包）：卡池兜底闸门。CardModel.Pool 取不到池时本体抛
        // InvalidProgramException，且抛点在抽牌协程里 ⇒ 玩家侧「打出后结束不了回合」。
        // 只挂 get_Pool 的 Finalizer（正常路径零额外开销，异常时才兜底）。
        "GuCardPoolFallbackPatch",
        // 2026-11-29 第37轮：点击怪物 → 台词气泡 + 语音（用户需求）。
        // 只挂 NCreature.OnFocus 的 Postfix，内部全 try/catch，不碰模型枚举，安全。
        "GuMonsterClickTalkPatch",
        // 2026-12-01：伏鹤卦盘——出牌点亮卦位。
        // 只挂 Hook.AfterCardPlayed 的 Postfix，内部全 try/catch，只改静态计数，
        // 不枚举模型、不读 Description，风险与 GuEcoCardPlayedPatch 同级。
        "GuFuheCardPlayedPatch",
        "GuFuheCombatEndPatch",
        // 2026-12-13 第113轮：尊者「手绘序列帧」动画接线。
        // 只挂 NCreature.SetAnimationTrigger 的 Postfix，进函数第一件事就是
        // `if (__instance.HasSpineAnimation) return;` —— 本体骨骼怪（含我方旧尊者）一行都不执行；
        // 内部全 try/catch，缺动作只打一行 Info，不抛不崩。
        "GuZunzheHandDrawnAnimPatch",
        "GuZunzheHandDrawnVisualsPatch",
        // ★2026-12-17 第198轮：「前有古人」召唤体形象 NOPE 修复。
        //   与上一条挂**同一个方法**（MonsterModel.CreateVisuals）⇒ 必须同组，
        //   否则两组装载顺序不确定，可能出现我方两条互相看不到。
        //   只挂 [HarmonyPostfix]：该方法是 RitsuLib(Priority 800) + BaseLib(400) 的既有 Prefix 目标，
        //   ★同一方法禁挂第二个 Prefix（会让 Harmony 装补丁失败）。
        //   内部只认 __instance is GuGurenPet，其余怪物一行都不执行；全程 try/catch，
        //   三级兜底全失败就保留原返回值（行为与改动前逐字一致）。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34/139/143/144 轮均踩过）。
        "GuGurenVisualsPatch",
        // 2026-12-13 第114轮：尊者**可游玩角色**换手绘模型（原全是铁甲战士）。
        // 挂 CharacterModel.CreateVisuals 的 Postfix（VeryLate），在豆包那条 ironclad 回退
        // prefix 之后才覆盖返回值；未映射角色一行不执行，内部全 try/catch。
        "GuZunzheHandDrawnCharacterPatch",
        // ★2026-12-16 第197c轮：升炼改造＝给卡牌实例记「覆盖转数」（一转→二转…封顶九转）。
        //   照多重附魔同构，四个补丁都只认表里有条目的卡，其余原样放行 ⇒ 原版卡零影响。
        //     GuCardTurnTitlePatch  Postfix CardModel.get_Title            只改显示串（升级后缀保留）
        //     GuCardTurnSavePatch   Postfix CardModel.ToSerializable       Props.strings 写 gu_lian_turn
        //     GuCardTurnLoadPatch   Postfix CardModel.FromSerializable     读回覆盖值
        //     GuCardTurnClonePatch  Postfix AbstractModel.MutableClone     进战斗克隆搬运
        //   读 Description / 建表风险与多重附魔同级 ⇒ 归第 2 组。
        //   ⚠ 不登记在这里 = 一次都不会装（第40/51/53/34/139/143/144 轮均踩过）。
        "GuCardTurnTitlePatch","GuCardTurnSavePatch","GuCardTurnLoadPatch","GuCardTurnClonePatch",
        // ★2026-12-19 R536：智道附魔轻量侧表（Tag 集合 + 层数字典），仿 GuCardTurn 同构。
        //     GuZhiDaoEnchantSavePatch   Postfix CardModel.ToSerializable   Props.strings 写 gu_zhidao_ench
        //     GuZhiDaoEnchantLoadPatch   Postfix CardModel.FromSerializable 读回标记与层数
        //     GuZhiDaoEnchantClonePatch  Postfix AbstractModel.MutableClone   进战斗克隆搬运
        // ⚠2026-12-20 R582 复核：这三个类在 cs\ZhiDao\GuZhiDaoEnchantState.cs 里，是真实生效的侧表读写
        //   （写 Props.strings 的 gu_zhidao_ench）。此前按「cs\ 顶层 grep」误判为死串，已订正。
        "GuZhiDaoEnchantSavePatch","GuZhiDaoEnchantLoadPatch","GuZhiDaoEnchantClonePatch",
        // ★2026-12-20 R567 补登：伪·消耗链（R394 落地后漏登记，静默 skip）。与 GuMultiEnchant /
        //   GuCardTurn 同构：Played/Discarded 挂 Hook 出牌/弃牌；Save/Load 走 CardModel Props.strings；
        //   Clone 走 AbstractModel.MutableClone 进战斗搬运。不登记 = 一次都不装（同第40/51/53/35 轮坑）。
        "GuPseudoExhaustPlayedPatch","GuPseudoExhaustDiscardedPatch",
        "GuPseudoExhaustSavePatch","GuPseudoExhaustLoadPatch","GuPseudoExhaustClonePatch",
        // 道痕出牌加分：挂 Hook.AfterCardPlayed Postfix，与 GuFuheCardPlayedPatch 同级，归第 2 组。
        "GuRelicDaoHenCardPlayPatch",
        // ★2026-12-20 R581 补登：两件尊者遗物的战斗被动（R578 留了"待确认"，本轮核完源码补上）。
        //   GuNianYiQingPatch    → 念意情：智/星道攻击+3念、技能+3意，每 4 张牌给己方全部牌随机附魔；
        //   GuChengShuangRuDuiPatch → 成双入对：弃1抽2、上限+6回6、失1血×6、偷全层 BUFF。
        //   两者都挂 Hook.AfterCardPlayed、内部全 try/catch、只对持遗物的玩家生效；漏登记＝整段不装（同 E-526/E-529 坑）。
        "GuNianYiQingPatch","GuChengShuangRuDuiPatch",
        // ★2026-12-25 R936 补登（纪律门禁「补丁类登记无真漏」体检发现）：GuRelicCountAll 的两个挂点
        //   从来没进过 Group1/Group2，被白名单静默 skip ⇒ 蛊虫计数一次都没累计过。
        //   GuRelicCountAllResetPatch      Postfix Hook.BeforeCombatStart  → GuRelicCountAll.Reset()
        //   GuRelicCountAllCardPlayedPatch Postfix Hook.AfterCardPlayed    → OnCardPlayed(玩家)
        //   两者内部全 try/catch、只做计数累加，风险与同级 GuRelicDaoHenCardPlayPatch 相当 ⇒ 归第 2 组。
        //   ⚠ 同批生成的 GuRelicSelfTestTurnStartPatch / GuRelicSelfTestResetPatch **刻意不登记**：
        //     它们每回合跑全遗物真实触发自检、并写死"测试局"日志，只供诊断时人工 AllowExtraPatch 单开。
        "GuRelicCountAllResetPatch","GuRelicCountAllCardPlayedPatch",
        // ★2026-12-27 R1072 补登（纪律门禁「补丁类登记无真漏」体检发现 E-938）：R1071 新写进 GuCardPackPatch.cs 的
        //   道包过滤两个挂点，从未进过 Group1/Group2 ⇒ 白名单静默 skip ⇒ 道包开关整段不生效（同 E-670 坑）。
        //   GuCardPackRewardOptionsPatch  Postfix Hook.ModifyCardRewardCreationOptions（战斗/事件/遗物奖励同走一条）
        //   GuCardPackMerchantPoolPatch   Postfix Hook.ModifyMerchantCardPool（商店货架两个重载共用）
        //   两者都先判 GuCardPack 开关（全开时零介入）、空池兜底预检、内部全 try/catch ⇒ 归第 2 组。
        "GuCardPackRewardOptionsPatch","GuCardPackMerchantPoolPatch",
        // ★R1081（2026-12-27 用户令）：选人界面「展开式」勾选条 + 不选不许开局。
        //   同上，**必须登记**：漏登记 = allow.Contains 判 false = 一次都不装，
        //   表现就是「选人界面里根本没有那条卡包栏、不选也能开局」。
        "GuCardPackGatePatch","GuCardPackEmbarkGatePatch",
        // ★2026-12-27 R1072 新增（魅惑首落地）：GuCharmTurnPatch → Postfix Hook.AfterPlayerTurnStart，
        //   己方全属性 +3 / 敌方 −3 / 层数−1（层数=剩余回合），内部全 try/catch、只对持状态的玩家生效 ⇒ 归第 2 组。
        "GuCharmTurnPatch",
        // ★R1150（2026-12-28，用户报「蛊界第二幕里没有我们的怪」取证所得）：荒兽池 / 人物池的
        //   六条注入补丁从未登记进 Group1/Group2，也没走 PatchConcrete ⇒ allow.Contains 判 false
        //   ⇒ 一次都没装（与 E-670/E-938 同一个坑，只是这次落在怪物池上）。表现就是：
        //   荒兽 511 只、人物 475 只在启动期注册得漂漂亮亮，日志里却永远没有一行
        //   「[荒兽池] 遭遇已并入 …」——因为 Fill() 根本没人调用。
        //   六条都是 ActModel 三个 getter（AllEncounters / AllRegularEncounters / AllEliteEncounters）
        //   的 Postfix，Fill() 内部：非蛊界幕原样返回、主开关关闭原样返回、单条异常只打一行 Warn
        //   ⇒ 对原版幕零影响，归第 2 组。
        //   ⚠ 不登记在这里 = 一次都不会装；登记后启动日志应出现「[遭遇注入] 在册 6/6」。
        "GuBeastPatchAll","GuBeastPatchRegular","GuBeastPatchElite",
        "GuPersonPatchAll","GuPersonPatchRegular","GuPersonPatchElite",
    };

    // ── 第 3 组：选角路径（初始遗物/助战面板/遗物池/无色注入/初始牌组/RitsuLib）──
    // 这些走 PatchConcrete / 反射桥，不用类白名单，见 Initialize 里 group>=3 分支。

    /// <summary>
    /// 额外单独恢复某个 [HarmonyPatch] 类（不走分组白名单）。
    /// 用于「风险已确认很低、但功能必需」的单点补丁，例如一转杀道杀蛊的数值同步。
    /// </summary>
    private static void AllowExtraPatch(HarmonyLib.Harmony harmony, string typeName)
    {
        try
        {
            foreach (var t in System.Reflection.Assembly.GetExecutingAssembly().GetTypes())
            {
                if (t.Name != typeName) continue;
                if (t.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), true).Length == 0) return;
                harmony.CreateClassProcessor(t).Patch();
                return;
            }
            Log.Error("[GuWheelMod] 找不到补丁类 " + typeName);
        }
        catch (Exception ex) { Log.Error("[GuWheelMod] 单独恢复 " + typeName + " 失败: " + ex.Message); }
    }

    /// <summary>
    /// 白名单自证：某个补丁类是否登记进了 Group1/Group2/Group3。
    /// 给界务合同用 —— 「层已就绪、未接线」这种状态从此能被自检当场判出来，
    /// 不用靠人去 grep（E-670/E-880 同类坑）。
    /// </summary>
    public static bool IsPatchRegistered(string patchClassName)
    {
        try
        {
            if (string.IsNullOrEmpty(patchClassName)) return false;
            if (Group1 != null && Group1.Contains(patchClassName)) return true;
            if (Group2 != null && Group2.Contains(patchClassName)) return true;
            return false;
        }
        catch { return false; }
    }

    public static void Initialize()
    {
        try
        {
            // ★R935：入口第一笔账。从这一刻起所有分段都有归属，31 秒那种巨帧才能算到具体环节。
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·开始");
            // ★R935：构建指纹。以前多次出现「装的到底是哪一版」说不清（双树各出一版同名 dll），
            //   这行列出来以后，翻日志第一行就能判身份。
            try
            {
                string stamp = "R935-合并（我方性能层 + 千问 R932~R934 遗物触发）";
                string asmTime = "";
                try { asmTime = System.IO.File.GetLastWriteTime(typeof(GuWheelModInitializer).Assembly.Location).ToString("MM-dd HH:mm"); } catch { }
                GD.Print("[构建] GuWheelMod " + stamp + " 组装时间=" + asmTime + " 指纹由组装时间与上述标记共同界定");
            }
            catch { }
            Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(System.Reflection.Assembly.GetExecutingAssembly());
            // ★R954：这一段实测 6016ms（2026-12-25 15:1x 启动），内部 10 个自检谁慢完全看不见。
            //   拆成细粒度探针；每个探针只多一行日志，定位完可保留（阈值 300ms 会自动标 ★）。
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·模型扫描完成");
            // ★R935：长帧守望线程尽早起——31 秒那帧发生在启动段，晚一秒起就少一秒证据。
            try { GuZhenRenWujiGuzhenrenChar.GuStallWatch.Start(); } catch (Exception swe) { Log.Info("长帧守望启动失败: " + swe.Message); }

            // ★2026-12-20 R579：进程内崩溃转储（替代工坊里的 Sts2CrashCapture.exe 常驻进程方案）。
            //   挂 AppDomain.UnhandledException + dbghelp MiniDumpWriteDump，崩了直接落 .dmp 到 user://logs。
            try { GuZhenRenWujiGuzhenrenChar.GuCrashDump.Install(); } catch (Exception ce) { Log.Info("崩溃转储挂载失败: " + ce.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·p1 守望+转储");

            // ★2026-12-20 R579：怪物名第一次注入（LocManager 可能尚未就绪，失败无妨——战斗开场还会再注一次）。
            try { GuZhenRenWujiGuzhenrenChar.GuMonsterLoc.EnsureInjected(); } catch (Exception me) { Log.Info("怪物名注入失败: " + me.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·p2 怪物名");

            // ★2026-12-20 R584：补 powers/relics 里 7 条缺标题与描述键（搏力蛊/拾金蛊/溪纱/火猴蛊/一视同仁/蛰肤蛊/天道·仙道杀招）。
            try { GuZhenRenWujiGuzhenrenChar.GuLocInject.EnsureInjected(); } catch (Exception le) { Log.Info("loc 补漏注入失败: " + le.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·p3 loc补漏");
            try { GuZhenRenWujiGuzhenrenChar.GuSeerPowerLoc.EnsureInjected(); } catch (Exception pe) { Log.Info("道痕改造改名失败: " + pe.Message); }
            // ★R836：自建状态（19 个道痕状态）的标题/描述注入——以前这个文件写了却没人调，界面上一直是原始键名。
            try { GuZhenRenWujiGuzhenrenChar.GuSeerStateLoc.EnsureInjected(); } catch (Exception se) { Log.Info("自建状态loc注入失败: " + se.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·p4 道痕+状态loc");
            // ★R936 合并（千问叉树）：三元问道启动自检（模型是否真注册 + 三件遗物是否在池里）。
            //   目的是不用真进事件房，启动日志就能看出「事件/遗物到底认不认」。
            try { GuZhenRenWujiGuzhenrenChar.GuSanYuanSelfCheck.Log(); }
            catch (Exception sz3) { Log.Error("[蛊界三元] 启动自检失败: " + sz3.Message); }
            // ★R966：立绘兜底自检 —— 事件抽得到但立绘 png 不在包里时，本体 CreateInitialPortrait
            //   会抛 AssetLoadException 把整间事件顶成随机事件（godot.log 21130/23135 实证）。
            //   这行日志直接告诉你「真图在不在 / 兜底生效没有」，不必等到真进事件房。
            try { Log.Info("[蛊界三元] " + GuZhenRenWujiGuzhenrenChar.GuThreePathsPortraitPatch.Describe()); }
            catch (Exception sz4) { Log.Error("[蛊界三元] 立绘自检失败: " + sz4.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·p5 三元自检");
            // ★R625：仙道招式池启动自检（不必进战斗就能确认 512 条外源招式已并入池）。
            try { GuZhenRenWujiGuzhenrenChar.GuSeerPoolAdapter.SelfCheck(); } catch (Exception pe) { Log.Info("招式池自检失败: " + pe.Message); }
            try { GuZhenRenWujiGuzhenrenChar.GuSeerMoveBridge.SelfCheck(); } catch (Exception pe) { Log.Info("原招式自检失败: " + pe.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·p6 招式池自检");
            try { GuZhenRenWujiGuzhenrenChar.GuBeastLoc.EnsureInjected(); } catch (Exception be) { Log.Info("荒兽池名字注入失败: " + be.Message); }
            try { Log.Info("[荒兽池] 注册 " + GuZhenRenWujiGuzhenrenChar.GuBeastData.Stat()); } catch (Exception be) { Log.Info("荒兽池自检失败: " + be.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·p7 荒兽名+统计");
            try { GuZhenRenWujiGuzhenrenChar.GuBeastDiag.Run(); } catch (Exception be) { Log.Info("荒兽池诊断失败: " + be.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("入口·名字与自检注入完成");
            // ★R1193：念头池 / 钻研（MC 口径）+ 道痕互斥乘除公式的自检。
            //   只打印读数，不改状态、不挂 UI、不接管结算（Adopt 默认 false）；见 GuXiuLian.cs 文件头。
            try { Log.Info(GuZhenRenWujiGuzhenrenChar.GuXiuLian.SelfTest()); }
            catch (Exception xl) { Log.Info("[钻研·念头] 自检失败: " + xl.Message); }
            // ★R1194：声望/令牌、委托、拍卖行三条 P1 系统的自检（纯逻辑，无 UI、无 pck、未装机）。
            try { Log.Info(GuZhenRenWujiGuzhenrenChar.GuShengWang.SelfTest()); }
            catch (Exception sw) { Log.Info("[声望] 自检失败: " + sw.Message); }
            try { Log.Info(GuZhenRenWujiGuzhenrenChar.GuWeiTuo.SelfTest()); }
            catch (Exception wt) { Log.Info("[委托] 自检失败: " + wt.Message); }
            try { Log.Info(GuZhenRenWujiGuzhenrenChar.GuPaiMai.SelfTest()); }
            catch (Exception pm) { Log.Info("[拍卖] 自检失败: " + pm.Message); }
            // ★R1195：空窍打磨 / 战场杀招（纯公式）+ 界务面板（源码已就绪，未装机）。
            try { Log.Info(GuZhenRenWujiGuzhenrenChar.GuKongQiaoMo.SelfTest()); }
            catch (Exception kq) { Log.Info("[打磨] 自检失败: " + kq.Message); }
            try { Log.Info(GuZhenRenWujiGuzhenrenChar.GuZhanChang.SelfTest()); }
            catch (Exception zc) { Log.Info("[战场] 自检失败: " + zc.Message); }
            // ★R1197k：界务三开关（战场/耐久/道痕MC口径）从 gu_settings.json 灌进系统；默认全关。
            try { GuZhenRenWujiGuzhenrenChar.GuJieWuConfig.Apply(); }
            catch (Exception jc) { Log.Info("[界务配置] 灌入失败（保持默认关）: " + jc.Message); }
            // ★R1195：合同自检 —— 把 40 条口径数字变成会报警的断言（改常量就会 FAIL）。
            try { Log.Info(GuZhenRenWujiGuzhenrenChar.GuJieWuContract.Run()); }
            catch (Exception ct) { Log.Info("[界务合同] 自检失败: " + ct.Message); }

            if (RestoreGroup <= 0)
            {
                Log.Info("GuWheelMod [安全模式] 不装任何补丁，仅模型注册。");
                Log.Info("GuWheelMod（蛊界转盘·独立） - 安全模式加载成功!");
                return;
            }

            var harmony = new HarmonyLib.Harmony("GuWheelMod");
            var allow = new System.Collections.Generic.HashSet<string>();
            if (RestoreGroup >= 1) foreach (var s in Group1) allow.Add(s);
            if (RestoreGroup >= 2) foreach (var s in Group2) allow.Add(s);

            int ok = 0, fail = 0, skipped = 0;
            foreach (var t in System.Reflection.Assembly.GetExecutingAssembly().GetTypes())
            {
                if (t.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), true).Length == 0) continue;
                if (!allow.Contains(t.Name)) { skipped++; continue; }   // 不在当前组 → 停用
                try
                {
                    new HarmonyLib.Harmony("GuWheelMod").CreateClassProcessor(t).Patch();
                    ok++;
                }
                catch (Exception ex)
                {
                    fail++;
                    Log.Error("[GuWheelMod] 补丁类失败（已跳过）: " + t.Name + " → " + ex.ToString());
                }
            }
            Log.Info($"GuWheelMod [分组恢复 group={RestoreGroup}] 补丁类: 成功 {ok} / 失败 {fail} / 停用 {skipped}");
            // ★R1162：中文控制台数据桥。控制台的 ModelDb 未就绪时会永久退回「54 卡/8 怪」的预设表，
            //   导致我们 14 幕的怪物、尊者、幕名一只都进不去。这里在启动期就把它的 Initialize 闸门接管，
            //   抛异常 → 静默跳过（没装控制台也走这条路，不会多一行错误）。
            try { GuWheelMod.GuConsoleBridge.Apply(); } catch (Exception cbe) { Log.Info("[蛊界·控制台桥] 启动期挂载异常: " + cbe.Message); }
            // ★R1201：蛊界万象面板「敌人遭遇/事件房间」两页的英文 id → 中文名，并补一节我们 14 幕的蛊界遭遇。
            try { GuWheelMod.GuWanxiangFix.Apply(); } catch (Exception wxe) { Log.Info("[蛊界·万象面板] 启动期挂载异常: " + wxe.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("分组补丁装完");
            // ★R997：天机层整树接线（表→运行时→桥→三志→日记→当场）。
            //   以前七层全是离线交付件，玩家一句都听不到；这里一次接上。
            //   缺表只降级（不写日记/不弹气泡），不拖停其余补丁；异常全吞成一行 Error。
            try
            {
                GuWheelMod.TianJi.GuTianJiWiring.Attach(harmony);
                Log.Info("[天机] " + GuWheelMod.TianJi.GuTianJiWiring.LastNote);
            }
            catch (Exception tje)
            {
                Log.Error("[天机] 接线异常（已跳过，其余功能不受影响）: " + tje);
            }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("天机接线");
            // ★2026-12-27（豆包）：本命蛊——开局三选一（照第三方蛊真人模组的钩子做法，候选池改成「各自的道」）。
            //   走 RitsuLib 生命周期订阅 RoomEnteredEvent，不是 Harmony 补丁 ⇒ 不占白名单；
            //   内部全 try/catch，任何异常只表现为「没弹」，不拖停房间进入。
            try
            {
                GuZhenRenWujiGuzhenrenChar.GuBenMingGu.Attach();
                Log.Info(GuZhenRenWujiGuzhenrenChar.GuBenMingGu.Tag + " " + GuZhenRenWujiGuzhenrenChar.GuBenMingGu.LastNote);
            }
            catch (Exception bme)
            {
                Log.Error("[本命蛊] 接线异常（已跳过）: " + bme);
            }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("本命蛊接线");
            // ★第40轮诊断：把实际装上的类名打出来（排查卡死时不用再猜）。
            try
            {
                var loaded = new List<string>();
                foreach (var t in System.Reflection.Assembly.GetExecutingAssembly().GetTypes())
                {
                    if (t.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), true).Length == 0) continue;
                    if (allow.Contains(t.Name)) loaded.Add(t.Name);
                }
                loaded.Sort();
                Log.Info("GuWheelMod [诊断] 本组装载清单: " + string.Join(",", loaded));
            }
            catch (Exception ex) { Log.Error("[诊断] 列装载清单失败: " + ex.Message); }
            // ★R1150：怪物池注入补丁在册自检（E-670/E-938 同类坑：带 [HarmonyPatch] 却不在 Group1/2
            //   ⇒ 白名单静默 skip ⇒ 玩家进蛊界幕一个我方怪都抽不到，日志里还一句错都没有）。
            //   这行只报「在不在册」，不证明「挂到了方法上」；真注入证据仍然是进幕后的
            //   「[荒兽池] 遭遇已并入 …」或「0/3 可取 …」。
            try
            {
                string[] need =
                {
                    "GuBeastPatchAll", "GuBeastPatchRegular", "GuBeastPatchElite",
                    "GuPersonPatchAll", "GuPersonPatchRegular", "GuPersonPatchElite",
                };
                int have = 0;
                var miss = new List<string>();
                foreach (var n in need) { if (allow.Contains(n)) have++; else miss.Add(n); }
                Log.Info(miss.Count == 0
                    ? "[遭遇注入] 在册 " + have + "/" + need.Length + "（荒兽+人物六条全在，蛊界幕会注入）"
                    : "[遭遇注入] ⚠ 只 在册 " + have + "/" + need.Length + "，缺 " + string.Join(",", miss)
                      + " ⇒ 不会装，蛊界幕里抽不到我方怪");
            }
            catch (Exception ex) { Log.Warn("[遭遇注入] 在册自检失败: " + ex.Message); }
            // ★R1121b：图标补丁自检 —— 「装上了」不等于「装到了那个方法上」，也不等于「没被别人先手拦掉」。
            //   直接把 RelicModel.get_Icon 上的前缀清单（owner/优先级）打出来，一眼可判三件事：
            //   ①我们的前缀在不在；②ExampleMod 那份同功能前缀的优先级；③是否有更高优先级前缀会提前 return false。
            try
            {
                var iconGetter = typeof(MegaCrit.Sts2.Core.Models.RelicModel)
                    .GetProperty("Icon", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)?
                    .GetGetMethod();
                if (iconGetter == null)
                {
                    Log.Info("[图标自检] 找不到 RelicModel.get_Icon 方法");
                }
                else
                {
                    var info = HarmonyLib.Harmony.GetPatchInfo(iconGetter);
                    if (info == null)
                    {
                        Log.Info("[图标自检] RelicModel.get_Icon 上没有任何 Harmony 补丁");
                    }
                    else
                    {
                        var ps = new List<string>();
                        foreach (var p in info.Prefixes) ps.Add(p.owner + "/prio=" + p.priority);
                        Log.Info($"[图标自检] RelicModel.get_Icon 前缀 {info.Prefixes.Count} 个: " + string.Join(" | ", ps));
                        var qs = new List<string>();
                        foreach (var p in info.Postfixes) qs.Add(p.owner + "/prio=" + p.priority);
                        Log.Info($"[图标自检] RelicModel.get_Icon 后置 {info.Postfixes.Count} 个: " + string.Join(" | ", qs));
                    }
                }
                var outlineGetter = typeof(MegaCrit.Sts2.Core.Models.RelicModel)
                    .GetProperty("IconOutline", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)?
                    .GetGetMethod();
                var oinfo = outlineGetter == null ? null : HarmonyLib.Harmony.GetPatchInfo(outlineGetter);
                Log.Info($"[图标自检] RelicModel.get_IconOutline 前缀 {oinfo?.Prefixes?.Count ?? 0} 个");
            }
            catch (Exception ex) { Log.Error("[图标自检] 失败: " + ex.Message); }

            // ★R1071-C：道包（流派卡包）开机自检 —— 一眼可判「补丁在不在、配置读没读到、关了几个包」。
            //   刻意不碰 RolePacks / Summary()：那两者会探 ModelDb，开机这会儿 ModManager 可能
            //   还没初始化完（QiDao 就撞过 "ModManager is not finished initializing!"）。
            try
            {
                Log.Info("[道包] 自检：流派包 " + GuZhenRenWujiGuzhenrenChar.GuCardPack.DaoPacks.Length
                         + " 个｜已关 " + GuZhenRenWujiGuzhenrenChar.GuCardPack.OffSet.Count + " 个"
                         + "｜原始串=\"" + GuZhenRenWujiGuzhenrenChar.GuCardPack.OffRaw + "\""
                         + "｜总闸=" + GuZhenRenWujiGuzhenrenChar.GuModSettings.CardPackGuard
                         + "｜角色总闸=" + GuZhenRenWujiGuzhenrenChar.GuModSettings.RolePackGuard
                         + "｜判定=" + (GuZhenRenWujiGuzhenrenChar.GuModSettings.RolePackSolo ? "只看角色包" : "与流派联动")
                         + "｜勾选入口=Ctrl+P");
            }
            catch (Exception ex) { Log.Error("[道包] 自检失败: " + ex.Message); }
            // ★R956：四类口径钩子的「真实挂载点」开机自检（不用打一局也能验证改挂生效）。
            //   口径（2026-12-25 用户令）：开战 / 战斗开始时 → 回合开始时；每场战斗首次 → 每次；
            //   受到伤害后 → 体力值变化。这里直接读 HarmonyPatch 特性声明的目标方法名。
            try
            {
                var probe = new (string Cls, Type T)[]
                {
                    ("仙蛊·回合开始", typeof(GuZhenRenWujiGuzhenrenChar.GuXianGuCombatStartPatch)),
                    ("蛊虫·回合开始", typeof(GuZhenRenWujiGuzhenrenChar.GuSeerCombatStartPatch)),
                    ("蛊虫2·回合开始", typeof(GuZhenRenWujiGuzhenrenChar.GuSeer2CombatStartPatch)),
                    ("体力值变化", typeof(GuZhenRenWujiGuzhenrenChar.GuSeerHpChangedPatch)),
                    ("仙蛊·回合末", typeof(GuZhenRenWujiGuzhenrenChar.GuXianGuSideTurnEndPatch)),
                };
                var sb = new System.Text.StringBuilder();
                foreach (var (cls, t) in probe)
                {
                    string target = "未挂/无特性";
                    try
                    {
                        var at = t.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), true);
                        if (at.Length > 0)
                        {
                            var info = ((HarmonyLib.HarmonyPatch)at[0]).info;
                            target = (info.declaringType is null ? "?" : info.declaringType.Name) + "." + (info.methodName ?? "?");
                        }
                    }
                    catch (Exception e2) { target = "读失败:" + e2.Message; }
                    sb.Append(cls).Append("=").Append(target).Append("  ");
                }
                Log.Info("GuWheelMod [口径自检] " + sb.ToString());
            }
            catch (Exception ex) { Log.Error("[口径自检] 失败: " + ex.Message); }
            // ★R948：跨会话 JIT 档案（越早开越好，让后续各 mod 的 JIT 走后台并行）
            try { GuJitProfile.Install(); } catch { }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("①诊断清单");

            // ★2026-12-13 第117轮：胜负判定锁的**第二个根因**（与漏登记无关，独立成立）。
            //   反编译线上 v0.115 实测：CombatManager.CheckWinCondition 有两个重载 ——
            //     :1476 public  ()                         ← 转发壳子，全库**零调用点**
            //     :1490 private (CombatTurnState turnState) ← 真干活的，被 :860/:877/:1154/
            //                                                 :1529/:1672/:1693/:1705 共 7 处直调
            //   已登记的 GuZunzheWinCheckGuardPatch 用 new Type[0] 精确锁在无参公开版
            //   ⇒ 它**确实装上了**（第35轮就登记进白名单），但本体从不走那个壳子 ⇒
            //   一次都不会触发 ⇒「胜负判定提前结束」照旧拦不住。
            //   这是**第34轮"死重载"坑换了个方法重演**：第34轮绕过了 EndCombatInternal()
            //   的死重载、改用 CheckWinCondition，却没发现 CheckWinCondition 自己也是
            //   「公开壳子＋私有真身」同一结构。
            //   ⇒ CombatTurnState 是本体程序集内 internal sealed class，我方不能 typeof，
            //     只能运行时反射拿 MethodInfo 手工 Patch，所以放在白名单循环外单独装。
            try { GuZhenRenWujiGuzhenrenChar.GuZunzheWinCheckPrivatePatch.Install(harmony); }
            catch (Exception ex) { Log.Error("[GuWheelMod] 胜负锁补挂失败: " + ex.Message); }

            // ★R676：增益悬浮面板兜底 —— BaseLib.ModSourceTooltip.Fold 在 seer 的动态提示补丁之后
            //   会越界（godot.log 里 110 次 ArgumentOutOfRangeException，栈顶是 NcreatureStateDisplay.OnHovered）
            //   ⇒ 鼠标指怪时增益列表整块画不出来。这里给 Fold 挂 Finalizer：炸了就退回未折叠列表。
            try { GuZhenRenWujiGuzhenrenChar.GuHoverTipFoldGuard.Install(harmony); }
            catch (Exception ex) { Log.Error("[GuWheelMod] 悬停兜底安装失败: " + ex.Message); }

            // ★R722：骨骼跟随兜底 —— 19:00 装机件里有这个类且日志已见「[骨骼兜底] 已接管」，
            //   但两棵源码树都没有它（E-634），按反编译 1:1 补回；不装则 Spine 释放后每帧刷 ObjectDisposed。
            try { GuZhenRenWujiGuzhenrenChar.GuSpineBoneFollowSafeGuard.Install(harmony); }
            catch (Exception ex) { Log.Error("[GuWheelMod] 骨骼兜底安装失败: " + ex.Message); }

            // ★R790（2026-12-24）：复刻「更流畅的杀戮尖塔2」第三批通用项，两条都自持实现、不依赖对方代码：
            //   A. 后台静态 JIT 预热：低优先级线程 PrepareMethod 本模组自己的方法，把首次出牌/首次开面板的
            //      JIT 停顿挪到加载期；45 秒 / 6000 方法封顶，只编译不执行。日志搜 [预热]。
            //   B. 战斗钩子监听器容量：本体 IterateHookListeners 每次迭代都 `new List(Players.Count*50)`，
            //      而 Players 属性要现拼一个 List 只为取 Count；换成零分配计数。严格只认 1 处模式，
            //      认不出就原样返回，不改逻辑。日志搜 [钩子容量]。
            //   两条都受 user://gu_perf_off.txt 总开关控制。
            try { GuZhenRenWujiGuzhenrenChar.GuJitWarmup.Start(); }
            catch (Exception ex) { Log.Error("[GuWheelMod] JIT 预热启动失败: " + ex.Message); }
            try { GuZhenRenWujiGuzhenrenChar.GuHookCapacityPatch.Install(harmony); }
            catch (Exception ex) { Log.Error("[GuWheelMod] 钩子容量补丁安装失败: " + ex.Message); }
            // ★R842：Spine 多动画待机兜底（参考「更流畅」通用项）。多动画骨架优先挑 idle，
            //   避免换皮立绘定格在攻击/死亡帧。相认不出闭包结构就整体不装。日志搜 [Spine待机]。
            try { GuZhenRenWujiGuzhenrenChar.GuSpineIdleFallback.Install(harmony); }
            catch (Exception ex) { Log.Error("[GuWheelMod] Spine 待机兜底安装失败: " + ex.Message); }

            // ★第242轮：转场材质兜底自测（崩溃点原样复现）。只有 mods\GuWheelMod\selftest_transition.txt
            //   存在时才跑，跑完看日志 [转场自测] 段，然后把 flag 删掉。补丁本身不依赖它。
            try { GuZhenRenWujiGuzhenrenChar.GuTransitionSelfTest.RunIfFlagged(); }
            catch (Exception ex) { Log.Error("[GuWheelMod] 转场自测失败: " + ex.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("②补丁+预热");

            // 第 3 组才恢复选角路径与 RitsuLib 桥（PatchConcrete / 反射）
            if (RestoreGroup >= 3)
            {
                // ★★2026-11-29 第40轮曾把它硬关，2026-12-15 第190轮**重新打开并改成读配置**。
                //
                //   【第40轮当时为什么关】
                //   第39轮只停设置页 ⇒ 用户实测「还是进不去主菜单」，日志仍停在同一处：
                //     21:57:00 group=2 成功日志：`[道痕] 卡→道 映射载入 744 条` 之后紧接着
                //        `Character timeline` ×2 → `[道痕] 自动道属建表完成：2064 张`（共 3088 行）
                //     21:57:50 / 22:04 / 22:05 三次 group=3：同一行之后 **0 行**，连建表完成都没有
                //   ⇒ 设置页已排除（22:05 那次根本没注册它，卡死位置一模一样）。
                //   group3 与 group2 的差异只剩这一个 `GuAssistSelectPatch`，故单独停它验证。
                //
                // ★★第190轮裁定：那个卡死**与本面板无关**，本面板也从未被证伪过。
                //   证据＝godot(5).log 全文 grep `选角色界面|OnSubmenu|助战名单|GuAssist` **零命中**
                //   ⇒ 第40轮之后 150 轮里它一次都没运行过，而同期卡死早已由别处修好
                //   （选角图标/卡框材质兜底 = 第156/163轮，日志见 GuCharacterSelectIconSafePatch）。
                //   也就是说：当年"停它验证"之后再没回头复查，`GuAssistSelect.cs` 400 余行
                //   「勾角色／勾怪物池」功能就这样静默废弃了 150 轮（已写进错误档案）。
                //
                //   现在恢复它的安全依据（两条都已在代码里落实）：
                //     ① 面板创建走 `Callable.From(() => RebuildPanel(self)).CallDeferred()`
                //       ⇒ 不在 OnSubmenuOpened 调用栈里同步建 UI，不可能把选角渲染路径卡住；
                //     ② 名单来源改为读 ModelDb 缓存快照，不在 UI 线程里做重活。
                //   逃生道：手改 user://gu_settings.json 写 {"assist_select_panel":"false"} 重启，
                //   不必再编译一次才能退回。
                bool enableAssistPanel = true;
                try
                {
                    enableAssistPanel = GuZhenRenWujiGuzhenrenChar.GuModSettings.AssistSelectPanelEnabled;
                }
                catch (Exception ex)
                {
                    Log.Error("[GuWheelMod] 读取助战面板开关失败，按默认(开)处理: " + ex.Message);
                    enableAssistPanel = true;
                }
                if (enableAssistPanel)
                    GuZhenRenWujiGuzhenrenChar.GuAssistSelectPatch.PatchConcrete(harmony);
                else
                    Log.Info("GuWheelMod [第190轮] 选角助战面板按配置停用（assist_select_panel=false）");
                    GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("③a 助战面板补丁");

                // ★★2026-12-14 第41轮：**模组配置系统正式启用**（用户要求「学习并构建我们自己的
                //   MOD 配置系统」）。
                //   旧路径 GuRitsuBridge.TryRegister() 是 399 行纯反射拼装，只在框架类型齐全时才敢跑，
                //   且形状与官方用法不一致（官方是强类型 lambda + 显式 cast）⇒ 已弃用该入口。
                //   新路径 GuSettingsPage 直接引用 STS2-RitsuLib 程序集强类型注册，编译器校验签名。
                //   ⚠ 容错要点（当年卡死教训）：整个注册包 try/catch。
                //     RitsuLib 缺席时类型初始化会抛异常，捕获后只记日志，
                //     第二通道（手改 user://gu_settings.json）仍然完全可用。
                try
                {
                    GuZhenRenWujiGuzhenrenChar.GuSettingsPage.Register();
                }
                catch (Exception eSettings)
                {
                    Log.Warn("GuWheelMod [第41轮] 设置页注册失败（可手改 user://gu_settings.json）: "
                             + eSettings.Message, 2);
                }
                GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("③b 设置页注册");
                GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("③设置页与选角");

                GuZhenRenWujiGuzhenrenChar.GuRitsuBridge.RegisterStarterRelicFallback();
            }

            // ★★2026-11-29 第28轮：初始遗物**单独拆出来**，不再跟第3组绑一起。
            //   用户实测：幽魂魔尊「没有我们模组的初始遗物」，导致没仙窍 → 修为完全不涨、
            //   整个蛊界经济（元石/道痕/备置）全部不工作。这是最痛的一条，优先恢复。
            //   风险隔离：本开关只装「StartingRelics getter Postfix」（发遗物），
            //   **不装**助战面板（GuAssistSelectPatch，历史卡死点）与遗物池补丁。
            if (RestoreStartRelics)
            {
                // ★2026-11-29 第37轮（用户实测「黑屏但没有卡死」）：
                //   遗物池补丁原归第 3 组，当前 group=2 ⇒ **没装** ⇒ 任何被悬停/聚焦的
                //   蛊界遗物都会在 `RelicModel.Pool`（本体写死 `First(...)`）抛
                //   「Sequence contains no matching element」，从 `NRelicInventoryHolder.OnFocus`
                //   一路打断界面刷新 ⇒ 表现为黑屏（进程没死，所以"没卡死"）。
                //   只要有"发遗物"就必然有"悬停遗物"，故两件事必须绑在一起装。
                //   ⚠ 本补丁只挂各角色 `GenerateAllRelics` 的 Postfix（往池里加条目），
                //   不碰选角界面、不碰助战面板，风险低。
                GuZhenRenWujiGuzhenrenChar.GuRelicPoolPatch.PatchConcrete(harmony);
                Log.Info("GuWheelMod [单独恢复] 遗物池归属（悬停取池不再抛异常）已启用");

                GuZhenRenWujiGuzhenrenChar.GuRelicStartingPatch.PatchConcrete(harmony);
                Log.Info("GuWheelMod [单独恢复] 初始遗物发放已启用（首扫）");
                // ★2026-11-29 第29轮：**延迟补扫**。本模组 Initialize 早于后续模组 DLL 加载，
                //   首次扫描只能覆盖已加载的角色（实测：无极魔尊在，幽魂魔尊不在）。
                //   挂到场景树首帧后再扫一次（那时所有模组已加载完），PatchConcrete 幂等。
                GuZhenRenWujiGuzhenrenChar.GuRelicRescanBootstrap.Attach(harmony);
                // ★同日：初始牌组（10 张「一转杀道杀蛊」）也单独恢复。
                //   它只挂 `Player.PopulateStartingDeck`（开局建组），**不碰选角界面**，
                //   与历史卡死点（助战面板 OnSubmenuOpened）无关，可安全恢复。
                GuZhenRenWujiGuzhenrenChar.GuStartingDeckPatch.PatchConcrete(harmony);
                Log.Info("GuWheelMod [单独恢复] 初始牌组（一转杀道杀蛊）已启用");
                // ★2026-11-29 第30轮：**卡池注册也必须跟上**（用户实测「进入战斗就没有一转杀道杀蛊」）。
                //   现象：牌组确实加了 10 张（日志有「现共 10 张」），但进战斗手牌/抽牌堆里没有。
                //   根因：`GuColorlessInjectPatch` 归在第 3 组（选角路径），当前只装 group1 ⇒ 没装
                //   ⇒ 这张卡没注册进任何卡池 ⇒ 本体抽牌/建战斗牌堆时按卡池校验被过滤掉。
                //   它只挂 `ColorlessCardPool.GenerateAllCards` 的 Postfix，**不碰选角界面**，安全。
                GuZhenRenWujiGuzhenrenChar.GuColorlessInjectPatch.PatchConcrete(harmony);
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("④初始遗物与卡池");
                Log.Info("GuWheelMod [单独恢复] 无色卡池注入（一转杀道杀蛊等新卡）已启用");
                // ★2026-12-18 R439：食道挂幽魂魔尊、星道挂星宿仙尊（用户指定）。
                //   两个角色所在模组都在我们**之后**加载 ⇒ 不能现在直接 patch 它们的卡池类，
                //   走逐帧探型（GuShiXingAttachProbe）直到类型出现再打，幂等。
                //   只挂三处：Player.PopulateStartingDeck（星宿初始卡组）、
                //   YouHunMoZunCardPool.GenerateAllCards、XingxiuXianZunCardPool.GenerateAllCards，
                //   都不碰选角界面。
                GuZhenRenWujiGuzhenrenChar.GuShiXingAttach.Attach(harmony);
                Log.Info("GuWheelMod [单独恢复] 食道/星道归属接线（幽魂魔尊 / 星宿仙尊）已启用");
                // ★2026-12-29 R1165：皮肤切换器面板补丁**启动即挂**。
                //   现场：godot.log 10444 行「首次展开，全量建表耗时 54288 ms」，
                //   而全文件没有一条 [蛊界][皮肤面板提速]/[分页] 日志 —— 因为用户点的是
                //   SkinSwitcher 自带的选人界面面板，我们的补丁只在自家入口（浮窗/设置页内嵌）里装。
                //   改为场景树逐帧探针，SkinSwitcher 一加载就把分页/局部刷新挂上（幂等）。
                GuZhenRenWujiGuzhenrenChar.GuSkinPanelEarly.Attach();
                // ★2026-12-27 R1069：战斗自愈守护。
                //   现场：CARD.HU_QI 在 Hand 里但没登记进 CombatState ⇒ 出牌抛、结束回合清手牌也抛，
                //   PlayCardAction 与回合循环整条 Task 死掉 ⇒ 卡悬空 + 点结束回合没反应。
                //   修法：CardPileCmd.Add×4 / AddDuringManualCardPlay / CardPile.AddInternal 前补登记，
                //         出牌失败感知 + 看门狗搬尸（悬浮卡归位、幽灵节点清除、交互锁死强制放行）。
                GuZhenRenWujiGuzhenrenChar.GuBattleSelfHeal.Attach(harmony);
                GuZhenRenWujiGuzhenrenChar.GuBattleSelfHeal.EnsureWatchdog();
                // ★2026-12-27 R1108：房间回跳守卫（同层重复开战自动收尾）+ 结束回合点击探针
                GuZhenRenWujiGuzhenrenChar.GuRoomRewindGuard.Attach(harmony);
                Log.Info("GuWheelMod [单独恢复] 战斗自愈守护（补登记/悬浮卡/交互卡死/回合循环死亡收尾）已启用");
                // ★2026-12-27 R1072：沉睡类 Power 归属怪族守卫。
                //   现场：AsleepPower 被挂到 SLUDGE_SPINNER 身上，本体里 (LagavulinMatriarch)Owner.Monster 硬转抛
                //   InvalidCastException ⇒ 回合循环死 ⇒ 结束回合没反应。给 AsleepPower/SlumberPower 的
                //   「伤害后」「回合结束」挂 Prefix：不是原属怪就接管（伤害后摘掉、回合结束自减），是原属怪原样放行。
                GuZhenRenWujiGuzhenrenChar.GuVanillaPowerCastGuard.Attach(harmony);
                Log.Info("GuWheelMod [单独恢复] 沉睡类 Power 归属守卫（AsleepPower/SlumberPower）已启用");
                // ★2026-12-19 R461：星卜机制。
                //   挂 Hook.AfterCardDrawn（本体唯一静态抽牌后钩子）检卜：
                //   带卜标记的牌抽到手牌后入队，由 GuFortuneTicker 逐帧 CardCmd.AutoPlay 打出。
                //   为什么不 patch CardPileCmd.Draw：它是 async 状态机，Postfix 时机不可靠；
                //   Hook.AfterCardDrawn 是同步静态入口且 DrawInternal 在牌已进手牌后才调它。
                GuZhenRenWujiGuzhenrenChar.GuFortune.Attach(harmony);
                GuZhenRenWujiGuzhenrenChar.GuEatReturn.Attach(harmony);
                Log.Info("GuWheelMod [单独恢复] 星卜机制（抽牌后自动打出）已启用");
                // ★2026-11-29 第31轮：**全卡数值同步**单独恢复。
                //   用户要求：「所有一转杀道杀蛊卡牌数值变化都是变化的，包括抽牌堆、弃牌堆，
                //   不是只变化打出的那张」。
                //   实现＝`GuYiZhuanShaGuSyncPatch`（挂 CardModel.OnPlayWrapper，打出本卡后广播
                //   把玩家所有牌区的同名牌次数对齐到最大值）。它原归第 2 组（道痕/附魔），
                //   当前 group=1 ⇒ 没装 ⇒ 只有打出的那张自己涨，其余 9 张在抽牌堆/弃牌堆里保持旧值。
                //   风险：只挂 CardModel.OnPlayWrapper 且**入口先判 `is not GuYiZhuanShaGu` 直接返回**，
                //   对其它卡零介入，与选角界面无关，可安全单独恢复。
                AllowExtraPatch(harmony, "GuYiZhuanShaGuSyncPatch");
                Log.Info("GuWheelMod [单独恢复] 一转杀道杀蛊全卡数值同步已启用");
            }

            // 第 2 组起恢复道属建表引导（会读 Description）
            // ★★2026-11-29 第44轮：**连探针挂载一起停掉**（用户：「先把这个建表这个功能代码单独剔除试试」）。
            //   第43轮日志已把卡死钉在建表内部：
            //     1065 `[道痕] 建表探针已进入场景树（_Ready）`
            //     1086 `[道痕] 建表探针第 1 帧：Built=False 已处理=0`
            //     1087 `[道痕] 卡→道 映射载入 744 条（已启用）`  ← 最后一行，之后彻底没有
            //   探针进树了、第 1 帧也跑了、映射表也载入了，然后就断在
            //   `ModelDbReady()` → `ModelDb.AllSharedCardPools` → `pool.AllCards` 这一步。
            //   为做干净的单变量实验，这里连同 `DaoAutoMap.EnableAutoBuild=false` 一起
            //   把整条建表链路彻底摘掉：不挂探针、不进 EnsureBuilt、不碰 ModelDb。
            const bool EnableDaoAutoMap = false;
            if (RestoreGroup >= 2 && EnableDaoAutoMap)
                GuZhenRenWujiGuzhenrenChar.DaoAutoMapBootstrap.Attach();
            else if (RestoreGroup >= 2)
                Log.Info("GuWheelMod [第44轮] 道属建表已整体剔除（不挂探针、不碰 ModelDb）");

            // ★★2026-11-30 第46轮：替第三方模组（EnchantLib）补注册它的 SavedProperty 键。
            //   用户实测「命败把敌人生命归 0 后，战斗结束不了、前进不了、控制台开不了」，
            //   日志根因：`SavedProperty name MultiEnchantmentMergedStackAmounts could not be mapped to any net ID!`
            //   与第 28 轮 `gu_extra_ench` 完全同构 —— 动作收尾算校验和时抛异常 ⇒ 动作队列死掉。
            //   ⚠ 注册必须晚于 `ModelIdSerializationCache.Init()`，所以这里只登记到延迟执行，
            //     真正写入在模型库就绪后（见 DaoAutoMapBootstrap 同款思路：挂一个一次性探针）。
            GuZhenRenWujiGuzhenrenChar.GuNetIdBootstrap.Attach();
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("⑤道痕建表与网络ID");

            // ★2026-12-01 第51轮：**音乐盒**（用户需求：复刻 P3R 结城理模组的音乐盒）。
            //   接入方式刻意避开 Harmony 白名单体系：上面那段 `allow.Contains(t.Name)` 会把
            //   任何"带 [HarmonyPatch] 但不在 Group1/Group2"的类直接跳过（本轮首次实机就是这个原因：
            //   install 了 dll 但日志里一行 [蛊界音乐盒] 都没有）。
            //   改为主动挂载：
            //     MusicBoxNativeMute.Install()   → 反射挂 Prefix 到 NAudioManager.SetBgmVol（压原版 BGM）
            //     GuMusicBoxBootstrap.Attach()   → 挂探针，等 NRun 进树再把音乐盒面板挂上去
            //   两者都 try/catch 且可降级：挂不上时音乐盒照常出声，只是不压原版 BGM，绝不拖垮模组。
            try
            {
                GuZhenRenWujiGuzhenrenChar.MusicBoxNativeMute.Install();
                GuZhenRenWujiGuzhenrenChar.GuMusicBoxBootstrap.Attach();
                Log.Info("GuWheelMod [第51轮] 音乐盒已接入（反射压制 BGM + 探针挂载面板）");
            }
            catch (Exception mbEx)
            {
                Log.Error("[第51轮] 音乐盒接入失败（已跳过，不影响其它功能）: " + mbEx.Message);
            }

            // ★R1012：**AI 队友总闸**（用户 2026-12-26：「我们的AI和尖塔搭子是默认关闭的，
            //   可以在 mod 配置，和蛊界配置台开关」）。
            //   两个第三方模组（AiTeammate / SpireMate）各一个开关，默认关，两侧同键：
            //     设置页 ai_teammates 节 / 配置台「AI 队友 · …」两行 → ai_teammate_enabled、spiremate_enabled。
            //   落点：反射把 Prefix 挂到 AiTeammate.ObserverMode.IsObserverOnlyActive()（它自己的零介入闸）
            //         与 SpireMate.Team.Update(ulong)（它唯一的每帧主循环）。
            //   两者所在 DLL 都比我们晚加载，所以走逐帧探型；不经白名单、各自 try/catch，挂不上只打一行日志。
            try
            {
                GuZhenRenWujiGuzhenrenChar.GuAiModsGate.Attach(harmony);
            }
            catch (Exception aiEx)
            {
                Log.Error("[R1012] AI 队友总闸接入失败（已跳过，两个 AI 模组会照常行动）: " + aiEx.Message);
            }

            // ★2026-12-17 第203轮：**主菜单两处异常**（用户：「两个主菜单 bug 一起清完 修复这个」）。
            //   ① 气道主菜单底图在节点还没进树时就 Attach ⇒ `Parameter "data.tree" is null`
            //      ＋ 走兜底分支挂到菜单节点上（Layer=-1 被本体背景挡住）。改「进树后再挂」。
            //   ② 蛊真人主菜单过场的 cinematic.json 指向 4 段根本不存在的 ogv ⇒ 进菜单先铺黑底、
            //      再刷 4 条「片段加载失败」。改「LoadConfig 后剔掉不存在的片段」。
            //   两者都反射挂别家方法，不进白名单；各自 try/catch，挂不上只打一行日志。
            try
            {
                GuZhenRenWujiGuzhenrenChar.GuMenuFix.EnsureInstalled();
            }
            catch (Exception mfEx)
            {
                Log.Error("[第203轮] 主菜单修复接入失败（已跳过，不影响其它功能）: " + mfEx.Message);
            }

            // ★2026-12-18 第322轮：**主菜单过场用气道素材**（用户：「就用这个气道包的当主菜单过场和底图了，
            //   另一个暂时不用」）。气道自己的 intro.webm 从来没进过 qidao.pck，而 Godot 4 只认 .ogv，
            //   所以由本模组把转好的 `res://gujie_mainmenu/intro.ogv` 铺到 NMainMenu 上播（可跳过、每启动一次）。
            //   底图与配乐由 GuMainMenuIntro 自己铺（气道挂的 CanvasLayer(-1) 被本体背景盖住，见该类注释）。
            try
            {
                GuZhenRenWujiGuzhenrenChar.GuMainMenuIntro.EnsureInstalled();
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("⑥音乐盒与主菜单");
            }
            catch (Exception miEx)
            {
                Log.Error("[第322轮] 主菜单过场接入失败（已跳过，不影响其它功能）: " + miEx.Message);
            }

            // ★2026-12-15 第 1 步（进阶 A28 硬前置）：**尊者缩放豁免闸**接入。
            //   方案 §5.2 —— 上任何数值倍率档之前必须先有这道闸，否则尊者 9.99e8 道痕会被倍率乘爆，
            //   并顺「同生共死」把膨胀灌进玩家上限（R42 int32 溢出同型隐患）。
            //   刻意**不进白名单**：它反射挂的是外部模组的 internal 方法，编译期类型不存在，
            //   只能用 Harmony.Patch(MethodInfo, HarmonyMethod) 手动挂（同音乐盒那一类），
            //   所以没有 [HarmonyPatch] 特性 ⇒ 登记白名单反而误导后人。详见文件头注释。
            //   验收看日志两类行：`[蛊界豁免闸] 已挂载/未发现 …` ＋ A28 生效后会出现「跳过缩放（尊者豁免）」。
            try
            {
                GuZunzheScaleExempt.EnsureInstalled();
            }
            catch (Exception exExempt)
            {
                Log.Error("[进阶] 尊者缩放豁免闸接入失败（已跳过，A28 倍率请勿上线）: " + exExempt.Message);
            }

            Log.Info($"GuWheelMod（蛊界转盘·独立） - 分组恢复 group={RestoreGroup} 加载成功!");

            // R294 命中特效素材自检（不依赖战斗，启动日志里就能看到两套序列在不在包里）
            try { GuVfxFx.LogAssetSummary(); }
            catch (Exception vfxEx) { Log.Warn("[GuVfx] 素材自检失败: " + vfxEx.Message); }

            // ★R772：核对「来自哪个Mod？赛尔号 (seer)」这行的开关实际值（详见 GuSourceTipDiag）
            try { GuSourceTipDiag.LogEffective("启动"); }
            catch (Exception tipEx) { Log.Warn("[来源标签] 自检失败: " + tipEx.Message); }

            // ★★2026-12-17 第275轮：**赛尔号四项业务机制落地**（用户原话「可以抄啊，这种设计代码可以抄」
            //   ＋「固定战斗结束奖励 4 张、其中一张是无色牌，学它怎么实现」）。
            //   与音乐盒/HokEquip 同型：不走 Group1/2/3 白名单（它们不在 allow 清单里，会被静默跳过），
            //   这里主动 PatchConcrete，每个 try/catch 独立，一条挂不上不连坐其余。
            //   ① GuRewardPoolPatch   —— Hook.TryModifyCardRewardOptions 的 Postfix：
            //        战斗奖励按 gu_card_chance 概率换我方卡池卡 → 补到 gu_reward_count 张 → 末位换一张无色牌。
            //   ② GuEncounterRatioPatch —— ActModel.AllEncounters getter + GenerateRooms：
            //        蛊界遭遇按 gu_monster_ratio（默认 50%）与蛊界事件按 gu_event_ratio（默认 0＝关）配比。
            //   ③ GuAnimKeepPatch     —— NCreature.SetAnimationTrigger：gu_monster_anim 关时钉在 Idle 第 0 帧。
            //   验收看日志四行：`[蛊界奖励] 已挂 Hook.TryModifyCardRewardOptions`、
            //   `[蛊界遭遇比] 已挂 ActModel.AllEncounters`、`[蛊界遭遇比] 已挂 ActModel.GenerateRooms`、
            //   `[蛊界动画] 已挂 NCreature.SetAnimationTrigger`。
            try { GuZhenRenWujiGuzhenrenChar.GuRewardPoolPatch.PatchConcrete(harmony); }
            catch (Exception rwEx) { Log.Error("[第275轮] 奖励卡池改造接入失败（已跳过）: " + rwEx.Message); }

            try { GuZhenRenWujiGuzhenrenChar.GuEncounterRatioPatch.PatchConcrete(harmony); }
            catch (Exception erEx) { Log.Error("[第275轮] 遭遇/事件比例接入失败（已跳过）: " + erEx.Message); }

            try { GuZhenRenWujiGuzhenrenChar.GuAnimKeepPatch.PatchConcrete(harmony); }
            catch (Exception anEx) { Log.Error("[第275轮] 动画保留接入失败（已跳过）: " + anEx.Message); }

            // ★2026-12-19 R472：本体叠加链旁路挂载。
            //   GuOverlay*Patch 系列不在 Group1/Group2 白名单，扫描器会静默 skip；
            //   这里主动遍历挂载，逐类独立 try/catch，一条挂不上不连坐其余。
            try { GuZhenRenWujiGuzhenrenChar.GuRelicOverlayBootstrap.Attach(harmony); }
            catch (Exception ovEx) { Log.Error("[本体叠加] 叠加链旁路挂载失败（已跳过，不影响其它功能）: " + ovEx.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("⑦奖励池与遗物叠层");

            // ★2026-12-16 第198轮：**王者荣耀装备系统**并入（用户要求「把王者荣耀装备系统的相关成果复刻到我们模组里」）。
            //   来源：云主机 `38458649593480194` 的独立模组 王者荣耀装备_HokEquip v0.2.1（83 件装备 / 6 格 / B 键商店）。
            //   并入方式与音乐盒同型：**刻意绕开白名单**（它的补丁类名不在 Group1/2/3，进白名单会被静默跳过），
            //   由 HokBootstrap 自建 Harmony 实例（id=hokequip.patches）逐条挂、错一条不连坐。
            //   装备图标读 <dll 目录>\Art\Items\*.png（磁盘直读，改图免重打包 pck）。
            //   验收看日志：`[HokEquip] Harmony 补丁 N 条已挂` / `[HokEquip] 王者荣耀装备系统已并入蛊界转盘`。
            try
            {
                GuZhenRenWujiGuzhenrenChar.Hok.HokBootstrap.Install();
            }
            catch (Exception hokEx)
            {
                Log.Error("[第198轮] 装备与经济系统接入失败（已跳过，不影响蛊界本体）: " + hokEx.Message);
            }
            // ★R945：逐模组 Initialize 计时（取证用）。
            //   证据：13:36 抓的托管栈里主线程栈顶是 seer.ModInitializer.Initialize →
            //   Harmony PatchClassProcessor.Patch → MonoMod Detour.CreateDetour → CompileMethod，
            //   外层是 ModManager.TryLoadMod/CallModInitializer ⇒ 开局巨帧是别的模组在装补丁。
            //   这一段装完以后，后续每个模组的 Initialize 都会打「▶ / ⏹ 用时=NNNms」，
            //   谁吃掉几十秒直接对号入座。我方自己的耗时仍看 [启动分段]。
            try { GuZhenRenWujiGuzhenrenChar.GuModInitTimer.Install(harmony); }
            catch (Exception mitEx) { Log.Error("[R945] 模组初始化计时安装失败: " + mitEx.Message); }

            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("初始化全部完成");
            // ★R935：一张小结收尾——总长 + 最慢三段，翻日志时不用自己比。
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Summarize();
        }
        catch (Exception e)
        {
            Log.Error("GuWheelMod（蛊界转盘·独立） - 加载失败");
            var inner = (e as System.Reflection.TargetInvocationException)?.InnerException ?? e;
            Log.Error(inner.GetType().Name + ": " + inner.Message);
            Log.Error(inner.ToString());
        }
    }
}


