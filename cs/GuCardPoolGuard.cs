#nullable enable
// 卡池兜底闸门（R1015 / 2026-12-27）
//
// ── 现场（用户报「抽了一张牌，打出后结束不了回合」+ godot.log 实证）──
//   ERROR: System.InvalidProgramException: Card CARD.GU_XING_CHU_XING_GU (23561832) is not in any card pool!
//     at CardModel.get_Pool()
//     at CardModel.get_VisualCardPool()
//     at CardModel.get_EnergyIconPath()
//     at NCard.Reload_Patch5()
//     at NCard._Ready_Patch2()
//     at GodotTreeExtensions.AddChildSafely()
//     at CardPileCmd.CreateCardNodeAndUpdateVisuals_Patch1(...)
//     at CardPileCmd.GetTweenForCardsChangingPiles_Patch3(...)
//     at CardPileCmd+<Add>d__10.MoveNext_Patch2(...)
//     ...
//     at CardPileCmd+<DrawInternal>d__21.MoveNext_Patch2(...)      ← 抽牌协程
//
// ── 根因（转储 sts2.dll 元数据确认，非猜测）──
//   CardPoolModel 有缓存字段 `CardModel[] _allCards` / `HashSet _allCardIds`，
//   还带一个 `protected void InvalidateCardCache()`。
//   我们的星道/食道卡是在 `GenerateAllCards` 的 Postfix 里追加的（GuShiXingAttach），
//   只要某个池的 `AllCards` 缓存**早于**补丁建立（选人界面/展示先读过），追加的卡就永远
//   进不了 `_allCardIds` ⇒ `CardModel.Pool` 的 First(...) 找不到 ⇒ 抛 InvalidProgramException。
//   这个异常发生在**抽牌协程**里，直接把「抽牌/换回合」那条 Task 打断 ⇒ 玩家看到的就是
//   「打出一张牌之后结束不了回合」。同一个卡池漏池的卡，任何角色（不止星宿仙尊）都会中招。
//
// ── 两层修法 ──
//   ① 重建缓存：InvalidatePools() 对已接线的两个自定义池调 InvalidateCardCache()，
//      下次 AllCards 访问会重跑 GenerateAllCards，Postfix 再追加一遍（按 Id 幂等去重）。
//   ② 兜底闸门：给 CardModel.Pool 的 getter 挂 Finalizer —— 谁再漏池都不让异常冒进协程，
//      改用「同 Id 已入池的池」或共享池兜底出图（只影响卡框/能量图标配色，不改任何数值）。
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>把我们追加过卡的卡池缓存失效掉，让追加真正进入 _allCardIds。</summary>
internal static class GuCardPoolGuard
{
    private const string YouHunPool = "YouHunMoZun.YouHunMoZunCardPool";
    private const string XingXiuPool = "QiDao.Characters.XingxiuXianZunCardPool";

    /// <summary>我们往哪些池子里追加过卡（这些池的缓存都必须可失效）。</summary>
    private static readonly string[] PatchedPoolSuffixes =
    {
        "YouHunMoZunCardPool",      // 食道（幽魂魔尊）
        "XingxiuXianZunCardPool",   // 星道（星宿仙尊）
        "ColorlessCardPool",        // 九转两张（GuColorlessInjectPatch 也走 GenerateAllCards Postfix）
    };

    private static MethodInfo _invalidate;
    private static bool _warned;

    /// <summary>失效两个自定义池的卡缓存（幂等，随时可调）。返回命中的池数。</summary>
    internal static int InvalidatePools()
    {
        int n = 0;
        try
        {
            _invalidate ??= AccessTools.Method(typeof(CardPoolModel), "InvalidateCardCache");
            if (_invalidate == null) { WarnOnce("找不到 CardPoolModel.InvalidateCardCache"); return 0; }

            foreach (CardPoolModel pool in EnumeratePools())
            {
                if (pool == null) continue;
                string tn = pool.GetType().FullName ?? "";
                bool hit = false;
                foreach (string suffix in PatchedPoolSuffixes)
                {
                    if (tn.EndsWith(suffix, StringComparison.Ordinal)) { hit = true; break; }
                }
                if (!hit) continue;
                try { _invalidate.Invoke(pool, null); n++; } catch (Exception e) { WarnOnce("失效卡缓存失败 " + tn + ": " + e.Message); }
            }
        }
        catch (Exception e) { WarnOnce("枚举卡池失败: " + e.Message); }
        return n;
    }

    internal static IEnumerable<CardPoolModel> EnumeratePools()
    {
        IEnumerable<CardPoolModel> a = null, b = null;
        try { a = ModelDb.AllCardPools; } catch { }
        try { b = ModelDb.AllSharedCardPools; } catch { }
        var seen = new HashSet<CardPoolModel>();
        foreach (var src in new[] { a, b })
        {
            if (src == null) continue;
            foreach (var p in src) if (p != null && seen.Add(p)) yield return p;
        }
    }

    /// <summary>这张卡是否真的在某个池子的 AllCards 里（自检用：不触发异常，直接比 Id）。</summary>
    internal static bool InAnyPool(CardModel card)
    {
        if (card == null) return false;
        string id;
        try { id = card.Id.ToString(); } catch { return false; }
        foreach (CardPoolModel pool in EnumeratePools())
        {
            if (pool == null) continue;
            try
            {
                var cards = pool.AllCards;
                if (cards == null) continue;
                foreach (CardModel c in cards)
                    if (c != null && string.Equals(SafeIdOf(c), id, StringComparison.Ordinal)) return true;
            }
            catch { }
        }
        return false;
    }

    /// <summary>所有池子里出现过的卡 Id 集合（全库自检用，只建一次）。</summary>
    internal static HashSet<string> BuildPooledIdSet()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (CardPoolModel pool in EnumeratePools())
        {
            if (pool == null) continue;
            try
            {
                var cards = pool.AllCards;
                if (cards == null) continue;
                foreach (CardModel c in cards)
                    if (c != null) set.Add(SafeIdOf(c));
            }
            catch { }
        }
        return set;
    }

    private static string SafeIdOf(CardModel c)
    {
        try { return c?.Id.ToString() ?? ""; } catch { return ""; }
    }

    private static void WarnOnce(string msg)
    {
        if (_warned) return;
        _warned = true;
        GD.PrintErr("[卡池兜底] " + msg);
    }
}

/// <summary>
/// 兜底闸门：CardModel.Pool 取不到池时不要抛（异常会打断抽牌/结束回合的协程），
/// 改用同 Id 已在某个池里的池；再不行用共享池兜底。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.Pool), MethodType.Getter)]
public static class GuCardPoolFallbackPatch
{
    private static readonly Dictionary<string, CardPoolModel> _cache = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);

    [HarmonyFinalizer]
    private static Exception Guard(Exception __exception, CardModel __instance, ref CardPoolModel __result)
    {
        if (__exception == null) return null;
        try
        {
            CardPoolModel pool = Resolve(__instance);
            if (pool != null)
            {
                __result = pool;
                string id = SafeId(__instance);
                if (_logged.Add(id))
                    GD.PrintErr("[卡池兜底] 卡 " + id + " 不在任何卡池（已用 " + pool.GetType().Name + " 兜底出图，玩法不受影响）");
                return null;   // 吞掉异常
            }
        }
        catch { }
        return __exception;   // 兜不住就照旧抛，不掩盖真问题
    }

    private static CardPoolModel Resolve(CardModel card)
    {
        if (card == null) return null;
        string id = SafeId(card);
        if (id.Length > 0 && _cache.TryGetValue(id, out var hit) && hit != null) return hit;

        foreach (CardPoolModel pool in GuCardPoolGuard.EnumeratePools())
        {
            if (pool == null) continue;
            try
            {
                var cards = pool.AllCards;
                if (cards == null) continue;
                foreach (CardModel c in cards)
                {
                    if (c == null) continue;
                    if (ReferenceEquals(c, card) || (id.Length > 0 && SafeId(c) == id))
                    {
                        if (id.Length > 0) _cache[id] = pool;
                        return pool;
                    }
                }
            }
            catch { }
        }

        // 谁都没有 ⇒ 用共享池（无色）兜底，只影响卡框/能量图标
        CardPoolModel fallback = null;
        try { fallback = ModelDb.AllSharedCardPools?.FirstOrDefault(p => p != null); } catch { }
        if (fallback != null && id.Length > 0) _cache[id] = fallback;
        return fallback;
    }

    private static string SafeId(CardModel c)
    {
        try { return c?.Id.ToString() ?? ""; } catch { return ""; }
    }
}
