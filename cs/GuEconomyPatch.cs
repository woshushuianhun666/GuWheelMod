// 蛊界经济·规则层：把真元/元石规则挂进本体流程（全部 Harmony Postfix，自兜异常）。
// 落点（反射+反编译源码双重验证，2026-11-25）：
//   Hook.AfterPlayerTurnStart  每回合开始 +1 真元
//   Hook.AfterCardPlayed     每打出 6 张牌 +1 元石
//   PlayerCmd.GainStars      真元增加时按 3:1 自动转能量（Postfix 读增量，避免递归）
//   PlayerCmd.GainGold       获得多少金币 → 额外多少元石（只算战斗内，商店花钱不触发）
//   Hook.AfterCombatEnd      战斗结束剩余真元 10:1 折元石
//   Hook.ModifyDamage        仅保留「高转怪物对低转玩家伤害 ×（转数差）」（Postfix ref __result）
//                            玩家侧低转卡牌增伤已迁出 → 见 GuShijueDamageScale.cs（需持有十绝体）
//   NGame.StartNewSingleplayerRun  新局清账 + 记种子
#nullable enable
using System;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuEconomyRules
{
    /// <summary>真元增加入口：先加 Stars，再按 3:1 自动转能量。</summary>
    internal static void GainZhenYuan(Player p, decimal amount)
    {
        if (amount <= 0m || p?.PlayerCombatState is null) return;
        try { _ = PlayerCmd.GainStars(amount, p); }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 真元增加失败: " + e.Message); }
    }

    /// <summary>
    /// 剩余能量结转来的真元额度：这部分**豁免**「满3自动转能量」，
    /// 否则 1能量→3真元→立刻转回1能量，结转等于没发生。
    /// 用额度而非布尔开关：GainStars 是异步的，Postfix 到达时机不定，按额度扣减最稳。
    /// </summary>
    internal static decimal CarryPending;

    private static bool InCombat(Player? p) => p?.Creature?.CombatState is not null;
}

[HarmonyPatch(typeof(NGame), nameof(NGame.StartNewSingleplayerRun))]
public static class GuEcoNewRunPatch
{
    [HarmonyPostfix]
    private static void AfterNewRun(NGame __instance, Player player, string seed)
    {
        try
        {
            if (!GuWheelChars.IsWuji(player)) return;
            GuEconomyRules.CarryPending = 0m;
            GuEcoTurnStartPatch._bodyStartedThisCombat = false;
            GuAscension.ForceDeath = false;
            GuAscension.Ascended = false;
            GuXianYuan.Reset();
            GuTribulation.ResetAll();
            GuShouYuanDeath.Reset();
            GuEconomy.ResetForNewRun(seed ?? "");
            // 路线 B #174 建档桥：新局按本局 seed 建档（快照还原/确定性生成/持久化）。
            // 骨架阶段：目录待标定占位原子不进生成池，仅落绑定骨架，不产出组合；不影响本体叠加链。
            GuAtomGenerator.EnsureRun(seed ?? "", GuRelicOverlay.OwnRelicTypeNames());
            // R704 扩域：卡牌域 / Power·Buff 域清单建档（分开关默认关；排除边界见 GuAtomOwnerTypes）。
            GuAtomGenerator.EnsureDomainBindings(seed ?? "", AtomOwnerKind.Card, GuAtomOwnerTypes.OwnCardTypeNames());
            GuAtomGenerator.EnsureDomainBindings(seed ?? "", AtomOwnerKind.Power, GuAtomOwnerTypes.OwnPowerTypeNames());
            GuEndless.ResetForNewRun();          // 第 59 轮：清零轮回计数与去重标记
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 新局清账失败: " + e.Message); }
    }
}

/// <summary>
/// 路线 B #174 读档通路：存档载入完成后补一次建档桥。
/// 读档不经 NGame.StartNewSingleplayerRun，故在 RunManager.SetUpSavedSingleplayer
/// （落点取证自 sts2.dll：SetUpSavedSingleplayer(RunState, SerializableRun)）补 EnsureRun：
/// 命中快照还原同一套，未命中按本局 seed 确定性重放；骨架阶段占位原子不进生成池，不产出组合。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Runs.RunManager), nameof(MegaCrit.Sts2.Core.Runs.RunManager.SetUpSavedSingleplayer))]
public static class GuAtomLoadRunPatch
{
    [HarmonyPostfix]
    private static void AfterLoadRun(MegaCrit.Sts2.Core.Runs.RunManager __instance)
    {
        try
        {
            if (__instance is null || !__instance.IsInProgress) return;
            var state = __instance.DebugOnlyGetState();
            Player? me = LocalContext.GetMe(state);
            if (!GuWheelChars.IsWuji(me)) return;
            string seed = state?.Rng?.StringSeed ?? "";
            GuAtomGenerator.EnsureRun(seed, GuRelicOverlay.OwnRelicTypeNames());
            GuAtomGenerator.EnsureDomainBindings(seed, AtomOwnerKind.Card, GuAtomOwnerTypes.OwnCardTypeNames());
            GuAtomGenerator.EnsureDomainBindings(seed, AtomOwnerKind.Power, GuAtomOwnerTypes.OwnPowerTypeNames());
        }
        catch (Exception e) { GD.PrintErr("[原子生成] 读档建档桥失败: " + e.Message); }
    }
}

/// <summary>
/// 路线 B #174 联机随从通路：联机读档（RunManager.SetUpSavedMultiplayer）后补建档桥。
/// 落点取证自 sts2.dll：SetUpSavedMultiplayer(RunState, LoadRunLobby)。
/// 随从端无本地快照时按主机 seed 确定性重放，目录版本一致即与主机同一套；骨架阶段不产出组合。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Runs.RunManager), nameof(MegaCrit.Sts2.Core.Runs.RunManager.SetUpSavedMultiplayer))]
public static class GuAtomLoadMultiplayerPatch
{
    [HarmonyPostfix]
    private static void AfterLoadMultiplayer(MegaCrit.Sts2.Core.Runs.RunManager __instance)
    {
        try
        {
            if (__instance is null || !__instance.IsInProgress) return;
            var state = __instance.DebugOnlyGetState();
            string seed = state?.Rng?.StringSeed ?? "";
            // #195 随从口径：不读、也不写本机快照，按主机 seed 确定性重放（主机权威）。
            GuAtomGenerator.EnsureFollowerRun(seed, GuRelicOverlay.OwnRelicTypeNames());
            // R704 扩域：随从按主机 seed 重放卡牌/Power 绑定，同样不落本机快照。
            foreach (var n in GuAtomOwnerTypes.OwnCardTypeNames()) GuAtomGenerator.EnsureBinding(seed, AtomOwnerKind.Card, n);
            foreach (var n in GuAtomOwnerTypes.OwnPowerTypeNames()) GuAtomGenerator.EnsureBinding(seed, AtomOwnerKind.Power, n);
        }
        catch (Exception e) { GD.PrintErr("[原子同步] 联机读档建档桥失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
public static class GuEcoTurnStartPatch
{
    /// <summary>本场战斗是否已跑过「开战」类效果（战斗结束时复位）。</summary>
    internal static bool _bodyStartedThisCombat;
    [HarmonyPostfix]
    private static void AfterTurnStart(Player player)
    {
        try
        {
            if (!LocalContext.IsMe(player) || !GuWheelChars.IsWuji(player)) return;
            // 用户 2026-11-27：寿元归零 = 游戏失败，优先级最高。回合开始是安全时机，
            // 既补执行上次记下的待判死，也兜住读档时存档里寿元已经是 0 的情况。
            if (GuShouYuanDeath.Pending) GuShouYuanDeath.RunPending();
            else if (GuEconomy.ShouYuan <= 0) GuShouYuanDeath.Check("回合开始检查", safeNow: true);
            bool firstTurn = !_bodyStartedThisCombat;
            _bodyStartedThisCombat = true;
            // 首回合引动灾劫（只一次；Current 非空说明本场已施加）
            bool armedNow = false;
            if (GuTribulation.Pending && GuTribulation.Current is null && firstTurn)
            {
                _ = GuTribulation.OnCombatStart(player);
                armedNow = GuTribulation.Current is not null;   // async 首个 await 前同步赋值
            }
            // 十绝体开战 BUFF：每场战斗首回合必触发（2026-11-27 修：此前误挂在灾劫分支内，
            // 没有灾劫的普通战斗根本不施加 → 用户反馈「没有一个实际生效」）。
            if (firstTurn)
            {
                _ = GuBody.OnCombatStart(player);
                GuXianLottery.ApplyAtCombatStart(player);   // 仙元抽奖永久属性：每场战斗开始发放（用户 2026-11-27）
                GuQiMenRules.OnCombatStart(player);         // 奇门盘：每场战斗清零重起（2026-11-28）
            }
            if (!armedNow)
                _ = GuTribulation.OnTurnStart(player);   // 本场劫难的「每回合开始」效果
            _ = GuBody.OnTurnStart(player);              // 太日阳莽体缓冲 / 万金妙华体急迫
            // ★第193轮：真元占用本体「星辉」资源，必须只发给真有真元条的角色，
            // 否则别的角色每回合被我方白送 1 星辉（并受上限钳制影响）。
            if (GuWheelChars.UsesGuEconomy(player))
                GuEconomyRules.GainZhenYuan(player, 1m);   // 每回合开始获得一真元
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 回合开始钩子失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
public static class GuEcoCardPlayedPatch
{
    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try
        {
            Player? p = cardPlay?.Player;
            if (p is null || !LocalContext.IsMe(p) || !GuWheelChars.IsWuji(p)) return;
            GuEconomy.PlayCounter++;
            if (GuEconomy.PlayCounter >= 6)
            {
                GuEconomy.PlayCounter = 0;
                GuEconomy.AddYuanShi(1);   // 每打出 6 张牌获得一元石
            }
            // 奇门九宫落子（2026-11-28）：只在持有奇门遗物时生效，内部自行判定道属
            if (GuQiMenRules.FindRelic(p) is not null && cardPlay is not null)
                GuQiMenRules.OnCardPlayed(p, cardPlay);
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 出牌钩子失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(PlayerCmd), nameof(PlayerCmd.GainStars))]
public static class GuEcoStarEnergyPatch
{
    [HarmonyPostfix]
    private static void AfterGainStars(Player player, decimal amount)
    {
        try
        {
            if (amount <= 0m || player?.PlayerCombatState is null) return;
            // ★第193轮：本 Postfix 挂在**本体** GainStars 上，任何角色涨星辉都会进来。
            // 原用 IsWuji（空名单＝全员）⇒ 别的角色每攒 3 星辉被我方白送 1 能量。
            // 换成 UsesGuEconomy：只有带真元条的角色才走「满 3 真元自动转 1 能量」。
            if (!GuWheelChars.UsesGuEconomy(player)) return;
            // 剩余能量结转来的真元豁免自动转化（否则 1能量→3真元→1能量，结转无效）
            decimal effective = amount;
            if (GuEconomyRules.CarryPending > 0m)
            {
                decimal exempt = Math.Min(GuEconomyRules.CarryPending, effective);
                GuEconomyRules.CarryPending -= exempt;
                effective -= exempt;
            }
            // 每当获得三真元自动转化一能量：按可转化增量整除 3
            int energy = (int)(effective / 3m);
            if (energy > 0) _ = PlayerCmd.GainEnergy(energy, player);
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 真元转能量失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(PlayerCmd), nameof(PlayerCmd.GainGold))]
public static class GuEcoGoldPatch
{
    [HarmonyPostfix]
    private static void AfterGainGold(decimal amount, Player player)
    {
        try
        {
            if (amount <= 0m || !GuWheelChars.IsWuji(player)) return;
            if (player?.Creature?.CombatState is null) return;   // 只算战斗内获得的金币
            GuEconomy.AddYuanShi((int)amount);                  // 获得多少金币额外多少元石
            // 用户 2026-11-29 修正：仙元石是「仙窍福地」的产物，**必须升仙六转后才有**。
            // 原实现无条件折算，导致一转就掉仙元石（用户反馈）。
            // ⚠ 判据只取转数，不用 GuAscension.Ascended：那是内存标记，读档后为 false，
            //   会让已经六转的存档反而拿不到产出。6 转必然经过升仙（空窍 1→5 引动小游戏，
            //   成功才换成仙窍 6 转），故 Rank>=6 与「升仙六转」等价。
            if (GuEconomy.Rank >= 6)
                GuEconomy.AddXianYuanShi((long)Math.Floor(amount), "战斗金币");
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 金币钩子失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
public static class GuEcoCombatEndPatch
{
    [HarmonyPostfix]
    private static void AfterCombatEnd(MegaCrit.Sts2.Core.Combat.ICombatState? combatState)
    {
        try
        {
            Player? me = LocalContext.GetMe(combatState);
            if (me is null || !GuWheelChars.IsWuji(me)) return;
            GuEcoTurnStartPatch._bodyStartedThisCombat = false;   // 下一场战斗重新算首回合
            GuQiMenRules.OnCombatEnd();                           // 奇门盘：下一场重新起盘（2026-11-28）

            // 十绝体·通用负面（用户设定：每只十绝体都带「战斗结束额外损失 6 点体力 + 随机降级/升级
            // 卡组一张牌，无可降级则塞愧疚（大衍体塞凡庸）」，六转起移除）。
            // 2026-11-28：此前只对厚土生效 → 改为持有任一十绝体即结算一次（多只不叠加，避免自杀式连环扣血）。
            try
            {
                if (GuEconomy.Rank < 6 && GuBody.Owned(me).Count > 0)
                {
                    var c = me.Creature;
                    bool yanhuang = GuBody.Has(me, "炎煌雷泽体");
                    if (c is not null && c.IsAlive && c.CurrentHp > 7)
                    {
                        // 炎煌设定「免疫灼烧状态牌」，负面扣血按用户口径仍保留；
                        // 万金妙华体额外「恢复 3 点体力」→ 净扣 3。
                        int cut = 6;
                        if (GuBody.Has(me, "万金妙华体")) cut = 3;
                        _ = CreatureCmd.SetCurrentHp(c, c.CurrentHp - cut);
                        GD.Print("[十绝体] 负面：战斗结束损失 " + cut + " 点体力（余 " + Math.Max(1, c.CurrentHp) + "）");
                    }
                    bool ordinary = GuBody.Has(me, "宇宙大衍体") && GuBody.Owned(me).Count == 1;
                    _ = GuHouTuCurse.PickAndApply(me, ordinary);
                    if (yanhuang) { /* 灼烧免疫已由 GuBurnImmunePower 兜住 */ }
                }
            }
            catch (Exception ex) { GD.PrintErr("[十绝体] 负面结算失败: " + ex.Message); }

            // 历劫复生后：自动前进下一层（打开地图让玩家落点，避免强制选点破坏分支选择）
            if (GuEconomy.AutoAdvancePending)
            {
                GuEconomy.AutoAdvancePending = false;
                try { MegaCrit.Sts2.Core.Runs.RunManager.Instance?.Proceed(); }
                catch (Exception ex) { GD.PrintErr("[蛊界经济] 自动前进失败: " + ex.Message); }
            }

            // ★第193轮：折算的是**本体星辉**，只对带真元条的角色做。
            // 原逻辑在"空名单＝全员"下会把别的角色本场攒的星辉也按 10:1 记进我方元石账本（虚增元石）。
            int stars = GuWheelChars.UsesGuEconomy(me) ? (me.PlayerCombatState?.Stars ?? 0) : 0;
            if (stars <= 0) return;
            int converted = stars / 10;                 // 一元石等于 10 真元
            int remainder = stars % 10;
            if (converted > 0) GuEconomy.AddYuanShi(converted);
            // 余数不足一元石的部分舍弃（10:1 折算），真元清零由本体战斗结束清理
            GD.Print("[蛊界经济] 战斗结束：真元 " + stars + " → 元石 +" + converted + "（余 " + remainder + " 舍弃）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 战斗结束结算失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(PlayerCombatState), nameof(PlayerCombatState.ResetEnergy))]
public static class GuEcoEnergyCarryPatch
{
    // 本体在每回合开始重置能量（ResetEnergy=Energy=MaxEnergy）。
    // 在重置前把「上回合剩余能量」按 1能量=3真元 转成真元（用户 2026-11-25 修正倍率）。
    [HarmonyPrefix]
    private static void BeforeReset(PlayerCombatState __instance)
    {
        try
        {
            var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
            Player? p = LocalContext.GetMe(cm?.DebugOnlyGetState());
            if (p is null || !ReferenceEquals(p.PlayerCombatState, __instance)) return;
            // ★第193轮：结转的目的地是**本体星辉**，只对带真元条的角色做，
            // 否则别的角色回合结束时会被我方把剩余能量折算成星辉塞进去。
            if (!GuWheelChars.UsesGuEconomy(p)) return;
            int leftover = __instance.Energy;
            if (leftover <= 0) return;
            decimal gain = leftover * 3m;                  // 1 能量 → 3 真元
            GuEconomyRules.CarryPending += gain;           // 这部分不自动转回能量
            GuEconomyRules.GainZhenYuan(p, gain);
            GD.Print("[蛊界经济] 回合结转：剩余能量 " + leftover + " → 真元 +" + gain);
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 剩余能量转真元失败: " + e.Message); }
    }
}

// ===== 空窍·楼层推进（用户 2026-11-25 设定）=====
// 角色每前进一幕的每一层：修为 +1、寿元 -1 年、受到 2 点**不会致死**的伤害。
// 老档补发（用户 2026-11-27）：元石/仙元石改成真遗物后，已在进行中的局没有这两只遗物
// （初始遗物只在开局发放）。进房间时安全补发一次；新档由初始遗物补丁发放，这里自动跳过。
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
public static class GuCurrencyRelicEnsurePatch
{
    [HarmonyPostfix]
    private static void AfterRoom(MegaCrit.Sts2.Core.Runs.IRunState runState)
    {
        try
        {
            if (runState is null) return;
            Player? p = LocalContext.GetMe(runState);
            if (p is null || !GuWheelChars.IsWuji(p)) return;
            GuCurrencyRelics.Ensure(p);
        }
        catch (Exception e) { GD.PrintErr("[蛊界货币] 补发检查失败: " + e.Message); }
    }
}

// 落点 Hook.AfterRoomEntered(IRunState, AbstractRoom)；用 RunState.TotalFloor 去重，
// 同一层可能多次触发（读档/重进房间），只在楼层号变化时结算一次。
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
public static class GuEcoFloorAdvancePatch
{
    [HarmonyPostfix]
    private static void AfterRoomEntered(MegaCrit.Sts2.Core.Runs.IRunState runState)
    {
        try
        {
            if (runState is null) return;
            Player? p = LocalContext.GetMe(runState);
            if (p is null || !GuWheelChars.IsWuji(p)) return;
            if (!GuRelicGate.HasXianJi(p)) return;   // 只在持有「爬塔加修为，献祭阳寿」时结算

            int floor = runState.TotalFloor;
            if (floor <= GuEconomy.LastFloor) return;   // 同层/回退不重复结算
            GuEconomy.LastFloor = floor;
            GuFuDi.OnFloor();   // 六转后每层累积 1 次福地/洞天可用次数

            // ① 修为 +1（古月阴荒体 ×3）
            int xpGain = 1 * GuBody.XpMultiplier(p);
            GuEconomy.XiuWei += xpGain;
            // ② 寿元 -1 年（夹在 0）
            // ⚠ 2026-11-27 用户要求加强优先级：原注释「只记录，不做处决」作废，
            // 现在寿元一旦归零 → 立即强制判死（绕过复活遗物），判定游戏失败。
            if (GuEconomy.ShouYuan > 0) GuEconomy.ShouYuan -= 1;
            GuEconomy.Save();
            GuEconomy.Notify();

            GD.Print("[蛊界经济] 第 " + floor + " 层：修为 +1（现 " + GuEconomy.XiuWei
                + "）寿元 -1（余 " + GuEconomy.ShouYuan + "）");

            // ③ 2 点不致死伤害：血够扣才扣，永远至少留 1 点血
            Creature? c = p.Creature;
            if (c is not null && c.IsAlive && c.CurrentHp > 2)
                _ = CreatureCmd.SetCurrentHp(c, c.CurrentHp - 2);

            // ④ 寿元耗尽 → 斗转星移，进入下一轮回（第 59 轮；开关关闭时仍是原来的强制判死）
            GuShouYuanDeath.Check("第 " + floor + " 层献祭阳寿", safeNow: true);

            // ⑤ 轮回继承（用户 2026-12-11 拍板：「轮回后，每一幕，每前进一层触发」）。
            //    内部自带三重心智：
            //      · Loop<=0（还没轮回过）→ 直接返回，不打扰第一次通关
            //      · LastGrantFloor 去重 → 同层只发一次
            //      · 已有同 ID 的遗物/卡 → 跳过，所以不会指数爆炸
            //    必须放在寿元结算之后（否则刚轮回完又立刻扣一层寿元，观感错乱）。
            _ = GuEndless.OnFloorAdvancedAsync(p, floor);
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 楼层推进结算失败: " + e.Message); }
    }
}

// ===== 空窍·寿元与战死复活（用户 2026-11-25 设定）=====
// 战斗中被敌人打死：寿元 -10、生命上限 -10、复活，并自动前进下一层；
// 寿元归 0 时不再拦死亡 → 走本体判负（游戏失败）。
//
// ⚠ 时序要点：ShouldDie 是同步判定，这里只做「扣账 + 决定是否放行」，
// 真正的复活（回血/掉上限）放在 AfterPreventingDeath（本体 LizardTail 同款落点）。
// 若在这里异步复活，Kill 流程会因 creature.IsDead 递归重试，最多 10 次后抛异常。
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldDie))]
public static class GuEcoDeathBlockPatch
{
    private static bool _inBlock;   // 重入护栏：同一次致死结算只扣一次

    [HarmonyPostfix]
    private static void AfterShouldDie(ref bool __result, Creature creature)
    {
        try
        {
            if (!__result || _inBlock) return;           // 已被别的效应拦下 / 正在结算：不插手
            if (creature is null || !creature.IsPlayer) return;
            Player? p = creature.Player;
            if (p is null || !LocalContext.IsMe(p) || !GuWheelChars.IsWuji(p)) return;

            // 升仙失败：身死道消，跳过复活兜底，直接放行死亡（用户 2026-11-25）
            if (GuAscension.ForceDeath)
            {
                GuAscension.ForceDeath = false;
                GD.Print("[升仙] 失败即死：复活遗物豁免，判定游戏失败");
                return;
            }

            if (GuEconomy.ShouYuan <= 0)
            {
                GD.Print("[蛊界经济] 寿元已尽，判定游戏失败");
                return;                                  // 放行死亡 → 本体判负
            }
            // 只在持有「被天意做局了，资本你赢了」时才兜底
            if (!GuRelicGate.HasTianYi(p)) return;

            _inBlock = true;
            try
            {
                GuEconomy.ShouYuan = Math.Max(0, GuEconomy.ShouYuan - 25);
                GuEconomy.Save();
                GuEconomy.Notify();
                // ⚠ 2026-11-27 用户要求：寿元为 0 一律判定游戏失败，**优先级最高**。
                // 这次扣完若归零 → 放弃复活（不拦下本次致死），并留 Pending 兜底。
                if (GuEconomy.ShouYuan <= 0)
                {
                    GD.Print("[寿元] 复活需耗寿元 25，已耗尽 → 不予复活，判定游戏失败");
                    GuShouYuanDeath.Pending = true;
                    return;                    // __result 保持 true → 本体照常判死
                }
                // ⚠ BUGFIX 2026-11-25：掉上限必须在这里**同步**做。
                // 此前放在 CreatureCmd.Kill(Creature,CardModel,bool) 的 Postfix，
                // 但伤害致死实际走的是**集合重载** Kill(IReadOnlyCollection,...)，
                // 单体重载根本不被调用 → 上限一直没减（用户实测反馈）。
                // SetMaxHpInternal 会同时把 CurrentHp 夹到新上限，故随后再抬血。
                decimal newMax = Math.Max(1m, creature.MaxHp - 25m);
                creature.SetMaxHpInternal(newMax);
                creature.SetCurrentHpInternal(newMax);   // 复活回满，且保证 >0 防本体递归重杀
                // 复活即清负面（用户 2026-12-11）。本处是 Hook.ShouldDie 的**同步** Postfix，
                // 绝不能 await（本文件上方注释已记录：异步复活会让 Kill 递归 10 次后抛异常），
                // 故用同步版 RemoveInternal，不带移除动画。
                GuReviveCleanse.CleanseOnReviveSync(creature, null);
                // ★★ 2026-12-14 第38轮：本体 `Creature.RemoveAllPowersAfterDeath()`（Creature.cs:672）
                //   会把所有 ShouldPowerBeRemovedAfterOwnerDeath()==true 的 Power 全摘掉，
                //   修为/道痕/道痕·血气/荆棘/同生共死/元素属性都没覆写该开关 ⇒ 死亡即清空；
                //   而 ApplyDaoHenAsync 带 Box.DaoHenApplied「每场只装一次」闸门，复活后不会重跑。
                //   ⇒ 用户看到的「复活后没有道痕了」。这里在复活点补一次核对（只补不减）。
                RestoreDaoHenAfterRevive(creature);
                GuEconomy.AutoAdvancePending = true;     // 战后自动前进下一层
                __result = false;                        // 拦下这次致死
                GD.Print("[蛊界遗物] 被天意做局了：寿元 -25（余 " + GuEconomy.ShouYuan
                    + "）生命上限 -25（现 " + creature.MaxHp + "），复活回满");
            }
            finally { _inBlock = false; }
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 死亡拦截失败: " + e.Message); }
    }

    /// <summary>
    /// 复活后把道痕体系核对一遍（fire-and-forget）。
    /// ★必须在同步 Postfix 里 fire-and-forget：本文件上方注释已记录「异步复活会让 Kill 递归 10 次后抛异常」。
    /// ★道痕值取自 Box 里已固定的那份，重跑不会重新随机。
    /// </summary>
    private static void RestoreDaoHenAfterRevive(Creature creature)
    {
        try
        {
            if (creature is null || creature.IsDead) return;
            int turn = GuMonsterRank.Of(creature);
            var (daoHen, _) = GuMonsterRank.DaoHenOf(creature, out _);
            if (daoHen <= 0) return;
            _ = GuMonsterDaoHen.RestoreAfterReviveAsync(creature, turn, daoHen);
        }
        catch (Exception e) { GD.PrintErr("[蛊界道痕自愈] 调度失败: " + e.Message); }
    }
}

// 复活处理已并入上面的 GuEcoDeathBlockPatch（同步掉上限+回满），
// 原先挂 CreatureCmd.Kill 单体重载的 GuEcoRevivePatch 已删除——该重载在伤害致死路径上不被调用。

// ===== 战斗胜利给修为（照参考模组 miku332/STS2-GuZhenRen 的分值表）=====
// 参考实现：普通战 1 点 / 精英 3 点 / BOSS 5 点（AbstractKongQiaoRelic.AfterCombatVictory）。
// 我们此前只有「每层 +1」，攒到五转要 15 层太慢 —— 补上这条主来源。
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatVictory))]
public static class GuEcoVictoryXpPatch
{
    [HarmonyPostfix]
    private static void AfterVictory(MegaCrit.Sts2.Core.Rooms.CombatRoom room)
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            Player? p = rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (p is null || !GuWheelChars.IsWuji(p)) return;
            int gain = room?.RoomType switch
            {
                MegaCrit.Sts2.Core.Rooms.RoomType.Elite => 3,
                MegaCrit.Sts2.Core.Rooms.RoomType.Boss => 5,
                _ => 1,
            };
            gain *= GuBody.XpMultiplier(p);   // 古月阴荒体：3 倍修为
            GuEconomy.XiuWei += gain;
            GuEconomy.Save();
            GuEconomy.Notify();
            GD.Print("[蛊界修为] 战斗胜利（" + room?.RoomType + "）→ 修为 +" + gain + "（现 " + GuEconomy.XiuWei + "）");
            GuTribulation.OnVictory();   // 本场若是劫难战：记成功、进冷却、额外奖励
            GuProgress.Check(p);   // 立即检查晋升/升仙，不必等进下一个房间
            GuChainNudge.Go(p);    // 链在位时即时结算（渡劫胜利晋升/修为满自动升转）
        }
        catch (Exception e) { GD.PrintErr("[蛊界修为] 胜利给修为失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
public static class GuEcoDamagePatch
{
    [HarmonyPostfix]
    private static void AfterModifyDamage(ref decimal __result, Creature? dealer, Creature? target, CardModel? cardSource)
    {
        try
        {
            if (__result <= 0m || dealer is null) return;

            // ===== 玩家打出卡牌的低转倍率已于 2026-11-28 **移出经济层** =====
            // 用户要求：真元/转数不再无条件放大卡牌伤害，该效果改为**只属于十绝体遗物**，
            // 且倍率取「玩家转数 − 卡牌转数」。实现见 GuShijueDamageScale.cs。
            // （倍率 = 玩家转数 − 卡牌转数 在旧实现里已是这个式子，本轮的实质变化是**加了持有门槛**。）

            // ===== 怪物打玩家：倍率 = 怪物转数 − 玩家转数（用户 2026-11-25 新增）=====
            // 排除召唤物（IsPet）；只算「怪物 → 本地玩家」这一方向
            if (!dealer.IsMonster || dealer.IsPet) return;
            if (target is null || !target.IsPlayer || target.IsPet) return;
            Player? victim = target.Player;
            if (victim is null || !LocalContext.IsMe(victim) || !GuWheelChars.IsWuji(victim)) return;
            int mx = GuMonsterRank.Of(dealer);
            int my = GuEconomy.Rank;
            int mmult = mx - my;
            if (mmult > 1) __result *= mmult;
        }
        catch (Exception e) { GD.PrintErr("[蛊界经济] 伤害倍率钩子失败: " + e.Message); }
    }
}

/// <summary>
/// 怪物修为转数（用户 2026-11-25 设定）：每只怪物在加入战斗时随机取
/// **玩家当前转数 ±1**（至少 1 转），此后固定不变。召唤物不分配。
/// 用 ConditionalWeakTable 挂在 Creature 实例上，战斗结束随实例回收，不污染存档。
/// </summary>
internal static class GuMonsterRank
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Creature, Box> Map = new();
    private sealed class Box
    {
        public int Rank;
        /// <summary>
        /// 本场战斗是否已经施加过四属性加成（用户 2026-11-29 需求③：怪物 N 转 → 四属性各 N 层）。
        /// 挂在同一个 Box 上，随 Creature 回收，天然做到「每只怪每场只加一次」，
        /// 不会被 AfterCreatureAddedToCombat + 开战遍历两处重复叠层。
        /// </summary>
        public bool AttrApplied;
        /// <summary>
        /// 本场战斗对应的道痕点数（2026-11-29 第17轮：按用户给的转数-道痕表随机取，
        /// 与转数一同分配、一同固定，避免每次读都重新随机导致数值漂移）。
        /// </summary>
        public int DaoHen;
        /// <summary>道痕对应的小境名（如「一次万劫」），仅用于日志与核对。</summary>
        public string Stage = "";
        /// <summary>四项（修为/道痕/道痕生命/荆棘）是否已装过。</summary>
        public bool DaoHenApplied;
    }

    /// <summary>
    /// ★2026-12-01 用户需求：十大尊者 BOSS 修为**锁死九转**。
    /// 原判定只走类型（<see cref="GuZunzheMonsterBase"/>），那句"召唤出来的尊者同样命中"
    /// 只对**以尊者类型直接入场**的可变副本成立（MutableClone 是 MemberwiseClone，派生类型不变）。
    /// <para/>
    /// ★★2026-12-17 第198轮（用户：「召唤出来的尊者怪物为什么没有尊者的所有 BUFF 和九转修为」）：
    /// 「前有古人」不走那条路 —— 它是 <c>GuGurenPet</c> 壳 + 字符串扮演
    /// （GuGurenSummon.cs:50-55 只写 <c>GuLookEntry</c>，类型永远是壳），
    /// 所以实机落进普通怪分支：<c>[蛊界修为] 怪物 GU_GUREN_PET → 1 转（玩家 1 转）</c>、
    /// <c>[蛊界怪物] GU_GUREN_PET 修为 1 转 / 道痕 100</c>（尊者应是 9 转 / 500000~999999999）。
    /// ⇒ 改用 <see cref="GuGurenRules.LooksLikeZunzhe"/>：按「本次扮演的真实怪物」算尊者。
    /// <para/>
    /// ⚠ 这里放开的只是<strong>数值档位</strong>（转数 / 道痕点数 / 四属性层数）。
    /// 另有七处 <c>GuZunzheGuard.IsZunzhe</c>（守护补挂 / 摘除守卫 / 免控 / 击杀HUD /
    /// 体型豁免 / 语音 / 荒瘟）**一律不动** —— 它们背后是「反噬击杀出牌的玩家」「锁死胜利」
    /// 「禁止摘除」这类挂到玩家自己召唤体上会毁局或毁游戏的机制，
    /// 同时荆棘与同生共死已在 GuMonsterDaoHen 两处加安全闸。裁定理由见 GuGurenRules 注释。
    /// </summary>
    internal static bool IsZunzhe(Creature c) => GuGurenRules.LooksLikeZunzhe(c);

    internal static int Of(Creature c)
    {
        if (Map.TryGetValue(c, out var b)) return b.Rank;

        // ★尊者优先：不吃「玩家转数 ±1」，也不吃仙胎蛊 +1 —— 用户要求「无论什么时候都是九转」。
        if (IsZunzhe(c))
        {
            Map.Add(c, new Box { Rank = GuMonsterDaoHen.ZunzheTurn });
            return GuMonsterDaoHen.ZunzheTurn;
        }

        // ★★R671（用户：「怪物的修为就按照对应转数修为给」+「道痕·血气要对修为专属有多少道痕都生效」）：
        //   我方自有怪物（荒兽池 511 只 + 54 只修士）**修为取模型自带的转数**，不吃「玩家转数 ±1」。
        //   修之前的实况：数据表写着「太古荒兽 8 转 / 道痕 3.9 万~35 万」，进战斗却按玩家 3 转挂
        //   300 道痕 ⇒ 道痕·血气只加 150 血。这是「按修为给道痕」这条链断掉的真正位置。
        //   不放在 IsZunzhe 之前：尊者判定优先（9 转锁死），本条只兜普通自有怪。
        if (c.Monster is GuSeer54MonsterBase gm)
        {
            int own = Math.Max(0, gm.RankValue);
            Map.Add(c, new Box { Rank = own });
            return own;
        }

        int playerRank = Math.Max(1, GuEconomy.Rank);
        // ±1 随机（玩家 1 转时下游夹到 1，避免出现 0 转）
        int delta = Rng.Next(2) == 0 ? -1 : 1;
        int rank = Math.Max(1, playerRank + delta);
        // 仙胎蛊：进入战斗使敌人修为转数 +1（用户 2026-11-26）
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var me = rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (GuBodyGrant.HasXianTai(me)) rank += 1;
        }
        catch { }
        Map.Add(c, new Box { Rank = rank });
        return rank;
    }

    /// <summary>
    /// 取该怪的道痕点数（2026-11-29 用户精确表）：首次调用时按转数从
    /// GuMonsterDaoHen 的档位表随机取一次并固定，此后恒定。
    /// 返回 (道痕点数, 小境名)。
    /// </summary>
    internal static (int DaoHen, string Stage) DaoHenOf(Creature c, out int turn)
    {
        turn = Of(c);                                  // 先保证转数已分配
        if (Map.TryGetValue(c, out var b) && b.DaoHen > 0) return (b.DaoHen, b.Stage);

        // ★2026-12-01：十大尊者道痕区间 500000 ~ 尖塔最大数值（本体 999,999,999）
        int v;
        string stage;
        if (IsZunzhe(c))
        {
            v = GuMonsterDaoHen.RollZunzhe(out stage);
        }
        else
        {
            v = GuMonsterDaoHen.Roll(turn, out stage);
        }
        if (Map.TryGetValue(c, out var box))
        {
            box.DaoHen = v;
            box.Stage = stage;
        }
        return (v, stage);
    }

    private static readonly Random Rng = new();

    /// <summary>
    /// 认领「本场第一次强化」（用户 2026-11-29 需求③）：返回需要施加的层数；已施加过返回 0。
    /// 转数即层数 —— 怪物几转，力量/防御/命中/速度就各几层。
    /// </summary>
    internal static int ClaimAttrLayers(Creature c)
    {
        if (c is null) return 0;
        int rank = Of(c);                       // 先保证转数已分配（±1 随机 + 仙胎蛊），内部会写入 Map
        if (!Map.TryGetValue(c, out var box)) return Math.Max(1, rank);
        if (box.AttrApplied) return 0;
        box.AttrApplied = true;
        return Math.Max(1, box.Rank);
    }

    /// <summary>把 N 转转成四属性层数并施加（fire-and-forget，不阻塞钩子）。</summary>
    internal static async Task ApplyAttrAsync(Creature c)
    {
        try
        {
            // ★★2026-12-16 第194轮（用户：「召唤出来的单位你按照怪物来算就可以了」）：
            //   原来的 `|| c.IsPet` 把「前有古人」的召唤体整个挡在外面（它是宠物壳 ⇒ IsPet 恒真），
            //   所以召唤体一个BUFF都没有。改为只排除**别人的**宠物，我方古人按怪物口径放行。
            if (c is null || !GuGurenRules.NotExcludedPet(c)) return;

            // ★R676：常驻包在这里兜一次（幂等）。两条入场路径（AfterAdded / BeforeCombatStart）
            //   以及任何别的调用点都会经过本方法 ⇒ 放在这里等于「凡分配到转数的怪一定有常驻」。
            _ = GuSeerPassiveInject.EnsureAsyncFor(c);

            // ★★2026-12-14 第41轮：怪物增益总开关。
            //   用户口径：「可以把给怪物 BUFF 给关掉，就相当于原版的杀戮尖塔怪物」，
            //   但「进阶 11 会强制开启」+「尊者的 BUFF 和相关机制不会受这些设置的影响」。
            //   ⇒ 关掉时普通怪物连四属性/道痕都不挂（彻底回原版）；
            //     尊者一律放行 —— 判据放在开关之前做否定，保证尊者行为与改动前逐字一致。
            //   ★第198轮：判据换成本文件 GuMonsterRank.IsZunzhe（已含「前有古人扮演尊者」口径），
            //     否则玩家关掉怪物增益时，召唤出来的尊者仍然什么都没有。
            if (!GuModSettings.MonsterBuffsActive() && !IsZunzhe(c)) return;

            int n = ClaimAttrLayers(c);

            // 2026-11-29 第17轮：修为转数/道痕/道痕生命/荆棘 四项另走一套（与四属性并列，互不覆盖）
            await ApplyDaoHenAsync(c);

            if (n <= 0) return;
            await GuAttributeBoost.ApplyAllAsync(c, n, c, null);
            GD.Print("[蛊界修为] 怪物 " + c.ModelId.Entry + " 全属性 +" + n + " 层（" + n + " 转）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界修为] 怪物全属性施加失败: " + e.Message); }
    }

    /// <summary>
    /// 修为转数 / 道痕 / 道痕生命 / 荆棘（用户 2026-11-29 第17轮）。
    /// ★与四属性分开认领：四属性用 ClaimAttrLayers 的 AttrApplied，这里用 DaoHenApplied，
    ///   两条入场路径（战斗中新增 / 开战已在场）都会走 ApplyAttrAsync，靠各自标记保证不重复叠。
    /// </summary>
    internal static async Task ApplyDaoHenAsync(Creature c)
    {
        try
        {
            // ★第194轮：同 ApplyAttrAsync，放行我方古人，别人的宠物照旧排除。
            if (c is null || !c.IsAlive || !GuGurenRules.NotExcludedPet(c)) return;
            var (daoHen, stage) = DaoHenOf(c, out int turn);

            if (Map.TryGetValue(c, out var box) && box.DaoHenApplied) return;
            if (Map.TryGetValue(c, out var b2)) b2.DaoHenApplied = true;

            await GuMonsterDaoHen.ApplyAsync(c, turn, daoHen);
            GD.Print("[蛊界怪物] " + c.ModelId.Entry + " 修为 " + turn + " 转（" + stage + "），道痕 " + daoHen);
        }
        catch (Exception e) { GD.PrintErr("[蛊界怪物] 道痕体系施加失败: " + e.Message); }
    }
}

// 怪物加入战斗时即分配转数（含战斗中生成的新怪），并记日志便于核对
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCreatureAddedToCombat))]
public static class GuEcoMonsterRankPatch
{
    [HarmonyPostfix]
    private static void AfterAdded(Creature creature)
    {
        try
        {
            // ★第194轮：`CreatureCmd.Add` 会对**所有**加入战斗的单位触发本钩子
            //   （CreatureCmd.cs:82），而「前有古人」正是经 PlayerCmd.AddPet → CreatureCmd.Add 入场，
            //   所以这条路径本来就会命中古人，只是原先被 `IsPet` 挡掉。现按怪物口径放行。
            if (creature is null || !creature.IsMonster || !GuGurenRules.NotExcludedPet(creature)) return;
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            Player? me = rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            // ★★R674（用户 2026-12-22：「我们的所有怪物无论怎么样都要有名字有皮肤、有修为有道痕有常驻」）：
            //   原判据只认 GuWheelChars.IsWuji(me)，而那个判据在放了 user://guwheel_chars.json 白名单时
            //   会把非名单角色（方源/原版角色/别的模组角色）整批挡在外面 ⇒ 我方怪退化成「有名字有皮肤、
            //   没修为没道痕没常驻」。现改为：**我方怪物（GuSeer54MonsterBase 全部派生：荒兽/人物/54修士/尊者）
            //   一律不看玩家是谁**；只有本体怪（原版 Overgrowth 那类）才继续按白名单收紧。
            bool ours = creature.Monster is GuSeer54MonsterBase;
            if (!ours && (me is null || !GuWheelChars.IsWuji(me))) return;
            int r = GuMonsterRank.Of(creature);
            GD.Print("[蛊界修为] 怪物 " + creature.ModelId.Entry + " → " + r + " 转（玩家 " + GuEconomy.Rank + " 转）");
            // ★R671：常驻机制**入场即挂**（荒兽的「闪避」「打牌加体力上限」这类是常驻，
            //   原来挂在第一次出手的 CastTurn 里 ⇒ 玩家先手那一整回合它等于白板）。
            //   内部幂等 + 失败可重试，出手时那条路仍然保留作兜底。
            _ = GuSeerPassiveInject.EnsureAsyncFor(creature);
            // 用户 2026-11-29 需求③：转数即层数，入场就给四属性各 N 层
            _ = GuMonsterRank.ApplyAttrAsync(creature);
        }
        catch (Exception e) { GD.PrintErr("[蛊界修为] 怪物转数分配失败: " + e.Message); }
    }
}

/// <summary>
/// 开战时就已站在场上的怪（用户 2026-11-29 需求③）。
/// ⚠ AfterCreatureAddedToCombat 只对「战斗中新增」的怪触发，开局在场的怪走的是另一条路径
/// （本体 Hook.cs 注释明确写了 creatures present when combat starts take a different path），
/// 所以必须在这里再兜一遍。两条路共用 GuMonsterRank.Box.AttrApplied 标记，不会重复叠层。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
public static class GuEcoMonsterAttrStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(ICombatState? combatState)
    {
        try
        {
            if (combatState is null) return;
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            Player? me = rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            // ★★R674：与 AfterAdded 同一口径 —— 我方怪不看玩家角色，本体怪才吃白名单。
            //   不在这里整体 return：场上是「我方怪 + 本体怪」混编时得逐只判。
            foreach (var m in combatState.HittableEnemies)
            {
                if (m is null || !m.IsMonster || m.IsPet) continue;
                // 逐个判：场上是「我方怪 + 本体怪」混编时也得逐只放行
                if (!(m.Monster is GuSeer54MonsterBase) && (me is null || !GuWheelChars.IsWuji(me))) continue;
                // ★R676：开战就在场上的怪必须在这里也挂常驻包。
                //   R675 之前只有「战斗中新增」那条路（AfterAdded）挂 ⇒ 绝大多数怪（开局就在场）
                //   一份常驻都没有，日志里 `[异兽常驻]` 恒为 0 行，这就是「挂了常驻却看不到」的根因。
                _ = GuSeerPassiveInject.EnsureAsyncFor(m);
                _ = GuMonsterRank.ApplyAttrAsync(m);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界修为] 开战怪物强化失败: " + e.Message); }
    }
}

// ===== 元石商店消费（用户 2026-11-27 需求：元石和金币一样也可以在商店消费）=====
// 汇率 1 元石 = 1 金币（与既有「战斗内金币等额送元石」对称）。
// 实现：购买前 Prefix —— 金币不足但元石够补差价时，自动扣元石换成金币，再走本体正常扣款；
// 另给 EnoughGold 打 getter Postfix，让商店 UI 在「金币+元石够」时价格不飘红、可以点击。
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry),
              nameof(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry.OnTryPurchaseUnsynchronized))]
public static class GuShopYuanShiPatch
{
    [HarmonyPrefix]
    private static void BeforePurchase(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry __instance)
    {
        try
        {
            var p = __instance.Player;
            if (p is null || !GuWheelChars.IsWuji(p)) return;
            int cost = __instance.Cost;
            if (cost <= 0 || p.Gold >= cost) return;             // 金币够 → 本体自己扣，不动元石
            int gap = cost - p.Gold;
            if (GuEconomy.YuanShi < gap) return;                 // 元石也不够 → 保持本体「钱不够」提示
            GuEconomy.YuanShi -= gap;
            p.Gold += gap;                                       // 直接赋值，不走 GainGold（避免又白送元石）
            GuEconomy.Save();
            GuEconomy.Notify();
            GD.Print("[蛊界商店] 元石补差价：-" + gap + " 元石 → 金币 +" + gap + "（买 " + cost + " 金的商品）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界商店] 元石代付失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry),
              nameof(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry.EnoughGold), MethodType.Getter)]
public static class GuShopEnoughGoldPatch
{
    [HarmonyPostfix]
    private static void AfterCheck(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry __instance, ref bool __result)
    {
        try
        {
            if (__result) return;
            var p = __instance.Player;
            if (p is null || !GuWheelChars.IsWuji(p)) return;
            __result = GuEconomy.YuanShi >= __instance.Cost - p.Gold;   // 元石能补足 → 视为买得起
        }
        catch { }
    }
}
