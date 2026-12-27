// 全属性加成 / 永久增伤 / 固定减伤（2026-11-28 用户需求：参考赛尔号模组同类机制实装）。
//
// 【参考对象】赛尔号 seer v5.2.0（工坊 3748337761），只借思路，代码全部自研、美术一张未用。
//   赛尔号原始事实（源码级核对，见 sts2mod\工作笔记-属性加成与怪物强化.md §一）：
//     · 「全属性加成」不是单一 Power，而是 SeerSteelJawSharkMonster.ApplyAllAttributeBuffs 里
//       对 StrengthPower / SeerDefensePower / SeerAccuracyPower / SeerSpeedPower 四连
//       PowerCmd.Apply<T>(ctx, creature, 2m, creature, null)，数值直接作 amount 传，负值即减属性。
//     · 永久增伤 SeerPermanentDamageBoostPower：ModifyDamageMultiplicative 判 dealer==Owner，
//       返回 1 + Amount/100；永久减伤对称判 target==Owner 返回 1 - Amount/100（**源码未 clamp**）。
//     · 固定减伤 SeerFlatDamageReductionPower 走 ModifyDamageAdditive，返回 -Math.Min(层数, 伤害)
//       —— 这个 Min 是防「减穿成负伤害」的关键，我们照这个思路自己写。
//     · 跨战斗永久靠 RunSavedData 存档 + BeforeCombatStart 补丁每场重挂，Power 本身只管本场。
//
// 【★2026-11-29 更正：四属性已改为真 BUFF，不再是语义映射】
//   上一版把「命中→百分比增伤、速度→固定减伤」当四属性，用户已否决。
//   现在四连是四项各自的真效果，实现见 GuAttributeRealPowers.cs：
//     力量 → 本体 StrengthPower（赛尔号自己也没造类，直接用它）
//     防御 → GuDefensePower     每层受伤 -1 点（ModifyHpLostBeforeOsty，格挡之后再扣）
//     命中 → GuAccuracyPower    正层每层 +10% 暴击；负层每层给攻击目标 +5% 闪避
//     速度 → GuSpeedPower       玩家多抽再弃半数；怪物按最大生命 5%/层拿格挡；负层给对方
//   ⚠ 本文件里的 GuDamageBoostPower（永久增伤）与 GuFlatReducePower（硬甲）**保留不动**：
//     它们是仙元石永久成长通道，与四属性是两套独立机制，不再充当四属性的替身。
//
// 【注册】本体 ModelDb.AllAbstractModelSubtypes 自动扫描模组程序集里的 PowerModel 子类，
//   不需要任何特性、不需要手动 Inject（手动会 DuplicateModelException）。
//   赛尔号那套 [RegisterPower(Inherit=true)] 是 RitsuLib 的机制，本模组没装 RitsuLib，别照抄。
#nullable enable
using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 永久增伤：每层使自己造成的攻击伤害 +2%（加算叠加成百分比，再进乘区），总加成上限 +200%（100 层封顶）。
/// 层数记在仙元石遗物上，每场战斗开始重新发放（见 GuXianLottery.ApplyAtCombatStart）。
///
/// 与既有 GuWeiLiPower（威力，层数=倍数，整体乘）区分：这里是**百分比递增**，1 层只 +2%，
/// 两者同时存在时各自进乘区连乘，符合本体「加算先求和、乘区逐个连乘」的伤害管线。
/// </summary>
public sealed class GuDamageBoostPower : PowerModel
{
    /// <summary>每层增伤比例（2%），与 GuDamageReducePower.PerStack 对称。</summary>
    internal const decimal PerStack = 0.02m;

    /// <summary>增伤总上限（+200%）。超过只涨层数不再涨有效加成，防止数值溢出。</summary>
    internal const decimal MaxBoost = 2.00m;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        // 增伤判「来源是自己」（减伤才判 target）——赛尔号 SeerPermanentDamageBoostPower 同序
        if (dealer != Owner) return 1m;

        // 只加成为「有威力的攻击」，与本体 StrengthPower / AccuracyPower 的口径一致，
        // 不给中毒、反伤、自伤这类 Unpowered 伤害加成。
        if (!props.IsPoweredAttack()) return 1m;

        int stacks = (int)Amount;
        if (stacks <= 0) return 1m;

        decimal boost = stacks * PerStack;
        if (boost > MaxBoost) boost = MaxBoost;
        return 1m + boost;
    }
}

/// <summary>
/// 固定减伤（对应赛尔号的「防御」属性）：每层使自己受到的每次伤害减少 1 点，
/// 走加算区，且减免量不超过本次伤害本身 —— 永远不会把伤害减成负数。
/// 允许负层数：负层即「破防」，每层使受到的伤害 +1 点（对齐赛尔号传 -2m 减属性的用法）。
/// </summary>
public sealed class GuFlatReducePower : PowerModel
{
    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>正层是增益、负层是减益，图标与描述随之切换（本体 StrengthPower 同思路）。</summary>
    public override PowerType Type => Amount < 0m ? PowerType.Debuff : PowerType.Buff;

    /// <summary>允许负层：这是「减属性」能落地的前提（PowerModel.cs:237 默认 false）。</summary>
    public override bool AllowNegative => true;

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Owner) return 0m;

        decimal stacks = Amount;
        if (stacks == 0m) return 0m;

        // 正层减免：★ Min 防减穿（赛尔号 SeerFlatDamageReductionPower 的关键一行）
        if (stacks > 0m) return -Math.Min(stacks, amount);

        // 负层破防：直接加算增伤，不设上限（层数由施加方控制）
        return -stacks;
    }
}

/// <summary>
/// 「全属性加成」工具：一次给目标叠加四项属性，照赛尔号 ApplyAllAttributeBuffs 的四连 Apply 手法。
/// 四项 = 力量 / 防御 / 命中 / 速度，全部是真 BUFF（见 GuAttributeRealPowers.cs）。
/// 传负数即全属性下降：力量本体允许负层；防御转破防；命中转「给对手加闪避」；速度转「给对方多抽/格挡」。
/// </summary>
internal static class GuAttributeBoost
{
    /// <summary>四项属性的中文名，供日志与文案复用（顺序与 ApplyAllAsync 严格一致）。</summary>
    internal static readonly string[] Names = { "力量", "防御", "命中", "速度" };

    /// <summary>
    /// 给单个目标叠加 n 层全属性。
    /// 用 silent=true：四连 Apply 若都播特效会刷屏，且怪物强化意图自带 buff 动画。
    /// </summary>
    internal static async Task ApplyAllAsync(Creature c, decimal n, Creature? applier = null,
        PlayerChoiceContext? ctx = null)
    {
        if (c is null || !c.IsAlive || n == 0m) return;
        ctx ??= new ThrowingPlayerChoiceContext();
        applier ??= c;

        try
        {
            // 顺序与赛尔号 SeerSteelJawSharkMonster.ApplyAllAttributeBuffs 严格一致
            // 力量：本体 StrengthPower（AllowNegative=true，负值即减力量）
            await PowerCmd.Apply<StrengthPower>(ctx, c, n, applier, null, true);
            // 防御：每层受伤 -1 点，负层破防
            await PowerCmd.Apply<GuDefensePower>(ctx, c, n, applier, null, true);
            // 命中：正层给暴击、负层给对手闪避（载体由 GuAccuracyPower 自己挂）
            await PowerCmd.Apply<GuAccuracyPower>(ctx, c, n, applier, null, true);
            // 速度：多抽弃半 / 怪物格挡，负层给对方
            await PowerCmd.Apply<GuSpeedPower>(ctx, c, n, applier, null, true);

            // ★R675：记一笔「这四层是我们给的」，之后被摘/降层由 GuMonsterBuffGuard 补回
            if (c.IsMonster) GuMonsterBuffGuard.RememberAttributes(c, n);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界全属性] 加成失败: " + e.Message);
        }
    }

    /// <summary>给一组目标逐个叠加（怪物群体强化用）。</summary>
    /// <remarks>
    /// 2026-11-29 优化（借鉴赛尔号 SeerPuniMonster.decompiled.cs:615 的 `.ToList()` 快照）：
    /// 四连 `PowerCmd.Apply` 是 await 的，期间目标可能死亡 / 被移出战斗，
    /// 直接 foreach 传入的活集合会「集合已被修改」抛异常或漏掉后续目标。
    /// 先 ToList 固化名单，再逐个施加；单体方法内已有 IsAlive 判活，死掉的自然跳过。
    /// **目标只应来自战斗内集合**（CombatState.GetOpponentsOf / GetTeammatesOf / HittableEnemies），
    /// 不要传 ModelDb 的全量模型 —— 那是规范模型不是活体，且枚举开销极大。
    /// </remarks>
    internal static async Task ApplyAllAsync(System.Collections.Generic.IEnumerable<Creature> targets,
        decimal n, Creature? applier = null, PlayerChoiceContext? ctx = null)
    {
        if (targets is null || n == 0m) return;
        foreach (var c in targets.ToList())
            await ApplyAllAsync(c, n, applier, ctx);
    }
}