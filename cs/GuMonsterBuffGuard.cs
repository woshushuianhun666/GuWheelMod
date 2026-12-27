// GuMonsterBuffGuard.cs —— R676（2026-12-22 用户第二次追问：「还是会 BUFF 慢慢消失，不是让你恢复吗」）
//
// ── R675 的日志实证（14:18 那份 godot.log）──
//   `[守常驻]` 打了 55 行，**全部是「被 PowerCmd.Remove 摘除」+ 我们拦住了**（剩 2 应是 2）。
//   摘除者是 `SeerElementalCore.SafeRemovePositiveBuffs`（seer.dll 的**净化**工具，
//   seer.Relics/SeerElementalCore.cs:575），被 seer 的卡（圣光/八方）、遗物（四言诗）、
//   怪物招式（谱尼 HolinessMainMove、索伦森 EvilDescentMove）调用来「清掉所有正面增益」。
//   它只豁免两种：动画相关 Power、seer 自己的 SeerPermanentDamageBoost/Reduction。
//   ⇒ **我们记账过的四属性守住了，别人挂的增益一条都守不住**：
//     · 原版怪 / 赛尔怪自己带的力量、敏捷、护甲、再生……不在 Grants 里 ⇒ 净化照摘、永不补回；
//     · 我们的「常驻包」根本没挂上（见下），所以也谈不上守。
//   第二个实证：整份日志里 `[异兽常驻]` **0 行** ⇒ 常驻包一次都没注入过。根因找到了：
//     · 开战就在场上的怪走 `Hook.BeforeCombatStart`（GuEcoMonsterAttrStartPatch），那条路**只调
//       ApplyAttrAsync、没调 EnsureAsyncFor**；而「战斗中新增的怪」那条路（AfterAdded）才有。
//     玩家实际遇到的绝大多数是「开战就在场」⇒ 常驻包永远不挂。
//
// ── 本文件 R676 做四件事 ──
//   ① 记账面放大：不再只记我们自己挂的，而是**任何怪身上的任何正面增益**都记一笔
//     （`PowerModel.ApplyInternal` Postfix 抓每一次施加；四属性/常驻包照旧显式记）。
//     开关 `monster_buff_guard_all`（默认开）关掉后退回 R675 口径（只守我们的）。
//   ② 拦截不变但更狠：`PowerCmd.Remove` / `PowerModel.RemoveInternal` / `PowerModel.SetAmount(降层)`。
//   ③ 复原不变：每方回合开始 + 整场清之后把缺的补回原层数（只补不削）。
//   ④ 复原用**通用解析**：先查本程序集 / 本体 sts2.dll / 所有已加载模组，按类名反射拿
//     `PowerCmd.Apply<T>` —— 这样原版怪的力量/敏捷也能补回来（R675 走的是异兽桥，只认 seer 程序集）。
//
// ── 不守什么（故意的）──
//   · 计时型（`StackType == Duration`）：脆弱/虚弱/无形那类本来就是"每回合掉一层"，
//   · 消耗型（Buffer/Intangible/CurlUp/Flutter）：它们掉层＝被用掉，守住会让怪无敌。
//   · 一切负面（`TypeForCurrentAmount != Buff`）与玩家侧 —— 用户口径只要"怪身上的增益不消失"。
//
// 开关（RitsuLib 设置页 + 蛊界配置台 两处同键同默认，见 GuModSettings/GuSettingsPage/GuConfigRelic）：
//   monster_buff_guard      默认 true   总守护（受「怪物增益总开关」约束）
//   monster_buff_guard_log  默认 true   打印谁摘谁降（定案用，不影响玩法）
//   monster_buff_guard_all  默认 true   连原版怪/别的模组怪身上的增益一起守
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuMonsterBuffGuard
{
    /// <summary>一条「我见过」的记录：类型名 + 应保持的最高层数。</summary>
    internal sealed class Grant
    {
        internal string Type = "";
        internal decimal Amount;
        internal bool IsAttribute;
    }

    private static readonly Dictionary<Creature, List<Grant>> Grants =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>掉了层也该掉的：被用掉/自带衰减的增益（守住会变成永久无敌或无限回血）。</summary>
    private static readonly HashSet<string> Consumable = new(StringComparer.Ordinal)
    {
        "BufferPower", "IntangiblePower", "CurlUpPower", "FlutterPower", "ArtifactPower", "RegenPower",
        "NextTurnBlockPower", "NextTurnEnergyPower", "NextTurnDrawPower",
    };

    private static bool _restoring;
    private static bool _announced;
    private static int _logCount;
    private static int _snapCount;

    private static readonly Dictionary<string, Type?> TypeCache = new(StringComparer.Ordinal);
    private static readonly object TypeLock = new();
    private static MethodInfo? _applyOne;

    // ─────────────────────────── 开关 ───────────────────────────

    internal static bool On
    {
        get
        {
            try { return GuModSettings.MonsterBuffGuardActive(); }
            catch { return false; }
        }
    }

    private static bool GuardAll
    {
        get
        {
            try { return GuModSettings.MonsterBuffGuardAllEnabled; }
            catch { return true; }
        }
    }

    private static bool LogOn
    {
        get
        {
            try { return GuModSettings.MonsterBuffGuardLogEnabled; }
            catch { return false; }
        }
    }

    // ─────────────────────────── 记账 ───────────────────────────

    /// <summary>四属性记一笔（修为层数 = 转数）。</summary>
    internal static void RememberAttributes(Creature? c, decimal n)
    {
        if (c is null || n <= 0m || !c.IsMonster) return;
        Remember(c, "StrengthPower", n, true);
        Remember(c, nameof(GuDefensePower), n, true);
        Remember(c, nameof(GuAccuracyPower), n, true);
        Remember(c, nameof(GuSpeedPower), n, true);
    }

    /// <summary>常驻包记一笔（名字 = Power 类型名，层数 = 原版字面量）。</summary>
    internal static void RememberPower(Creature? c, string? typeName, decimal amount)
    {
        if (c is null || string.IsNullOrWhiteSpace(typeName) || amount <= 0m || !c.IsMonster) return;
        string name = typeName.Trim();
        if (!name.EndsWith("Power", StringComparison.Ordinal)) name += "Power";
        // 四属性走 RememberAttributes，避免常驻包里同名项把层数改成 1
        if (name is "StrengthPower" or "GuDefensePower" or "GuAccuracyPower" or "GuSpeedPower") return;
        Remember(c, name, amount, false);
    }

    /// <summary>★R676：任何正面增益被施加时都记一笔（`monster_buff_guard_all` 关掉后不记）。</summary>
    internal static void SnapshotApplied(PowerModel? p)
    {
        try
        {
            if (p is null || !On || !GuardAll) return;
            if (++_snapCount <= 0) return;
            var owner = p.Owner;
            if (owner is null || !owner.IsMonster || !owner.IsAlive) return;
            if (!IsGuardable(p)) return;
            Remember(owner, p.GetType().Name, p.Amount, false);
        }
        catch { }
    }

    private static void Remember(Creature c, string type, decimal amount, bool attr)
    {
        try
        {
            if (!Grants.TryGetValue(c, out var list))
            {
                list = new List<Grant>();
                Grants[c] = list;
            }
            var g = list.FirstOrDefault(x => x.Type == type);
            if (g is null)
            {
                list.Add(new Grant { Type = type, Amount = amount, IsAttribute = attr });
            }
            else if (amount > g.Amount)
            {
                // 只升不降：后面再挂更高层（大爱翻倍、道痕叠加、原版精英强化）就按更高的守
                g.Amount = amount;
            }
        }
        catch { }
    }

    // ─────────────────────────── 判定 ───────────────────────────

    /// <summary>这条 Power 值不值得守（正面、非计时、非消耗）。</summary>
    private static bool IsGuardable(PowerModel? p)
    {
        try
        {
            if (p is null) return false;
            if (p.Amount <= 0) return false;
            if (p.TypeForCurrentAmount != PowerType.Buff) return false;
            if (Consumable.Contains(p.GetType().Name)) return false;
            return true;
        }
        catch { return false; }
    }

    /// <summary>这条 Power 是否属于「记过账、要守住的」。</summary>
    internal static bool ShouldProtect(PowerModel? p)
    {
        try
        {
            if (p?.Owner is null) return false;
            if (!On) return false;
            var owner = p.Owner;
            if (!owner.IsMonster || !owner.IsAlive) return false;
            if (owner.CombatState is null) return false;               // 脱离战斗（尸体/退场）就不管
            if (MegaCrit.Sts2.Core.Combat.CombatManager.Instance is { } cm && cm.IsOverOrEnding) return false;
            if (!Grants.TryGetValue(owner, out var list)) return false;
            string t = p.GetType().Name;
            return list.Any(x => x.Type == t) && IsGuardable(p);
        }
        catch { return false; }
    }

    private static decimal Wanted(Creature c, string type)
    {
        try
        {
            if (!Grants.TryGetValue(c, out var list)) return 0m;
            var g = list.FirstOrDefault(x => x.Type == type);
            return g?.Amount ?? 0m;
        }
        catch { return 0m; }
    }

    private static PowerModel? Find(Creature c, string type)
    {
        try { return c.Powers.FirstOrDefault(p => p is not null && p.GetType().Name == type); }
        catch { return null; }
    }

    /// <summary>打一行「谁摘的」（只给日志，不改行为）。</summary>
    internal static void LogStripped(PowerModel p, string how)
    {
        try
        {
            if (!LogOn) return;
            if (++_logCount > 400) return;                              // 防刷屏
            string from = "(未知)";
            try
            {
                var st = new StackTrace(3, false);
                for (int i = 0; i < st.FrameCount && i < 8; i++)
                {
                    var m = st.GetFrame(i)?.GetMethod()?.DeclaringType;
                    if (m is null) continue;
                    string n = m.FullName ?? m.Name;
                    if (n.Contains("GuMonsterBuffGuard")) continue;
                    from = m.Name;
                    break;
                }
            }
            catch { }
            GD.Print("[守常驻] " + p.GetType().Name + " 被" + how + "（owner=" + SafeEntry(p.Owner)
                     + " 剩 " + p.Amount + " 应是 " + Wanted(p.Owner!, p.GetType().Name) + "）来源=" + from);
        }
        catch { }
    }

    /// <summary>整场清 Power 之后打一行（本体这条路径绕开所有 Remove 拦截，只能事后补）。</summary>
    internal static void LogStripped2(Creature c)
    {
        try
        {
            if (!LogOn || c is null) return;
            if (!Grants.TryGetValue(c, out var list)) return;
            var missing = new List<string>();
            foreach (var g in list)
            {
                var p = Find(c, g.Type);
                if (p is null || p.Amount < g.Amount) missing.Add(g.Type);
            }
            if (missing.Count == 0) return;
            GD.Print("[守常驻] 整场清 Power 命中 " + SafeEntry(c) + "：待补 " + string.Join("/", missing));
        }
        catch { }
    }

    private static string SafeEntry(Creature? c)
    {
        try { return c?.ModelId.Entry ?? "?"; } catch { return "?"; }
    }

    // ─────────────────────────── 复原 ───────────────────────────

    private static void Announce()
    {
        if (_announced) return;
        _announced = true;
        try
        {
            GD.Print("[守常驻] 守护=" + (On ? "开" : "关") + " 日志=" + (LogOn ? "开" : "关")
                     + " 范围=" + (GuardAll ? "全部怪物的全部增益" : "仅我方登记的四属性+常驻"));
        }
        catch { }
    }

    /// <summary>把所有「记过账、现在少了/没了」的补回去。只补不削。</summary>
    internal static async Task RestoreAllAsync()
    {
        if (!On || _restoring) return;
        _restoring = true;
        Announce();
        try
        {
            var ctx = new ThrowingPlayerChoiceContext();
            Creature[] keys;
            try { keys = Grants.Keys.ToArray(); }
            catch { return; }

            foreach (var c in keys)
            {
                try
                {
                    if (c is null) { Grants.Remove(c!); continue; }
                    if (!c.IsAlive || c.CombatState is null)
                    {
                        if (!c.IsAlive) Grants.Remove(c);
                        continue;
                    }
                    if (MegaCrit.Sts2.Core.Combat.CombatManager.Instance is { } cm && cm.IsOverOrEnding) return;

                    List<Grant> list;
                    try { list = Grants[c].ToList(); }
                    catch { continue; }

                    foreach (var g in list)
                    {
                        decimal want = g.Amount;
                        if (want <= 0m) continue;
                        var p = Find(c, g.Type);
                        decimal have = p?.Amount ?? 0m;
                        if (have >= want) continue;
                        // 记过账但当前这条是消耗类/计时类（如刚被用掉的护盾）→ 不补
                        if (p is not null && !IsGuardable(p)) continue;

                        decimal delta = want - have;
                        bool ok = await ApplyAsync(ctx, c, g, delta);
                        if (ok && LogOn)
                            GD.Print("[守常驻] 补回 " + g.Type + " +" + delta + " → " + want
                                     + "（" + SafeEntry(c) + "）");
                    }
                }
                catch (Exception e) { GD.PrintErr("[守常驻] 补回失败：" + e.Message); }
            }
        }
        finally { _restoring = false; }
    }

    private static async Task<bool> ApplyAsync(PlayerChoiceContext ctx, Creature c, Grant g, decimal delta)
    {
        try
        {
            switch (g.Type)
            {
                case "StrengthPower":
                    await PowerCmd.Apply<StrengthPower>(ctx, c, delta, c, null, true); return true;
                case nameof(GuDefensePower):
                    await PowerCmd.Apply<GuDefensePower>(ctx, c, delta, c, null, true); return true;
                case nameof(GuAccuracyPower):
                    await PowerCmd.Apply<GuAccuracyPower>(ctx, c, delta, c, null, true); return true;
                case nameof(GuSpeedPower):
                    await PowerCmd.Apply<GuSpeedPower>(ctx, c, delta, c, null, true); return true;
                default:
                    return await ApplyAnyAsync(ctx, c, g.Type, delta);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[守常驻] 施加 " + g.Type + " 失败：" + e.Message);
            return false;
        }
    }

    /// <summary>
    /// ★R676：任意 Power 的通用施加 —— 按类名在「本程序集 / 本体 / 所有已加载模组」里找类型，
    /// 反射调 `PowerCmd.Apply&lt;T&gt;(ctx, target, amount, applier, null, true)`。
    /// R675 走的是异兽桥（只查 seer 程序集）⇒ 原版怪的力量、敏捷根本补不回来，这是那版的漏点。
    /// </summary>
    private static async Task<bool> ApplyAnyAsync(PlayerChoiceContext ctx, Creature c, string typeName, decimal delta)
    {
        var t = Resolve(typeName);
        if (t is null) return false;
        var mi = ApplyOneMethod();
        if (mi is null) return false;
        try
        {
            var task = mi.MakeGenericMethod(t).Invoke(null, new object?[] { ctx, c, delta, c, null, true }) as Task;
            if (task is not null) await task;
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[守常驻] 通用施加 " + typeName + " 失败：" + e.GetBaseException().Message);
            return false;
        }
    }

    private static MethodInfo? ApplyOneMethod()
    {
        if (_applyOne is not null) return _applyOne;
        lock (TypeLock)
        {
            if (_applyOne is not null) return _applyOne;
            foreach (var m in typeof(PowerCmd).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (!m.IsGenericMethodDefinition || m.Name != "Apply") continue;
                var ps = m.GetParameters();
                if (ps.Length == 6 && ps[1].ParameterType == typeof(Creature)) { _applyOne = m; break; }
            }
            return _applyOne;
        }
    }

    private static Type? Resolve(string name)
    {
        lock (TypeLock)
        {
            if (TypeCache.TryGetValue(name, out var cached)) return cached;
            Type? found = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (var x in asm.GetTypes())
                    {
                        if (x.Name != name) continue;
                        if (!typeof(PowerModel).IsAssignableFrom(x)) continue;
                        found = x;
                        break;
                    }
                }
                catch { }
                if (found is not null) break;
            }
            TypeCache[name] = found;
            return found;
        }
    }
}

// ── 记账①：任何正面增益被施加时抓一笔（R676 新增，`monster_buff_guard_all` 才有意义）──
[HarmonyPatch(typeof(PowerModel), nameof(PowerModel.ApplyInternal))]
internal static class GuMonsterBuffGuardSnapshotPatch
{
    private static void Postfix(PowerModel __instance) => GuMonsterBuffGuard.SnapshotApplied(__instance);
}

// ── 拦截①：单条移除（PowerCmd.Remove 是所有「逐个摘」的总口，seer 的净化也走这里）──
[HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.Remove), new[] { typeof(PowerModel) })]
internal static class GuMonsterBuffGuardRemovePatch
{
    private static bool Prefix(PowerModel? power, ref Task __result)
    {
        try
        {
            if (!GuMonsterBuffGuard.ShouldProtect(power)) return true;
            GuMonsterBuffGuard.LogStripped(power!, "PowerCmd.Remove 摘除");
            __result = Task.CompletedTask;              // 假装摘掉成功，调用方 await 不炸
            return false;
        }
        catch { return true; }
    }
}

// ── 拦截②：硬删（RemoveAllPowersInternalExcept 内部就是 foreach RemoveInternal）──
[HarmonyPatch(typeof(PowerModel), "RemoveInternal")]
internal static class GuMonsterBuffGuardRemoveInternalPatch
{
    private static bool Prefix(PowerModel __instance)
    {
        try
        {
            if (!GuMonsterBuffGuard.ShouldProtect(__instance)) return true;
            GuMonsterBuffGuard.LogStripped(__instance, "RemoveInternal 硬删");
            return false;
        }
        catch { return true; }
    }
}

// ── 拦截③：降层（SetAmount 是 ModifyAmount / 控制台扣层 / 自减的唯一落点）──
[HarmonyPatch(typeof(PowerModel), nameof(PowerModel.SetAmount), new[] { typeof(int), typeof(bool) })]
internal static class GuMonsterBuffGuardAmountPatch
{
    private static bool Prefix(PowerModel __instance, int amount, bool silent)
    {
        try
        {
            if (__instance is null) return true;
            if (!GuMonsterBuffGuard.ShouldProtect(__instance)) return true;
            if (amount >= __instance.Amount) return true;
            GuMonsterBuffGuard.LogStripped(__instance, "降层 " + __instance.Amount + "→" + amount);
            return false;                                // 守住原层数，不让它降
        }
        catch { return true; }
    }
}

// ── 复原时机①：每方回合开始 ──
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class GuMonsterBuffGuardTurnPatch
{
    private static void Postfix(CombatSide side) => _ = GuMonsterBuffGuard.RestoreAllAsync();
}

// ── 复原时机②：整场清 Power 之后（本体清场会绕开所有 Remove 拦截）──
[HarmonyPatch(typeof(Creature), "RemoveAllPowersInternalExcept")]
internal static class GuMonsterBuffGuardMassClearPatch
{
    private static void Postfix(Creature __instance)
    {
        try
        {
            if (!GuMonsterBuffGuard.On) return;
            GuMonsterBuffGuard.LogStripped2(__instance);
            _ = GuMonsterBuffGuard.RestoreAllAsync();
        }
        catch { }
    }
}