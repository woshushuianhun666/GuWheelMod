#nullable disable
// 十二星印 ↔ 恒星演化（2026-12-18 R445，用户定）
//
// 用户给的演化链（十二印一一对应）：
//   原始星云 → 较小恒星 → 红巨星 → 行星状星云 → 白矮星 → 黑矮星
//   原始星云 → 较大恒星 → 红超巨星 → 超新星 → 中子星 → 黑洞 → 黑中子星
//
// 内部代号（SealKind 枚举值）**不改**：它被 op 字符串（"Comet"/"Nova"…）和大量卡代码引用，
// 改名要同步五类字符串键，风险远大于收益。本文件只负责「显示名 + 演化阶 + 文本」，
// 枚举仍是 Comet/Meteor/...，由 Title() 翻译成玩家能看见的恒星名。
//
// 数值一律不动（照学习对象 SealTable），只换语义外壳。
#nullable enable
using System;
using System.Collections.Generic;

namespace GuShiXing
{
    /// <summary>十二星印的显示名与恒星演化对应。</summary>
    public static class SealNames
    {
        /// <summary>演化顺序（较小恒星分支在前、较大恒星分支在后），UI 排布按这个走。</summary>
        public static readonly SealKind[] EvolutionOrder =
        {
            SealKind.Dawn,     // 1  原始星云
            SealKind.Comet,    // 2  较小恒星
            SealKind.Lily,     // 3  红巨星
            SealKind.Gemini,   // 4  行星状星云
            SealKind.Aurora,   // 5  白矮星
            SealKind.Wish,     // 6  黑矮星
            SealKind.Meteor,   // 7  较大恒星
            SealKind.Prism,    // 8  红超巨星
            SealKind.Nova,     // 9  超新星
            SealKind.Mirror,   // 10 中子星
            SealKind.Eclipse,  // 11 黑洞
            SealKind.Home,     // 12 黑中子星
        };

        /// <summary>显示名（玩家可见）。</summary>
        public static string Title(SealKind kind)
        {
            switch (kind)
            {
                case SealKind.Dawn: return "原始星云";
                case SealKind.Comet: return "较小恒星";
                case SealKind.Lily: return "红巨星";
                case SealKind.Gemini: return "行星状星云";
                case SealKind.Aurora: return "白矮星";
                case SealKind.Wish: return "黑矮星";
                case SealKind.Meteor: return "较大恒星";
                case SealKind.Prism: return "红超巨星";
                case SealKind.Nova: return "超新星";
                case SealKind.Mirror: return "中子星";
                case SealKind.Eclipse: return "黑洞";
                case SealKind.Home: return "黑中子星";
                default: return kind.ToString();
            }
        }

        /// <summary>属于哪一支演化。</summary>
        public static string Branch(SealKind kind)
        {
            switch (kind)
            {
                case SealKind.Dawn:
                case SealKind.Comet:
                case SealKind.Lily:
                case SealKind.Gemini:
                case SealKind.Aurora:
                case SealKind.Wish:
                    return "较小恒星支";
                default:
                    return "较大恒星支";
            }
        }

        /// <summary>演化阶序号（1~12）。</summary>
        public static int Stage(SealKind kind)
        {
            for (int i = 0; i < EvolutionOrder.Length; i++)
                if (EvolutionOrder[i] == kind) return i + 1;
            return 0;
        }

        /// <summary>一句演化说明 + 数值效果（与 SealTable 一一对应）。</summary>
        public static string Describe(SealKind kind)
        {
            switch (kind)
            {
                case SealKind.Dawn:
                    return "星云凝缩，万物之始。点亮即得 1 点能量并抽 2 张牌。";
                case SealKind.Comet:
                    return "质量不足八倍太阳，缓慢燃烧。点亮后造成 2 点伤害。";
                case SealKind.Lily:
                    return "外层膨胀，体量暴涨。点亮后获得 16 点格挡；击杀敌人再得 8 点，格挡保留。";
                case SealKind.Gemini:
                    return "外层抛向四方。本阵额外繁衍 1 段、额外抽 1 张。";
                case SealKind.Aurora:
                    return "核心余烬，致密而冷。点亮后造成 1 点伤害并获 10 点格挡，命中再得 2 点格挡。";
                case SealKind.Wish:
                    return "余热散尽，唯余残骸。本阵 30% 的繁星留存到下一阵。";
                case SealKind.Meteor:
                    return "质量逾八倍太阳，燃烧炽烈。点亮后造成 2 段伤害，并使目标易伤 1。";
                case SealKind.Prism:
                    return "膨胀至极，光亦被吞。点亮后造成 2 点伤害；单体时多 1 段，并波及全体敌人。";
                case SealKind.Nova:
                    return "核心坍缩，一瞬爆发。本阵伤害 ×2，并额外爆炸 1 次。";
                case SealKind.Mirror:
                    return "坍缩余核，脉冲不止。按 30% 复制阵内另一枚繁星的数值。";
                case SealKind.Eclipse:
                    return "引力吞噬，连格挡也不放过。点亮后吞掉目标全部格挡转为伤害；无格挡则造成 3 点伤害。";
                case SealKind.Home:
                    return "暗态余核，归于寂静。每有一枚繁星返回，伤害 +1、费用 -1。";
                default:
                    return "";
            }
        }

        /// <summary>旧学习名（内部对照用，只出现在注释/日志，不上玩家界面）。</summary>
        public static string LegacyTitle(SealKind kind)
        {
            switch (kind)
            {
                case SealKind.Dawn: return "启明";
                case SealKind.Comet: return "彗星";
                case SealKind.Lily: return "百合";
                case SealKind.Gemini: return "双子";
                case SealKind.Aurora: return "极光";
                case SealKind.Wish: return "余愿";
                case SealKind.Meteor: return "流星";
                case SealKind.Prism: return "棱镜";
                case SealKind.Nova: return "超新星";
                case SealKind.Mirror: return "镜星";
                case SealKind.Eclipse: return "月蚀";
                case SealKind.Home: return "归航";
                default: return "";
            }
        }
    }
}
