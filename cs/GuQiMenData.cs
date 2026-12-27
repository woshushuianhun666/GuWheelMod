// 蛊界·奇门数据层（2026-11-28 新增）。
// 九宫 / 八线 / 后天八卦三爻 / 八门 / 九星 —— 纯数据与规则，不依赖 UI、不依赖战斗状态。
//
// ⚠ 数值与结构说明：洛书九宫、八卦爻序、八门九星名目属公有领域传统排列，
// 本文件按传统排列自行实现；环形角度取「上南下北、左东右西」（atan2(row-1, col-1)），
// 与参考模组风后奇门的表现一致。**未复制任何参考模组代码**。
#nullable enable
using System;
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>奇门九宫的静态数据与收益规则。</summary>
internal static class GuQiMenData
{
    // ============ 一、九宫本体 ============

    /// <summary>洛书九宫数，下标 0..8 = 左上→右下的行优先顺序。</summary>
    internal static readonly int[] Grid = { 4, 9, 2, 3, 5, 7, 8, 1, 6 };

    /// <summary>中宫下标（洛书数 5，位于九宫正中）。</summary>
    internal const int CenterPalace = 4;

    /// <summary>
    /// 八条线（三格下标）。前三条为横、中三条为竖、后两条为斜。
    /// 中宫同时属于横 1 / 竖 1 / 斜 2，共四条线，故「占中」在规则上手感最强。
    /// </summary>
    internal static readonly int[][] Lines =
    {
        new[] { 0, 1, 2 },   // 横·上
        new[] { 3, 4, 5 },   // 横·中
        new[] { 6, 7, 8 },   // 横·下
        new[] { 0, 3, 6 },   // 竖·左
        new[] { 1, 4, 7 },   // 竖·中
        new[] { 2, 5, 8 },   // 竖·右
        new[] { 0, 4, 8 },   // 斜·主
        new[] { 2, 4, 6 },   // 斜·副
    };

    /// <summary>线名，用于面板说明与日志。</summary>
    internal static readonly string[] LineNames =
    {
        "横·上", "横·中", "横·下",
        "竖·左", "竖·中", "竖·右",
        "斜·主", "斜·副",
    };

    /// <summary>某宫所在的线（用于「再点一宫能成几条线」的预判）。</summary>
    internal static List<int> LinesThrough(int palace)
    {
        var list = new List<int>(4);
        for (int i = 0; i < Lines.Length; i++)
        {
            var l = Lines[i];
            if (l[0] == palace || l[1] == palace || l[2] == palace) list.Add(i);
        }
        return list;
    }

    /// <summary>某宫穿过的线数（不分配对象，供择优比较）。中宫 4 条，角宫 3 条，边宫 2 条。</summary>
    internal static int LinesThroughCount(int palace)
    {
        int n = 0;
        for (int i = 0; i < Lines.Length; i++)
        {
            var l = Lines[i];
            if (l[0] == palace || l[1] == palace || l[2] == palace) n++;
        }
        return n;
    }

    /// <summary>
    /// 若在 <paramref name="palace"/> 落子，能**新成**几条线。
    /// 学王也 QimenRules.FormationsIfPlaced：只看该宫所在的线，其余两格是否已亮。
    /// </summary>
    internal static int LinesIfPlaced(int mask, int palace)
    {
        int n = 0;
        for (int i = 0; i < Lines.Length; i++)
        {
            var l = Lines[i];
            if (l[0] != palace && l[1] != palace && l[2] != palace) continue;
            bool ok = true;
            foreach (int q in l)
            {
                if (q == palace) continue;
                if ((mask & (1 << q)) == 0) { ok = false; break; }
            }
            if (ok) n++;
        }
        return n;
    }

    /// <summary>
    /// 在空宫里挑一个最优落点：① 能新成的线最多 ② 穿过的线最多（中宫优先，占中收益最大）。
    /// 学王也 QimenRules.BestEmptyPalace 的思路，用于「本宫已亮」时的自动落子。
    /// 返回 -1 表示已无空宫（盘满）。
    /// </summary>
    internal static int BestEmptyPalace(int mask)
    {
        int best = -1, bestLines = -1, bestThrough = -1;
        for (int i = 0; i < 9; i++)
        {
            if ((mask & (1 << i)) != 0) continue;
            int lines = LinesIfPlaced(mask, i);
            int through = LinesThroughCount(i);
            if (lines > bestLines || (lines == bestLines && through > bestThrough))
            {
                best = i; bestLines = lines; bestThrough = through;
            }
        }
        return best;
    }

    // ============ 二、后天八卦 ============

    /// <summary>
    /// 八卦三爻，初爻→上爻，true 为阳。
    /// 坎 FTF｜坤 FFF｜震 TFF｜巽 FTT｜乾 TTT｜兑 TTF｜艮 FFT｜离 TFT
    /// </summary>
    internal static readonly bool[][] Trigrams =
    {
        new[] { false, true,  false },   // 坎
        new[] { false, false, false },   // 坤
        new[] { true,  false, false },   // 震
        new[] { false, true,  true  },   // 巽
        new[] { true,  true,  true  },   // 乾
        new[] { true,  true,  false },   // 兑
        new[] { false, false, true  },   // 艮
        new[] { true,  false, true  },   // 离
    };

    /// <summary>八卦名，与 <see cref="Trigrams"/> 同序。</summary>
    internal static readonly string[] TrigramNames = { "坎", "坤", "震", "巽", "乾", "兑", "艮", "离" };

    /// <summary>
    /// 后天八卦各卦所落九宫下标（与 <see cref="Trigrams"/> 同序）。
    /// 坎→下中、坤→右上、震→左中、巽→左上、乾→右下、兑→右中、艮→左下、离→上中。
    /// 于是各卦对应的洛书数恰好还原传统配数：坎一、坤二、震三、巽四、乾六、兑七、艮八、离九。
    /// </summary>
    internal static readonly int[] TrigramPalace = { 7, 2, 3, 0, 8, 5, 6, 1 };

    /// <summary>取某卦落在哪个宫（返回九宫下标）。</summary>
    internal static int PalaceOfTrigram(int trigramIndex)
    {
        if (trigramIndex < 0 || trigramIndex >= TrigramPalace.Length) return CenterPalace;
        return TrigramPalace[trigramIndex];
    }

    /// <summary>取某卦对应的洛书数（1..9），供外环点阵点缀。</summary>
    internal static int LuoShuOfTrigram(int trigramIndex) => Grid[PalaceOfTrigram(trigramIndex)];

    // ============ 三、八门与九星 ============

    /// <summary>八门名，与八卦同序（坎休、坤死、震伤、巽杜、乾开、兑惊、艮生、离景）。</summary>
    internal static readonly string[] Gates = { "休", "死", "伤", "杜", "开", "惊", "生", "景" };

    /// <summary>九星名（八星为主，天禽寄中宫，此处只列八星）。</summary>
    internal static readonly string[] Stars = { "天蓬", "天芮", "天冲", "天辅", "天心", "天柱", "天任", "天英" };

    // ============ 四、宫位朝向 ============

    /// <summary>
    /// 宫位角度（弧度）：上南下北、左东右西。
    /// 中宫（下标 4，row=1 col=1）返回 0，绘制时由调用方改画在圆心。
    /// </summary>
    internal static float PalaceAngle(int palace)
    {
        int row = palace / 3;
        int col = palace % 3;
        if (palace == CenterPalace) return 0f;
        return MathF.Atan2(row - 1, col - 1);
    }

    // ============ 五、规则 ============

    /// <summary>某道属应落的宫位：按道属在账本里的固定序号取模，保证同一道属永远同一宫。</summary>
    internal static int PalaceOfSchool(string? school)
    {
        if (string.IsNullOrEmpty(school)) return -1;
        int idx = Array.IndexOf(GuDaoHen.Schools, school);
        if (idx < 0) return -1;
        return idx % 9;
    }

    /// <summary>是否成线（三格全亮）。</summary>
    internal static bool IsLineLit(int mask, int lineIndex)
    {
        var l = Lines[lineIndex];
        return (mask & (1 << l[0])) != 0 && (mask & (1 << l[1])) != 0 && (mask & (1 << l[2])) != 0;
    }

    /// <summary>掩码中已成线的下标列表。</summary>
    internal static List<int> LitLines(int mask)
    {
        var list = new List<int>(8);
        for (int i = 0; i < Lines.Length; i++) if (IsLineLit(mask, i)) list.Add(i);
        return list;
    }

    /// <summary>九宫全亮。</summary>
    internal static bool IsFull(int mask) => (mask & 0x1FF) == 0x1FF;

    /// <summary>已亮宫数。</summary>
    internal static int Count(int mask)
    {
        int n = 0;
        for (int i = 0; i < 9; i++) if ((mask & (1 << i)) != 0) n++;
        return n;
    }

    /// <summary>
    /// 单条线的收益（自定数值，蛊界量级）：
    /// 横 → 抽 1 张；竖 → 回 1 能量；斜 → 本场伤害 +15%。
    /// </summary>
    internal static void LineReward(int lineIndex, out int draws, out int energy, out int damagePct)
    {
        draws = 0; energy = 0; damagePct = 0;
        if (lineIndex < 3) draws = 1;            // 横线三条
        else if (lineIndex < 6) energy = 1;      // 竖线三条
        else damagePct = 15;                     // 斜线两条
    }

    /// <summary>满盘奖励：护体格挡点数（自定数值）。</summary>
    internal const int FullBoardBlock = 20;

    /// <summary>满盘奖励：自身全属性（力量/防御/命中/速度）各 +N。用户 2026-11-30 定。</summary>
    internal const int FullBoardAllAttributes = 1;

    /// <summary>
    /// 满盘奖励：对每名敌人施加「最大体力上限 ÷ N」的消亡与灾厄。
    /// 消亡＝本体 DemisePower（其回合结束掉等量生命）；
    /// 灾厄＝本体 DoomPower（回合结束时若灾厄层 ≥ 当前生命则直接死亡）。
    /// </summary>
    internal const int FullBoardMaxHpDivisor = 8;

    /// <summary>
    /// 从 <paramref name="before"/> 点亮到 <paramref name="after"/> 之间，**新成**的线。
    /// 只结算增量，避免同一条线重复发奖。
    /// </summary>
    internal static List<int> NewLines(int before, int after)
    {
        var list = new List<int>(8);
        for (int i = 0; i < Lines.Length; i++)
            if (IsLineLit(after, i) && !IsLineLit(before, i)) list.Add(i);
        return list;
    }
}