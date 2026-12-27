// ─────────────────────────────────────────────────────────────
//  荒兽/荒植/异兽 遭遇池（R669）
//  设计：怪物本体 511 个（GuBeastMonsters.g.cs），这里只放 3 个"池化遭遇"：
//        普通房（普通档 1~2 只）/ 精英房（精英 1 只 + 普通 0~2 只）/ 荒兽房（Boss 档 1 只 + 精英 0~1 只）
//  随机：每次 GenerateMonsters 用新种子（TickCount 派生）⇒ 每局、每场都不同。
//  开关：user://guwheel_beast_off.txt 存在 = 关闭（默认开）。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>荒兽池遭遇基类：按档位随机组队。</summary>
public abstract class GuBeastEncounterBase : EncounterModel
{
    public override RoomType RoomType => RoomType.Monster;

    protected abstract string MainTier { get; }
    protected abstract int MinCount { get; }
    protected abstract int MaxCount { get; }
    protected virtual string? ExtraTier => null;
    protected virtual int ExtraMax => 0;

    private static readonly Random FallbackRng = new Random(unchecked(System.Environment.TickCount * 7919));

    /// <summary>
    /// R669：本场随机源 = Fnv1a(本局种子 | 幕 | 层数 | 本局第 N 次遭遇)。
    /// 同一局面同一场固定（不会每帧抖），换局/换种子立即不同。
    /// 取不到 RunState（主菜单预览等）时回退 TickCount。
    /// </summary>
    private static Random NewRng()
    {
        try
        {
            var st = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
            if (st is null) return FallbackRng;

            ulong seed = 0;
            var rngProp = st.GetType().GetProperty("Rng");
            var rng = rngProp?.GetValue(st);
            var seedProp = rng?.GetType().GetProperty("Seed");
            object? raw = seedProp?.GetValue(rng);
            if (raw is ulong u) seed = u;
            else if (raw is long l) seed = unchecked((ulong)l);
            else if (raw is int i) seed = unchecked((ulong)i);
            if (seed == 0) return FallbackRng;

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
            Mix(seed); Mix((ulong)(uint)act); Mix((ulong)(uint)floor); Mix((ulong)(uint)_encounterSeq++);
            return new Random(unchecked((int)(uint)(h ^ (h >> 32))));
        }
        catch { return FallbackRng; }
    }

    private static int _encounterSeq;

    public override IEnumerable<MonsterModel> AllPossibleMonsters
    {
        get
        {
            var list = new List<MonsterModel>();
            list.AddRange(ResolvedPool(MainTier));
            list.AddRange(ResolvedPool(ExtraTier));
            return list;
        }
    }

    // ★R745：档位级缓存 —— AllPossibleMonsters 每次都会把整档遍历一遍（普通档 280 条），
    // 而它会被图鉴/遭遇预览反复调用。只有「整档全部解析成功」才缓存，缺一条就不缓存（下次重试）。
    private static readonly Dictionary<string, MonsterModel[]> PoolCache = new(StringComparer.Ordinal);

    private static MonsterModel[] ResolvedPool(string? tier)
    {
        if (string.IsNullOrEmpty(tier)) return Array.Empty<MonsterModel>();
        lock (PoolCache)
        {
            if (PoolCache.TryGetValue(tier, out var hit)) return hit;
        }
        var recs = PoolOf(tier);
        var tmp = new List<MonsterModel>(recs.Length);
        bool all = true;
        foreach (var rec in recs)
        {
            var m = ModelByEntry(rec.Entry);
            if (m is null) { all = false; continue; }
            tmp.Add(m);
        }
        var arr = tmp.ToArray();
        if (all && arr.Length > 0) { lock (PoolCache) PoolCache[tier] = arr; }
        return arr;
    }

    protected override IReadOnlyList<(MonsterModel, string?)> GenerateMonsters()
    {
        // R669b：此时必在局内，LocManager 一定非 null ⇒ 强制补一次名字注入（启动期轮询兜底）。
        try { GuBeastLoc.EnsureInjected(); } catch { }
        var rnd = NewRng();
        var outList = new List<(MonsterModel, string?)>();
        int n = rnd.Next(MinCount, MaxCount + 1);
        for (int i = 0; i < n; i++) AddOne(outList, MainTier, rnd);
        if (ExtraTier is not null && ExtraMax > 0)
        {
            int k = rnd.Next(0, ExtraMax + 1);
            for (int i = 0; i < k; i++) AddOne(outList, ExtraTier, rnd);
        }
        if (outList.Count == 0) AddOne(outList, "普通", rnd);
        return outList;
    }

    private static GuBeastRec[] PoolOf(string? tier) => tier switch
    {
        "普通" => GuBeastData.Normal,
        "精英" => GuBeastData.Elite,
        "Boss/精英" => GuBeastData.Boss,
        _ => Array.Empty<GuBeastRec>(),
    };

    // ★R744：同人物池 —— 建一次 类名→类型 字典 + 解析结果缓存，避免 AllPossibleMonsters 每次上万次比较。
    private static Dictionary<string, Type>? _typeByName;
    private static readonly Dictionary<string, MonsterModel> ModelCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object ModelCacheLock = new();

    private static Dictionary<string, Type> TypeByName()
    {
        var d = _typeByName;
        if (d is not null) return d;
        d = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in GuBeastRegistry.MonsterTypes) d[t.Name] = t;
        _typeByName = d;
        return d;
    }

    private static MonsterModel? ModelByEntry(string entry)
    {
        lock (ModelCacheLock)
        {
            if (ModelCache.TryGetValue(entry, out var hit)) return hit;
        }
        try
        {
            if (!TypeByName().TryGetValue(entry, out var ty)) return null;
            var m = ModelDb.GetByIdOrNull<MonsterModel>(ModelDb.GetId(ty));
            if (m is not null)
            {
                lock (ModelCacheLock) ModelCache[entry] = m;
            }
            return m;
        }
        catch (Exception e)
        {
            Log.Warn("[荒兽池] 取模型失败 " + entry + ": " + e.Message);
            return null;
        }
    }

    private static void AddOne(List<(MonsterModel, string?)> list, string tier, Random rnd)
    {
        var pool = PoolOf(tier);
        if (pool.Length == 0) return;
        for (int guard = 0; guard < 8; guard++)
        {
            var rec = pool[rnd.Next(pool.Length)];
            var proto = ModelByEntry(rec.Entry);
            if (proto is null) continue;
            list.Add((proto.ToMutable(), null));
            return;
        }
    }
}

/// <summary>普通房：普通档 1~2 只（野兽~万兽王）。</summary>
public sealed class GuBeastEncounterNormal : GuBeastEncounterBase
{
    protected override string MainTier => "普通";
    protected override int MinCount => 1;
    protected override int MaxCount => 2;
}

/// <summary>精英房：精英档 1 只 + 普通档 0~2 只（兽皇~上古）。</summary>
public sealed class GuBeastEncounterElite : GuBeastEncounterBase
{
    public override RoomType RoomType => RoomType.Elite;
    protected override string MainTier => "精英";
    protected override int MinCount => 1;
    protected override int MaxCount => 1;
    protected override string? ExtraTier => "普通";
    protected override int ExtraMax => 2;
}

/// <summary>荒兽房：Boss 档 1 只 + 精英 0~1 只（太古及以上）；按精英房投放，不动本体 Boss 链。</summary>
public sealed class GuBeastEncounterBossTier : GuBeastEncounterBase
{
    public override RoomType RoomType => RoomType.Elite;
    protected override string MainTier => "Boss/精英";
    protected override int MinCount => 1;
    protected override int MaxCount => 1;
    protected override string? ExtraTier => "精英";
    protected override int ExtraMax => 1;
}

/// <summary>
/// 把 3 个荒兽池遭遇并进**蛊界第 2 幕（GuAct2Wangu）**的遭遇池。
/// 只认这一个幕：原版第 1/2/3 幕、蛊界第 1/3 幕一律不注入（玩家走原版幕就看不到荒兽）。
/// R669b 关键修正：本体 AllWeak/AllRegular/AllElite/AllBoss 都是各自 `??=` 缓存的派生列表
/// （ActModel.cs:144/149/154/159/164），只 patch AllEncounters 时，若派生列表先被访问过，
/// 荒兽就永远进不了地图。故三条 getter 各挂一次，统一去重。
/// </summary>
internal static class GuBeastPoolInject
{
    internal static readonly Type[] AllTypes =
    {
        typeof(GuBeastEncounterNormal),
        typeof(GuBeastEncounterElite),
        typeof(GuBeastEncounterBossTier),
    };

    private static bool? _off;
    private static int _logged;
    private static int _missLogged;

    /// <summary>★R734：进到目标幕后 ModelDb 里仍一个都取不到 ⇒ 这不是「早期快照」，是真的抽不到怪。
    /// 以前的 收录=False 只在启动期打一次，玩家看到 False 也无从判断是时机问题还是真没注册；
    /// 这里在真正取用的时刻再判一次，把「0/3 取到」打成一行显式告警。</summary>
    private static void ReportMissIfAny(int resolved, string who)
    {
        if (resolved > 0) return;
        if (System.Threading.Interlocked.Increment(ref _missLogged) > 3) return;
        GD.PrintErr("[荒兽池] 池化遭遇在 ModelDb 中 0/" + AllTypes.Length + " 可取（" + who
                    + "）⇒ 本次幕内抽不到我方荒兽；检查 GuBeastEncounterNormal/Elite/BossTier 是否被本体扫描");
    }

    /// <summary>★R673（用户 2026-12-22：「每二幕包括以后的我们专属蛊界地图的幕数都会出现，
    /// 原版杀戮尖塔的幕数不会出现这些怪物」）：凡蛊界幕（GuTemplateAct）都出荒兽池，
    /// 但排除第 1 幕·蛊界（GuAct1Wangu）；原版幕不是 GuTemplateAct ⇒ 一律不注入。
    /// ★与人物池 GuPersonPoolInject.IsTargetAct 同一判定，两边不许再走偏。</summary>
    internal static bool IsTargetAct(ActModel? act)
        => act is GuWheelMod.GuTemplateAct && act is not GuWheelMod.GuAct1Wangu;

    internal static bool Off
    {
        get
        {
            // R669c：主开关走 GuModSettings（设置页与「蛊界配置台」同键），文件留作老式兜底。
            try { if (!GuModSettings.GuBeastPoolEnabled) return true; } catch { }
            if (_off.HasValue) return _off.Value;
            bool off = false;
            try { off = Godot.FileAccess.FileExists("user://guwheel_beast_off.txt"); }
            catch { off = false; }
            _off = off;
            return off;
        }
    }

    /// <summary>向给定遭遇列表补齐缺失的荒兽池遭遇，返回新列表。非目标幕原样返回。</summary>
    internal static IEnumerable<EncounterModel> Fill(ActModel? act, IEnumerable<EncounterModel>? src, string who)
    {
        var list = src?.ToList() ?? new List<EncounterModel>();
        if (!IsTargetAct(act)) return list;
        if (Off) return list;
        int added = 0;
        int resolved = 0;
        foreach (Type t in AllTypes)
        {
            try
            {
                var e = ModelDb.GetByIdOrNull<EncounterModel>(ModelDb.GetId(t));
                if (e is null) continue;
                resolved++;
                if (!list.Any(x => x is not null && x.Id == e.Id)) { list.Add(e); added++; }
            }
            catch (Exception ex) { Log.Warn("[荒兽池] 遭遇注入跳过 " + t.Name + ": " + ex.Message); }
        }
        ReportMissIfAny(resolved, who);
        GuModelDbAudit.RunOnce(who);
        if (added > 0 && System.Threading.Interlocked.Increment(ref _logged) <= 4)
            GD.Print("[荒兽池] 遭遇已并入 " + who + "：+" + added + "（当前 " + list.Count + " 个）");
        return list;
    }
}

[HarmonyLib.HarmonyPatch(typeof(ActModel), nameof(ActModel.AllEncounters), HarmonyLib.MethodType.Getter)]
internal static class GuBeastPatchAll
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref IEnumerable<EncounterModel> __result)
        => __result = GuBeastPoolInject.Fill(__instance, __result, "AllEncounters/" + __instance.GetType().Name);
}

[HarmonyLib.HarmonyPatch(typeof(ActModel), nameof(ActModel.AllRegularEncounters), HarmonyLib.MethodType.Getter)]
internal static class GuBeastPatchRegular
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref IEnumerable<EncounterModel> __result)
        => __result = GuBeastPoolInject.Fill(__instance, __result, "AllRegularEncounters/" + __instance.GetType().Name);
}

[HarmonyLib.HarmonyPatch(typeof(ActModel), nameof(ActModel.AllEliteEncounters), HarmonyLib.MethodType.Getter)]
internal static class GuBeastPatchElite
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref IEnumerable<EncounterModel> __result)
        => __result = GuBeastPoolInject.Fill(__instance, __result, "AllEliteEncounters/" + __instance.GetType().Name);
}

// 注意：**不**注入 AllWeakEncounters（IsWeak==true 的弱怪池用于第一幕开场）。
// 荒兽最低也是百兽王(2转)，放进弱怪池会让开局难度失控 ⇒ 只进 Regular / Elite / All。
