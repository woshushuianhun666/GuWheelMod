// R341 · 十六件仙蛊/杀招复刻遗物（2026-12-18 定稿配对表 16 机制）。
//
// 【落点】现役 guwheelmod；RelicModel 子类由本体 ModelDb 自动扫描收录，无需手动 Inject
//   （手动 Inject 会 DuplicateModelException，见 GuRelicRegisterPatch 注释）。
// 【触发】各件战斗触发统一在 GuXianGuRelicHooks.cs 的 Hook 补丁 / 自建 Power 里按持有判定分派；
//   本文件只做「遗物凭据 + 稀有度 + 图标名 + 计数展示」，与既有 GuXianJiYangShouRelic 同风格。
// 【数值】取自定稿表「主选现有效果」，机制方向以 CSV「对接钩子」为准；差异化避让项见交接单。
// 【图标】IconBaseName 对齐卡图 slug，图导入 pck 后回退 images/relics/<name>.png；缺图走本体占位。
#nullable enable
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

// ── 开场系（BeforeCombatStart）─────────────────────────────────────────────

/// <summary>1. 万我大手印（力道·七转）：开战全体敌人 10 伤害，玩家 +2 力量。</summary>
public sealed class GuWanWoDaShouYinRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gujie_sz_154_relic";
}

/// <summary>2. 君子如竹（律道·六转）：开战玩家 11 格挡、4 荆棘。</summary>
public sealed class GuJunZiRuZhuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gujie_sz_340_relic";
}

/// <summary>5. 量变蛊（律道·八转）：开战按牌组同名牌重复数给力量。</summary>
public sealed class GuLiangBianGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_tc_liangbian_relic";
}

/// <summary>10. 七杀虹光（金道·七转）：开战全体敌人 3 层易伤（附带 12 伤害）。</summary>
public sealed class GuQiShaHongGuangRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gujie_sz_213_relic";
}

/// <summary>11. 众生皆苦（土道·七转）：开战全体敌人 1 层虚弱，玩家 5 格挡。</summary>
public sealed class GuZhongShengJieKuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gujie_sz_262_relic";
}

/// <summary>12. 妇人心蛊（毒道·六转）：开战全体敌人 4 层中毒。</summary>
public sealed class GuFuRenXinGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_tc_furenxin_relic";
}

// ── 回合末系（AfterSideTurnEnd）──────────────────────────────────────────

/// <summary>3. 防备蛊（律道·七转）：回合末自身格挡低于阈值时，全体敌人力量 -2。</summary>
public sealed class GuFangBeiGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_tc_fangbei_relic";
}

/// <summary>6. 金钟图腾（金道·八转）：回合末格挡低于阈值时补到保底格挡。</summary>
public sealed class GuJinZhongTuTengRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gujie_sz_071_relic";
}

/// <summary>8. 分明图（智道·七转）：回合末按手牌数给格挡。</summary>
public sealed class GuFenMingTuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gujie_sz_274_relic";
}

/// <summary>9. 一剑纵横（剑道·七转）：回合末持盾招架，反刺随机存活敌人。</summary>
public sealed class GuYiJianZongHengRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gujie_sz_253_relic";
}

// ── 受击系（AfterDamageReceived / ModifyDamage）───────────────────────────

/// <summary>4. 一视同仁（律道·七转）：体力值变化时抽 2 张牌（每次，R956 起）。</summary>
public sealed class GuYiShiTongRenRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gujie_sz_254_relic";
}

/// <summary>7. 溪纱（水道·七转）：体力值变化时得 8 格挡（每次，R956 起）。</summary>
public sealed class GuXiShaRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gujie_sz_327_relic";
}

/// <summary>16. 鼎力（力道·六转）：受到攻击伤害固定 -3（常驻阈值减伤）。</summary>
public sealed class GuDingLiRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_tc_dinglixiangu_relic";
}

// ── 击杀 / 战后 / 获得 ───────────────────────────────────────────────────

/// <summary>13. 起死回生蛊（人道·七转）：击杀敌人后玩家回血 6。</summary>
public sealed class GuQiSiHuiShenGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_tc_qisihuishenggu_relic";
}

/// <summary>14. 财富蛊（人道·六转）：战后按本场击杀折算金币。</summary>
public sealed class GuCaiFuGuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_tc_caifugu_relic";
}

/// <summary>15. 血脉蛊（血道·六转）：获得时生命上限 +12 并回满。</summary>
public sealed class GuXueMai2GuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;
    protected override string IconBaseName => "gu_tc_xuemai2_relic";
}
