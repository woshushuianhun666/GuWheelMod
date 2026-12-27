// R197c（2026-12-16）卡牌「实例转数覆盖」基建（升炼改造的地基）。
//
// ★要解决的问题（用户原话）：
//   「升炼是一转变二转，二转变三转，以此类推，我们每个卡牌都是可以无限升级无限升转的，最高九转」
//   旧实现要在库里找"同名高一转"的另一张卡来换实例：①多数卡根本没有各转版本 ⇒ 升不动；
//   ②换实例会把玩家的升级态、附魔、重放全丢掉。
//
// ★新做法：不换实例，给这张卡记一个「覆盖转数」。
//   · 数据：ConditionalWeakTable<CardModel,int>（照多重附魔同款，主表纯内存）。
//   · 显示：Postfix CardModel.get_Title，把名字开头的「N转」前缀改成覆盖值，
//     没有前缀就加上；升级后缀（本体 getter 拼的 "+/+N"）原样保留在尾巴上。
//   · 逻辑：GuEconomy.CardTurn 先查这张表 ⇒ 伤害倍率、平炼降转、禁牌判定全部自动跟随。
//   · 存档：照 GuMultiEnchantSavePatch/LoadPatch 的 Props.strings 通道，键 gu_lian_turn，
//     值就是一个数字。写前必须 GuNetIdRegistrar.EnsurePropertyNetId，注册不上宁可不写
//     （第 28 轮实证：未注册键会让本体校验和抛异常、整局卡死）。
//   · 克隆：Postfix AbstractModel.MutableClone 把覆盖值搬给战斗克隆（进战斗时牌组卡被克隆，
//     不搬 ⇒ 战斗里转数倍率就丢了）。
//   四个补丁都只认表里有条目的卡，其余一律原样放行 ⇒ 对原版零影响。
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>实例级转数覆盖表（纯静态，与 GuMultiEnchant 同构）。</summary>
internal static class GuCardTurn
{
    /// <summary>存档键；改这个值 = 老存档的升炼转数读不回来。</summary>
    internal const string PropsKey = "gu_lian_turn";

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CardModel, Box> Table = new();
    private sealed class Box { public int Turn; }

    // 打包缓存（写档用），照多重附魔的 Packed 语义
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CardModel, PackedBox> Packed = new();
    private sealed class PackedBox { public string Value = ""; }

    internal static int Get(CardModel? card)
    {
        if (card is null) return 0;
        return Table.TryGetValue(card, out Box? b) ? b.Turn : 0;
    }

    /// <summary>是否有条目（补丁放行判定用）。</summary>
    internal static bool Has(CardModel? card)
        => card is not null && Table.TryGetValue(card, out _);

    /// <summary>设定覆盖转数（1~9 由调用方保证）。0 = 清除覆盖。</summary>
    internal static void Set(CardModel card, int turn)
    {
        if (card is null) return;
        if (turn <= 0)
        {
            try { Table.Remove(card); Packed.Remove(card); } catch { }
            return;
        }
        try
        {
            if (Table.TryGetValue(card, out Box? b)) b.Turn = turn;
            else Table.Add(card, new Box { Turn = turn });
            Packed.Remove(card);   // 让下次写档重新现算
        }
        catch (Exception e) { Log("Set 失败：" + e.GetType().Name + " " + e.Message); }
    }

    // ── 卡名改写 ──

    private static readonly Regex PrefixRe = new("^([一二三四五六七八九十]+)转", RegexOptions.Compiled);
    private static readonly string[] Cn = { "", "一", "二", "三", "四", "五", "六", "七", "八", "九", "十" };

    internal static string CnOf(int n) => (n >= 1 && n <= 10) ? Cn[n] : n.ToString();

    /// <summary>把卡名开头的「N转」改成 n；原名没前缀则加在最前。升级后缀（＋号）留在尾巴不动。</summary>
    internal static string ApplyToTitle(string? title, int n)
    {
        if (string.IsNullOrEmpty(title)) return title ?? "";
        if (n <= 0) return title;
        string body = PrefixRe.Replace(title, "", 1);
        return CnOf(n) + "转" + body;
    }

    // ── 存档通道 ──

    /// <summary>写档取串；无覆盖 ⇒ null（补丁就不写这个键）。</summary>
    internal static string? PackedOf(CardModel? card)
    {
        if (card is null) return null;
        int t = Get(card);
        if (t <= 0) return null;
        string fresh = t.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var box = new PackedBox { Value = fresh };
        Packed.AddOrUpdate(card, box);
        return fresh;
    }

    internal static void RestorePacked(CardModel? card, string? packed)
    {
        if (card is null || string.IsNullOrEmpty(packed)) return;
        if (int.TryParse(packed, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int t) && t > 0)
        {
            Set(card, t);
        }
    }

    private static readonly HashSet<string> LoggedOnce = new();
    internal static void Log(string msg)
    {
        try { if (LoggedOnce.Add(msg)) GD_Print(msg); } catch { }
    }
    private static void GD_Print(string s) { Godot.GD.PrintErr("[炼蛊·转数] " + s); }
}

// ═══════════════ 1. 卡名显示 ═══════════════

/// <summary>
/// 改写卡名前缀的「N转」。本体 Title getter 里拼升级后缀（"+"/"+N"），
/// 我们只在**结果串**上换前缀，后缀原样保留 ⇒ 显示成「三转金道伤蛊+」。
/// 表里没条目的卡一律 return true 放行（原版卡零影响）。
/// </summary>
[HarmonyPatch(typeof(CardModel), "get_Title")]
internal static class GuCardTurnTitlePatch
{
    [HarmonyPostfix]
    private static void After(CardModel __instance, ref string __result)
    {
        try
        {
            if (__instance is null) return;
            int n = GuCardTurn.Get(__instance);
            if (n <= 0) return;
            __result = GuCardTurn.ApplyToTitle(__result, n);
        }
        catch (Exception e) { GuCardTurn.Log("Title 补丁异常：" + e.GetType().Name); }
    }
}

// ═══════════════ 2. 存档：写 ═══════════════

[HarmonyPatch(typeof(CardModel), nameof(CardModel.ToSerializable))]
internal static class GuCardTurnSavePatch
{
    [HarmonyPostfix]
    private static void After(CardModel __instance, ref SerializableCard __result)
    {
        try
        {
            if (__instance is null || __result is null) return;
            string? packed = GuCardTurn.PackedOf(__instance);
            if (packed is null) return;

            // ★不注册 net ID 就写 ⇒ 本体校验和抛 SavedProperty name could not be mapped，整局卡死。
            //   注册不成就跳过写档：丢一次转数，好过炸局（同多重附魔第 28 轮教训）。
            if (!GuNetIdRegistrar.EnsurePropertyNetId(GuCardTurn.PropsKey)) return;

            __result.Props ??= new SavedProperties();
            __result.Props.strings ??= new List<SavedProperties.SavedProperty<string>>();
            var list = __result.Props.strings;
            var slot = new SavedProperties.SavedProperty<string>(GuCardTurn.PropsKey, packed);
            int idx = list.FindIndex(s => s.name == GuCardTurn.PropsKey);
            if (idx >= 0) list[idx] = slot; else list.Add(slot);
        }
        catch { /* 转数写档失败不许影响本体 */ }
    }
}

// ═══════════════ 3. 存档：读 ═══════════════

[HarmonyPatch(typeof(CardModel), nameof(CardModel.FromSerializable))]
internal static class GuCardTurnLoadPatch
{
    [HarmonyPostfix]
    private static void After(SerializableCard? save, ref CardModel? __result)
    {
        try
        {
            if (__result is null || save?.Props?.strings is null) return;
            foreach (SavedProperties.SavedProperty<string> s in save.Props.strings)
            {
                if (s.name != GuCardTurn.PropsKey) continue;
                GuCardTurn.RestorePacked(__result, s.value);
                break;
            }
        }
        catch { }
    }
}

// ═══════════════ 4. 克隆：覆盖值跟着搬 ═══════════════

/// <summary>
/// 战斗卡是牌组卡的克隆，转数必须跟过去（伤害倍率、平炼判定都读它）。
/// 挂 MutableClone —— 多重附魔已实证它是所有克隆入口的唯一汇聚点（AbstractModel.cs:173）。
/// </summary>
[HarmonyPatch(typeof(AbstractModel), nameof(AbstractModel.MutableClone))]
internal static class GuCardTurnClonePatch
{
    [HarmonyPostfix]
    private static void After(AbstractModel __instance, ref AbstractModel __result)
    {
        try
        {
            if (__instance is CardModel src && __result is CardModel dst)
            {
                int t = GuCardTurn.Get(src);
                if (t > 0) GuCardTurn.Set(dst, t);
            }
        }
        catch { }
    }
}
