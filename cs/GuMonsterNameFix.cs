// 怪物名兜底 + 取证（R1165 · 2026-12-28）
//
// 用户实测：战斗里看不到我们模组怪物的名字（血条/悬停都没有中文名）。
//
// 【本体硬事实（逐行核对，反编译件 MegaCrit.Sts2.Core.Nodes.Combat）】
//   · 敌人名字条 = NCreatureStateDisplay._nameplateLabel，取值只有一句：
//       `_nameplateLabel.SetTextAutoSize(creature.Name);`（SetCreature / RefreshValues 各一次）
//     ⇒ 名字条上显示什么，完全由 `Creature.Name` 决定，名字表在别处改都不算数。
//   · `Creature.Name`（Creature.cs:129）= `Monster.Title.GetFormattedText()`，
//     而 `MonsterModel.Title`（MonsterModel.cs:54）= `LocString("monsters", Id.Entry + ".name")`。
//     ⇒ Id.Entry 与 loc 键只要差一个字，名字条就既不是中文也不是空白，而是 `monsters.XXX.name`；
//        值为空串才是真空白。
//   · 名字条只在**悬停**时淡入（OnHovered → ShowNameplate），平时 alpha=0 是正常表现。
//
// 故本补丁只做两件事，不碰布局、不碰可见性：
//   ① 兜底：`Creature.Name` 取到空串 / 原始键（含 "monsters." 或 ".name"）时，
//      用我们自己的中文名表（修士 54 + 尊者 10 + 古人/蛊化兽 2，走 GuMonsterLoc；
//      荒兽池 511 走 GuBeastLocTable）替换成中文名。
//   ② 取证：每个 Entry 只打一行 `[怪物名] 战斗敌人 …`，
//      带「原标题」和「loc 键是否存在」——名字条还是空的话，看这一行就能分清是「文本层」还是「布局层」。
//
// ★ 必须登记进 ModEntry 的 Group1 白名单，否则 Harmony 静默 skip。
#nullable enable
using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(Creature), nameof(Creature.Name), MethodType.Getter)]
internal static class GuMonsterNameFallbackPatch
{
    private static readonly HashSet<string> Logged = new();
    private static Dictionary<string, string>? _beast;

    [HarmonyPostfix]
    private static void Postfix(Creature __instance, ref string __result)
    {
        try
        {
            MonsterModel? m = __instance.Monster;      // 玩家侧为 null，直接不管
            if (m is null) return;

            string entry = m.Id.Entry ?? "";
            string orig = __result ?? "";

            bool bad = string.IsNullOrWhiteSpace(orig)
                       || orig.StartsWith("monsters.", StringComparison.OrdinalIgnoreCase)
                       || orig.Contains(".name", StringComparison.OrdinalIgnoreCase);

            string? cn = bad ? Lookup(entry) : null;
            if (cn is not null) __result = cn;

            if (Logged.Add(entry))
            {
                bool exists;
                try { exists = LocString.Exists("monsters", entry + ".name"); }
                catch { exists = false; }
                Log.Info("[怪物名] 战斗敌人 " + entry + " 原标题「" + orig + "」 loc键存在=" + exists
                         + (cn is null ? "" : " → 已用中文名「" + cn + "」兜底"));
            }
        }
        catch
        {
            // 名字取不到就放行原值，绝不因为取名把战斗打断
        }
    }

    /// <summary>按 Entry 查中文名：修士/尊者走 GuMonsterLoc，荒兽池走 GuBeastLocTable。查不到返回 null。</summary>
    private static string? Lookup(string entry)
    {
        if (string.IsNullOrWhiteSpace(entry)) return null;

        string cn = GuMonsterLoc.CnNameOf(entry);
        if (!string.IsNullOrEmpty(cn)) return cn;

        _beast ??= BuildBeastTable();
        return _beast.TryGetValue(entry, out string? v) && !string.IsNullOrWhiteSpace(v) ? v : null;
    }

    private static Dictionary<string, string> BuildBeastTable()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, string name) in GuBeastLocTable.Entries)
        {
            // 表里是 "BS_0001.name" 的形式，这里归一成裸 Entry
            string k = key.EndsWith(".name", StringComparison.OrdinalIgnoreCase)
                ? key.Substring(0, key.Length - 5)
                : key;
            d[k] = name;
        }
        return d;
    }
}