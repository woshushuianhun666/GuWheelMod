#nullable disable
// 道包卡池过滤补丁（R1071 / 2026-12-27）
//
// ── 落点选型（照本体源码，不是猜）──
//   1) 奖励通路：CardFactory.CreateForReward →（私有）CreateForReward
//        第 217 行 `options = Hook.ModifyCardRewardCreationOptions(player.RunState, player, options);`
//        第 218 行 `options.GetPossibleCards(player)`   ← 这里才应用 options.CardPoolFilter
//      ⇒ 给 Hook.ModifyCardRewardCreationOptions 挂 Postfix，用 options.WithFilter(...) 合进我们的判据。
//      战斗奖励 / 事件奖励 / 遗物奖励（Orrery、ScrollBoxes）全部走这一条，一处接全通。
//   2) 商店通路：CardFactory.CreateForMerchant(player, options, blacklist, type/rarity)
//        第 43/71 行 `options = Hook.ModifyMerchantCardPool(player.RunState, player, options);`
//      ⇒ 给 Hook.ModifyMerchantCardPool 挂 Postfix，直接对集合 Where 一遍。
//
// ── 为什么不直接 patch CardCreationOptions.GetPossibleCards ──
//   GetPossibleCards 也被「初始牌组、变换（transform）、战斗内生成」等地方用；
//   在那层拦会把玩家已有的牌/固定来源也挡掉。走 Hook 只影响「新生成的奖励与商店货」，
//   语义与用户要的「没勾选的包本局不出现」一致。
//
// ── 空池兜底 ──
//   两个 Postfix 都先预检「过滤后还有没有牌」；没有就本次放行全部并打一条错误日志。
//   否则本体在 CreateForReward 里会抛 InvalidOperationException（奖励直接消失/流程卡住）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>奖励选项：把道包判据合进 options.CardPoolFilter（战斗/事件/遗物奖励通吃）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardRewardCreationOptions))]
internal static class GuCardPackRewardOptionsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, CardCreationOptions options, ref CardCreationOptions __result)
    {
        try
        {
            CardCreationOptions opts = __result ?? options;
            if (opts == null) return;
            if (!GuCardPack.ShouldFilter(opts)) return;          // 全开 / 本体禁止改池 → 不介入
            if (GuCardPack.IsOurs(opts.CardPoolFilter)) return;  // 同一次抽牌会被调多次，别层层套
            if (!GuCardPack.HasAnySurvivor(opts, player))
            {
                GuCardPack.WarnEmpty("奖励生成");
                return;
            }
            __result = opts.WithFilter(GuCardPack.Compose(opts.CardPoolFilter));
        }
        catch (Exception e)
        {
            GD.PrintErr("[道包] 奖励过滤挂接失败（本次不过滤）: " + e.Message);
        }
    }
}

/// <summary>商店货架：对候选集合按道包开关过滤（两个 CreateForMerchant 重载都走这一个 Hook）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMerchantCardPool))]
internal static class GuCardPackMerchantPoolPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, IEnumerable<CardModel> options, ref IEnumerable<CardModel> __result)
    {
        try
        {
            IEnumerable<CardModel> src = __result ?? options;
            if (src == null) return;
            if (GuCardPack.AllOn) return;                        // 全开：一个都不碰，零开销

            List<CardModel> all = src.ToList();
            if (all.Count == 0) return;

            List<CardModel> kept = all.Where(c => GuCardPack.Allow(c)).ToList();
            if (kept.Count == 0)
            {
                GuCardPack.WarnEmpty("商店货架");
                return;
            }
            __result = kept;
        }
        catch (Exception e)
        {
            GD.PrintErr("[道包] 商店过滤挂接失败（本次不过滤）: " + e.Message);
        }
    }
}