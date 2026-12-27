// 道痕永久化补丁（2026-11-27 用户需求）。
//
// 用户原话：「道痕是永久的全局BUFF，跨战斗保留。不会被移除增益或正面效果等代码移除，是NONE。」
//
// 现实约束（已反编译核实，写在这里免得后人再查一遍）：
//   · 本体 **没有**「增益免疫移除」这套机制。PowerCmd.Remove（PowerCmd.cs:291）直接硬删，
//     不查任何虚方法；全仓没有 RemoveAllOfColor / purge / dispel 之类的命令。
//   · 唯一的移除豁免钩子是 PowerModel.ShouldPowerBeRemovedAfterOwnerDeath()（PowerModel.cs:642），
//     只在「主人死亡后清状态」这一种场景生效 → 已在 GuDaoHenPower 覆写为 false。
//   · PowerModel 随战斗结束一起销毁，所以**永久数值必须放在账本里**（GuDaoHen.Book），
//     由 GuEconomy 落盘 JSON → 跨战斗、跨读档都能恢复；Power 只是表现层。
//
// 因此"不会被移除"的实际保障是**自愈**：任何进入房间的时机，只要账本有数就把状态补回来。
// Sync 内部按差额补齐（幂等），重复调用不会翻倍。
#nullable enable
using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
public static class GuDaoHenPermanentPatch
{
    [HarmonyPostfix]
    private static void AfterRoom(MegaCrit.Sts2.Core.Runs.IRunState runState)
    {
        try
        {
            if (runState is null) return;
            Player? p = LocalContext.GetMe(runState);
            if (p is null || !GuWheelChars.IsWuji(p)) return;

            // 1) 老档补发：已经在局中但没有「被道痕」的，进房间时补上（新档由初始遗物补丁发放）
            EnsureRelic(p);

            // 2) 下限补齐（★2026-12-14 第39轮）：玩家道痕量级只有个位数，够不到境界表与倍率表的
            //    设计门槛（境界第一档 500 点、倍率每 100 点一档）⇒ 已开通道按 200×转数抬到下限。
            //    必须在 Sync 之前做：Sync 是按账面值下发层数的，先抬后发才能一次到位。
            GuDaoHen.EnsureFloor();

            // 3) 自愈：账本有数但身上没状态（上一场战斗结束被清了）→ 补回来
            if (GuDaoHen.Total > 0) GuDaoHenPower.Sync(GuDaoHen.Total);
        }
        catch (Exception e) { GD.PrintErr("[道痕] 永久化自愈失败: " + e.Message); }
    }

    private static void EnsureRelic(Player p)
    {
        try
        {
            if (p.Relics is null) return;
            foreach (var r in p.Relics)
                if (r is GuBeiDaoHenRelic) return;   // 已有
            _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain(ModelDb.Relic<GuBeiDaoHenRelic>().ToMutable(), p);
            GD.Print("[道痕] 老档补发「被道痕」遗物");
        }
        catch (Exception e) { GD.PrintErr("[道痕] 「被道痕」补发失败: " + e.Message); }
    }
}
