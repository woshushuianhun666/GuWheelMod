// ─────────────────────────────────────────────────────────────
//  GuSceneGuard —— 怪物骨骼场景名守卫（R1157）
//
//  为什么要有（实测账）：本体 MonsterModel.CreateVisuals 找不到场景时**静默回退 osty 占位**，
//    玩家看到的就是「我们的怪变成了奥提斯那套皮」。R1155 已定位蛊界第 2 幕两只人物怪是这么来的。
//  账本：四池里引用到的骨骼名逐个对本体 pck 核验（SlayTheSpire2.pck 2,163,073,192 B，
//    扫出 creature_visuals/*.tscn 共 128 个真场景），查出 3 个名字是**本体没有**的：
//      kaiser_crab（真名 kaiser_crab_boss）、the_kin（真名 kin_follower）、stabbot（本体无此机器人，用 axebot）
//    影响面：荒兽池 5 只（BS_0144/BS_0190/BS_0320/BS_0435/BS_0501 写的就是 stabbot）、
//    人物池回退表 3 个槽位、赛尔 54 只里 12 处引用 kaiser_crab/the_kin。
//  口径：只做「查表 → 换成真名」这一件事，不动数据表原文，改一次全池生效；
//    将来谁再写错名字，日志会留一行「[骨骼守卫] …」，不必再靠玩家眼睛发现。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSceneGuard
{
    /// <summary>本体 pck 里真实存在的 creature_visuals 场景名（2026-12-28 扫 pck 得出，共 128 个）。</summary>
    private static readonly HashSet<string> Vanilla = new(StringComparer.OrdinalIgnoreCase)
    {
        "aeonglass",
        "architect",
        "assassin_ruby_raider",
        "axe_ruby_raider",
        "axebot",
        "battle_friend_v1",
        "battle_friend_v2",
        "battle_friend_v3",
        "battleworn_dummy",
        "bowlbug_egg",
        "bowlbug_nectar",
        "bowlbug_rock",
        "bowlbug_silk",
        "brute_ruby_raider",
        "bygone_effigy",
        "byrdine_monster",
        "byrdonis",
        "byrdpip",
        "calcified_cultist",
        "ceremonial_beast",
        "chomper",
        "corpse_slug",
        "crossbow_ruby_raider",
        "crusher",
        "cubex_construct",
        "damp_cultist",
        "decimillipede",
        "decimillipede_segment_back",
        "decimillipede_segment_front",
        "decimillipede_segment_middle",
        "defect",
        "devoted_sculptor",
        "entomancer",
        "exoskeleton",
        "eye_with_teeth",
        "fabricator",
        "fake_merchant_monster",
        "fallback",
        "fat_gremlin",
        "flail_knight",
        "flyconid",
        "fogmog",
        "fool",
        "fossil_stalker",
        "frog_knight",
        "fuzzy_wurm_crawler",
        "gas_bomb",
        "globe_head",
        "gremlin_merc",
        "guardbot",
        "hatchling",
        "haunted_ship",
        "hunter_killer",
        "infested_prism",
        "inklet",
        "ironclad",
        "kaiser_crab_boss",
        "kaiser_crab_boss_setup",
        "kin_follower",
        "kin_priest",
        "knowledge_demon",
        "lagavulin_matriarch",
        "leaf_slime_m",
        "leaf_slime_s",
        "living_fog",
        "living_shield",
        "louse_progenitor",
        "magi_knight",
        "mawler",
        "mecha_knight",
        "mysterious_knight",
        "myte",
        "necrobinder",
        "nibbit",
        "noisebot",
        "osty",
        "ovicopter",
        "owl_magistrate",
        "paels_legion",
        "parafright",
        "phantasmal_gardener",
        "phrog_parasite",
        "punch_construct",
        "queen",
        "regent",
        "rocket",
        "scroll_of_biting",
        "seapunk",
        "sewer_clam",
        "shrinker_beetle",
        "silent",
        "skulking_colony",
        "slimed_berserker",
        "slithering_strangler",
        "sludge_spinner",
        "slumbering_beetle",
        "snapping_jaxfruit",
        "sneaky_gremlin",
        "soul_fysh",
        "soul_nexus",
        "spectral_knight",
        "spiny_toad",
        "terror_eel",
        "test_subject",
        "the_adversary_mk_one",
        "the_adversary_mk_three",
        "the_adversary_mk_two",
        "the_forgotten",
        "the_insatiable",
        "the_lost",
        "the_obscura",
        "the_spear",
        "thieving_hopper",
        "toadpole",
        "torch_head_amalgam",
        "tough_egg",
        "tracker_ruby_raider",
        "tunneler",
        "turret_operator",
        "twig_slime_m",
        "twig_slime_s",
        "two_tailed_rat",
        "vantom",
        "vine_shambler",
        "waterfall_giant",
        "wriggler",
        "wuppy",
        "zapbot",
    };

    /// <summary>写错的名字 → 本体真名（只放实测差异，不做模糊匹配）。</summary>
    private static readonly Dictionary<string, string> Alias = new(StringComparer.OrdinalIgnoreCase)
    {
        { "kaiser_crab", "kaiser_crab_boss" },
        { "the_kin", "kin_follower" },
        { "stabbot", "axebot" },
    };

    /// <summary>兜底场景：本体一定有、体型适中（荒兽池原本的默认值）。</summary>
    internal const string Default = "aeonglass";

    private static readonly HashSet<string> Warned = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>把任意骨骼名换成「本体真有的」；查不到就用 Default，并打一行日志（每个名字只说一次）。</summary>
    internal static string Resolve(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Default;
        string n = name!.Trim();
        if (Vanilla.Contains(n)) return n;
        if (Alias.TryGetValue(n, out string? alt) && Vanilla.Contains(alt)) return alt;
        if (Warned.Add(n)) Log.Warn("[骨骼守卫] 骨骼名 " + n + " 本体不存在，改用 " + Default + "（本体场景共 " + Vanilla.Count + " 个）");
        return Default;
    }

    internal static bool Exists(string? name) => !string.IsNullOrWhiteSpace(name) && Vanilla.Contains(name!.Trim());
}