// 蛊界·遗物掉落（第 124 轮，用户口径：
//   「蛊界遗物『真正进池、能掉落』也补了，需要每个遗物包括初始遗物都会掉落，
//     可重复获得遗物和遗物效果」）
//
// ── 为什么之前「进了池也掉不出来」───────────────────────────────────────────
//   `GuRelicPoolPatch` 只挂了各角色池 `GenerateAllRelics` 的 **Postfix**，
//   作用只是让 `RelicModel.Pool`（本体写死 `AllRelicPools.First(...)`）取得到池，
//   从而悬停不再抛异常。但**实际抽奖用的是另一套东西**：
//     `RelicGrabBag.Populate(player, rng)`（Player.cs:373，开局只跑一次）
//       → `SharedRelicPool.GetUnlockedRelics()` + `player.Character.RelicPool.GetUnlockedRelics()`
//       → `list.RemoveAll(r => !{Common,Uncommon,Rare,Shop}.Contains(r.Rarity))`   ★关键
//   也就是说：
//     ① 开局按「共享池 + 本角色池」**拷一份快照**进袋子，之后抽奖只动这份快照；
//     ② **只有 Common/Uncommon/Rare/Shop 四档能进袋子**，
//        我方 Starter（空窍/元素封/蛮神图腾等）/Event/Ancient 全部被这一行过滤掉 ⇒ 永远抽不到。
//   `RelicGrabBag` 的 `_deques` 是 private，本体没有提供「中途加一件」的公开入口，
//   所以只能反射 `_deques` 往对应稀有度桶里补条目。
//
// ── 本文件做三件事 ─────────────────────────────────────────────────────────
//   ① `GuRelicBagPopulatePatch`：开局袋子建好后，把**全部蛊界遗物**按稀有度映射补进袋子。
//        Starter→Common、Event→Uncommon、Ancient→Rare、None→Uncommon，
//        Common/Uncommon/Rare/Shop 保持原档。⇒「每个遗物包括初始遗物都会掉落」。
//   ② `GuRelicStackablePatch`：把蛊界遗物的 `IsStackable` 一律判 true。
//        本体 `RelicCmd.Obtain` 里只有 `!IsStackable` 才从
//        `player.RelicGrabBag` / `RunState.SharedRelicGrabBag` 摘掉该遗物；
//        判 true 后拿到手也不会被「一局只能见一次」的规则锁死。
//   ③ `GuRelicReaddPatch`：每次获得蛊界遗物后，把一件**canonical**副本塞回袋子
//        （同 Id 最多留 2 件，避免把袋子刷成我方专场）。
//        ⇒ 可重复获得：抽走 → 获得 → 又回到袋里，下一层/下个宝箱还能再抽到。
//        重复获得的第二件是**独立遗物实例**（`AddRelicInternal` 不去重，本体允许同 Id 多件），
//        因此它自己的 `After*` / `Before*` / `Modify*` 钩子会各自跑一次 ⇒ **遗物效果按件数叠加**。
//        注意：极少数「只认第一件」的读法（`foreach ... if (r is X) return`）不会叠加，
//        这类点是取「是否存在」语义（如 Ensure 补发、转数对账），不影响效果本体。
//
// ── 约束 ─────────────────────────────────────────────────────────────────
//   ⚠ 全部只碰 `RelicGrabBag` 的私有字典 / `RelicModel.IsStackable` getter / `RelicCmd.Obtain` 的 Postfix，
//     不枚举 Description、不碰选角渲染路径、异常一律 try/catch 吞掉并打一行日志。
//     与 `GuRelicPoolDiagnosticPatch`（Prefix 兜底池）互不冲突：那条只管「取池」，本条只管「进袋」。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>蛊界遗物判定与袋子操作（三个补丁共用）。</summary>
internal static class GuRelicDrop
{
    /// <summary>同 Id 在袋里最多留几件（含第一件）。>1 只是让「刚抽到」不至于立刻消失。</summary>
    internal const int MaxCopiesPerRelic = 2;

    private static readonly Assembly OwnAssembly = typeof(GuRelicDrop).Assembly;

    private static readonly FieldInfo? DequesField =
        AccessTools.Field(typeof(RelicGrabBag), "_deques");

    /// <summary>是不是我方遗物（本 dll 里、RelicModel 子类、蛊界命名空间）。</summary>
    internal static bool IsOurs(RelicModel? r)
    {
        if (r is null) return false;
        var t = r.GetType();
        return t.Assembly == OwnAssembly
            && t.Namespace == "GuZhenRenWujiGuzhenrenChar"
            && typeof(RelicModel).IsAssignableFrom(t);
    }

    /// <summary>稀有度 → 袋子四档之一。袋子只认 Common/Uncommon/Rare/Shop（RelicGrabBag.cs:16-22）。</summary>
    internal static RelicRarity Bucket(RelicRarity rarity) => rarity switch
    {
        RelicRarity.Common => RelicRarity.Common,
        RelicRarity.Uncommon => RelicRarity.Uncommon,
        RelicRarity.Rare => RelicRarity.Rare,
        RelicRarity.Shop => RelicRarity.Shop,
        RelicRarity.Starter => RelicRarity.Common,   // 初始遗物也进池（用户明确要求）
        RelicRarity.Event => RelicRarity.Uncommon,
        RelicRarity.Ancient => RelicRarity.Rare,
        _ => RelicRarity.Uncommon,                    // None / 未知档落到 Uncommon，绝不丢
    };

    internal static Dictionary<RelicRarity, List<RelicModel>>? GetDeques(RelicGrabBag? bag)
    {
        if (bag is null || DequesField is null) return null;
        try { return DequesField.GetValue(bag) as Dictionary<RelicRarity, List<RelicModel>>; }
        catch { return null; }
    }

    /// <summary>把一件 canonical 遗物塞进袋子（同 Id 超过上限则不塞）。</summary>
    internal static bool AddToBag(RelicGrabBag? bag, RelicModel relic, string reason)
    {
        try
        {
            if (bag is null || relic is null) return false;
            // 我方遗物始终可回填；非我方（本体/第三方）只有在「允许重复遗物」总开关开启时才放行。
            if (!IsOurs(relic) && !GuModSettings.AllowDuplicateRelics) return false;
            var deques = GetDeques(bag);
            if (deques is null) return false;

            string id = relic.Id.ToString();
            int existing = 0;
            foreach (var list in deques.Values)
                existing += list.Count(x => x is not null && x.Id.ToString() == id);
            if (existing >= MaxCopiesPerRelic) return false;

            var bucket = Bucket(relic.Rarity);
            if (!deques.TryGetValue(bucket, out var bucketList))
            {
                bucketList = new List<RelicModel>();
                deques[bucket] = bucketList;
            }

            // 袋里必须放 canonical（局内获得件是 mutable 克隆，放进袋子会被下一手当成本体）
            var canonical = relic.CanonicalInstance ?? ModelDb.GetByIdOrNull<RelicModel>(relic.Id);
            if (canonical is null) return false;
            bucketList.Add(canonical);
            GD.Print("[蛊界遗物] 回填掉落袋(" + reason + "): " + id + " → " + bucket + "（现有 " + (existing + 1) + " 件）");
            return true;
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 回填掉落袋失败: " + e.Message); return false; }
    }

    /// <summary>枚举我方所有已登记的遗物模型（走 ModelDb.All，不依赖遗物池，池外也能补）。</summary>
    internal static List<RelicModel> AllOurs()
    {
        var result = new List<RelicModel>();
        var seen = new HashSet<string>();
        try
        {
            foreach (var m in ModelDb.All)
            {
                if (m is not RelicModel r) continue;
                if (!IsOurs(r)) continue;
                if (!seen.Add(r.Id.ToString())) continue;
                result.Add(r);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 枚举我方遗物失败: " + e.Message); }
        return result;
    }
}

/// <summary>
/// ① 开局袋子建好后注入全部蛊界遗物。
/// 本体落点：`Player.PopulateRelicGrabBagIfNecessary`(Player.cs:368) → `RelicGrabBag.Populate(Player, Rng)`。
/// </summary>
[HarmonyPatch(typeof(RelicGrabBag), nameof(RelicGrabBag.Populate), new[] { typeof(Player), typeof(Rng) })]
public static class GuRelicBagPopulatePatch
{
    [HarmonyPostfix]
    public static void Postfix(RelicGrabBag __instance, Player player)
    {
        try
        {
            var deques = GuRelicDrop.GetDeques(__instance);
            if (deques is null) { GD.PrintErr("[蛊界遗物] 取不到袋子 _deques，跳过注入"); return; }

            var ours = GuRelicDrop.AllOurs();
            int added = 0;
            foreach (var relic in ours)
            {
                if (GuRelicDrop.AddToBag(__instance, relic, "开局注入")) added++;
            }
            GD.Print("[蛊界遗物] 掉落袋注入完成：我方遗物 " + ours.Count + " 件，本次新增 " + added
                     + " 件；桶分布 " + string.Join("、", deques.Select(kv => kv.Key + "=" + kv.Value.Count)));
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 掉落袋注入失败（不阻断开局）: " + e.Message); }
    }
}

/// <summary>
/// ② 蛊界遗物一律可叠（可重复获得的前提）。
/// 本体 `RelicCmd.Obtain`：「不是 Stackable 就从玩家袋与共享袋里删掉该遗物」。
/// </summary>
[HarmonyPatch(typeof(RelicModel), "get_IsStackable")]
public static class GuRelicStackablePatch
{
    [HarmonyPostfix]
    public static void Postfix(RelicModel __instance, ref bool __result)
    {
        try { if (!__result && (GuRelicDrop.IsOurs(__instance) || GuModSettings.AllowDuplicateRelics)) __result = true; }
        catch { /* 判定失败就保持本体结果 */ }
    }
}

/// <summary>
/// ③ 获得后回填袋子 ⇒ 可重复获得；重复获得的第二件是独立实例 ⇒ 钩子各跑一次，效果按件数叠加。
/// </summary>
[HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain),
    new[] { typeof(RelicModel), typeof(Player), typeof(int) })]
public static class GuRelicReaddPatch
{
    [HarmonyPostfix]
    public static void Postfix(RelicModel relic, Player player)
    {
        try
        {
            if (relic is null || player is null) return;
            if (!GuRelicDrop.IsOurs(relic) && !GuModSettings.AllowDuplicateRelics) return;
            GuRelicDrop.AddToBag(player.RelicGrabBag, relic, "获得后回填");
        }
        catch (Exception e) { GD.PrintErr("[蛊界遗物] 获得后回填失败: " + e.Message); }
    }
}