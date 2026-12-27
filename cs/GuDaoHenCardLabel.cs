// 卡面道属显示（2026-11-29 用户需求）：
//   「道痕谱让卡牌有一一对应的道痕，但是我卡面是显示不出是什么道，优化一下，改成能显示」
//
// ── 为什么要补这一层 ──
// 道痕归属（GuDaoHen.SchoolOf）此前**只服务于计算**：伤害/格挡/给敌 Power 层数三处倍率、
// 被道痕遗物累加、奇门落宫。玩家在卡面上完全看不到"这张牌是哪一道"，
// 于是「道痕谱里有一一对应」这件事在游戏里不可见。
//
// ── 落点选择（照抄本项目已验证的多重附魔做法）──
// 卡面文案的唯一出口是 CardModel.GetDescriptionForPile(PileType, DescriptionPreviewType, Creature?)，
// 手牌/牌库/打出/奖励预览/升级预览全都会汇流到它（NCard.UpdateVisuals:441 与
// NCardLibrary:727 都调这两个公开包装）。所以补它一处 = 卡面全覆盖，不用碰任何 Node。
//
// ⚠ GetDescriptionForPile 有**两个**重载（public 2 参 / private 3 参），
//   3 参版本的第二个参数 DescriptionPreviewType 是 CardModel 的**私有嵌套枚举**，编译期引用不到，
//   故用 TargetMethod 按「名字 + 3 个参数」反射锁定（与 GuMultiEnchantDescPatch 同一套写法）。
// ⚠ 本补丁与多重附魔补丁挂在同一个方法上，用 HarmonyPriority(Priority.Last) 保证
//   道属永远落在描述**最后一行**（附魔行在其上），两行不会交错。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>卡面道属行：取道名 + 缓存 + 「本道卡牌张数」统计。</summary>
internal static class GuDaoHenCardLabel
{
    /// <summary>卡 → 道 结果缓存（键 = Entry，取不到时用类名）。</summary>
    private static readonly Dictionary<string, string> Cache = new(StringComparer.Ordinal);

    /// <summary>映射表开关 / 手工覆盖变更后清缓存（判定结果会变）。</summary>
    internal static void Invalidate() => Cache.Clear();

    /// <summary>
    /// 取一张卡的道属。判定全部复用 GuDaoHen.SchoolOf（与加成一字不差，
    /// 保证"卡面写的道"就是"真正吃加成的道"）。
    /// ⚠ 只有判出结果才写缓存：DaoAutoMap 是懒建的，首帧前可能返回 null，
    ///   若把 null 也缓存住，建表完成后卡面就永久空白了。
    ///
    /// ★★2026-11-29 第19轮：`_resolving` 保留作为最后一道保险，但**真正的修法在源头**——
    ///   `GuDaoHen.SchoolOf` 已改调 `DaoAutoMap.Peek`（只读、绝不建表），
    ///   所以本方法现在调用它不会再反向触发建表，递归从结构上消失，
    ///   不再依赖"重入就返回 null"这种会把卡面刷空的兜底。
    /// </summary>
    [ThreadStatic] private static bool _resolving;

    internal static string? DaoOf(CardModel? card)
    {
        if (card is null) return null;
        if (_resolving) return null;                  // ★重入：直接当作判不出，不写缓存

        string key = SafeKey(card);
        if (key.Length > 0 && Cache.TryGetValue(key, out string? hit)) return hit;

        string? dao;
        _resolving = true;
        try { dao = GuDaoHen.SchoolOf(card); }
        catch { dao = null; }
        finally { _resolving = false; }

        if (!string.IsNullOrEmpty(dao) && key.Length > 0) Cache[key] = dao!;
        return dao;
    }

    private static string SafeKey(CardModel card)
    {
        try
        {
            string e = card.Id.Entry;
            if (!string.IsNullOrWhiteSpace(e)) return e!;
        }
        catch { }
        try { return card.GetType().Name; } catch { return ""; }
    }

    // ===== 本道卡牌张数（道痕谱详情用，印证「一一对应」）=====

    private static Dictionary<string, int>? _counts;
    private static Dictionary<string, List<string>>? _names;

    /// <summary>某道一共对应多少张卡（按 Entry 去重，本体卡 + 全部模组卡）。</summary>
    internal static int CountCardsOf(string dao)
    {
        EnsureCounts();
        return _counts is not null && _counts.TryGetValue(dao, out int n) ? n : 0;
    }

    /// <summary>某道对应的卡名清单（按名字排序，去重）。未统计完返回空表。</summary>
    internal static List<string> CardsOf(string dao)
    {
        EnsureCounts();
        return _names is not null && _names.TryGetValue(dao, out List<string>? l) ? l : new List<string>();
    }

    /// <summary>统计是否已就绪（未就绪时调用方显示"统计中"）。</summary>
    internal static bool CountsReady => _counts is not null;

    /// <summary>
    /// 只统计一次。★守卫：DaoAutoMap 未建完表时不统计，否则会把"还没判出道"的卡
    /// 统计成空表并被永久缓存（与 DaoAutoMap 里 AllCards 记忆化缓存同一个坑）。
    ///
    /// ★★2026-11-29 第18轮修死循环（这是导致游戏卡死的真因，务必保留这层保护）：
    ///   `GuDaoHen.SchoolOf` → `DaoAutoMap.Lookup` → `DaoAutoMap.EnsureBuilt` → `Build()`
    ///   → 对每张卡再调 `GuDaoHen.SchoolOf` → `Lookup` ……
    ///   而本方法在 Build() 期间也会被间接触发（清缓存/首帧卡面刷新），
    ///   于是一边建表一边统计，形成无限递归，日志表现为
    ///   「自动道属建表完成：2732 张（效果 586 / 卡名 427）」不断重复且数字线性增长（一次运行刷了 457 次），
    ///   主线程被彻底占死 ⇒ 程序未响应。
    ///   现在加 `_running` 重入闸：建表期间再次进入直接返回，绝不递归。
    /// </summary>
    private static bool _running;

    private static void EnsureCounts()
    {
        if (_counts is not null) return;
        if (_running) return;                        // ★重入闸：正在统计/建表中，直接放弃本次
        if (!DaoAutoMap.Built) return;               // 建表未完成，等下一次

        _running = true;
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        try
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (CardModel? c in ModelDb.AllCards)
            {
                if (c is null) continue;
                string key = SafeKey(c);
                if (key.Length == 0 || !seen.Add(key)) continue;   // 同 Entry 只算一次
                string? dao = GuDaoHen.SchoolOf(c);
                if (string.IsNullOrEmpty(dao)) continue;
                d[dao!] = (d.TryGetValue(dao!, out int v) ? v : 0) + 1;
                if (!names.TryGetValue(dao!, out List<string>? list))
                {
                    list = new List<string>();
                    names[dao!] = list;
                }
                string title = SafeTitle(c);
                if (title.Length > 0) list.Add(title);
            }
            foreach (var kv in names) kv.Value.Sort(StringComparer.Ordinal);
        }
        catch { }
        finally { _running = false; }

        _counts = d;
        _names = names;
        GD.Print("[道痕] 卡面道属统计完成：" + d.Count + " 道有卡");
    }

    private static string SafeTitle(CardModel card)
    {
        try
        {
            string t = card.Title;
            if (!string.IsNullOrWhiteSpace(t)) return t!.Trim();
        }
        catch { }
        try { return card.GetType().Name; } catch { return ""; }
    }
}

/// <summary>把「道属 · 金道」追加到卡面描述末尾。</summary>
[HarmonyPatch]
internal static class GuDaoHenCardLabelPatch
{
    private static MethodBase TargetMethod()
    {
        return typeof(CardModel)
            .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .First(m => m.Name == "GetDescriptionForPile" && m.GetParameters().Length == 3);
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    private static void After(CardModel __instance, ref string __result)
    {
        try
        {
            if (__instance is null) return;
            if (!GuModSettings.CardDaoLabel) return;      // 用户关掉了卡面道属
            // ★第19轮：建表期间直接跳过。建表要读每张卡的 Description，而本补丁就挂在它上面，
            // 这里不跳过就等于让建表过程反过来调自己。SchoolOf 已改 Peek（不建表），
            // 这一行是更外层的保险，两道一起保证任何时机都不会自递归。
            if (!DaoAutoMap.Built) return;
            string? dao = GuDaoHenCardLabel.DaoOf(__instance);
            if (string.IsNullOrEmpty(dao)) return;        // 判不出就不写，绝不瞎标

            string line = "[gold]道属 · " + dao + "[/gold]";
            if (string.IsNullOrEmpty(__result)) __result = line;
            else if (!__result!.Contains(line, StringComparison.Ordinal)) __result += "\n" + line;
        }
        catch { }
    }
}