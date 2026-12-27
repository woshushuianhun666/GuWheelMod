// R935 · 遗物触发自检（默认关闭）：user://guwheel_selftest.txt 存在时，
// 在玩家回合开始时对「当前持有的全部 GuSeerAll 遗物」按各自触发点真跑一遍，
// 并模拟出牌 18 张走一遍计数触发，用于无 GUI 环境下的运行期验证。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuRelicSelfTest
{
    private static bool _done;

    internal static bool Enabled()
    {
        try { return Godot.FileAccess.FileExists("user://guwheel_selftest.txt"); }
        catch { return false; }
    }

    internal static void Reset() { _done = false; }

    private static bool _hookLogged;
    internal static bool HookLogged() { if (_hookLogged) return true; _hookLogged = true; return false; }

    internal static void Run(ICombatState cs)
    {
        if (_done) return;
        if (!Enabled()) return;
        _done = true;

        var me = LocalContext.GetMe(cs);
        if (me?.Creature is null) { GD.Print("[自检] 取不到本地玩家，跳过"); return; }

        HashSet<Type> held;
        try { held = GuSeerAllEngine.HeldSet(me); }
        catch (Exception e) { GD.PrintErr("[自检] HeldSet 失败: " + e.Message); return; }

        int relics = 0, trigs = 0;
        foreach (var d in GuSeerAllEngine.All)
        {
            if (!held.Contains(d.Relic)) continue;
            relics++;
            SeerTrig[] list = d.ByTrig is not null
                ? d.ByTrig.Keys.ToArray()
                : new[] { d.Trigs.Length > 0 ? d.Trigs[0] : SeerTrig.CardPlayed };
            foreach (var tr in list)
            {
                trigs++;
                var name = d.Relic.Name; var trig = tr;
                try
                {
                    var t = GuSeerAllEngine.Run(tr, me, cs, null, d.Relic);
                    t.ContinueWith(x =>
                    {
                        var ex = x.Exception?.GetBaseException();
                        GD.PrintErr("[自检] 失败 " + name + " @" + trig + " : " + (ex?.Message ?? "未知"));
                    }, TaskContinuationOptions.OnlyOnFaulted);
                }
                catch (Exception e) { GD.PrintErr("[自检] 异常 " + name + " @" + tr + " : " + e.Message); }
            }
        }
        GD.Print($"[自检] 持有遗物 {relics} 条 / 触发点 {trigs} 次已投递（真实执行，测试局）");

        for (int i = 1; i <= 18; i++)
        {
            try { GuRelicCountAll.OnCardPlayed(me); }
            catch (Exception e) { GD.PrintErr("[自检] 计数异常 第 " + i + " 张: " + e.Message); }
        }
        GD.Print("[自检] 已模拟出牌 18 张（覆盖 9/12/15/18 四档）");
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuRelicSelfTestTurnStartPatch
{
    [HarmonyPostfix]
    private static void Post(ICombatState combatState, CombatSide side)
    {
        try
        {
            if (!GuRelicSelfTest.HookLogged()) GD.Print("[自检] AfterSideTurnStart 命中 side=" + side + " 开关=" + GuRelicSelfTest.Enabled());
            if (side != CombatSide.Player) return;
            GuRelicSelfTest.Run(combatState);
        }
        catch (Exception e) { GD.PrintErr("[自检] 外壳异常: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuRelicSelfTestResetPatch
{
    [HarmonyPostfix]
    private static void Post()
    {
        try { GuRelicSelfTest.Reset(); } catch { }
    }
}