// 开战挂 HokEquipPower（第 198 轮追加）。
// 挂点用 Hook.BeforeCombatStart 的 Postfix —— 与本模组 GuBenchBoost 同一挂点，0.115 实测可用
//（原版的 Creature.OnTurnStart / TakeDamage 在 0.115 已不存在，反射实测）。
#nullable enable
using System;
using HarmonyLib;
using GuZhenRenWujiGuzhenrenChar.Hok.Core;
using GuZhenRenWujiGuzhenrenChar.Hok.Powers;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Patches
{
    /// <summary>开战给本地玩家挂 1 层装备数值载体（每场重挂，不写存档）。</summary>
    internal static class HokEquipCombatPatch
    {
        private static void AfterCombatStart(IRunState? runState, ICombatState? combatState)
        {
            try
            {
                if (combatState is null) return;

                Player? me = runState is null ? null : LocalContext.GetMe(runState);
                var c = me?.Creature;
                if (c is null) return;

                // ★先抓玩家：商店的金币、买卖、装备归属全从这里读（CombatManager 上没有 Player 属性）
                HokApi.CaptureCombat(me);

                // 本场复活甲重置
                var engine = HokEquipEngine.Instance;
                if (engine is not null) engine.ReviveUsed = false;

                // 装备开局效果（开局金、魔女斗篷护盾、怪物带装分配…）
                HokCombatHooks.OnCombatStart(c, HokApi.Enemies());

                if (c.GetPower<HokEquipPower>() is not null) return;

                // Postfix 是同步方法，Apply 是异步的 → 发出去不等（与本模组 GuBody 同做法）
                _ = PowerCmd.Apply<HokEquipPower>(new ThrowingPlayerChoiceContext(), c, 1m, c, null, true);

                HokLog.Info($"装备数值载体已挂：HokEquipPower（当前装备 {engine?.Used ?? 0} 件 / 6 格）");
                HokLog.Info($"商店可用：按 B 开关（金币 {HokApi.GetGold(me)}）");
            }
            catch (Exception e)
            {
                HokLog.Warn("开战挂装备 Power 失败: " + e.Message);
            }
        }

        /// <summary>
        /// 战斗结束（Hook.AfterCombatEnd）。用 object[] __args 接参，避免绑死房间类型名；
        /// 只做一件事：清战斗标记 + 关掉可能还开着的商店面板。
        /// </summary>
        private static void AfterCombatEndPostfix()
        {
            try
            {
                HokApi.ReleaseCombat();
                UI.HokShopState.CloseAll();
                HokLog.Info("战斗结束：装备商店已收起（装备与金币保留）");
            }
            catch (Exception e)
            {
                HokLog.Warn("战斗结束收尾失败: " + e.Message);
            }
        }
    }
}