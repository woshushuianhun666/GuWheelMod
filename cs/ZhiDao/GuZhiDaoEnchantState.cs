#nullable enable
// 智道附魔轻量侧表（2026-12-19 R536）。
//
// 仿 GuCardTurn 范式：CardModel → { Tag 集合, 层数字典 }。
//   · Tag 只做布尔标记（GuZhiDaoEnchantTags 常量）；可叠层数另存 Stacks 字典，禁止拿 Tag 当计数器。
//   · 主表 ConditionalWeakTable 纯内存；存档走 SerializableCard.Props.strings（键 gu_zhidao_ench），
//     写前必须 GuNetIdRegistrar.EnsurePropertyNetId，注册不上宁可不写（第 28 轮教训：未注册键会炸校验和）。
//   · 克隆走 AbstractModel.MutableClone Postfix，进战斗把 Tag/层数搬给克隆牌。
//
// 本文件只提供存取与存档/克隆基建；具体卡的 OnPlay 结算在 GuZhiDaoCards.cs。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>一张牌身上的智道附魔标记与层数。</summary>
internal sealed class GuZhiDaoEnchantBox
{
    public readonly HashSet<string> Tags = new();
    public readonly Dictionary<string, int> Stacks = new();
}

/// <summary>智道附魔侧表（纯静态，与 GuCardTurn / GuMultiEnchant 同构）。</summary>
internal static class GuZhiDaoEnchantState
{
    /// <summary>存档键；改这个值 = 老存档的智道附魔读不回来。</summary>
    internal const string PropsKey = "gu_zhidao_ench";

    private static readonly ConditionalWeakTable<CardModel, GuZhiDaoEnchantBox> Table = new();
    private static readonly ConditionalWeakTable<CardModel, PackedBox> Packed = new();
    private sealed class PackedBox { public string Value = ""; }

    private static GuZhiDaoEnchantBox Ensure(CardModel card)
    {
        if (Table.TryGetValue(card, out GuZhiDaoEnchantBox? box)) return box;
        box = new GuZhiDaoEnchantBox();
        Table.Add(card, box);
        return box;
    }

    public static bool HasTag(CardModel? card, string tag)
    {
        if (card is null) return false;
        return Table.TryGetValue(card, out GuZhiDaoEnchantBox? box) && box.Tags.Contains(tag);
    }

    public static void AddTag(CardModel card, string tag)
    {
        if (card is null || string.IsNullOrEmpty(tag)) return;
        Ensure(card).Tags.Add(tag);
        Packed.Remove(card);
    }

    public static int GetStack(CardModel? card, string key)
    {
        if (card is null || string.IsNullOrEmpty(key)) return 0;
        return Table.TryGetValue(card, out GuZhiDaoEnchantBox? box) && box.Stacks.TryGetValue(key, out int v)
            ? v : 0;
    }

    /// <summary>给指定层数键累加 add（负数由调用方约束；本侧表只增不减）。返回累加后层数。</summary>
    public static int AddStack(CardModel card, string key, int add)
    {
        if (card is null || string.IsNullOrEmpty(key)) return 0;
        var box = Ensure(card);
        int next = box.Stacks.TryGetValue(key, out int v) ? v + add : add;
        if (next < 0) next = 0;
        box.Stacks[key] = next;
        Packed.Remove(card);
        return next;
    }

    // ── 打包 / 解包 ──

    /// <summary>写档取串；无任何标记 ⇒ null（补丁就不写这个键）。</summary>
    public static string? PackedOf(CardModel? card)
    {
        if (card is null) return null;
        if (!Table.TryGetValue(card, out GuZhiDaoEnchantBox? box)) return null;

        List<string> parts = new();
        if (box.Tags.Count > 0)
            parts.Add("tags:" + string.Join(",", box.Tags));
        if (box.Stacks.Count > 0)
            parts.Add("stacks:" + string.Join(",", box.Stacks.Select(kv => $"{kv.Key}={kv.Value}")));

        if (parts.Count == 0) return null;
        string fresh = string.Join(";", parts);
        Packed.AddOrUpdate(card, new PackedBox { Value = fresh });
        return fresh;
    }

    public static void RestorePacked(CardModel? card, string? packed)
    {
        if (card is null || string.IsNullOrEmpty(packed)) return;
        try
        {
            var box = Ensure(card);
            foreach (string seg in packed.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = seg.IndexOf(':');
                if (colon <= 0) continue;
                string kind = seg[..colon];
                string body = seg[(colon + 1)..];
                if (kind == "tags")
                {
                    foreach (string t in body.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        box.Tags.Add(t);
                }
                else if (kind == "stacks")
                {
                    foreach (string pair in body.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        int eq = pair.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = pair[..eq];
                        if (int.TryParse(pair[(eq + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                            box.Stacks[key] = n;
                    }
                }
            }
        }
        catch { /* 解包失败不许影响本体 */ }
    }

    // ── 存档：写 ──

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.ToSerializable))]
    internal static class GuZhiDaoEnchantSavePatch
    {
        [HarmonyPostfix]
        private static void After(CardModel __instance, ref SerializableCard __result)
        {
            try
            {
                if (__instance is null || __result is null) return;
                string? packed = PackedOf(__instance);
                if (packed is null) return;
                if (!GuNetIdRegistrar.EnsurePropertyNetId(PropsKey)) return;

                __result.Props ??= new SavedProperties();
                __result.Props.strings ??= new List<SavedProperties.SavedProperty<string>>();
                var list = __result.Props.strings;
                var slot = new SavedProperties.SavedProperty<string>(PropsKey, packed);
                int idx = list.FindIndex(s => s.name == PropsKey);
                if (idx >= 0) list[idx] = slot; else list.Add(slot);
            }
            catch { /* 写档失败不许影响本体 */ }
        }
    }

    // ── 存档：读 ──

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.FromSerializable))]
    internal static class GuZhiDaoEnchantLoadPatch
    {
        [HarmonyPostfix]
        private static void After(SerializableCard? save, ref CardModel? __result)
        {
            try
            {
                if (__result is null || save?.Props?.strings is null) return;
                foreach (SavedProperties.SavedProperty<string> s in save.Props.strings)
                {
                    if (s.name != PropsKey) continue;
                    RestorePacked(__result, s.value);
                    break;
                }
            }
            catch { }
        }
    }

    // ── 克隆：标记与层数跟着搬 ──

    [HarmonyPatch(typeof(AbstractModel), nameof(AbstractModel.MutableClone))]
    internal static class GuZhiDaoEnchantClonePatch
    {
        [HarmonyPostfix]
        private static void After(AbstractModel __instance, ref AbstractModel __result)
        {
            try
            {
                if (__instance is not CardModel src || __result is not CardModel dst) return;
                if (!Table.TryGetValue(src, out GuZhiDaoEnchantBox? srcBox)) return;
                var dstBox = Ensure(dst);
                foreach (string t in srcBox.Tags) dstBox.Tags.Add(t);
                foreach (KeyValuePair<string, int> kv in srcBox.Stacks) dstBox.Stacks[kv.Key] = kv.Value;
            }
            catch { }
        }
    }
}
