// 本体叠加·真发放层（R599）
//
// 口径（用户 2026-12-21 拍板「方案 A」）：
//   1. 每件我方蛊遗物随机叠一件遗物（本体或任意第三方模组）——**真的获得**，不再只克隆描述；
//   2. 初始遗物不叠词条（开局自带的那批类型整体排除）；
//   3. 每局按本局种子重摇：新局清缓存，种子优先从 RunManager 现取（不吃上一局残留）；
//   4. 真发放的遗物不进遗物栏：发放时标 FloorAddedToDeck = -1 作隐形记号（随存档持久化），
//      NRelicInventory.Add 见到记号直接不建节点。
//
// 为什么必须真发放：第三方模组（赛尔等）的效果写在自己的 Harmony 补丁里，判定条件多为
// 「玩家背包里有没有这件遗物」。只克隆副本、不进 player.Relics，补丁一律跳过 ⇒ 只有描述没有效果。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Relics;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>真发放层：把叠加目标真正塞进玩家遗物列表，同时从遗物栏隐藏。</summary>
internal static class GuRelicBorrow
{
    /// <summary>开局自带遗物类型（快照于 Player.PopulateStartingRelics 之后）。</summary>
    internal static readonly HashSet<Type> StartingTypes = new();

    /// <summary>隐形记号：真发放的叠加遗物统一打这个 FloorAddedToDeck 值。</summary>
    internal const int BorrowedMark = -1;

    private static MethodInfo? _addInternal;

    /// <summary>新局开始：清空上一局的初始遗物快照。</summary>
    internal static void OnNewRun()
    {
        StartingTypes.Clear();
    }

    /// <summary>该遗物是不是我们叠加上来的（隐形记号）。</summary>
    internal static bool IsBorrowed(RelicModel? relic)
    {
        try { return relic is not null && relic.FloorAddedToDeck == BorrowedMark; }
        catch { return false; }
    }

    /// <summary>玩家当前是否已持有同类型遗物（含真发放过的、读档带回来的）。</summary>
    internal static bool HasType(Player me, Type relicType)
    {
        try
        {
            foreach (var r in me.Relics)
                if (r is not null && r.GetType() == relicType) return true;
        }
        catch { }
        return false;
    }

    /// <summary>按类型名发一件真遗物（静默、隐形）。已持有同类型则跳过。返回是否新发。</summary>
    internal static bool Grant(Player me, string typeName, string ownerLabel)
    {
        if (me is null || string.IsNullOrWhiteSpace(typeName)) return false;
        var canonical = GuRelicOverlay.FindCanonical(typeName);
        if (canonical is null) { GuRelicOverlay.Log("真发放原型缺失: " + ownerLabel + " → " + typeName); return false; }
        if (HasType(me, canonical.GetType())) return false;      // 避免重复叠同一件

        try
        {
            var relic = canonical.ToMutable();
            relic.Owner = me;
            _addInternal ??= typeof(Player).GetMethod("AddRelicInternal",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (_addInternal is null) { GuRelicOverlay.Log("真发放失败：找不到 Player.AddRelicInternal"); return false; }
            _addInternal.Invoke(me, new object[] { relic, me.Relics.Count, true });
            try { relic.FloorAddedToDeck = BorrowedMark; } catch { }
            Remember(typeName, ownerLabel);
            GD.Print("[本体叠加] 真发放 " + ownerLabel + " → " + typeName);
            return true;
        }
        catch (Exception e)
        {
            GuRelicOverlay.Log("真发放失败 " + ownerLabel + " → " + typeName + ": " + e.GetType().Name + " " + e.Message);
            return false;
        }
    }

    // ── 借来清单（每 seed 一份，删模组/重复持有的保底依据）──────────────────
    // 记录：borrowedType ← hostType。文件 user://gu_borrow.txt，行格式 seed\tborrow\thost。
    private static readonly Dictionary<string, string> Map = new(StringComparer.Ordinal);
    private static string _seed = "";
    private const string MapPath = "user://gu_borrow.txt";

    private static string Host(string label)
        => label.StartsWith("[", StringComparison.Ordinal) && label.EndsWith("]", StringComparison.Ordinal)
            ? label.Substring(1, label.Length - 2) : label;

    private static void Remember(string borrowed, string hostLabel)
    {
        Map[borrowed] = Host(hostLabel);
        SaveMap();
    }

    private static void LoadMap(string seed)
    {
        Map.Clear();
        _seed = seed ?? "";
        try
        {
            if (!Godot.FileAccess.FileExists(MapPath)) return;
            using var f = Godot.FileAccess.Open(MapPath, Godot.FileAccess.ModeFlags.Read);
            if (f is null) return;
            while (!f.EofReached())
            {
                var line = f.GetLine();
                var p = line.Split('\t');
                if (p.Length < 3) continue;
                if (!string.Equals(p[0], _seed, StringComparison.Ordinal)) continue;
                Map[p[1]] = p[2];
            }
        }
        catch (Exception e) { GuRelicOverlay.Log("借来清单读取失败: " + e.Message); }
    }

    private static void SaveMap()
    {
        try
        {
            // 保留其它 seed 的行，重写本 seed 段
            var keep = new List<string>();
            if (Godot.FileAccess.FileExists(MapPath))
            {
                using var r = Godot.FileAccess.Open(MapPath, Godot.FileAccess.ModeFlags.Read);
                if (r is not null)
                    while (!r.EofReached())
                    {
                        var line = r.GetLine();
                        if (line.Length == 0) continue;
                        if (line.StartsWith(_seed + "\t", StringComparison.Ordinal)) continue;
                        keep.Add(line);
                    }
            }
            foreach (var kv in Map) keep.Add(_seed + "\t" + kv.Key + "\t" + kv.Value);
            using var w = Godot.FileAccess.Open(MapPath, Godot.FileAccess.ModeFlags.Write);
            if (w is null) return;
            foreach (var line in keep) w.StoreLine(line);
        }
        catch (Exception e) { GuRelicOverlay.Log("借来清单写入失败: " + e.Message); }
    }

    /// <summary>
    /// 读档保底：① 借来的遗物若与玩家真持有的同类型重复 → 删借的；② 宿主遗物已不在手上 → 删借的。
    /// 模组被整个删掉时，那件遗物的类型已不存在，游戏反序列化阶段就会丢弃它，本方法只能兜住"类型还在"的情况。
    /// </summary>
    internal static void CleanupOnLoad(Player? me, string seed)
    {
        if (me?.Relics is null) return;
        try
        {
            LoadMap(seed);
            var held = new List<RelicModel>();
            foreach (var r in me.Relics) if (r is not null) held.Add(r);

            var realTypes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in held) if (!IsBorrowed(r)) realTypes.Add(r.GetType().Name);

            int removed = 0;
            foreach (var r in held)
            {
                if (!IsBorrowed(r)) continue;
                var tn = r.GetType().Name;
                bool dup = realTypes.Contains(tn);
                bool hostGone = Map.TryGetValue(tn, out var host)
                                && !realTypes.Contains(host)
                                && !string.Equals(host, tn, StringComparison.Ordinal);
                if (!dup && !hostGone) continue;
                if (RemoveInternal(me, r))
                {
                    removed++;
                    Map.Remove(tn);
                    GD.Print("[本体叠加] 读档清理 借来遗物 " + tn + (dup ? "（与真持有重复）" : "（宿主 " + host + " 已不在）"));
                }
            }
            if (removed > 0) SaveMap();
        }
        catch (Exception e) { GuRelicOverlay.Log("读档清理失败: " + e.Message); }
    }

    private static MethodInfo? _removeInternal;

    private static bool RemoveInternal(Player me, RelicModel relic)
    {
        try
        {
            _removeInternal ??= typeof(Player).GetMethod("RemoveRelicInternal",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (_removeInternal is null) return false;
            _removeInternal.Invoke(me, new object[] { relic, true });
            return true;
        }
        catch (Exception e) { GuRelicOverlay.Log("移除借来遗物失败: " + e.Message); return false; }
    }
}

/// <summary>开局自带遗物快照：PopulateStartingRelics 跑完时，玩家列表里就是初始遗物。</summary>
[HarmonyPatch(typeof(Player), "PopulateStartingRelics")]
internal static class GuRelicStartingSnapshotPatch
{
    [HarmonyPostfix]
    private static void Postfix(Player __instance)
    {
        try
        {
            GuRelicBorrow.StartingTypes.Clear();
            foreach (var r in __instance.Relics)
                if (r is not null) GuRelicBorrow.StartingTypes.Add(r.GetType());
            GD.Print("[本体叠加] 初始遗物快照 " + GuRelicBorrow.StartingTypes.Count + " 种（不叠词条）");
        }
        catch (Exception e) { GuRelicOverlay.Log("初始遗物快照失败: " + e.Message); }
    }
}

/// <summary>遗物栏隐藏：叠加来的遗物不建图标节点（其余行为全部照常）。</summary>
[HarmonyPatch(typeof(NRelicInventory), "Add")]
internal static class GuRelicHideBorrowedPatch
{
    [HarmonyPrefix]
    private static bool Prefix(RelicModel relic) => !GuRelicBorrow.IsBorrowed(relic);
}

/// <summary>移除同理：借来的遗物本来没有节点，跳过本体 Remove，避免空节点报错。</summary>
[HarmonyPatch(typeof(NRelicInventory), "Remove")]
internal static class GuRelicHideBorrowedRemovePatch
{
    [HarmonyPrefix]
    private static bool Prefix(RelicModel relic) => !GuRelicBorrow.IsBorrowed(relic);
}

/// <summary>读档保底：清掉重复/宿主已消失的借来遗物（删模组、二次购买同款时不留半套）。</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Runs.RunManager), "SetUpSavedSingleplayer")]
internal static class GuRelicBorrowLoadPatch
{
    [HarmonyPostfix]
    private static void Postfix(MegaCrit.Sts2.Core.Runs.RunManager __instance)
    {
        try
        {
            if (__instance is null || !__instance.IsInProgress) return;
            var state = __instance.DebugOnlyGetState();
            if (state is null) return;
            var me = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(state);
            if (me is null) return;
            GuRelicBorrow.CleanupOnLoad(me, state.Rng?.StringSeed ?? "");
        }
        catch (Exception e) { GuRelicOverlay.Log("读档保底挂载失败: " + e.Message); }
    }
}
