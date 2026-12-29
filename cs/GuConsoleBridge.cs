// ── 蛊界 × 中文控制台：把它的「卡/能力/敌人」索引换成从注册表 ModelDb.All 建表 ──
// 轮次：R1188 → R1189（2026-12-29）
//
// 【R1188 实测结果（15:14 那局日志）】
//   L5840 [蛊界·控制台桥] 已挂到中文控制台的建表入口…
//   L7791-7796 [chinese_console] 四条枚举全抛 → 数据提取 0 条 → 回退 54 卡/15 能力/8 敌人
//   ⇒ Postfix 确实挂上了，但**一行输出都没有**：说明它进了「注册表还空」的静默分支
//     （BuildFromRegistry 返回 null 时当时一行不写，外面根本看不出走到哪一步）。
//   ⇒ 需要两件事：(1) 把每次尝试的原始数值都打出来，别再猜；
//                  (2) 不能只在 Initialize 时刻试一次——控制台 UI 是在主菜单构造的，
//                      那时注册表可能还没塞满，必须等玩家**打开控制台**或**开战**再试第二次。
//
// 【为什么不能等 ModelDb 就绪】反编译本体 ModelDb.cs：
//   ModelDb.Acts → 固定 new 4 个本体幕，Act<T>() = (T)_contentById[id] ⇒ 本 profile 抛异常
//   ModelDb.AllCharacters → 固定 6 个本体角色，同理抛
//   AllCards / Monsters / AllEncounters 都挂在这两条链上 ⇒ 这四条枚举**永远抛**，不是「早晚就绪」
//
// 【可用入口】ModelDb.All（= _contentById.Values，模型注册表本体，与角色/幕解锁无关）
//   从它按类型筛 CardModel / PowerModel / MonsterModel / EncounterModel / ActModel。
//
// 【落点】三处，谁先成功算谁：
//   ① GameDataProvider.Initialize 的 Postfix（它自己建表之后整表覆盖）
//   ② ConsoleUI.Show 的 Postfix（玩家按开控制台，此时一般已进局/注册表已满）
//   ③ ConsoleUI.OnCombatStarted 的 Postfix（进战）
//   成功后置 _initialized=true 并记账；失败每次打一行诊断（最多 8 次）不刷屏。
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
    private const string ConsoleUiTypeName = "StS2ChineseConsole.UI.ConsoleUI";

    private static bool _applied;
    private static bool _built;
    private static int _attempts;

    internal static void Apply()
    {
        if (_applied) return;
        try
        {
            Type? provider = FindType(ProviderTypeName);
            if (provider is null) return;   // 没装中文控制台

            var harmony = new Harmony(HarmonyId);
            var postfix = new HarmonyMethod(typeof(GuConsoleBridge).GetMethod(nameof(ProviderPostfix),
                BindingFlags.Static | BindingFlags.NonPublic));

            MethodInfo? init = provider.GetMethod("Initialize",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (init is null)
            {
                Log.Warn("[蛊界·控制台桥] 没找到 " + ProviderTypeName + ".Initialize()，版本可能变了，跳过", 2);
                return;
            }
            harmony.Patch(init, postfix: postfix);

            // ②③ 控制台 UI 侧的两个时机（类型可能不存在 ⇒ 跳过）
            Type? ui = FindType(ConsoleUiTypeName);
            int uiHooks = 0;
            if (ui != null)
            {
                var uiPostfix = new HarmonyMethod(typeof(GuConsoleBridge).GetMethod(nameof(UiPostfix),
                    BindingFlags.Static | BindingFlags.NonPublic));
                foreach (var name in new[] { "Show", "OnCombatStarted" })
                {
                    var m = ui.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (m is null) continue;
                    harmony.Patch(m, postfix: uiPostfix);
                    uiHooks++;
                }
            }

            _applied = true;
            Log.Info("[蛊界·控制台桥] 已挂到中文控制台的建表入口（Initialize）+ UI 时机 " + uiHooks
                     + " 处；用 ModelDb 注册表（而非会抛异常的本体枚举）重建卡/能力/敌人索引", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·控制台桥] 挂载失败（控制台功能不受影响）: " + ex.Message, 2);
        }
    }

    private static void ProviderPostfix(object? __instance)
    {
        if (__instance is null) return;
        TryRebuild(__instance, "Initialize");
    }

    /// <summary>ConsoleUI.Show / OnCombatStarted 之后：从 UI 的 _dataProvider 字段拿到 provider 再试一次。</summary>
    private static void UiPostfix(object? __instance)
    {
        if (_built || __instance is null) return;
        try
        {
            var f = __instance.GetType().GetField("_dataProvider", BindingFlags.Instance | BindingFlags.NonPublic);
            object? provider = f?.GetValue(__instance);
            if (provider is null) return;
            TryRebuild(provider, "UI");
        }
        catch { }
    }

    private static void TryRebuild(object provider, string when)
    {
        if (_built) return;
        try
        {
            _attempts++;
            bool verbose = _attempts <= 8;

            var snap = BuildFromRegistry(out var stat);
            if (snap is null)
            {
                if (verbose)
                {
                    Log.Info("[蛊界·控制台桥] 第 " + _attempts + " 次建表推迟（" + when + "）：注册表总 " + stat.Total
                             + " 个模型，其中卡 " + stat.RawCards + "(可用名 " + stat.NamedCards + ")"
                             + " / 能力 " + stat.RawPowers + "(可用名 " + stat.NamedPowers + ")"
                             + " / 怪 " + stat.RawMonsters + "(可用名 " + stat.NamedMonsters + ")"
                             + " / 遭遇 " + stat.RawEncounters + " / 幕 " + stat.RawActs
                             + (stat.Sample.Length > 0 ? "；样本: " + stat.Sample : ""), 2);
                }
                return;
            }

            var host = provider.GetType();
            FillIndex(provider, host, "_cardIndex", snap.Cards);
            FillIndex(provider, host, "_powerIndex", snap.Powers);
            FillIndex(provider, host, "_enemyIndex", snap.Enemies);
            host.GetField("_initialized", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(provider, true);

            _built = true;
            Log.Info("[蛊界·控制台桥] 中文控制台索引已改为注册表真数据（时机 " + when + "/第 " + _attempts
                     + " 次）：卡牌 " + snap.Cards.Count + " / 能力 " + snap.Powers.Count
                     + " / 敌人 " + snap.Enemies.Count
                     + "（其中幕 " + snap.ActNames.Count + " 个、蛊界系怪物 " + snap.GuMonsters + " 只）", 2);
            if (snap.ActNames.Count > 0)
            {
                int n = Math.Min(snap.ActNames.Count, 20);
                Log.Info("[蛊界·控制台桥] 幕名（前 " + n + "/" + snap.ActNames.Count + "）："
                         + string.Join("、", snap.ActNames.GetRange(0, n)), 2);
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

    private sealed class Stat
    {
        internal int Total, RawCards, RawPowers, RawMonsters, RawEncounters, RawActs;
        internal int NamedCards, NamedPowers, NamedMonsters;
        internal string Sample = string.Empty;
    }

    /// <summary>
    /// 从 ModelDb.All（注册表本体，不依赖角色/幕解锁）按类型筛名字。
    /// 卡少于 1 张或怪少于 1 只就返回 null（宁可不动也不拿半张表覆盖），同时回填 stat 供诊断。
    /// </summary>
    private static Snapshot? BuildFromRegistry(out Stat stat)
    {
        stat = new Stat();
        try
        {
            var snap = new Snapshot();
            var seenCard = new HashSet<string>(StringComparer.Ordinal);
            var seenPower = new HashSet<string>(StringComparer.Ordinal);
            var seenEnemy = new HashSet<string>(StringComparer.Ordinal);
            var samples = new List<string>();

            foreach (var m in ModelDb.All)
            {
                if (m is null) continue;
                stat.Total++;

                if (m is CardModel)
                {
                    stat.RawCards++;
                    string? n = NameOf(m, samples);
                    if (!string.IsNullOrWhiteSpace(n))
                    {
                        stat.NamedCards++;
                        if (seenCard.Add(n!)) snap.Cards.Add(n!);
                    }
                }
                else if (m is PowerModel)
                {
                    stat.RawPowers++;
                    string? n = NameOf(m, samples);
                    if (!string.IsNullOrWhiteSpace(n))
                    {
                        stat.NamedPowers++;
                        if (seenPower.Add(n!)) snap.Powers.Add(n!);
                    }
                }
                else if (m is MonsterModel)
                {
                    stat.RawMonsters++;
                    string? n = NameOf(m, samples);
                    if (!string.IsNullOrWhiteSpace(n))
                    {
                        stat.NamedMonsters++;
                        if (seenEnemy.Add(n!)) snap.Enemies.Add(n!);
                    }
                    string? ns = m.GetType().Namespace;
                    if (ns != null && ns.StartsWith("Gu", StringComparison.Ordinal)) snap.GuMonsters++;
                }
                else if (m is EncounterModel)
                {
                    stat.RawEncounters++;
                    string? n = NameOf(m, samples);
                    if (!string.IsNullOrWhiteSpace(n) && seenEnemy.Add(n!)) snap.Enemies.Add(n!);
                }
                else if (m is ActModel)
                {
                    stat.RawActs++;
                    string? n = NameOf(m, samples);
                    if (!string.IsNullOrWhiteSpace(n)) snap.ActNames.Add(n!);
                }
            }

            stat.Sample = string.Join(" | ", samples);
            if (snap.Cards.Count == 0 || snap.Enemies.Count == 0) return null;
            return snap;
        }
        catch (Exception ex)
        {
            stat.Sample = "枚举异常: " + ex.Message;
            return null;
        }
    }

    private static readonly string[] TitleThenName = { "Title", "Name" };

    /// <summary>取显示名：先 Title 再 Name；未解析的 LocString 一律丢掉。samples 记前几个原始值供诊断。</summary>
    private static string? NameOf(object model, List<string> samples)
    {
        foreach (var propName in TitleThenName)
        {
            try
            {
                var p = model.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public);
                object? v = p?.GetValue(model);
                if (v is null) continue;
                string raw = v as string ?? v.ToString() ?? string.Empty;
                string s = raw.Trim();
                if (s.Length == 0) continue;
                if (samples.Count < 4) samples.Add(model.GetType().Name + "." + propName + "=" + s);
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
