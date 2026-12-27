// ─────────────────────────────────────────────────────────────
//  GuRunRng —— 局内确定性随机源（R734）
//
//  问题（R669 起遗留）：荒兽池的遭遇随机已按「本局种子 | 幕 | 层数 | 第 N 次」派生，
//  但 54 修士的修为/血量/选招仍在用一个模块级 `new Random(TickCount*397)`：
//  ①同一局里重进同一场，怪会换修为；②同种子不同存档抽不到同样的对手；
//  ③调试时无法复现「为什么这只 8 转」。
//
//  做法：把派生逻辑抽成唯一入口，任何「局内该固定的随机」都从这里取。
//  取不到 RunState（主菜单预览、编辑器）时回退进程级 Random —— 与荒兽池同一降级策略。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuRunRng
{
    private static readonly Random Fallback = new(unchecked(System.Environment.TickCount * 7919));

    /// <summary>Fnv1a(本局种子 | 幕 | 层数 | tag) 派生一个 Random；tag 用于区分消费方与实体。</summary>
    internal static Random For(string tag)
    {
        try
        {
            var st = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
            if (st is null) return Fallback;

            ulong seed = 0;
            var rngProp = st.GetType().GetProperty("Rng");
            var rng = rngProp?.GetValue(st);
            var seedProp = rng?.GetType().GetProperty("Seed");
            object? raw = seedProp?.GetValue(rng);
            if (raw is ulong u) seed = u;
            else if (raw is long l) seed = unchecked((ulong)l);
            else if (raw is int i) seed = unchecked((ulong)i);
            if (seed == 0) return Fallback;

            int act = 0, floor = 0;
            try { act = (int)(st.GetType().GetProperty("CurrentActIndex")?.GetValue(st) ?? 0); } catch { }
            try { floor = (int)(st.GetType().GetProperty("TotalFloor")?.GetValue(st) ?? 0); } catch { }

            ulong h = 1469598103934665603UL;
            void Mix(ulong v)
            {
                for (int k = 0; k < 8; k++)
                {
                    h ^= (v >> (k * 8)) & 0xFF;
                    h *= 1099511628211UL;
                }
            }
            Mix(seed);
            Mix((ulong)(uint)act);
            Mix((ulong)(uint)floor);

            foreach (char c in tag ?? "")
            {
                h ^= c;
                h *= 1099511628211UL;
            }
            return new Random(unchecked((int)(uint)(h ^ (h >> 32))));
        }
        catch { return Fallback; }
    }
}
