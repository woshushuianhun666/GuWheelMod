// 蛊界·元素药水池接线（第 62 轮，2026-12-13）
//
// 本体的药水池列表是静态 getter，独立模组只能靠 Harmony 追加。
// 三处都要追加（照 ExampleMod\cs\Patches.cs:41/48/70 的写法）：
//   AllCharacterPotionPools —— 角色专属池列表
//   AllPotionPools          —— 全部池列表
//   AllPotions              —— 全部药水列表（缺这处则抽不到，且悬停取池会抛异常）
//
// ⚠ 这三个补丁类**必须登记进 ModEntry.cs 的 Group1 白名单**，
//   否则 PatchAll 会按白名单过滤掉它们 —— dll 装上了也一行日志都没有（第 40/51/53 轮三次踩坑）。
#nullable enable
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(ModelDb), nameof(ModelDb.AllCharacterPotionPools), MethodType.Getter)]
public static class GuElementPotionPoolsPatch
{
    private static void Postfix(ref IEnumerable<PotionPoolModel> __result)
    {
        try { __result = __result.Append(ModelDb.PotionPool<GuElementPotionPool>()).Distinct(); }
        catch { }
    }
}

[HarmonyPatch(typeof(ModelDb), nameof(ModelDb.AllPotionPools), MethodType.Getter)]
public static class GuElementAllPotionPoolsPatch
{
    private static void Postfix(ref IEnumerable<PotionPoolModel> __result)
    {
        try { __result = __result.Append(ModelDb.PotionPool<GuElementPotionPool>()).Distinct(); }
        catch { }
    }
}

[HarmonyPatch(typeof(ModelDb), nameof(ModelDb.AllPotions), MethodType.Getter)]
public static class GuElementAllPotionsPatch
{
    private static void Postfix(ref IEnumerable<PotionModel> __result)
    {
        try { __result = __result.Concat(ModelDb.PotionPool<GuElementPotionPool>().AllPotions).Distinct(); }
        catch { }
    }
}
