// ─────────────────────────────────────────────────────────────────────────────
//  进阶难度项补丁集合（第 54 轮，2026-12-11）
//
//  对应赛尔号 A11–A30 里**本模组可做**的那些项。每项都标出赛尔号原实现位置供核对。
//  ★R172（2026-12-15）更正：本行原写「不可做的项 A14/A20/A21/A23/A26/A29/A30」是**第 54 轮的错判**，
//    其中 A21/A23/A29/A30 四项已在 R172 第 3 步全部落地，只是不在本文件：
//      A21/A22(货架)/A23/A24 → GuAscHighTier.cs
//      A27 强化（改本文件既有类）／A28 → GuAscA28StatCrush.cs
//      A29 → GuAscA29ThreeRealms.cs／A30 → GuAscA30FirstStrike.cs
//    真正未做的只剩 A14/A20/A26（理由见 GuDifficulty.cs 头注释）。
//    ⚠教训：「不可做」是**当时没找到挂载点**的意思，不等于本体没有该设施 ——
//      A29 曾据"本体反编译零命中"断言无路，被用户一句「赛尔号模组有三位首领点」推翻，
//      真因是那次查的是参考模组的件、不是本体；后来查到本体确实没有第三首领设施，
//      但赛尔号用 CWT 侧挂＋透出补丁自建出来了 ⇒ 我方照做并补了两处它会卡死玩家的洞。
//
//  A11 怪物异能觉醒  : 接 GuMonsterAbilityPatch 的概率（LvMonsterAwaken=11）
//  A12 药剂匮乏      : 药水掉落判定降档
//  A15 宿敌狂暴      : 前三幕原生怪攻防强化
//  A16 劣质赏赐      : 卡牌奖励稀有度贬抑
//  A17 空匮宝箱      : 精英不掉遗物 + 宝箱为空
//  A18 未琢璞玉      : 战斗卡奖励升级率归零
//  A19 双影双生      : 每一幕两名首领
//  A22 珍宝贬抑      : 遗物稀有度重排
//  A24 残息难继      : 先古只回已损一半
//  A25 厄运缠身      : 开局塞一张诅咒
//  A27 技艺退化      : 跨幕降级已升级卡牌
//
//  ⚠ 每个 [HarmonyPatch] 类都必须登记 ModEntry.cs 的 Group1，否则静默不装。
//  ⚠ 所有补丁内部 try/catch，异常一律「放行原逻辑」，绝不因难度系统让游戏崩。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

// ═══════════════════════════════════════════════════════════════════════════
//  A12 药剂匮乏 —— 药水掉落率降档
//  赛尔号：SeerA12PotionOddsPatch 挂 PotionRewardOdds.Roll
//  本体：PotionRewardOdds.Roll(Player, RoomType) :54
//        内部 currentValue ±0.1f 保底步长；Elite 额外 +25%×0.5
//  做法：Postfix 把「掷到成功」再按概率驳回，等效于把掉落率打折。
//        ⚠ 不能直接改 CurrentValue（protected），也不改保底步长 —— 那会破坏
//          本体跨房间的累积曲线，且无法复位。用「二次掷骰」最干净：
//          原版成功概率 P，我方再乘 0.6 ⇒ 实际 0.6P，且不消耗额外随机流之外的副作用。
//          赛尔号写的是「降至 60%」，这里对齐。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(PotionRewardOdds), nameof(PotionRewardOdds.Roll))]
internal static class GuAscA12PotionPatch
{
    /// <summary>掉落率保留比例（赛尔号 A12：降至 60%）。</summary>
    private const double KeepRatio = 0.6;

    private static void Postfix(Player player, RoomType roomType, ref bool __result)
    {
        try
        {
            if (!__result) return;                                   // 本来就没掉，不用管
            if (!GuDifficulty.Has(GuDifficulty.LvPotionScarce)) return;
            var rng = player?.PlayerRng?.Rewards;
            if (rng == null) return;
            if (rng.NextFloat() >= KeepRatio) __result = false;      // 驳回 40%
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A12 药水掉落补丁异常: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A15 宿敌狂暴 —— 前三幕的原生怪强化
//  赛尔号：SeerA15VanillaMonsterBuffPatch 挂 Hook.BeforeCombatStart
//  数值（逐字照搬赛尔号字面量）：
//      第1幕：伤害 +40%、受伤 -20%
//      第2幕：伤害 +60%、受伤 -30%
//      第3幕：伤害 +100%、受伤 -50%
//      第4幕起与副本：不生效（赛尔号同样只做前三幕）
//  做法：开战给场上每只**本体原生怪**挂两个常驻 Power：
//        · 增伤：Strength（力量）——直接用本体 buff，不新建类
//        · 减伤：Plating（护甲/格挡）不合适，改用本模组的减伤通道
//   ⚠ 我方已有 GuDefensePower 语义（正层=减伤），但那是给玩家的。
//     这里改用最稳的「给怪物加 Strength + 加 Plating」组合：
//        Strength 提伤害、Plating 每回合回格挡等效减伤。
//     赛尔号的「受伤 -20%」是倍率减伤，本体无通用减伤 buff ⇒ 用 Plating 近似，
//     并在注释里标明这是**近似实现**，不是精确复刻。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuAscA15NemesisPatch
{
    /// <summary>(伤害加成, 近似减伤格挡)。下标 = 幕序号（0 起）。</summary>
    private static readonly (int Str, int Plating)[] ByAct =
    {
        (4, 2),    // 第 1 幕：+40% 伤害 → 力量 4；减伤 20% → 格挡 2
        (6, 3),    // 第 2 幕：+60% → 力量 6；30% → 格挡 3
        (10, 5),   // 第 3 幕：+100% → 力量 10；50% → 格挡 5
    };

    private static void Postfix(IRunState runState)
    {
        try
        {
            if (!GuDifficulty.Has(runState, GuDifficulty.LvNemesisRage)) return;
            int act = runState?.CurrentActIndex ?? -1;
            if (act < 0 || act >= ByAct.Length) return;               // 第 4 幕起不生效
            var (str, plating) = ByAct[act];

            var combat = CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;

            foreach (var c in combat.Enemies.ToList())
            {
                if (!GuDifficulty.IsVanillaMonster(c)) continue;      // 只作用于本体原生怪
                GuAscA15NemesisPatch.Apply(c, str, plating);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A15 宿敌狂暴补丁异常: " + ex.Message, 2);
        }
    }

    private static void Apply(Creature c, int str, int plateAmount)
    {
        // 通过 PowerCmd 施加本体自带的 Strength / Plating，避免自建类。
        // ⚠ 签名逐字核实：ModelDb.DebugPower 收 Type（不是 string）；
        //   PowerCmd.Apply(ctx, power, target, amount, applier, cardSource, silent) 七参、ctx 在第一。
        //   ctx 用 ThrowingPlayerChoiceContext（本工程既有写法，GuMonsterAbilityPatch 同款）。
        var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext();
        try
        {
            var strengthType = AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.Powers.StrengthPower");
            var strength = strengthType != null ? ModelDb.DebugPower(strengthType) : null;
            if (strength != null)
                PowerCmd.Apply(ctx, strength.ToMutable(0), c, (decimal)str, null, null, true);
        }
        catch (Exception ex) { Log.Warn("[蛊界难度] A15 加力量失败: " + ex.Message, 2); }
        try
        {
            var platingType = AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.Powers.PlatingPower");
            var plate = platingType != null ? ModelDb.DebugPower(platingType) : null;
            if (plate != null)
                PowerCmd.Apply(ctx, plate.ToMutable(0), c, (decimal)plateAmount, null, null, true);
        }
        catch (Exception ex) { Log.Warn("[蛊界难度] A15 加护甲失败: " + ex.Message, 2); }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A16 劣质赏赐 —— 卡牌奖励稀有度贬抑
//  赛尔号：SeerA16CardRarityPatch 挂 CardRarityOdds.RollWithoutChangingFutureOdds
//  数值：罕见权重→40%、稀有→50%，余归普通（赛尔号同样"不影响商店"）
//  本体：RollWithoutChangingFutureOdds(CardRarityOddsType, float offset, Rng?) :110
//  做法：Postfix 按概率把「抽到的稀有」降一级。
//        不改任何 static 字段 ⇒ 无需复位，也不会跨局污染（这一点比改 static 安全得多）。
//        ⚠ 只对普通战斗奖励生效（Regular），商店/精英/BOSS 不动，与赛尔号一致。
// ═══════════════════════════════════════════════════════════════════════════
//  ⚠ 本体有**两个同名重载**（:96 两参 / :110 三参），只连方法名会 Ambiguous match
//    （18:52 日志实证：补丁类失败已跳过）。必须显式连参数类型：取 :110 三参那版。
[HarmonyPatch(typeof(CardRarityOdds), nameof(CardRarityOdds.RollWithoutChangingFutureOdds),
    new[] { typeof(CardRarityOddsType), typeof(float), typeof(Rng) })]
internal static class GuAscA16RarityPatch
{
    /// <summary>稀有降级概率（赛尔号：稀有保留 50%）。</summary>
    private const double RareDowngrade = 0.5;
    /// <summary>罕见降级概率（赛尔号：罕见保留 40%）。</summary>
    private const double UncommonDowngrade = 0.6;

    private static void Postfix(CardRarityOddsType type, ref CardRarity __result)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvPoorRewards)) return;
            if (type != CardRarityOddsType.RegularEncounter) return;    // 只贬抑普通战斗奖励
            var rng = RunManager.Instance?.DebugOnlyGetState()?.Rng?.Shuffle;
            if (rng == null) return;

            switch (__result)
            {
                case CardRarity.Rare:
                    if (rng.NextFloat() < RareDowngrade) __result = CardRarity.Uncommon;
                    break;
                case CardRarity.Uncommon:
                    if (rng.NextFloat() < UncommonDowngrade) __result = CardRarity.Common;
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A16 稀有度补丁异常: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A17 空匮宝箱 —— 精英 30% 不掉遗物 + 宝箱 30% 为空
//  赛尔号：SeerA17EliteRelicPatch 挂 RewardsSet.GenerateRewardsFor（private）
//          SeerA17EmptyChestPatch 挂 Hook.ShouldGenerateTreasure
//  本体：GenerateRewardsFor(Player, AbstractRoom) :207 private
//        Hook.ShouldGenerateTreasure(IRunState, Player) :2421
//  做法：① 精英奖励生成后，按「楼层+房间」确定性哈希 30% 概率移除 RelicReward
//        ② 宝箱判定 Postfix 改 false（同样 30%）
//   ★ 用确定性哈希而非随机数：多人对局里各端掷骰顺序可能不同，会掉出不同结果。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(RewardsSet), "GenerateRewardsFor")]
internal static class GuAscA17EliteRelicPatch
{
    private const int EliteNoRelicPercent = 30;

    private static void Postfix(Player player, AbstractRoom room, List<Reward> __result)
    {
        try
        {
            if (__result == null) return;
            if (room?.RoomType != RoomType.Elite) return;
            if (!GuDifficulty.Has(GuDifficulty.LvEmptyChest)) return;
            var rs = player?.RunState;
            if (!GuDifficulty.DeterministicChance(rs, 1701, EliteNoRelicPercent)) return;
            int removed = __result.RemoveAll(r => r is RelicReward);
            if (removed > 0)
                Log.Info("[蛊界难度] A17 精英不掉遗物（本层已移除 " + removed + " 个）", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A17 精英遗物补丁异常: " + ex.Message, 2);
        }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldGenerateTreasure))]
internal static class GuAscA17EmptyChestPatch
{
    private const int EmptyChestPercent = 30;

    private static void Postfix(IRunState runState, ref bool __result)
    {
        try
        {
            if (!__result) return;
            if (!GuDifficulty.Has(runState, GuDifficulty.LvEmptyChest)) return;
            if (!GuDifficulty.DeterministicChance(runState, 1702, EmptyChestPercent)) return;
            __result = false;
            Log.Info("[蛊界难度] A17 本层宝箱为空", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A17 空宝箱补丁异常: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A18 未琢璞玉 —— 战斗卡奖励的升级率强制 0
//  赛尔号：SeerA18NoUpgradedCardsPatch 挂 Hook.ModifyCardRewardUpgradeOdds
//  本体：Hook.ModifyCardRewardUpgradeOdds(IRunState, Player, CardModel, decimal) :1524
//  做法：Postfix 直接置 0（赛尔号写 -999999m，语义相同；负数不干净，这里用 0）。
//        ⚠ 蛋类遗物「必升」走别的通道，不受影响（与赛尔号同样是这个行为）。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardRewardUpgradeOdds))]
internal static class GuAscA18NoUpgradePatch
{
    private static void Postfix(IRunState runState, ref decimal __result)
    {
        try
        {
            if (!GuDifficulty.Has(runState, GuDifficulty.LvNoUpgrade)) return;
            if (__result <= 0m) return;                                // 本来是 0 或负数，不动
            __result = 0m;
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A18 升级率补丁异常: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A22 珍宝贬抑 —— 遗物稀有度重排
//  赛尔号：SeerA22RelicRarityPatch 挂 RelicFactory.RollRarity(Rng)
//  数值：Rare 17%→8.5%、Uncommon 33%→24.75%、Common 66.75%
//  本体：RelicFactory.RollRarity(Rng) :81  `<0.5f Common / <0.83f Uncommon / else Rare`
//  做法：Postfix 把 Rare 有一半概率降为 Uncommon、Uncommon 有 1/4 概率降为 Common。
//        这样得到的实际分布 ≈ Rare 8.5% / Uncommon 24.75% / Common 66.75%，与赛尔号对齐。
//        ⚠ 只贬抑**本体原生遗物**：我方蛊界遗物不走这条（它们是自有池），
//          且 Rarity 是遗物自身属性，RollRarity 只决定"抽哪个稀有度"，无法按归属过滤
//          ⇒ 这里不按归属过滤，只做稀有度重排（更贴近赛尔号原行为）。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(RelicFactory), nameof(RelicFactory.RollRarity))]
internal static class GuAscA22RelicRarityPatch
{
    private const double RareToUncommon = 0.5;      // 17% × 0.5 ⇒ 8.5% 留在 Rare
    private const double UncommonToCommon = 0.25;   // 33% × 0.25 ⇒ 24.75% 留在 Uncommon

    private static void Postfix(Rng rng, ref RelicRarity __result)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvRelicDebase)) return;
            if (rng == null) return;
            switch (__result)
            {
                case RelicRarity.Rare:
                    if (rng.NextFloat() < RareToUncommon) __result = RelicRarity.Uncommon;
                    break;
                case RelicRarity.Uncommon:
                    if (rng.NextFloat() < UncommonToCommon) __result = RelicRarity.Common;
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A22 遗物稀有度补丁异常: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A22 珍宝贬抑（我方第 19 阶 LvRelicDebase）—— 第二入口：调用方**自带稀有度**的抽取
//  为什么还需要这条：上面那条挂 RelicFactory.RollRarity，只影响"由本体掷稀有度"的来源。
//    实测 RelicFactory 四个重载（_rev_vanilla_r172 RelicFactory.cs:19/31/39/53）里，
//    PullNextRelicFromFront(player,rng) 与 PullNextRelicForRewardFromFront(player)
//    都会转调 RollRarity ⇒ 已被覆盖；**只有调用方自己传 rarity 的路径不走 RollRarity**：
//      · WelcomeToWongos.cs:90 / :147（商店招牌货，直接指定 Rare / Common）
//      · RelicReward.cs:97（_rarity 被外部指定的奖励）
//  ★ 为什么不用"换 filter 只允许原生遗物"（方案原骨架）—— 实测有缺陷：
//    RelicGrabBag.GetAvailableDeque（RelicGrabBag.cs:218-243）在 filter 一条都不命中时
//    会把稀有度**逐级升档借用**（Shop⇒Common⇒Uncommon⇒Rare⇒None），四级全空再回退
//    _mpFallbackDequeue，最后仍是 null ⇒ PullNextRelicFromFront 的 `?? FallbackRelic`
//    生效，而 FallbackRelic = ModelDb.Relic<Circlet>()（RelicFactory.cs:13）。
//    ⇒ 我方原生遗物一旦抽干，限定"只要原生"就会直接发一张头冠废遗物。
//  ★ 所以这里改成与上面同构的**稀有度降档**：只把要抽的稀有度下调一档，候选池只会
//    变宽不会变空，不可能触发上面的回退链。降档比例沿用 0.5 / 0.25 保持口径一致。
//  掷骰用 GuDifficulty.DeterministicChance（不消耗局内随机流，多人一致）。
//  ⚠ 三参重载是**四参 PullNextRelicFromBack 的兄弟**，故显式写死方法名＋参数类型数组。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(RelicFactory), nameof(RelicFactory.PullNextRelicFromFront),
    new[] { typeof(Player), typeof(RelicRarity), typeof(Func<RelicModel, bool>) })]
internal static class GuAscA22RelicRaritySecondEntryPatch
{
    private const int RareToUncommonPercent = 50;     // 与 A22 同口径：一半降一档
    private const int UncommonToCommonPercent = 25;   // 与 A22 同口径：四分之一降一档

    private static void Prefix(
        Player player,
        object[]? __args,
        out string? __state)
    {
        __state = null;
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvRelicDebase)) return;
            if (player == null || __args == null || __args.Length < 2) return;
            if (__args[1] is not RelicRarity rarity) return;   // 位置 1 是 rarity（值类型装箱）

            RelicRarity? downgraded = null;
            int percent = rarity switch
            {
                RelicRarity.Rare => RareToUncommonPercent,
                RelicRarity.Uncommon => UncommonToCommonPercent,
                _ => 0,   // Common / Shop / None 不再降
            };
            if (percent > 0 && GuDifficulty.DeterministicChance(player.RunState, 909117, percent))
            {
                downgraded = rarity switch
                {
                    RelicRarity.Rare => RelicRarity.Uncommon,
                    RelicRarity.Uncommon => RelicRarity.Common,
                    _ => (RelicRarity?)null,
                };
            }
            if (downgraded == null) return;

            __args[1] = downgraded.Value;   // Harmony 以 __args 作为实参来源，写回即生效
            __state = $"{rarity}⇒{downgraded}";
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A22 遗物贬抑第二入口异常（放行原稀有度）: " + ex.Message, 2);
        }
    }

    private static void Postfix(Player player, string? __state)
    {
        if (__state == null) return;
        try { Log.Info($"[蛊界难度] A22 遗物贬抑第二入口命中: {__state}（楼层 {player?.RunState?.TotalFloor ?? 0}）"); }
        catch { /* 日志失败不影响奖励 */ }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A24 残息难继 —— 先古只回复已损生命的一半
//  赛尔号：SeerA24AncientHealPatch 挂 AncientEventModel.BeforeEventStarted
//          （整体接管 async 方法，反射写 HealedAmount）
//  本体：AncientEventModel.BeforeEventStarted(bool) :167
//          amount = MaxHp - CurrentHp；WearyTraveler 时 ×0.8；再 Heal；最后记 HealedAmount
//  做法：不整体接管 async（易出错），改用 Postfix 二次修正：
//        原方法已经把血补满了，Postfix 把「多补的那一半」扣回去。
//        净效果 = 只回复已损的 50%，与赛尔号一致。
//        ⚠ 必须在 Postfix 里读 HealedAmount 判断原方法是否真的执行过（isPreFinished=false）。
// ═══════════════════════════════════════════════════════════════════════════
//  ⚠ 时序（R172 反编译核定）：本体 BeforeEventStarted 是 `async Task`，179 行
//    `await CreatureCmd.Heal(...)`，184 行才写 `HealedAmount = CurrentHp - oldHp`。
//    同步 Postfix 跑在方法返回 Task 的同步段、await 完成之前，此刻 HealedAmount 还是
//    默认 0 或上一次残留，会漏扣或误扣。
//    ⚠ Harmony 2.4.2 不接受返回 Task 的 Postfix（Patching exception，实测旧版一直
//      失败 1）。工程内已验证可行的写法（GuMonsterAbilityPatch）：Postfix 返回 void，
//      用 `ref Task __result` 把本体 Task 串接到独立 async 方法，在该方法里先 await
//      本体 Task 结算完，再读真实 HealedAmount 扣回一半。
[HarmonyPatch(typeof(AncientEventModel), "BeforeEventStarted")]
internal static class GuAscA24AncientHalfPatch
{
    private static void Postfix(AncientEventModel __instance, bool isPreFinished, ref Task __result)
    {
        try
        {
            if (isPreFinished) return;
            if (!GuDifficulty.Has(GuDifficulty.LvAncientHalf)) return;
            if (__instance == null) return;
            __result = ApplyAfterAsync(__instance, __result);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A24 先古回血补丁异常: " + ex.Message, 2);
        }
    }

    private static async Task ApplyAfterAsync(AncientEventModel inst, Task previous)
    {
        try
        {
            if (previous != null) await previous;
            var c = inst?.Owner?.Creature;
            if (c == null) return;
            decimal healed = inst.HealedAmount;
            if (healed <= 0m) return;
            decimal refund = healed * 0.5m;
            c.SetCurrentHpInternal(c.CurrentHp - refund);
            Log.Info("[蛊界难度] A24 先古回血减半：退回 " + refund + " 点", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A24 先古回血异步异常: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A25 厄运缠身 —— 开局塞一张随机诅咒
//  赛尔号：SeerA25StartingCursePatch 挂 AscensionManager.ApplyEffectsTo（Postfix）
//          从自建 SeerCurseCardPool 里随机抽一张
//  本体：AscensionManager.ApplyEffectsTo(Player) :80
//  做法：Postfix 追加一张。**牌源**：本体自带的诅咒卡池（Curse 关键词）。
//        ⚠ 本模组自建诅咒牌分散在多处（GuSeerPowers / GuZunzheMonsters 等），
//          没有统一池子 ⇒ 这里优先用本体原生诅咒（AscendersBane 等），
//          保证一定有牌可塞，绝不会"说要加但没有牌"。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(AscensionManager), nameof(AscensionManager.ApplyEffectsTo))]
internal static class GuAscA25StartingCursePatch
{
    private static void Postfix(Player player)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvStartingCurse)) return;
            if (player == null) return;

            // 本体原生诅咒牌池（关键词 Curse）。若池为空则退回 AscendersBane。
            var pool = ModelDb.CardPool<CurseCardPool>();
            var candidates = pool?.AllCards?.ToList();
            CardModel? pick = null;
            if (candidates != null && candidates.Count > 0)
            {
                var rng = player.PlayerRng?.Rewards;
                int idx = rng != null ? rng.NextInt(0, candidates.Count) : 0;
                pick = candidates[idx];
            }
            pick ??= ModelDb.Card<AscendersBane>();
            if (pick == null) return;

            var card = player.RunState.CreateCard(pick, player);
            if (card == null) return;
            card.FloorAddedToDeck = 1;
            player.Deck.AddInternal(card, -1, silent: true);
            Log.Info("[蛊界难度] A25 开局诅咒已加入: " + card.Id, 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A25 初始诅咒补丁异常: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A27 技艺退化 —— 跨幕降级已升级的卡牌
//  赛尔号：SeerA27DowngradeCardsPatch 挂 Hook.AfterActEntered
//  数值：第2幕降 2 张、第3幕 3 张、第4幕 4 张、第5幕 5 张；第1幕不触发
//        （本体只有 4 幕 ⇒ 我方用到第4幕的 4 张）
//  本体：Hook.AfterActEntered(IRunState) :71 → Task
//        CardModel.DowngradeInternal() :2336
//  做法：async Postfix 串在原 Task 之后，从玩家的**全部牌**里挑已升级的，降级 N 张。
//        只降牌组里的（战斗中的临时牌不动），且不碰诅咒/状态牌。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterActEntered))]
internal static class GuAscA27SkillDecayPatch
{
    private static void Postfix(IRunState runState, ref Task __result)
    {
        try
        {
            if (!GuDifficulty.Has(runState, GuDifficulty.LvSkillDecay)) return;
            __result = ApplyAfterAsync(__result, runState);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A27 卡牌降级补丁异常: " + ex.Message, 2);
        }
    }

    private static async Task ApplyAfterAsync(Task previous, IRunState runState)
    {
        if (previous != null) await previous;
        try
        {
            int act = runState?.CurrentActIndex ?? 0;      // 已切到新幕，0 起
            // 第1幕(index 0)不触发；index 1→2张、2→3张、3→4张（第5档用不到：本体只有 4 幕）
            int count = act switch { 1 => 2, 2 => 3, 3 => 4, _ => 0 };
            if (count <= 0) return;

            foreach (var p in runState.Players.ToList())
            {
                if (p?.Deck == null) continue;

                // ── 候选池：只取**牌组里**已升级的可玩卡 ──
                // 排除 Status/Curse：这两类是惩罚卡，本来就没有升级价值，也不该被"退化"再扣一层惩罚。
                // 排除 Quest：任务卡通常一次性、升级与否由事件逻辑决定，退化它会破坏事件结算。
                var pool = p.Deck.Cards
                             .Where(c => c != null && c.IsUpgraded)
                             .Where(c => c.Type is not (CardType.Status or CardType.Curse or CardType.Quest))
                             .ToList();
                if (pool.Count == 0) continue;

                // ── 确定性定序：卡ID(序号优先) → 入组层数 → NetId ──
                //   ★FloorAddedToDeck 是 **int?**（CardModel.cs:992）⇒ null 必须显式给哨兵值，
                //     否则 null 参与比较会抛，整个补丁被外层 catch 吞掉＝静默失效。
                //   NetId 是 **ulong**（Player.cs:49），且 CardModel 上**没有** NetId
                //     （AbstractModel 只有 ModelId Id，`AbstractModel.cs:33`）⇒ 末位用 Id.Entry 兜平局。
                pool.Sort((a, b) =>
                {
                    int c1 = string.CompareOrdinal(a.Id.Entry, b.Id.Entry);
                    if (c1 != 0) return c1;
                    int c2 = (a.FloorAddedToDeck ?? -1).CompareTo(b.FloorAddedToDeck ?? -1);
                    if (c2 != 0) return c2;
                    return 0;
                });

                // ── 独立随机源：新建 Rng，**不消耗局内随机流**（方案 §六 对 A27 的唯一硬要求）──
                //   种子 = 局种子 + 幕号×31337 + 玩家 NetId ⇒ 同局同幕同玩家必得同一结果，
                //   因此不依赖调用时机、也不会把后续抽卡/商店的随机数整体推偏（多人一致）。
                //   ★本体 Rng 构造是 `Rng(ulong seed = 0)`（Rng.cs:38）⇒ 全程用 ulong，不写 (uint) 截断。
                ulong seed = runState.Rng.Seed                       // RunRngSet.Seed（RunRngSet.cs:26）
                             + (ulong)act * 31337UL
                             + p.NetId;
                var rng = new Rng(seed);

                // ── 手写 Fisher–Yates（本体 Rng 没有 Shuffle 方法，实测只有 NextInt/NextBool/NextItem/WeightedNextItem）──
                int take = Math.Min(count, pool.Count);
                for (int i = pool.Count - 1; i > 0; i--)
                {
                    int j = rng.NextInt(i + 1);
                    (pool[i], pool[j]) = (pool[j], pool[i]);
                }
                var picked = pool.GetRange(0, take);

                // ── 走本体命令流降级，不直接调 DowngradeInternal ──
                //   CardCmd.Downgrade（CardCmd.cs:231）除降级外还会把这张卡记进
                //   CurrentMapPointHistoryEntry.DowngradedCards 台账 ⇒ 与本体其它降级行为一致；
                //   内部解引用 CombatManager.Instance，而它是 `public static CombatManager Instance { get; } = new()`
                //   （CombatManager.cs:91）⇒ 静态只读且永不为空，跨幕（战斗外）调用不会抛。
                foreach (var c in picked) CardCmd.Downgrade(c);

                Log.Info("[蛊界难度] A27 技艺退化命中: 第 " + (act + 1) + " 幕降级 " + picked.Count
                         + "/" + pool.Count + " 张 → "
                         + string.Join(",", picked.Select(c => c.Id.Entry))
                         + "（种子 " + seed + "，等级 " + GuDifficulty.Current() + "）", 2);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A27 降级执行异常: " + ex.Message, 2);
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
//  A19 双影双生 —— 每一幕两名首领
//  赛尔号：SeerAscensionManager.HasSecondBoss(act) ⇒ GetTargetBossCount
//  本体：原生只给**最后一幕**放第二首领（RunManager.GenerateRooms :826）
//  做法：Postfix RunManager.GenerateRooms，给每一幕补第二首领。
//        ★ 必须与 GuForkPatches.cs:139 那段共存：
//          那段是「换成蛊界幕时」在最后一幕补，本补丁是「开场生成时」给所有幕补，
//          两者用同样的 SetSecondBossEncounter，重复设置同一幕是幂等的（覆盖同一值），
//          且本补丁先判 SecondBossEncounter 是否已有值 ⇒ 不覆盖既有结果。
//        ⚠ 池子为空时跳过（AllBossEncounters 只有 1 个时无可选）。
// ═══════════════════════════════════════════════════════════════════════════
[HarmonyPatch(typeof(RunManager), "GenerateRooms")]
internal static class GuAscA19TwinBossPatch
{
    private static void Postfix(RunManager __instance)
    {
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvTwinBoss)) return;
            var state = __instance?.DebugOnlyGetState();
            if (state == null) return;
            foreach (var act in state.Acts.ToList())
            {
                if (act == null) continue;
                if (act.SecondBossEncounter != null) continue;          // 已有（本体最后一幕逻辑已放）
                if (act.BossEncounter == null) continue;
                var pool = act.AllBossEncounters
                              .Where(e => e != null && e.Id != act.BossEncounter.Id)
                              .ToList();
                if (pool.Count == 0) continue;
                var second = state.Rng.UpFront.NextItem(pool);
                if (second != null) act.SetSecondBossEncounter(second);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] A19 双首领补丁异常: " + ex.Message, 2);
        }
    }
}