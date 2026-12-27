// 路线 B · #173 注册表骨架（编译级，未接实机战斗）。
//
// 三层结构（权威源 _route_b_design_map.json routing 段）：
//   生成层：run seed + 目录版本号 → 确定性抽取原子组合（#174 快照可复现）
//   绑定层：AtomId 实例化绑定到具体我方遗物实例，落参数与原型名
//   路由层：Hook 触发时按 HookKey+Form 分发到已有 154 通路（RunAsync/ChainAnd/ChainOr/
//           RunSync/ChainPassThrough/专用 Modify）；未命中走原本体副本链回退。
// 本文件落地「原子定义 + 注册表 + 绑定记录」的数据结构；路由分发在 GuAtomRouter。
#nullable enable
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>原子绑定的对象域：遗物 / 卡牌 / Power·Buff·状态。R704 路线 B 扩域。</summary>
internal enum AtomOwnerKind
{
    /// <summary>遗物（路线 B 原域，行为不变）。</summary>
    Relic = 0,
    /// <summary>卡牌（攻击/技能/能力牌）。</summary>
    Card = 1,
    /// <summary>Power / Buff / 负面 Debuff / 场地·状态。</summary>
    Power = 2,
}

/// <summary>单条原子定义（#171 目录条目的运行期形态）。</summary>
internal sealed class AtomDef
{
    /// <summary>原子唯一 ID（目录版本内稳定）。</summary>
    public string AtomId { get; }
    /// <summary>挂载的 Hook 键（对齐 154 目录，如 BeforeCombatStart / ModifyEnergyGain）。</summary>
    public string HookKey { get; }
    /// <summary>形态（事件通知 / 透传数值 / 集合原地改 / 加法复合 / 乘法复合 / TryModify out 覆盖 / 四段分段 / AND 阻止 / OR 触发 / 奖励替换 / 文本透传）。</summary>
    public string Form { get; }
    /// <summary>数值槽位（对齐 #172 SlotRef 键）。</summary>
    public string Slot { get; }
    /// <summary>基准 raw 值（折 BP 前）。</summary>
    public double BaseValue { get; }
    /// <summary>条件标签（对齐 #172 ConditionOpportunity 键）。</summary>
    public string ConditionTag { get; }
    /// <summary>档位 weak / moderate / strong / exotic。</summary>
    public string Tier { get; }
    /// <summary>
    /// 动作参数（非数值族占位承载位，#192 骨架）：事件做什么 / AND 阻止条件 / OR 触发条件 /
    /// 集合改哪几项 / 奖励替换目标等。数值族为空；条目待 #172 标定后回填，当前不落行为。
    /// </summary>
    public IReadOnlyDictionary<string, Variant> ActionArgs { get; }

    public AtomDef(string atomId, string hookKey, string form, string slot,
        double baseValue, string conditionTag, string tier,
        Dictionary<string, Variant>? actionArgs = null)
    {
        AtomId = atomId; HookKey = hookKey; Form = form; Slot = slot;
        BaseValue = baseValue; ConditionTag = conditionTag; Tier = tier;
        ActionArgs = actionArgs ?? new Dictionary<string, Variant>(System.StringComparer.Ordinal);
    }
}

/// <summary>原子注册表：AtomId → 定义；并按 HookKey 分组供路由查询。</summary>
internal static class GuAtomCatalog
{
    static GuAtomCatalog() => GuAtomCatalogSeed.Seed();

    private static readonly Dictionary<string, AtomDef> ById = new(System.StringComparer.Ordinal);
    private static readonly Dictionary<string, List<AtomDef>> ByHook = new(System.StringComparer.Ordinal);

    /// <summary>登记一条原子；同 AtomId 覆盖旧定义。</summary>
    internal static void Register(AtomDef def)
    {
        ById[def.AtomId] = def;
        if (!ByHook.TryGetValue(def.HookKey, out var list))
        {
            list = new List<AtomDef>();
            ByHook[def.HookKey] = list;
        }
        if (!list.Contains(def)) list.Add(def);
    }

    internal static AtomDef? TryGet(string atomId)
        => ById.TryGetValue(atomId, out var d) ? d : null;

    /// <summary>取挂在指定 Hook 上的全部原子（无则空表）。</summary>
    internal static IReadOnlyList<AtomDef> ForHook(string hookKey)
        => ByHook.TryGetValue(hookKey, out var l) ? l : System.Array.Empty<AtomDef>();

    internal static int Count => ById.Count;

    /// <summary>注册表全部原子定义（只读视图）。</summary>
    internal static IReadOnlyCollection<AtomDef> All => ById.Values;

    /// <summary>清空注册表（目录版本切换 / 重放时用）。</summary>
    internal static void Clear() { ById.Clear(); ByHook.Clear(); }
}

/// <summary>对象实例 → 原子组合绑定（#173 绑定层；#174 快照序列化这份结构）。R704 扩域：Relic/Card/Power 三域共用。</summary>
internal sealed class AtomBinding
{
    /// <summary>对象域（遗物 / 卡牌 / Power）。</summary>
    public AtomOwnerKind Kind { get; }
    /// <summary>对象类型名（Type.Name 口径；遗物域沿用旧字段名 RelicTypeId）。</summary>
    public string RelicTypeId { get; set; }
    /// <summary>组合内的 AtomId 列表。</summary>
    public List<string> Atoms { get; }
    /// <summary>原子参数：AtomId → 槽位数值/覆盖值。</summary>
    public Dictionary<string, Variant> Params { get; }
    /// <summary>抽绑命中的本体原型名（R457 口径；回退链用）。</summary>
    public string VanillaPrototype { get; set; }
    /// <summary>本组合档位。</summary>
    public string Tier { get; set; }
    /// <summary>已用 BP 预算（#172 折减后合计）。</summary>
    public double BudgetUsedBP { get; set; }

    public AtomBinding(AtomOwnerKind kind, string typeId, string vanillaPrototype, string tier, double budgetUsedBP)
    {
        Kind = kind;
        RelicTypeId = typeId;
        Atoms = new List<string>();
        Params = new Dictionary<string, Variant>(System.StringComparer.Ordinal);
        VanillaPrototype = vanillaPrototype;
        Tier = tier;
        BudgetUsedBP = budgetUsedBP;
    }

    /// <summary>旧构造重载：遗物域兼容（R704 前调用点不变）。</summary>
    public AtomBinding(string relicTypeId, string vanillaPrototype, string tier, double budgetUsedBP)
        : this(AtomOwnerKind.Relic, relicTypeId, vanillaPrototype, tier, budgetUsedBP)
    {
    }
}
