// ─────────────────────────────────────────────────────────────────────────────
//  蛊界·三元问道（必读事件，R936 / 2026-12-25，按用户口述口径重写第二版）
//
// ── 用户口述（逐字，就是本文件的规格书）──
//   「天意的星怒口牙，触发坏结局。
//     你获得的 天意，尊者boss没有发生任何变化，你累积打出100张牌，获得过1000点天意时
//     随机获得一个成尊遗物。获得8000金币和8000仙元石。
//     人意的星怒口牙。你获得人意这个遗物。会触发假结局。
//     你累积打出100张牌，获得过1000点人意时，随机获得一个成尊遗物。尊者boss的四重守护buff将变为9。
//     坚守本心，系统给我加点，最无机制最无数值之人。我可是天外之魔口牙！
//     尊者怪物boss依旧正常，你会触发真结局，
//     从牌库中挑选一张卡牌加入手牌，或者从随机1000张卡牌选择9张加入手牌，并获得9张凡庸诅咒。
//     你每场战斗可以使用一次蛊界万象控制台。来进行加点。只能使用一次，
//     每场战斗每一幕每一层个地图节点，使用后，进入每一幕下一层，下一个节点时，所有变化过的恢复原样。
//     战斗结束，因控制台改变过的数值或者一切将恢复正常。」
//
//   追加口径（同日）：「这个人定胜天 还有天意 人意遗物，你只有选择了对应的选项才会发放
//     对应的遗物，人定胜天不再是初始遗物了。」
//   ⚠⚠ R1016（2026-12-26）用户拍板：**以现状为准**。人定胜天仍按
//     GuModSettings.RenDingGrantedTo 的两个开关默认发放（rending_all_chars 默认 true）
//     ⇒ 开局人人都有；本心岔里那句 GrantRelicAsync<GuRenDingShengTianRelic> 因此默认是
//     空操作，**属既定行为，不要当 bug 修掉**。本心岔的可感知收益 =
//     每场一次控制台加点 ＋ 自选牌/九牌九咒（符合「最无机制最无数值」的定位）。
//
// ── 三岔 ↔ 三件遗物 ──
//     天意岔（HEAVEN）→ 天意遗物 GuTianYiRelic ＋ 天意侵蚀遗物 GuTianYiShiRelic（2026-12-28 加）
//                        ＋ 8000 金币 ＋ 8000 仙元石（改为里程碑发放），尊者 BOSS 不变
//     人意岔（HUMAN） → 人意遗物     GuRenYiShiRelic    ＋ 尊者四重守护降到 HumanGuardLayers（=9）层
//     本心岔（SELF）  → 人定胜天遗物 GuRenDingShengTianRelic（通常已持有，见上）＋ 自选牌/九牌九咒 ＋ 每场一次「加点」解锁
//   天意 / 人意 两件已从初始遗物清单摘掉，只能从这里拿；人定胜天口径见上方 R1016 段。
//
// ── 为什么「加入手牌」落成「加入牌组」──
//   事件房不在战斗里，手牌这个堆根本不存在（CardPileCmd 只认战斗中的 PileType.Hand）。
//   做成「加入手牌」= 事件结束时这张牌直接消失，是骗人的。故如实落成「加入牌组」，
//   文案也照实写「加入牌组」，不写成手牌。
//
// ── 计数口径（里程碑，可重复）──
//   · 每累计打出 100 张牌        → 随机成尊遗物 ×1
//   · 每累计 1000 点天意 / 人意  → 随机成尊遗物 ×1（结算后扣掉这 1000，可重复）
//   天意岔每张牌 +9（与天意侵蚀遗物同口径）；人意岔每张牌 +7（与人定胜天出牌口径一致）。
//   计数器存在 GuThreePathsState（run 级静态账本）——Power 计数器每场战斗会被清空，扛不住「累积」。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>本局三元誓约：未选 / 天意 / 人意 / 本心。</summary>
public enum GuOath
{
    None = 0,
    Heaven = 1,
    Human = 2,
    Self = 3,
}

/// <summary>三元问道的全局开关与 run 级账本（静态，跨战斗/跨房间有效）。</summary>
public static class GuThreePathsState
{
    /// <summary>本局是否已经弹过本事件（「必读」且只读一次）。</summary>
    public static bool FiredThisRun;

    /// <summary>本局选的三元誓约。</summary>
    public static GuOath Oath = GuOath.None;

    /// <summary>本局累计天意点数（天意岔每张牌 +9）。</summary>
    public static int TotalTianYi;

    /// <summary>本局累计人意点数（人意岔每张牌 +7）。</summary>
    public static int TotalRenYi;

    /// <summary>本局累计打出的牌数（与 Power 计数器无关，扛得住战斗重置）。</summary>
    public static int CardsPlayed;

    /// <summary>本心岔：玩家在 SELF_CHOICE 页挑了哪一条（0=未选 / 1=复制一张 / 2=随机九张+九咒）。</summary>
    public static int SelfPick;

    /// <summary>本局已发放的成尊遗物件数（日志/验收用）。</summary>
    public static int ChengZunGranted;

    // ── 本心岔：每场一次「加点」──
    /// <summary>本心岔解锁「加点」（每场战斗一次，战斗结束/进下一个节点复原）。</summary>
    public static bool AddPointUnlocked;
    /// <summary>本场是否已经用过加点。</summary>
    public static bool AddPointUsedThisCombat;
    /// <summary>本场加点前的快照是否已取。</summary>
    public static bool SnapshotTaken;

    public static int SnapMaxHp, SnapCurHp, SnapStrength, SnapDex, SnapFocus;

    public static void ResetForNewRun()
    {
        FiredThisRun = false;
        Oath = GuOath.None;
        TotalTianYi = 0;
        TotalRenYi = 0;
        CardsPlayed = 0;
        ChengZunGranted = 0;
        SelfPick = 0;
        AddPointUnlocked = false;
        AddPointUsedThisCombat = false;
        SnapshotTaken = false;
        SnapMaxHp = SnapCurHp = SnapStrength = SnapDex = SnapFocus = 0;
        GuZunzheGuard.LayerOverride = 0;
    }
}

/// <summary>
/// 三元问道：三岔必读事件。文案在 events.json（键前缀 = 类名转大写：GU_THREE_PATHS_EVENT.*）。
/// </summary>
public sealed class GuThreePathsEvent : EventModel
{
    // ── 天意岔 ──
    /// <summary>天意岔：金币。</summary>
    public const int HeavenGold = 8000;
    /// <summary>天意岔：仙元石。</summary>
    public const int HeavenXianYuanShi = 8000;
    /// <summary>
    /// 天意岔：每张牌累计的天意点数（与天意侵蚀遗物同口径）。
    /// R1016：本常量**全树无使用点**（grep 只命中定义本身），真实生效值在
    /// <c>GuRenDingRelicGrant.TianYiOnPlay = 3</c>。原写 9 是历史抄错，改回 3 以免日后被误用。
    /// </summary>
    public const int TianYiPerCard = 3;

    // ── 人意岔 ──
    /// <summary>人意岔：每张牌累计的人意点数（与人定胜天出牌口径一致）。</summary>
    public const int RenYiPerCard = 7;
    /// <summary>人意岔：尊者四重守护降到几层。</summary>
    public const int HumanGuardLayers = 9;

    // ── 两条共同里程碑 ──
    /// <summary>里程碑：每累计打出多少张牌。</summary>
    public const int CardsPerMilestone = 100;
    /// <summary>里程碑：每累计多少点天意 / 人意。</summary>
    public const int PointsPerMilestone = 1000;

    // ── 本心岔 ──
    /// <summary>本心岔：随机取几张牌。</summary>
    public const int SelfRandomCount = 9;
    /// <summary>本心岔：附带的凡庸诅咒张数。</summary>
    public const int SelfCurseCount = 9;

    /// <summary>单人事件：誓约只对本人这一局生效。</summary>
    public override bool IsShared => false;

    public override bool IsAllowed(IRunState runState) => true;

    protected override IReadOnlyList<EventOption> GenerateInitialOptions()
    {
        return new List<EventOption>
        {
            new(this, ChooseHeaven, InitialOptionKey("HEAVEN")),
            new(this, ChooseHuman,  InitialOptionKey("HUMAN")),
            new(this, ChooseSelf,   InitialOptionKey("SELF")),
        };
    }

    private LocString Page(string name) => L10NLookup(Id.Entry + ".pages." + name + ".description");

    /// <summary>
    /// 页内选项键。基类的 OptionKey(page, option) 是 private，这里按同一格式重建：
    /// <c>{事件ID}.pages.{页}.options.{选项}</c>，与 events.json 里的键逐字一致。
    /// （旧版二级页错用了 InitialOptionKey ⇒ 落在 INITIAL 页前缀下，取不到标题会直接抛
    ///  「Title for … not found!」，等于选完本心岔就崩。R957 修。）
    /// </summary>
    private string PageOptionKey(string page, string option)
        => Id.Entry + ".pages." + page + ".options." + option;

    /// <summary>
    /// 文案键自检：把本事件每个页 / 每个选项的 loc 键都过一遍。
    ///
    /// 为什么需要：<c>EventOption(model, action, key)</c> 在键缺失时**直接抛**
    /// 「Title for … not found!」——事件房当场炸，而且只在玩家真走到那一页时才炸。
    /// 这条自检在「必读替换」那一刻跑，等于开局就把九页描述 + 十二组选项全验一遍。
    /// </summary>
    internal static string LocalizationSelfCheck()
    {
        const string id = "GU_THREE_PATHS_EVENT";

        // loc 表还没加载时会一条都查不到，那不是键错，别误报
        if (LocString.GetIfExists("events", id + ".title") is null)
            return "loc 表未加载，跳过";

        string[] pages =
        {
            "INITIAL", "HEAVEN", "HUMAN", "SELF_CHOICE", "SELF_CONFIRM",
            "SELF_COPY", "SELF_NINE", "HEAVEN_CONFIRM", "HUMAN_CONFIRM",
        };
        (string Page, string Opt)[] opts =
        {
            ("INITIAL", "HEAVEN"), ("INITIAL", "HUMAN"), ("INITIAL", "SELF"),
            ("HEAVEN_CONFIRM", "CONFIRM"), ("HEAVEN_CONFIRM", "BACK"),
            ("HUMAN_CONFIRM", "CONFIRM"), ("HUMAN_CONFIRM", "BACK"),
            ("SELF_CHOICE", "SELF_COPY"), ("SELF_CHOICE", "SELF_NINE"), ("SELF_CHOICE", "BACK"),
            ("SELF_CONFIRM", "CONFIRM"), ("SELF_CONFIRM", "BACK"),
        };

        int ok = 0, bad = 0;
        var miss = new List<string>();

        foreach (var p in pages)
        {
            if (LocString.GetIfExists("events", id + ".pages." + p + ".description") is not null) ok++;
            else { bad++; miss.Add(p + ".description"); }
        }
        foreach (var (page, opt) in opts)
        {
            string key = id + ".pages." + page + ".options." + opt;
            if (LocString.GetIfExists("events", key + ".title") is not null) ok++;
            else { bad++; miss.Add(key + ".title"); }
            if (LocString.GetIfExists("events", key + ".description") is not null) ok++;
            else { bad++; miss.Add(key + ".description"); }
        }

        return bad == 0
            ? "文案键 " + ok + "/" + ok + " 全在（" + pages.Length + " 页描述 + " + opts.Length + " 组选项）"
            : "缺 " + bad + " 条：" + string.Join(",", miss);
    }

    /// <summary>退回初始三岔（夕式「返回，重新考虑」）。</summary>
    private Task BackToInitial()
    {
        GuThreePathsState.SelfPick = 0;
        SetEventState(InitialDescription, GenerateInitialOptions());
        return Task.CompletedTask;
    }

    // ══════════════════════════════════════════════════════════════
    //  ⓪ 先问一次（夕式）：三岔都不是一点就落定，先进确认页，
    //     确认页上有「确认」和「返回，重新考虑」两个选项。
    // ══════════════════════════════════════════════════════════════
    private Task AskHeaven()
    {
        SetEventState(Page("HEAVEN_CONFIRM"), new List<EventOption>
        {
            new(this, ApplyHeaven, PageOptionKey("HEAVEN_CONFIRM", "CONFIRM")),
            new(this, BackToInitial, PageOptionKey("HEAVEN_CONFIRM", "BACK")),
        });
        return Task.CompletedTask;
    }

    private Task AskHuman()
    {
        SetEventState(Page("HUMAN_CONFIRM"), new List<EventOption>
        {
            new(this, ApplyHuman, PageOptionKey("HUMAN_CONFIRM", "CONFIRM")),
            new(this, BackToInitial, PageOptionKey("HUMAN_CONFIRM", "BACK")),
        });
        return Task.CompletedTask;
    }

    /// <summary>本心：从确认页退回二级选牌页（夕式「返回，重新考虑」）。</summary>
    private Task AskSelfChoice()
    {
        SetEventState(Page("SELF_CHOICE"), new List<EventOption>
        {
            new(this, PickSelfCopy, PageOptionKey("SELF_CHOICE", "SELF_COPY")),
            new(this, PickSelfNine, PageOptionKey("SELF_CHOICE", "SELF_NINE")),
            new(this, BackToInitial, PageOptionKey("SELF_CHOICE", "BACK")),
        });
        return Task.CompletedTask;
    }

    /// <summary>进本心确认页（SELF_CONFIRM）：CONFIRM 才真发遗物、真加牌。</summary>
    private Task AskSelfConfirm()
    {
        SetEventState(Page("SELF_CONFIRM"), new List<EventOption>
        {
            new(this, ApplySelf, PageOptionKey("SELF_CONFIRM", "CONFIRM")),
            new(this, AskSelfChoice, PageOptionKey("SELF_CONFIRM", "BACK")),
        });
        return Task.CompletedTask;
    }

    private Task ChooseHeaven() { AskHeaven(); return Task.CompletedTask; }

    private Task ChooseHuman() { AskHuman(); return Task.CompletedTask; }

    private Task ChooseSelf() { AskSelfChoice(); return Task.CompletedTask; }

    /// <summary>本心·甲：记下「复制一张」，进确认页。</summary>
    private Task PickSelfCopy()
    {
        GuThreePathsState.SelfPick = 1;
        AskSelfConfirm();
        return Task.CompletedTask;
    }

    /// <summary>本心·乙：记下「随机九张 + 九道凡庸」，进确认页。</summary>
    private Task PickSelfNine()
    {
        GuThreePathsState.SelfPick = 2;
        AskSelfConfirm();
        return Task.CompletedTask;
    }

    // ══════════════════════════════════════════════════════════════
    //  ① 天意的星怒口牙（坏结局）
    // ══════════════════════════════════════════════════════════════
    private async Task ApplyHeaven()
    {
        GuThreePathsState.Oath = GuOath.Heaven;
        GuZunzheGuard.LayerOverride = 0;                  // 尊者 BOSS 不发生任何变化

        // R1020（2026-12-26 用户拍板）：8000 金币 / 8000 仙元石**不再**在选岔时直给，
        // 改为「每累计打出 100 张牌 / 每累计 1000 点天意或人意」时由里程碑自动触发，
        // 且可反复触发。实现见 GuThreePathsPatches.GuThreePathsMilestonePatch。
        await GrantRelicAsync<GuTianYiRelic>("天意");

        // ★2026-12-28（用户明令）：天意岔**直接发放「天意侵蚀」遗物**（GuTianYiShiRelic，
        //   每打出 1 张牌 +9 点天意侵蚀）。此前本岔只发「天意」（GuTianYiRelic），
        //   注释里却把它误写成「天意侵蚀遗物」，两者不是同一件，玩家选完看不到天意侵蚀进包。
        //   天意侵蚀本身是 Starter 初始遗物 ⇒ 通常已在身上，GrantRelicAsync 会判重跳过，
        //   属幂等；这里补的是「选天意岔一定持有天意侵蚀」这条保障。
        await GrantRelicAsync<GuTianYiShiRelic>("天意侵蚀");

        GD.Print("[蛊界三元] 选择「天意的星怒口牙」→ 坏结局：天意 + 天意侵蚀已到手；"
                 + "金币 " + HeavenGold + " + 仙元石 " + HeavenXianYuanShi
                 + " 改为里程碑反复发放（每 " + CardsPerMilestone + " 张牌 / 每 "
                 + PointsPerMilestone + " 点天意或人意），尊者 BOSS 不变");
        SetEventFinished(Page("HEAVEN"));
        // R1011：誓约写进 user:// 账本，退出游戏再读档不丢。
        GuThreePathsPersist.Save(GuThreePathsPersist.SeedOf(Owner), "选完天意岔");
    }

    // ══════════════════════════════════════════════════════════════
    //  ② 人意的星怒口牙（假结局）
    // ══════════════════════════════════════════════════════════════
    private async Task ApplyHuman()
    {
        GuThreePathsState.Oath = GuOath.Human;
        // 尊者 BOSS 四重守护（无实体/人工制品/常驻守护/难以杀灭）一律降到 9 层
        GuZunzheGuard.LayerOverride = HumanGuardLayers;

        await GrantRelicAsync<GuRenYiShiRelic>("人意");

        GD.Print("[蛊界三元] 选择「人意的星怒口牙」→ 假结局：尊者四重守护降到 "
                 + HumanGuardLayers + " 层");
        SetEventFinished(Page("HUMAN"));
        // R1011：誓约 + 守护覆盖写盘（人意岔的 9 层削弱靠 LayerOverride 一起存）。
        GuThreePathsPersist.Save(GuThreePathsPersist.SeedOf(Owner), "选完人意岔");
    }

    // ══════════════════════════════════════════════════════════════
    //  ③ 坚守本心（真结局）→ 再问一次：复制一张 / 九牌九咒
    // ══════════════════════════════════════════════════════════════
    /// <summary>本心·确认后：定誓约、发人定胜天、解锁加点，再按 SELF_CHOICE 页选的那条落地。</summary>
    private async Task ApplySelf()
    {
        GuThreePathsState.Oath = GuOath.Self;
        GuZunzheGuard.LayerOverride = 0;                   // 尊者 BOSS 依旧正常
        GuThreePathsState.AddPointUnlocked = true;          // 每场一次「加点」解锁

        await GrantRelicAsync<GuRenDingShengTianRelic>("人定胜天");

        // R1028：走本心岔（用户口中的「第三个」）当场补发「蛊界万象·控制台」，不等下一场战斗。
        //   幂等：开局已发过就什么都不做。
        GuWanxiangConsoleRelic.EnsureGranted(Owner?.RunState);

        // R1037：蛊界纪事·冒险日志（全员初始遗物）——走本心岔时也兜一次。
        //   幂等：开局已发过就什么都不做。
        GuAdventureLogRelic.EnsureGranted(Owner?.RunState);

        GD.Print("[蛊界三元] 选择「坚守本心」→ 真结局：BOSS 正常，加点已解锁，选牌方案 "
                 + GuThreePathsState.SelfPick);

        if (GuThreePathsState.SelfPick == 1) await DoSelfCopy();
        else if (GuThreePathsState.SelfPick == 2) await DoSelfNine();
        else SetEventFinished(Page("SELF_CHOICE"));         // 没记下方案（存档回来）→ 只结算遗物
        // R1011：本心岔的「加点已解锁」写盘，退出游戏再读档不会变回 false。
        GuThreePathsPersist.Save(GuThreePathsPersist.SeedOf(Owner), "选完本心岔");
    }

    /// <summary>本心·甲：从牌库挑 1 张，复制 1 张进牌组（事件房没有手牌堆，如实写「牌组」）。</summary>
    private async Task DoSelfCopy()
    {
        try
        {
            var owner = Owner;
            if (owner is not null)
            {
                var deck = new List<CardModel>();
                try
                {
                    foreach (var c in owner.Deck?.Cards ?? new List<CardModel>())
                        if (c is not null) deck.Add(c);
                }
                catch (Exception e) { GD.PrintErr("[蛊界三元] 读牌库失败: " + e.Message); }

                if (deck.Count > 0)
                {
                    var ctx = new ThrowingPlayerChoiceContext();
                    CardModel? picked = null;
                    try { picked = await CardSelectCmd.FromChooseACardScreen(ctx, deck, owner, canSkip: false); }
                    catch (Exception e) { GD.PrintErr("[蛊界三元] 选牌面板失败（取第一张）: " + e.Message); }
                    picked ??= deck[0];

                    var inst = owner.RunState.CreateCard(picked, owner);
                    var res = await CardPileCmd.Add(inst, PileType.Deck);
                    GD.Print("[蛊界三元] 本心·复制：" + picked.Id.Entry + " → 牌组（"
                             + (res.success ? "成功" : "失败") + "）");
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 本心·复制异常: " + e.Message); }

        SetEventFinished(Page("SELF_COPY"));
    }

    /// <summary>本心·乙：随机 9 张入牌组 ＋ 9 张「凡庸」诅咒。</summary>
    private async Task DoSelfNine()
    {
        try
        {
            var owner = Owner;
            if (owner is not null)
            {
                var pool = new List<CardModel>();
                try
                {
                    foreach (var c in ModelDb.AllCards)
                    {
                        if (c is null) continue;
                        if (c.Type == CardType.Curse || c.Type == CardType.Status) continue;
                        pool.Add(c);
                    }
                }
                catch (Exception e) { GD.PrintErr("[蛊界三元] 收集全卡池失败: " + e.Message); }

                // 随机源用 Chaotic：不推进本局 seed 的洗牌流，避免「这模组把我牌序搞乱了」
                var rng = MegaCrit.Sts2.Core.Random.Rng.Chaotic;
                for (int i = 0; i < SelfRandomCount && pool.Count > 0; i++)
                {
                    var pick = pool[rng.NextInt(0, pool.Count)];
                    try
                    {
                        var inst = owner.RunState.CreateCard(pick, owner);
                        var res = await CardPileCmd.Add(inst, PileType.Deck);
                        GD.Print("[蛊界三元] 本心·随机：" + pick.Id.Entry + " → 牌组（"
                                 + (res.success ? "成功" : "失败") + "）");
                    }
                    catch (Exception e) { GD.PrintErr("[蛊界三元] 随机牌入组失败: " + e.Message); }
                }

                // 9 张凡庸诅咒（本体 Normality，我方本地化名「凡庸」）
                for (int i = 0; i < SelfCurseCount; i++)
                {
                    try
                    {
                        var curse = ModelDb.Card<Normality>();
                        if (curse is null) break;
                        var inst = owner.RunState.CreateCard(curse, owner);
                        var res = await CardPileCmd.Add(inst, PileType.Deck);
                        if (!res.success) GD.PrintErr("[蛊界三元] 凡庸入组失败（第 " + (i + 1) + " 张）");
                    }
                    catch (Exception e) { GD.PrintErr("[蛊界三元] 凡庸入组异常: " + e.Message); break; }
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 本心·九牌异常: " + e.Message); }

        SetEventFinished(Page("SELF_NINE"));
    }

    // ══════════════════════════════════════════════════════════════
    //  工具
    // ══════════════════════════════════════════════════════════════

    /// <summary>发一件我方遗物：先判重（已持有就不发），canonical 必须 ToMutable 再发。</summary>
    private static async Task GrantRelicAsync<T>(string cn) where T : RelicModel
    {
        try
        {
            var me = LocalContext_Me();
            if (me is null) return;
            var id = ModelDb.GetId(typeof(T));
            if (me.GetRelicById(id) is not null)
            {
                GD.Print("[蛊界三元] 已持有「" + cn + "」，不重复发放");
                return;
            }
            var proto = ModelDb.Relic<T>();
            if (proto is null) { GD.PrintErr("[蛊界三元] 取不到遗物原型：" + typeof(T).Name); return; }
            await RelicCmd.Obtain(proto.ToMutable(), me);
            GD.Print("[蛊界三元] 发放遗物：「" + cn + "」");
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 发放遗物「" + cn + "」失败: " + e.Message); }
    }

    private static MegaCrit.Sts2.Core.Entities.Players.Player? LocalContext_Me()
    {
        try
        {
            var st = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
            return st is null ? null : MegaCrit.Sts2.Core.Context.LocalContext.GetMe(st);
        }
        catch { return null; }
    }

    internal static void GrantGold(int n)
    {
        try
        {
            var me = LocalContext_Me();
            if (me is null) return;
            me.Gold += n;
            GD.Print("[蛊界三元] 金币 +" + n + "（现 " + me.Gold + "）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 加金币失败: " + e.Message); }
    }

    internal static void GrantXianYuanShi(int n, string reason)
    {
        try
        {
            GuEconomy.AddXianYuanShi(n, reason);
            GuEconomy.Save();
            GuCurrencyRelics.RefreshAll();
            GD.Print("[蛊界三元] 仙元石 +" + n + "（现 " + GuEconomy.XianYuanShi + "）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 加仙元石失败: " + e.Message); }
    }

    /// <summary>
    /// R1020（2026-12-26 用户拍板）：里程碑统一奖励 —— 金币 8000 + 仙元石 8000。
    /// 触发口径：每累计打出 100 张牌、每累计 1000 点天意/人意各触发一次，可反复触发。
    /// 不再在选天意岔时一次性直给。
    /// </summary>
    internal static void GrantMilestoneReward(string reason)
    {
        GrantGold(HeavenGold);
        GrantXianYuanShi(HeavenXianYuanShi, "三元里程碑·" + reason);
        GD.Print("[蛊界三元] 里程碑奖励发放（" + reason + "）：金币 +" + HeavenGold
                 + "、仙元石 +" + HeavenXianYuanShi + "（可反复触发）");
    }

    /// <summary>文案变量：键名必须与 events.json 里的 {…} 占位符逐字一致。</summary>
    protected override IEnumerable<MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar> CanonicalVars
    {
        get
        {
            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.GoldVar("HeavenGold", HeavenGold);
            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.GoldVar("CardsPerMilestone", CardsPerMilestone);
            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.GoldVar("PointsPerMilestone", PointsPerMilestone);
            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.GoldVar("SelfRandomCount", SelfRandomCount);
            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.GoldVar("SelfCurseCount", SelfCurseCount);
            yield return new MegaCrit.Sts2.Core.Localization.DynamicVars.GoldVar("HumanGuardLayers", HumanGuardLayers);
        }
    }
}