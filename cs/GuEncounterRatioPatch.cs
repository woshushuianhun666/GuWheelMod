// ★2026-12-17 第275轮：遭遇池比例（赛尔号 SeerEncounterRatioPatch 的功能等价复刻）
//
// ── 学谁 ──
// seer.dll 的 `seer.Patches.SeerEncounterRatioPatch`：
//   ① `ActModel.AllEncounters` getter 的 Postfix —— 把「模组遭遇」与「原版遭遇」分两摞，
//      再按 ratio 重算**模组那一摞**的数量：n = round(原版数 * ratio / (1 - ratio))，ratio = 百分比/100。
//      · 原版只有 60 个遭遇、想要模组占 50% ⇒ 模组要 60 个，不够就把模组那摞循环复制补足；
//      · 想要模组占 20% ⇒ 模组只留 round(60*0.2/0.8)=15 个（按 Id.Entry 排序取前 15，保证读档稳定）。
//      · 最后把两摞**交错**插入，避免「前半全是原版、后半全是模组」的观感。
//   ② `ActModel.GenerateRooms` Postfix —— 对 `RoomSet.events`（全部候选事件）做同一套比例裁剪。
//   ③ `GenerateRooms` / `ValidateRoomsAfterLoad` 的 Prefix 把 `_allWeakEncounters` 等 4 个缓存字段置 null，
//      否则 `AllWeakEncounters` 会在第一次访问时把**未混合**的结果缓存住，比例永远不生效。
//
// ── 我们改了什么 ──
//   · BOSS 遭遇**一律不参与裁剪**（否则 `_allBossEncounters` 可能空，GenerateRooms 里 NextItem 会崩）。
//   · 「我方遭遇」判定：类名含 Gu / Zunzhe / Wujimozun / YouHun / GuJie（我们的怪在 ExampleMod，跨程序集，
//     不能用 Assembly 判定；也不能用 ModEncounterTemplate 基类判定，那会把赛尔等别人的怪也算进来）。
//   · 默认 `gu_monster_ratio=50`（开）、`gu_event_ratio=0`（关）—— 事件裁剪默认关闭，因为它会改「事件候选条数」，
//     对本体事件节奏影响比遭遇更大，先让用户自己开。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>遭遇 / 事件比例（赛尔号「赛尔怪物占比」「赛尔事件比例」等价实现）。</summary>
public static class GuEncounterRatioPatch
{
    private const string Tag = "[蛊界遭遇比] ";
    private static readonly System.Reflection.FieldInfo? RoomsField =
        AccessTools.Field(typeof(ActModel), "_rooms");

    internal static void PatchConcrete(Harmony harmony)
    {
        try
        {
            var prop = AccessTools.PropertyGetter(typeof(ActModel), "AllEncounters");
            if (prop is null) { GD.PrintErr(Tag + "找不到 ActModel.AllEncounters，怪物占比不生效"); }
            else
            {
                harmony.Patch(prop, postfix: new HarmonyMethod(typeof(GuEncounterRatioPatch), nameof(AllEncountersPostfix)));
                GD.Print(Tag + "已挂 ActModel.AllEncounters");
            }

            var gen = AccessTools.Method(typeof(ActModel), "GenerateRooms",
                new[] { typeof(Rng), typeof(UnlockState), typeof(bool), typeof(bool) });
            if (gen is null) { GD.PrintErr(Tag + "找不到 ActModel.GenerateRooms(Rng,UnlockState,bool,bool)"); }
            else
            {
                harmony.Patch(gen,
                    prefix: new HarmonyMethod(typeof(GuEncounterRatioPatch), nameof(GenerateRoomsPrefix)),
                    postfix: new HarmonyMethod(typeof(GuEncounterRatioPatch), nameof(GenerateRoomsPostfix)));
                GD.Print(Tag + "已挂 ActModel.GenerateRooms");
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + "装配失败: " + e.Message); }
    }

    // ═══════════ ① 遭遇池：AllEncounters getter ═══════════
    private static void AllEncountersPostfix(ActModel __instance, ref IEnumerable<EncounterModel> __result)
    {
        try
        {
            if (GuModSettings.GuMonsterRatioPercent <= 0.0) return;   // 0% = 关（不再单独配开关键）
            if (__result is null) return;
            var all = __result.ToList();
            if (all.Count == 0) return;

            var bosses = all.Where(e => e.RoomType == RoomType.Boss).ToList();      // BOSS 原样保留
            var rest = all.Where(e => e.RoomType != RoomType.Boss).ToList();
            if (rest.Count == 0) return;

            var mods = rest.Where(IsOursEncounter).ToList();
            var vanilla = rest.Where(e => !IsOursEncounter(e)).ToList();
            if (mods.Count == 0 || vanilla.Count == 0) return;                       // 只有一边，没得调

            int target = TargetCount(vanilla.Count, GuModSettings.GuMonsterRatioPercent);
            if (target == mods.Count) return;                                        // 已达标：幂等，直接放行

            if (target < mods.Count)
                mods = mods.OrderBy(e => e.Id.Entry, StringComparer.Ordinal).Take(target).ToList();
            else
                mods = PadTo(mods, target);                                          // 不够就循环补足（赛尔同款）

            var mixed = Interleave(vanilla, mods);
            mixed.AddRange(bosses);
            __result = mixed;
        }
        catch (Exception e) { GD.PrintErr(Tag + "混合遭遇失败（本次按原版）: " + e.Message); }
    }

    // ═══════════ ② 事件池：GenerateRooms ═══════════
    private static void GenerateRoomsPrefix(ActModel __instance)
    {
        try
        {
            // 清 4 个派生缓存，强制下次 AllWeakEncounters 等从（已被混合的）AllEncounters 重算
            foreach (string f in new[] { "_allWeakEncounters", "_allRegularEncounters", "_allEliteEncounters", "_allBossEncounters" })
            {
                try { AccessTools.Field(typeof(ActModel), f)?.SetValue(__instance, null); } catch { }
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + "清缓存失败: " + e.Message); }
    }

    private static void GenerateRoomsPostfix(ActModel __instance)
    {
        try
        {
            if (GuModSettings.GuEventRatioPercent <= 0.0) return;     // 0% = 关
            if (RoomsField is null) return;
            if (RoomsField.GetValue(__instance) is not RoomSet roomSet) return;
            MixEvents(roomSet.events, GuModSettings.GuEventRatioPercent);
        }
        catch (Exception e) { GD.PrintErr(Tag + "裁剪事件失败（本次按原版）: " + e.Message); }
    }

    private static void MixEvents(List<EventModel> events, double percent)
    {
        if (events is null || events.Count == 0) return;
        var mods = events.Where(IsOursEvent).ToList();
        var vanilla = events.Where(e => !IsOursEvent(e)).ToList();
        if (mods.Count == 0 || vanilla.Count == 0) return;

        int target = TargetCount(vanilla.Count, percent);
        if (target == mods.Count) return;

        if (target < mods.Count)
            mods = mods.OrderBy(e => e.Id.Entry, StringComparer.Ordinal).Take(target).ToList();
        else
            mods = PadTo(mods, target);

        var mixed = Interleave(vanilla, mods);
        events.Clear();
        events.AddRange(mixed);
    }

    // ═══════════ 共用公式（与赛尔一字对齐）═══════════
    /// <summary>n = round(vanilla * ratio / (1 - ratio))，ratio 钳 0..0.7（赛尔 ClampRatio 同值）。</summary>
    private static int TargetCount(int vanillaCount, double percent)
    {
        double ratio = GuModSettings.ClampDouble(percent / 100.0, 0.0, 0.7);
        if (ratio <= 0.0) return 0;
        if (ratio >= 1.0) return vanillaCount;
        double n = Math.Round(vanillaCount * ratio / (1.0 - ratio), MidpointRounding.AwayFromZero);
        return (int)Math.Max(0, n);
    }

    /// <summary>循环取模补足到 target 个（赛尔 `for i in 0..n: list[i % count]`）。</summary>
    private static List<T> PadTo<T>(List<T> src, int target) where T : class
    {
        var outp = new List<T>(target);
        for (int i = 0; i < target; i++) outp.Add(src[i % src.Count]);
        return outp;
    }

    /// <summary>按长度比例均匀交错两摞（等价赛尔的 Interleave）。</summary>
    private static List<T> Interleave<T>(List<T> a, List<T> b)
    {
        var res = new List<T>(a.Count + b.Count);
        int ai = 0, bi = 0;
        while (ai < a.Count || bi < b.Count)
        {
            if (bi >= b.Count) { res.Add(a[ai++]); continue; }
            if (ai >= a.Count) { res.Add(b[bi++]); continue; }
            if ((long)ai * b.Count <= (long)bi * a.Count) res.Add(a[ai++]);
            else res.Add(b[bi++]);
        }
        return res;
    }

    // ═══════════ 归属判定 ═══════════
    private static readonly string[] OwnTokens =
    {
        "Zunzhe", "Wujimozun", "YouHun", "Gujie", "GuJie", "GuWheel", "Guzhenren", "GuZhenRen", "Gu",
    };

    internal static bool IsOursEncounter(EncounterModel? e)
    {
        if (e is null) return false;
        return IsOursName(e.GetType().Name);
    }

    internal static bool IsOursEvent(EventModel? e)
    {
        if (e is null) return false;
        return IsOursName(e.GetType().Name);
    }

    /// <summary>类名判归属。注意 "Gu" 作为子串会误伤（如 "Gummy"），所以先精确前缀再兜底子串。</summary>
    private static bool IsOursName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name.StartsWith("Gu", StringComparison.Ordinal)) return true;          // GuZunzheXxx / GuForkEvent
        foreach (var t in OwnTokens)
            if (name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }
}