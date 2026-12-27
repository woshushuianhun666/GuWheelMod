// ─────────────────────────────────────────────────────────────────────────────
//  永生·授予层（第116轮 · 修「永世不屈整套零触发」第三条根因）
//
//  问题：`GuYongSheng.ApplyToMe()` 在**本模组 cs/ 里没有任何调用方**（全库 grep 只有定义）。
//    唯一调用方是另一工程的外部空窍链 `guzhenren\charextra\GuChainBridge.cs:73
//    ApplyYongSheng()`，由 `GuKongQiaoChain.cs:126 if (Rank >= 10)` 反射调进来。
//    实测游戏 mods 下已装的 10 个模组 dll **没有一个含 GuChainBridge 符号** ⇒ 那条链
//    从未装机 ⇒ 授予入口是死路 ⇒ buff 从来没挂过 ⇒ 整套闸门当然零触发。
//
//  修法：授予由**本模组自己发起**，不再依赖外部链。外部链入口保留不动
//    （哪天它真装机了，仍可反射调 ApplyToMe，两条路幂等不冲突 —— ApplyToMe 已加
//     "本场已有永生则跳过"）。
//
//  挂载点：Hook.BeforeCombatStart(IRunState, ICombatState?) 的 **Postfix**
//    照 GuLiuPaiBuffPatch.cs:129-148 的**已实机验证**写法。
//    ⚠ 必须 Postfix：本体 Hook.BeforeCombatStart 内会先 await 逐模型跑完，
//      Prefix 时单位可能还没装配好 Creature（该文件顶部注释已记这条）。
//
//  门槛：GuEconomy.Rank >= GuYongSheng.NeedRankNow（缺省 9，可用
//    gu_settings.json 的 yongsheng_need_rank 覆盖）。
//    ★为什么不写死 10：我方转数被 GuXianQiao.cs(6..9) / GuRelics.cs:43(1..9) 两处
//      Math.Clamp 硬钳死，成尊劫成功也只有 Math.Max(Rank,9)，且全库没有
//      GuProgress.cs:97 期待的 GuXianQiao10 类 ⇒ 门槛 10 = 永不授予 = 继续零触发。
//      9 转 = 渡完成尊劫后的最高修为，语义仍是"修为到顶才给永生"。
//
//  ★已登记 ModEntry Group1 白名单（漏登记＝静默跳过，第 51 轮音乐盒/第 115 轮流派教训）。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
public static class GuYongShengGrantPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState)
    {
        try
        {
            if (combatState is null)
            {
                GD.Print("[永生] 开战授予：combatState 为空 ⇒ 跳过");
                return;
            }

            int need = GuYongSheng.NeedRankNow;
            int rank = GuEconomy.Rank;
            if (rank < need)
            {
                // ★必须清台账：台账只有置位没有撤销的话，上一场达标局留下的 granted 会漏到
                //   这一场，维持补丁就会给不达标玩家补挂永生（四道闸门跟着一起生效）。
                GuYongShengRules.OnRevoke();
                GD.Print($"[永生] 开战检查：当前 {rank} 转 < 门槛 {need} 转 ⇒ 不授予");
                return;
            }

            GuYongSheng.ApplyToMe();
        }
        catch (Exception e) { GD.PrintErr("[永生] 开战授予补丁异常: " + e.Message); }
    }
}
