// 路线 B · #174 生成层 + 快照读写接线（编译级骨架，未接实机开局/读档 Hook）。
//
// 三层闭环（权威源 _route_b_design_map.json snapshot 段）：
//   1. Restore  ：开局读快照，命中则还原绑定表（读档/联机恢复同一套）；
//   2. Generate ：快照缺失/损坏/种子不符/目录版本不符 ⇒ 用本局 seed 确定性重放；
//   3. Persist   ：局内生成一次后写快照，缓存不重摇。
//
// 一致性口径：
//   · 跨局：seed 不同 → 组合不同；
//   · 局内：生成一次后缓存，不重摇；
//   · 读档：从快照还原；缺失/损坏/种子不符 → 确定性重放；
//   · 联机：随从无快照时按主机种子确定性重放，目录版本须一致（快照闸门已在 GuAtomSnapshot）。
//
// 现状边界：#171 目录目前是 Hook 形态目录，尚未灌成可实例化的 AtomDef 清单；因此
// Generate 在目录为空时产出空原子组合（绑定骨架就位、可复现），具体原子待目录灌录后回填。
#nullable enable
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>原子组合生成层：快照还原 / 确定性生成 / 持久化桥接（#174）。</summary>
internal static class GuAtomGenerator
{
    /// <summary>FNV-1a 64 位稳定哈希（与 GuRelicOverlay 同口径，跨进程可复现）。</summary>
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

    /// <summary>整局进入：先还原快照；未命中则确定性生成；随后持久化。返回是否命中既有快照。</summary>
    internal static bool EnsureRun(string runSeed, IReadOnlyList<string> relicTypeNames)
    {
        if (relicTypeNames is null || relicTypeNames.Count == 0) return false;
        try
        {
            GuAtomRouter.ClearBindings();
            var restored = Restore(runSeed);
            if (!restored)
            {
                Generate(runSeed, relicTypeNames);
                Persist(runSeed);
            }
            return restored;
        }
        catch (Exception e)
        {
            GD.PrintErr("[原子生成] 本局建档失败（不影响本体叠加链）: " + e.Message);
            return false;
        }
    }

    /// <summary>读快照并还原绑定表（遗物/卡牌/Power 三域）；闸门不符（版本/种子/损坏）返回 false。</summary>
    internal static bool Restore(string runSeed)
    {
        var data = GuAtomSnapshot.Load(runSeed);
        if (data is null) return false;
        foreach (var kv in data.Relics)
            GuAtomRouter.SetBinding(ToBinding(AtomOwnerKind.Relic, kv.Key, kv.Value));
        foreach (var kv in data.Cards)
            GuAtomRouter.SetBinding(ToBinding(AtomOwnerKind.Card, kv.Key, kv.Value));
        foreach (var kv in data.Powers)
            GuAtomRouter.SetBinding(ToBinding(AtomOwnerKind.Power, kv.Key, kv.Value));
        return true;
    }

    /// <summary>
    /// 按本局 seed 确定性生成组合。目录种子为待标定占位（BaseValue=0），不参与生成；
    /// 标定原子（BaseValue&gt;0）就位后按 Fnv1a(seed|relicType|hook) 确定性抽组合。
    /// 无可标定原子时落空绑定骨架，原型名留空回退本体副本链。
    /// </summary>
    private static void Generate(string runSeed, AtomOwnerKind kind, IReadOnlyList<string> typeNames)
    {
        // 分配层（GuAtomAllocator）：标定池按本局 seed + 类型名确定性选位，
        // 每条落 1~3 条原子（档位预算 + 结构闸门已过），写 binding.Atoms / Params。
        // 无可用标定原子时 binding 为空，路由层回退本体副本链（保证不炸）。
        int assigned = 0;
        foreach (var typeName in typeNames)
        {
            var binding = new AtomBinding(kind, typeName, "", "weak", 0.0)
            {
                VanillaPrototype = ""
            };
            try
            {
                GuAtomAllocator.Assign(runSeed, kind, typeName, binding);
                if (binding.Atoms.Count > 0) assigned++;
                GuAtomExecutor.LogOnce("assign", GuAtomAllocator.Describe(kind, typeName, binding));
            }
            catch (Exception e)
            {
                GD.PrintErr("[原子分配] " + typeName + " 选位失败（回退本体副本链）: " + e.Message);
            }
            GuAtomRouter.SetBinding(binding);
        }
        GD.Print($"[原子分配] 本局建档 seed={runSeed} 域={(int)kind} {typeNames.Count} 件 / 配到原子 {assigned} 件 / 标定池 {GuAtomAllocator.PoolCount} 条");
    }

    /// <summary>遗物域旧重载（R704 前调用点不变）。</summary>
    private static void Generate(string runSeed, IReadOnlyList<string> relicTypeNames)
        => Generate(runSeed, AtomOwnerKind.Relic, relicTypeNames);

    /// <summary>单件补建档：任意类型（遗物/卡牌/Power）按本局 seed 抽一条词条，写进路由表。</summary>
    internal static bool EnsureBinding(string runSeed, AtomOwnerKind kind, string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return false;
        if (GuAtomRouter.GetBinding(kind, typeName) is not null) return false;
        try
        {
            var binding = new AtomBinding(kind, typeName, "", "weak", 0.0) { VanillaPrototype = "" };
            GuAtomAllocator.Assign(runSeed, kind, typeName, binding);
            GuAtomRouter.SetBinding(binding);
            if (binding.Atoms.Count > 0)
            {
                GuAtomExecutor.LogOnce("assign", GuAtomAllocator.Describe(kind, typeName, binding));
                return true;
            }
        }
        catch (Exception e) { GD.PrintErr("[原子分配] " + typeName + " 补建档失败: " + e.Message); }
        return false;
    }

    /// <summary>遗物域旧重载（R704 前调用点不变）。</summary>
    internal static bool EnsureBinding(string runSeed, string relicTypeName)
        => EnsureBinding(runSeed, AtomOwnerKind.Relic, relicTypeName);

    /// <summary>
    /// 跨域批量建档：对卡牌/Power 清单逐件补绑定，最后落一次快照。
    /// 供开局/读档建档桥在遗物域之后调用；清单为空直接返回。
    /// </summary>
    internal static void EnsureDomainBindings(string runSeed, AtomOwnerKind kind, IReadOnlyList<string> typeNames)
    {
        if (typeNames is null || typeNames.Count == 0) return;
        try
        {
            int assigned = 0;
            foreach (var typeName in typeNames)
            {
                if (EnsureBinding(runSeed, kind, typeName)) assigned++;
            }
            GD.Print($"[原子分配] 域={(int)kind} 清单 {typeNames.Count} 件 / 配到原子 {assigned} 件");
            Persist(runSeed);
        }
        catch (Exception e)
        {
            GD.PrintErr("[原子分配] 跨域建档失败（不影响本体链）: " + e.Message);
        }
    }

    /// <summary>把当前绑定表写快照（runSeed 为空不落盘，对齐经济账本口径）。</summary>
    internal static void Persist(string runSeed)
    {
        if (string.IsNullOrEmpty(runSeed)) return;
        var data = new AtomSnapshotData { RunSeed = runSeed, CatalogVersion = GuAtomSnapshot.CatalogVersion };
        foreach (var binding in GuAtomRouter.AllBindings)
        {
            switch (binding.Kind)
            {
                case AtomOwnerKind.Card: data.Cards[binding.RelicTypeId] = ToEntry(binding); break;
                case AtomOwnerKind.Power: data.Powers[binding.RelicTypeId] = ToEntry(binding); break;
                default: data.Relics[binding.RelicTypeId] = ToEntry(binding); break;
            }
        }
        GuAtomSnapshot.Save(data);
    }

    // ── 联机随从同步（#195，本轮新接）────────────────────────────────────
    // 口径（_route_b_design_map.json snapshot 段）：主机权威、随从跟随。
    //   · 随从本机已有同 seed 且快照闸门（schema / 目录版本 / 种子）通过 ⇒ 直接还原（等价于已拿到主机快照）；
    //   · 闸门不通过（无快照 / 版本不符 / 损坏 / 种子不符）⇒ 用主机 seed 确定性重放，与主机同一算法规格；
    //   · 随从**不写**自己的快照（避免随从缓存反向污染主机），Persist 仍只在 EnsureRun 里做。
    internal static bool EnsureFollowerRun(string hostSeed, IReadOnlyList<string>? hostRelicTypeNames)
    {
        if (string.IsNullOrEmpty(hostSeed)) return false;
        try
        {
            GuAtomRouter.ClearBindings();
            bool snapshotUsable = GuAtomSnapshot.Load(hostSeed) is not null; // 闸门内含 schema / 目录版本 / 种子校验
            if (snapshotUsable && Restore(hostSeed))
            {
                GD.Print($"[原子同步] 随从跟随主机快照 seed={hostSeed} 遗物 {hostRelicTypeNames?.Count ?? 0} 件 / 目录版本 {GuAtomSnapshot.CatalogVersion}");
                return true;
            }
            if (hostRelicTypeNames is null || hostRelicTypeNames.Count == 0)
            {
                GD.Print("[原子同步] 随从无主机快照且无遗物清单，跳过（回退本体副本链）");
                return false;
            }
            Generate(hostSeed, hostRelicTypeNames);
            GD.Print($"[原子同步] 随从按主机 seed 确定性重放 seed={hostSeed} 件数 {hostRelicTypeNames.Count}（未落本机快照）");
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr("[原子同步] 随从同步失败（不影响本体叠加链）: " + e.Message);
            return false;
        }
    }

    // ── 绑定 ↔ 快照条目互转 ───────────────────────────────────────────────

    private static AtomBinding ToBinding(AtomOwnerKind kind, string typeName, AtomSnapshotEntry entry)
    {
        var binding = new AtomBinding(kind, typeName, entry.VanillaPrototype, entry.Tier, entry.BudgetUsedBP);
        binding.Atoms.Clear();
        foreach (var a in entry.Atoms) binding.Atoms.Add(a);
        binding.Params.Clear();
        foreach (var p in entry.Params) binding.Params[p.Key] = p.Value;
        return binding;
    }

    private static AtomSnapshotEntry ToEntry(AtomBinding binding)
    {
        var entry = new AtomSnapshotEntry
        {
            VanillaPrototype = binding.VanillaPrototype,
            Tier = binding.Tier,
            BudgetUsedBP = binding.BudgetUsedBP
        };
        foreach (var a in binding.Atoms) entry.Atoms.Add(a);
        foreach (var p in binding.Params) entry.Params[p.Key] = p.Value;
        return entry;
    }
}
