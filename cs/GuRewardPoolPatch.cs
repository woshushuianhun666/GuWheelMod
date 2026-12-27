// ★2026-12-17 第286轮：战斗奖励「按修为转数给张数 + ±3 转窗口 + 第 4 张杀招 + 稀有度概率与保底」
//   （第275轮版：固定 4 张 + 末位无色 + 45% 我方差池混入；本轮在该骨架上升级，旧口径仍可开关退回）
//
// ── 用户口径（逐条拍板）──
//   ① 一转修为只给「当前转数 ±3」的转数卡（含边界，夹 1~9；十转取 7~10）；商店不吃这套。
//   ② 张数 = 转数 + 3：1 转 4 张 …… 9 转 12 张（十转 13）。
//   ③ 第 4 张固定是杀招/无色卡，杀招也吃 ±3；第 5 张起回到常规位。
//   ④ 稀有度按本体概率：普通 60/37/3、精英 50/40/10、Boss 必稀有；保底保留（非稀有每张 +1%，出稀有清零）。
//   ⑤ 杀招＝无色牌，只从第 4 张出，常规位不放杀招（避免「杀招被当普通稀有牌抽走」）。
//
// ── 挂哪 ──
//   本体 `CardFactory.CreateForReward` 生成本体那几张后必然调用
//     Hook.TryModifyCardRewardOptions(player.RunState, player, list2, options)
//   `CardReward.Populate()` 的手动设牌分支也调它 ⇒ Postfix 一处覆盖「正常奖励」与「手动指定卡池」。
//   `creationOptions.Source != CardCreationSource.Encounter` 直接跳过 ⇒ 商店/事件天然豁免。
//
// ── 可关项（user://gu_settings.json）──
//   gu_reward_four=false → 只按概率替换，不动张数与第 4 张
//   gu_reward_turn_rule=false → 张数回到固定 gu_reward_count（1~6），不做 ±3 过滤
//   gu_card_chance=0 → 完全不混入我方卡
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 战斗奖励卡池改造（赛尔号 SeerGlobalCardRewardPatch 的功能等价复刻）。
/// 由 ModEntry 在 group≥3 时 PatchConcrete 装配；任何异常都只记日志，绝不让奖励界面崩。
/// </summary>
public static class GuRewardPoolPatch
{
    private const string Tag = "[蛊界奖励] ";

    /// <summary>
    /// 上一次处理过的列表（只用于日志去重，不拦逻辑）：
    /// 本体的 CardFactory.CreateForReward 与 CardReward.Populate 的手动分支是**互斥**的，
    /// 同一个列表正常只进这里一次，所以不做拦截（赛尔也不做），否则「重掷」后会二次加工。
    /// </summary>
    private static readonly HashSet<int> _logged = new();

    internal static void PatchConcrete(Harmony harmony)
    {
        try
        {
            var m = AccessTools.Method(typeof(Hook), nameof(Hook.TryModifyCardRewardOptions));
            if (m is null)
            {
                GD.PrintErr(Tag + "找不到 Hook.TryModifyCardRewardOptions，4 张奖励不会生效");
                return;
            }
            harmony.Patch(m, postfix: new HarmonyMethod(typeof(GuRewardPoolPatch), nameof(Postfix)));
            GD.Print(Tag + "已挂 Hook.TryModifyCardRewardOptions（战斗奖励 4 张 + 末位无色 + 我方差池混入）");
        }
        catch (Exception e) { GD.PrintErr(Tag + "装配失败: " + e.Message); }
    }

    private static void Postfix(IRunState runState, Player player,
                                List<CardCreationResult> cardRewardOptions,
                                CardCreationOptions creationOptions)
    {
        try
        {
            if (player is null || runState is null || cardRewardOptions is null || creationOptions is null) return;
            // 只认战斗奖励（Encounter = 普通/精英/BOSS 房）。商店、事件、Boss 遗物另走别的入口。
            if (creationOptions.Source != CardCreationSource.Encounter) return;

            int key = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(cardRewardOptions);

            bool turnRule = GuModSettings.GuRewardTurnRuleEnabled;
            int rank = GuRewardRules.Rank;
            GuRewardRules.SyncPity(GuEconomy.Seed);

            int wantCount = turnRule
                ? GuRewardRules.RewardCount(rank)                  // 用户口径：张数 = 转数 + 3
                : Math.Max(1, GuModSettings.GuRewardCount);        // 旧行为：固定 4（可配 1~6）
            double chanceCfg = GuModSettings.ClampDouble(GuModSettings.GuCardChancePercent / 100.0, 0.0, 1.0);
            // 开着转数规则时奖励位必须全是蛊界卡：混原版卡就没有「转数」可言，
            // 与「一转只会拿到 ±3 转的卡」直接冲突。因此这一档强制 100%（原版卡只做兜底）。
            double chance = turnRule ? 1.0 : chanceCfg;

            int lo = GuRewardRules.MinTurn, hi = GuRewardRules.MaxTurn;
            if (turnRule) GuRewardRules.Window(rank, out lo, out hi);

            var oursAll = CollectOurCombatCards(player);
            var shaAll = oursAll.Where(c => GuShaZhaoNames.Is(c.Id.Entry)).ToList();
            // 常规位不放杀招：杀招＝无色牌，只从第 4 张出（用户口径）。
            var regularAll = oursAll.Where(c => !GuShaZhaoNames.Is(c.Id.Entry)).ToList();

            var shaPool = turnRule ? GuRewardRules.FilterWindow(shaAll, lo, hi).ToList() : shaAll;
            var regularPool = turnRule ? GuRewardRules.FilterWindow(regularAll, lo, hi).ToList() : regularAll;

            var vanilla = CollectOtherCombatCards(player);
            var colorless = CollectColorlessCards(player);
            Rng rng = creationOptions.RngOverride ?? player.PlayerRng.Rewards;

            RoomType? room = null;
            try { room = runState.CurrentRoom?.RoomType; } catch { /* 没有房间信息按普通房算 */ }

            bool changed = false;

            // ── 关掉「4 张改造」时退回旧的最小行为：只按概率替换，不动张数与第 4 张 ──
            if (!GuModSettings.GuRewardFourEnabled)
            {
                if (chanceCfg > 0.0 && regularPool.Count > 0)
                {
                    for (int i = 0; i < cardRewardOptions.Count; i++)
                    {
                        if (rng.NextFloat(1f) >= (float)chanceCfg) continue;
                        var made = Make(player, PickByRarity(rng, regularPool, cardRewardOptions[i]?.Card?.Rarity));
                        if (made is null) continue;
                        cardRewardOptions[i] = new CardCreationResult(made);
                        changed = true;
                    }
                }
                if (changed && _logged.Add(key))
                {
                    if (_logged.Count > 256) _logged.Clear();
                    GD.Print(Tag + $"战斗奖励已按概率替换（未改张数）：{cardRewardOptions.Count} 张，我方概率 {chanceCfg * 100:0}%");
                }
                return;
            }

            // ① 逐张按概率替换成我方池（第 4 张先跳过，留给杀招位）
            //    开着转数规则时，稀有度由我们按本体概率掷（带保底），不再照抄原卡稀有度。
            if (chance > 0.0 && regularPool.Count > 0)
            {
                for (int i = 0; i < cardRewardOptions.Count; i++)
                {
                    if (i == GuRewardRules.ShaZhaoSlot) continue;
                    if (rng.NextFloat(1f) >= (float)chance) continue;
                    CardRarity want = turnRule
                        ? GuRewardRules.RollRarity(rng, room)
                        : (cardRewardOptions[i]?.Card?.Rarity ?? CardRarity.Common);
                    var made = Make(player, GuRewardRules.PickByRarity(rng, regularPool, want));
                    if (made is null) continue;
                    cardRewardOptions[i] = new CardCreationResult(made);
                    changed = true;
                }
            }

            // ② 张数对齐到 wantCount（多了砍尾，少了补齐；第 4 张在 wantCount≥4 时不会被砍）
            while (cardRewardOptions.Count > wantCount) cardRewardOptions.RemoveAt(cardRewardOptions.Count - 1);

            int guard = 0;
            while (cardRewardOptions.Count < wantCount && guard++ < 32)
            {
                CardModel? pick = null;
                bool wantOurs = regularPool.Count > 0 && chance > 0.0 && rng.NextFloat(1f) < (float)chance;
                if (wantOurs)
                {
                    CardRarity want = turnRule ? GuRewardRules.RollRarity(rng, room) : CardRarity.Common;
                    pick = GuRewardRules.PickByRarity(rng, regularPool, want);
                }
                if (pick is null && vanilla.Count > 0) pick = vanilla[rng.NextInt(vanilla.Count)];
                if (pick is null && regularPool.Count > 0) pick = regularPool[rng.NextInt(regularPool.Count)];
                if (pick is null) break;
                var made = Make(player, pick);
                if (made is null) break;
                cardRewardOptions.Add(new CardCreationResult(made));
                changed = true;
            }

            // ③ 第 4 张 = 杀招（无色位）。杀招转数同样吃 ±3；窗口内为空再退回全量杀招。
            if (cardRewardOptions.Count > GuRewardRules.ShaZhaoSlot)
            {
                var cur = cardRewardOptions[GuRewardRules.ShaZhaoSlot]?.Card;
                bool already = cur is not null && GuShaZhaoNames.Is(cur.Id.Entry);
                if (!already)
                {
                    var src = shaPool.Count > 0 ? shaPool
                            : shaAll.Count > 0 ? shaAll
                            : colorless.Count > 0 ? colorless
                            : null;
                    if (src is not null)
                    {
                        var made = Make(player, src[rng.NextInt(src.Count)]);
                        if (made is not null)
                        {
                            cardRewardOptions[GuRewardRules.ShaZhaoSlot] = new CardCreationResult(made);
                            changed = true;
                        }
                    }
                }
            }

            if (changed && _logged.Add(key))
            {
                if (_logged.Count > 256) _logged.Clear();
                GD.Print(Tag + $"战斗奖励已改造：{cardRewardOptions.Count} 张"
                         + (turnRule ? $"（{rank} 转 → 应给 {wantCount} 张，窗口 {lo}~{hi} 转）" : "（固定张数）")
                         + $"｜常规位 {regularPool.Count} 张｜杀招 {shaPool.Count}/{shaAll.Count} 张"
                         + $"｜稀有保底 +{GuRewardRules.PityPercent}%｜我方概率 {chance * 100:0}%");
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + "改造奖励失败（本次按原版显示）: " + e.Message); }
    }

    /// <summary>本体 CreateCard：把「模板卡」变成玩家这一局持有的实例（赛尔同写法 ICardScope.CreateCard）。</summary>
    private static CardModel? Make(Player player, CardModel? template)
    {
        if (template is null) return null;
        try { return ((ICardScope)player.RunState).CreateCard(template, player); }
        catch (Exception e) { GD.PrintErr(Tag + "CreateCard 失败 " + template.Id.Entry + ": " + e.Message); return null; }
    }

    /// <summary>
    /// 按稀有度挑：优先同稀有度，池里没有就往「普通→罕见→稀有」退。
    /// 与赛尔 RollForRarity 的降级思路一致，只是不读 PlayerOdds（那套概率是本体给非模组池算的）。
    /// </summary>
    private static CardModel? PickByRarity(Rng rng, List<CardModel> pool, CardRarity? prefer)
    {
        if (pool.Count == 0) return null;
        if (prefer.HasValue)
        {
            var same = pool.Where(c => c.Rarity == prefer.Value).ToList();
            if (same.Count > 0) return same[rng.NextInt(same.Count)];
        }
        return pool[rng.NextInt(pool.Count)];
    }

    /// <summary>
    /// 「我们模组的卡」= 卡池类名命中蛊界/千问诸名的池（Wujimozun / YouHunMoZun / GuJie / GuWheel / GuZhenRen）。
    /// ⚠ 不用 Assembly 判定：2283 张 GuCardStub 在 ExampleMod，设置页与配置台在 GuWheelMod，跨程序集。
    /// </summary>
    private static List<CardModel> CollectOurCombatCards(Player player)
    {
        var list = new List<CardModel>();
        try
        {
            foreach (var pool in ModelDb.AllCardPools)
            {
                if (!IsOursPoolName(pool.GetType().Name)) continue;
                try
                {
                    list.AddRange(pool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint));
                }
                catch { /* 某个池解锁状态异常不影响其它池 */ }
            }
            list = CardFactory.FilterForCombat(list)
                .Where(c => c.Rarity != CardRarity.Basic)      // 打击/防御不进奖励
                .DistinctBy(c => c.Id)
                .ToList();
        }
        catch (Exception e) { GD.PrintErr(Tag + "收集我方卡池失败: " + e.Message); }
        return list;
    }

    /// <summary>本体/其它模组的卡（补张数时的兜底）。排除我方池与无色池，避免与「末位无色」撞车。</summary>
    private static List<CardModel> CollectOtherCombatCards(Player player)
    {
        var list = new List<CardModel>();
        try
        {
            foreach (var pool in ModelDb.AllCardPools)
            {
                string n = pool.GetType().Name;
                if (IsOursPoolName(n)) continue;
                if (n.IndexOf("Colorless", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                try
                {
                    list.AddRange(pool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint));
                }
                catch { }
            }
            list = CardFactory.FilterForCombat(list)
                .Where(c => c.Rarity != CardRarity.Basic)
                .DistinctBy(c => c.Id)
                .ToList();
        }
        catch (Exception e) { GD.PrintErr(Tag + "收集本家卡池失败: " + e.Message); }
        return list;
    }

    /// <summary>
    /// 「我们模组的卡」= 卡池类名命中的池。
    /// ★第286轮补漏：2283 张蛊虫卡有 1947 张挂在 `Dao{X}CardPool`（DaoPools.g.cs，35 个道池）里，
    ///   类名不含 wujimozun/gujie 等字样，原先被当成「本家池」漏掉 —— 现在按 `Dao*CardPool` 前缀收进来。
    /// ⚠ 不用 Assembly 判定：2283 张 GuCardStub 在 ExampleMod，设置页与配置台在 GuWheelMod，跨程序集。
    /// </summary>
    private static bool IsOursPoolName(string n) =>
        n.IndexOf("wujimozun", StringComparison.OrdinalIgnoreCase) >= 0
     || n.IndexOf("youhunmozun", StringComparison.OrdinalIgnoreCase) >= 0
     || n.IndexOf("gujie", StringComparison.OrdinalIgnoreCase) >= 0
     || n.IndexOf("guwheel", StringComparison.OrdinalIgnoreCase) >= 0
     || n.IndexOf("guzhenren", StringComparison.OrdinalIgnoreCase) >= 0
     || (n.StartsWith("Dao", StringComparison.Ordinal) && n.EndsWith("CardPool", StringComparison.Ordinal));

    /// <summary>本体无色池（含我们 GuColorlessInjectPatch 注入的杀招卡）。</summary>
    private static List<CardModel> CollectColorlessCards(Player player)
    {
        var list = new List<CardModel>();
        try
        {
            foreach (var pool in ModelDb.AllCardPools)
            {
                if (pool.GetType().Name.IndexOf("Colorless", StringComparison.OrdinalIgnoreCase) < 0) continue;
                try
                {
                    list.AddRange(pool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint));
                }
                catch { }
            }
            list = CardFactory.FilterForCombat(list)
                .Where(c => c.Rarity != CardRarity.Basic)
                .DistinctBy(c => c.Id)
                .ToList();
        }
        catch (Exception e) { GD.PrintErr(Tag + "收集无色池失败: " + e.Message); }
        return list;
    }
}