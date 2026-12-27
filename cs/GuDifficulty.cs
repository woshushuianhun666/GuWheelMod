// ─────────────────────────────────────────────────────────────────────────────
//  进阶难度（Ascension）体系·等级判定中心（第 54 轮，2026-12-11）
//
//  背景：赛尔号模组把本体原生的 A1–A10 扩到 A1–A30（正交四轨道：掉落/敌人/经济/首领）。
//        本模组此前**完全没有难度扩展**（注意：GuAscension.cs 是「升仙·平衡三气」小游戏，
//        与本文件的 Ascension 完全无关，只是英文撞名，勿混）。
//
//  ── 为什么必须有这个类，而不直接用本体 API ──
//   本体 `AscensionLevel` 枚举只有 11 个成员（值 0~10）：
//        None, SwarmingElites, WearyTraveler, Poverty, TightBelt, AscendersBane,
//        Inflation, Scarcity, ToughEnemies, DeadlyEnemies, DoubleBoss
//   ⇒ A11 及以上**根本没有枚举值**，`AscensionManager.HasLevel(...)` 无法表达。
//   因此本体系一律用「读 int 等级 + 整数比较」，绝不碰枚举。
//
//  ★★ 唯一可靠入口：`IRunState.AscensionLevel` 是 **int**（RunState.cs:218）。
//     本体注释已说明 "may be modified by the GameMode, do not depend on this being
//     the standard ascension list" —— 正好为模组扩展留了余地。
//
//  ── 等级分配（我方口径，与赛尔号对齐但剔除不可做项）──
//    A01–A10  本体原生（无需实现，故本模组不接管，仅作为等级余量）
//    A11 怪物异能觉醒      —— 接 GuMonsterAbilityPatch 的概率旋钮
//    A12 药剂匮乏          —— 药水掉落率降档
//    A13 旧敌异化          —— 原生怪能力概率提升
//    A14 宿敌狂暴          —— 前三幕原生怪攻防强化
//    A15 劣质赏赐          —— 卡牌奖励稀有度贬抑
//    A16 空匮宝箱          —— 精英不掉遗物 + 宝箱为空
//    A17 未琢璞玉          —— 奖励无升级卡
//    A18 混沌沸腾          —— 原生怪能力概率再翻倍（与 A13 同时生效即 ×4）
//    A19 珍宝贬抑          —— 遗物稀有度重排
//    A20 双影双生          —— 每一幕两名首领（本体原生支持第二首领）
//    A21 蛊材高价          —— 商店遗物涨价（第 3 步）
//    A22 货架凋零          —— 商店不补货架（第 3 步）
//    A23 永生诅咒          —— 移除卡池里的升级卡（第 3 步，须配 CombatsSeen 递增）
//    A24 药瓶封量          —— 药剂上限锁死不可提升（第 3 步）
//    A25 残息难继          —— 先古只回已损生命的一半
//    A26 厄运缠身          —— 开局塞一张诅咒
//    A27 技艺退化          —— 跨幕降级已升级卡
//    A28 数值压制          —— 敌方血/攻按倍率放大（第 3 步，须先过尊者豁免闸）
//    A29 三界归寂          —— 第三首领（第 3 步最后做，须照抄赛尔号侧挂台账整包）
//    A30 终焉先手          —— 首领抢在玩家前先动一回合（第 3 步）
//
//  ★ R172（2026-12-15）拆槽记录：上限从 20 抬到 30，原 13/17/20 三处「一槽两项」
//    已拆成独立档位 —— 混沌沸腾 13⇒18、双影双生 18⇒20、技艺退化 17⇒27、
//    残息难继 20⇒25、厄运缠身 20⇒26。拆槽前 11~20 每档都有效果；拆槽后
//    ★R172 第 3 步已把这七项全部补齐 ⇒ **11~30 现已全部挂实功能，无空档**
//    （21 蛊材高价／22 货架凋零／23 永生诅咒／24 药瓶封量／28 数值压制／
//     29 三界归寂／30 终焉先手，本地化 LEVEL_21~LEVEL_30 共 40 键已进 pck）。
//    ⚠全部**未实机** ⇒ 实机验证必须逐项单独开，一次只勾一项。
//    改门槛时务必同步改本注释、常量表与 localization/zhs/ascension.json。
//
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 进阶难度判定中心。纯静态、无 Harmony 补丁 ⇒ 不需要登记 ModEntry 白名单。
/// 所有方法内部 try/catch，任何异常一律降级为「难度 0」，绝不让难度系统拖垮正常游玩。
/// </summary>
internal static class GuDifficulty
{
    /// <summary>本模组支持的最高进阶等级（上限解锁补丁会把它抬到这个值）。</summary>
    internal const int MaxLevel = 30;

    /// <summary>本体原生的最高等级。超过它才需要本模组的补丁介入。</summary>
    internal const int VanillaMax = 10;

    // ── 各难度项的门槛（集中在此，便于调档）──
    // ★ 取值范围必须是 11~MaxLevel（30）之内，否则玩家永远选不到该等级 ⇒ 该项永不触发。
    // ★★ R1086（2026-12-27）重整：档位**逐格对齐赛尔号原表 A11~A30 的机制顺序**，
    //    只把我方名称全部换掉（用户明令：进阶名称不得与赛尔号模组文本相同）。
    //    对照表（左侧=本档，右侧=赛尔号原表同号机制）：
    //     11 异种启窍 ← A11 怪物获得特殊能力        12 灵药枯竭 ← A12 药水掉落降档
    //     13 旧怨催生 ← A13 原生怪异能概率翻倍      14 蛊材腾贵 ← A14 商店遗物 +30%
    //     15 宿怨汹汹 ← A15 前三幕原生怪攻防强化    16 赏赐粗劣 ← A16 卡牌奖励稀有度贬抑
    //     17 箱箧多虚 ← A17 精英不掉遗物/空宝箱     18 璞玉难成 ← A18 奖励无升级卡
    //     19 双雄镇界 ← A19 每幕双首领              20 元石枯脉 ← A20 金币掉落降至 60%
    //     21 遗宝加征 ← A21 商店遗物涨价 +75        22 珍器蒙尘 ← A22 遗物稀有度下移
    //     23 残息难续 ← A23 首回合禁切精灵（映射：每回合少抽 4 张）  24 先贤薄泽 ← A24 先古只回半血
    //     25 开局缠咒 ← A25 开局塞诅咒              26 天恩渐薄 ← A26 战后掉落再降 40%
    //     27 道痕蚀退 ← A27 跨幕降级已升级卡        28 蛊气暴沸 ← A28 异能概率再翻倍
    //     29 三界同劫 ← A29 每幕三首领              30 终局抢机 ← A30 首回合敌方先手
    //   ★ 另四项**赛尔号原表没有**的我方机制改为「可选附加层」（GuModSettings.AscExtra* 控制，
    //     默认全开；关掉对老存档只减不加）：货架凋零(挂22)/永生诅咒(挂23)/药瓶封量(挂24)/数值压制(挂28)。
    internal const int LvMonsterAwaken   = 11;   // 异种启窍（怪物获得特殊能力）
    internal const int LvPotionScarce    = 12;   // 灵药枯竭（药水掉落降至 60%）
    internal const int LvNativeDoubled   = 13;   // 旧怨催生（原生怪异能概率翻倍）
    internal const int LvRelicMarkup     = 14;   // 蛊材腾贵（商店**我方**遗物价 +30%）
    internal const int LvNemesisRage     = 15;   // 宿怨汹汹（前三幕原生怪攻防强化）
    internal const int LvPoorRewards     = 16;   // 赏赐粗劣（卡牌奖励稀有度贬抑）
    internal const int LvEmptyChest      = 17;   // 箱箧多虚（精英不掉遗物 + 宝箱为空）
    internal const int LvNoUpgrade       = 18;   // 璞玉难成（奖励无升级卡）
    internal const int LvTwinBoss        = 19;   // 双雄镇界（每一幕两名首领）
    internal const int LvGoldDrought     = 20;   // 元石枯脉（战后金币降至 60%）
    internal const int LvRelicPriceHigh  = 21;   // 遗宝加征（本体遗物价 +75）
    internal const int LvRelicDebase     = 22;   // 珍器蒙尘（遗物稀有度下移）
    internal const int LvFirstTurnCurb   = 23;   // 残息难续（每回合抽牌 -4，保底 1 张）
    internal const int LvAncientHalf     = 24;   // 先贤薄泽（先古只回已损一半）
    internal const int LvStartingCurse   = 25;   // 开局缠咒（开局塞一张诅咒）
    internal const int LvGraceFade       = 26;   // 天恩渐薄（战后药水/遗物掉落再 -40%）
    internal const int LvSkillDecay      = 27;   // 道痕蚀退（跨幕降级已升级卡）
    internal const int LvChaosBoil       = 28;   // 蛊气暴沸（异能概率再翻倍）
    internal const int LvThreeRealms     = 29;   // 三界同劫（第三首领）
    internal const int LvFinalPreempt    = 30;   // 终局抢机（首领首回合先手）

    // ── 可选附加层（赛尔号原表没有的我方机制；判定一律再 && GuModSettings.AscExtra*）──
    internal const int LvShopWither      = 22;   // 货架凋零（附加于第 22 阶）
    internal const int LvEternalCurse    = 23;   // 永生诅咒（附加于第 23 阶）
    internal const int LvPotionSealed    = 24;   // 药瓶封量（附加于第 24 阶）
    internal const int LvStatCrush       = 28;   // 数值压制（附加于第 28 阶）


    /// <summary>
    /// 当前这局的进阶等级（int）。不在局内或取不到时返回 0。
    /// 这是全体系唯一的数值来源，其它一切判定都从它派生。
    /// </summary>
    internal static int Current()
    {
        try
        {
            return RunManager.Instance?.DebugOnlyGetState()?.AscensionLevel ?? 0;
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] 读取进阶等级失败，按 0 处理: " + ex.Message, 2);
            return 0;
        }
    }

    /// <summary>当前等级是否 ≥ level（整数比较，天然支持 A11+）。</summary>
    internal static bool Has(int level)
    {
        if (level <= 0) return true;
        return Current() >= level;
    }

    /// <summary>指定局是否 ≥ level（供钩子里已有 runState 时使用，省一次 RunManager 调用）。</summary>
    internal static bool Has(IRunState? runState, int level)
    {
        if (level <= 0) return true;
        try
        {
            return (runState?.AscensionLevel ?? 0) >= level;
        }
        catch { return false; }
    }

    /// <summary>
    /// 每幕应当有几个首领。本体原生只支持 1 或 2（第二首领设施齐全，无第三首领设施）。
    /// actIndex 从 0 开始：0=第一幕 … 3=第四幕（本体共 4 幕）。
    /// </summary>
    internal static int GetTargetBossCount(int actIndex)
    {
        return Has(LvTwinBoss) ? 2 : 1;
    }

    // ── 归属判定：区分"我方蛊界内容"与"本体原生内容" ──
    // 赛尔号用 namespace.StartsWith("seer") 或类名 StartsWith("Seer")；
    // 我方命名空间统一为 GuZhenRenWujiGuzhenrenChar，模组类一律以 Gu 开头。

    private const string OurNamespace = "GuZhenRenWujiGuzhenrenChar";

    /// <summary>是否我方蛊界的内容（按类型判定）。</summary>
    internal static bool IsOwn(Type? t)
    {
        if (t == null) return false;
        try
        {
            if (t.Namespace != null && t.Namespace.StartsWith(OurNamespace, StringComparison.Ordinal))
                return true;
            return t.Name.StartsWith("Gu", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <summary>是否我方蛊界的怪物。</summary>
    internal static bool IsOwnMonster(Creature? c)
    {
        try
        {
            var m = c?.Monster;
            return m != null && IsOwn(m.GetType());
        }
        catch { return false; }
    }

    /// <summary>是否本体原生怪物（A13/A15/A28 只作用于原生怪，与赛尔号一致）。</summary>
    internal static bool IsVanillaMonster(Creature? c)
    {
        try
        {
            if (c?.Monster == null) return false;
            return !IsOwn(c.Monster.GetType());
        }
        catch { return false; }
    }

    /// <summary>是否我方蛊界的遗物（A22 只贬抑原生遗物，我方遗物不受影响）。</summary>
    internal static bool IsOwnRelic(RelicModel? r)
    {
        try { return r != null && IsOwn(r.GetType()); }
        catch { return false; }
    }

    // ── 多人一致性：确定性掷骰 ──
    // 本体 Rng 无公开 Seed getter（私有 MegaRandom _random）⇒ 赛尔号那种
    // `(seed + floor*7919) % 100 < 30` 的写法无法照搬。
    // 这里改用「局内种子不可得时退化为按楼层+房间数哈希」，同样不消耗局内随机流，
    // 保证同一局同一位置的结果对全队一致（分歧只可能来自 floor/room 计数不同步，
    // 而这两个字段本身是同步的）。
    /// <summary>
    /// 确定性百分比判定：同一局、同一楼层、同一房间数、同一 salt 必然得到同一结果。
    /// 用于 A17 这类「房间生成期决定掉不掉」的项，避免多人各掷各的。
    /// </summary>
    internal static bool DeterministicChance(IRunState? runState, int salt, int percent)
    {
        try
        {
            if (percent <= 0) return false;
            if (percent >= 100) return true;
            int floor = runState?.TotalFloor ?? 0;
            int room = runState?.CurrentRoomCount ?? 0;
            int act = runState?.CurrentActIndex ?? 0;
            // 与赛尔号同构的线性同余混洗，只是把"局种子"换成可得的三个同步字段。
            long h = (long)floor * 7919L + (long)room * 6133L + (long)act * 3571L + (long)salt * 104729L;
            h = (h ^ (h >> 17)) * 2654435761L;   // Knuth 乘法散列
            int bucket = (int)(Math.Abs(h) % 100L);
            return bucket < percent;
        }
        catch { return false; }
    }
}