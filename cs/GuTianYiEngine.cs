// 天意侵蚀 · 计数引擎（2026-11-29 第43轮）。
//
// 直接对应赛尔号 SeerFallenCountHelper.AddFallen：
//   · oldCount / 100  与  newCount / 100  的差 = 本次跨过的里程碑数
//   · 每跨一个 → 挂「混沌化身」(若没有) + 抽 1 张牌
//   · 随后若没有「魔君接管」→ 挂上，并立刻 RunTakeover 执行代打
//
// 本模组按用户需求改成：
//   · 阈值 99（不是 100）：跨越判定用 (n/99) 的差，与赛尔号完全同构，只换除数
//   · 每次跨越：挂「天道化身」（永久到战斗结束）+ 抽 9 张 + 3 点能量 + 立即天道代打
//
// ★重入保护（赛尔号没有这一层，我们必须加）：
//   代打会打出牌，而打出牌又会加天意侵蚀（遗物「每打出 1 张牌 +9」）。
//   若不设闸门，代打 → 加侵蚀 → 又跨阈值 → 又代打 → 无限递归。
//   赛尔号没这问题是因为它的堕落值只由特定卡牌主动加，不由"出牌"自动加。
//   这里加 _adding 闸门：代打期间产生的侵蚀增量**照常记账**，但**不触发**新一轮代打，
//   代打结束后统一结算一次（见 FlushPending）。
#nullable enable
using System;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>天意侵蚀的计数与触发引擎。</summary>
internal static class GuTianYiEngine
{
    /// <summary>★重入闸门：代打进行中不再递归触发（见文件头说明）。</summary>
    private static bool _takeoverRunning;

    /// <summary>代打期间欠下的里程碑数，代打结束后补结算。</summary>
    private static int _pendingMilestones;

    /// <summary>本次战斗是否只允许触发一次代打（用户："持续到你下个回合开始" ⇒ 一次代打覆盖到回合末）。</summary>
    private static bool _firedThisTurn;

    /// <summary>回合号，用于判定"下个回合开始"重置。</summary>
    private static int _turnStamp;

    /// <summary>取当前天意侵蚀层数（对应 SeerFallenCountHelper.GetFallenCount）。</summary>
    internal static int GetCount(Player? player)
    {
        try
        {
            if (player?.Creature is null) return 0;
            var id = ModelDb.GetId(typeof(GuTianYiErosionPower));
            var p = player.Creature.GetPower(id);
            return p is null ? 0 : Math.Max(0, (int)p.Amount);
        }
        catch { return 0; }
    }

    /// <summary>
    /// 加天意侵蚀（对应 SeerFallenCountHelper.AddFallen）。
    /// amount = 本次增加的点数；cardSource 仅用于归因日志。
    /// </summary>
    internal static async Task AddAsync(PlayerChoiceContext ctx, Player? player, int amount, CardModel? cardSource)
    {
        try
        {
            if (player?.Creature is null || amount <= 0) return;
            var self = player.Creature;
            if (self.IsDead || !self.IsAlive) return;
            if (self.CombatState is null) return;

            // ── 读数：加之前 ──
            int oldCount = GetCount(player);

            // ── 真正加层 ──
            try
            {
                await PowerCmd.Apply<GuTianYiErosionPower>(ctx, self, amount, self, cardSource, true);
            }
            catch (Exception e) { GD.PrintErr("[天意] 加侵蚀失败: " + e.Message); return; }

            int newCount = GetCount(player);
            if (newCount <= oldCount) newCount = oldCount + amount;   // 兜底（读不到就按算术算）

            // ── 跨阈值判定（与赛尔号同构，除数换成 99）──
            const int T = GuTianYiErosionPower.Threshold;
            int before = oldCount / T;
            int after = newCount / T;
            int crossed = after - before;
            if (crossed <= 0) return;

            GD.Print($"[天意] 侵蚀 {oldCount} → {newCount}，跨过 {crossed} 个 {T} 层里程碑");

            // 代打中：只记账，不触发（否则无限递归）
            if (_takeoverRunning)
            {
                _pendingMilestones += crossed;
                GD.Print("[天意] 代打进行中，本次触发延后结算（防递归）");
                return;
            }

            // 每个跨越都补一份奖励；代打只执行一次（用户："持续到你下个回合开始"）
            for (int i = 0; i < crossed; i++)
                await GrantAsync(ctx, player, cardSource);

            await FireTakeoverAsync(ctx, player);
        }
        catch (Exception e) { GD.PrintErr("[天意] AddAsync 整体失败: " + e.Message); }
    }

    /// <summary>
    /// 单次跨越的奖励（用户②）：
    ///   ① 获得天道化身（永久到战斗结束，重复获得只叠层不重复创建）
    ///   ② 抽 9 张牌
    ///   ③ 获得 3 点能量
    /// </summary>
    private static async Task GrantAsync(PlayerChoiceContext ctx, Player player, CardModel? src)
    {
        var self = player.Creature!;

        // ① 天道化身（对应「获得混沌化身」，但按用户要求常驻到战斗结束）
        try
        {
            await PowerCmd.Apply<GuTianDaoHuaShenPower>(ctx, self, 1m, self, src, true);
            GD.Print("[天意] 获得【天道化身】");
        }
        catch (Exception e) { GD.PrintErr("[天意] 挂天道化身失败: " + e.Message); }

        // ② 抽 9 张牌
        try
        {
            await CardPileCmd.Draw(ctx, 9m, player, false);
            GD.Print("[天意] 抽取 9 张牌");
        }
        catch (Exception e) { GD.PrintErr("[天意] 抽牌失败: " + e.Message); }

        // ③ 3 点能量
        try
        {
            await PlayerCmd.GainEnergy(3m, player);
            GD.Print("[天意] 获得 3 点能量");
        }
        catch (Exception e) { GD.PrintErr("[天意] 加能量失败: " + e.Message); }
    }

    /// <summary>执行一次天道代打（带重入闸门 + 结束后补结算）。</summary>
    private static async Task FireTakeoverAsync(PlayerChoiceContext ctx, Player player)
    {
        if (_firedThisTurn && _turnStamp == CurrentTurn(player))
        {
            GD.Print("[天意] 本回合已触发过代打，跳过（持续到下回合开始）");
            return;
        }

        _takeoverRunning = true;
        _firedThisTurn = true;
        _turnStamp = CurrentTurn(player);
        try
        {
            await GuTianDaoDaiDa.RunAsync(ctx, player);
        }
        catch (Exception e) { GD.PrintErr("[天意] 代打失败: " + e.Message); }
        finally
        {
            _takeoverRunning = false;
        }

        // 代打期间欠下的里程碑：这里一次性补奖励（仍不再触发代打，避免链式爆开）
        if (_pendingMilestones > 0)
        {
            int n = _pendingMilestones;
            _pendingMilestones = 0;
            GD.Print("[天意] 补结算代打期间欠下的 " + n + " 个里程碑奖励");
            for (int i = 0; i < n; i++)
            {
                try { await GrantAsync(ctx, player, null); }
                catch (Exception e) { GD.PrintErr("[天意] 补发奖励失败: " + e.Message); }
            }
        }
    }

    private static int CurrentTurn(Player player)
    {
        try
        {
            // 本体 CombatState 上的回合字段叫 RoundNumber（CombatState.cs:601）；
            // 玩家侧的 PlayerCombatState.TurnNumber 也可用，这里优先取战斗层。
            var st = player.Creature?.CombatState;
            if (st is null) return 0;
            return st.RoundNumber;
        }
        catch { return 0; }
    }

    /// <summary>回合边界清理：玩家新回合开始 → 允许下一轮代打（"持续到你下个回合开始"）。</summary>
    internal static void OnPlayerTurnStart()
    {
        try
        {
            _firedThisTurn = false;
            _pendingMilestones = 0;
        }
        catch (Exception e) { GD.PrintErr("[天意] 回合清理失败: " + e.Message); }
    }

    /// <summary>战斗开始/结束重置（每场战斗独立累计 ⇒ 新战斗从 0 重新累）。</summary>
    internal static void ResetCombat()
    {
        _takeoverRunning = false;
        _pendingMilestones = 0;
        _firedThisTurn = false;
        _turnStamp = 0;
    }
}