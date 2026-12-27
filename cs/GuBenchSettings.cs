// 备置系统的两个开关（用户 2026-11-28 需求）：
//   ① 备置系统总开关 —— 默认**开启**，可单独关掉整套备置手牌机制；
//   ② 怪物强化开关   —— 默认**关闭**，开启后每往备置区放一张牌，
//      怪物血量上限 +10%、怪物造成伤害 +10%（按当前备置张数线性累加）。
//
// 【为什么单独存一份文件而不塞进 GuEconomy】
//   GuEconomy 的账本是**按局种子**存的（换局就重置），而这两个是玩家的**玩法偏好**，
//   应当跨局、跨存档一直保留 → 用独立的 user:// JSON，不带 seed 字段。
//
// 【关闭总开关后的行为】
//   · 卡组界面不挂交互层（完全不碰本体界面）；
//   · 战斗取牌旁路（SelectCombatCards 直接返回全牌库）；
//   · 牌库顺序与 BenchCount 都**保留不动**，重新打开即恢复原样。
//
// ⚠ 只用 Godot 公开 FileAccess/Json API；读写全部 try/catch，失败退化为默认值，不影响游戏。
#nullable enable
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>备置系统开关与派生数值。全局偏好，跨局保留。</summary>
internal static class GuBenchSettings
{
    private const string Path = "user://gu_bench_settings.json";

    /// <summary>每备置一张牌带来的怪物强化幅度（10%）。</summary>
    internal const decimal BoostPerCard = 0.10m;

    private static bool _loaded;
    private static bool _benchEnabled = true;    // 默认开启
    private static bool _monsterBoost;           // 默认关闭

    /// <summary>备置系统总开关（默认 true）。</summary>
    internal static bool BenchEnabled { get { EnsureLoaded(); return _benchEnabled; } }

    /// <summary>怪物强化开关（默认 false）。</summary>
    internal static bool MonsterBoost { get { EnsureLoaded(); return _monsterBoost; } }

    internal static void SetBenchEnabled(bool v)
    {
        EnsureLoaded();
        if (_benchEnabled == v) return;
        _benchEnabled = v;
        Save();
        GD.Print("[备置] 总开关 → " + (v ? "开启" : "关闭"));
    }

    internal static void SetMonsterBoost(bool v)
    {
        EnsureLoaded();
        if (_monsterBoost == v) return;
        _monsterBoost = v;
        Save();
        GD.Print("[备置] 怪物强化 → " + (v ? "开启" : "关闭"));
    }

    /// <summary>当前生效的强化倍率：1 + 0.1 × 备置张数（开关关闭时恒为 1）。</summary>
    internal static decimal BoostMultiplier(Player? p)
    {
        if (!MonsterBoost || p is null) return 1m;
        int n = GuBench.Count(p);
        return n <= 0 ? 1m : 1m + BoostPerCard * n;
    }

    /// <summary>给玩家看的一行强化提示（开关关闭时说明它没开）。</summary>
    internal static string BoostTip(Player? p)
    {
        if (!MonsterBoost) return "怪物强化：关（开启后每备置 1 张，怪物血量上限与伤害各 +10%）";
        int n = p is null ? 0 : GuBench.Count(p);
        int pct = (int)(BoostPerCard * n * 100m);
        return n <= 0
            ? "怪物强化：开（当前备置 0 张，暂无加成）"
            : $"怪物强化：开 · 备置 {n} 张 → 怪物血量上限 +{pct}%、造成伤害 +{pct}%";
    }

    // ---- 持久化（全局，不带种子）----

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;   // 先置位，避免读取过程中递归
        try
        {
            if (!FileAccess.FileExists(Path)) return;
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return;
            var d = parsed.AsGodotDictionary();
            // 缺字段一律取默认值，保证旧文件/半截文件不会让开关状态乱掉
            if (d.ContainsKey("benchEnabled")) _benchEnabled = (bool)d["benchEnabled"];
            if (d.ContainsKey("monsterBoost")) _monsterBoost = (bool)d["monsterBoost"];
        }
        catch (Exception e) { GD.PrintErr("[备置] 开关读取失败（按默认值）: " + e.Message); }
    }

    private static void Save()
    {
        try
        {
            var d = new Godot.Collections.Dictionary
            {
                ["benchEnabled"] = _benchEnabled,
                ["monsterBoost"] = _monsterBoost,
            };
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(d));
        }
        catch (Exception e) { GD.PrintErr("[备置] 开关保存失败: " + e.Message); }
    }
}