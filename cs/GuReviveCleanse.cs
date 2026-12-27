// ─────────────────────────────────────────────────────────────────────────────
//  复活净化（用户 2026-12-11 设定：我方模组只要是复活，就清除负面 BUFF）
//
//  语义：复活＝「重活一次」，所以复活回来的单位不该带着上一世的减益继续挨打。
//  与银狼「繁育」的区别（见 reference/silverwolf/银狼模组-专项机制深读.md §A）：
//    繁育是"分裂增殖"——锁血到 1 → 把自己 Kill(force=true) → 按快照生成 N 只子代，
//    死掉的那个是真的死了，所以负面随本体消失；我方复活是**同一个单位回血续命**，
//    负面 BUFF 不会自动消失，必须主动清。⇒ 这条净化是我方复活语义的**必要补丁**。
//
//  判据用本体的 TypeForCurrentAmount（PowerModel.cs:239 → :459），
//  而不是自己写名单：它会按层数正负与 AllowNegative 正确判定（本体 Misery.cs:27
//  筛减益用的就是同一个属性），这样虚弱/脆弱/迟缓/中毒/劫难/消亡等一律覆盖。
//
//  ★两处自我保护：
//   ① 跳过 self（正在触发复活的 Power 自己）。`GuMaerxiusiPower` 等未显式声明
//      PowerType 的类，其 TypeForCurrentAmount 可能被判成 Debuff，若不清除豁免
//      会出现"复活时把自己清掉 → 复活链断裂"的自毁。
//   ② 遍历前先 ToList() 快照——PowerCmd.Remove 会改动 Powers 集合，边遍历边删必炸。
//      （本体 Misery.cs 也是先 ClonePreservingMutability 再处理，同一个道理。）
//
//  ★两个入口的差别是时序，不是功能：
//   · 异步版给 PowerModel.AfterPreventingDeath（本体在 await 这个钩子，可以安全走
//     PowerCmd.Remove，带移除动画与 AfterRemoved）。
//   · 同步版给 GuEcoDeathBlockPatch —— 那是 Hook.ShouldDie 的 **Postfix（同步）**，
//     里面绝不能 await；该文件注释已记录过"异步复活会让 Kill 递归 10 次后抛异常"，
//     故同步版走 RemoveInternal()（纯数据摘除，与同文件已有的 SetMaxHpInternal 同族），
//     代价是没有移除动画。
//
//  红莲尊者 GuZunzheMonsters.AfterPreventingDeath **有意不接**：那里不是复活
//  （不回血，只是拦死并削 1/8 上限来解锁胜利条件），按"复活才净化"的设定不适用。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuReviveCleanse
{
    /// <summary>
    /// 复活时清除 owner 身上所有负面增益（异步版，供 AfterPreventingDeath 使用）。
    /// self = 正在触发复活的 Power，永不被清（防自毁）。
    /// </summary>
    internal static async System.Threading.Tasks.Task CleanseOnReviveAsync(Creature? owner, PowerModel? self)
    {
        // ★喊话必须在下面 `if (targets.Count == 0) return` **之前**——否则"复活时身上没负面"
        //   这一大类情况就漏喊了（用户要求是"复活就喊"，不是"清到东西才喊"）。
        //   只喊怪物（onlyMonster 默认 true）；玩家复活走同步版，按用户原话范围不喊。
        GuSplitShout.Shout(owner, "复活");

        var targets = Collect(owner, self);
        if (targets.Count == 0) return;
        foreach (PowerModel p in targets)
        {
            try { await PowerCmd.Remove(p); }
            catch (Exception e) { GD.Print("[蛊界复活净化] 移除失败 " + p.GetType().Name + ": " + e.Message); }
        }
        Log(owner, targets.Count, "异步");
    }

    /// <summary>
    /// 复活时清除负面增益（同步版，供 Hook.ShouldDie 的 Postfix 等**不可 await** 的位置）。
    /// 只走 RemoveInternal，不带动画；视觉残留下一帧刷新时会消失。
    /// </summary>
    internal static void CleanseOnReviveSync(Creature? owner, PowerModel? self)
    {
        var targets = Collect(owner, self);
        if (targets.Count == 0) return;
        foreach (PowerModel p in targets)
        {
            try { p.RemoveInternal(); }
            catch (Exception e) { GD.Print("[蛊界复活净化] 同步移除失败 " + p.GetType().Name + ": " + e.Message); }
        }
        Log(owner, targets.Count, "同步");
    }

    /// <summary>先快照再筛，避免边遍历边删；豁免 self 自身。</summary>
    private static List<PowerModel> Collect(Creature? owner, PowerModel? self)
    {
        var list = new List<PowerModel>();
        try
        {
            if (owner?.Powers is null) return list;
            foreach (PowerModel p in owner.Powers.ToList())   // ★快照
            {
                if (p is null) continue;
                if (ReferenceEquals(p, self)) continue;        // ★豁免自己，防复活链自毁
                if (p.TypeForCurrentAmount != PowerType.Debuff) continue;
                list.Add(p);
            }
        }
        catch (Exception e) { GD.Print("[蛊界复活净化] 收集失败: " + e.Message); }
        return list;
    }

    private static void Log(Creature? owner, int n, string mode)
    {
        try { GD.Print("[蛊界复活净化] " + (owner?.Name ?? "?") + " 复活清负面 " + n + " 个（" + mode + "）"); }
        catch { }
    }
}
