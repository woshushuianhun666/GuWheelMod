// GuSeerPoolAdapter.cs —— 把「异兽招式数据」并入仙道招式池（玩家可见文本一律中性，不出现外部模组字样/怪物名）
// 依赖：GuSeerData.g.cs（数据）、GuSeer54MovePool.g.cs（现有 170 条池）、GuSeerBridge.cs（反射挂 Power）
// 接线：GuSeer54Behavior.cs 的 Build() 里
//   -     var pool = GuSeer54MovePool.All;
//   +     var pool = GuSeerPoolAdapter.EffectivePool;
// 开关：user://guwheel_seer_pool_on.txt —— 默认【开】；文件内容写 0 则关闭（回到原 170 条池）。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSeerPoolAdapter
{
    internal const string SwitchFile = "user://guwheel_seer_pool_on.txt";

    private static bool? _on;

    /// <summary>异兽招式是否并入池。默认开；<c>guwheel_seer_pool_on.txt</c> 内容为 0 时关闭。</summary>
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
            GD.Print("[仙道招式池] " + (on ? "开" : "关（只用原 170 条）"));
            return on;
        }
    }

    private static GuSeer54MovePool.MoveData[]? _merged;

    /// <summary>池子条目 id → (外部怪物类名, 原 move id)。只在内存里用，供原招式通路回查。</summary>
    private static readonly Dictionary<string, (string Monster, string OrigId)> SourceOf = new(StringComparer.Ordinal);

    internal static bool TryGetSource(string poolMoveId, out string monster, out string origId)
    {
        // 必须确保池子已合并（Merge 里才会填 SourceOf）
        _ = EffectivePool;
        if (SourceOf.TryGetValue(poolMoveId, out var v)) { monster = v.Monster; origId = v.OrigId; return true; }
        monster = ""; origId = "";
        return false;
    }

    /// <summary>Build() 用的池：默认 = 原 170 条 + 异兽 512 条。</summary>
    internal static GuSeer54MovePool.MoveData[] EffectivePool
        => Enabled ? (_merged ??= Merge()) : GuSeer54MovePool.All;

    private static GuSeer54MovePool.MoveData[] Merge()
    {
        var all = new List<GuSeer54MovePool.MoveData>(GuSeer54MovePool.All.Length + GuSeerData.Moves.Length);
        all.AddRange(GuSeer54MovePool.All);

        int added = 0, dup = 0, seq = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in GuSeer54MovePool.All) seen.Add(m.Id);

        foreach (var m in GuSeerData.Moves)
        {
            // 对外只出现 "XD_0001_MOVE_ID" 这种中性编号；来源名统一「仙道」，不含任何外部怪物名。
            seq++;
            string id = "XD_" + seq.ToString("D4") + "_" + m.Id;
            if (!seen.Add(id)) { dup++; continue; }
            all.Add(new GuSeer54MovePool.MoveData(id, "仙道", m.Intents, m.Actions));
            // R628：记下"这条池子条目 -> (哪只外部怪物, 原 move id)"，原招式通路的唯一入口。
            //   只在本模组内部用，玩家看不到（显示名仍是 XD_xxxx）。
            SourceOf[id] = (m.Monster, m.Id);
            added++;
        }

        GD.Print("[仙道招式池] 合并完成：原 " + GuSeer54MovePool.All.Length + " 条 + 新增 " + added
                 + " 条 = " + all.Count + " 条（重名跳过 " + dup + "）");
        return all.ToArray();
    }

    /// <summary>启动自检：初始化阶段就把池子规模打进日志，不必进战斗即可确认并入成功。</summary>
    internal static void SelfCheck()
    {
        var pool = EffectivePool;
        int attack = 0;
        foreach (var m in pool)
            if (m.Intents.Contains("single") || m.Intents.Contains("multi")) attack++;
        GD.Print("[仙道招式池] 自检：共 " + pool.Length + " 条（可攻击 " + attack + " 条）；外源常驻包 "
                 + CountPassivePacks() + " 只已载入；跨模组通路 "
                 + (GuSeerBridge.Available ? "已接通" : "暂未接通（外部模组晚加载时会自动重试）"));

        // 外部模组通常比本模组晚加载：后台复检一次，60 秒内给出最终结论。
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            for (int i = 0; i < 6 && !GuSeerBridge.Available; i++)
                await System.Threading.Tasks.Task.Delay(10000);
            GD.Print("[仙道招式池] 通路复检：" + (GuSeerBridge.Available ? "已接通" : "仍未接通"));
        });
    }

    private static int CountPassivePacks()
    {
        int n = 0;
        foreach (var row in GuSeerData.PassivePacks)
            if (row.IndexOf('|') > 0) n++;
        return n;
    }

    // ── 招式 buff/debuff 的 seer.* 分支 ───────────────────────────────
    // GuSeerData 里 buff/debuff 的 Power 名写成 "seer.SeerXxxPower"，表示要挂外部模组自己的 Power。
    // 接线（GuSeer54.g.cs 的 BuffByName / DebuffByName 的 default 分支各换 1 行）：
    //   -     default: return Task.CompletedTask;
    //   +     default: return GuSeerPoolAdapter.BuffSelfAsync(name, base.Creature, n);
    //   debuff 侧：
    //   +     default: return GuSeerPoolAdapter.DebuffPlayersAsync(name, targets, n);

    internal static Task BuffSelfAsync(string name, Creature? self, int n)
    {
        if (self is null) return Task.CompletedTask;
        if (!name.StartsWith("seer.", StringComparison.Ordinal))
            return Task.CompletedTask;   // 非 seer 且不在白名单：维持原逻辑（静默丢弃）
        return BridgeAsync(name.Substring(5), self, n);
    }

    internal static Task DebuffPlayersAsync(string name, IEnumerable<Creature>? targets, int n)
    {
        if (targets is null) return Task.CompletedTask;
        if (!name.StartsWith("seer.", StringComparison.Ordinal))
            return Task.CompletedTask;
        return BridgeManyAsync(name.Substring(5), targets, n);
    }

    private static async Task BridgeAsync(string power, Creature self, int n)
    {
        try
        {
            bool ok = await GuSeerBridge.ApplyToOneAsync(power, self, n, self);
            if (!ok) GD.PrintErr("[仙道招式池] 招式增益挂载失败：" + power);
        }
        catch (Exception e) { GD.PrintErr("[仙道招式池] 招式增益异常：" + power + " → " + e.Message); }
    }

    private static async Task BridgeManyAsync(string power, IEnumerable<Creature> targets, int n)
    {
        try
        {
            bool ok = await GuSeerBridge.ApplyToManyAsync(power, targets, n, null);
            if (!ok) GD.PrintErr("[仙道招式池] 招式减益挂载失败：" + power);
        }
        catch (Exception e) { GD.PrintErr("[仙道招式池] 招式减益异常：" + power + " → " + e.Message); }
    }
}
