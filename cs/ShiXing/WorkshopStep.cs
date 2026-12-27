#nullable disable
// 步阵台算核——网页 stepEffects() 的纯 C# 移植（2026-12-22）。
// 规则（源：main.js → function stepEffects）：
//   scale = 1 + 0.18*(turn-1)                 转数越高整体越强
//   k     = scale * (1 - ring*0.12)           每外一环衰减 12%
//   tags  = 该格五行石 tag + 该格蛊 tag（同键相加）
//   sum[类] += tags[类] * k                   五类：伤害/控制/防护/辅助/侵蚀
//   输出：伤害/控制/防护/辅助/侵蚀 各 ×10 取整（网页 r = v => Math.round(v*10)）
// 纯 C#，不引用 Godot，便于脱离引擎对表（见 _tmp_array\steptest）。
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

public sealed class StepOut
{
    public int Dmg, Ctl, Def, Aux, Erode, Placed;
    public readonly Dictionary<string, int> ElCount = new();
}

public static class WorkshopStep
{
    private static int RoundHalfUp(double v) => (int)System.Math.Floor(v + 0.5);

    public static StepOut Run(int turn, int rings, IReadOnlyList<(string El, string Gu)> slots)
    {
        double scale = 1 + 0.18 * (turn - 1);
        double dmg = 0, ctl = 0, def = 0, aux = 0, erode = 0;
        var res = new StepOut();
        int count = rings * 4 < slots.Count ? rings * 4 : slots.Count;

        for (int i = 0; i < count; i++)
        {
            var sl = slots[i];
            if (string.IsNullOrEmpty(sl.El)) continue;
            res.ElCount[sl.El] = res.ElCount.TryGetValue(sl.El, out int c) ? c + 1 : 1;
            if (string.IsNullOrEmpty(sl.Gu)) continue;
            res.Placed++;

            int ring = i / 4;
            double k = scale * (1 - ring * 0.12);

            var tags = new Dictionary<string, double>();
            foreach (var el in WorkshopData.Els)
                if (el.Name == sl.El)
                    foreach (var kv in el.Tag) tags[kv.Key] = kv.Value;
            var g = WorkshopData.FindGu(sl.Gu);
            if (g is not null)
                foreach (var kv in g.Tag) tags[kv.Key] = (tags.TryGetValue(kv.Key, out double v) ? v : 0) + kv.Value;

            foreach (var kv in tags)
            {
                switch (kv.Key)
                {
                    case "伤害": dmg += kv.Value * k; break;
                    case "控制": ctl += kv.Value * k; break;
                    case "防护": def += kv.Value * k; break;
                    case "辅助": aux += kv.Value * k; break;
                    case "侵蚀": erode += kv.Value * k; break;
                }
            }
        }

        res.Dmg = RoundHalfUp(dmg * 10);
        res.Ctl = RoundHalfUp(ctl * 10);
        res.Def = RoundHalfUp(def * 10);
        res.Aux = RoundHalfUp(aux * 10);
        res.Erode = RoundHalfUp(erode * 10);
        return res;
    }
}
