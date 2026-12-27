// ─────────────────────────────────────────────────────────────
//  蛊界·人物池 遭遇（R672）
//  设计照荒兽池：怪物本体 475 位（GuPersonMonsters.g.cs），这里只放 3 个「池化遭遇」：
//    普通房（普通档 1~2 位）/ 精英房（精英 1 位 + 普通 0~2 位）/ 枭雄房（Boss 档 1 位 + 精英 0~1 位）
//  随机：Fnv1a(本局种子 | 幕 | 层数 | 本局第 N 次遭遇) ⇒ 同一局同一场固定，换局立刻不同。
//  地点：进**蛊界幕第 2 幕起及以后所有专属蛊界幕**（GuTemplateAct 且非 GuAct1Wangu），原版幕一律不注入。
//        用户口径：蛊界专属图的固定 BOSS 是尊者 BOSS，所以「枭雄房」也按 Elite 投放，绝不动本体 BOSS 链。
//  开关：user://guwheel_person_off.txt 存在即关（默认开，另在派活单里要求补 GuModSettings 同键开关）。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>人物池遭遇基类：按档位随机组队。</summary>
public abstract class GuPersonEncounterBase : EncounterModel
{
    public override RoomType RoomType => RoomType.Monster;

    protected abstract string MainTier { get; }
    protected abstract int MinCount { get; }
    protected abstract int MaxCount { get; }
    protected virtual string? ExtraTier => null;
    protected virtual int ExtraMax => 0;

    private static readonly Random FallbackRng = new(unchecked(System.Environment.TickCount * 6151));
    private static int _encounterSeq;

    /// <summary>本场随机源 = Fnv1a(本局种子 | 幕 | 层数 | 本局第 N 次遭遇)。取不到 RunState 回退 TickCount。</summary>
    private static Random NewRng()
    {
        try
        {
            var st = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
            if (st is null) return FallbackRng;

            ulong seed = 0;
            var rng = st.GetType().GetProperty("Rng")?.GetValue(st);
            object? raw = rng?.GetType().GetProperty("Seed")?.GetValue(rng);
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

    // ★R745：同荒兽池 —— 档位级缓存，整档全解析成功才缓存。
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
        // 此时必在局内，LocManager 一定非 null ⇒ 强制补一次名字注入。
        try { GuPersonLoc.EnsureInjected(); } catch { }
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

    private static GuPersonRec[] PoolOf(string? tier) => tier switch
    {
        "普通" => GuPersonData.Normal,
        "精英" => GuPersonData.Elite,
        "Boss/精英" => GuPersonData.Boss,
        _ => Array.Empty<GuPersonRec>(),
    };

    // ★R744：原实现每取一只都 `MonsterTypes.First(类名比较)`（475 次线性比较）+ ModelDb.GetId，
    // 而 AllPossibleMonsters 一次要遍历 330 条 —— 相当于每次上万次字符串比较。
    // 这里建一次 类名→类型 字典 + 解析结果缓存；只缓存成功的，避免早期 ModelDb 未就绪时把 null 钉死。
    private static Dictionary<string, Type>? _typeByName;
    private static readonly Dictionary<string, MonsterModel> ModelCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object ModelCacheLock = new();

    private static Dictionary<string, Type> TypeByName()
    {
        var d = _typeByName;
        if (d is not null) return d;
        d = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in GuPersonRegistry.MonsterTypes) d[t.Name] = t;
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
            Log.Warn("[人物池] 取模型失败 " + entry + ": " + e.Message);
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

/// <summary>普通房：普通档 1~2 位。</summary>
public sealed class GuPersonEncounterNormal : GuPersonEncounterBase
{
    protected override string MainTier => "普通";
    protected override int MinCount => 1;
    protected override int MaxCount => 2;
}

/// <summary>精英房：精英档 1 位 + 普通档 0~2 位。</summary>
public sealed class GuPersonEncounterElite : GuPersonEncounterBase
{
    public override RoomType RoomType => RoomType.Elite;
    protected override string MainTier => "精英";
    protected override int MinCount => 1;
    protected override int MaxCount => 1;
    protected override string? ExtraTier => "普通";
    protected override int ExtraMax => 2;
}

/// <summary>枭雄房：Boss 档 1 位 + 精英 0~1 位（按精英房投放，不动本体 BOSS 链）。</summary>
public sealed class GuPersonEncounterBoss : GuPersonEncounterBase
{
    public override RoomType RoomType => RoomType.Elite;
    protected override string MainTier => "Boss/精英";
    protected override int MinCount => 1;
    protected override int MaxCount => 1;
    protected override string? ExtraTier => "精英";
    protected override int ExtraMax => 1;
}

/// <summary>
/// 把 3 个池化遭遇并进**蛊界幕**（第 2 幕起，含之后全部 13 个蛊界专属幕）。
/// ★R673 与荒兽池同步：两边都按「GuTemplateAct 且非 GuAct1Wangu」判定，原版幕不注入。
/// </summary>
internal static class GuPersonPoolInject
{
    internal static readonly Type[] AllTypes =
    {
        typeof(GuPersonEncounterNormal),
        typeof(GuPersonEncounterElite),
        typeof(GuPersonEncounterBoss),
    };

    private static bool? _off;
    private static int _logged;
    private static int _missLogged;

    /// <summary>★R734：与荒兽池同一处理 —— 启动期 diag 的「收录=False」只是时机早，
    /// 真正取用（进目标幕）时若仍 0/3 取到才是我方池子没进 ModelDb 的硬故障，必须显式告警。</summary>
    private static void ReportMissIfAny(int resolved, string who)
    {
        if (resolved > 0) return;
        if (System.Threading.Interlocked.Increment(ref _missLogged) > 3) return;
        GD.PrintErr("[人物池] 池化遭遇在 ModelDb 中 0/" + AllTypes.Length + " 可取（" + who
                    + "）⇒ 本次幕内抽不到我方人物；检查 GuPersonEncounterNormal/Elite/Boss 是否被本体扫描");
    }

    /// <summary>
    /// ★R673（用户 2026-12-22 澄清：「每二幕包括以后的我们专属蛊界地图的幕数都会出现，
    ///   原版本杀戮尖塔的幕数是不会出现这些怪物的」）：
    ///   判定 = **蛊界幕**（<see cref="GuWheelMod.GuTemplateAct"/>，即第 2~14 幕的蛊界专属幕）全开，
    ///   但排除 <see cref="GuWheelMod.GuAct1Wangu"/>（第 1 幕·蛊界，用户口径从第 2 幕起）；
    ///   原版幕（Overgrowth/Hive/Glory/Underdocks 本体实例）不是 GuTemplateAct ⇒ 一律不注入。
    /// </summary>
    internal static bool IsTargetAct(ActModel? act)
        => act is GuWheelMod.GuTemplateAct && act is not GuWheelMod.GuAct1Wangu;

    internal static bool Off
    {
        get
        {
            // ★R763：设置页/配置台开关优先（`gu_person_pool`）。用户口径「配置双端同源」：
            //   设置页与配置台写同一个键，这里必须即时读它，不能只认文件旗标。
            try
            {
                if (!GuModSettings.GuPersonPoolEnabled) return true;
            }
            catch { }
            if (_off.HasValue) return _off.Value;
            bool off = false;
            try { off = Godot.FileAccess.FileExists("user://guwheel_person_off.txt"); }
            catch { off = false; }
            _off = off;
            return off;
        }
    }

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
            catch (Exception ex) { Log.Warn("[人物池] 遭遇注入跳过 " + t.Name + ": " + ex.Message); }
        }
        ReportMissIfAny(resolved, who);
        GuModelDbAudit.RunOnce(who);
        if (added > 0 && System.Threading.Interlocked.Increment(ref _logged) <= 4)
            GD.Print("[人物池] 遭遇已并入 " + who + "：+" + added + "（当前 " + list.Count + " 个）");
        return list;
    }
}

[HarmonyLib.HarmonyPatch(typeof(ActModel), nameof(ActModel.AllEncounters), HarmonyLib.MethodType.Getter)]
internal static class GuPersonPatchAll
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref IEnumerable<EncounterModel> __result)
        => __result = GuPersonPoolInject.Fill(__instance, __result, "AllEncounters/" + __instance.GetType().Name);
}

[HarmonyLib.HarmonyPatch(typeof(ActModel), nameof(ActModel.AllRegularEncounters), HarmonyLib.MethodType.Getter)]
internal static class GuPersonPatchRegular
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref IEnumerable<EncounterModel> __result)
        => __result = GuPersonPoolInject.Fill(__instance, __result, "AllRegularEncounters/" + __instance.GetType().Name);
}

[HarmonyLib.HarmonyPatch(typeof(ActModel), nameof(ActModel.AllEliteEncounters), HarmonyLib.MethodType.Getter)]
internal static class GuPersonPatchElite
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ActModel __instance, ref IEnumerable<EncounterModel> __result)
        => __result = GuPersonPoolInject.Fill(__instance, __result, "AllEliteEncounters/" + __instance.GetType().Name);
}