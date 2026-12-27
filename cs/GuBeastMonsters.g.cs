// 荒兽/荒植/异兽 怪物类（R669 自动生成，勿手改；改请重跑 gen_beast.py）
// 每只 = 一个 MonsterModel；修为/皮肤/招式全部来自 GuBeastData + 尊者招式池
#nullable enable
using System.Collections.Generic;
namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>荒兽池公共基类：修为死值、不召唤同门、皮肤借用本体骨骼、常驻机制按修为抽签。</summary>
public abstract class GuBeastMonsterBase : GuSeer54MonsterBase
{
    /// <summary>★R676（用户 2026-12-22 拍板）：荒兽修为**恢复各自表内原值 2~8 转**。
    /// R672/R674 曾统一改成 GuPersonRank.Roll（6~8 随机），把原 2~5 转的 283 只
    /// （2转36/3转22/4转117/5转108）全抬到 6~8，血量和道痕跟着跳档 —— 已回退。
    /// 现在与 GuBeastData 一一对应：RankOf 不认识的类名返回 0（走基类的 6~8 兜底）。</summary>
    protected override int FixedRank
        => GuBeastData.RankOf(GetType().Name) is int r && r > 0 ? r : GuPersonRank.Roll(GetType().Name);
    protected override bool SummonAllies => false;
    protected override string SpineScene => GuBeastData.SkinOf(GetType().Name);
    /// <summary>★R670：常驻机制不再查类名表（查不到），改由修为+类名稳定抽签。</summary>
    protected override IReadOnlyList<string>? PassiveOverride
        => GuBeastPassive.PackFor(GetType().Name, FixedRank);
}

/// <summary>戾血龙蝠（荒兽·上古荒兽，7 转，BS_0001）</summary>
public sealed class Bs_0001 : GuBeastMonsterBase { }

/// <summary>九尾狐（荒兽·太古荒兽，8 转，BS_0002）</summary>
public sealed class Bs_0002 : GuBeastMonsterBase { }

/// <summary>飓风狐（荒兽·荒兽，6 转，BS_0003）</summary>
public sealed class Bs_0003 : GuBeastMonsterBase { }

/// <summary>凤翼狐（荒兽·荒兽，6 转，BS_0004）</summary>
public sealed class Bs_0004 : GuBeastMonsterBase { }

/// <summary>三尾狐（荒兽·荒兽，6 转，BS_0005）</summary>
public sealed class Bs_0005 : GuBeastMonsterBase { }

/// <summary>泥沼蟹（荒兽·荒兽，6 转，BS_0006）</summary>
public sealed class Bs_0006 : GuBeastMonsterBase { }

/// <summary>九色灵鹿（荒兽·荒兽，6 转，BS_0007）</summary>
public sealed class Bs_0007 : GuBeastMonsterBase { }

/// <summary>天狼（荒兽·荒兽，6 转，BS_0008）</summary>
public sealed class Bs_0008 : GuBeastMonsterBase { }

/// <summary>金白虎（荒兽·荒兽，6 转，BS_0009）</summary>
public sealed class Bs_0009 : GuBeastMonsterBase { }

/// <summary>飞熊（荒兽·荒兽，6 转，BS_0010）</summary>
public sealed class Bs_0010 : GuBeastMonsterBase { }

/// <summary>地元苍枭（荒兽·太古荒兽，8 转，BS_0011）</summary>
public sealed class Bs_0011 : GuBeastMonsterBase { }

/// <summary>刺脊星龙鱼（荒兽·荒兽，6 转，BS_0012）</summary>
public sealed class Bs_0012 : GuBeastMonsterBase { }

/// <summary>六头大蛇（荒兽·荒兽，6 转，BS_0013）</summary>
public sealed class Bs_0013 : GuBeastMonsterBase { }

/// <summary>云龙（荒兽·荒兽，6 转，BS_0014）</summary>
public sealed class Bs_0014 : GuBeastMonsterBase { }

/// <summary>天地沙鸥（荒兽·上古荒兽，7 转，BS_0015）</summary>
public sealed class Bs_0015 : GuBeastMonsterBase { }

/// <summary>千愿树（荒兽·上古荒树，7 转，BS_0016）</summary>
public sealed class Bs_0016 : GuBeastMonsterBase { }

/// <summary>恶龙（荒兽·荒兽，6 转，BS_0017）</summary>
public sealed class Bs_0017 : GuBeastMonsterBase { }

/// <summary>白角麒麟（荒兽·上古荒兽，7 转，BS_0018）</summary>
public sealed class Bs_0018 : GuBeastMonsterBase { }

/// <summary>冰凰（荒兽·太古荒兽，8 转，BS_0019）</summary>
public sealed class Bs_0019 : GuBeastMonsterBase { }

/// <summary>冰瀑神猿（荒兽·上古荒兽，7 转，BS_0020）</summary>
public sealed class Bs_0020 : GuBeastMonsterBase { }

/// <summary>六翼天马（荒兽·荒兽，6 转，BS_0021）</summary>
public sealed class Bs_0021 : GuBeastMonsterBase { }

/// <summary>歧牙猪（荒兽·上古荒兽，7 转，BS_0022）</summary>
public sealed class Bs_0022 : GuBeastMonsterBase { }

/// <summary>龙鹰（荒兽·荒兽，6 转，BS_0023）</summary>
public sealed class Bs_0023 : GuBeastMonsterBase { }

/// <summary>铁冠鹰（荒兽·荒兽，6 转，BS_0024）</summary>
public sealed class Bs_0024 : GuBeastMonsterBase { }

/// <summary>灵犀（荒兽·上古荒兽，7 转，BS_0025）</summary>
public sealed class Bs_0025 : GuBeastMonsterBase { }

/// <summary>九宫鹤（荒兽·荒兽，6 转，BS_0026）</summary>
public sealed class Bs_0026 : GuBeastMonsterBase { }

/// <summary>冰刺神猿（荒兽·荒兽，6 转，BS_0027）</summary>
public sealed class Bs_0027 : GuBeastMonsterBase { }

/// <summary>凤羽纫鳄（荒兽·荒兽，6 转，BS_0028）</summary>
public sealed class Bs_0028 : GuBeastMonsterBase { }

/// <summary>金砂乌骓（荒兽·荒兽，6 转，BS_0029）</summary>
public sealed class Bs_0029 : GuBeastMonsterBase { }

/// <summary>青龙藤（荒兽·荒植，6 转，BS_0030）</summary>
public sealed class Bs_0030 : GuBeastMonsterBase { }

/// <summary>桃太狼（荒兽·荒兽，6 转，BS_0031）</summary>
public sealed class Bs_0031 : GuBeastMonsterBase { }

/// <summary>地魁（荒兽·荒兽，6 转，BS_0032）</summary>
public sealed class Bs_0032 : GuBeastMonsterBase { }

/// <summary>星魔蝠（荒兽·荒兽，6 转，BS_0033）</summary>
public sealed class Bs_0033 : GuBeastMonsterBase { }

/// <summary>星荒犬（荒兽·荒兽，6 转，BS_0034）</summary>
public sealed class Bs_0034 : GuBeastMonsterBase { }

/// <summary>钻熊（荒兽·荒兽，6 转，BS_0035）</summary>
public sealed class Bs_0035 : GuBeastMonsterBase { }

/// <summary>飞剑鼠（荒兽·荒兽，6 转，BS_0036）</summary>
public sealed class Bs_0036 : GuBeastMonsterBase { }

/// <summary>绝影豹（荒兽·荒兽，6 转，BS_0037）</summary>
public sealed class Bs_0037 : GuBeastMonsterBase { }

/// <summary>赤莬神驹（荒兽·荒兽，6 转，BS_0038）</summary>
public sealed class Bs_0038 : GuBeastMonsterBase { }

/// <summary>黄玉狮子（荒兽·荒兽，6 转，BS_0039）</summary>
public sealed class Bs_0039 : GuBeastMonsterBase { }

/// <summary>板栗牦牛（荒兽·荒兽，6 转，BS_0040）</summary>
public sealed class Bs_0040 : GuBeastMonsterBase { }

/// <summary>黄金穿山甲（荒兽·荒兽，6 转，BS_0041）</summary>
public sealed class Bs_0041 : GuBeastMonsterBase { }

/// <summary>气罡飞天猪（荒兽·上古荒兽，7 转，BS_0042）</summary>
public sealed class Bs_0042 : GuBeastMonsterBase { }

/// <summary>焱虎（荒兽·荒兽，6 转，BS_0043）</summary>
public sealed class Bs_0043 : GuBeastMonsterBase { }

/// <summary>走肉树（荒兽·上古荒植，7 转，BS_0044）</summary>
public sealed class Bs_0044 : GuBeastMonsterBase { }

/// <summary>尸龙（荒兽·转7，7 转，BS_0045）</summary>
public sealed class Bs_0045 : GuBeastMonsterBase { }

/// <summary>苍龙（荒兽·太古荒兽，8 转，BS_0046）</summary>
public sealed class Bs_0046 : GuBeastMonsterBase { }

/// <summary>鬼面乌龟（荒兽·太古荒兽，8 转，BS_0047）</summary>
public sealed class Bs_0047 : GuBeastMonsterBase { }

/// <summary>气宗狮（荒兽·太古荒兽，8 转，BS_0048）</summary>
public sealed class Bs_0048 : GuBeastMonsterBase { }

/// <summary>飞蛇（荒兽·荒兽，6 转，BS_0049）</summary>
public sealed class Bs_0049 : GuBeastMonsterBase { }

/// <summary>夜叉章鱼（荒兽·上古荒兽，7 转，BS_0050）</summary>
public sealed class Bs_0050 : GuBeastMonsterBase { }

/// <summary>半月麒麟（荒兽·上古荒兽，7 转，BS_0051）</summary>
public sealed class Bs_0051 : GuBeastMonsterBase { }

/// <summary>月牙麒麟（荒兽·荒兽，6 转，BS_0052）</summary>
public sealed class Bs_0052 : GuBeastMonsterBase { }

/// <summary>天魁（荒兽·荒兽，6 转，BS_0053）</summary>
public sealed class Bs_0053 : GuBeastMonsterBase { }

/// <summary>心魔鼬（荒兽·荒兽，6 转，BS_0054）</summary>
public sealed class Bs_0054 : GuBeastMonsterBase { }

/// <summary>烟华鼋（荒兽·荒兽，6 转，BS_0055）</summary>
public sealed class Bs_0055 : GuBeastMonsterBase { }

/// <summary>檀香圣象（荒兽·上古荒兽，7 转，BS_0056）</summary>
public sealed class Bs_0056 : GuBeastMonsterBase { }

/// <summary>旱象（荒兽·荒兽，6 转，BS_0057）</summary>
public sealed class Bs_0057 : GuBeastMonsterBase { }

/// <summary>墟蝠（荒兽·太古荒兽，8 转，BS_0058）</summary>
public sealed class Bs_0058 : GuBeastMonsterBase { }

/// <summary>幻芒飞骏（荒兽·荒兽，6 转，BS_0059）</summary>
public sealed class Bs_0059 : GuBeastMonsterBase { }

/// <summary>白蹄墨骊（荒兽·荒兽，6 转，BS_0060）</summary>
public sealed class Bs_0060 : GuBeastMonsterBase { }

/// <summary>血舌树（荒兽·荒植，6 转，BS_0061）</summary>
public sealed class Bs_0061 : GuBeastMonsterBase { }

/// <summary>归元孔雀（荒兽·上古荒兽，7 转，BS_0062）</summary>
public sealed class Bs_0062 : GuBeastMonsterBase { }

/// <summary>盘山羊（荒兽·荒兽，6 转，BS_0063）</summary>
public sealed class Bs_0063 : GuBeastMonsterBase { }

/// <summary>巨角羊（荒兽·荒兽，6 转，BS_0064）</summary>
public sealed class Bs_0064 : GuBeastMonsterBase { }

/// <summary>虚兽（荒兽·荒兽，6 转，BS_0065）</summary>
public sealed class Bs_0065 : GuBeastMonsterBase { }

/// <summary>无法羚（荒兽·荒兽，6 转，BS_0066）</summary>
public sealed class Bs_0066 : GuBeastMonsterBase { }

/// <summary>鱼翅狼（荒兽·荒兽，6 转，BS_0067）</summary>
public sealed class Bs_0067 : GuBeastMonsterBase { }

/// <summary>龙鱼（荒兽·荒兽，6 转，BS_0068）</summary>
public sealed class Bs_0068 : GuBeastMonsterBase { }

/// <summary>万里芝马（荒兽·荒兽，6 转，BS_0069）</summary>
public sealed class Bs_0069 : GuBeastMonsterBase { }

/// <summary>苍生水母（荒兽·上古荒兽，7 转，BS_0070）</summary>
public sealed class Bs_0070 : GuBeastMonsterBase { }

/// <summary>飞霜羚（荒兽·上古荒兽，7 转，BS_0071）</summary>
public sealed class Bs_0071 : GuBeastMonsterBase { }

/// <summary>天残犬（荒兽·上古荒兽，7 转，BS_0072）</summary>
public sealed class Bs_0072 : GuBeastMonsterBase { }

/// <summary>潜沙蛛（荒兽·荒兽，6 转，BS_0073）</summary>
public sealed class Bs_0073 : GuBeastMonsterBase { }

/// <summary>石龙（荒兽·上古荒兽，7 转，BS_0074）</summary>
public sealed class Bs_0074 : GuBeastMonsterBase { }

/// <summary>香巫阴雕狼（荒兽·上古荒兽，7 转，BS_0075）</summary>
public sealed class Bs_0075 : GuBeastMonsterBase { }

/// <summary>雷芒巨狼（荒兽·上古荒兽，7 转，BS_0076）</summary>
public sealed class Bs_0076 : GuBeastMonsterBase { }

/// <summary>独眼巨猴（荒兽·荒兽，6 转，BS_0077）</summary>
public sealed class Bs_0077 : GuBeastMonsterBase { }

/// <summary>藏经鼋（荒兽·荒兽，6 转，BS_0078）</summary>
public sealed class Bs_0078 : GuBeastMonsterBase { }

/// <summary>幽冥草（荒兽·荒植，6 转，BS_0079）</summary>
public sealed class Bs_0079 : GuBeastMonsterBase { }

/// <summary>一指流鲨（荒兽·太古荒兽，8 转，BS_0080）</summary>
public sealed class Bs_0080 : GuBeastMonsterBase { }

/// <summary>地壳蜗牛（荒兽·上古荒兽，7 转，BS_0081）</summary>
public sealed class Bs_0081 : GuBeastMonsterBase { }

/// <summary>攀壁魔猿（荒兽·荒兽，6 转，BS_0082）</summary>
public sealed class Bs_0082 : GuBeastMonsterBase { }

/// <summary>地乳通草（荒兽·荒植，6 转，BS_0083）</summary>
public sealed class Bs_0083 : GuBeastMonsterBase { }

/// <summary>赤炎蛇（荒兽·上古荒兽，7 转，BS_0084）</summary>
public sealed class Bs_0084 : GuBeastMonsterBase { }

/// <summary>口蚯（荒兽·上古荒兽，7 转，BS_0085）</summary>
public sealed class Bs_0085 : GuBeastMonsterBase { }

/// <summary>啸月天狼（荒兽·荒兽，6 转，BS_0086）</summary>
public sealed class Bs_0086 : GuBeastMonsterBase { }

/// <summary>凤羽熔岩鳄（荒兽·荒兽，6 转，BS_0087）</summary>
public sealed class Bs_0087 : GuBeastMonsterBase { }

/// <summary>斑虎蜜蜂（荒兽·太古荒兽，8 转，BS_0088）</summary>
public sealed class Bs_0088 : GuBeastMonsterBase { }

/// <summary>云凰（荒兽·太古荒兽，8 转，BS_0089）</summary>
public sealed class Bs_0089 : GuBeastMonsterBase { }

/// <summary>万目大明牛（荒兽·太古荒兽，8 转，BS_0090）</summary>
public sealed class Bs_0090 : GuBeastMonsterBase { }

/// <summary>雪泥鳄（荒兽·上古荒兽，7 转，BS_0091）</summary>
public sealed class Bs_0091 : GuBeastMonsterBase { }

/// <summary>生死鲲鹏（荒兽·太古荒兽，8 转，BS_0092）</summary>
public sealed class Bs_0092 : GuBeastMonsterBase { }

/// <summary>天缘光鹿（荒兽·太古荒兽，8 转，BS_0093）</summary>
public sealed class Bs_0093 : GuBeastMonsterBase { }

/// <summary>泥怪（荒兽·荒兽，6 转，BS_0094）</summary>
public sealed class Bs_0094 : GuBeastMonsterBase { }

/// <summary>云兽（荒兽·上古荒兽，7 转，BS_0095）</summary>
public sealed class Bs_0095 : GuBeastMonsterBase { }

/// <summary>雪怪（荒兽·荒兽，6 转，BS_0096）</summary>
public sealed class Bs_0096 : GuBeastMonsterBase { }

/// <summary>祸空（荒兽·太古荒兽，8 转，BS_0097）</summary>
public sealed class Bs_0097 : GuBeastMonsterBase { }

/// <summary>黑血狼（荒兽·荒兽，6 转，BS_0098）</summary>
public sealed class Bs_0098 : GuBeastMonsterBase { }

/// <summary>吞火猴（荒兽·上古荒兽，7 转，BS_0099）</summary>
public sealed class Bs_0099 : GuBeastMonsterBase { }

/// <summary>千蛇阴嬛树（荒兽·太古荒植，8 转，BS_0100）</summary>
public sealed class Bs_0100 : GuBeastMonsterBase { }

/// <summary>落星犬（荒兽·上古荒兽，7 转，BS_0101）</summary>
public sealed class Bs_0101 : GuBeastMonsterBase { }

/// <summary>无影马（荒兽·荒兽，6 转，BS_0102）</summary>
public sealed class Bs_0102 : GuBeastMonsterBase { }

/// <summary>合鸣鹰（荒兽·上古荒兽，7 转，BS_0103）</summary>
public sealed class Bs_0103 : GuBeastMonsterBase { }

/// <summary>敌鹰（荒兽·上古荒兽，7 转，BS_0104）</summary>
public sealed class Bs_0104 : GuBeastMonsterBase { }

/// <summary>绝眉鹰（荒兽·上古荒兽，7 转，BS_0105）</summary>
public sealed class Bs_0105 : GuBeastMonsterBase { }

/// <summary>影鹰（荒兽·上古荒兽，7 转，BS_0106）</summary>
public sealed class Bs_0106 : GuBeastMonsterBase { }

/// <summary>吞鲸鹰（荒兽·上古荒兽，7 转，BS_0107）</summary>
public sealed class Bs_0107 : GuBeastMonsterBase { }

/// <summary>春晓翠鹂（荒兽·荒兽，6 转，BS_0108）</summary>
public sealed class Bs_0108 : GuBeastMonsterBase { }

/// <summary>巨祸焚木（荒兽·上古荒植，7 转，BS_0109）</summary>
public sealed class Bs_0109 : GuBeastMonsterBase { }

/// <summary>上极天鹰（荒兽·太古荒兽，8 转，BS_0110）</summary>
public sealed class Bs_0110 : GuBeastMonsterBase { }

/// <summary>年兽（荒兽·太古荒兽，8 转，BS_0111）</summary>
public sealed class Bs_0111 : GuBeastMonsterBase { }

/// <summary>金白虎（荒兽·荒兽，6 转，BS_0112）</summary>
public sealed class Bs_0112 : GuBeastMonsterBase { }

/// <summary>鹰犬（荒兽·上古荒兽，7 转，BS_0113）</summary>
public sealed class Bs_0113 : GuBeastMonsterBase { }

/// <summary>藏娇蚌（荒兽·上古荒兽，7 转，BS_0114）</summary>
public sealed class Bs_0114 : GuBeastMonsterBase { }

/// <summary>吞天犬（荒兽·太古荒兽，8 转，BS_0115）</summary>
public sealed class Bs_0115 : GuBeastMonsterBase { }

/// <summary>树蟒（荒兽·荒兽，6 转，BS_0116）</summary>
public sealed class Bs_0116 : GuBeastMonsterBase { }

/// <summary>天龙（荒兽·上古荒兽，7 转，BS_0117）</summary>
public sealed class Bs_0117 : GuBeastMonsterBase { }

/// <summary>雪柳（荒兽·荒植，6 转，BS_0118）</summary>
public sealed class Bs_0118 : GuBeastMonsterBase { }

/// <summary>灵蛇（荒兽·上古荒兽，7 转，BS_0119）</summary>
public sealed class Bs_0119 : GuBeastMonsterBase { }

/// <summary>剑蛟（荒兽·荒兽，6 转，BS_0120）</summary>
public sealed class Bs_0120 : GuBeastMonsterBase { }

/// <summary>骨甲犬（荒兽·荒兽，6 转，BS_0121）</summary>
public sealed class Bs_0121 : GuBeastMonsterBase { }

/// <summary>铁皮巨蜥（荒兽·荒兽，6 转，BS_0122）</summary>
public sealed class Bs_0122 : GuBeastMonsterBase { }

/// <summary>角神龟（荒兽·上古荒兽，7 转，BS_0123）</summary>
public sealed class Bs_0123 : GuBeastMonsterBase { }

/// <summary>静音珊瑚群（荒兽·上古荒植，7 转，BS_0124）</summary>
public sealed class Bs_0124 : GuBeastMonsterBase { }

/// <summary>白信蓝羽鸥（荒兽·荒兽，6 转，BS_0125）</summary>
public sealed class Bs_0125 : GuBeastMonsterBase { }

/// <summary>乌毒蛇（荒兽·荒兽，6 转，BS_0126）</summary>
public sealed class Bs_0126 : GuBeastMonsterBase { }

/// <summary>熊蚊（荒兽·荒兽，6 转，BS_0127）</summary>
public sealed class Bs_0127 : GuBeastMonsterBase { }

/// <summary>夜天狼（荒兽·太古荒兽，8 转，BS_0128）</summary>
public sealed class Bs_0128 : GuBeastMonsterBase { }

/// <summary>龙鳄（荒兽·太古荒兽，8 转，BS_0129）</summary>
public sealed class Bs_0129 : GuBeastMonsterBase { }

/// <summary>鬼灵狐（荒兽·荒兽，6 转，BS_0130）</summary>
public sealed class Bs_0130 : GuBeastMonsterBase { }

/// <summary>水南无（荒兽·太古荒兽，8 转，BS_0131）</summary>
public sealed class Bs_0131 : GuBeastMonsterBase { }

/// <summary>梦魇魔驹（荒兽·荒兽，6 转，BS_0132）</summary>
public sealed class Bs_0132 : GuBeastMonsterBase { }

/// <summary>狗尾续命貂（荒兽·太古荒兽，8 转，BS_0133）</summary>
public sealed class Bs_0133 : GuBeastMonsterBase { }

/// <summary>蓝鳞海龙（荒兽·上古荒兽，7 转，BS_0134）</summary>
public sealed class Bs_0134 : GuBeastMonsterBase { }

/// <summary>光照菌（荒兽·荒植，6 转，BS_0135）</summary>
public sealed class Bs_0135 : GuBeastMonsterBase { }

/// <summary>六重楼水象（荒兽·荒兽，6 转，BS_0136）</summary>
public sealed class Bs_0136 : GuBeastMonsterBase { }

/// <summary>王母蟾（荒兽·上古荒兽，7 转，BS_0137）</summary>
public sealed class Bs_0137 : GuBeastMonsterBase { }

/// <summary>卜卦龟（荒兽·上古荒兽，7 转，BS_0138）</summary>
public sealed class Bs_0138 : GuBeastMonsterBase { }

/// <summary>孽龙（帝藏生）（荒兽·太古荒兽，8 转，BS_0139）</summary>
public sealed class Bs_0139 : GuBeastMonsterBase { }

/// <summary>挂果麋鹿（荒兽·荒兽，6 转，BS_0140）</summary>
public sealed class Bs_0140 : GuBeastMonsterBase { }

/// <summary>山螺母（荒兽·太古荒兽，8 转，BS_0141）</summary>
public sealed class Bs_0141 : GuBeastMonsterBase { }

/// <summary>佐夜灰（荒兽·太古荒兽，8 转，BS_0142）</summary>
public sealed class Bs_0142 : GuBeastMonsterBase { }

/// <summary>佑天光（荒兽·太古荒兽，8 转，BS_0143）</summary>
public sealed class Bs_0143 : GuBeastMonsterBase { }

/// <summary>血兽（荒兽·荒兽，6 转，BS_0144）</summary>
public sealed class Bs_0144 : GuBeastMonsterBase { }

/// <summary>混天鹰（荒兽·太古荒兽，8 转，BS_0145）</summary>
public sealed class Bs_0145 : GuBeastMonsterBase { }

/// <summary>追虹鹰（荒兽·荒兽，6 转，BS_0146）</summary>
public sealed class Bs_0146 : GuBeastMonsterBase { }

/// <summary>影怪（荒兽·上古荒兽，7 转，BS_0147）</summary>
public sealed class Bs_0147 : GuBeastMonsterBase { }

/// <summary>地气蝠驼（荒兽·太古荒兽，8 转，BS_0148）</summary>
public sealed class Bs_0148 : GuBeastMonsterBase { }

/// <summary>日月鲲鹏（荒兽·太古荒兽，8 转，BS_0149）</summary>
public sealed class Bs_0149 : GuBeastMonsterBase { }

/// <summary>青爪鬼翼狮（荒兽·太古荒兽，8 转，BS_0150）</summary>
public sealed class Bs_0150 : GuBeastMonsterBase { }

/// <summary>阴织蛛（荒兽·太古荒兽，8 转，BS_0151）</summary>
public sealed class Bs_0151 : GuBeastMonsterBase { }

/// <summary>龙象（荒兽·荒兽，6 转，BS_0152）</summary>
public sealed class Bs_0152 : GuBeastMonsterBase { }

/// <summary>万首盘龙（荒兽·太古荒兽，8 转，BS_0153）</summary>
public sealed class Bs_0153 : GuBeastMonsterBase { }

/// <summary>魂兽（荒兽·荒兽，6 转，BS_0154）</summary>
public sealed class Bs_0154 : GuBeastMonsterBase { }

/// <summary>白鹤（荒兽·上古荒兽，7 转，BS_0155）</summary>
public sealed class Bs_0155 : GuBeastMonsterBase { }

/// <summary>圆周蝎（荒兽·太古荒兽，8 转，BS_0156）</summary>
public sealed class Bs_0156 : GuBeastMonsterBase { }

/// <summary>魂兽（青仇）（荒兽·太古荒兽，8 转，BS_0157）</summary>
public sealed class Bs_0157 : GuBeastMonsterBase { }

/// <summary>定真树（荒兽·太古荒植，8 转，BS_0158）</summary>
public sealed class Bs_0158 : GuBeastMonsterBase { }

/// <summary>刺神猬（荒兽·太古荒兽，8 转，BS_0159）</summary>
public sealed class Bs_0159 : GuBeastMonsterBase { }

/// <summary>云狸（荒兽·荒兽，6 转，BS_0160）</summary>
public sealed class Bs_0160 : GuBeastMonsterBase { }

/// <summary>云气根（荒兽·荒植，6 转，BS_0161）</summary>
public sealed class Bs_0161 : GuBeastMonsterBase { }

/// <summary>白毛参（荒兽·荒植，6 转，BS_0162）</summary>
public sealed class Bs_0162 : GuBeastMonsterBase { }

/// <summary>枪尖竹（荒兽·荒植，6 转，BS_0163）</summary>
public sealed class Bs_0163 : GuBeastMonsterBase { }

/// <summary>火凤凰（荒兽·上古荒兽，7 转，BS_0164）</summary>
public sealed class Bs_0164 : GuBeastMonsterBase { }

/// <summary>八耳猴（荒兽·太古荒兽，8 转，BS_0165）</summary>
public sealed class Bs_0165 : GuBeastMonsterBase { }

/// <summary>苍蓝龙鲸（荒兽·太古荒兽，8 转，BS_0166）</summary>
public sealed class Bs_0166 : GuBeastMonsterBase { }

/// <summary>雷凰（荒兽·太古荒兽，8 转，BS_0167）</summary>
public sealed class Bs_0167 : GuBeastMonsterBase { }

/// <summary>水怪（荒兽·荒兽，6 转，BS_0168）</summary>
public sealed class Bs_0168 : GuBeastMonsterBase { }

/// <summary>巨音贝（荒兽·荒兽，6 转，BS_0169）</summary>
public sealed class Bs_0169 : GuBeastMonsterBase { }

/// <summary>太泽花（荒兽·荒植，6 转，BS_0170）</summary>
public sealed class Bs_0170 : GuBeastMonsterBase { }

/// <summary>眨眼鸟（荒兽·荒兽，6 转，BS_0171）</summary>
public sealed class Bs_0171 : GuBeastMonsterBase { }

/// <summary>银白巨鹰（荒兽·上古荒兽，7 转，BS_0172）</summary>
public sealed class Bs_0172 : GuBeastMonsterBase { }

/// <summary>流欢海马（荒兽·荒兽，6 转，BS_0173）</summary>
public sealed class Bs_0173 : GuBeastMonsterBase { }

/// <summary>星海螺（荒兽·太古荒兽，8 转，BS_0174）</summary>
public sealed class Bs_0174 : GuBeastMonsterBase { }

/// <summary>山龟（荒兽·荒兽，6 转，BS_0175）</summary>
public sealed class Bs_0175 : GuBeastMonsterBase { }

/// <summary>湮圣木（荒兽·太古荒植，8 转，BS_0176）</summary>
public sealed class Bs_0176 : GuBeastMonsterBase { }

/// <summary>火浆鸟（荒兽·上古荒兽，7 转，BS_0177）</summary>
public sealed class Bs_0177 : GuBeastMonsterBase { }

/// <summary>太玄冰芒萝卜（荒兽·太古荒植，8 转，BS_0178）</summary>
public sealed class Bs_0178 : GuBeastMonsterBase { }

/// <summary>煞狴（九十五）（荒兽·太古荒兽，8 转，BS_0179）</summary>
public sealed class Bs_0179 : GuBeastMonsterBase { }

/// <summary>青玉鹤（阮丹）（荒兽·太古荒兽，8 转，BS_0180）</summary>
public sealed class Bs_0180 : GuBeastMonsterBase { }

/// <summary>苍天藤（苍玄子）（荒兽·荒兽，6 转，BS_0181）</summary>
public sealed class Bs_0181 : GuBeastMonsterBase { }

/// <summary>钻头鳖（荒兽·上古荒兽，7 转，BS_0182）</summary>
public sealed class Bs_0182 : GuBeastMonsterBase { }

/// <summary>寒蛟（荒兽·太古荒兽，8 转，BS_0183）</summary>
public sealed class Bs_0183 : GuBeastMonsterBase { }

/// <summary>针灸树（荒兽·上古荒植，7 转，BS_0184）</summary>
public sealed class Bs_0184 : GuBeastMonsterBase { }

/// <summary>水蜘蛛（荒兽·太古荒兽，8 转，BS_0185）</summary>
public sealed class Bs_0185 : GuBeastMonsterBase { }

/// <summary>金山牛（荒兽·荒兽，6 转，BS_0186）</summary>
public sealed class Bs_0186 : GuBeastMonsterBase { }

/// <summary>箭尾雕（荒兽·荒兽，6 转，BS_0187）</summary>
public sealed class Bs_0187 : GuBeastMonsterBase { }

/// <summary>白蛟草（荒兽·太古荒植，8 转，BS_0188）</summary>
public sealed class Bs_0188 : GuBeastMonsterBase { }

/// <summary>镇海紫檀木（荒兽·太古荒植，8 转，BS_0189）</summary>
public sealed class Bs_0189 : GuBeastMonsterBase { }

/// <summary>黄泥鳄鱼（荒兽·荒兽，6 转，BS_0190）</summary>
public sealed class Bs_0190 : GuBeastMonsterBase { }

/// <summary>尸皇鸟（荒兽·太古荒兽，8 转，BS_0191）</summary>
public sealed class Bs_0191 : GuBeastMonsterBase { }

/// <summary>虎王鲵（荒兽·荒兽，6 转，BS_0192）</summary>
public sealed class Bs_0192 : GuBeastMonsterBase { }

/// <summary>珊瑚海马（荒兽·荒兽，6 转，BS_0193）</summary>
public sealed class Bs_0193 : GuBeastMonsterBase { }

/// <summary>黄陀蜂（荒兽·荒兽，6 转，BS_0194）</summary>
public sealed class Bs_0194 : GuBeastMonsterBase { }

/// <summary>赤线蚯（荒兽·荒兽，6 转，BS_0195）</summary>
public sealed class Bs_0195 : GuBeastMonsterBase { }

/// <summary>宝蓝狸（荒兽·太古荒兽，8 转，BS_0196）</summary>
public sealed class Bs_0196 : GuBeastMonsterBase { }

/// <summary>落星棒子树（荒兽·太古荒植，8 转，BS_0197）</summary>
public sealed class Bs_0197 : GuBeastMonsterBase { }

/// <summary>玉像混白犬（荒兽·上古荒兽，7 转，BS_0198）</summary>
public sealed class Bs_0198 : GuBeastMonsterBase { }

/// <summary>一气鹤（荒兽·荒兽，6 转，BS_0199）</summary>
public sealed class Bs_0199 : GuBeastMonsterBase { }

/// <summary>气怪（荒兽·太古荒兽，8 转，BS_0200）</summary>
public sealed class Bs_0200 : GuBeastMonsterBase { }

/// <summary>沙怪（荒兽·太古荒兽，8 转，BS_0201）</summary>
public sealed class Bs_0201 : GuBeastMonsterBase { }

/// <summary>黑蝠（荒兽·太古荒兽，8 转，BS_0202）</summary>
public sealed class Bs_0202 : GuBeastMonsterBase { }

/// <summary>魂兽（七七玄魂鸟）（荒兽·太古荒兽，8 转，BS_0203）</summary>
public sealed class Bs_0203 : GuBeastMonsterBase { }

/// <summary>跳跳猪（荒兽·荒兽，6 转，BS_0204）</summary>
public sealed class Bs_0204 : GuBeastMonsterBase { }

/// <summary>豪豨（荒兽·太古荒兽，8 转，BS_0205）</summary>
public sealed class Bs_0205 : GuBeastMonsterBase { }

/// <summary>打滚猫（荒兽·上古荒兽，7 转，BS_0206）</summary>
public sealed class Bs_0206 : GuBeastMonsterBase { }

/// <summary>贪食太魔蛙（荒兽·太古荒兽，8 转，BS_0207）</summary>
public sealed class Bs_0207 : GuBeastMonsterBase { }

/// <summary>独角狍子（荒兽·上古荒兽，7 转，BS_0208）</summary>
public sealed class Bs_0208 : GuBeastMonsterBase { }

/// <summary>蛇鼠（荒兽·上古荒兽，7 转，BS_0209）</summary>
public sealed class Bs_0209 : GuBeastMonsterBase { }

/// <summary>龙角草（荒兽·太古荒植，8 转，BS_0210）</summary>
public sealed class Bs_0210 : GuBeastMonsterBase { }

/// <summary>麻辣鸭（荒兽·上古荒兽，7 转，BS_0211）</summary>
public sealed class Bs_0211 : GuBeastMonsterBase { }

/// <summary>金钢地鼠（荒兽·太古荒兽，8 转，BS_0212）</summary>
public sealed class Bs_0212 : GuBeastMonsterBase { }

/// <summary>沉鱼（荒兽·太古荒兽，8 转，BS_0213）</summary>
public sealed class Bs_0213 : GuBeastMonsterBase { }

/// <summary>长驱风隼（荒兽·太古荒兽，8 转，BS_0214）</summary>
public sealed class Bs_0214 : GuBeastMonsterBase { }

/// <summary>脑袋瓜（荒兽·仙植，6 转，BS_0215）</summary>
public sealed class Bs_0215 : GuBeastMonsterBase { }

/// <summary>混元一气子（荒兽·太古荒兽，8 转，BS_0216）</summary>
public sealed class Bs_0216 : GuBeastMonsterBase { }

/// <summary>星兽（荒兽·太古荒兽，8 转，BS_0217）</summary>
public sealed class Bs_0217 : GuBeastMonsterBase { }

/// <summary>惊年兽（荒兽·太古荒兽，8 转，BS_0218）</summary>
public sealed class Bs_0218 : GuBeastMonsterBase { }

/// <summary>魂音枯花木（荒兽·太古荒植，8 转，BS_0219）</summary>
public sealed class Bs_0219 : GuBeastMonsterBase { }

/// <summary>八荒剑叶树（荒兽·太古荒植，8 转，BS_0220）</summary>
public sealed class Bs_0220 : GuBeastMonsterBase { }

/// <summary>白鳞蛇（荒兽·上古荒兽，7 转，BS_0221）</summary>
public sealed class Bs_0221 : GuBeastMonsterBase { }

/// <summary>玄玉蛇（荒兽·太古荒兽，8 转，BS_0222）</summary>
public sealed class Bs_0222 : GuBeastMonsterBase { }

/// <summary>细节介绍：（荒兽·荒兽，6 转，BS_0223）</summary>
public sealed class Bs_0223 : GuBeastMonsterBase { }

/// <summary>细节介绍：（荒兽·荒兽，6 转，BS_0224）</summary>
public sealed class Bs_0224 : GuBeastMonsterBase { }

/// <summary>细节介绍：（荒兽·荒兽，6 转，BS_0225）</summary>
public sealed class Bs_0225 : GuBeastMonsterBase { }

/// <summary>细节介绍：（荒兽·荒兽，6 转，BS_0226）</summary>
public sealed class Bs_0226 : GuBeastMonsterBase { }

/// <summary>细节介绍：（荒兽·荒兽，6 转，BS_0227）</summary>
public sealed class Bs_0227 : GuBeastMonsterBase { }

/// <summary>细节介绍：（荒兽·荒兽，6 转，BS_0228）</summary>
public sealed class Bs_0228 : GuBeastMonsterBase { }

/// <summary>青矛竹（奇植异兽·千兽王，3 转，BS_0229）</summary>
public sealed class Bs_0229 : GuBeastMonsterBase { }

/// <summary>彩雀鹦鹉（奇植异兽·千兽王，3 转，BS_0230）</summary>
public sealed class Bs_0230 : GuBeastMonsterBase { }

/// <summary>雷冠头狼（奇植异兽·万兽王，4 转，BS_0231）</summary>
public sealed class Bs_0231 : GuBeastMonsterBase { }

/// <summary>黑皮肥甲虫（奇植异兽·万兽王，4 转，BS_0232）</summary>
public sealed class Bs_0232 : GuBeastMonsterBase { }

/// <summary>驼鸡（奇植异兽·万兽王，4 转，BS_0233）</summary>
public sealed class Bs_0233 : GuBeastMonsterBase { }

/// <summary>山地大蜘蛛（奇植异兽·万兽王，4 转，BS_0234）</summary>
public sealed class Bs_0234 : GuBeastMonsterBase { }

/// <summary>翼蛇（奇植异兽·万兽王，4 转，BS_0235）</summary>
public sealed class Bs_0235 : GuBeastMonsterBase { }

/// <summary>幽血蝙蝠（奇植异兽·万兽王，4 转，BS_0236）</summary>
public sealed class Bs_0236 : GuBeastMonsterBase { }

/// <summary>檀香蟋蟀（奇植异兽·万兽王，4 转，BS_0237）</summary>
public sealed class Bs_0237 : GuBeastMonsterBase { }

/// <summary>玉眼石猴（奇植异兽·万兽王，4 转，BS_0238）</summary>
public sealed class Bs_0238 : GuBeastMonsterBase { }

/// <summary>龟背老猿（奇植异兽·万兽王，4 转，BS_0239）</summary>
public sealed class Bs_0239 : GuBeastMonsterBase { }

/// <summary>电狼（奇植异兽·万兽王，4 转，BS_0240）</summary>
public sealed class Bs_0240 : GuBeastMonsterBase { }

/// <summary>黄金蜂（奇植异兽·万兽王，4 转，BS_0241）</summary>
public sealed class Bs_0241 : GuBeastMonsterBase { }

/// <summary>苦贝（奇植异兽·万兽王，4 转，BS_0242）</summary>
public sealed class Bs_0242 : GuBeastMonsterBase { }

/// <summary>豪电狼（奇植异兽·百兽王，2 转，BS_0243）</summary>
public sealed class Bs_0243 : GuBeastMonsterBase { }

/// <summary>狂电狼（奇植异兽·千兽王，3 转，BS_0244）</summary>
public sealed class Bs_0244 : GuBeastMonsterBase { }

/// <summary>狡电狈（奇植异兽·万兽王，4 转，BS_0245）</summary>
public sealed class Bs_0245 : GuBeastMonsterBase { }

/// <summary>铁喙飞鹤（奇植异兽·万兽王，4 转，BS_0246）</summary>
public sealed class Bs_0246 : GuBeastMonsterBase { }

/// <summary>梭箭鱼（奇植异兽·万兽王，4 转，BS_0247）</summary>
public sealed class Bs_0247 : GuBeastMonsterBase { }

/// <summary>六足鳄（奇植异兽·百兽王，2 转，BS_0248）</summary>
public sealed class Bs_0248 : GuBeastMonsterBase { }

/// <summary>捕兽树（奇植异兽·百兽王，2 转，BS_0249）</summary>
public sealed class Bs_0249 : GuBeastMonsterBase { }

/// <summary>熔岩鳄（奇植异兽·千兽王，3 转，BS_0250）</summary>
public sealed class Bs_0250 : GuBeastMonsterBase { }

/// <summary>轩辕神鸡（奇植异兽·万兽王，4 转，BS_0251）</summary>
public sealed class Bs_0251 : GuBeastMonsterBase { }

/// <summary>毒粉飞蛾（奇植异兽·万兽王，4 转，BS_0252）</summary>
public sealed class Bs_0252 : GuBeastMonsterBase { }

/// <summary>狂针蜂（奇植异兽·万兽王，4 转，BS_0253）</summary>
public sealed class Bs_0253 : GuBeastMonsterBase { }

/// <summary>双头山猪（奇植异兽·百兽王，2 转，BS_0254）</summary>
public sealed class Bs_0254 : GuBeastMonsterBase { }

/// <summary>草裙猴（奇植异兽·百兽王，2 转，BS_0255）</summary>
public sealed class Bs_0255 : GuBeastMonsterBase { }

/// <summary>气钢猪（奇植异兽·百兽王，2 转，BS_0256）</summary>
public sealed class Bs_0256 : GuBeastMonsterBase { }

/// <summary>地角犀（奇植异兽·百兽王，2 转，BS_0257）</summary>
public sealed class Bs_0257 : GuBeastMonsterBase { }

/// <summary>灰骨驼鸡（奇植异兽·百兽王，2 转，BS_0258）</summary>
public sealed class Bs_0258 : GuBeastMonsterBase { }

/// <summary>布兜熊（奇植异兽·百兽王，2 转，BS_0259）</summary>
public sealed class Bs_0259 : GuBeastMonsterBase { }

/// <summary>黑羽蟒（奇植异兽·百兽王，2 转，BS_0260）</summary>
public sealed class Bs_0260 : GuBeastMonsterBase { }

/// <summary>幽豹（奇植异兽·千兽王，3 转，BS_0261）</summary>
public sealed class Bs_0261 : GuBeastMonsterBase { }

/// <summary>匪猴（奇植异兽·千兽王，3 转，BS_0262）</summary>
public sealed class Bs_0262 : GuBeastMonsterBase { }

/// <summary>苍狼（奇植异兽·千兽王，3 转，BS_0263）</summary>
public sealed class Bs_0263 : GuBeastMonsterBase { }

/// <summary>雪狼（奇植异兽·千兽王，3 转，BS_0264）</summary>
public sealed class Bs_0264 : GuBeastMonsterBase { }

/// <summary>双头狼（奇植异兽·千兽王，3 转，BS_0265）</summary>
public sealed class Bs_0265 : GuBeastMonsterBase { }

/// <summary>血牙狈（奇植异兽·千兽王，3 转，BS_0266）</summary>
public sealed class Bs_0266 : GuBeastMonsterBase { }

/// <summary>彪（奇植异兽·千兽王，3 转，BS_0267）</summary>
public sealed class Bs_0267 : GuBeastMonsterBase { }

/// <summary>冷翡枭猫（奇植异兽·千兽王，3 转，BS_0268）</summary>
public sealed class Bs_0268 : GuBeastMonsterBase { }

/// <summary>白羽飞象（奇植异兽·千兽王，3 转，BS_0269）</summary>
public sealed class Bs_0269 : GuBeastMonsterBase { }

/// <summary>背囊蛤蟆（奇植异兽·千兽王，3 转，BS_0270）</summary>
public sealed class Bs_0270 : GuBeastMonsterBase { }

/// <summary>鳄象（奇植异兽·千兽王，3 转，BS_0271）</summary>
public sealed class Bs_0271 : GuBeastMonsterBase { }

/// <summary>僵尸（奇植异兽·千兽王，3 转，BS_0272）</summary>
public sealed class Bs_0272 : GuBeastMonsterBase { }

/// <summary>黑岩熊（奇植异兽·千兽王，3 转，BS_0273）</summary>
public sealed class Bs_0273 : GuBeastMonsterBase { }

/// <summary>铁冠鹿（奇植异兽·千兽王，3 转，BS_0274）</summary>
public sealed class Bs_0274 : GuBeastMonsterBase { }

/// <summary>飞天蓝鲸（奇植异兽·千兽王，3 转，BS_0275）</summary>
public sealed class Bs_0275 : GuBeastMonsterBase { }

/// <summary>钢针猪（奇植异兽·千兽王，3 转，BS_0276）</summary>
public sealed class Bs_0276 : GuBeastMonsterBase { }

/// <summary>龙象（奇植异兽·万兽王，4 转，BS_0277）</summary>
public sealed class Bs_0277 : GuBeastMonsterBase { }

/// <summary>丹火鹤（奇植异兽·万兽王，4 转，BS_0278）</summary>
public sealed class Bs_0278 : GuBeastMonsterBase { }

/// <summary>凤尾鹤（奇植异兽·万兽王，4 转，BS_0279）</summary>
public sealed class Bs_0279 : GuBeastMonsterBase { }

/// <summary>幻电鹤（奇植异兽·万兽王，4 转，BS_0280）</summary>
public sealed class Bs_0280 : GuBeastMonsterBase { }

/// <summary>菊花秋田犬（奇植异兽·万兽王，4 转，BS_0281）</summary>
public sealed class Bs_0281 : GuBeastMonsterBase { }

/// <summary>电文狗（奇植异兽·百兽王，2 转，BS_0282）</summary>
public sealed class Bs_0282 : GuBeastMonsterBase { }

/// <summary>刺猬犬（奇植异兽·百兽王，2 转，BS_0283）</summary>
public sealed class Bs_0283 : GuBeastMonsterBase { }

/// <summary>铁甲犬（奇植异兽·百兽王，2 转，BS_0284）</summary>
public sealed class Bs_0284 : GuBeastMonsterBase { }

/// <summary>阴犬（奇植异兽·百兽王，2 转，BS_0285）</summary>
public sealed class Bs_0285 : GuBeastMonsterBase { }

/// <summary>碧眼犬（奇植异兽·百兽王，2 转，BS_0286）</summary>
public sealed class Bs_0286 : GuBeastMonsterBase { }

/// <summary>腐尸犬（奇植异兽·百兽王，2 转，BS_0287）</summary>
public sealed class Bs_0287 : GuBeastMonsterBase { }

/// <summary>雷猪（奇植异兽·万兽王，4 转，BS_0288）</summary>
public sealed class Bs_0288 : GuBeastMonsterBase { }

/// <summary>昆仑牛（奇植异兽·万兽王，4 转，BS_0289）</summary>
public sealed class Bs_0289 : GuBeastMonsterBase { }

/// <summary>岩鳄（奇植异兽·万兽王，4 转，BS_0290）</summary>
public sealed class Bs_0290 : GuBeastMonsterBase { }

/// <summary>食尸犬（奇植异兽·万兽王，4 转，BS_0291）</summary>
public sealed class Bs_0291 : GuBeastMonsterBase { }

/// <summary>重泰犬（奇植异兽·万兽王，4 转，BS_0292）</summary>
public sealed class Bs_0292 : GuBeastMonsterBase { }

/// <summary>青华犬（奇植异兽·万兽王，4 转，BS_0293）</summary>
public sealed class Bs_0293 : GuBeastMonsterBase { }

/// <summary>烟嵩犬（奇植异兽·万兽王，4 转，BS_0294）</summary>
public sealed class Bs_0294 : GuBeastMonsterBase { }

/// <summary>恒光犬（奇植异兽·万兽王，4 转，BS_0295）</summary>
public sealed class Bs_0295 : GuBeastMonsterBase { }

/// <summary>星衡犬（奇植异兽·万兽王，4 转，BS_0296）</summary>
public sealed class Bs_0296 : GuBeastMonsterBase { }

/// <summary>狮獒（奇植异兽·万兽王，4 转，BS_0297）</summary>
public sealed class Bs_0297 : GuBeastMonsterBase { }

/// <summary>霸黄（奇植异兽·兽皇，5 转，BS_0298）</summary>
public sealed class Bs_0298 : GuBeastMonsterBase { }

/// <summary>嘤鸣（奇植异兽·兽皇，5 转，BS_0299）</summary>
public sealed class Bs_0299 : GuBeastMonsterBase { }

/// <summary>红狐（奇植异兽·兽皇，5 转，BS_0300）</summary>
public sealed class Bs_0300 : GuBeastMonsterBase { }

/// <summary>金狐（奇植异兽·兽皇，5 转，BS_0301）</summary>
public sealed class Bs_0301 : GuBeastMonsterBase { }

/// <summary>云狐（奇植异兽·兽皇，5 转，BS_0302）</summary>
public sealed class Bs_0302 : GuBeastMonsterBase { }

/// <summary>风狐（奇植异兽·兽皇，5 转，BS_0303）</summary>
public sealed class Bs_0303 : GuBeastMonsterBase { }

/// <summary>秋水狐（奇植异兽·兽皇，5 转，BS_0304）</summary>
public sealed class Bs_0304 : GuBeastMonsterBase { }

/// <summary>流光狐（奇植异兽·兽皇，5 转，BS_0305）</summary>
public sealed class Bs_0305 : GuBeastMonsterBase { }

/// <summary>黑丝草（奇植异兽·兽皇，5 转，BS_0306）</summary>
public sealed class Bs_0306 : GuBeastMonsterBase { }

/// <summary>毒须狼（奇植异兽·百兽王，2 转，BS_0307）</summary>
public sealed class Bs_0307 : GuBeastMonsterBase { }

/// <summary>云雀（奇植异兽·百兽王，2 转，BS_0308）</summary>
public sealed class Bs_0308 : GuBeastMonsterBase { }

/// <summary>大胃马（奇植异兽·百兽王，2 转，BS_0309）</summary>
public sealed class Bs_0309 : GuBeastMonsterBase { }

/// <summary>鬼脸葵（奇植异兽·百兽王，2 转，BS_0310）</summary>
public sealed class Bs_0310 : GuBeastMonsterBase { }

/// <summary>地刺鼠（奇植异兽·百兽王，2 转，BS_0311）</summary>
public sealed class Bs_0311 : GuBeastMonsterBase { }

/// <summary>铁蹄马（奇植异兽·百兽王，2 转，BS_0312）</summary>
public sealed class Bs_0312 : GuBeastMonsterBase { }

/// <summary>影鸦（奇植异兽·百兽王，2 转，BS_0313）</summary>
public sealed class Bs_0313 : GuBeastMonsterBase { }

/// <summary>雪柳（奇植异兽·百兽王，2 转，BS_0314）</summary>
public sealed class Bs_0314 : GuBeastMonsterBase { }

/// <summary>烈风马（奇植异兽·百兽王，2 转，BS_0315）</summary>
public sealed class Bs_0315 : GuBeastMonsterBase { }

/// <summary>驼狼（奇植异兽·百兽王，2 转，BS_0316）</summary>
public sealed class Bs_0316 : GuBeastMonsterBase { }

/// <summary>厚背狼（奇植异兽·百兽王，2 转，BS_0317）</summary>
public sealed class Bs_0317 : GuBeastMonsterBase { }

/// <summary>水狼（奇植异兽·万兽王，4 转，BS_0318）</summary>
public sealed class Bs_0318 : GuBeastMonsterBase { }

/// <summary>风狼（奇植异兽·万兽王，4 转，BS_0319）</summary>
public sealed class Bs_0319 : GuBeastMonsterBase { }

/// <summary>熔岩蝙蝠（奇植异兽·万兽王，4 转，BS_0320）</summary>
public sealed class Bs_0320 : GuBeastMonsterBase { }

/// <summary>龟背狼（奇植异兽·万兽王，4 转，BS_0321）</summary>
public sealed class Bs_0321 : GuBeastMonsterBase { }

/// <summary>白眼狼（奇植异兽·万兽王，4 转，BS_0322）</summary>
public sealed class Bs_0322 : GuBeastMonsterBase { }

/// <summary>夜狼（奇植异兽·兽皇，5 转，BS_0323）</summary>
public sealed class Bs_0323 : GuBeastMonsterBase { }

/// <summary>铁壳花（奇植异兽·兽皇，5 转，BS_0324）</summary>
public sealed class Bs_0324 : GuBeastMonsterBase { }

/// <summary>花粉兔（奇植异兽·兽皇，5 转，BS_0325）</summary>
public sealed class Bs_0325 : GuBeastMonsterBase { }

/// <summary>三角犀（奇植异兽·兽皇，5 转，BS_0326）</summary>
public sealed class Bs_0326 : GuBeastMonsterBase { }

/// <summary>龙鱼（奇植异兽·兽皇，5 转，BS_0327）</summary>
public sealed class Bs_0327 : GuBeastMonsterBase { }

/// <summary>断崖草（奇植异兽·兽皇，5 转，BS_0328）</summary>
public sealed class Bs_0328 : GuBeastMonsterBase { }

/// <summary>马蹄树（奇植异兽·兽皇，5 转，BS_0329）</summary>
public sealed class Bs_0329 : GuBeastMonsterBase { }

/// <summary>愧梅子（奇植异兽·兽皇，5 转，BS_0330）</summary>
public sealed class Bs_0330 : GuBeastMonsterBase { }

/// <summary>秋声草（奇植异兽·兽皇，5 转，BS_0331）</summary>
public sealed class Bs_0331 : GuBeastMonsterBase { }

/// <summary>星萤虫（奇植异兽·兽皇，5 转，BS_0332）</summary>
public sealed class Bs_0332 : GuBeastMonsterBase { }

/// <summary>星屑草（奇植异兽·兽皇，5 转，BS_0333）</summary>
public sealed class Bs_0333 : GuBeastMonsterBase { }

/// <summary>血狼（奇植异兽·兽皇，5 转，BS_0334）</summary>
public sealed class Bs_0334 : GuBeastMonsterBase { }

/// <summary>丝绸狼（奇植异兽·兽皇，5 转，BS_0335）</summary>
public sealed class Bs_0335 : GuBeastMonsterBase { }

/// <summary>珍珠狼（奇植异兽·兽皇，5 转，BS_0336）</summary>
public sealed class Bs_0336 : GuBeastMonsterBase { }

/// <summary>沙狼（奇植异兽·兽皇，5 转，BS_0337）</summary>
public sealed class Bs_0337 : GuBeastMonsterBase { }

/// <summary>土豪狼（奇植异兽·兽皇，5 转，BS_0338）</summary>
public sealed class Bs_0338 : GuBeastMonsterBase { }

/// <summary>墨水狼（奇植异兽·兽皇，5 转，BS_0339）</summary>
public sealed class Bs_0339 : GuBeastMonsterBase { }

/// <summary>贪狼（奇植异兽·兽皇，5 转，BS_0340）</summary>
public sealed class Bs_0340 : GuBeastMonsterBase { }

/// <summary>红狼（奇植异兽·兽皇，5 转，BS_0341）</summary>
public sealed class Bs_0341 : GuBeastMonsterBase { }

/// <summary>金背狼（奇植异兽·兽皇，5 转，BS_0342）</summary>
public sealed class Bs_0342 : GuBeastMonsterBase { }

/// <summary>白眼狼（奇植异兽·兽皇，5 转，BS_0343）</summary>
public sealed class Bs_0343 : GuBeastMonsterBase { }

/// <summary>星狼（奇植异兽·兽皇，5 转，BS_0344）</summary>
public sealed class Bs_0344 : GuBeastMonsterBase { }

/// <summary>色狼（奇植异兽·兽皇，5 转，BS_0345）</summary>
public sealed class Bs_0345 : GuBeastMonsterBase { }

/// <summary>黄金锦鲤（奇植异兽·兽皇，5 转，BS_0346）</summary>
public sealed class Bs_0346 : GuBeastMonsterBase { }

/// <summary>青玉鲫鱼（奇植异兽·兽皇，5 转，BS_0347）</summary>
public sealed class Bs_0347 : GuBeastMonsterBase { }

/// <summary>肥泥鱼（奇植异兽·兽皇，5 转，BS_0348）</summary>
public sealed class Bs_0348 : GuBeastMonsterBase { }

/// <summary>气泡鱼（奇植异兽·兽皇，5 转，BS_0349）</summary>
public sealed class Bs_0349 : GuBeastMonsterBase { }

/// <summary>地皮猪（奇植异兽·兽皇，5 转，BS_0350）</summary>
public sealed class Bs_0350 : GuBeastMonsterBase { }

/// <summary>灵犀（奇植异兽·万兽王，4 转，BS_0351）</summary>
public sealed class Bs_0351 : GuBeastMonsterBase { }

/// <summary>恐爪马（奇植异兽·万兽王，4 转，BS_0352）</summary>
public sealed class Bs_0352 : GuBeastMonsterBase { }

/// <summary>朱炎狼（奇植异兽·万兽王，4 转，BS_0353）</summary>
public sealed class Bs_0353 : GuBeastMonsterBase { }

/// <summary>钻山鼠（奇植异兽·万兽王，4 转，BS_0354）</summary>
public sealed class Bs_0354 : GuBeastMonsterBase { }

/// <summary>雷鹰（奇植异兽·万兽王，4 转，BS_0355）</summary>
public sealed class Bs_0355 : GuBeastMonsterBase { }

/// <summary>天马（奇植异兽·万兽王，4 转，BS_0356）</summary>
public sealed class Bs_0356 : GuBeastMonsterBase { }

/// <summary>血森狼（奇植异兽·万兽王，4 转，BS_0357）</summary>
public sealed class Bs_0357 : GuBeastMonsterBase { }

/// <summary>鱼翅狼（奇植异兽·万兽王，4 转，BS_0358）</summary>
public sealed class Bs_0358 : GuBeastMonsterBase { }

/// <summary>狂狼（奇植异兽·万兽王，4 转，BS_0359）</summary>
public sealed class Bs_0359 : GuBeastMonsterBase { }

/// <summary>玉杏花（奇植异兽·万兽王，4 转，BS_0360）</summary>
public sealed class Bs_0360 : GuBeastMonsterBase { }

/// <summary>双头铁犀（奇植异兽·转4，4 转，BS_0361）</summary>
public sealed class Bs_0361 : GuBeastMonsterBase { }

/// <summary>钢钳蟹（奇植异兽·转4，4 转，BS_0362）</summary>
public sealed class Bs_0362 : GuBeastMonsterBase { }

/// <summary>晶钻蟹（奇植异兽·转4，4 转，BS_0363）</summary>
public sealed class Bs_0363 : GuBeastMonsterBase { }

/// <summary>大气蟹（奇植异兽·转4，4 转，BS_0364）</summary>
public sealed class Bs_0364 : GuBeastMonsterBase { }

/// <summary>掠影鳄（奇植异兽·转4，4 转，BS_0365）</summary>
public sealed class Bs_0365 : GuBeastMonsterBase { }

/// <summary>泥水蟹（奇植异兽·转4，4 转，BS_0366）</summary>
public sealed class Bs_0366 : GuBeastMonsterBase { }

/// <summary>小气蟹（奇植异兽·转4，4 转，BS_0367）</summary>
public sealed class Bs_0367 : GuBeastMonsterBase { }

/// <summary>女体树（奇植异兽·转4，4 转，BS_0368）</summary>
public sealed class Bs_0368 : GuBeastMonsterBase { }

/// <summary>帝豪猪（奇植异兽·万兽王，4 转，BS_0369）</summary>
public sealed class Bs_0369 : GuBeastMonsterBase { }

/// <summary>雪松（奇植异兽·万兽王，4 转，BS_0370）</summary>
public sealed class Bs_0370 : GuBeastMonsterBase { }

/// <summary>幽火龙蟒（奇植异兽·万兽王，4 转，BS_0371）</summary>
public sealed class Bs_0371 : GuBeastMonsterBase { }

/// <summary>极乐雪蝠（奇植异兽·兽皇，5 转，BS_0372）</summary>
public sealed class Bs_0372 : GuBeastMonsterBase { }

/// <summary>天青狼（奇植异兽·万兽王，4 转，BS_0373）</summary>
public sealed class Bs_0373 : GuBeastMonsterBase { }

/// <summary>水蛇狮（奇植异兽·万兽王，4 转，BS_0374）</summary>
public sealed class Bs_0374 : GuBeastMonsterBase { }

/// <summary>刺猬鱼（奇植异兽·万兽王，4 转，BS_0375）</summary>
public sealed class Bs_0375 : GuBeastMonsterBase { }

/// <summary>地魁兽（奇植异兽·万兽王，4 转，BS_0376）</summary>
public sealed class Bs_0376 : GuBeastMonsterBase { }

/// <summary>沙虫（奇植异兽·万兽王，4 转，BS_0377）</summary>
public sealed class Bs_0377 : GuBeastMonsterBase { }

/// <summary>钢盔蟹（奇植异兽·万兽王，4 转，BS_0378）</summary>
public sealed class Bs_0378 : GuBeastMonsterBase { }

/// <summary>铁喙鸟（奇植异兽·万兽王，4 转，BS_0379）</summary>
public sealed class Bs_0379 : GuBeastMonsterBase { }

/// <summary>血兽（奇植异兽·万兽王，4 转，BS_0380）</summary>
public sealed class Bs_0380 : GuBeastMonsterBase { }

/// <summary>雪怪（奇植异兽·万兽王，4 转，BS_0381）</summary>
public sealed class Bs_0381 : GuBeastMonsterBase { }

/// <summary>青蛇藤（奇植异兽·万兽王，4 转，BS_0382）</summary>
public sealed class Bs_0382 : GuBeastMonsterBase { }

/// <summary>青蛟藤（奇植异兽·万兽王，4 转，BS_0383）</summary>
public sealed class Bs_0383 : GuBeastMonsterBase { }

/// <summary>风镰鸟（奇植异兽·万兽王，4 转，BS_0384）</summary>
public sealed class Bs_0384 : GuBeastMonsterBase { }

/// <summary>雪兔（奇植异兽·万兽王，4 转，BS_0385）</summary>
public sealed class Bs_0385 : GuBeastMonsterBase { }

/// <summary>金角豹群（奇植异兽·万兽王，4 转，BS_0386）</summary>
public sealed class Bs_0386 : GuBeastMonsterBase { }

/// <summary>镜柳（奇植异兽·万兽王，4 转，BS_0387）</summary>
public sealed class Bs_0387 : GuBeastMonsterBase { }

/// <summary>冥鳝（奇植异兽·万兽王，4 转，BS_0388）</summary>
public sealed class Bs_0388 : GuBeastMonsterBase { }

/// <summary>抖抖树（奇植异兽·万兽王，4 转，BS_0389）</summary>
public sealed class Bs_0389 : GuBeastMonsterBase { }

/// <summary>幽冥水母（奇植异兽·万兽王，4 转，BS_0390）</summary>
public sealed class Bs_0390 : GuBeastMonsterBase { }

/// <summary>深海闪电鳗鱼（奇植异兽·万兽王，4 转，BS_0391）</summary>
public sealed class Bs_0391 : GuBeastMonsterBase { }

/// <summary>浮球茶草（奇植异兽·万兽王，4 转，BS_0392）</summary>
public sealed class Bs_0392 : GuBeastMonsterBase { }

/// <summary>玉蜂鸟（奇植异兽·万兽王，4 转，BS_0393）</summary>
public sealed class Bs_0393 : GuBeastMonsterBase { }

/// <summary>小鬼豺（奇植异兽·万兽王，4 转，BS_0394）</summary>
public sealed class Bs_0394 : GuBeastMonsterBase { }

/// <summary>匕首草（奇植异兽·万兽王，4 转，BS_0395）</summary>
public sealed class Bs_0395 : GuBeastMonsterBase { }

/// <summary>钢丝棉花（奇植异兽·万兽王，4 转，BS_0396）</summary>
public sealed class Bs_0396 : GuBeastMonsterBase { }

/// <summary>肥肉沙蝎（奇植异兽·万兽王，4 转，BS_0397）</summary>
public sealed class Bs_0397 : GuBeastMonsterBase { }

/// <summary>沙米（奇植异兽·万兽王，4 转，BS_0398）</summary>
public sealed class Bs_0398 : GuBeastMonsterBase { }

/// <summary>地马（奇植异兽·万兽王，4 转，BS_0399）</summary>
public sealed class Bs_0399 : GuBeastMonsterBase { }

/// <summary>噬金蚁（奇植异兽·万兽王，4 转，BS_0400）</summary>
public sealed class Bs_0400 : GuBeastMonsterBase { }

/// <summary>四翼天马（奇植异兽·兽皇，5 转，BS_0401）</summary>
public sealed class Bs_0401 : GuBeastMonsterBase { }

/// <summary>盾蛇（奇植异兽·兽皇，5 转，BS_0402）</summary>
public sealed class Bs_0402 : GuBeastMonsterBase { }

/// <summary>龙眼鱼（奇植异兽·兽皇，5 转，BS_0403）</summary>
public sealed class Bs_0403 : GuBeastMonsterBase { }

/// <summary>沙鸥（奇植异兽·百兽王，2 转，BS_0404）</summary>
public sealed class Bs_0404 : GuBeastMonsterBase { }

/// <summary>青驼鸟（奇植异兽·百兽王，2 转，BS_0405）</summary>
public sealed class Bs_0405 : GuBeastMonsterBase { }

/// <summary>地老木（奇植异兽·百兽王，2 转，BS_0406）</summary>
public sealed class Bs_0406 : GuBeastMonsterBase { }

/// <summary>万毒枣树（奇植异兽·百兽王，2 转，BS_0407）</summary>
public sealed class Bs_0407 : GuBeastMonsterBase { }

/// <summary>如意菌（奇植异兽·百兽王，2 转，BS_0408）</summary>
public sealed class Bs_0408 : GuBeastMonsterBase { }

/// <summary>真武鲤（奇植异兽·百兽王，2 转，BS_0409）</summary>
public sealed class Bs_0409 : GuBeastMonsterBase { }

/// <summary>豆芽虫（奇植异兽·百兽王，2 转，BS_0410）</summary>
public sealed class Bs_0410 : GuBeastMonsterBase { }

/// <summary>天花（奇植异兽·百兽王，2 转，BS_0411）</summary>
public sealed class Bs_0411 : GuBeastMonsterBase { }

/// <summary>浮鹞（奇植异兽·百兽王，2 转，BS_0412）</summary>
public sealed class Bs_0412 : GuBeastMonsterBase { }

/// <summary>黑魂羚（奇植异兽·兽皇，5 转，BS_0413）</summary>
public sealed class Bs_0413 : GuBeastMonsterBase { }

/// <summary>盘山羊（奇植异兽·万兽王，4 转，BS_0414）</summary>
public sealed class Bs_0414 : GuBeastMonsterBase { }

/// <summary>晶髓水草（奇植异兽·万兽王，4 转，BS_0415）</summary>
public sealed class Bs_0415 : GuBeastMonsterBase { }

/// <summary>长恨蛛（奇植异兽·万兽王，4 转，BS_0416）</summary>
public sealed class Bs_0416 : GuBeastMonsterBase { }

/// <summary>幻界桃树（奇植异兽·万兽王，4 转，BS_0417）</summary>
public sealed class Bs_0417 : GuBeastMonsterBase { }

/// <summary>席地草（奇植异兽·万兽王，4 转，BS_0418）</summary>
public sealed class Bs_0418 : GuBeastMonsterBase { }

/// <summary>紫毒腐心花（奇植异兽·万兽王，4 转，BS_0419）</summary>
public sealed class Bs_0419 : GuBeastMonsterBase { }

/// <summary>散文鲤（奇植异兽·万兽王，4 转，BS_0420）</summary>
public sealed class Bs_0420 : GuBeastMonsterBase { }

/// <summary>桐油树（奇植异兽·万兽王，4 转，BS_0421）</summary>
public sealed class Bs_0421 : GuBeastMonsterBase { }

/// <summary>血毒棠（奇植异兽·万兽王，4 转，BS_0422）</summary>
public sealed class Bs_0422 : GuBeastMonsterBase { }

/// <summary>血玉鲫鱼（奇植异兽·万兽王，4 转，BS_0423）</summary>
public sealed class Bs_0423 : GuBeastMonsterBase { }

/// <summary>血纹狐（奇植异兽·万兽王，4 转，BS_0424）</summary>
public sealed class Bs_0424 : GuBeastMonsterBase { }

/// <summary>血纹兔（奇植异兽·万兽王，4 转，BS_0425）</summary>
public sealed class Bs_0425 : GuBeastMonsterBase { }

/// <summary>血芝林（奇植异兽·万兽王，4 转，BS_0426）</summary>
public sealed class Bs_0426 : GuBeastMonsterBase { }

/// <summary>禅狮（奇植异兽·万兽王，4 转，BS_0427）</summary>
public sealed class Bs_0427 : GuBeastMonsterBase { }

/// <summary>箭竹（奇植异兽·万兽王，4 转，BS_0428）</summary>
public sealed class Bs_0428 : GuBeastMonsterBase { }

/// <summary>暗香菇（奇植异兽·万兽王，4 转，BS_0429）</summary>
public sealed class Bs_0429 : GuBeastMonsterBase { }

/// <summary>白影草（奇植异兽·万兽王，4 转，BS_0430）</summary>
public sealed class Bs_0430 : GuBeastMonsterBase { }

/// <summary>暗星海带（奇植异兽·万兽王，4 转，BS_0431）</summary>
public sealed class Bs_0431 : GuBeastMonsterBase { }

/// <summary>神戈鲨（奇植异兽·万兽王，4 转，BS_0432）</summary>
public sealed class Bs_0432 : GuBeastMonsterBase { }

/// <summary>碎齿金鲨（奇植异兽·万兽王，4 转，BS_0433）</summary>
public sealed class Bs_0433 : GuBeastMonsterBase { }

/// <summary>银鳞大宝鲨（奇植异兽·万兽王，4 转，BS_0434）</summary>
public sealed class Bs_0434 : GuBeastMonsterBase { }

/// <summary>血煞鲨（奇植异兽·万兽王，4 转，BS_0435）</summary>
public sealed class Bs_0435 : GuBeastMonsterBase { }

/// <summary>星斑鲨（奇植异兽·万兽王，4 转，BS_0436）</summary>
public sealed class Bs_0436 : GuBeastMonsterBase { }

/// <summary>云线鲨（奇植异兽·万兽王，4 转，BS_0437）</summary>
public sealed class Bs_0437 : GuBeastMonsterBase { }

/// <summary>火蜥蜴（奇植异兽·万兽王，4 转，BS_0438）</summary>
public sealed class Bs_0438 : GuBeastMonsterBase { }

/// <summary>赤潮鱼（奇植异兽·万兽王，4 转，BS_0439）</summary>
public sealed class Bs_0439 : GuBeastMonsterBase { }

/// <summary>水蜂（奇植异兽·万兽王，4 转，BS_0440）</summary>
public sealed class Bs_0440 : GuBeastMonsterBase { }

/// <summary>风结草（奇植异兽·万兽王，4 转，BS_0441）</summary>
public sealed class Bs_0441 : GuBeastMonsterBase { }

/// <summary>腹黑犬（奇植异兽·万兽王，4 转，BS_0442）</summary>
public sealed class Bs_0442 : GuBeastMonsterBase { }

/// <summary>蛇尾猴（奇植异兽·万兽王，4 转，BS_0443）</summary>
public sealed class Bs_0443 : GuBeastMonsterBase { }

/// <summary>金角蜈蚣（奇植异兽·转5，5 转，BS_0444）</summary>
public sealed class Bs_0444 : GuBeastMonsterBase { }

/// <summary>火枣树（奇植异兽·转5，5 转，BS_0445）</summary>
public sealed class Bs_0445 : GuBeastMonsterBase { }

/// <summary>春梦果树（奇植异兽·转5，5 转，BS_0446）</summary>
public sealed class Bs_0446 : GuBeastMonsterBase { }

/// <summary>丘虎（奇植异兽·转5，5 转，BS_0447）</summary>
public sealed class Bs_0447 : GuBeastMonsterBase { }

/// <summary>罐草（奇植异兽·转5，5 转，BS_0448）</summary>
public sealed class Bs_0448 : GuBeastMonsterBase { }

/// <summary>巨人草（奇植异兽·转5，5 转，BS_0449）</summary>
public sealed class Bs_0449 : GuBeastMonsterBase { }

/// <summary>风花（奇植异兽·转5，5 转，BS_0450）</summary>
public sealed class Bs_0450 : GuBeastMonsterBase { }

/// <summary>黄金麦（奇植异兽·转5，5 转，BS_0451）</summary>
public sealed class Bs_0451 : GuBeastMonsterBase { }

/// <summary>灯草（奇植异兽·转5，5 转，BS_0452）</summary>
public sealed class Bs_0452 : GuBeastMonsterBase { }

/// <summary>真元丹顶鹤（奇植异兽·转5，5 转，BS_0453）</summary>
public sealed class Bs_0453 : GuBeastMonsterBase { }

/// <summary>青松（奇植异兽·转5，5 转，BS_0454）</summary>
public sealed class Bs_0454 : GuBeastMonsterBase { }

/// <summary>墨竹（奇植异兽·转5，5 转，BS_0455）</summary>
public sealed class Bs_0455 : GuBeastMonsterBase { }

/// <summary>曲丽木（奇植异兽·转5，5 转，BS_0456）</summary>
public sealed class Bs_0456 : GuBeastMonsterBase { }

/// <summary>气死鸟（奇植异兽·转5，5 转，BS_0457）</summary>
public sealed class Bs_0457 : GuBeastMonsterBase { }

/// <summary>十色草（奇植异兽·转5，5 转，BS_0458）</summary>
public sealed class Bs_0458 : GuBeastMonsterBase { }

/// <summary>云竹（奇植异兽·转5，5 转，BS_0459）</summary>
public sealed class Bs_0459 : GuBeastMonsterBase { }

/// <summary>灵蛇（奇植异兽·转5，5 转，BS_0460）</summary>
public sealed class Bs_0460 : GuBeastMonsterBase { }

/// <summary>血棘蛇（奇植异兽·转5，5 转，BS_0461）</summary>
public sealed class Bs_0461 : GuBeastMonsterBase { }

/// <summary>血瑰（奇植异兽·转5，5 转，BS_0462）</summary>
public sealed class Bs_0462 : GuBeastMonsterBase { }

/// <summary>斑斓大虎（奇植异兽·转5，5 转，BS_0463）</summary>
public sealed class Bs_0463 : GuBeastMonsterBase { }

/// <summary>豹狸（奇植异兽·转5，5 转，BS_0464）</summary>
public sealed class Bs_0464 : GuBeastMonsterBase { }

/// <summary>重楼水象（奇植异兽·转5，5 转，BS_0465）</summary>
public sealed class Bs_0465 : GuBeastMonsterBase { }

/// <summary>仙人指路（奇植异兽·转5，5 转，BS_0466）</summary>
public sealed class Bs_0466 : GuBeastMonsterBase { }

/// <summary>梭箭灌木（奇植异兽·转5，5 转，BS_0467）</summary>
public sealed class Bs_0467 : GuBeastMonsterBase { }

/// <summary>白牙花（奇植异兽·转5，5 转，BS_0468）</summary>
public sealed class Bs_0468 : GuBeastMonsterBase { }

/// <summary>鬼哭树（奇植异兽·转5，5 转，BS_0469）</summary>
public sealed class Bs_0469 : GuBeastMonsterBase { }

/// <summary>亮睛花（奇植异兽·转5，5 转，BS_0470）</summary>
public sealed class Bs_0470 : GuBeastMonsterBase { }

/// <summary>胜算草（奇植异兽·转5，5 转，BS_0471）</summary>
public sealed class Bs_0471 : GuBeastMonsterBase { }

/// <summary>劳燕（奇植异兽·转5，5 转，BS_0472）</summary>
public sealed class Bs_0472 : GuBeastMonsterBase { }

/// <summary>沙狼（奇植异兽·转5，5 转，BS_0473）</summary>
public sealed class Bs_0473 : GuBeastMonsterBase { }

/// <summary>枪尖竹（奇植异兽·转5，5 转，BS_0474）</summary>
public sealed class Bs_0474 : GuBeastMonsterBase { }

/// <summary>云狸（奇植异兽·转5，5 转，BS_0475）</summary>
public sealed class Bs_0475 : GuBeastMonsterBase { }

/// <summary>玉霜羚羊（奇植异兽·转5，5 转，BS_0476）</summary>
public sealed class Bs_0476 : GuBeastMonsterBase { }

/// <summary>血玲珑（奇植异兽·转5，5 转，BS_0477）</summary>
public sealed class Bs_0477 : GuBeastMonsterBase { }

/// <summary>织梭海蜘蛛（奇植异兽·转5，5 转，BS_0478）</summary>
public sealed class Bs_0478 : GuBeastMonsterBase { }

/// <summary>齐贝鲨鱼（奇植异兽·转5，5 转，BS_0479）</summary>
public sealed class Bs_0479 : GuBeastMonsterBase { }

/// <summary>山龟（奇植异兽·转5，5 转，BS_0480）</summary>
public sealed class Bs_0480 : GuBeastMonsterBase { }

/// <summary>月华菇（奇植异兽·转5，5 转，BS_0481）</summary>
public sealed class Bs_0481 : GuBeastMonsterBase { }

/// <summary>湮圣木（奇植异兽·转5，5 转，BS_0482）</summary>
public sealed class Bs_0482 : GuBeastMonsterBase { }

/// <summary>青龙藤（奇植异兽·转5，5 转，BS_0483）</summary>
public sealed class Bs_0483 : GuBeastMonsterBase { }

/// <summary>电绞藤（奇植异兽·转5，5 转，BS_0484）</summary>
public sealed class Bs_0484 : GuBeastMonsterBase { }

/// <summary>锯齿钻心藤（奇植异兽·转5，5 转，BS_0485）</summary>
public sealed class Bs_0485 : GuBeastMonsterBase { }

/// <summary>七星内斗草（奇植异兽·转5，5 转，BS_0486）</summary>
public sealed class Bs_0486 : GuBeastMonsterBase { }

/// <summary>晚霞梧桐（奇植异兽·转5，5 转，BS_0487）</summary>
public sealed class Bs_0487 : GuBeastMonsterBase { }

/// <summary>花翼白骨鸟（奇植异兽·转5，5 转，BS_0488）</summary>
public sealed class Bs_0488 : GuBeastMonsterBase { }

/// <summary>草编鸟（奇植异兽·转5，5 转，BS_0489）</summary>
public sealed class Bs_0489 : GuBeastMonsterBase { }

/// <summary>灰狐（奇植异兽·转5，5 转，BS_0490）</summary>
public sealed class Bs_0490 : GuBeastMonsterBase { }

/// <summary>门牙鼠（奇植异兽·转5，5 转，BS_0491）</summary>
public sealed class Bs_0491 : GuBeastMonsterBase { }

/// <summary>军团蚁（奇植异兽·转5，5 转，BS_0492）</summary>
public sealed class Bs_0492 : GuBeastMonsterBase { }

/// <summary>肥臀鸟（奇植异兽·兽王，3 转，BS_0493）</summary>
public sealed class Bs_0493 : GuBeastMonsterBase { }

/// <summary>赤线蚯（奇植异兽·兽王，3 转，BS_0494）</summary>
public sealed class Bs_0494 : GuBeastMonsterBase { }

/// <summary>黄陀蜂（奇植异兽·转5，5 转，BS_0495）</summary>
public sealed class Bs_0495 : GuBeastMonsterBase { }

/// <summary>火炕骆驼（奇植异兽·转5，5 转，BS_0496）</summary>
public sealed class Bs_0496 : GuBeastMonsterBase { }

/// <summary>石菇（奇植异兽·转5，5 转，BS_0497）</summary>
public sealed class Bs_0497 : GuBeastMonsterBase { }

/// <summary>舌尖小梦鱼（奇植异兽·转5，5 转，BS_0498）</summary>
public sealed class Bs_0498 : GuBeastMonsterBase { }

/// <summary>火胡草（奇植异兽·转5，5 转，BS_0499）</summary>
public sealed class Bs_0499 : GuBeastMonsterBase { }

/// <summary>赤莬马（奇植异兽·转5，5 转，BS_0500）</summary>
public sealed class Bs_0500 : GuBeastMonsterBase { }

/// <summary>金砂鲤鱼（奇植异兽·转5，5 转，BS_0501）</summary>
public sealed class Bs_0501 : GuBeastMonsterBase { }

/// <summary>婴狮（奇植异兽·转5，5 转，BS_0502）</summary>
public sealed class Bs_0502 : GuBeastMonsterBase { }

/// <summary>苍天雀（奇植异兽·转5，5 转，BS_0503）</summary>
public sealed class Bs_0503 : GuBeastMonsterBase { }

/// <summary>夺目藤（奇植异兽·转5，5 转，BS_0504）</summary>
public sealed class Bs_0504 : GuBeastMonsterBase { }

/// <summary>五帝鳗（奇植异兽·转5，5 转，BS_0505）</summary>
public sealed class Bs_0505 : GuBeastMonsterBase { }

/// <summary>风车树（奇植异兽·转5，5 转，BS_0506）</summary>
public sealed class Bs_0506 : GuBeastMonsterBase { }

/// <summary>火怪（奇植异兽·转5，5 转，BS_0507）</summary>
public sealed class Bs_0507 : GuBeastMonsterBase { }

/// <summary>长驱风隼（奇植异兽·兽皇，5 转，BS_0508）</summary>
public sealed class Bs_0508 : GuBeastMonsterBase { }

/// <summary>播种猪（奇植异兽·兽皇，5 转，BS_0509）</summary>
public sealed class Bs_0509 : GuBeastMonsterBase { }

/// <summary>黑雾鸦（奇植异兽·兽皇，5 转，BS_0510）</summary>
public sealed class Bs_0510 : GuBeastMonsterBase { }

/// <summary>细节介绍：（奇植异兽·兽皇，5 转，BS_0511）</summary>
public sealed class Bs_0511 : GuBeastMonsterBase { }

/// <summary>荒兽池全部怪物类型。</summary>
internal static class GuBeastRegistry
{
    internal static readonly Type[] MonsterTypes = new Type[]
    {
        typeof(Bs_0001),
        typeof(Bs_0002),
        typeof(Bs_0003),
        typeof(Bs_0004),
        typeof(Bs_0005),
        typeof(Bs_0006),
        typeof(Bs_0007),
        typeof(Bs_0008),
        typeof(Bs_0009),
        typeof(Bs_0010),
        typeof(Bs_0011),
        typeof(Bs_0012),
        typeof(Bs_0013),
        typeof(Bs_0014),
        typeof(Bs_0015),
        typeof(Bs_0016),
        typeof(Bs_0017),
        typeof(Bs_0018),
        typeof(Bs_0019),
        typeof(Bs_0020),
        typeof(Bs_0021),
        typeof(Bs_0022),
        typeof(Bs_0023),
        typeof(Bs_0024),
        typeof(Bs_0025),
        typeof(Bs_0026),
        typeof(Bs_0027),
        typeof(Bs_0028),
        typeof(Bs_0029),
        typeof(Bs_0030),
        typeof(Bs_0031),
        typeof(Bs_0032),
        typeof(Bs_0033),
        typeof(Bs_0034),
        typeof(Bs_0035),
        typeof(Bs_0036),
        typeof(Bs_0037),
        typeof(Bs_0038),
        typeof(Bs_0039),
        typeof(Bs_0040),
        typeof(Bs_0041),
        typeof(Bs_0042),
        typeof(Bs_0043),
        typeof(Bs_0044),
        typeof(Bs_0045),
        typeof(Bs_0046),
        typeof(Bs_0047),
        typeof(Bs_0048),
        typeof(Bs_0049),
        typeof(Bs_0050),
        typeof(Bs_0051),
        typeof(Bs_0052),
        typeof(Bs_0053),
        typeof(Bs_0054),
        typeof(Bs_0055),
        typeof(Bs_0056),
        typeof(Bs_0057),
        typeof(Bs_0058),
        typeof(Bs_0059),
        typeof(Bs_0060),
        typeof(Bs_0061),
        typeof(Bs_0062),
        typeof(Bs_0063),
        typeof(Bs_0064),
        typeof(Bs_0065),
        typeof(Bs_0066),
        typeof(Bs_0067),
        typeof(Bs_0068),
        typeof(Bs_0069),
        typeof(Bs_0070),
        typeof(Bs_0071),
        typeof(Bs_0072),
        typeof(Bs_0073),
        typeof(Bs_0074),
        typeof(Bs_0075),
        typeof(Bs_0076),
        typeof(Bs_0077),
        typeof(Bs_0078),
        typeof(Bs_0079),
        typeof(Bs_0080),
        typeof(Bs_0081),
        typeof(Bs_0082),
        typeof(Bs_0083),
        typeof(Bs_0084),
        typeof(Bs_0085),
        typeof(Bs_0086),
        typeof(Bs_0087),
        typeof(Bs_0088),
        typeof(Bs_0089),
        typeof(Bs_0090),
        typeof(Bs_0091),
        typeof(Bs_0092),
        typeof(Bs_0093),
        typeof(Bs_0094),
        typeof(Bs_0095),
        typeof(Bs_0096),
        typeof(Bs_0097),
        typeof(Bs_0098),
        typeof(Bs_0099),
        typeof(Bs_0100),
        typeof(Bs_0101),
        typeof(Bs_0102),
        typeof(Bs_0103),
        typeof(Bs_0104),
        typeof(Bs_0105),
        typeof(Bs_0106),
        typeof(Bs_0107),
        typeof(Bs_0108),
        typeof(Bs_0109),
        typeof(Bs_0110),
        typeof(Bs_0111),
        typeof(Bs_0112),
        typeof(Bs_0113),
        typeof(Bs_0114),
        typeof(Bs_0115),
        typeof(Bs_0116),
        typeof(Bs_0117),
        typeof(Bs_0118),
        typeof(Bs_0119),
        typeof(Bs_0120),
        typeof(Bs_0121),
        typeof(Bs_0122),
        typeof(Bs_0123),
        typeof(Bs_0124),
        typeof(Bs_0125),
        typeof(Bs_0126),
        typeof(Bs_0127),
        typeof(Bs_0128),
        typeof(Bs_0129),
        typeof(Bs_0130),
        typeof(Bs_0131),
        typeof(Bs_0132),
        typeof(Bs_0133),
        typeof(Bs_0134),
        typeof(Bs_0135),
        typeof(Bs_0136),
        typeof(Bs_0137),
        typeof(Bs_0138),
        typeof(Bs_0139),
        typeof(Bs_0140),
        typeof(Bs_0141),
        typeof(Bs_0142),
        typeof(Bs_0143),
        typeof(Bs_0144),
        typeof(Bs_0145),
        typeof(Bs_0146),
        typeof(Bs_0147),
        typeof(Bs_0148),
        typeof(Bs_0149),
        typeof(Bs_0150),
        typeof(Bs_0151),
        typeof(Bs_0152),
        typeof(Bs_0153),
        typeof(Bs_0154),
        typeof(Bs_0155),
        typeof(Bs_0156),
        typeof(Bs_0157),
        typeof(Bs_0158),
        typeof(Bs_0159),
        typeof(Bs_0160),
        typeof(Bs_0161),
        typeof(Bs_0162),
        typeof(Bs_0163),
        typeof(Bs_0164),
        typeof(Bs_0165),
        typeof(Bs_0166),
        typeof(Bs_0167),
        typeof(Bs_0168),
        typeof(Bs_0169),
        typeof(Bs_0170),
        typeof(Bs_0171),
        typeof(Bs_0172),
        typeof(Bs_0173),
        typeof(Bs_0174),
        typeof(Bs_0175),
        typeof(Bs_0176),
        typeof(Bs_0177),
        typeof(Bs_0178),
        typeof(Bs_0179),
        typeof(Bs_0180),
        typeof(Bs_0181),
        typeof(Bs_0182),
        typeof(Bs_0183),
        typeof(Bs_0184),
        typeof(Bs_0185),
        typeof(Bs_0186),
        typeof(Bs_0187),
        typeof(Bs_0188),
        typeof(Bs_0189),
        typeof(Bs_0190),
        typeof(Bs_0191),
        typeof(Bs_0192),
        typeof(Bs_0193),
        typeof(Bs_0194),
        typeof(Bs_0195),
        typeof(Bs_0196),
        typeof(Bs_0197),
        typeof(Bs_0198),
        typeof(Bs_0199),
        typeof(Bs_0200),
        typeof(Bs_0201),
        typeof(Bs_0202),
        typeof(Bs_0203),
        typeof(Bs_0204),
        typeof(Bs_0205),
        typeof(Bs_0206),
        typeof(Bs_0207),
        typeof(Bs_0208),
        typeof(Bs_0209),
        typeof(Bs_0210),
        typeof(Bs_0211),
        typeof(Bs_0212),
        typeof(Bs_0213),
        typeof(Bs_0214),
        typeof(Bs_0215),
        typeof(Bs_0216),
        typeof(Bs_0217),
        typeof(Bs_0218),
        typeof(Bs_0219),
        typeof(Bs_0220),
        typeof(Bs_0221),
        typeof(Bs_0222),
        typeof(Bs_0223),
        typeof(Bs_0224),
        typeof(Bs_0225),
        typeof(Bs_0226),
        typeof(Bs_0227),
        typeof(Bs_0228),
        typeof(Bs_0229),
        typeof(Bs_0230),
        typeof(Bs_0231),
        typeof(Bs_0232),
        typeof(Bs_0233),
        typeof(Bs_0234),
        typeof(Bs_0235),
        typeof(Bs_0236),
        typeof(Bs_0237),
        typeof(Bs_0238),
        typeof(Bs_0239),
        typeof(Bs_0240),
        typeof(Bs_0241),
        typeof(Bs_0242),
        typeof(Bs_0243),
        typeof(Bs_0244),
        typeof(Bs_0245),
        typeof(Bs_0246),
        typeof(Bs_0247),
        typeof(Bs_0248),
        typeof(Bs_0249),
        typeof(Bs_0250),
        typeof(Bs_0251),
        typeof(Bs_0252),
        typeof(Bs_0253),
        typeof(Bs_0254),
        typeof(Bs_0255),
        typeof(Bs_0256),
        typeof(Bs_0257),
        typeof(Bs_0258),
        typeof(Bs_0259),
        typeof(Bs_0260),
        typeof(Bs_0261),
        typeof(Bs_0262),
        typeof(Bs_0263),
        typeof(Bs_0264),
        typeof(Bs_0265),
        typeof(Bs_0266),
        typeof(Bs_0267),
        typeof(Bs_0268),
        typeof(Bs_0269),
        typeof(Bs_0270),
        typeof(Bs_0271),
        typeof(Bs_0272),
        typeof(Bs_0273),
        typeof(Bs_0274),
        typeof(Bs_0275),
        typeof(Bs_0276),
        typeof(Bs_0277),
        typeof(Bs_0278),
        typeof(Bs_0279),
        typeof(Bs_0280),
        typeof(Bs_0281),
        typeof(Bs_0282),
        typeof(Bs_0283),
        typeof(Bs_0284),
        typeof(Bs_0285),
        typeof(Bs_0286),
        typeof(Bs_0287),
        typeof(Bs_0288),
        typeof(Bs_0289),
        typeof(Bs_0290),
        typeof(Bs_0291),
        typeof(Bs_0292),
        typeof(Bs_0293),
        typeof(Bs_0294),
        typeof(Bs_0295),
        typeof(Bs_0296),
        typeof(Bs_0297),
        typeof(Bs_0298),
        typeof(Bs_0299),
        typeof(Bs_0300),
        typeof(Bs_0301),
        typeof(Bs_0302),
        typeof(Bs_0303),
        typeof(Bs_0304),
        typeof(Bs_0305),
        typeof(Bs_0306),
        typeof(Bs_0307),
        typeof(Bs_0308),
        typeof(Bs_0309),
        typeof(Bs_0310),
        typeof(Bs_0311),
        typeof(Bs_0312),
        typeof(Bs_0313),
        typeof(Bs_0314),
        typeof(Bs_0315),
        typeof(Bs_0316),
        typeof(Bs_0317),
        typeof(Bs_0318),
        typeof(Bs_0319),
        typeof(Bs_0320),
        typeof(Bs_0321),
        typeof(Bs_0322),
        typeof(Bs_0323),
        typeof(Bs_0324),
        typeof(Bs_0325),
        typeof(Bs_0326),
        typeof(Bs_0327),
        typeof(Bs_0328),
        typeof(Bs_0329),
        typeof(Bs_0330),
        typeof(Bs_0331),
        typeof(Bs_0332),
        typeof(Bs_0333),
        typeof(Bs_0334),
        typeof(Bs_0335),
        typeof(Bs_0336),
        typeof(Bs_0337),
        typeof(Bs_0338),
        typeof(Bs_0339),
        typeof(Bs_0340),
        typeof(Bs_0341),
        typeof(Bs_0342),
        typeof(Bs_0343),
        typeof(Bs_0344),
        typeof(Bs_0345),
        typeof(Bs_0346),
        typeof(Bs_0347),
        typeof(Bs_0348),
        typeof(Bs_0349),
        typeof(Bs_0350),
        typeof(Bs_0351),
        typeof(Bs_0352),
        typeof(Bs_0353),
        typeof(Bs_0354),
        typeof(Bs_0355),
        typeof(Bs_0356),
        typeof(Bs_0357),
        typeof(Bs_0358),
        typeof(Bs_0359),
        typeof(Bs_0360),
        typeof(Bs_0361),
        typeof(Bs_0362),
        typeof(Bs_0363),
        typeof(Bs_0364),
        typeof(Bs_0365),
        typeof(Bs_0366),
        typeof(Bs_0367),
        typeof(Bs_0368),
        typeof(Bs_0369),
        typeof(Bs_0370),
        typeof(Bs_0371),
        typeof(Bs_0372),
        typeof(Bs_0373),
        typeof(Bs_0374),
        typeof(Bs_0375),
        typeof(Bs_0376),
        typeof(Bs_0377),
        typeof(Bs_0378),
        typeof(Bs_0379),
        typeof(Bs_0380),
        typeof(Bs_0381),
        typeof(Bs_0382),
        typeof(Bs_0383),
        typeof(Bs_0384),
        typeof(Bs_0385),
        typeof(Bs_0386),
        typeof(Bs_0387),
        typeof(Bs_0388),
        typeof(Bs_0389),
        typeof(Bs_0390),
        typeof(Bs_0391),
        typeof(Bs_0392),
        typeof(Bs_0393),
        typeof(Bs_0394),
        typeof(Bs_0395),
        typeof(Bs_0396),
        typeof(Bs_0397),
        typeof(Bs_0398),
        typeof(Bs_0399),
        typeof(Bs_0400),
        typeof(Bs_0401),
        typeof(Bs_0402),
        typeof(Bs_0403),
        typeof(Bs_0404),
        typeof(Bs_0405),
        typeof(Bs_0406),
        typeof(Bs_0407),
        typeof(Bs_0408),
        typeof(Bs_0409),
        typeof(Bs_0410),
        typeof(Bs_0411),
        typeof(Bs_0412),
        typeof(Bs_0413),
        typeof(Bs_0414),
        typeof(Bs_0415),
        typeof(Bs_0416),
        typeof(Bs_0417),
        typeof(Bs_0418),
        typeof(Bs_0419),
        typeof(Bs_0420),
        typeof(Bs_0421),
        typeof(Bs_0422),
        typeof(Bs_0423),
        typeof(Bs_0424),
        typeof(Bs_0425),
        typeof(Bs_0426),
        typeof(Bs_0427),
        typeof(Bs_0428),
        typeof(Bs_0429),
        typeof(Bs_0430),
        typeof(Bs_0431),
        typeof(Bs_0432),
        typeof(Bs_0433),
        typeof(Bs_0434),
        typeof(Bs_0435),
        typeof(Bs_0436),
        typeof(Bs_0437),
        typeof(Bs_0438),
        typeof(Bs_0439),
        typeof(Bs_0440),
        typeof(Bs_0441),
        typeof(Bs_0442),
        typeof(Bs_0443),
        typeof(Bs_0444),
        typeof(Bs_0445),
        typeof(Bs_0446),
        typeof(Bs_0447),
        typeof(Bs_0448),
        typeof(Bs_0449),
        typeof(Bs_0450),
        typeof(Bs_0451),
        typeof(Bs_0452),
        typeof(Bs_0453),
        typeof(Bs_0454),
        typeof(Bs_0455),
        typeof(Bs_0456),
        typeof(Bs_0457),
        typeof(Bs_0458),
        typeof(Bs_0459),
        typeof(Bs_0460),
        typeof(Bs_0461),
        typeof(Bs_0462),
        typeof(Bs_0463),
        typeof(Bs_0464),
        typeof(Bs_0465),
        typeof(Bs_0466),
        typeof(Bs_0467),
        typeof(Bs_0468),
        typeof(Bs_0469),
        typeof(Bs_0470),
        typeof(Bs_0471),
        typeof(Bs_0472),
        typeof(Bs_0473),
        typeof(Bs_0474),
        typeof(Bs_0475),
        typeof(Bs_0476),
        typeof(Bs_0477),
        typeof(Bs_0478),
        typeof(Bs_0479),
        typeof(Bs_0480),
        typeof(Bs_0481),
        typeof(Bs_0482),
        typeof(Bs_0483),
        typeof(Bs_0484),
        typeof(Bs_0485),
        typeof(Bs_0486),
        typeof(Bs_0487),
        typeof(Bs_0488),
        typeof(Bs_0489),
        typeof(Bs_0490),
        typeof(Bs_0491),
        typeof(Bs_0492),
        typeof(Bs_0493),
        typeof(Bs_0494),
        typeof(Bs_0495),
        typeof(Bs_0496),
        typeof(Bs_0497),
        typeof(Bs_0498),
        typeof(Bs_0499),
        typeof(Bs_0500),
        typeof(Bs_0501),
        typeof(Bs_0502),
        typeof(Bs_0503),
        typeof(Bs_0504),
        typeof(Bs_0505),
        typeof(Bs_0506),
        typeof(Bs_0507),
        typeof(Bs_0508),
        typeof(Bs_0509),
        typeof(Bs_0510),
        typeof(Bs_0511),
    };
}
