// 蛊界·人物怪物池 怪物类（R672 自动生成，勿手改；改请重跑 gen_person_pool.py）
// 每只 = 一个 MonsterModel；修为/皮肤/招式全部来自 GuPersonData + 我方招式池。
#nullable enable
using System;
using System.Collections.Generic;
namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 人物池公共基类。
/// ★荒兽池教训（勿重犯）：
///   1) 常驻机制**不能按类名查表**（Rw_xxxx 在 GuSeerData.PassivePacks 里查不到 ⇒ 上一版荒兽零常驻）；
///      这里直接走 GuPersonPassive.PackFor(类名, 修为) 稳定抽签。
///   2) 修为**不能写死**：本池 6~8 转，用 Fnv1a(类名|本局种子) 派生，同一局稳定、换局即变。
///   3) 道痕/血气按怪物自己的转数走（RankValue 已由 GuMonsterRank 反向读取）。
/// </summary>
public abstract class GuPersonMonsterBase : GuSeer54MonsterBase
{
    /// <summary>修为：6~8 转，按本局种子派生（同局固定，换局/换种子即变）。</summary>
    protected override int FixedRank => GuPersonRank.Roll(GetType().Name);

    /// <summary>不召唤同门（否则会召出修士/尊者，抢戏）。</summary>
    protected override bool SummonAllies => false;

    /// <summary>
    /// 皮肤 role 只喂给 GuZunzheHandDrawn（它按 role 找帧、换掉立绘）；
    /// ★R1155 修正：SpineScene 本身必须是**本体真有的**骨骼名。
    ///   旧写法在 role 非空时把 role 直接当骨骼名（creature_visuals/xsz_4529），该场景不存在
    ///   ⇒ Instantiate 抛异常 ⇒ 玩家在蛊界第 2 幕看到的是本体的占位怪（奥提斯那套）。
    ///   实测日志：`[尊者手绘] 磁盘帧目录不可用: xsz_4529` → `继续用本体骨骼`。
    /// </summary>
    protected override string SpineScene => GuPersonRank.FallbackScene(GetType().Name);

    /// <summary>常驻机制包：按「类名 + 修为」稳定抽签（修为≥7 抽 2 条，否则 1 条）。</summary>
    protected override IReadOnlyList<string>? PassiveOverride
        => GuPersonPassive.PackFor(GetType().Name, FixedRank);
}

/// <summary>古月方源（普通，6~8 转，RW_0001）</summary>
public sealed class Rw_0001 : GuPersonMonsterBase { }

/// <summary>黑楼兰（精英，6~8 转，RW_0002）</summary>
public sealed class Rw_0002 : GuPersonMonsterBase { }

/// <summary>白凝冰（普通，6~8 转，RW_0003）</summary>
public sealed class Rw_0003 : GuPersonMonsterBase { }

/// <summary>巨阳（普通，6~8 转，RW_0004）</summary>
public sealed class Rw_0004 : GuPersonMonsterBase { }

/// <summary>幽魂（普通，6~8 转，RW_0005）</summary>
public sealed class Rw_0005 : GuPersonMonsterBase { }

/// <summary>龙公（Boss/精英，6~8 转，RW_0006）</summary>
public sealed class Rw_0006 : GuPersonMonsterBase { }

/// <summary>古月方正（Boss/精英，6~8 转，RW_0007）</summary>
public sealed class Rw_0007 : GuPersonMonsterBase { }

/// <summary>星宿（普通，6~8 转，RW_0008）</summary>
public sealed class Rw_0008 : GuPersonMonsterBase { }

/// <summary>凤九歌（普通，6~8 转，RW_0009）</summary>
public sealed class Rw_0009 : GuPersonMonsterBase { }

/// <summary>太白云生（Boss/精英，6~8 转，RW_0010）</summary>
public sealed class Rw_0010 : GuPersonMonsterBase { }

/// <summary>琅琊地灵（精英，6~8 转，RW_0011）</summary>
public sealed class Rw_0011 : GuPersonMonsterBase { }

/// <summary>影无邪（精英，6~8 转，RW_0012）</summary>
public sealed class Rw_0012 : GuPersonMonsterBase { }

/// <summary>武庸（普通，6~8 转，RW_0013）</summary>
public sealed class Rw_0013 : GuPersonMonsterBase { }

/// <summary>紫薇仙子（Boss/精英，6~8 转，RW_0014）</summary>
public sealed class Rw_0014 : GuPersonMonsterBase { }

/// <summary>楚度（Boss/精英，6~8 转，RW_0015）</summary>
public sealed class Rw_0015 : GuPersonMonsterBase { }

/// <summary>吴帅（Boss/精英，6~8 转，RW_0016）</summary>
public sealed class Rw_0016 : GuPersonMonsterBase { }

/// <summary>赵怜云（普通，6~8 转，RW_0017）</summary>
public sealed class Rw_0017 : GuPersonMonsterBase { }

/// <summary>乐土（普通，6~8 转，RW_0018）</summary>
public sealed class Rw_0018 : GuPersonMonsterBase { }

/// <summary>盗天（普通，6~8 转，RW_0019）</summary>
public sealed class Rw_0019 : GuPersonMonsterBase { }

/// <summary>气海老祖（普通，6~8 转，RW_0020）</summary>
public sealed class Rw_0020 : GuPersonMonsterBase { }

/// <summary>商心慈（普通，6~8 转，RW_0021）</summary>
public sealed class Rw_0021 : GuPersonMonsterBase { }

/// <summary>红莲（普通，6~8 转，RW_0022）</summary>
public sealed class Rw_0022 : GuPersonMonsterBase { }

/// <summary>凤金煌（普通，6~8 转，RW_0023）</summary>
public sealed class Rw_0023 : GuPersonMonsterBase { }

/// <summary>陆畏因（Boss/精英，6~8 转，RW_0024）</summary>
public sealed class Rw_0024 : GuPersonMonsterBase { }

/// <summary>梦求真（普通，6~8 转，RW_0025）</summary>
public sealed class Rw_0025 : GuPersonMonsterBase { }

/// <summary>墨瑶（Boss/精英，6~8 转，RW_0026）</summary>
public sealed class Rw_0026 : GuPersonMonsterBase { }

/// <summary>黑城（普通，6~8 转，RW_0027）</summary>
public sealed class Rw_0027 : GuPersonMonsterBase { }

/// <summary>马鸿运（Boss/精英，6~8 转，RW_0028）</summary>
public sealed class Rw_0028 : GuPersonMonsterBase { }

/// <summary>秦鼎菱（普通，6~8 转，RW_0029）</summary>
public sealed class Rw_0029 : GuPersonMonsterBase { }

/// <summary>房睇长（Boss/精英，6~8 转，RW_0030）</summary>
public sealed class Rw_0030 : GuPersonMonsterBase { }

/// <summary>黑凡（普通，6~8 转，RW_0031）</summary>
public sealed class Rw_0031 : GuPersonMonsterBase { }

/// <summary>常山阴（精英，6~8 转，RW_0032）</summary>
public sealed class Rw_0032 : GuPersonMonsterBase { }

/// <summary>焚天魔女（普通，6~8 转，RW_0033）</summary>
public sealed class Rw_0033 : GuPersonMonsterBase { }

/// <summary>秦百胜（Boss/精英，6~8 转，RW_0034）</summary>
public sealed class Rw_0034 : GuPersonMonsterBase { }

/// <summary>紫山真君（精英，6~8 转，RW_0035）</summary>
public sealed class Rw_0035 : GuPersonMonsterBase { }

/// <summary>沈从声（精英，6~8 转，RW_0036）</summary>
public sealed class Rw_0036 : GuPersonMonsterBase { }

/// <summary>无极（普通，6~8 转，RW_0037）</summary>
public sealed class Rw_0037 : GuPersonMonsterBase { }

/// <summary>庙明神（普通，6~8 转，RW_0038）</summary>
public sealed class Rw_0038 : GuPersonMonsterBase { }

/// <summary>气绝魔仙（普通，6~8 转，RW_0039）</summary>
public sealed class Rw_0039 : GuPersonMonsterBase { }

/// <summary>鲨魔（精英，6~8 转，RW_0040）</summary>
public sealed class Rw_0040 : GuPersonMonsterBase { }

/// <summary>冰塞川（精英，6~8 转，RW_0041）</summary>
public sealed class Rw_0041 : GuPersonMonsterBase { }

/// <summary>百足天君（普通，6~8 转，RW_0042）</summary>
public sealed class Rw_0042 : GuPersonMonsterBase { }

/// <summary>沈伤（普通，6~8 转，RW_0043）</summary>
public sealed class Rw_0043 : GuPersonMonsterBase { }

/// <summary>青仇（精英，6~8 转，RW_0044）</summary>
public sealed class Rw_0044 : GuPersonMonsterBase { }

/// <summary>武遗海（普通，6~8 转，RW_0045）</summary>
public sealed class Rw_0045 : GuPersonMonsterBase { }

/// <summary>陈衣（精英，6~8 转，RW_0046）</summary>
public sealed class Rw_0046 : GuPersonMonsterBase { }

/// <summary>铁若男（精英，6~8 转，RW_0047）</summary>
public sealed class Rw_0047 : GuPersonMonsterBase { }

/// <summary>池曲由（精英，6~8 转，RW_0048）</summary>
public sealed class Rw_0048 : GuPersonMonsterBase { }

/// <summary>毛六（普通，6~8 转，RW_0049）</summary>
public sealed class Rw_0049 : GuPersonMonsterBase { }

/// <summary>凤仙太子（普通，6~8 转，RW_0050）</summary>
public sealed class Rw_0050 : GuPersonMonsterBase { }

/// <summary>鹤风扬（普通，6~8 转，RW_0051）</summary>
public sealed class Rw_0051 : GuPersonMonsterBase { }

/// <summary>东方余亮（普通，6~8 转，RW_0052）</summary>
public sealed class Rw_0052 : GuPersonMonsterBase { }

/// <summary>薄青（普通，6~8 转，RW_0053）</summary>
public sealed class Rw_0053 : GuPersonMonsterBase { }

/// <summary>元莲（普通，6~8 转，RW_0054）</summary>
public sealed class Rw_0054 : GuPersonMonsterBase { }

/// <summary>夏琳（精英，6~8 转，RW_0055）</summary>
public sealed class Rw_0055 : GuPersonMonsterBase { }

/// <summary>战部渡（精英，6~8 转，RW_0056）</summary>
public sealed class Rw_0056 : GuPersonMonsterBase { }

/// <summary>巨阳仙僵（普通，6~8 转，RW_0057）</summary>
public sealed class Rw_0057 : GuPersonMonsterBase { }

/// <summary>元始（普通，6~8 转，RW_0058）</summary>
public sealed class Rw_0058 : GuPersonMonsterBase { }

/// <summary>魏央（精英，6~8 转，RW_0059）</summary>
public sealed class Rw_0059 : GuPersonMonsterBase { }

/// <summary>药皇（精英，6~8 转，RW_0060）</summary>
public sealed class Rw_0060 : GuPersonMonsterBase { }

/// <summary>商燕飞（精英，6~8 转，RW_0061）</summary>
public sealed class Rw_0061 : GuPersonMonsterBase { }

/// <summary>李小白（普通，6~8 转，RW_0062）</summary>
public sealed class Rw_0062 : GuPersonMonsterBase { }

/// <summary>狂蛮（普通，6~8 转，RW_0063）</summary>
public sealed class Rw_0063 : GuPersonMonsterBase { }

/// <summary>雪松子（精英，6~8 转，RW_0064）</summary>
public sealed class Rw_0064 : GuPersonMonsterBase { }

/// <summary>叶凡（精英，6~8 转，RW_0065）</summary>
public sealed class Rw_0065 : GuPersonMonsterBase { }

/// <summary>千变老祖（普通，6~8 转，RW_0066）</summary>
public sealed class Rw_0066 : GuPersonMonsterBase { }

/// <summary>夏槎（普通，6~8 转，RW_0067）</summary>
public sealed class Rw_0067 : GuPersonMonsterBase { }

/// <summary>古月博（普通，6~8 转，RW_0068）</summary>
public sealed class Rw_0068 : GuPersonMonsterBase { }

/// <summary>天鹤上人（普通，6~8 转，RW_0069）</summary>
public sealed class Rw_0069 : GuPersonMonsterBase { }

/// <summary>白兔姑娘（精英，6~8 转，RW_0070）</summary>
public sealed class Rw_0070 : GuPersonMonsterBase { }

/// <summary>碧晨天（普通，6~8 转，RW_0071）</summary>
public sealed class Rw_0071 : GuPersonMonsterBase { }

/// <summary>池伤（普通，6~8 转，RW_0072）</summary>
public sealed class Rw_0072 : GuPersonMonsterBase { }

/// <summary>商睚眦（精英，6~8 转，RW_0073）</summary>
public sealed class Rw_0073 : GuPersonMonsterBase { }

/// <summary>小狐仙（普通，6~8 转，RW_0074）</summary>
public sealed class Rw_0074 : GuPersonMonsterBase { }

/// <summary>石磊（普通，6~8 转，RW_0075）</summary>
public sealed class Rw_0075 : GuPersonMonsterBase { }

/// <summary>尤婵（普通，6~8 转，RW_0076）</summary>
public sealed class Rw_0076 : GuPersonMonsterBase { }

/// <summary>房功（普通，6~8 转，RW_0077）</summary>
public sealed class Rw_0077 : GuPersonMonsterBase { }

/// <summary>雪儿（普通，6~8 转，RW_0078）</summary>
public sealed class Rw_0078 : GuPersonMonsterBase { }

/// <summary>葛光（普通，6~8 转，RW_0079）</summary>
public sealed class Rw_0079 : GuPersonMonsterBase { }

/// <summary>葛谣（精英，6~8 转，RW_0080）</summary>
public sealed class Rw_0080 : GuPersonMonsterBase { }

/// <summary>巨开碑（精英，6~8 转，RW_0081）</summary>
public sealed class Rw_0081 : GuPersonMonsterBase { }

/// <summary>妙音仙子（精英，6~8 转，RW_0082）</summary>
public sealed class Rw_0082 : GuPersonMonsterBase { }

/// <summary>大力真武（精英，6~8 转，RW_0083）</summary>
public sealed class Rw_0083 : GuPersonMonsterBase { }

/// <summary>白晴仙子（普通，6~8 转，RW_0084）</summary>
public sealed class Rw_0084 : GuPersonMonsterBase { }

/// <summary>乔丝柳（精英，6~8 转，RW_0085）</summary>
public sealed class Rw_0085 : GuPersonMonsterBase { }

/// <summary>莫利（精英，6~8 转，RW_0086）</summary>
public sealed class Rw_0086 : GuPersonMonsterBase { }

/// <summary>古月一代（普通，6~8 转，RW_0087）</summary>
public sealed class Rw_0087 : GuPersonMonsterBase { }

/// <summary>宋紫星（普通，6~8 转，RW_0088）</summary>
public sealed class Rw_0088 : GuPersonMonsterBase { }

/// <summary>君神光（普通，6~8 转，RW_0089）</summary>
public sealed class Rw_0089 : GuPersonMonsterBase { }

/// <summary>马英杰（普通，6~8 转，RW_0090）</summary>
public sealed class Rw_0090 : GuPersonMonsterBase { }

/// <summary>潘平（精英，6~8 转，RW_0091）</summary>
public sealed class Rw_0091 : GuPersonMonsterBase { }

/// <summary>毛十（普通，6~8 转，RW_0092）</summary>
public sealed class Rw_0092 : GuPersonMonsterBase { }

/// <summary>不是仙（普通，6~8 转，RW_0093）</summary>
public sealed class Rw_0093 : GuPersonMonsterBase { }

/// <summary>毛十二（精英，6~8 转，RW_0094）</summary>
public sealed class Rw_0094 : GuPersonMonsterBase { }

/// <summary>北冥冰魄（普通，6~8 转，RW_0095）</summary>
public sealed class Rw_0095 : GuPersonMonsterBase { }

/// <summary>韩立（精英，6~8 转，RW_0096）</summary>
public sealed class Rw_0096 : GuPersonMonsterBase { }

/// <summary>砚石老人（精英，6~8 转，RW_0097）</summary>
public sealed class Rw_0097 : GuPersonMonsterBase { }

/// <summary>厉煌（普通，6~8 转，RW_0098）</summary>
public sealed class Rw_0098 : GuPersonMonsterBase { }

/// <summary>小蝶（普通，6~8 转，RW_0099）</summary>
public sealed class Rw_0099 : GuPersonMonsterBase { }

/// <summary>王小二（普通，6~8 转，RW_0100）</summary>
public sealed class Rw_0100 : GuPersonMonsterBase { }

/// <summary>自在书生（精英，6~8 转，RW_0101）</summary>
public sealed class Rw_0101 : GuPersonMonsterBase { }

/// <summary>井澜（精英，6~8 转，RW_0102）</summary>
public sealed class Rw_0102 : GuPersonMonsterBase { }

/// <summary>监天塔主（普通，6~8 转，RW_0103）</summary>
public sealed class Rw_0103 : GuPersonMonsterBase { }

/// <summary>毛里球（精英，6~8 转，RW_0104）</summary>
public sealed class Rw_0104 : GuPersonMonsterBase { }

/// <summary>楚瀛（普通，6~8 转，RW_0105）</summary>
public sealed class Rw_0105 : GuPersonMonsterBase { }

/// <summary>常飚（精英，6~8 转，RW_0106）</summary>
public sealed class Rw_0106 : GuPersonMonsterBase { }

/// <summary>五行大法师（精英，6~8 转，RW_0107）</summary>
public sealed class Rw_0107 : GuPersonMonsterBase { }

/// <summary>彭达（精英，6~8 转，RW_0108）</summary>
public sealed class Rw_0108 : GuPersonMonsterBase { }

/// <summary>皮水寒（精英，6~8 转，RW_0109）</summary>
public sealed class Rw_0109 : GuPersonMonsterBase { }

/// <summary>苏白曼（普通，6~8 转，RW_0110）</summary>
public sealed class Rw_0110 : GuPersonMonsterBase { }

/// <summary>太日阳莽（普通，6~8 转，RW_0111）</summary>
public sealed class Rw_0111 : GuPersonMonsterBase { }

/// <summary>任修平（普通，6~8 转，RW_0112）</summary>
public sealed class Rw_0112 : GuPersonMonsterBase { }

/// <summary>房云（普通，6~8 转，RW_0113）</summary>
public sealed class Rw_0113 : GuPersonMonsterBase { }

/// <summary>蒙屠（精英，6~8 转，RW_0114）</summary>
public sealed class Rw_0114 : GuPersonMonsterBase { }

/// <summary>耶律群星（普通，6~8 转，RW_0115）</summary>
public sealed class Rw_0115 : GuPersonMonsterBase { }

/// <summary>周雄信（普通，6~8 转，RW_0116）</summary>
public sealed class Rw_0116 : GuPersonMonsterBase { }

/// <summary>夏飞快（普通，6~8 转，RW_0117）</summary>
public sealed class Rw_0117 : GuPersonMonsterBase { }

/// <summary>铁慕白（普通，6~8 转，RW_0118）</summary>
public sealed class Rw_0118 : GuPersonMonsterBase { }

/// <summary>贺狼子（精英，6~8 转，RW_0119）</summary>
public sealed class Rw_0119 : GuPersonMonsterBase { }

/// <summary>仇九（精英，6~8 转，RW_0120）</summary>
public sealed class Rw_0120 : GuPersonMonsterBase { }

/// <summary>巴德（普通，6~8 转，RW_0121）</summary>
public sealed class Rw_0121 : GuPersonMonsterBase { }

/// <summary>左夜灰（普通，6~8 转，RW_0122）</summary>
public sealed class Rw_0122 : GuPersonMonsterBase { }

/// <summary>陶铸（普通，6~8 转，RW_0123）</summary>
public sealed class Rw_0123 : GuPersonMonsterBase { }

/// <summary>宋启元（普通，6~8 转，RW_0124）</summary>
public sealed class Rw_0124 : GuPersonMonsterBase { }

/// <summary>古月青书（普通，6~8 转，RW_0125）</summary>
public sealed class Rw_0125 : GuPersonMonsterBase { }

/// <summary>墨坦桑（普通，6~8 转，RW_0126）</summary>
public sealed class Rw_0126 : GuPersonMonsterBase { }

/// <summary>李闲（普通，6~8 转，RW_0127）</summary>
public sealed class Rw_0127 : GuPersonMonsterBase { }

/// <summary>黄史上人（普通，6~8 转，RW_0128）</summary>
public sealed class Rw_0128 : GuPersonMonsterBase { }

/// <summary>炎突（普通，6~8 转，RW_0129）</summary>
public sealed class Rw_0129 : GuPersonMonsterBase { }

/// <summary>武安（精英，6~8 转，RW_0130）</summary>
public sealed class Rw_0130 : GuPersonMonsterBase { }

/// <summary>余木蠢（普通，6~8 转，RW_0131）</summary>
public sealed class Rw_0131 : GuPersonMonsterBase { }

/// <summary>魔无天（普通，6~8 转，RW_0132）</summary>
public sealed class Rw_0132 : GuPersonMonsterBase { }

/// <summary>鱼姿（精英，6~8 转，RW_0133）</summary>
public sealed class Rw_0133 : GuPersonMonsterBase { }

/// <summary>古月阴荒（普通，6~8 转，RW_0134）</summary>
public sealed class Rw_0134 : GuPersonMonsterBase { }

/// <summary>风天语（普通，6~8 转，RW_0135）</summary>
public sealed class Rw_0135 : GuPersonMonsterBase { }

/// <summary>铁霸修（普通，6~8 转，RW_0136）</summary>
public sealed class Rw_0136 : GuPersonMonsterBase { }

/// <summary>蜂将（普通，6~8 转，RW_0137）</summary>
public sealed class Rw_0137 : GuPersonMonsterBase { }

/// <summary>任凭（精英，6~8 转，RW_0138）</summary>
public sealed class Rw_0138 : GuPersonMonsterBase { }

/// <summary>七星子（精英，6~8 转，RW_0139）</summary>
public sealed class Rw_0139 : GuPersonMonsterBase { }

/// <summary>古月药姬（精英，6~8 转，RW_0140）</summary>
public sealed class Rw_0140 : GuPersonMonsterBase { }

/// <summary>谢晗沫（普通，6~8 转，RW_0141）</summary>
public sealed class Rw_0141 : GuPersonMonsterBase { }

/// <summary>常极（普通，6~8 转，RW_0142）</summary>
public sealed class Rw_0142 : GuPersonMonsterBase { }

/// <summary>秦百合（普通，6~8 转，RW_0143）</summary>
public sealed class Rw_0143 : GuPersonMonsterBase { }

/// <summary>万紫红（精英，6~8 转，RW_0144）</summary>
public sealed class Rw_0144 : GuPersonMonsterBase { }

/// <summary>不真子（普通，6~8 转，RW_0145）</summary>
public sealed class Rw_0145 : GuPersonMonsterBase { }

/// <summary>赤心行者（普通，6~8 转，RW_0146）</summary>
public sealed class Rw_0146 : GuPersonMonsterBase { }

/// <summary>水魔（普通，6~8 转，RW_0147）</summary>
public sealed class Rw_0147 : GuPersonMonsterBase { }

/// <summary>炎煌雷泽（普通，6~8 转，RW_0148）</summary>
public sealed class Rw_0148 : GuPersonMonsterBase { }

/// <summary>顾六（普通，6~8 转，RW_0149）</summary>
public sealed class Rw_0149 : GuPersonMonsterBase { }

/// <summary>房棱（普通，6~8 转，RW_0150）</summary>
public sealed class Rw_0150 : GuPersonMonsterBase { }

/// <summary>沙枭（精英，6~8 转，RW_0151）</summary>
public sealed class Rw_0151 : GuPersonMonsterBase { }

/// <summary>顾六如（普通，6~8 转，RW_0152）</summary>
public sealed class Rw_0152 : GuPersonMonsterBase { }

/// <summary>石宗（精英，6~8 转，RW_0153）</summary>
public sealed class Rw_0153 : GuPersonMonsterBase { }

/// <summary>张柱（精英，6~8 转，RW_0154）</summary>
public sealed class Rw_0154 : GuPersonMonsterBase { }

/// <summary>华语老仙（普通，6~8 转，RW_0155）</summary>
public sealed class Rw_0155 : GuPersonMonsterBase { }

/// <summary>萧芒（精英，6~8 转，RW_0156）</summary>
public sealed class Rw_0156 : GuPersonMonsterBase { }

/// <summary>袁琼都（普通，6~8 转，RW_0157）</summary>
public sealed class Rw_0157 : GuPersonMonsterBase { }

/// <summary>武独秀（普通，6~8 转，RW_0158）</summary>
public sealed class Rw_0158 : GuPersonMonsterBase { }

/// <summary>九灵仙姑（普通，6~8 转，RW_0159）</summary>
public sealed class Rw_0159 : GuPersonMonsterBase { }

/// <summary>童画（精英，6~8 转，RW_0160）</summary>
public sealed class Rw_0160 : GuPersonMonsterBase { }

/// <summary>铁面神（普通，6~8 转，RW_0161）</summary>
public sealed class Rw_0161 : GuPersonMonsterBase { }

/// <summary>姜钰（普通，6~8 转，RW_0162）</summary>
public sealed class Rw_0162 : GuPersonMonsterBase { }

/// <summary>商火（精英，6~8 转，RW_0163）</summary>
public sealed class Rw_0163 : GuPersonMonsterBase { }

/// <summary>泰琴（普通，6~8 转，RW_0164）</summary>
public sealed class Rw_0164 : GuPersonMonsterBase { }

/// <summary>丁浩（精英，6~8 转，RW_0165）</summary>
public sealed class Rw_0165 : GuPersonMonsterBase { }

/// <summary>唐方明（普通，6~8 转，RW_0166）</summary>
public sealed class Rw_0166 : GuPersonMonsterBase { }

/// <summary>巴十八（普通，6~8 转，RW_0167）</summary>
public sealed class Rw_0167 : GuPersonMonsterBase { }

/// <summary>武八重（精英，6~8 转，RW_0168）</summary>
public sealed class Rw_0168 : GuPersonMonsterBase { }

/// <summary>威灵仰（普通，6~8 转，RW_0169）</summary>
public sealed class Rw_0169 : GuPersonMonsterBase { }

/// <summary>白沧水（精英，6~8 转，RW_0170）</summary>
public sealed class Rw_0170 : GuPersonMonsterBase { }

/// <summary>耶律桑（精英，6~8 转，RW_0171）</summary>
public sealed class Rw_0171 : GuPersonMonsterBase { }

/// <summary>睡姑（普通，6~8 转，RW_0172）</summary>
public sealed class Rw_0172 : GuPersonMonsterBase { }

/// <summary>车尾（普通，6~8 转，RW_0173）</summary>
public sealed class Rw_0173 : GuPersonMonsterBase { }

/// <summary>古月赤练（普通，6~8 转，RW_0174）</summary>
public sealed class Rw_0174 : GuPersonMonsterBase { }

/// <summary>正元老人（精英，6~8 转，RW_0175）</summary>
public sealed class Rw_0175 : GuPersonMonsterBase { }

/// <summary>古业（普通，6~8 转，RW_0176）</summary>
public sealed class Rw_0176 : GuPersonMonsterBase { }

/// <summary>房安蕾（普通，6~8 转，RW_0177）</summary>
public sealed class Rw_0177 : GuPersonMonsterBase { }

/// <summary>汪大仙（普通，6~8 转，RW_0178）</summary>
public sealed class Rw_0178 : GuPersonMonsterBase { }

/// <summary>高碗（精英，6~8 转，RW_0179）</summary>
public sealed class Rw_0179 : GuPersonMonsterBase { }

/// <summary>翠波仙子（普通，6~8 转，RW_0180）</summary>
public sealed class Rw_0180 : GuPersonMonsterBase { }

/// <summary>羽飞（精英，6~8 转，RW_0181）</summary>
public sealed class Rw_0181 : GuPersonMonsterBase { }

/// <summary>廿二平之（普通，6~8 转，RW_0182）</summary>
public sealed class Rw_0182 : GuPersonMonsterBase { }

/// <summary>余艺冶子（精英，6~8 转，RW_0183）</summary>
public sealed class Rw_0183 : GuPersonMonsterBase { }

/// <summary>秘谋人（普通，6~8 转，RW_0184）</summary>
public sealed class Rw_0184 : GuPersonMonsterBase { }

/// <summary>萧七星（精英，6~8 转，RW_0185）</summary>
public sealed class Rw_0185 : GuPersonMonsterBase { }

/// <summary>苏琪涵（精英，6~8 转，RW_0186）</summary>
public sealed class Rw_0186 : GuPersonMonsterBase { }

/// <summary>黑柏（精英，6~8 转，RW_0187）</summary>
public sealed class Rw_0187 : GuPersonMonsterBase { }

/// <summary>肥娘子（普通，6~8 转，RW_0188）</summary>
public sealed class Rw_0188 : GuPersonMonsterBase { }

/// <summary>池规（普通，6~8 转，RW_0189）</summary>
public sealed class Rw_0189 : GuPersonMonsterBase { }

/// <summary>张阴（精英，6~8 转，RW_0190）</summary>
public sealed class Rw_0190 : GuPersonMonsterBase { }

/// <summary>苏怡（精英，6~8 转，RW_0191）</summary>
public sealed class Rw_0191 : GuPersonMonsterBase { }

/// <summary>李好（普通，6~8 转，RW_0192）</summary>
public sealed class Rw_0192 : GuPersonMonsterBase { }

/// <summary>明皓仙子（精英，6~8 转，RW_0193）</summary>
public sealed class Rw_0193 : GuPersonMonsterBase { }

/// <summary>毓秀仙子（普通，6~8 转，RW_0194）</summary>
public sealed class Rw_0194 : GuPersonMonsterBase { }

/// <summary>孙瑶（普通，6~8 转，RW_0195）</summary>
public sealed class Rw_0195 : GuPersonMonsterBase { }

/// <summary>施正义（普通，6~8 转，RW_0196）</summary>
public sealed class Rw_0196 : GuPersonMonsterBase { }

/// <summary>百花（普通，6~8 转，RW_0197）</summary>
public sealed class Rw_0197 : GuPersonMonsterBase { }

/// <summary>房化生（普通，6~8 转，RW_0198）</summary>
public sealed class Rw_0198 : GuPersonMonsterBase { }

/// <summary>唐妙（精英，6~8 转，RW_0199）</summary>
public sealed class Rw_0199 : GuPersonMonsterBase { }

/// <summary>郑灵（普通，6~8 转，RW_0200）</summary>
public sealed class Rw_0200 : GuPersonMonsterBase { }

/// <summary>李君影（普通，6~8 转，RW_0201）</summary>
public sealed class Rw_0201 : GuPersonMonsterBase { }

/// <summary>森海轮回（普通，6~8 转，RW_0202）</summary>
public sealed class Rw_0202 : GuPersonMonsterBase { }

/// <summary>刘长（普通，6~8 转，RW_0203）</summary>
public sealed class Rw_0203 : GuPersonMonsterBase { }

/// <summary>古月方想（普通，6~8 转，RW_0204）</summary>
public sealed class Rw_0204 : GuPersonMonsterBase { }

/// <summary>沐凌澜（普通，6~8 转，RW_0205）</summary>
public sealed class Rw_0205 : GuPersonMonsterBase { }

/// <summary>牛魔（普通，6~8 转，RW_0206）</summary>
public sealed class Rw_0206 : GuPersonMonsterBase { }

/// <summary>古月赤城（普通，6~8 转，RW_0207）</summary>
public sealed class Rw_0207 : GuPersonMonsterBase { }

/// <summary>柳淑仙（普通，6~8 转，RW_0208）</summary>
public sealed class Rw_0208 : GuPersonMonsterBase { }

/// <summary>玄极子（精英，6~8 转，RW_0209）</summary>
public sealed class Rw_0209 : GuPersonMonsterBase { }

/// <summary>轮飞（普通，6~8 转，RW_0210）</summary>
public sealed class Rw_0210 : GuPersonMonsterBase { }

/// <summary>孙湿寒（精英，6~8 转，RW_0211）</summary>
public sealed class Rw_0211 : GuPersonMonsterBase { }

/// <summary>贝草川（普通，6~8 转，RW_0212）</summary>
public sealed class Rw_0212 : GuPersonMonsterBase { }

/// <summary>百莲（普通，6~8 转，RW_0213）</summary>
public sealed class Rw_0213 : GuPersonMonsterBase { }

/// <summary>古月冻土（精英，6~8 转，RW_0214）</summary>
public sealed class Rw_0214 : GuPersonMonsterBase { }

/// <summary>谢宝树（普通，6~8 转，RW_0215）</summary>
public sealed class Rw_0215 : GuPersonMonsterBase { }

/// <summary>万逍（精英，6~8 转，RW_0216）</summary>
public sealed class Rw_0216 : GuPersonMonsterBase { }

/// <summary>冰媛（精英，6~8 转，RW_0217）</summary>
public sealed class Rw_0217 : GuPersonMonsterBase { }

/// <summary>眉公（普通，6~8 转，RW_0218）</summary>
public sealed class Rw_0218 : GuPersonMonsterBase { }

/// <summary>万豪光（普通，6~8 转，RW_0219）</summary>
public sealed class Rw_0219 : GuPersonMonsterBase { }

/// <summary>罗木子（普通，6~8 转，RW_0220）</summary>
public sealed class Rw_0220 : GuPersonMonsterBase { }

/// <summary>夜天狼君（精英，6~8 转，RW_0221）</summary>
public sealed class Rw_0221 : GuPersonMonsterBase { }

/// <summary>阴六公（普通，6~8 转，RW_0222）</summary>
public sealed class Rw_0222 : GuPersonMonsterBase { }

/// <summary>阮丹（普通，6~8 转，RW_0223）</summary>
public sealed class Rw_0223 : GuPersonMonsterBase { }

/// <summary>武辽（普通，6~8 转，RW_0224）</summary>
public sealed class Rw_0224 : GuPersonMonsterBase { }

/// <summary>百生（精英，6~8 转，RW_0225）</summary>
public sealed class Rw_0225 : GuPersonMonsterBase { }

/// <summary>卫德馨（普通，6~8 转，RW_0226）</summary>
public sealed class Rw_0226 : GuPersonMonsterBase { }

/// <summary>夜叉龙帅（普通，6~8 转，RW_0227）</summary>
public sealed class Rw_0227 : GuPersonMonsterBase { }

/// <summary>石忠（普通，6~8 转，RW_0228）</summary>
public sealed class Rw_0228 : GuPersonMonsterBase { }

/// <summary>萧炎（普通，6~8 转，RW_0229）</summary>
public sealed class Rw_0229 : GuPersonMonsterBase { }

/// <summary>沈翠（普通，6~8 转，RW_0230）</summary>
public sealed class Rw_0230 : GuPersonMonsterBase { }

/// <summary>炼九生（精英，6~8 转，RW_0231）</summary>
public sealed class Rw_0231 : GuPersonMonsterBase { }

/// <summary>铜公（普通，6~8 转，RW_0232）</summary>
public sealed class Rw_0232 : GuPersonMonsterBase { }

/// <summary>素手医师（精英，6~8 转，RW_0233）</summary>
public sealed class Rw_0233 : GuPersonMonsterBase { }

/// <summary>武雨伯（普通，6~8 转，RW_0234）</summary>
public sealed class Rw_0234 : GuPersonMonsterBase { }

/// <summary>秦娟（精英，6~8 转，RW_0235）</summary>
public sealed class Rw_0235 : GuPersonMonsterBase { }

/// <summary>刘浩（精英，6~8 转，RW_0236）</summary>
public sealed class Rw_0236 : GuPersonMonsterBase { }

/// <summary>巫鬼（精英，6~8 转，RW_0237）</summary>
public sealed class Rw_0237 : GuPersonMonsterBase { }

/// <summary>荣欣（普通，6~8 转，RW_0238）</summary>
public sealed class Rw_0238 : GuPersonMonsterBase { }

/// <summary>百战猎（普通，6~8 转，RW_0239）</summary>
public sealed class Rw_0239 : GuPersonMonsterBase { }

/// <summary>韩东（普通，6~8 转，RW_0240）</summary>
public sealed class Rw_0240 : GuPersonMonsterBase { }

/// <summary>陆青冥（普通，6~8 转，RW_0241）</summary>
public sealed class Rw_0241 : GuPersonMonsterBase { }

/// <summary>火工龙头（精英，6~8 转，RW_0242）</summary>
public sealed class Rw_0242 : GuPersonMonsterBase { }

/// <summary>花子（普通，6~8 转，RW_0243）</summary>
public sealed class Rw_0243 : GuPersonMonsterBase { }

/// <summary>乔志材（精英，6~8 转，RW_0244）</summary>
public sealed class Rw_0244 : GuPersonMonsterBase { }

/// <summary>铁区中（普通，6~8 转，RW_0245）</summary>
public sealed class Rw_0245 : GuPersonMonsterBase { }

/// <summary>夏琢磨（普通，6~8 转，RW_0246）</summary>
public sealed class Rw_0246 : GuPersonMonsterBase { }

/// <summary>土头驮（普通，6~8 转，RW_0247）</summary>
public sealed class Rw_0247 : GuPersonMonsterBase { }

/// <summary>百陌行（普通，6~8 转，RW_0248）</summary>
public sealed class Rw_0248 : GuPersonMonsterBase { }

/// <summary>苍郁仙子（普通，6~8 转，RW_0249）</summary>
public sealed class Rw_0249 : GuPersonMonsterBase { }

/// <summary>王明月（精英，6~8 转，RW_0250）</summary>
public sealed class Rw_0250 : GuPersonMonsterBase { }

/// <summary>鹰姬（精英，6~8 转，RW_0251）</summary>
public sealed class Rw_0251 : GuPersonMonsterBase { }

/// <summary>四旬子（精英，6~8 转，RW_0252）</summary>
public sealed class Rw_0252 : GuPersonMonsterBase { }

/// <summary>龙青天（精英，6~8 转，RW_0253）</summary>
public sealed class Rw_0253 : GuPersonMonsterBase { }

/// <summary>魏无伤（普通，6~8 转，RW_0254）</summary>
public sealed class Rw_0254 : GuPersonMonsterBase { }

/// <summary>威猛老者（普通，6~8 转，RW_0255）</summary>
public sealed class Rw_0255 : GuPersonMonsterBase { }

/// <summary>赵普（精英，6~8 转，RW_0256）</summary>
public sealed class Rw_0256 : GuPersonMonsterBase { }

/// <summary>青岳至诚（普通，6~8 转，RW_0257）</summary>
public sealed class Rw_0257 : GuPersonMonsterBase { }

/// <summary>胖山（普通，6~8 转，RW_0258）</summary>
public sealed class Rw_0258 : GuPersonMonsterBase { }

/// <summary>宫婉婷（精英，6~8 转，RW_0259）</summary>
public sealed class Rw_0259 : GuPersonMonsterBase { }

/// <summary>洪极子（精英，6~8 转，RW_0260）</summary>
public sealed class Rw_0260 : GuPersonMonsterBase { }

/// <summary>商嘲风（普通，6~8 转，RW_0261）</summary>
public sealed class Rw_0261 : GuPersonMonsterBase { }

/// <summary>若离（精英，6~8 转，RW_0262）</summary>
public sealed class Rw_0262 : GuPersonMonsterBase { }

/// <summary>商囚牛（普通，6~8 转，RW_0263）</summary>
public sealed class Rw_0263 : GuPersonMonsterBase { }

/// <summary>森雷洞主（精英，6~8 转，RW_0264）</summary>
public sealed class Rw_0264 : GuPersonMonsterBase { }

/// <summary>八极子（普通，6~8 转，RW_0265）</summary>
public sealed class Rw_0265 : GuPersonMonsterBase { }

/// <summary>万良翰（普通，6~8 转，RW_0266）</summary>
public sealed class Rw_0266 : GuPersonMonsterBase { }

/// <summary>图事成（普通，6~8 转，RW_0267）</summary>
public sealed class Rw_0267 : GuPersonMonsterBase { }

/// <summary>雪无痕（精英，6~8 转，RW_0268）</summary>
public sealed class Rw_0268 : GuPersonMonsterBase { }

/// <summary>土基（普通，6~8 转，RW_0269）</summary>
public sealed class Rw_0269 : GuPersonMonsterBase { }

/// <summary>炎荒（普通，6~8 转，RW_0270）</summary>
public sealed class Rw_0270 : GuPersonMonsterBase { }

/// <summary>巴圈风（普通，6~8 转，RW_0271）</summary>
public sealed class Rw_0271 : GuPersonMonsterBase { }

/// <summary>商青青（精英，6~8 转，RW_0272）</summary>
public sealed class Rw_0272 : GuPersonMonsterBase { }

/// <summary>绿蚁居士（普通，6~8 转，RW_0273）</summary>
public sealed class Rw_0273 : GuPersonMonsterBase { }

/// <summary>汤雄（普通，6~8 转，RW_0274）</summary>
public sealed class Rw_0274 : GuPersonMonsterBase { }

/// <summary>东破空（普通，6~8 转，RW_0275）</summary>
public sealed class Rw_0275 : GuPersonMonsterBase { }

/// <summary>刘勇（普通，6~8 转，RW_0276）</summary>
public sealed class Rw_0276 : GuPersonMonsterBase { }

/// <summary>蓝鳞（精英，6~8 转，RW_0277）</summary>
public sealed class Rw_0277 : GuPersonMonsterBase { }

/// <summary>青岳安（普通，6~8 转，RW_0278）</summary>
public sealed class Rw_0278 : GuPersonMonsterBase { }

/// <summary>阴婆（普通，6~8 转，RW_0279）</summary>
public sealed class Rw_0279 : GuPersonMonsterBase { }

/// <summary>刘萝（精英，6~8 转，RW_0280）</summary>
public sealed class Rw_0280 : GuPersonMonsterBase { }

/// <summary>蒙自在（精英，6~8 转，RW_0281）</summary>
public sealed class Rw_0281 : GuPersonMonsterBase { }

/// <summary>沙黄（精英，6~8 转，RW_0282）</summary>
public sealed class Rw_0282 : GuPersonMonsterBase { }

/// <summary>樊西流（普通，6~8 转，RW_0283）</summary>
public sealed class Rw_0283 : GuPersonMonsterBase { }

/// <summary>容婆（普通，6~8 转，RW_0284）</summary>
public sealed class Rw_0284 : GuPersonMonsterBase { }

/// <summary>骷魔（普通，6~8 转，RW_0285）</summary>
public sealed class Rw_0285 : GuPersonMonsterBase { }

/// <summary>从严（普通，6~8 转，RW_0286）</summary>
public sealed class Rw_0286 : GuPersonMonsterBase { }

/// <summary>沙婆婆（普通，6~8 转，RW_0287）</summary>
public sealed class Rw_0287 : GuPersonMonsterBase { }

/// <summary>费雾（精英，6~8 转，RW_0288）</summary>
public sealed class Rw_0288 : GuPersonMonsterBase { }

/// <summary>大藏仙人（普通，6~8 转，RW_0289）</summary>
public sealed class Rw_0289 : GuPersonMonsterBase { }

/// <summary>百足卫（普通，6~8 转，RW_0290）</summary>
public sealed class Rw_0290 : GuPersonMonsterBase { }

/// <summary>姚葛辟（普通，6~8 转，RW_0291）</summary>
public sealed class Rw_0291 : GuPersonMonsterBase { }

/// <summary>古月药乐（普通，6~8 转，RW_0292）</summary>
public sealed class Rw_0292 : GuPersonMonsterBase { }

/// <summary>糜蓝光（精英，6~8 转，RW_0293）</summary>
public sealed class Rw_0293 : GuPersonMonsterBase { }

/// <summary>苏光（普通，6~8 转，RW_0294）</summary>
public sealed class Rw_0294 : GuPersonMonsterBase { }

/// <summary>天难老怪（普通，6~8 转，RW_0295）</summary>
public sealed class Rw_0295 : GuPersonMonsterBase { }

/// <summary>逍遥智心（普通，6~8 转，RW_0296）</summary>
public sealed class Rw_0296 : GuPersonMonsterBase { }

/// <summary>努尔鼓（精英，6~8 转，RW_0297）</summary>
public sealed class Rw_0297 : GuPersonMonsterBase { }

/// <summary>孙元化（普通，6~8 转，RW_0298）</summary>
public sealed class Rw_0298 : GuPersonMonsterBase { }

/// <summary>慕容青丝（普通，6~8 转，RW_0299）</summary>
public sealed class Rw_0299 : GuPersonMonsterBase { }

/// <summary>红玉散人（普通，6~8 转，RW_0300）</summary>
public sealed class Rw_0300 : GuPersonMonsterBase { }

/// <summary>大智仙母（普通，6~8 转，RW_0301）</summary>
public sealed class Rw_0301 : GuPersonMonsterBase { }

/// <summary>李逍遥（精英，6~8 转，RW_0302）</summary>
public sealed class Rw_0302 : GuPersonMonsterBase { }

/// <summary>张飞熊（精英，6~8 转，RW_0303）</summary>
public sealed class Rw_0303 : GuPersonMonsterBase { }

/// <summary>商螭吻（精英，6~8 转，RW_0304）</summary>
public sealed class Rw_0304 : GuPersonMonsterBase { }

/// <summary>武罚（普通，6~8 转，RW_0305）</summary>
public sealed class Rw_0305 : GuPersonMonsterBase { }

/// <summary>廿二富（普通，6~8 转，RW_0306）</summary>
public sealed class Rw_0306 : GuPersonMonsterBase { }

/// <summary>蒙召（普通，6~8 转，RW_0307）</summary>
public sealed class Rw_0307 : GuPersonMonsterBase { }

/// <summary>谭武枫（普通，6~8 转，RW_0308）</summary>
public sealed class Rw_0308 : GuPersonMonsterBase { }

/// <summary>天都神君（精英，6~8 转，RW_0309）</summary>
public sealed class Rw_0309 : GuPersonMonsterBase { }

/// <summary>方槐（精英，6~8 转，RW_0310）</summary>
public sealed class Rw_0310 : GuPersonMonsterBase { }

/// <summary>包同（精英，6~8 转，RW_0311）</summary>
public sealed class Rw_0311 : GuPersonMonsterBase { }

/// <summary>拜月碗（普通，6~8 转，RW_0312）</summary>
public sealed class Rw_0312 : GuPersonMonsterBase { }

/// <summary>何春秋（普通，6~8 转，RW_0313）</summary>
public sealed class Rw_0313 : GuPersonMonsterBase { }

/// <summary>陈大江（普通，6~8 转，RW_0314）</summary>
public sealed class Rw_0314 : GuPersonMonsterBase { }

/// <summary>丹羽（普通，6~8 转，RW_0315）</summary>
public sealed class Rw_0315 : GuPersonMonsterBase { }

/// <summary>万追青（普通，6~8 转，RW_0316）</summary>
public sealed class Rw_0316 : GuPersonMonsterBase { }

/// <summary>金毛仙王（普通，6~8 转，RW_0317）</summary>
public sealed class Rw_0317 : GuPersonMonsterBase { }

/// <summary>商蒲牢（普通，6~8 转，RW_0318）</summary>
public sealed class Rw_0318 : GuPersonMonsterBase { }

/// <summary>黑书（普通，6~8 转，RW_0319）</summary>
public sealed class Rw_0319 : GuPersonMonsterBase { }

/// <summary>房沉（普通，6~8 转，RW_0320）</summary>
public sealed class Rw_0320 : GuPersonMonsterBase { }

/// <summary>古月赤钟（普通，6~8 转，RW_0321）</summary>
public sealed class Rw_0321 : GuPersonMonsterBase { }

/// <summary>雷坦（普通，6~8 转，RW_0322）</summary>
public sealed class Rw_0322 : GuPersonMonsterBase { }

/// <summary>石淼（精英，6~8 转，RW_0323）</summary>
public sealed class Rw_0323 : GuPersonMonsterBase { }

/// <summary>灰骨才子（普通，6~8 转，RW_0324）</summary>
public sealed class Rw_0324 : GuPersonMonsterBase { }

/// <summary>陈鑫（普通，6~8 转，RW_0325）</summary>
public sealed class Rw_0325 : GuPersonMonsterBase { }

/// <summary>商无界（普通，6~8 转，RW_0326）</summary>
public sealed class Rw_0326 : GuPersonMonsterBase { }

/// <summary>商赑屃（精英，6~8 转，RW_0327）</summary>
public sealed class Rw_0327 : GuPersonMonsterBase { }

/// <summary>耶律恢弘（精英，6~8 转，RW_0328）</summary>
public sealed class Rw_0328 : GuPersonMonsterBase { }

/// <summary>刘灰（精英，6~8 转，RW_0329）</summary>
public sealed class Rw_0329 : GuPersonMonsterBase { }

/// <summary>翼冲（普通，6~8 转，RW_0330）</summary>
public sealed class Rw_0330 : GuPersonMonsterBase { }

/// <summary>古霆（普通，6~8 转，RW_0331）</summary>
public sealed class Rw_0331 : GuPersonMonsterBase { }

/// <summary>羊枯（普通，6~8 转，RW_0332）</summary>
public sealed class Rw_0332 : GuPersonMonsterBase { }

/// <summary>戚发（精英，6~8 转，RW_0333）</summary>
public sealed class Rw_0333 : GuPersonMonsterBase { }

/// <summary>丹乔（普通，6~8 转，RW_0334）</summary>
public sealed class Rw_0334 : GuPersonMonsterBase { }

/// <summary>朱雀儿（普通，6~8 转，RW_0335）</summary>
public sealed class Rw_0335 : GuPersonMonsterBase { }

/// <summary>雄风（普通，6~8 转，RW_0336）</summary>
public sealed class Rw_0336 : GuPersonMonsterBase { }

/// <summary>虎杖（普通，6~8 转，RW_0337）</summary>
public sealed class Rw_0337 : GuPersonMonsterBase { }

/// <summary>赵山河（普通，6~8 转，RW_0338）</summary>
public sealed class Rw_0338 : GuPersonMonsterBase { }

/// <summary>三羽童人（普通，6~8 转，RW_0339）</summary>
public sealed class Rw_0339 : GuPersonMonsterBase { }

/// <summary>努尔暴雄（普通，6~8 转，RW_0340）</summary>
public sealed class Rw_0340 : GuPersonMonsterBase { }

/// <summary>凌梅仙子（普通，6~8 转，RW_0341）</summary>
public sealed class Rw_0341 : GuPersonMonsterBase { }

/// <summary>夏擎苍（普通，6~8 转，RW_0342）</summary>
public sealed class Rw_0342 : GuPersonMonsterBase { }

/// <summary>唐烂柯（精英，6~8 转，RW_0343）</summary>
public sealed class Rw_0343 : GuPersonMonsterBase { }

/// <summary>赤鳞（普通，6~8 转，RW_0344）</summary>
public sealed class Rw_0344 : GuPersonMonsterBase { }

/// <summary>刘流溜（精英，6~8 转，RW_0345）</summary>
public sealed class Rw_0345 : GuPersonMonsterBase { }

/// <summary>白海沙陀（普通，6~8 转，RW_0346）</summary>
public sealed class Rw_0346 : GuPersonMonsterBase { }

/// <summary>玉珠子（普通，6~8 转，RW_0347）</summary>
public sealed class Rw_0347 : GuPersonMonsterBase { }

/// <summary>应生机（普通，6~8 转，RW_0348）</summary>
public sealed class Rw_0348 : GuPersonMonsterBase { }

/// <summary>星罗小仙（普通，6~8 转，RW_0349）</summary>
public sealed class Rw_0349 : GuPersonMonsterBase { }

/// <summary>赵大牛（普通，6~8 转，RW_0350）</summary>
public sealed class Rw_0350 : GuPersonMonsterBase { }

/// <summary>半月蛮师（普通，6~8 转，RW_0351）</summary>
public sealed class Rw_0351 : GuPersonMonsterBase { }

/// <summary>廿二一方（普通，6~8 转，RW_0352）</summary>
public sealed class Rw_0352 : GuPersonMonsterBase { }

/// <summary>罗然（精英，6~8 转，RW_0353）</summary>
public sealed class Rw_0353 : GuPersonMonsterBase { }

/// <summary>七次郎（普通，6~8 转，RW_0354）</summary>
public sealed class Rw_0354 : GuPersonMonsterBase { }

/// <summary>旋空童子（普通，6~8 转，RW_0355）</summary>
public sealed class Rw_0355 : GuPersonMonsterBase { }

/// <summary>东方晴雨（精英，6~8 转，RW_0356）</summary>
public sealed class Rw_0356 : GuPersonMonsterBase { }

/// <summary>陈振翅（普通，6~8 转，RW_0357）</summary>
public sealed class Rw_0357 : GuPersonMonsterBase { }

/// <summary>璇光坑（普通，6~8 转，RW_0358）</summary>
public sealed class Rw_0358 : GuPersonMonsterBase { }

/// <summary>虎魔上人（普通，6~8 转，RW_0359）</summary>
public sealed class Rw_0359 : GuPersonMonsterBase { }

/// <summary>翼扬（精英，6~8 转，RW_0360）</summary>
public sealed class Rw_0360 : GuPersonMonsterBase { }

/// <summary>张平（普通，6~8 转，RW_0361）</summary>
public sealed class Rw_0361 : GuPersonMonsterBase { }

/// <summary>耶律小金（普通，6~8 转，RW_0362）</summary>
public sealed class Rw_0362 : GuPersonMonsterBase { }

/// <summary>乔波（普通，6~8 转，RW_0363）</summary>
public sealed class Rw_0363 : GuPersonMonsterBase { }

/// <summary>东方万休（普通，6~8 转，RW_0364）</summary>
public sealed class Rw_0364 : GuPersonMonsterBase { }

/// <summary>玉露仙子（精英，6~8 转，RW_0365）</summary>
public sealed class Rw_0365 : GuPersonMonsterBase { }

/// <summary>郑青（普通，6~8 转，RW_0366）</summary>
public sealed class Rw_0366 : GuPersonMonsterBase { }

/// <summary>扬子河（普通，6~8 转，RW_0367）</summary>
public sealed class Rw_0367 : GuPersonMonsterBase { }

/// <summary>卫玉书（普通，6~8 转，RW_0368）</summary>
public sealed class Rw_0368 : GuPersonMonsterBase { }

/// <summary>都敏俊（普通，6~8 转，RW_0369）</summary>
public sealed class Rw_0369 : GuPersonMonsterBase { }

/// <summary>步素莲（普通，6~8 转，RW_0370）</summary>
public sealed class Rw_0370 : GuPersonMonsterBase { }

/// <summary>姚耕（普通，6~8 转，RW_0371）</summary>
public sealed class Rw_0371 : GuPersonMonsterBase { }

/// <summary>单于中二（普通，6~8 转，RW_0372）</summary>
public sealed class Rw_0372 : GuPersonMonsterBase { }

/// <summary>虱侯（普通，6~8 转，RW_0373）</summary>
public sealed class Rw_0373 : GuPersonMonsterBase { }

/// <summary>戎豪（普通，6~8 转，RW_0374）</summary>
public sealed class Rw_0374 : GuPersonMonsterBase { }

/// <summary>沈笑（普通，6~8 转，RW_0375）</summary>
public sealed class Rw_0375 : GuPersonMonsterBase { }

/// <summary>巫马杨（普通，6~8 转，RW_0376）</summary>
public sealed class Rw_0376 : GuPersonMonsterBase { }

/// <summary>旬果子（普通，6~8 转，RW_0377）</summary>
public sealed class Rw_0377 : GuPersonMonsterBase { }

/// <summary>丰雅仙子（普通，6~8 转，RW_0378）</summary>
public sealed class Rw_0378 : GuPersonMonsterBase { }

/// <summary>金箍仙王（精英，6~8 转，RW_0379）</summary>
public sealed class Rw_0379 : GuPersonMonsterBase { }

/// <summary>雄土（普通，6~8 转，RW_0380）</summary>
public sealed class Rw_0380 : GuPersonMonsterBase { }

/// <summary>幽兰仙子（普通，6~8 转，RW_0381）</summary>
public sealed class Rw_0381 : GuPersonMonsterBase { }

/// <summary>铁白棋（普通，6~8 转，RW_0382）</summary>
public sealed class Rw_0382 : GuPersonMonsterBase { }

/// <summary>炎军（普通，6~8 转，RW_0383）</summary>
public sealed class Rw_0383 : GuPersonMonsterBase { }

/// <summary>武原句（普通，6~8 转，RW_0384）</summary>
public sealed class Rw_0384 : GuPersonMonsterBase { }

/// <summary>步飞烟（普通，6~8 转，RW_0385）</summary>
public sealed class Rw_0385 : GuPersonMonsterBase { }

/// <summary>九鬼指（精英，6~8 转，RW_0386）</summary>
public sealed class Rw_0386 : GuPersonMonsterBase { }

/// <summary>尸爆雷王（普通，6~8 转，RW_0387）</summary>
public sealed class Rw_0387 : GuPersonMonsterBase { }

/// <summary>武艺髯（普通，6~8 转，RW_0388）</summary>
public sealed class Rw_0388 : GuPersonMonsterBase { }

/// <summary>玉阳子（普通，6~8 转，RW_0389）</summary>
public sealed class Rw_0389 : GuPersonMonsterBase { }

/// <summary>青森大圣（普通，6~8 转，RW_0390）</summary>
public sealed class Rw_0390 : GuPersonMonsterBase { }

/// <summary>七幻魔仙（普通，6~8 转，RW_0391）</summary>
public sealed class Rw_0391 : GuPersonMonsterBase { }

/// <summary>侯耀（精英，6~8 转，RW_0392）</summary>
public sealed class Rw_0392 : GuPersonMonsterBase { }

/// <summary>巴桃（普通，6~8 转，RW_0393）</summary>
public sealed class Rw_0393 : GuPersonMonsterBase { }

/// <summary>铁义（普通，6~8 转，RW_0394）</summary>
public sealed class Rw_0394 : GuPersonMonsterBase { }

/// <summary>夏正清（精英，6~8 转，RW_0395）</summary>
public sealed class Rw_0395 : GuPersonMonsterBase { }

/// <summary>游仙子（普通，6~8 转，RW_0396）</summary>
public sealed class Rw_0396 : GuPersonMonsterBase { }

/// <summary>野樵子（普通，6~8 转，RW_0397）</summary>
public sealed class Rw_0397 : GuPersonMonsterBase { }

/// <summary>戚裁（精英，6~8 转，RW_0398）</summary>
public sealed class Rw_0398 : GuPersonMonsterBase { }

/// <summary>黄泉翁（精英，6~8 转，RW_0399）</summary>
public sealed class Rw_0399 : GuPersonMonsterBase { }

/// <summary>袁让尊（普通，6~8 转，RW_0400）</summary>
public sealed class Rw_0400 : GuPersonMonsterBase { }

/// <summary>翼渔（普通，6~8 转，RW_0401）</summary>
public sealed class Rw_0401 : GuPersonMonsterBase { }

/// <summary>赵淑野（普通，6~8 转，RW_0402）</summary>
public sealed class Rw_0402 : GuPersonMonsterBase { }

/// <summary>商狻猊（精英，6~8 转，RW_0403）</summary>
public sealed class Rw_0403 : GuPersonMonsterBase { }

/// <summary>商负屃（普通，6~8 转，RW_0404）</summary>
public sealed class Rw_0404 : GuPersonMonsterBase { }

/// <summary>关神照（普通，6~8 转，RW_0405）</summary>
public sealed class Rw_0405 : GuPersonMonsterBase { }

/// <summary>龙胆魔君（普通，6~8 转，RW_0406）</summary>
public sealed class Rw_0406 : GuPersonMonsterBase { }

/// <summary>东方玉（普通，6~8 转，RW_0407）</summary>
public sealed class Rw_0407 : GuPersonMonsterBase { }

/// <summary>毛三（普通，6~8 转，RW_0408）</summary>
public sealed class Rw_0408 : GuPersonMonsterBase { }

/// <summary>慕容刚（精英，6~8 转，RW_0409）</summary>
public sealed class Rw_0409 : GuPersonMonsterBase { }

/// <summary>翼南门（普通，6~8 转，RW_0410）</summary>
public sealed class Rw_0410 : GuPersonMonsterBase { }

/// <summary>树止戈（普通，6~8 转，RW_0411）</summary>
public sealed class Rw_0411 : GuPersonMonsterBase { }

/// <summary>努尔倩（普通，6~8 转，RW_0412）</summary>
public sealed class Rw_0412 : GuPersonMonsterBase { }

/// <summary>铁心剑（普通，6~8 转，RW_0413）</summary>
public sealed class Rw_0413 : GuPersonMonsterBase { }

/// <summary>慕容尽孝（普通，6~8 转，RW_0414）</summary>
public sealed class Rw_0414 : GuPersonMonsterBase { }

/// <summary>药元婴（精英，6~8 转，RW_0415）</summary>
public sealed class Rw_0415 : GuPersonMonsterBase { }

/// <summary>雄火（普通，6~8 转，RW_0416）</summary>
public sealed class Rw_0416 : GuPersonMonsterBase { }

/// <summary>戚进（普通，6~8 转，RW_0417）</summary>
public sealed class Rw_0417 : GuPersonMonsterBase { }

/// <summary>巴熊（精英，6~8 转，RW_0418）</summary>
public sealed class Rw_0418 : GuPersonMonsterBase { }

/// <summary>绝空神母（普通，6~8 转，RW_0419）</summary>
public sealed class Rw_0419 : GuPersonMonsterBase { }

/// <summary>千竹仙（普通，6~8 转，RW_0420）</summary>
public sealed class Rw_0420 : GuPersonMonsterBase { }

/// <summary>命河谷主（精英，6~8 转，RW_0421）</summary>
public sealed class Rw_0421 : GuPersonMonsterBase { }

/// <summary>廿二农夫（普通，6~8 转，RW_0422）</summary>
public sealed class Rw_0422 : GuPersonMonsterBase { }

/// <summary>宋钟（普通，6~8 转，RW_0423）</summary>
public sealed class Rw_0423 : GuPersonMonsterBase { }

/// <summary>沈泣（普通，6~8 转，RW_0424）</summary>
public sealed class Rw_0424 : GuPersonMonsterBase { }

/// <summary>易酒仙姑（普通，6~8 转，RW_0425）</summary>
public sealed class Rw_0425 : GuPersonMonsterBase { }

/// <summary>谢凝思（普通，6~8 转，RW_0426）</summary>
public sealed class Rw_0426 : GuPersonMonsterBase { }

/// <summary>蒙逼（普通，6~8 转，RW_0427）</summary>
public sealed class Rw_0427 : GuPersonMonsterBase { }

/// <summary>商乖离（精英，6~8 转，RW_0428）</summary>
public sealed class Rw_0428 : GuPersonMonsterBase { }

/// <summary>傲雪仙子（普通，6~8 转，RW_0429）</summary>
public sealed class Rw_0429 : GuPersonMonsterBase { }

/// <summary>沉槐子（精英，6~8 转，RW_0430）</summary>
public sealed class Rw_0430 : GuPersonMonsterBase { }

/// <summary>圭坜（普通，6~8 转，RW_0431）</summary>
public sealed class Rw_0431 : GuPersonMonsterBase { }

/// <summary>残阳老祖（普通，6~8 转，RW_0432）</summary>
public sealed class Rw_0432 : GuPersonMonsterBase { }

/// <summary>花蝶仙子（普通，6~8 转，RW_0433）</summary>
public sealed class Rw_0433 : GuPersonMonsterBase { }

/// <summary>夏流佩（普通，6~8 转，RW_0434）</summary>
public sealed class Rw_0434 : GuPersonMonsterBase { }

/// <summary>阿青（普通，6~8 转，RW_0435）</summary>
public sealed class Rw_0435 : GuPersonMonsterBase { }

/// <summary>朴万刀（普通，6~8 转，RW_0436）</summary>
public sealed class Rw_0436 : GuPersonMonsterBase { }

/// <summary>桑心夫人（普通，6~8 转，RW_0437）</summary>
public sealed class Rw_0437 : GuPersonMonsterBase { }

/// <summary>毛一（精英，6~8 转，RW_0438）</summary>
public sealed class Rw_0438 : GuPersonMonsterBase { }

/// <summary>毛四（普通，6~8 转，RW_0439）</summary>
public sealed class Rw_0439 : GuPersonMonsterBase { }

/// <summary>章丽（普通，6~8 转，RW_0440）</summary>
public sealed class Rw_0440 : GuPersonMonsterBase { }

/// <summary>苏伦（普通，6~8 转，RW_0441）</summary>
public sealed class Rw_0441 : GuPersonMonsterBase { }

/// <summary>厉薪（普通，6~8 转，RW_0442）</summary>
public sealed class Rw_0442 : GuPersonMonsterBase { }

/// <summary>中旬子（精英，6~8 转，RW_0443）</summary>
public sealed class Rw_0443 : GuPersonMonsterBase { }

/// <summary>李飞乐（普通，6~8 转，RW_0444）</summary>
public sealed class Rw_0444 : GuPersonMonsterBase { }

/// <summary>八臂仙人（普通，6~8 转，RW_0445）</summary>
public sealed class Rw_0445 : GuPersonMonsterBase { }

/// <summary>水尼（普通，6~8 转，RW_0446）</summary>
public sealed class Rw_0446 : GuPersonMonsterBase { }

/// <summary>怜香仙子（普通，6~8 转，RW_0447）</summary>
public sealed class Rw_0447 : GuPersonMonsterBase { }

/// <summary>袁贲（普通，6~8 转，RW_0448）</summary>
public sealed class Rw_0448 : GuPersonMonsterBase { }

/// <summary>公良柏（普通，6~8 转，RW_0449）</summary>
public sealed class Rw_0449 : GuPersonMonsterBase { }

/// <summary>齐云天（普通，6~8 转，RW_0450）</summary>
public sealed class Rw_0450 : GuPersonMonsterBase { }

/// <summary>弯月仙子（普通，6~8 转，RW_0451）</summary>
public sealed class Rw_0451 : GuPersonMonsterBase { }

/// <summary>旱魃炎（普通，6~8 转，RW_0452）</summary>
public sealed class Rw_0452 : GuPersonMonsterBase { }

/// <summary>夜治（普通，6~8 转，RW_0453）</summary>
public sealed class Rw_0453 : GuPersonMonsterBase { }

/// <summary>彩石仙妃（普通，6~8 转，RW_0454）</summary>
public sealed class Rw_0454 : GuPersonMonsterBase { }

/// <summary>商貔貅（精英，6~8 转，RW_0455）</summary>
public sealed class Rw_0455 : GuPersonMonsterBase { }

/// <summary>黑魔（普通，6~8 转，RW_0456）</summary>
public sealed class Rw_0456 : GuPersonMonsterBase { }

/// <summary>红袖（普通，6~8 转，RW_0457）</summary>
public sealed class Rw_0457 : GuPersonMonsterBase { }

/// <summary>商狴犴（精英，6~8 转，RW_0458）</summary>
public sealed class Rw_0458 : GuPersonMonsterBase { }

/// <summary>添香（普通，6~8 转，RW_0459）</summary>
public sealed class Rw_0459 : GuPersonMonsterBase { }

/// <summary>郭荣（普通，6~8 转，RW_0460）</summary>
public sealed class Rw_0460 : GuPersonMonsterBase { }

/// <summary>毛五（普通，6~8 转，RW_0461）</summary>
public sealed class Rw_0461 : GuPersonMonsterBase { }

/// <summary>毛七（普通，6~8 转，RW_0462）</summary>
public sealed class Rw_0462 : GuPersonMonsterBase { }

/// <summary>乌马杨（普通，6~8 转，RW_0463）</summary>
public sealed class Rw_0463 : GuPersonMonsterBase { }

/// <summary>阿雅（普通，6~8 转，RW_0464）</summary>
public sealed class Rw_0464 : GuPersonMonsterBase { }

/// <summary>姚天（普通，6~8 转，RW_0465）</summary>
public sealed class Rw_0465 : GuPersonMonsterBase { }

/// <summary>林三痴（普通，6~8 转，RW_0466）</summary>
public sealed class Rw_0466 : GuPersonMonsterBase { }

/// <summary>金珠仙王（普通，6~8 转，RW_0467）</summary>
public sealed class Rw_0467 : GuPersonMonsterBase { }

/// <summary>疾云天仙（普通，6~8 转，RW_0468）</summary>
public sealed class Rw_0468 : GuPersonMonsterBase { }

/// <summary>蒙家强（普通，6~8 转，RW_0469）</summary>
public sealed class Rw_0469 : GuPersonMonsterBase { }

/// <summary>柏廉（普通，6~8 转，RW_0470）</summary>
public sealed class Rw_0470 : GuPersonMonsterBase { }

/// <summary>铁军剑（普通，6~8 转，RW_0471）</summary>
public sealed class Rw_0471 : GuPersonMonsterBase { }

/// <summary>史悠彦（普通，6~8 转，RW_0472）</summary>
public sealed class Rw_0472 : GuPersonMonsterBase { }

/// <summary>单于下三（普通，6~8 转，RW_0473）</summary>
public sealed class Rw_0473 : GuPersonMonsterBase { }

/// <summary>毛八（普通，6~8 转，RW_0474）</summary>
public sealed class Rw_0474 : GuPersonMonsterBase { }

/// <summary>古月藻榭（普通，6~8 转，RW_0475）</summary>
public sealed class Rw_0475 : GuPersonMonsterBase { }

/// <summary>人物池全部怪物类型。</summary>
internal static class GuPersonRegistry
{
    internal static readonly Type[] MonsterTypes = new Type[]
    {
        typeof(Rw_0001),
        typeof(Rw_0002),
        typeof(Rw_0003),
        typeof(Rw_0004),
        typeof(Rw_0005),
        typeof(Rw_0006),
        typeof(Rw_0007),
        typeof(Rw_0008),
        typeof(Rw_0009),
        typeof(Rw_0010),
        typeof(Rw_0011),
        typeof(Rw_0012),
        typeof(Rw_0013),
        typeof(Rw_0014),
        typeof(Rw_0015),
        typeof(Rw_0016),
        typeof(Rw_0017),
        typeof(Rw_0018),
        typeof(Rw_0019),
        typeof(Rw_0020),
        typeof(Rw_0021),
        typeof(Rw_0022),
        typeof(Rw_0023),
        typeof(Rw_0024),
        typeof(Rw_0025),
        typeof(Rw_0026),
        typeof(Rw_0027),
        typeof(Rw_0028),
        typeof(Rw_0029),
        typeof(Rw_0030),
        typeof(Rw_0031),
        typeof(Rw_0032),
        typeof(Rw_0033),
        typeof(Rw_0034),
        typeof(Rw_0035),
        typeof(Rw_0036),
        typeof(Rw_0037),
        typeof(Rw_0038),
        typeof(Rw_0039),
        typeof(Rw_0040),
        typeof(Rw_0041),
        typeof(Rw_0042),
        typeof(Rw_0043),
        typeof(Rw_0044),
        typeof(Rw_0045),
        typeof(Rw_0046),
        typeof(Rw_0047),
        typeof(Rw_0048),
        typeof(Rw_0049),
        typeof(Rw_0050),
        typeof(Rw_0051),
        typeof(Rw_0052),
        typeof(Rw_0053),
        typeof(Rw_0054),
        typeof(Rw_0055),
        typeof(Rw_0056),
        typeof(Rw_0057),
        typeof(Rw_0058),
        typeof(Rw_0059),
        typeof(Rw_0060),
        typeof(Rw_0061),
        typeof(Rw_0062),
        typeof(Rw_0063),
        typeof(Rw_0064),
        typeof(Rw_0065),
        typeof(Rw_0066),
        typeof(Rw_0067),
        typeof(Rw_0068),
        typeof(Rw_0069),
        typeof(Rw_0070),
        typeof(Rw_0071),
        typeof(Rw_0072),
        typeof(Rw_0073),
        typeof(Rw_0074),
        typeof(Rw_0075),
        typeof(Rw_0076),
        typeof(Rw_0077),
        typeof(Rw_0078),
        typeof(Rw_0079),
        typeof(Rw_0080),
        typeof(Rw_0081),
        typeof(Rw_0082),
        typeof(Rw_0083),
        typeof(Rw_0084),
        typeof(Rw_0085),
        typeof(Rw_0086),
        typeof(Rw_0087),
        typeof(Rw_0088),
        typeof(Rw_0089),
        typeof(Rw_0090),
        typeof(Rw_0091),
        typeof(Rw_0092),
        typeof(Rw_0093),
        typeof(Rw_0094),
        typeof(Rw_0095),
        typeof(Rw_0096),
        typeof(Rw_0097),
        typeof(Rw_0098),
        typeof(Rw_0099),
        typeof(Rw_0100),
        typeof(Rw_0101),
        typeof(Rw_0102),
        typeof(Rw_0103),
        typeof(Rw_0104),
        typeof(Rw_0105),
        typeof(Rw_0106),
        typeof(Rw_0107),
        typeof(Rw_0108),
        typeof(Rw_0109),
        typeof(Rw_0110),
        typeof(Rw_0111),
        typeof(Rw_0112),
        typeof(Rw_0113),
        typeof(Rw_0114),
        typeof(Rw_0115),
        typeof(Rw_0116),
        typeof(Rw_0117),
        typeof(Rw_0118),
        typeof(Rw_0119),
        typeof(Rw_0120),
        typeof(Rw_0121),
        typeof(Rw_0122),
        typeof(Rw_0123),
        typeof(Rw_0124),
        typeof(Rw_0125),
        typeof(Rw_0126),
        typeof(Rw_0127),
        typeof(Rw_0128),
        typeof(Rw_0129),
        typeof(Rw_0130),
        typeof(Rw_0131),
        typeof(Rw_0132),
        typeof(Rw_0133),
        typeof(Rw_0134),
        typeof(Rw_0135),
        typeof(Rw_0136),
        typeof(Rw_0137),
        typeof(Rw_0138),
        typeof(Rw_0139),
        typeof(Rw_0140),
        typeof(Rw_0141),
        typeof(Rw_0142),
        typeof(Rw_0143),
        typeof(Rw_0144),
        typeof(Rw_0145),
        typeof(Rw_0146),
        typeof(Rw_0147),
        typeof(Rw_0148),
        typeof(Rw_0149),
        typeof(Rw_0150),
        typeof(Rw_0151),
        typeof(Rw_0152),
        typeof(Rw_0153),
        typeof(Rw_0154),
        typeof(Rw_0155),
        typeof(Rw_0156),
        typeof(Rw_0157),
        typeof(Rw_0158),
        typeof(Rw_0159),
        typeof(Rw_0160),
        typeof(Rw_0161),
        typeof(Rw_0162),
        typeof(Rw_0163),
        typeof(Rw_0164),
        typeof(Rw_0165),
        typeof(Rw_0166),
        typeof(Rw_0167),
        typeof(Rw_0168),
        typeof(Rw_0169),
        typeof(Rw_0170),
        typeof(Rw_0171),
        typeof(Rw_0172),
        typeof(Rw_0173),
        typeof(Rw_0174),
        typeof(Rw_0175),
        typeof(Rw_0176),
        typeof(Rw_0177),
        typeof(Rw_0178),
        typeof(Rw_0179),
        typeof(Rw_0180),
        typeof(Rw_0181),
        typeof(Rw_0182),
        typeof(Rw_0183),
        typeof(Rw_0184),
        typeof(Rw_0185),
        typeof(Rw_0186),
        typeof(Rw_0187),
        typeof(Rw_0188),
        typeof(Rw_0189),
        typeof(Rw_0190),
        typeof(Rw_0191),
        typeof(Rw_0192),
        typeof(Rw_0193),
        typeof(Rw_0194),
        typeof(Rw_0195),
        typeof(Rw_0196),
        typeof(Rw_0197),
        typeof(Rw_0198),
        typeof(Rw_0199),
        typeof(Rw_0200),
        typeof(Rw_0201),
        typeof(Rw_0202),
        typeof(Rw_0203),
        typeof(Rw_0204),
        typeof(Rw_0205),
        typeof(Rw_0206),
        typeof(Rw_0207),
        typeof(Rw_0208),
        typeof(Rw_0209),
        typeof(Rw_0210),
        typeof(Rw_0211),
        typeof(Rw_0212),
        typeof(Rw_0213),
        typeof(Rw_0214),
        typeof(Rw_0215),
        typeof(Rw_0216),
        typeof(Rw_0217),
        typeof(Rw_0218),
        typeof(Rw_0219),
        typeof(Rw_0220),
        typeof(Rw_0221),
        typeof(Rw_0222),
        typeof(Rw_0223),
        typeof(Rw_0224),
        typeof(Rw_0225),
        typeof(Rw_0226),
        typeof(Rw_0227),
        typeof(Rw_0228),
        typeof(Rw_0229),
        typeof(Rw_0230),
        typeof(Rw_0231),
        typeof(Rw_0232),
        typeof(Rw_0233),
        typeof(Rw_0234),
        typeof(Rw_0235),
        typeof(Rw_0236),
        typeof(Rw_0237),
        typeof(Rw_0238),
        typeof(Rw_0239),
        typeof(Rw_0240),
        typeof(Rw_0241),
        typeof(Rw_0242),
        typeof(Rw_0243),
        typeof(Rw_0244),
        typeof(Rw_0245),
        typeof(Rw_0246),
        typeof(Rw_0247),
        typeof(Rw_0248),
        typeof(Rw_0249),
        typeof(Rw_0250),
        typeof(Rw_0251),
        typeof(Rw_0252),
        typeof(Rw_0253),
        typeof(Rw_0254),
        typeof(Rw_0255),
        typeof(Rw_0256),
        typeof(Rw_0257),
        typeof(Rw_0258),
        typeof(Rw_0259),
        typeof(Rw_0260),
        typeof(Rw_0261),
        typeof(Rw_0262),
        typeof(Rw_0263),
        typeof(Rw_0264),
        typeof(Rw_0265),
        typeof(Rw_0266),
        typeof(Rw_0267),
        typeof(Rw_0268),
        typeof(Rw_0269),
        typeof(Rw_0270),
        typeof(Rw_0271),
        typeof(Rw_0272),
        typeof(Rw_0273),
        typeof(Rw_0274),
        typeof(Rw_0275),
        typeof(Rw_0276),
        typeof(Rw_0277),
        typeof(Rw_0278),
        typeof(Rw_0279),
        typeof(Rw_0280),
        typeof(Rw_0281),
        typeof(Rw_0282),
        typeof(Rw_0283),
        typeof(Rw_0284),
        typeof(Rw_0285),
        typeof(Rw_0286),
        typeof(Rw_0287),
        typeof(Rw_0288),
        typeof(Rw_0289),
        typeof(Rw_0290),
        typeof(Rw_0291),
        typeof(Rw_0292),
        typeof(Rw_0293),
        typeof(Rw_0294),
        typeof(Rw_0295),
        typeof(Rw_0296),
        typeof(Rw_0297),
        typeof(Rw_0298),
        typeof(Rw_0299),
        typeof(Rw_0300),
        typeof(Rw_0301),
        typeof(Rw_0302),
        typeof(Rw_0303),
        typeof(Rw_0304),
        typeof(Rw_0305),
        typeof(Rw_0306),
        typeof(Rw_0307),
        typeof(Rw_0308),
        typeof(Rw_0309),
        typeof(Rw_0310),
        typeof(Rw_0311),
        typeof(Rw_0312),
        typeof(Rw_0313),
        typeof(Rw_0314),
        typeof(Rw_0315),
        typeof(Rw_0316),
        typeof(Rw_0317),
        typeof(Rw_0318),
        typeof(Rw_0319),
        typeof(Rw_0320),
        typeof(Rw_0321),
        typeof(Rw_0322),
        typeof(Rw_0323),
        typeof(Rw_0324),
        typeof(Rw_0325),
        typeof(Rw_0326),
        typeof(Rw_0327),
        typeof(Rw_0328),
        typeof(Rw_0329),
        typeof(Rw_0330),
        typeof(Rw_0331),
        typeof(Rw_0332),
        typeof(Rw_0333),
        typeof(Rw_0334),
        typeof(Rw_0335),
        typeof(Rw_0336),
        typeof(Rw_0337),
        typeof(Rw_0338),
        typeof(Rw_0339),
        typeof(Rw_0340),
        typeof(Rw_0341),
        typeof(Rw_0342),
        typeof(Rw_0343),
        typeof(Rw_0344),
        typeof(Rw_0345),
        typeof(Rw_0346),
        typeof(Rw_0347),
        typeof(Rw_0348),
        typeof(Rw_0349),
        typeof(Rw_0350),
        typeof(Rw_0351),
        typeof(Rw_0352),
        typeof(Rw_0353),
        typeof(Rw_0354),
        typeof(Rw_0355),
        typeof(Rw_0356),
        typeof(Rw_0357),
        typeof(Rw_0358),
        typeof(Rw_0359),
        typeof(Rw_0360),
        typeof(Rw_0361),
        typeof(Rw_0362),
        typeof(Rw_0363),
        typeof(Rw_0364),
        typeof(Rw_0365),
        typeof(Rw_0366),
        typeof(Rw_0367),
        typeof(Rw_0368),
        typeof(Rw_0369),
        typeof(Rw_0370),
        typeof(Rw_0371),
        typeof(Rw_0372),
        typeof(Rw_0373),
        typeof(Rw_0374),
        typeof(Rw_0375),
        typeof(Rw_0376),
        typeof(Rw_0377),
        typeof(Rw_0378),
        typeof(Rw_0379),
        typeof(Rw_0380),
        typeof(Rw_0381),
        typeof(Rw_0382),
        typeof(Rw_0383),
        typeof(Rw_0384),
        typeof(Rw_0385),
        typeof(Rw_0386),
        typeof(Rw_0387),
        typeof(Rw_0388),
        typeof(Rw_0389),
        typeof(Rw_0390),
        typeof(Rw_0391),
        typeof(Rw_0392),
        typeof(Rw_0393),
        typeof(Rw_0394),
        typeof(Rw_0395),
        typeof(Rw_0396),
        typeof(Rw_0397),
        typeof(Rw_0398),
        typeof(Rw_0399),
        typeof(Rw_0400),
        typeof(Rw_0401),
        typeof(Rw_0402),
        typeof(Rw_0403),
        typeof(Rw_0404),
        typeof(Rw_0405),
        typeof(Rw_0406),
        typeof(Rw_0407),
        typeof(Rw_0408),
        typeof(Rw_0409),
        typeof(Rw_0410),
        typeof(Rw_0411),
        typeof(Rw_0412),
        typeof(Rw_0413),
        typeof(Rw_0414),
        typeof(Rw_0415),
        typeof(Rw_0416),
        typeof(Rw_0417),
        typeof(Rw_0418),
        typeof(Rw_0419),
        typeof(Rw_0420),
        typeof(Rw_0421),
        typeof(Rw_0422),
        typeof(Rw_0423),
        typeof(Rw_0424),
        typeof(Rw_0425),
        typeof(Rw_0426),
        typeof(Rw_0427),
        typeof(Rw_0428),
        typeof(Rw_0429),
        typeof(Rw_0430),
        typeof(Rw_0431),
        typeof(Rw_0432),
        typeof(Rw_0433),
        typeof(Rw_0434),
        typeof(Rw_0435),
        typeof(Rw_0436),
        typeof(Rw_0437),
        typeof(Rw_0438),
        typeof(Rw_0439),
        typeof(Rw_0440),
        typeof(Rw_0441),
        typeof(Rw_0442),
        typeof(Rw_0443),
        typeof(Rw_0444),
        typeof(Rw_0445),
        typeof(Rw_0446),
        typeof(Rw_0447),
        typeof(Rw_0448),
        typeof(Rw_0449),
        typeof(Rw_0450),
        typeof(Rw_0451),
        typeof(Rw_0452),
        typeof(Rw_0453),
        typeof(Rw_0454),
        typeof(Rw_0455),
        typeof(Rw_0456),
        typeof(Rw_0457),
        typeof(Rw_0458),
        typeof(Rw_0459),
        typeof(Rw_0460),
        typeof(Rw_0461),
        typeof(Rw_0462),
        typeof(Rw_0463),
        typeof(Rw_0464),
        typeof(Rw_0465),
        typeof(Rw_0466),
        typeof(Rw_0467),
        typeof(Rw_0468),
        typeof(Rw_0469),
        typeof(Rw_0470),
        typeof(Rw_0471),
        typeof(Rw_0472),
        typeof(Rw_0473),
        typeof(Rw_0474),
        typeof(Rw_0475),
    };
}
