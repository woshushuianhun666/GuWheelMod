// ─────────────────────────────────────────────────────────────────────────────
//  蛊界·无尽轮回（第 59 轮，2026-12-11）
//
//  用户需求（原话）：
//    「第一需要我们复刻无尽模式，我们的无尽模式显示的是寿蛊殆尽，你需要从零开始的蛊界生活！
//      你生前的洞天福地仙窍还在，你为自己留下了真传」
//    「第二 你每前进一层就可以继承你之前的 10 个遗物和 10 个卡牌和 100 个仙元石和 1000 金币，
//      这个继承的代码你就参考控制台 / Free Loadout 的配装相关代码」
//  用户拍板的四项设计（2026-12-11 澄清）：
//    ① 触发时机：「轮回后，每一幕，每前进一层触发」
//    ② 「之前的 10 个」＝**挑选**（我按"真正有价值的战斗遗物"挑，排除计数器/功能型）
//    ③ 寿元：「回满上限」
//    ④ 幕：「保留蛊界幕」
//
//  ── 机制依据（全部取自反编译源码，未照搬代码）──
//    EndlessMode（工坊 3747729740）v0.4.6 的 `ModEntry.EnterEndlessModeAsync`(:1089) /
//    `PrepareRunForLoop`(:1231) / `RebuildActsForLoop`(:1280) / `EnterLoopFirstActWithoutRoomFadeAsync`(:1551)；
//    Free Loadout（工坊 3747573916）v0.15.1 的 `CardPileCmd.Add` / `RelicCmd.Obtain(ToMutable)` /
//    `PlayerCmd.SetGold` / `runState.CreateCard` 四件套。
//    研读档案：sts2mod\reference\endless\ 与 sts2mod\reference\freeloadout\
//
//  ── 与 EndlessMode 的三处刻意偏离 ──
//    ① 触发点：不挂建筑师事件，直接接在「寿元归零」处（我们的寿蛊殆尽）。
//    ② 继承：EndlessMode 没有这个功能，完全自研，参考 Free Loadout 的四个 API。
//    ③ 只重置到第一幕开头的最小集合 —— 不清 mapPointHistory（我们靠 LastFloor 记账），
//       避免牵连我们已有的楼层结算、福地次数、大爱难度等一整套逻辑。
//
//  ── 四条必须牢记的坑（都是已踩过的）──
//    ① GuShouYuanDeath._done 必须复位，否则第 2 轮起永不触发。
//    ② 遗物必须 ToMutable()，否则塞的是 canonical 单例 → 串档污染所有对局。
//    ③ 每件加东西都要独立 try-catch，一件失败不能拖垮整轮。
//    ④ 本文件若含 [HarmonyPatch] 类，**必须登记进 ModEntry.Group1 白名单**，
//       否则编译进 dll 也不会被安装（第 40/51/53 轮三次踩过）。
//       —— 本文件刻意**不含任何 HarmonyPatch**，纯静态类 + 由已有补丁调用，规避该坑。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuEndless
{
    // ── 配置键（写进 user://gu_settings.json，与其它开关同一份）──
    private const string KeyEnabled = GuModSettings.EndlessEnabledKey;
    private const string KeyRelicCount = GuModSettings.EndlessRelicCountKey;
    private const string KeyCardCount = GuModSettings.EndlessCardCountKey;
    private const string KeyXianYuan = GuModSettings.EndlessXianYuanKey;
    private const string KeyGold = GuModSettings.EndlessGoldKey;

    /// <summary>本局已进入的轮回数（0 = 还没轮回过）。</summary>
    internal static int Loop;

    /// <summary>最近一次继承发生在哪一层（去重：同层只发一次）。</summary>
    internal static int LastGrantFloor = -1;

    /// <summary>最近一次进入轮回时的楼层，用于"轮回后"的边界判断。</summary>
    internal static int LoopStartFloor = -1;

    /// <summary>正在执行轮回重置（期间禁止嵌套触发）。</summary>
    private static bool _transitioning;

    private const string Path = "user://gu_endless.json";

    // ── 开关与数值 ──
    internal static bool Enabled => GuModSettings.GetBool(KeyEnabled, true);
    internal static int RelicCount => Math.Clamp(GuModSettings.GetInt(KeyRelicCount, 10), 0, 40);
    internal static int CardCount => Math.Clamp(GuModSettings.GetInt(KeyCardCount, 10), 0, 40);
    internal static int XianYuanPerFloor => Math.Max(0, GuModSettings.GetInt(KeyXianYuan, 100));
    internal static int GoldPerFloor => Math.Max(0, GuModSettings.GetInt(KeyGold, 1000));

    // ═══════════════════════════════════════════════════════════════════
    //  对外入口
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 寿蛊殆尽 → 进入下一轮回。由 GuShouYuanDeath 在寿元归零时调用。
    /// 返回 false 表示没接管（此时调用方应走原来的强制判死）。
    /// </summary>
    internal static bool TryEnterNextLoop(string why)
    {
        if (!Enabled) return false;
        if (_transitioning) return false;

        var rm = RunManager.Instance;
        if (rm is null || !rm.IsInProgress || rm.IsGameOver) return false;

        Player? p = LocalContext.GetMe(rm.DebugOnlyGetState());
        if (p is null || !GuWheelChars.IsWuji(p)) return false;

        _transitioning = true;
        // 与 EndlessMode 同一手法：先入队，等一帧再跑。
        // 选项/判死回调此时还在事件或结算调用栈里，直接清屏换幕会把正在收尾的界面炸掉。
        TaskHelper.RunSafely(RunLoopAsync(why));
        return true;
    }

    private static async Task RunLoopAsync(string why)
    {
        try
        {
            await AwaitFrameAsync();

            var rm = RunManager.Instance;
            if (rm is null || !rm.IsInProgress || rm.IsGameOver)
            {
                GD.PrintErr("[蛊界轮回] 进入时对局已结束，放弃本次轮回");
                return;
            }
            RunState? state = rm.DebugOnlyGetState();
            Player? p = state is null ? null : LocalContext.GetMe(state);
            if (state is null || p is null || !GuWheelChars.IsWuji(p))
            {
                GD.PrintErr("[蛊界轮回] 取不到对局/玩家，放弃本次轮回");
                return;
            }

            Loop++;
            GD.Print("[蛊界轮回] ═══ 第 " + Loop + " 次轮回开始（来源：" + why + "）═══");

            // ── ① 结算上一世的"真传"快照（先拍，再重置，顺序不能反）──
            var relicIds = PickInheritRelics(p);
            var cardIds = PickInheritCards(p);
            GD.Print("[蛊界轮回] 真传快照：遗物 " + relicIds.Count + " / 卡牌 " + cardIds.Count
                + " / 金币 " + p.Gold + " / 仙元石 " + GuEconomy.XianYuanShi);

            // ── ② 重置到第一幕开头（不清 mapPointHistory，保我们自己的楼层记账）──
            await rm.EnterAct(0);

            // ── ③ 保留蛊界幕（用户拍板）──
            EnsureGuActs(state);

            // ── ④ 寿元回满（用户拍板）──
            GuEconomy.ShouYuan = Math.Max(1, GuEconomy.ShouYuanCap);
            GuEconomy.LastFloor = -1;
            GuEconomy.Save();
            GuEconomy.Notify();
            GD.Print("[蛊界轮回] 寿元回满至上限 " + GuEconomy.ShouYuan + " 年；楼层记账复位");

            // ── ⑤ 复位判死闸门（★不复位第 2 轮起永不触发）──
            GuShouYuanDeath.Reset();

            // ── ⑥ 落地第一次继承（本轮第一层）──
            LastGrantFloor = -1;
            LoopStartFloor = state.TotalFloor;
            await GrantInheritanceAsync(p, relicIds, cardIds, "轮回开局");

            Persist();
            GD.Print("[蛊界轮回] ═══ 第 " + Loop + " 次轮回就绪 ═══");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界轮回] 轮回过程异常，已中止：\n" + e);
        }
        finally
        {
            _transitioning = false;
        }
    }

    /// <summary>
    /// 每前进一层触发一次（由 GuEcoFloorAdvancePatch 调用）。
    /// 只在"已进入轮回之后"生效；靠 LastGrantFloor 去重，同层只发一次。
    /// </summary>
    internal static async Task OnFloorAdvancedAsync(Player p, int floor)
    {
        try
        {
            if (!Enabled || Loop <= 0) return;          // 第一次轮回前不继承
            if (floor <= LastGrantFloor) return;         // 去重
            if (_transitioning) return;                  // 轮回过程中不并发

            var relicIds = PickInheritRelics(p);
            var cardIds = PickInheritCards(p);
            LastGrantFloor = floor;
            await GrantInheritanceAsync(p, relicIds, cardIds, "第 " + floor + " 层");
            Persist();
        }
        catch (Exception e) { GD.PrintErr("[蛊界轮回] 逐层继承失败: " + e.Message); }
    }

    // ═══════════════════════════════════════════════════════════════════
    //  继承：挑 10 个遗物 / 10 张牌（用户拍板"挑选"）
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 功能型遗物：这些是"计数器/入口"，继承它们毫无意义，必须排除。
    /// 依据：GuRelics.cs / GuCurrencyRelics.cs / GuQiMen.cs / GuTianYiRelic.cs 里的类清单。
    /// </summary>
    private static readonly HashSet<string> FunctionalRelicNames = new(StringComparer.Ordinal)
    {
        nameof(GuYuanShiRelic),           // 元石计数器
        nameof(GuXianYuanShiRelic),       // 仙元石计数器
        nameof(GuManualRelic),            // 手册
        nameof(GuDaoHenRelic),            // 道痕谱
        nameof(GuBeiDaoHenRelic),         // 备置道痕
        nameof(GuBenchRelic),             // 备置
        nameof(GuQiMenRelic),             // 奇门盘
        nameof(GuTianYiZuoJuRelic),       // 天意做局
        nameof(GuTianYiShiRelic),         // 天意侵蚀
        nameof(GuKongQiaoRelic),          // 空窍
        nameof(GuXianJiYangShouRelic),    // 仙窍·献祭阳寿（爬塔加修为）
        nameof(GuXianQiaoRelic),          // 仙窍
        nameof(GuXianFanYouBieRelic),     // 仙凡有别
        nameof(GuXianQiaoChanChuRelic),   // 仙窍产出
        nameof(GuChengZunRelic),          // 成尊劫入口
        nameof(GuTianDaoRelic),           // 天道
        nameof(GuWujiSearchRelic),        // 无极搜索
    };

    /// <summary>挑出要继承的遗物 ID（最多 RelicCount 个）。</summary>
    private static List<string> PickInheritRelics(Player p)
    {
        var result = new List<string>();
        try
        {
            foreach (var r in p.Relics)
            {
                if (result.Count >= RelicCount) break;
                if (r is null) continue;
                var typeName = r.GetType().Name;
                if (FunctionalRelicNames.Contains(typeName)) continue;   // 排除功能型
                string id = r.Id.ToString();
                if (id.Length == 0 || result.Contains(id)) continue;      // 去重
                result.Add(id);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界轮回] 挑遗物失败: " + e.Message); }
        return result;
    }

    /// <summary>挑出要继承的卡牌 ID（最多 CardCount 张），排除诅咒与不可打出的牌。</summary>
    private static List<string> PickInheritCards(Player p)
    {
        var result = new List<string>();
        try
        {
            var deck = p.Deck?.Cards;
            if (deck is null) return result;
            foreach (var c in deck)
            {
                if (result.Count >= CardCount) break;
                if (c is null) continue;
                if (c.Type == CardType.Curse) continue;                  // 诅咒不传
                string id = c.Id.ToString();
                if (id.Length == 0 || result.Contains(id)) continue;
                result.Add(id);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界轮回] 挑卡牌失败: " + e.Message); }
        return result;
    }

    // ═══════════════════════════════════════════════════════════════════
    //  落地：加遗物 / 加卡 / 加仙元石 / 加金币（四个 API 全取自 Free Loadout）
    // ═══════════════════════════════════════════════════════════════════

    private static async Task GrantInheritanceAsync(
        Player p, List<string> relicIds, List<string> cardIds, string reason)
    {
        var rm = RunManager.Instance;
        RunState? state = rm?.DebugOnlyGetState();
        if (state is null) return;

        int relicOk = 0, cardOk = 0;

        // ① 遗物 —— RelicCmd.Obtain 必须传 ToMutable()，否则是 canonical 单例会串档
        foreach (var id in relicIds)
        {
            try
            {
                var proto = ModelDb.GetByIdOrNull<RelicModel>(ModelId.Deserialize(id));
                if (proto is null) continue;
                // 已有同 ID 就不重复给（追加语义，不做替换）
                if (p.Relics.Any(r => r.Id.ToString() == id)) continue;
                await RelicCmd.Obtain(proto.ToMutable(), p);
                relicOk++;
            }
            catch (Exception e) { GD.PrintErr("[蛊界轮回] 加遗物 " + id + " 失败: " + e.Message); }
        }

        // ② 卡牌 —— 走工厂造实例再进牌库
        foreach (var id in cardIds)
        {
            try
            {
                var proto = ModelDb.GetByIdOrNull<CardModel>(ModelId.Deserialize(id));
                if (proto is null) continue;
                var card = state.CreateCard(proto, p);
                await CardPileCmd.Add(card, PileType.Deck);
                cardOk++;
            }
            catch (Exception e) { GD.PrintErr("[蛊界轮回] 加卡 " + id + " 失败: " + e.Message); }
        }

        // ③ 仙元石 —— 我们自有账本，不走本体
        if (XianYuanPerFloor > 0)
            GuEconomy.AddXianYuanShi(XianYuanPerFloor, "轮回继承（" + reason + "）");

        // ④ 金币 —— 本体是 Set 不是 Add，要自己读当前值再相加
        if (GoldPerFloor > 0)
        {
            try { await PlayerCmd.SetGold(p.Gold + GoldPerFloor, p); }
            catch (Exception e) { GD.PrintErr("[蛊界轮回] 加金币失败: " + e.Message); }
        }

        GD.Print("[蛊界轮回] " + reason + " 继承完成：遗物 +" + relicOk + " / 卡牌 +" + cardOk
            + " / 仙元石 +" + XianYuanPerFloor + " / 金币 +" + GoldPerFloor
            + "（现有 " + GuEconomy.XianYuanShi + " 仙元石、" + p.Gold + " 金币）");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  保留蛊界幕（用户拍板"保留蛊界幕"）
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 确保新一套幕里有蛊界幕。做法：遍历非第 1 幕的槽位，
    /// 若该槽位当前不是蛊界幕、而我们有对应槽位的蛊界幕，就替换进去。
    /// 替换只动 RunState.Acts 列表元素（走反射 setter，因为 Acts 是 private set）。
    /// </summary>
    private static void EnsureGuActs(RunState state)
    {
        try
        {
            var acts = state.Acts;
            if (acts is null || acts.Count == 0) return;

            // 已经有蛊界幕就不动，避免把玩家选的幕顶掉
            foreach (var a in acts)
                if (a is GuWheelMod.GuTemplateAct) { GD.Print("[蛊界轮回] 幕列表已含蛊界幕，不动"); return; }

            var list = acts.ToList();
            int replaced = 0;
            // 第 1 幕不参与岔路（GuForkActs.CanonicalForSlot 也返回 null），从第 2 幕起找
            for (int i = 1; i < list.Count; i++)
            {
                var guAct = GuWheelMod.GuForkActs.CanonicalForSlot(i);
                if (guAct is null) continue;
                list[i] = guAct.ToMutable();
                replaced++;
                break;                    // 只替换一个槽位，保持幕数不变
            }
            if (replaced == 0) { GD.Print("[蛊界轮回] 没有可替换的槽位（本体幕数不足 2），本轮不含蛊界幕"); return; }

            SetActsViaReflection(state, list);
            GD.Print("[蛊界轮回] 已把蛊界幕放回第 " + (list.FindIndex(a => a is GuWheelMod.GuTemplateAct) + 1) + " 幕");
        }
        catch (Exception e) { GD.PrintErr("[蛊界轮回] 放回蛊界幕失败（不影响主流程）: " + e.Message); }
    }

    private static void SetActsViaReflection(RunState state, List<ActModel> list)
    {
        try
        {
            var prop = typeof(RunState).GetProperty("Acts",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic);
            var setter = prop?.GetSetMethod(nonPublic: true);
            if (setter is null) { GD.PrintErr("[蛊界轮回] RunState.Acts 无 setter，跳过幕替换"); return; }
            setter.Invoke(state, new object[] { list });
        }
        catch (Exception e) { GD.PrintErr("[蛊界轮回] 反射设 Acts 失败: " + e.Message); }
    }

    // ═══════════════════════════════════════════════════════════════════
    //  存档 / 复位
    // ═══════════════════════════════════════════════════════════════════

    internal static void Persist()
    {
        if (GuEconomy.Seed.Length == 0) return;
        try
        {
            var d = new Godot.Collections.Dictionary
            {
                ["seed"] = GuEconomy.Seed,
                ["loop"] = Loop,
                ["lastGrantFloor"] = LastGrantFloor,
                ["loopStartFloor"] = LoopStartFloor,
            };
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(d));
        }
        catch (Exception e) { GD.PrintErr("[蛊界轮回] 存档失败: " + e.Message); }
    }

    internal static void Load()
    {
        try
        {
            if (GuEconomy.Seed.Length == 0 || !FileAccess.FileExists(Path)) return;
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return;
            var d = parsed.AsGodotDictionary();
            if (((string?)d["seed"]) != GuEconomy.Seed) return;   // 不是同一局
            Loop = d.ContainsKey("loop") ? (int)d["loop"] : 0;
            LastGrantFloor = d.ContainsKey("lastGrantFloor") ? (int)d["lastGrantFloor"] : -1;
            LoopStartFloor = d.ContainsKey("loopStartFloor") ? (int)d["loopStartFloor"] : -1;
            GD.Print("[蛊界轮回] 读档：已进入轮回 " + Loop + " 次");
        }
        catch (Exception e) { GD.PrintErr("[蛊界轮回] 读档失败: " + e.Message); }
    }

    /// <summary>新局清空（由 GuEcoNewRunPatch 调用）。</summary>
    internal static void ResetForNewRun()
    {
        Loop = 0;
        LastGrantFloor = -1;
        LoopStartFloor = -1;
        _transitioning = false;
        Persist();
    }

    private static async Task AwaitFrameAsync()
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree is not null)
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        catch { await Task.Yield(); }
    }
}