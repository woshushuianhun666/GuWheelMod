// GuSeerMoveBridge.cs —— 招式动作层的"真原代码"通路（R628）
//
// 背景：R624~R627 的招式执行是"数值重放"（hit:N / buff:seer.Xxx:N 逐个放），
//   伤害数字对、段数对，但连招切换、召唤、给玩家塞状态牌、按手牌算伤害这类
//   非标准动作全部丢失（512 条里 165 条动作串是空的）。
//
// 本文件换成**直接跑原作者那一段招式代码**：
//   外部每只怪物的招式都是 MoveState(id, Func<IReadOnlyList<Creature>, Task>, intents)，
//   这个委托内部用 this（MonsterModel）的 Creature 当攻击者、用传入 targets 当目标。
//   所以我们只要：
//     ① 反射 new 出那只怪物的 MonsterModel 实例（不进场、不画图、不加进遭遇）
//     ② 反射调它的 GenerateMoveStateMachine()，拿到 id → MoveState 字典
//     ③ 把它内部的 Creature 指到**我们的修士**，再调 MoveState.PerformMove(targets)
//   跑的就是原作者的代码本身，连招/召唤/条件判断全部原样。
//
// 降级：任何一步失败（类不存在 / 无无参构造 / 该 move id 不在状态机里）就返回 false，
//   调用方回落到原来的数值重放 —— 绝不因为这条通路炸掉整场战斗。
//
// 开关：user://guwheel_seer_original_moves.txt —— 默认【开】；内容写 0 关闭（全回数值重放）。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSeerMoveBridge
{
    private const string Tag = "[仙道招式池] ";
    internal const string SwitchFile = "user://guwheel_seer_original_moves.txt";

    private static bool? _on;

    internal static bool Enabled
    {
        get
        {
            if (_on is bool c) return c;
            bool on;
            try
            {
                string p = ProjectSettings.GlobalizePath(SwitchFile);
                on = !File.Exists(p) || File.ReadAllText(p).Trim() != "0";
            }
            catch { on = true; }
            _on = on;
            GD.Print(Tag + "原招式通路 " + (on ? "开" : "关（全部走数值重放）"));
            return on;
        }
    }

    private sealed class Pack
    {
        internal Type Type = null!;
        internal MonsterModel Model = null!;
        internal Dictionary<string, MonsterState> States = new(StringComparer.Ordinal);
        internal Creature? Bound;
    }

    private static readonly Dictionary<string, Pack?> Cache = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Warned = new(StringComparer.Ordinal);
    private static readonly FieldInfo? CreatureField =
        typeof(MonsterModel).GetField("_creature", BindingFlags.Instance | BindingFlags.NonPublic);

    private static int _ok, _fail;

    /// <summary>尝试用原作者那段招式代码出手。true = 已经跑完（调用方不要再重放数值）。</summary>
    internal static async Task<bool> TryPerformAsync(string poolMoveId, Creature? self, IReadOnlyList<Creature>? targets)
    {
        if (!Enabled || self is null || targets is null || targets.Count == 0) return false;
        if (!GuSeerPoolAdapter.TryGetSource(poolMoveId, out string monsterCls, out string origId)) return false;

        Pack? pack = GetPack(monsterCls);
        if (pack is null) return false;
        if (!pack.States.TryGetValue(origId, out MonsterState? st) || st is not MoveState move) return false;

        try
        {
            // 攻击者换成我们的修士：原招式代码里所有 this.Creature 都指向它
            if (!ReferenceEquals(pack.Bound, self))
            {
                CreatureField?.SetValue(pack.Model, self);
                pack.Bound = self;
            }
            await move.PerformMove(targets);
            _ok++;
            return true;
        }
        catch (Exception e)
        {
            _fail++;
            if (Warned.Add(monsterCls + "|" + origId))
                GD.PrintErr(Tag + "原招式执行失败（回落数值重放）" + monsterCls + "." + origId + ": " + e.GetType().Name + " " + e.Message);
            return false;
        }
    }

    private static Pack? GetPack(string monsterCls)
    {
        if (Cache.TryGetValue(monsterCls, out Pack? cached)) return cached;

        Pack? made = null;
        try
        {
            Assembly? asm = GuSeerBridge.LoadedAssembly;
            Type? t = asm?.GetType("seer.Monsters." + monsterCls, false)
                      ?? asm?.GetType("seer.Monsters." + monsterCls + "Monster", false);
            if (t is not null && typeof(MonsterModel).IsAssignableFrom(t))
            {
                var mm = (MonsterModel?)Activator.CreateInstance(t);
                MethodInfo? gen = typeof(MonsterModel).GetMethod("GenerateMoveStateMachine",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var machine = gen?.Invoke(mm, null) as MonsterMoveStateMachine;
                if (mm is not null && machine is not null)
                {
                    made = new Pack { Type = t, Model = mm, States = machine.States };
                }
            }
        }
        catch (Exception e)
        {
            if (Warned.Add(monsterCls))
                GD.PrintErr(Tag + "原招式装载失败 " + monsterCls + ": " + e.GetType().Name + " " + e.Message);
        }

        Cache[monsterCls] = made;
        return made;
    }

    /// <summary>启动自检：把"能装出几只原怪物 / 共拿到多少条原 move id"打进日志（不需要进战斗）。</summary>
    internal static void SelfCheck()
    {
        if (!Enabled) return;
        _ = Task.Run(() =>
        {
            int packs = 0, moves = 0, total = 0, mapped = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in GuSeerData.Moves)
            {
                total++;
                if (seen.Add(m.Monster))
                {
                    Pack? p0 = GetPack(m.Monster);
                    if (p0 is not null) { packs++; moves += p0.States.Count; }
                }
                Pack? p = GetPack(m.Monster);
                if (p is not null && p.States.ContainsKey(m.Id)) mapped++;
            }
            GD.Print(Tag + "原招式自检：可装载 " + packs + " 只 / 共 " + moves + " 条原 move id"
                     + "；招式映射 " + mapped + "/" + total
                     + "；已实跑 " + _ok + " 次，失败 " + _fail + " 次");
        });
    }
}
