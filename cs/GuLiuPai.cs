// 流派境界 · 道痕区间 · 核心能力（2026-11-29 用户需求）
//
// ── 用户原话 ──
//   「将这个流派境界对应的道痕区间和修为对应和核心说明，添加到我的道痕谱遗物中，
//     并注册这几种流派境界的BUFF，把流派境界BUFF和永久减伤BUFF联系起来，
//     不同流派境界有不同数值的永久减伤BUFF，分别是10%，20%，30%，50%,75%,80%,100%,
//     也要给怪物流派境界BUFF，和永久增伤，永久减少的buff」
//
// ── 数据来源 ──
//   用户提供《蛊真人游戏设定表(5).xlsx》Sheet「境界-道痕-核心能力对照」第 3~10 行，共 8 个境界。
//   原文逐字录入，不做改写（修为对应列里的区间数字保持源表口径）。
//
// ── 境界判定口径 ──
//   用 **单一流派最高道痕**（<see cref="GuDaoHen.Max"/>），不是全部道痕总和。
//   理由：设定表说的是「流派境界」——玩家在某一道上的造诣，
//   求和会让「35 道各 100 点」的散修直接算成大高手，与设定不符。
//
// ── 区间缝隙的处理 ──
//   源表 7 档减伤对应 8 个境界，其中「普通」= 0%，其余 7 档一一对应。
//   ⚠ 源表有两处数值不连续：
//     · 无上大宗师止于 339,000，道主起于 400,000 —— 中间 61,000 的空档
//     · 准无上·大成修为注记写「39,000~252,250」但道痕区间写「31,750~252,250」（源表自身不一致）
//   处置：**按道痕区间升序、取"当前值 >= 该档下限"的最高档**（即左闭右开、缝隙归下一档），
//   不去猜源表意图，也不补数。339,000~400,000 落在「无上大宗师」，如实反映源表。
#nullable enable
using System;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>一个流派境界档位（对应设定表一行）。</summary>
internal sealed class GuLiuPaiTier
{
    /// <summary>境界名（源表 A 列原文）。</summary>
    internal required string Name { get; init; }

    /// <summary>道痕区间下限（含）。</summary>
    internal required int Min { get; init; }

    /// <summary>
    /// 道痕区间上限（源表 B 列原值，仅用于显示；判定只用 <see cref="Min"/>）。
    /// 最高档无上限，填 <see cref="int.MaxValue"/>。
    /// </summary>
    internal required int Max { get; init; }

    /// <summary>修为对应 / 备注说明（源表 C 列原文）。</summary>
    internal required string Realm { get; init; }

    /// <summary>核心能力（源表 D 列原文）。</summary>
    internal required string Ability { get; init; }

    /// <summary>
    /// 该境界对应的**永久减伤百分比**（用户指定序列 0/10/20/30/50/75/80/100）。
    /// 「普通」档用户在列举里没提，按 0% 处理（未踏入流派）。
    /// </summary>
    internal required int ReducePercent { get; init; }

    /// <summary>
    /// 该境界对应的**永久增伤百分比**（怪物侧用；玩家侧不发放，保持现有抽奖通道）。
    /// 口径＝该境界减伤档位的一半，取整到 5 的倍数，让"境界越高伤害越狠"可感知又不过分。
    /// </summary>
    internal int BoostPercent => (ReducePercent / 2) / 5 * 5;

    /// <summary>区间显示文本（源表 B 列口径，带千分位）。</summary>
    internal string RangeText => Max == int.MaxValue
        ? "≥ " + Min.ToString("n0")
        : Min.ToString("n0") + " ~ " + Max.ToString("n0");
}

/// <summary>
/// 流派境界总表与查询。全静态只读，不含任何运行时可变状态
/// （★2026-11-28 教训：静态可变字段不随本局清零，会跨局继承）。
/// </summary>
internal static class GuLiuPai
{
    /// <summary>
    /// 8 个境界，按道痕下限升序。判定靠 <see cref="IndexOf"/> 的线性扫描，
    /// 顺序必须与 <see cref="GuLiuPaiTier.Min"/> 升序一致。
    /// </summary>
    internal static readonly GuLiuPaiTier[] Tiers =
    {
        new()
        {
            Name = "普通", Min = 0, Max = 500,
            Realm = "一至五转（凡人蛊师）",
            Ability = "照本宣科运用流派蛊虫、杀招，无创造性。",
            ReducePercent = 0,
        },
        new()
        {
            Name = "大师", Min = 500, Max = 1_000,
            Realm = "一至五转（凡人蛊师）",
            Ability = "凭本能施展流派技艺，外人观之如艺术，流派运用行云流水。",
            ReducePercent = 10,
        },
        new()
        {
            Name = "宗师", Min = 1_000, Max = 6_000,
            Realm = "五转升仙～六转",
            Ability = "触类旁通，能模拟其他流派威能（如血道宗师用血道手段打奴道效果）。",
            ReducePercent = 20,
        },
        new()
        {
            Name = "大宗师", Min = 6_000, Max = 9_000,
            Realm = "六转蛊仙",
            Ability = "直接利用自然界野生道痕布阵，随意拆解重组流派杀招。",
            ReducePercent = 30,
        },
        new()
        {
            Name = "准无上大宗师·入门", Min = 9_000, Max = 31_750,
            Realm = "对应七转修为区间（9,000~31,750 道痕）",
            Ability = "流派理解深不可测，但未完全洞悉全部奥妙。",
            ReducePercent = 50,
        },
        new()
        {
            Name = "准无上大宗师·大成", Min = 31_750, Max = 252_250,
            Realm = "对应八转修为区间（39,000~252,250 道痕）",
            Ability = "八转主修流派的普遍境界；造诣近乎圆满，仍未突破「与天地齐平」。",
            ReducePercent = 75,
        },
        new()
        {
            Name = "无上大宗师", Min = 252_250, Max = 339_000,
            Realm = "八转巅峰临界点（含渡劫完成）",
            Ability = "掌握流派全部知识，推陈出新创无需仙元自行运转的杀招。",
            ReducePercent = 80,
        },
        new()
        {
            Name = "道主", Min = 400_000, Max = int.MaxValue,
            Realm = "九转尊者专属，炼化全流派道痕",
            Ability = "唯一身份，炼化天地间所有本流派野生道痕，超脱仙元操控道则，杀招永存。",
            ReducePercent = 100,
        },
    };

    /// <summary>
    /// 按道痕数取档位下标。取「>= 该档下限」的最高档 ⇒ 区间缝隙自动归下一档。
    /// 负数或 0 归 0 档（普通）。
    /// </summary>
    internal static int IndexOf(int daoHen)
    {
        int idx = 0;
        for (int i = 0; i < Tiers.Length; i++)
        {
            if (daoHen >= Tiers[i].Min) idx = i;
            else break;                      // 已升序，后面只会更大
        }
        return idx;
    }

    /// <summary>按道痕数取档位。</summary>
    internal static GuLiuPaiTier TierOf(int daoHen) => Tiers[IndexOf(daoHen)];

    // ★2026-12-14 第39轮：修「玩家永远看不见流派境界」。
    //
    // 根因（日志实证 godot.log :6613/:22028/:32077/:37164）：
    //   玩家侧只按「最高一道道痕」取档，而玩家道痕量级只有 0~2 点，
    //   够不到第一档 Min=500 ⇒ 永远落「普通」档 ⇒ ReducePercent<=0 ⇒ 一个 BUFF 都不发。
    //   而怪物侧走的是「玩家转数」判据（MonsterTier），所以同一行日志里
    //   怪物「大师」有 10% 减伤、玩家侧却一条都没有 —— 两套判据不同源造成的错觉。
    //
    // 修法：玩家侧也改成**双判据取较高档**（与怪物侧同源），
    //   即「最高一道道痕所达档位」与「玩家转数对应档位」取大者。
    //   这样 3 转玩家至少是「大师」10%，与他对面那只怪物同档，面板必然可见。
    //   道痕量级一旦堆上去（渡劫奖励/仙胎/尊者级），仍然按道痕取更高档，不削弱原设。

    /// <summary>
    /// 玩家当前境界下标：道痕档 与 转数档 取较高者。
    /// 两套判据都要，是因为玩家的道痕累积速度远低于境界表设计（源表按尊者量级写的）。
    /// </summary>
    internal static int PlayerTierIndex()
    {
        int byDaoHen = 0;
        try { byDaoHen = IndexOf(GuDaoHen.Max); } catch { byDaoHen = 0; }

        int rank = 1;
        try { rank = GuEconomy.Rank; } catch { rank = 1; }
        int byRank = IndexOf(MonsterTier(rank).Min);

        return Math.Max(byDaoHen, byRank);
    }

    /// <summary>玩家当前境界（双判据取较高档）。</summary>
    internal static GuLiuPaiTier Current() => Tiers[PlayerTierIndex()];

    /// <summary>
    /// 玩家侧减伤上限。
    /// ★2026-12-14 用户明确要求「减伤没有上限限制」⇒ 取 100，等于**不钳位**，
    ///   完全按境界表原值给（道主档 100% = 完全免疫，就是设定强度）。
    ///   这里保留成常量只是为了留一个可回滚的锚点，不作限制使用。
    /// </summary>
    internal const int PlayerReduceCap = 100;

    /// <summary>玩家实际生效的减伤百分比（不钳位，原表给多少就多少）。</summary>
    internal static int PlayerReduce(GuLiuPaiTier tier) => tier.ReducePercent;

    /// <summary>
    /// 怪物境界：按玩家当前转数递增，转数越高遇到的高手越多。
    /// 转数 1~2 普通，3 大师，4 宗师，5 大宗师，6 准无上·入门，
    /// 7 准无上·大成，8 无上大宗师，9+ 道主。下限夹在 0..7。
    /// </summary>
    internal static GuLiuPaiTier MonsterTier(int rank)
    {
        int idx = Math.Clamp(rank - 2, 0, Tiers.Length - 1);
        return Tiers[idx];
    }

    /// <summary>
    /// 怪物减伤百分比上限。
    /// ⚠ 源表最高档是 100%（完全免疫），给玩家是设定内的合理强度，
    ///   但怪物若也免疫就无解了 ⇒ 怪物侧钳到 80%，保留「必须靠特定手段破防」的高压感。
    ///   想还原成完全不钳，把这个常量改成 100 即可。
    /// </summary>
    internal const int MonsterReduceCap = 80;

    /// <summary>怪物实际生效的减伤百分比（含钳位）。</summary>
    internal static int MonsterReduce(GuLiuPaiTier tier) => Math.Min(tier.ReducePercent, MonsterReduceCap);
}