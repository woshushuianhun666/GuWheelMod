#nullable enable
// 食道 / 星道 的首批卡（2026-12-18 R439）
//
// 归属（用户 2026-12-18 定）：
//   食道 → 幽魂魔尊（独立 YouHunMoZun 模组的 YouHunMoZunCardPool，只进卡池，不动"纯十张"初始卡组）
//   星道 → 星宿仙尊（气道 qidao 的 XingxiuXianZunCardPool + 初始卡组追加）
//   落点全部在 GuShiXingAttach.cs 里接线；本文件只管卡本身。
//
// 卡名一律是**占位**（等用户定蛊真人语汇），文案只写效果、不出现任何别家模组名。
// 数值口径照 R421 逆向：食道每张至少扣 5 点、各项最多翻倍；星道满 3 枚自动结算。
//
// ⚠ 首批只做"能把链路跑通"的四张：1 张加增幅、1 张吃增幅打伤害、1 张点亮攻击、1 张点亮技能。
//   星阵结算暂用**降级适配器**（SingleEnemy=false / 无格挡 / 无红超巨星）——真适配器要接敌人数量与格挡，
//   留待下一轮（见交接单"未完成项"）。
#nullable disable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using GuShiXing;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>食道 · 积攒增幅（1 费技能，给自己加待用增幅）。</summary>
public sealed class GuShiTianWeiGu : CardModel
{
    private const string BoostKey = "Boost";
    public GuShiTianWeiGu() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar(BoostKey, 6m),
    };

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature me = Owner?.Creature;
        if (me == null || me.IsDead) return;
        int gain = (int)DynamicVars[BoostKey].BaseValue;
        GuShiXingBridge.AddBoost(gain);
        await GuShiXingBridge.SyncAsync(ctx, me, this);
    }

    protected override void OnUpgrade() => DynamicVars[BoostKey].UpgradeValueBy(2m);
}

/// <summary>食道 · 吃增幅的一击（1 费攻击：伤害吃待用增幅，六步算法）。</summary>
public sealed class GuShiShiXiangGu : CardModel
{
    public GuShiShiXiangGu() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DamageVar(7m, ValueProp.Move),
    };

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature me = Owner?.Creature;
        Creature target = play.Target ?? CurrentTarget;
        decimal baseDamage = DynamicVars["Damage"].BaseValue;

        GuShiXingBridge.BeginCardPlay();
        decimal damage = GuShiXingBridge.Boost((int)baseDamage);

        if (target != null && !target.IsDead)
        {
            await DamageCmd.Attack(damage)
                .FromCard(this, null)
                .Targeting(target)
                .WithHitFx("vfx/vfx_attack_slash", null, null)
                .Execute(ctx);
        }

        await GuShiXingBridge.SyncAsync(ctx, me, this);
    }

    protected override void OnUpgrade() => DynamicVars["Damage"].UpgradeValueBy(3m);
}

/// <summary>星阵结算的降级适配器（保留给无战斗上下文的调用；正常结算走 GuStarCombatTarget）。</summary>
internal sealed class GuStarFallbackTarget : IArrayTarget
{
    public bool SingleEnemy => false;
    public int TargetBlock => 0;
    public void LoseTargetBlock(int amount) { }
    public bool HasPrismRelic => false;
}

/// <summary>星道 · 点星（1 费攻击：伤害 + 点亮一枚较小恒星，满阵即结算）。</summary>
public sealed class GuXingDianXingGu : CardModel
{
    public GuXingDianXingGu() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DamageVar(5m, ValueProp.Move),
    };

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature me = Owner?.Creature;
        Creature target = play.Target ?? CurrentTarget;

        if (target != null && !target.IsDead)
        {
            await DamageCmd.Attack(DynamicVars["Damage"].BaseValue)
                .FromCard(this, null)
                .Targeting(target)
                .WithHitFx("vfx/vfx_attack_slash", null, null)
                .Execute(ctx);
        }

        // 点亮：较小恒星（Damage 2, Hits 1）
        int completed = GuShiXingBridge.Array.Add(SealTable.Create(SealKind.Comet));
        await GuShiXingResolveSink.ResolvePendingAsync(ctx, me, this, target, completed);
    }

    protected override void OnUpgrade() => DynamicVars["Damage"].UpgradeValueBy(3m);
}

/// <summary>星道 · 接星（0 费技能：点亮一枚行星状星云，攒阵）。</summary>
public sealed class GuXingGuanXingGu : CardModel
{
    public GuXingGuanXingGu() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars => Array.Empty<DynamicVar>();

    protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
    {
        Creature me = Owner?.Creature;
        int completed = GuShiXingBridge.Array.Add(SealTable.Create(SealKind.Gemini));
        await GuShiXingResolveSink.ResolvePendingAsync(ctx, me, this, play.Target ?? CurrentTarget, completed);
    }

    protected override void OnUpgrade() { /* 占位：升级效果待定 */ }
}

/// <summary>
/// 把"已凑满的阵"结算成实际伤害/格挡/易伤/抽牌/能量。
/// R450 起接真适配器（GuStarCombatTarget）：月蚀吃格挡、棱镜打全体、单体时 +段、段数逐段打、易伤真上。
/// 每一枚待结算的阵按一次攻击打出，段数走 WithHitCount。
/// </summary>
internal static class GuShiXingResolveSink
{
    internal static async Task ResolvePendingAsync(PlayerChoiceContext ctx, Creature me, CardModel source, Creature target, int completed)
    {
        if (completed <= 0) return;
        StarArray array = GuShiXingBridge.Array;
        Player player = source?.Owner;

        while (array.Pending.Count > 0)
        {
            List<Seal> seals = array.Pending[0];
            array.Pending.RemoveAt(0);

            GuStarCombatTarget combat = new GuStarCombatTarget(me, target);
            ArrayResult r = ArcanaResolver.Resolve(seals, 0, combat);

            // 月蚀：先真实扣掉目标格挡，转出的伤害随后打进（不再被格挡吸收）
            if (combat.PendingBlockLoss > 0 && target != null && !target.IsDead)
            {
                try { await CreatureCmd.LoseBlock(ctx, target, (decimal)combat.PendingBlockLoss, me); }
                catch (Exception e) { GD.PrintErr("[星阵] 扣格挡失败：" + e.Message); }
            }

            int hits = Math.Max(1, r.Hits);

            if (r.Damage > 0)
            {
                try
                {
                    if (r.AllEnemies && me != null && me.CombatState != null)
                    {
                        await DamageCmd.Attack((decimal)r.Damage)
                            .FromCard(source, null)
                            .TargetingAllOpponents(me.CombatState)
                            .WithHitFx("vfx/vfx_attack_slash", null, null)
                            .WithHitCount(hits)
                            .Execute(ctx);
                    }
                    else if (target != null && !target.IsDead)
                    {
                        await DamageCmd.Attack((decimal)r.Damage)
                            .FromCard(source, null)
                            .Targeting(target)
                            .WithHitFx("vfx/vfx_attack_slash", null, null)
                            .WithHitCount(hits)
                            .Execute(ctx);
                    }
                    else
                    {
                        GD.Print("[星阵] 无有效目标，跳过伤害段");
                    }
                }
                catch (Exception e) { GD.PrintErr("[星阵] 伤害结算失败：" + e.Message); }
            }

            // 超新星额外爆炸：再打同样的伤害若干次（每次都对同一目标/全体）
            if (r.Explosion > 0 && r.Damage > 0)
            {
                for (int i = 0; i < r.Explosion; i++)
                {
                    try
                    {
                        if (r.AllEnemies && me != null && me.CombatState != null)
                        {
                            await DamageCmd.Attack((decimal)r.Damage)
                                .FromCard(source, null)
                                .TargetingAllOpponents(me.CombatState)
                                .WithHitFx("vfx/vfx_attack_slash", null, null)
                                .Execute(ctx);
                        }
                        else if (target != null && !target.IsDead)
                        {
                            await DamageCmd.Attack((decimal)r.Damage)
                                .FromCard(source, null)
                                .Targeting(target)
                                .WithHitFx("vfx/vfx_attack_slash", null, null)
                                .Execute(ctx);
                        }
                    }
                    catch (Exception e) { GD.PrintErr("[星阵] 爆炸结算失败：" + e.Message); }
                }
            }

            // 易伤：真实上到目标（棱镜打全体时上到每个敌人）
            if (r.Vulnerable > 0)
            {
                try
                {
                    if (r.AllEnemies)
                    {
                        foreach (Creature c in combat.Opponents)
                        {
                            await PowerCmd.Apply<VulnerablePower>(ctx, c, (decimal)r.Vulnerable, me, null, true);
                        }
                    }
                    else if (target != null && !target.IsDead)
                    {
                        await PowerCmd.Apply<VulnerablePower>(ctx, target, (decimal)r.Vulnerable, me, null, true);
                    }
                }
                catch (Exception e) { GD.PrintErr("[星阵] 易伤失败：" + e.Message); }
            }

            // 格挡：本阵固定格挡
            if (r.Block > 0 && me != null && !me.IsDead)
            {
                try { await CreatureCmd.GainBlock(me, (decimal)r.Block, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[星阵] 格挡失败：" + e.Message); }
            }

            // 白矮星：每次命中再得格挡
            if (r.HitBlock > 0 && me != null && !me.IsDead)
            {
                try { await CreatureCmd.GainBlock(me, (decimal)(r.HitBlock * hits), ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[星阵] 命中格挡失败：" + e.Message); }
            }

            // 红巨星：击杀后再得格挡
            if (r.KillBlock > 0 && me != null && !me.IsDead && target != null && target.IsDead)
            {
                try { await CreatureCmd.GainBlock(me, (decimal)r.KillBlock, ValueProp.Move, null); }
                catch (Exception e) { GD.PrintErr("[星阵] 击杀格挡失败：" + e.Message); }
            }

            // 原始星云：能量与抽牌立即生效
            if (r.Energy > 0 && player != null)
            {
                try { player.PlayerCombatState.GainEnergy(r.Energy); }
                catch (Exception e) { GD.PrintErr("[星阵] 加能量失败：" + e.Message); }
            }
            if (r.Draw > 0 && player != null)
            {
                try { await CardPileCmd.Draw(ctx, (decimal)r.Draw, player); }
                catch (Exception e) { GD.PrintErr("[星阵] 抽牌失败：" + e.Message); }
            }

            // 黑矮星：保留下来的星写回下一阵（不再重复缩放）
            foreach (Seal kept in r.Kept)
            {
                try { array.Array.Add(kept); }
                catch (Exception e) { GD.PrintErr("[星阵] 保留失败：" + e.Message); }
            }

            var names = new System.Text.StringBuilder();
            for (int i = 0; i < seals.Count; i++)
            {
                if (i > 0) names.Append('、');
                names.Append(SealNames.Title(seals[i].Kind));
            }
            GD.Print($"[星阵] 结算 1 阵：{names}｜{r.Damage}×{hits} 伤 / 挡 {r.Block}{(r.HitBlock > 0 ? "+命中" + r.HitBlock : "")}"
                + $"{(r.Vulnerable > 0 ? " / 易伤" + r.Vulnerable : "")}{(r.AllEnemies ? " / 全体" : "")}"
                + $"{(r.Explosion > 0 ? " / 爆" + r.Explosion : "")}{(r.Draw > 0 ? " / 抽" + r.Draw : "")}"
                + $"{(r.Energy > 0 ? " / 能" + r.Energy : "")}{(combat.PendingBlockLoss > 0 ? " / 吃挡" + combat.PendingBlockLoss : "")}");

            // R472：每结算完一阵 → 银河（补点亮）/ 无尽（之后点亮 +%）
            GuShiXingHooks.AfterArrayResolved(me);
        }
    }
}
