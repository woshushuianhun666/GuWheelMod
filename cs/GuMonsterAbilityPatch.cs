// ─────────────────────────────────────────────────────────────────────────────
//  赛尔号「怪物特殊能力」注入补丁（第 53 轮，2026-12-11）
//
//  用户指令：「再把怪物的特殊能力也复刻到我们模组中，可以读取电脑上赛尔号模组的
//             相关代码和成果。」
//
//  ── 忠实复刻的三件事（全部取自反编译源码，逐字对齐）──
//   ① 时机：赛尔号挂的是 Hook.BeforeSideTurnStart 的 Postfix，只在 **玩家回合开始**
//      （(int)side == 1）时判定，把结果串到原 Task 之后再施加：
//          __result = ApplyPlansAfterAsync(__result, plans);
//      这里保留同一手法（Postfix + 串接 ref Task __result），不改成回合内随时判定，
//      否则怪物会在玩家出牌中途突然长出一层能力，手感与原版不一致。
//   ② 概率：p = (BaseChance + GrowthPerRoom × 已访问房间数) × 全局倍率，上限 1。
//      全局倍率原版写死 0.5；这里改为读 GuModSettings，默认仍是 0.5。
//      房间数原版用自建计数器 SeerRunCountersManager；本模组没有该管理器，
//      直接改用本体已有字段 runState.CurrentRoomCount（同义，无需维护额外状态）。
//   ③ 去重：HasAnyMonsterPower —— 一只怪身上只要已有任一能力，整只跳过，绝不叠两个。
//
//  ── 与赛尔号的三处刻意偏离（全部写在此处备查）──
//   ① 解锁条件：原版要 SeerAscensionManager.HasAscension(11)（天罚 11 级），
//      我们没这套等级 ⇒ 换成配置键 monster_ability_enabled，默认关。
//   ② 加成档：原版 HasAscension(13) 让原生怪概率翻倍、HasAscension(28) 全体翻倍；
//      我们只保留"全局倍率"这一个旋钮（0~3），不做两档条件翻倍。
//   ③ 覆盖范围：原版 63 项里 23 项依赖 PP / 先制 / 暴击 / 异常池 / 死亡钩子，
//      本模组没有对应体系（且用户已在第 10 轮明确排除 PP、先制），故只投放 40 项。
//      不在表里的能力一律不出现，绝不生成"挂着但没效果"的空壳。
//
//  ⚠ ModEntry.cs 的 Group1 白名单必须登记 "GuMonsterAbilityPatch"，
//    否则本文件编译进 dll 也不会被安装（第 40/51 轮两次踩过这个坑）。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 怪物特殊能力注入器。补丁本体只做一件事：在玩家回合开始时给还没能力的敌人掷骰子。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeSideTurnStart))]
internal static class GuMonsterAbilityPatch
{
    /// <summary>
    /// 一行概率配置：能力类型 + 基础概率 + 每房间增长（全部取自赛尔号静态构造器字面量）。
    /// </summary>
    private sealed class Cfg
    {
        internal Cfg(Type powerType, float baseChance, float growthPerRoom)
        {
            PowerType = powerType;
            BaseChance = baseChance;
            GrowthPerRoom = growthPerRoom;
        }

        internal Type PowerType { get; }
        internal float BaseChance { get; }
        internal float GrowthPerRoom { get; }
    }

    /// <summary>
    /// 40 项可实装能力表。**数值逐字来自赛尔号 SeerGlobalMonsterPowerPatch 静态构造器**，
    /// 顺序也保持一致（顺序影响同一回合多次命中的先后，与原版观感一致）。
    /// </summary>
    private static readonly List<Cfg> Configs = new()
    {
        // —— 强体：开战按最大生命百分比加血 ——
        new Cfg(typeof(GuMobStrongBodyOnePower),   0f,      0.0005f),
        new Cfg(typeof(GuMobStrongBodyTwoPower),   0f,      0.00025f),
        new Cfg(typeof(GuMobStrongBodyThreePower), 0f,      0.0001f),

        // —— 祸移：回合开始叠荆棘 ——
        new Cfg(typeof(GuMobCalamityShiftPower),   0.00025f, 0.0001f),

        // —— 幻扰：回合开始给敌方全体易伤 ——
        new Cfg(typeof(GuMobIllusionDisturbPower),      0f, 0.004f),
        new Cfg(typeof(GuMobIllusionDisturbTwoPower),   0f, 0.0005f),
        new Cfg(typeof(GuMobIllusionDisturbThreePower), 0f, 0.0005f),

        // —— 生命气息：回合开始按最大生命百分比加血 ——
        new Cfg(typeof(GuMobLifeBreathOnePower),   0f,      0.0001f),
        new Cfg(typeof(GuMobLifeBreathTwoPower),   0.00025f, 0.00005f),
        new Cfg(typeof(GuMobLifeBreathThreePower), 0f,      0.000025f),

        // —— 城守：回合开始获得格挡 ——
        new Cfg(typeof(GuMobTownGuardOnePower),   0f, 0.00015f),
        new Cfg(typeof(GuMobTownGuardTwoPower),   0f, 0.0001f),
        new Cfg(typeof(GuMobTownGuardThreePower), 0f, 0.00005f),

        // —— 吸血：造成伤害后按伤害百分比回血 ——
        new Cfg(typeof(GuMobBloodSuckOnePower),   0f, 0.00015f),
        new Cfg(typeof(GuMobBloodSuckTwoPower),   0f, 0.0001f),
        new Cfg(typeof(GuMobBloodSuckThreePower), 0f, 0.00005f),

        // —— 神话：免疫敌方施加的减益 ——
        new Cfg(typeof(GuMobMythPower),           0f, 0.000005f),

        // —— 进化 / 腐化：造成伤害后自增属性 / 受伤后削攻击者力量 ——
        new Cfg(typeof(GuMobEvolvePower),         0f, 0.000015f),
        new Cfg(typeof(GuMobCorruptPower),        0f, 0.000015f),

        // —— 格挡：受强化攻击减伤 ——
        new Cfg(typeof(GuMobBlockOnePower),       0f, 0.0001f),
        new Cfg(typeof(GuMobBlockTwoPower),       0f, 0.00005f),
        new Cfg(typeof(GuMobBlockThreePower),     0f, 0.000025f),

        // —— 锋利：回合结束对敌方全体固伤 ——
        new Cfg(typeof(GuMobSharpOnePower),       0.001f,  0.0005f),
        new Cfg(typeof(GuMobSharpTwoPower),       0f,      0.0002f),
        new Cfg(typeof(GuMobSharpThreePower),     0f,      0.0001f),

        // —— 汲取：回合开始对敌方全体固伤并自愈同量 ——
        new Cfg(typeof(GuMobDrainOnePower),       0f, 0.00004f),
        new Cfg(typeof(GuMobDrainTwoPower),       0f, 0.00002f),

        // —— 治愈：回合开始按已损生命比例回复 ——
        new Cfg(typeof(GuMobHealOnePower),        0f, 0.0005f),
        new Cfg(typeof(GuMobHealTwoPower),        0f, 0.00025f),
        new Cfg(typeof(GuMobHealThreePower),      0f, 0.00005f),

        // —— 致盲：回合开始给敌方全体虚弱 ——
        new Cfg(typeof(GuMobBlindOnePower),       0f, 0.0001f),
        new Cfg(typeof(GuMobBlindTwoPower),       0f, 0.000035f),

        // —— 觉醒：回合开始叠力量 ——
        new Cfg(typeof(GuMobAwakenPower),         0f, 0.0004f),

        // —— 壁垒：低于阈值的伤害全免 ——
        new Cfg(typeof(GuMobWallOnePower),        0f, 0.00025f),
        new Cfg(typeof(GuMobWallTwoPower),        0f, 0.00003f),
        new Cfg(typeof(GuMobWallThreePower),      0f, 0.00001f),

        // —— 压制：高于阈值的伤害全免 ——
        new Cfg(typeof(GuMobSuppressOnePower),    0f, 0.00005f),
        new Cfg(typeof(GuMobSuppressTwoPower),    0f, 0.00004f),

        // —— 绝律：敌方本回合打出 N 张后对其全体固伤 ——
        new Cfg(typeof(GuMobAbsoluteLawOnePower), 0f, 0.00005f),
        new Cfg(typeof(GuMobAbsoluteLawTwoPower), 0f, 0.000025f),
    };

    /// <summary>
    /// 单只怪的能力投放计划。照抄赛尔号 MonsterPlan：命中哪些能力由 BuildPlans 决定，
    /// 实际施加放到原 Task 之后（不能同步施加，会打断本体的回合开始流程）。
    /// </summary>
    private sealed class Plan
    {
        internal Creature Monster = null!;
        internal readonly List<Type> HitPowers = new();
    }

    [HarmonyPostfix]
    private static void Postfix(ICombatState combatState, CombatSide side, IReadOnlyList<Creature> participants,
        ref Task __result)
    {
        try
        {
            if (combatState is null) return;
            if ((int)side != 1) return;                     // 只在玩家回合开始判定（原版同款判断）
            if (__result is null) return;
            // ★第54轮：双通道开闸 —— 配置键手动开，或进阶达到 A11（怪物异能觉醒）。
            //   赛尔号原版就是 HasAscension(11) 解锁，这里补回同一条难度轨道，
            //   配置键仍保留（想单独测试/关闭时用）。
            // ★★2026-12-14 第41轮：改走统一入口 MonsterBuffsActive()。
            //   语义＝「怪物增益总开关关掉 ⇒ 普通怪物回到原版杀戮尖塔」，
            //   但「进阶 ≥11 ⇒ 强制开启」（用户明确要求）。
            //   ⚠ 尊者不走这条路：其 BUFF/机制任何时候都在，不受本开关影响。
            if (!GuModSettings.MonsterBuffsActive()
                && !GuDifficulty.Has(combatState.RunState, GuDifficulty.LvMonsterAwaken)) return;

            var plans = BuildPlans(combatState);
            if (plans.Count == 0) return;

            __result = ApplyAfterAsync(__result, plans);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界] 怪物能力·判定异常: " + ex.Message);
        }
    }

    /// <summary>
    /// 掷骰子：只给「身上一个能力都没有」的活敌逐个判。
    /// </summary>
    private static List<Plan> BuildPlans(ICombatState combatState)
    {
        var plans = new List<Plan>();
        IRunState? runState = combatState.RunState;
        if (runState is null) return plans;

        var rng = runState.Rng?.Niche;
        if (rng is null) return plans;

        double mult = GuModSettings.MonsterAbilityMultiplier;
        // ★第54轮：赛尔号三档难度轨道
        //   A11 异能觉醒：全体概率按基础倍率走（默认 0.5，同赛尔号）
        //   A13 旧敌异化：**原生怪**概率翻倍（赛尔号 SeerAscensionManager 对 vanilla 翻倍）
        //   A28 混沌沸腾：全体再翻一倍
        //   逐字对齐赛尔号：A28 是"再翻倍"，不是"改成 2 倍"，故用乘 2 叠加。
        if (GuDifficulty.Has(runState, GuDifficulty.LvChaosBoil)) mult *= 2.0;

        // ★第 59 轮（用户 2026-12-11）：「荒瘟可以多添加赛尔号模组的怪物特殊能力」。
        //   荒瘟 ≙ 我们的轮回次数（GuEndless.Loop，与 EndlessMode 用荒疫遗物层数当轮次是同一思路）。
        //   每多一轮，全体投放概率再叠加一个固定增量：
        //     Loop=0（第一次轮回前）→ 增量 0，完全不影响原行为
        //     Loop=1 → ×1.50，Loop=2 → ×2.00，Loop=3 → ×2.50 …（线性，不复利）
        //   ⚠ 上限 3 倍，避免后期怪身上糊满能力把战斗拖成无解。
        if (GuEndless.Loop > 0)
        {
            double loopBoost = 1.0 + 0.5 * GuEndless.Loop;
            if (loopBoost > 3.0) loopBoost = 3.0;
            mult *= loopBoost;
            Log.Info("[蛊界] 荒瘟加成：轮回 " + GuEndless.Loop + " 次 → 怪物能力概率 ×"
                + loopBoost.ToString("0.00") + "（合成倍率 " + mult.ToString("0.00") + "）");
        }

        if (mult <= 0.0) return plans;                      // 倍率配成 0 ＝ 完全不投放

        bool nativeDoubled = GuDifficulty.Has(runState, GuDifficulty.LvNativeDoubled);

        int rooms = runState.CurrentRoomCount;
        List<Creature> enemies;
        try { enemies = new List<Creature>(combatState.HittableEnemies); }
        catch (Exception ex) { Log.Warn("[蛊界] 怪物能力·取敌人列表异常: " + ex.Message); return plans; }

        foreach (var monster in enemies)
        {
            if (monster is null || monster.IsDead) continue;
            if (monster.Powers is null) continue;
            // ★★2026-12-14 第41轮：尊者不吃这套随机能力。
            //   用户口径「尊者的 BUFF 和相关机制不会受这些设置的影响」⇒ 尊者的能力是定死的那一批，
            //   既不该被抽中加成、也不该因为本开关关闭而少东西。
            if (GuZunzheGuard.IsZunzhe(monster)) continue;
            if (HasAnyMonsterAbility(monster)) continue;     // 已有能力 ⇒ 整只跳过，不叠

            var plan = new Plan { Monster = monster };
            // A13 旧敌异化：只对**本体原生怪**再翻一倍（我方蛊界怪不享受）
            double monsterMult = mult;
            if (nativeDoubled && GuDifficulty.IsVanillaMonster(monster)) monsterMult *= 2.0;
            foreach (var cfg in Configs)
            {
                double p = (cfg.BaseChance + cfg.GrowthPerRoom * rooms) * monsterMult;
                if (p > 1.0) p = 1.0;
                if (p <= 0.0) continue;
                if (rng.NextFloat(1f) < p) plan.HitPowers.Add(cfg.PowerType);
            }

            if (plan.HitPowers.Count > 0) plans.Add(plan);
        }

        return plans;
    }

    /// <summary>
    /// 串接到原 Task 之后：先 await 本体自己的回合开始逻辑，再逐个施加能力。
    /// 手写 async 而不是用 ContinueWith，是为了异常栈能指回本方法（ContinueWith 会被吞）。
    /// </summary>
    private static async Task ApplyAfterAsync(Task previous, List<Plan> plans)
    {
        await previous;
        try
        {
            await ApplyAsync(plans);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界] 怪物能力·施加异常: " + ex.Message);
        }
    }

    private static async Task ApplyAsync(List<Plan> plans)
    {
        var ctx = new ThrowingPlayerChoiceContext();
        foreach (var plan in plans)
        {
            if (plan.Monster is null || plan.Monster.IsDead) continue;
            foreach (var t in plan.HitPowers)
            {
                PowerModel? proto;
                try { proto = ModelDb.DebugPower(t); }
                catch (Exception ex)
                {
                    Log.Warn("[蛊界] 怪物能力·取原型失败(" + t.Name + "): " + ex.Message);
                    continue;
                }
                if (proto is null) continue;
                await PowerCmd.Apply(ctx, proto.ToMutable(0), plan.Monster, 1m, null, null, false);
                Log.Info("[蛊界] 怪物能力命中：" + plan.Monster.Name + " ← " + t.Name);
            }
        }
    }

    /// <summary>
    /// 一只怪身上是否已有任一「怪物特殊能力」（含未实装的 23 项也不会有，故只查本表）。
    /// 用类型判断而非 ID，避免同 ID 不同实例的歧义。
    /// </summary>
    private static bool HasAnyMonsterAbility(Creature monster)
    {
        try
        {
            foreach (var p in monster.Powers!)
            {
                if (p is GuMonsterAbilityPowerBase) return true;
            }
        }
        catch { /* 枚举异常一律当作"没有"，让后续逻辑保留原行为 */ }
        return false;
    }
}