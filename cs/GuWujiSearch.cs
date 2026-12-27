// 「无极搜索」（2026-12-02 用户需求）
//
// ── 用户原始需求 ──
//   「无极搜索：玩家无法使用打出玩家当前修为转数以下的卡牌。
//     一级无极搜索 奇数回合不能使用打出一转卡牌，二转无极搜索 奇数回合不能使用打出二转及以下的卡牌，
//     总共有一转到九转无极搜索，要注册对应 BUFF 表。
//     一转到四转都是奇数回合生效。五转到九转的无极搜索是所有回合都生效。
//     提示：奇巧和阵道，宇道，禁道，律道，天道卡牌不受无极搜索无法使用打出卡牌效果影响。
//     无极搜索 BUFF 不能被消除，清除，参考赛尔号模组的堕落/混沌化身/魔君接管不能被清除消除移除，
//     控制台也不行，参考银狼模组的骇入下回合死亡 BUFF 不能被控制台移除，和净场 buff 消除。」
//   追加（2026-12-02）：「只要进入战斗就会给玩家和怪物添加的 BUFF，是永久、常驻、不可清除。」
//   口径澄清（2026-12-02 用户选定）：奇巧＝卡牌带奇巧；「禁道」原本不存在 ⇒ 新增禁道道痕与注册。
//
// ── 档位发放 ──
//   默认档 = 玩家当前修为转数 GuEconomy.Rank（1..9），与用户第一句「无法打出当前修为转数
//   以下的卡牌」自洽：Rank=3 ⇒ 挂「三转无极搜索」⇒ 锁 1~3 转卡。
//
// ── 禁牌走本体虚方法，不打补丁（源码级核实）──
//   CardModel.CanPlay(out reason, out preventer)（CardModel.cs:1887）内部调
//   Hook.ShouldPlay（Hook.cs:2466）→ 遍历 CombatState.IterateHookListeners()
//   （Combat/CombatState.cs，其中 `list.AddRange(creature.Powers)` ⇒ **单位身上的 Power 就在监听集合里**）
//   → 逐个调 AbstractModel.ShouldPlay(card, autoPlayType)（AbstractModel.cs:2454，默认 true）。
//   ⇒ Power 只要覆写 ShouldPlay 返回 false，卡即置灰、原因码 UnplayableReason.BlockedByHook。
//   比赛尔号「龙威」/宿傩「六眼·看破」用的 ModifyCardPlayCount 更贴合「无法打出」的语义
//   （那条路是"打出但不结算"，能量照付，不是"打不出"）。
//
//   ★★ 最关键的坑：ShouldPlay 是**全场所有监听者**都会问一遍，怪物身上那张无极搜索同样会被问到。
//      若不判归属，怪物身上的 BUFF 会反过来把玩家手牌全禁掉 ⇒ 必须先判
//      `card.Owner?.Creature == Owner`，只对「自己这份手牌」生效。
//
// ── 不可清除（照赛尔号 SeerBuffUnremovablePatch + 银狼 CompleteHackDeath 双补丁）──
//   本体 PowerModel **没有**「不可驱散」这类虚成员（只有 ShouldPowerBeRemovedAfterOwnerDeath，
//   语义是"死后清不清"，不是"能不能驱散"）⇒ 只能 Harmony 硬拦，且必须**拦两处**：
//     ① PowerCmd.Remove(PowerModel)        —— 单摘、以及所有"逐个摘"的净场类效果
//     ② PowerModel.RemoveInternal()        —— 本体批量清理 Creature.RemoveAllPowersInternalExcept
//                                             （Creature.cs:662）**绕过** PowerCmd.Remove 但仍走这里，
//                                             漏了这条就会被"死亡清场/战斗结束/控制台 WIN"洗掉。
//   控制台：本体没有"移除 BUFF"指令（只有 ApplyPowerConsoleCmd 走 Apply/ModifyAmount），
//   而 PowerCmd.ModifyAmount 扣到 0 会自己 `await Remove(power)`（PowerCmd.cs:251）⇒ 落进 ① 被吞。
//   银狼同款：它也只拦这两处，没有做"被删后再回挂"。
//
// ── 豁免名单（用户点名 5 道 + 奇巧）──
//   阵道/宇道/律道/天道 都在 GuDaoHen.Schools 35 道表内 ⇒ 直接按道属判。
//   「禁道」原本不在表内（只在说明书文字里出现过），本轮**新增进表**并补道痕 Power，
//   详见 GuDaoHen.cs 的「禁道」条目。
//   「奇巧」不在 35 道表内，它是**本体卡牌关键词** CardKeyword.Sly：
//     本体没有 SlyEnchantment 类（Enchantments 目录全表已查），关键词判定见 CardModel.cs:1574
//     `CardKeyword.Sly => IsSlyThisTurn` —— 即"常驻奇巧"走 Keywords 集合、
//     "本回合被赋予的奇巧"走 IsSlyThisTurn，两者 Keywords.Contains(Sly) 都覆盖不到后者，
//     故这里两条分开判，避免"巧计给的临时奇巧"漏豁免。
//   ⚠ 若哪天把禁道/奇巧的判定写错，表现是**静默不豁免**（不报错），与历史「变化道/偷道」同构。
//
// 未实机验证项：置灰后鼠标悬停是否给出"无极搜索"说明、AutoPlay 路径是否仍被正确放行、
//   存档读档后 BUFF 是否仍在（发放层在开战 Postfix，读档重进战斗会重挂）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 无极搜索的规则中枢（全静态无状态）。改平衡与豁免名单只动这里。
/// </summary>
internal static class GuWujiSearch
{
    /// <summary>用户点名的豁免道（在 35 道表内的四个 + 本轮新增的禁道）。</summary>
    internal static readonly HashSet<string> ExemptSchools = new(StringComparer.Ordinal)
    {
        "阵道", "宇道", "律道", "天道", "禁道",
    };

    /// <summary>1~4 转只在奇数回合生效；5~9 转所有回合生效（用户原话）。</summary>
    internal static bool IsActiveThisTurn(int lockTurn, Creature owner)
    {
        if (lockTurn <= 0) return false;
        if (lockTurn >= 5) return true;                       // 五~九转：全回合
        return CurrentTurn(owner) % 2 == 1;                   // 一~四转：仅奇数回合
    }

    /// <summary>取当前回合数。怪物没有 Player，退回收战斗层；取不到按 0（不生效）保守处理。</summary>
    private static int CurrentTurn(Creature c)
    {
        try
        {
            int t = c.Player?.PlayerCombatState?.TurnNumber ?? 0;
            if (t > 0) return t;
            // 怪物侧 / 召唤物：从战斗层取（先例 GuGurenCompanion.cs:808 同思路）
            var pcs = c.CombatState?.Players.FirstOrDefault()?.PlayerCombatState;
            return pcs?.TurnNumber ?? 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 这张卡是否被档位 lockTurn 的无极搜索锁住。
    /// 无转数前缀（t==0，即普通卡）一律不锁；t 在 1..lockTurn 之间才锁。
    /// </summary>
    internal static bool Locks(CardModel? card, int lockTurn)
    {
        if (card is null) return false;

        // ★无极搜索这套卡自身**永远不受无极搜索限制**，否则自相矛盾：
        //   卡名「三转无极搜索」会被 GuEconomy.CardTurn 解析成 3 ⇒ 玩家挂三转档时
        //   这张卡自己也进 1..3 的锁区间 ⇒ 越想破局越打不出，机制直接锁死。
        //   按类型判定（不靠卡名匹配），与模组既有"按类型不按文案"的口径一致。
        if (card is GuWujiSearchCardBase) return false;

        int t;
        try { t = GuEconomy.CardTurn(card); } catch { return false; }
        if (t <= 0 || t > lockTurn) return false;
        return !IsExempt(card);
    }

    /// <summary>是否属于豁免对象（5 道 + 奇巧）。</summary>
    internal static bool IsExempt(CardModel card)
    {
        // 1) 奇巧：常驻关键词 与 本回合被赋予 两条都要判（见文件顶部说明）
        try
        {
            if (card.IsSlyThisTurn) return true;
            var kw = card.Keywords;
            if (kw != null && kw.Contains(CardKeyword.Sly)) return true;
        }
        catch { }

        // 2) 五个豁免道。SchoolOf 是本模组最热函数且内部有重入闸门，异常一律按"不豁免"保守处理
        try
        {
            string? dao = GuDaoHen.SchoolOf(card);
            if (dao != null && ExemptSchools.Contains(dao)) return true;
        }
        catch { }

        return false;
    }

    /// <summary>当前档位该不该挂（供发放层判断，避免重复 Apply）。</summary>
    internal static bool ShouldGuard(PowerModel power)
    {
        try
        {
            if (power is null) return false;
            if (GuWujiSearchPowerBase.LockTurnOf(power) <= 0) return false;   // 不是无极搜索
            // ★关键闸门（照赛尔号 CombatManager.IsEnding / 银狼 IsOverOrEnding 两条先例）：
            //   战斗收尾/结束时一律放行真移除。漏了这条 ⇒ Power 跨战斗残留，
            //   玩家升到 5 转后旧的 3 转档还挂着，语义从"当前修为那档"变成"最严那档"。
            //   「永久常驻」靠**每场开战重挂**（GuWujiSearchCombatStartPatch），
            //   不是让 Power 真的跨战斗活着——流派境界系统同口径。
            if (CombatManager.Instance.IsEnding) return false;
            if (CombatManager.Instance.IsOverOrEnding) return false;
            // 宿主已死亡/离场 ⇒ 放行，不留无主 Power
            if (power.Owner is null || !power.Owner.IsAlive) return false;
            return true;
        }
        catch { return false; }   // 判不出来就放行移除，绝不打断移除流程
    }

    /// <summary>当前该挂哪一档（＝玩家修为转数）。</summary>
    internal static int CurrentLockTurn()
    {
        try
        {
            int r = GuEconomy.Rank;
            if (r < 1) r = 1;
            if (r > 9) r = 9;
            return r;
        }
        catch { return 1; }
    }

    /// <summary>
    /// 该单位当前是否免锁。两条独立通道，任一成立即放行：
    ///   ① 遗物「X转无极搜索」（永久免疫对应档，见 GuWujiSearchRelics.cs）
    ///   ② 卡牌「无极搜索·通明」（战斗内免疫 ≤ 档，见 GuWujiSearchCards.cs）
    /// ⚠ 通明是战斗内可博弈资源，走 ② 时对怪物同样成立（怪物不打这套卡，实际不会触发）。
    /// </summary>
    internal static bool IsPlayerExemptByRelic(Creature c, int lockTurn)
    {
        try
        {
            Player? p = c.Player;
            if (p is not null && GuWujiSearchRelic.IsUnlocked(p, lockTurn)) return true;
            if (GuWujiSearchInsightPower.AmountOf(c) >= lockTurn) return true;
            return false;
        }
        catch { return false; }
    }
}

/// <summary>
/// 无极搜索 BUFF 基类。子类只声明自己的档位 <see cref="LockTurn"/>，
/// 禁牌、生效回合、豁免、常驻判定全部在基类。
/// ⚠ 本体 ModelDb.AllAbstractModelSubtypes 会自动扫描模组程序集里的 PowerModel 子类，
///   **不要**手动 Inject（会 DuplicateModelException）。
/// </summary>
public abstract class GuWujiSearchPowerBase : PowerModel
{
    /// <summary>本档位锁到第几转（1..9）。</summary>
    protected abstract int LockTurn { get; }

    public override PowerType Type => PowerType.Debuff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>死亡后也不清（常驻语义；真正的常驻靠每场开战重挂）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    /// <summary>
    /// ★禁牌就在这里：返回 false ⇒ 该卡 CanPlay() 失败，原因码 BlockedByHook，卡面置灰。
    /// 三重闸门顺序不能调：先判归属（否则怪物那份会禁玩家全手牌），再判回合，最后判卡本身。
    /// </summary>
    public override bool ShouldPlay(CardModel card, AutoPlayType autoPlayType)
    {
        try
        {
            // 奇巧自动打出（手牌被丢弃时免费打出）不该被锁：那条路上卡必定带奇巧，直接放行
            if (autoPlayType == AutoPlayType.SlyDiscard) return true;

            // ★闸门一：归属。只约束"这张牌的主人就是本 BUFF 的宿主"
            if (!ReferenceEquals(card.Owner?.Creature, Owner)) return true;

            // ★闸门二：生效回合（一~四转奇数回合；五~九转全回合）
            if (!GuWujiSearch.IsActiveThisTurn(LockTurn, Owner)) return true;

            // ★闸门三：遗物豁免（佩戴对应档遗物的玩家自己不受限）
            if (GuWujiSearch.IsPlayerExemptByRelic(Owner, LockTurn)) return true;

            if (GuWujiSearch.Locks(card, LockTurn)) return false;
            return true;
        }
        catch (Exception e)
        {
            // 判不出来就放行。宁可漏锁，绝不因为异常把玩家整回合卡死在"什么都打不出"
            GD.PrintErr("[无极搜索] ShouldPlay 异常（已放行）: " + e.Message);
            return true;
        }
    }

    /// <summary>供防移除补丁与发放层复用的档位查询。</summary>
    internal static int LockTurnOf(PowerModel power) => power switch
    {
        GuWujiSearch1Power => 1,
        GuWujiSearch2Power => 2,
        GuWujiSearch3Power => 3,
        GuWujiSearch4Power => 4,
        GuWujiSearch5Power => 5,
        GuWujiSearch6Power => 6,
        GuWujiSearch7Power => 7,
        GuWujiSearch8Power => 8,
        GuWujiSearch9Power => 9,
        _ => 0,
    };
}

// ── BUFF 表：一到九转，共 9 个独立 Power（每档一条独立 buff，层数=1）──
// 类名即本体本地化键来源（StringHelper.Slugify(类名) ⇒ GU_WUJI_SEARCH_1_POWER），
// 改名要同步 powers.json。
public sealed class GuWujiSearch1Power : GuWujiSearchPowerBase { protected override int LockTurn => 1; }
public sealed class GuWujiSearch2Power : GuWujiSearchPowerBase { protected override int LockTurn => 2; }
public sealed class GuWujiSearch3Power : GuWujiSearchPowerBase { protected override int LockTurn => 3; }
public sealed class GuWujiSearch4Power : GuWujiSearchPowerBase { protected override int LockTurn => 4; }
public sealed class GuWujiSearch5Power : GuWujiSearchPowerBase { protected override int LockTurn => 5; }
public sealed class GuWujiSearch6Power : GuWujiSearchPowerBase { protected override int LockTurn => 6; }
public sealed class GuWujiSearch7Power : GuWujiSearchPowerBase { protected override int LockTurn => 7; }
public sealed class GuWujiSearch8Power : GuWujiSearchPowerBase { protected override int LockTurn => 8; }
public sealed class GuWujiSearch9Power : GuWujiSearchPowerBase { protected override int LockTurn => 9; }

/// <summary>
/// 防移除·第一刀：拦 <c>PowerCmd.Remove(PowerModel)</c>。
/// 覆盖单摘、控制台扣层归零后的自摘、以及赛尔号「净场」那类"逐个 PowerCmd.Remove"的清除。
/// 写法照赛尔号 SeerBuffUnremovablePatch.Remove_Prefix 与银狼 CompleteHackDeathRemoveCommand。
/// </summary>
[HarmonyPatch(typeof(PowerCmd), "Remove", new[] { typeof(PowerModel) })]
public static class GuWujiSearchRemovePatch
{
    private static bool _warned;

    private static bool Prefix(PowerModel? power, ref Task __result)
    {
        try
        {
            if (!GuWujiSearch.ShouldGuard(power)) return true;    // 不该护 ⇒ 放行真移除

            // 假装移除成功（返回一个已完成的 Task），调用方 await 不会炸
            __result = Task.CompletedTask;

            if (!_warned)
            {
                _warned = true;
                GD.Print("[无极搜索] 拦截了一次移除尝试（战斗中常驻不可清除，战斗结束会正常清理）");
            }
            return false;
        }
        catch
        {
            return true;   // 出异常时放行移除，绝不能把移除流程整体打断
        }
    }
}

/// <summary>
/// 防移除·第二刀：拦 <c>PowerModel.RemoveInternal()</c>。
/// ★漏这条必然被洗掉：本体批量清理 Creature.RemoveAllPowersInternalExcept（Creature.cs:662）
///   直接 foreach item.RemoveInternal()，**不经过** PowerCmd.Remove。
///   调用点含 CreatureCmd 死亡流程、Player.AfterCombatEnd、控制台 win 指令。银狼第二个补丁同理。
/// </summary>
[HarmonyPatch(typeof(PowerModel), "RemoveInternal")]
public static class GuWujiSearchRemoveInternalPatch
{
    private static bool Prefix(PowerModel __instance)
    {
        // 与第一刀共用同一判定：不该护 ⇒ 放行真移除
        return !GuWujiSearch.ShouldGuard(__instance);
    }
}

/// <summary>
/// 开战无条件发放（用户需求：「只要进入战斗就会给玩家和怪物添加，永久常驻」）。
/// 挂 <c>Hook.BeforeCombatStart</c> 的 **Postfix**（Prefix 时战斗单位可能还没装配好 Creature，
/// 与 GuLiuPaiBuffPatch 同一位置同一理由）。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
public static class GuWujiSearchCombatStartPatch
{
    private static bool _logged;

    [HarmonyPostfix]
    private static void After(IRunState runState, ICombatState? combatState)
    {
        try
        {
            if (combatState is null) return;
            var ctx = new ThrowingPlayerChoiceContext();
            _ = ApplyAllAsync(ctx, combatState);
        }
        catch (Exception e) { GD.PrintErr("[无极搜索] 开战发放补丁异常: " + e.Message); }
    }

    private static async Task ApplyAllAsync(PlayerChoiceContext ctx, ICombatState combat)
    {
        int lockTurn = GuWujiSearch.CurrentLockTurn();
        int hit = 0;

        // ★先固化名单再 await：连续 await 期间单位可能死亡被移出活集合（GuAttributePowers.cs:150 教训）
        List<Creature> targets = new();
        try
        {
            foreach (Player p in combat.Players)
                if (p?.Creature != null && p.Creature.IsAlive) targets.Add(p.Creature);
            foreach (Creature e in combat.HittableEnemies.ToList())
                if (e != null && e.IsAlive) targets.Add(e);
        }
        catch (Exception e) { GD.PrintErr("[无极搜索] 取单位名单失败: " + e.Message); }

        foreach (Creature c in targets)
        {
            try
            {
                if (c is null || !c.IsAlive) continue;
                // 幂等：本体 PowerCmd.Apply 对同类型是"合并层数"语义，重复发会变 2 层
                if (HasWujiSearch(c)) continue;

                await ApplyByTurnAsync(ctx, c, lockTurn);
                hit++;
            }
            catch (Exception ex) { GD.PrintErr("[无极搜索] 单个单位发放失败: " + ex.Message); }
        }

        if (hit > 0 && !_logged)
        {
            _logged = true;
            GD.Print($"[无极搜索] 开战发放完成：{lockTurn} 转无极搜索，共 {hit} 个单位（玩家+怪物，常驻不可清除）");
        }
    }

    /// <summary>按档位挂对应那个 Power（9 选 1）。用 switch 建表，避免反射按名字拼类名。</summary>
    internal static async Task ApplyByTurnAsync(PlayerChoiceContext ctx, Creature c, int lockTurn)
    {
        switch (lockTurn)
        {
            case 1: await PowerCmd.Apply<GuWujiSearch1Power>(ctx, c, 1m, c, null, true); break;
            case 2: await PowerCmd.Apply<GuWujiSearch2Power>(ctx, c, 1m, c, null, true); break;
            case 3: await PowerCmd.Apply<GuWujiSearch3Power>(ctx, c, 1m, c, null, true); break;
            case 4: await PowerCmd.Apply<GuWujiSearch4Power>(ctx, c, 1m, c, null, true); break;
            case 5: await PowerCmd.Apply<GuWujiSearch5Power>(ctx, c, 1m, c, null, true); break;
            case 6: await PowerCmd.Apply<GuWujiSearch6Power>(ctx, c, 1m, c, null, true); break;
            case 7: await PowerCmd.Apply<GuWujiSearch7Power>(ctx, c, 1m, c, null, true); break;
            case 8: await PowerCmd.Apply<GuWujiSearch8Power>(ctx, c, 1m, c, null, true); break;
            default: await PowerCmd.Apply<GuWujiSearch9Power>(ctx, c, 1m, c, null, true); break;
        }
    }

    /// <summary>身上是否已挂任一无极搜索档位。</summary>
    internal static bool HasWujiSearch(Creature c)
    {
        try { return c.Powers.Any(pw => GuWujiSearchPowerBase.LockTurnOf(pw) > 0); }
        catch { return false; }
    }
}
