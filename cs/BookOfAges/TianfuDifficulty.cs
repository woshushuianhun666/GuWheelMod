using System;
using System.Collections.Generic;

namespace Baishishu.Tianfu
{
    // ============================================================
    // TianfuDifficulty —— 难度档与转世加点（源：net.guzhenren.tianfu.TianfuDifficulty，4,141 B / 5 方法）
    // 四档基础点 8/6/4/2；转世加成 min(10, (max(1,代)-1)*2)
    // ============================================================
    public sealed class DifficultyOption
    {
        public string Id = "";
        public string Name = "";
        public int Points;
        public string Desc = "";
    }

    public static class TianfuDifficulty
    {
        /// <summary>未选择标记（字段 NOT_CHOSEN:I）。</summary>
        public const int NotChosen = -1;

        /// <summary>⟨clinit⟩ 四条，顺序即 byIndex 索引：0 easy / 1 normal / 2 hard / 3 hell。</summary>
        public static readonly List<DifficultyOption> Options = new()
        {
            new DifficultyOption { Id = "easy", Name = "顺天应命", Points = 8, Desc = "基础点 8；负面补点硬上限 +24" },
            new DifficultyOption { Id = "normal", Name = "凡尘问道", Points = 6, Desc = "基础点 6；负面补点硬上限 +24" },
            new DifficultyOption { Id = "hard", Name = "逆天争命", Points = 4, Desc = "基础点 4；负面补点硬上限 +24" },
            new DifficultyOption { Id = "hell", Name = "万劫磨道", Points = 2, Desc = "基础点 2；负面补点硬上限 +24" },
        };

        /// <summary>byId（46 B）：线性遍历 id().equals()，未命中返回 null。</summary>
        public static DifficultyOption? ById(string id)
        {
            foreach (var o in Options) if (o.Id == id) return o;
            return null;
        }

        /// <summary>byIndex（33 B）：越界（i&lt;0 或 i&gt;=size）返回 null。</summary>
        public static DifficultyOption? ByIndex(int i)
            => i >= 0 && i < Options.Count ? Options[i] : null;

        /// <summary>
        /// pointsForGeneration（29 B）：
        /// g2 = max(1, generation)；bonus = (int) min(10L, (g2 - 1L) * 2L)；return option.points() + bonus
        /// </summary>
        public static int PointsForGeneration(DifficultyOption option, int generation)
        {
            int g2 = Math.Max(1, generation);
            long bonus = Math.Min(10L, (g2 - 1L) * 2L);
            return option.Points + (int)bonus;
        }
    }
}
