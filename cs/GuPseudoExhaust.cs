// 伪·消耗词条基建（2026-12-18 R391）。
//
// 口径（用户拍板）：遗物/卡牌里的 PP（使用次数）改写为一张牌的伪·消耗词条——
//   · 可使用 X 次；次数耗尽后该牌进入消耗牌堆（Exhaust）。
//   · 该牌进入弃牌堆时，将其返回手牌。
//   · 无视 PP（IgnorePP）：取消该牌进入消耗牌堆的行为（耗尽也不进 Exhaust）。
//
// 复用现役范式：
//   · 数据侧表：ConditionalWeakTable<CardModel, Box>（同 GuCardTurn / GuMultiEnchant，主表纯内存）。
//   · 存档：SerializableCard.Props.strings 通道，键 gu_pseudo_exhaust；写前 EnsurePropertyNetId 注册，
//     注册不上宁可不写（未注册键会触发本体校验和异常、整局卡死，第 28 轮实证）。
//   · 克隆：MutableClone 是所有克隆入口唯一汇聚点，次数跟战斗克隆搬过去。
//   · 门闸：参照 GuXianDaoReturn.Tick（战斗结束/Owner 存活/牌堆非 Hand/Play）。
//   · 移堆：CardPileCmd.Add(card, PileType, CardPilePosition.Top, null, false)。
//
// 本文件只提供可复用通路；具体哪张牌挂几次、是否无视 PP，由挂载遗物/卡牌在获得时调 Set 挂载。
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>伪·消耗次数侧表（纯静态）。</summary>
internal static class GuPseudoExhaust
{
    /// <summary>存档键；改这个值 = 老存档的伪消耗次数读不回来。</summary>
    internal const string PropsKey = "gu_pseudo_exhaust";

    private sealed class Box
    {
        public int Remaining;       // 剩余可使用次数
        public bool IgnorePP;       // 无视消耗：不进消耗牌堆
        public bool Returning;      // 防重入：正在回手，不二次触发（不存档）
    }

    private static readonly ConditionalWeakTable<CardModel, Box> Table = new();

    // ── 读 ──────────────────────────────────────────────────────────────

    internal static bool Has(CardModel? card)
        => card is not null && Table.TryGetValue(card, out _);

    internal static int GetRemaining(CardModel? card)
        => card is not null && Table.TryGetValue(card, out Box? b) ? b.Remaining : 0;

    internal static bool IsIgnorePP(CardModel? card)
        => card is not null && Table.TryGetValue(card, out Box? b) && b.IgnorePP;

    internal static bool IsReturning(CardModel? card)
        => card is not null && Table.TryGetValue(card, out Box? b) && b.Returning;

    // ── 写 ──────────────────────────────────────────────────────────────

    /// <summary>给卡牌挂载伪·消耗词条。<paramref name="remaining"/> 可使用次数；<paramref name="ignorePP"/> 无视消耗（不进消耗堆）。</summary>
    internal static void Set(CardModel card, int remaining, bool ignorePP)
    {
        if (card is null) return;
        remaining = Math.Max(0, remaining);
        try
        {
            if (Table.TryGetValue(card, out Box? b))
            {
                b.Remaining = remaining;
                b.IgnorePP = ignorePP;
                b.Returning = false;
            }
            else
            {
                Table.Add(card, new Box { Remaining = remaining, IgnorePP = ignorePP, Returning = false });
            }
        }
        catch (Exception e) { Log("Set 失败：" + e.GetType().Name + " " + e.Message); }
    }

    /// <summary>出牌后扣一次次数。返回耗尽（且不无视消耗）的判定。</summary>
    internal static bool Consume(CardModel card)
    {
        if (!Table.TryGetValue(card, out Box? b)) return false;
        if (b.Remaining > 0) b.Remaining--;
        return b.Remaining <= 0 && !b.IgnorePP;
    }

    internal static void MarkReturning(CardModel card, bool value)
    {
        if (Table.TryGetValue(card, out Box? b)) b.Returning = value;
    }

    // ── 存档通道 ────────────────────────────────────────────────────────

    /// <summary>打包格式：`次数:无视标志(0/1)`。无条目返回 null。</summary>
    internal static string? PackedOf(CardModel? card)
    {
        if (card is null || !Table.TryGetValue(card, out Box? b)) return null;
        return $"{b.Remaining}:{(b.IgnorePP ? 1 : 0)}";
    }

    internal static void RestorePacked(CardModel? card, string? packed)
    {
        if (card is null || string.IsNullOrEmpty(packed)) return;
        try
        {
            string[] parts = packed.Split(':');
            if (parts.Length < 2) return;
            if (!int.TryParse(parts[0], out int rem)) return;
            bool ignore = parts[1].Trim() == "1";
            Set(card, rem, ignore);
        }
        catch (Exception e) { Log("解包失败：" + e.GetType().Name + " " + e.Message); }
    }

    // ── 门闸（参照 GuXianDaoReturn.Tick）─────────────────────────────────

    internal static bool GateOk(CardModel self, CardModel? played)
    {
        try
        {
            CombatManager cm = CombatManager.Instance;
            if (cm is null || cm.IsOverOrEnding) return false;
            if (self.Owner is null) return false;
            if (self.Owner.Creature is null || self.Owner.Creature.IsDead) return false;
            if (played is not null && !ReferenceEquals(played.Owner, self.Owner)) return false;
            CardPile? pile = self.Pile;
            if (pile is null) return false;
            if (pile.Type == PileType.Hand || pile.Type == PileType.Play) return false;
            return true;
        }
        catch (Exception e) { Log("门闸异常：" + e.Message); return false; }
    }

    private static readonly HashSet<string> LoggedOnce = new();
    internal static void Log(string msg)
    {
        try { if (LoggedOnce.Add(msg)) Godot.GD.PrintErr("[伪消耗] " + msg); } catch { }
    }
}

// ═══════════════ 1. 出牌后：扣次数，耗尽（非无视消耗）→ 进消耗牌堆 ═══════════════

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuPseudoExhaustPlayedPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            CardModel? self = cardPlay?.Card;
            if (self is null || !GuPseudoExhaust.Has(self)) return;
            if (!GuPseudoExhaust.GateOk(self, cardPlay?.Card)) return;

            bool exhausted = GuPseudoExhaust.Consume(self);
            if (!exhausted) return;

            // 耗尽且不无视消耗 → 直接进消耗牌堆，不进弃牌堆、不回流
            GuPseudoExhaust.MarkReturning(self, true);
            _ = CardPileCmd.Add(self, PileType.Exhaust, CardPilePosition.Top, null, false);
            GuPseudoExhaust.MarkReturning(self, false);
        }
        catch (Exception e) { GuPseudoExhaust.Log("出牌结算失败：" + e.GetType().Name + " " + e.Message); }
    }
}

// ═══════════════ 2. 弃牌后：未耗尽的伪消耗牌返回手牌 ═══════════════

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardDiscarded))]
internal static class GuPseudoExhaustDiscardedPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, CardModel card)
    {
        try
        {
            if (card is null || !GuPseudoExhaust.Has(card)) return;
            if (GuPseudoExhaust.IsReturning(card)) return;
            // 已耗尽进消耗堆的牌不会到弃牌堆；到这里的都是未耗尽（或无视消耗）的，回流手牌
            if (!GuPseudoExhaust.GateOk(card, card)) return;

            GuPseudoExhaust.MarkReturning(card, true);
            _ = CardPileCmd.Add(card, PileType.Hand, CardPilePosition.Top, null, false);
            GuPseudoExhaust.MarkReturning(card, false);
        }
        catch (Exception e) { GuPseudoExhaust.Log("回流失败：" + e.GetType().Name + " " + e.Message); }
    }
}

// ═══════════════ 3. 存档：写 ═══════════════

[HarmonyPatch(typeof(CardModel), nameof(CardModel.ToSerializable))]
internal static class GuPseudoExhaustSavePatch
{
    [HarmonyPostfix]
    private static void After(CardModel __instance, ref SerializableCard __result)
    {
        try
        {
            if (__instance is null || __result is null) return;
            string? packed = GuPseudoExhaust.PackedOf(__instance);
            if (packed is null) return;
            if (!GuNetIdRegistrar.EnsurePropertyNetId(GuPseudoExhaust.PropsKey)) return;

            __result.Props ??= new SavedProperties();
            __result.Props.strings ??= new List<SavedProperties.SavedProperty<string>>();
            var list = __result.Props.strings;
            var slot = new SavedProperties.SavedProperty<string>(GuPseudoExhaust.PropsKey, packed);
            int idx = list.FindIndex(s => s.name == GuPseudoExhaust.PropsKey);
            if (idx >= 0) list[idx] = slot; else list.Add(slot);
        }
        catch { /* 写档失败不许影响本体 */ }
    }
}

// ═══════════════ 4. 存档：读 ═══════════════

[HarmonyPatch(typeof(CardModel), nameof(CardModel.FromSerializable))]
internal static class GuPseudoExhaustLoadPatch
{
    [HarmonyPostfix]
    private static void After(SerializableCard? save, ref CardModel? __result)
    {
        try
        {
            if (__result is null || save?.Props?.strings is null) return;
            foreach (SavedProperties.SavedProperty<string> s in save.Props.strings)
            {
                if (s.name != GuPseudoExhaust.PropsKey) continue;
                GuPseudoExhaust.RestorePacked(__result, s.value);
                break;
            }
        }
        catch { }
    }
}

// ═══════════════ 5. 克隆：次数跟战斗克隆搬过去 ═══════════════

[HarmonyPatch(typeof(AbstractModel), nameof(AbstractModel.MutableClone))]
internal static class GuPseudoExhaustClonePatch
{
    [HarmonyPostfix]
    private static void After(AbstractModel __instance, ref AbstractModel __result)
    {
        try
        {
            if (__instance is CardModel src && __result is CardModel dst && GuPseudoExhaust.Has(src))
            {
                GuPseudoExhaust.Set(dst, GuPseudoExhaust.GetRemaining(src), GuPseudoExhaust.IsIgnorePP(src));
            }
        }
        catch { }
    }
}
