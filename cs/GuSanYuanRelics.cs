// ─────────────────────────────────────────────────────────────────────────────
//  三元问道·三件遗物与「加点」通道（R936 / 2026-12-25，第三稿）
//
// ── 用户口径（最后一版，按字面落实，不再自创数值）──
//   「人定胜天遗物给的天意和人意 buff 就是天意、人意，
//     天意遗物就是给天意这个 buff，人意遗物就是给人意这个 buff，
//     这两个 buff 就是人定胜天遗物同时给的「天意」「人意」两个 buff，一模一样。」
//
//   ⇒ 三件的区别只是**给哪一半**，数值与通道完全复用 GuRenDingRelicGrant（同一份代码，不另写一套）：
//
//     人定胜天（GuRenDingShengTianRelic，本心岔）
//        出牌：天意 +3、人意 +7；进层/拿卡/拿遗物/拿药水：天意 +7、人意 +3
//     天意（GuTianYiRelic，天意岔）
//        出牌：[gold]天意 +3[/gold]；进层/奖励/药水：[gold]天意 +7[/gold]（＝人定胜天里的天意那一半）
//     人意（GuRenYiShiRelic，人意岔）
//        出牌：[gold]人意 +7[/gold]；进层/奖励/药水：[gold]人意 +3[/gold]（＝人定胜天里的人意那一半）
//
//   天意 = GuTianYiPower：初始 99% 成算，失算 -1%，下限 50%（ZhiDao/GuZhiDaoPowers.cs）
//   人意 = GuRenYiPower：每满 10 人意，回合开始永久 +1 力量 / +1 敏捷 / +1 专注，不封顶（同文件）
//   ⚠ 诚实边界：Power 随战斗结束清空 ⇒ 力量/敏捷/专注只在**本场战斗**内累积；
//     跨战斗累加需用户另行拍板，不自行扩权。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 天意（天意岔）：只给「天意」这一半 buff，数值与人定胜天里的天意完全一致。
/// </summary>
public sealed class GuTianYiRelic : RelicModel
{
    /// <summary>出牌：天意 +3（＝GuRenDingRelicGrant.TianYiOnPlay）。</summary>
    internal const int TianYiOnPlay = GuRenDingRelicGrant.TianYiOnPlay;
    /// <summary>进层/奖励/药水：天意 +7（＝GuRenDingRelicGrant.TianYiOnReward）。</summary>
    internal const int TianYiOnReward = GuRenDingRelicGrant.TianYiOnReward;

    public override RelicRarity Rarity => RelicRarity.Starter;

    public override bool ShowCounter => true;

    public override int DisplayAmount => GuThreePathsState.TotalTianYi;

    internal static bool HeldBy(Player? player)
    {
        try
        {
            if (player is null) return false;
            return player.GetRelicById(ModelDb.GetId(typeof(GuTianYiRelic))) is not null;
        }
        catch { return false; }
    }
}

/// <summary>
/// 人意（人意岔）：只给「人意」这一半 buff，数值与人定胜天里的人意完全一致。
/// </summary>
public sealed class GuRenYiShiRelic : RelicModel
{
    /// <summary>出牌：人意 +7（＝GuRenDingRelicGrant.RenYiOnPlay）。</summary>
    internal const int RenYiOnPlay = GuRenDingRelicGrant.RenYiOnPlay;
    /// <summary>进层/奖励/药水：人意 +3（＝GuRenDingRelicGrant.RenYiOnReward）。</summary>
    internal const int RenYiOnReward = GuRenDingRelicGrant.RenYiOnReward;

    public override RelicRarity Rarity => RelicRarity.Starter;

    public override bool ShowCounter => true;

    public override int DisplayAmount => GuThreePathsState.TotalRenYi;

    internal static bool HeldBy(Player? player)
    {
        try
        {
            if (player is null) return false;
            return player.GetRelicById(ModelDb.GetId(typeof(GuRenYiShiRelic))) is not null;
        }
        catch { return false; }
    }
}

/// <summary>
/// 天意 / 人意 两件的 buff 分派：全部走 GuRenDingRelicGrant.GrantAsync（同一份发放代码）。
/// 出牌与「进层/奖励/药水」各一个补丁，纯相加，不会和人定胜天的补丁互相干扰。
/// </summary>
internal static class GuSanYuanGrant
{
    /// <summary>出牌：天意遗物给天意，人意遗物给人意（都只给自己那一半）。</summary>
    internal static void OnCardPlayed(Player? p)
    {
        if (GuTianYiRelic.HeldBy(p))
            Fire(p!, GuTianYiRelic.TianYiOnPlay, 0m, "出牌");
        if (GuRenYiShiRelic.HeldBy(p))
            Fire(p!, 0m, GuRenYiShiRelic.RenYiOnPlay, "出牌");
    }

    /// <summary>进层 / 奖励 / 药水：天意 +7，人意 +3。</summary>
    internal static void OnReward(Player? p)
    {
        if (GuTianYiRelic.HeldBy(p))
            Fire(p!, GuTianYiRelic.TianYiOnReward, 0m, "进层/奖励/药水");
        if (GuRenYiShiRelic.HeldBy(p))
            Fire(p!, 0m, GuRenYiShiRelic.RenYiOnReward, "进层/奖励/药水");
    }

    /// <summary>
    /// ★R1151 开战保底：持有天意/人意遗物，战斗一开始就先把 buff 挂上。
    ///
    /// 起因（2026-12-28 用户实测）：「天意遗物描述全是代码，而且没有给我天意 BUFF」。
    /// 根因两条：①「天意」「人意」两件遗物当时**没有本地化条目**（只有「天意侵蚀」有），
    /// 悬停直接把 key 显示出来；②buff 只在「出牌 / 进层 / 奖励 / 药水」时发放，
    /// 靠 `_ = GrantAsync(...)` 发射后不管 —— 没有战斗态（Creature 不在场）时 Apply 会失败，
    /// 而失败被 async 吞掉，日志一行都不留，玩家看到的就是「拿了遗物、什么都没给」。
    ///
    /// 现在：开战先按「每张牌同值」挂一次（天意 3 / 人意 7），保证 buff 图标从第 1 回合就在场；
    /// 之后每次出牌、进层照旧累加。发放全程 try/catch + 锚点日志，失败一定能在 godot.log 看到。
    /// </summary>
    internal static void OnCombatStart(Player? p)
    {
        if (GuTianYiRelic.HeldBy(p))
            Fire(p!, GuTianYiRelic.TianYiOnPlay, 0m, "开战保底");
        if (GuRenYiShiRelic.HeldBy(p))
            Fire(p!, 0m, GuRenYiShiRelic.RenYiOnPlay, "开战保底");
    }

    /// <summary>
    /// 发放并打锚点日志。**必须用 async void + 内部 try/catch**：
    /// 原写法 `_ = GrantAsync(...)` 是「发射后不管」，异步体里抛出的异常没人接，等于静默失败。
    /// </summary>
    private static async void Fire(Player p, decimal tianYi, decimal renYi, string why)
    {
        try
        {
            await GuRenDingRelicGrant.GrantAsync(p, tianYi, renYi);
            GD.Print("[蛊界三元] " + why + "：天意 +" + tianYi + " / 人意 +" + renYi + " 已发放");
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] " + why + " 发放失败: " + e); }
    }
}

/// <summary>战斗开始：三元的 buff 保底挂上（见 GuSanYuanGrant.OnCombatStart 的注释）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuSanYuanCombatStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(IRunState runState, MegaCrit.Sts2.Core.Combat.ICombatState? combatState)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            GuSanYuanGrant.OnCombatStart(me);
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 开战挂 buff 失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuSanYuanCardPlayedPatch
{
    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try { GuSanYuanGrant.OnCardPlayed(cardPlay?.Player); }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 出牌分派失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
internal static class GuSanYuanRoomEnteredPatch
{
    [HarmonyPostfix]
    private static void AfterEntered(IRunState runState, AbstractRoom room)
    {
        try { GuSanYuanGrant.OnReward(runState is null ? null : LocalContext.GetMe(runState)); }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 进层分派失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRewardTaken))]
internal static class GuSanYuanRewardTakenPatch
{
    [HarmonyPostfix]
    private static void AfterRewardTaken(IRunState runState, Player player, Reward reward)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            GuSanYuanGrant.OnReward(me);
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 奖励分派失败: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionProcured))]
internal static class GuSanYuanPotionProcuredPatch
{
    [HarmonyPostfix]
    private static void AfterPotion(IRunState runState, ICombatState? combatState, PotionModel potion)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            GuSanYuanGrant.OnReward(me);
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 药水分派失败: " + e.Message); }
    }
}

/// <summary>
/// 三元问道启动自检：只打印、不修改任何东西。
/// 目的——不用真进事件房，启动日志就能看出「事件模型认不认、三件遗物在不在池里」。
/// </summary>
internal static class GuSanYuanSelfCheck
{
    /// <summary>是否已经在「ModelDb 就绪之后」复核过一次（启动早期那次不算数）。</summary>
    private static bool _lateDone;

    /// <summary>
    /// 启动早期（ModEntry.Init）跑的那一次。
    ///
    /// ⚠ R957 实测：这时候 ModelDb 还没扫完，<c>ModelDb.Event&lt;T&gt;()</c> /
    ///   <c>ModelDb.Relic&lt;T&gt;()</c> 会抛「key 'EVENT.XXX' was not present in the dictionary」。
    ///   那是**时序**，不是模型没注册（同一次启动里遗物照发、事件照进池）。
    ///   所以这里只当「早鸟」记录，真正的判据看 <see cref="LogLate"/>。
    /// </summary>
    internal static void Log()
    {
        GD.Print("[蛊界三元] 启动早期自检（ModelDb 未就绪，抛 not present 属正常）：" + Probe()
                 + " ／ 正式判据见「必读触发」那一行");
    }

    /// <summary>
    /// ModelDb 就绪之后的复核（由新局 / 首次抽事件调用，只打一次）。
    /// 这才是「事件模型到底认不认、三件遗物在不在库里」的正式判据。
    /// </summary>
    internal static void LogLate()
    {
        if (_lateDone) return;
        _lateDone = true;
        GD.Print("[蛊界三元] 就绪复核（新局后）：" + Probe());
    }

    private static string Probe()
    {
        string ev, t1, t2, t3;
        try { var e = ModelDb.Event<GuThreePathsEvent>(); ev = e is null ? "取不到(null)" : ("OK, Entry=" + e.Id.Entry); }
        catch (Exception ex) { ev = "抛:" + ex.Message; }
        try { t1 = ModelDb.Relic<GuTianYiRelic>() is null ? "取不到" : "OK"; } catch (Exception ex) { t1 = "抛:" + ex.Message; }
        try { t2 = ModelDb.Relic<GuRenYiShiRelic>() is null ? "取不到" : "OK"; } catch (Exception ex) { t2 = "抛:" + ex.Message; }
        try { t3 = ModelDb.Relic<GuRenDingShengTianRelic>() is null ? "取不到" : "OK"; } catch (Exception ex) { t3 = "抛:" + ex.Message; }

        return "事件 " + ev + " ／ 天意 " + t1 + " ／ 人意 " + t2 + " ／ 人定胜天 " + t3
               + " ／ 文案键 GU_THREE_PATHS_EVENT.*（34 条中文字段：9 页描述 + 12 组选项 + 标题）";
    }
}

/// <summary>
/// 「成尊遗物」随机池：里程碑达成时随机发一件。
///
/// 池子三件，都是尊者/成尊这条线上的真对象（不自造）：
///   · 成尊劫（GuChengZunRelic）          —— 八转升九转渡劫，本身就是"成尊"入口
///   · 星宿仙尊·念意情（GuXingXiuNianYiQingRelic）—— 尊者六转稀有遗物
///   · 盗天魔尊·成双入对（GuDaoTianChengShuangRuDuiRelic）—— 尊者六转稀有遗物
/// 三件都持有后，改为补 500 元石（日志写明兜底，不静默吞掉）。
/// </summary>
internal static class GuChengZunPool
{
    private static readonly Type[] Types =
    {
        typeof(GuChengZunRelic),
        typeof(GuXingXiuNianYiQingRelic),
        typeof(GuDaoTianChengShuangRuDuiRelic),
    };

    internal static async Task GrantRandomAsync(Player player, string reason)
    {
        try
        {
            if (player is null) return;

            var owned = new HashSet<Type>();
            try
            {
                foreach (var r in player.Relics ?? new List<RelicModel>())
                    if (r is not null) owned.Add(r.GetType());
            }
            catch { }

            var cand = Types.Where(t => !owned.Contains(t)).ToList();
            if (cand.Count == 0)
            {
                GuEconomy.AddYuanShi(500);
                GuEconomy.Save();
                GuCurrencyRelics.RefreshAll();
                GD.Print("[蛊界三元] 成尊遗物池已全持有 → 兜底补 500 元石（" + reason + "）");
                return;
            }

            var pick = cand[MegaCrit.Sts2.Core.Random.Rng.Chaotic.NextInt(0, cand.Count)];
            var proto = ModelDb.GetById<RelicModel>(ModelDb.GetId(pick));
            if (proto is null) { GD.PrintErr("[蛊界三元] 取不到成尊遗物原型：" + pick.Name); return; }
            await RelicCmd.Obtain(proto.ToMutable(), player);
            GuThreePathsState.ChengZunGranted++;
            GD.Print("[蛊界三元] 里程碑达成（" + reason + "）→ 随机成尊遗物：" + pick.Name
                     + "（本局第 " + GuThreePathsState.ChengZunGranted + " 件）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 发成尊遗物失败: " + e.Message); }
    }
}

/// <summary>
/// 本心岔的「加点」通道（每场战斗一次；战斗结束 / 进下一个节点全复原）。
///
/// ── 为什么是 public 静态方法 ──
///   用户点名「用蛊界万象控制台加点」。控制台是**另一支模组**（GuWanxiang，独立工程），
///   它要调这边能力，只能走明确公共入口：调一次 = 加一次点，成功后立刻置
///   AddPointUsedThisCombat，第二次直接返回 false（"只能使用一次"）。
///
/// ── 复原口径（用户原话：「所有变化过的恢复原样」「战斗结束…恢复正常」）──
///   开战前拍快照（最大生命/当前生命/力量/敏捷/专注），战斗结束 与 进下一房间 各调一次
///   <see cref="RestoreAsync"/>：只回滚这四项，且只在 SnapshotTaken=true 时回滚。
/// </summary>
public static class GuAddPoint
{
    /// <summary>一次加点给多少（力量/敏捷/专注）。</summary>
    public const decimal Step = 3m;
    /// <summary>一次加点给多少生命上限。</summary>
    public const decimal HpStep = 6m;

    /// <summary>可加点的五种：str / dex / focus / maxhp / random（随机一项）。</summary>
    public static bool TryAddPoint(Player? player, string kind, out string msg)
    {
        msg = "";
        try
        {
            if (player?.Creature is null) { msg = "不在对局中"; return false; }
            if (GuThreePathsState.Oath != GuOath.Self) { msg = "本局未选「坚守本心」，加点不可用"; return false; }
            if (!GuThreePathsState.AddPointUnlocked) { msg = "加点未解锁（需先过三元问道·本心岔）"; return false; }
            if (GuThreePathsState.AddPointUsedThisCombat) { msg = "本场已经用过一次，战斗结束后才恢复"; return false; }

            var c = player.Creature;
            var ctx = new ThrowingPlayerChoiceContext();
            string what;
            switch ((kind ?? "").Trim().ToLowerInvariant())
            {
                case "str":
                    _ = PowerCmd.Apply<StrengthPower>(ctx, c, Step, c, null, false);
                    what = "力量 +" + Step;
                    break;
                case "dex":
                    _ = PowerCmd.Apply<DexterityPower>(ctx, c, Step, c, null, false);
                    what = "敏捷 +" + Step;
                    break;
                case "focus":
                    _ = PowerCmd.Apply<FocusPower>(ctx, c, Step, c, null, false);
                    what = "专注 +" + Step;
                    break;
                case "maxhp":
                    _ = CreatureCmd.GainMaxHp(c, HpStep);
                    what = "生命上限 +" + HpStep;
                    break;
                default:
                {
                    var r = MegaCrit.Sts2.Core.Random.Rng.Chaotic.NextInt(0, 3);
                    if (r == 0) { _ = PowerCmd.Apply<StrengthPower>(ctx, c, Step, c, null, false); what = "力量 +" + Step; }
                    else if (r == 1) { _ = PowerCmd.Apply<DexterityPower>(ctx, c, Step, c, null, false); what = "敏捷 +" + Step; }
                    else { _ = PowerCmd.Apply<FocusPower>(ctx, c, Step, c, null, false); what = "专注 +" + Step; }
                    break;
                }
            }

            GuThreePathsState.AddPointUsedThisCombat = true;
            msg = "加点成功：" + what + "（本场仅此一次，战斗结束/进下一节点复原）";
            GD.Print("[蛊界三元] 加点：" + what + " → " + (c.Name ?? "?"));
            return true;
        }
        catch (Exception e)
        {
            msg = "加点失败：" + e.Message;
            GD.PrintErr("[蛊界三元] 加点异常: " + e.Message);
            return false;
        }
    }

    /// <summary>开战拍快照（只在本心岔；每场都清「本场已用」）。</summary>
    internal static void Snapshot(Player? player)
    {
        try
        {
            var c = player?.Creature;
            if (c is null) return;
            GuThreePathsState.AddPointUsedThisCombat = false;
            if (GuThreePathsState.Oath != GuOath.Self) return;

            GuThreePathsState.SnapMaxHp = c.MaxHp;
            GuThreePathsState.SnapCurHp = c.CurrentHp;
            GuThreePathsState.SnapStrength = (int)SafeAmount<StrengthPower>(c);
            GuThreePathsState.SnapDex = (int)SafeAmount<DexterityPower>(c);
            GuThreePathsState.SnapFocus = (int)SafeAmount<FocusPower>(c);
            GuThreePathsState.SnapshotTaken = true;
            GD.Print("[蛊界三元] 已拍快照：血 " + GuThreePathsState.SnapCurHp + "/" + GuThreePathsState.SnapMaxHp
                     + "，力量 " + GuThreePathsState.SnapStrength
                     + "，敏捷 " + GuThreePathsState.SnapDex
                     + "，专注 " + GuThreePathsState.SnapFocus);
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 拍快照失败: " + e.Message); }
    }

    /// <summary>复原到快照（战斗结束 / 进下一个房间各调一次，幂等）。</summary>
    internal static async Task RestoreAsync(Player? player, string when)
    {
        try
        {
            if (!GuThreePathsState.SnapshotTaken) return;
            var c = player?.Creature;
            if (c is null) return;

            if (c.MaxHp != GuThreePathsState.SnapMaxHp)
                await CreatureCmd.SetMaxHp(c, GuThreePathsState.SnapMaxHp);
            if (c.CurrentHp != GuThreePathsState.SnapCurHp)
                await CreatureCmd.SetCurrentHp(c, Math.Min(GuThreePathsState.SnapCurHp, c.MaxHp));

            await RestorePowerAsync<StrengthPower>(c, GuThreePathsState.SnapStrength);
            await RestorePowerAsync<DexterityPower>(c, GuThreePathsState.SnapDex);
            await RestorePowerAsync<FocusPower>(c, GuThreePathsState.SnapFocus);

            GuThreePathsState.SnapshotTaken = false;
            GuThreePathsState.AddPointUsedThisCombat = false;
            GD.Print("[蛊界三元] 加点变化已复原（" + when + "）：血 " + c.CurrentHp + "/" + c.MaxHp);
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 复原失败（" + when + "）: " + e.Message); }
    }

    private static decimal SafeAmount<T>(MegaCrit.Sts2.Core.Entities.Creatures.Creature c) where T : PowerModel
    {
        try { var p = c.GetPower<T>(); return p is null ? 0m : p.Amount; }
        catch { return 0m; }
    }

    private static async Task RestorePowerAsync<T>(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, int want)
        where T : PowerModel
    {
        try
        {
            var p = c.GetPower<T>();
            decimal now = p is null ? 0m : p.Amount;
            if (p is null)
            {
                if (want > 0) await PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), c, want, c, null, true);
                return;
            }
            decimal delta = want - now;
            if (delta != 0)
                await PowerCmd.ModifyAmount(new ThrowingPlayerChoiceContext(), p, delta, c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 复原 " + typeof(T).Name + " 失败: " + e.Message); }
    }
}