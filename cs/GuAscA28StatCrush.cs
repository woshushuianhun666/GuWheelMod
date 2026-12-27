// ─────────────────────────────────────────────────────────────────────────────
//  进阶难度 A28「数值压制」（R172 第 3 步，2026-12-15，档位 LvStatCrush = 28）
//
//  给敌方怪物的血量与伤害上倍率。倍率是**银狼读实的源表原值**（方案 §4.2），
//  用户 2026-12-14 明令「数值上限/削弱类改动先按源表原值实现」⇒ **不加任何钳位**。
//
//      血量：Boss ×4.4 ／ 精英 ×2.3 ／ 普通 ×1.9
//      伤害：Boss ×2.2 ／ 精英 ×1.4 ／ 普通 ×1.3
//
//  ── 分档判据：用本体自己的 RoomType，不用银狼的类型集缓存 ──
//  方案 §4.2 说银狼是「ConditionalWeakTable<EncounterModel,HashSet<Type>> 缓存怪物类型集」。
//  实测本体 `ActModel` 自己就是这么分档的（`ActModel.cs:154/159/164`）：
//      AllRegularEncounters = ... e.RoomType == RoomType.Monster && !e.IsWeak
//      AllEliteEncounters   = ... e.RoomType == RoomType.Elite
//      AllBossEncounters    = ... e.RoomType == RoomType.Boss
//  ⇒ RoomType 就是本体的官方口径，**直接读它，不需要缓存、不需要建类型集**。
//  （EncounterTag 已实测排除：它是 Burrower/Chomper/Nibbit 这类**行为**标签，没有 Boss/精英语义。）
//
//  ── 血量挂点 ──
//  `Creature.ScaleMonsterHpForMultiplayer(EncounterModel?, int, int)`（`Creature.cs:392` public 非虚、
//  实测仅此一个重载）Postfix。调用点唯一：`CombatState.cs:249`，在 `AttachCreature` **之前**、
//  且仅 `side == CombatSide.Enemy` 才调 ⇒ 天然只作用敌方、天然拿到 encounter 与 actIndex。
//  ★本体方法是 `if (playerCount != 1) { ... }` ⇒ **单人局本体整段不执行**，所以倍率必须由我方
//    自己乘（不能指望"在本体结果上再乘"），多人局则是本体联机缩放之后再乘难度倍率。
//  ★写血量必须 `SetMaxHpInternal` ＋ `SetCurrentHpInternal` **成对**（本体 :396-397 自己就这么写），
//    只写 max 会让新怪当前血量停在旧值上。
//
//  ── 伤害挂点 ──
//  `Hook.ModifyDamage(...)`（`Hook.cs:1552`，实测 public static 仅此一个重载）Postfix。
//  ★双乘风险已逐调用点查清：
//    · 怪物意图预览 `AttackIntent.cs:90` 与真实结算 `CreatureCmd.cs:310` 都传
//      `CardPreviewMode.None` ＋ `ModifyDamageHookType.All` ⇒ 意图与结算各算一次，口径一致；
//    · 玩家卡牌 hover 预览 `DamageVar.cs:46`／`CalculatedDamageVar.cs:66`／`OstyDamageVar.cs:50`
//      传 `Normal`/`Upgrade` ⇒ 被下面条件①早退。
//  ★所以**不存在"预览比真实伤害小"的不一致**：会被放大的只有敌方攻击，而敌方攻击的意图预览
//    走的就是 None（会被正确放大，玩家能看到变大的意图数字）；玩家自己的卡牌走 Normal/Upgrade
//    且 dealer 是玩家，被条件①与③双重早退 ⇒ 数值不变。
//  ★条件②（hookType 含 Multiplicative）是防"同一次伤害被分两次调进来各乘一遍"：本体
//    `ModifyDamageHookType` 实测为 `Additive=2 / Multiplicative=4 / Cap=8 / All=0xE`（**有 Cap**），
//    而 `ModifyDamageInternal` 里三段各按位独立执行 ⇒ 若某处只传 Additive 又只传 Multiplicative
//    就会被乘两次，故只认 Multiplicative 那一次。
//
//  ── 硬前置：尊者豁免闸 ──
//  两处第一道判断都是 `GuWheelMod.GuZunzheScaleExempt.ShouldScale(creature)`（方案 §五）。
//  我方十大尊者：9 转、道痕 5e5~9.99e8、外壳 9＋难以杀灭 9,999,999，且「同生共死」会把怪的
//  涨上限同步灌给玩家上限 ⇒ 再乘 4.4 会顺着同生共死把膨胀灌进玩家（R42 int32 溢出方向）。
//
//  ── 排除名单 ──
//  银狼原文排除 `TorchHeadAmalgam`／`KinFollower`／`CentipedeSwarm.IsOffspring`。
//  ★实测线上 0.115 反编译件：前两类存在（`TorchHeadAmalgam.cs:20`、`KinFollower.cs:24`，均 sealed），
//    `CentipedeSwarm` 与 `IsOffspring` **全库零命中**（那是旧版或银狼自家的怪）⇒ **照抄会编译不过，
//    故本方只保留前两类**。日后若本体补上分裂怪，再往 ExcludedMonsterNames 里加。
//
//  ⚠ 两个类都必须登记 ModEntry.cs 的 Group1，否则一行日志都不会有（第 40/51/53 轮三次踩坑）。
//  ⚠ 全部 try/catch，异常一律「不改数值、放行原逻辑」，绝不因难度系统让战斗崩。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models.Monsters;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// A28 共用件：倍率表、排除名单、分档函数。纯静态。
/// 两侧补丁共用同一套判据，保证「看到的意图」与「吃到的伤害」口径一致。
/// </summary>
internal static class GuAscA28StatCrush
{
    internal const string Tag = "[蛊界难度]";

    // 血 / 伤 三档倍率（源表原值，**不加钳位**——用户 2026-12-14 明令）。
    internal const decimal HpBoss = 4.4m, HpElite = 2.3m, HpNormal = 1.9m;
    internal const decimal DmgBoss = 2.2m, DmgElite = 1.4m, DmgNormal = 1.3m;

    /// <summary>
    /// 排除名单：这些怪的倍率会引出本体机制问题（银狼读实），按类型名匹配。
    /// ★刻意用 `GetType().Name` 字符串比对而**不是** typeof：
    ///   ① 这两类是 sealed，将来本体改名/删除时，typeof 会让整个模组编译失败，
    ///      而字符串比对只是这一条排除失效（影响面小得多）；
    ///   ② 与本文件其它判据（IsZunzhe 走 Monster 类型）解耦，不引入新的编译期依赖。
    /// 实测存在：TorchHeadAmalgam.cs:20、KinFollower.cs:24。
    /// </summary>
    private static readonly string[] ExcludedMonsterNames = { "TorchHeadAmalgam", "KinFollower" };

    /// <summary>该单位是否在排除名单里。判据本身异常 ⇒ 按「不排除」处理（宁可多缩放，也不误放倍率漏洞）。</summary>
    internal static bool IsExcluded(Creature? c)
    {
        try
        {
            string? name = c?.Monster?.GetType().Name;
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < ExcludedMonsterNames.Length; i++)
            {
                if (name == ExcludedMonsterNames[i]) return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn(Tag + " A28 排除名单判定异常，按不排除处理: " + ex.Message, 2);
            return false;
        }
    }

    /// <summary>
    /// 该 encounter 属于哪一档。null / 非战斗房（Treasure/Shop/Event/...）一律返回 0 表示「不缩放」。
    /// 判据＝本体自己的 `EncounterModel.RoomType`（`EncounterModel.cs:52` abstract）。
    /// </summary>
    internal static int TierOf(EncounterModel? encounter)
    {
        try
        {
            if (encounter == null) return 0;
            return encounter.RoomType switch
            {
                global::MegaCrit.Sts2.Core.Rooms.RoomType.Boss => 3,
                global::MegaCrit.Sts2.Core.Rooms.RoomType.Elite => 2,
                global::MegaCrit.Sts2.Core.Rooms.RoomType.Monster => 1,
                _ => 0,
            };
        }
        catch (Exception ex)
        {
            Log.Warn(Tag + " A28 分档异常，按不缩放处理: " + ex.Message, 2);
            return 0;
        }
    }

    internal static decimal HpMultiplier(int tier) => tier switch
    {
        3 => HpBoss,
        2 => HpElite,
        1 => HpNormal,
        _ => 1m,
    };

    internal static decimal DmgMultiplier(int tier) => tier switch
    {
        3 => DmgBoss,
        2 => DmgElite,
        1 => DmgNormal,
        _ => 1m,
    };

    internal static string TierName(int tier) => tier switch
    {
        3 => "首领",
        2 => "精英",
        1 => "普通",
        _ => "不缩放",
    };

    /// <summary>
    /// 伤害侧「同一个 encounter 只打一行命中日志」的去重表。
    /// 用 CWT 是为了让 encounter 被回收时标记一起消失，不跨局累积。
    /// </summary>
    internal static readonly ConditionalWeakTable<EncounterModel, object> LoggedEncounters = new();

    /// <summary>首次见到该 encounter 返回 true（用于命中日志去重）。</summary>
    internal static bool MarkFirstLog(EncounterModel? encounter)
    {
        if (encounter == null) return true;
        try { return LoggedEncounters.TryGetValue(encounter, out _) == false; }
        catch { return true; }
    }

    internal static void MarkLogged(EncounterModel? encounter)
    {
        if (encounter == null) return;
        try { LoggedEncounters.Add(encounter, new object()); }
        catch { /* 已存在或已回收 ⇒ 无所谓，最多少打一行日志 */ }
    }
}

/// <summary>
/// A28 血量半边：挂 `Creature.ScaleMonsterHpForMultiplayer` Postfix。
/// 形参名逐字照抄本体（`encounter`/`playerCount`/`actIndex`），Harmony 按名字注入。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.ScaleMonsterHpForMultiplayer),
    new[] { typeof(EncounterModel), typeof(int), typeof(int) })]
internal static class GuAscA28StatCrushHpPatch
{
    private static void Postfix(Creature __instance, EncounterModel? encounter, int playerCount, int actIndex)
    {
        const string what = "A28 数值压制·血量";
        try
        {
            if (!GuDifficulty.Has(GuDifficulty.LvStatCrush)) return;   // 没开到 28 档
            if (!GuModSettings.AscExtraStatCrush) return;              // ★R1086 附加层开关

            // 豁免闸第一道（方案 §五 硬前置）。
            if (!GuWheelMod.GuZunzheScaleExempt.ShouldScale(__instance)) return;

            if (GuAscA28StatCrush.IsExcluded(__instance))
            {
                Log.Info(GuAscA28StatCrush.Tag + " " + what + " 跳过（排除名单）: "
                         + (__instance.Monster?.GetType().Name ?? "?"));
                return;
            }

            int tier = GuAscA28StatCrush.TierOf(encounter);
            decimal mult = GuAscA28StatCrush.HpMultiplier(tier);
            if (mult <= 1m) return;

            decimal before = __instance.MaxHp;
            if (before <= 0m) return;   // 0 血单位（特殊占位怪）不乘，免得乘完还是 0 却打了日志

            decimal after = Math.Ceiling(before * mult);
            // ★成对写：只抬上限会把当前血停在旧值（本体 :396-397 自己就是成对的）。
            __instance.SetMaxHpInternal(after);
            __instance.SetCurrentHpInternal(after);

            Log.Info(GuAscA28StatCrush.Tag + " " + what + " 命中: "
                     + (__instance.Monster?.GetType().Name ?? "?")
                     + " 档位=" + GuAscA28StatCrush.TierName(tier)
                     + " ×" + mult + " 血量 " + before + "→" + after
                     + "（第" + (actIndex + 1) + "幕，联机人数" + playerCount + "）");
        }
        catch (Exception ex)
        {
            // 血量没缩放 = 怪变简单，不 = 游戏崩。任何异常都放行。
            Log.Warn(GuAscA28StatCrush.Tag + " " + what + " 异常，按原血量放行: "
                     + ex.GetType().Name + " " + ex.Message, 2);
        }
    }
}

/// <summary>
/// A28 伤害半边：挂 `Hook.ModifyDamage` Postfix。
/// ★实测该方法 public static 仅此一个重载 ⇒ 未指定参数类型数组；
///   若将来本体加了重载，必须补 `new[] { ... }`，否则会撞 Ambiguous 静默不装（R37 教训）。
/// ★不声明本体的 `out IEnumerable&lt;AbstractModel&gt; modifiers`：Postfix 只需要按名字注入自己要的形参。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class GuAscA28StatCrushDamagePatch
{
    private static void Postfix(
        ICombatState? combatState,
        Creature? dealer,
        ValueProp props,
        ModifyDamageHookType modifyDamageHookType,
        CardPreviewMode previewMode,
        ref decimal __result)
    {
        const string what = "A28 数值压制·伤害";
        try
        {
            // ① UI 预览一律不动（玩家卡牌 hover 走 Normal/Upgrade；敌方意图走 None 会正常放大）。
            if (previewMode != CardPreviewMode.None) return;
            // ② 只认「倍率段」这一次调用，防同一次伤害被分段各乘一遍。
            if (!modifyDamageHookType.HasFlag(ModifyDamageHookType.Multiplicative)) return;
            // ③ 只作用敌方出手。
            if (dealer == null || !dealer.IsEnemy) return;
            // 豁免闸第一道。
            if (!GuWheelMod.GuZunzheScaleExempt.ShouldScale(dealer)) return;

            if (!GuDifficulty.Has(GuDifficulty.LvStatCrush)) return;   // 没开到 28 档
            if (!GuModSettings.AscExtraStatCrush) return;              // ★R1086 附加层开关

            if (GuAscA28StatCrush.IsExcluded(dealer)) return;

            int tier = GuAscA28StatCrush.TierOf(combatState?.Encounter);
            decimal mult = GuAscA28StatCrush.DmgMultiplier(tier);
            if (mult <= 1m) return;

            decimal before = __result;
            if (before <= 0m) return;

            __result = before * mult;

            // 数值结果分支必打日志（纪律），但伤害每回合算很多次 ⇒ 每个 encounter 只打一行。
            EncounterModel? enc = combatState?.Encounter;
            if (GuAscA28StatCrush.MarkFirstLog(enc))
            {
                GuAscA28StatCrush.MarkLogged(enc);
                Log.Info(GuAscA28StatCrush.Tag + " " + what + " 命中: "
                         + (dealer.Monster?.GetType().Name ?? "?")
                         + " 档位=" + GuAscA28StatCrush.TierName(tier)
                         + " ×" + mult + "（本场首次，后续同场不再重复打点）");
            }
        }
        catch (Exception ex)
        {
            // 异常 ⇒ __result 保持本体原值（我方未改动，或改动后崩在日志行——
            // 故把 __result 的写回放在日志之前，日志异常不会影响数值）。
            Log.Warn(GuAscA28StatCrush.Tag + " " + what + " 异常: "
                     + ex.GetType().Name + " " + ex.Message, 2);
        }
    }
}
