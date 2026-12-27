// 路线 B · #172 数值/平衡模型（编译级骨架，系数待标定）。
//
// 设计权威源：03_中间产物/遗物扩装_20261218/_route_b_design_map.json（balance 段）。
// 口径：1 BP = 1 点伤害（基准槽）；其余槽位按换算系数折成 BP 后才可跨槽比较与加总。
// 本类只做纯静态配置与纯函数折算，不触碰战斗模型；所有基准系数都是待标定草案值，
// 落地前需对照本体遗物实机数值与 #171 原子目录逐槽复核。
#nullable enable
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>原子效果 BP 定价与档位预算（#172）。</summary>
internal static class GuAtomBalance
{
    // ── 槽位换算系数（raw value × refPerPoint = BP）───────────────────────

    /// <summary>槽位 → 每单位 raw 值折合的 BP（refPerPoint）。</summary>
    private static readonly Dictionary<string, double> SlotRef = new(System.StringComparer.Ordinal)
    {
        ["伤害"] = 1.0,        // 基准槽
        ["格挡"] = 0.8,        // 可被破/被清，略低于伤害
        ["能量获取"] = 6.0,    // 稀缺资源，单段上限待标定
        ["最大能量"] = 4.0,
        ["抽牌数"] = 3.0,
        ["金币"] = 0.15,
        ["回血"] = 0.5,        // 非战斗场景，战斗内回血另计
        ["Power层数"] = 2.0,  // 按 Power 效果强度浮动，易爆需闸门
        ["星级费减免"] = 5.0,
        ["召唤量"] = 2.0,
        ["Orb值"] = 1.5,      // 充能/触发次数另计
        // 绝对倍率槽（路 A）：系数本身折算，ref 取 1.0 配形态权重，落档位预算区间
        ["伤害倍率"] = 1.0,
        ["减伤倍率"] = 1.0,
        ["格挡倍率"] = 1.0,
        // 减伤点数（负加法）：参照格挡，BP 按绝对值折算
        ["减伤点数"] = 0.8,
        ["概率"] = 1.0,        // 百分比按触发概率折算预期收益
        ["无（通知型）"] = 0.0 // 只挂事件，副作用另在闸门限额
    };

    // ── 档位预算区间（BP 闭区间）─────────────────────────────────────────

    /// <summary>档位 → [BP 下限, BP 上限]。</summary>
    private static readonly Dictionary<string, (int Min, int Max)> TierBudget = new(System.StringComparer.Ordinal)
    {
        ["weak"] = (3, 5),      // 低幅数值 / 单事件触发
        ["moderate"] = (6, 9),  // 常规数值叠加
        ["strong"] = (10, 14),  // 复合两段或强单段
        ["exotic"] = (15, 99)   // 特权/否定/复制型，必须过风险闸门
    };

    // ── 形态基准权重（baseWeight）────────────────────────────────────────

    /// <summary>形态 → 基准权重；AND 阻止 / OR 触发为区间，代表值取中值，区间见下方常量。</summary>
    private static readonly Dictionary<string, double> FormWeight = new(System.StringComparer.Ordinal)
    {
        ["事件通知"] = 0.0,
        ["透传数值"] = 1.0,
        ["集合原地改"] = 1.0,
        ["加法复合"] = 1.0,
        ["乘法复合"] = 2.5,   // 倍率段 ×1.5 折算高 BP；每件限 1 段
        ["乘法复合·系数"] = 2.5, // 绝对系数倍率段，同乘法复合段权重
        ["TryModify out 覆盖"] = 1.5,
        ["四段分段"] = 1.2,   // ModifyHpLost 逐段传值
        ["AND 阻止"] = (AndPrivilegeMinBP + AndPrivilegeMaxBP) / 2.0,
        ["OR 触发"] = (OrPrivilegeMinBP + OrPrivilegeMaxBP) / 2.0,
        ["奖励替换"] = 2.0,
        ["文本透传"] = 0.0
    };

    /// <summary>防御槽位（格挡 / 回血 / 能量获取）；防御 BP 占比闸门用。</summary>
    private static readonly HashSet<string> DefenseSlots = new(System.StringComparer.Ordinal) { "格挡", "回血", "能量获取" };

    /// <summary>特权否定/触发形态（AND 阻止 / OR 触发）。</summary>
    private static readonly HashSet<string> PrivilegeForms = new(System.StringComparer.Ordinal) { "AND 阻止", "OR 触发" };

    /// <summary>AND 阻止型特权否定定价区间（BP）。</summary>
    public const double AndPrivilegeMinBP = 3.0, AndPrivilegeMaxBP = 8.0;
    /// <summary>OR 触发型特权触发定价区间（BP）。</summary>
    public const double OrPrivilegeMinBP = 2.0, OrPrivilegeMaxBP = 6.0;

    // ── 条件机会系数（BP_eff = BP / opportunity）─────────────────────────

    /// <summary>条件标签 → 触发机会 ∈ [0.3, 1.0]。条件越苛刻机会越低，BP 可上浮。</summary>
    private static readonly Dictionary<string, double> ConditionOpportunity = new(System.StringComparer.Ordinal)
    {
        ["无条件"] = 1.0,
        ["常规局面"] = 0.7,     // 出牌后 / 回合中
        ["特定局面"] = 0.45,   // 空手 / 满血 / 格挡已破 / 特定牌
        ["稀有触发"] = 0.3      // 濒死 / 首次 / 特定敌人
    };

    // ── 风险闸门常量 ──────────────────────────────────────────────────────

    /// <summary>每件重组遗物乘法复合段 ≤ 1。</summary>
    public const int MaxMultiplierSegmentsPerRelic = 1;
    /// <summary>AND 阻止 + OR 触发 特权型合计 ≤ 2 件。</summary>
    public const int MaxAndOrPrivilegeCount = 2;
    /// <summary>防御（格挡+回血+能量获取）BP 占比上限 60%，防纯防御滚雪球。</summary>
    public const double DefenseBPShareCap = 0.60;
    /// <summary>Power 层数单次软上限，超出降级为弱档（骨架阈值待标定）。</summary>
    public const int PowerStackSoftCap = 3;

    /// <summary>
    /// 标定状态：true＝上方所有槽位系数/档位预算/形态权重/条件机会均为**草案默认值**，
    /// 尚未对照本体遗物实机数值逐槽复核。实机标定流程：
    ///   ① 读本体遗物实机数值 ⇒ 回填 SlotRef / TierBudget / FormWeight / ConditionOpportunity；
    ///   ② 逐条 AtomDef 填 BaseValue/ConditionTag/Tier；
    ///   ③ 过 ValidateGates 复核乘法段/特权件/防御占比/Power 上限/档位预算；
    ///   ④ 全部过闸后把本标记置 false。未标定前 Generator 只收 BaseValue&gt;0 原子，草案系数不进生成池。
    /// </summary>
    public const bool DraftBalance = true;

    // ── 折算查询 ─────────────────────────────────────────────────────────

    /// <summary>取槽位每单位 raw 的 BP 系数；未知槽位返回 0。</summary>
    internal static double SlotRefPerPoint(string slot)
        => SlotRef.TryGetValue(slot, out var r) ? r : 0.0;

    /// <summary>把某槽位的 raw 值折算成 BP（负档如减伤点数按绝对值折算）。</summary>
    internal static double SlotBP(string slot, double rawValue) => System.Math.Abs(rawValue) * SlotRefPerPoint(slot);

    /// <summary>取档位预算区间；未知档位按 weak 处理。</summary>
    internal static (int Min, int Max) BudgetOfTier(string tier)
        => TierBudget.TryGetValue(tier, out var b) ? b : TierBudget["weak"];

    /// <summary>取形态基准权重；未知形态返回 0。</summary>
    internal static double FormBaseWeight(string form)
        => FormWeight.TryGetValue(form, out var w) ? w : 0.0;

    /// <summary>取条件机会系数；未知标签按 1.0（无条件）处理。</summary>
    internal static double OpportunityOf(string conditionTag)
        => ConditionOpportunity.TryGetValue(conditionTag, out var o) ? o : 1.0;

    /// <summary>条件折减后 BP：BP_eff = BP / opportunity（opportunity 下限 0.3）。</summary>
    internal static double DiscountedBP(double bp, string conditionTag)
    {
        var opp = OpportunityOf(conditionTag);
        if (opp < 0.3) opp = 0.3;
        return bp / opp;
    }

    /// <summary>按 BP 反推档位（骨架：落入区间即返回对应档位；超出 exotic 上限归 exotic）。</summary>
    internal static string TierOfBP(double bp)
    {
        foreach (var kv in TierBudget)
        {
            if (bp >= kv.Value.Min && bp <= kv.Value.Max) return kv.Key;
        }
        return bp > TierBudget["exotic"].Max ? "exotic" : "weak";
    }

    // ── 原子定价与闸门校验（#172；纯函数，不触碰战斗模型）─────────────────

    /// <summary>单条原子折算 BP：槽位 raw × 形态权重，再按条件机会折减。事件/文本型权重 0 ⇒ BP 0（副作用走闸门限额）。</summary>
    internal static double AtomBP(AtomDef def)
    {
        if (def is null) return 0.0;
        var slotBP = SlotBP(def.Slot, def.BaseValue);
        var weight = FormBaseWeight(def.Form);
        return DiscountedBP(slotBP * weight, def.ConditionTag);
    }

    /// <summary>组合合计 BP（条件折减后）。</summary>
    internal static double TotalBP(System.Collections.Generic.IEnumerable<AtomDef> defs)
    {
        double total = 0;
        if (defs is null) return 0.0;
        foreach (var d in defs) total += AtomBP(d);
        return total;
    }

    /// <summary>乘法复合段数 ≤ 上限。</summary>
    internal static bool IsMultiplierWithinLimit(System.Collections.Generic.IEnumerable<AtomDef> defs)
    {
        int n = 0;
        foreach (var d in defs) if (d.Form == "乘法复合" || d.Form == "乘法复合·系数") n++;
        return n <= MaxMultiplierSegmentsPerRelic;
    }

    /// <summary>AND/OR 特权件数 ≤ 上限。</summary>
    internal static bool IsAndOrPrivilegeWithinLimit(System.Collections.Generic.IEnumerable<AtomDef> defs)
    {
        int n = 0;
        foreach (var d in defs) if (PrivilegeForms.Contains(d.Form)) n++;
        return n <= MaxAndOrPrivilegeCount;
    }

    /// <summary>防御槽 BP 占比（总 BP 为 0 时返回 0，不判溢出）。</summary>
    internal static double DefenseBPShare(System.Collections.Generic.IEnumerable<AtomDef> defs)
    {
        double total = 0, defense = 0;
        foreach (var d in defs)
        {
            var bp = AtomBP(d);
            total += bp;
            if (DefenseSlots.Contains(d.Slot)) defense += bp;
        }
        return total <= 0.0 ? 0.0 : defense / total;
    }

    /// <summary>Power 层数单次软上限内（超出降级弱档；骨架阈值待标定）。</summary>
    internal static bool PowerStacksWithinCap(System.Collections.Generic.IEnumerable<AtomDef> defs)
    {
        foreach (var d in defs)
            if (d.Slot == "Power层数" && d.BaseValue > PowerStackSoftCap) return false;
        return true;
    }

    /// <summary>合计 BP 是否落入指定档位预算区间。</summary>
    internal static bool WithinTierBudget(double bp, string tier)
    {
        var (min, max) = BudgetOfTier(tier);
        return bp >= min && bp <= max;
    }

    /// <summary>
    /// 汇总风险闸门违例；返回是否全部通过。违例条目写入 violations（调用方记日志 / 剔原子）。
    /// 闸门：乘法段数 / 特权件数 / 防御占比 / Power 层数 / 档位预算。
    /// </summary>
    internal static bool ValidateGates(System.Collections.Generic.IEnumerable<AtomDef> defs, string tier,
        out System.Collections.Generic.List<string> violations)
    {
        violations = new System.Collections.Generic.List<string>();
        var list = System.Linq.Enumerable.ToList(defs);
        if (!IsMultiplierWithinLimit(list)) violations.Add($"乘法复合段超过 {MaxMultiplierSegmentsPerRelic} 段");
        if (!IsAndOrPrivilegeWithinLimit(list)) violations.Add($"AND/OR 特权件超过 {MaxAndOrPrivilegeCount} 件");
        if (DefenseBPShare(list) > DefenseBPShareCap) violations.Add($"防御 BP 占比超过 {DefenseBPShareCap:P0}");
        if (!PowerStacksWithinCap(list)) violations.Add($"Power 层数超过软上限 {PowerStackSoftCap}");
        var bp = TotalBP(list);
        if (!WithinTierBudget(bp, tier)) violations.Add($"合计 BP {bp:0.##} 超出 {tier} 预算");
        return violations.Count == 0;
    }
}
