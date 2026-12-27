// 蛊界·多重附魔补丁层
// 作用：把 GuMultiEnchant 侧表里的「第 2 个起」的附魔，接进本体的四条管道。
// 全部 Postfix + 自兜异常：任何一个补丁炸了都只是这些附魔失效，绝不影响本体。
//
// 落点依据（gameproj 反编译源码，2026-11-28 核实）：
//   Hook.ModifyDamage            :1537  附魔伤害加成只读 card.Enchantment 主槽
//   Hook.ModifyBlock             :1364  附魔格挡加成同上
//   CardModel.OnPlayWrapper      :2020  本体只 await 主槽 Enchantment.OnPlay（:2108）
//   CardModel.ToSerializable     :2429  写档
//   CardModel.FromSerializable   :2447  读档
//   CardModel.CreateCloneForPlayer :2400 进战斗克隆（DeepCloneFields 只重建主槽）
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

// ═══════════════ 1. 数值：伤害 ═══════════════

/// <summary>
/// 侧表附魔的伤害加成。本体只对主槽跑 EnchantDamageAdditive/Multiplicative（Hook.cs:1537 起），
/// 这里按同样的顺序（先加法后乘法）把侧表补上。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class GuMultiEnchantDamagePatch
{
    [HarmonyPostfix]
    private static void After(
        CardModel? cardSource,
        decimal damage,
        ValueProp props,
        ModifyDamageHookType modifyDamageHookType,
        ref decimal __result)
    {
        try
        {
            if (cardSource is null) return;
            List<EnchantmentModel> extras = GuMultiEnchant.Extras(cardSource);
            if (extras.Count == 0) return;

            decimal num = __result;
            bool add = modifyDamageHookType.HasFlag(ModifyDamageHookType.Additive);
            bool mul = modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative);
            if (!add && !mul) return;

            foreach (EnchantmentModel e in extras)
            {
                if (add) num += e.EnchantDamageAdditive(num, props);
                if (mul) num *= e.EnchantDamageMultiplicative(num, props);
            }
            __result = Math.Max(0m, num);
        }
        catch (Exception e) { GuMultiEnchant.Log($"[多重附魔] 伤害转发失败：{e.GetType().Name}"); }
    }
}

// ═══════════════ 2. 数值：格挡 ═══════════════

/// <summary>侧表附魔的格挡加成（Nimble 这类走 EnchantBlockAdditive）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyBlock))]
internal static class GuMultiEnchantBlockPatch
{
    [HarmonyPostfix]
    private static void After(CardModel? cardSource, ref decimal __result)
    {
        try
        {
            if (cardSource is null) return;
            List<EnchantmentModel> extras = GuMultiEnchant.Extras(cardSource);
            if (extras.Count == 0) return;

            decimal num = __result;
            foreach (EnchantmentModel e in extras)
            {
                num += e.EnchantBlockAdditive(num);
                num *= e.EnchantBlockMultiplicative(num);
            }
            __result = Math.Max(0m, num);
        }
        catch (Exception e) { GuMultiEnchant.Log($"[多重附魔] 格挡转发失败：{e.GetType().Name}"); }
    }
}

// ═══════════════ 3. 出牌：侧表附魔的 OnPlay ═══════════════

/// <summary>
/// 本体出牌后只 await 主槽附魔的 OnPlay（CardModel.cs:2108）。
/// 这里补跑侧表附魔的 OnPlay（Momentum 这类出牌即生效的）。
/// ⚠ 本体这个方法签名里**没有 CardPlay**，所以只能传 null —— 依赖 cardPlay 参数的附魔拿不到上下文。
///   那些附魔（Glam/Spiral 的播放次数、Sown/Swift/Vigorous 的 AfterCardPlayed）走下面第 4 节。
/// 主槽已在原地跑过，绝不重复。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.OnPlayWrapper))]
internal static class GuMultiEnchantPlayPatch
{
    [HarmonyPostfix]
    private static void After(CardModel __instance, PlayerChoiceContext choiceContext)
    {
        try
        {
            if (__instance is null) return;
            List<EnchantmentModel> extras = GuMultiEnchant.Extras(__instance);
            foreach (EnchantmentModel e in extras)
            {
                // OnPlayWrapper 是 async Task，Postfix 同步返回后本体才继续 await。
                // fire-and-forget 会丢异常且顺序错乱，故同步等待。
                e.OnPlay(choiceContext, null).GetAwaiter().GetResult();
            }
        }
        catch (Exception e) { GuMultiEnchant.Log($"[多重附魔] OnPlay 转发失败：{e.GetType().Name} {e.Message}"); }
    }
}

// ═══════════════ 4. 被动：抽牌 / 出牌后 / 弃牌 / 消耗 / 洗牌 / 清手 ═══════════════

/// <summary>
/// 依赖「卡牌事件」的附魔（Slither 抽到即改耗能、Sown/Swift/Vigorous 出牌后触发…）。
/// 本体只把这些事件发给 Hook 监听器里的主槽附魔，侧表的收不到，这里按牌补发。
/// 只发给「事件涉及的那张牌」身上的侧表附魔，不广播，避免串台。
/// </summary>
internal static class GuMultiEnchantPassiveForward
{
    /// <summary>把某个回调用侧表附魔再跑一遍，同步等待以免乱序。</summary>
    internal static void Run(CardModel? card, string tag, Func<EnchantmentModel, Task> call)
    {
        if (card is null) return;
        try
        {
            foreach (EnchantmentModel e in GuMultiEnchant.Extras(card))
            {
                call(e).GetAwaiter().GetResult();
            }
        }
        catch (Exception ex) { GuMultiEnchant.Log($"[多重附魔] {tag} 转发失败：{ex.GetType().Name} {ex.Message}"); }
    }
}

/// <summary>抽牌后（Slither 靠这个把耗能随机改掉）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardDrawn))]
internal static class GuMultiEnchantDrawnPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, CardModel card, bool fromHandDraw)
        => GuMultiEnchantPassiveForward.Run(card, "AfterCardDrawn", e => e.AfterCardDrawn(choiceContext, card, fromHandDraw));
}

/// <summary>出牌后（Sown/Swift/Vigorous/Goopy/Glam 靠这个）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuMultiEnchantPlayedPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, CardPlay cardPlay)
        => GuMultiEnchantPassiveForward.Run(cardPlay?.Card, "AfterCardPlayed", e => e.AfterCardPlayed(choiceContext, cardPlay!));
}

/// <summary>弃牌后。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardDiscarded))]
internal static class GuMultiEnchantDiscardedPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, CardModel card)
        => GuMultiEnchantPassiveForward.Run(card, "AfterCardDiscarded", e => e.AfterCardDiscarded(choiceContext, card));
}

/// <summary>消耗后。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardExhausted))]
internal static class GuMultiEnchantExhaustedPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, CardModel card, bool causedByEthereal)
        => GuMultiEnchantPassiveForward.Run(card, "AfterCardExhausted", e => e.AfterCardExhausted(choiceContext, card, causedByEthereal));
}

/// <summary>
/// 出牌次数（Glam / Spiral：额外打出 N 次）。本体 GetEnchantedReplayCount 只问主槽，
/// 这里把侧表的 EnchantPlayCount 也乘上去（按附魔出现顺序依次作用）。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.GetEnchantedReplayCount))]
internal static class GuMultiEnchantReplayPatch
{
    [HarmonyPostfix]
    private static void After(CardModel __instance, ref int __result)
    {
        try
        {
            if (__instance is null) return;
            foreach (EnchantmentModel e in GuMultiEnchant.Extras(__instance))
            {
                __result = e.EnchantPlayCount(__result);
            }
        }
        catch (Exception e) { GuMultiEnchant.Log($"[多重附魔] 出牌次数转发失败：{e.GetType().Name}"); }
    }
}

// ═══════════════ 4. 存档：写 ═══════════════

/// <summary>
/// 写档。CardModel 没有 Props 字段，唯一可写位置是 ToSerializable 返回的
/// SerializableCard.Props（本体在这个对象里存 [SavedProperty] 反射出来的属性）。
/// 我们往它的 strings 里塞一个自己的键，读档时再取回来。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.ToSerializable))]
internal static class GuMultiEnchantSavePatch
{
    [HarmonyPostfix]
    private static void After(CardModel __instance, ref SerializableCard __result)
    {
        try
        {
            if (__instance is null || __result is null) return;
            string? packed = GuMultiEnchant.PackedOf(__instance);
            if (packed is null) return;

            // ★★第 28 轮：写之前必须先让这个键名能查到 net ID。
            //   否则本体会在动作收尾算校验和时抛
            //   `SavedProperty name gu_extra_ench could not be mapped to any net ID!`
            //   → 动作队列失效 → 战斗既结束不了也前进不了（用户日志实证）。
            //   注册不成就宁可不写这一条：存档少一个额外附魔，也好过整局卡死。
            if (!GuNetIdRegistrar.EnsurePropertyNetId(GuMultiEnchant.Key))
            {
                GuMultiEnchant.Log("[多重附魔] 键名未注册，本次跳过写档（避免序列化崩溃）");
                return;
            }

            __result.Props ??= new SavedProperties();
            __result.Props.strings ??= new List<SavedProperties.SavedProperty<string>>();

            List<SavedProperties.SavedProperty<string>> list = __result.Props.strings;
            var slot = new SavedProperties.SavedProperty<string>(GuMultiEnchant.Key, packed);
            int idx = list.FindIndex(s => s.name == GuMultiEnchant.Key);
            if (idx >= 0) list[idx] = slot;
            else list.Add(slot);
        }
        catch (Exception e) { GuMultiEnchant.Log($"[多重附魔] 写档失败：{e.GetType().Name}"); }
    }
}

// ═══════════════ 5. 存档：读 ═══════════════

/// <summary>
/// 读档。FromSerializable 里 saved.Props.Fill(card) 只填「本体认识的属性名」，
/// 我们的键不在其中会被静默忽略 —— 所以必须在这里自己取出来还原进侧表。
/// 必须在恢复数值之后做，故用 Postfix。
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.FromSerializable))]
internal static class GuMultiEnchantLoadPatch
{
    [HarmonyPostfix]
    private static void After(SerializableCard? save, ref CardModel? __result)
    {
        try
        {
            if (__result is null || save?.Props?.strings is null) return;
            foreach (SavedProperties.SavedProperty<string> s in save.Props.strings)
            {
                if (s.name != GuMultiEnchant.Key) continue;
                if (string.IsNullOrEmpty(s.value)) break;
                GuMultiEnchant.RestorePacked(__result, s.value);
                GuMultiEnchant.Refresh(__result);
                break;
            }
        }
        catch (Exception e) { GuMultiEnchant.Log($"[多重附魔] 读档失败：{e.GetType().Name}"); }
    }
}

// ═══════════════ 7. 战斗结束：解绑，避免悬挂引用 ═══════════════

/// <summary>
/// 战斗里的卡牌是牌组的克隆，附魔实例绑在克隆上。战斗结束克隆会销毁，
/// 但实例还攥着 Card 引用（EnchantmentModel._card）。这里统一解绑，
/// 防止后续别处再摸到已死的卡触发 AssertMutable 异常。
/// 牌组里的原牌不受影响 —— 它们的实例是另一批。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
internal static class GuMultiEnchantCombatEndPatch
{
    [HarmonyPostfix]
    private static void After()
    {
        try { GuMultiEnchant.UnbindAll(); }
        catch (Exception e) { GuMultiEnchant.Log($"[多重附魔] 战斗结束清理失败：{e.GetType().Name}"); }
    }
}

// ═══════════════ 6. 克隆：侧表跟着搬 ═══════════════

/// <summary>
/// 克隆时把侧表抄过去。
/// ⚠ 挂 <see cref="AbstractModel.MutableClone"/> 而不是 CreateClone / CreateCloneForPlayer：
///   实测克隆入口有两条以上（CreateCloneForPlayer、CreateClone，以及 Anger/DualWield/Nightmare/
///   MusicBox/BurningSticks 等直接调 CreateClone），还有 ClonePreservingMutability 直连 MutableClone。
///   只有 MutableClone 是它们的**唯一汇聚点**（AbstractModel.cs:173：MemberwiseClone → DeepCloneFields → AfterCloned）。
///   挂这里一处覆盖全部，不会漏。
/// 时机必须晚于 DeepCloneFields —— Postfix 正好在 DeepCloneFields+AfterCloned 之后，满足。
/// </summary>
[HarmonyPatch(typeof(AbstractModel), nameof(AbstractModel.MutableClone))]
internal static class GuMultiEnchantClonePatch
{
    [HarmonyPostfix]
    private static void After(AbstractModel __instance, ref AbstractModel __result)
    {
        try
        {
            if (__instance is CardModel src && __result is CardModel dst)
            {
                GuMultiEnchant.CopyTo(src, dst);
            }
        }
        catch (Exception e) { GuMultiEnchant.Log($"[多重附魔] 克隆迁移失败：{e.GetType().Name}"); }
    }
}