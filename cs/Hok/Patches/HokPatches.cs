using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using GuZhenRenWujiGuzhenrenChar.Hok.Core;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Patches
{
    /// <summary>
    /// Harmony 接入点。
    /// ★ 用「逐个补丁手动挂」而不是 PatchAll：PatchAll 里只要有一个 target 方法名对不上，
    ///   整批补丁都会装不上（错一条全崩）。这里每条独立 try，失败只丢这一条并记日志。
    /// ★ target 方法名是推断值，真机报错时只改本文件。
    /// </summary>
    public static class HokPatches
    {
        public const string HarmonyId = "hokequip.patches";

        /// <summary>
        /// 第 198 轮重写：旧版 6 条挂点写的是 0.107 的方法名（<c>Creature.TakeDamage</c> /
        /// <c>DealDamage</c> / <c>Die</c> / <c>OnTurnStart</c>、<c>CardModel.OnPlayCard</c>），
        /// 反射实测 0.115 **这些方法全部不存在** → 装机后只有商店能开，装备数值全不生效。
        /// 现在只保留 1 条真实存在的挂点：<c>Hook.BeforeCombatStart</c>（与本模组 GuBenchBoost 同款，实测可用），
        /// 在开战时给玩家挂 <c>HokEquipPower</c>；伤害/护甲/吸血/复活全部走该 Power 的钩子：
        ///   ModifyDamageAdditive / ModifyDamageMultiplicative / ModifyHpLostBeforeOsty /
        ///   BeforeAttack + AfterAttack / AfterDamageGiven / ShouldDie + AfterPreventingDeath。
        /// </summary>
        public static void Install()
        {
            var h = new Harmony(HarmonyId);
            int ok = 0, fail = 0;

            try
            {
                var target = AccessTools.Method(typeof(MegaCrit.Sts2.Core.Hooks.Hook),
                    nameof(MegaCrit.Sts2.Core.Hooks.Hook.BeforeCombatStart));
                var pm = typeof(HokEquipCombatPatch).GetMethod("AfterCombatStart",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

                if (target is null || pm is null)
                {
                    fail++;
                    HokLog.Warn($"[GuZhenRenWujiGuzhenrenChar.Hok] 开战挂点缺失（Hook.BeforeCombatStart={target is not null}，补丁方法={pm is not null}）");
                }
                else
                {
                    h.Patch(target, postfix: new HarmonyMethod(pm));
                    ok++;
                }
            }
            catch (Exception e)
            {
                fail++;
                HokLog.Warn($"[GuZhenRenWujiGuzhenrenChar.Hok] 开战挂点异常：{e.Message}");
            }

            // 战斗结束：清 InCombat + 收起商店（没有它，B 键状态与面板可能跨战斗残留）
            try
            {
                var endTarget = AccessTools.Method(typeof(MegaCrit.Sts2.Core.Hooks.Hook),
                    nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterCombatEnd));
                var endPm = typeof(HokEquipCombatPatch).GetMethod("AfterCombatEndPostfix",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

                if (endTarget is null || endPm is null)
                {
                    fail++;
                    HokLog.Warn($"[GuZhenRenWujiGuzhenrenChar.Hok] 战斗结束挂点缺失（Hook.AfterCombatEnd={endTarget is not null}，补丁方法={endPm is not null}）");
                }
                else
                {
                    h.Patch(endTarget, postfix: new HarmonyMethod(endPm));
                    ok++;
                }
            }
            catch (Exception e)
            {
                fail++;
                HokLog.Warn($"[GuZhenRenWujiGuzhenrenChar.Hok] 战斗结束挂点异常：{e.Message}");
            }

            HokLog.Info($"[GuZhenRenWujiGuzhenrenChar.Hok] 0.115 真实挂点 {ok} 条已挂、{fail} 条未挂（开战挂 Power + 结算清状态）；旧版 TakeDamage/DealDamage 挂点已停用，装备数值改走 HokEquipPower 钩子");
        }

        /// <summary>按方法名逐个尝试，命中第一个就挂；返回是否挂上。</summary>
        private static bool Patch(Harmony h, Type target, string[] names,
            Type patchType, string patchMethod, bool prefix, string label)
        {
            var pm = patchType.GetMethod(patchMethod,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (pm == null)
            {
                HokLog.Warn($"[GuZhenRenWujiGuzhenrenChar.Hok] {label}：补丁方法 {patchType.Name}.{patchMethod} 不存在");
                return false;
            }

            foreach (var name in names)
            {
                try
                {
                    var mi = target.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                        .FirstOrDefault(m => m.Name == name && !m.IsGenericMethodDefinition);
                    if (mi == null) continue;

                    var hm = new HarmonyMethod(pm);
                    h.Patch(mi, prefix ? hm : null, prefix ? null : hm);
                    return true;
                }
                catch (Exception e)
                {
                    HokLog.Warn($"[GuZhenRenWujiGuzhenrenChar.Hok] {label} 挂载异常（{name}）：{e.Message}");
                }
            }
            return false;
        }
    }

    /// <summary>卡牌打出：转发给 HokCombatHooks.OnCardPlayed（攻击/技能判定靠 CardType）。</summary>
    internal static class CardPlayedPatch
    {
        private static void Postfix(CardModel __instance)
        {
            try
            {
                HokCombatEventBridge.EnsureCombatStarted();
                var player = HokApi.LocalPlayer() as Creature;
                if (player == null) return;

                bool isAttack = IsAttack(__instance);
                var target = HokApi.Enemies().FirstOrDefault();
                HokCombatHooks.OnCardPlayed(player, isAttack, target, HokLastHit.Dealt, HokLastHit.WasCrit);
            }
            catch (Exception e)
            {
                HokLog.Warn("[GuZhenRenWujiGuzhenrenChar.Hok] OnPlayCard 转发失败：" + e.Message);
            }
        }

        private static bool IsAttack(CardModel c)
        {
            var t = c.GetType().GetProperty("CardType")?.GetValue(c)?.ToString();
            return !string.IsNullOrEmpty(t) && t!.IndexOf("Attack", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>受到伤害：护甲/魔抗固定减免（玩家与怪物各走各的数值）。</summary>
    internal static class TakeDamagePatch
    {
        private static void Prefix(Creature __instance, ref int amount)
        {
            try
            {
                if (amount > 0)
                    amount = HokDamagePipeline.Incoming(__instance, amount, true, HokLastHit.Attacker);
                HokLastHit.Dealt = amount;
            }
            catch { /* 装备未就绪时忽略 */ }
        }
    }

    /// <summary>回合开始：玩家走装备钩子；怪物走回血 / 红莲斗篷光环。</summary>
    internal static class TurnStartPatch
    {
        private static void Postfix(Creature __instance)
        {
            try
            {
                HokCombatEventBridge.EnsureCombatStarted();
                var player = HokApi.LocalPlayer() as Creature;
                if (ReferenceEquals(__instance, player)) HokCombatHooks.OnTurnStart(__instance);
                else HokDamagePipeline.EnemyTurnStart(__instance, player);
            }
            catch { }
        }
    }

    /// <summary>
    /// 记录攻击方与本次伤害，并在「玩家发起」时把装备加成算进伤害。
    /// ★ 用 object[] __args 而不是具名参数：DealDamage 的真实签名不知道（可能是 (Creature,int) 或 (int)），
    ///   __args 方案对两种签名都不报编译错，只在运行期按「第一个 int 参数 = 伤害」处理。
    ///   真机上若伤害没变化，就把 Config.ApplyDamagePipeline 打开检查 args 顺序。
    /// </summary>
    internal static class DealDamagePatch
    {
        private static void Prefix(Creature __instance, object[] __args)
        {
            HokLastHit.Attacker = __instance;
            try
            {
                if (!HokEquipConfig.Current.ApplyDamagePipeline) return;
                var player = HokApi.LocalPlayer();
                if (!ReferenceEquals(__instance, player)) return;   // 玩家发起的伤害才加装备

                for (int i = 0; i < __args.Length; i++)
                {
                    if (__args[i] is not int dmg) continue;
                    var target = __args.OfType<Creature>().FirstOrDefault();
                    __args[i] = HokDamagePipeline.OutgoingAttack(__instance, target, dmg, out bool crit);
                    HokLastHit.WasCrit = crit;
                    break;
                }
            }
            catch (Exception e)
            {
                HokLog.Warn("[GuZhenRenWujiGuzhenrenChar.Hok] DealDamage 前缀失败：" + e.Message);
            }
        }

        private static void Postfix(Creature __instance, int __result)
        {
            HokLastHit.Dealt = __result;
            HokLastHit.Attacker = null;
        }
    }

    /// <summary>死亡拦截：Prefix 返回 false 阻止原方法，即「不死」。复活甲 / 名刀在 HokCombatHooks.OnDeath 判定。</summary>
    internal static class DeathPatch
    {
        private static bool Prefix(Creature __instance)
        {
            try
            {
                if (HokCombatHooks.OnDeath(__instance)) return false;
            }
            catch { }
            return true;
        }
    }

    internal static class HokLastHit
    {
        public static int Dealt;
        public static bool WasCrit;
        /// <summary>最近一次 DealDamage 的发起者，供 TakeDamage 判定「谁在打我」。</summary>
        public static Creature? Attacker;
    }
}