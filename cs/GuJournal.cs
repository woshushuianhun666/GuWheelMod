// 蛊道纪事（冒险日志·第 1 步：单机版落盘）
// 目的：打完一局能回看「每回合出了什么牌 / 什么时候拿了哪件遗物 / 牌组怎么变厚 / 金币怎么涨」。
// 设计纪律（照 SpireMate 的 Journal/Logbook 思路，不抄代码）：
//   1. 每条记录同时存「结构化键 + 当时显示文本」，过版本/换语言/改名都不会退化成裸 id；
//   2. 任何日志异常都吞掉，绝不因为写日志卡住出牌；
//   3. 只读游戏状态，不改任何玩法数值；
//   4. 内存里留最近 2000 条给将来的面板用，磁盘落 JSONL 追加写。
// 落点（本工程内已验证可用的两个 Hook）：
//   Hook.AfterCardPlayed(PlayerChoiceContext, CardPlay)  ← 出牌记录 + 首牌时做一次快照差量
//   PlayerCmd.GainGold(decimal, Player)                  ← 金币增加
//   （楼层/回合取自 RunState.TotalFloor 与 PlayerCombatState.TurnNumber）
// 第 2 步（R1014）补：药水获得/使用/丢弃、商店逐笔价格、战斗胜利结算、休息处回血。
// 仍只读状态、不改数值；所有 Patch 方法体全部 try/catch，禁止因日志抛异常。
// 未覆盖（第 3 步再做）：事件选项、联机补收（INetMessage/ShouldBuffer）、日志面板 UI。
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

internal sealed record GuJournalEntry(
    int Floor,
    int Turn,
    string Kind,      // play / gold / relic / deck / turn
    string Text,
    string? Key)      // 结构化键（LocTable|LocEntryKey），无则 null
{
    internal string ToJsonLine()
    {
        static string Esc(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': break;
                    case '\t': sb.Append(' '); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
        string key = Key is null ? "null" : "\"" + Esc(Key) + "\"";
        return "{\"f\":" + Floor.ToString(CultureInfo.InvariantCulture)
             + ",\"t\":" + Turn.ToString(CultureInfo.InvariantCulture)
             + ",\"k\":\"" + Esc(Kind) + "\",\"x\":\"" + Esc(Text) + "\",\"key\":" + key + "}";
    }
}

internal static class GuJournal
{
    private const string FilePath = "user://gu_journal.jsonl";
    private const int MemCap = 2000;

    private static readonly List<GuJournalEntry> _entries = new(MemCap);
    private static bool _ioWarned;
    private static ulong _bytes;

    // 快照差量用
    private static string _runTag = "";
    private static int _lastFloor = -1;
    private static int _lastTurn = -1;
    private static readonly HashSet<string> _seenRelics = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _seenDeck = new(StringComparer.Ordinal);

    internal static int Count => _entries.Count;
    internal static IReadOnlyList<GuJournalEntry> Recent(int n) =>
        n >= _entries.Count ? _entries : _entries.Skip(_entries.Count - n).ToList();

    /// <summary>追加一条。任何异常都吞掉（日志永不影响游戏）。</summary>
    internal static void Append(int floor, int turn, string kind, string text, string? key = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var e = new GuJournalEntry(floor, turn, kind, text, key);
            _entries.Add(e);
            if (_entries.Count > MemCap) _entries.RemoveRange(0, _entries.Count - MemCap);
            WriteLine(e.ToJsonLine());
        }
        catch (Exception ex) { Warn(ex); }
    }

    private static void WriteLine(string line)
    {
        try
        {
            using var f = FileAccess.Open(FilePath, FileAccess.ModeFlags.ReadWrite);
            if (f is null)
            {
                // 文件不存在 → 新建
                using var nf = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
                if (nf is null) { Warn(new Exception("无法创建 " + FilePath + " err=" + FileAccess.GetOpenError())); return; }
                nf.StoreString(line + "\n");
                nf.Flush();
                _bytes = (ulong)line.Length + 1;
                return;
            }
            f.SeekEnd();
            f.StoreString(line + "\n");
            f.Flush();
            _bytes += (ulong)line.Length + 1;
        }
        catch (Exception ex) { Warn(ex); }
    }

    private static void Warn(Exception ex)
    {
        if (_ioWarned) return;
        _ioWarned = true;
        GD.PrintErr("[蛊道纪事] 写日志失败（后续静默）：" + ex.Message);
    }

    /// <summary>新局：清内存索引，文件不动（历史保留，用局标记分隔）。</summary>
    internal static void ResetForNewRun(string seed)
    {
        try
        {
            _runTag = seed ?? "";
            _lastFloor = -1;
            _lastTurn = -1;
            _seenRelics.Clear();
            _seenDeck.Clear();
            _entries.Clear();
            Append(0, 0, "run", "开新局 seed=" + (_runTag.Length > 12 ? _runTag[..12] : _runTag));
        }
        catch (Exception ex) { Warn(ex); }
    }

    /// <summary>首牌/换回合时做一次状态快照差量：遗物、牌组。</summary>
    internal static void Snapshot(Player? p, int floor, int turn)
    {
        try
        {
            if (p is null) return;

            // 回合分隔
            if (turn != _lastTurn || floor != _lastFloor)
            {
                if (floor != _lastFloor) Append(floor, turn, "floor", "进入第 " + floor + " 层");
                _lastTurn = turn;
                _lastFloor = floor;
            }

            // 遗物
            var relics = p.Relics;
            if (relics is not null)
            {
                foreach (var r in relics)
                {
                    if (r is null) continue;
                    string name = SafeTitle(r);
                    string key = SafeKey(r);
                    if (name.Length == 0) continue;
                    if (_seenRelics.Add(key.Length > 0 ? key : name))
                        Append(floor, turn, "relic", "获得遗物：" + name, key.Length > 0 ? key : null);
                }
            }

            // 牌组（只记「新增」，不记移除，避免误判）
            var deck = p.Deck;
            if (deck is not null)
            {
                // CardPile 本身不是可枚举类型（反编译取证：只有 public IReadOnlyList<CardModel> Cards），
                // 直接 foreach (var c in deck) 编译报 CS1579。走 Cards。
                foreach (var c in deck.Cards)
                {
                    if (c is null) continue;
                    string name = SafeTitle(c);
                    string key = SafeKey(c);
                    if (name.Length == 0) continue;
                    if (_seenDeck.Add(key.Length > 0 ? key : name))
                    {
                        // 开局那批牌不算「获得」，只在第一次快照时静默登记
                        if (_seenDeck.Count > 10 || turn > 1)
                            Append(floor, turn, "deck", "牌组新增：" + name, key.Length > 0 ? key : null);
                    }
                }
            }
        }
        catch (Exception ex) { Warn(ex); }
    }

    /// <summary>取当前总楼层。实机曾出现全 0（金币+10 三条都是 f:0）⇒ 走三层兜底，别只信 hook 参数。</summary>
    internal static int FloorNow(IRunState? rs)
    {
        try { if (rs is not null) { int f0 = (int)rs.TotalFloor; if (f0 > 0) return f0; } } catch { }
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            if (rm is not null && rm.IsInProgress)
            {
                var st = rm.DebugOnlyGetState();
                if (st is not null) { int f1 = (int)st.TotalFloor; if (f1 > 0) return f1; }
            }
        }
        catch { }
        try { if (rs is not null) return (int)rs.TotalFloor; } catch { }
        return 0;
    }

    /// <summary>取当前回合数（ICombatState.TurnNumber 反射读，读不到返回 0）。</summary>
    internal static int TurnNow(ICombatState? cs)
    {
        try
        {
            if (cs is null) return 0;
            var v = cs.GetType().GetProperty("TurnNumber")?.GetValue(cs);
            if (v is int i) return i;
            var r = cs.GetType().GetProperty("RoundNumber")?.GetValue(cs);
            if (r is int j) return j;
        }
        catch { }
        return 0;
    }

    /// <summary>第 2 步通用入口：从 runState/combatState 取楼层与回合后追加。</summary>
    internal static void Record(IRunState? runState, ICombatState? combatState, string kind, string text, string? key = null)
    {
        try
        {
            Append(FloorNow(runState), TurnNow(combatState), kind, text, key);
        }
        catch (Exception ex) { Warn(ex); }
    }

    /// <summary>物件是否属于本地玩家（Owner 属性，读不到就当是，单机永远成立）。</summary>
    internal static bool IsMine(object? model, Player? me)
    {
        if (me is null) return true;
        if (model is null) return true;
        try
        {
            var owner = model.GetType().GetProperty("Owner")?.GetValue(model);
            if (owner is null) return true;
            return ReferenceEquals(owner, me);
        }
        catch { return true; }
    }

    private static string SafeTitle(object model)
    {
        try
        {
            var prop = model.GetType().GetProperty("Title");
            if (prop is not null && prop.GetValue(model) is string s && s.Length > 0) return s;
        }
        catch { }
        try
        {
            var prop = model.GetType().GetProperty("Id");
            if (prop is not null && prop.GetValue(model) is not null) return prop.GetValue(model)!.ToString() ?? "";
        }
        catch { }
        return "";
    }

    private static string SafeKey(object model)
    {
        try
        {
            // 本地化键：优先 TitleLocString 的 LocTable/LocEntryKey，没有再退回 Id
            var tls = model.GetType().GetProperty("TitleLocString")?.GetValue(model);
            if (tls is not null)
            {
                string table = tls.GetType().GetProperty("LocTable")?.GetValue(tls)?.ToString() ?? "";
                string entry = tls.GetType().GetProperty("LocEntryKey")?.GetValue(tls)?.ToString() ?? "";
                if (table.Length > 0 && entry.Length > 0) return table + "|" + entry;
                if (entry.Length > 0) return entry;
            }
        }
        catch { }
        try
        {
            var id = model.GetType().GetProperty("Id")?.GetValue(model);
            return id?.ToString() ?? "";
        }
        catch { return ""; }
    }
}

/// <summary>出牌记录：每出一张牌记一条；每回合首牌做一次快照差量。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
public static class GuJournalCardPlayedPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            Player? p = cardPlay?.Player;
            if (p is null || !LocalContext.IsMe(p)) return;

            int floor = GuJournal.FloorNow(p.RunState), turn = 0;
            try { turn = p.PlayerCombatState?.TurnNumber ?? 0; } catch { }

            var card = cardPlay!.Card;
            if (card is not null)
            {
                string name = GuJournalPublic.TitleOf(card);
                if (name.Length > 0)
                    GuJournal.Append(floor, turn, "play", "出牌：" + name, GuJournalPublic.KeyOf(card));
            }

            GuJournal.Snapshot(p, floor, turn);
        }
        catch (Exception e) { GD.PrintErr("[蛊道纪事] 出牌记录失败: " + e.Message); }
    }
}

/// <summary>金币增加记录（商店花钱是扣除，第 2 步再补；这里只记收入，方便算总账）。</summary>
[HarmonyPatch(typeof(PlayerCmd), nameof(PlayerCmd.GainGold))]
public static class GuJournalGainGoldPatch
{
    [HarmonyPostfix]
    private static void After(decimal amount, Player player)
    {
        try
        {
            if (amount <= 0m || player is null || !LocalContext.IsMe(player)) return;
            int floor = GuJournal.FloorNow(player.RunState), turn = 0;
            try { turn = player.PlayerCombatState?.TurnNumber ?? 0; } catch { }
            GuJournal.Append(floor, turn, "gold", "金币 +" + ((int)amount).ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception e) { GD.PrintErr("[蛊道纪事] 金币记录失败: " + e.Message); }
    }
}

/// <summary>第 2 步：药水获得 / 使用 / 丢弃。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionProcured))]
public static class GuJournalPotionProcuredPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, PotionModel potion)
    {
        try
        {
            var me = runState is null ? null : LocalContext.GetMe(runState);
            if (!GuJournal.IsMine(potion, me)) return;
            string name = GuJournalPublic.TitleOf(potion);
            if (name.Length == 0) return;
            GuJournal.Record(runState, combatState, "potion", "获得药水：" + name, GuJournalPublic.KeyOf(potion));
        }
        catch (Exception e) { GD.PrintErr("[蛊道纪事] 药水获得记录失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionUsed))]
public static class GuJournalPotionUsedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, PotionModel potion, Creature? target)
    {
        try
        {
            var me = runState is null ? null : LocalContext.GetMe(runState);
            if (!GuJournal.IsMine(potion, me)) return;
            string name = GuJournalPublic.TitleOf(potion);
            if (name.Length == 0) return;
            string tgt = target is null ? "" : GuJournalPublic.TitleOf(target);
            GuJournal.Record(runState, combatState, "potion",
                tgt.Length > 0 ? "用药：" + name + "（目标 " + tgt + "）" : "用药：" + name,
                GuJournalPublic.KeyOf(potion));
        }
        catch (Exception e) { GD.PrintErr("[蛊道纪事] 用药记录失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionDiscarded))]
public static class GuJournalPotionDiscardedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, PotionModel potion)
    {
        try
        {
            var me = runState is null ? null : LocalContext.GetMe(runState);
            if (!GuJournal.IsMine(potion, me)) return;
            string name = GuJournalPublic.TitleOf(potion);
            if (name.Length == 0) return;
            GuJournal.Record(runState, combatState, "potion", "丢弃药水：" + name, GuJournalPublic.KeyOf(potion));
        }
        catch (Exception e) { GD.PrintErr("[蛊道纪事] 药水丢弃记录失败: " + e.Message); }
    }
}

/// <summary>第 2 步：商店逐笔成交（含真实花费金额）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterItemPurchased))]
public static class GuJournalItemPurchasedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, MerchantEntry itemPurchased, int goldSpent)
    {
        try
        {
            if (player is null || !LocalContext.IsMe(player)) return;
            string name = itemPurchased is null ? "" : GuJournalPublic.TitleOf(itemPurchased);
            if (name.Length == 0) name = "商品";
            GuJournal.Record(runState, null, "shop",
                "商店：买 " + name + "，花 " + goldSpent.ToString(CultureInfo.InvariantCulture) + " 金",
                itemPurchased is null ? null : GuJournalPublic.KeyOf(itemPurchased));
        }
        catch (Exception e) { GD.PrintErr("[蛊道纪事] 商店记录失败: " + e.Message); }
    }
}

/// <summary>第 2 步：战斗胜利结算（层/回合由 Record 统一取）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatVictory))]
public static class GuJournalCombatVictoryPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, CombatRoom room)
    {
        try
        {
            var me = runState is null ? null : LocalContext.GetMe(runState);
            string hp = "";
            try
            {
                var c = me?.Creature;
                if (c is not null)
                {
                    var cur = c.GetType().GetProperty("CurrentHp")?.GetValue(c);
                    var max = c.GetType().GetProperty("MaxHp")?.GetValue(c);
                    if (cur is not null && max is not null) hp = "，剩余生命 " + cur + "/" + max;
                }
            }
            catch { }
            GuJournal.Record(runState, combatState, "combat", "战斗胜利" + hp);
        }
        catch (Exception e) { GD.PrintErr("[蛊道纪事] 战斗结算记录失败: " + e.Message); }
    }
}

/// <summary>第 2 步：休息处回血。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRestSiteHeal))]
public static class GuJournalRestSiteHealPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, bool isMimicked)
    {
        try
        {
            if (player is null || !LocalContext.IsMe(player)) return;
            GuJournal.Record(runState, null, "rest", "休息处：回复生命" + (isMimicked ? "（拟态）" : ""));
        }
        catch (Exception e) { GD.PrintErr("[蛊道纪事] 休息处记录失败: " + e.Message); }
    }
}

/// <summary>第 2 步：事件选项被选（本体没有 event-option 钩子，直接挂 EventOption.Chosen() 的 Postfix）。</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Events.EventOption), nameof(MegaCrit.Sts2.Core.Events.EventOption.Chosen))]
public static class GuJournalEventOptionPatch
{
    [HarmonyPostfix]
    private static void After(MegaCrit.Sts2.Core.Events.EventOption __instance)
    {
        try
        {
            if (__instance is null) return;
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var rs = rm is not null && rm.IsInProgress ? rm.DebugOnlyGetState() : null;
            string text = TextOf(__instance);
            if (text.Length == 0) return;
            GuJournal.Record(rs, null, "event", "事件选项：" + text, KeyOf(__instance));
        }
        catch (Exception e) { GD.PrintErr("[蛊道纪事] 事件选项记录失败: " + e.Message); }
    }

    private static string TextOf(MegaCrit.Sts2.Core.Events.EventOption opt)
    {
        try
        {
            var t = opt.GetType().GetProperty("Title")?.GetValue(opt);
            string s = t?.ToString() ?? "";
            if (s.Length > 0 && !s.StartsWith("LocString", StringComparison.Ordinal)) return s;
        }
        catch { }
        try
        {
            var k = opt.GetType().GetProperty("TextKey")?.GetValue(opt) as string;
            if (!string.IsNullOrEmpty(k)) return k!;
        }
        catch { }
        return "";
    }

    private static string? KeyOf(MegaCrit.Sts2.Core.Events.EventOption opt)
    {
        try
        {
            var t = opt.GetType().GetProperty("Title")?.GetValue(opt);
            if (t is not null)
            {
                string table = t.GetType().GetProperty("LocTable")?.GetValue(t)?.ToString() ?? "";
                string entry = t.GetType().GetProperty("LocEntryKey")?.GetValue(t)?.ToString() ?? "";
                if (table.Length > 0 && entry.Length > 0) return table + "|" + entry;
                if (entry.Length > 0) return entry;
            }
        }
        catch { }
        try { return opt.GetType().GetProperty("TextKey")?.GetValue(opt) as string; } catch { return null; }
    }
}

/// <summary>给外部（将来的面板/控制台）用的安全取值器。</summary>
internal static class GuJournalPublic
{
    internal static string TitleOf(object? model)
    {
        if (model is null) return "";
        try
        {
            var prop = model.GetType().GetProperty("Title");
            if (prop?.GetValue(model) is string s && s.Length > 0) return s;
        }
        catch { }
        return "";
    }

    internal static string? KeyOf(object? model)
    {
        if (model is null) return null;
        try
        {
            var tls = model.GetType().GetProperty("TitleLocString")?.GetValue(model);
            if (tls is not null)
            {
                string table = tls.GetType().GetProperty("LocTable")?.GetValue(tls)?.ToString() ?? "";
                string entry = tls.GetType().GetProperty("LocEntryKey")?.GetValue(tls)?.ToString() ?? "";
                if (table.Length > 0 && entry.Length > 0) return table + "|" + entry;
                if (entry.Length > 0) return entry;
            }
        }
        catch { }
        return null;
    }
}

