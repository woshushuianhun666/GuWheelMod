// 流派境界 BUFF（2026-11-29 用户需求）
//
// ── 设计依据 ──
//   赛尔号 SeerPermanentDamageReductionPower / SeerPermanentDamageBoostPower 的源码口径（子代理核实）：
//     · 都走 **ModifyDamageMultiplicative**（不是 Additive）
//     · 减伤判 target==Owner 返回 1 - Amount/100；增伤判 dealer==Owner 返回 1 + Amount/100
//     · 前面都加 `if (!IsPoweredAttack(props)) return 1m;` —— 只作用于"招式类攻击"，
//       绕开反伤/中毒/直伤这类非攻击伤害
//     · **源码无 clamp / 上限**，上限靠施加方的档位设计控制
//     · ShouldPowerBeRemovedAfterOwnerDeath() => !Owner.IsEnemy（怪物持有时常驻）
//   我方沿用同一口径：Amount 的单位就是「百分点」，10 层 = 10%。
//   ⇒ 赛尔号的"层数"语义与我方原来的 GuDamageReducePower（每层 2%）不同，
//     故**新建三个类**，不动既有 GuDamageReducePower / GuDamageBoostPower
//     （它们是仙元抽奖的独立成长通道，混用会让数值翻倍）。
//
// ── 三个类 ──
//   GuLiuPaiReducePower        玩家流派境界永久减伤（10/20/30/50/75/80/100，无上限钳位）
//   GuMonsterLiuPaiReducePower 怪物流派境界永久减伤（同上，但施加时钳到 80%）
//   GuMonsterLiuPaiBoostPower  怪物流派境界永久增伤
//
// ── 注册 ──
//   本体 ModelDb.AllAbstractModelSubtypes 自动扫描模组程序集里的 PowerModel 子类，
//   不需要特性、不需要手动 Inject（手动会 DuplicateModelException）。
#nullable enable
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 玩家「流派境界」永久减伤：每层 = 受到攻击伤害减少 1 个百分点。
/// 档位由 <see cref="GuLiuPai"/> 决定（10/20/30/50/75/80/100），
/// 每场战斗开始由 <see cref="GuLiuPaiBuffPatch"/> 按当前最高道痕重新挂上。
/// </summary>
public sealed class GuLiuPaiReducePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        // 减伤判「被打的是自己」（增伤才判 dealer）——赛尔号同序
        if (target != Owner) return 1m;

        // 只吃招式类攻击；中毒/反伤等非攻击伤害不减（否则会变成全能免疫）
        if (!props.IsPoweredAttack()) return 1m;

        int pct = (int)Amount;
        if (pct <= 0) return 1m;
        // 100% 时返回 0，即完全免疫 —— 这是源表「道主」档的设定强度，不额外钳位。
        if (pct >= 100) return 0m;
        return 1m - pct / 100m;
    }
}

/// <summary>
/// 怪物「流派境界」永久减伤：与 <see cref="GuLiuPaiReducePower"/> 同口径，
/// 只是施加方在发放时会把百分比钳到 <see cref="GuLiuPai.MonsterReduceCap"/>，
/// 避免玩家遇到 100% 减伤的怪物打不动。
/// </summary>
public sealed class GuMonsterLiuPaiReducePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>怪物持有时常驻，怪物死亡才清（赛尔号同写法）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => !Owner.IsEnemy;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        int pct = (int)Amount;
        if (pct <= 0) return 1m;
        // 双保险：即使有人绕过发放层直接 Apply 更大层数，这里也钳住，
        // 保证怪物永远不会出现"完全免疫"这种无解局面。
        if (pct > GuLiuPai.MonsterReduceCap) pct = GuLiuPai.MonsterReduceCap;
        return 1m - pct / 100m;
    }
}

/// <summary>
/// 怪物「流派境界」永久增伤：每层 = 自己造成的攻击伤害 +1 个百分点。
/// 档位由 <see cref="GuLiuPaiTier.BoostPercent"/> 给出（减伤档的一半，取整到 5 的倍数）。
/// </summary>
public sealed class GuMonsterLiuPaiBoostPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => !Owner.IsEnemy;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        // 增伤判「打出的是自己」
        if (dealer != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        int pct = (int)Amount;
        if (pct <= 0) return 1m;
        return 1m + pct / 100m;
    }
}

/// <summary>
/// 玩家「流派境界」档位展示条（★2026-12-14 第39轮新增）。
///
/// ── 为什么要这个类 ──
///   用户反复反馈「还是没有流派境界」。查证结论：补丁一直装得好好的，
///   只是玩家道痕量级（0~2 点）够不到境界表第一档（Min=500），
///   永远落「普通」0% 档，而 <see cref="GuLiuPaiBuff"/> 对该档直接 return、不发任何 BUFF，
///   于是面板上一次也看不到"流派境界"这四个字。
///   即使把判定改成双判据（见 <see cref="GuLiuPai.PlayerTierIndex"/>），普通档仍是 0%，
///   光靠减伤条并不能说明"我现在到底在哪个境界"。
///
/// ── 所以 ──
///   另起一条**纯展示**用 Power：每场必发 1 层，不参与任何结算，
///   只把「当前档名 / 道痕 / 转数 / 实际减伤与增伤」写进描述里，
///   玩家点开面板就能看到自己处于哪个境界、为什么是这个档。
///   ⚠ 不能用「发 0 层」来实现：本体 PowerCmd.Apply 对 amount == 0m 直接 return
///     （gameproj/src/Core/Commands/PowerCmd.cs:107），根本不会创建实例。
/// </summary>
public sealed class GuLiuPaiTierPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    /// <summary>Single：不叠层，一个单位身上只存在一个实例。</summary>
    public override PowerStackType StackType => PowerStackType.Single;

    /// <summary>展示条随战斗结束清掉即可（每场开战重新发）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => !Owner.IsEnemy;

    /// <summary>
    /// 描述动态注入当前档位。JSON 里只留占位符：
    /// 「当前境界：[gold]{TierName}[/gold]（道痕 {DaoHen} / {Rank} 转）…」
    /// </summary>
    public override LocString Description
    {
        get
        {
            LocString d = base.Description;
            try
            {
                var tier = GuLiuPai.Current();
                int daoHen = 0;
                try { daoHen = GuDaoHen.Max; } catch { }
                int rank = 1;
                try { rank = GuEconomy.Rank; } catch { }

                d.Add("TierName", tier.Name);
                d.Add("DaoHen", daoHen);
                d.Add("Rank", rank);
                d.Add("Reduce", GuLiuPai.PlayerReduce(tier));
                d.Add("Boost", tier.BoostPercent);
                d.Add("RangeText", tier.RangeText);
                d.Add("Ability", tier.Ability);
                d.Add("Realm", tier.Realm);
            }
            catch { }
            return d;
        }
    }
}