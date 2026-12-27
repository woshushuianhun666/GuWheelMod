// 蛊界·元素属性系统（第 62 轮，2026-12-13）
//
// ── 用户需求原话 ──
//   「元素属性你就按照我们的所有流派道痕就有多少个属性给就可以，机制可以参考赛尔号模组的属性机制，
//     就是龙属性，光属性，暗属性，圣灵属性。这些结算机制记录你永久改变属性的元素。
//     持有期间，于每场战斗开始时重新施加该元素。当前属性：{当前元素}。
//     （使用「永久变 X 系」药水或庆典多味豆时自动附身）」
//   追加：「属性加成：在每场战斗开始时，获得 AttributeAmount+1 个随机属性加成。战后获得等量金币。
//          （由事件决定 AttributeAmount=1/2/5）」
//
// ── 我为什么要做成「36 流派 = 36 属性」+「映射回赛尔号 26 属性查表」──
//   用户第一句就定了属性数 = 我方流派数。权威流派表在 GuDaoHen.Schools，实算 36 个
//   （金木水炎土气风雷冰雪/血骨力毒魂智梦/阵星信运律宙宇/炼丹奴食画剑兵音/人天阴阳/杀/禁）。
//   ⚠ ExampleMod 侧 DaoSchools.All 只有 35 个（缺「禁道」），**不能拿它当权威**。
//   赛尔号只有 26 个属性（草水火飞行电机械地普通冰超能战斗光暗神秘龙圣灵次元远古邪恶
//   自然王者混沌神灵轮回虫虚空），语义与我们的道完全不同（我们是力/兵/剑/律）。
//   用户拍板「语义映射赛尔号」⇒ 每个流派映射到最接近的赛尔号属性，克制倍率查它的 26×26 表。
//   好处：1296 格里没有一格是我编的，全部来自赛尔号源码（见 MapTable 注释与
//   reference/seer/decompiled/Seer/Powers/Seer*Power.cs 各 MultiplierTable）。
//
// ── 赛尔号原机制（源码级，SeerElementPower.cs）──
//   克制系数 1.5、被克系数 0.75；伤害钩子 ModifyDamageMultiplicative 只认三件事：
//     ① dealer == Owner（只有自己打出去的攻击）
//     ② props.IsPoweredAttack()（只认「有威力的攻击」，中毒/反伤/直伤不算）
//     ③ 自己身上元素里 (int)ElementType 最小的那个才结算（多元素去重，防叠乘）
//   多元素合成（ComputeMatchup / MergeCoefficients）：
//     守方 1 个属性 → Merge(攻方每个 vs 它)
//     攻方 1 个属性 → Merge(它 vs 守方每个)
//     双方都多个   → 对每个守方属性算 Merge(攻方全部)，再取平均
//     Merge(xs) = avg * (1 + max(0, 克制数-1)) / (1 + 免疫数)
//   附加两个改造器：SeerNoWeaknessPower（倍率<1 强制归 1）、
//   SeerHolyEdictWindLanPower（自己打人强改 1.5、被打强改 0.75）。两者本轮一并移植。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 我方 36 个元素属性，顺序**逐字对齐** <see cref="GuDaoHen.Schools"/>，序号即 (int) 值。
/// ⚠ 这个顺序同时决定「多元素时哪个生效」（取序号最小者，与赛尔号同口径），改动会让旧存档的属性漂移。
/// </summary>
public enum GuElementType
{
    // 五行与气象（0-8）
    Jin = 0, Mu = 1, Shui = 2, Yan = 3, Tu = 4, Qi = 5, Feng = 6, Lei = 7, Bingxue = 8,
    // 血肉与魂智（9-15）
    Xue = 9, Gu = 10, Li = 11, Du = 12, Hun = 13, Zhi = 14, Meng = 15,
    // 天象与规理（16-22）
    Zhen = 16, Xing = 17, Xin = 18, Yun = 19, Lv = 20, Zhou = 21, Yu = 22,
    // 技艺与杂学（23-30）
    Lian = 23, Dan = 24, Nu = 25, Shi = 26, Hua = 27, Jian = 28, Bing = 29, Yin = 30,
    // 至高与本源（31-33）
    Ren = 31, Tian = 32, Yinyang = 33,
    // 杀伐（34）
    Sha = 34,
    // 禁制（35）
    Jinzhi = 35,
}

/// <summary>赛尔号 26 个原版属性（仅作映射目标，不注册成 Power）。</summary>
public enum SeerElementType
{
    Grass = 0, Water = 1, Fire = 2, Flying = 3, Electric = 4, Mechanical = 5, Ground = 6,
    Normal = 7, Ice = 8, Psychic = 9, Fighting = 10, Light = 11, Shadow = 12, Mysterious = 13,
    Dragon = 14, Holy = 15, Dimensional = 16, Ancient = 17, Evil = 18, Nature = 19, King = 20,
    Chaos = 21, Divine = 22, Reincarnation = 23, Bug = 24, Void = 25,
}

/// <summary>
/// 元素属性总表：36 流派 ⇄ 赛尔号属性映射 + 26×26 克制表 + 倍率合成算法。
/// 纯静态、无状态，遗物/Power/药水共用这一份，避免口径分裂。
/// </summary>
public static class GuElementChart
{
    /// <summary>克制系数（赛尔号 SeerElementPower.CounterCoefficient）。</summary>
    public const decimal Counter = 1.5m;

    /// <summary>被克系数（赛尔号 SeerElementPower.WeakCoefficient）。</summary>
    public const decimal Weak = 0.75m;

    /// <summary>属性总数 = 我方流派数。</summary>
    public const int Count = 36;

    /// <summary>36 个属性的中文名，下标与 <see cref="GuElementType"/> 一致。</summary>
    public static readonly string[] Names =
    [
        "金道", "木道", "水道", "炎道", "土道", "气道", "风道", "雷道", "冰雪道",
        "血道", "骨道", "力道", "毒道", "魂道", "智道", "梦道",
        "阵道", "星道", "信道", "运道", "律道", "宙道", "宇道",
        "炼道", "丹道", "奴道", "食道", "画道", "剑道", "兵道", "音道",
        "人道", "天道", "阴阳道",
        "杀道",
        "禁道",
    ];

    /// <summary>36 个属性的英文 Entry 片段（用于本地化键 GU_ELEMENT_&lt;KEY&gt;）。</summary>
    public static readonly string[] Keys =
    [
        "JIN", "MU", "SHUI", "YAN", "TU", "QI", "FENG", "LEI", "BINGXUE",
        "XUE", "GU", "LI", "DU", "HUN", "ZHI", "MENG",
        "ZHEN", "XING", "XIN", "YUN", "LV", "ZHOU", "YU",
        "LIAN", "DAN", "NU", "SHI", "HUA", "JIAN", "BING", "YIN",
        "REN", "TIAN", "YINYANG",
        "SHA",
        "JINZHI",
    ];

    /// <summary>
    /// 36 流派 → 赛尔号 26 属性的映射（用户拍板「语义映射」）。
    /// 下标与 <see cref="GuElementType"/> 一致；映射依据写在右侧。
    /// </summary>
    private static readonly SeerElementType[] MapTable =
    [
        SeerElementType.Mechanical,    // 0  金道 → 机械（金属）
        SeerElementType.Grass,         // 1  木道 → 草
        SeerElementType.Water,         // 2  水道 → 水
        SeerElementType.Fire,          // 3  炎道 → 火
        SeerElementType.Ground,        // 4  土道 → 地面
        SeerElementType.Flying,        // 5  气道 → 飞行（御气）
        SeerElementType.Flying,        // 6  风道 → 飞行（御风）
        SeerElementType.Electric,      // 7  雷道 → 电
        SeerElementType.Ice,           // 8  冰雪道 → 冰
        SeerElementType.Evil,          // 9  血道 → 邪恶（血祭）
        SeerElementType.Ancient,       // 10 骨道 → 远古（白骨亡灵）
        SeerElementType.Fighting,      // 11 力道 → 战斗（纯力量）
        SeerElementType.Bug,           // 12 毒道 → 虫（毒虫）
        SeerElementType.Shadow,        // 13 魂道 → 暗影（灵魂）
        SeerElementType.Psychic,       // 14 智道 → 超能（心智）
        SeerElementType.Psychic,       // 15 梦道 → 超能（梦境）
        SeerElementType.Mechanical,    // 16 阵道 → 机械（阵法器械）
        SeerElementType.Light,         // 17 星道 → 光（星辰之光）
        SeerElementType.Holy,          // 18 信道 → 神圣（信仰，即用户说的「圣灵」）
        SeerElementType.Mysterious,    // 19 运道 → 神秘（气运不可测）
        SeerElementType.King,          // 20 律道 → 王者（律法秩序）
        SeerElementType.Reincarnation, // 21 宙道 → 轮回（时间轮回）
        SeerElementType.Dimensional,   // 22 宇道 → 次元（空间）
        SeerElementType.Fire,          // 23 炼道 → 火（炼化）
        SeerElementType.Nature,        // 24 丹道 → 自然（丹药本草）
        SeerElementType.Evil,          // 25 奴道 → 邪恶（奴役）
        SeerElementType.Normal,        // 26 食道 → 普通（无属性倾向）
        SeerElementType.Psychic,       // 27 画道 → 超能（画中幻境）
        SeerElementType.Fighting,      // 28 剑道 → 战斗（剑术）
        SeerElementType.Mechanical,    // 29 兵道 → 机械（兵器器械）
        SeerElementType.Normal,        // 30 音道 → 普通（声波）
        SeerElementType.Normal,        // 31 人道 → 普通（人族）
        SeerElementType.Divine,        // 32 天道 → 神灵（天道至高）
        SeerElementType.Chaos,         // 33 阴阳道 → 混沌（阴阳二气）
        SeerElementType.Fighting,      // 34 杀道 → 战斗（杀戮）
        SeerElementType.Void,          // 35 禁道 → 虚空（禁忌）
    ];

    /// <summary>
    /// 赛尔号 26×26 克制表：键 = 攻击方属性，值 = {守方属性 → 倍率}。
    /// **逐字取自**其各自 SeerXxxPower.cs 的 MultiplierTable（1.5=克制，0.75=被克，未列=1.0）。
    /// 没有任何一格是自拟的。
    /// </summary>
    private static readonly Dictionary<SeerElementType, Dictionary<SeerElementType, decimal>> SeerTable = new()
    {
        // SeerAncientPower：Ancient 远古
        [SeerElementType.Ancient] = new()
        {
            [SeerElementType.Grass] = 1.5m, [SeerElementType.Flying] = 1.5m,
            [SeerElementType.Mysterious] = 1.5m, [SeerElementType.Dragon] = 1.5m,
            [SeerElementType.Void] = 1.5m,
            [SeerElementType.Mechanical] = 0.75m, [SeerElementType.Ice] = 0.75m,
            [SeerElementType.King] = 0.75m, [SeerElementType.Reincarnation] = 0.75m,
        },
        // SeerBugPower：Bug 虫
        [SeerElementType.Bug] = new()
        {
            [SeerElementType.Grass] = 1.5m, [SeerElementType.Ground] = 1.5m,
            [SeerElementType.Fighting] = 1.5m, [SeerElementType.Chaos] = 1.5m,
            [SeerElementType.Bug] = 1.5m,
            [SeerElementType.Water] = 0.75m, [SeerElementType.Fire] = 0.75m,
            [SeerElementType.Ice] = 0.75m, [SeerElementType.Light] = 0.75m,
        },
        // SeerChaosPower：Chaos 混沌
        [SeerElementType.Chaos] = new()
        {
            [SeerElementType.Flying] = 1.5m, [SeerElementType.Ice] = 1.5m,
            [SeerElementType.Mysterious] = 1.5m, [SeerElementType.Dimensional] = 1.5m,
            [SeerElementType.Evil] = 1.5m, [SeerElementType.Nature] = 1.5m,
            [SeerElementType.Divine] = 1.5m,
            [SeerElementType.Electric] = 0.75m, [SeerElementType.Mechanical] = 0.75m,
            [SeerElementType.Fighting] = 0.75m, [SeerElementType.Reincarnation] = 0.75m,
            [SeerElementType.Void] = 0.75m,
        },
        // SeerDimensionalPower：Dimensional 次元
        [SeerElementType.Dimensional] = new()
        {
            [SeerElementType.Flying] = 1.5m, [SeerElementType.Mechanical] = 1.5m,
            [SeerElementType.Psychic] = 1.5m, [SeerElementType.Evil] = 1.5m,
            [SeerElementType.Nature] = 1.5m, [SeerElementType.Bug] = 1.5m,
            [SeerElementType.Void] = 1.5m,
            [SeerElementType.Ice] = 0.75m, [SeerElementType.King] = 0.75m,
            [SeerElementType.Chaos] = 0.75m, [SeerElementType.Divine] = 0.75m,
            [SeerElementType.Reincarnation] = 0.75m, [SeerElementType.Shadow] = 0.75m,
        },
        // SeerDivinePower：Divine 圣灵（用户口中「圣灵属性」的正主）
        [SeerElementType.Divine] = new()
        {
            [SeerElementType.Grass] = 1.5m, [SeerElementType.Water] = 1.5m,
            [SeerElementType.Fire] = 1.5m, [SeerElementType.Electric] = 1.5m,
            [SeerElementType.Ice] = 1.5m, [SeerElementType.Ancient] = 1.5m,
            [SeerElementType.Evil] = 1.5m, [SeerElementType.Chaos] = 1.5m,
            [SeerElementType.Mechanical] = 0.75m, [SeerElementType.Fighting] = 0.75m,
            [SeerElementType.Dragon] = 0.75m,
        },
        // SeerDragonPower：Dragon 龙
        [SeerElementType.Dragon] = new()
        {
            [SeerElementType.Ice] = 1.5m, [SeerElementType.Dragon] = 1.5m,
            [SeerElementType.Holy] = 1.5m, [SeerElementType.Evil] = 1.5m,
            [SeerElementType.Grass] = 0.75m, [SeerElementType.Water] = 0.75m,
            [SeerElementType.Fire] = 0.75m, [SeerElementType.Electric] = 0.75m,
            [SeerElementType.Ancient] = 0.75m, [SeerElementType.Bug] = 0.75m,
        },
        // SeerElectricPower：Electric 电
        [SeerElementType.Electric] = new()
        {
            [SeerElementType.Water] = 1.5m, [SeerElementType.Flying] = 1.5m,
            [SeerElementType.Shadow] = 1.5m, [SeerElementType.Dimensional] = 1.5m,
            [SeerElementType.Chaos] = 1.5m, [SeerElementType.Void] = 1.5m,
            [SeerElementType.Grass] = 0.75m, [SeerElementType.Electric] = 0.75m,
            [SeerElementType.Mysterious] = 0.75m, [SeerElementType.Holy] = 0.75m,
            [SeerElementType.Nature] = 0.75m, [SeerElementType.Divine] = 0.75m,
            [SeerElementType.Ground] = 0.75m,
        },
        // SeerEvilPower：Evil 邪恶
        [SeerElementType.Evil] = new()
        {
            [SeerElementType.Light] = 1.5m, [SeerElementType.Shadow] = 1.5m,
            [SeerElementType.Mysterious] = 1.5m, [SeerElementType.Dimensional] = 1.5m,
            [SeerElementType.Nature] = 1.5m,
            [SeerElementType.Mechanical] = 0.75m, [SeerElementType.Ice] = 0.75m,
            [SeerElementType.Psychic] = 0.75m, [SeerElementType.Holy] = 0.75m,
            [SeerElementType.King] = 0.75m, [SeerElementType.Chaos] = 0.75m,
            [SeerElementType.Reincarnation] = 0.75m, [SeerElementType.Divine] = 0.75m,
        },
        // SeerFightingPower：Fighting 战斗
        [SeerElementType.Fighting] = new()
        {
            [SeerElementType.Mechanical] = 1.5m, [SeerElementType.Ice] = 1.5m,
            [SeerElementType.Dragon] = 1.5m, [SeerElementType.Holy] = 1.5m,
            [SeerElementType.Psychic] = 0.75m, [SeerElementType.Fighting] = 0.75m,
            [SeerElementType.Shadow] = 0.75m, [SeerElementType.Evil] = 0.75m,
            [SeerElementType.King] = 0.75m,
        },
        // SeerFirePower：Fire 火
        [SeerElementType.Fire] = new()
        {
            [SeerElementType.Grass] = 1.5m, [SeerElementType.Mechanical] = 1.5m,
            [SeerElementType.Ice] = 1.5m,
            [SeerElementType.Water] = 0.75m, [SeerElementType.Fire] = 0.75m,
            [SeerElementType.Holy] = 0.75m, [SeerElementType.Nature] = 0.75m,
            [SeerElementType.Chaos] = 0.75m, [SeerElementType.Divine] = 0.75m,
        },
        // SeerFlyingPower：Flying 飞行
        [SeerElementType.Flying] = new()
        {
            [SeerElementType.Grass] = 1.5m, [SeerElementType.Fighting] = 1.5m,
            [SeerElementType.Bug] = 1.5m,
            [SeerElementType.Electric] = 0.75m, [SeerElementType.Mechanical] = 0.75m,
            [SeerElementType.Dimensional] = 0.75m, [SeerElementType.Evil] = 0.75m,
            [SeerElementType.Nature] = 0.75m, [SeerElementType.Chaos] = 0.75m,
        },
        // SeerGrassPower：Grass 草
        [SeerElementType.Grass] = new()
        {
            [SeerElementType.Water] = 1.5m, [SeerElementType.Ground] = 1.5m,
            [SeerElementType.Light] = 1.5m,
            [SeerElementType.Grass] = 0.75m, [SeerElementType.Fire] = 0.75m,
            [SeerElementType.Flying] = 0.75m, [SeerElementType.Mechanical] = 0.75m,
            [SeerElementType.Holy] = 0.75m, [SeerElementType.Ancient] = 0.75m,
            [SeerElementType.Chaos] = 0.75m, [SeerElementType.Divine] = 0.75m,
        },
        // SeerGroundPower：Ground 地面
        [SeerElementType.Ground] = new()
        {
            [SeerElementType.Fire] = 1.5m, [SeerElementType.Electric] = 1.5m,
            [SeerElementType.Mechanical] = 1.5m, [SeerElementType.King] = 1.5m,
            [SeerElementType.Reincarnation] = 1.5m,
            [SeerElementType.Grass] = 0.75m, [SeerElementType.Psychic] = 0.75m,
            [SeerElementType.Shadow] = 0.75m, [SeerElementType.Dragon] = 0.75m,
            [SeerElementType.Holy] = 0.75m, [SeerElementType.Nature] = 0.75m,
            [SeerElementType.Divine] = 0.75m, [SeerElementType.Bug] = 0.75m,
            [SeerElementType.Flying] = 0.75m,
        },
        // SeerHolyPower：Holy 神圣
        [SeerElementType.Holy] = new()
        {
            [SeerElementType.Grass] = 1.5m, [SeerElementType.Water] = 1.5m,
            [SeerElementType.Fire] = 1.5m, [SeerElementType.Electric] = 1.5m,
            [SeerElementType.Ice] = 1.5m, [SeerElementType.Ancient] = 1.5m,
            [SeerElementType.Void] = 1.5m,
            [SeerElementType.Fighting] = 0.75m, [SeerElementType.Mysterious] = 0.75m,
            [SeerElementType.Dragon] = 0.75m, [SeerElementType.Reincarnation] = 0.75m,
        },
        // SeerIcePower：Ice 冰
        [SeerElementType.Ice] = new()
        {
            [SeerElementType.Grass] = 1.5m, [SeerElementType.Flying] = 1.5m,
            [SeerElementType.Ground] = 1.5m, [SeerElementType.Dimensional] = 1.5m,
            [SeerElementType.Ancient] = 1.5m, [SeerElementType.Reincarnation] = 1.5m,
            [SeerElementType.Bug] = 1.5m,
            [SeerElementType.Water] = 0.75m, [SeerElementType.Fire] = 0.75m,
            [SeerElementType.Mechanical] = 0.75m, [SeerElementType.Ice] = 0.75m,
            [SeerElementType.Holy] = 0.75m, [SeerElementType.Chaos] = 0.75m,
            [SeerElementType.Divine] = 0.75m,
        },
        // SeerKingPower：King 王者
        [SeerElementType.King] = new()
        {
            [SeerElementType.Fighting] = 1.5m, [SeerElementType.Shadow] = 1.5m,
            [SeerElementType.Dimensional] = 1.5m, [SeerElementType.Evil] = 1.5m,
            [SeerElementType.Psychic] = 0.75m, [SeerElementType.Nature] = 0.75m,
            [SeerElementType.Bug] = 0.75m,
        },
        // SeerLightPower：Light 光
        [SeerElementType.Light] = new()
        {
            [SeerElementType.Psychic] = 1.5m, [SeerElementType.Shadow] = 1.5m,
            [SeerElementType.Bug] = 1.5m,
            [SeerElementType.Mechanical] = 0.75m, [SeerElementType.Ice] = 0.75m,
            [SeerElementType.Light] = 0.75m, [SeerElementType.Holy] = 0.75m,
            [SeerElementType.Evil] = 0.75m, [SeerElementType.Nature] = 0.75m,
            [SeerElementType.Divine] = 0.75m, [SeerElementType.Reincarnation] = 0.75m,
            [SeerElementType.Void] = 0.75m, [SeerElementType.Grass] = 0.75m,
        },
        // SeerMechanicalPower：Mechanical 机械
        [SeerElementType.Mechanical] = new()
        {
            [SeerElementType.Ice] = 1.5m, [SeerElementType.Fighting] = 1.5m,
            [SeerElementType.Ancient] = 1.5m, [SeerElementType.Evil] = 1.5m,
            [SeerElementType.Divine] = 1.5m,
            [SeerElementType.Water] = 0.75m, [SeerElementType.Fire] = 0.75m,
            [SeerElementType.Electric] = 0.75m, [SeerElementType.Mechanical] = 0.75m,
            [SeerElementType.Dimensional] = 0.75m,
        },
        // SeerMysteriousPower：Mysterious 神秘
        [SeerElementType.Mysterious] = new()
        {
            [SeerElementType.Electric] = 1.5m, [SeerElementType.Mysterious] = 1.5m,
            [SeerElementType.Holy] = 1.5m, [SeerElementType.Nature] = 1.5m,
            [SeerElementType.King] = 1.5m, [SeerElementType.Divine] = 1.5m,
            [SeerElementType.Reincarnation] = 1.5m,
            [SeerElementType.Ground] = 0.75m, [SeerElementType.Fighting] = 0.75m,
            [SeerElementType.Evil] = 0.75m, [SeerElementType.Chaos] = 0.75m,
            [SeerElementType.Bug] = 0.75m,
        },
        // SeerNaturePower：Nature 自然
        [SeerElementType.Nature] = new()
        {
            [SeerElementType.Grass] = 1.5m, [SeerElementType.Water] = 1.5m,
            [SeerElementType.Fire] = 1.5m, [SeerElementType.Flying] = 1.5m,
            [SeerElementType.Electric] = 1.5m, [SeerElementType.Ground] = 1.5m,
            [SeerElementType.Light] = 1.5m, [SeerElementType.King] = 1.5m,
            [SeerElementType.Reincarnation] = 1.5m,
            [SeerElementType.Mechanical] = 0.75m, [SeerElementType.Psychic] = 0.75m,
            [SeerElementType.Fighting] = 0.75m, [SeerElementType.Shadow] = 0.75m,
            [SeerElementType.Mysterious] = 0.75m, [SeerElementType.Dimensional] = 0.75m,
            [SeerElementType.Evil] = 0.75m, [SeerElementType.Chaos] = 0.75m,
            [SeerElementType.Void] = 0.75m,
        },
        // SeerNormalPower：Normal 普通（空表，全 1.0）
        [SeerElementType.Normal] = new(),
        // SeerPsychicPower：Psychic 超能
        [SeerElementType.Psychic] = new()
        {
            [SeerElementType.Fighting] = 1.5m, [SeerElementType.Mysterious] = 1.5m,
            [SeerElementType.Nature] = 1.5m,
            [SeerElementType.Mechanical] = 0.75m, [SeerElementType.Psychic] = 0.75m,
            [SeerElementType.Bug] = 0.75m, [SeerElementType.Light] = 0.75m,
        },
        // SeerReincarnationPower：Reincarnation 轮回
        [SeerElementType.Reincarnation] = new()
        {
            [SeerElementType.Light] = 1.5m, [SeerElementType.Shadow] = 1.5m,
            [SeerElementType.Holy] = 1.5m, [SeerElementType.Dimensional] = 1.5m,
            [SeerElementType.Evil] = 1.5m, [SeerElementType.Chaos] = 1.5m,
            [SeerElementType.Ice] = 0.75m, [SeerElementType.Psychic] = 0.75m,
            [SeerElementType.Nature] = 0.75m, [SeerElementType.Void] = 0.75m,
        },
        // SeerShadowPower：Shadow 暗影
        [SeerElementType.Shadow] = new()
        {
            [SeerElementType.Psychic] = 1.5m, [SeerElementType.Shadow] = 1.5m,
            [SeerElementType.Dimensional] = 1.5m,
            [SeerElementType.Mechanical] = 0.75m, [SeerElementType.Ice] = 0.75m,
            [SeerElementType.Light] = 0.75m, [SeerElementType.Holy] = 0.75m,
            [SeerElementType.Evil] = 0.75m, [SeerElementType.Divine] = 0.75m,
        },
        // SeerVoidPower：Void 虚空
        [SeerElementType.Void] = new()
        {
            [SeerElementType.Psychic] = 1.5m, [SeerElementType.Fighting] = 1.5m,
            [SeerElementType.Light] = 1.5m, [SeerElementType.Mysterious] = 1.5m,
            [SeerElementType.Nature] = 1.5m, [SeerElementType.Reincarnation] = 1.5m,
            [SeerElementType.Flying] = 0.75m, [SeerElementType.Shadow] = 0.75m,
            [SeerElementType.Holy] = 0.75m, [SeerElementType.Dimensional] = 0.75m,
        },
        // SeerWaterPower：Water 水
        [SeerElementType.Water] = new()
        {
            [SeerElementType.Fire] = 1.5m, [SeerElementType.Ground] = 1.5m,
            [SeerElementType.Grass] = 0.75m, [SeerElementType.Water] = 0.75m,
            [SeerElementType.Holy] = 0.75m, [SeerElementType.Nature] = 0.75m,
            [SeerElementType.Chaos] = 0.75m, [SeerElementType.Divine] = 0.75m,
        },
    };

    /// <summary>流派属性 → 赛尔号属性。</summary>
    public static SeerElementType Map(GuElementType e) => MapTable[(int)e];

    /// <summary>单个属性对单个属性的倍率（赛尔号 CoefficientVs 同口径，查不到 = 1.0）。</summary>
    public static decimal CoefficientVs(GuElementType attacker, GuElementType defender)
    {
        var row = SeerTable[Map(attacker)];
        return row.TryGetValue(Map(defender), out decimal v) ? v : 1m;
    }

    /// <summary>单条加成：是否克制（用于遗物提示）。</summary>
    public static bool Counters(GuElementType attacker, GuElementType defender) =>
        CoefficientVs(attacker, defender) > 1m;

    /// <summary>
    /// 多属性合成（赛尔号 ComputeMatchup 逐行等价移植）。
    /// 攻/守各为「属性序号集合」，空集合返回 1.0。
    /// </summary>
    public static decimal Combine(IReadOnlyList<GuElementType> atk, IReadOnlyList<GuElementType> def)
    {
        if (atk.Count == 0 || def.Count == 0) return 1m;

        if (def.Count == 1)
        {
            var xs = new List<decimal>(atk.Count);
            foreach (var a in atk) xs.Add(CoefficientVs(a, def[0]));
            return Merge(xs);
        }
        if (atk.Count == 1)
        {
            var xs = new List<decimal>(def.Count);
            foreach (var d in def) xs.Add(CoefficientVs(atk[0], d));
            return Merge(xs);
        }
        // 双方都多个：对每个守方属性算一遍 Merge(攻方全部)，再取算术平均
        decimal sum = 0m;
        foreach (var d in def)
        {
            var xs = new List<decimal>(atk.Count);
            foreach (var a in atk) xs.Add(CoefficientVs(a, d));
            sum += Merge(xs);
        }
        return sum / def.Count;
    }

    /// <summary>
    /// 合并一组系数（赛尔号 MergeCoefficients 逐行等价移植）：
    /// avg * (1 + max(0, 克制数-1)) / (1 + 免疫数)。
    /// 语义：第一个 1.5 只算进平均，第 2 个起每个再 +1 倍权重；免疫（0）按除数惩罚。
    /// </summary>
    private static decimal Merge(List<decimal> xs)
    {
        if (xs.Count == 0) return 1m;
        decimal avg = xs.Sum() / xs.Count;
        int strongN = 0, immuneN = 0;
        foreach (var x in xs)
        {
            if (x == Counter) strongN++;
            else if (x == 0m) immuneN++;
        }
        int bonus = strongN >= 1 ? strongN - 1 : 0;
        return avg * (1m + bonus) / (1m + immuneN);
    }

    /// <summary>从生物身上读出全部元素属性（按序号升序，与赛尔号 OrderBy((int)ElementType) 同口径）。</summary>
    public static List<GuElementType> ElementsOf(Creature? c)
    {
        var list = new List<GuElementType>(2);
        if (c is null) return list;
        try
        {
            foreach (var p in c.Powers)
            {
                if (p is GuElementPowerBase ep) list.Add(ep.Element);
            }
        }
        catch { }
        list.Sort();
        return list;
    }

    /// <summary>清空生物身上的全部元素属性（赛尔号 ClearElements 等价）。药水换属性时用这个。</summary>
    public static void ClearElements(Creature? c)
    {
        RemoveElementsWhere(c, _ => true);
    }

    /// <summary>
    /// 只清「本命属性」（封印遗物开战时用）。
    /// ★2026-12-13 第64轮修：原封印遗物开战先 ClearElements 全清，
    ///   若「属性加成」遗物先触发，它随机发的属性会被一并抹掉 ⇒ 结果取决于遗物枚举顺序。
    ///   拆成按标记清理后，两件遗物的 BeforeCombatStart 顺序不再影响结果。
    /// </summary>
    public static void ClearPrimaryElements(Creature? c)
    {
        RemoveElementsWhere(c, p => !p.IsBonusElement);
    }

    /// <summary>只清「属性加成遗物发放的随机属性」（该遗物每场开战先清旧再发新，防跨场累积）。</summary>
    public static void ClearBonusElements(Creature? c)
    {
        RemoveElementsWhere(c, p => p.IsBonusElement);
    }

    private static void RemoveElementsWhere(Creature? c, Func<GuElementPowerBase, bool> match)
    {
        if (c is null) return;
        try
        {
            // ⚠ 本体没有 Creature.RemovePower；唯一公开移除口是 PowerCmd.Remove（async）。
            //   这里必须 ToList() 快照，边遍历边删会改动 Powers 集合。
            foreach (var p in c.Powers.ToList())
            {
                if (p is GuElementPowerBase ep && match(ep)) _ = PowerCmd.Remove(p);
            }
        }
        catch { }
    }

    /// <summary>
    /// 按「道痕 + 转数」确定性派生怪物本命属性（第 62 轮）。
    ///
    /// 为什么不新建随机源：<c>GuMonsterDaoHen</c> 里已经 roll 好了 daoHen/turn，同一只怪的
    /// 道痕在一整场战斗里固定。用它做哈希，天然满足「同一只怪每次看到都是同一个属性」，
    /// 而且**不消耗任何 RNG**，不会打乱既有道痕/转数的随机序列（那套序列是有平衡口径的）。
    ///
    /// 分布式用标准 64 位混合（murmur3 的 finalizer 变体），比直接 daoHen % 36 均匀得多：
    /// 后者在 100/200/300… 这种 100 的倍数下会呈 9 为周期的规律落点。
    /// </summary>
    public static GuElementType DeriveFromDaoHen(int daoHen, int turn)
    {
        unchecked
        {
            uint h = (uint)(daoHen < 0 ? 0 : daoHen);
            h ^= (uint)((turn < 1 ? 1 : turn) * 0x9E3779B1u);
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return (GuElementType)(int)(h % (uint)Count);
        }
    }

    /// <summary>属性中文名（越界回落「无」）。</summary>
    public static string NameOf(GuElementType e)
    {
        int i = (int)e;
        return i >= 0 && i < Names.Length ? Names[i] : "无";
    }

    /// <summary>属性本地化键，如 GU_ELEMENT_JIN。</summary>
    public static string KeyOf(GuElementType e)
    {
        int i = (int)e;
        return "GU_ELEMENT_" + (i >= 0 && i < Keys.Length ? Keys[i] : "NONE");
    }
}
