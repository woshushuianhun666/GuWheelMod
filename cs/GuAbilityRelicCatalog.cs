// R626 阶段B · 能力牌遗物（PowerRelics 复刻）目录表。路线：目录表先行。
//
// 【口径】本表是 122 件能力遗物的静态清单（entry / 归属 / 源卡类 / 反编译行号 / 中文标题描述）。
//   阶段B 不逐件建 RelicModel 子类；阶段C 首批挑简单件落地我方子类后，在本表对应条目回填 RelicType。
// 【开关】整批受 GuModSettings.PowerRelicsEnabled 总开关控制（默认关）；关闭时不进池、不发放、Hook 不分派。
// 【溯源】RelicClass / SourceClass 仅作追溯与阶段C 取回反编译用，玩家可见文案不出现外部模组名。
#nullable enable
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>能力遗物归属（与参考模组角色口径对齐）。</summary>
public enum AbilityChar
{
    All, Ironclad, Silent, Defect, Necrobinder, Regent, Fool
}

/// <summary>单条能力遗物目录项。</summary>
internal sealed class AbilityRelicEntry
{
    /// <summary>参考模组遗物类名（追溯用，不进玩家文案）。</summary>
    public string RelicClass = "";
    /// <summary>参考模组源卡牌类名（追溯用）。</summary>
    public string SourceClass = "";
    /// <summary>本体卡牌 entry（大写，loc 键前缀）。</summary>
    public string Entry = "";
    public AbilityChar Character;
    public string CharacterZh = "";
    /// <summary>反编译 decompiled.cs 行号（阶段C 取回 ApplyEffect 用）。</summary>
    public int DecompLine;
    public string Title = "";
    public string Desc = "";
    /// <summary>阶段C 绑定的我方遗物子类类型；阶段B 未落地为 null。</summary>
    public System.Type? RelicType;
}

internal static class GuAbilityRelicCatalog
{
    /// <summary>总开关：读 GuModSettings.power_relics_enabled（默认关）。</summary>
    internal static bool Enabled => GuModSettings.PowerRelicsEnabled;

    /// <summary>122 件能力遗物静态目录。</summary>
    internal static readonly IReadOnlyList<AbilityRelicEntry> All = new List<AbilityRelicEntry>
    {
        new AbilityRelicEntry {
            RelicClass = "RelicCalcify", SourceClass = "Calcify",
            Entry = "CALCIFY", Character = AbilityChar.Necrobinder, CharacterZh = "亡灵",
            DecompLine = 5886, Title = "钙化", Desc = "[gold]奥斯提[/gold]的攻击额外造成{CalcifyPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCountdown", SourceClass = "Countdown",
            Entry = "COUNTDOWN", Character = AbilityChar.Necrobinder, CharacterZh = "亡灵",
            DecompLine = 6574, Title = "倒数计时", Desc = "在你的回合开始时，给予随机敌人{CountdownPower:diff()}层[gold]灾厄[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicDevourLife", SourceClass = "DevourLife",
            Entry = "DEVOUR_LIFE", Character = AbilityChar.Necrobinder, CharacterZh = "亡灵",
            DecompLine = 7396, Title = "吞噬生命", Desc = "每当你打出一张[gold]灵魂[/gold]时，[gold]召唤[/gold]{DevourLifePower:diff()}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicHaunt", SourceClass = "Haunt",
            Entry = "HAUNT", Character = AbilityChar.Necrobinder, CharacterZh = "亡灵",
            DecompLine = 8960, Title = "纠缠", Desc = "每当你打出一张[gold]灵魂[/gold]时，随机一名敌人失去{HpLoss:diff()}点生命。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicNecroMastery", SourceClass = "NecroMastery",
            Entry = "NECRO_MASTERY", Character = AbilityChar.Necrobinder, CharacterZh = "亡灵",
            DecompLine = 10851, Title = "亡灵精通", Desc = "[gold]召唤[/gold]{Summon:diff()}。\n每当[gold]奥斯提[/gold]失去生命值时，\n所有敌人失去等量生命值。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicPagestorm", SourceClass = "Pagestorm",
            Entry = "PAGESTORM", Character = AbilityChar.Necrobinder, CharacterZh = "亡灵",
            DecompLine = 11434, Title = "书页风暴", Desc = "每当你抽到一张[gold]虚无[/gold]牌时, 抽{Cards:diff()}张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSentryMode", SourceClass = "SentryMode",
            Entry = "SENTRY_MODE", Character = AbilityChar.Necrobinder, CharacterZh = "亡灵",
            DecompLine = 12772, Title = "哨卫模式", Desc = "在你的回合开始时，将{SentryModePower:diff()}张[gold]扫荡凝视[/gold]加入你的[gold]手牌[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicShroud", SourceClass = "Shroud",
            Entry = "SHROUD", Character = AbilityChar.Necrobinder, CharacterZh = "亡灵",
            DecompLine = 13043, Title = "厄运之衣", Desc = "每当你给予[gold]灾厄[/gold]时，获得{Block:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSpiritOfAsh", SourceClass = "SpiritOfAsh",
            Entry = "SPIRIT_OF_ASH", Character = AbilityChar.Necrobinder, CharacterZh = "亡灵",
            DecompLine = 13794, Title = "灰烬之灵", Desc = "每当你打出一张[gold]虚无[/gold]牌时，获得{BlockOnExhaust:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicAllIsWell", SourceClass = "AllIsWell",
            Entry = "ALL_IS_WELL", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 4925, Title = "万事无忧", Desc = "每当你生成一张[gold]悲伤[/gold]时，获得{AllIsWellPower:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicArchery", SourceClass = "Archery",
            Entry = "ARCHERY", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 5016, Title = "箭术", Desc = "在你的回合开始时，获得{AimPower:diff()}点[gold]瞄准[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCoveringFire", SourceClass = "CoveringFire",
            Entry = "COVERING_FIRE", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 6665, Title = "火力掩护", Desc = "每当你[gold]发射[/gold]时，盟友获得{CoveringFirePower:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicEcstasy", SourceClass = "Ecstasy",
            Entry = "ECSTASY", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 7576, Title = "狂喜", Desc = "在你的回合开始时，将你[gold]手牌[/gold]中的随机{Cards:diff()}张[gold]悲伤[/gold][gold]变化[/gold]为[gold]喜悦[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicEnnui", SourceClass = "Ennui",
            Entry = "ENNUI", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 7667, Title = "倦怠", Desc = "在你的回合开始时，在你的[gold]手牌[/gold]中加入1张[gold]悲伤[/gold]并额外抽{EnnuiPower:diff()}张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicExplosiveArrows", SourceClass = "ExplosiveArrows",
            Entry = "EXPLOSIVE_ARROWS", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 8029, Title = "爆炸箭矢", Desc = "当你[gold]扎穿[/gold]一名敌人时，对所有敌人造成{ExplosiveArrowsPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicHoning", SourceClass = "Honing",
            Entry = "HONING", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 9318, Title = "磨砺", Desc = "[gold]箭矢[/gold]造成双倍伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicLostLute", SourceClass = "LostLute",
            Entry = "LOST_LUTE", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 10131, Title = "失落鲁特琴", Desc = "每当你获得[gold]旋律[/gold]时，打出你[gold]抽牌堆[/gold]顶的牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicLullaby", SourceClass = "Lullaby",
            Entry = "LULLABY", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 10222, Title = "摇篮曲", Desc = "当你获得所有[gold]旋律[/gold]时，获得{LullabyPower:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicMotif", SourceClass = "Motif",
            Entry = "MOTIF", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 10671, Title = "曲中意", Desc = "每当你获得[gold]旋律[/gold]时，抽{MotifPower:diff()}张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicQuiver", SourceClass = "Quiver",
            Entry = "QUIVER", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 12272, Title = "箭袋", Desc = "额外获得{Repeat:diff()}支[gold]箭矢[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSerratedArrows", SourceClass = "SerratedArrows",
            Entry = "SERRATED_ARROWS", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 12952, Title = "锯齿箭矢", Desc = "[gold]扎穿[/gold]的敌人从你的攻击中受到的伤害增加{SerratedArrowsPower:diff()}%。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSongPath", SourceClass = "SongPath",
            Entry = "SONG_PATH", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 13403, Title = "歌之道", Desc = "每当你获得“啾”[gold]旋律[/gold]时，获得{SongPathPower:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicTune", SourceClass = "Tune",
            Entry = "TUNE", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 14694, Title = "调音", Desc = "每当你获得“叽”[gold]旋律[/gold]时，获得{TunePower:diff()}点[gold]瞄准[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicViolentChord", SourceClass = "ViolentChord",
            Entry = "VIOLENT_CHORD", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 15054, Title = "暴力和弦", Desc = "每当你获得“哇”[gold]旋律[/gold]时，对一名随机敌人造成{ViolentChordPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicYah", SourceClass = "Yah",
            Entry = "YAH", Character = AbilityChar.Fool, CharacterZh = "愚者",
            DecompLine = 15441, Title = "呀！", Desc = "每次你让[gold]箭矢[/gold][gold]松脱[/gold]时，获得{Energy:energyIcons()}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicArsenal", SourceClass = "Arsenal",
            Entry = "ARSENAL", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 5107, Title = "武器库", Desc = "每当你生成一张牌，就获得{ArsenalPower:diff()}点[gold]力量[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicBlackHole", SourceClass = "BlackHole",
            Entry = "BLACK_HOLE", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 5496, Title = "黑洞", Desc = "每当你花费或获得{singleStarIcon}时，对所有敌人造成{BlackHolePower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicChildOfTheStars", SourceClass = "ChildOfTheStars",
            Entry = "CHILD_OF_THE_STARS", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 6171, Title = "群星之子", Desc = "每当你花费{singleStarIcon}时，每花费一点{singleStarIcon}，获得{BlockForStars:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicFurnace", SourceClass = "Furnace",
            Entry = "FURNACE", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 8687, Title = "熔炉", Desc = "在你的回合开始时，[gold]铸造[/gold]{Forge:diff()}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicGenesis", SourceClass = "Genesis",
            Entry = "GENESIS", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 8778, Title = "创世纪", Desc = "在你的回合开始时，获得{StarsPerTurn:starIcons()}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicOrbit", SourceClass = "Orbit",
            Entry = "ORBIT", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 11343, Title = "环绕轨道", Desc = "你每花费{energyPrefix:energyIcons(4)}，\n就获得{Energy:energyIcons()}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicParry", SourceClass = "Parry",
            Entry = "PARRY", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 11703, Title = "招架", Desc = "[gold]君王之剑[/gold]现在能让你获得{ParryPower:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicPillarOfCreation", SourceClass = "PillarOfCreation",
            Entry = "PILLAR_OF_CREATION", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 11885, Title = "创世之柱", Desc = "你每次生成卡牌时，获得{Block:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSeekingEdge", SourceClass = "SeekingEdge",
            Entry = "SEEKING_EDGE", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 12649, Title = "追踪之刃", Desc = "[gold]铸造[/gold]{Forge:diff()}。\n[gold]君王之剑[/gold]现在会对所有敌人造成伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSwordSage", SourceClass = "SwordSage",
            Entry = "SWORD_SAGE", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 14152, Title = "剑圣", Desc = "[gold]君王之剑[/gold]获得[gold]重放[/gold]{SwordSagePower:diff()}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicTheSealedThrone", SourceClass = "TheSealedThrone",
            Entry = "THE_SEALED_THRONE", Character = AbilityChar.Regent, CharacterZh = "摄政王",
            DecompLine = 14243, Title = "封印王座", Desc = "你每打出一张牌，获得{singleStarIcon}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicBiasedCognition", SourceClass = "BiasedCognition",
            Entry = "BIASED_COGNITION", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 5376, Title = "偏差认知", Desc = "获得{FocusPower:diff()}点[gold]集中[/gold]。\n在你的回合开始时，失去{BiasedCognitionPower:diff()}点[gold]集中[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicBulkUp", SourceClass = "BulkUp",
            Entry = "BULK_UP", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 5676, Title = "暴涨", Desc = "失去{OrbSlots:diff()}个充能球栏位。\n获得{StrengthPower:diff()}点[gold]力量[/gold]。\n获得{DexterityPower:diff()}点[gold]敏捷[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCapacitor", SourceClass = "Capacitor",
            Entry = "CAPACITOR", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 6155, Title = "扩容", Desc = "获得{Repeat:diff()}个充能球栏位。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicConsumingShadow", SourceClass = "ConsumingShadow",
            Entry = "CONSUMING_SHADOW", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 6262, Title = "吞噬暗影", Desc = "[gold]生成[/gold]{Repeat:diff()}个[gold]黑暗[/gold]充能球。\n在你的回合结束时，[gold]激发[/gold]你最左侧的充能球。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCoolant", SourceClass = "Coolant",
            Entry = "COOLANT", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 6394, Title = "冷却剂", Desc = "在你的回合开始时，你每有一种不同的充能球，就获得{CoolantPower:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicDefragment", SourceClass = "Defragment",
            Entry = "DEFRAGMENT", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 7127, Title = "碎片整理", Desc = "获得{FocusPower:diff()}点[gold]集中[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicHailstorm", SourceClass = "Hailstorm",
            Entry = "HAILSTORM", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 8869, Title = "冰雹风暴", Desc = "在你的回合结束时，如果你有[gold]冰霜[/gold]充能球，则对所有敌人造成{HailstormPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicLoop", SourceClass = "Loop",
            Entry = "LOOP", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 10040, Title = "循环", Desc = "在你的回合开始时，触发你最右侧的一个充能球的被动能力{IfUpgraded:show:2次}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSmokestack", SourceClass = "Smokestack",
            Entry = "SMOKESTACK", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 13312, Title = "烟囱", Desc = "每当你生成一张状态牌时，对所有敌人造成{SmokestackPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSpinner", SourceClass = "Spinner",
            Entry = "SPINNER", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 13672, Title = "旋转工艺", Desc = "{IfUpgraded:show:[gold]生成[/gold]1个[gold]玻璃[/gold]充能球。\n|}在你的回合开始时，[gold]生成[/gold]1个[gold]玻璃[/gold]充能球。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicThunder", SourceClass = "Thunder",
            Entry = "THUNDER", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 14334, Title = "雷霆", Desc = "每当你[gold]激发闪电[/gold]充能球时，对被命中的敌人造成{ThunderPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicTrashToTreasure", SourceClass = "TrashToTreasure",
            Entry = "TRASH_TO_TREASURE", Character = AbilityChar.Defect, CharacterZh = "机器人",
            DecompLine = 14603, Title = "化废为宝", Desc = "每当你生成状态牌的时候，随机[gold]生成[/gold]一个充能球。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicAccelerant", SourceClass = "Accelerant",
            Entry = "ACCELERANT", Character = AbilityChar.Silent, CharacterZh = "猎人",
            DecompLine = 4565, Title = "触媒", Desc = "[gold]中毒[/gold]会额外触发{Accelerant:diff()}次。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicAccuracy", SourceClass = "Accuracy",
            Entry = "ACCURACY", Character = AbilityChar.Silent, CharacterZh = "猎人",
            DecompLine = 4656, Title = "精准", Desc = "[gold]小刀[/gold]额外造成{AccuracyPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicFanOfKnives", SourceClass = "FanOfKnives",
            Entry = "FAN_OF_KNIVES", Character = AbilityChar.Silent, CharacterZh = "猎人",
            DecompLine = 8120, Title = "刀扇", Desc = "[gold]小刀[/gold]现在会攻击所有敌人。\n将{Shivs:diff()}张[gold]小刀[/gold]添加到你的[gold]手牌[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicInfiniteBlades", SourceClass = "InfiniteBlades",
            Entry = "INFINITE_BLADES", Character = AbilityChar.Silent, CharacterZh = "猎人",
            DecompLine = 9504, Title = "无尽刀刃", Desc = "在你的回合开始时，在你的[gold]手牌[/gold]中加入1张[gold]小刀[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicMasterPlanner", SourceClass = "MasterPlanner",
            Entry = "MASTER_PLANNER", Character = AbilityChar.Silent, CharacterZh = "猎人",
            DecompLine = 10402, Title = "谋划专家", Desc = "当你打出技能牌时，该牌获得[gold]奇巧[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicPhantomBlades", SourceClass = "PhantomBlades",
            Entry = "PHANTOM_BLADES", Character = AbilityChar.Silent, CharacterZh = "猎人",
            DecompLine = 11794, Title = "幻影之刃", Desc = "[gold]小刀[/gold]获得[gold]保留[/gold]。\n你在每回合打出的第一张[gold]小刀[/gold]额外造成{PhantomBladesPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicAbrasive", SourceClass = "Abrasive",
            Entry = "ABRASIVE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 4447, Title = "磨蚀", Desc = "获得{DexterityPower:diff()}点[gold]敏捷[/gold]。\n获得{ThornsPower:diff()}点[gold]荆棘[/gold]。",
            RelicType = typeof(GuAbilityRelicAbrasive),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicAfterimage", SourceClass = "Afterimage",
            Entry = "AFTERIMAGE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 4747, Title = "余像", Desc = "你每打出一张牌，就获得{AfterimagePower:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicAggression", SourceClass = "Aggression",
            Entry = "AGGRESSION", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 4836, Title = "好勇斗狠", Desc = "在你的回合开始时，将你[gold]弃牌堆[/gold]的一张随机攻击牌放入你的[gold]手牌[/gold]并将其[gold]升级[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicAutomation", SourceClass = "Automation",
            Entry = "AUTOMATION", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 5198, Title = "自动化", Desc = "你每抽10张牌，获得{Energy:energyIcons()}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicBarricade", SourceClass = "Barricade",
            Entry = "BARRICADE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 5287, Title = "壁垒", Desc = "[gold]格挡[/gold]不再在你的回合开始时消失。",
            RelicType = typeof(GuAbilityRelicBarricade),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicBuffer", SourceClass = "Buffer",
            Entry = "BUFFER", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 5587, Title = "缓冲", Desc = "阻止下{BufferPower:diff()}次你受到的生命值损伤。",
            RelicType = typeof(GuAbilityRelicBuffer),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCalamity", SourceClass = "Calamity",
            Entry = "CALAMITY", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 5797, Title = "劫难", Desc = "每当你打出一张攻击牌时，将一张随机攻击牌添加到你的[gold]手牌[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCallOfTheVoid", SourceClass = "CallOfTheVoid",
            Entry = "CALL_OF_THE_VOID", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 5977, Title = "虚空之唤", Desc = "在你的回合开始时，将{Cards:diff()}张随机牌添加到你的[gold]手牌[/gold]中。添加的牌会获得[gold]虚无[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCaltrops", SourceClass = "Caltrops",
            Entry = "CALTROPS", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 6066, Title = "铁蒺藜", Desc = "每当你被攻击时，对攻击者造成{ThornsPower:diff()}点伤害。",
            RelicType = typeof(GuAbilityRelicCaltrops),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCorruption", SourceClass = "Corruption",
            Entry = "CORRUPTION", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 6485, Title = "腐化", Desc = "技能牌消耗变为0{energyPrefix:energyIcons(1)}。\n每当你打出一张技能牌时，将其[gold]消耗[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCrimsonMantle", SourceClass = "CrimsonMantle",
            Entry = "CRIMSON_MANTLE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 6767, Title = "绯红披风", Desc = "在你的回合开始时，失去1点生命并获得{CrimsonMantlePower:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicCruelty", SourceClass = "Cruelty",
            Entry = "CRUELTY", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 6860, Title = "残酷", Desc = "有[gold]易伤[/gold]状态的敌人额外受到{CrueltyPower:diff()}%的伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicDanseMacabre", SourceClass = "DanseMacabre",
            Entry = "DANSE_MACABRE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 6949, Title = "死亡之舞", Desc = "每当你打出一张耗能大于等于{Energy:energyIcons()}的牌时，获得{DanseMacabrePower:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicDarkEmbrace", SourceClass = "DarkEmbrace",
            Entry = "DARK_EMBRACE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 7038, Title = "黑暗之拥", Desc = "每当有一张牌被[gold]消耗[/gold]时，\n抽1张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicDemesne", SourceClass = "Demesne",
            Entry = "DEMESNE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 7218, Title = "领域", Desc = "在你的回合开始时，获得{Energy:energyIcons()}并额外多抽{Cards:diff()}张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicDemonForm", SourceClass = "DemonForm",
            Entry = "DEMON_FORM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 7307, Title = "恶魔形态", Desc = "在你的回合开始时，获得{StrengthPower:diff()}点[gold]力量[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicEchoForm", SourceClass = "EchoForm",
            Entry = "ECHO_FORM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 7487, Title = "回响形态", Desc = "你每回合打出的第一张牌会被打出两次。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicEntropy", SourceClass = "Entropy",
            Entry = "ENTROPY", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 7762, Title = "熵", Desc = "在你的回合开始时，[gold]变化[/gold]你[gold]手牌[/gold]中的{Cards:diff()}张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicEnvenom", SourceClass = "Envenom",
            Entry = "ENVENOM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 7851, Title = "涂毒", Desc = "每有一次攻击造成未被格挡的伤害，就给予{EnvenomPower:diff()}层[gold]中毒[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicEternalArmor", SourceClass = "EternalArmor",
            Entry = "ETERNAL_ARMOR", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 7940, Title = "永恒铠甲", Desc = "获得{PlatingPower:diff()}层[gold]覆甲[/gold]。",
            RelicType = typeof(GuAbilityRelicEternalArmor),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicFasten", SourceClass = "Fasten",
            Entry = "FASTEN", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 8211, Title = "勒紧", Desc = "从“防御”牌中额外获得{ExtraBlock:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicFeral", SourceClass = "Feral",
            Entry = "FERAL", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 8391, Title = "野性", Desc = "你每回合打出的{FeralPower:choose(1):第一张|前{FeralPower:diff()}张}\n耗能为0{energyPrefix:energyIcons(1)}的攻击牌，\n会放回你的[gold]手牌[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicFootwork", SourceClass = "Footwork",
            Entry = "FOOTWORK", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 8480, Title = "灵动步法", Desc = "获得{DexterityPower:diff()}点[gold]敏捷[/gold]。",
            RelicType = typeof(GuAbilityRelicFootwork),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicFriendship", SourceClass = "Friendship",
            Entry = "FRIENDSHIP", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 8569, Title = "友谊", Desc = "失去{StrengthPower:inverseDiff()}点[gold]力量[/gold]。\n在每个回合开始时获得{Energy:energyIcons()}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicHelloWorld", SourceClass = "HelloWorld",
            Entry = "HELLO_WORLD", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 9051, Title = "你好世界", Desc = "在你的回合开始时，将一张随机普通牌加入你的[gold]手牌[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicHellraiser", SourceClass = "Hellraiser",
            Entry = "HELLRAISER", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 9140, Title = "地狱狂徒", Desc = "每当你抽到名字中有“打击”的牌时，对一名随机敌人打出这张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicHiddenRoots", SourceClass = "HiddenRoots",
            Entry = "HIDDEN_ROOTS", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 9229, Title = "潜伏根系", Desc = "在你的回合开始时，获得{HiddenRootsPower:diff()}点[gold]拉伸[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicInflame", SourceClass = "Inflame",
            Entry = "INFLAME", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 9595, Title = "燃烧", Desc = "获得{StrengthPower:diff()}点[gold]力量[/gold]。",
            RelicType = typeof(GuAbilityRelicInflame),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicIteration", SourceClass = "Iteration",
            Entry = "ITERATION", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 9684, Title = "迭代", Desc = "每回合你第一次抽到状态牌时，抽{IterationPower:diff()}张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicJuggernaut", SourceClass = "Juggernaut",
            Entry = "JUGGERNAUT", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 9773, Title = "势不可当", Desc = "每当你获得[gold]格挡[/gold]时，对随机敌人造成{JuggernautPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicJuggling", SourceClass = "Juggling",
            Entry = "JUGGLING", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 9862, Title = "杂耍", Desc = "将你在每回合打出的第三张[gold]攻击牌[/gold]的复制品加入你的[gold]手牌[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicLethality", SourceClass = "Lethality",
            Entry = "LETHALITY", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 9951, Title = "致死性", Desc = "每回合的第一张攻击牌会造成{LethalityPower:diff()}%额外伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicMachineLearning", SourceClass = "MachineLearning",
            Entry = "MACHINE_LEARNING", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 10313, Title = "机器学习", Desc = "在你的回合开始时，额外抽{Cards:diff()}张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicMayhem", SourceClass = "Mayhem",
            Entry = "MAYHEM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 10493, Title = "乱战", Desc = "在你的回合开始时，打出你[gold]抽牌堆[/gold]顶部的牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicMonarchsGaze", SourceClass = "MonarchsGaze",
            Entry = "MONARCHS_GAZE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 10582, Title = "王之凝视", Desc = "每当你攻击敌人的时候，这名敌人在本回合失去{StrengthLoss:diff()}点[gold]力量[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicMythicForm", SourceClass = "MythicForm",
            Entry = "MYTHIC_FORM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 10762, Title = "神话形态", Desc = "在你的回合开始时，将一张随机[gold]塔罗牌[/gold]加入你的[gold]手牌[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicNeurosurge", SourceClass = "Neurosurge",
            Entry = "NEUROSURGE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 10970, Title = "精神过载", Desc = "获得{Energy:energyIcons()}。\n抽{Cards:diff()}张牌。\n在你的回合开始时，给予自身{NeurosurgePower:diff()}层[gold]灾厄[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicNeutronAegis", SourceClass = "NeutronAegis",
            Entry = "NEUTRON_AEGIS", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 10987, Title = "中子护盾", Desc = "获得{PlatingPower:diff()}层[gold]覆甲[/gold]。",
            RelicType = typeof(GuAbilityRelicNeutronAegis),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicNostalgia", SourceClass = "Nostalgia",
            Entry = "NOSTALGIA", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 11076, Title = "怀旧", Desc = "每回合首次打出攻击或技能牌时，将其置于你的[gold]抽牌堆[/gold]顶端。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicNoxiousFumes", SourceClass = "NoxiousFumes",
            Entry = "NOXIOUS_FUMES", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 11165, Title = "毒雾", Desc = "在你的回合开始时，给予所有敌人{PoisonPerTurn:diff()}层[gold]中毒[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicOneForAll", SourceClass = "OneForAll",
            Entry = "ONE_FOR_ALL", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 11254, Title = "一心化万", Desc = "所有人的0{energyPrefix:energyIcons(1)}费攻击牌额外造成{OneForAllPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicPaleBlueDot", SourceClass = "PaleBlueDot",
            Entry = "PALE_BLUE_DOT", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 11525, Title = "暗淡蓝点", Desc = "如果你在一回合内打出了大于等于{CardPlay}张牌，在下个回合开始时抽{Cards:diff()}张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicPanache", SourceClass = "Panache",
            Entry = "PANACHE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 11614, Title = "神气制胜", Desc = "每当你在一回合内打出五张牌时，对所有敌人造成{PanacheDamage:diff()}点伤害。",
            RelicType = typeof(GuAbilityRelicPanache),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicPrepTime", SourceClass = "PrepTime",
            Entry = "PREP_TIME", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 11976, Title = "准备时间", Desc = "在你的回合开始时，获得{PrepTimePower:diff()}点[gold]活力[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicProwess", SourceClass = "Prowess",
            Entry = "PROWESS", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 12065, Title = "非凡技艺", Desc = "获得{StrengthPower:diff()}点[gold]力量[/gold]。\n获得{DexterityPower:diff()}点[gold]敏捷[/gold]。",
            RelicType = typeof(GuAbilityRelicProwess),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicPyre", SourceClass = "Pyre",
            Entry = "PYRE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 12183, Title = "薪火之源", Desc = "在回合开始时，获得{Energy:energyIcons()}。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicReaperForm", SourceClass = "ReaperForm",
            Entry = "REAPER_FORM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 12291, Title = "死神形态", Desc = "每当你的攻击造成伤害时，同时给予等量的[gold]灾厄[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicRollingBoulder", SourceClass = "RollingBoulder",
            Entry = "ROLLING_BOULDER", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 12380, Title = "滚石", Desc = "在你的回合开始时，对所有敌人造成{RollingBoulderPower:diff()}点伤害，然后将该伤害增加{IncrementAmount:diff()}点。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicRoyalties", SourceClass = "Royalties",
            Entry = "ROYALTIES", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 12469, Title = "王国资产", Desc = "在战斗结束时，获得{Gold:diff()}[gold]金币[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSerpentForm", SourceClass = "SerpentForm",
            Entry = "SERPENT_FORM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 12863, Title = "群蛇形态", Desc = "你每打出一张牌，就对随机一名敌人造成{SerpentFormPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSimpleton", SourceClass = "Simpleton",
            Entry = "SIMPLETON", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 13134, Title = "傻瓜", Desc = "在你的回合结束时，打出你[gold]手牌[/gold]中耗能最低的{SimpletonPower:choose(1):|{:diff()}张}牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSleightOfFlesh", SourceClass = "SleightOfFlesh",
            Entry = "SLEIGHT_OF_FLESH", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 13223, Title = "血肉戏法", Desc = "每当你给予一个敌人负面状态时，使其受到{SleightOfFleshPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSpectrumShift", SourceClass = "SpectrumShift",
            Entry = "SPECTRUM_SHIFT", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 13494, Title = "光谱偏移", Desc = "在你的回合开始时，将{Cards:diff()}张随机无色牌添加到你的[gold]手牌[/gold]中。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicSpeedster", SourceClass = "Speedster",
            Entry = "SPEEDSTER", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 13583, Title = "速行者", Desc = "每当你在回合进行中抽到一张牌时，对所有敌人造成{SpeedsterPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicStampede", SourceClass = "Stampede",
            Entry = "STAMPEDE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 13885, Title = "惊逃", Desc = "在你的回合结束时，随机打出你[gold]手牌[/gold]中的{Power:diff()}张攻击牌攻击随机敌人。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicStoneArmor", SourceClass = "StoneArmor",
            Entry = "STONE_ARMOR", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 13974, Title = "岩石铠甲", Desc = "获得{PlatingPower:diff()}层[gold]覆甲[/gold]。",
            RelicType = typeof(GuAbilityRelicStoneArmor),
        },
        new AbilityRelicEntry {
            RelicClass = "RelicStratagem", SourceClass = "Stratagem",
            Entry = "STRATAGEM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 14063, Title = "计策", Desc = "每当你的[gold]抽牌堆[/gold]打乱洗牌时，选择一张牌放入你的[gold]手牌[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicToolsOfTheTrade", SourceClass = "ToolsOfTheTrade",
            Entry = "TOOLS_OF_THE_TRADE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 14425, Title = "必备工具", Desc = "在你的回合开始时，抽1张牌，丢弃1张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicTracking", SourceClass = "Tracking",
            Entry = "TRACKING", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 14514, Title = "跟踪", Desc = "处于[gold]虚弱[/gold]状态的敌人从你的攻击中受到的伤害增加50%。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicTyranny", SourceClass = "Tyranny",
            Entry = "TYRANNY", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 14785, Title = "暴政", Desc = "在你的回合开始时，抽一张牌，并从你的[gold]手牌[/gold]中[gold]消耗[/gold]1张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicUnmovable", SourceClass = "Unmovable",
            Entry = "UNMOVABLE", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 14874, Title = "坚定不移", Desc = "翻倍你每回合第一次从卡牌中获得的[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicVoidForm", SourceClass = "VoidForm",
            Entry = "VOID_FORM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 15145, Title = "虚空形态", Desc = "结束你的回合。\n你可以免费打出每回合的前{VoidFormPower:diff()}张牌。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicWellLaidPlans", SourceClass = "WellLaidPlans",
            Entry = "WELL_LAID_PLANS", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 15234, Title = "计划妥当", Desc = "在你的回合结束时，你不再丢弃你的[gold]手牌[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicWraithForm", SourceClass = "WraithForm",
            Entry = "WRAITH_FORM", Character = AbilityChar.All, CharacterZh = "通用",
            DecompLine = 15323, Title = "幽魂形态", Desc = "获得{IntangiblePower:diff()}[gold]无实体[/gold]。\n在你的回合开始时，失去{WraithFormPower:diff()}点[gold]敏捷[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicFeelNoPain", SourceClass = "FeelNoPain",
            Entry = "FEEL_NO_PAIN", Character = AbilityChar.Ironclad, CharacterZh = "铁甲战士",
            DecompLine = 8300, Title = "无惧疼痛", Desc = "每当有一张牌被[gold]消耗[/gold]时，获得{Power:diff()}点[gold]格挡[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicInferno", SourceClass = "Inferno",
            Entry = "INFERNO", Character = AbilityChar.Ironclad, CharacterZh = "铁甲战士",
            DecompLine = 9409, Title = "狱火", Desc = "在你的回合开始时，失去1点生命。\n每当你在你的回合内失去生命时，对所有敌人造成{InfernoPower:diff()}点伤害。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicRupture", SourceClass = "Rupture",
            Entry = "RUPTURE", Character = AbilityChar.Ironclad, CharacterZh = "铁甲战士",
            DecompLine = 12558, Title = "撕裂", Desc = "每当你在你的回合失去生命值时, 获得{StrengthPower:diff()}点[gold]力量[/gold]。",
        },
        new AbilityRelicEntry {
            RelicClass = "RelicVicious", SourceClass = "Vicious",
            Entry = "VICIOUS", Character = AbilityChar.Ironclad, CharacterZh = "铁甲战士",
            DecompLine = 14963, Title = "凶恶", Desc = "每当你给予[gold]易伤[/gold]时，抽{Cards:diff()}张牌。",
        },
    };

    /// <summary>按归属取目录项（All 为通用，各角色专属件按角色取）。</summary>
    internal static IEnumerable<AbilityRelicEntry> ByCharacter(AbilityChar ch)
        => All.Where(e => e.Character == AbilityChar.All || e.Character == ch);

    /// <summary>
    /// 由本体遗物池类型名解析归属角色。池名见 GuRelicSort.PoolOrder 与 dll 元数据：
    /// IroncladRelicPool / SilentRelicPool / DefectRelicPool / NecrobinderRelicPool /
    /// RegentRelicPool / FoolRelicPool；Shared/Event/AllShared/AllCharacter 等通用池归 All。
    /// 解析不出明确角色时回落 All（通用池，不拦专属件之外的通用件进池）。
    /// </summary>
    internal static AbilityChar PoolCharFromTypeName(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return AbilityChar.All;
        if (typeName.Contains("Ironclad", StringComparison.OrdinalIgnoreCase)) return AbilityChar.Ironclad;
        if (typeName.Contains("Silent", StringComparison.OrdinalIgnoreCase)) return AbilityChar.Silent;
        if (typeName.Contains("Defect", StringComparison.OrdinalIgnoreCase)) return AbilityChar.Defect;
        if (typeName.Contains("Necrobinder", StringComparison.OrdinalIgnoreCase)) return AbilityChar.Necrobinder;
        if (typeName.Contains("Regent", StringComparison.OrdinalIgnoreCase)) return AbilityChar.Regent;
        if (typeName.Contains("Fool", StringComparison.OrdinalIgnoreCase)) return AbilityChar.Fool;
        return AbilityChar.All;
    }
}
