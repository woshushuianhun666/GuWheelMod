// GuCombatMeterPatches —— 把「战斗日志」的四个数从本体 Hook 里抠出来（R1000）。
//
// 为什么单开一个文件：主树 cs\TianJi\GuNarrEnginePatches.cs 是七层共用的信号源，
// 只负责「通知」；这里是「计量」，语义不同，混在一起以后谁都不敢动。
// 四个 patch 全部 Postfix、全部 try/catch：计量失败绝不能让战斗流程挂掉。
//
// 抠的数（与 GuChronicle.Cmb 的签名一一对应）：
//   AfterPlayerTurnStart  → 回合数（只数宿主自己的回合）
//   AfterCurrentHpChanged → 输出（敌掉血）/ 承伤（宿主流血）
//   AfterDeath            → 击杀（倒下的不是宿主）
//   AfterCombatEnd        → 收账 → 写战志 → 写纪事

using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using GuTianJi.Chron;
using GuTianJi.Route;

namespace GuWheelMod.TianJi
{
    public static class GuCombatMeterPatch
    {
        /// <summary>计量器本体。没有它时所有 patch 静默——主树被别人编译进去也不会突然多话。</summary>
        public static readonly GuCombatMeter Meter = new GuCombatMeter();
        public static string LastError = "";
    }

    // ① 开打：清场
    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
    public static class GuMeterCombatStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState)
        {
            try
            {
                var p = GuNarrBridge.Host(runState);
                if (p is null) return;
                RoomKind kind = GuNarrBridge.KindOf(runState.CurrentRoom);
                if (kind != RoomKind.Combat && kind != RoomKind.Elite && kind != RoomKind.Boss) return;
                GuCombatMeterPatch.Meter.Begin(runState.TotalFloor);
            }
            catch (Exception e) { GuCombatMeterPatch.LastError = "meter.start:" + e.Message; }
        }
    }

    // ② 宿主回合开始：回合 +1
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
    public static class GuMeterTurnPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Player player)
        {
            try
            {
                if (player is null) return;
                if (GuNarrBridge.IsOurHost is not null && !GuNarrBridge.IsOurHost(player)) return;
                GuCombatMeterPatch.Meter.Turn();
            }
            catch (Exception e) { GuCombatMeterPatch.LastError = "meter.turn:" + e.Message; }
        }
    }

    // ③ 血量变化：分「我打的」和「我挨的」。只认掉血（delta<0），回血不算战绩。
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCurrentHpChanged))]
    public static class GuMeterHpPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Creature creature, decimal delta)
        {
            try
            {
                if (creature is null || delta >= 0m) return;
                var p = GuNarrBridge.Host(runState);
                if (p is null) return;

                int amount = (int)(-delta);
                bool inCombat = GuCombatMeterPatch.Meter.InCombat;
                if (ReferenceEquals(creature, p.Creature))
                {
                    if (inCombat) GuCombatMeterPatch.Meter.Got(amount);
                    // R1013：宿主这一下掉血之后，看看是不是跌破半血/三成/一成五了。
                    // 不判在不在战斗里：事件扣血扣到三成，也该有人吭声。
                    try { GuTianJiWiring.OnHostHurt(runState); }
                    catch (Exception e2) { GuCombatMeterPatch.LastError = "hurt.watch:" + e2.Message; }
                }
                else if (inCombat) GuCombatMeterPatch.Meter.Given(amount);
            }
            catch (Exception e) { GuCombatMeterPatch.LastError = "meter.hp:" + e.Message; }
        }
    }

    // ④ 有东西倒下：不是宿主就算击杀
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterDeath))]
    public static class GuMeterKillPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, Creature creature)
        {
            try
            {
                if (creature is null) return;
                if (!GuCombatMeterPatch.Meter.InCombat) return;
                var p = GuNarrBridge.Host(runState);
                if (p is null) return;
                if (ReferenceEquals(creature, p.Creature)) return;
                GuCombatMeterPatch.Meter.Kill();
            }
            catch (Exception e) { GuCombatMeterPatch.LastError = "meter.kill:" + e.Message; }
        }
    }

    // ⑤ 战斗结束：收账，写战志（三志 cmb 通道）+ 写纪事（我这场说了什么）
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
    public static class GuMeterCombatEndPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IRunState runState, CombatRoom room)
        {
            try
            {
                var meter = GuCombatMeterPatch.Meter;
                if (!meter.InCombat) return;
                var snap = meter.End();
                GuTianJiWiring.OnCombatEnded(snap.turns, snap.dealt, snap.taken, snap.kills, snap.floor, snap.verdict);
            }
            catch (Exception e) { GuCombatMeterPatch.LastError = "meter.end:" + e.Message; }
        }
    }
}
