using System;
using System.Collections;
using System.Reflection;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Core
{
    /// <summary>
    /// 战斗状态与事件桥。官方事件总线名字不确定，这里用反射宽松挂载：
    /// 找不到就退化为"靠 Harmony 补丁驱动"，不影响核心逻辑。
    /// </summary>
    public static class HokCombatEventBridge
    {
        public static bool InCombat { get; private set; }

        public static void Install()
        {
            try
            {
                HookCombatEvents();
            }
            catch (Exception e)
            {
                HokLog.Warn("事件桥挂载失败（改用补丁驱动）：" + e.Message);
            }
        }

        private static void HookCombatEvents()
        {
            // 尝试常见入口：CombatManager.Instance 上的事件
            var mgrType = Type.GetType("MegaCrit.Sts2.Core.Combat.CombatManager, MegaCrit.Sts2.Core");
            if (mgrType == null) return;

            var evStart = mgrType.GetEvent("CombatStarted", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
            var evEnd = mgrType.GetEvent("CombatEnded", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);

            var target = evStart?.AddMethod.IsStatic == true ? null : HokApi.CombatManager();
            if (evStart != null)
                evStart.AddEventHandler(target, (Action)(() => StartCombat()));
            if (evEnd != null)
                evEnd.AddEventHandler(target, (Action)(() => EndCombat()));
        }

        /// <summary>
        /// 兜底：官方事件名对不上时，只要观察到回合/出牌就认为进入战斗。
        /// 否则 InCombat 永远 false，B 键商店就永远打不开（怪物装备也分不到）。
        /// </summary>
        public static void EnsureCombatStarted()
        {
            if (!InCombat) StartCombat();
        }

        public static void StartCombat()
        {
            InCombat = true;
            var player = HokApi.LocalPlayer() as Creature;
            var enemies = HokApi.Enemies();
            HokCombatHooks.OnCombatStart(player, enemies);
            HokLog.Info($"战斗开始：已装备 {HokEquipEngine.Instance.Used} 件");
        }

        public static void EndCombat()
        {
            var player = HokApi.LocalPlayer() as Creature;
            HokCombatHooks.OnCombatEnd(player);
            InCombat = false;
        }
    }
}