using System;
using System.Collections.Generic;
using System.Linq;

// V3.24：TianfuPool 复刻（9,498 B / 8 方法 + Kind 1,320 B + Spec 2,475 B）
namespace Baishishu.Tianfu;

public enum PoolKind { BODY = 0, ENTRY = 1, SIJUE = 2, JIYUAN = 3 }

/// <summary>Spec 是 Java record：id/name/kind/quality/cost/tizhi/desc 七字段，按值相等。</summary>
public sealed record PoolSpec(
    string Id, string Name, PoolKind Kind, string Quality, int Cost, int Tizhi, string Desc);

/// <summary>天赋池的四张表 + BY_ID 聚合。</summary>
public static class TianfuPool
{
    public const int BodyCost = 3;
    public const string GodQuality = "神";
    public const int GodCost = 12;
    public const int SijueCost = 16;

    // ---- 构造 helper：三条硬编码 quality / tizhi ----

    /// <summary>body：quality 恒「凡体」、cost 恒 3、tizhi 代入参（体质编号）。</summary>
    public static PoolSpec Body(string id, string name, int tizhi, string desc)
        => new(id, name, PoolKind.BODY, "凡体", BodyCost, tizhi, desc);

    /// <summary>entry：tizhi 恒 0。</summary>
    public static PoolSpec Entry(string id, string name, string quality, int cost, string desc)
        => new(id, name, PoolKind.ENTRY, quality, cost, 0, desc);

    /// <summary>sijue：id = "sijue_" + tier，quality 恒「十绝体」，cost 恒 16，tizhi = tier。</summary>
    public static PoolSpec Sijue(int tier, string name, string desc)
        => new("sijue_" + tier, name, PoolKind.SIJUE, "十绝体", SijueCost, tier, desc);

    /// <summary>jiyuan：直接 new，quality 恒「机缘」、tizhi 恒 0。</summary>
    public static PoolSpec Jiyuan(string id, string name, int cost, string desc)
        => new(id, name, PoolKind.JIYUAN, "机缘", cost, 0, desc);

    // ---- BODIES 20 条（clinit 顺序即 List.of 实参顺序） ----
    public static readonly IReadOnlyList<PoolSpec> Bodies = new[]
    {
        Body("tudao", "九命不灭体", 17, "濒死（血量 <10%）闪避率 +25%；土道道痕 +1000"),
        Body("bingdao", "百战金戈体", 18, "兵道道痕 +1000；兵刃伤害由本体流水线自动体现"),
        Body("bingxuedao", "寒渊素雪体", 19, "冰雪道道痕 +1000；冰系攻防由本体流水线自动体现"),
        Body("fengdao", "长风破浪体", 21, "风道道痕 +1000；移速+8%，风系伤害由本体流水线自动体现"),
        Body("gudao", "白玉铁骨体", 22, "骨道道痕 +1000；附加非护甲减伤（每千 10%，上限 50%）"),
        Body("hundao", "幽魂凝识体", 24, "魂魄上限 +25%、承载极限 +25%"),
        Body("jiandao", "断岳剑心体", 25, "剑道道痕 +1000；自带「剑道伤害增幅」常驻"),
        Body("jindao", "百炼庚金体", 26, "金道道痕 +1000；自带「镀金」常驻"),
        Body("lidao", "搬山撼岳体", 28, "力道道痕 +1000；力道属性（原版怪物）+12%；精力+15%"),
        Body("mudao", "苍木回春体", 30, "生命上限 +10%"),
        Body("qidao", "太息养元体", 31, "真元回复 +15%（不破 999 上限）；自带「气道蛊虫威力增幅」常驻"),
        Body("xiuluo", "修罗战体", 33, "每损 10% 血出伤 +5%（最多 +25%）；血道道痕 +1000"),
        Body("xudao", "太虚化形体", 37, "受击 15% 概率虚化免伤（内置 5 秒 CD）"),
        Body("yingdao", "如影随形体", 39, "移速 +8%、闪避 +5%"),
        Body("yuedao", "明月入怀体", 40, "夜间真元回复 +80%"),
        Body("zhidao", "慧心通明体", 42, "念头之道 +25%、念头容量 +25%"),
        Body("zhoudao", "光阴逆转体", 43, "宙道时间 +50%、CD −12.5%"),
        Body("feixingdao", "御空踏云体", 45, "直接获得飞行能力（常驻）"),
        Body("mengdao", "南柯一梦体", 48, "念头回复 +30%"),
        Body("xueshi", "血煞蜕变体", 53, "攻击吸血 5%；血量低于 30% 时攻击 +12%"),
    };

    // ---- ENTRIES：11 条硬编码 + TianfuTalents.specs() 全量追加 ----
    public static readonly IReadOnlyList<PoolSpec> HardcodedEntries = new[]
    {
        Entry("wanfa_jietong", "万法皆通", "极", 16, "所有流派熟练度获取速度 ×3（各流派权重增长 ×3）"),
        Entry("shen_tianji_suan", "神·天机神算", GodQuality, GodCost, "暴击率 +50%、暴击伤害 +240%、闪避 +24%"),
        Entry("shen_bumie_jinshen", "神·不灭金身", GodQuality, GodCost, "生命上限 +100%、受击减伤 +20%、每秒回复 5% 生命"),
        Entry("suhui", "宿慧", "天", 5, "每转数提供额外修炼基数（0.05×转数，上限 +25%）"),
        Entry("shiyuan_zhixing", "噬元之性", "地", 3, "击杀特效实体（guzhenren:texiao）回复真元/念头"),
        Entry("fuze_mianchang", "福泽绵长", "地", 3, "气运上限 +15（上限越高，本体气运回复空间越大）"),
        Entry("xinshen_ruyuan", "心神如渊", "玄", 2, "沉默时长减半"),
        Entry("kuxiu_buchuo", "苦修不辍", "玄", 2, "修炼速度 +20%"),
        Entry("houji_bofa", "厚积薄发", "玄", 2, "本体突破失败概率降低 20%"),
        Entry("youdou_gaoshou", "游斗高手", "玄", 2, "移动中受击 −6%"),
        Entry("baoji_jingtong", "暴击精通", "黄", 1, "暴击率 +5%、暴击伤害 +20%（叠加）"),
    };

    /// <summary>buildEntries()：11 条硬编码 + 天赋全表追加。</summary>
    public static List<PoolSpec> BuildEntries(IEnumerable<PoolSpec> talentSpecs)
    {
        var list = new List<PoolSpec>(HardcodedEntries);
        list.AddRange(talentSpecs);
        return list;
    }

    // ---- SIJUES 11 条（1..10 + shashen） ----
    public static readonly IReadOnlyList<PoolSpec> Sijues = new[]
    {
        Sijue(1, "太日阳莽体", "余道道痕 2000；本体十绝体效果原生生效"),
        Sijue(2, "古月阴荒体", "周道道痕 2000；宙道时间 +300%、CD −25%"),
        Sijue(3, "北冥冰魄体", "魂魄上限 500、承载 50000；随机魂道/冰雪道道痕 2000"),
        Sijue(4, "森海轮回体", "木道道痕 2000；寿蟽数值 +20"),
        Sijue(5, "炎煌雷泽体", "随机炎道/雷道道痕 2000；自带对应流派增幅常驻"),
        Sijue(6, "万金妙华体", "金道道痕 2000；自带「镀金」常驻"),
        Sijue(7, "大力真武体", "力道道痕 2000；精力上限 200、骨骼力 +20"),
        Sijue(8, "逍遥智心体", "智道道痕 2000；念头之道 2000、念头容量 20000"),
        Sijue(9, "厚土元央体", "土道道痕 2000"),
        Sijue(10, "宇宙大衍体", "律道道痕 2000；自带「律道增幅」常驻"),
        new PoolSpec("shashen", "杀神", PoolKind.SIJUE, "十绝体", SijueCost, 54,
            "杀戮值累积伤害加成（封顶 5 倍伤害）+ 杀怪噬道（击杀积道痕）；不给开局道痕，愈杀愈强"),
    };

    // ---- JIYUANS 4 条（顺序 丁→丙→乙→甲） ----
    public static readonly IReadOnlyList<PoolSpec> Jiyuans = new[]
    {
        Jiyuan("jiyuan_ding", "丁等机缘", 3, "真元上限 200-390、气运上限 1-10、90% 命格 −1（否则天资流畅）"),
        Jiyuan("jiyuan_bing", "丙等机缘", 5, "真元上限 400-590、气运上限 1-3、70% 命格 −1（否则天资流畅）"),
        Jiyuan("jiyuan_yi", "乙等机缘", 8, "真元上限 600-790、气运上限 10-20、50% 命格 −1（否则天资流畅）"),
        Jiyuan("jiyuan_jia", "甲等机缘", 12, "真元上限 800-990、气运 1-10、1/3 命格 −2 且气运上限 35-45（否则天资流畅）"),
    };

    /// <summary>
    /// BY_ID 聚合：BODIES → ENTRIES → SIJUES → JIYUANS → malice，LinkedHashMap 语义
    /// （同 id 后注册者胜，但位置保留最早插入处）。
    /// </summary>
    public static Dictionary<string, PoolSpec> BuildById(
        IEnumerable<PoolSpec> entries,
        IEnumerable<PoolSpec> malice)
    {
        var map = new Dictionary<string, PoolSpec>();
        foreach (var s in Bodies) map[s.Id] = s;
        foreach (var s in entries) map[s.Id] = s;
        foreach (var s in Sijues) map[s.Id] = s;
        foreach (var s in Jiyuans) map[s.Id] = s;
        foreach (var s in malice) map[s.Id] = s;
        return map;
    }

    /// <summary>byId：查不到返回 null（不抛）。</summary>
    public static PoolSpec? ById(IReadOnlyDictionary<string, PoolSpec> byId, string id)
        => byId.TryGetValue(id, out var s) ? s : null;
}
