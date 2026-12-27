#nullable enable
// 蛊界·十大尊者「每回合随机 9 个意图 + 固定 1 个召唤意图」（第 35 轮，用户需求）
//
// 【用户原话】
//   「每个尊者都加个召唤类招式，而且每回合会固定释放这个召唤一个随机尊者怪物，
//     这个意图不计入每回合的意图次数。…每个尊者每回合都会随机9个意图。」
//
// 【为什么不能在招式层做】
//   本体的招式是 MoveState，而 `MoveState.Intents` 是 `{ get; private set; }`、
//   `_onPerform` 是 `readonly`（Core/MonsterMoves/MonsterMoveStateMachine/MoveState.cs）
//   ⇒ 无法在两个招式之间拼接意图列表或拼接出招函数。
//   因此**完全不动状态机链**（FollowUpState 的环形链保持原样，它只负责"哪一招在执行"），
//   改在「招式掷出之后」换掉本回合的 NextMove。
//
// 【注入点：MonsterModel.RollMove 的 Postfix】
//   `public void RollMove(IEnumerable<Creature> targets)`
//     { NextMove = MoveStateMachine.RollMove(targets, Creature, RunRng.MonsterAi); }
//   全库只有两个入口会因为「该出下一个招了」走到这里：
//     · CombatManager.cs:1187  AfterCreatureAdded —— 登场开局掷第一招
//     · Creature.cs:551        PrepareForNextTurn(rollNewMove:true) —— 每个玩家回合开始
//                              （CombatManager.cs:765 对每个敌人逐个调用）
//   Postfix 里改写 `__instance.NextMove` 即可；随后的刷新意图链路会用新 NextMove：
//     · 开局：RollMove 之后本体自己刷意图
//     · 每回合：PrepareForNextTurn 在 RollMove 之后立刻 RefreshIntents()（Creature.cs:553-557）
//   ⇒ 时序天然对齐，不需要自己再补一次刷新。
//
// 【随机 9 意图怎么来】
//   把该尊者**本场战斗的全部招式**收集成一个池子（每场战斗缓存一次），
//   随机取 9 个**互不相同**的招式。
//   然后构造本回合专用的 `MoveState`：
//     · stateId / FollowUpStateId 沿用被抽中的第一招（只为日志好看、且让状态机后续仍能转动）
//     · 意图列表 = 9 个招式各自的全部意图（拍平） + 1 个召唤意图
//     · 出招函数 = 依次执行这 9 个招式的原出招逻辑（各招式的副作用/伤害全部保留）
//   ⇒ 界面上看到的就是「9 个招式的意图 + 1 个召唤意图」。
//   ⚠ 招式数不足 9 的尊者（如红莲 8 招、巨阳 9 招、乐土 17 招）：
//     不足 9 时取全部（红莲 8 招 ⇒ 8 个），不重复填充，避免同一招在一回合里重复出现。
//
// 【召唤意图为何"不计数"】
//   它在界面上是第 10 个意图，但**不占用那 9 个随机招式的位置**（9 个招式名额独立抽取），
//   且它绑定的出招逻辑是「本回合招式的副作用之外的一次召唤」，与抽中哪个招式无关 ⇒ 每回合固定发生一次。
//
// 【召唤实现】
//   参考 Loadout（工坊 3756859747）的「召唤瓶装怪物」：
//     它在 `AddMonsterWithIntentFallbackAsync` 里最终也是
//       `CreatureCmd.Add(monster, combatState, side, slotName)`
//     与我方 `GuZunzheSummon.SpawnAsync<T>` 的四步写法完全一致（槽位、阵营、ToMutable、Add）。
//   本文件只新增一个**非泛型**入口 `SpawnRandomAsync`，因为「随机尊者」在编译期定不了 T。
//
// ⚠ 必须登记进 ModEntry.cs 的 Group1 白名单，否则一次都不会安装（本轮刚踩过这个坑）。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Random;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>十尊随机意图与固定召唤的核心逻辑。纯静态，无 Harmony 依赖。</summary>
internal static class GuZunzheRandomIntent
{
    /// <summary>每回合从招式池里随机抽多少个意图（用户指定 9 个）。</summary>
    internal const int IntentsPerTurn = 9;

    /// <summary>十位尊者怪物的类型表（随机召唤从这里面取，且排除召唤者自己）。</summary>
    private static readonly Type[] AllZunzheTypes =
    {
        typeof(GuYuanShiZunMonster),
        typeof(GuXingXiuZunMonster),
        typeof(GuWuJiZunMonster),
        typeof(GuKuangManZunMonster),
        typeof(GuHongLianZunMonster),
        typeof(GuYuanLianZunMonster),
        typeof(GuDaoTianZunMonster),
        typeof(GuJuYangZunMonster),
        typeof(GuYouHunZunMonster),
        typeof(GuLeTuZunMonster),
    };

    /// <summary>类型 → 召唤意图文案键后缀（对应 intents.json 的 GU_ZUNZHE_SUMMON_&lt;KEY&gt;）。</summary>
    private static readonly Dictionary<Type, string> SummonKeys = new()
    {
        { typeof(GuYuanShiZunMonster), "YUAN_SHI" },
        { typeof(GuXingXiuZunMonster), "XING_XIU" },
        { typeof(GuWuJiZunMonster), "WU_JI" },
        { typeof(GuKuangManZunMonster), "KUANG_MAN" },
        { typeof(GuHongLianZunMonster), "HONG_LIAN" },
        { typeof(GuYuanLianZunMonster), "YUAN_LIAN" },
        { typeof(GuDaoTianZunMonster), "DAO_TIAN" },
        { typeof(GuJuYangZunMonster), "JU_YANG" },
        { typeof(GuYouHunZunMonster), "YOU_HUN" },
        { typeof(GuLeTuZunMonster), "LE_TU" },
    };

    /// <summary>
    /// 每场战斗缓存的招式池（按 MonsterModel 实例隔离，战完自动回收，不跨战斗串味）。
    /// 注意：只缓存「招式池」这一份索引，不缓存任何随机结果 ⇒ 每回合都能重新抽。
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MonsterModel, List<MoveState>> PoolCache = new();

    /// <summary>取该尊者的招式池（从它自己的状态机里捞，自动包含全部招式，无需手写清单）。</summary>
    private static List<MoveState> GetPool(MonsterModel monster)
    {
        if (PoolCache.TryGetValue(monster, out List<MoveState>? cached) && cached.Count > 0)
            return cached;

        var pool = new List<MoveState>();
        try
        {
            MonsterMoveStateMachine? sm = monster.MoveStateMachine;
            if (sm is not null)
            {
                foreach (MonsterState st in sm.States.Values)
                {
                    if (st is MoveState mv && mv.Intents is not null && mv.Intents.Count > 0)
                        pool.Add(mv);
                }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 招式池收集失败: " + e.Message);
        }

        // 按 StateId 排序，保证同一场战斗里池子顺序稳定（抽签用随机源，不依赖顺序）
        pool = pool.OrderBy(m => m.StateId, StringComparer.Ordinal).ToList();
        PoolCache.Remove(monster);
        PoolCache.Add(monster, pool);
        return pool;
    }

    /// <summary>本回合的召唤目标：从十尊里随机挑一个（排除自己），返回其类型与文案键。</summary>
    internal static Type PickSummonTarget(MonsterModel summoner, Rng rng)
    {
        Type self = summoner.GetType();
        var candidates = AllZunzheTypes.Where(t => t != self).ToList();
        if (candidates.Count == 0) return AllZunzheTypes[0];

        int idx;
        try { idx = rng.NextInt(candidates.Count); }
        catch { idx = (int)((uint)Guid.NewGuid().GetHashCode() % (uint)candidates.Count); }
        if (idx < 0 || idx >= candidates.Count) idx = 0;
        return candidates[idx];
    }

    /// <summary>类型 → 召唤意图文案键（找不到时退回自身类名，至少不会抛）。</summary>
    internal static string GetSummonKey(Type t)
        => SummonKeys.TryGetValue(t, out string? key) ? key : "YUAN_SHI";

    /// <summary>
    /// 非泛型召唤入口：按运行期类型取模型并召唤。语义完全等价于
    /// <see cref="GuZunzheSummon.SpawnAsync{T}"/>（槽位 → 阵营 → ToMutable → CreatureCmd.Add）。
    /// ⚠ 不能用泛型，因为「随机尊者」在编译期确定不了 T。
    /// </summary>
    internal static async Task<Creature?> SpawnRandomAsync(MonsterModel summoner, Type targetType, int hpPercent)
    {
        try
        {
            ICombatState? cs = summoner?.Creature?.CombatState;
            if (summoner is null || cs is null || targetType is null) return null;
            if (cs.Encounter is null) return null;

            // ★★2026-12-14 第40轮：用户明确要求「为我们尊者召唤尊者数量不加限制」，
            //   原 `CountAliveZunzhe(cs) >= MaxZunzheInCombat`（4 只）闸门已按要求移除。
            //   ⚠ 原注释警告的后果仍然成立：被召唤出来的也是 GuZunzheMonsterBase，
            //     逐回合增殖会让场上尊者数量持续增长，性能与渲染压力由用户自行承担。
            //   （按纪律：数值/强度类限制不得自行添加，用户已明确要解除。）

            // ModelDb.Monster<T>() 内部就是 Get<T>() → GetId(type) → _contentById 查表，
            // 按 Type 取模型等价；ToMutable 是硬要求（规范实例会被 AssertMutable 拒）。
            MonsterModel proto = ModelDb.GetById<MonsterModel>(ModelDb.GetId(targetType)).ToMutable();

            Creature? ally = null;
            string slot = string.Empty;

            // ★2026-12-14 第38轮：同 GuZunzheSummon 的改法——先 CreateCreature 建对象，
            //   登记避让摆位，再单参入场；槽位只作兜底（尊者遭遇战 GetNextSlot 恒为空串，
            //   SlotName 为 null 时本体 AddCreature:555 完全不摆位 ⇒ 召唤物全叠一起）。
            Vector2 summonerPos = Vector2.Zero;
            bool hasPos = false;
            try
            {
                var sNode = summoner.Creature.GetCreatureNode();
                if (sNode is not null) { summonerPos = sNode.GlobalPosition; hasPos = true; }
            }
            catch { }

            try
            {
                ally = cs.CreateCreature(proto, summoner.Creature.Side, null);
                if (ally is not null)
                {
                    GuSplitPlacement.Register(ally, summonerPos, hasPos, -1);
                    await CreatureCmd.Add(ally);
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[蛊界尊者] 随机召唤直接入场失败，改走槽位兜底: " + e.Message);
                ally = null;
            }

            // 兜底：造不出对象时退回本体四参入口
            if (ally is null)
            {
                try
                {
                    slot = cs.Encounter.GetNextSlot(cs) ?? string.Empty;
                    if (!string.IsNullOrEmpty(slot))
                        ally = await CreatureCmd.Add(proto, cs, summoner.Creature.Side, slot);
                }
                catch (Exception e)
                {
                    GD.PrintErr("[蛊界尊者] 取槽位失败，改由引擎自动安排: " + e.Message);
                }

                // 单人 Boss 遭遇战里 GetNextSlot 常常返回空 ⇒ 兜底让引擎自己安排站位
                if (ally is null)
                    ally = await CreatureCmd.Add(proto, cs, summoner.Creature.Side, null);
            }

            if (ally is null) return null;

            if (hpPercent > 0)
            {
                int max = ally.MaxHp * hpPercent / 100;
                if (max > 0 && max != ally.MaxHp)
                {
                    await CreatureCmd.SetMaxHp(ally, max);
                    await CreatureCmd.SetCurrentHp(ally, max);
                }
            }

            GD.Print("[蛊界尊者] " + summoner.GetType().Name + " 随机召唤 " + targetType.Name
                + "（槽 " + (string.IsNullOrEmpty(slot) ? "自动" : slot) + "，HP " + ally.MaxHp + "）");
            return ally;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 随机召唤 " + (targetType?.Name ?? "?") + " 失败: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 本回合实际要执行的出招：先依次跑完抽中的 N 个招式，再固定召唤一次随机尊者。
    /// </summary>
    private static async Task PerformCombined(
        IReadOnlyList<MoveState> picks, MonsterModel summoner, Type summonTarget, int summonHpPercent,
        IReadOnlyList<Creature> targets)
    {
        foreach (MoveState mv in picks)
        {
            try { await mv.PerformMove(targets); }
            catch (Exception e)
            {
                GD.PrintErr("[蛊界尊者] 招式 " + mv.StateId + " 执行失败: " + e.Message);
            }
        }

        // 固定召唤一次（不论抽到哪些招式，每回合都发生一次 = 用户要的"每回合固定释放"）
        try
        {
            // 已经有一只同类召唤物在场就不重复堆（沿用现有去重口径）
            bool exists = false;
            ICombatState? cs = summoner.Creature?.CombatState;
            if (cs is not null)
            {
                foreach (Creature c in cs.Enemies)
                {
                    if (c.IsAlive && c.Monster is not null && c.Monster.GetType() == summonTarget) { exists = true; break; }
                }
            }
            if (!exists)
                await SpawnRandomAsync(summoner, summonTarget, summonHpPercent);
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 固定召唤失败: " + e.Message);
        }
    }

    /// <summary>
    /// 给一只尊者掷出「本回合的 9 意图 + 1 召唤」招式。失败时返回 null，调用方保持原招式不动。
    /// </summary>
    internal static MoveState? BuildTurnMove(MonsterModel monster, Rng rng)
    {
        try
        {
            if (monster is not GuZunzheMonsterBase ri1 || !ri1.IsZunzhe) return null;
            if (monster.Creature is null || !monster.Creature.IsAlive) return null;

            List<MoveState> pool = GetPool(monster);
            if (pool.Count == 0) return null;

            // 随机抽 min(9, 池大小) 个互不相同的招式
            int want = Math.Min(IntentsPerTurn, pool.Count);
            var picks = new List<MoveState>(want);
            var remaining = new List<MoveState>(pool);
            for (int i = 0; i < want && remaining.Count > 0; i++)
            {
                int idx;
                try { idx = rng.NextInt(remaining.Count); }
                catch { idx = (int)((uint)i % (uint)remaining.Count); }
                if (idx < 0 || idx >= remaining.Count) idx = 0;
                picks.Add(remaining[idx]);
                remaining.RemoveAt(idx);
            }
            if (picks.Count == 0) return null;

            Type summonTarget = PickSummonTarget(monster, rng);
            string summonKey = GetSummonKey(summonTarget);

            // 意图列表：9 个招式各自的意图拍平 + 1 个召唤意图（不占那 9 个名额）
            var intents = new List<AbstractIntent>();
            foreach (MoveState mv in picks)
            {
                if (mv.Intents is null) continue;
                foreach (AbstractIntent it in mv.Intents) intents.Add(it);
            }
            intents.Add(new GuZunzheSummonIntent(summonKey));

            MonsterModel self = monster;
            var combined = new MoveState(
                picks[0].StateId,
                (Func<IReadOnlyList<Creature>, Task>)(targets => PerformCombined(picks, self, summonTarget, SummonHpPercent, targets)),
                intents.ToArray());

            // 让状态机后续仍能正常转动：跟随到池子里实际存在的一招
            combined.FollowUpState = picks[0];

            GD.Print("[蛊界尊者] " + monster.GetType().Name + " 本回合随机 " + picks.Count + " 招 + 召唤 "
                + summonTarget.Name + "｜招式: " + string.Join(",", picks.Select(p => p.StateId)));
            return combined;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 组装随机招式失败: " + e.Message);
            return null;
        }
    }

    /// <summary>召唤物血量按上限的百分比（沿用现有五个召唤招式的量级）。</summary>
    internal const int SummonHpPercent = 45;

    /// <summary>
    /// 【已停用】场上尊者总数上限。
    /// ★★2026-12-14 第40轮：用户明确要求「为我们尊者召唤尊者数量不加限制」，
    ///   `SpawnRandomAsync` 里的闸门已删除，本常量仅作历史记录保留，不再参与任何判断。
    /// ⚠ 原注释警告依旧成立：被召唤出来的也是 GuZunzheMonsterBase，不设限会「尊者召唤尊者」逐回合增殖，
    ///   大量 300+ 血的 BOSS 同屏会带来渲染与回合时长压力 —— 这是用户知情后的选择。
    /// </summary>
    internal const int MaxZunzheInCombat = 4;

    /// <summary>统计本场战斗里还活着的尊者数量。</summary>
    private static int CountAliveZunzhe(ICombatState? cs)
    {
        if (cs is null) return 0;
        int n = 0;
        try
        {
            foreach (Creature c in cs.Enemies)
            {
                if (c is not null && c.IsAlive && c.Monster is GuZunzheMonsterBase ri2 && ri2.IsZunzhe) n++;
            }
        }
        catch { /* 集合被改动时忽略，返回已统计数 */ }
        return n;
    }
}

/// <summary>
/// 每回合（含登场开局）掷出「随机 9 意图 + 固定召唤」。
/// ⚠ 必须登记进 ModEntry.cs 的 Group1 白名单，否则静默不装。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.RollMove))]
internal static class GuZunzheRandomIntentPatch
{
    private static void Postfix(MonsterModel __instance)
    {
        try
        {
            if (__instance is not GuZunzheMonsterBase ri3 || !ri3.IsZunzhe) return;

            // 用战斗随机源，保证同一局可复现；取不到时退回非确定性源
            Rng rng;
            try { rng = MegaCrit.Sts2.Core.Random.Rng.Chaotic; }
            catch { rng = new Rng((ulong)Guid.NewGuid().GetHashCode()); }

            MoveState? mv = GuZunzheRandomIntent.BuildTurnMove(__instance, rng);
            if (mv is null) return;

            // ★只换「本回合这一招」，不动状态机内部链：
            //   NextMove 的 setter 是 private，用 Harmony 的反射访问器写入
            //   （AccessTools.PropertySetter 拿不到 private set 时退回字段直写）。
            if (!TrySetNextMove(__instance, mv))
            {
                GD.PrintErr("[蛊界尊者] 写入本回合随机招式失败，保持原招式");
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 随机意图补丁异常: " + e.Message);
        }
    }

    private static bool TrySetNextMove(MonsterModel monster, MoveState mv)
    {
        try
        {
            // NextMove => `public MoveState NextMove { get; private set; }`
            System.Reflection.PropertyInfo? prop =
                AccessTools.Property(typeof(MonsterModel), nameof(MonsterModel.NextMove));
            System.Reflection.MethodInfo? setter = prop?.GetSetMethod(nonPublic: true);
            if (setter is not null)
            {
                setter.Invoke(monster, new object[] { mv });
                return true;
            }

            // 兜底：直写 backing field
            System.Reflection.FieldInfo? field =
                AccessTools.Field(typeof(MonsterModel), "<NextMove>k__BackingField");
            if (field is not null)
            {
                field.SetValue(monster, mv);
                return true;
            }
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 反射写 NextMove 失败: " + e.Message);
            return false;
        }
    }
}
