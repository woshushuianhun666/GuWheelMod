// ─────────────────────────────────────────────────────────────────────────────
//  百世书·天命「效果层」（R1035 接线）—— 把已选命格的数值效果接进 STS2 战斗
//
//  【为什么要有这一层】面板里 115 条命格的 Fx 一直在，但只是「写在浮窗上」；
//  玩家买了命格，战斗里一点变化都没有 —— 属「层已就绪、未接线」（层与链纪律）。
//  本文件负责把 Fx 落到本体已有的 Power / 血量通道上。
//
//  【映射口径】只接 STS2 里**真有对应机制**且精度可控的 op，其余不假装生效：
//    ATTACK_MULT  → GuDamageBoostPower（既有：每层 +2% 增伤，层 = round(pct*100/2)）
//    REDUCTION    → GuBoAReducePower（新：按百分比乘区减伤，钳 0~90%）
//    DODGE        → GuDodgePower（既有：每层 1% 闪避，层 = round(pct*100)）
//    CRIT_CHANCE  → GuAccuracyPower（既有：每层 +10% 暴击，层 = round(pct*10)）
//    HEALTH_MULT  → CreatureCmd.GainMaxHp / LoseMaxHp（本局只落一次，按 seed 记账）
//    REGEN_HP_5S  → GuBoARegenPower（新：每回合开始回复 MaxHp×pct，把 MC 的「每 5 秒」折成「每回合」）
//
//  【仍未接线】DAOHEN / FIELD_MULT / APTITUDE_SET / XIULIAN / BREAKTHROUGH / GU_CD /
//    KNOCKBACK_FLAT / MOB_EFFECT / ON_HIT_EFFECT / UNDYING / ADAPTIVE … 共 30 余项，
//    它们要么是 MC 专属字段，要么需要新钩子；面板继续显示数值，但**不宣称生效**。
//
//  【时机】Hook.BeforeCombatStart Postfix（与「能力牌遗物」「备置强化」同落点），
//    只认本地玩家，整层 try/catch，失败不连坐战斗。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Baishishu.Tianfu;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>「非护甲减伤」：按百分比进乘区，只对自己、只对带威力的攻击。层数 = 百分点。</summary>
public sealed class GuBoAReducePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>减伤硬上限 90%，防「减到 0 伤害」把战斗变成无风险。</summary>
    internal const decimal MaxPercent = 90m;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Owner) return 1m;
        if (!props.IsPoweredAttack()) return 1m;

        decimal pct = Math.Clamp(Amount, 0m, MaxPercent);
        if (pct <= 0m) return 1m;
        return 1m - pct / 100m;
    }
}

/// <summary>「每回合回复」：层数 = 百分点；每回合开始回复 MaxHp×pct（至少 1 点）。</summary>
public sealed class GuBoARegenPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player?.Creature != Owner) return;
            decimal pct = Math.Clamp(Amount, 0m, 100m);
            if (pct <= 0m) return;
            if (Owner.CurrentHp >= Owner.MaxHp) return;

            decimal heal = Math.Max(1m, Math.Floor(Owner.MaxHp * pct / 100m));
            await CreatureCmd.Heal(Owner, heal);
        }
        catch { }
    }
}

/// <summary>把 BoAState.Owned 里的命格 Fx 折算成 STS2 落点并施加。</summary>
internal static class BoAFxBridge
{
    /// <summary>本轮真正接进战斗的 op 清单（面板据此显示「已接线 N 项」）。</summary>
    internal static readonly string[] WiredOps =
    {
        "ATTACK_MULT", "REDUCTION", "DODGE", "CRIT_CHANCE", "HEALTH_MULT", "REGEN_HP_5S",
    };

    private static Dictionary<string, BoATalentRow>? _byId;
    private static string _hpSeed = "";
    private static string _lastLog = "";

    private static Dictionary<string, BoATalentRow> ById()
    {
        if (_byId is not null && _byId.Count == BoAData.Talents.Count) return _byId;
        var d = new Dictionary<string, BoATalentRow>(BoAData.Talents.Count, StringComparer.Ordinal);
        foreach (var t in BoAData.Talents) d[t.Id] = t;
        _byId = d;
        return d;
    }

    /// <summary>已选命格里某个 op 的 A 值求和（A 是小数百分比，如 0.15 = 15%）。</summary>
    internal static double SumOp(string op)
    {
        try
        {
            var byId = ById();
            double sum = 0.0;
            foreach (var id in BoAState.Owned)
            {
                if (!byId.TryGetValue(id, out var t)) continue;
                foreach (var fx in t.Fx)
                    if (string.Equals(fx.Op, op, StringComparison.Ordinal)) sum += fx.A;
            }
            return sum;
        }
        catch { return 0.0; }
    }

    internal static void Apply(Player me)
    {
        if (me?.Creature is null) return;
        _ = RunAsync(me);
    }

    private static async Task RunAsync(Player me)
    {
        try
        {
            if (BoAState.Owned.Count == 0) return;

            var c = me.Creature;
            var ctx = new ThrowingPlayerChoiceContext();

            // ① 增伤：既有 GuDamageBoostPower 每层 +2%
            double atk = SumOp("ATTACK_MULT");
            int atkStacks = (int)Math.Floor(atk * 100.0 / 2.0 + 0.5);
            if (atkStacks > 0)
                await EnsurePower<GuDamageBoostPower>(ctx, c, atkStacks);

            // ② 非护甲减伤：按百分点
            double red = SumOp("REDUCTION");
            int redPct = (int)Math.Floor(red * 100.0 + 0.5);
            if (redPct > 0)
                await EnsurePower<GuBoAReducePower>(ctx, c, Math.Min(redPct, (int)GuBoAReducePower.MaxPercent));

            // ③ 闪避：GuDodgePower 每层 1%
            double dodge = SumOp("DODGE");
            int dodgePct = (int)Math.Floor(dodge * 100.0 + 0.5);
            if (dodgePct > 0)
                await EnsurePower<GuDodgePower>(ctx, c, dodgePct);

            // ④ 暴击：GuAccuracyPower 每层 +10%
            double crit = SumOp("CRIT_CHANCE");
            int accStacks = (int)Math.Floor(crit * 10.0 + 0.5);
            if (accStacks > 0)
                await EnsurePower<GuAccuracyPower>(ctx, c, accStacks);

            // ⑤ 每回合回复
            double regen = SumOp("REGEN_HP_5S");
            int regenPct = (int)Math.Floor(regen * 100.0 + 0.5);
            if (regenPct > 0)
                await EnsurePower<GuBoARegenPower>(ctx, c, Math.Min(regenPct, 100));

            // ⑥ 生命上限：本局只落一次（否则每场战斗都翻倍）
            double hpMul = SumOp("HEALTH_MULT");
            if (Math.Abs(hpMul) > 0.0001 && _hpSeed != BoAState.Seed)
            {
                decimal delta = Math.Round(c.MaxHp * (decimal)hpMul, MidpointRounding.AwayFromZero);
                if (delta > 0m) { await CreatureCmd.GainMaxHp(c, delta); }
                else if (delta < 0m) { try { await CreatureCmd.LoseMaxHp(ctx, c, -delta, null); } catch { } }
                _hpSeed = BoAState.Seed;
            }

            string log = "[百世书] 效果层已接线：增伤 +" + (atkStacks * 2) + "% / 减伤 " + redPct
                + "% / 闪避 " + dodgePct + "% / 暴击 " + (accStacks * 10) + "% / 回复 " + regenPct
                + "% / 生命上限 " + (int)Math.Round(hpMul * 100) + "%（已选 " + BoAState.Owned.Count + " 条）";
            if (log != _lastLog) { GD.Print(log); _lastLog = log; }
        }
        catch (Exception e) { GD.PrintErr("[百世书] 效果层施加失败: " + e.Message); }
    }

    /// <summary>幂等施加：已有同种 Power 就改成目标层数，避免每场叠加到失控。</summary>
    private static async Task EnsurePower<T>(PlayerChoiceContext ctx, Creature c, int stacks)
        where T : PowerModel
    {
        try
        {
            var existing = c.GetPower<T>();
            if (existing is not null) { existing.SetAmount(stacks, false); return; }
            await PowerCmd.Apply<T>(ctx, c, stacks, c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[百世书] 施加 " + typeof(T).Name + " 失败: " + e.Message); }
    }
}

/// <summary>开战时把命格效果落进战斗（与「能力牌遗物」「备置强化」同落点）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class BoAFxCombatStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(IRunState runState, ICombatState? combatState)
    {
        try
        {
            if (combatState is null || runState is null) return;
            // R1047：战斗开打时若「天命录」还开着，它会全屏吃掉战斗点击
            //（现场表现：点「结束第 1 回合」毫无反应，看着像卡死）。开战先收册。
            if (GuBookOfAgesPanel.IsOpen)
            {
                GuBookOfAgesPanel.Close();
                GD.Print("[百世书] 开战自动收起天命录面板");
            }
            var me = LocalContext.GetMe(runState);
            if (me is null) return;
            BoAFxBridge.Apply(me);
        }
        catch (Exception e) { GD.PrintErr("[百世书] 开战效果层分派失败: " + e.Message); }
    }
}
