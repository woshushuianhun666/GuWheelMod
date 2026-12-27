// 本体叠加遗物框架（方案 A：复用本体遗物实例，2026-12-18 R395）。
//
// 口径（用户拍板）：每件我方遗物随机叠加 1 件本体遗物的全部词条/效果，完美叠加、
//   不互斥、不覆盖我方主体；抽取按本局 run seed 稳定哈希（不同局不同、局内固定、读档恢复同一套），
//   允许复用不去重；无局种子时回退固定种子 20261218（旧行为可复现）。
//
// 方案 A 落地要点（实证自 sts2.dll 反编译，非推断）：
//   · 本体类已在 ModelDb 收录，直接 `new 本体类` 会在 AbstractModel 构造抛
//     DuplicateModelException；只能从 ModelDb.AllRelics 取 canonical 原型，再 ToMutable() 克隆副本。
//   · 副本 Owner 绑我方玩家（IsMutable 才过 AssertMutable）；本体虚方法内部读
//     Owner.Creature / PlayerCombatState / RunState 即可用。
//   · 副本只存我方侧表，不进 player.Relics：遗物栏 UI 不暴露本体图标/本体描述；
//     由我方 Hook 补丁在各事件点调用基类虚方法，运行时分派到本体覆写（强类型调用，签名编译期校验）。
//   · 副本按战斗生命周期缓存，战后清；不进本体序列化，跨场重新克隆，本体一次性状态不跨场残留。
//
// 本轮覆盖事件型高频钩子；ModifyXxx 返回值型（伤害/格挡/能量/抽牌等数值叠加并入 __result）下一批接入。
#nullable enable
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.FoolArrows;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>本体叠加遗物仓库与事件分发（方案 A）。</summary>
internal static class GuRelicOverlay
{
    /// <summary>
    /// 怪物道痕体系的元数据牌：修为转数 / 道痕 / 道痕生命 / 同生共死 / 元素属性，以及怪物身上的荆棘。
    /// 层数由道痕公式按 turn/daoHen 直接定值，**不允许**被玩家遗物叠加链或原子执行器二次放大。
    /// 2026-12-22 修复：原子 atom_ModifyPowerAmountGiven 曾把怪物修为牌 3 转 +21 → 24（面板误显「24 转」）。
    /// </summary>
    internal static bool IsMonsterMetaPower(PowerModel? power, Creature? target)
    {
        if (power is null) return false;
        switch (power)
        {
            case GuMonsterRankPower:
            case GuMonsterDaoHenPower:
            case GuMonsterDaoHenHpPower:
            case GuTongShengPower:
            case GuElementPowerBase:
                return true;
            case ThornsPower:
                // 荆棘只排除怪物身上的；玩家自己的荆棘仍允许被叠加链放大。
                return target is { IsMonster: true, IsPet: false };
            default:
                return false;
        }
    }

    /// <summary>我方遗物类型 → 绑定的本体遗物类型名（批量落地时填充）。</summary>
    private static readonly Dictionary<Type, string> OwnToVanilla = new();

    /// <summary>canonical 原型缓存：本体类型名 → 原型（只读，禁止改其 Owner/状态）。</summary>
    private static readonly Dictionary<string, RelicModel> CanonicalCache = new();

    /// <summary>自动抽绑解析结果缓存：我方类型 → 命中的本体类型名。与手写绑定分字典，
    /// 运行期只写本字典，避免在枚举 OwnToVanilla.Keys 的被动链入口改字典抛集合被修改。</summary>
    private static readonly Dictionary<Type, string> AutoResolved = new();

    /// <summary>战斗内 mutable 副本缓存：我方遗物类型 → 副本。</summary>
    private static readonly Dictionary<Type, RelicModel> Copies = new();

    /// <summary>取本局 run seed：优先 GuWheelState.CurrentSeed，读档/未写档时从 RunManager 现取；取不到返回空串。</summary>
    private static string CurrentRunSeed()
    {
        // ★R599：种子必须**以当前这局的真种子为准**。原来优先读 GuWheelState.CurrentSeed 缓存，
        //   重开一局若没经过 StartNewSingleplayerRun（继续/快速重开），缓存还是上一局的种子
        //   ⇒ 哈希结果与上一局完全一样，表现就是「换局了词条还是那一套」。
        try
        {
            var rm = RunManager.Instance;
            if (rm is not null && rm.IsInProgress)
            {
                var live = rm.DebugOnlyGetState()?.Rng?.StringSeed;
                if (!string.IsNullOrEmpty(live))
                {
                    if (!string.Equals(live, GuWheelState.CurrentSeed, StringComparison.Ordinal))
                        GuWheelState.CurrentSeed = live;
                    return live;
                }
            }
        }
        catch (Exception e) { Log("取本局种子失败: " + e.Message); }
        return GuWheelState.CurrentSeed ?? "";
    }

    /// <summary>
    /// 自动抽绑登记：现役战斗遗物。未手写 Bind 时，运行时按本局 run seed 稳定哈希从本体有效池
    /// 延迟选 1 件原型叠加；系统/配置/搜索/封印类不登记，不参与随机叠加。
    /// </summary>
    private static readonly HashSet<Type> AutoBindOwnTypes = new()
    {
        typeof(GuBoBiGuRelic), typeof(GuBoGeGuRelic), typeof(GuCaiFuGuRelic),
        typeof(GuDingLiRelic), typeof(GuFangBeiGuRelic), typeof(GuFenMingTuRelic),
        typeof(GuFuRenXinGuRelic), typeof(GuGangJingGuRelic), typeof(GuJieLiGuRelic),
        typeof(GuJinZhongTuTengRelic), typeof(GuJingYanChongGuRelic), typeof(GuJunZiRuZhuRelic),
        typeof(GuKaSangGuRelic), typeof(GuKunLunGuRelic), typeof(GuLiangBianGuRelic),
        typeof(GuMaErGuRelic), typeof(GuMoShiDiLuRelic), typeof(GuQiShaHongGuangRelic),
        typeof(GuQiSiHuiShenGuRelic), typeof(GuSanJiaoShouGuRelic), typeof(GuWanWoDaShouYinRelic),
        typeof(GuXiShaRelic), typeof(GuXiaoHuoHouGuRelic), typeof(GuXueMai2GuRelic),
        typeof(GuYiJianZongHengRelic), typeof(GuYiShiTongRenRelic), typeof(GuZhongShengJieKuRelic),
    };

    static GuRelicOverlay()
    {
        // ★R599：原先这里写死 10 件绑定（Astrolabe / MassiveScroll / BigMushroom…），这些是**每局固定**的，
        //   换种子也不会变——用户实测「重开两局词条一模一样」有一半来自这张表。现改为全量按种子抽。
    }

    /// <summary>新局清缓存：自动抽绑结果、战斗副本、留痕去重表全部作废，保证换局重摇。</summary>
    internal static void ResetRunCaches()
    {
        try { AutoResolved.Clear(); Copies.Clear(); ReportedSeeds.Clear(); } catch { }
    }

    /// <summary>登记绑定：我方遗物类型 → 本体类型名。批量落地时调用。</summary>
    internal static void Bind(Type ownRelicType, string vanillaTypeName)
    {
        if (ownRelicType is null || string.IsNullOrWhiteSpace(vanillaTypeName)) return;
        OwnToVanilla[ownRelicType] = vanillaTypeName.Trim();
    }

    /// <summary>
    /// 我方现役战斗遗物类型名清单（Type.Name 口径，去重排序）。
    /// 合并自动抽绑 27 件与手写本体绑定 10 件，供路线 B 生成层按遗物类型建档；
    /// 系统/配置/搜索/封印类不在两张表内，自然排除。
    /// </summary>
    internal static IReadOnlyList<string> OwnRelicTypeNames()
    {
        // ★R618：① 开关关掉 ⇒ 蛊遗物不建原子词条（供货给生成层的就是空清单）。
        if (!GuModSettings.OverlayAtomGu) return System.Array.Empty<string>();
        var set = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
        // ★R599：初始遗物不叠词条（原子分配也不给它建 binding），故从清单剔除。
        foreach (var t in AutoBindOwnTypes) if (!GuRelicBorrow.StartingTypes.Contains(t)) set.Add(t.Name);
        foreach (var t in OwnToVanilla.Keys) if (!GuRelicBorrow.StartingTypes.Contains(t)) set.Add(t.Name);
        var list = new System.Collections.Generic.List<string>(set);
        list.Sort(System.StringComparer.Ordinal);
        return list;
    }

    /// <summary>该类型是否为我方蛊遗物（手写绑定或自动抽绑定位）。</summary>
    internal static bool IsOwnRelic(Type ownType)
    {
        if (ownType is null) return false;
        return OwnToVanilla.ContainsKey(ownType) || AutoBindOwnTypes.Contains(ownType);
    }

    /// <summary>取我方遗物已绑定的本体副本（无副本返回 null），供描述拼接等只读场景复用。</summary>
    internal static RelicModel? TryResolveCopy(Type ownType, Player? me) => EnsureCopy(ownType, me);

    /// <summary>找本体 canonical 原型（按类型名精确匹配，绕开 Id.Entry 的 Slugify 规则）。</summary>
    internal static RelicModel? FindCanonical(string vanillaTypeName)
    {
        if (string.IsNullOrWhiteSpace(vanillaTypeName)) return null;
        if (CanonicalCache.TryGetValue(vanillaTypeName, out var cached)) return cached;
        RelicModel? found = null;
        try
        {
            foreach (var r in ModelDb.AllRelics)
            {
                if (r is null) continue;
                if (string.Equals(r.GetType().Name, vanillaTypeName, StringComparison.Ordinal))
                {
                    found = r;
                    break;
                }
            }
        }
        catch (Exception e) { Log("遍历本体原型失败: " + e.Message); }
        if (found is not null) CanonicalCache[vanillaTypeName] = found;
        return found;
    }

    /// <summary>FNV-1a 64 位稳定哈希（不依赖运行时字符串随机化，跨进程可复现）。</summary>
    private static ulong Fnv1a(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (byte b in System.Text.Encoding.UTF8.GetBytes(s))
        {
            h ^= b;
            h *= 1099511628211UL;
        }
        return h;
    }

    /// <summary>按本局 run seed 哈希从本体有效池稳定选 1 件原型类型名；池空或异常返回 null。</summary>
    private static string? ResolveAutoVanillaName(Type ownType)
    {
        try
        {
            var pool = new List<string>();
            var seen = new HashSet<string>();
            foreach (var r in ModelDb.AllRelics)
            {
                if (r is null) continue;
                var t = r.GetType();
                if (GuRelicBorrow.StartingTypes.Contains(t)) continue;   // 初始遗物不参与
                if (IsOwnRelic(t)) continue;                             // 不叠自己
                if (seen.Add(t.Name)) pool.Add(t.Name);
            }
            if (pool.Count == 0) return null;
            // 按本局 run seed 稳定哈希：不同局不同、局内固定、读档/联机恢复同一套；无局种子回退固定串。
            var seed = CurrentRunSeed();
            string hashInput = ownType.Name + "|" + (seed.Length > 0 ? seed : "20261218");
            ulong idx = Fnv1a(hashInput) % (ulong)pool.Count;
            return pool[(int)idx];
        }
        catch (Exception e) { Log("自动抽绑原型失败: " + ownType.Name + ": " + e.Message); return null; }
    }

    /// <summary>取（或克隆）我方遗物绑定的本体副本，绑 Owner。</summary>
    private static RelicModel? EnsureCopy(Type ownType, Player? me)
    {
        if (me is null) return null;
        // ★R599：初始遗物不叠词条（用户口径），副本链整条跳过。
        if (GuRelicBorrow.StartingTypes.Contains(ownType)) return null;
        if (Copies.TryGetValue(ownType, out var hit)) return hit;
        if (!OwnToVanilla.TryGetValue(ownType, out var vanillaName))
        {
            if (!AutoBindOwnTypes.Contains(ownType)) return null;
            if (!AutoResolved.TryGetValue(ownType, out vanillaName))
            {
                vanillaName = ResolveAutoVanillaName(ownType);
                if (vanillaName is null) return null;
                AutoResolved[ownType] = vanillaName;
            }
        }
        var canonical = FindCanonical(vanillaName);
        if (canonical is null) { Log("本体原型缺失: " + ownType.Name + " → " + vanillaName); return null; }
        try
        {
            var copy = canonical.ToMutable();
            copy.Owner = me;
            Copies[ownType] = copy;
            return copy;
        }
        catch (Exception e) { Log("克隆本体副本失败: " + ownType.Name + "/" + vanillaName + ": " + e.GetType().Name + " " + e.Message); return null; }
    }

    /// <summary>清战斗内副本缓存（战后/回场时调）。</summary>
    internal static void ClearCopies() => Copies.Clear();

    // ── 事件分发 ────────────────────────────────────────────────────────

    private static async Task RunAsync(Player? me, Func<RelicModel, Task> action)
    {
        if (me is null) return;
        var keys = new HashSet<Type>(OwnToVanilla.Keys);
        foreach (var t in AutoBindOwnTypes) keys.Add(t);
        foreach (var ownType in keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try { await action(copy); }
            catch (Exception e) { Log("叠加失败 " + ownType.Name + ": " + e.GetType().Name + " " + e.Message); }
        }
    }

    /// <summary>开战：本体 BeforeCombatStart()。</summary>
    internal static Task BeforeCombatStart(Player? me)
        => RunAsync(me, copy => copy.BeforeCombatStart());

    /// <summary>战后：本体 AfterCombatEnd(room)，结束后清战斗内副本缓存。</summary>
    internal static async Task AfterCombatEnd(Player? me, CombatRoom? room)
    {
        try { await RunAsync(me, copy => copy.AfterCombatEnd(room)); }
        finally { ClearCopies(); }
    }

    /// <summary>进房：本体 AfterRoomEntered(room)。</summary>
    internal static Task AfterRoomEntered(Player? me, AbstractRoom? room)
        => RunAsync(me, copy => copy.AfterRoomEntered(room!));

    /// <summary>回合开始：本体 AfterSideTurnStart(side, participants, state)。</summary>
    internal static Task AfterSideTurnStart(Player? me, CombatSide side, IReadOnlyList<Creature> participants, ICombatState state)
        => RunAsync(me, copy => copy.AfterSideTurnStart(side, participants, state));

    /// <summary>回合结束：本体 AfterSideTurnEnd(ctx, side, participants)。</summary>
    internal static Task AfterSideTurnEnd(Player? me, CombatSide side, IEnumerable<Creature> participants)
        => RunAsync(me, copy => copy.AfterSideTurnEnd(null, side, participants));

    /// <summary>出牌后：本体 AfterCardPlayed(ctx, cardPlay)。</summary>
    internal static Task AfterCardPlayed(Player? me, PlayerChoiceContext? ctx, CardPlay cardPlay)
        => RunAsync(me, copy => copy.AfterCardPlayed(ctx!, cardPlay));

    /// <summary>回合开始前：本体 BeforeSideTurnStart(ctx, side, participants, state)。</summary>
    internal static Task BeforeSideTurnStart(Player? me, CombatSide side, IReadOnlyList<Creature> participants, ICombatState state)
        => RunAsync(me, copy => copy.BeforeSideTurnStart(null, side, participants, state));

    /// <summary>玩家回合开始：本体 AfterPlayerTurnStart(ctx, player)。</summary>
    internal static Task AfterPlayerTurnStart(Player? me, PlayerChoiceContext? ctx, Player player)
        => RunAsync(me, copy => copy.AfterPlayerTurnStart(ctx, player));

    /// <summary>抽牌前：本体 BeforeHandDraw(player, ctx, state)。</summary>
    internal static Task BeforeHandDraw(Player? me, Player player, PlayerChoiceContext? ctx, ICombatState state)
        => RunAsync(me, copy => copy.BeforeHandDraw(player, ctx, state));

    /// <summary>回合结束前：本体 BeforeSideTurnEnd(ctx, side, participants)。</summary>
    internal static Task BeforeSideTurnEnd(Player? me, CombatSide side, IEnumerable<Creature> participants)
        => RunAsync(me, copy => copy.BeforeSideTurnEnd(null, side, participants));

    /// <summary>受击后：本体 AfterDamageReceived(ctx, target, result, props, dealer, cardSource)。</summary>
    internal static Task AfterDamageReceived(Player? me, PlayerChoiceContext? ctx, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
        => RunAsync(me, copy => copy.AfterDamageReceived(ctx, target, result, props, dealer, cardSource));

    /// <summary>战斗胜利：本体 AfterCombatVictory(room)。</summary>
    internal static Task AfterCombatVictory(Player? me, CombatRoom? room)
        => RunAsync(me, copy => copy.AfterCombatVictory(room!));

    /// <summary>出牌前：本体 BeforeCardPlayed(cardPlay)。</summary>
    internal static Task BeforeCardPlayed(Player? me, CardPlay cardPlay)
        => RunAsync(me, copy => copy.BeforeCardPlayed(cardPlay));

    /// <summary>弃牌后：本体 AfterCardDiscarded(ctx, card)。</summary>
    internal static Task AfterCardDiscarded(Player? me, PlayerChoiceContext? ctx, CardModel card)
        => RunAsync(me, copy => copy.AfterCardDiscarded(ctx, card));

    /// <summary>耗尽后：本体 AfterCardExhausted(ctx, card, causedByEthereal)。</summary>
    internal static Task AfterCardExhausted(Player? me, PlayerChoiceContext? ctx, CardModel card, bool causedByEthereal)
        => RunAsync(me, copy => copy.AfterCardExhausted(ctx, card, causedByEthereal));

    /// <summary>抽牌后：本体 AfterCardDrawn(ctx, card, fromHandDraw)。</summary>
    internal static Task AfterCardDrawn(Player? me, PlayerChoiceContext? ctx, CardModel card, bool fromHandDraw)
        => RunAsync(me, copy => copy.AfterCardDrawn(ctx, card, fromHandDraw));

    /// <summary>死亡：本体 AfterDeath(ctx, creature, source, wasRemovalPrevented, deathAnimLength)。</summary>
    internal static Task AfterDeath(Player? me, Creature creature, CardModel? source, bool wasRemovalPrevented, float deathAnimLength)
        => RunAsync(me, copy => copy.AfterDeath(null, creature, source, wasRemovalPrevented, deathAnimLength));

    /// <summary>药水使用后：本体 AfterPotionUsed(potion, target)。</summary>
    internal static Task AfterPotionUsed(Player? me, PotionModel potion, Creature? target)
        => RunAsync(me, copy => copy.AfterPotionUsed(potion, target));

    /// <summary>休息站治疗后：本体 AfterRestSiteHeal(player, isMimicked)。</summary>
    internal static Task AfterRestSiteHeal(Player? me, Player player, bool isMimicked)
        => RunAsync(me, copy => copy.AfterRestSiteHeal(player, isMimicked));

    /// <summary>休息站锻造后：本体 AfterRestSiteSmith(player)。</summary>
    internal static Task AfterRestSiteSmith(Player? me, Player player)
        => RunAsync(me, copy => copy.AfterRestSiteSmith(player));

    /// <summary>领取奖励后：本体 AfterRewardTaken(player, reward)。</summary>
    internal static Task AfterRewardTaken(Player? me, Player player, Reward reward)
        => RunAsync(me, copy => copy.AfterRewardTaken(player, reward));

    /// <summary>洗牌后：本体 AfterShuffle(ctx, shuffler)。</summary>
    internal static Task AfterShuffle(Player? me, PlayerChoiceContext? ctx, Player shuffler)
        => RunAsync(me, copy => copy.AfterShuffle(ctx, shuffler));

    /// <summary>星星获得后：本体 AfterStarsGained(amount, gainer)。</summary>
    internal static Task AfterStarsGained(Player? me, int amount, Player gainer)
        => RunAsync(me, copy => copy.AfterStarsGained(amount, gainer));

    /// <summary>星星消耗后：本体 AfterStarsSpent(amount, spender)。</summary>
    internal static Task AfterStarsSpent(Player? me, int amount, Player spender)
        => RunAsync(me, copy => copy.AfterStarsSpent(amount, spender));

    /// <summary>召唤后：本体 AfterSummon(ctx, summoner, amount)。</summary>
    internal static Task AfterSummon(Player? me, PlayerChoiceContext? ctx, Player summoner, decimal amount)
        => RunAsync(me, copy => copy.AfterSummon(ctx, summoner, amount));

    // ── R420 战斗内 After 型 ──────────────────────────────────────────────

    /// <summary>幕进入后：本体 AfterActEntered()。</summary>
    internal static Task AfterActEntered(Player? me)
        => RunAsync(me, copy => copy.AfterActEntered());

    /// <summary>格挡清空后：本体 AfterBlockCleared(creature)。</summary>
    internal static Task AfterBlockCleared(Player? me, Creature creature)
        => RunAsync(me, copy => copy.AfterBlockCleared(creature));

    /// <summary>格挡获得后：本体 AfterBlockGained(creature, amount, props, cardSource)。</summary>
    internal static Task AfterBlockGained(Player? me, Creature creature, decimal amount, ValueProp props, CardModel? cardSource)
        => RunAsync(me, copy => copy.AfterBlockGained(creature, amount, props, cardSource));

    /// <summary>卡牌进入战斗后：本体 AfterCardEnteredCombat(card)。</summary>
    internal static Task AfterCardEnteredCombat(Player? me, CardModel card)
        => RunAsync(me, copy => copy.AfterCardEnteredCombat(card));

    /// <summary>生物加入战斗后：本体 AfterCreatureAddedToCombat(creature)。</summary>
    internal static Task AfterCreatureAddedToCombat(Player? me, Creature creature)
        => RunAsync(me, copy => copy.AfterCreatureAddedToCombat(creature));

    /// <summary>当前血量变化后：本体 AfterCurrentHpChanged(creature, delta)。</summary>
    internal static Task AfterCurrentHpChanged(Player? me, Creature creature, decimal delta)
        => RunAsync(me, copy => copy.AfterCurrentHpChanged(creature, delta));

    /// <summary>金币获得后：本体 AfterGoldGained(player)。</summary>
    internal static Task AfterGoldGained(Player? me, Player player)
        => RunAsync(me, copy => copy.AfterGoldGained(player));

    /// <summary>能量重置后：本体 AfterEnergyReset(player)。</summary>
    internal static Task AfterEnergyReset(Player? me, Player player)
        => RunAsync(me, copy => copy.AfterEnergyReset(player));

    /// <summary>能量消耗后：本体 AfterEnergySpent(card, amount)。</summary>
    internal static Task AfterEnergySpent(Player? me, CardModel card, int amount)
        => RunAsync(me, copy => copy.AfterEnergySpent(card, amount));

    // ── R421 事件型 ──────────────────────────────────────────────────────

    /// <summary>格挡被打破后：本体 AfterBlockBroken(ctx, target, breaker)。</summary>
    internal static Task AfterBlockBroken(Player? me, PlayerChoiceContext? ctx, Creature target, Creature? breaker)
        => RunAsync(me, copy => copy.AfterBlockBroken(ctx, target, breaker));

    /// <summary>卡牌为战斗生成后：本体 AfterCardGeneratedForCombat(card, creator)。</summary>
    internal static Task AfterCardGeneratedForCombat(Player? me, CardModel card, Player? creator)
        => RunAsync(me, copy => copy.AfterCardGeneratedForCombat(card, creator));

    /// <summary>死于末日：本体 AfterDiedToDoom(ctx, creatures)。</summary>
    internal static Task AfterDiedToDoom(Player? me, PlayerChoiceContext? ctx, IReadOnlyList<Creature> creatures)
        => RunAsync(me, copy => copy.AfterDiedToDoom(ctx, creatures));

    /// <summary>手牌清空后：本体 AfterHandEmptied(ctx, player)。</summary>
    internal static Task AfterHandEmptied(Player? me, PlayerChoiceContext? ctx, Player player)
        => RunAsync(me, copy => copy.AfterHandEmptied(ctx, player));

    /// <summary>本体（osty）复活后：本体 AfterOstyRevived(osty)。</summary>
    internal static Task AfterOstyRevived(Player? me, Creature osty)
        => RunAsync(me, copy => copy.AfterOstyRevived(osty));

    /// <summary>药水丢弃后：本体 AfterPotionDiscarded(potion)。</summary>
    internal static Task AfterPotionDiscarded(Player? me, PotionModel potion)
        => RunAsync(me, copy => copy.AfterPotionDiscarded(potion));

    /// <summary>药水获得后：本体 AfterPotionProcured(potion)。</summary>
    internal static Task AfterPotionProcured(Player? me, PotionModel potion)
        => RunAsync(me, copy => copy.AfterPotionProcured(potion));

    /// <summary>锻造后：本体 AfterForge(amount, forger, source)。</summary>
    internal static Task AfterForge(Player? me, decimal amount, Player forger, AbstractModel? source)
        => RunAsync(me, copy => copy.AfterForge(amount, forger, source));

    /// <summary>获得额外回合后：本体 AfterTakingExtraTurn(player)。</summary>
    internal static Task AfterTakingExtraTurn(Player? me, Player player)
        => RunAsync(me, copy => copy.AfterTakingExtraTurn(player));

    // ── R424 事件型 ──────────────────────────────────────────────────────

    /// <summary>卡牌换堆后：本体 AfterCardChangedPiles(card, oldPile, clonedBy)。</summary>
    internal static Task AfterCardChangedPiles(Player? me, CardModel card, PileType oldPile, AbstractModel? clonedBy)
        => RunAsync(me, copy => copy.AfterCardChangedPiles(card, oldPile, clonedBy));

    /// <summary>购买物品后：本体 AfterItemPurchased(player, item, goldSpent)。</summary>
    internal static Task AfterItemPurchased(Player? me, Player player, MerchantEntry itemPurchased, int goldSpent)
        => RunAsync(me, copy => copy.AfterItemPurchased(player, itemPurchased, goldSpent));

    /// <summary>地图生成后：本体 AfterMapGenerated(map, actIndex)。</summary>
    internal static Task AfterMapGenerated(Player? me, ActMap map, int actIndex)
        => RunAsync(me, copy => copy.AfterMapGenerated(map, actIndex));

    /// <summary>阻止抽牌：本体 AfterPreventingDraw()。</summary>
    internal static Task AfterPreventingDraw(Player? me)
        => RunAsync(me, copy => copy.AfterPreventingDraw());

    /// <summary>魔导充能后：本体 AfterOrbChanneled(ctx, player, orb)。</summary>
    internal static Task AfterOrbChanneled(Player? me, PlayerChoiceContext? ctx, Player player, OrbModel orb)
        => RunAsync(me, copy => copy.AfterOrbChanneled(ctx, player, orb));

    /// <summary>魔导触发后：本体 AfterOrbEvoked(ctx, orb, targets)。</summary>
    internal static Task AfterOrbEvoked(Player? me, PlayerChoiceContext? ctx, OrbModel orb, IEnumerable<Creature> targets)
        => RunAsync(me, copy => copy.AfterOrbEvoked(ctx, orb, targets));

    /// <summary>数值变化后：本体 AfterPowerAmountChanged(ctx, power, amount, applier, cardSource)。</summary>
    internal static Task AfterPowerAmountChanged(Player? me, PlayerChoiceContext? ctx, PowerModel power, decimal amount, Creature? applier, CardModel? cardSource)
        => RunAsync(me, copy => copy.AfterPowerAmountChanged(ctx, power, amount, applier, cardSource));

    /// <summary>阻止格挡清空：本体 AfterPreventingBlockClear(preventer, creature)。</summary>
    internal static Task AfterPreventingBlockClear(Player? me, AbstractModel preventer, Creature creature)
        => RunAsync(me, copy => copy.AfterPreventingBlockClear(preventer, creature));

    /// <summary>阻止死亡：本体 AfterPreventingDeath(creature)。</summary>
    internal static Task AfterPreventingDeath(Player? me, Creature creature)
        => RunAsync(me, copy => copy.AfterPreventingDeath(creature));

    // ── 返回值型链式叠加（照搬本体合并公式，反编译实证）─────────────────────
    // 透传型：基类默认返回原值，副本链 `result = copy.Modify(player, result)`。
    // 加法型：基类默认 0，副本链 `result += copy.Modify(...)`。
    // 乘法型：基类默认 1，副本链 `result *= copy.Modify(...)`。

    private static decimal ChainPassThrough(Player? me, decimal current, Func<RelicModel, Player, decimal, decimal> fn)
    {
        if (me is null) return current;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try { current = fn(copy, me, current); }
            catch (Exception e) { Log("透传叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return current;
    }

    /// <summary>泛型透传型复合：副本链 `current = fn(copy, current)`（基类默认返回原值；int/decimal 均可）。</summary>
    internal static T ChainPassThroughGeneric<T>(Player? me, T current, Func<RelicModel, T, T> fn)
    {
        if (me is null) return current;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try { current = fn(copy, current); }
            catch (Exception e) { Log("透传叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return current;
    }

    /// <summary>同步遍历副本链（集合原地改型：副本直接改引用集合；返回 bool 仅记 modifiers，我方不回填）。</summary>
    internal static void RunSync(Player? me, Action<RelicModel> action)
    {
        if (me is null) return;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try { action(copy); }
            catch (Exception e) { Log("集合叠加失败 " + ownType.Name + ": " + e.Message); }
        }
    }

    /// <summary>战斗内能量费用：TryModify 覆盖链（Normal 全量 → Late 全量；Hook.cs 10885/10911）。</summary>
    internal static decimal ModifyEnergyCost(Player? me, CardModel card, decimal originalCost)
    {
        decimal cost = originalCost;
        if (me is null) return cost;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try { copy.TryModifyEnergyCostInCombat(card, cost, out cost); }
            catch (Exception e) { Log("能量费用叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try { copy.TryModifyEnergyCostInCombatLate(card, cost, out cost); }
            catch (Exception e) { Log("能量费用Late叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return cost;
    }

    /// <summary>星级费用：TryModify 覆盖链（Hook.cs 11583）。</summary>
    internal static decimal ModifyStarCost(Player? me, CardModel card, decimal originalCost)
    {
        decimal cost = originalCost;
        if (me is null) return cost;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try { copy.TryModifyStarCost(card, cost, out cost); }
            catch (Exception e) { Log("星级费用叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return cost;
    }

    /// <summary>入牌组卡牌：out 新对象链（Hook.cs 10584；本体 `if (try && newCard != null) card = newCard`；Normal → Late）。</summary>
    internal static CardModel ModifyCardBeingAddedToDeck(Player? me, CardModel card)
    {
        if (me is null) return card;
        CardModel current = card;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try
            {
                if (copy.TryModifyCardBeingAddedToDeck(current, out var newCard) && newCard != null) current = newCard;
            }
            catch (Exception e) { Log("入牌组叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try
            {
                if (copy.TryModifyCardBeingAddedToDeckLate(current, out var newCard) && newCard != null) current = newCard;
            }
            catch (Exception e) { Log("入牌组Late叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return current;
    }

    /// <summary>
    /// 伤害叠加：按 modifyDamageHookType 标志跑对应链。
    /// 本体链顺序（Hook.cs 12328–12368）：先全量加法 → 全量乘法 → 全量 Late 乘法；
    /// 加法/乘法各自交换律，单轮先加后乘再 Late 最终数值一致。
    /// </summary>
    internal static decimal ModifyDamage(Player? me, Creature? target, Creature? dealer, decimal amount,
        ValueProp props, CardModel? cardSource, CardPlay? cardPlay, ModifyDamageHookType hooks)
    {
        if (me is null) return amount;
        bool add = hooks.HasFlag(ModifyDamageHookType.Additive);
        bool mul = hooks.HasFlag(ModifyDamageHookType.Multiplicative);
        if (!add && !mul) return amount;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try
            {
                if (add) amount += copy.ModifyDamageAdditive(target, amount, props, dealer, cardSource, cardPlay);
                if (mul)
                {
                    amount *= copy.ModifyDamageMultiplicative(target, amount, props, dealer, cardSource, cardPlay);
                    amount *= copy.ModifyDamageMultiplicativeLate(target, amount, props, dealer, cardSource, cardPlay);
                }
            }
            catch (Exception e) { Log("伤害叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return amount;
    }

    /// <summary>格挡叠加：先加法后乘法（本体 Hook.cs 10550–10555 同序）。</summary>
    internal static decimal ModifyBlock(Player? me, Creature target, decimal amount,
        ValueProp props, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (me is null) return amount;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try
            {
                amount += copy.ModifyBlockAdditive(target, amount, props, cardSource, cardPlay);
                amount *= copy.ModifyBlockMultiplicative(target, amount, props, cardSource, cardPlay);
            }
            catch (Exception e) { Log("格挡叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return amount;
    }

    /// <summary>
    /// 血量损失叠加：按 phases 标志位分段（Hook.cs 11108–11192）。
    /// 本体链：BeforeOsty 段先全量 Normal → 全量 Late；AfterOsty 段先全量 Normal → 全量 Late；
    /// amount 逐副本传下（num = copy.Xxx(...,num,...)，非加法）。
    /// </summary>
    internal static decimal ModifyHpLost(Player? me, Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, DamagePreviewTiming timing, HpLossHookPhase phases)
    {
        if (me is null) return amount;
        decimal num = amount;
        bool before = phases.HasFlag(HpLossHookPhase.BeforeOsty);
        bool after = phases.HasFlag(HpLossHookPhase.AfterOsty);
        if (!before && !after) return num;
        if (before)
        {
            foreach (var ownType in OwnToVanilla.Keys)
            {
                if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
                var copy = EnsureCopy(ownType, me);
                if (copy is null) continue;
                try { num = copy.ModifyHpLostBeforeOsty(target, num, props, dealer, cardSource, timing); }
                catch (Exception e) { Log("血量损失BeforeOsty叠加失败 " + ownType.Name + ": " + e.Message); }
            }
            foreach (var ownType in OwnToVanilla.Keys)
            {
                if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
                var copy = EnsureCopy(ownType, me);
                if (copy is null) continue;
                try { num = copy.ModifyHpLostBeforeOstyLate(target, num, props, dealer, cardSource, timing); }
                catch (Exception e) { Log("血量损失BeforeOstyLate叠加失败 " + ownType.Name + ": " + e.Message); }
            }
        }
        if (after)
        {
            foreach (var ownType in OwnToVanilla.Keys)
            {
                if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
                var copy = EnsureCopy(ownType, me);
                if (copy is null) continue;
                try { num = copy.ModifyHpLostAfterOsty(target, num, props, dealer, cardSource, timing); }
                catch (Exception e) { Log("血量损失AfterOsty叠加失败 " + ownType.Name + ": " + e.Message); }
            }
            foreach (var ownType in OwnToVanilla.Keys)
            {
                if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
                var copy = EnsureCopy(ownType, me);
                if (copy is null) continue;
                try { num = copy.ModifyHpLostAfterOstyLate(target, num, props, dealer, cardSource, timing); }
                catch (Exception e) { Log("血量损失AfterOstyLate叠加失败 " + ownType.Name + ": " + e.Message); }
            }
        }
        return num;
    }

    /// <summary>能量获取叠加（透传型）。</summary>
    internal static decimal ModifyEnergyGain(Player? me, decimal amount)
        => ChainPassThrough(me, amount, (c, p, v) => c.ModifyEnergyGain(p, v));

    /// <summary>金币获取叠加（透传型）。</summary>
    internal static decimal ModifyGoldGained(Player? me, decimal amount)
        => ChainPassThrough(me, amount, (c, p, v) => c.ModifyGoldGained(p, v));

    /// <summary>抽牌数叠加（透传型）。</summary>
    internal static decimal ModifyHandDraw(Player? me, decimal count)
        => ChainPassThrough(me, count, (c, p, v) => c.ModifyHandDraw(p, v));

    /// <summary>最大能量叠加（透传型）。</summary>
    internal static decimal ModifyMaxEnergy(Player? me, decimal amount)
        => ChainPassThrough(me, amount, (c, p, v) => c.ModifyMaxEnergy(p, v));

    /// <summary>
    /// 施加 Power 数值叠加：本体链顺序先全量加法 → 全量乘法（Hook.cs 11375–11394）。
    /// </summary>
    internal static decimal ModifyPowerAmountGiven(Player? me, PowerModel power, Creature giver,
        decimal amount, Creature? target, CardModel? cardSource)
    {
        if (me is null) return amount;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try { amount += copy.ModifyPowerAmountGivenAdditive(power, giver, amount, target, cardSource); }
            catch (Exception e) { Log("Power加法叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try { amount *= copy.ModifyPowerAmountGivenMultiplicative(power, giver, amount, target, cardSource); }
            catch (Exception e) { Log("Power乘法叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return amount;
    }

    /// <summary>接收 Power 数值：TryModify 返回真则覆盖当前值（Hook.cs 11419–11421）。</summary>
    internal static decimal ModifyPowerAmountReceived(Player? me, PowerModel canonicalPower, Creature target,
        decimal amount, Creature? applier)
    {
        if (me is null) return amount;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try
            {
                if (copy.TryModifyPowerAmountReceived(canonicalPower, target, amount, applier, out var modified))
                    amount = modified;
            }
            catch (Exception e) { Log("Power接收叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return amount;
    }

    /// <summary>休息站回血叠加（透传型）。</summary>
    internal static decimal ModifyRestSiteHealAmount(Player? me, Creature creature, decimal amount)
        => ChainPassThrough(me, amount, (c, p, v) => c.ModifyRestSiteHealAmount(creature, v));

    // ── 布尔型叠加（AND 阻止 / OR 触发，照搬本体 Hook 复合语义，反编译实证）──
    // AND 阻止型：基类默认 true，任一副本返回 false 即阻止；本体链已 false 时副本链不再判。
    // OR 触发型：基类默认 false，任一副本返回 true 即触发；本体链已 true 时副本链不再判。

    /// <summary>AND 阻止型复合；blocker 记首个返回 false 的副本（无则 null）。</summary>
    internal static bool ChainAnd(Player? me, bool current, Func<RelicModel, bool> fn, out RelicModel? blocker)
    {
        blocker = null;
        if (me is null || !current) return current;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try
            {
                if (!fn(copy)) { blocker = copy; return false; }
            }
            catch (Exception e) { Log("AND 叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return current;
    }

    /// <summary>OR 触发型复合；source 记首个返回 true 的副本（无则 null）。</summary>
    internal static bool ChainOr(Player? me, bool current, Func<RelicModel, bool> fn, out RelicModel? source)
    {
        source = null;
        if (me is null || current) return current;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            try
            {
                if (fn(copy)) { source = copy; return true; }
            }
            catch (Exception e) { Log("OR 叠加失败 " + ownType.Name + ": " + e.Message); }
        }
        return current;
    }

    /// <summary>
    /// 获得遗物时的副本一次性效果入口。
    /// 本体 AfterObtained 多为弹选牌/改牌的交互式一次性效果（星盘选牌变换、镇纸选牌加牌等），
    /// 在副本链里执行会弹出本体选牌界面打断玩家，命令上下文也不成立；故副本链**完全跳过**该交互方法，
    /// 只叠加战斗内被动 Hook。我方蛊自身的一次性效果走各自 Hook 补丁，不经此入口。
    /// </summary>
    internal static void AfterObtained(RelicModel relic, Player player)
    {
        // 有意留空：不触发本体副本 AfterObtained 交互一次性效果。
    }

    // ── R425 复杂事件型 After 型 ─────────────────────────────────────────

    /// <summary>箭被拔除后：本体 AfterArrowDislodged(power, arrow, context, source)。</summary>
    internal static Task AfterArrowDislodged(Player? me, ImpaledPower power, ArrowSlot arrow, PlayerChoiceContext context, CardModel? source)
        => RunAsync(me, copy => copy.AfterArrowDislodged(power, arrow, context, source));

    /// <summary>箭穿刺后：本体 AfterArrowImpaled(power, arrow, context, source)。</summary>
    internal static Task AfterArrowImpaled(Player? me, ImpaledPower power, ArrowSlot arrow, PlayerChoiceContext context, CardModel? source)
        => RunAsync(me, copy => copy.AfterArrowImpaled(power, arrow, context, source));

    /// <summary>箭射出后：本体 AfterArrowShot(owner, arrow, context, source)。</summary>
    internal static Task AfterArrowShot(Player? me, Player owner, ArrowSlot? arrow, PlayerChoiceContext context, CardModel? source)
        => RunAsync(me, copy => copy.AfterArrowShot(owner, arrow, context, source));

    /// <summary>攻击后：本体 AfterAttack(choiceContext, command)。</summary>
    internal static Task AfterAttack(Player? me, PlayerChoiceContext choiceContext, AttackCommand command)
        => RunAsync(me, copy => copy.AfterAttack(choiceContext, command));

    /// <summary>造成伤害后：本体 AfterDamageGiven(choiceContext, dealer, result, props, target, cardSource)。</summary>
    internal static Task AfterDamageGiven(Player? me, PlayerChoiceContext choiceContext, Creature? dealer, DamageResult result, ValueProp props, Creature target, CardModel? cardSource)
        => RunAsync(me, copy => copy.AfterDamageGiven(choiceContext, dealer, result, props, target, cardSource));

    /// <summary>手牌清空（flush）后：本体 AfterFlush(choiceContext, player, flushed, retained)。</summary>
    internal static Task AfterFlush(Player? me, PlayerChoiceContext choiceContext, Player player, IReadOnlyCollection<CardModel> flushedCards, IReadOnlyCollection<CardModel> retainedCards)
        => RunAsync(me, copy => copy.AfterFlush(choiceContext, player, flushedCards, retainedCards));

    // ── R427 AfterModifying 记录型 ───────────────────────────────────────

    internal static Task AfterModifyingBlockAmount(Player? me, decimal modifiedAmount, CardModel? cardSource, CardPlay? cardPlay)
        => RunAsync(me, copy => copy.AfterModifyingBlockAmount(modifiedAmount, cardSource, cardPlay));

    internal static Task AfterModifyingCardPlayCount(Player? me, CardModel card)
        => RunAsync(me, copy => copy.AfterModifyingCardPlayCount(card));

    internal static Task AfterModifyingCardRewardOptions(Player? me)
        => RunAsync(me, copy => copy.AfterModifyingCardRewardOptions());

    internal static Task AfterModifyingDamageAmount(Player? me, CardModel? cardSource)
        => RunAsync(me, copy => copy.AfterModifyingDamageAmount(cardSource));

    internal static Task AfterModifyingEnergyGain(Player? me)
        => RunAsync(me, copy => copy.AfterModifyingEnergyGain());

    internal static Task AfterModifyingGoldGained(Player? me, Player player, decimal amount)
        => RunAsync(me, copy => copy.AfterModifyingGoldGained(player, amount));

    internal static Task AfterModifyingHandDraw(Player? me)
        => RunAsync(me, copy => copy.AfterModifyingHandDraw());

    internal static Task AfterModifyingHpLostBeforeOsty(Player? me)
        => RunAsync(me, copy => copy.AfterModifyingHpLostBeforeOsty());

    internal static Task AfterModifyingHpLostAfterOsty(Player? me)
        => RunAsync(me, copy => copy.AfterModifyingHpLostAfterOsty());

    internal static Task AfterModifyingOrbPassiveTriggerCount(Player? me, OrbModel orb)
        => RunAsync(me, copy => copy.AfterModifyingOrbPassiveTriggerCount(orb));

    internal static Task AfterModifyingPowerAmountGiven(Player? me, PowerModel power)
        => RunAsync(me, copy => copy.AfterModifyingPowerAmountGiven(power));

    internal static Task AfterModifyingPowerAmountReceived(Player? me, PowerModel power)
        => RunAsync(me, copy => copy.AfterModifyingPowerAmountReceived(power));

    internal static Task AfterModifyingRewards(Player? me)
        => RunAsync(me, copy => copy.AfterModifyingRewards());

    // ── R431 Before / Auto 阶段分发 ───────────────────────────────────────

    internal static Task BeforeActEntered(Player? me)
        => RunAsync(me, copy => copy.BeforeActEntered());

    internal static Task BeforeAttack(Player? me, AttackCommand command)
        => RunAsync(me, copy => copy.BeforeAttack(command));

    internal static Task BeforeBlockGained(Player? me, Creature creature, decimal amount, ValueProp props, CardModel? cardSource)
        => RunAsync(me, copy => copy.BeforeBlockGained(creature, amount, props, cardSource));

    internal static Task BeforeCardAutoPlayed(Player? me, CardModel card, Creature? target, AutoPlayType type)
        => RunAsync(me, copy => copy.BeforeCardAutoPlayed(card, target, type));

    internal static Task BeforeCardRemoved(Player? me, CardModel card)
        => RunAsync(me, copy => copy.BeforeCardRemoved(card));

    internal static Task BeforeCombatRewardOffered(Player? me, RewardsSet rewards, CombatRoom room)
        => RunAsync(me, copy => copy.BeforeCombatRewardOffered(rewards, room));

    internal static Task BeforeDamageReceived(Player? me, PlayerChoiceContext choiceContext, Creature target, decimal amount, ValueProp props, Creature? dealer, CardModel? cardSource)
        => RunAsync(me, copy => copy.BeforeDamageReceived(choiceContext, target, amount, props, dealer, cardSource));

    internal static Task BeforeDeath(Player? me, Creature creature)
        => RunAsync(me, copy => copy.BeforeDeath(creature));

    internal static Task BeforeFlush(Player? me, PlayerChoiceContext? choiceContext, Player player)
        => RunAsync(me, copy => copy.BeforeFlush(choiceContext!, player));

    internal static Task BeforePotionUsed(Player? me, PotionModel potion, Creature? target)
        => RunAsync(me, copy => copy.BeforePotionUsed(potion, target));

    internal static Task BeforePowerAmountChanged(Player? me, PowerModel power, decimal amount, Creature target, Creature? applier, CardModel? cardSource)
        => RunAsync(me, copy => copy.BeforePowerAmountChanged(power, amount, target, applier, cardSource));

    internal static Task BeforeRoomEntered(Player? me, AbstractRoom room)
        => RunAsync(me, copy => copy.BeforeRoomEntered(room));

    internal static Task AfterAutoPostPlayPhaseEntered(Player? me, PlayerChoiceContext choiceContext, Player player)
        => RunAsync(me, copy => copy.AfterAutoPostPlayPhaseEntered(choiceContext, player));

    internal static Task AfterAutoPrePlayPhaseEntered(Player? me, PlayerChoiceContext choiceContext, Player player)
        => RunAsync(me, copy => copy.AfterAutoPrePlayPhaseEntered(choiceContext, player));

    // ── R432 文本透传 / 奖励替换 ──────────────────────────────────────────

    internal static IReadOnlyList<LocString> ModifyExtraRestSiteHealText(Player? me, Player player, IReadOnlyList<LocString> current)
        => ChainPassThroughGeneric(me, current, (c, v) => c.ModifyExtraRestSiteHealText(player, v));

    internal static IReadOnlyList<LocString> ModifyExtraRestSiteMendText(Player? me, Player player, IReadOnlyList<LocString> current)
        => ChainPassThroughGeneric(me, current, (c, v) => c.ModifyExtraRestSiteMendText(player, v));

    /// <summary>奖励替换型：对齐本体原生首个 true 语义——首个返回 true 的副本把其 val 并入 rewards；后续 true 记日志保留首个。</summary>
    internal static bool TryReplaceDefaultRoomRewards(Player? me, Player player, List<Reward> rewards, AbstractRoom room)
    {
        if (me is null) return false;
        bool replaced = false;
        foreach (var ownType in OwnToVanilla.Keys)
        {
            if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
            var copy = EnsureCopy(ownType, me);
            if (copy is null) continue;
            var val = new List<Reward>();
            bool ok;
            try { ok = copy.TryReplaceDefaultRoomRewards(player, val, room); }
            catch (Exception e) { Log("奖励替换叠加失败 " + ownType.Name + ": " + e.Message); continue; }
            if (ok)
            {
                if (!replaced) { replaced = true; rewards.AddRange(val); }
                else { Log("奖励替换保留首个：" + ownType.Name + " 未并入"); }
            }
        }
        return replaced;
    }

    // ── 开局抽绑留痕（每局一次，便于实机核对）───────────────────────────────

    private static readonly HashSet<string> ReportedSeeds = new();

    /// <summary>该遗物本局被抽到的那件遗物类型名。allowForeign=true 时任意遗物都能当宿主（②全遗物叠加用）。</summary>
    internal static string? ResolveTargetName(Type ownType, bool allowForeign = false)
    {
        if (ownType is null) return null;
        if (OwnToVanilla.TryGetValue(ownType, out var bound)) return bound;
        if (!allowForeign && !AutoBindOwnTypes.Contains(ownType)) return null;
        if (AutoResolved.TryGetValue(ownType, out var cached)) return cached;
        var name = ResolveAutoVanillaName(ownType);
        if (name is not null) AutoResolved[ownType] = name;
        return name;
    }

    /// <summary>开局一次性上报：按三个开关做 ①②③，并留痕。同一局只做一次。</summary>
    internal static void ReportBindings(Player? me)
    {
        try
        {
            if (me?.Relics is null) return;
            var seed = CurrentRunSeed();
            if (!ReportedSeeds.Add("report:" + seed)) return;

            // 持有快照（发放会改 Relics，必须先拷出来再遍历）
            var held = new List<RelicModel>();
            foreach (var r in me.Relics) if (r is not null) held.Add(r);

            // 原子层"持有白名单"：没在手上的遗物，其原子词条一律不生效（③开全量后靠它兜底）
            GuAtomRouter.SetHeld(held.ConvertAll(r => r.GetType().Name));

            var keys = new HashSet<Type>(OwnToVanilla.Keys);
            foreach (var t in AutoBindOwnTypes) keys.Add(t);

            int granted = 0, atomAll = 0;
            var lines = new List<string>();

            // ① 蛊遗物本体叠加（真发放），受 ② 开关控制
            foreach (var ownType in keys)
            {
                if (!GuXianGuRelicUtil.Has(me, ownType)) continue;
                if (GuRelicBorrow.StartingTypes.Contains(ownType)) { lines.Add(ownType.Name + "→初始遗物(不叠)"); continue; }
                if (!GuModSettings.OverlayBorrow) { lines.Add(ownType.Name + "→开关关"); continue; }
                var vanilla = ResolveTargetName(ownType);
                if (vanilla is not null && GuRelicBorrow.Grant(me, vanilla, ownType.Name)) granted++;
                lines.Add(ownType.Name + "→" + (vanilla ?? "无"));
            }

            // ② 扩展到所有遗物：本体 + 第三方模组的持有遗物也各叠一件（真发放、隐藏）
            if (GuModSettings.OverlayBorrow)
            {
                foreach (var relic in held)
                {
                    var t = relic.GetType();
                    if (keys.Contains(t)) continue;                            // 蛊遗物上面已处理
                    if (GuRelicBorrow.IsBorrowed(relic)) continue;             // 不再套娃
                    if (GuRelicBorrow.StartingTypes.Contains(t)) continue;     // 初始遗物不叠
                    if (IsOwnRelic(t)) continue;
                    var target = ResolveTargetName(t, allowForeign: true);
                    if (target is not null && GuRelicBorrow.Grant(me, target, "[" + t.Name + "]")) granted++;
                }
            }

            // ③ 所有遗物随机分一个词条（含本体/第三方模组）
            if (GuModSettings.OverlayAtomAll)
            {
                foreach (var name in GuAtomRouter.HeldNames)
                {
                    if (GuAtomRouter.GetBinding(name) is not null) continue;
                    if (GuAtomGenerator.EnsureBinding(seed, name)) atomAll++;
                }
            }

            GD.Print("[本体叠加] 开局留痕 种子=" + (seed.Length > 0 ? seed : "<无局种子>")
                + " 持有 " + lines.Count + " 件 / 真发放 " + granted + " 件 / 全遗物词条 +" + atomAll
                + "（①" + (GuModSettings.OverlayAtomGu ? "开" : "关")
                + " ②" + (GuModSettings.OverlayBorrow ? "开" : "关")
                + " ③" + (GuModSettings.OverlayAtomAll ? "开" : "关") + "）: " + string.Join(", ", lines));
        }
        catch (Exception e) { Log("开局留痕失败: " + e.Message); }
    }

    // ── 战斗内在场白名单建桶（P3-5）：遗物 / 卡牌 / Power 三域类型名快照 ──
    // 口径：遍历当前战斗态 Players（遗物栏 + 全牌堆）与 Creatures（Power 列表），
    // 收集 Type.Name 喂进 Router 在场桶；无战斗态时不建桶（IsHeld 保持 fail-open 原行为）。
    internal static void RefreshPresence(ICombatState? state)
    {
        if (state is null) return;
        try
        {
            var relics = new HashSet<string>(System.StringComparer.Ordinal);
            var cards = new HashSet<string>(System.StringComparer.Ordinal);
            var powers = new HashSet<string>(System.StringComparer.Ordinal);

            foreach (var player in state.Players)
            {
                if (player is null) continue;
                if (player.Relics is not null)
                    foreach (var relic in player.Relics)
                        if (relic is not null) relics.Add(relic.GetType().Name);
                var pcs = player.PlayerCombatState;
                if (pcs is not null)
                    foreach (var pile in pcs.AllPiles)
                        if (pile is not null && pile.Cards is not null)
                            foreach (var card in pile.Cards)
                                if (card is not null) cards.Add(card.GetType().Name);
            }
            foreach (var creature in state.Creatures)
            {
                if (creature is null || creature.Powers is null) continue;
                foreach (var power in creature.Powers)
                    if (power is not null) powers.Add(power.GetType().Name);
            }

            GuAtomRouter.SetHeld(AtomOwnerKind.Relic, relics);
            GuAtomRouter.SetHeld(AtomOwnerKind.Card, cards);
            GuAtomRouter.SetHeld(AtomOwnerKind.Power, powers);
        }
        catch (Exception e) { Log("在场白名单建桶失败: " + e.Message); }
    }

    /// <summary>Power 域遍历：单个 Power 实例按类型跑指定 Hook/槽位的原子叠加（跳过怪物元数据牌）。</summary>
    internal static decimal ApplyPowerAtom(decimal result, PowerModel? power, string hookKey, string slot)
    {
        if (power is null || IsMonsterMetaPower(power, null)) return result;
        return GuAtomExecutor.Apply(result, AtomOwnerKind.Power, power.GetType().Name, hookKey, slot);
    }

    // ── 日志 ──────────────────────────────────────────────────────────────

    private static readonly HashSet<string> LoggedOnce = new();

    internal static void Log(string msg)
    {
        try { if (LoggedOnce.Add(msg)) Godot.GD.PrintErr("[本体叠加] " + msg); } catch { }
    }
}

// ═══════════════ 框架自包含 Hook 挂接（绑定表为空时空跑，下批填绑定表即生效）═══════════════

/// <summary>开战：分发本体 BeforeCombatStart。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuOverlayCombatStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(IRunState runState, ICombatState? combatState)
    {
        try
        {
            var me = runState is null ? null : LocalContext.GetMe(runState);
            GuRelicOverlay.ReportBindings(me);
            GuRelicOverlay.RefreshPresence(combatState);
            _ = GuRelicOverlay.BeforeCombatStart(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("开战叠加挂接失败: " + e.Message); }
    }
}

/// <summary>战后：分发本体 AfterCombatEnd，并清战斗内副本缓存。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
internal static class GuOverlayCombatEndPatch
{
    [HarmonyPostfix]
    private static void AfterEnd(IRunState runState, ICombatState? combatState, CombatRoom room)
    {
        try
        {
            var me = combatState is not null ? LocalContext.GetMe(combatState) : (runState is null ? null : LocalContext.GetMe(runState));
            _ = GuRelicOverlay.AfterCombatEnd(me, room);
            GuAtomRouter.ClearHeld();
        }
        catch (Exception e) { GuRelicOverlay.Log("战后叠加挂接失败: " + e.Message); }
    }
}

/// <summary>进房：分发本体 AfterRoomEntered。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
internal static class GuOverlayRoomEnteredPatch
{
    [HarmonyPostfix]
    private static void AfterEntered(IRunState runState, AbstractRoom room)
    {
        try
        {
            var me = runState is null ? null : LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterRoomEntered(me, room);
        }
        catch (Exception e) { GuRelicOverlay.Log("进房叠加挂接失败: " + e.Message); }
    }
}

/// <summary>回合开始：分发本体 AfterSideTurnStart。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuOverlaySideTurnStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(ICombatState combatState, CombatSide side, IReadOnlyList<Creature> participants)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterSideTurnStart(me, side, participants, combatState);
            GuRelicOverlay.RefreshPresence(combatState);
        }
        catch (Exception e) { GuRelicOverlay.Log("回合开始叠加挂接失败: " + e.Message); }
    }
}

/// <summary>回合结束：分发本体 AfterSideTurnEnd。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
internal static class GuOverlaySideTurnEndPatch
{
    [HarmonyPostfix]
    private static void AfterEnd(ICombatState combatState, CombatSide side, IEnumerable<Creature> participants)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterSideTurnEnd(me, side, participants);
        }
        catch (Exception e) { GuRelicOverlay.Log("回合结束叠加挂接失败: " + e.Message); }
    }
}

/// <summary>出牌后：分发本体 AfterCardPlayed。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
internal static class GuOverlayCardPlayedPatch
{
    [HarmonyPostfix]
    private static void AfterPlayed(ICombatState combatState, PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterCardPlayed(me, choiceContext, cardPlay);
            GuRelicOverlay.RefreshPresence(combatState);
        }
        catch (Exception e) { GuRelicOverlay.Log("出牌叠加挂接失败: " + e.Message); }
    }
}

// ═══════════════ 返回值型（透传）叠加挂接：本体链跑完后再链式过副本 ═══════════════

/// <summary>能量获取：副本链叠加。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyEnergyGain))]
internal static class GuOverlayEnergyGainPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, ref decimal __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ModifyEnergyGain(me, __result);
            __result = GuAtomExecutor.Apply(__result, "ModifyEnergyGain", "能量获取");
        }
        catch (Exception e) { GuRelicOverlay.Log("能量叠加挂接失败: " + e.Message); }
    }
}

/// <summary>金币获取：副本链叠加。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyGoldGained))]
internal static class GuOverlayGoldGainedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, Player player, ref decimal __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : (combatState is not null ? LocalContext.GetMe(combatState) : LocalContext.GetMe(runState));
            __result = GuRelicOverlay.ModifyGoldGained(me, __result);
            __result = GuAtomExecutor.Apply(__result, "ModifyGoldGained", "金币");
        }
        catch (Exception e) { GuRelicOverlay.Log("金币叠加挂接失败: " + e.Message); }
    }
}

/// <summary>抽牌数：副本链叠加。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyHandDraw))]
internal static class GuOverlayHandDrawPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, ref decimal __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ModifyHandDraw(me, __result);
            __result = GuAtomExecutor.Apply(__result, "ModifyHandDraw", "抽牌数");
            // Power 域玩家侧抽牌数（GuSpeedPower 等；元数据牌由 ApplyPowerAtom 内部跳过）。
            if (GuModSettings.AtomPowerEnabled && me?.Creature is not null)
                foreach (var pw in me.Creature.Powers)
                    __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyHandDraw", "抽牌数");
        }
        catch (Exception e) { GuRelicOverlay.Log("抽牌叠加挂接失败: " + e.Message); }
    }
}

/// <summary>最大能量：副本链叠加。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMaxEnergy))]
internal static class GuOverlayMaxEnergyPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, ref decimal __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ModifyMaxEnergy(me, __result);
            __result = GuAtomExecutor.Apply(__result, "ModifyMaxEnergy", "最大能量");
            // Power 域玩家侧最大能量（GuMaxEnergyPower 等；元数据牌由 ApplyPowerAtom 内部跳过）。
            if (GuModSettings.AtomPowerEnabled && me?.Creature is not null)
                foreach (var pw in me.Creature.Powers)
                    __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyMaxEnergy", "最大能量");
        }
        catch (Exception e) { GuRelicOverlay.Log("最大能量叠加挂接失败: " + e.Message); }
    }
}

/// <summary>获得遗物：触发本体副本 AfterObtained 一次性效果。</summary>
[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain),
    new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
internal static class GuOverlayObtainPatch
{
    [HarmonyPostfix]
    private static void AfterObtain(RelicModel relic, Player player)
    {
        try { GuRelicOverlay.AfterObtained(relic, player); }
        catch (Exception e) { GuRelicOverlay.Log("获得叠加挂接失败: " + e.Message); }
    }
}

// ═══════════════ 返回值型（加/乘法）叠加挂接：本体链跑完后再链式过副本 ═══════════════

/// <summary>伤害：按标志跑副本加法/乘法/Late 链。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class GuOverlayDamagePatch
{
    [HarmonyPostfix]
    private static void After(ICombatState? combatState, Creature? target, Creature? dealer,
        ValueProp props, CardModel? cardSource, CardPlay? cardPlay,
        ModifyDamageHookType modifyDamageHookType, ref decimal __result)
    {
        try
        {
            var me = combatState is null ? null : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ModifyDamage(me, target, dealer, __result,
                props, cardSource, cardPlay, modifyDamageHookType);
            // 路线 B 执行层（#192 补槽）：原子在副本链结果之上叠加，不替换副本效果。
            __result = GuAtomExecutor.Apply(__result, "ModifyDamage", "伤害");
            // 乘段（路 A 绝对系数 ≥1 增伤）：副本链 Multiplicative 段跑完后再叠；减伤倍率（<1）方向通路待接。
            if (modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative))
                __result = GuAtomExecutor.Apply(__result, "ModifyDamage", "伤害倍率");
            // 减伤倍率（<1，遗物护甲类）：仅我方主角受击（target=me）时消费，避免打怪时自减伤害。
            if (modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative) && target is not null && LocalContext.IsMe(target))
                __result = GuAtomExecutor.Apply(__result, "ModifyDamage", "减伤倍率");
            // R704 扩域：卡牌域按宿主卡牌类型叠词条（非我方卡在绑定表无匹配，原样返回）。
            if (GuModSettings.AtomCardEnabled && cardSource is not null)
            {
                __result = GuAtomExecutor.Apply(__result, AtomOwnerKind.Card, cardSource.GetType().Name, "ModifyDamage", "伤害");
                if (modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative))
                    __result = GuAtomExecutor.Apply(__result, AtomOwnerKind.Card, cardSource.GetType().Name, "ModifyDamage", "伤害倍率");
            }
            // R796 扩域：Power 域遍历 dealer/target 身上的 Power，按 Power 类型叠词条（元数据牌已跳过）。
            if (GuModSettings.AtomPowerEnabled)
            {
                bool mul = modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative);
                if (dealer is not null)
                    foreach (var pw in dealer.Powers)
                    {
                        __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyDamage", "伤害");
                        if (mul)
                        {
                            __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyDamage", "伤害倍率");
                            __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyDamage", "减伤倍率");
                        }
                    }
                if (target is not null)
                    foreach (var pw in target.Powers)
                    {
                        __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyDamage", "伤害");
                        if (mul)
                        {
                            __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyDamage", "伤害倍率");
                            __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyDamage", "减伤倍率");
                        }
                    }
            }
        }
        catch (Exception e) { GuRelicOverlay.Log("伤害叠加挂接失败: " + e.Message); }
    }
}

/// <summary>格挡：副本加法后乘法链。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyBlock))]
internal static class GuOverlayBlockPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature target,
        ValueProp props, CardModel? cardSource, CardPlay? cardPlay, ref decimal __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ModifyBlock(me, target, __result, props, cardSource, cardPlay);
            // 路线 B 执行层（#192 补槽）：格挡同上，叠加语义。
            __result = GuAtomExecutor.Apply(__result, "ModifyBlock", "格挡");
            // 乘段（路 A 绝对系数 ≥1 增挡）：副本链乘法段跑完后再叠。
            __result = GuAtomExecutor.Apply(__result, "ModifyBlock", "格挡倍率");
            // R704 扩域：卡牌域按宿主卡牌类型叠词条。
            if (GuModSettings.AtomCardEnabled && cardSource is not null)
            {
                __result = GuAtomExecutor.Apply(__result, AtomOwnerKind.Card, cardSource.GetType().Name, "ModifyBlock", "格挡");
                __result = GuAtomExecutor.Apply(__result, AtomOwnerKind.Card, cardSource.GetType().Name, "ModifyBlock", "格挡倍率");
            }
            // R796 扩域：Power 域遍历 target（格挡承受方）身上的 Power，按类型叠格挡词条。
            if (GuModSettings.AtomPowerEnabled && target is not null)
                foreach (var pw in target.Powers)
                {
                    __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyBlock", "格挡");
                    __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyBlock", "格挡倍率");
                }
        }
        catch (Exception e) { GuRelicOverlay.Log("格挡叠加挂接失败: " + e.Message); }
    }
}

// ═══════════════ 高频事件型叠加挂接 ═══════════════

/// <summary>回合开始前：分发本体 BeforeSideTurnStart。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeSideTurnStart))]
internal static class GuOverlayBeforeSideTurnStartPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CombatSide side, IReadOnlyList<Creature> participants)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeSideTurnStart(me, side, participants, combatState);
        }
        catch (Exception e) { GuRelicOverlay.Log("回合开始前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>玩家回合开始：分发本体 AfterPlayerTurnStart。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
internal static class GuOverlayPlayerTurnStartPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterPlayerTurnStart(me, choiceContext, player);
        }
        catch (Exception e) { GuRelicOverlay.Log("玩家回合开始叠加挂接失败: " + e.Message); }
    }
}

/// <summary>抽牌前：分发本体 BeforeHandDraw。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeHandDraw))]
internal static class GuOverlayBeforeHandDrawPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, PlayerChoiceContext playerChoiceContext)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeHandDraw(me, player, playerChoiceContext, combatState);
        }
        catch (Exception e) { GuRelicOverlay.Log("抽牌前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>回合结束前：分发本体 BeforeSideTurnEnd。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeSideTurnEnd))]
internal static class GuOverlayBeforeSideTurnEndPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CombatSide side, IEnumerable<Creature> participants)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeSideTurnEnd(me, side, participants);
        }
        catch (Exception e) { GuRelicOverlay.Log("回合结束前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>受击后：分发本体 AfterDamageReceived。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDamageReceived))]
internal static class GuOverlayDamageReceivedPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, IRunState runState, ICombatState? combatState,
        Creature target, DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        try
        {
            var me = combatState is not null ? LocalContext.GetMe(combatState) : LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterDamageReceived(me, choiceContext, target, result, props, dealer, cardSource);
        }
        catch (Exception e) { GuRelicOverlay.Log("受击叠加挂接失败: " + e.Message); }
    }
}

/// <summary>战斗胜利：分发本体 AfterCombatVictory。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatVictory))]
internal static class GuOverlayCombatVictoryPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, CombatRoom room)
    {
        try
        {
            var me = combatState is not null ? LocalContext.GetMe(combatState) : LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterCombatVictory(me, room);
        }
        catch (Exception e) { GuRelicOverlay.Log("战斗胜利叠加挂接失败: " + e.Message); }
    }
}

/// <summary>出牌前：分发本体 BeforeCardPlayed。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCardPlayed))]
internal static class GuOverlayBeforeCardPlayedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardPlay cardPlay)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeCardPlayed(me, cardPlay);
        }
        catch (Exception e) { GuRelicOverlay.Log("出牌前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>弃牌后：分发本体 AfterCardDiscarded。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardDiscarded))]
internal static class GuOverlayAfterCardDiscardedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, CardModel card)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterCardDiscarded(me, choiceContext, card);
        }
        catch (Exception e) { GuRelicOverlay.Log("弃牌叠加挂接失败: " + e.Message); }
    }
}

/// <summary>耗尽后：分发本体 AfterCardExhausted。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardExhausted))]
internal static class GuOverlayAfterCardExhaustedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, CardModel card, bool causedByEthereal)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterCardExhausted(me, choiceContext, card, causedByEthereal);
        }
        catch (Exception e) { GuRelicOverlay.Log("耗尽叠加挂接失败: " + e.Message); }
    }
}

/// <summary>抽牌后：分发本体 AfterCardDrawn。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardDrawn))]
internal static class GuOverlayAfterCardDrawnPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, CardModel card, bool fromHandDraw)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterCardDrawn(me, choiceContext, card, fromHandDraw);
            GuRelicOverlay.RefreshPresence(combatState);
        }
        catch (Exception e) { GuRelicOverlay.Log("抽牌后叠加挂接失败: " + e.Message); }
    }
}

// ═══════════════ Power 增减 / 休息站回血 数值型叠加挂接 ═══════════════

/// <summary>施加 Power 数值：副本加法后乘法链。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyPowerAmountGiven))]
internal static class GuOverlayPowerGivenPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PowerModel power, Creature giver,
        Creature? target, CardModel? cardSource, ref decimal __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            // 怪物道痕体系的元数据牌层数按公式定值，不遗物叠加、也不走原子执行器。
            if (GuRelicOverlay.IsMonsterMetaPower(power, target)) return;
            __result = GuRelicOverlay.ModifyPowerAmountGiven(me, power, giver, __result, target, cardSource);
            // 路线 B 执行层（#192 补槽）：Power 层数同上，叠加语义。
            __result = GuAtomExecutor.Apply(__result, "ModifyPowerAmountGiven", "Power层数");
            // R704 扩域：Power 域按宿主 Power 类型叠词条（怪物元数据牌已在上方 return 排除）。
            if (GuModSettings.AtomPowerEnabled && power is not null)
                __result = GuAtomExecutor.Apply(__result, AtomOwnerKind.Power, power.GetType().Name, "ModifyPowerAmountGiven", "Power层数");
        }
        catch (Exception e) { GuRelicOverlay.Log("Power施加叠加挂接失败: " + e.Message); }
    }
}

/// <summary>接收 Power 数值：副本 TryModify 覆盖链。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyPowerAmountReceived))]
internal static class GuOverlayPowerReceivedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PowerModel canonicalPower, Creature target,
        Creature? giver, ref decimal __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            // 元数据牌同样不走接收侧覆盖链（与施加侧同一排除口径）。
            if (GuRelicOverlay.IsMonsterMetaPower(canonicalPower, target)) return;
            __result = GuRelicOverlay.ModifyPowerAmountReceived(me, canonicalPower, target, __result, giver);
            // R704 扩域：Power 域按宿主 Power 类型叠词条（元数据牌已在上方 return 排除）。
            if (GuModSettings.AtomPowerEnabled && canonicalPower is not null)
                __result = GuAtomExecutor.Apply(__result, AtomOwnerKind.Power, canonicalPower.GetType().Name, "ModifyPowerAmountReceived", "Power层数");
        }
        catch (Exception e) { GuRelicOverlay.Log("Power接收叠加挂接失败: " + e.Message); }
    }
}

/// <summary>休息站回血：副本透传链。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyRestSiteHealAmount))]
internal static class GuOverlayRestSiteHealPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Creature creature, ref decimal __result)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ModifyRestSiteHealAmount(me, creature, __result);
            // 执行层补槽：回血原子叠加（此前 SlotValues 有「回血」档但无接线 ⇒ 死原子）
            __result = GuAtomExecutor.Apply(__result, "ModifyRestSiteHealAmount", "回血");
        }
        catch (Exception e) { GuRelicOverlay.Log("休息站回血叠加挂接失败: " + e.Message); }
    }
}

// ═══════════════ 布尔型叠加挂接（AND 阻止 / OR 触发）═══════════════
// 复合口径照搬本体 Hook 语义：AND 任一副本 false 即阻止；OR 任一副本 true 即触发；
// 本体链已定结果时副本链不再判。带 out 阻止者/来源者的，副本阻止/触发时回写。

/// <summary>是否允许攻击目标：AND 阻止型（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAllowHitting))]
internal static class GuOverlayAllowHittingPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature creature, ref bool __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldAllowHitting(creature), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("允许攻击叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否清空格挡：AND 阻止型（combatState，out preventer）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldClearBlock))]
internal static class GuOverlayClearBlockPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature creature, ref bool __result, ref AbstractModel? preventer)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            bool ok = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldClearBlock(creature), out var blocker);
            if (!ok && preventer is null && blocker is not null) preventer = blocker;
            __result = ok;
        }
        catch (Exception e) { GuRelicOverlay.Log("清格挡叠加挂接失败: " + e.Message); }
    }
}

/// <summary>死亡后是否从战斗移除：AND 型（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldCreatureBeRemovedFromCombatAfterDeath))]
internal static class GuOverlayCreatureRemovedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature creature, ref bool __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldCreatureBeRemovedFromCombatAfterDeath(creature), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("死后移除叠加挂接失败: " + e.Message); }
    }
}

/// <summary>状态牌是否触发：AND 型（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldEtherealTrigger))]
internal static class GuOverlayEtherealTriggerPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, ref bool __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldEtherealTrigger(card), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("状态触发叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否洗牌：AND 型（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldFlush))]
internal static class GuOverlayFlushPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldFlush(player), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("洗牌叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否获得星数：AND 型（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldGainStars))]
internal static class GuOverlayGainStarsPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, decimal amount, Player player, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldGainStars(amount, player), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("星数叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否允许出牌：AND 阻止型（combatState，out preventer）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldPlay))]
internal static class GuOverlayPlayPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, ref bool __result, ref AbstractModel? preventer, AutoPlayType autoPlayType)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            bool ok = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldPlay(card, autoPlayType), out var blocker);
            if (!ok && preventer is null && blocker is not null) preventer = blocker;
            __result = ok;
        }
        catch (Exception e) { GuRelicOverlay.Log("出牌判定叠加挂接失败: " + e.Message); }
    }
}

/// <summary>回合开始是否重置能量：AND 型（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldPlayerResetEnergy))]
internal static class GuOverlayResetEnergyPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldPlayerResetEnergy(player), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("能量重置叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否抽牌：AND 阻止型（combatState，out modifier）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldDraw))]
internal static class GuOverlayDrawPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, bool fromHandDraw, ref bool __result, ref AbstractModel? modifier)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            bool ok = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldDraw(player, fromHandDraw), out var blocker);
            if (!ok && modifier is null && blocker is not null) modifier = blocker;
            __result = ok;
        }
        catch (Exception e) { GuRelicOverlay.Log("抽牌判定叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否允许选中目标：AND 阻止型（combatState，out preventer）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAllowTargeting))]
internal static class GuOverlayAllowTargetingPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature target, ref bool __result, ref AbstractModel? preventer)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            bool ok = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldAllowTargeting(target), out var blocker);
            if (!ok && preventer is null && blocker is not null) preventer = blocker;
            __result = ok;
        }
        catch (Exception e) { GuRelicOverlay.Log("选目标叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否加入牌组：AND 阻止型（runState，out preventer）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAddToDeck))]
internal static class GuOverlayAddToDeckPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, CardModel card, ref bool __result, ref AbstractModel? preventer)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            bool ok = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldAddToDeck(card), out var blocker);
            if (!ok && preventer is null && blocker is not null) preventer = blocker;
            __result = ok;
        }
        catch (Exception e) { GuRelicOverlay.Log("入牌组叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否禁用其余休息站选项：AND 型（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldDisableRemainingRestSiteOptions))]
internal static class GuOverlayDisableRestSitePatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldDisableRemainingRestSiteOptions(player), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("休息站选项叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否生成宝藏：AND 型（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldGenerateTreasure))]
internal static class GuOverlayGenerateTreasurePatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldGenerateTreasure(player), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("宝藏叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否获取药水：AND 型（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldProcurePotion))]
internal static class GuOverlayProcurePotionPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, PotionModel potion, Player player, ref bool __result)
    {
        try
        {
            var me = combatState is not null ? LocalContext.GetMe(combatState) : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldProcurePotion(potion, player), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("药水获取叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否进入下一地图点：AND 型（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldProceedToNextMapPoint))]
internal static class GuOverlayProceedMapPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ref bool __result)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldProceedToNextMapPoint(), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("地图推进叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否允许移除商店牌：AND 型（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAllowMerchantCardRemoval))]
internal static class GuOverlayMerchantRemovalPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldAllowMerchantCardRemoval(player), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("商店移除叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否死亡：AND 阻止型（runState+combatState，out preventer；含 Late 段）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldDie))]
internal static class GuOverlayDiePatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, Creature creature, ref bool __result, ref AbstractModel? preventer)
    {
        try
        {
            var me = combatState is not null ? LocalContext.GetMe(combatState) : LocalContext.GetMe(runState);
            bool ok = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldDie(creature) && c.ShouldDieLate(creature), out var blocker);
            if (!ok && preventer is null && blocker is not null) preventer = blocker;
            __result = ok;
        }
        catch (Exception e) { GuRelicOverlay.Log("死亡判定叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否用星数付超额能量：OR 触发型（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldPayExcessEnergyCostWithStars))]
internal static class GuOverlayPayStarsPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainOr(me, __result, c => c.ShouldPayExcessEnergyCostWithStars(player), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("星数付费叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否阻止战斗结束：OR 触发型（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldStopCombatFromEnding))]
internal static class GuOverlayStopCombatPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, ref bool __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainOr(me, __result, c => c.ShouldStopCombatFromEnding(), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("战斗结束叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否额外回合：OR 触发型（combatState，out source；先 Early 后 Normal）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldTakeExtraTurn))]
internal static class GuOverlayExtraTurnPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, ref bool __result, ref AbstractModel? source)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            bool extra = GuRelicOverlay.ChainOr(me, __result, c => c.ShouldTakeExtraTurnEarly(player) || c.ShouldTakeExtraTurn(player), out var src);
            if (extra && source is null && src is not null) source = src;
            __result = extra;
        }
        catch (Exception e) { GuRelicOverlay.Log("额外回合叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否免费旅行：OR 触发型（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAllowFreeTravel))]
internal static class GuOverlayFreeTravelPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ref bool __result)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainOr(me, __result, c => c.ShouldAllowFreeTravel(), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("免费旅行叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否附加状态：AND 阻止型（combatState，AfflictionModel 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAfflict))]
internal static class GuOverlayAfflictPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, AfflictionModel affliction, ref bool __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldAfflict(card, affliction), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("状态附加叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否允许先古事件：AND 阻止型（runState，AncientEventModel 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAllowAncient))]
internal static class GuOverlayAllowAncientPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, AncientEventModel ancient, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldAllowAncient(player, ancient), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("先古事件叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否允许多选牌奖：OR 触发型（runState，CardReward 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAllowSelectingMoreCardRewards))]
internal static class GuOverlayMoreCardRewardsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, CardReward reward, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainOr(me, __result, c => c.ShouldAllowSelectingMoreCardRewards(player, reward), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("多奖牌选择叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否补货商店条目：OR 触发型（runState，MerchantEntry 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldRefillMerchantEntry))]
internal static class GuOverlayRefillMerchantPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, MerchantEntry entry, Player player, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainOr(me, __result, c => c.ShouldRefillMerchantEntry(entry, player), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("商店补货叠加挂接失败: " + e.Message); }
    }
}

/// <summary>是否强制药水奖励：OR 触发型（runState，RoomType 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldForcePotionReward))]
internal static class GuOverlayForcePotionRewardPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, RoomType roomType, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainOr(me, __result, c => c.ShouldForcePotionReward(player, roomType), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("强制药水奖励叠加挂接失败: " + e.Message); }
    }
}

/// <summary>死亡时状态是否移除：AND 阻止型（无 state 入参，me 从 power.CombatState 解析；无战斗状态时保留本体 true 不遍历）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldPowerBeRemovedOnDeath))]
internal static class GuOverlayPowerDeathPatch
{
    [HarmonyPostfix]
    private static void After(PowerModel power, ref bool __result)
    {
        try
        {
            var state = power?.CombatState;
            if (state is null) return;
            var me = LocalContext.GetMe(state);
            __result = GuRelicOverlay.ChainAnd(me, __result, c => c.ShouldPowerBeRemovedOnDeath(power), out _);
        }
        catch (Exception e) { GuRelicOverlay.Log("死亡移除状态叠加挂接失败: " + e.Message); }
    }
}

// ═══════════════ 透传型数值叠加（基类默认返回原值，副本链 result = copy.Xxx(...)）═══════════════

/// <summary>攻击段数：透传型（combatState，AttackCommand 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyAttackHitCount))]
internal static class GuOverlayAttackHitCountPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, AttackCommand attackCommand, int originalHitCount, ref decimal __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            int hits = GuRelicOverlay.ChainPassThroughGeneric(me, originalHitCount, (c, v) => c.ModifyAttackHitCount(attackCommand, v));
            __result = hits;
        }
        catch (Exception e) { GuRelicOverlay.Log("攻击段数叠加挂接失败: " + e.Message); }
    }
}

/// <summary>出牌次数：透传型（combatState，out modifyingModels 不回填，本体链已记）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardPlayCount))]
internal static class GuOverlayCardPlayCountPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, int playCount, Creature? target, ref int __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, playCount, (c, v) => c.ModifyCardPlayCount(card, target, v));
        }
        catch (Exception e) { GuRelicOverlay.Log("出牌次数叠加挂接失败: " + e.Message); }
    }
}

/// <summary>球被动触发次数：透传型（combatState，OrbModel 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyOrbPassiveTriggerCount))]
internal static class GuOverlayOrbPassiveTriggerPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, OrbModel orb, int triggerCount, ref int __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, triggerCount, (c, v) => c.ModifyOrbPassiveTriggerCounts(orb, v));
        }
        catch (Exception e) { GuRelicOverlay.Log("球被动触发叠加挂接失败: " + e.Message); }
    }
}

/// <summary>牌奖升级概率：透传型（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardRewardUpgradeOdds))]
internal static class GuOverlayUpgradeOddsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, CardModel card, decimal originalOdds, ref decimal __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, originalOdds, (c, v) => c.ModifyCardRewardUpgradeOdds(player, card, v));
        }
        catch (Exception e) { GuRelicOverlay.Log("升级概率叠加挂接失败: " + e.Message); }
    }
}

/// <summary>商店价格：透传型（runState，MerchantEntry 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMerchantPrice))]
internal static class GuOverlayMerchantPricePatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, MerchantEntry entry, decimal result, ref decimal __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, result, (c, v) => c.ModifyMerchantPrice(player, entry, v));
        }
        catch (Exception e) { GuRelicOverlay.Log("商店价格叠加挂接失败: " + e.Message); }
    }
}

/// <summary>球数值：透传型（combatState，OrbModel 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyOrbValue))]
internal static class GuOverlayOrbValuePatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, OrbModel orb, decimal amount, ref decimal __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, amount, (c, v) => c.ModifyOrbValue(orb, v));
            // 执行层补槽：Orb 值原子叠加（此前无接线 ⇒ 死原子）
            __result = GuAtomExecutor.Apply(__result, "ModifyOrbValue", "Orb值");
        }
        catch (Exception e) { GuRelicOverlay.Log("球数值叠加挂接失败: " + e.Message); }
    }
}

/// <summary>召唤数量：透传型（combatState，AbstractModel? source 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifySummonAmount))]
internal static class GuOverlaySummonAmountPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player summoner, decimal amount, AbstractModel? source, ref decimal __result)
    {
        try
        {
            var me = LocalContext.IsMe(summoner) ? summoner : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, amount, (c, v) => c.ModifySummonAmount(summoner, v, source));
            // 执行层补槽：召唤量原子叠加（此前无接线 ⇒ 死原子）
            __result = GuAtomExecutor.Apply(__result, "ModifySummonAmount", "召唤量");
        }
        catch (Exception e) { GuRelicOverlay.Log("召唤数量叠加挂接失败: " + e.Message); }
    }
}

/// <summary>牌面 X 数值：透传型（combatState，CardModel 入参）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyXValue))]
internal static class GuOverlayXValuePatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, int originalValue, ref int __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, originalValue, (c, v) => c.ModifyXValue(card, v));
        }
        catch (Exception e) { GuRelicOverlay.Log("X数值叠加挂接失败: " + e.Message); }
    }
}

// ═══════════════ 透传型对象/枚举/集合叠加（R414）═══════════════

/// <summary>商店卡池：透传型（runState，Player 入参；基类默认原样返回 options）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMerchantCardPool))]
internal static class GuOverlayMerchantCardPoolPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, IEnumerable<CardModel> options, ref IEnumerable<CardModel> __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, options, (c, v) => c.ModifyMerchantCardPool(player, v));
        }
        catch (Exception e) { GuRelicOverlay.Log("商店卡池叠加挂接失败: " + e.Message); }
    }
}

/// <summary>商店卡稀有度：透传型（runState，Player 入参；基类默认原样返回 rarity）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMerchantCardRarity))]
internal static class GuOverlayMerchantCardRarityPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, CardRarity rarity, ref CardRarity __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, rarity, (c, v) => c.ModifyMerchantCardRarity(player, v));
        }
        catch (Exception e) { GuRelicOverlay.Log("商店稀有度叠加挂接失败: " + e.Message); }
    }
}

/// <summary>下一事件：透传型（runState，无 Player 入参；基类默认原样返回 currentEvent）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyNextEvent))]
internal static class GuOverlayNextEventPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, EventModel currentEvent, ref EventModel __result)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, currentEvent, (c, v) => c.ModifyNextEvent(v));
        }
        catch (Exception e) { GuRelicOverlay.Log("下一事件叠加挂接失败: " + e.Message); }
    }
}

/// <summary>未开房间类型概率增量：透传型（runState，RoomType 入参；基类默认原样返回 oddsIncrease）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyOddsIncreaseForUnrolledRoomType))]
internal static class GuOverlayOddsIncreasePatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, RoomType roomType, float oddsIncrease, ref float __result)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, oddsIncrease, (c, v) => c.ModifyOddsIncreaseForUnrolledRoomType(roomType, v));
        }
        catch (Exception e) { GuRelicOverlay.Log("房间概率叠加挂接失败: " + e.Message); }
    }
}

/// <summary>未格挡伤害目标：透传型（combatState 可空；基类默认原样返回 target）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyUnblockedDamageTarget))]
internal static class GuOverlayUnblockedTargetPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState? combatState, Creature originalTarget, decimal amount, ValueProp props, Creature? dealer, ref Creature __result)
    {
        try
        {
            var me = combatState is null ? null : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, originalTarget, (c, v) => c.ModifyUnblockedDamageTarget(v, amount, props, dealer));
        }
        catch (Exception e) { GuRelicOverlay.Log("未格挡目标叠加挂接失败: " + e.Message); }
    }
}

/// <summary>格挡前伤害目标：透传型（combatState 可空；副本首参 originalTarget 固定，次参为链上当前目标；基类默认返回 target）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyPreBlockDamageTarget))]
internal static class GuOverlayPreBlockTargetPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState? combatState, Creature originalTarget, decimal amount, ValueProp props, Creature? dealer, ref Creature? __result)
    {
        try
        {
            var me = combatState is null ? null : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, (Creature?)null, (c, v) => c.ModifyPreBlockDamageTarget(originalTarget, v, amount, props, dealer));
        }
        catch (Exception e) { GuRelicOverlay.Log("格挡前目标叠加挂接失败: " + e.Message); }
    }
}

// ═══════════════ TryModify 覆盖型 / 集合原地改型（R415）═══════════════
// 覆盖型：副本链 `cost` 逐副本传下（本体不判 bool，false 时 out=当前值）；
// 集合型：副本原地改引用集合，返回 bool 仅记 modifiers，我方不回填 modifiers（本体链已记）。

/// <summary>战斗内能量费用：TryModify 覆盖链（combatState；Normal 全量 → Late 全量）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyEnergyCostInCombat))]
internal static class GuOverlayEnergyCostPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, decimal originalCost, ref decimal __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ModifyEnergyCost(me, card, originalCost);
        }
        catch (Exception e) { GuRelicOverlay.Log("能量费用叠加挂接失败: " + e.Message); }
    }
}

/// <summary>星级费用：TryModify 覆盖链（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyStarCost))]
internal static class GuOverlayStarCostPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, decimal originalCost, ref decimal __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ModifyStarCost(me, card, originalCost);
        }
        catch (Exception e) { GuRelicOverlay.Log("星级费用叠加挂接失败: " + e.Message); }
    }
}

/// <summary>战斗内关键词集合：集合原地改型（combatState；ISet&lt;CardKeyword&gt; 直接增删）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyKeywordsInCombat))]
internal static class GuOverlayKeywordsPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, ISet<CardKeyword> keywords)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            GuRelicOverlay.RunSync(me, c => c.TryModifyKeywordsInCombat(card, keywords));
        }
        catch (Exception e) { GuRelicOverlay.Log("关键词集合叠加挂接失败: " + e.Message); }
    }
}

/// <summary>休息站选项：集合原地改型（runState + Player；ICollection&lt;RestSiteOption&gt; 直接增删）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyRestSiteOptions))]
internal static class GuOverlayRestSiteOptionsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, ICollection<RestSiteOption> options)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            GuRelicOverlay.RunSync(me, c => c.TryModifyRestSiteOptions(player, options));
        }
        catch (Exception e) { GuRelicOverlay.Log("休息站选项叠加挂接失败: " + e.Message); }
    }
}

/// <summary>休息站回血奖励：集合原地改型（runState + Player；List&lt;Reward&gt; 直接增删）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyRestSiteHealRewards))]
internal static class GuOverlayRestSiteHealRewardsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, List<Reward> rewards, bool isMimicked)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            GuRelicOverlay.RunSync(me, c => c.TryModifyRestSiteHealRewards(player, rewards, isMimicked));
        }
        catch (Exception e) { GuRelicOverlay.Log("休息站回血奖励叠加挂接失败: " + e.Message); }
    }
}

/// <summary>房间奖励：集合原地改型（runState + Player；Normal 全量 → Late 全量，List&lt;Reward&gt; 直接增删）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyRewards))]
internal static class GuOverlayRewardsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, List<Reward> rewards, AbstractRoom? room)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            GuRelicOverlay.RunSync(me, c => c.TryModifyRewards(player, rewards, room));
            GuRelicOverlay.RunSync(me, c => c.TryModifyRewardsLate(player, rewards, room));
        }
        catch (Exception e) { GuRelicOverlay.Log("房间奖励叠加挂接失败: " + e.Message); }
    }
}

// ═══════════ 第二批：对象透传 / 集合原地改（R417）═══════════════

/// <summary>入牌组卡牌：out 新对象链（runState；本体 `if (try && newCard != null) card = newCard`，Normal → Late）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardBeingAddedToDeck))]
internal static class GuOverlayCardBeingAddedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, CardModel card, ref CardModel __result)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ModifyCardBeingAddedToDeck(me, card);
        }
        catch (Exception e) { GuRelicOverlay.Log("入牌组叠加挂接失败: " + e.Message); }
    }
}

/// <summary>出牌落点：对象透传型（combatState；基类默认原样返回 cardLocation）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardPlayResultLocation))]
internal static class GuOverlayPlayResultLocationPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, bool isAutoPlay, ResourceInfo resources, CardLocation cardLocation, ref CardLocation __result)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, cardLocation, (c, v) => c.ModifyCardPlayResultLocation(card, isAutoPlay, resources, v));
        }
        catch (Exception e) { GuRelicOverlay.Log("出牌落点叠加挂接失败: " + e.Message); }
    }
}

/// <summary>牌奖创建选项：对象透传型（runState + Player；Normal 全量 → Late 全量）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardRewardCreationOptions))]
internal static class GuOverlayRewardCreationOptionsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, CardCreationOptions options, ref CardCreationOptions __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            var opts = GuRelicOverlay.ChainPassThroughGeneric(me, options, (c, v) => c.ModifyCardRewardCreationOptions(player, v));
            opts = GuRelicOverlay.ChainPassThroughGeneric(me, opts, (c, v) => c.ModifyCardRewardCreationOptionsLate(player, v));
            __result = opts;
        }
        catch (Exception e) { GuRelicOverlay.Log("牌奖创建选项叠加挂接失败: " + e.Message); }
    }
}

/// <summary>生成地图：对象透传型（runState；副本首参 runState；Normal 全量 → Late 全量）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyGeneratedMap))]
internal static class GuOverlayGeneratedMapPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ActMap map, int actIndex, ref ActMap __result)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            var m = GuRelicOverlay.ChainPassThroughGeneric(me, map, (c, v) => c.ModifyGeneratedMap(runState, v, actIndex));
            m = GuRelicOverlay.ChainPassThroughGeneric(me, m, (c, v) => c.ModifyGeneratedMapLate(runState, v, actIndex));
            __result = m;
        }
        catch (Exception e) { GuRelicOverlay.Log("生成地图叠加挂接失败: " + e.Message); }
    }
}

/// <summary>未开房间类型集合：对象透传型（runState；基类默认原样返回 roomTypes）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyUnknownMapPointRoomTypes))]
internal static class GuOverlayUnknownRoomTypesPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, IReadOnlySet<RoomType> roomTypes, ref IReadOnlySet<RoomType> __result)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ChainPassThroughGeneric(me, roomTypes, (c, v) => c.ModifyUnknownMapPointRoomTypes(v));
        }
        catch (Exception e) { GuRelicOverlay.Log("未开房间类型叠加挂接失败: " + e.Message); }
    }
}

/// <summary>牌奖替代项：集合原地改型（runState + Player；List&lt;CardRewardAlternative&gt; 直接增删）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardRewardAlternatives))]
internal static class GuOverlayRewardAlternativesPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, CardReward cardReward, List<CardRewardAlternative> alternatives)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            GuRelicOverlay.RunSync(me, c => c.TryModifyCardRewardAlternatives(player, cardReward, alternatives));
        }
        catch (Exception e) { GuRelicOverlay.Log("牌奖替代项叠加挂接失败: " + e.Message); }
    }
}

/// <summary>牌奖选项：集合原地改型（runState + Player；Normal 全量 → Late 全量，List&lt;CardCreationResult&gt; 直接增删）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.TryModifyCardRewardOptions))]
internal static class GuOverlayRewardOptionsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, List<CardCreationResult> cardRewardOptions, CardCreationOptions creationOptions, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            bool any = false;
            GuRelicOverlay.RunSync(me, c => { if (c.TryModifyCardRewardOptions(player, cardRewardOptions, creationOptions)) any = true; });
            GuRelicOverlay.RunSync(me, c => { if (c.TryModifyCardRewardOptionsLate(player, cardRewardOptions, creationOptions)) any = true; });
            __result = any;
        }
        catch (Exception e) { GuRelicOverlay.Log("牌奖选项叠加挂接失败: " + e.Message); }
    }
}

/// <summary>商店创建卡牌结果：集合原地改型（runState + Player；List&lt;CardCreationResult&gt; 直接增删）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMerchantCardCreationResults))]
internal static class GuOverlayMerchantCreationResultsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, List<CardCreationResult> cards)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            GuRelicOverlay.RunSync(me, c => c.ModifyMerchantCardCreationResults(player, cards));
        }
        catch (Exception e) { GuRelicOverlay.Log("商店卡牌结果叠加挂接失败: " + e.Message); }
    }
}

/// <summary>洗牌顺序：集合原地改型（combatState + Player；List&lt;CardModel&gt; 原地排序/增删）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyShuffleOrder))]
internal static class GuOverlayShuffleOrderPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, List<CardModel> cards, bool isInitialShuffle)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            GuRelicOverlay.RunSync(me, c => c.ModifyShuffleOrder(player, cards, isInitialShuffle));
        }
        catch (Exception e) { GuRelicOverlay.Log("洗牌顺序叠加挂接失败: " + e.Message); }
    }
}

// ═══════════ 第三批：血量损失四段（R418）═══════════════

/// <summary>血量损失：四段数值链（runState + combatState 可空；按 phases 标志位分段；modifiers out 不回填）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyHpLost))]
internal static class GuOverlayHpLostPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, Creature target, decimal amount,
        ValueProp props, Creature? dealer, CardModel? cardSource, DamagePreviewTiming timing,
        HpLossHookPhase phases, ref decimal __result)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            __result = GuRelicOverlay.ModifyHpLost(me, target, __result, props, dealer, cardSource, timing, phases);
            // 减伤点数（负加法 + 钳 0）：BeforeOsty 段副本链跑完后叠；AfterOsty 段我方无保留件，不接。
            if (phases.HasFlag(HpLossHookPhase.BeforeOsty))
            {
                __result = GuAtomExecutor.Apply(__result, "ModifyHpLost", "减伤点数");
                // Power 域 target 端减伤点数（与 Damage/Block 同口径；元数据牌由 ApplyPowerAtom 内部跳过）。
                if (GuModSettings.AtomPowerEnabled && target is not null)
                    foreach (var pw in target.Powers)
                        __result = GuRelicOverlay.ApplyPowerAtom(__result, pw, "ModifyHpLost", "减伤点数");
            }
        }
        catch (Exception e) { GuRelicOverlay.Log("血量损失叠加挂接失败: " + e.Message); }
    }
}

// ═══════════ 第四批：低频事件 After 型（R419）═══════════════

/// <summary>死亡：分发本体 AfterDeath（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDeath))]
internal static class GuOverlayDeathPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, Creature creature, CardModel? source,
        bool wasRemovalPrevented, float deathAnimLength)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterDeath(me, creature, source, wasRemovalPrevented, deathAnimLength);
        }
        catch (Exception e) { GuRelicOverlay.Log("死亡叠加挂接失败: " + e.Message); }
    }
}

/// <summary>药水使用后：分发本体 AfterPotionUsed（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionUsed))]
internal static class GuOverlayPotionUsedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, PotionModel potion, Creature? target)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterPotionUsed(me, potion, target);
        }
        catch (Exception e) { GuRelicOverlay.Log("药水使用叠加挂接失败: " + e.Message); }
    }
}

/// <summary>休息站治疗后：分发本体 AfterRestSiteHeal（runState + Player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRestSiteHeal))]
internal static class GuOverlayAfterRestSiteHealPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, bool isMimicked)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterRestSiteHeal(me, player, isMimicked);
        }
        catch (Exception e) { GuRelicOverlay.Log("休息站治疗叠加挂接失败: " + e.Message); }
    }
}

/// <summary>休息站锻造后：分发本体 AfterRestSiteSmith（runState + Player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRestSiteSmith))]
internal static class GuOverlayRestSiteSmithPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterRestSiteSmith(me, player);
        }
        catch (Exception e) { GuRelicOverlay.Log("休息站锻造叠加挂接失败: " + e.Message); }
    }
}

/// <summary>领取奖励后：分发本体 AfterRewardTaken（runState + Player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterRewardTaken))]
internal static class GuOverlayRewardTakenPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, Reward reward)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterRewardTaken(me, player, reward);
        }
        catch (Exception e) { GuRelicOverlay.Log("领取奖励叠加挂接失败: " + e.Message); }
    }
}

/// <summary>洗牌后：分发本体 AfterShuffle（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterShuffle))]
internal static class GuOverlayShufflePatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, Player shuffler)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterShuffle(me, choiceContext, shuffler);
        }
        catch (Exception e) { GuRelicOverlay.Log("洗牌叠加挂接失败: " + e.Message); }
    }
}

/// <summary>星星获得后：分发本体 AfterStarsGained（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterStarsGained))]
internal static class GuOverlayStarsGainedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, int amount, Player gainer)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterStarsGained(me, amount, gainer);
        }
        catch (Exception e) { GuRelicOverlay.Log("星星获得叠加挂接失败: " + e.Message); }
    }
}

/// <summary>星星消耗后：分发本体 AfterStarsSpent（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterStarsSpent))]
internal static class GuOverlayStarsSpentPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, int amount, Player spender)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterStarsSpent(me, amount, spender);
        }
        catch (Exception e) { GuRelicOverlay.Log("星星消耗叠加挂接失败: " + e.Message); }
    }
}

/// <summary>召唤后：分发本体 AfterSummon（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSummon))]
internal static class GuOverlaySummonPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, Player summoner, decimal amount)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterSummon(me, choiceContext, summoner, amount);
        }
        catch (Exception e) { GuRelicOverlay.Log("召唤叠加挂接失败: " + e.Message); }
    }
}

// ═══════════ 第五批：战斗内 After 型（R420）═══════════════

/// <summary>幕进入后：分发本体 AfterActEntered（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterActEntered))]
internal static class GuOverlayActEnteredPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterActEntered(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("幕进入叠加挂接失败: " + e.Message); }
    }
}

/// <summary>格挡清空后：分发本体 AfterBlockCleared（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterBlockCleared))]
internal static class GuOverlayAfterBlockClearedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature creature)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterBlockCleared(me, creature);
        }
        catch (Exception e) { GuRelicOverlay.Log("格挡清空叠加挂接失败: " + e.Message); }
    }
}

/// <summary>格挡获得后：分发本体 AfterBlockGained（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterBlockGained))]
internal static class GuOverlayAfterBlockGainedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature creature, decimal amount, ValueProp props, CardModel? cardSource)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterBlockGained(me, creature, amount, props, cardSource);
        }
        catch (Exception e) { GuRelicOverlay.Log("格挡获得叠加挂接失败: " + e.Message); }
    }
}

/// <summary>卡牌进入战斗后：分发本体 AfterCardEnteredCombat（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardEnteredCombat))]
internal static class GuOverlayAfterCardEnteredCombatPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterCardEnteredCombat(me, card);
        }
        catch (Exception e) { GuRelicOverlay.Log("卡牌进入战斗叠加挂接失败: " + e.Message); }
    }
}

/// <summary>生物加入战斗后：分发本体 AfterCreatureAddedToCombat（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCreatureAddedToCombat))]
internal static class GuOverlayCreatureAddedToCombatPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature creature)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterCreatureAddedToCombat(me, creature);
            GuRelicOverlay.RefreshPresence(combatState);
        }
        catch (Exception e) { GuRelicOverlay.Log("生物加入战斗叠加挂接失败: " + e.Message); }
    }
}

/// <summary>当前血量变化后：分发本体 AfterCurrentHpChanged（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCurrentHpChanged))]
internal static class GuOverlayAfterCurrentHpChangedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, Creature creature, decimal delta)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterCurrentHpChanged(me, creature, delta);
        }
        catch (Exception e) { GuRelicOverlay.Log("血量变化叠加挂接失败: " + e.Message); }
    }
}

/// <summary>金币获得后：分发本体 AfterGoldGained（runState + Player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterGoldGained))]
internal static class GuOverlayAfterGoldGainedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterGoldGained(me, player);
        }
        catch (Exception e) { GuRelicOverlay.Log("金币获得叠加挂接失败: " + e.Message); }
    }
}

/// <summary>能量重置后：分发本体 AfterEnergyReset（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterEnergyReset))]
internal static class GuOverlayAfterEnergyResetPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterEnergyReset(me, player);
        }
        catch (Exception e) { GuRelicOverlay.Log("能量重置叠加挂接失败: " + e.Message); }
    }
}

/// <summary>能量消耗后：分发本体 AfterEnergySpent（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterEnergySpent))]
internal static class GuOverlayAfterEnergySpentPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, int amount)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterEnergySpent(me, card, amount);
        }
        catch (Exception e) { GuRelicOverlay.Log("能量消耗叠加挂接失败: " + e.Message); }
    }
}

// ═══════════ 第六批：事件型（R421）═══════════════

/// <summary>格挡被打破后：分发本体 AfterBlockBroken（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterBlockBroken))]
internal static class GuOverlayAfterBlockBrokenPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, Creature target, Creature? breaker)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterBlockBroken(me, choiceContext, target, breaker);
        }
        catch (Exception e) { GuRelicOverlay.Log("格挡打破叠加挂接失败: " + e.Message); }
    }
}

/// <summary>卡牌为战斗生成后：分发本体 AfterCardGeneratedForCombat（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardGeneratedForCombat))]
internal static class GuOverlayAfterCardGeneratedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, Player? creator)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterCardGeneratedForCombat(me, card, creator);
        }
        catch (Exception e) { GuRelicOverlay.Log("卡牌生成叠加挂接失败: " + e.Message); }
    }
}

/// <summary>死于末日：分发本体 AfterDiedToDoom（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDiedToDoom))]
internal static class GuOverlayAfterDiedToDoomPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, IReadOnlyList<Creature> creatures)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterDiedToDoom(me, null, creatures);
        }
        catch (Exception e) { GuRelicOverlay.Log("末日死亡叠加挂接失败: " + e.Message); }
    }
}

/// <summary>手牌清空后：分发本体 AfterHandEmptied（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterHandEmptied))]
internal static class GuOverlayAfterHandEmptiedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterHandEmptied(me, choiceContext, player);
        }
        catch (Exception e) { GuRelicOverlay.Log("手牌清空叠加挂接失败: " + e.Message); }
    }
}

/// <summary>本体复活后：分发本体 AfterOstyRevived（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterOstyRevived))]
internal static class GuOverlayAfterOstyRevivedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature osty)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterOstyRevived(me, osty);
        }
        catch (Exception e) { GuRelicOverlay.Log("复活叠加挂接失败: " + e.Message); }
    }
}

/// <summary>药水丢弃后：分发本体 AfterPotionDiscarded（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionDiscarded))]
internal static class GuOverlayAfterPotionDiscardedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, PotionModel potion)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterPotionDiscarded(me, potion);
        }
        catch (Exception e) { GuRelicOverlay.Log("药水丢弃叠加挂接失败: " + e.Message); }
    }
}

/// <summary>药水获得后：分发本体 AfterPotionProcured（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPotionProcured))]
internal static class GuOverlayAfterPotionProcuredPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, PotionModel potion)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterPotionProcured(me, potion);
        }
        catch (Exception e) { GuRelicOverlay.Log("药水获得叠加挂接失败: " + e.Message); }
    }
}

/// <summary>锻造后：分发本体 AfterForge（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterForge))]
internal static class GuOverlayAfterForgePatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, decimal amount, Player forger, AbstractModel? source)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterForge(me, amount, forger, source);
        }
        catch (Exception e) { GuRelicOverlay.Log("锻造叠加挂接失败: " + e.Message); }
    }
}

/// <summary>获得额外回合后：分发本体 AfterTakingExtraTurn（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterTakingExtraTurn))]
internal static class GuOverlayAfterExtraTurnPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, AbstractModel source)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterTakingExtraTurn(me, player);
        }
        catch (Exception e) { GuRelicOverlay.Log("额外回合叠加挂接失败: " + e.Message); }
    }
}

// ═══════════ 第七批：事件型（R424）═══════════════

/// <summary>卡牌换堆后：分发本体 AfterCardChangedPiles（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardChangedPiles))]
internal static class GuOverlayAfterCardChangedPilesPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, CardModel card, PileType oldPile, AbstractModel? clonedBy)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterCardChangedPiles(me, card, oldPile, clonedBy);
            GuRelicOverlay.RefreshPresence(combatState);
        }
        catch (Exception e) { GuRelicOverlay.Log("卡牌换堆叠加挂接失败: " + e.Message); }
    }
}

/// <summary>购买物品后：分发本体 AfterItemPurchased（runState + Player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterItemPurchased))]
internal static class GuOverlayAfterItemPurchasedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, MerchantEntry itemPurchased, int goldSpent)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterItemPurchased(me, player, itemPurchased, goldSpent);
        }
        catch (Exception e) { GuRelicOverlay.Log("购买物品叠加挂接失败: " + e.Message); }
    }
}

/// <summary>地图生成后：分发本体 AfterMapGenerated（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterMapGenerated))]
internal static class GuOverlayAfterMapGeneratedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ActMap map, int actIndex)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterMapGenerated(me, map, actIndex);
        }
        catch (Exception e) { GuRelicOverlay.Log("地图生成叠加挂接失败: " + e.Message); }
    }
}

/// <summary>阻止抽牌：分发本体 AfterPreventingDraw（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPreventingDraw))]
internal static class GuOverlayAfterPreventingDrawPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, AbstractModel modifier)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterPreventingDraw(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("阻止抽牌叠加挂接失败: " + e.Message); }
    }
}

/// <summary>魔导充能后：分发本体 AfterOrbChanneled（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterOrbChanneled))]
internal static class GuOverlayAfterOrbChanneledPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, Player player, OrbModel orb)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterOrbChanneled(me, choiceContext, player, orb);
        }
        catch (Exception e) { GuRelicOverlay.Log("魔导充能叠加挂接失败: " + e.Message); }
    }
}

/// <summary>魔导触发后：分发本体 AfterOrbEvoked（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterOrbEvoked))]
internal static class GuOverlayAfterOrbEvokedPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, ICombatState combatState, OrbModel orb, IReadOnlyList<Creature> targets)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterOrbEvoked(me, choiceContext, orb, targets);
        }
        catch (Exception e) { GuRelicOverlay.Log("魔导触发叠加挂接失败: " + e.Message); }
    }
}

/// <summary>数值变化后：分发本体 AfterPowerAmountChanged（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPowerAmountChanged))]
internal static class GuOverlayAfterPowerAmountChangedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, PowerModel power, decimal amount, Creature? applier, CardModel? cardSource)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterPowerAmountChanged(me, choiceContext, power, amount, applier, cardSource);
            GuRelicOverlay.RefreshPresence(combatState);
        }
        catch (Exception e) { GuRelicOverlay.Log("数值变化叠加挂接失败: " + e.Message); }
    }
}

/// <summary>阻止格挡清空：分发本体 AfterPreventingBlockClear（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPreventingBlockClear))]
internal static class GuOverlayAfterPreventingBlockClearPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, AbstractModel preventer, Creature creature)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterPreventingBlockClear(me, preventer, creature);
        }
        catch (Exception e) { GuRelicOverlay.Log("阻止格挡清空叠加挂接失败: " + e.Message); }
    }
}

/// <summary>阻止死亡：分发本体 AfterPreventingDeath（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterPreventingDeath))]
internal static class GuOverlayAfterPreventingDeathPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, AbstractModel preventer, Creature creature)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterPreventingDeath(me, creature);
        }
        catch (Exception e) { GuRelicOverlay.Log("阻止死亡叠加挂接失败: " + e.Message); }
    }
}

// ═══════════ 第八批：复杂事件型（R425）═══════════════

/// <summary>箭被拔除后：分发本体 AfterArrowDislodged（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterArrowDislodged))]
internal static class GuOverlayAfterArrowDislodgedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, ImpaledPower power, ArrowSlot arrow, PlayerChoiceContext context, CardModel? source)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterArrowDislodged(me, power, arrow, context, source);
        }
        catch (Exception e) { GuRelicOverlay.Log("箭拔除叠加挂接失败: " + e.Message); }
    }
}

/// <summary>箭穿刺后：分发本体 AfterArrowImpaled（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterArrowImpaled))]
internal static class GuOverlayAfterArrowImpaledPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, ImpaledPower power, ArrowSlot arrow, PlayerChoiceContext context, CardModel? source)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterArrowImpaled(me, power, arrow, context, source);
        }
        catch (Exception e) { GuRelicOverlay.Log("箭穿刺叠加挂接失败: " + e.Message); }
    }
}

/// <summary>箭射出后：分发本体 AfterArrowShot（combatState + owner）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterArrowShot))]
internal static class GuOverlayAfterArrowShotPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player owner, ArrowSlot? arrow, PlayerChoiceContext context, CardModel? source)
    {
        try
        {
            var me = LocalContext.IsMe(owner) ? owner : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterArrowShot(me, owner, arrow, context, source);
        }
        catch (Exception e) { GuRelicOverlay.Log("箭射出叠加挂接失败: " + e.Message); }
    }
}

/// <summary>攻击后：分发本体 AfterAttack（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterAttack))]
internal static class GuOverlayAfterAttackPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PlayerChoiceContext choiceContext, AttackCommand command)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterAttack(me, choiceContext, command);
        }
        catch (Exception e) { GuRelicOverlay.Log("攻击叠加挂接失败: " + e.Message); }
    }
}

/// <summary>造成伤害后：分发本体 AfterDamageGiven（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDamageGiven))]
internal static class GuOverlayAfterDamageGivenPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, ICombatState combatState, Creature? dealer, DamageResult results, ValueProp props, Creature target, CardModel? cardSource)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterDamageGiven(me, choiceContext, dealer, results, props, target, cardSource);
        }
        catch (Exception e) { GuRelicOverlay.Log("造成伤害叠加挂接失败: " + e.Message); }
    }
}

/// <summary>手牌清空后：分发本体 AfterFlush（combatState + player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterFlush))]
internal static class GuOverlayAfterFlushPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player, PlayerChoiceContext playerChoiceContext, IReadOnlyCollection<CardModel> flushedCards, IReadOnlyCollection<CardModel> retainedCards)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterFlush(me, playerChoiceContext, player, flushedCards, retainedCards);
        }
        catch (Exception e) { GuRelicOverlay.Log("手牌清空叠加挂接失败: " + e.Message); }
    }
}

// ═══════════ 第九批：AfterModifying 记录型（R427）═══════════════

/// <summary>格挡数值修饰后：分发本体 AfterModifyingBlockAmount（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingBlockAmount))]
internal static class GuOverlayAfterModifyingBlockAmountPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, decimal modifiedBlock, CardModel? cardSource, CardPlay? cardPlay, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingBlockAmount(me, modifiedBlock, cardSource, cardPlay);
        }
        catch (Exception e) { GuRelicOverlay.Log("格挡数值修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>出牌次数修饰后：分发本体 AfterModifyingCardPlayCount（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingCardPlayCount))]
internal static class GuOverlayAfterModifyingCardPlayCountPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingCardPlayCount(me, card);
        }
        catch (Exception e) { GuRelicOverlay.Log("出牌次数修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>卡牌奖励选项修饰后：分发本体 AfterModifyingCardRewardOptions（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingCardRewardOptions))]
internal static class GuOverlayAfterModifyingCardRewardOptionsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterModifyingCardRewardOptions(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("奖励选项修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>伤害数值修饰后：分发本体 AfterModifyingDamageAmount（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingDamageAmount))]
internal static class GuOverlayAfterModifyingDamageAmountPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, CardModel? cardSource, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingDamageAmount(me, cardSource);
        }
        catch (Exception e) { GuRelicOverlay.Log("伤害数值修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>能量获得修饰后：分发本体 AfterModifyingEnergyGain（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingEnergyGain))]
internal static class GuOverlayAfterModifyingEnergyGainPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingEnergyGain(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("能量获得修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>金币获得修饰后：分发本体 AfterModifyingGoldGained（runState + combatState 可空 + player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingGoldGained))]
internal static class GuOverlayAfterModifyingGoldGainedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, IEnumerable<AbstractModel> modifiers, Player player, decimal amount)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : (combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState));
            _ = GuRelicOverlay.AfterModifyingGoldGained(me, player, amount);
        }
        catch (Exception e) { GuRelicOverlay.Log("金币获得修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>抽牌修饰后：分发本体 AfterModifyingHandDraw（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingHandDraw))]
internal static class GuOverlayAfterModifyingHandDrawPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingHandDraw(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("抽牌修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary> Osty 前血量损失修饰后：分发本体 AfterModifyingHpLostBeforeOsty（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingHpLostBeforeOsty))]
internal static class GuOverlayAfterModifyingHpLostBeforeOstyPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingHpLostBeforeOsty(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("血量损失修饰(前)叠加挂接失败: " + e.Message); }
    }
}

/// <summary>Osty 后血量损失修饰后：分发本体 AfterModifyingHpLostAfterOsty（runState + combatState 可空）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingHpLostAfterOsty))]
internal static class GuOverlayAfterModifyingHpLostAfterOstyPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingHpLostAfterOsty(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("血量损失修饰(后)叠加挂接失败: " + e.Message); }
    }
}

/// <summary>魔导被动触发次数修饰后：分发本体 AfterModifyingOrbPassiveTriggerCount（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingOrbPassiveTriggerCount))]
internal static class GuOverlayAfterModifyingOrbPassiveTriggerCountPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, OrbModel orb, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingOrbPassiveTriggerCount(me, orb);
        }
        catch (Exception e) { GuRelicOverlay.Log("魔导被动次数修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>数值施加修饰后：分发本体 AfterModifyingPowerAmountGiven（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingPowerAmountGiven))]
internal static class GuOverlayAfterModifyingPowerAmountGivenPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, IEnumerable<AbstractModel> modifiers, PowerModel modifiedPower)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingPowerAmountGiven(me, modifiedPower);
        }
        catch (Exception e) { GuRelicOverlay.Log("数值施加修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>数值承受修饰后：分发本体 AfterModifyingPowerAmountReceived（combatState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingPowerAmountReceived))]
internal static class GuOverlayAfterModifyingPowerAmountReceivedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, IEnumerable<AbstractModel> modifiers, PowerModel modifiedPower)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterModifyingPowerAmountReceived(me, modifiedPower);
        }
        catch (Exception e) { GuRelicOverlay.Log("数值承受修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>奖励修饰后：分发本体 AfterModifyingRewards（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterModifyingRewards))]
internal static class GuOverlayAfterModifyingRewardsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, IEnumerable<AbstractModel> modifiers)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            _ = GuRelicOverlay.AfterModifyingRewards(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("奖励修饰叠加挂接失败: " + e.Message); }
    }
}

/// <summary>进入行动前：分发本体 BeforeActEntered（runState）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeActEntered))]
internal static class GuOverlayBeforeActEnteredPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            _ = GuRelicOverlay.BeforeActEntered(me);
        }
        catch (Exception e) { GuRelicOverlay.Log("行动进入前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>攻击前：分发本体 BeforeAttack（combatState, command）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeAttack))]
internal static class GuOverlayBeforeAttackPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, AttackCommand command)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeAttack(me, command);
        }
        catch (Exception e) { GuRelicOverlay.Log("攻击前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>获得格挡前：分发本体 BeforeBlockGained（combatState, creature, amount, props, cardSource）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeBlockGained))]
internal static class GuOverlayBeforeBlockGainedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Creature creature, decimal amount, ValueProp props, CardModel? cardSource)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeBlockGained(me, creature, amount, props, cardSource);
        }
        catch (Exception e) { GuRelicOverlay.Log("格挡获得前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>卡牌自动打出前：分发本体 BeforeCardAutoPlayed（combatState, card, target, type）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCardAutoPlayed))]
internal static class GuOverlayBeforeCardAutoPlayedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, CardModel card, Creature? target, AutoPlayType type)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeCardAutoPlayed(me, card, target, type);
        }
        catch (Exception e) { GuRelicOverlay.Log("自动打出前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>卡牌移除前：分发本体 BeforeCardRemoved（runState, card）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCardRemoved))]
internal static class GuOverlayBeforeCardRemovedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, CardModel card)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            _ = GuRelicOverlay.BeforeCardRemoved(me, card);
        }
        catch (Exception e) { GuRelicOverlay.Log("卡牌移除前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>战斗奖励给出前：分发本体 BeforeCombatRewardOffered（rewards, runState, room）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatRewardOffered))]
internal static class GuOverlayBeforeCombatRewardOfferedPatch
{
    [HarmonyPostfix]
    private static void After(RewardsSet rewards, IRunState runState, CombatRoom room)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            _ = GuRelicOverlay.BeforeCombatRewardOffered(me, rewards, room);
        }
        catch (Exception e) { GuRelicOverlay.Log("战斗奖励给出前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>承受伤害前：分发本体 BeforeDamageReceived（choiceContext, runState, combatState, target, amount, props, dealer, cardSource）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeDamageReceived))]
internal static class GuOverlayBeforeDamageReceivedPatch
{
    [HarmonyPostfix]
    private static void After(PlayerChoiceContext choiceContext, IRunState runState, ICombatState? combatState, Creature target, decimal amount, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeDamageReceived(me, choiceContext, target, amount, props, dealer, cardSource);
        }
        catch (Exception e) { GuRelicOverlay.Log("承受伤害前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>死亡前：分发本体 BeforeDeath（runState, combatState, creature）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeDeath))]
internal static class GuOverlayBeforeDeathPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, Creature creature)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeDeath(me, creature);
        }
        catch (Exception e) { GuRelicOverlay.Log("死亡前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>手牌清空前：分发本体 BeforeFlush（combatState, player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeFlush))]
internal static class GuOverlayBeforeFlushPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, Player player)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforeFlush(me, null, player);
        }
        catch (Exception e) { GuRelicOverlay.Log("手牌清空前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>药水使用前：分发本体 BeforePotionUsed（runState, combatState, potion, target）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforePotionUsed))]
internal static class GuOverlayBeforePotionUsedPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState, PotionModel potion, Creature? target)
    {
        try
        {
            var me = combatState is null ? LocalContext.GetMe(runState) : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforePotionUsed(me, potion, target);
        }
        catch (Exception e) { GuRelicOverlay.Log("药水使用前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>数值变化前：分发本体 BeforePowerAmountChanged（combatState, power, amount, target, applier, cardSource）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforePowerAmountChanged))]
internal static class GuOverlayBeforePowerAmountChangedPatch
{
    [HarmonyPostfix]
    private static void After(ICombatState combatState, PowerModel power, decimal amount, Creature target, Creature? applier, CardModel? cardSource)
    {
        try
        {
            var me = LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.BeforePowerAmountChanged(me, power, amount, target, applier, cardSource);
        }
        catch (Exception e) { GuRelicOverlay.Log("数值变化前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>进入房间前：分发本体 BeforeRoomEntered（runState, room）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeRoomEntered))]
internal static class GuOverlayBeforeRoomEnteredPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, AbstractRoom room)
    {
        try
        {
            var me = LocalContext.GetMe(runState);
            _ = GuRelicOverlay.BeforeRoomEntered(me, room);
        }
        catch (Exception e) { GuRelicOverlay.Log("进入房间前叠加挂接失败: " + e.Message); }
    }
}

/// <summary>自动行动后阶段进入：分发本体 AfterAutoPostPlayPhaseEntered（ctx, combatState, player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterAutoPostPlayPhaseEntered))]
internal static class GuOverlayAfterAutoPostPlayPhaseEnteredPatch
{
    [HarmonyPostfix]
    private static void After(HookPlayerChoiceContext playerChoiceContext, ICombatState combatState, Player player)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterAutoPostPlayPhaseEntered(me, playerChoiceContext, player);
        }
        catch (Exception e) { GuRelicOverlay.Log("自动后阶段进入叠加挂接失败: " + e.Message); }
    }
}

/// <summary>自动行动前阶段进入：分发本体 AfterAutoPrePlayPhaseEntered（ctx, combatState, player）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterAutoPrePlayPhaseEntered))]
internal static class GuOverlayAfterAutoPrePlayPhaseEnteredPatch
{
    [HarmonyPostfix]
    private static void After(HookPlayerChoiceContext playerChoiceContext, ICombatState combatState, Player player)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(combatState);
            _ = GuRelicOverlay.AfterAutoPrePlayPhaseEntered(me, playerChoiceContext, player);
        }
        catch (Exception e) { GuRelicOverlay.Log("自动前阶段进入叠加挂接失败: " + e.Message); }
    }
}

/// <summary>休息点治疗附加文本：对象透传型（runState + Player；基类默认原样返回 extraText）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyExtraRestSiteHealText))]
internal static class GuOverlayExtraRestSiteHealTextPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, IReadOnlyList<LocString> extraText, ref IReadOnlyList<LocString> __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ModifyExtraRestSiteHealText(me, player, extraText);
        }
        catch (Exception e) { GuRelicOverlay.Log("休息点治疗附加文本叠加挂接失败: " + e.Message); }
    }
}

/// <summary>休息点锻造附加文本：对象透传型（runState + Player；基类默认原样返回 extraText）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyExtraRestSiteMendText))]
internal static class GuOverlayExtraRestSiteMendTextPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, IReadOnlyList<LocString> extraText, ref IReadOnlyList<LocString> __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            __result = GuRelicOverlay.ModifyExtraRestSiteMendText(me, player, extraText);
        }
        catch (Exception e) { GuRelicOverlay.Log("休息点锻造附加文本叠加挂接失败: " + e.Message); }
    }
}

/// <summary>房间奖励替换：首个 true 替换型（runState + Player；对齐本体原生首个 true 语义，后续 true 保留首个）。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.TryReplaceDefaultRoomRewards))]
internal static class GuOverlayReplaceDefaultRoomRewardsPatch
{
    [HarmonyPostfix]
    private static void After(IRunState runState, Player player, List<Reward> rewards, AbstractRoom room, ref bool __result)
    {
        try
        {
            var me = LocalContext.IsMe(player) ? player : LocalContext.GetMe(runState);
            if (GuRelicOverlay.TryReplaceDefaultRoomRewards(me, player, rewards, room)) __result = true;
        }
        catch (Exception e) { GuRelicOverlay.Log("房间奖励替换叠加挂接失败: " + e.Message); }
    }
}

// ═══════════════ 描述拼接：我方蛊自身词条 + 叠加本体词条同框显示 ═══════════════

/// <summary>
/// 我方蛊遗物的悬停描述：保留我方自身 DynamicDescription 文本，再把绑定本体副本的
/// 描述追加在其后（换行分隔）。本体副本不进遗物栏，描述原本不可见；此处只拼文本，
/// 不改副本注册、不弹任何交互界面。非我方遗物一律原样返回。
/// </summary>
// ★R565：HoverTip 是属性 getter，nameof 只给属性名，Harmony 按方法名查找会得到 method null
//   （日志：GuOverlayDescriptionPatch: Patching exception in method null），必须显式
//   MethodType.Getter 定位 get_HoverTip，与工程内其余 12 处属性 getter 补丁范式一致。
[HarmonyPatch(typeof(RelicModel), nameof(RelicModel.HoverTip), MethodType.Getter)]
internal static class GuOverlayDescriptionPatch
{
    [HarmonyPostfix]
    private static void Postfix(RelicModel __instance, ref HoverTip __result)
    {
        try
        {
            if (__instance is null) return;
            if (!GuRelicOverlay.IsOwnRelic(__instance.GetType())) return;

            var ownText = __instance.DynamicDescription.GetFormattedText();
            var copy = GuRelicOverlay.TryResolveCopy(__instance.GetType(), __instance.Owner);
            var extra = copy?.DynamicDescription.GetFormattedText();
            if (string.IsNullOrWhiteSpace(extra)) return;
            if (string.Equals(extra, ownText, StringComparison.Ordinal)) return;

            var combined = string.IsNullOrWhiteSpace(ownText)
                ? extra
                : ownText + "\n" + extra;
            var tip = new HoverTip(__instance.Title, combined, __instance.Icon);
            // 本体 getter 末尾会 SetCanonicalModel(CanonicalInstance)；重建 HoverTip 后须补回，避免丢失关联。
            tip.SetCanonicalModel(__instance.CanonicalInstance);
            __result = tip;
        }
        catch
        {
            // 描述拼接失败不影响主流程，退回原 HoverTip。
        }
    }
}
