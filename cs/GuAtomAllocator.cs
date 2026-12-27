// 路线 B · #172/#174 分配层（本轮新建）：把目录里的占位原子标成「可进生成池」的标定原子，
// 并按本局 seed 给每个我方遗物确定性配一组（档位预算 + 风险闸门）。
//
// 边界（必须如实）：
//   · 本层只做「选位 + 定价 + 写绑定表」，原子效果由 GuAtomExecutor 在数值型 Hook 末尾叠加；
//   · 仍然是**叠加**语义（本体副本链照跑，原子是额外值），不是「用原子整体替换本体效果」；
//     替换语义要等「原子 ↔ 本体原型方法」映射表做完，未做。
//   · 标定值是**按槽位基准的草案**（1 BP = 1 点伤害口径），未逐条对照本体遗物实机数值。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>原子分配层：标定池 + 确定性选位 + 绑定表写入（#172 定价 / #174 组合）。</summary>
internal static class GuAtomAllocator
{
    // ── 标定值：槽位 → 档位 raw 值（0 表示该档位不提供该槽位）─────────────
    // 口径：条件标签「常规局面」机会 0.7 ⇒ 实际 BP = raw × SlotRef / 0.7，下表已按档位区间反算过。
    // #172 标定证据（2026-12-19，源 = decomp\vanilla 304 个本体遗物类，逐类读 CanonicalVars）：
    //   · 抽牌数 本体 CardsVar 实测 {1,2,2,2,2,2,2,3,1,6}（BagOfPreparation/Pendulum/PaelsBlood…）⇒ 中位 2，上限 6，1/2/3 保留
    //   · 最大能量 本体 EnergyVar 实测多为 1（BlessedAntler/BloodSoakedRose/Ectoplasm/PaelsFlesh/Sozu…）⇒ 原草案 0/0/2 的 moderate=0 与本体不符，改为 0/1/2
    //   · 回血 本体 HealVar = 15（RegalPillow）⇒ strong 由 18 收到 15，与本体最高档对齐
    //   · 伤害 本体加法型只有 MiniatureCannon（ExtraDamage）与 MysticLighter（DamageVar 9m）⇒ 3/6/9 的 strong 与本体上限 9 齐平，保留
    //   · 格挡 本体只有乘法型（Vambrace ×2、PaelsLegion ×2、VitruvianMinion ×2），无加法型用例 ⇒ 4/7/11 仍是草案，无本体对照
    //   · 第二轮补齐（同源，读到 DynamicVars 实数）：
    //     - 金币：BowlerHat `new DynamicVar("GoldIncrease", 1.25m)`，`return amount * 1.25` ⇒ **本体是倍率语义**，改走 MultiplierSlotValues
    //     - Orb值：InfusedCore `ExtraDamage 1m`，`return value + 1` ⇒ 加法型，本体 +1，草案 2/3/6 太高，改 1/2/3
    //     - 伤害：MiniatureCannon `ExtraDamage 3m`（每次 +3）⇒ 本体强档就是 3，草案 strong=9 是 3 倍，收到 3/4/6
    //   · 能量获取 / 召唤量 / Power层数：遗物里 0 用例 —— 本轮已把整包 `sts2.dll` 反编译（3,935 个 .cs）复核：
    //     - Power层数：SneckoSkull 用 `new PowerVar<PoisonPower>(1m)` + `ModifyPowerAmountGivenAdditive` ⇒ **加法 +1**
    //       （另一件 UnsettlingLamp 走 `Multiplicative => 2m`，是 ×2 的另一条通路，与本槽位无关）
    //       ⇒ 1/2/4 收到 1/1/2
    //     - 能量获取：全包唯一实现是 NoEnergyGainPower `return 0m`（**清零语义**，不是加点数）⇒ 我方按加法 +1 属自造语义，
    //       无对照；保留 0/1/0 并在证据表写明"本体只有清零用法"
    //     - 召唤量：OstyCmd.Summon `amount = Hook.ModifySummonAmount(...)` 为加法改数量，无具体遗物实数 ⇒ 保留 1/2/0
    private static readonly Dictionary<string, (double Weak, double Moderate, double Strong)> SlotValues
        = new(StringComparer.Ordinal)
        {
            ["伤害"] = (3, 4, 6),
            ["格挡"] = (4, 7, 11),
            ["抽牌数"] = (1, 2, 3),
            ["回血"] = (6, 12, 15),
            ["Power层数"] = (1, 1, 2),
            ["最大能量"] = (0, 1, 2),
            ["能量获取"] = (0, 1, 0),
            ["召唤量"] = (1, 2, 0),
            ["Orb值"] = (1, 2, 3),
            // 减伤点数（负加法）：v 存负值，落值钳 0；分配侧不拦负档
            ["减伤点数"] = (-3, -5, -8)
        };

    /// <summary>
    /// 绝对系数档位（路 A）：v 直接存系数本身（1.10/1.50，减伤 0.90/0.75），
    /// 执行层 `mul *= v` 链相乘，不做百分点↔系数二次换算。已静态复核落在本体易伤 1.5 / 虚弱 0.75、
    /// 我方增伤上限 3.00 / 减伤下限 0.40 的安全区间。
    /// </summary>
    private static readonly Dictionary<string, (double Weak, double Moderate, double Strong)> CoefficientSlotValues
        = new(StringComparer.Ordinal)
        {
            ["伤害倍率"] = (1.10, 1.25, 1.50),   // ≥1 增伤（强档对齐本体易伤 1.5）
            ["减伤倍率"] = (0.90, 0.80, 0.75),   // <1 减伤（强档对齐本体虚弱 0.75）
            ["格挡倍率"] = (1.10, 1.25, 1.50),   // ≥1 增挡
        };

    /// <summary>
    /// 倍率型槽位（#172 第二轮）：本体用「×1.25」这种乘法语义的钩子，值以**百分比**存，
    /// 执行层按 `1 + v/100` 放大。塞点数会差一个量级，所以与点数表分开。
    /// </summary>
    private static readonly Dictionary<string, (double Weak, double Moderate, double Strong)> MultiplierSlotValues
        = new(StringComparer.Ordinal)
        {
            ["金币"] = (15, 20, 25)
        };

    /// <summary>
    /// #194 语义表硬闸：这 5 条 Hook 在语义映射表里判为「可替换」（out 覆盖 / 奖励替换），
    /// 会顶掉本体给出的结果。默认不进生成池，等「原子 ↔ 本体原型」审批表出来再放行；
    /// 即使形态被重新归到「加法复合」也一律跳过（双层保护）。
    /// </summary>
    private static readonly HashSet<string> ReplaceableHooks = new(StringComparer.Ordinal)
    {
        "ModifyPowerAmountReceived",
        "ModifyEnergyCostInCombat",
        "ModifyStarCost",
        "ModifyCardBeingAddedToDeck",
        "TryReplaceDefaultRoomRewards",
    };

    /// <summary>
    /// 非数值型误挂的两条（#172/R550 更正）：本体 `Hook.ModifyUnblockedDamageTarget`
    /// 与 `ModifyPreBlockDamageTarget` 返回值是 **Creature（受伤目标）**，语义是「换谁挨这一下」，
    /// 根本不是伤害点数/倍率。R545 当时写「可能是倍率」是猜的，这里更正。
    /// 仍不进生成池 —— 理由改成「非数值语义」。
    /// </summary>
    private static readonly HashSet<string> SemanticsUnprovenHooks = new(StringComparer.Ordinal)
    {
        "ModifyUnblockedDamageTarget",
        "ModifyPreBlockDamageTarget",
    };

    /// <summary>可标定形态：点数加法两种 + 百分点倍率 + 绝对系数倍率；事件通知/特权/文本/集合改不参与分配。</summary>
    private static readonly HashSet<string> CalibratedForms
        = new(StringComparer.Ordinal) { "透传数值", "加法复合", "乘法复合", "乘法复合·系数" };

    private static List<AtomDef>? _pool;
    private static readonly Dictionary<string, AtomDef> ById = new(StringComparer.Ordinal);

    /// <summary>取（或首次构建）标定池：对目录里每条可标定原子，按其档位生成一条带数值的副本。</summary>
    private static List<AtomDef> Pool()
    {
        if (_pool is not null) return _pool;
        _pool = new List<AtomDef>();
        ById.Clear();
        foreach (var def in GuAtomCatalog.All)
        {
            if (!CalibratedForms.Contains(def.Form)) continue;
            if (ReplaceableHooks.Contains(def.HookKey)) continue;
            if (SemanticsUnprovenHooks.Contains(def.HookKey)) continue;
            bool isCoeff = def.Form == "乘法复合·系数";
            bool isPct = def.Form == "乘法复合";
            var table = isCoeff ? CoefficientSlotValues : (isPct ? MultiplierSlotValues : SlotValues);
            if (!table.TryGetValue(def.Slot, out var vals)) continue;
            // 乘法表（百分点/绝对系数）档位恒正，过滤非正档；加法点数表允许负 v（减伤点数钳 0 在执行层做）
            bool mulTable = isCoeff || isPct;
            foreach (var tier in new[] { "weak", "moderate", "strong" })
            {
                double v = tier switch
                {
                    "weak" => vals.Weak,
                    "moderate" => vals.Moderate,
                    _ => vals.Strong
                };
                if (mulTable && v <= 0) continue;
                var cal = new AtomDef(
                    def.AtomId + "_" + tier,
                    def.HookKey, def.Form, def.Slot,
                    v,
                    tier == "weak" ? "无条件" : "常规局面",
                    tier);
                _pool.Add(cal);
                ById[cal.AtomId] = cal;
            }
        }
        return _pool;
    }

    /// <summary>按标定 ID 取定义（执行层用；不在池内返回 null）。</summary>
    internal static AtomDef? TryGet(string calibratedAtomId)
        => ById.TryGetValue(calibratedAtomId, out var d) ? d : null;

    /// <summary>标定池条数（诊断用）。</summary>
    internal static int PoolCount => Pool().Count;

    /// <summary>
    /// #192 骨架诊断：目录里未进数值标定池的原子，按形态分组计数（事件通知 / 集合改 / AND / OR /
    /// 分段 / 文本 / 奖励替换 / 未证）。只读、不参与分配；用于对照非数值族回调与动作参数回填进度。
    /// </summary>
    internal static IReadOnlyDictionary<string, int> NonNumericFamilyBreakdown()
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var def in GuAtomCatalog.All)
        {
            if (CalibratedForms.Contains(def.Form)) continue;
            if (ReplaceableHooks.Contains(def.HookKey) || SemanticsUnprovenHooks.Contains(def.HookKey)) continue;
            var key = def.Form.Length == 0 ? "(空形态)" : def.Form;
            result[key] = result.TryGetValue(key, out var n) ? n + 1 : 1;
        }
        return result;
    }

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

    /// <summary>结构闸门（不含预算）：乘法段 / 特权件 / 防御占比 / Power 层数。</summary>
    private static bool StructureGatesOk(IReadOnlyList<AtomDef> list)
    {
        if (!GuAtomBalance.IsMultiplierWithinLimit(list)) return false;
        if (!GuAtomBalance.IsAndOrPrivilegeWithinLimit(list)) return false;
        if (GuAtomBalance.DefenseBPShare(list) > GuAtomBalance.DefenseBPShareCap) return false;
        if (!GuAtomBalance.PowerStacksWithinCap(list)) return false;
        return true;
    }

    /// <summary>对象档位（一个类型一个档位，不随候选变）：50 / 35 / 15。R704：盐值带对象域前缀，避免跨域同类型名相撞。</summary>
    private static string PickTierForRelic(string seed, AtomOwnerKind kind, string relicType)
    {
        ulong h = Fnv1a(seed + "|" + (int)kind + "|" + relicType + "|tier") % 100;
        return h < 50 ? "weak" : h < 85 ? "moderate" : "strong";
    }

    /// <summary>
    /// 给单个对象配组合：该档位标定池内按哈希排序、同 Hook 只取一条、累计 BP 不超档位上限，
    /// 达到下限且至少两条即收手。成功返回 true。
    /// </summary>
    private static bool AssignAtTier(string seed, AtomOwnerKind kind, string relicType, AtomBinding binding, string tier)
    {
        var pool = Pool();
        var budget = GuAtomBalance.BudgetOfTier(tier);
        var ordered = new List<AtomDef>();
        foreach (var d in pool) if (d.Tier == tier) ordered.Add(d);
        if (ordered.Count == 0) return false;
        ordered.Sort((a, b) => Fnv1a(seed + "|" + (int)kind + "|" + relicType + "|" + a.AtomId)
            .CompareTo(Fnv1a(seed + "|" + (int)kind + "|" + relicType + "|" + b.AtomId)));

        var chosen = new List<AtomDef>();
        var usedHooks = new HashSet<string>(StringComparer.Ordinal);
        double bp = 0.0;

        foreach (var cand in ordered)
        {
            if (usedHooks.Contains(cand.HookKey)) continue;
            var trial = new List<AtomDef>(chosen) { cand };
            if (!StructureGatesOk(trial)) continue;
            var trialBP = GuAtomBalance.TotalBP(trial);
            if (trialBP > budget.Max) continue;

            chosen = trial;
            usedHooks.Add(cand.HookKey);
            bp = trialBP;
            if (bp >= budget.Min && chosen.Count >= 2) break;
        }
        if (chosen.Count == 0) return false;

        binding.Atoms.Clear();
        binding.Params.Clear();
        foreach (var d in chosen)
        {
            binding.Atoms.Add(d.AtomId);
            binding.Params[d.AtomId] = Variant.From(d.BaseValue);
        }
        binding.Tier = tier;
        binding.BudgetUsedBP = bp;
        return true;
    }

    /// <summary>
    /// 给单个对象配组合：先按本类型档位配，配不到就降到 weak 再试一次。
    /// 结果写进 binding（Atoms / Params / Tier / BudgetUsedBP）；两档都配不到则 binding 留空（回退本体副本链）。
    /// </summary>
    internal static void Assign(string seed, AtomOwnerKind kind, string relicType, AtomBinding binding)
    {
        var tier = PickTierForRelic(seed, kind, relicType);
        if (AssignAtTier(seed, kind, relicType, binding, tier)) return;
        if (tier != "weak") AssignAtTier(seed, kind, relicType, binding, tier: "weak");
    }

    /// <summary>遗物域旧重载（R704 前调用点不变）。</summary>
    internal static void Assign(string seed, string relicType, AtomBinding binding)
        => Assign(seed, AtomOwnerKind.Relic, relicType, binding);

    /// <summary>把分配结果拼成一行日志（便于实机核「每局不同、局内不变」）。</summary>
    internal static string Describe(AtomOwnerKind kind, string relicType, AtomBinding binding)
    {
        var parts = new List<string>();
        foreach (var id in binding.Atoms)
        {
            var d = TryGet(id);
            parts.Add(d is null ? id : $"{d.HookKey}:{d.Slot}+{d.BaseValue:0.##}");
        }
        return $"[{(int)kind}] {relicType} tier={binding.Tier} bp={binding.BudgetUsedBP:0.##} [{string.Join(", ", parts)}]";
    }

    /// <summary>遗物域旧重载（R704 前调用点不变）。</summary>
    internal static string Describe(string relicType, AtomBinding binding)
        => Describe(AtomOwnerKind.Relic, relicType, binding);
}
