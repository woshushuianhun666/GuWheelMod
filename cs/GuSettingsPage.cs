// ★★2026-12-14 第41轮：蛊界模组自己的配置系统（强类型 RitsuLib 版）。
// ★★2026-12-17 第270轮：**与「蛊界配置台」遗物面板同源补齐**。
//
// 本轮缘由（用户原话）：
//   「我说的是这些相关MOD配置设置，赛尔号能复刻到我们模组的都复刻到我们模组」
//   「然后这些MOD配置设置也要及时给蛊界配置台遗物也更新相应的功能」
//
// 事实：`GuConfigPanel`（右键「蛊界配置台」遗物开的那个面板）一直有 21 项，
//   而本设置页只有 5 项 —— 同一份 user://gu_settings.json，两个入口能看到的东西不一样。
//   本轮把面板里的项**逐个搬到设置页**（分区+说明+滑块+状态回显），两边从此一一对应：
//     怪物 4 项 / 尊者 2 项 / 视觉 6 项 / 语音 2 项 / 范围掉落 2 项 / 遗物栏 1 项 /
//     无尽轮回 5 项 / 古人助战 1 项 / 炼蛊 1 项 = 24 项（与面板 AllRows 的 24 行一一对应）
//   反向也补：面板本轮新增「炼蛊」「助战名单面板」两行（见 GuConfigRelic.cs）。
//
// ★为什么重写而不是沿用 GuRitsuBridge：
//   第39轮那套是 399 行纯反射拼装，当年在主菜单构造期把整局卡死。官方正解是
//   直接引用程序集 + 强类型 lambda，编译器校验签名。
//
// ★真值来源仍是 user://gu_settings.json（GuModSettings）：
//   本文件的 Binding 读写全部转发给 GuModSettings.GetXxx/SetValue，不在框架里另存副本。
//
// ★三条业务规则（用户明确要求，改动前先看这里）：
//   1) 怪物增益总开关关掉 ⇒ 普通怪物回到原版杀戮尖塔，不残留我方任何增益
//   2) 进阶 11（及以上）⇒ 无论开关怎么设，强制开启怪物全部增益
//   3) 尊者（GuZunzheMonsterBase）的 BUFF 与机制**完全不受本页任何开关影响**
//
// ★容错纪律：注册过程整体 try/catch。RitsuLib 缺席或版本不对时只打日志、不影响进游戏。

using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using STS2RitsuLib;
using STS2RitsuLib.Data;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Utils.Persistence;
using STS2RitsuLib.Utils.Persistence.Migration;

namespace GuZhenRenWujiGuzhenrenChar;

internal static partial class GuSettingsPage
{
    private const string ModId = "GuWheelMod";
    private const string DataKey = "settings";
    private const string LogTag = "[蛊界设置页] ";

    private static bool _registered;

    // ═══════════════ 旧有 5 个 Binding（第41/190/197轮，顺序不要动）═══════════════
    private static readonly ModSettingsCallbackValueBinding<bool> MonsterBuffBinding =
        new(ModId, DataKey, (SaveScope)0,
            (Func<bool>)ReadMonsterBuff, (Action<bool>)WriteMonsterBuff, new Action(Save));

    private static readonly ModSettingsCallbackValueBinding<bool> ZunzheAllMapsBinding =
        new(ModId, DataKey, (SaveScope)0,
            (Func<bool>)ReadZunzheAllMaps, (Action<bool>)WriteZunzheAllMaps, new Action(Save));

    private static readonly ModSettingsCallbackValueBinding<bool> ZunzheBossBinding =
        new(ModId, DataKey, (SaveScope)0,
            (Func<bool>)ReadZunzheBoss, (Action<bool>)WriteZunzheBoss, new Action(Save));

    private static readonly ModSettingsCallbackValueBinding<bool> GurenAssistBinding =
        new(ModId, DataKey, (SaveScope)0,
            (Func<bool>)ReadGurenAssist, (Action<bool>)WriteGurenAssist, new Action(Save));

    private static readonly ModSettingsCallbackValueBinding<bool> GuLianBinding =
        new(ModId, DataKey, (SaveScope)0,
            (Func<bool>)ReadGuLian, (Action<bool>)WriteGuLian, new Action(Save));

    // ═══════════════ 第270轮新增 Binding：与「蛊界配置台」面板逐项对齐 ═══════════════
    private static readonly ModSettingsCallbackValueBinding<bool> TiandaoSzBinding = BB("tiandao_sz", true);
    private static readonly ModSettingsCallbackValueBinding<bool> MonsterAbilityBinding = BB(GuModSettings.MonsterAbilityKey, false);
    private static readonly ModSettingsCallbackValueBinding<double> MonsterAbilityMultBinding = DD(GuModSettings.MonsterAbilityMultKey, 0.5, 0.0, 3.0);
    private static readonly ModSettingsCallbackValueBinding<bool> BossVoiceAnyBinding = BB("boss_voice_any_monster", false);
    private static readonly ModSettingsCallbackValueBinding<double> BossVoiceVolBinding = DD("boss_voice_volume", 100.0, 0.0, 300.0);
    private static readonly ModSettingsCallbackValueBinding<bool> QimenBoardBinding = BB(GuModSettings.QimenBoardKey, true);
    private static readonly ModSettingsCallbackValueBinding<string> QimenPosBinding = SS(GuModSettings.QimenBoardPosKey, "top_left");
    private static readonly ModSettingsCallbackValueBinding<bool> TaijiBinding = BB(GuModSettings.TaijiBoardKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> FuheBoardBinding = BB(GuModSettings.FuheBoardKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> FuheRewardBinding = BB(GuModSettings.FuheRewardKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> CardDaoLabelBinding = BB(GuModSettings.CardDaoLabelKey, false);
    // ★R1071：道包（流派卡包）总闸。具体勾选在 GuCardPackPanel（本页按钮打开），这里只管总闸。
    private static readonly ModSettingsCallbackValueBinding<bool> CardPackGuardBinding = BB(GuModSettings.CardPackGuardKey, true);
    // ★R1071-B/C：角色包过滤总闸 + 角色卡判定模式（与配置台、勾选面板同键同默认）
    private static readonly ModSettingsCallbackValueBinding<bool> RolePackGuardBinding = BB(GuModSettings.RolePackGuardKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> RolePackSoloBinding = BB(GuModSettings.RolePackSoloKey, false);
    // ★R1109：本命蛊受众四开关（与「蛊界配置台 · 本命蛊」同键同默认，双端同源）
    private static readonly ModSettingsCallbackValueBinding<bool> BenMingGuAnyBinding = BB(GuModSettings.BenMingGuAnyKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> BenMingGuZunzheBinding = BB(GuModSettings.BenMingGuZunzheKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> BenMingGuModBinding = BB(GuModSettings.BenMingGuModKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> BenMingGuVanillaBinding = BB(GuModSettings.BenMingGuVanillaKey, true);
    private static readonly ModSettingsCallbackValueBinding<string> RelicPoolBinding = SS(GuModSettings.RelicPoolKey, GuModSettings.ScopeOwn);
    private static readonly ModSettingsCallbackValueBinding<string> DeckScopeBinding = SS(GuModSettings.StartingDeckKey, GuModSettings.DeckDefaultList);
    private static readonly ModSettingsCallbackValueBinding<bool> RelicUiFoldedBinding = BB("relic_ui_folded", false);

    // ★R618 遗物叠加三开关（与「蛊界配置台 · 遗物」同键同默认）
    private static readonly ModSettingsCallbackValueBinding<bool> OverlayAtomGuBinding = BB(GuModSettings.OverlayAtomGuKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> OverlayBorrowBinding = BB(GuModSettings.OverlayBorrowKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> OverlayAtomAllBinding = BB(GuModSettings.OverlayAtomAllKey, false);
    private static readonly ModSettingsCallbackValueBinding<bool> AtomCardBinding = BB(GuModSettings.AtomCardKey, false);
    private static readonly ModSettingsCallbackValueBinding<bool> AtomPowerBinding = BB(GuModSettings.AtomPowerKey, false);
    private static readonly ModSettingsCallbackValueBinding<bool> EndlessBinding = BB(GuModSettings.EndlessEnabledKey, true);
    private static readonly ModSettingsCallbackValueBinding<int> EndlessRelicBinding = II(GuModSettings.EndlessRelicCountKey, 10, 0, 30);
    private static readonly ModSettingsCallbackValueBinding<int> EndlessCardBinding = II(GuModSettings.EndlessCardCountKey, 10, 0, 30);
    private static readonly ModSettingsCallbackValueBinding<int> EndlessXianYuanBinding = II(GuModSettings.EndlessXianYuanKey, 100, 0, 2000);
    private static readonly ModSettingsCallbackValueBinding<int> EndlessGoldBinding = II(GuModSettings.EndlessGoldKey, 1000, 0, 20000);

    // ★R722 全量遗物进池（与「蛊界配置台 · 遗物」同键同默认；GuSeerAllRegister 依赖这两项）
    private static readonly ModSettingsCallbackValueBinding<bool> FullRelicPoolBinding = BB(GuModSettings.FullRelicPoolKey, true);
    private static readonly ModSettingsCallbackValueBinding<int> FullRelicPoolRateBinding = II(GuModSettings.FullRelicPoolRateKey, 100, 0, 100);
    // ★R963 上游复用卡进无色池（与「蛊界配置台 · 遗物」同键同默认，默认开）
    private static readonly ModSettingsCallbackValueBinding<bool> GzrPowCardsBinding = BB(GuModSettings.GzrPowCardsKey, true);
    // ★R957 三元问道·夕式「对 BOSS 的强化」：尊者硬化外壳额外层（0＝关，默认）
    private static readonly ModSettingsCallbackValueBinding<int> BossShellExtraBinding = II(GuModSettings.BossShellExtraKey, 0, 0, 99);
    /// <summary>★R936：人定胜天发给所有角色（默认 true）。</summary>
    private static readonly ModSettingsCallbackValueBinding<bool> RenDingAllBinding = BB(GuModSettings.RenDingAllKey, true);
    /// <summary>★R936：人定胜天发给尊者角色（默认 true，与上一条互相独立）。</summary>
    private static readonly ModSettingsCallbackValueBinding<bool> RenDingZunzheBinding = BB(GuModSettings.RenDingZunzheKey, true);

    // ═══════════════ 第275轮新增 Binding：赛尔号四项业务机制 + 奖励张数 ═══════════════
    private static readonly ModSettingsCallbackValueBinding<double> GuCardChanceBinding = DD(GuModSettings.GuCardChanceKey, 45.0, 0.0, 100.0);
    private static readonly ModSettingsCallbackValueBinding<double> GuMonsterRatioBinding = DD(GuModSettings.GuMonsterRatioKey, 50.0, 0.0, 70.0);
    private static readonly ModSettingsCallbackValueBinding<double> GuEventRatioBinding = DD(GuModSettings.GuEventRatioKey, 0.0, 0.0, 70.0);
    private static readonly ModSettingsCallbackValueBinding<bool> GuRewardFourBinding = BB(GuModSettings.GuRewardFourKey, true);
    private static readonly ModSettingsCallbackValueBinding<int> GuRewardCountBinding = II(GuModSettings.GuRewardCountKey, 4, 1, 6);
    // ★R758：此前只有 GuModSettings.GuRewardTurnRuleEnabled 属性被 GuRewardPoolPatch 用，两端都没 UI 入口（审计补口）
    private static readonly ModSettingsCallbackValueBinding<bool> RewardTurnRuleBinding = BB(GuModSettings.GuRewardTurnRuleKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> GuMonsterAnimBinding = BB(GuModSettings.GuMonsterAnimKey, true);
    // ★R669：荒兽池总开关（与「蛊界配置台 · 怪物」同一键 gu_beast_pool）
    private static readonly ModSettingsCallbackValueBinding<bool> BeastPoolBinding = BB(GuModSettings.BeastPoolKey, true);
    // ★R763：人物池（475 只）/ 赛尔 54 修士池（与「蛊界配置台 · 怪物」同键同默认，双端同源）
    private static readonly ModSettingsCallbackValueBinding<bool> PersonPoolBinding = BB(GuModSettings.PersonPoolKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> Seer54PoolBinding = BB(GuModSettings.Seer54PoolKey, true);
    // ★R1012：AI 队友两个开关（与「蛊界配置台 · AI 队友」同键同默认，默认都关）
    private static readonly ModSettingsCallbackValueBinding<bool> AiTeammateBinding = BB(GuModSettings.AiTeammateEnabledKey, false);
    private static readonly ModSettingsCallbackValueBinding<bool> SpireMateBinding = BB(GuModSettings.SpireMateEnabledKey, false);
    // ★R1086 进阶（Ascension）双端入口：与「蛊界配置台 · 进阶」同键同默认
    private static readonly ModSettingsCallbackValueBinding<bool> AscCap30Binding = BB(GuModSettings.AscCap30Key, true);
    private static readonly ModSettingsCallbackValueBinding<bool> AscExtraMasterBinding = BB(GuModSettings.AscExtraMasterKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> AscExtraShelfBinding = BB(GuModSettings.AscExtraShelfKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> AscExtraCurseBinding = BB(GuModSettings.AscExtraCurseKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> AscExtraPotionSealBinding = BB(GuModSettings.AscExtraPotionSealKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> AscExtraStatCrushBinding = BB(GuModSettings.AscExtraStatCrushKey, true);
    // ── 更嚎的体验（复刻，工坊 3748889938）第一批：每幕血量倍率 + 商店删牌门槛 ──
    //   源模组卖点是「每项调整都能单独开关」，故这里全独立、默认关（不改现状）。
    private static readonly ModSettingsCallbackValueBinding<bool> HaoActHpOnBinding = BB(GuModSettings.HaoActHpOnKey, false);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp1Binding = II(GuModSettings.HaoActHpAct1Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp2Binding = II(GuModSettings.HaoActHpAct2Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp3Binding = II(GuModSettings.HaoActHpAct3Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp4Binding = II(GuModSettings.HaoActHpAct4Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp5Binding = II(GuModSettings.HaoActHpAct5Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp6Binding = II(GuModSettings.HaoActHpAct6Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp7Binding = II(GuModSettings.HaoActHpAct7Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp8Binding = II(GuModSettings.HaoActHpAct8Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp9Binding = II(GuModSettings.HaoActHpAct9Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp10Binding = II(GuModSettings.HaoActHpAct10Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp11Binding = II(GuModSettings.HaoActHpAct11Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp12Binding = II(GuModSettings.HaoActHpAct12Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp13Binding = II(GuModSettings.HaoActHpAct13Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp14Binding = II(GuModSettings.HaoActHpAct14Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HaoActHp15Binding = II(GuModSettings.HaoActHpAct15Key, 100, 10, 500);
    private static readonly ModSettingsCallbackValueBinding<bool> HaoShopRemovalBinding = BB(GuModSettings.HaoShopRemovalKey, false);
    private static readonly ModSettingsCallbackValueBinding<int>[] HaoActHpBindings = new ModSettingsCallbackValueBinding<int>[] { HaoActHp1Binding, HaoActHp2Binding, HaoActHp3Binding, HaoActHp4Binding, HaoActHp5Binding, HaoActHp6Binding, HaoActHp7Binding, HaoActHp8Binding, HaoActHp9Binding, HaoActHp10Binding, HaoActHp11Binding, HaoActHp12Binding, HaoActHp13Binding, HaoActHp14Binding, HaoActHp15Binding };
    // ★R842：性能四项（复刻「更流畅的杀戮尖塔2」；与「蛊界配置台 · 性能」同键同默认）
    private static readonly ModSettingsCallbackValueBinding<bool> PerfMasterBinding = BB(GuModSettings.PerfMasterKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> PerfExclusiveBinding = BB(GuModSettings.PerfExclusiveKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> PerfJitWarmBinding = BB(GuModSettings.PerfJitWarmKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> PerfSpineIdleBinding = BB(GuModSettings.PerfSpineIdleKey, true);
    // ★R860：预热是否包含本体代码
    private static readonly ModSettingsCallbackValueBinding<bool> PerfJitWarmBaseBinding = BB(GuModSettings.PerfJitWarmBaseKey, true);
    // ★R866：极简渲染（关掉装饰性逐帧自转/重绘）
    private static readonly ModSettingsCallbackValueBinding<bool> PerfFrugalBinding = BB(GuModSettings.PerfFrugalKey, false);
    private static readonly ModSettingsCallbackValueBinding<bool> PerfUnlockBinding = BB(GuModSettings.PerfUnlockKey, false);
    // ★R926：自动帧率探针（每次启动约 60 秒后做一次解锁对照，3 秒后还原）
    private static readonly ModSettingsCallbackValueBinding<bool> PerfAutoProbeBinding = BB(GuModSettings.PerfAutoProbeKey, true);
    // ★R675：常驻增益守护 + 守护日志（与「蛊界配置台 · 怪物」同键同默认）
    private static readonly ModSettingsCallbackValueBinding<bool> BuffGuardBinding = BB(GuModSettings.MonsterBuffGuardKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> BuffGuardLogBinding = BB(GuModSettings.MonsterBuffGuardLogKey, true);
    private static readonly ModSettingsCallbackValueBinding<bool> BuffGuardAllBinding = BB(GuModSettings.MonsterBuffGuardAllKey, true);

    // ═══════════════ 第298轮新增 Binding：王者装备（与「蛊界配置台」同名同默认值）═══════════════
    // ═══════════════ 第313轮：数值全部改王者原口径（价格 1:1、工资 120 金/分、清场金按兵线/暴君）═══════════════
    private static readonly ModSettingsCallbackValueBinding<bool> HokSystemBinding = BB("hok_system_enabled", true);
    private static readonly ModSettingsCallbackValueBinding<bool> HokShopBinding = BB("hok_shop_enabled", true);
    private static readonly ModSettingsCallbackValueBinding<int> HokStartGoldBinding = II("hok_start_gold", 0, 0, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HokGoldPerMinBinding = II("hok_gold_per_minute", 120, 0, 600);
    private static readonly ModSettingsCallbackValueBinding<int> HokNormalGoldBinding = II("hok_normal_clear_gold", 225, 0, 500);
    private static readonly ModSettingsCallbackValueBinding<int> HokEliteGoldBinding = II("hok_elite_clear_gold", 150, 0, 800);
    private static readonly ModSettingsCallbackValueBinding<int> HokBossGoldBinding = II("hok_boss_clear_gold", 180, 0, 2000);
    private static readonly ModSettingsCallbackValueBinding<int> HokLootPctBinding = II("hok_loot_bonus_pct", 0, 0, 200);

    // ═══════════════ R380 新增 Binding：万蛊大乱斗（与「蛊界配置台」同名同默认值）═══════════════
    //   ★ 默认值必须与 GuMayhem 侧 GuMayhemSettings 的默认值一致：
    //     每幕 2 纹 / 能量 +1 / 抽牌 +1 / 上限 3.0 / 敌方下限 0.30 / 万象 60 血。
    private static readonly ModSettingsCallbackValueBinding<bool> MayhemEnabledBinding = BB(GuModSettings.MayhemEnabledKey, true);
    private static readonly ModSettingsCallbackValueBinding<string> MayhemModeBinding = SS(GuModSettings.MayhemModeKey, "Mayhem");
    private static readonly ModSettingsCallbackValueBinding<int> MayhemRunesBinding = II(GuModSettings.MayhemRunesKey, 2, 0, 6);
    private static readonly ModSettingsCallbackValueBinding<int> MayhemEnergyBinding = II(GuModSettings.MayhemEnergyKey, 1, -2, 4);
    private static readonly ModSettingsCallbackValueBinding<int> MayhemDrawBinding = II(GuModSettings.MayhemDrawKey, 1, -2, 4);
    private static readonly ModSettingsCallbackValueBinding<double> MayhemMaxMultBinding = DD(GuModSettings.MayhemMaxMultKey, 3.0, 1.0, 10.0);
    private static readonly ModSettingsCallbackValueBinding<double> MayhemEnemyMultBinding = DD(GuModSettings.MayhemEnemyMultKey, 0.30, 0.05, 1.0);
    private static readonly ModSettingsCallbackValueBinding<int> MayhemWanxiangHpBinding = II(GuModSettings.MayhemWanxiangHpKey, 60, 20, 200);
    private static readonly ModSettingsCallbackValueBinding<bool> MayhemSingleLineBinding = BB(GuModSettings.MayhemSingleLineKey, true);

    // ═══════════════ R626：PowerRelics 能力牌遗物（与「蛊界配置台」同名同默认，默认关）═════════
    /// <summary>R648：场景背景切换器四类房间的模式（rotate / fixed / off）。</summary>
    private static readonly ModSettingsCallbackValueBinding<string> BdBattleBinding = SS(GuModSettings.BdBattleKey, "rotate");
    private static readonly ModSettingsCallbackValueBinding<string> BdShopBinding = SS(GuModSettings.BdShopKey, "rotate");
    private static readonly ModSettingsCallbackValueBinding<string> BdTreasureBinding = SS(GuModSettings.BdTreasureKey, "rotate");
    private static readonly ModSettingsCallbackValueBinding<string> BdRestBinding = SS(GuModSettings.BdRestKey, "rotate");

    // ★R756：事件房背景（第 5 类）——事件场景自带整屏背景，这里垫一层并把自带背景压到 25%，
    //   让我们的图当主视觉、事件文字框照旧可读。
    private static readonly ModSettingsCallbackValueBinding<string> BdEventBinding = SS(GuModSettings.BdEventKey, "rotate");

    // R649：技能特效总开关
    private static readonly ModSettingsCallbackValueBinding<bool> FxBinding = BB(GuModSettings.FxKey, true);

    // R673：休息处立绘微动（呼吸起伏 + 淡入），让静态立绘看起来是活的
    private static readonly ModSettingsCallbackValueBinding<bool> RestAnimBinding = BB(GuModSettings.RestAnimKey, true);

    // ★R785：休息处轮换里「场景类」占比（0–100，默认 50 = 1:1）
    private static readonly ModSettingsCallbackValueBinding<int> RestSceneRatioBinding = II(GuModSettings.RestSceneRatioKey, 50, 0, 100);

    // ★R758：角色美术 8 槽位之一 —— 顶部头像（char_art.json 的 topicon）
    private static readonly ModSettingsCallbackValueBinding<bool> CharArtTopIconBinding = BB(GuModSettings.CharArtTopIconKey, true);

    // ★R758：角色美术之 —— 地图标记（char_art.json 的 mapmarker）
    private static readonly ModSettingsCallbackValueBinding<bool> CharArtMapMarkerBinding = BB(GuModSettings.CharArtMapMarkerKey, true);

    // ★R758：角色美术之 —— 选人界面立绘（char_art.json 的 selectportrait）
    private static readonly ModSettingsCallbackValueBinding<bool> CharArtSelectPortraitBinding = BB(GuModSettings.CharArtSelectPortraitKey, true);

    // ★R834：角色美术第 10 槽 —— 锁定态选人立绘（char_art.json 的 selectlock）。
    //   锁态是独立一张图（灰锁/剪影），没配就沿用本体灰锁图，不会把已解锁立绘顶上去。
    private static readonly ModSettingsCallbackValueBinding<bool> CharArtSelectLockBinding = BB(GuModSettings.CharArtSelectLockKey, true);

    // ★R786：角色美术第 9 槽 —— 描边图标（图鉴 / 远古对话 / 多人投票里那圈描边）。
    //   此前代码借 ca_topicon 当开关，关顶部头像会连带停掉描边；现在独立成 ca_outline。
    private static readonly ModSettingsCallbackValueBinding<bool> CharArtOutlineBinding = BB(GuModSettings.CharArtOutlineKey, true);

    // ★R758：角色美术之 —— 选人界面整屏背景（char_art.json 的 selectbg；挂点 = AssetCache.GetScene）
    private static readonly ModSettingsCallbackValueBinding<bool> CharArtSelectBgBinding = BB(GuModSettings.CharArtSelectBgKey, true);

    // ★R758：静态立绘槽（篝火/商店）。做法是「隐藏 SpineSprite + 叠自己的 Sprite2D」，
    //   高度/XY 必须按实机画面调，所以做成滑条。跟配置台 ca_static* 四个键同名同默认。
    private static readonly ModSettingsCallbackValueBinding<bool> CharArtStaticBinding = BB(GuModSettings.CharArtStaticKey, true);
    private static readonly ModSettingsCallbackValueBinding<int> CharArtStaticHBinding = II(GuModSettings.CharArtStaticHKey, 260, 120, 600);
    private static readonly ModSettingsCallbackValueBinding<int> CharArtStaticXBinding = II(GuModSettings.CharArtStaticXKey, 0, -300, 300);
    private static readonly ModSettingsCallbackValueBinding<int> CharArtStaticYBinding = II(GuModSettings.CharArtStaticYKey, 0, -300, 300);
    private static readonly ModSettingsCallbackValueBinding<int> CharArtAnimFpsBinding = II(GuModSettings.CharArtAnimFpsKey, 0, 0, 30);
    private static readonly ModSettingsCallbackValueBinding<int> CharArtAnimActionBinding = II(GuModSettings.CharArtAnimActionKey, 0, 0, 5);
    // ★R1052：Z 轴缩放与更新率上限（与蛊界配置台、本体设置界面「皮肤调节」页三端同源）
    private static readonly ModSettingsCallbackValueBinding<int> CharArtStaticZBinding = II(GuModSettings.CharArtStaticZKey, 100, 30, 300);
    private static readonly ModSettingsCallbackValueBinding<int> CharArtRefreshBinding = II(GuModSettings.CharArtRefreshKey, 0, 0, 90);
    private static readonly ModSettingsCallbackValueBinding<bool> CharArtEnergyIconBinding = BB(GuModSettings.CharArtEnergyIconKey, false);

    private static readonly ModSettingsCallbackValueBinding<bool> PowerRelicsBinding = BB(GuModSettings.PowerRelicsKey, false);

    private static readonly ModSettingsCallbackValueBinding<bool> AllowDuplicateRelicsBinding = BB(GuModSettings.AllowDuplicateRelicsKey, false);

    /// <summary>注册设置页。可重复调用，内部幂等；任何异常只记日志不外抛。</summary>
    internal static void Register()
    {
        if (_registered) return;
        try
        {
            RitsuLibFramework.RegisterModSettings(ModId, (Action<ModSettingsPageBuilder>)BuildPage, (string?)null);
            _registered = true;
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("③b-1 RitsuLib注册");
            // ★R746：原先这里写死「10 分区 38 项」，实际控件早已 51 个——日志里的假数字会被当成核对依据，
        //   所以不再报总数，只报分区名。要看项数直接数源码里的 AddToggle/AddChoice/AddSlider。
        GD.Print(LogTag + "注册完成（分区：怪物/奖励遭遇/尊者/视觉/场景背景/语音/范围掉落/遗物栏/无尽/助战/炼蛊/装备经济/性能/AI队友）");
            // ★R673：顺手预热休息处轮换池，让「轮换池 N 格」这行在启动时就落日志，不必真走到火堆才能核对
            try { GuRestBackdrop.Warmup(); } catch (Exception e2) { GD.PrintErr(LogTag + "轮换池预热失败: " + e2.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("③b-2 休息处轮换池");
            // ★R758：角色美术 8 槽位自检（静态立绘/顶部头像/选人立绘/选人背景/地图标记/能量图标/选人过场/模组预览）
            try { GuCharArt.Audit(); } catch (Exception e3) { GD.PrintErr(LogTag + "角色美术自检失败: " + e3.Message); }
            GuZhenRenWujiGuzhenrenChar.GuStartupClock.Mark("③b-3 角色美术自检");
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "注册失败（不影响游戏，可手改 user://gu_settings.json）: " + e.Message);
        }
    }

    private static void BuildPage(ModSettingsPageBuilder page)
    {
        page.WithTitle(Txt(TitleText))
            .WithModDisplayName(ModSettingsText.Literal("蛊界转盘"))
            // 3 = 主菜单(1) | 局内暂停(2)，与 GuZhenRen / VanillaMonsterBuffs 一致
            .WithVisibleOnHostSurfaces((ModSettingsHostSurface)3)
            .AddSection("monster_buffs", (Action<ModSettingsSectionBuilder>)BuildMonsterSection)
            .AddSection("reward_pool", (Action<ModSettingsSectionBuilder>)BuildRewardPoolSection)
            .AddSection("zunzhe", (Action<ModSettingsSectionBuilder>)BuildZunzheSection)
            .AddSection("visual", (Action<ModSettingsSectionBuilder>)BuildVisualSection)
            .AddSection("backdrop", (Action<ModSettingsSectionBuilder>)BuildBackdropSection)
            .AddSection("skins", (Action<ModSettingsSectionBuilder>)BuildSkinSection)
            // ★R1116：皮肤包 = SkinSwitcher 面板全功能镜像（六个子分区，见 GuSkinSwitcherSections.cs）
            .AddSection("skin_detail", (Action<ModSettingsSectionBuilder>)BuildSkinDetailSection)
            .AddSection("skin_cards", (Action<ModSettingsSectionBuilder>)BuildSkinCardsSection)
            .AddSection("skin_entities", (Action<ModSettingsSectionBuilder>)BuildSkinEntitiesSection)
            .AddSection("skin_presets", (Action<ModSettingsSectionBuilder>)BuildSkinPresetsSection)
            .AddSection("skin_order", (Action<ModSettingsSectionBuilder>)BuildSkinOrderSection)
            .AddSection("skin_tuning", (Action<ModSettingsSectionBuilder>)BuildSkinTuningSection)
            // ★R1068：皮肤答疑 + 一键修（与「蛊界配置台 · 皮肤工具」同一批函数 GuSkinDoctor）
            .AddSection("skin_faq", (Action<ModSettingsSectionBuilder>)BuildSkinFaqSection)
            .AddSection("voice", (Action<ModSettingsSectionBuilder>)BuildVoiceSection)
            .AddSection("scope", (Action<ModSettingsSectionBuilder>)BuildScopeSection)
            .AddSection("relic_ui", (Action<ModSettingsSectionBuilder>)BuildRelicUiSection)
            .AddSection("relic_overlay", (Action<ModSettingsSectionBuilder>)BuildRelicOverlaySection)
            .AddSection("endless", (Action<ModSettingsSectionBuilder>)BuildEndlessSection)
            .AddSection("guren_assist", (Action<ModSettingsSectionBuilder>)BuildGurenAssistSection)
            .AddSection("gu_lian", (Action<ModSettingsSectionBuilder>)BuildGuLianSection)
            .AddSection("hok_equip", (Action<ModSettingsSectionBuilder>)BuildHokSection)
            .AddSection("mayhem", (Action<ModSettingsSectionBuilder>)BuildMayhemSection)
            .AddSection("power_relics", (Action<ModSettingsSectionBuilder>)BuildPowerRelicsSection)
            // ★R842：性能优化（复刻「更流畅的杀戮尖塔2」）
            .AddSection("perf", (Action<ModSettingsSectionBuilder>)BuildPerfSection)
            // ★R1071：道包（流派卡包）勾选入口
            .AddSection("card_packs", (Action<ModSettingsSectionBuilder>)BuildCardPackSection)
            // ★R1109：本命蛊受众（所有角色 / 尊者 / 模组 / 本体四开关）
            .AddSection("ben_ming_gu", (Action<ModSettingsSectionBuilder>)BuildBenMingGuSection)
            // ★R1012：AI 队友（第三方模组 AiTeammate / SpireMate 的行为闸门，默认关）
            .AddSection("ai_teammates", (Action<ModSettingsSectionBuilder>)BuildAiTeammatesSection)
            // ★R1086：进阶（Ascension 1~30）——上限开关 + 我方四项附加层（与配置台同键同默认）
            .AddSection("ascension", (Action<ModSettingsSectionBuilder>)BuildAscensionSection)
            // ★R1086b（2026-12-27）：「更嚎的体验」（工坊 3748889938）复刻第一批，与蛊界配置台同键同默认
            .AddSection("haotone", (Action<ModSettingsSectionBuilder>)BuildHaoToneSection);
    }

    // ── 进阶（Ascension 1~30）（★R1086）：与「蛊界配置台 · 进阶」同键同默认（双端同源）──
    //  用户口径（2026-12-27）：「进阶名称不要和赛尔号模组名称文本一样，重新起名；
    //    那个模组的进阶功能复刻进我们模组，再 MOD 配置界面还有蛊界控制台实现相关功能」。
    //  这一页放：① 30 级上限总开关；② 四项「赛尔号原表没有」的我方附加层（总闸 + 逐项）。
    //  档位本体（A11~A30 的机制与文案）在 GuDifficulty.cs / GuAscSeerPortPatch.cs / ascension.json，
    //  不进设置页 —— 它是按等级自动生效的阶梯，不是可勾选项。
    private static void BuildAscensionSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("进阶（Ascension 1~30）", "Ascension 1-30")))
            .WithDescription(Txt(() => Pick(
                "本模组把进阶上限从本体 10 阶扩到 30 阶。第 11~30 阶按固定顺序逐级叠加机制，档位名称与文案均由本模组撰写。\n" +
                "阶梯（自 11 阶起）：异种启窍／灵药枯竭／旧怨催生／蛊材腾贵／宿怨汹汹／赏赐粗劣／箱箧多虚／璞玉难成／双雄镇界／元石枯脉／遗宝加征／珍器蒙尘／残息难续／先贤薄泽／开局缠咒／天恩渐薄／道痕蚀退／蛊气暴沸／三界同劫／终局抢机。\n" +
                "★ 下面四项是额外加的机制，做成可选附加层：默认全开（老存档体验不变），关掉对老存档只减不加。",
                "Ascension cap raised from 10 to 30. Tiers 11-30 stack their mechanics in a fixed order; every name and description is written by this mod.\n" +
                "The four toggles below are extra layers of our own: on by default, turning them off only removes effects.")))
            .AddToggle(GuModSettings.AscCap30Key,
                Txt(() => Pick("进阶上限放到 30 阶", "Raise ascension cap to 30")),
                (IModSettingsValueBinding<bool>)(object)AscCap30Binding,
                Txt(() => Pick("默认开。关＝退回本体原生 10 阶上限（已超过 10 的存档会被本体钳回 10）。",
                               "On by default. Off = vanilla 10-level cap.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.AscExtraMasterKey,
                Txt(() => Pick("附加层总闸", "Extra layers master")),
                (IModSettingsValueBinding<bool>)(object)AscExtraMasterBinding,
                Txt(() => Pick("默认开。关＝下列四项全不生效（只剩 11~30 阶的基础阶梯机制）。",
                               "On by default. Off = all four extra layers below are disabled.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.AscExtraShelfKey,
                Txt(() => Pick("附加层 · 货架凋零（22 阶起）", "Extra: withering shop shelves (22+)")),
                (IModSettingsValueBinding<bool>)(object)AscExtraShelfBinding,
                Txt(() => Pick("默认开。开＝商店遗物格每格 35% 概率无货，保底留 1 格。",
                               "On by default: each shop relic slot has a 35% chance to be empty, at least one stays stocked.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.AscExtraCurseKey,
                Txt(() => Pick("附加层 · 永生诅咒（23 阶起）", "Extra: eternal curse (23+)")),
                (IModSettingsValueBinding<bool>)(object)AscExtraCurseBinding,
                Txt(() => Pick("默认开。开＝前 5 层内商店与营地的删卡服务被关闭。",
                               "On by default: card-removal services are locked for the first 5 floors.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.AscExtraPotionSealKey,
                Txt(() => Pick("附加层 · 药瓶封量（24 阶起）", "Extra: sealed potion slots (24+)")),
                (IModSettingsValueBinding<bool>)(object)AscExtraPotionSealBinding,
                Txt(() => Pick("默认开。开＝药剂携带上限锁死，任何「提升上限」的遗物/商店项都不再奏效。",
                               "On by default: potion slot count can no longer be increased.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.AscExtraStatCrushKey,
                Txt(() => Pick("附加层 · 数值压制（28 阶起）", "Extra: stat crush (28+)")),
                (IModSettingsValueBinding<bool>)(object)AscExtraStatCrushBinding,
                Txt(() => Pick("默认开。开＝敌方生命/攻击按幕倍率放大（尊者豁免不变）。",
                               "On by default: enemy HP/attack scaled per act (Sovereigns exempt).")),
                (Func<bool>?)null);
    }

    // ═══════════ 更嚎的体验（复刻，工坊 3748889938）第一批 ═══════════
    //  用户口径（2026-12-27）：「这个模组的相关功能复刻到我们模组中，再 MOD 配置界面
    //   还有蛊界控制台实现相关的功能」。
    //  源模组卖点 = 每个调整都能单独开关；故本节全独立、默认关（开启才改变现状）。
    //  与蛊界配置台 AllRows 的 hao_* 六行同键同默认（双端同源纪律）。
    private static void BuildHaoToneSection(ModSettingsSectionBuilder section)
    {
        var sec = section.WithTitle(Txt(() => Pick("难度加码（可开关）", "Difficulty Scaling")))
            .WithDescription(Txt(() => Pick(
                "可开关的加难度项，全部默认关。整套怪/精英/Boss 加强包与诅咒系列（迷途/未知/致盲/黑暗/东尼等）属后续批次，本页先放已落地的一批。\n" +
                "所有项默认关：不开＝和你现在玩的完全一样。\n" +
                "★ 每幕血量倍率铺满第 1~15 幕（本体 + 无尽/长局都能逐幕调），只放大**敌方**生命（玩家/宠物/召唤物不受影响）；与进阶 28 阶「蛊气暴沸」的幕倍率是两套独立开关，可叠加。",
                "Optional difficulty toggles, all off by default. The full monster/elite/boss pack and the curse series (Lost/Unknown/Blind/Dark/Tony etc.) come in later batches; this page has the ones already wired.\n" +
                "★ The per-act HP multiplier covers acts 1-15 and only scales enemy HP; it stacks with our own ascension-28 act scaling.")))
            .AddToggle(GuModSettings.HaoActHpOnKey,
                Txt(() => Pick("每幕血量倍率（总开关）", "Per-act HP multiplier (master)")),
                (IModSettingsValueBinding<bool>)(object)HaoActHpOnBinding,
                Txt(() => Pick("默认关。开＝下面十五幕的百分比生效；关＝全部忽略。",
                               "Off by default. On = the fifteen act percentages below apply.")),
                (Func<bool>?)null);

        for (int act = 1; act <= 15; act++)
        {
            int a = act;   // 闭包捕获
            sec.AddIntSlider(GuModSettings.HaoActHpKeys[a - 1],
                Txt(() => Pick($"第 {a} 幕 敌方生命（%）", $"Act {a} enemy HP (%)")),
                (IModSettingsValueBinding<int>)(object)HaoActHpBindings[a - 1], 10, 500, 10,
                (Func<int, string>)(v => v + "%"),
                Txt(() => Pick("100＝原样。该幕开战生成敌人时生效，已进战斗的不变。",
                               "100 = unchanged. Applied when the combat starts.")));
        }

        sec.AddToggle(GuModSettings.HaoShopRemovalKey,
            Txt(() => Pick("商店删牌门槛（牌组 >25 张）", "Shop removal requires >25 cards")),
            (IModSettingsValueBinding<bool>)(object)HaoShopRemovalBinding,
            Txt(() => Pick("默认关。开＝只有牌组超过 25 张时商店才提供删牌；关＝按本体规则，随时可删。",
                           "Off by default. On = shop card removal only available when the deck has more than 25 cards.")),
            (Func<bool>?)null);
    }

    // ── 道包（流派卡包）（★R1071）：与「蛊界配置台 · 道包勾选」同键同默认（双端同源）──
    //  用户口径：「把模组 50 多个道/流派拆成卡包，玩家自由勾选哪些加入本局，没加入的不出现」。
    //  这一页只放：总闸 + 打开勾选面板的按钮 + 当前状态；52 个包逐个勾选在面板里（一页塞 52 个
    //  toggle 会把设置页撑成一屏滚不到底）。
    private static void BuildCardPackSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("道包（流派卡包）", "School card packs")))
            .WithDescription(Txt(() => Pick(
                "把本模组的道/流派拆成独立卡包，并把杀戮尖塔2 本体角色卡池也做成卡包：你勾哪些，本局的战斗奖励与商店就只出哪些包里的牌；没勾的一张都不会出现。\n" +
                "流派包 = 道痕账本那些道 + 魅道/情道/飞行道 + 「未归类」，卡→道 的判定与卡面「道属」行、道痕谱同一套（GuDaoHen.SchoolOf）。\n" +
                "本体角色包 = 原版每个角色的整池（关掉某角色包＝该角色牌一律不出现），与流派包是「与」的关系：任一所关即不出现。\n" +
                "★ 关掉总闸＝所有包一律放行，等于没这个功能。\n" +
                "★ 勾选面板入口：本页下方按钮，或游戏内「道痕谱」（F9 旁「道痕」）→ 道包勾选。",
                "Splits the mod's schools into independent packs, and turns the base game's character pools into packs too: combat rewards and shops only offer cards from the packs you enable.\n" +
                "Card-to-school uses the same rule as the card's Dao line. Character packs and school packs are ANDed.\n" +
                "★ Turning the master gate off lets all packs through. The picker also lives in the Dao-hen panel.")))
            .AddToggle(GuModSettings.CardPackGuardKey,
                Txt(() => Pick("道包过滤生效", "Apply pack filter")),
                (IModSettingsValueBinding<bool>)(object)CardPackGuardBinding,
                Txt(() => Pick("默认开。开＝按「道包勾选」里的选择过滤奖励与商店；关＝所有包全部放行（等价于没这个功能，适合不想管流派的玩家）。",
                               "On by default. Off = all packs allowed, i.e. the feature is off.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.RolePackGuardKey,
                Txt(() => Pick("角色包过滤生效", "Apply character-pack filter")),
                (IModSettingsValueBinding<bool>)(object)RolePackGuardBinding,
                Txt(() => Pick("默认开。开＝本体角色卡受角色包开关约束；关＝角色维度整体放行（角色包形同没有，流派包照常生效）。",
                               "On by default. Off = character packs are ignored, school packs still apply.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.RolePackSoloKey,
                Txt(() => Pick("角色卡只看角色包（不与流派联动）", "Character cards ignore school packs")),
                (IModSettingsValueBinding<bool>)(object)RolePackSoloBinding,
                Txt(() => Pick("默认关。关＝本体角色卡要「角色包开着」且「流派包开着」两个条件同时满足；开＝只看角色包，不参与流派/道属划分。仅上一项开着时有效。",
                               "Off by default: character cards need both their character pack and their school pack on. On: only the character pack matters.")),
                (Func<bool>?)null)
            .AddParagraph("card_packs_state", Txt(() => Pick(
                "当前：" + SafePackSummary(),
                "Now: " + SafePackSummary())))
            .AddButton("card_packs_open",
                Txt(() => Pick("道包勾选面板", "Pack picker")),
                Txt(() => Pick("打开勾选（流派包 + 角色包逐项开关）", "Open picker")),
                (Action)(() =>
                {
                    try
                    {
                        Node root = (Engine.GetMainLoop() as SceneTree)?.Root;
                        if (root != null) GuCardPackPanel.Toggle(root);
                    }
                    catch (Exception e) { GD.PrintErr(LogTag + "打开道包面板失败: " + e.Message); }
                }));
    }

    /// <summary>面板/设置页用的一句话状态，任何异常都不让它把设置页构建拖挂。</summary>
    private static string SafePackSummary()
    {
        try { return GuCardPack.Summary(); } catch { return "（读取失败）"; }
    }

    // ── 本命蛊受众（★R1109，2026-12-27 用户令）────────────────────────────
    //  用户口径：「本命蛊可以给所有角色包括原版或者其他模组角色，他们的话就是从自己的牌库和
    //   勾选的流派卡包挑选一张，和我们尊者挑选本命蛊的钩子机制一样。再在 mod 设置配置里加入
    //   是否所有角色加入本命蛊、非尊者角色本命蛊、尊者角色本命蛊、模组角色本命蛊、
    //   杀戮尖塔原版角色本命蛊开关。还有蛊界控制台也加入这个开关配置。」
    //  与「蛊界配置台 · 本命蛊」同键同默认（双端同源）。
    private static void BuildBenMingGuSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("本命蛊（开局自选一张）", "Ben-ming gu (pick one at run start)")))
            .WithDescription(Txt(() => Pick(
                "开局首层进第一个房间后弹一张选择屏，从候选里挑一张直接塞进牌组当「本命蛊」，全局只此一次。\n" +
                "① 11 位尊者角色：候选＝该尊者「正 + 奇」两个道的全部卡（原有行为）。\n" +
                "② 非尊者角色（杀戮尖塔本体六角色 / 其他模组角色 / 我们自己的非尊者角色）：候选＝**它自己的牌库 + 你在道包面板里勾开的流派卡包**，机制与尊者那套钩子完全一样。\n" +
                "★ 下面四个开关只决定「谁会被弹」，不改候选内容；全默认开＝所有角色都有本命蛊。",
                "After entering the first room of floor 1 you pick one card that is added to your deck as the run's Ben-ming gu.\n" +
                "For the 11 Venerable characters the candidates are their two schools' cards; for every other character the candidates are its own card pool plus the school packs you enabled.\n" +
                "The four toggles only decide WHO gets offered the pick. All on by default.")))
            .AddToggle(GuModSettings.BenMingGuAnyKey,
                Txt(() => Pick("非尊者角色也发本命蛊（总闸）", "Offer Ben-ming gu to non-Venerables")),
                (IModSettingsValueBinding<bool>)(object)BenMingGuAnyBinding,
                Txt(() => Pick("默认开。关＝退回老行为：只给 11 位尊者角色弹（下面两项模组/本体角色随之全部失效）。",
                               "On by default. Off = only the 11 Venerable characters get the pick.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.BenMingGuZunzheKey,
                Txt(() => Pick("尊者角色发本命蛊（11 位）", "Venerable characters")),
                (IModSettingsValueBinding<bool>)(object)BenMingGuZunzheBinding,
                Txt(() => Pick("默认开。关＝11 位尊者角色开局不弹本命蛊。",
                               "On by default. Off = Venerables get no pick.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.BenMingGuModKey,
                Txt(() => Pick("模组角色发本命蛊（含我们自己的非尊者角色）", "Mod characters")),
                (IModSettingsValueBinding<bool>)(object)BenMingGuModBinding,
                Txt(() => Pick("默认开。管所有「不是 11 位尊者、也不是本体六角色」的角色，包括我们自己的修罗铠甲/帝皇铠甲这类。总闸关掉时本项无效。",
                               "On by default. Covers every character that is neither a Venerable nor a base-game character. Void when the master toggle is off.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.BenMingGuVanillaKey,
                Txt(() => Pick("杀戮尖塔本体角色发本命蛊（六角色）", "Base-game characters")),
                (IModSettingsValueBinding<bool>)(object)BenMingGuVanillaBinding,
                Txt(() => Pick("默认开。管铁甲战士/静默猎手/故障/王庭/死灵缚者/愚者这六个本体角色。总闸关掉时本项无效。",
                               "On by default. Covers Ironclad / Silent / Defect / Regent / Necrobinder / Fool. Void when the master toggle is off.")),
                (Func<bool>?)null);
    }

    // ── AI 队友（★R1012）：第三方模组 AiTeammate / SpireMate 的行为闸门，默认都关 ──
    //  与「蛊界配置台 · AI 队友」同键同默认（双端同源）。关＝模组装着但不作为：
    //   AiTeammate 被钉在它自己的「零介入只观察」态，SpireMate 的主循环直接不跑。
    private static void BuildAiTeammatesSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("AI 队友", "AI teammates")))
            .WithDescription(Txt(() => Pick(
                "这两个是社区第三方 AI 队友模组，装在本机 mods 里。默认都关着：关＝它们照常加载，但不替任何人出牌、不自动选牌、不自动走图。\n★ 想用哪一个，就在开局前把它打开（两侧开关同键同值：这里和「蛊界配置台 · AI 队友」改任意一边都算数）。\n★ 尖塔搭子是按「房主在联机大厅添加搭子」进队的：开关关着时就算加了搭子，它也只会原地不动 —— 所以别在已经带搭子的对局中途关它。",
                "Community AI-teammate mods installed under mods/. Both are OFF by default: they still load, but never play cards, pick rewards or route for anyone.\nTurn one on before starting a run; both config surfaces share the same keys.\nSpireMate seats join only when the host adds a bot in the lobby — turning it off mid-run leaves those seats idle.")))
            .AddToggle(GuModSettings.AiTeammateEnabledKey, Txt(() => Pick("智能人机队友（AiTeammate）", "AiTeammate bots")),
                (IModSettingsValueBinding<bool>)(object)AiTeammateBinding,
                Txt(() => Pick("默认关。开＝允许 AiTeammate 自动接管 AI 座位：自动打牌、自动选牌/选事件/走图、自动商店与火堆。\n关＝把它的「只观察不干涉」态强制打开，行为等价于这个模组没装。\n★ 它自己还有一整套细项（coordinationEnabled / autoShopEnabled 等）在 mods/AiTeammate/aiteammate_settings.json 里，本开关是总闸。",
                               "Off by default. On = AiTeammate may drive its AI seats (combat, card picks, events, routing, shop, rest sites).\nOff = forces its built-in observer-only mode, i.e. as if the mod were not installed.\nIts own fine-grained flags live in mods/AiTeammate/aiteammate_settings.json; this is the master gate.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.SpireMateEnabledKey, Txt(() => Pick("尖塔搭子（SpireMate）", "SpireMate co-op bots")),
                (IModSettingsValueBinding<bool>)(object)SpireMateBinding,
                Txt(() => Pick("默认关。开＝允许尖塔搭子在联机里替「搭子」座位出牌、投票、买货、抢遗物，并按 F8 看它的冒险日志。\n关＝掐掉它的主循环，搭子座位不做任何决策。\n★ 搭子要先由房主在大厅「添加搭子」才会进队；开关请在本局开始前定好。",
                               "Off by default. On = SpireMate bots may act for their seats (cards, votes, shop, relics) and F8 shows their journal.\nOff = its main loop never runs, so bot seats decide nothing.\nBots only join when the host adds them in the lobby — decide this before the run starts.")),
                (Func<bool>?)null);
    }

    // ── 性能优化（★R842）：与「蛊界配置台 · 性能」同键同默认 ──
    private static void BuildPerfSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(PerfSectionTitle))
            .WithDescription(Txt(PerfSectionDesc))
            .AddToggle(GuModSettings.PerfMasterKey, Txt(() => Pick("性能优化总开关", "Performance master switch")),
                (IModSettingsValueBinding<bool>)(object)PerfMasterBinding,
                Txt(() => Pick("关＝下面三项全部不生效，退回本体行为（等价于在 user:// 放一个 gu_perf_off.txt）。\n★ 实测有异常时先关这个，再重启游戏。",
                               "Off = all performance tweaks disabled (same as placing gu_perf_off.txt in user://).")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.PerfExclusiveKey, Txt(() => Pick("独占全屏", "Exclusive fullscreen")),
                (IModSettingsValueBinding<bool>)(object)PerfExclusiveBinding,
                Txt(() => Pick("开（默认）＝窗口独占全屏，减少合成器开销；失败会自动回滚。\n★ 多显示器切换、录屏/串流、输入法悬浮窗异常时建议关掉。",
                               "On (default) = exclusive fullscreen for lower compositor overhead; auto-rolls back on failure. Turn off for multi-monitor capture/streaming.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.PerfJitWarmKey, Txt(() => Pick("后台 JIT 预热", "Background JIT warmup")),
                (IModSettingsValueBinding<bool>)(object)PerfJitWarmBinding,
                Txt(() => Pick("开（默认）＝启动后用低优先级后台线程把常用方法提前编译一遍（45 秒 / 60000 方法封顶，只编译不执行），减少进战斗时的首次卡顿。\n★ 低配机启动期 CPU 会略高一点。日志搜「[预热]」。",
                               "On (default) = background low-priority JIT precompilation (45s / 60000 methods cap) to cut first-combat hitches. Log tag [预热].")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.PerfJitWarmBaseKey, Txt(() => Pick("预热包含本体代码", "Warm up base-game code too")),
                (IModSettingsValueBinding<bool>)(object)PerfJitWarmBaseBinding,
                Txt(() => Pick("开（默认）＝除了本模组，还把本体 sts2 里战斗相关的类型一起预编译（上限 60000 方法，45 秒封顶）。\n★ 低配机若觉得启动期后台 CPU 偏高，可只关这一项，保留本模组的预热。",
                               "On (default) = also precompile combat-related base-game (sts2) types, capped at 60000 methods / 45s. Turn off to warm only this mod's own code.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.PerfFrugalKey, Txt(() => Pick("极简渲染（关装饰动画）", "Frugal rendering")),
                (IModSettingsValueBinding<bool>)(object)PerfFrugalBinding,
                Txt(() => Pick("开＝战斗里三套法阵与周天星斗 HUD 不再逐帧自转/重绘，只画一次静态帧；位置仍跟随角色、数值仍更新。\n★ 低配机/核显被自己的装饰画拖慢时打开它。日志搜「[自耗]」可看各点位耗时。",
                               "On = the three combat boards and the star HUD stop redrawing every frame (static frame); positions and values still update. Use it when decorative drawing drags the frame rate.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.PerfSpineIdleKey, Txt(() => Pick("Spine 多动画待机兜底", "Spine multi-animation idle fallback")),
                (IModSettingsValueBinding<bool>)(object)PerfSpineIdleBinding,
                Txt(() => Pick("开（默认）＝骨骼动画数 > 1 时优先播 idle，避免换皮立绘定格在攻击/死亡帧。\n★ 关掉＝交回本体按第一个动画播放。日志搜「[Spine待机]」。",
                               "On (default) = pick the idle animation when a Spine skeleton has more than one, so reskinned portraits never freeze on attack/death frames.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.PerfUnlockKey, Txt(() => Pick("解除帧率锁（诊断用）", "Unlock frame rate (diagnostic)")),
                (IModSettingsValueBinding<bool>)(object)PerfUnlockBinding,
                Txt(() => Pick("开＝关掉窗口 vsync 并把帧率上限归 0，让游戏按真实 GPU 能力出帧（会有画面撕裂）。\n★ 用途是分辨「渲染真的要 30ms」还是「只差一点就能 60fps」：打开后 FPS 明显上去 = 后者，那就该改呈现方式；几乎不动 = 前者，该砍资源/画质。看完记得关回去。",
                               "On = disable vsync and lift the FPS cap (tearing expected). Use it to tell whether rendering really needs ~30ms or the game is only just over one vsync interval.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.PerfAutoProbeKey, Txt(() => Pick("自动帧率探针", "Automatic frame-rate probe")),
                (IModSettingsValueBinding<bool>)(object)PerfAutoProbeBinding,
                Txt(() => Pick("开（默认）＝每次启动约 60 秒后自动做一次对照：解锁 vsync 采 3 秒帧时再立刻还原，把「解锁前/后平均帧时与真实上限 fps」打进日志。\n★ 只有约 3 秒画面撕裂，属预期；只跑一次。日志搜「自动探针」。不想看到撕裂就关掉（关掉＝完全不碰显示设置）。",
                               "On (default) = once per launch (~60s in), briefly unlocks vsync for 3s, then restores it, logging before/after frame time and the real ceiling FPS. About 3s of tearing is expected; it runs once. Log tag [性能] 自动探针.")),
                (Func<bool>?)null);
    }

    private static string PerfSectionTitle() => Pick("性能优化", "Performance");
    private static string PerfSectionDesc() => Pick(
        "独占全屏 / 后台 JIT 预热 / Spine 多动画待机兜底。全部默认开，出问题先关总开关再重启。",
        "Exclusive fullscreen, background JIT warmup, Spine multi-animation idle fallback. All default on.");

    // ── 第一章：怪物增益 ──
    private static void BuildMonsterSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(MonsterSectionTitle))
            .WithDescription(Txt(MonsterSectionDesc))
            .AddToggle("monster_buff_master", Txt(MonsterBuffLabel),
                (IModSettingsValueBinding<bool>)(object)MonsterBuffBinding, Txt(MonsterBuffDesc), (Func<bool>?)null)
            // 第270轮：从「蛊界配置台」面板搬来
            .AddToggle(GuModSettings.MonsterAbilityKey, Txt(() => Pick("怪物特殊能力", "Monster special abilities")),
                (IModSettingsValueBinding<bool>)(object)MonsterAbilityBinding,
                Txt(() => Pick("默认关。开启后怪物按下面的倍率随机获得特殊能力。",
                               "Off by default. When on, monsters roll special abilities by the multiplier below.")),
                (Func<bool>?)null)
            .AddSlider(GuModSettings.MonsterAbilityMultKey, Txt(() => Pick("怪物能力概率倍率", "Ability probability multiplier")),
                (IModSettingsValueBinding<double>)(object)MonsterAbilityMultBinding, 0.0, 3.0, 0.5,
                (Func<double, string>)(v => v.ToString("0.0#", CultureInfo.InvariantCulture) + "×"),
                Txt(() => Pick("0.5＝原样、1＝翻倍、3＝三倍。",
                               "0.5 = as-is, 1 = double, 3 = triple.")))
            .AddToggle("tiandao_sz", Txt(() => Pick("天道 · 仙道杀招改造", "Heaven Dao kill-move rework")),
                (IModSettingsValueBinding<bool>)(object)TiandaoSzBinding,
                Txt(() => Pick("关闭时撤掉敌人身上的天道 BUFF；与「蛊界配置台」遗物面板同一开关。",
                               "When off, Heavenly-Dao buffs are stripped from enemies.")),
                (Func<bool>?)null);
    }

    // ── 第二章之前：奖励与遭遇（第275轮，赛尔号四项业务机制的**功能**复刻）──
    //   ⚠ 与第270轮那批「形态复刻」不同：这 6 项背后都有真正生效的 Harmony 补丁
    //     （GuRewardPoolPatch / GuEncounterRatioPatch / GuAnimKeepPatch），不是空开关。
    private static void BuildRewardPoolSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("奖励与遭遇", "Rewards & Encounters")))
            .WithDescription(Txt(() => Pick(
                "四项业务机制：卡池概率、怪物占比、事件比例、动画保留。\n" +
                "★ 百分比拉到 0 就等于关掉该项，不必另找开关。\n" +
                "★ 怪物占比只裁剪普通/精英遭遇；BOSS 遭遇一律原样保留，防止 BOSS 池被裁空导致开局崩。\n" +
                "★ 「一张无色牌」：战斗奖励按张数补齐后，把最后一张换成无色池的牌。",
                "Four mechanics: card chance, monster ratio, event ratio, animation keep.\n" +
                "★ 0% = off.\n" +
                "★ Only normal/elite encounters are trimmed; boss pools are never touched.")))
            .AddSlider("gu_card_chance", Txt(() => Pick("我方卡牌出现概率", "Our card pool chance")),
                (IModSettingsValueBinding<double>)(object)GuCardChanceBinding, 0.0, 100.0, 5.0,
                (Func<double, string>)(v => v.ToString("0", CultureInfo.InvariantCulture) + "%"),
                Txt(() => Pick("战斗奖励的每一张按此概率换成蛊界卡池的牌（默认 45%）。",
                               "Each reward card is swapped for a Gu-pool card at this chance (default 45%).")))
            .AddSlider("gu_monster_ratio", Txt(() => Pick("蛊界怪物占比", "Gu monster ratio")),
                (IModSettingsValueBinding<double>)(object)GuMonsterRatioBinding, 0.0, 70.0, 5.0,
                (Func<double, string>)(v => v.ToString("0", CultureInfo.InvariantCulture) + "%"),
                Txt(() => Pick("蛊界遭遇在原版遭遇池里的目标占比，公式 n=round(原版数×r/(1-r))（默认 50%，上限 70%）。",
                               "Target share of Gu encounters in the vanilla pool: n=round(vanilla*r/(1-r)). Default 50%, cap 70%.")))
            .AddSlider("gu_event_ratio", Txt(() => Pick("蛊界事件占比", "Gu event ratio")),
                (IModSettingsValueBinding<double>)(object)GuEventRatioBinding, 0.0, 70.0, 5.0,
                (Func<double, string>)(v => v.ToString("0", CultureInfo.InvariantCulture) + "%"),
                Txt(() => Pick("蛊界事件在原版事件池里的目标占比（默认 0＝关；事件条数直接影响节奏，想开再拉）。",
                               "Target share of Gu events in the vanilla event pool. Default 0 = off.")))
            .AddToggle("gu_reward_four", Txt(() => Pick("战斗奖励固定张数", "Fixed reward card count")),
                (IModSettingsValueBinding<bool>)(object)GuRewardFourBinding,
                Txt(() => Pick("开（默认）＝每场战斗结束的卡牌奖励按下面张数补齐，并把最后一张换成无色牌。",
                               "On (default) = pad combat card rewards to the count below and make the last card colorless.")),
                (Func<bool>?)null)
            .AddIntSlider("gu_reward_count", Txt(() => Pick("奖励张数", "Reward card count")),
                (IModSettingsValueBinding<int>)(object)GuRewardCountBinding, 1, 6, 1,
                (Func<int, string>)(v => v + " 张"),
                Txt(() => Pick("每场战斗的卡牌奖励固定补到该张数（可配 1~6）。",
                               "Combat card rewards are padded to this count (1~6 configurable).")))
            .AddToggle(GuModSettings.GuRewardTurnRuleKey, Txt(() => Pick("奖励按修为转数浮动", "Rewards scale with cultivation")),
                (IModSettingsValueBinding<bool>)(object)RewardTurnRuleBinding,
                Txt(() => Pick("开（默认）＝奖励张数按修为转数浮动（转数+3、±3 转窗口、第 4 张杀招、稀有度概率加保底）；关＝退回上面那个固定张数。",
                               "On (default) = reward count floats with cultivation level; off = use the fixed count above.")),
                (Func<bool>?)null)
            .AddToggle("gu_monster_anim", Txt(() => Pick("怪物帧动画保留", "Keep monster frame animation")),
                (IModSettingsValueBinding<bool>)(object)GuMonsterAnimBinding,
                Txt(() => Pick("关＝蛊界怪物不播受击/攻击帧，钉在 Idle 第 0 帧。\n★ 我们的怪目前是静态立绘，此开关对已接入帧动画的怪才可见效果。",
                               "Off = freeze Gu monsters at Idle frame 0 instead of playing hit/attack frames.")),
                (Func<bool>?)null)
            // ★R669 荒兽池：荒兽 / 荒植 / 奇植异兽 511 只并进普通·精英遭遇池
            .AddToggle("gu_beast_pool", Txt(() => Pick("荒兽池（511 只）", "Beast pool (511)")),
                (IModSettingsValueBinding<bool>)(object)BeastPoolBinding,
                Txt(() => Pick("开（默认）＝把荒兽 / 荒植 / 奇植异兽共 511 只并进普通与精英遭遇池；关＝只剩本体遭遇。\n★ 修为按兽阶给：野兽0/百兽王2/千兽王3/万兽王4/兽皇5/荒兽6/上古7/太古8/太古传奇9。\n★ 招式与常驻机制从仙道杀招池、尊者意志池、Power 池按修为抽取。",
                               "On (default) = merge 511 beasts/plants into normal & elite encounter pools; off = vanilla only.\n★ Rank follows beast tier; moves and passive powers are drawn from our own pools.")),
                (Func<bool>?)null)
            // ★R763 人物池：475 只人物（含 10 只尊者同名怪的双形态）
            .AddToggle("gu_person_pool", Txt(() => Pick("人物池（475 只）", "People pool (475)")),
                (IModSettingsValueBinding<bool>)(object)PersonPoolBinding,
                Txt(() => Pick("开（默认）＝把 475 只人物（修士/凡人/尊者同名怪的双形态）并进第 2~14 幕蛊界地图的遭遇池；关＝只留荒兽池与原版遭遇。\n★ 原版地图的遭遇池一律不出现我们的怪，与荒兽池同一条幕闸门。",
                               "On (default) = merge 475 people into act 2-14 Gu-world encounter pools; off = beasts + vanilla only.")),
                (Func<bool>?)null)
            // ★R675 常驻增益守护：我们给怪挂的四属性 + 常驻包不许被摘、掉层自动补回
            .AddToggle("monster_buff_guard", Txt(() => Pick("常驻增益守护（推荐开）", "Monster buff guard")),
                (IModSettingsValueBinding<bool>)(object)BuffGuardBinding,
                Txt(() => Pick("开（默认）＝我们给怪挂的「力量/防御/命中/速度 + 常驻机制」被驱散、被降层、被整场清 Power 之后，下一方回合开始自动补回原层数；只补不削。\n★ 不是我们挂的增益（原版遗物/别的模组给的）不受影响。\n★ 受「怪物增益总开关」与进阶 11 规则约束：增益全关时无可守。",
                               "On (default) = the 4 attributes and passive powers we grant are restored after being dispelled/decayed/mass-cleared. Only tops up, never trims. Vanilla-sourced buffs are untouched.")),
                (Func<bool>?)null)
            .AddToggle("monster_buff_guard_log", Txt(() => Pick("守护日志（查完可关）", "Guard log")),
                (IModSettingsValueBinding<bool>)(object)BuffGuardLogBinding,
                Txt(() => Pick("开（默认）＝打印机身上的增益被谁摘了/降了几层（输出到日志，前缀「[守常驻]」）。\n★ 只写日志，不改数值；排查完关掉可让日志清净。",
                               "On (default) = log which effect strips or lowers a guarded power (prefix [守常驻]). Log only, no gameplay change.")),
                (Func<bool>?)null)
            // ★R676 守护范围：原版怪 / 别的模组怪身上的增益也一起守
            .AddToggle("monster_buff_guard_all", Txt(() => Pick("守护范围＝所有怪物（推荐开）", "Guard all monsters")),
                (IModSettingsValueBinding<bool>)(object)BuffGuardAllBinding,
                Txt(() => Pick("开（默认）＝战斗里**每一只怪**身上的每一种正面增益（力量/敏捷/护甲/再生/自定义 Power）都不许被摘、掉层自动补回。\n★ 只补不削；计时型（脆弱/无形那类）与被用掉的护盾照旧会掉。\n★ 关掉则只守我们自己挂的四属性与常驻包。",
                               "On (default) = every positive power on every monster is protected and topped up. Duration powers and consumed shields still tick down. Off = only our own 4 attributes and passives.")),
                (Func<bool>?)null);
    }

    // ── 第二章：尊者 ──
    private static void BuildZunzheSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(ZunzheSectionTitle))
            .WithDescription(Txt(ZunzheSectionDesc))
            .AddToggle("zunzhe_boss", Txt(ZunzheBossLabel),
                (IModSettingsValueBinding<bool>)(object)ZunzheBossBinding, Txt(ZunzheBossDesc), (Func<bool>?)null)
            .AddToggle("zunzhe_all_maps", Txt(ZunzheAllMapsLabel),
                (IModSettingsValueBinding<bool>)(object)ZunzheAllMapsBinding, Txt(ZunzheAllMapsDesc), (Func<bool>?)null);
    }

    // ── 第三章：视觉（第270轮，对应面板「八卦洛书盘 / 太极盘 / 伏鹤盘 / 卡面道属」）──
    private static void BuildVisualSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("战斗界面视觉", "Combat visuals")))
            .WithDescription(Txt(() => Pick(
                "以下都是纯显示项，除「八象齐的抽牌奖励」外都不影响战斗数值。",
                "Display-only items; only the Ba-Xiang reward affects combat.")))
            .AddToggle("qimen_board", Txt(() => Pick("八卦洛书盘显示", "Trigram board visible")),
                (IModSettingsValueBinding<bool>)(object)QimenBoardBinding,
                Txt(() => Pick("纯显示开关，不影响九宫结算。", "Display only; the nine-palace resolution is unaffected.")),
                (Func<bool>?)null)
            .AddChoice("qimen_board_pos", Txt(() => Pick("八卦洛书盘位置", "Trigram board position")),
                (IModSettingsValueBinding<string>)(object)QimenPosBinding,
                new List<ModSettingsChoiceOption<string>>
                {
                    new("top_left", Txt(() => Pick("左上角（默认）", "Top left (default)"))),
                    new("center", Txt(() => Pick("屏幕中央", "Center"))),
                    new("under_player", Txt(() => Pick("角色脚下", "Under player"))),
                },
                Txt(() => Pick("与「蛊界配置台」面板里点一下循环是同一项。", "Same setting as the cycle row in the Gu Config relic panel.")),
                ModSettingsChoicePresentation.Stepper)
            .AddToggle("taiji_board", Txt(() => Pick("两仪太极盘（脚下）", "Taiji board (under feet)")),
                (IModSettingsValueBinding<bool>)(object)TaijiBinding,
                Txt(() => Pick("纯视觉装饰，不带任何数值。", "Pure decoration, no numbers.")),
                (Func<bool>?)null)
            .AddToggle("fuhe_board", Txt(() => Pick("伏鹤八卦卦盘（脚下）", "Fuhe trigram board")),
                (IModSettingsValueBinding<bool>)(object)FuheBoardBinding,
                Txt(() => Pick("关掉后卦盘不再显示。", "When off, the board stops rendering.")),
                (Func<bool>?)null)
            .AddToggle("fuhe_reward", Txt(() => Pick("八象齐的抽牌奖励", "Ba-Xiang draw reward")),
                (IModSettingsValueBinding<bool>)(object)FuheRewardBinding,
                Txt(() => Pick("关掉＝卦盘退化成纯视觉，不再影响战斗数值。", "Off = the board becomes cosmetic.")),
                (Func<bool>?)null)
            .AddToggle("card_dao_label", Txt(() => Pick("卡面显示「道属 · X道」行", "Show dao label on cards")),
                (IModSettingsValueBinding<bool>)(object)CardDaoLabelBinding,
                Txt(() => Pick("默认关（该项历史上与设置页出现过卡死，故保守默认）。", "Off by default for stability.")),
                (Func<bool>?)null)
            .AddParagraph("visual-live", ModSettingsText.Dynamic((Func<string>)(() =>
                "实时：洛书盘 " + (GuModSettings.GetBool(GuModSettings.QimenBoardKey, true) ? "显示" : "隐藏")
                + "（" + QimenPosText(GuModSettings.GetValue(GuModSettings.QimenBoardPosKey)) + "）"
                + " ｜ 太极 " + Sw(GuModSettings.GetBool(GuModSettings.TaijiBoardKey, true))
                + " ｜ 伏鹤 " + Sw(GuModSettings.GetBool(GuModSettings.FuheBoardKey, true))
                + " ｜ 卡面道属行 " + Sw(GuModSettings.GetBool(GuModSettings.CardDaoLabelKey, false))
            ), (IModSettingsBinding[])(object)new IModSettingsBinding[0]));
    }

    // ── 第三章之二（R648）：场景背景切换 ──
    //   用户口径：「包括战斗背景切换还有商店背景切换还有事件背景，宝箱等等背景切换。
    //              我们MOD配置设置里也加入这个皮肤切换器的所有功能。」
    //   图池＝仙窍福地 UI 那 20 张场景图（res://images/xianqiao/），与休息处轮换共用同一份清单。
    //   ★事件房间不做盖层：事件自己的场景整屏铺满会把底图完全挡住，事件图请用 SkinSwitcher
    //     的 kind=overlay 按 res://images/events/<id>.png 逐张替换。
    private static void BuildBackdropSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("场景背景切换", "Scene backgrounds")))
            .WithDescription(Txt(() => Pick(
                "四个房间各铺一张底图，图池就是仙窍福地 UI 那 20 张场景图（res://images/xianqiao/）。\n" +
                "轮换＝每进一次房间换下一张；固定＝始终第一张；关闭＝保留原版背景。\n" +
                "★ 事件房间：我们的图垫在最底层，事件自带的整屏背景会被压到 25% 透明度透出来；\n" +
                "  想完全用 SkinSwitcher 的 overlay 替换，就把「事件背景」设为关闭。",
                "One backdrop per room, drawn from the 20 Xianqiao scene images.\n" +
                "Rotate = next image each visit; Fixed = always the first; Off = keep vanilla.\n" +
                "★ Event rooms: our image sits at the very bottom and the event's own backdrop is dimmed to 25%.\n" +
                "  Set Event background to Off if you'd rather use SkinSwitcher overlays instead.")))
            .AddChoice("bd_battle", Txt(() => Pick("战斗背景", "Combat background")),
                (IModSettingsValueBinding<string>)(object)BdBattleBinding, BackdropOptions(),
                Txt(() => Pick("战斗走既有的五域静图 + 年轮视频（按幕选域、域内全池轮换），所以「轮换」与「固定」在这里等价；选「关闭」＝回到原版幕背景。",
                               "Combat uses the existing five-region stills + nianlun video (picked per act), so Rotate and Fixed behave the same here; Off = vanilla act background.")),
                ModSettingsChoicePresentation.Stepper)
            .AddChoice("bd_shop", Txt(() => Pick("商店背景", "Shop background")),
                (IModSettingsValueBinding<string>)(object)BdShopBinding, BackdropOptions(),
                Txt(() => Pick("只垫在最底层，商人与火堆照旧画在图上层。", "Drawn underneath; merchant and braziers stay on top.")),
                ModSettingsChoicePresentation.Stepper)
            .AddChoice("bd_treasure", Txt(() => Pick("宝箱背景", "Treasure background")),
                (IModSettingsValueBinding<string>)(object)BdTreasureBinding, BackdropOptions(),
                Txt(() => Pick("盖住原版全屏黑底，宝箱仍在图上层。", "Covers the vanilla black backdrop; the chest stays on top.")),
                ModSettingsChoicePresentation.Stepper)
            .AddChoice("bd_rest", Txt(() => Pick("休息处背景", "Rest-site background")),
                (IModSettingsValueBinding<string>)(object)BdRestBinding, BackdropOptions(),
                Txt(() => Pick("关闭＝回到原版幕背景（上一轮的仙窍轮换即此项为「轮换」）。",
                               "Off = vanilla act background (the Xianqiao rotation is this item set to Rotate).")),
                ModSettingsChoicePresentation.Stepper)
            .AddChoice("bd_event", Txt(() => Pick("事件背景", "Event background")),
                (IModSettingsValueBinding<string>)(object)BdEventBinding, BackdropOptions(),
                Txt(() => Pick("垫在最底层，事件自带背景压到 25% 透气；文字与选项不受影响。关闭＝完全交给 SkinSwitcher。",
                               "Sits at the very bottom; the event's own backdrop is dimmed to 25%. Off = leave it entirely to SkinSwitcher.")),
                ModSettingsChoicePresentation.Stepper)
            .AddToggle("ca_topicon", Txt(() => Pick("顶部头像", "Top-bar portrait")),
                (IModSettingsValueBinding<bool>)(object)CharArtTopIconBinding,
                Txt(() => Pick(
                    "默认开。顶部栏那个角色小头像换成 guwheel_char_art.json 里该角色的 topicon；没配的角色一律沿用本体原图。\n" +
                    "文件放在 %APPDATA%\\SlayTheSpire2\\guwheel_char_art.json，改完重启生效。",
                    "On by default. The top-bar character portrait is replaced by that character's `topicon` from guwheel_char_art.json; characters without one keep the vanilla art.")),
                (Func<bool>?)null)
            .AddToggle("ca_mapmarker", Txt(() => Pick("地图标记", "Map marker")),
                (IModSettingsValueBinding<bool>)(object)CharArtMapMarkerBinding,
                Txt(() => Pick(
                    "默认开。地图上代表你的那个小标记换成 guwheel_char_art.json 里该角色的 mapmarker；没配的角色沿用本体标记。\n" +
                    "图必须是 Godot 导入过的 png（走 res://），换成外部裸图会被跳过并打日志。",
                    "On by default. The map marker for your character is replaced by its `mapmarker` entry; characters without one keep the vanilla marker.")),
                (Func<bool>?)null)
            .AddToggle("ca_selectportrait", Txt(() => Pick("选人界面立绘", "Character-select art")),
                (IModSettingsValueBinding<bool>)(object)CharArtSelectPortraitBinding,
                Txt(() => Pick(
                    "默认开。选人页上那个角色大图换成 guwheel_char_art.json 里该角色的 selectportrait。\n" +
                    "和 SkinSwitcher 的 selectportrait 皮肤抢同一位置：两边都开时以这里为准，想交还就关掉本项。",
                    "On by default. The big character art on the select screen comes from that character's `selectportrait`. " +
                    "It shares this slot with SkinSwitcher's selectportrait skins — when both are on, this one wins.")),
                (Func<bool>?)null)
            .AddToggle("ca_selectlock", Txt(() => Pick("锁定态选人立绘", "Locked character-select art")),
                (IModSettingsValueBinding<bool>)(object)CharArtSelectLockBinding,
                Txt(() => Pick(
                    "默认开。角色还没解锁时，选人页那张灰锁图换成 guwheel_char_art.json 里该角色的 selectlock。\n" +
                    "没配 selectlock 的角色一律沿用本体灰锁图（不会拿已解锁的立绘冒充）。",
                    "On by default. For a locked character, the greyed-out art on the select screen comes from the `selectlock` slot. " +
                    "Characters without one keep the vanilla locked art — an unlocked portrait is never substituted.")),
                (Func<bool>?)null)
            .AddToggle("ca_outline", Txt(() => Pick("描边图标", "Outline icon")),
                (IModSettingsValueBinding<bool>)(object)CharArtOutlineBinding,
                Txt(() => Pick(
                    "默认开。图鉴 / 远古对话 / 多人投票里角色图标外那圈描边换成 guwheel_char_art.json 的 outline 槽。\n" +
                    "此前这一槽借用顶部头像的开关，关掉顶部头像会连带停掉描边；现在独立。",
                    "On by default. The outline ring drawn around character icons (compendium / ancient dialogue / multiplayer vote) comes from the `outline` slot. " +
                    "It used to borrow the top-portrait switch; it is now independent.")),
                (Func<bool>?)null)
            .AddToggle("ca_selectbg", Txt(() => Pick("选人界面背景大图", "Character-select background")),
                (IModSettingsValueBinding<bool>)(object)CharArtSelectBgBinding,
                Txt(() => Pick(
                    "默认开。选人页整屏背景换成 guwheel_char_art.json 里该角色的 selectbg；没配的角色沿用本体背景。\n" +
                    "20 个角色全配 1920×1200（图在 pck 内 res://images/xianqiao/，运行时构造场景加载）。",
                    "On by default. The full-screen character-select background comes from that character's `selectbg`; " +
                    "characters without one keep the vanilla background. All 20 characters have a 1920x1200 image.")),
                (Func<bool>?)null)
            // ★R758：静态立绘槽（篝火 / 商店）
            .AddToggle("ca_static", Txt(() => Pick("静态立绘（篝火/商店）", "Static portrait (rest/shop)")),
                (IModSettingsValueBinding<bool>)(object)CharArtStaticBinding,
                Txt(() => Pick(
                    "默认开。开后在篝火与商店里把本体 Spine 小人隐藏，改立我们自己的立绘。\n" +
                    "找图顺序：guwheel_char_art.json 的 static 槽 → ZunzheFrames\\<角色>\\<角色>_idle_01.png 首帧 → char_icons 方图。\n" +
                    "站歪了就用下面几个滑条调高度、位置与缩放（X 左右 / Y 上下 / Z 缩放）；关掉则完全恢复本体。",
                    "On by default. Hides the vanilla Spine figure at rest sites and shops, and draws our own portrait instead. " +
                    "Lookup order: json `static` slot -> ZunzheFrames\\<role>\\<role>_idle_01.png -> char_icons square.")),
                (Func<bool>?)null)
            .AddIntSlider("ca_static_h", Txt(() => Pick("静态立绘·高度", "Portrait height")),
                (IModSettingsValueBinding<int>)(object)CharArtStaticHBinding, 0, 600, 20,
                (Func<int, string>)(v => v + " px"),
                Txt(() => Pick("立绘目标高度（像素）。0 = 自动按场景 %Hitbox 量（推荐）；填数字就按填的来。", "Target portrait height. 0 = auto-measure from %Hitbox.")))
            .AddIntSlider("ca_static_x", Txt(() => Pick("静态立绘·X 偏移", "Portrait X offset")),
                (IModSettingsValueBinding<int>)(object)CharArtStaticXBinding, -300, 300, 10,
                (Func<int, string>)(v => v + " px"),
                Txt(() => Pick("左右微调，默认 0（底边中心对齐原点）。人偏左就往正数调。", "Horizontal nudge, default 0 (bottom-center aligned).")))
            .AddIntSlider("ca_static_y", Txt(() => Pick("静态立绘·Y 偏移", "Portrait Y offset")),
                (IModSettingsValueBinding<int>)(object)CharArtStaticYBinding, -300, 300, 10,
                (Func<int, string>)(v => v + " px"),
                Txt(() => Pick("上下微调，默认 0。人悬空就往正数调（数值越大越往下）。", "Vertical nudge, default 0. Larger = lower.")))
            .AddIntSlider("ca_static_z", Txt(() => Pick("静态立绘·Z 缩放", "Portrait Z scale")),
                (IModSettingsValueBinding<int>)(object)CharArtStaticZBinding, 30, 300, 5,
                (Func<int, string>)(v => v + " %"),
                Txt(() => Pick("100% = 原样。以底边中心为锚整体放大/缩小，放大后人仍站在地上。范围 30~300。",
                               "100% = original size. Scales around the bottom-center anchor, so the figure stays on the ground. Range 30-300.")))
            .AddIntSlider("ca_refresh_rate", Txt(() => Pick("立绘更新率上限", "Portrait refresh cap")),
                (IModSettingsValueBinding<int>)(object)CharArtRefreshBinding, 0, 90, 30,
                (Func<int, string>)(v => v == 0 ? "不限" : v + " fps"),
                Txt(() => Pick("0 = 不限（就用动画帧率本身）。30 / 60 / 90 = 给播片设一个帧率天花板，实际帧率取「动画帧率」与它的较小者，用来压显存和发烫。",
                               "0 = unlimited (use the animation fps). 30/60/90 = hard cap; actual fps = min(animation fps, cap).")))
            .AddIntSlider("ca_anim_fps", Txt(() => Pick("静态立绘·动画帧率", "Portrait animation fps")),
                (IModSettingsValueBinding<int>)(object)CharArtAnimFpsBinding, 0, 30, 1,
                (Func<int, string>)(v => v == 0 ? "关（静止图）" : v + " fps"),
                Txt(() => Pick(
                    "0 = 只显示一张静止图（默认，最省内存）。1~30 = 把帧目录里该动作的全部帧按这个帧率循环播" +
                    "（20 个有帧角色都是 6 帧上下：idle 6 / attack1 6 / attack2 8 / cast 6 / hurt 4 / ult 6）。" +
                    "注意 10 fps 下 6 帧只有 0.6 秒一轮、比原速快约 2.5 倍，想还原原速大约设 4。和高度 / X 偏移 / Y 偏移叠加生效。",
                    "0 = single still frame (default, cheapest). 1~30 = loop the action's frames at this rate " +
                    "(all 20 rigged characters have ~6 frames). Note 6 frames at 10 fps = a 0.6 s loop, ~2.5x too fast; " +
                    "use ~4 to match the source timing. Stacks with height / X offset / Y offset.")))
            .AddIntSlider("ca_anim_action", Txt(() => Pick("静态立绘·播哪个动作", "Portrait animation action")),
                (IModSettingsValueBinding<int>)(object)CharArtAnimActionBinding, 0, 5, 1,
                (Func<int, string>)(v => v switch
                {
                    1 => "attack1",
                    2 => "attack2",
                    3 => "cast",
                    4 => "ult",
                    5 => "hurt",
                    _ => "idle",
                }),
                Txt(() => Pick(
                    "0=idle 1=attack1 2=attack2 3=cast 4=ult 5=hurt。帧库实测：20 个角色 6 个动作全齐" +
                    "（idle 6 / attack1 6 / attack2 8 / cast 6 / hurt 4 / ult 6 帧）；选到的动作该角色没有帧会自动回落 idle。die 全库无素材。",
                    "0=idle 1=attack1 2=attack2 3=cast 4=ult 5=hurt. All 20 rigged characters have all six actions " +
                    "(idle 6 / attack1 6 / attack2 8 / cast 6 / hurt 4 / ult 6 frames). A missing action falls back to idle. No die frames exist.")))
            // ★R758：能量图标槽
            .AddToggle("ca_energyicon", Txt(() => Pick("能量图标", "Energy icon")),
                (IModSettingsValueBinding<bool>)(object)CharArtEnergyIconBinding,
                Txt(() => Pick(
                    "默认关。换掉战斗界面能量球里的贴图层（本体 NEnergyCounter 没有图标属性，只能遍历 %Layers / %RotationLayers 换 TextureRect / Sprite2D）。\n" +
                    "形状不匹配会很难看。第一次打开会在日志里打出整棵节点树（[角色美术·能量图标]），可据此判断要不要留着。",
                    "Off by default. Replaces the textures inside the energy orb (there is no energy-icon property in the game, so this walks %Layers / %RotationLayers). " +
                    "First enable dumps the node tree to the log.")),
                (Func<bool>?)null)
            .AddToggle("fx_on", Txt(() => Pick("技能特效", "Skill effects")),
                (IModSettingsValueBinding<bool>)(object)FxBinding,
                Txt(() => Pick(
                    "尊者的攻击/施法/受击/死亡可以各自挂一套序列帧特效。查找顺序：皮肤自带（skins\\<皮肤id>\\fx\\<动作>\\）优先，其次角色通用（ZunzheFrames\\<角色>\\fx\\<动作>\\）。\n" +
                    "没有目录就什么也不放，关掉这里则彻底不介入。",
                    "Each Zunzhe can carry per-action FX sequences. Lookup: skin-local first (skins\\<id>\\fx\\<action>\\), then per-character (ZunzheFrames\\<role>\\fx\\<action>\\).\n" +
                    "No folder = no effect; turning this off disables FX entirely.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.RestAnimKey, Txt(() => Pick("休息处立绘微动", "Rest standee motion")),
                (IModSettingsValueBinding<bool>)(object)RestAnimBinding,
                Txt(() => Pick(
                    "立绘入场淡入 + 轻微呼吸起伏（缩放 1.5%、上下浮动 0.6%，周期约 4.5 秒）。纯演出，不影响任何数值；关掉就是一张静止立绘。",
                    "Fade-in plus a subtle breathing motion (1.5% scale, 0.6% drift, ~4.5s cycle). Cosmetic only.")),
                (Func<bool>?)null)
            .AddIntSlider(GuModSettings.RestSceneRatioKey, Txt(() => Pick("休息处·场景占比", "Rest scene ratio")),
                (IModSettingsValueBinding<int>)(object)RestSceneRatioBinding, 0, 100, 5,
                (Func<int, string>)(v => v + "%"),
                Txt(() => Pick(
                    "休息处轮换池 1077 格里 917 格是人物图（皮肤库 793 + 立绘 124）、160 格是仙窍场景类。\n" +
                    "50%（默认）= 场景与人物严格交替，一半休息处能看到仙窍场景；70% = 十次里七次场景；" +
                    "0% = 全人物图，100% = 全场景图。按均匀铺开的节奏出，不是「前一半全场景」那种成片。",
                    "Of the 1077 pool entries, 917 are character art and 160 are Xianqiao scenes. " +
                    "50% (default) = strict alternation; 70% = 7 scenes per 10; 0% = characters only; 100% = scenes only. " +
                    "Spread evenly, not in blocks.")))
            .AddParagraph("bd-live", ModSettingsText.Dynamic((Func<string>)(() =>
                "实时：战斗 " + BackdropModeText(GuModSettings.BdMode("battle"))
                + " ｜ 商店 " + BackdropModeText(GuModSettings.BdMode("shop"))
                + " ｜ 宝箱 " + BackdropModeText(GuModSettings.BdMode("treasure"))
                + " ｜ 休息处 " + BackdropModeText(GuModSettings.BdMode("rest"))
                + " ｜ 微动 " + Sw(GuModSettings.RestAnimEnabled)
                + " ｜ 图池 " + GuRestBackdrop.SceneNames.Length + " 张"
            ), (IModSettingsBinding[])(object)new IModSettingsBinding[0]));
    }

    private static List<ModSettingsChoiceOption<string>> BackdropOptions() => new()
    {
        new("rotate", Txt(() => Pick("轮换", "Rotate"))),
        new("fixed", Txt(() => Pick("固定第一张", "Fixed (first)"))),
        new("off", Txt(() => Pick("关闭（原版）", "Off (vanilla)"))),
    };

    private static string BackdropModeText(string v) => v switch
    {
        "fixed" => Pick("固定", "fixed"),
        "off" => Pick("关", "off"),
        _ => Pick("轮换", "rotate"),
    };

    // ── 第三章之三（R648 / ★R1116 全功能重写）：皮肤包（与 SkinSwitcher 共用皮肤库）──
    //   用户口径：「我们MOD配置设置里也加入这个皮肤切换器的所有功能。」
    //   R648 时只列「皮肤数 ≥ 3」的角色、最多 24 项；R1116 起改为与 SkinSwitcher 面板等价：
    //   全部角色（本体 + 所有模组角色）、全部皮肤、逐皮肤启用、优先级顺序、身体/卡面分离、
    //   卡面包、实体贴图类别、预设、pck 挂载顺序、逐帧微调、跨角色套用。
    //   实现见 GuSkinSwitcherSections.cs（本类的 partial 部分）。

    /// <summary>
    /// 皮肤库 target 键 → 玩家看得懂的名字（R1052）。
    /// SkinSwitcher 的 target 是拼音/英文键（wuji、liantian、bztj_4377…），直接摆在设置页里没人看得懂。
    /// 三级解析：①角色级手工表 ②怪物中文名表（裸 ID 规则，如 zhou_4219 → 红莲魔尊）③兜底「皮肤包 · 原键」。
    /// ★ 只改显示文案，不改 AddChoice 的 key（"skin_"+kv.Key），老配置照样读得到。
    /// </summary>
    private static readonly Dictionary<string, string> SkinRoleCn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wuji"] = "无极魔尊",
        ["liantian"] = "炼天",
        ["youhun"] = "幽魂魔尊",
        ["xingxiu"] = "星宿仙尊",
        ["dameng"] = "大梦",
        ["honglian"] = "红莲魔尊",
        ["juyang"] = "巨阳仙尊",
        ["daai"] = "大爱仙尊",
        ["daotian"] = "盗天魔尊",
        ["yuanshi"] = "原始仙尊",
        ["yuanlian"] = "元莲仙尊",
        ["kuangman"] = "狂蛮魔尊",
        ["letu"] = "乐土仙尊",
        ["fangyuan"] = "方源",
        ["emperor_armor"] = "帝皇铠甲",
        ["xiuluo_kaijia"] = "修罗铠甲",
        ["yanlong_kaijia"] = "炎龙铠甲",
        ["xingtian_kaijia"] = "刑天铠甲",
        ["nawa_kaijia"] = "哪吒铠甲",
    };

    private static string SkinTargetLabel(string key, List<GuSkinInfo>? skins)
    {
        if (string.IsNullOrEmpty(key) || key == "*") return "通用（全角色）";
        if (SkinRoleCn.TryGetValue(key, out string? cn)) return cn;
        // ★R1053：四级解析新增「从该 target 下第一套皮肤的自带中文名取主体」
        //   （皮肤库里 515 个 target 全部带中文 name，如 an_3591 → 「左夜灰（紫魅暗香·影黛）」），
        //   这样新装皮肤包不必再加手工表；查不到才退回裸 ID / 原键。
        string bySkin = ShortSkinName(skins);
        if (bySkin.Length > 0) return bySkin;
        string byId = GuMonsterLoc.CnNameOf(key);
        if (byId.Length > 0) return byId;
        return "皮肤包 · " + key;
    }

    /// <summary>从皮肤名里截出主体：「左夜灰（紫魅暗香·影黛）」→「左夜灰」。纯英文名跳过。</summary>
    private static string ShortSkinName(List<GuSkinInfo>? skins)
    {
        if (skins == null) return "";
        foreach (GuSkinInfo s in skins)
        {
            string n = s.Name ?? "";
            if (n.Length == 0) continue;
            bool hasCn = false;
            foreach (char c in n)
            {
                if (c >= '\u4e00' && c <= '\u9fa5') { hasCn = true; break; }
            }
            if (!hasCn) continue;
            int cut = n.IndexOf('（');
            if (cut < 0) cut = n.IndexOf('(');
            if (cut > 0) n = n.Substring(0, cut);
            cut = n.IndexOf('·');
            if (cut > 0) n = n.Substring(0, cut);
            n = n.Trim();
            if (n.Length > 12) n = n.Substring(0, 12);
            if (n.Length > 0) return n;
        }
        return "";
    }

    // （BuildSkinSection / CountSkins 已迁到 GuSkinSwitcherSections.cs，R1116 全功能版）

    // ── ★R1068 皮肤答疑 · 切换器常见问题（用户 2026-12-27 要求：把本月所有皮肤问题给玩家讲清）──
    //   内容全部来自本机实测日志与实物核对，没有一条是猜的：
    //   ① 选人动画看不到 / ② 进战斗变成谱尼铁甲 / ③ 手绘变回骨骼 / ④ 换肤不生效 /
    //   ⑤ 大小与落地 / ⑥ 换模型（骨架）/ ⑦ 掉帧发烫 / ⑧ 卡图与素材 / ⑨ 改档踩踏
    //   四个按钮全部转发给 GuSkinDoctor（唯一算法），这里不另算一遍。
    private static void BuildSkinFaqSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("皮肤答疑 · 常见问题与一键修", "Skin FAQ & one-click repair")))
            .WithDescription(Txt(() => Pick(
                "这一页只讲「换了皮肤出问题怎么办」，不改任何数值。\n" +
                "皮肤由第三方模组 SkinSwitcher 管（mods\\SkinSwitcher\\data\\skins），本模组负责：选人界面动画、尊者手绘战斗立绘、选人背景、角色头像/地图标记。\n" +
                "★ 两套机制抢同一具身体：手绘先建、SkinSwitcher 的战斗帧皮后覆盖 —— 谁最后动手谁显形。下面每条都按这个顺序解释。\n" +
                "★ 要动手改而不是排障，直接去上面这七页，功能与 SkinSwitcher 面板一一对应：\n" +
                "  皮肤包·角色换肤（全角色挑哪套）／逐角色精调（逐套启用·↑↓优先级·还原）／卡牌卡面（卡面包）／\n" +
                "  实体贴图（怪物·事件·背景·选人）／预设与跨角色套用／加载顺序（pck 套装）／逐帧微调（位移·缩放·帧率）。\n" +
                "★ 本页只讲「已经出问题怎么查、怎么一键修」，不改任何选择档之外的数值。",
                "This page only explains how to fix skin problems; no gameplay values here.\n" +
                "Skins come from SkinSwitcher (mods/SkinSwitcher/data/skins); this mod owns select-screen animation, zunzhe hand-drawn combat art, select backgrounds and icons.\n" +
                "★ Two systems fight for one creature: hand-drawn builds first, SkinSwitcher's combat frames apply last — the last one wins.\n" +
                "★ To change things rather than troubleshoot, use the seven pages above (character skins, per-character detail, card packs, entity art, presets & cross-apply, pck order, frame tuning).")))

            .AddHeader("faq_h1", Txt(() => Pick("① 进战斗后立绘变成谱尼 / 铁甲 / 完全不对", "Combat art shows Puni / Ironclad")))
            .AddParagraph("faq_p1", Txt(() => Pick(
                "真因：skin_choices.json 里这个角色的选择档被写成了 puni_1400211（谱尼·通用备用皮肤，target:\"*\"，只有 idle 48fps + hurt 两段）。\n" +
                "它按「键名包含」择优（RoleOf 精确 4 分 / 节点名包含 3 分 / 祖先名包含 2 分），比对手绘的 36 帧套更容易命中，于是把整套手绘盖掉。\n" +
                "为什么不会自己撤销：谱尼的 PuniFx 护栏只撤「不是玩家」的单位，玩家侧不撤。\n" +
                "怎么修：点下面的「一键修尊者皮肤」——把 12 位尊者的选择档写回各自 36 帧套（改前自动备份 skin_choices.json），并顺手把 _body_<角色> 掰回 true。修完重启游戏。",
                "Cause: the character's choice in skin_choices.json was set to puni_1400211 (generic fallback, target \"*\", only idle+hurt).\n" +
                "It matches by name-containment and outranks the 36-frame hand-drawn set; its PuniFx guard only reverts non-player units, so players keep it.\n" +
                "Fix: click \"Fix zunzhe skins\" below, then restart.")))

            .AddHeader("faq_h2", Txt(() => Pick("② 战斗里是本体骨骼小人，不是我们的手绘", "Combat shows the vanilla skeleton")))
            .AddParagraph("faq_p2", Txt(() => Pick(
                "真因：手绘读 mods\\GuWheelMod\\ZunzheFrames\\<role>\\*.png，必须存在 idle 段；缺帧就直接「继续用本体骨骼」。\n" +
                "本月实例：大爱（daai）目录曾经 png=0、只有 fx\\ 特效，日志打「磁盘帧目录不可用: daai」。\n" +
                "怎么修：点「一键补手绘帧」——把皮肤库对应套里的 36 张（idle 6 / attack1 6 / attack2 8 / cast 6 / hurt 4 / ult 6）复制进 ZunzheFrames\\<role> 并改名 <role>_<动作>_<号>.png。重启后日志应出现「磁盘帧集 <role> 已构建：6 段」。",
                "Cause: hand-drawn frames need ZunzheFrames/<role>/*.png with an idle clip; missing frames = fall back to the skeleton (daai was png=0 this month).\n" +
                "Fix: click \"Fill hand-drawn frames\" to copy the 36 frames from the matching skin set, then restart.")))

            .AddHeader("faq_h3", Txt(() => Pick("③ 选人界面看不到 36 帧动画", "No animation on the character-select screen")))
            .AddParagraph("faq_p3", Txt(() => Pick(
                "三条成因，按顺序查：\n" +
                "1) 该角色在皮肤库里没有整套帧（日志「角色 xxx 没有可播的整套帧，本角色不播」）——只有散装单图或完全没有帧；\n" +
                "2) 帧皮肤索引过期（frames_index.json 是静态快照，新增/改过帧皮肤后要重新生成，否则索引里查不到新套）；\n" +
                "3) 动画层被背景系统顶掉 —— GU 的选人背景接管会隐藏 AnimatedBg 内的其它 CanvasItem，所以动画层必须挂在选人界面根节点并排在背景节点之后。\n" +
                "怎么修：先看日志搜「选人动画」「用帧皮肤」。有帧套却仍不播，就是索引过期或层序问题，把日志发给作者。",
                "Three causes: no complete frame set for that character; a stale frames_index.json; or the background system hiding the animation layer.\n" +
                "Check the log for [选人动画] / 用帧皮肤 lines first.")))

            .AddHeader("faq_h4", Txt(() => Pick("④ 换了皮肤，进游戏没反应", "Skin change has no effect")))
            .AddParagraph("faq_p4", Txt(() => Pick(
                "四条口径：\n" +
                "1) SkinSwitcher 只在启动期加载库 ⇒ 改完必须重启游戏（本页与上面七页的写入都是立刻落盘的，但运行中的旧缓存不会自己刷新）；\n" +
                "2) 面板里的「立即应用」是对**当前在场单位**刷一次，新开战斗的单位才按新档走；\n" +
                "3) 该角色的「身体跟随」被关（_body_<角色>=false）时，战斗帧皮根本不参与择优 —— 幽魂、炼天历史上被关过；\n" +
                "4) frames 皮肤换的是「帧绘立绘」；若该角色被手绘接管，最终显示的仍是最后动手的那层。\n" +
                "怎么改：去「皮肤包·角色换肤」选一套，或「逐角色精调」查 _body_ / _cards_ 开关；两者写的都是同一个 skin_choices.json。\n" +
                "★ 改配置请先关游戏：运行中的游戏退出时会把自己的内存态写回 skin_choices.json，覆盖你手改的内容。",
                "Restart is required (library loads at startup). \"Apply now\" only refreshes units already on screen. A character with body-follow off is skipped entirely.\n" +
                "★ Close the game before editing skin_choices.json, or the running client overwrites it on exit.")))

            .AddHeader("faq_h5", Txt(() => Pick("⑤ 人物太大 / 太小 / 脚不落地 / 站歪", "Scale, height, grounding")))
            .AddParagraph("faq_p5", Txt(() => Pick(
                "1) skin.json 里 frames.height 是「声明高度」：声明 700 而本体尺度只有 384 时，日志会打「声明高 700px 超本体尺度 1.82 倍，按 384px 落地」——它不会把人物放大，只会缩到 384。想让角色看着正常，height 写 380~420 最稳。\n" +
                "2) 手绘的摆放是「贴图左上角 + 底边落地」：图高 768、scale 0.5 ⇒ 视觉高 384，y 取 -384 让脚落在 0。改图尺寸要同步改 scale/y，否则就站歪。\n" +
                "3) 篝火/商店的静态立绘有独立微调：本模组设置页「视觉」分区里的高度 / X 偏移 / Y 偏移 / Z 缩放 / 动画帧率，蛊界配置台里同名同键。\n" +
                "4) 战斗帧皮不想改 skin.json 也能压：去「皮肤包·逐帧微调」调位移 X/Y、Z 轴缩放、帧率与更新率上限，还能「存为该皮肤专属」，比改文件安全（面板同一批槽）。",
                "frames.height is declared height: 700 gets clamped to the 384 body scale. Use 380~420.\n" +
                "Hand-drawn art places by top-left + foot-on-ground; static portraits have height/X/Y/Z tweaks in the Visual section.\n" +
                "Combat frame skins can also be nudged per-skin in the frame-tuning page without editing skin.json.")))

            .AddHeader("faq_h6", Txt(() => Pick("⑥ 「换模型 / 换骨架」为什么不生效", "Why model (skeleton) swaps don't apply")))
            .AddParagraph("faq_p6", Txt(() => Pick(
                "两个硬闸：\n" +
                "1) 皮肤库里 kind=\"spine\" 的套数是 0（764 套全是 frames）——没有模型皮肤可换，这不是坏了；\n" +
                "2) 换骨架要求立绘节点是 SpineSprite，否则日志打「立绘节点不是 SpineSprite，跳过」。手绘把整个 visuals 换成 Sprite2D，所以被手绘接管的 11 位尊者一律跳过。\n" +
                "本轮已改：当某位尊者在面板上选的是 kind=spine 的皮肤时，手绘**自动让位**（不接管），把 SpineSprite 留给 SkinSwitcher —— 这样以后导入模型皮肤就能真换。日志会打「选了骨架皮肤，手绘让位」。\n" +
                "要临时换模型的另一个办法：把该角色的 _body_<角色> 设 false，手绘与 SkinSwitcher 都不碰战斗身体。",
                "Only two blockers: zero spine skins in the library, and spine swap requires a SpineSprite node (hand-drawn replaces it with Sprite2D).\n" +
                "Now hand-drawn steps aside automatically when a spine skin is chosen.")))

            .AddHeader("faq_h7", Txt(() => Pick("⑦ 换皮肤后卡顿 / 发烫 / 启动很慢", "Stutter, heat, slow startup")))
            .AddParagraph("faq_p7", Txt(() => Pick(
                "1) 骨骼动画数 > 1 时若不定格到 idle，换皮立绘会停在攻击/死亡帧并逐帧重算 ⇒ 「性能」分区里开着「Spine 多动画待机兜底」（默认开）；\n" +
                "2) 帧绘立绘默认只显示一张静止图（动画帧率 0 最省内存与显存），要播帧就把「动画帧率」设 4~10，并给「更新率上限」设 30/60 兜住；\n" +
                "3) 装饰自转（法阵/星斗 HUD）被自己的画拖慢时，开「极简渲染」；\n" +
                "4) 本机 850 个模组时启动 60~120 秒属正常，日志体积会到 3MB+。",
                "Spine idle fallback (default on), static-portrait frame rate 0~10 with an FPS ceiling, and frugal rendering are the three knobs.")))

            .AddHeader("faq_h8", Txt(() => Pick("⑧ 卡图/卡面还是占位图", "Card art still placeholder")))
            .AddParagraph("faq_p8", Txt(() => Pick(
                "换了美术却没变，先分清三层：\n" +
                "1) dll 读图通路：包内 cards_own 的 png 优先于磁盘源图 ⇒ 改素材必须替换**包内** png 字节，只改磁盘目录不会生效；\n" +
                "2) 卡图有两态切换（本机真美术 / 对外合规占位），靠运行期覆盖目录切，不需要重编；\n" +
                "3) 皮肤库里的卡面皮肤是另一条路（SkinSwitcher 的卡面通路），和卡图本体不是同一批文件。",
                "Pack-embedded cards_own pngs beat disk sources: replace inside the pck. There is also a runtime two-state switch for card art.")))

            .AddHeader("faq_h9", Txt(() => Pick("⑨ 手改配置被「还原」了", "My hand edits get reverted")))
            .AddParagraph("faq_p9", Txt(() => Pick(
                "SkinSwitcher 在游戏运行时会持有 skin_choices.json 的内存副本，退出/切换角色时写回。\n" +
                "正确顺序：完全退出游戏 → 改文件（或点本页按钮）→ 再启动。本页所有写入都会先留一份 .bak。兜底：实在乱了就把 skin_choices.json 删掉，皮肤库会按默认外观重建。",
                "Always exit the game first. All buttons here leave a .bak. If it gets unrecoverable, delete skin_choices.json and the library rebuilds defaults.")))

            .AddHeader("faq_h10", Txt(() => Pick("皮肤工具（一键修 / 体检报告）", "Skin tools")))
            .AddButton("faq_btn_report",
                Txt(() => Pick("皮肤体检", "Skin checkup")),
                Txt(() => Pick("生成报告（写文件）", "Write report")),
                (Action)(() =>
                {
                    string p = GuSkinDoctor.SaveReport();
                    GD.Print("[蛊界设置页] 皮肤体检报告已写: " + p);
                }),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("统计皮肤库套数 / 12 位尊者的选择档是否正确 / 手绘帧是否齐，并把整份报告打进日志与 user://gu_skin_doctor.txt（可直接发给作者）。",
                               "Counts skin sets, checks the 12 zunzhe choices and hand-drawn frames, writes the report to the log and user://gu_skin_doctor.txt.")))
            .AddButton("faq_btn_fixzun",
                Txt(() => Pick("一键修尊者皮肤", "Fix zunzhe skins")),
                Txt(() => Pick("写回 36 帧套", "Apply")),
                (Action)(() =>
                {
                    int n = GuSkinDoctor.FixZunzheChoices();
                    GD.Print("[蛊界设置页] 一键修尊者皮肤：改档 " + n + " 个键（重启后生效）");
                }),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("把 12 位尊者的选择档写回各自 36 帧套（改前自动备份），并打开 _body_ 身体跟随。★要重启游戏。",
                               "Writes the 12 zunzhe choices back to their 36-frame sets (auto-backup) and enables body-follow. Restart required.")))
            .AddButton("faq_btn_fill",
                Txt(() => Pick("一键补手绘帧", "Fill hand-drawn frames")),
                Txt(() => Pick("补齐 36 张", "Fill")),
                (Action)(() =>
                {
                    int n = GuSkinDoctor.FillHandDrawnFrames();
                    GD.Print("[蛊界设置页] 一键补手绘帧：复制 " + n + " 张 png（重启后生效）");
                }),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("哪位的 ZunzheFrames 目录缺帧就从皮肤库对应套里复制补齐（已齐的不重复占空间）。★要重启游戏。",
                               "Copies missing frames from the matching skin set into ZunzheFrames/<role>. Restart required.")))
            .AddButton("faq_btn_open",
                Txt(() => Pick("打开皮肤库目录", "Open skin folder")),
                Txt(() => Pick("打开", "Open")),
                (Action)(() => GuSkinDoctor.OpenSkinFolder()),
                ModSettingsButtonTone.Normal,
                Txt(() => Pick("用系统文件管理器打开 mods\\SkinSwitcher\\data\\skins，自己看套图与 skin.json。",
                               "Opens mods/SkinSwitcher/data/skins in the system file manager.")));
    }

    // ── 第四章：语音（第270轮）──
    private static void BuildVoiceSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("尊者语音", "Zunzhe voices")))
            .WithDescription(Txt(() => Pick("台词只认尊者；音量是全局倍率，不受系统音量影响。",
                                            "Lines play for Zunzhe only; volume is a global multiplier.")))
            .AddToggle("boss_voice_any_monster", Txt(() => Pick("任何怪物都喊台词", "Any monster speaks")),
                (IModSettingsValueBinding<bool>)(object)BossVoiceAnyBinding,
                Txt(() => Pick("默认关＝只有尊者喊。联调试点用。", "Off by default; debug aid.")),
                (Func<bool>?)null)
            .AddSlider("boss_voice_volume", Txt(() => Pick("语音音量", "Voice volume")),
                (IModSettingsValueBinding<double>)(object)BossVoiceVolBinding, 0.0, 300.0, 10.0,
                (Func<double, string>)(v => v.ToString("0", CultureInfo.InvariantCulture) + "%"),
                Txt(() => Pick("百分比，100＝原音量。", "Percent; 100 = original.")));
    }

    // ── 第五章：范围与掉落（★需重启）──
    private static void BuildScopeSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("范围与掉落（★需重启游戏）", "Scope & drops (restart required)")))
            .WithDescription(Txt(() => Pick(
                "这两项在加载期就按归属把补丁装好了，改完必须重启才重算；与「蛊界配置台」面板同一批键。",
                "These are applied at load time; restart to take effect.")))
            .AddChoice("relic_pool_scope", Txt(() => Pick("蛊界遗物掉落池归属", "Gu relic drop pool scope")),
                (IModSettingsValueBinding<string>)(object)RelicPoolBinding,
                new List<ModSettingsChoiceOption<string>>
                {
                    new(GuModSettings.ScopeOwn, Txt(() => Pick("仅蛊界角色（默认）", "Gu characters only (default)"))),
                    new(GuModSettings.ScopeMod, Txt(() => Pick("所有模组角色", "All mod characters"))),
                    new(GuModSettings.ScopeAll, Txt(() => Pick("全部角色（含本体）", "All characters incl. vanilla"))),
                    new(GuModSettings.ScopeNone, Txt(() => Pick("关闭（不进任何池）", "Off"))),
                },
                Txt(() => Pick("放开到全部角色＝把蛊界遗物混进其他模组奖励池，污染面最大。",
                               "Setting this to all characters mixes Gu relics into every other mod's pools.")),
                ModSettingsChoicePresentation.Stepper)
            .AddChoice("starting_deck_scope", Txt(() => Pick("十张一转杀道杀蛊初始卡组", "Ten-card killer starting deck")),
                (IModSettingsValueBinding<string>)(object)DeckScopeBinding,
                new List<ModSettingsChoiceOption<string>>
                {
                    new(GuModSettings.DeckDefaultList, Txt(() => Pick("内置幽魂魔尊名单（默认）", "Built-in list (default)"))),
                    new(GuModSettings.ScopeMod, Txt(() => Pick("所有模组角色", "All mod characters"))),
                    new(GuModSettings.ScopeAll, Txt(() => Pick("全部角色", "All characters"))),
                    new(GuModSettings.ScopeNone, Txt(() => Pick("关闭", "Off"))),
                },
                Txt(() => Pick("★除内置名单外的档位会**清空**目标角色自带初始牌，慎选。",
                               "★Non-default tiers CLEAR the target character's own starting deck.")),
                ModSettingsChoicePresentation.Stepper)
            .AddParagraph("scope-live", ModSettingsText.Dynamic((Func<string>)(() =>
                "当前：掉落池 " + ScopeText(GuModSettings.GetValue(GuModSettings.RelicPoolKey))
                + " ｜ 初始卡组 " + DeckScopeText(GuModSettings.GetValue(GuModSettings.StartingDeckKey))
            ), (IModSettingsBinding[])(object)new IModSettingsBinding[0]));
    }

    // ── 第六章：遗物栏（第270轮）──
    // ── 第九章：王者装备经济（第298轮；与「蛊界配置台」面板逐键同源）──
    private static void BuildHokSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("装备与经济", "MOBA equipment & economy")))
            .WithDescription(Txt(() => Pick("B 键装备商店 + 自然经济（工资/清场金）。价格与原商店 1:1，改动即生效。",
                                            "Equipment shop (B) plus MOBA-style economy. Prices are 1:1 with the real shop.")))
            .AddToggle("hok_system_enabled", Txt(() => Pick("★装备与经济系统", "★MOBA equipment & economy system")),
                (IModSettingsValueBinding<bool>)(object)HokSystemBinding,
                Txt(() => Pick("关掉＝整套失效：不开商店、不显示装备栏、不发工资与清场金、装备加成也不算。",
                               "Off = the whole system is disabled.")),
                (Func<bool>?)null)
            .AddToggle("hok_shop_enabled", Txt(() => Pick("装备商店开关", "Enable shop")),
                (IModSettingsValueBinding<bool>)(object)HokShopBinding,
                Txt(() => Pick("关掉＝B 键与顶部「装备」按钮都不再开店，已买的装备继续生效。", "Off = shop entry hidden.")),
                (Func<bool>?)null)
            .AddIntSlider("hok_start_gold", Txt(() => Pick("开局金", "Starting gold")),
                (IModSettingsValueBinding<int>)(object)HokStartGoldBinding, 0, 500, 10,
                (Func<int, string>)(v => v + " 金"), Txt(() => Pick("开局 0 金，默认 0；靠工资与清场金攒。", "Default 0, like the real game.")))
            .AddIntSlider("hok_gold_per_minute", Txt(() => Pick("工资（每分钟）", "Salary per minute")),
                (IModSettingsValueBinding<int>)(object)HokGoldPerMinBinding, 0, 600, 10,
                (Func<int, string>)(v => v + " 金/分"), Txt(() => Pick("自然经济，默认 120 金/分（≈2 金/秒），战斗内按真实时间计。",
                                                                      "Default 120 gold/min while in combat.")))
            .AddIntSlider("hok_normal_clear_gold", Txt(() => Pick("小怪清场金", "Normal clear gold")),
                (IModSettingsValueBinding<int>)(object)HokNormalGoldBinding, 0, 500, 5,
                (Func<int, string>)(v => v + " 金"), Txt(() => Pick("一波兵线全额补刀 225。", "225 = one full minion wave.")))
            .AddIntSlider("hok_elite_clear_gold", Txt(() => Pick("精英清场金", "Elite clear gold")),
                (IModSettingsValueBinding<int>)(object)HokEliteGoldBinding, 0, 800, 10,
                (Func<int, string>)(v => v + " 金"), Txt(() => Pick("精英头目 150。", "150 = tyrant.")))
            .AddIntSlider("hok_boss_clear_gold", Txt(() => Pick("BOSS 清场金", "Boss clear gold")),
                (IModSettingsValueBinding<int>)(object)HokBossGoldBinding, 0, 2000, 20,
                (Func<int, string>)(v => v + " 金"), Txt(() => Pick("BOSS 头目 180。", "180 = dark tyrant.")))
            .AddIntSlider("hok_loot_bonus_pct", Txt(() => Pick("怪物带装回收加成", "Loot bonus %")),
                (IModSettingsValueBinding<int>)(object)HokLootPctBinding, 0, 200, 10,
                (Func<int, string>)(v => v + " %"), Txt(() => Pick("本套无此规则，默认 0（不开）。", "Not a real mechanic; default 0.")));
    }

    private static void BuildRelicUiSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("遗物栏整理", "Relic bar")))
            .WithDescription(Txt(() => Pick("遗物多到一屏放不下时的折叠策略。", "How the relic bar folds when it overflows.")))
            .AddToggle("relic_ui_folded", Txt(() => Pick("遗物栏默认折叠", "Fold relic bar by default")),
                (IModSettingsValueBinding<bool>)(object)RelicUiFoldedBinding,
                Txt(() => Pick("关掉＝遗物栏全部展开显示。", "Off = always expanded.")),
                (Func<bool>?)null);
    }

    // ── 第七章之二：遗物词条叠加（R618）──
    private static void BuildRelicOverlaySection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("遗物词条叠加", "Relic atom stacking")))
            .WithDescription(Txt(() => Pick("按本局种子随机分配，换种子即换一套；初始遗物不参与。", "Rolled from this run's seed; starting relics are excluded.")))
            .AddToggle(GuModSettings.OverlayAtomGuKey, Txt(() => Pick("① 蛊遗物随机分一个词条", "① Atoms on our relics")),
                (IModSettingsValueBinding<bool>)(object)OverlayAtomGuBinding,
                Txt(() => Pick("每件蛊遗物按种子抽 1~3 条数值词条（伤害/格挡/抽牌…）。", "Each of our relics rolls 1-3 numeric atoms from the seed.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.OverlayBorrowKey, Txt(() => Pick("② 对所有遗物叠加一件遗物效果", "② Grant one extra relic per relic")),
                (IModSettingsValueBinding<bool>)(object)OverlayBorrowBinding,
                Txt(() => Pick("真发放一件遗物（隐藏不显示），让它自己的代码完整生效，本体/第三方模组同样适用。", "Really grants a hidden relic so its own code runs, vanilla or other mods alike.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.OverlayAtomAllKey, Txt(() => Pick("③ 所有遗物随机分一个词条", "③ Atoms on every relic")),
                (IModSettingsValueBinding<bool>)(object)OverlayAtomAllBinding,
                Txt(() => Pick("本体与第三方模组的遗物也各抽 1 条数值词条。", "Vanilla and other mods' relics also roll one atom each.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.AtomCardKey, Txt(() => Pick("④ 卡牌词条原子化", "④ Card atoms")),
                (IModSettingsValueBinding<bool>)(object)AtomCardBinding,
                Txt(() => Pick("默认关。对攻击/技能/能力牌按种子抽数值词条；卡牌专属槽位待标定，暂复用现有数值池。",
                               "Off by default. Attack/skill/power cards roll atoms from the seed; card-specific slots are still being calibrated.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.AtomPowerKey, Txt(() => Pick("⑤ Buff/状态词条原子化", "⑤ Power atoms")),
                (IModSettingsValueBinding<bool>)(object)AtomPowerBinding,
                Txt(() => Pick("默认关。覆盖玩家增益、负面 Debuff、场地/状态；怪物修为转数、道痕等元数据牌已排除。",
                               "Off by default. Covers player buffs, debuffs and field/state powers; monster rank/daohen meta powers are excluded.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.AllowDuplicateRelicsKey, Txt(() => Pick("允许重复获得遗物", "Allow duplicate relics")),
                (IModSettingsValueBinding<bool>)(object)AllowDuplicateRelicsBinding,
                Txt(() => Pick("默认关。开启后商店、战斗奖励、宝箱等通路可再次抽到同一件遗物（本体/第三方/我方均适用）；关闭时维持本体去重，一件遗物一局只出一次。",
                               "Off by default. When on, shops, combat rewards and chests can offer the same relic again (vanilla/other mods/ours alike). Off keeps vanilla dedup: one relic per run.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.FullRelicPoolKey, Txt(() => Pick("全量遗物进池", "Full relic pool")),
                (IModSettingsValueBinding<bool>)(object)FullRelicPoolBinding,
                Txt(() => Pick("默认开。893 件全量遗物并进我方角色遗物池（会稀释原池）；关掉即回窄池，改 user://gu_settings.json 同效。",
                               "On by default. All 893 relics join our character relic pool (dilutes the original pool); off restores the narrow pool.")),
                (Func<bool>?)null)
            // ★R963：上游复用卡进无色池（与「蛊界配置台 · 遗物」同键同默认，默认开）
            .AddToggle(GuModSettings.GzrPowCardsKey, Txt(() => Pick("上游复用卡进无色池", "Upstream reusable cards in colorless pool")),
                (IModSettingsValueBinding<bool>)(object)GzrPowCardsBinding,
                Txt(() => Pick("默认开。装了上游《蛊真人》时，30 张复用卡（只写层数、效果跑上游 Power）进无色池；关掉后不进池，不会出空壳卡。",
                               "On by default. With the upstream GuZhenRen mod installed, 30 reusable cards enter the colorless pool; off keeps them out (no empty cards).")),
                (Func<bool>?)null)
            // ★R936：人定胜天发放范围（两个独立开关，默认都开；都关＝谁都不发）
            .AddToggle(GuModSettings.RenDingAllKey, Txt(() => Pick("人定胜天·发给所有角色", "RenDingShengTian for all characters")),
                (IModSettingsValueBinding<bool>)(object)RenDingAllBinding,
                Txt(() => Pick("默认开。所有走蛊界内容的角色开局都发这件初始遗物；与下一条互相独立。",
                               "On by default. Every Gujie character starts with it; independent from the toggle below.")),
                (Func<bool>?)null)
            .AddToggle(GuModSettings.RenDingZunzheKey, Txt(() => Pick("人定胜天·发给尊者角色", "RenDingShengTian for Zunzhe")),
                (IModSettingsValueBinding<bool>)(object)RenDingZunzheBinding,
                Txt(() => Pick("默认开。蛊界尊者（类名带 Zun／尊，如无极魔尊、幽魂魔尊、星宿仙尊）开局发这件初始遗物；与上一条互相独立，两条都关＝谁都不发。",
                               "On by default. Gujie Zunzhe (class name contains Zun) start with it; independent from the toggle above, both off = nobody gets it.")),
                (Func<bool>?)null)
            .AddIntSlider(GuModSettings.FullRelicPoolRateKey, Txt(() => Pick("全量遗物进池比例", "Full relic pool rate")),
                (IModSettingsValueBinding<int>)(object)FullRelicPoolRateBinding, 0, 100, 5,
                (Func<int, string>)(v => v + "%"), Txt(() => Pick("默认 100（全部进池）。数值越小池子越窄。", "Default 100 (all). Lower = narrower pool.")))
            // ★R957 三元问道·夕式「对 BOSS 的强化/削弱」：强化＝外壳额外层；削弱由人意岔写死为 9
            .AddIntSlider(GuModSettings.BossShellExtraKey, Txt(() => Pick("三元问道·尊者强化（外壳额外层）", "Three Paths: Zunzhe boss hardening (extra shell layers)")),
                (IModSettingsValueBinding<int>)(object)BossShellExtraBinding, 0, 99, 1,
                (Func<int, string>)(v => v <= 0 ? "关" : "+" + v + " 层"), Txt(() => Pick("默认 0＝关，尊者 BOSS 与原来完全一致。调高＝硬化外壳由 9 层变成 9+N；削弱那一半是人意岔的四重守护削到 9。",
                               "Default 0 = off (Zunzhe bosses unchanged). Higher = hardened shell 9+N, i.e. boss hardening; the weaken half is the Human branch cutting the four guards to 9.")));
    }

    // ── 第七章：无尽轮回（第270轮）──
    private static void BuildEndlessSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("无尽轮回", "Endless cycle")))
            .WithDescription(Txt(() => Pick("打通后进入无尽时，每层给什么。", "What each endless floor grants.")))
            .AddToggle("endless_enabled", Txt(() => Pick("无尽模式", "Endless mode")),
                (IModSettingsValueBinding<bool>)(object)EndlessBinding,
                Txt(() => Pick("关掉后不再进入无尽轮回。", "Off = no endless loop.")),
                (Func<bool>?)null)
            .AddIntSlider("endless_relic", Txt(() => Pick("每层遗物数", "Relics per floor")),
                (IModSettingsValueBinding<int>)(object)EndlessRelicBinding, 0, 30, 1,
                (Func<int, string>)(v => v + " 个"), Txt(() => Pick("默认 10。", "Default 10.")))
            .AddIntSlider("endless_card", Txt(() => Pick("每层卡牌数", "Cards per floor")),
                (IModSettingsValueBinding<int>)(object)EndlessCardBinding, 0, 30, 1,
                (Func<int, string>)(v => v + " 张"), Txt(() => Pick("默认 10。", "Default 10.")))
            .AddIntSlider("endless_xianyuan", Txt(() => Pick("每层仙元石", "Xian yuan stones per floor")),
                (IModSettingsValueBinding<int>)(object)EndlessXianYuanBinding, 0, 2000, 100,
                (Func<int, string>)(v => v.ToString(CultureInfo.InvariantCulture)), Txt(() => Pick("默认 100。", "Default 100.")))
            .AddIntSlider("endless_gold", Txt(() => Pick("每层金币", "Gold per floor")),
                (IModSettingsValueBinding<int>)(object)EndlessGoldBinding, 0, 20000, 1000,
                (Func<int, string>)(v => v.ToString(CultureInfo.InvariantCulture)), Txt(() => Pick("默认 1000。", "Default 1000.")));
    }

    // ── 第八章：古人助战（第190轮）──
    //   ⚠ 本页只放**总开关**。具体勾哪些角色／哪些怪物**不在这里**：
    //     RitsuLib 设置页塞不进几百个复选框，逐项勾选做在**选角色界面左侧的金色面板**上。
    private static void BuildGurenAssistSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(GurenAssistSectionTitle))
            .WithDescription(Txt(GurenAssistSectionDesc))
            .AddToggle("assist_select_panel", Txt(GurenAssistLabel),
                (IModSettingsValueBinding<bool>)(object)GurenAssistBinding, Txt(GurenAssistDesc), (Func<bool>?)null);
    }

    // ── 第九章：炼蛊（第197轮）──
    private static void BuildGuLianSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(GuLianSectionTitle))
            .WithDescription(Txt(GuLianSectionDesc))
            .AddToggle("gu_lian_enabled", Txt(GuLianLabel),
                (IModSettingsValueBinding<bool>)(object)GuLianBinding, Txt(GuLianDesc), (Func<bool>?)null);
    }

    // ── 第十章：万蛊大乱斗（R380，与「蛊界配置台」遗物面板同源）──
    private static void BuildMayhemSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("万蛊大乱斗", "Gu Mayhem")))
            .WithDescription(Txt(() => Pick(
                "独立 mod「GuMayhem」的模式参数。这里与「蛊界配置台」面板写的是同一份 user://gu_settings.json，\n" +
                "GuMayhem 启动时优先读这里的 mayhem_* 键，没有再回落它自己的 user://mayhem.json。\n" +
                "★ 蛊纹数量、能量、抽牌、乘区上限在**开局时**读取，改完要开新局（或重启）才生效。",
                "Mode settings for the standalone GuMayhem mod. Same keys as the in-game config panel.")))
            .AddToggle(GuModSettings.MayhemEnabledKey, Txt(() => Pick("★万蛊大乱斗模式", "★Gu Mayhem mode")),
                (IModSettingsValueBinding<bool>)(object)MayhemEnabledBinding,
                Txt(() => Pick("关掉＝不装蛊纹、不加能量抽牌、不缩圈。", "Off = no runes, no energy/draw bonus, no storm.")),
                (Func<bool>?)null)
            .AddChoice(GuModSettings.MayhemModeKey, Txt(() => Pick("档位", "Mode")),
                (IModSettingsValueBinding<string>)(object)MayhemModeBinding,
                new List<ModSettingsChoiceOption<string>>
                {
                    new("Mayhem", Txt(() => Pick("万蛊大乱斗（标准）", "Mayhem (standard)"))),
                    new("Wanxiang", Txt(() => Pick("万象大赛（60 血 / 不缩圈 / 天赋候选）", "Wanxiang (60 HP, no storm)"))),
                    new("Clone", Txt(() => Pick("克隆档（只出攻守 / 数值双份）", "Clone (atk+def only, doubled)"))),
                },
                Txt(() => Pick("万象大赛每 2 幕给一次天赋三候选（面板未接前自动取第一条）。",
                               "Wanxiang grants a 3-candidate talent every 2 acts.")),
                ModSettingsChoicePresentation.Stepper)
            .AddIntSlider(GuModSettings.MayhemRunesKey, Txt(() => Pick("每幕蛊纹数", "Runes per act")),
                (IModSettingsValueBinding<int>)(object)MayhemRunesBinding, 0, 6, 1,
                (Func<int, string>)(v => v + " 条"), Txt(() => Pick("默认 2。", "Default 2.")))
            .AddIntSlider(GuModSettings.MayhemEnergyKey, Txt(() => Pick("能量加成", "Energy bonus")),
                (IModSettingsValueBinding<int>)(object)MayhemEnergyBinding, -2, 4, 1,
                (Func<int, string>)(v => (v >= 0 ? "+" : "") + v), Txt(() => Pick("默认 +1（势道极契再 +1）。", "Default +1.")))
            .AddIntSlider(GuModSettings.MayhemDrawKey, Txt(() => Pick("抽牌加成", "Draw bonus")),
                (IModSettingsValueBinding<int>)(object)MayhemDrawBinding, -2, 4, 1,
                (Func<int, string>)(v => (v >= 0 ? "+" : "") + v), Txt(() => Pick("默认 +1。", "Default +1.")))
            .AddSlider(GuModSettings.MayhemMaxMultKey, Txt(() => Pick("乘区上限", "Multiplier cap")),
                (IModSettingsValueBinding<double>)(object)MayhemMaxMultBinding, 1.0, 10.0, 0.5,
                (Func<double, string>)(v => "x" + v.ToString("0.0#", CultureInfo.InvariantCulture)),
                Txt(() => Pick("伤害/格挡倍率硬上限，默认 x3.0。", "Hard cap, default x3.0.")))
            .AddSlider(GuModSettings.MayhemEnemyMultKey, Txt(() => Pick("敌方乘区下限", "Enemy multiplier floor")),
                (IModSettingsValueBinding<double>)(object)MayhemEnemyMultBinding, 0.05, 1.0, 0.05,
                (Func<double, string>)(v => "x" + v.ToString("0.00", CultureInfo.InvariantCulture)),
                Txt(() => Pick("厄道削敌方伤害的封顶，默认 0.30。", "Floor for enemy damage, default 0.30.")))
            .AddIntSlider(GuModSettings.MayhemWanxiangHpKey, Txt(() => Pick("万象大赛起始生命上限", "Wanxiang base HP")),
                (IModSettingsValueBinding<int>)(object)MayhemWanxiangHpBinding, 20, 200, 10,
                (Func<int, string>)(v => v + " 血"), Txt(() => Pick("仅万象大赛档生效，默认 60。", "Wanxiang only, default 60.")))
            .AddToggle(GuModSettings.MayhemSingleLineKey, Txt(() => Pick("单线地图", "Single-line map")),
                (IModSettingsValueBinding<bool>)(object)MayhemSingleLineBinding,
                Txt(() => Pick("开＝每幕换成一条主干，关＝原版随机分叉图。", "On = one main path per act.")),
                (Func<bool>?)null);
    }

    // ── 第十一章：能力牌遗物体系（R626，参考工坊 PowerRelics；与「蛊界配置台」面板同源）──
    // 溯源只留在本注释；玩家可见文案不出现外部模组名。
    private static void BuildPowerRelicsSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(Txt(() => Pick("能力牌遗物", "Ability Relics")))
            .WithDescription(Txt(() => Pick(
                "把原版能力牌（Power）改造成独立遗物，战斗开始自动施加升级后效果。\n" +
                "★ 默认关：关闭时不注册、不发放这批遗物；开启后需开新局或重启生效。\n" +
                "★ 与「蛊界配置台」遗物面板写的是同一份 user://gu_settings.json。",
                "Vanilla Power cards become standalone relics that apply upgraded effects each combat.\n" +
                "★ Off by default; when off, these relics are neither registered nor granted. Restart for changes to apply.")))
            .AddToggle(GuModSettings.PowerRelicsKey, Txt(() => Pick("★启用能力牌遗物体系", "★Enable Ability Relics")),
                (IModSettingsValueBinding<bool>)(object)PowerRelicsBinding,
                Txt(() => Pick("关掉＝这批能力牌遗物不进任何掉落池；开＝按角色归属发放。",
                               "Off = these relics are not added to any drop pool. On = granted by character affiliation.")),
                (Func<bool>?)null);
    }

    // ═══════════════ Binding 工厂（读→GuModSettings，写→SetValue 并落盘）═══════════════
    private static ModSettingsCallbackValueBinding<bool> BB(string key, bool def) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<bool>)(() => GuModSettings.GetBool(key, def)),
            (Action<bool>)(v => GuModSettings.SetValue(key, v ? "true" : "false")),
            new Action(Save));

    private static ModSettingsCallbackValueBinding<double> DD(string key, double def, double lo, double hi) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<double>)(() => GuModSettings.ClampDouble(GuModSettings.GetDouble(key, def), lo, hi)),
            (Action<double>)(v => GuModSettings.SetValue(key,
                GuModSettings.ClampDouble(v, lo, hi).ToString("0.###", CultureInfo.InvariantCulture))),
            new Action(Save));

    private static ModSettingsCallbackValueBinding<int> II(string key, int def, int lo, int hi) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<int>)(() => Math.Clamp(GuModSettings.GetInt(key, def), lo, hi)),
            (Action<int>)(v => GuModSettings.SetValue(key,
                Math.Clamp(v, lo, hi).ToString(CultureInfo.InvariantCulture))),
            new Action(Save));

    private static ModSettingsCallbackValueBinding<string> SS(string key, string def) =>
        new(ModId, DataKey, (SaveScope)0,
            (Func<string>)(() =>
            {
                string v = GuModSettings.GetValue(key);
                return string.IsNullOrWhiteSpace(v) ? def : v;
            }),
            (Action<string>)(v => GuModSettings.SetValue(key, v)),
            new Action(Save));

    // ── 读写桥：全部转发给 GuModSettings（旧 5 项）──
    private static bool ReadMonsterBuff() => GuModSettings.MonsterBuffMasterEnabled;
    private static void WriteMonsterBuff(bool value) => GuModSettings.MonsterBuffMasterEnabled = value;

    private static bool ReadZunzheAllMaps() => GuModSettings.ZunzheAllMaps;
    private static void WriteZunzheAllMaps(bool value) => GuModSettings.ZunzheAllMaps = value;

    private static bool ReadZunzheBoss() => GuModSettings.ZunzheBossEnabled;
    private static void WriteZunzheBoss(bool value) => GuModSettings.ZunzheBossEnabled = value;

    private static bool ReadGurenAssist() => GuModSettings.AssistSelectPanelEnabled;
    private static void WriteGurenAssist(bool value) => GuModSettings.AssistSelectPanelEnabled = value;

    private static bool ReadGuLian() => GuModSettings.GuLianEnabled;
    private static void WriteGuLian(bool value) => GuModSettings.GuLianEnabled = value;

    private static void Save()
    {
        try { GuModSettings.Save(); }
        catch (Exception e) { GD.PrintErr(LogTag + "保存失败: " + e.Message); }
    }

    // ── 文案（中英双语，按当前语言切换）──
    private static ModSettingsText Txt(Func<string> f) =>
        ModSettingsText.Dynamic(f, (IModSettingsBinding[])(object)new IModSettingsBinding[0]);

    private static string Sw(bool on) => on ? "开" : "关";

    private static string QimenPosText(string v) => v switch
    {
        "center" => "屏幕中央",
        "under_player" => "角色脚下",
        _ => "左上角",
    };

    private static string ScopeText(string v) => v switch
    {
        "mod_characters" => "所有模组角色",
        "all_characters" => "全部角色",
        "no_characters" => "关闭",
        _ => "仅蛊界角色",
    };

    private static string DeckScopeText(string v) => v switch
    {
        "mod_characters" => "所有模组角色",
        "all_characters" => "全部角色",
        "no_characters" => "关闭",
        _ => "内置名单",
    };

    private static bool IsChinese()
    {
        try { return string.Equals(LocManager.Instance?.Language, "zhs", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private static string Pick(string zh, string en) => IsChinese() ? zh : en;

    private static string TitleText() => Pick("蛊界转盘 · 模组配置", "Gu Wheel Mod Settings");

    private static string MonsterSectionTitle() => Pick("怪物增益", "Monster Buffs");

    private static string MonsterSectionDesc() => Pick(
        "关闭后，普通怪物回到原版《杀戮尖塔》，不再获得本模组的任何增益与特殊能力。\n" +
        "★ 进阶 11 及以上会强制开启，本开关失效。\n" +
        "★ 尊者的 BUFF 与机制不受本页任何开关影响。\n" +
        "多人模式下需确保所有人设置一致。",
        "When off, normal monsters revert to vanilla and gain none of this mod's buffs.\n" +
        "★ Ascension 11+ forces them back on.\n" +
        "★ Zunzhe buffs are never affected by this page.");

    private static string MonsterBuffLabel() => Pick("怪物增益总开关", "Enable monster buffs");

    private static string MonsterBuffDesc() => Pick(
        "关 = 原版杀戮尖塔怪物；开 = 怪物获得蛊界全部增益、属性与特殊能力。进阶 11 起强制开启。",
        "Off = vanilla monsters. On = monsters gain all Gu Wheel buffs. Forced on from Ascension 11.");

    private static string ZunzheSectionTitle() => Pick("尊者", "Zunzhe (Honored)");

    private static string ZunzheSectionDesc() => Pick(
        "尊者与本模组其他怪物是两套体系：其守护、锁血、道痕、劲大等机制恒定生效，不受上面怪物增益开关影响。",
        "Zunzhe use a separate system: their guard/lock/daohen mechanics always apply.");

    private static string ZunzheBossLabel() => Pick("尊者可作 BOSS 登场", "Zunzhe appear as bosses");

    private static string ZunzheBossDesc() => Pick(
        "开启后，尊者会作为 BOSS 出现在遭遇池中（默认开）。",
        "When on, Zunzhe can appear as bosses (default on).");

    private static string ZunzheAllMapsLabel() => Pick("所有地图都会遇到尊者 BOSS", "Zunzhe bosses on all maps");

    private static string ZunzheAllMapsDesc() => Pick(
        "关（默认）= 尊者只出现在蛊界地图自己的怪物池里；开 = 任何地图都可能遇到尊者 BOSS。",
        "Off (default) = Gu Wheel map pools only. On = any map can spawn Zunzhe bosses.");

    private static string GurenAssistSectionTitle() => Pick("古人助战", "Ancient Assist");

    private static string GurenAssistSectionDesc() => Pick(
        "「前有古人」仙道杀招会召唤一位古人替你代打。\n" +
        "★ 召唤数量不设上限 —— 打出几张就召唤几位。\n" +
        "★ 具体让哪些角色／怪物进入助战名单，不在本页勾选，而在**局内选角色界面**左侧的金色面板。\n" +
        "★ 本页只管那块面板出不出来；名单勾好会长期记住。",
        "The Xian Dao kill-move summons an ancient ally per card played, no cap.\n" +
        "Which entries may join the pool is ticked on the gold panel in character select.");

    private static string GurenAssistLabel() => Pick("在选角色界面显示助战名单面板", "Show the assist roster on character select");

    private static string GurenAssistDesc() => Pick(
        "开（默认）= 选角色界面左侧出现金色「古人助战名单」面板。关 = 隐藏该面板，退回随机助战。",
        "On (default) = the gold roster panel shows up. Off = hidden, random assist.");

    private static string GuLianSectionTitle() => Pick("炼蛊", "Gu Refining");

    private static string GuLianSectionDesc() => Pick(
        "以蛊炼蛊、以蛊炼地、以蛊炼天、以蛊炼人、以人炼蛊。\n" +
        "★ 六道炼法：合炼／逆炼／升炼／平炼／残炼／炼己。\n" +
        "★ 六道**都不消耗火堆篝火行动次数**。\n" +
        "★ 入口两处：火堆的「炼蛊」按钮、仙窍福地面板里的「炼蛊」按钮。",
        "Six refining arts: Fuse / Invert / Ascend / Level / Remnant / Self. None consume rest-site actions.");

    private static string GuLianLabel() => Pick("火堆与福地开启炼蛊六道", "Enable the six refining arts");

    private static string GuLianDesc() => Pick(
        "开 = 火堆出现「炼蛊」入口、仙窍福地可开炉；关 = 两处入口都收起，火堆回到原版。",
        "On = rest site shows the refining entry; off = both entries hidden.");
}
