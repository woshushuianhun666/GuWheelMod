// GuTianJiRunHooks —— 天机「开局绑定」的两个落点（R1076 / 2026-12-27）。
//
// 为什么要有这个文件：
//   GuTianJiWiring.OnRunStart 从 R997 落地到 R1067 一直零调用者（全树 grep 只有定义，
//   连它自己的注释都说「靠 SaveRun/LoadRun/OnRunStart 喂进来」，但没人喂）。
//   后果不是"少打一行日志"，而是：
//     GuSysIdentity._current 恒为 null → 面板/开场/遗物全走 CurrentOrFallback() = FromSeed(0)
//     → 每一局显示的都是同一个名字（0 号种子）。
//   证据链：godot.log 里没有任何「[天机] 系统身份」行；账上「开机 0 次」（CountBoot 在 OnRunStart 里）。
//
// 落点选择：
//   新局：NGame.StartNewSingleplayerRun 的 Postfix —— 与 GuWheelNewRunPatch /
//         GuEcoNewRunPatch / GuThreePathsResetPatch 同一处，签名里直接给 seed 字符串。
//         ⚠ 本补丁不判角色：系统是「所有角色通用初始遗物」，别的角色进局也得有名字。
//   读档：RunManager.SetUpSavedSingleplayer 的 Postfix —— 与 GuAtomLoadRunPatch /
//         GuThreePathsLoadPatch 同一处；读档不经 StartNewSingleplayerRun。
//         这里只在「还没绑身份」时补，已绑且种子一致就什么都不做（见 BootResume）。
//
// 纪律：全程 try/catch，失败只打日志、绝不拖垮开局。

using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;

namespace GuWheelMod.TianJi
{
    /// <summary>新开单人局：把本局 seed 交给天机层派生「它」的名字，再放穿越音。</summary>
    [HarmonyPatch(typeof(NGame), nameof(NGame.StartNewSingleplayerRun))]
    public static class GuTianJiNewRunPatch
    {
        [HarmonyPostfix]
        private static void AfterNewRun(NGame __instance, Player player, string seed)
        {
            try
            {
                GuTianJiWiring.BootNewRun(seed);
            }
            catch (Exception e) { GD.PrintErr("[天机] 新局绑定失败: " + e.Message); }
        }
    }

    /// <summary>读档：进程重启后 _current 是空的，按存档/本局种子把同一个「它」复原。</summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpSavedSingleplayer))]
    public static class GuTianJiLoadRunPatch
    {
        [HarmonyPostfix]
        private static void AfterLoadRun(RunManager __instance)
        {
            try
            {
                if (__instance is null || !__instance.IsInProgress) return;
                GuTianJiWiring.BootResume(__instance.DebugOnlyGetState());
            }
            catch (Exception e) { GD.PrintErr("[天机] 读档绑定失败: " + e.Message); }
        }
    }
}
