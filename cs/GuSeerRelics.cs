// R363 后 · 第二批：赛尔号可复刻遗物（蛊真人命名，机制复刻自 seer 模组研究清单 S1 候选）。
//
// 【落点】现役 guwheelmod；RelicModel 子类由本体 ModelDb 自动扫描收录，无需手动 Inject。
// 【触发】战斗触发统一在 GuSeerRelicHooks.cs 分派；受击一次性 Power 在 GuSeerRelicPowers.cs。
// 【口径】数值按我方已验证命令/Power 重定，不照搬赛尔反编译 Unknown；机制方向对应 S1 候选。
// 【图标】IconBaseName 对齐 slug；本轮图标待补，缺图走本体占位（不黑屏）。
#nullable enable
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

// ── 开战系（BeforeCombatStart）─────────────────────────────────────────────

/// <summary>1. 裂易蛊（金道·七转）：开战全体敌人 3 层易伤，自身 +3 力量。复刻「加格」。</summary>
public sealed class GuLieYiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_lieyi_relic";
}

/// <summary>2. 蚀力蛊（力道·六转）：开战全体敌人力量 -2。复刻「小蛛」。</summary>
public sealed class GuShiLiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_shili_relic";
}

/// <summary>3. 淬血蛊（血道·六转）：开战生命低于半血时回复 8。复刻「加格尔」。</summary>
public sealed class GuCuiXueGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_cuixue_relic";
}

/// <summary>4. 初障蛊（律道·六转）：开战自身 9 格挡。复刻「初盾壁垒」。</summary>
public sealed class GuChuZhangGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_chuzhang_relic";
}

/// <summary>5. 棘皮蛊（毒道·七转）：开战自身 +3 荆棘。复刻「仙人球」。</summary>
public sealed class GuJiPiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_jipi_relic";
}

// ── 回合末系（AfterSideTurnEnd）──────────────────────────────────────────

/// <summary>6. 循甲蛊（金道·六转）：回合末自身 4 格挡。复刻「卡尔玛/波戈」周期格挡。</summary>
public sealed class GuXunJiaGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_xunjia_relic";
}

// ── 体力值变化系（R943 起由 GuSeerHpChangedPatch 直接结算，每次）────────────

/// <summary>7. 蛰肤蛊（水道·六转）：体力值变化时得 10 格挡（每次）。复刻「鳗鳗军团」。</summary>
public sealed class GuZhiFuGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_zhifu_relic";
}

/// <summary>8. 搏力蛊（力道·七转）：体力值变化时 +2 力量（每次）。复刻「摩托托」。</summary>
public sealed class GuBoLiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_boli_relic";
}

/// <summary>9. 拾金蛊（人道·六转）：体力值变化时得 8 金币（每次）。复刻「小洁」。</summary>
public sealed class GuShiJinGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_shijin_relic";
}

// ── 获得遗物时（RelicCmd.Obtain）─────────────────────────────────────────

/// <summary>10. 圆命蛊（人道·七转）：每获得 1 件遗物，生命上限 +6 并回满 6。复刻「团·圆」。</summary>
public sealed class GuYuanMingGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_yuanming_relic";
}

// ── 第三批（R371）：S1 新 6 件 + S2 可落地 5 件 ─────────────────────────

/// <summary>11. 金刚蛊（金道·六转）：回合结束时若无格挡，获得 6 格挡。复刻「奥利哈钢」。</summary>
public sealed class GuGangJingGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_gangjing_gu_relic";
}

/// <summary>12. 波比蛊（力道·六转）：回合结束时格挡低于 8，全体敌人力量 -2。复刻「波比」。</summary>
public sealed class GuBoBiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_bobi_gu_relic";
}

/// <summary>13. 波戈蛊（金道·六转）：回合结束时格挡低于 8，获得 6 格挡。复刻「波戈」。</summary>
public sealed class GuBoGeGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_boge_gu_relic";
}

/// <summary>14. 晶岩蛊（土道·六转）：回合结束时格挡在 5~10 之间，全体敌人虚弱 1。复刻「晶岩虫」。</summary>
public sealed class GuJingYanChongGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_jingyanchong_gu_relic";
}

/// <summary>15. 魔狮蛊（血道·七转）：获得时生命上限 +10；战斗中受到的伤害 +25%。复刻「魔狮迪露」。</summary>
public sealed class GuMoShiDiLuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_moshidilu_relic";
}

/// <summary>16. 火猴蛊（火道·六转）：体力值变化后力量 +1（每次）。复刻「小火猴」。</summary>
public sealed class GuXiaoHuoHouGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_xiaohuohou_gu_relic";
}

/// <summary>17. 杰里蛊（金道·六转）：回合开始格挡低于 8 得 6 格挡，否则自身力量 -1。复刻「杰里」。</summary>
public sealed class GuJieLiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_jieli_gu_relic";
}

/// <summary>18. 卡桑蛊（土道·七转）：开战全体敌人全属性 -1。复刻「卡桑」。</summary>
public sealed class GuKaSangGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_kasang_gu_relic";
}

/// <summary>19. 昆仑蛊（剑道·七转）：开战 8 点伤害随机分摊全体敌人；敌人 &gt;3 时翻倍。复刻「昆仑」。</summary>
public sealed class GuKunLunGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_kunlun_gu_relic";
}

/// <summary>20. 玛尔蛊（力道·六转）：无属性增益的敌人造成的攻击伤害 -15%。复刻「玛尔」。</summary>
public sealed class GuMaErGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_maer_gu_relic";
}

/// <summary>21. 三角蛊（暗道·七转）：开战自身全属性 +1；回合开始自身全属性 -1。复刻「黑暗三角兽」。</summary>
public sealed class GuSanJiaoShouGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_sanjiaoshou_gu_relic";
}


// ══ R660 第四批 6 件（原 GuSeerRelics3/Hooks3，2026-12-22 并入，防并行清理误收）══
// ── 回合末系（AfterSideTurnEnd，见 GuSeerRelicHooks3.AfterSideTurnEnd）────────

/// <summary>22. 渡魂蛊（魂道·六转）：回合结束时，敌人每有 1 种增益效果，回复 3 点生命。复刻「苏亚雷斯」。</summary>
public sealed class GuDuHunGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_dao_hen_relic";
}

/// <summary>23. 夺势蛊（力道·七转）：回合结束时，每个意图为攻击的敌人力量 -2，自身力量 +2×N。复刻「杰拉德」。</summary>
public sealed class GuDuoShiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_element_bonus_relic";
}

// ── 回合开始系（AfterSideTurnStart）────────────────────────────────────────

/// <summary>
/// 24. 清辉蛊（光道·七转）：回合开始时消除所有敌人的属性提升（力量/防御/命中/速度的正层），
///     每消除 1 级自身获得 3 点格挡。复刻「天河神将」。
/// </summary>
public sealed class GuQingHuiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_element_seal_relic";
}

// ── 抽牌数系（ModifyHandDraw）─────────────────────────────────────────────

/// <summary>25. 微焰蛊（炎道·六转）：回合开始时若你的生命低于所有敌人，本回合多抽 1 张。复刻「弱火微光」。</summary>
public sealed class GuWeiYanGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_kong_qiao_relic";
}

// ── 能量系（ModifyEnergyGain）─────────────────────────────────────────────

/// <summary>26. 聚气蛊（气道·六转）：每回合首次获得能量时，多获得 1 点。复刻「佩尔之心」。</summary>
public sealed class GuJuQiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_qi_men_relic";
}

// ── 获得时 + 进房系（RelicCmd.Obtain / AfterRoomEntered）─────────────────

/// <summary>
/// 27. 复生琥珀蛊（运道·六转）：拾起时把当前生命调整为最大生命的 60%；
///     之后每进入一个房间回复 5 点生命。复刻「涅奥的复苏琥珀」。
/// </summary>
public sealed class GuFuShengHuPoGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_manual_relic";
}
