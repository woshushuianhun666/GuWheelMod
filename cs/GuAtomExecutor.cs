// 路线 B · 执行层（本轮新建）：把「绑定表里的标定原子」落到数值型 Hook 的返回值上。
//
// 语义（必须如实标注，别让后轮误读）：
//   · **叠加**：本体副本链（GuRelicOverlay 的 154 patch）照常跑完，本层在其结果上再叠加原子值；
//     不是「用原子整体替换本体效果」。替换语义需要「原子 ↔ 本体原型方法」映射，尚未做。
//   · 加法复合：点数累加；乘法复合（百分点）：按 1+v/100 放大；乘法复合·系数（路 A）：v 即绝对系数链相乘，<1 正常参与。
//   · 只在 bindings 里有原子时生效；读档还原/确定性重放都写同一份 bindings，所以效果与快照一致。
#nullable enable
using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>原子执行器：按 Hook + 槽位把标定原子叠加到数值型结果上。</summary>
internal static class GuAtomExecutor
{
    private static readonly HashSet<string> Logged = new(System.StringComparer.Ordinal);

    /// <summary>一次性留痕：分配结果打进日志（同一遗物只打一次，避免刷屏）。</summary>
    internal static void LogOnce(string tag, string line)
    {
        var key = tag + "|" + line;
        if (Logged.Contains(key)) return;
        Logged.Add(key);
        Godot.GD.Print("[原子分配] " + line);
    }

    /// <summary>
    /// 收集同域、宿主、HookKey 与 slot 都匹配的标定原子：加法点数合计 add、乘法系数合计 mul。
    /// hostTypeId 非空时只取该宿主类型；为空则取该域全部绑定。不在场宿主被 IsHeld 过滤。
    /// </summary>
    private static void Collect(AtomOwnerKind kind, string? hostTypeId, string hookKey, string slot,
        out double add, out double mul)
    {
        add = 0.0;
        mul = 1.0;
        foreach (var binding in GuAtomRouter.AllBindings)
        {
            if (binding.Atoms.Count == 0) continue;
            if (binding.Kind != kind) continue;                         // 只叠加同对象域的绑定
            if (hostTypeId is not null && !string.Equals(binding.RelicTypeId, hostTypeId, System.StringComparison.Ordinal)) continue;
            if (!GuAtomRouter.IsHeld(kind, binding.RelicTypeId)) continue;   // ③全量后：不在场的不算
            foreach (var atomId in binding.Atoms)
            {
                var def = GuAtomAllocator.TryGet(atomId);
                if (def is null) continue;
                if (def.HookKey != hookKey || def.Slot != slot) continue;
                double v = def.BaseValue;
                if (binding.Params.TryGetValue(atomId, out var pv))
                {
                    try { v = pv.AsDouble(); } catch { /* 快照损坏时回退定义值 */ }
                }
                if (def.Form == "乘法复合·系数") mul *= v;                 // 路 A：绝对系数，链相乘，<1 正常参与
                else if (def.Form == "乘法复合") mul *= 1.0 + v / 100.0;   // 存量金币百分点口径
                else add += v;
            }
        }
    }

    /// <summary>
    /// 数值叠加：取同域、HookKey 与 slot 都匹配的标定原子，
    /// 加法累加、乘法（若为「乘法复合」）按 BaseValue 百分比放大。无匹配原子时原样返回。
    /// hostTypeId 非空时只叠加该宿主类型（卡牌/Power 按类型绑词条）；为空则叠加该域全部绑定（遗物域旧行为）。
    /// </summary>
    internal static decimal Apply(decimal value, AtomOwnerKind kind, string? hostTypeId, string hookKey, string slot)
    {
        Collect(kind, hostTypeId, hookKey, slot, out double add, out double mul);
        if (add == 0.0 && mul == 1.0) return value;

        var result = value + (decimal)add;
        // 减伤点数（负加法）落值钳 0，对照本体 Max(0, amount-Amount)
        if (slot == "减伤点数") result = System.Math.Max(0m, result);
        // 放开 <1：与本体一致，mul==1.0 乘了无变化（等价跳过），<1 减伤/虚弱正常参与
        if (mul != 1.0) result = (decimal)((double)result * mul);
        // 实机取证：真的叠上时才打一行（同 hook+slot+值 首次出现才打，避免刷屏）。
        LogOnce("exec|" + hookKey + "|" + slot + "|" + add.ToString("0.##") + "|" + mul.ToString("0.##"),
            $"hook={hookKey} slot={slot} 原子叠 {add:0.##}×{mul:0.##} 原值 {value:0.##} → {result:0.##}");
        return result;
    }

    /// <summary>
    /// 主动命令通路：取某域/宿主/Hook/槽位的**加法点数合计**（倍率不并入，命令点按自身倍率换算后再叠加）。
    /// 用于不走 Hook 链路的主动结算命令（如 FortuneBlock 直接 GainBlock、FortuneDraw 直接 Draw）。
    /// </summary>
    internal static decimal SumAdditive(AtomOwnerKind kind, string? hostTypeId, string hookKey, string slot)
    {
        Collect(kind, hostTypeId, hookKey, slot, out double add, out _);
        return (decimal)add;
    }

    /// <summary>同域、不按宿主类型过滤的重载（遗物域旧行为；Card/Power 域按类型接线时用带 hostTypeId 的重载）。</summary>
    internal static decimal Apply(decimal value, AtomOwnerKind kind, string hookKey, string slot)
        => Apply(value, kind, null, hookKey, slot);

    /// <summary>遗物域旧重载（R704 前调用点不变）。</summary>
    internal static decimal Apply(decimal value, string hookKey, string slot)
        => Apply(value, AtomOwnerKind.Relic, null, hookKey, slot);
}
