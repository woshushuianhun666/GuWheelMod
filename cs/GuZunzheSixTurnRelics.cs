// 两件尊者六转稀有遗物（2026-12-19 R525 按用户定稿描述重做战斗被动）。
//
// 归属与机制：
//   · 星宿仙尊·念意情（复刻武诸葛「青石」，我方口径）：
//       - 每打出一张智道/星道攻击牌 → 念 +3；每打出一张智道/星道技能牌 → 意 +3。
//         念/意均为可见化计数 BUFF（GuNianPower / GuYiPower，参照方源 Nian/YiPower）。
//       - 每打出 4 张牌 → 己方全部牌各附一种随机可用附魔（复用仙窍抽奖附魔选品通路：
//         ModelDb.DebugEnchantments + CanEnchantCardType + GuMultiEnchant.Add）。
//       - 智道/星道道痕每次获取时数量翻倍（道痕翻倍闸口，见 GuZunzheSixTurnDaoHen）。
//   · 盗天魔尊·成双入对（复刻魏董卓「犷勇」，我方口径）：
//       - 每打出一张牌：弃 1 张手牌、抽 2 张、最大生命上限 +6 并回 6 点生命，再失去 1 点生命 ×6；
//         并从敌人身上偷取首个优先级内正面 BUFF 的全部层数归己（自身未持有同类本轮不复制）。
//       - 宇道/偷道道痕每次获取时数量翻倍（同一翻倍闸口）。
//
// 发放条件（不变）：选对应角色、修为 ≥ 六转（或持有六转仙窍）后由代码自动发放。
//
// ── 本轮落地边界（诚实分级，勿越界当成已生效）──
//   · 念/意专属图标暂用同体系占位（gu_nian_power.png / gu_yi_power.png），专属美术待补。
//   · 念/意阈值转化（念→抽牌、意→能量）方源另有联动，本轮未移植，仅做计数显示。
//   · 全部通路未实机验证；编译过 ≠ 生效。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

// ══════════════════════════════════════════════════════════════
//  模型类
// ══════════════════════════════════════════════════════════════

/// <summary>星宿仙尊·念意情（复刻青石）。稀有遗物，星宿仙尊六转后自动发放。</summary>
public sealed class GuXingXiuNianYiQingRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    // ★图标待补专属素材；暂用既有占位图，缺图走本体占位。
    protected override string IconBaseName => "gujie_sz_154_relic";
}

/// <summary>盗天魔尊·成双入对（复刻犷勇）。稀有遗物，盗天魔尊六转后自动发放。</summary>
public sealed class GuDaoTianChengShuangRuDuiRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => false;
    // ★图标待补专属素材；暂用既有占位图，缺图走本体占位。
    protected override string IconBaseName => "gujie_sz_154_relic";
}

// ══════════════════════════════════════════════════════════════
//  角色判定（跨 assembly，类型名 + Id 双判，参照 GuShiXingAttach）
// ══════════════════════════════════════════════════════════════

internal static class GuZunzheSixTurnChars
{
    private const string XingXiuCharType = "XingxiuXianZunCharacter";
    private const string XingXiuCharId = "xingxiu_xian_zun";
    private const string DaoTianCharType = "DaotianMoZunCharacter";
    private const string DaoTianCharId = "daotian_mo_zun";

    internal static bool IsXingXiu(Player? p) => Match(p, XingXiuCharType, XingXiuCharId);
    internal static bool IsDaoTian(Player? p) => Match(p, DaoTianCharType, DaoTianCharId);

    private static bool Match(Player? p, string typeName, string entry)
    {
        if (p?.Character is null) return false;
        try
        {
            if (string.Equals(p.Character.GetType().Name, typeName, StringComparison.OrdinalIgnoreCase)) return true;
            string id = "";
            try { id = p.Character.Id.Entry ?? ""; } catch { }
            return id.Contains(entry, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}

// ══════════════════════════════════════════════════════════════
//  六转发放桥（幂等；由 GuProgress.Check 驱动）
// ══════════════════════════════════════════════════════════════

internal static class GuZunzheSixTurnGrant
{
    private static MethodInfo? _relicMethod;
    private static readonly Dictionary<Type, MethodInfo> _genericCache = new();

    /// <summary>六转后按角色自动发放对应遗物；已持有则跳过。</summary>
    internal static void Ensure(Player? p)
    {
        try
        {
            if (p?.Relics is null) return;
            // GuEconomy.Rank 已对账链遗物/旧仙窍（见 GuProgress.Check），Rank ≥ 6 即覆盖「六转或有六转仙窍」。
            if (GuEconomy.Rank < 6) return;

            Type? target = null;
            if (GuZunzheSixTurnChars.IsXingXiu(p)) target = typeof(GuXingXiuNianYiQingRelic);
            else if (GuZunzheSixTurnChars.IsDaoTian(p)) target = typeof(GuDaoTianChengShuangRuDuiRelic);
            if (target is null) return;

            foreach (var r in p.Relics)
                if (r?.GetType() == target) return;   // 幂等

            var model = RelicPrototype(target);
            if (model is null) return;
            _ = RelicCmd.Obtain(model, p);
            string relicName = GuZunzheSixTurnChars.IsXingXiu(p)
                ? "星宿仙尊·念意情" : "盗天魔尊·成双入对";
            GD.Print("[尊者六转遗物] " + relicName + " 已授予（当前 " + GuEconomy.Rank + " 转）");
        }
        catch (Exception e) { GD.PrintErr("[尊者六转遗物] 发放失败: " + e.Message); }
    }

    /// <summary>按 CLR 类型取 ModelDb 原型（反射调泛型 ModelDb.Relic&lt;T&gt;()，参照 GuRelicStartingPatch）。</summary>
    private static RelicModel RelicPrototype(Type t)
    {
        if (_relicMethod is null)
        {
            _relicMethod = typeof(ModelDb)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(x => x.Name == "Relic" && x.IsGenericMethodDefinition && x.GetParameters().Length == 0)
                ?? throw new InvalidOperationException("找不到 ModelDb.Relic<T>()");
        }
        if (!_genericCache.TryGetValue(t, out var gm))
        {
            gm = _relicMethod.MakeGenericMethod(t);
            _genericCache[t] = gm;
        }
        return (RelicModel)gm.Invoke(null, null)!;
    }
}

// ══════════════════════════════════════════════════════════════
//  道痕翻倍闸口（GuDaoHen.Add 入口调用）
// ══════════════════════════════════════════════════════════════

internal static class GuZunzheSixTurnDaoHen
{
    /// <summary>持有对应尊者遗物时，指定道的道痕获取量翻倍；否则原值返回。</summary>
    internal static int DoubleIfBounded(string school, int n)
    {
        try
        {
            var rm = RunManager.Instance;
            var p = rm is not null && rm.IsInProgress
                ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (p is null) return n;

            bool bounded =
                Has(p, typeof(GuXingXiuNianYiQingRelic)) && (school == "智道" || school == "星道")
                || Has(p, typeof(GuDaoTianChengShuangRuDuiRelic)) && (school == "宇道" || school == "偷道");

            if (bounded)
            {
                GD.Print("[尊者遗物] " + school + " 道痕翻倍 → +" + (n * 2));
                return n * 2;
            }
            return n;
        }
        catch { return n; }
    }

    /// <summary>持有判定（类型精确匹配、未熔化）。</summary>
    internal static bool Has(Player? p, Type t)
    {
        if (p?.Relics is null) return false;
        foreach (var r in p.Relics)
            if (r is not null && !r.IsMelted && r.GetType() == t) return true;
        return false;
    }
}

// ══════════════════════════════════════════════════════════════
//  念意情战斗被动：智/星道攻击 +3 念、技能 +3 意；每 4 牌己方全部牌随机附魔
//  附魔永久挂在牌组上，且一牌可重复叠加多种附魔（GuMultiEnchant 侧表支持）。
// ══════════════════════════════════════════════════════════════

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuNianYiQingPatch
{
    // 出牌计数（只计首段打出，防自动/重放自喂）。
    private static int _plays;

    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try
        {
            var p = cardPlay?.Player;
            if (p is null || !LocalContext.IsMe(p)) return;
            if (!GuZunzheSixTurnDaoHen.Has(p, typeof(GuXingXiuNianYiQingRelic))) return;
            var card = cardPlay.Card;
            if (card is null) return;
            _ = RunAsync(p, card, cardPlay);
        }
        catch (Exception e) { GD.PrintErr("[念意情] 出牌分派失败: " + e.Message); }
    }

    private static async Task RunAsync(Player p, CardModel card, CardPlay cardPlay)
    {
        var ctx = new ThrowingPlayerChoiceContext();
        var self = p.Creature;
        if (self is null || self.IsDead) return;

        string? school = GuDaoHen.SchoolOf(card);
        bool isZhiXing = school == "智道" || school == "星道";
        if (isZhiXing)
        {
            if (card.Type == CardType.Attack)
                await PowerCmd.Apply<GuNianPower>(ctx, self, 3m, self, card, false);
            else if (card.Type == CardType.Skill)
                await PowerCmd.Apply<GuYiPower>(ctx, self, 3m, self, card, false);
        }

        // 计数器只认首段打出（自动/重放本身不再喂计数，否则指数自放大）。
        if (!cardPlay.IsFirstInSeries) return;
        _plays++;
        if (_plays % 4 != 0) return;

        int hit = await ApplyRandomEnchantsAsync(ctx, p, self);
        decimal nian = self.GetPower<GuNianPower>()?.Amount ?? 0m;
        decimal yi = self.GetPower<GuYiPower>()?.Amount ?? 0m;
        decimal qing = self.GetPower<GuQingPower>()?.Amount ?? 0m;
        GD.Print("[念意情] 已打出 " + _plays + " 张 → " + hit + " 张牌随机附魔（念 " + nian + " / 意 " + yi + " / 情 " + qing + "）");
    }

    /// <summary>给己方全部牌各附一种随机可用附魔；附魔永久挂牌组，一牌可叠加多种。</summary>
    private static async Task<int> ApplyRandomEnchantsAsync(PlayerChoiceContext ctx, Player p, Creature self)
    {
        int hit = 0;
        var all = p.PlayerCombatState?.AllCards;
        if (all is null) return 0;

        var pool = BuildEnchantPool();
        if (pool.Count == 0) return 0;

        foreach (var c in all.ToList())
        {
            if (c is null || !ReferenceEquals(c.Owner, self)) continue;
            var avail = pool.Where(e => EnchantUsable(e, c)).ToList();
            if (avail.Count == 0) continue;
            var pick = avail[GuXianLottery.Rnd(p, avail.Count)];
            try
            {
                if (GuMultiEnchant.Add(c, pick, 1) is not null) hit++;
            }
            catch (Exception ex) { GD.PrintErr("[念意情] 附魔失败: " + ex.Message); }
        }
        await Task.CompletedTask;
        return hit;
    }

    private static List<EnchantmentModel> BuildEnchantPool()
    {
        var pool = new List<EnchantmentModel>();
        try
        {
            foreach (var e in ModelDb.DebugEnchantments)
                if (e is not null && !e.IsMock && e.Id.Entry != "DEPRECATED_ENCHANTMENT")
                    pool.Add(e);
        }
        catch { }
        return pool;
    }

    private static bool EnchantUsable(EnchantmentModel e, CardModel c)
    {
        try
        {
            if (!e.CanEnchantCardType(c.Type)) return false;
            // 同类附魔不重复抽，避免一张牌反复抽到同一种；不同种可叠加。
            if (GuMultiEnchant.AlreadyHas(c, e.GetType())) return false;
            return true;
        }
        catch { return false; }
    }
}

// ══════════════════════════════════════════════════════════════
//  成双入对战斗被动：弃1抽2、上限+6回6、失1血×6、偷全层 BUFF
// ══════════════════════════════════════════════════════════════

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuChengShuangRuDuiPatch
{
    /// <summary>偷取优先级（非升级态排除 Ritual/HardToKill/Slippery/HardenedShell，对方口径）。</summary>
    private static readonly Type[] StealPriority =
    {
        typeof(StrengthPower), typeof(DexterityPower), typeof(FocusPower), typeof(VigorPower),
        typeof(DoubleDamagePower), typeof(ArtifactPower), typeof(BufferPower), typeof(IntangiblePower),
        typeof(PlatingPower), typeof(ThornsPower), typeof(RegenPower), typeof(BarricadePower),
    };

    [HarmonyPostfix]
    private static void AfterCardPlayed(CardPlay cardPlay)
    {
        try
        {
            var p = cardPlay?.Player;
            if (p is null || !LocalContext.IsMe(p)) return;
            if (!GuZunzheSixTurnDaoHen.Has(p, typeof(GuDaoTianChengShuangRuDuiRelic))) return;
            _ = RunAsync(p);
        }
        catch (Exception e) { GD.PrintErr("[成双入对] 出牌分派失败: " + e.Message); }
    }

    private static async Task RunAsync(Player p)
    {
        var ctx = new ThrowingPlayerChoiceContext();
        var self = p.Creature;
        if (self is null || self.IsDead) return;

        // ① 弃 1 张手牌（#遗物留白补齐：由玩家自选，不再无脑弃第一张；无手牌则跳过）
        try
        {
            var hand = p.PlayerCombatState?.Hand?.Cards;
            if (hand is not null && hand.Count > 0)
            {
                var picked = await CardSelectCmd.FromHand(
                    ctx, p,
                    new CardSelectorPrefs(CardSelectorPrefs.DiscardSelectionPrompt, 1),
                    null,
                    ModelDb.Relic<GuDaoTianChengShuangRuDuiRelic>());
                var list = picked?.ToList() ?? new List<CardModel>();
                if (list.Count > 0)
                    await CardCmd.Discard(ctx, list);
            }
        }
        catch (Exception e) { GD.PrintErr("[成双入对] 弃牌失败: " + e.Message); }

        // ② 抽 2 张
        try { await CardPileCmd.Draw(ctx, 2m, p); }
        catch (Exception e) { GD.PrintErr("[成双入对] 抽牌失败: " + e.Message); }

        // ③ 上限 +6、回血 6
        try { await CreatureCmd.SetMaxHp(self, self.MaxHp + 6m); }
        catch (Exception e) { GD.PrintErr("[成双入对] 上限+6失败: " + e.Message); }
        try { await CreatureCmd.Heal(self, 6m); }
        catch (Exception e) { GD.PrintErr("[成双入对] 回血6失败: " + e.Message); }

        // ④ 失去 1 点生命 ×6（不可格挡、不被招式增伤二次放大）
        for (int i = 0; i < 6; i++)
        {
            try { await CreatureCmd.Damage(ctx, self, 1m, ValueProp.Unblockable, self, null, null); }
            catch (Exception e) { GD.PrintErr("[成双入对] 失血失败: " + e.Message); }
        }

        // ⑤ 偷取敌方首个优先级内正面 BUFF 的全部层数
        await StealAllAsync(ctx, self);
    }

    private static async Task StealAllAsync(PlayerChoiceContext ctx, Creature self)
    {
        var foes = self.CombatState?.HittableEnemies?
            .Where(c => c is not null && c.IsAlive && !c.IsPet).ToList();
        if (foes is null || foes.Count == 0) return;

        foreach (var foe in foes)
        {
            PowerModel? source = null;
            foreach (var t in StealPriority)
            {
                source = foe.Powers?
                    .FirstOrDefault(pp => pp is not null && pp.GetType() == t && pp.Amount > 0m);
                if (source is not null) break;
            }
            if (source is null) continue;

            // 自身未持有同类 → 本轮不复制（不新建 Power）。
            var own = self.GetPower(source.Id);
            if (own is null) continue;

            decimal layers = source.Amount;
            if (layers <= 0m) continue;

            await PowerCmd.ModifyAmount(ctx, own, layers, self, null, false);
            await PowerCmd.ModifyAmount(ctx, source, -layers, foe, null, false);
            GD.Print("[成双入对] 偷取 " + source.GetType().Name + " 全层 " + layers + " → " + (self.Name ?? "自身"));
            break;
        }
    }
}
