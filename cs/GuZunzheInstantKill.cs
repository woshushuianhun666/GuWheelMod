// 十大尊者「秒杀」能力（2026-12-14 第 40 轮，用户需求）
//
// ── 用户原话 ──
//   「你再看一下赛尔号模组的秒杀机制，咤克斯两个遗物还有魔王咒怨BUFF，
//     他们模组怪物的特兰西会每回合增加秒杀概率的机制;我们尊者也要有秒杀机制;
//     只要是尊者怪物就带秒杀机制，基础概率百分之一，几段攻击就会提升多少秒杀的概率」
//
// ── 参考源码（已逐份读完）──
//   ① `Seer/Relics/SeerDemonKing.cs`（495 行，咤克斯本体遗物）—— **本轮照抄的做法**
//      `:403 InstantKillChancePercent => 0.5m + VictoryCount * 0.2m`
//      `:219 AfterDamageGiven 内`: 判 `dealer == Owner.Creature && props.IsPoweredAttack()`
//      `&& !result.WasTargetKilled`，然后 `RunState.Rng.CombatTargets.NextFloat(1f) <= chance/100`
//      成立则 `await CreatureCmd.Kill(target, false)`。
//   ② `Seer/Powers/SeerDemonKingCursePower.cs`（395 行，魔王咒怨 BUFF）
//      `InstantKillChance = Amount * 0.03m`（每层 3%），走 BeforeAttack 掷骰 +
//      AfterAttack 收割的**两钩子**写法，需要跨阶段存状态。
//   ③ `SeerTailesiMonster.cs`（特兰西，1323 行）—— ★已证伪：**不含**"每回合递增秒杀率"，
//      全文件唯一 Kill 在 `:687` 是对自己用的自杀式招式。
//
// ── 为什么选 ① 而不是 ② ──
//   ② 要 BeforeAttack(AttackCommand) 掷一次骰存进字段，再在 AfterAttack 收割，
//   而 `AttackCommand` **没有公开的命中段数只读属性**（`_hitCount` 是私有、
//   只有 `IncrementHitsInternal()` 与 `WithHitCount(int)`），拿不到"第几段"。
//   `AfterDamageGiven` 是**每一段命中都会跑一次**（AbstractModel.cs:633 注释明写
//   "AfterDamageGiven will run per hit"），天然就是计数点。
//   ⇒ 单钩子写法：每命中一段累加计数、重新算概率、掷骰、命中则杀。语义正好等于
//     用户要的"几段攻击就提升多少秒杀的概率"。
//
// ── 口径（逐字按用户指定）──
//   基础概率 1%，之后**每一段攻击再 +1 个百分点**。
//   第 1 段 1%、第 2 段 2%、第 3 段 3%……（段数按本场战斗累计，不清零，
//   与咤克斯的 VictoryCount 递增同一思路）。
//   概率上限 100%（超过没有意义，只是防止 200% 这种无意义数值）。
//
// ── 挂载 ──
//   `GuZunzheMonsterBase.AfterAddedToRoom()` 统一挂一次（改一处覆盖十位尊者），
//   以及在「每回合核对」里补挂（防被外部摘掉）。
#nullable enable
using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 尊者秒杀：每命中一段攻击累计计数，第 N 段命中时按 (基础 + N) % 掷骰，
/// 命中即直接击杀目标。
/// </summary>
public sealed class GuZunzheInstantKillPower : PowerModel
{
    /// <summary>基础概率（百分点）。用户指定 1%。</summary>
    internal const int BaseChancePercent = 1;

    /// <summary>每段攻击递增的概率（百分点）。用户指定"几段攻击就提升多少"。</summary>
    internal const int PerHitChancePercent = 1;

    /// <summary>本场战斗已累计的命中段数（跨回合不清零，参考咤克斯 VictoryCount 递增）。</summary>
    private int _hitCount;

    /// <summary>上一段命中是否真的秒杀了目标（同一段只播一次特效）。</summary>
    private bool _executed;

    public override PowerType Type => PowerType.Buff;

    /// <summary>Counter：显示层数（＝已累计段数），日志与面板都能看出递进。</summary>
    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    /// <summary>尊者身上的常驻能力，死亡也不摘（随战斗结束自然清空）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    /// <summary>当前秒杀概率（百分点）。第 1 段 1%、第 2 段 2%……上限 100。</summary>
    internal int CurrentChancePercent
    {
        get
        {
            int n = BaseChancePercent + _hitCount * PerHitChancePercent;
            return n < 0 ? 0 : (n > 100 ? 100 : n);
        }
    }

    /// <summary>
    /// 每段伤害命中都会进这里。
    /// 判据三条（照抄 SeerDemonKing.cs:219）：施加者是本人、是招式攻击、目标未被这一段打死。
    /// </summary>
    public override async Task AfterDamageGiven(
        PlayerChoiceContext choiceContext,
        Creature? dealer,
        DamageResult result,
        ValueProp props,
        Creature target,
        CardModel? cardSource)
    {
        try
        {
            var owner = Owner;
            if (owner is null || target is null) return;
            if (!ReferenceEquals(dealer, owner)) return;
            if (target.IsDead) return;

            // 只对「招式攻击」生效，绕开反伤 / 中毒 / 直伤这类非攻击伤害
            // （与赛尔号 SeerPermanentDamageBoostPower 同一判据口径）。
            if (!props.IsPoweredAttack()) return;

            _hitCount++;
            _executed = false;

            int chance = CurrentChancePercent;
            float roll = 0f;
            try
            {
                var rng = owner.CombatState?.RunState?.Rng?.CombatTargets;
                if (rng is null) return;
                roll = rng.NextFloat(1f);
            }
            catch { return; }

            if (roll * 100f > chance) return;

            // 命中：直接杀。force=false ⇒ 目标侧所有防死钩子（含我方守卫）仍然生效。
            _executed = true;
            GD.Print("[蛊界尊者] 秒杀触发：" + SafeName(owner) + " 第 " + _hitCount
                     + " 段命中，概率 " + chance + "%，掷出 " + (roll * 100f).ToString("0.##")
                     + "% → 击杀 " + SafeName(target));

            // ★ 第183轮：秒杀走 CreatureCmd.Kill()，**不产生 DamageResult**，
            //   所以 GuZunzheKillPlayerCyclePower.AfterDamageGiven 里的 WasTargetKilled
            //   看不到这一刀 ⇒ 必须由秒杀方自己在 Kill 之前上报，否则"每位尊者各 99 次"
            //   会漏掉全部秒杀击杀（两条通道互斥：本钩子只在 target.IsDead==false 时触发）。
            if (target.IsPlayer) GuZunzheKillPlayerCyclePower.ReportKill(owner);

            await CreatureCmd.Kill(target, false);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 秒杀钩子异常: " + e.Message);
        }
    }

    private static string SafeName(Creature? c)
    {
        try { return c?.ModelId.Entry ?? "?"; } catch { return "?"; }
    }
}
