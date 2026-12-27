// 流派境界 BUFF 的发放层（2026-11-29 用户需求）
//
// ── 挂接点 ──
//   Hook.BeforeCombatStart(IRunState, ICombatState?) 的 Postfix —— 与赛尔号
//   SeerPermanentBonusPatch 完全同一位置（子代理核实：SeerPermanentBonusPatch.cs:1600）。
//   ⚠ 必须是 **Postfix**：本体 Hook.BeforeCombatStart 里会先 `await model.BeforeCombatStart()`
//     逐模型跑完，Prefix 时战斗单位可能还没装配好 Creature。
//
// ── 为什么每场都要重挂 ──
//   本体 PowerModel 随战斗结束清空（GuAttributePowers.cs 顶部注释已记这条）。
//   「永久」不是靠 Power 常驻，而是靠**账本跨局存档 + 每场开战重新发放**：
//     玩家侧 → 道痕账本（GuDaoHen.Book，经遗物序列化落盘）→ 本场按最高一道道痕取档位
//     怪物侧 → 玩家当前转数（GuEconomy.Rank，同样落盘）→ 转数越高怪物境界越高
//
// ── 幂等 ──
//   每场只发一次；重复 Apply 会叠加层数 ⇒ 用 `PowerCmd.Apply` 前先判是否已有该 Power。
//   本体 PowerCmd.Apply 对同类型是「合并层数」语义（与附魔同构），所以这里只能发一次。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>流派境界 BUFF 的发放工具。全静态无状态。</summary>
internal static class GuLiuPaiBuff
{
    // ★2026-12-13 第115轮：原来是 static bool 只打一次日志，但静态字段**不随本局清零**
    //   （第 22 轮教训），第二局起就再也看不到任何证据，正好掩盖了「补丁压根没装」这件事。
    //   现在改成每场各打一行：一场最多两行，量极小，却是唯一能自证的证据。

    /// <summary>
    /// 给一个玩家挂上其「流派境界」永久减伤。已有同类型 Power 时跳过（幂等）。
    /// </summary>
    internal static async Task ApplyToPlayerAsync(PlayerChoiceContext ctx, Player p)
    {
        try
        {
            Creature? c = p.Creature;
            if (c is null || !c.IsAlive) return;

            int top = 0;
            try { top = GuDaoHen.Max; } catch { }
            int rank = 1;
            try { rank = GuEconomy.Rank; } catch { }

            // ★2026-12-14 第39轮：改双判据（道痕档 vs 转数档取较高），见 GuLiuPai.PlayerTierIndex。
            var tier = GuLiuPai.Current();
            int reduce = GuLiuPai.PlayerReduce(tier);
            string rankTier = GuLiuPai.MonsterTier(rank).Name;

            // ① 展示条：无论哪一档都发，让面板上永远能看见「流派境界」。
            //    这是用户"还是没有流派境界"的直接对症项。
            if (!HasPower<GuLiuPaiTierPower>(c))
                await PowerCmd.Apply<GuLiuPaiTierPower>(ctx, c, 1m, c, null, true);

            // ② 减伤条：0% 档（普通）不发，其余按档发；层数即百分点。
            if (reduce <= 0)
            {
                // 普通境界不发减伤，但要留一行证据：否则用户分不清「没到档」还是「补丁没装」。
                GD.Print($"[流派境界] 玩家 最高道痕 {top} / {rank} 转（转数档「{rankTier}」）→ 「{tier.Name}」（0% 档，不发减伤）");
                return;
            }

            if (HasPower<GuLiuPaiReducePower>(c))
            {
                GD.Print($"[流派境界] 玩家「{tier.Name}」已带减伤 {reduce}%（本场不重复发）");
                return;
            }
            await PowerCmd.Apply<GuLiuPaiReducePower>(ctx, c, reduce, c, null, true);
            GD.Print($"[流派境界] 玩家「{tier.Name}」（最高道痕 {top} / {rank} 转，转数档「{rankTier}」）→ 永久减伤 {reduce}% 已发放");
        }
        catch (Exception e) { GD.PrintErr("[流派境界] 玩家发放失败: " + e.Message); }
    }

    /// <summary>
    /// 给场上所有敌人挂上「流派境界」减伤与增伤。
    /// 境界按玩家当前转数递增（<see cref="GuLiuPai.MonsterTier"/>）。
    /// </summary>
    internal static async Task ApplyToMonstersAsync(PlayerChoiceContext ctx, ICombatState combat)
    {
        try
        {
            Player? player = combat.Players.FirstOrDefault();
            if (player is null) return;

            int rank;
            try { rank = GuEconomy.Rank; } catch { rank = 1; }

            var tier = GuLiuPai.MonsterTier(rank);
            int reduce = GuLiuPai.MonsterReduce(tier);
            int boost = tier.BoostPercent;

            // ★先 ToList 固化名单：下面连续 await Apply，期间怪物可能死亡被移出集合，
            //   直接 foreach 活集合会「集合已被修改」（GuAttributePowers.cs:150 已记这条教训）。
            List<Creature> enemies = combat.HittableEnemies.ToList();
            int hit = 0;

            foreach (Creature e in enemies)
            {
                if (e is null || !e.IsAlive) continue;
                // ★★2026-12-14 第41轮：怪物增益总开关。
                //   用户口径「关掉就相当于原版的杀戮尖塔怪物」⇒ 关掉时普通怪不再吃我方流派境界；
                //   但「尊者的 BUFF 和相关机制不会受这些设置的影响」⇒ 尊者一律放行。
                //   先判尊者再做否定，保证尊者行为与改动前逐字一致。
                //   ★第198轮：改用 GuGurenRules.LooksLikeZunzhe，让「前有古人」扮演出来的尊者
                //     同样算尊者。这里发放的两项（怪物减伤 / 怪物增伤）都只挂在怪物**自身**，
                //     不作用于攻击者，故放开安全（对比：荆棘 / 同生共死 / 常驻守护会反噬玩家，已另外加闸）。
                if (!GuModSettings.MonsterBuffsActive() && !GuGurenRules.LooksLikeZunzhe(e)) continue;
                try
                {
                    if (reduce > 0 && !HasPower<GuMonsterLiuPaiReducePower>(e))
                        await PowerCmd.Apply<GuMonsterLiuPaiReducePower>(ctx, e, reduce, e, null, true);
                    if (boost > 0 && !HasPower<GuMonsterLiuPaiBoostPower>(e))
                        await PowerCmd.Apply<GuMonsterLiuPaiBoostPower>(ctx, e, boost, e, null, true);
                    hit++;
                }
                catch (Exception ex) { GD.PrintErr("[流派境界] 单只怪物发放失败: " + ex.Message); }
            }

            GD.Print($"[流派境界] 怪物「{tier.Name}」（玩家 {rank} 转）→ 减伤 {reduce}% / 增伤 {boost}%，共 {hit} 只");
        }
        catch (Exception e) { GD.PrintErr("[流派境界] 怪物发放失败: " + e.Message); }
    }

    /// <summary>判断该单位身上是否已有指定 Power（防重复叠加）。</summary>
    private static bool HasPower<T>(Creature c) where T : PowerModel
    {
        try { return c.Powers.Any(pw => pw is T); }
        catch { return false; }
    }
}

/// <summary>
/// 每场战斗开始重挂流派境界 BUFF。
/// 挂 <c>Hook.BeforeCombatStart(IRunState, ICombatState?)</c> 的 Postfix。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
public static class GuLiuPaiBuffPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState)
    {
        try
        {
            if (combatState is null) return;

            // 用一个无副作用的 choice context：这里没有玩家交互，只需满足 API 形参。
            var ctx = new ThrowingPlayerChoiceContext();

            foreach (Player p in combatState.Players)
                _ = GuLiuPaiBuff.ApplyToPlayerAsync(ctx, p);

            _ = GuLiuPaiBuff.ApplyToMonstersAsync(ctx, combatState);
        }
        catch (Exception e) { GD.PrintErr("[流派境界] 开战发放补丁异常: " + e.Message); }
    }
}