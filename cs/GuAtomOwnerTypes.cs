// 路线 B · R704 扩域：卡牌域 / Power 域的「我方类型清单」采集件。
//
// 口径（对齐遗物域 OwnRelicTypeNames）：
//   · 遗物域走手写表 + 自动抽绑；卡牌/Power 类分散在数十个文件，这里用程序集反射枚举本模组程序集
//     内 CardModel / PowerModel 的非抽象子类，按 Type.Name 去重排序，供生成层按类型建档；
//   · 开关关闭时返回空清单（供货给生成层的就是空清单，不建档）；
//   · Power 域按排除边界过滤：怪物元数据牌、道痕同步器族、规则型免疫/即死/锁定/复活，不进数值池。
//
// 诚实边界：本件只采集「类型名清单」，不判定在场/持有；在场白名单回填与数值 Hook 按域 Apply 留后续阶段。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>原子域我方类型清单采集（遗物域之外的卡牌 / Power·Buff·Debuff·场地）。</summary>
internal static class GuAtomOwnerTypes
{
    private const string CardModelBaseName = "CardModel";
    private const string PowerModelBaseName = "PowerModel";

    /// <summary>精确排除的 Power 类型名（怪物元数据 / 规则型免疫·即死·锁定·复活）。</summary>
    private static readonly HashSet<string> ExcludedPowerExact = new(StringComparer.Ordinal)
    {
        // 怪物道痕体系元数据牌（24 转白名单同口径）
        "GuMonsterRankPower", "GuMonsterDaoHenPower", "GuMonsterDaoHenHpPower", "GuTongShengPower",
        // 规则型：免疫 / 即死 / 锁定 / 复活轮回（不参与数值词条叠加）
        "GuDebuffImmunePower", "GuBurnImmunePower", "GuColdImmunePower", "GuSoulboundImmunePower",
        "GuZunzheInstantKillPower", "GuZunzheFinalLockPower", "GuZunzheKillPlayerCyclePower",
        // 规则型：复活 / 死亡免疫 / 死亡·抽牌触发自损（死亡规则钩子或事件触发，层数不可叠加）
        "GuPuniRevivePower", "HokDeathImmunePower", "GuAllGhostDeathPower",
        // 永生：AfterOstyLate 返 0 完全免疫失血，StackType=None 不叠层；外部仅判存在性，不读 Amount
        "GuYongShengPower",
        // 道痕机制件：专属说明 / 金打减伤与翻倍计数（道痕 int32 钳位链路，不可被原子叠层）
        "GuDaoHenExclusivePower", "GuDaoHenJinDaPower",
        // 事件触发件：格挡换上限 / 存在即生效标记 / 回合钩子（自身层数无数值语义）
        "GuYutianBlockPower", "GuFortuneBoostPower", "GuFortuneTurnPower",
        // Single 复核（2026-12-22 R712）：境界档位展示牌（无动作钩子，仅读当前档位注入描述）
        "GuLiuPaiTierPower",
        // Single 复核：触发转挂本体 Power / 卡牌调度 / 重放计数 / 免费牌规则（动作挂卡牌或转挂他牌，自身层数不进公式）
        "GuWakinVigorPower", "GuShiyangSnakeskinPower", "GuYinhuangReplayPower", "GuShiZhenCangPower",
        // Single 复核：回合节奏器 / 先手连动规则 / 开战战后清零锚点
        "GuZunzheFirstStrikePower", "GuShiXingAnchorPower",
        // Single 复核：首次出牌固定 +1 能量（固定值触发器，Amount 不参与系数公式）
        "GuShiTuoGaoPower",
        // 尊者被动复核：死亡/不死/复活屏障族（ShouldDie/ShouldStop/ShouldAllowHitting/AfterPreventingDeath，叠层改死亡判定）
        "GuBurningNirvanaPower", "GuImmortalEarthSarikaPower", "GuShadowBarrierPower",
        // 尊者被动复核：空壳阶段/计数器（Amount 仅被复活契约读取，自身无动作钩子）
        "GuPuniFormPhasePower", "GuPuniSpiritCounterPower",
        // 尊者被动复核：化身/相位调度族（BeforeFlush/BeforeCardPlayed/AfterCardPlayed 调度，非自身层数）
        "GuPuniSpiritIncarnationPower", "GuSoulsonChaosCounterPower", "GuSoulsonChaosIncarnationPower",
        // 尊者被动复核：死亡转移契约 / 清格挡规则 / 轮转转挂 Debuff / 闪避与冰甲同步锚点 / None 档位称号牌
        "GuElegyOvernightPower", "GuJusticeShieldKaiptePower", "GuReverseSoulPetefidePower",
        "GuEndArchangelPower", "GuIceArmorPower", "GuSeerSinPower",
        // 尊者被动复核第二批：三形态复活 / 空壳计数器 / 转挂力量 / 契约与四网计数锚点（自身层数不作可叠加系数）
        "GuMaerxiusiPower", "GuHellDragonBeastPower", "GuEatMoonPower",
        "GuNetherPactPower", "GuFourNetsPower",
        // 兜底扫描：命数复活资源 / 永恒护卫复活 / 怪物流派增伤减伤（怪物元数据同族）/ Hok 复活甲装备件
        "GuHardToKillPower", "GuZunzheEternalGuardPower",
        "GuMonsterLiuPaiBoostPower", "GuMonsterLiuPaiReducePower", "HokEquipPower",
        // R727P1 实读定型（2026-12-22）：尊者被动/事件钩子 —— 倍率来自私有 Data/常量/外部账本，不读自身 Amount
        "GuAvengerVanguardPower", "GuBloodRulePower", "GuGhostErosionLeopardLordPower",
        "GuHolyLightScarlettPower", "GuHolyWarRuiersiPower", "GuJiaYiDebtPower",
        "GuMotalianJudgementPower", "GuSoulBurningBeastPower", "GuStarAbyssPower",
        "GuTianDaoHuaShenPower", "GuTianDaoPower", "GuYulingKeliyaPower",
        // 反射/事件壳：暴击反弹本次伤害，Amount 全程未使用（反射量来自本次伤害 amount），叠层数无效果
        "GuGammaStarSoulPower",
        // 固定倍率壳：AfterOsty 按固定常量 0.4/×3 结算，系数不读 Amount；外部仅开场挂，无读取点
        "GuHeavenRulePower",
        // 计数器/流转层：while Amount>=3 自行流转抽牌/转意/转情，自身是中间账本层
        "GuNianPower", "GuYiPower",
        // 账本换算层：Amount 按 /3、/10 换算下发下游属性（念意情链 / 天意人意计数器），自身不进伤害/格挡/能量 Hook 公式
        "GuQingPower", "GuRenYiPower",
        // 档位/账本/阈值壳：Amount 仅作档位显示或阈值计数，不进伤害/能量/格挡公式
        "GuDaAiDoubleWatcherPower", "GuDaAiJiaShenPower", "GuShiXingAmplifyPower",
        "GuTianYiErosionPower", "GuTianYiPower", "GuWujiSearchInsightPower", "GuFallenPower",
        // 一次性事件/受击触发壳：受击后挂固定件即移除，自身层数无数值语义
        "GuBoLiGuPower", "GuMountainGodPower", "GuReturnToNaturePower", "GuShiJinGuPower",
        "GuXiShaPower", "GuXiaoHuoHouGuPower", "GuYiShiTongRenPower", "GuZhiFuGuPower",
        // 回合计时壳：Amount=剩余回合（Counter 递减/挨打移除），倍率固定 0.5 不读 Amount；通用倍率槽无对应位置
        "GuSeerSleepPower",
        // Seer 沉睡倍率壳：受击按 Amount×2 给对手挂 SeerSleepPower；下游计时壳已排除，自身是触发倍率换算，不进通用槽
        "GuSeerMuseRequiemPower",
        // 条件翻倍壳：Single 恒 1 层，Amount 不读；TryModifyPowerAmountReceived 在外部 Regen 层数>MaxHp 时 ×2，条件倍率来自外部账本
        "GuSenghaiRegenPower",
        // 纯空壳/未落地/死壳：无动作钩子、工程内无落地读取点或 0 引用
        "GuDaAiDoublePower", "GuDaAiSuppressPower", "GuJiPoPower", "GuShiMingTiePower",
        // 星阵专用账本：Amount 进 GuShiXingBridge.Array  SealPercent/补点亮枚数，星阵体系内结算，通用数值槽无对应位置
        "GuEndlessPower", "GuGalaxyPower",
        "GuEatAuroraPower", "GuFortuneSealPower", "GuSleeplessPower",
        // 未落地壳：仅 GuBody Give 层数，全工程无 GetPower 读取点，类体无动作钩子
        "GuHunPoCapPower", "GuNianTouCapPower",
        // 预留未落地壳：倍率/翻倍逻辑未接线，类体无钩子、全工程无 Amount 读取点；将来落地倍率逻辑时放回
        "GuXiuWeiRatePower", "GuYuanShiDoublePower",
        // 出牌次数/耗能/变换特权规则壳：ModifyCardPlayCount 判牌型作废或多打、耗能 -1、手牌 Transform；
        // 取值来自私有 Data/常量/转数静态函数，不读自身 Amount，通用数值池无对应槽
        "GuDragonMajestyPower", "GuStormGoddessStiyaPower",
        "GuXiaoyaoMindPower", "GuYanhuangBurnPower",
        // 命中/闪避/暴击专用换算层：Amount 进专用换算公式，通用数值池无对应槽；
        // 将来立项命中/闪避专用槽时再从本清单放回
        "GuAccuracyPower", "GuCriticalStrikePower", "GuDodgePower",
        // Hok 独立管线状态件：Amount 经 HokApi.Stack 进 HokDamagePipeline/HokCombatHooks 结算，
        // 不走本体 Hook 叠加通路；误挂通用加法/乘法槽会双算，将来接 Hok 专用槽时再放回
        "HokArmorBreakPower", "HokBleedPower", "HokChainPower", "HokSlowPower",
    };

    /// <summary>排除基类名（派生链整体排除）。</summary>
    private static readonly HashSet<string> ExcludedPowerBase = new(StringComparer.Ordinal)
    {
        "GuDaoHenPowerBase", "GuDaoHenBuffPowerBase", "GuElementPowerBase",
        // R727 补三族：怪物特殊能力壳 / 罪孽档位壳 / 禁牌规则壳（Single 恒 1 层，不参与数值词条叠加）
        "GuMonsterAbilityPowerBase", "GuSeerSinTierPowerBase", "GuWujiSearchPowerBase",
    };

    /// <summary>
    /// 精确排除的卡牌类型名：战斗内生成/衍生牌，非构筑卡组，不配玩家词条。
    /// R728 卡牌域摸底实读：9 张 CardRarity.Token 蜜饵产物牌（make op 生成到手）+
    /// 2 张 op/Power 衍生牌（名帖回响延迟伤害牌、执念快照恢复牌）。
    /// 9 张无极搜索卡（GuWujiSearch1~9Card）：抽象基类 GuWujiSearchCardBase 只覆写 Tier 整数，
    /// OnPlay 挂已排除的 GuWujiSearchInsightPower，费用固定 1、Skill/Self，类体无数值落点，纯规则档位壳，
    /// 一并并入排除集。IsExcludedCard 只查 Exact 不查基类链，故九张子类全名逐条入列。
    /// </summary>
    private static readonly HashSet<string> ExcludedCardExact = new(StringComparer.Ordinal)
    {
        // 食道蜜饵产物牌（CardRarity.Token，不进卡池，战斗内 make 生成）
        "GuShiXiangCaoEr", "GuShiQiaoEr", "GuShiMeiEr", "GuShiQiEr", "GuShiMianEr",
        "GuShiXieEr", "GuShiShuangSeEr", "GuShiSanQiuEr", "GuShiBaFeiEr",
        // 衍生牌：名帖·回响（延迟伤害结算牌）/ 执念（留意快照恢复牌）
        "GuShiMingTieEchoCard", "GuZhiZhiNianCard",
        // 无极搜索 1~9（规则档位壳，无数值落点）
        "GuWujiSearch1Card", "GuWujiSearch2Card", "GuWujiSearch3Card", "GuWujiSearch4Card",
        "GuWujiSearch5Card", "GuWujiSearch6Card", "GuWujiSearch7Card", "GuWujiSearch8Card",
        "GuWujiSearch9Card",
    };

    /// <summary>我方卡牌类型名清单（Type.Name，去重排序）；开关关返回空。</summary>
    internal static IReadOnlyList<string> OwnCardTypeNames()
    {
        if (!GuModSettings.AtomCardEnabled) return System.Array.Empty<string>();
        return Collect(CardModelBaseName, IsExcludedCard);
    }

    /// <summary>我方 Power / Buff / Debuff / 场地类型名清单（Type.Name，去重排序）；开关关返回空。</summary>
    internal static IReadOnlyList<string> OwnPowerTypeNames()
    {
        if (!GuModSettings.AtomPowerEnabled) return System.Array.Empty<string>();
        return Collect(PowerModelBaseName, IsExcludedPower);
    }

    private delegate bool PowerFilter(Type type);

    private static List<string> Collect(string baseName, PowerFilter? exclude)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            Type[] types;
            try { types = Assembly.GetExecutingAssembly().GetTypes(); }
            catch (ReflectionTypeLoadException rtl) { types = rtl.Types.Where(t => t is not null).Cast<Type>().ToArray(); }

            foreach (var t in types)
            {
                if (t is null || t.IsAbstract || t.IsInterface) continue;
                if (!IsSubclassOfBase(t, baseName)) continue;
                if (exclude is not null && exclude(t)) continue;
                set.Add(t.Name);
            }
        }
        catch (Exception e)
        {
            Godot.GD.PrintErr("[原子类型采集] 枚举类型失败（回退空清单，不影响本体链）: " + e.Message);
        }
        var list = new List<string>(set);
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    private static bool IsExcludedPower(Type t)
    {
        if (ExcludedPowerExact.Contains(t.Name)) return true;
        foreach (var baseName in ExcludedPowerBase)
        {
            if (IsSubclassOfBase(t, baseName)) return true;
        }
        return false;
    }

    private static bool IsExcludedCard(Type t)
    {
        return ExcludedCardExact.Contains(t.Name);
    }

    /// <summary>沿基类链判断是否派生自指定基类名（不依赖命名空间 using）。</summary>
    private static bool IsSubclassOfBase(Type t, string baseName)
    {
        var cur = t.BaseType;
        while (cur is not null)
        {
            if (cur.Name == baseName) return true;
            cur = cur.BaseType;
        }
        return false;
    }
}
