#nullable disable
// 周天星斗大阵 · 星图数据（2026-12-21 R627）
//
// 数据来源：用户提供的「阵道结构」网页（app_17mdye4drk6）内嵌星图，解码存档于
//   D:\DoubaoMod\03_中间产物\阵道结构_源码\star_atlas_view.html，
//   解析脚本 parse_data.py → array_data.json，本文件由 gen_data.py 自动生成，勿手改。
//
// 规模：四象 4、三垣 3、二十八宿 28、五曜 5、日月 2；二十八宿下共 218 个星官。
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>星图节点种类。</summary>
public enum AtlasKind { Central, Five, Enclosure, Mansion }

/// <summary>星图上的一个节点：中央日月／五曜／三垣／二十八宿。</summary>
public sealed class AtlasNode
{
    public string Id = "";
    public string Name = "";
    public AtlasKind Kind;
    /// <summary>所属四象（azure/vermil/white/black），中央与五曜为空。</summary>
    public string Xiang = "";
    /// <summary>兽精名（二十八宿）或方位（三垣）或别称（五曜）。</summary>
    public string Beast = "";
    public string Desc = "";
    /// <summary>星官数：二十八宿取星表长度，三垣取传统星数（67/34/39）。</summary>
    public int Count;
    public string[] Stars = System.Array.Empty<string>();
}

/// <summary>星图静态数据：四象名言、三垣二十八宿五曜日月全表。</summary>
public static class GuArrayAtlasData
{
    /// <summary>四象：键 → (名, 色)。键与 <see cref="AtlasNode.Xiang"/> 对应。</summary>
    public static readonly Dictionary<string, (string Name, string Color)> Zodiac = new()
    {
        { "azure", ("东方青龙", "#6fd6a8") },
        { "vermil", ("南方朱雀", "#ff7a6b") },
        { "white", ("西方白虎", "#e8ecf4") },
        { "black", ("北方玄武", "#6b86d6") },
    };

    /// <summary>全部节点：中央 2 → 五曜 5 → 三垣 3 → 二十八宿 28。</summary>
    public static readonly List<AtlasNode> All = new()
    {
        new AtlasNode { Id = "taiyang", Name = "太阳", Kind = AtlasKind.Central, Xiang = "", Beast = "",
            Count = 0, Desc = "双主星之一，阵眼阳极，大日光曜，为万星之尊。" },
        new AtlasNode { Id = "taiyin", Name = "太阴", Kind = AtlasKind.Central, Xiang = "", Beast = "",
            Count = 0, Desc = "双主星之一，阵眼阴极，皓月清辉，与太阳分列两极。" },
        new AtlasNode { Id = "jin", Name = "金星", Kind = AtlasKind.Five, Xiang = "", Beast = "太白",
            Count = 0, Desc = "西方金之精，主肃杀、兵象。" },
        new AtlasNode { Id = "mu", Name = "木星", Kind = AtlasKind.Five, Xiang = "", Beast = "岁星",
            Count = 0, Desc = "东方木之精，主岁运、仁政。" },
        new AtlasNode { Id = "shui", Name = "水星", Kind = AtlasKind.Five, Xiang = "", Beast = "辰星",
            Count = 0, Desc = "北方水之精，主险陷、流变。" },
        new AtlasNode { Id = "huo", Name = "火星", Kind = AtlasKind.Five, Xiang = "", Beast = "荧惑",
            Count = 0, Desc = "南方火之精，主躁动、灾谴。" },
        new AtlasNode { Id = "tu", Name = "土星", Kind = AtlasKind.Five, Xiang = "", Beast = "镇星",
            Count = 0, Desc = "中央土之精，主稳重、镇抚。" },
        new AtlasNode { Id = "ziwei", Name = "紫微垣", Kind = AtlasKind.Enclosure, Xiang = "", Beast = "中垣",
            Count = 67, Desc = "中天北极所在，为帝星之庭，三垣之中垣。环列北极、四辅、左右垣、北斗等星官。",
            Stars = new[] { "北极（太子、帝、庶子、后宫、天枢）", "四辅", "天乙", "太乙", "紫微左垣（左枢、上宰、少宰、上弼、少弼、上卫、少卫、少丞）", "紫微右垣（右枢、少尉、上辅、少辅、上卫、少卫、上丞）", "阴德", "尚书", "女史", "柱史", "御女", "天柱", "大理", "勾陈", "六甲", "天皇大帝", "五帝内座", "华盖", "杠", "传舍", "内阶", "天厨", "八谷", "天棓", "内厨", "文昌（上将、次将、贵相、司命、司中、司禄）", "三师", "三公", "天床", "太尊", "天牢", "太阳守", "势", "相", "天枪", "玄戈", "天理", "北斗（天枢贪狼、天璇巨门、天玑禄存、天权文曲、玉衡廉贞、开阳武曲、摇光破军）", "辅" } },
        new AtlasNode { Id = "taiwei", Name = "太微垣", Kind = AtlasKind.Enclosure, Xiang = "", Beast = "上垣",
            Count = 34, Desc = "天庭政府之象，南北两藩夹列，主公卿大夫、三台五诸侯。",
            Stars = new[] { "太微左垣（左执法、东上相、东次相、东次将、东上将）", "太微右垣（右执法、西上将、西次将、西次相、西上相）", "谒者", "三公", "九卿", "五诸侯（帝师、帝友、三公、博士、太史）", "内屏", "五帝座", "幸臣", "太子", "从官", "郎将", "虎贲", "常陈", "郎位", "明堂", "灵台", "少微", "长垣", "三台（上台、中台、下台）" } },
        new AtlasNode { Id = "tianshi", Name = "天市垣", Kind = AtlasKind.Enclosure, Xiang = "", Beast = "下垣",
            Count = 39, Desc = "天上市集之象，东西两藩列国环列，主权衡、商贾、宗族。",
            Stars = new[] { "天市左垣（宋、南海、燕、东海、徐、吴越、齐、中山、九河、赵、魏）", "天市右垣（韩、楚、梁、巴、蜀、秦、周、郑、晋、河间、河中）", "市楼", "车肆", "宗正", "宗人", "宗", "帛度", "屠肆", "候", "帝座", "宦者", "列肆", "斗", "斛", "贯索", "七公", "天纪", "女床" } },
        new AtlasNode { Id = "jiao", Name = "角宿", Kind = AtlasKind.Mansion, Xiang = "azure", Beast = "角木蛟",
            Count = 11, Desc = "",
            Stars = new[] { "角", "平道", "天田", "周鼎", "进贤", "天门", "平", "库楼", "柱", "衡", "南门" } },
        new AtlasNode { Id = "kang", Name = "亢宿", Kind = AtlasKind.Mansion, Xiang = "azure", Beast = "亢金龙",
            Count = 7, Desc = "",
            Stars = new[] { "亢", "大角", "左摄提", "右摄提", "顿顽", "阳门", "折威" } },
        new AtlasNode { Id = "di", Name = "氐宿", Kind = AtlasKind.Mansion, Xiang = "azure", Beast = "氐土貉",
            Count = 11, Desc = "",
            Stars = new[] { "氐", "亢池", "帝席", "梗河", "招摇", "天乳", "天辐", "阵车", "车骑", "骑阵将军", "骑官" } },
        new AtlasNode { Id = "fang", Name = "房宿", Kind = AtlasKind.Mansion, Xiang = "azure", Beast = "房日兔",
            Count = 8, Desc = "",
            Stars = new[] { "房", "键闭", "罚", "东咸", "西咸", "日", "从官", "钩钤" } },
        new AtlasNode { Id = "xin", Name = "心宿", Kind = AtlasKind.Mansion, Xiang = "azure", Beast = "心月狐",
            Count = 2, Desc = "",
            Stars = new[] { "心", "积卒" } },
        new AtlasNode { Id = "wei", Name = "尾宿", Kind = AtlasKind.Mansion, Xiang = "azure", Beast = "尾火虎",
            Count = 6, Desc = "",
            Stars = new[] { "尾", "天江", "傅说", "龟", "神宫", "鱼" } },
        new AtlasNode { Id = "ji", Name = "箕宿", Kind = AtlasKind.Mansion, Xiang = "azure", Beast = "箕水豹",
            Count = 3, Desc = "",
            Stars = new[] { "箕", "糠", "杵" } },
        new AtlasNode { Id = "jing", Name = "井宿", Kind = AtlasKind.Mansion, Xiang = "vermil", Beast = "井木犴",
            Count = 20, Desc = "",
            Stars = new[] { "井", "钺", "水府", "天樽", "五诸侯", "北河", "积水", "积薪", "水位", "南河", "四渎", "阙丘", "军市", "野鸡", "天狼", "丈人", "子", "孙", "老人", "弧矢" } },
        new AtlasNode { Id = "gui", Name = "鬼宿", Kind = AtlasKind.Mansion, Xiang = "vermil", Beast = "鬼金羊",
            Count = 7, Desc = "",
            Stars = new[] { "鬼", "积尸", "爟", "外厨", "天记", "天狗", "天社" } },
        new AtlasNode { Id = "liu", Name = "柳宿", Kind = AtlasKind.Mansion, Xiang = "vermil", Beast = "柳土獐",
            Count = 2, Desc = "",
            Stars = new[] { "柳", "酒旗" } },
        new AtlasNode { Id = "xing", Name = "星宿", Kind = AtlasKind.Mansion, Xiang = "vermil", Beast = "星日马",
            Count = 6, Desc = "",
            Stars = new[] { "星", "天相", "天稷", "轩辕", "御女", "内平" } },
        new AtlasNode { Id = "zhang", Name = "张宿", Kind = AtlasKind.Mansion, Xiang = "vermil", Beast = "张月鹿",
            Count = 2, Desc = "",
            Stars = new[] { "张", "天庙" } },
        new AtlasNode { Id = "yi", Name = "翼宿", Kind = AtlasKind.Mansion, Xiang = "vermil", Beast = "翼火蛇",
            Count = 2, Desc = "",
            Stars = new[] { "翼", "东瓯" } },
        new AtlasNode { Id = "zhen", Name = "轸宿", Kind = AtlasKind.Mansion, Xiang = "vermil", Beast = "轸水猿",
            Count = 8, Desc = "",
            Stars = new[] { "轸", "左辖", "右辖", "长沙", "青丘", "军门", "土司空", "器府" } },
        new AtlasNode { Id = "kui", Name = "奎宿", Kind = AtlasKind.Mansion, Xiang = "white", Beast = "奎木狼",
            Count = 9, Desc = "",
            Stars = new[] { "奎", "王良", "策", "附路", "军南门", "阁道", "外屏", "天溷", "土司空" } },
        new AtlasNode { Id = "lou", Name = "娄宿", Kind = AtlasKind.Mansion, Xiang = "white", Beast = "娄金狗",
            Count = 6, Desc = "",
            Stars = new[] { "娄", "天大将军", "左更", "右更", "天仓", "天庾" } },
        new AtlasNode { Id = "wei2", Name = "胃宿", Kind = AtlasKind.Mansion, Xiang = "white", Beast = "胃土雉",
            Count = 7, Desc = "",
            Stars = new[] { "胃", "大陵", "积尸", "天船", "积水", "天廪", "天囷" } },
        new AtlasNode { Id = "mao", Name = "昴宿", Kind = AtlasKind.Mansion, Xiang = "white", Beast = "昴日鸡",
            Count = 9, Desc = "",
            Stars = new[] { "昴", "天阿", "月", "卷舌", "天谗", "砺石", "天阴", "刍蒿", "天苑" } },
        new AtlasNode { Id = "bi", Name = "毕宿", Kind = AtlasKind.Mansion, Xiang = "white", Beast = "毕月乌",
            Count = 15, Desc = "",
            Stars = new[] { "毕", "附耳", "天街", "天高", "诸王", "五车", "柱", "咸池", "天潢", "天关", "天节", "九州殊口", "参旗", "九斿", "天园" } },
        new AtlasNode { Id = "zi", Name = "觜宿", Kind = AtlasKind.Mansion, Xiang = "white", Beast = "觜火猴",
            Count = 3, Desc = "",
            Stars = new[] { "觜", "司怪", "座旗" } },
        new AtlasNode { Id = "shen", Name = "参宿", Kind = AtlasKind.Mansion, Xiang = "white", Beast = "参水猿",
            Count = 7, Desc = "",
            Stars = new[] { "参", "伐", "玉井", "军井", "屏", "厕", "屎" } },
        new AtlasNode { Id = "dou", Name = "斗宿", Kind = AtlasKind.Mansion, Xiang = "black", Beast = "斗木獬",
            Count = 10, Desc = "",
            Stars = new[] { "斗（南斗：天府、天梁、天机、天同、天相、七杀）", "天籥", "天弁", "建", "天鸡", "狗", "狗国", "天渊", "农丈人", "鳖" } },
        new AtlasNode { Id = "niu", Name = "牛宿", Kind = AtlasKind.Mansion, Xiang = "black", Beast = "牛金牛",
            Count = 11, Desc = "",
            Stars = new[] { "牛", "天桴", "河鼓", "左旗", "右旗", "织女", "渐台", "辇道", "罗堰", "天田", "九坎" } },
        new AtlasNode { Id = "nv", Name = "女宿", Kind = AtlasKind.Mansion, Xiang = "black", Beast = "女土蝠",
            Count = 8, Desc = "",
            Stars = new[] { "女", "离珠", "败瓜", "瓠瓜", "天津", "奚仲", "扶筐", "十二国" } },
        new AtlasNode { Id = "xu", Name = "虚宿", Kind = AtlasKind.Mansion, Xiang = "black", Beast = "虚日鼠",
            Count = 10, Desc = "",
            Stars = new[] { "虚", "司命", "司禄", "司危", "司非", "哭", "泣", "璃瑜", "天垒城", "败臼" } },
        new AtlasNode { Id = "wei3", Name = "危宿", Kind = AtlasKind.Mansion, Xiang = "black", Beast = "危月燕",
            Count = 11, Desc = "",
            Stars = new[] { "危", "坟墓", "盖屋", "虚梁", "天钱", "人", "杵", "臼", "车府", "造父", "天钩" } },
        new AtlasNode { Id = "shi", Name = "室宿", Kind = AtlasKind.Mansion, Xiang = "black", Beast = "室火猪",
            Count = 11, Desc = "",
            Stars = new[] { "室", "离宫", "螣蛇", "雷电", "土公吏", "垒壁阵", "羽林军", "天纲", "北落师门", "钺", "八魁" } },
        new AtlasNode { Id = "bi2", Name = "壁宿", Kind = AtlasKind.Mansion, Xiang = "black", Beast = "壁水貐",
            Count = 6, Desc = "",
            Stars = new[] { "壁", "天厩", "土公", "霹雳", "云雨", "锧" } },
    };

    /// <summary>三垣合计星官数（页面写死的口径：67 + 34 + 39 = 140）。</summary>
    public const int EnclosureTotal = 140;

    /// <summary>二十八宿总星官数（按星表实际长度统计，页面写 218）。</summary>
    public static int MansionStarTotal()
    {
        int n = 0;
        foreach (var a in All) if (a.Kind == AtlasKind.Mansion) n += a.Stars.Length;
        return n;
    }
}
