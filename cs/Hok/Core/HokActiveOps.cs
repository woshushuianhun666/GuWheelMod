// 主动装备（辉月 / 纯净苍穹 / 冲击铠甲这一类「按一下开效果」）的战斗内实现。
//
// ── 为什么单独一个文件 ──
//   装备表里 9 件带 Active / ActiveCd / ActiveDesc，但旧代码 `TryUseActive` 全仓 0 处调用，
//   所以它们只是「纯数值件」，和王者差的就是这一块。
//
// ── 冷却的写法（参考本机圣主模组十二符咒，见 workspace 记录的 EnemyIntentControlHelper / HorseTalisman）──
//   1) 冷却存「剩余回合数」，不是「就绪回合号」；
//   2) 每个玩家回合开始掉 1（HokEquipEngine.TickActiveCooldowns）；
//   3) 开战清 0（HokEquipEngine.OnCombatEnd + 本类 ResetAll）；
//   4) 眩晕走本体命令 CreatureCmd.Stun(enemy, null)，与符咒里「同步眩晕跳过敌人行动」同一口径。
//
// ── 三条状态都是「本回合」有效，跨回合自动失效 ──
//   HalfTakenTurn / AttackUpTurn / ImmuneTurn 存的是「生效的那一回合号」，
//   判定用 Turn == 存值，回合号一变自然失效，不需要额外清理。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using GuZhenRenWujiGuzhenrenChar.Hok.Data;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core;

/// <summary>主动装备的开关状态 + 9 件主动效果落点。</summary>
public static class HokActiveOps
{
    /// <summary>当前玩家回合号（HokCombatHooks 维护，0 = 不在战斗）。</summary>
    public static int Turn { get; set; }

    /// <summary>受伤减半生效到这一回合（纯净苍穹）。</summary>
    public static int HalfTakenTurn { get; set; } = -1;

    /// <summary>攻击牌 +50% / 受伤 +25% 生效到这一回合（逐日之弓）。</summary>
    public static int AttackUpTurn { get; set; } = -1;

    /// <summary>免疫全部伤害生效到这一回合（辉月·金身）。</summary>
    public static int ImmuneTurn { get; set; } = -1;

    public static bool TakenHalf => Turn > 0 && HalfTakenTurn == Turn;
    public static bool AttackUp => Turn > 0 && AttackUpTurn == Turn;
    public static bool Immune => Turn > 0 && ImmuneTurn == Turn;

    public static void ResetAll()
    {
        Turn = 0;
        HalfTakenTurn = AttackUpTurn = ImmuneTurn = -1;
    }

    // ───────────── 入口：HUD 按钮 / 商店详情里的「使用主动」都走这里 ─────────────

    /// <summary>
    /// 使用一件主动装备。返回给玩家看的提示（空串 = 不可用，调用方据此不刷新）。
    /// </summary>
    public static string Use(string id)
    {
        var def = EquipIndex.Get(id);
        if (def is null || !def.IsActive) return "";
        var eng = HokEquipEngine.Instance;
        if (!eng.IsEquipped(id)) return "";

        if (!HokApi.InCombat) return $"{def.Name}：只在战斗内可用";
        int left = eng.ActiveCdLeft(id);
        if (left > 0) return $"{def.Name}：冷却中，还需 {left} 回合";
        if (Turn <= 0) return $"{def.Name}：战斗未就绪";

        var player = LocalCreature();
        if (player is null || !player.IsAlive) return $"{def.Name}：找不到玩家";

        var enemies = HokApi.Enemies();
        string msg;
        try
        {
            msg = Apply(def, player, enemies);
        }
        catch (Exception e)
        {
            HokLog.Warn($"[HokEquip] 主动「{def.Name}」执行异常：{e.Message}");
            return $"{def.Name}：执行失败（见日志）";
        }

        if (string.IsNullOrEmpty(msg)) return "";

        if (eng.StartActiveCd(def))
            HokLog.Info($"[HokEquip] 主动已使用：{def.Name}（{def.Active}，冷却 {def.ActiveCd} 回合）→ {msg}");
        return $"{def.Name}：{msg}";
    }

    private static string Apply(EquipDef def, Creature player, Creature[] enemies)
    {
        switch (def.Id)
        {
            // 纯净苍穹：解除自身全部负面状态，本回合受到的伤害减半
            case "hok_chunjingcangqiong":
            {
                int n = CleanseAll(player);
                HalfTakenTurn = Turn;
                return $"解除 {n} 个负面状态，本回合受到伤害减半";
            }

            // 逐日之弓：本回合攻击牌伤害 +50%，受到伤害 +25%
            case "hok_zhurizhigong":
                AttackUpTurn = Turn;
                return "本回合攻击牌伤害 +50%（受到伤害 +25%）";

            // 辉月：本回合免疫全部伤害
            case "hok_huiyue":
                ImmuneTurn = Turn;
                return "本回合免疫全部伤害（金身）";

            // 炽热支配者：对全体敌人 8 点法术伤害（无视格挡）
            case "hok_chirezhipezhe":
            {
                int hit = 0;
                foreach (var e in enemies)
                {
                    if (e is null || !e.IsAlive) continue;
                    DealTrue(player, e, 8);
                    hit++;
                }
                return $"对 {hit} 名敌人造成 8 点法术伤害";
            }

            // 救赎之翼：回复 12 点生命
            case "hok_jiushuzhiyi":
                player.HealInternal(12);
                return "回复 12 点生命";

            // 奔狼纹章：抽 2 张牌并获得 1 点能量
            case "hok_benlangwenzhang":
                Call(player, "DrawCards", 2);
                Call(player, "GainEnergy", 1);
                return "抽 2 张牌、+1 能量";

            // 星泉：获得 10 点格挡
            case "hok_xingquan":
            {
                bool ok = Call(player, "GainBlock", 10) || Call(player, "GainBlockInternal", 10);
                return ok ? "获得 10 点格挡" : "格挡施加失败（见日志）";
            }

            // 形昭之鉴：全体敌人 2 层破甲
            case "hok_xingzhaozhijian":
            {
                int hit = 0;
                foreach (var e in enemies)
                {
                    if (e is null || !e.IsAlive) continue;
                    HokApi.AddPower<Powers.HokArmorBreakPower>(e, 2);
                    hit++;
                }
                return $"使 {hit} 名敌人获得 2 层破甲";
            }

            // 冲击铠甲：眩晕全体敌人 1 回合（本体命令 CreatureCmd.Stun，同符咒口径）
            case "hok_chongjikaijia":
            {
                var targets = enemies.Where(e => e is not null && e.IsAlive && e.Monster is not null).ToArray();
                if (targets.Length == 0) return "没有可眩晕的敌人";
                _ = StunAll(targets);
                return $"眩晕 {targets.Length} 名敌人 1 回合";
            }
        }

        return "";
    }

    private static async Task StunAll(Creature[] enemies)
    {
        int ok = 0, fail = 0;
        foreach (var e in enemies)
        {
            try
            {
                await CreatureCmd.Stun(e, null);
                ok++;
            }
            catch (Exception ex)
            {
                fail++;
                HokLog.Warn($"[HokEquip] 冲击铠甲眩晕失败（{e?.Name}）：{ex.Message}");
            }
        }
        HokLog.Info($"[HokEquip] 冲击铠甲：眩晕成功 {ok} / 失败 {fail}");
    }

    // ───────────── 小工具 ─────────────

    private static Creature? LocalCreature()
    {
        var p = HokApi.LocalPlayer();
        if (p is Creature c) return c;
        if (p is null) return null;
        try
        {
            var pi = p.GetType().GetProperty("Creature", BindingFlags.Public | BindingFlags.Instance);
            return pi?.GetValue(p) as Creature;
        }
        catch { return null; }
    }

    /// <summary>清掉身上所有 Debuff 类 Power（王者「解除负面状态」），返回清掉的条数。</summary>
    private static int CleanseAll(Creature player)
    {
        int n = 0;
        try
        {
            foreach (var p in player.Powers.ToArray())
            {
                if (p is null) continue;
                if (p.Type != PowerType.Debuff) continue;
                try
                {
                    _ = PowerCmd.Remove(p);
                    n++;
                }
                catch { }
            }
        }
        catch (Exception e) { HokLog.Warn("[HokEquip] 解除负面失败：" + e.Message); }
        return n;
    }

    private static bool Call(Creature c, string method, int arg)
    {
        try
        {
            var m = c.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.Instance);
            if (m is null || m.GetParameters().Length != 1) return false;
            m.Invoke(c, new object[] { arg });
            return true;
        }
        catch (Exception e)
        {
            HokLog.Warn($"[HokEquip] {method} 调用失败：{e.Message}");
            return false;
        }
    }

    private static void DealTrue(Creature from, Creature to, int n)
    {
        try
        {
            var m = from.GetType().GetMethod("DealUnblockedDamage");
            if (m is null) return;
            var ps = m.GetParameters();
            if (ps.Length == 2 && ps[0].ParameterType == typeof(Creature))
                m.Invoke(from, new object[] { to, n });
            else
                m.Invoke(from, new object[] { n });
        }
        catch (Exception e) { HokLog.Warn("[HokEquip] 主动伤害失败：" + e.Message); }
    }
}