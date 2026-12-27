// GuSeerPassiveInject.cs —— 把异兽「进场自带的常驻机制」原样挂到我们的怪物身上
// 例：某异兽 = 玩家每打出一张牌，自己 +该牌 DynamicVars 之和的体力上限；某异兽 = 常驻闪避
// 数据：GuSeerData.PassivePacks（83 只怪物 / 111 条常驻条目，110 条层数为原版字面量）
// 接线（⭐ 只需 1 行）：GuSeer54.g.cs 的 CastTurn 开头
//   private async Task CastTurn(IReadOnlyList<Creature> targets)
//   {
//   +     await GuSeerPassiveInject.EnsureAsync(this);
// 幂等：同一 Creature 只挂一次。日志不打印外部模组/怪物名，只打印中性编号。
// 开关：user://guwheel_seer_power_on.txt —— 默认【开】；内容写 0 关闭。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSeerPassiveInject
{
    internal const string SwitchFile = "user://guwheel_seer_power_on.txt";

    /// <summary>本体通用 Power：本地已有等价实现，不通过反射重复挂，避免层数叠加把平衡打崩。</summary>
    private static readonly HashSet<string> Generic = new(StringComparer.Ordinal)
    {
        "StrengthPower", "DexterityPower", "ThornsPower", "RegenPower", "IntangiblePower",
        "WeakPower", "VulnerablePower", "FrailPower", "NoDrawPower", "BufferPower",
        "DoomPower", "DemisePower", "RitualPower", "TPower",
    };

    private static bool? _on;
    private static readonly HashSet<Creature> Done = new(ReferenceEqualityComparer.Instance);
    private static int _order;

    internal static bool Enabled
    {
        get
        {
            if (_on is bool cached) return cached;
            bool on;
            try
            {
                var path = ProjectSettings.GlobalizePath(SwitchFile);
                on = !File.Exists(path) || File.ReadAllText(path).Trim() != "0";
            }
            catch { on = true; }
            _on = on;
            GD.Print("[异兽常驻] " + (on ? "开" : "关"));
            return on;
        }
    }

    /// <summary>
    /// ★R671（用户：「常驻自带的闪避/加体力上限」这类要**一进场就在**，不能等它第一次出手）：
    /// 入场钩子只拿得到 Creature，这里反查模型再转发给 EnsureAsync。
    /// 不是 GuSeer54MonsterBase（本体怪、别的模组的怪）一律不管。
    /// </summary>
    internal static async Task EnsureAsyncFor(Creature? self)
    {
        try
        {
            if (self?.Monster is not GuSeer54MonsterBase m) return;
            await EnsureAsync(m, m.PassivePackValue);
        }
        catch (Exception e) { GD.PrintErr("[异兽常驻] 入场挂载异常：" + e.Message); }
    }

    /// <summary>给怪物挂上它这一系的常驻机制。可在每次出手前无条件调用，已挂过会立刻返回。
    /// <paramref name="overridePack"/> 非空时改用这份包（荒兽池用：按类名+修为抽签，不查类名表）。</summary>
    internal static async Task EnsureAsync(MonsterModel? monster, IReadOnlyList<string>? overridePack = null)
    {
        if (monster is null || monster.Creature is null || !Enabled) return;
        var self = monster.Creature;
        if (!Done.Add(self)) return;

        int tag = ++_order;
        string cls = monster.GetType().Name;
        string[]? pack = overridePack is { Count: > 0 } ? overridePack.ToArray() : GuSeerData.PassivesOf(cls);
        if (pack is null || pack.Length == 0) return;

        var applied = new List<string>();
        var failed = new List<string>();
        foreach (var raw in pack)
        {
            string name = raw?.Trim() ?? "";
            if (name.Length == 0) continue;

            // 数据格式："XxxPower:8" —— 冒号后是原版进场时的真实层数。
            decimal amount = 1m;
            int colon = name.IndexOf(':');
            if (colon > 0)
            {
                if (decimal.TryParse(name.Substring(colon + 1), System.Globalization.NumberStyles.Number,
                                     System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                    amount = parsed;
                name = name.Substring(0, colon);
            }

            if (Generic.Contains(name)) continue;   // 通用件交给本地实现
            if (!name.EndsWith("Power", StringComparison.Ordinal)) name += "Power";

            bool ok;
            try { ok = await GuSeerBridge.ApplyToOneAsync(name, self, amount, self); }
            catch (Exception e)
            {
                GD.PrintErr("[异兽常驻] #" + tag + " 挂载异常：" + e.Message);
                ok = false;
            }
            (ok ? applied : failed).Add(name);
            // ★R675：挂上的常驻记一笔（层数=原版字面量），被摘/掉层由 GuMonsterBuffGuard 补回
            if (ok) GuMonsterBuffGuard.RememberPower(self, name, amount);
        }

        GD.Print("[异兽常驻] #" + tag + " 本系机制 " + applied.Count + "/" + (applied.Count + failed.Count) + " 已生效"
                 + (failed.Count > 0 ? "（未命中 " + failed.Count + " 条）" : ""));

        // ★R671：一条都没挂上 ⇒ 撤掉「已挂过」标记，让下一次（出手时/下一场）还能重试。
        //   入场钩子里命令系统可能尚未就绪，不给重试机会就等于这批怪永久零常驻。
        if (applied.Count == 0 && failed.Count > 0) Done.Remove(self);
    }
}
