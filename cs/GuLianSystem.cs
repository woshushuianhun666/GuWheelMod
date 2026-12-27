// R197（2026-12-16）「炼蛊」六法核心逻辑（用户需求，逐字口径）：
//   火堆出现「炼蛊」入口，六法＝
//     合炼：两张卡牌融合
//     逆炼：融合的卡牌分解
//     升炼：让卡牌提升一转
//     平炼：一张牌随机变为两种本流派道属的低一转的卡牌
//     残炼：使一张卡牌获得随机附魔
//     炼己：把一个遗物随机换成一个更高稀有的遗物，**或**丢弃一个遗物从三个遗物三选一
//   ★六法全部**不消耗火堆篝火行动次数**（实现见 GuLianRestSiteOption.OnSelect 返回 false，
//     本体 RestSiteSynchronizer.ChooseOption 见 false 即不记次数、不清空选项、火不熄）。
//   同一套六法也从**仙窍福地面板**进入（见 GuLianPanel / GuFuDi.cs 的「炼蛊」按钮）。
//
// 本文件只做逻辑，不画 UI；UI 全在 GuLianPanel.cs。
//
// 纪律：
//   · 随机数一律用本类私有 Random，**绝不碰 RunState.Rng**（RestSiteOption.Generate 注释明确
//     警告调用会推进 RNG 计数器，污染存档随机序列）。
//   · 全链路 try/catch，任何异常只打日志（前缀 [炼蛊]）不外抛——炼化功能不许把游戏弄崩。
//   · 不自作主张加数值限制。
//
// ★R197c（2026-12-16）用户改口径，三条覆盖此前实现：
//   ① 次数：合/逆/升/平/残 各一次、炼己（换／弃）共用一次；**每次进火堆或福地重置**；
//      仍**不消耗**本体休息/锻造次数（OnSelect 返回 false 那条路没动）。见 GuLianQuota。
//   ② 合炼：改成「两张**同名**卡 ⇒ 给留下的那张**添加重放**」，不再合并伤害/格挡等数值
//      （改数值属越权，MergeValues 就此停用）。
//   ③ 升炼：一转变二转、二转变三转……**每张卡都能无限升转，最高九转**；
//      不再要求"库里存在高一转同名卡"，改为给这张实例本身记转数（见 GuCardTurn）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>炼蛊六法的执行入口（静态服务，无状态 UI）。</summary>
internal static class GuLianSystem
{
    private const string Tag = "[炼蛊] ";

    /// <summary>★我方私有随机源，不占本体 RNG 计数器。</summary>
    private static readonly Random Rnd = new Random();

    /// <summary>六法是否可用（设置页总开关）。</summary>
    internal static bool Enabled => GuModSettings.GuLianEnabled;

    // ═══════════════════════════ 合炼 ═══════════════════════════

    /// <summary>九转封顶（用户原话「最高九转」）。</summary>
    internal const int MaxTurn = 9;

    /// <summary>
    /// 合炼（★R197c 新口径）：选两张**同名**卡牌 ⇒ 删掉一只，给留下的那只**添加一层重放**。
    ///   用户原话：「合练两张同名的卡牌会为这张卡牌添加重放」。
    /// ★「重放」不是 CardKeyword，而是 CardModel.BaseReplayCount（public int 可写，
    ///   权威件 CardModel.cs:482；CardFusion 也用同一条路：FusedCard.cs:753／SpecialFusionRecipes.cs:361）。
    /// ★不再合并伤害/格挡等数值（旧 MergeValues 停用）——改数值属越权。
    /// 名字不同 ⇒ 只提示、**不烧配额**。
    /// </summary>
    internal static async Task<string> HeLian(Player p)
    {
        if (!GuLianQuota.Available(GuLianQuota.He)) return Busy("合炼");
        var picked = await PickFromDeck(p, "合炼：选择两张**同名**卡牌", 2, 2);
        if (picked.Count < 2) return "未选择两张卡牌，合炼作罢（未消耗次数）。";

        CardModel a = picked[0], b = picked[1];
        try
        {
            // ① 同名校验：剥掉「N转」前缀后必须完全相等（允许一边带 + 升级尾巴 ⇒ 用 Title 原串先试，再退剥前缀）
            string na = StripTurnPrefix(a.Title ?? a.Id.Entry).Trim();
            string nb = StripTurnPrefix(b.Title ?? b.Id.Entry).Trim();
            if (!string.Equals(na, nb, StringComparison.Ordinal))
            {
                string d = $"「{Title(a)}」与「{Title(b)}」并非同名蛊，合炼不成，原牌未动（未消耗次数）。";
                GD.Print(Tag + d);
                return d;
            }
            // 同名但转数不同 ⇒ 也不算"两张同名"（一转金道伤蛊 ≠ 三转金道伤蛊），免得跨转吞卡
            int ta = TurnOf(a), tb = TurnOf(b);
            if (ta != tb)
            {
                string d2 = $"「{Title(a)}」与「{Title(b)}」同名却不同转（{TurnName(ta)}／{TurnName(tb)}），"
                          + "合炼须两只同转同名，原牌未动（未消耗次数）。";
                GD.Print(Tag + d2);
                return d2;
            }

            // ② 给留下的那只加重放：自身已有层数 ＋ 被吞那只的层数 ＋ 1（"添加重放"至少 +1）
            int before = SafeReplay(a);
            int gain = 1 + Math.Max(0, SafeReplay(b));
            a.BaseReplayCount = before + gain;

            // ③ 删副卡
            await CardPileCmd.RemoveFromDeck(b, false);

            // ④ 记侧账本（逆炼时把被吞那只吐回来；重放层数按同一份账回退一层）
            GuLianLedger.RecordFusion(a, b);
            GuLianQuota.MarkUsed(GuLianQuota.He);

            string msg = $"合炼成功：「{Title(a)}」与「{Title(b)}」同名归一——吞去一只，重放 {before}→{a.BaseReplayCount}（+{gain}）。";
            GD.Print(Tag + msg);
            return msg;
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "合炼失败: " + e.Message);
            return "合炼失败（牌组未受损）：" + e.Message;
        }
    }

    private static int SafeReplay(CardModel c)
    {
        try { return c.BaseReplayCount; } catch { return 0; }
    }

    /// <summary>配额已用尽的统一口径（面板也会同时置灰）。</summary>
    private static string Busy(string name)
        => $"本次「{name}」已炼过，离开火堆或福地后可再炼。";

    /// <summary>
    /// R197c 起**停用**：旧合炼会把伤害/格挡等数值相加，用户改口径后只加重放。
    /// 保留实现不删，以免牵连别处；本文件内已无调用点。
    /// </summary>
    private static int MergeValues(CardModel to, CardModel from)
    {
        int ok = 0;
        string[] keys = { "Damage", "Block", "Heal", "HitCount", "Repeat", "Cards", "Summon" };
        try
        {
            foreach (string k in keys)
            {
                try
                {
                    if (!to.DynamicVars.ContainsKey(k) || !from.DynamicVars.ContainsKey(k)) continue;
                    decimal add = from.DynamicVars[k].BaseValue;
                    if (add == 0m) continue;
                    to.DynamicVars[k].BaseValue = to.DynamicVars[k].BaseValue + add;
                    ok++;
                }
                catch (Exception e) { GD.PrintErr(Tag + "变量 " + k + " 合并跳过: " + e.Message); }
            }
            try { to.DynamicVars.RecalculateForUpgradeOrEnchant(); } catch { }
        }
        catch (Exception e) { GD.PrintErr(Tag + "数值合并中止: " + e.Message); }
        return ok;
    }

    // ═══════════════════════════ 逆炼 ═══════════════════════════

    /// <summary>
    /// 逆炼：选一张牌。若它是合炼产物 ⇒ 移除它、把被吞掉的母卡还回牌组；
    /// 若不是 ⇒ 移除该牌，并从同流派卡里给三张作分解回收（三选一）。
    /// </summary>
    internal static async Task<string> NiLian(Player p)
    {
        if (!GuLianQuota.Available(GuLianQuota.Ni)) return Busy("逆炼");
        var picked = await PickFromDeck(p, "逆炼：选择一张要逆转的卡牌", 1, 1);
        if (picked.Count < 1) return "未选择卡牌，逆炼作罢（未消耗次数）。";
        CardModel target = picked[0];

        try
        {
            CardModel? mother = GuLianLedger.TakeFusion(target);
            if (mother is not null)
            {
                await CardPileCmd.RemoveFromDeck(target, false);
                var back = await AddCardAsync(p, mother);
                if (back is null)
                {
                    await AddCardAsync(p, target);   // 还母卡失败 ⇒ 还原目标，不亏牌
                    return "逆炼失败：母卡「" + Title(mother) + "」无法回到牌组，目标已原样退回（未消耗次数）。";
                }
                // ★不必回退重放：重放加在**子卡**身上，子卡这一步已被移除，
                //   母卡是 canonical 新建实例（重放自然为 0），不会留下白层。
                GuLianQuota.MarkUsed(GuLianQuota.Ni);
                string m = $"逆炼成功：「{Title(target)}」散开，吐回「{Title(mother)}」。";
                GD.Print(Tag + m);
                return m;
            }

            // 非合炼产物 ⇒ 分解回收
            string dao = Dao(target);
            var pool = SameDaoCards(p, dao, GuEconomy.CardTurn(target), exclude: new List<CardModel> { target }, allowAnyTurn: true);
            if (pool.Count == 0) pool = SameDaoCards(p, dao, 0, exclude: new List<CardModel> { target }, allowAnyTurn: true);
            if (pool.Count == 0) return "这张牌没有同流派的蛊可换，逆炼不成，原牌未动（未消耗次数）。";

            var three = PickRandom(pool, 3);
            CardModel win = three[Rnd.Next(three.Count)];
            var inst = await AddCardAsync(p, win);
            if (inst is null) return "回收失败：「" + Title(win) + "」没能入组，原牌未动（未消耗次数）。";
            await CardPileCmd.RemoveFromDeck(target, false);
            GuLianQuota.MarkUsed(GuLianQuota.Ni);
            string s = $"逆炼（分解）：「{Title(target)}」化开，同流派可得「{string.Join("、", three.Select(Title))}」，炉中留下「{Title(win)}」。";
            GD.Print(Tag + s);
            return s;
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "逆炼失败: " + e.Message);
            return "逆炼失败（牌组未受损）：" + e.Message;
        }
    }

    // ═══════════════════════════ 升炼 ═══════════════════════════

    /// <summary>
    /// 升炼（★R197c 新口径）：一转变二转、二转变三转……**最高九转**。
    ///   用户原话：「我们每个卡牌都是可以无限升级无限升转的，最高九转」。
    /// ★实现换了路线：旧写法要"库里存在同名高一转的卡"才换实例，绝大多数卡因此升不动；
    ///   现改为给**这张实例本身**记转数（GuCardTurn 侧表）＋ Postfix get_Title 改写显示前缀。
    ///   不换实例 ⇒ 升级态、附魔、重放、关键字全部原地保留（这正是旧路线丢的东西）。
    /// 已停用 FindNextTurn 换实例那条路。
    /// </summary>
    internal static async Task<string> ShengLian(Player p)
    {
        if (!GuLianQuota.Available(GuLianQuota.Sheng)) return Busy("升炼");
        var picked = await PickFromDeck(p, "升炼：选择一张要提升一转的卡牌", 1, 1);
        if (picked.Count < 1) return "未选择卡牌，升炼作罢（未消耗次数）。";
        CardModel target = picked[0];

        try
        {
            int turn = TurnOf(target);
            if (turn >= MaxTurn)
            {
                string f = $"「{Title(target)}」已是{TurnName(MaxTurn)}，蛊成至极，升炼不成（未消耗次数）。";
                GD.Print(Tag + f);
                return f;
            }

            int now = turn + 1;
            GuCardTurn.Set(target, now);
            GuLianQuota.MarkUsed(GuLianQuota.Sheng);

            string m = $"升炼成功：「{Title(target)}」{TurnName(turn)}→{TurnName(now)}"
                     + (turn == 0 ? "（此牌原无转数，今起算一转）" : "")
                     + $"，现名「{GuCardTurn.ApplyToTitle(target.Title, now)}」（升级态与附魔原样保留）。";
            GD.Print(Tag + m);
            return m;
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "升炼失败: " + e.Message);
            return "升炼失败（牌组未受损）：" + e.Message;
        }
    }

    /// <summary>
    /// 读一张牌当前转数：先看实例覆盖值（升炼加的），再退卡名前缀解析。
    /// ★「一转杀道·杀蛊」名字里的一转是假转数 ⇒ 强制归零。
    /// </summary>
    internal static int TurnOf(CardModel c)
    {
        try
        {
            if (GuShaZhao.IsNonShazhao(c)) return 0;
            return GuEconomy.CardTurn(c);
        }
        catch { return 0; }
    }

    private static string TurnName(int n) => n <= 0 ? "未入转" : GuCardTurn.CnOf(n) + "转";

    /// <summary>
    /// R197c 起**停用**：旧升炼靠"找同名高一转的卡换实例"，导致绝大多数卡升不动。
    /// 现由 GuCardTurn 记实例转数取代。保留实现不删，本文件内已无调用点。
    /// </summary>
    private static CardModel? FindNextTurn(Player p, CardModel target, int turn)
    {
        try
        {
            int want = turn + 1;
            string suffix = StripTurnPrefix(target.Title);
            var pool = DeckAndOwned(p).ToList();

            if (!string.IsNullOrEmpty(suffix))
            {
                var exact = pool.Where(c => !ReferenceEquals(c, target)
                                            && !GuShaZhao.IsNonShazhao(c)
                                            && GuEconomy.CardTurn(c) == want
                                            && StripTurnPrefix(c.Title).Contains(suffix, StringComparison.Ordinal))
                                .ToList();
                if (exact.Count > 0) return exact[0];
            }

            string dao = Dao(target);
            if (!string.IsNullOrEmpty(dao))
            {
                var byDao = DeckAndOwned(p).Where(c => !ReferenceEquals(c, target)
                                                       && !GuShaZhao.IsNonShazhao(c)
                                                       && GuEconomy.CardTurn(c) == want
                                                       && string.Equals(Dao(c), dao, StringComparison.Ordinal))
                                            .ToList();
                if (byDao.Count > 0) return byDao[Rnd.Next(byDao.Count)];
            }
            return null;
        }
        catch (Exception e) { GD.PrintErr(Tag + "寻高转蛊失败: " + e.Message); return null; }
    }

    /// <summary>剥掉卡名开头的中文转数前缀（「三转金道伤蛊」→「金道伤蛊」）。</summary>
    private static string StripTurnPrefix(string? title)
    {
        if (string.IsNullOrEmpty(title)) return "";
        const string cn = "一二三四五六七八九十";
        int i = 0;
        while (i < title.Length && cn.IndexOf(title[i]) >= 0) i++;
        if (i > 0 && i < title.Length && title[i] == '转') return title.Substring(i + 1);
        return title;
    }

    // ═══════════════════════════ 平炼 ═══════════════════════════

    /// <summary>
    /// 平炼：删一张牌，随机变为**两种**本流派道属、低一转的卡牌。
    /// 同流派池不足时少给并如实说明，绝不报错。
    /// </summary>
    internal static async Task<string> PingLian(Player p)
    {
        if (!GuLianQuota.Available(GuLianQuota.Ping)) return Busy("平炼");
        var picked = await PickFromDeck(p, "平炼：选择一张要分摊的卡牌", 1, 1);
        if (picked.Count < 1) return "未选择卡牌，平炼作罢（未消耗次数）。";
        CardModel target = picked[0];

        try
        {
            string dao = Dao(target);
            int turn = TurnOf(target);
            int low = Math.Max(0, turn - 1);

            var pool = SameDaoCards(p, dao, low, exclude: new List<CardModel> { target }, allowAnyTurn: false);
            if (pool.Count == 0) pool = SameDaoCards(p, dao, 0, exclude: new List<CardModel> { target }, allowAnyTurn: true);
            if (pool.Count == 0) return "本流派（" + (string.IsNullOrEmpty(dao) ? "未判出道属" : dao) + "）寻不出低一转的蛊，平炼不成，原牌未动（未消耗次数）。";

            var two = PickRandom(pool, 2);
            var added = new List<CardModel>();
            foreach (var c in two)
            {
                var inst = await AddCardAsync(p, c);
                if (inst is not null) added.Add(inst);
            }
            if (added.Count == 0) return "低一转的蛊没能入组，平炼不成，原牌未动（未消耗次数）。";

            await CardPileCmd.RemoveFromDeck(target, false);
            GuLianQuota.MarkUsed(GuLianQuota.Ping);
            string names = string.Join("、", added.Select(Title));
            string m = $"平炼成功：「{Title(target)}」分摊为「{names}」"
                     + (added.Count < 2 ? "（同流派低一转之蛊不足两只，只落一只）" : "") + "。";
            GD.Print(Tag + m);
            return m;
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "平炼失败: " + e.Message);
            return "平炼失败（牌组未受损）：" + e.Message;
        }
    }

    // ═══════════════════════════ 残炼 ═══════════════════════════

    /// <summary>
    /// 残炼（★R197c 修）：给一张牌挂上一道随机附魔，**同一张牌可叠多道**。
    ///   用户原话：「为什么一张牌不能多重附魔，我们不是实现了多重附魔吗」。
    /// ★真凶：筛池原先用本体 e.CanEnchant(card)，而 EnchantmentModel.CanEnchant
    ///   （权威件 EnchantmentModel.cs:296）里有"这张牌已有附魔就否决"那一条
    ///   ⇒ 卡只要带过一道附魔，整池被清成 0，才报"寻不出一条能淬进的残道"。
    ///   现改走我方 GuMultiEnchant.CanApply（内部 CanApplyType 刻意绕开那条否决）。
    /// </summary>
    internal static async Task<string> CanLian(Player p)
    {
        if (!GuLianQuota.Available(GuLianQuota.Can)) return Busy("残炼");
        var picked = await PickFromDeck(p, "残炼：选择一张要强行淬炼的卡牌", 1, 1);
        if (picked.Count < 1) return "未选择卡牌，残炼作罢（未消耗次数）。";
        CardModel target = picked[0];

        try
        {
            var pool = AllEnchantments().Where(e => GuMultiEnchant.CanApply(e, target)).ToList();
            if (pool.Count == 0) return "寻不出一条能淬进「" + Title(target) + "」的残道，残炼不成，原牌未动（未消耗次数）。";

            // 优先挑还没淬过的残道；全淬过了就叠层（同种只占一条，靠层数累加）
            var have = new HashSet<string>(GuMultiEnchant.All(target).Select(x => x.Id.Entry), StringComparer.Ordinal);
            var fresh = pool.Where(e => !have.Contains(e.Id.Entry)).ToList();
            var drawFrom = fresh.Count > 0 ? fresh : pool;
            EnchantmentModel pick = drawFrom[Rnd.Next(drawFrom.Count)];

            EnchantmentModel? got = GuMultiEnchant.Add(target, pick, 1);
            if (got is null) return "残道未能落进「" + Title(target) + "」，残炼不成，原牌未动（未消耗次数）。";

            GuLianQuota.MarkUsed(GuLianQuota.Can);
            string name = SafeTitle(pick);
            string m = $"残炼成功：「{Title(target)}」得残道「{name}」（现存 {GuMultiEnchant.Count(target)} 道附魔）。";
            GD.Print(Tag + m);
            return m;
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "残炼失败: " + e.Message);
            return "残炼失败（牌组未受损）：" + e.Message;
        }
    }

    /// <summary>
    /// 附魔炼（R518）：定向淬「附魔·」16 种之一，优先挑牌组里还没有的那种，
    /// 用来把「舞台剧」的 16 种条件一点点凑齐（残炼是 38 池随机，几乎凑不齐）。
    /// 与残炼分账：本方法消耗自己的「附魔炼」配额（每次进炉一次）。
    /// </summary>
    internal static async Task<string> NkLian(Player p)
    {
        if (!GuLianQuota.Available(GuLianQuota.Nk)) return Busy("附魔炼");
        var picked = await PickFromDeck(p, "附魔炼：选择一张要淬上「附魔·」的卡牌", 1, 1);
        if (picked.Count < 1) return "未选择卡牌，附魔炼作罢（未消耗次数）。";
        CardModel target = picked[0];

        try
        {
            var deckTypes = new HashSet<Type>();
            try
            {
                foreach (var c in ((PileType)6).GetPile(p).Cards)
                {
                    var e = c.Enchantment;
                    if (e is not null) deckTypes.Add(e.GetType());
                }
            }
            catch { }

            var pool = GuNkEnchantRegistry.All()
                .Where(e => SafeCanApply(e, target) && !GuMultiEnchant.AlreadyHas(target, e.GetType()))
                .ToList();
            if (pool.Count == 0)
                return "「" + Title(target) + "」已带满能淬的附魔，附魔炼不成，原牌未动（未消耗次数）。";

            // 优先未得：先挑牌组里还没出现的 16 种；全齐了就随便叠（叠层只加层数）
            var fresh = pool.Where(e => !deckTypes.Contains(e.GetType())).ToList();
            var drawFrom = fresh.Count > 0 ? fresh : pool;
            EnchantmentModel pick = drawFrom[Rnd.Next(drawFrom.Count)];

            EnchantmentModel? got = GuMultiEnchant.Add(target, pick, 1);
            if (got is null) return "附魔未能落进「" + Title(target) + "」，原牌未动（未消耗次数）。";

            GuLianQuota.MarkUsed(GuLianQuota.Nk);
            string name = SafeTitle(pick);
            int gotCount = deckTypes.Count + (deckTypes.Contains(pick.GetType()) ? 0 : 1);
            string m = $"附魔炼成功：「{Title(target)}」得「{name}」"
                     + $"（牌组现有附魔种类 {(gotCount >= 16 ? 16 : gotCount)}/16）"
                     + (GuMultiEnchant.Count(target) > 1 ? $"，此牌现共 {GuMultiEnchant.Count(target)} 道附魔" : "") + "。";
            GD.Print(Tag + m);
            return m;
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "附魔炼失败: " + e.Message);
            return "附魔炼失败（牌组未受损）：" + e.Message;
        }
    }

    /// <summary>
    /// 全库附魔（canonical 实例）。
    /// ★用 AllAbstractModelSubtypes ＋ GetByIdOrNull 自己筛，
    ///   不用 ModelDb.DebugEnchantments —— 那份含测试 mock，取实例会抛 ModelNotFoundException。
    /// </summary>
    private static List<EnchantmentModel> AllEnchantments()
    {
        var list = new List<EnchantmentModel>();
        try
        {
            foreach (Type t in ModelDb.AllAbstractModelSubtypes)
            {
                try
                {
                    if (t is null || !t.IsSubclassOf(typeof(EnchantmentModel))) continue;
                    string tn = t.Name;
                    if (tn.Contains("Mock", StringComparison.OrdinalIgnoreCase)
                        || tn.Contains("Test", StringComparison.OrdinalIgnoreCase)
                        || tn.Contains("Deprecated", StringComparison.OrdinalIgnoreCase)) continue;
                    EnchantmentModel? m = ModelDb.GetByIdOrNull<EnchantmentModel>(ModelDb.GetId(t));
                    if (m is not null) list.Add(m);
                }
                catch { }
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + "枚举附魔失败: " + e.Message); }
        return list;
    }

    private static bool SafeCanEnchant(EnchantmentModel e, CardModel card)
    {
        try { return e.CanEnchant(card); } catch { return false; }
    }

    /// <summary>一牌多附魔口径的可附判定（绕开本体「已有附魔即否决」）。</summary>
    private static bool SafeCanApply(EnchantmentModel e, CardModel card)
    {
        try { return GuMultiEnchant.CanApply(e, card); } catch { return false; }
    }

    // ═══════════════════════════ 炼己（两种）═══════════════════════════

    /// <summary>
    /// 炼己·换：选一个遗物，随机换成一个**更高稀有度**的遗物（原地替换，保留栏位次序）。
    /// 上探到 Rare 仍无货 ⇒ 如实提示不动。
    /// </summary>
    internal static async Task<string> LianJiHuan(Player p)
    {
        if (!GuLianQuota.Available(GuLianQuota.Ji)) return Busy("炼己");
        RelicModel? old = await PickRelic(p, "炼己：选择一只要炼去的遗物");
        if (old is null) return "未选择遗物，炼己作罢（未消耗次数）。";

        try
        {
            RelicRarity from = old.Rarity;
            int start = (int)from + 1;
            int cap = (int)RelicRarity.Rare;

            for (int r = start; r <= cap; r++)
            {
                var rarity = (RelicRarity)r;
                var cand = PickRelicCandidate(p, rarity);
                if (cand is null) continue;

                var inst = cand.ToMutable();
                RelicModel? got = await RelicCmd.Replace(old, inst);
                if (got is null) continue;

                GuLianQuota.MarkUsed(GuLianQuota.Ji);
                string m = $"炼己（换）：「{SafeTitle(old)}」({RarName(from)}) 炼作「{SafeTitle(cand)}」({RarName(rarity)})。";
                GD.Print(Tag + m);
                return m;
            }
            return $"「{SafeTitle(old)}」已炼无可炼：查不到比它更高稀有度（至稀有）可换的遗物，原物未动（未消耗次数）。";
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "炼己（换）失败: " + e.Message);
            return "炼己（换）失败（原遗物未动）：" + e.Message;
        }
    }

    /// <summary>炼己·弃：丢弃一个遗物，然后从三只遗物里三选一。</summary>
    internal static async Task<string> LianJiQi(Player p)
    {
        if (!GuLianQuota.Available(GuLianQuota.Ji)) return Busy("炼己");
        RelicModel? old = await PickRelic(p, "炼己：选择一只要熔去的神物");
        if (old is null) return "未选择神物，炼己作罢（未消耗次数）。";

        try
        {
            var three = new List<RelicModel>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (RelicRarity r in new[] { RelicRarity.Common, RelicRarity.Uncommon, RelicRarity.Rare,
                                              RelicRarity.Uncommon, RelicRarity.Rare, RelicRarity.Common })
            {
                if (three.Count >= 3) break;
                var c = PickRelicCandidate(p, r, three);
                if (c is not null && used.Add(c.Id.Entry)) three.Add(c);
            }
            if (three.Count == 0) return "熔炉里寻不出可换的神物，炼己（弃）不成，原物未动。";

            // ★用户原话「丢弃自己的一个遗物从三个遗物三选一」⇒ 由玩家亲手挑，不是随机给。
            //   选定了才动手；取消 ⇒ 原遗物一根毛都不掉。
            RelicModel? win = await GuLianRelicPick.Ask(
                "炉中跳出 " + three.Count + " 只神物，挑一只留下（取消＝什么都不炼）", three);
            if (win is null) return "未作出选择，炼己（弃）作罢，原物未动。";

            var inst = win.ToMutable();
            await RelicCmd.Remove(old);
            await RelicCmd.Obtain(inst, p);
            GuLianQuota.MarkUsed(GuLianQuota.Ji);
            string m = $"炼己（弃）：熔去「{SafeTitle(old)}」，从 {three.Count} 只神物中留下「{SafeTitle(win)}」({RarName(win.Rarity)})。";
            GD.Print(Tag + m);
            return m;
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "炼己（弃）失败: " + e.Message);
            return "炼己（弃）失败：" + e.Message;
        }
    }

    /// <summary>
    /// 按稀有度挑一只可用遗物。
    /// ★故意**不**走 RelicFactory.PullNextRelicFromFront：那条路一是会把候选永久从抽取袋删掉
    ///   （三选一只用得上一只，另两只就废了），二是空袋时它返回 FallbackRelic（ Circlet ）而非 null，
    ///   会让"无货"变成"塞一只小铜圈"。这里直接从 ModelDb.AllRelics 自己筛 ＋ 私有随机。
    /// </summary>
    private static RelicModel? PickRelicCandidate(Player p, RelicRarity rarity, List<RelicModel>? alsoExclude = null)
    {
        try
        {
            var owned = new HashSet<string>(p.Relics.Where(x => x is not null).Select(x => x.Id.Entry), StringComparer.Ordinal);
            foreach (var r in (alsoExclude ?? new List<RelicModel>()).Where(x => x is not null).Select(x => x.Id.Entry))
                owned.Add(r);

            var pool = new List<RelicModel>();
            foreach (RelicModel r in ModelDb.AllRelics)
            {
                try
                {
                    if (r is null) continue;
                    if (r.Rarity != rarity) continue;
                    if (owned.Contains(r.Id.Entry)) continue;
                    if (r.IsMelted) continue;
                    if (!r.IsAllowed(p.RunState)) continue;
                    pool.Add(r);
                }
                catch { }
            }
            if (pool.Count == 0) return null;
            return pool[Rnd.Next(pool.Count)];
        }
        catch (Exception e) { GD.PrintErr(Tag + "挑遗物失败: " + e.Message); return null; }
    }

    // ═══════════════════════════ 公共底座 ═══════════════════════════

    /// <summary>
    /// 从牌组选牌。★R197-b 改为**我方自绘面板** GuLianCardPick，不再走本体
    /// CardSelectCmd.FromDeckGeneric。
    /// 原因（实机 godot.log 第 16670/16695 行实证）：本体选牌屏建 NCardGrid 时会渲染每张卡的升级态，
    /// 同场若装了 CardFusion，其 FusedCard.OnUpgrade() 命中 0.115 已改签名的 UpgradeInternal()
    /// ⇒ MissingMethodException 被本体吞掉 ⇒ 选牌屏 TaskCompletionSource 永不完成
    /// ⇒ 我方 await 永久挂起 ⇒ 面板卡成「上一炉还没炼完」。
    /// 自绘面板不 Push 本体 overlay ⇒ 不触发该炸点，且点击即时返回（用户要求「立刻生效」）。
    /// </summary>
    private static async Task<List<CardModel>> PickFromDeck(Player p, string promptHint, int min, int max)
    {
        try
        {
            if (p?.Deck?.Cards is null || p.Deck.Cards.Count == 0) { GD.Print(Tag + "牌组是空的"); return new List<CardModel>(); }
            var deck = p.Deck.Cards.Where(c => c is not null).ToList();
            if (deck.Count == 0) return new List<CardModel>();

            string prompt = string.IsNullOrEmpty(promptHint) ? "选择要炼的卡牌" : promptHint;
            var list = await GuLianCardPick.Ask(prompt, deck, min, max) ?? new List<CardModel>();
            list = list.Where(c => c is not null).ToList();
            if (list.Count == 0) GD.Print(Tag + "未选择卡牌（" + promptHint + "）");
            return list;
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "选牌器失败: " + e.Message);
            return new List<CardModel>();
        }
    }

    /// <summary>
    /// 从牌组挑一只遗物（多选一）。本体在非战斗处没有遗物选择器 ⇒ 用我方自绘面板。
    /// </summary>
    private static Task<RelicModel?> PickRelic(Player p, string prompt)
    {
        try
        {
            var owned = p?.Relics?.Where(x => x is not null).ToList() ?? new List<RelicModel>();
            if (owned.Count == 0) { GD.Print(Tag + "身上没有遗物"); return Task.FromResult<RelicModel?>(null); }
            return GuLianRelicPick.Ask(prompt, owned);
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "遗物选择面板失败: " + e.Message);
            return Task.FromResult<RelicModel?>(null);
        }
    }

    /// <summary>
    /// 造实例并入组。★照我方已跑通的 GuXianLottery.AddCardToDeckAsync：
    ///   canonical 不能直接进牌组（CardPileCmd.Add 要求 owner 非空），
    ///   必须 p.RunState.CreateCard(canonical, p) 造带 owner 的可变实例。
    /// </summary>
    private static async Task<CardModel?> AddCardAsync(Player p, CardModel canonical)
    {
        try
        {
            var inst = p.RunState.CreateCard(canonical, p);
            var res = await CardPileCmd.Add(inst, PileType.Deck);
            return res.success ? inst : null;
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "入组失败 " + SafeTitle(canonical) + ": " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 玩家牌组 ＋ 本角色卡池（去重由调用处按 Entry 处理）。
    /// ★不能用 yield return 包 try/catch（CS1626：迭代器含 catch 时不许 yield）
    ///   ⇒ 改成先落 List 再返回。
    /// </summary>
    private static List<CardModel> DeckAndOwned(Player p)
    {
        var list = new List<CardModel>();
        try { foreach (var c in p?.Deck?.Cards ?? new List<CardModel>()) if (c is not null) list.Add(c); }
        catch (Exception e) { GD.PrintErr(Tag + "读牌组失败: " + e.Message); }
        try
        {
            foreach (var c in p?.Character?.CardPool?.AllCards ?? Enumerable.Empty<CardModel>())
                if (c is not null) list.Add(c);
        }
        catch (Exception e) { GD.PrintErr(Tag + "读角色卡池失败: " + e.Message); }
        return list;
    }

    /// <summary>取道属。★必须走 GuDaoHen.SchoolOf（内部走 DaoAutoMap.Peek，绝不触发建表，防递归死循环）。</summary>
    private static string Dao(CardModel c)
    {
        try { return GuDaoHen.SchoolOf(c) ?? ""; } catch { return ""; }
    }

    /// <summary>同流派候选（按 Entry 去重，排除指定卡）。allowAnyTurn=true 时不卡转数。</summary>
    private static List<CardModel> SameDaoCards(Player p, string dao, int turn, List<CardModel> exclude, bool allowAnyTurn)
    {
        var outList = new List<CardModel>();
        if (string.IsNullOrEmpty(dao)) return outList;
        try
        {
            var ex = new HashSet<string>(exclude.Where(c => c is not null).Select(c => c.Id.Entry), StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (CardModel c in DeckAndOwned(p))
            {
                try
                {
                    if (c is null) continue;
                    if (GuShaZhao.IsNonShazhao(c)) continue;
                    if (ex.Contains(c.Id.Entry)) continue;
                    if (!seen.Add(c.Id.Entry)) continue;
                    if (!string.Equals(Dao(c), dao, StringComparison.Ordinal)) continue;
                    if (!allowAnyTurn && GuEconomy.CardTurn(c) != turn) continue;
                    outList.Add(c);
                }
                catch { }
            }
            // 牌组/角色池里没有 ⇒ 从全库补（含本体与其他模组卡，判得到道属即认）
            if (outList.Count == 0)
            {
                seen.Clear();
                foreach (CardModel c in ModelDb.AllCards)
                {
                    try
                    {
                        if (c is null) continue;
                        if (GuShaZhao.IsNonShazhao(c)) continue;
                        if (ex.Contains(c.Id.Entry)) continue;
                        if (!seen.Add(c.Id.Entry)) continue;
                        if (!string.Equals(Dao(c), dao, StringComparison.Ordinal)) continue;
                        if (!allowAnyTurn && GuEconomy.CardTurn(c) != turn) continue;
                        outList.Add(c);
                    }
                    catch { }
                }
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + "同流派检索失败: " + e.Message); }
        return outList;
    }

    /// <summary>随机取 n 张（不重复）。</summary>
    private static List<CardModel> PickRandom(List<CardModel> pool, int n)
    {
        var res = new List<CardModel>();
        if (pool.Count == 0) return res;
        var idx = Enumerable.Range(0, pool.Count).ToList();
        for (int i = idx.Count - 1; i > 0; i--)
        {
            int j = Rnd.Next(i + 1);
            (idx[i], idx[j]) = (idx[j], idx[i]);
        }
        for (int i = 0; i < Math.Min(n, idx.Count); i++) res.Add(pool[idx[i]]);
        return res;
    }

    private static string Title(CardModel c)
    {
        try { return c.Title ?? c.Id.Entry; } catch { return "?"; }
    }

    private static string SafeTitle(AbstractModel m)
    {
        try
        {
            if (m is CardModel cm) return cm.Title ?? m.Id.Entry;
            return m.GetType().Name;
        }
        catch { return "?"; }
    }

    private static string SafeTitle(RelicModel r)
    {
        try { return r.Title.GetFormattedText(); } catch { return r.Id.Entry; }
    }

    private static string RarName(RelicRarity r) => r switch
    {
        RelicRarity.None => "无",
        RelicRarity.Starter => "初始",
        RelicRarity.Common => "普通",
        RelicRarity.Uncommon => "罕见",
        RelicRarity.Rare => "稀有",
        RelicRarity.Shop => "商店",
        RelicRarity.Event => "奇遇",
        RelicRarity.Ancient => "远古",
        _ => r.ToString(),
    };
}

/// <summary>
/// 合炼侧账本（user://gu_lian.json）。
/// ★为什么要有这一层：本体无卡实例 GUID（已核 CardModel/AbstractModel 零 Guid），
///   合炼后"哪张牌吞掉了哪张"这件事在引擎里根本没有地方存，
///   只能我方按 卡Entry + 入组楼层 记侧账；读档后按 Entry 认，同 Entry 多张时按 FIFO 认一只。
///   跨场/跨存档可能错位，但不会崩、不会凭空造牌（取一次即销账）。
/// </summary>
internal static class GuLianLedger
{
    private const string Path = "user://gu_lian.json";
    private const string Tag = "[炼蛊·账] ";

    /// <summary>childEntry → 被吞母卡 Entry 队列。</summary>
    private static Dictionary<string, List<string>> Map = new(StringComparer.Ordinal);
    private static bool _loaded;

    private static void Ensure()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!FileAccess.FileExists(Path)) return;
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return;
            foreach (var kv in parsed.AsGodotDictionary())
            {
                if (kv.Value.VariantType != Variant.Type.Array) continue;
                var list = new List<string>();
                foreach (var v in kv.Value.AsGodotArray())
                    if (v.VariantType == Variant.Type.String) list.Add(((string)v).Trim());
                Map[(string)kv.Key] = list;
            }
            GD.Print(Tag + "已读 " + Map.Count + " 条合炼记录");
        }
        catch (Exception e) { GD.PrintErr(Tag + "读取失败（当无记录处理）: " + e.Message); }
    }

    private static void Save()
    {
        try
        {
            var dict = new Godot.Collections.Dictionary();
            foreach (var kv in Map)
            {
                var arr = new Godot.Collections.Array();
                foreach (string s in kv.Value) arr.Add(s);
                dict[kv.Key] = arr;
            }
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Write);
            if (f is null) { GD.PrintErr(Tag + "无法写入"); return; }
            f.StoreString(Json.Stringify(dict, "  "));
        }
        catch (Exception e) { GD.PrintErr(Tag + "保存失败: " + e.Message); }
    }

    /// <summary>记一次合炼：child 吞掉了 mother。</summary>
    internal static void RecordFusion(CardModel child, CardModel mother)
    {
        try
        {
            Ensure();
            string k = child.Id.Entry;
            if (!Map.TryGetValue(k, out var list)) { list = new List<string>(); Map[k] = list; }
            list.Add(mother.Id.Entry);
            Save();
            GD.Print(Tag + k + " ← " + mother.Id.Entry);
        }
        catch (Exception e) { GD.PrintErr(Tag + "记账失败: " + e.Message); }
    }

    /// <summary>取一次逆炼：这张 child 此前吞掉的母卡（销账）。没有返回 null。</summary>
    internal static CardModel? TakeFusion(CardModel child)
    {
        try
        {
            Ensure();
            string k = child.Id.Entry;
            if (!Map.TryGetValue(k, out var list) || list.Count == 0) return null;
            string motherEntry = list[list.Count - 1];
            list.RemoveAt(list.Count - 1);
            if (list.Count == 0) Map.Remove(k);
            Save();

            var canonical = ModelDb.AllCards.FirstOrDefault(c =>
                c is not null && string.Equals(c.Id.Entry, motherEntry, StringComparison.OrdinalIgnoreCase));
            GD.Print(Tag + (canonical is null ? "账上有但库里查不到 " + motherEntry : "逆炼还 " + motherEntry));
            return canonical;
        }
        catch (Exception e) { GD.PrintErr(Tag + "销账失败: " + e.Message); return null; }
    }
}
