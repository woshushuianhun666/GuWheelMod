#nullable disable
using System;
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>炼蛊台成阵规格（纯数据，便于与网页 buildRings 对表）。</summary>
public sealed class WRingSpec
{
    public string Name = "", Color = "#e8c47a";
    public float R, Tilt, Speed;
    public int Glyphs, Subs;
    public List<string> Bugs = new();
}

/// <summary>
/// 网页 blk11.js buildRings() 的纯 C# 移植（无 Godot 依赖，可单独跑测试）。
/// </summary>
public static class GuCardsRings
{
    public static List<WRingSpec> Build(IReadOnlyList<WCard> bugs, bool house)
    {
        int n = bugs.Count;
        string[] arrayNames = { "内环", "中环", "外环", "极环", "天环", "寰环", "星环", "宇环" };
        string[] houseNames = { "基石", "门庭", "重楼", "飞檐", "天心" };
        string[] names = house ? houseNames : arrayNames;
        int cnt = Math.Min(house ? 5 : 8, Math.Max(house ? 3 : 2, n));

        var rings = new List<WRingSpec>();
        for (int i = 0; i < cnt; i++)
        {
            var group = new List<WCard>();
            for (int k = 0; k < bugs.Count; k++) if (k % cnt == i) group.Add(bugs[k]);
            var main = group.Count > 0 ? group[0] : bugs[0];
            float r = cnt == 1 ? 0.6f : 0.30f + i * (0.64f / (cnt - 1));
            int mainTurn = main.Turn > 0 ? main.Turn : 4;
            var spec = new WRingSpec
            {
                Name = names[i],
                R = (float)Math.Round(Math.Min(0.96f, r), 3),
                Tilt = Math.Clamp(i * 22 - 40, -60, 60),
                Speed = (float)Math.Round((0.34f - 0.05f * i) * (i % 2 == 1 ? -1 : 1), 3),
                Glyphs = Math.Min(16, Math.Max(3, mainTurn + 2)),
                Color = GuCards.Color(main.Dao),
                Subs = mainTurn >= 7 ? 1 : 0,
            };
            foreach (var g in group) spec.Bugs.Add(g.Name);
            rings.Add(spec);
        }
        return rings;
    }
}
