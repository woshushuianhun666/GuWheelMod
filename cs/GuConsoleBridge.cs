// ── 蛊界 × 中文控制台：把它的「卡/能力/敌人」索引换成从注册表 ModelDb.All 建表 ──
// 轮次：R1163（2026-12-29，接 R1162）
//
// 【R1162 的实测结果】补丁挂上了，也确实挡住了「写死预设表」：
//   L5788 [蛊界·控制台桥] 已接管中文控制台的数据索引构建…
//   L7740 [蛊界·控制台桥] ModelDb 尚未就绪（第 1 次推迟建表，不写预设表）
//   但它**依旧没有我们的幕名和怪物**，因为「推迟」只是不写脏数据，并没有给它一份干净数据。
//
// 【为什么不能等 ModelDb 就绪】反编译本体 ModelDb.cs 看到硬事实：
//   ModelDb.Acts   → 固定 new 4 个本体幕：Act<Overgrowth>() / Act<Underdocks>() / Act<Hive>() / Act<Glory>()
//                    而 Act<T>() = (T)_contentById[GetId<T>()] ⇒ 本 profile 里本体幕没注册时直接抛
//                    `The given key 'ACT.OVERGROWTH' was not present in the dictionary`（它日志里就是这句）
//   ModelDb.AllCharacters → 固定 6 个本体角色，同理抛 `CHARACTER.IRONCLAD` 不在字典
//   ModelDb.AllCards = AllCardPools.SelectMany(p => p.AllCards)…（依赖上面那条链）
//   ModelDb.Monsters / AllEncounters = Acts.SelectMany(act => …)（依赖 Acts）
//   ⇒ 我们的 profile 是「本体角色/幕被整套替换掉」的形态，这四条枚举**永远会抛**，
//     不是「早晚会就绪」，是「永远不就绪」。等下去等于永远没有数据。
//
// 【真正可用的入口】ModelDb.All（= _contentById.Values，模型注册表本身）
//   它跟角色/幕的解锁状态无关，所有模组注册的模型都在里面 ⇒ 从它按类型筛出
//   CardModel / PowerModel / MonsterModel / EncounterModel / ActModel，直接喂给控制台的三个索引。
//   这条路径不依赖任何会抛异常的属性，主菜单阶段就能用（不必先进局）。
//
// 【落点】Harmony Postfix 挂在它的 GameDataProvider.Initialize 上：
//   让它自己的流程照跑（该抛的抛、该回退的回退），返回后我们**整张表覆盖**成注册表版本，
//   并把 _initialized 置 true。它随后的 LoadData 打印的就是我们这份真实总数，
//   卡牌索引里它自己那套中文别名（火球→火焰吐息 等）保留不动。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Debug;

namespace GuWheelMod;

internal static class GuConsoleBridge
{
    private const string HarmonyId = "guwheelmod.consolebridge";
    private const string ProviderTypeName = "StS2ChineseConsole.Data.GameDataProvider";

    private static bool _applied;
    private static bool _built;

    /// <summary>把 Postfix 挂上它的 Initialize。控制台没装/没加载 ⇒ 静默跳过。</summary>
    internal static void Apply()
    {
        if (_applied) return;
        try
        {
            Type? provider = FindType(ProviderTypeName);
            if (provider is null) return;   // 没装中文控制台

            MethodInfo? init = provider.GetMethod("Initialize",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (init is null)
            {
                Log.Warn("[蛊界·控制台桥] 没找到 " + ProviderTypeName + ".Initialize()，版本可能变了，跳过", 2);
                return;
            }

            new Harmony(HarmonyId).Patch(init,
                postfix: new HarmonyMethod(typeof(GuConsoleBridge), nameof(Postfix)));
            _applied = true;
            Log.Info("[蛊界·控制台桥] 已挂到中文控制台的建表入口；将用 ModelDb 注册表（而非会抛异常的本体枚举）重建它的卡/能力/敌人索引", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·控制台桥] 挂载失败（控制台功能不受影响）: " + ex.Message, 2);
        }
    }

    /// <summary>
    /// 它 Initialize 跑完（本体枚举大概率全抛、灌了 54 卡/8 怪预设表）之后，
    /// 用注册表里的真模型覆盖三张索引，并把 _initialized 置 true。
    /// </summary>
    private static void Postfix(object? __instance)
    {
        try
        {
            if (__instance is null) return;
            var host = __instance.GetType();

            var snapshot = BuildFromRegistry();
            if (snapshot is null) return;   // 注册表还空（极少见），放着不动

            FillIndex(__instance, host, "_cardIndex", snapshot.Cards);
            FillIndex(__instance, host, "_powerIndex", snapshot.Powers);
            FillIndex(__instance, host, "_enemyIndex", snapshot.Enemies);

            host.GetField("_initialized", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(__instance, true);

            if (!_built)
            {
                _built = true;
                Log.Info("[蛊界·控制台桥] 中文控制台索引已改为注册表真数据：卡牌 " + snapshot.Cards.Count
                         + " / 能力 " + snapshot.Powers.Count + " / 敌人 " + snapshot.Enemies.Count
                         + "（其中我们注册的幕 " + snapshot.ActNames.Count + " 个、蛊界系怪物 " + snapshot.GuMonsters + " 只）", 2);
                if (snapshot.ActNames.Count > 0)
                {
                    int n = Math.Min(snapshot.ActNames.Count, 20);
                    Log.Info("[蛊界·控制台桥] 幕名（前 " + n + "/" + snapshot.ActNames.Count + "）："
                             + string.Join("、", snapshot.ActNames.GetRange(0, n)), 2);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·控制台桥] 重建索引失败（控制台仍可用原数据）: " + ex.Message, 2);
        }
    }

    private sealed class Snapshot
    {
        internal readonly List<string> Cards = new();
        internal readonly List<string> Powers = new();
        internal readonly List<string> Enemies = new();
        internal readonly List<string> ActNames = new();
        internal int GuMonsters;
    }

    /// <summary>
    /// 从 ModelDb.All（注册表本体，不依赖角色/幕解锁）按类型筛名字。
    /// 卡少于 1 张或怪少于 1 只就返回 null —— 宁可不动，也不拿半张表覆盖它。
    /// </summary>
    private static Snapshot? BuildFromRegistry()
    {
        try
        {
            var snap = new Snapshot();
            var seenCard = new HashSet<string>(StringComparer.Ordinal);
            var seenPower = new HashSet<string>(StringComparer.Ordinal);
            var seenEnemy = new HashSet<string>(StringComparer.Ordinal);

            foreach (var m in ModelDb.All)
            {
                if (m is null) continue;
                if (m is CardModel)
                {
                    string? n = NameOf(m);
                    if (!string.IsNullOrWhiteSpace(n) && seenCard.Add(n!)) snap.Cards.Add(n!);
                }
                else if (m is PowerModel)
                {
                    string? n = NameOf(m);
                    if (!string.IsNullOrWhiteSpace(n) && seenPower.Add(n!)) snap.Powers.Add(n!);
                }
                else if (m is MonsterModel)
                {
                    string? n = NameOf(m);
                    if (!string.IsNullOrWhiteSpace(n) && seenEnemy.Add(n!)) snap.Enemies.Add(n!);
                    if (m.GetType().Namespace?.StartsWith("Gu", StringComparison.Ordinal) == true) snap.GuMonsters++;
                }
                else if (m is EncounterModel)
                {
                    string? n = NameOf(m);
                    if (!string.IsNullOrWhiteSpace(n) && seenEnemy.Add(n!)) snap.Enemies.Add(n!);
                }
                else if (m is ActModel)
                {
                    string? n = NameOf(m);
                    if (!string.IsNullOrWhiteSpace(n)) snap.ActNames.Add(n!);
                }
            }

            if (snap.Cards.Count == 0 || snap.Enemies.Count == 0) return null;
            return snap;
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·控制台桥] 注册表枚举异常: " + ex.Message, 2);
            return null;
        }
    }

    private static readonly string[] TitleThenName = { "Title", "Name" };

    /// <summary>取显示名：先 Title 再 Name；未解析的 LocString 一律丢掉，别塞进索引污染模糊匹配。</summary>
    private static string? NameOf(object model)
    {
        foreach (var propName in TitleThenName)
        {
            try
            {
                var p = model.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public);
                object? v = p?.GetValue(model);
                if (v is null) continue;
                string s = (v as string ?? v.ToString() ?? string.Empty).Trim();
                if (s.Length == 0) continue;
                if (s.Contains("LocString")) continue;
                return s;
            }
            catch { }
        }
        return null;
    }

    private static void FillIndex(object host, Type hostType, string fieldName, List<string> names)
    {
        var f = hostType.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        object? idx = f?.GetValue(host);
        if (idx is null) return;
        idx.GetType()
           .GetMethod("BuildFromList", BindingFlags.Instance | BindingFlags.Public)
           ?.Invoke(idx, new object[] { names });
    }

    private static Type? FindType(string fullName)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var t = asm.GetType(fullName, false);
                if (t != null) return t;
            }
            catch { }
        }
        return null;
    }
}

/// <summary>
/// 本体 NDevConsole._Ready（调试控制台层创建，控制台模组在这里注入它的 UI）——
/// 我们在同一时机 ensure 一次桥接补丁。属性补丁类，必须在 ModEntry.cs 的 Group1 白名单登记。
/// </summary>
[HarmonyPatch(typeof(NDevConsole), "_Ready")]
internal static class GuConsoleBridgeDevConsoleReady
{
    private static void Postfix(NDevConsole __instance)
    {
        try { GuConsoleBridge.Apply(); } catch { }
    }
}
