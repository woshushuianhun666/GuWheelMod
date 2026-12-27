// 路线 B · #174 存档快照读写骨架（编译级，未接生成层）。
//
// 权威源：_route_b_design_map.json snapshot 段。
// 文件：user://guwheel_atom_snapshot.json
// schema：schema / runSeed / catalogVersion / relics{typeName → {atoms, params,
//         vanillaPrototype, tier, budgetUsedBP}} / createdAt。
// 一致性：
//   · 跨局：seed 不同 → 组合不同；局内生成一次后缓存不重摇；
//   · 读档：从快照还原同一套；快照缺失/损坏/种子不符 → 用本局 seed 确定性重放；
//   · 联机：主机快照同步随从；随从无快照时按主机种子确定性重放，目录版本须一致。
// 失效闸门（Load 返回 null 触发重放）：catalogVersion 不匹配 / JSON 损坏或缺 relics 段 /
// runSeed 为空或与当前局不符。
#nullable enable
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>单个遗物实例的原子组合快照条目。</summary>
internal sealed class AtomSnapshotEntry
{
    public List<string> Atoms { get; } = new();
    public Dictionary<string, Variant> Params { get; } = new(System.StringComparer.Ordinal);
    public string VanillaPrototype { get; set; } = "";
    public string Tier { get; set; } = "weak";
    public double BudgetUsedBP { get; set; }
}

/// <summary>整局原子快照数据。R704：遗物 / 卡牌 / Power 三域分桶。</summary>
internal sealed class AtomSnapshotData
{
    public string RunSeed { get; set; } = "";
    public string CatalogVersion { get; set; } = "";
    public Dictionary<string, AtomSnapshotEntry> Relics { get; } = new(System.StringComparer.Ordinal);
    public Dictionary<string, AtomSnapshotEntry> Cards { get; } = new(System.StringComparer.Ordinal);
    public Dictionary<string, AtomSnapshotEntry> Powers { get; } = new(System.StringComparer.Ordinal);
    public string CreatedAt { get; set; } = "";
}

/// <summary>原子快照读写（#174）。</summary>
internal static class GuAtomSnapshot
{
    private const string Path = "user://guwheel_atom_snapshot.json";
    // R704：schema 2 三域分桶；旧 schema1 快照失效重放。
    private const int SchemaVersion = 2;
    /// <summary>原子目录版本号；目录升级后旧快照失效重摇。</summary>
    internal const string CatalogVersion = "0.2.0-draft";

    /// <summary>读快照；任一失效闸门不符返回 null（调用方按本局 seed 确定性重放）。</summary>
    internal static AtomSnapshotData? Load(string runSeed)
    {
        if (string.IsNullOrEmpty(runSeed)) return null;
        try
        {
            if (!FileAccess.FileExists(Path)) return null;
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
            if (f is null) return null;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return null;
            var d = parsed.AsGodotDictionary();

            // 失效闸门：schema / 目录版本 / 种子 / relics 段
            if (!d.ContainsKey("schema") || (int)d["schema"] != SchemaVersion) return null;
            if (!d.ContainsKey("catalogVersion") || (string?)d["catalogVersion"] != CatalogVersion) return null;
            if (!d.ContainsKey("runSeed") || (string?)d["runSeed"] != runSeed) return null;
            if (!d.ContainsKey("relics") || d["relics"].VariantType != Variant.Type.Dictionary) return null;

            var data = new AtomSnapshotData
            {
                RunSeed = runSeed,
                CatalogVersion = CatalogVersion,
                CreatedAt = (string?)d["createdAt"] ?? ""
            };

            ReadSection(d["relics"], data.Relics);
            if (d.ContainsKey("cards") && d["cards"].VariantType == Variant.Type.Dictionary)
                ReadSection(d["cards"], data.Cards);
            if (d.ContainsKey("powers") && d["powers"].VariantType == Variant.Type.Dictionary)
                ReadSection(d["powers"], data.Powers);
            return data;
        }
        catch (Exception e)
        {
            GD.PrintErr("[原子快照] 读档失败（将确定性重放）: " + e.Message);
            return null;
        }
    }

    private static void ReadSection(Variant section, Dictionary<string, AtomSnapshotEntry> target)
    {
        if (section.VariantType != Variant.Type.Dictionary) return;
        foreach (var kv in section.AsGodotDictionary())
        {
            if (kv.Value.VariantType != Variant.Type.Dictionary) continue;
            var typeName = kv.Key.AsString();
            var ed = kv.Value.AsGodotDictionary();
            var entry = new AtomSnapshotEntry
            {
                VanillaPrototype = ed.ContainsKey("vanillaPrototype") ? (string?)ed["vanillaPrototype"] ?? "" : "",
                Tier = ed.ContainsKey("tier") ? (string?)ed["tier"] ?? "weak" : "weak",
                BudgetUsedBP = ed.ContainsKey("budgetUsedBP") ? (double)ed["budgetUsedBP"] : 0.0
            };
            if (ed.ContainsKey("atoms") && ed["atoms"].VariantType == Variant.Type.Array)
            {
                foreach (var a in ed["atoms"].AsGodotArray()) entry.Atoms.Add(a.AsString());
            }
            if (ed.ContainsKey("params") && ed["params"].VariantType == Variant.Type.Dictionary)
            {
                foreach (var p in ed["params"].AsGodotDictionary())
                    entry.Params[p.Key.AsString()] = p.Value;
            }
            target[typeName] = entry;
        }
    }

    /// <summary>写快照；runSeed 为空不落盘（对齐经济账本口径）。</summary>
    internal static void Save(AtomSnapshotData data)
    {
        if (string.IsNullOrEmpty(data.RunSeed)) return;
        try
        {
            if (string.IsNullOrEmpty(data.CreatedAt)) data.CreatedAt = DateTime.UtcNow.ToString("o");

            var root = new Godot.Collections.Dictionary
            {
                ["schema"] = SchemaVersion,
                ["runSeed"] = data.RunSeed,
                ["catalogVersion"] = data.CatalogVersion,
                ["relics"] = WriteSection(data.Relics),
                ["cards"] = WriteSection(data.Cards),
                ["powers"] = WriteSection(data.Powers),
                ["createdAt"] = data.CreatedAt
            };
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(root));
        }
        catch (Exception e) { GD.PrintErr("[原子快照] 保存失败: " + e.Message); }
    }

    private static Godot.Collections.Dictionary WriteSection(Dictionary<string, AtomSnapshotEntry> source)
    {
        var section = new Godot.Collections.Dictionary();
        foreach (var kv in source)
        {
            var paramsDict = new Godot.Collections.Dictionary();
            foreach (var p in kv.Value.Params) paramsDict[p.Key] = p.Value;

            var atoms = new Godot.Collections.Array();
            foreach (var a in kv.Value.Atoms) atoms.Add(a);

            section[kv.Key] = new Godot.Collections.Dictionary
            {
                ["atoms"] = atoms,
                ["params"] = paramsDict,
                ["vanillaPrototype"] = kv.Value.VanillaPrototype,
                ["tier"] = kv.Value.Tier,
                ["budgetUsedBP"] = kv.Value.BudgetUsedBP
            };
        }
        return section;
    }
}
