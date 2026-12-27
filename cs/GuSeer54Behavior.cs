// 赛尔 54 只 · 非尊者「六~八转修士」行为层（2026-12-19 R530 用户需求）
//
// 用户原话：
//   「这54个怪物怎么全是尊者啊，把他们除了尊者的，其他怪物修为全是随机六转到8转之间的，
//     不是尊者的怪物BOSS，别用尊者怪物BOSS的机制。他们的出招和意图还有机制或者BUFF
//     可以从尊者怪物的招式和意图池子里每个都是随机六个到8给出，但是他们的意图是固定召唤
//     一个54个怪物池子里除尊者的怪物，再加上他们有几转修为，每回合就有几个招式和意图。」
//   「不要有尊者的四重锁血相关专属独有机制和BUFF还有道痕·劲大这个BUF尊者生死轮回，
//     尊者先手九动这几个BUFF不要有就可以。」
//
// 落实口径（用户 2026-12-19 追加拍板）：
//   · 名字：保持「道名 + 代表人物（+ ·道名）」，皮肤面板「人物名（精灵名）」——不改。
//   · 转数 = 招式数；召唤**另算**（7 转 = 7 个招式意图 + 1 个召唤意图）。
//   · 血量按转数缩放（6 转 260 / 7 转 340 / 8 转 430 上下浮动），伤害取尊者池原值、不额外缩放。
//   · 招式池 = 十大尊者 176 个 MoveState 里剔除「召唤尊者」的 170 条（GuSeer54MovePool.g.cs）。
//   · 尊者专属件（四重锁血 / 秒杀 / 击杀玩家循环 / 先手九动 / 道痕·劲大 / 尊者被动全量）一律不挂。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>54 只的转数（修为）与血量档位。</summary>
internal static class GuSeer54Rank
{
    internal static readonly Random Rng = new Random(unchecked(System.Environment.TickCount * 397));

    /// <summary>6、7、8 转随机。
    /// ★R734：由 GuRunRng 派生（局种子|幕|层|类型名）——同一局同一层遇到同一只修士，修为固定；
    /// 换局/换层/换类型立即不同。以前是 (类型名哈希 ^ TickCount) % 3，同一场重进都会变。</summary>
    internal static int Roll(Type t)
        => 6 + GuRunRng.For("seer54.rank:" + (t?.Name ?? "seer")).Next(0, 3);

    /// <summary>血量上限：按转数档位，6/7/8 转沿用 260/340/430（±10），低转按比例缩放。</summary>
    internal static int HpFor(int rank)
    {
        if (rank >= 6)
        {
            int b = rank switch { 6 => 260, 7 => 340, _ => 430 };
            return b + Rng.Next(-10, 11);
        }
        // R669：荒兽池低转档（野兽 0 / 百兽王 2 / 千兽王 3 / 万兽王 4 / 兽皇 5）
        int baseHp = rank switch { <= 0 => 34, 1 => 50, 2 => 70, 3 => 100, 4 => 140, _ => 190 };
        int jitter = Math.Max(2, baseHp / 20);
        return baseHp + Rng.Next(-jitter, jitter + 1);
    }

    internal static string WeightName(int rank) => rank switch
    {
        <= 0 => "野兽",
        1 => "一转",
        2 => "二转",
        3 => "三转",
        4 => "四转",
        5 => "五转",
        6 => "六转",
        7 => "七转",
        8 => "八转",
        _ => "八转巅峰",
    };
}

/// <summary>一条从尊者池抽出来的招式：意图串 + 动作串。</summary>
internal sealed class GuSeer54Move
{
    internal readonly string Id;
    internal readonly string Intents;   // "single:40|single:20"
    internal readonly string Actions;   // "hit:40|hit:20"
    internal readonly List<string> ActionList;

    internal GuSeer54Move(GuSeer54MovePool.MoveData d)
    {
        Id = d.Id;
        Intents = d.Intents;
        Actions = d.Actions;
        ActionList = d.Actions.Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();
    }
}

/// <summary>一回合的编排：招式（=转数条）+ 固定召唤。</summary>
internal sealed class GuSeer54Turn
{
    internal readonly GuSeer54Move[] Moves;
    internal readonly AbstractIntent[] Intents;

    private GuSeer54Turn(GuSeer54Move[] moves, AbstractIntent[] intents)
    {
        Moves = moves;
        Intents = intents;
    }

    /// <summary>抽 rank 条尊者招式，生成意图（招式意图 rank 个；withSummon 时再加 1 个召唤）。</summary>
    internal static GuSeer54Turn Build(int rank, string ownerName, bool withSummon = true)
    {
        var pool = GuSeerPoolAdapter.EffectivePool;
        int n = Math.Max(1, rank);
        var picks = new List<GuSeer54Move>(n);
        var used = new HashSet<int>();
        // ★R734：选招改由 GuRunRng 派生（局种子|幕|层|修士名|转数）——
        // 同一场重新进入时招式编排不变（玩家可以「记住这只会什么」），换层/换局即变。召唤仍用共享 Rng 保随机。
        var rnd = GuRunRng.For("seer54.mv:" + ownerName + ":" + rank);

        // 优先抽「带攻击的招式」，避免整回合空转；不够再放宽到全池。
        var aggressive = Enumerable.Range(0, pool.Length)
            .Where(i => pool[i].Intents.Contains("single") || pool[i].Intents.Contains("multi"))
            .ToList();
        for (int i = 0; i < n; i++)
        {
            var src = (aggressive.Count > 0 && i < n - 1) ? aggressive : Enumerable.Range(0, pool.Length).ToList();
            int idx, guard = 0;
            do { idx = src[rnd.Next(src.Count)]; guard++; }
            while (used.Contains(idx) && guard < 40);
            if (used.Contains(idx)) continue;
            used.Add(idx);
            picks.Add(new GuSeer54Move(pool[idx]));
        }

        // 意图：招式意图（序号 1..n，文案沿用「仙道杀招·N」）+ 召唤
        int seq = 1;
        var intents = new List<AbstractIntent>();
        foreach (var mv in picks)
        {
            foreach (var it in mv.Intents.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = it.Split(':');
                int num = seq;
                switch (p[0])
                {
                    case "single":
                    {
                        // ★容错：伤害位可能是占位代号/动态表达式（.g.cs 脏数据），Parse 失败回退默认 10，绝不让 FormatException 冒泡炸预览。
                        int dmg = (p.Length > 1 && int.TryParse(p[1], out int sd)) ? sd : 10;
                        intents.Add(new GuXianDaoSingleAttackIntent(dmg, num));
                        break;
                    }
                    case "multi":
                    {
                        int dmgM = (p.Length > 1 && int.TryParse(p[1], out int md)) ? md : 4;
                        int hitsM = (p.Length > 2 && int.TryParse(p[2], out int mh)) ? mh : 4;
                        intents.Add(new GuXianDaoMultiAttackIntent(dmgM, hitsM, num));
                        break;
                    }
                    case "buff":
                        intents.Add(new GuXianDaoBuffIntent(num));
                        break;
                    case "defend":
                        intents.Add(new GuXianDaoDefendIntent(num));
                        break;
                    case "debuff":
                        intents.Add(new GuXianDaoDebuffIntent(num));
                        break;
                    case "heal":
                        intents.Add(new GuXianDaoHealIntent(num));
                        break;
                    default:
                        intents.Add(new GuXianDaoUnknownIntent(num));
                        break;
                }
                seq = seq % 16 + 1;
            }
        }
        if (withSummon) intents.Add(new GuSeer54SummonIntent());
        return new GuSeer54Turn(picks.ToArray(), intents.ToArray());
    }
}

/// <summary>
/// 「召唤·同门」意图：固定召唤 54 只池子里的一只（排除自己是尊者、排除自己本尊）。
/// 继承本体 SummonIntent ⇒ 召唤图标 + summon 动画，只改文案键。
/// </summary>
public sealed class GuSeer54SummonIntent : SummonIntent
{
    protected override string IntentPrefix => "GU_SEER54_SUMMON";

    protected override string? SpritePath => "atlases/intent_atlas.sprites/intent_summon.tres";

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner) => "summon";
}

/// <summary>召唤入口：走尊者同一套 SpawnAsync（同阵营、避让站位），只换成 54 池里的类型。</summary>
internal static class GuSeer54Summon
{
    private static readonly MethodInfo? _spawn = typeof(GuZunzheSummon).GetMethod(
        "SpawnAsync", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

    /// <summary>场上同阵营修士（含自己）最多几只。R530 用「场上数」判定，换场自动归零，无需记账。</summary>
    internal const int MaxAliveAllies = 4;

    internal static async Task TrySummon(MonsterModel summoner)
    {
        try
        {
            if (summoner?.Creature is null || !summoner.Creature.IsAlive) return;
            if (_spawn is null)
            {
                GD.PrintErr("[蛊界召唤·54] 找不到 GuZunzheSummon.SpawnAsync，跳过召唤");
                return;
            }

            // ★上限按「当前战斗里存活的修士只数」算，不用跨战斗记账（模型是单例，记账会串场）。
            var cs = summoner.Creature.CombatState;
            if (cs is null) return;
            int alive = 0;
            foreach (var c in cs.Enemies)
            {
                if (c is not null && c.IsAlive && c.Monster is GuSeer54MonsterBase) alive++;
            }
            if (alive >= MaxAliveAllies)
            {
                GD.Print("[蛊界召唤·54] " + summoner.GetType().Name + " 场上修士已有 " + alive + " 只（上限 " + MaxAliveAllies + "），本轮不召唤");
                return;
            }

            var self = summoner.GetType();
            var cand = GuSeer54Registry.MonsterTypes.Where(t => t != self).ToArray();
            if (cand.Length == 0) return;
            var target = cand[GuSeer54Rank.Rng.Next(cand.Length)];

            var g = _spawn.MakeGenericMethod(target);
            var task = g.Invoke(null, new object?[] { summoner, 30 }) as Task<Creature?>;
            if (task is null) return;
            var spawned = await task;

            GD.Print("[蛊界召唤·54] " + summoner.GetType().Name + " 召唤同门 " + target.Name
                     + (spawned is null ? "（失败/无槽）" : "（HP " + spawned.MaxHp + "）")
                     + "，场上修士 " + alive + "→" + (spawned is null ? alive : alive + 1));
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界召唤·54] 召唤失败: " + e.GetType().Name + " " + e.Message);
        }
    }
}
