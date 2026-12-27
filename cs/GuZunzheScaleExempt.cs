// 尊者「缩放豁免闸」（2026-12-15 第 1 步 / 方案 §5.2 硬前置）。
//
// ── 为什么必须先有这个 ──
//   A28「数值压制」要给 Boss 上血量/伤害倍率（银狼原值：血 ×1.9/×2.3/×4.4，伤 ×1.3/×1.4/×2.2）。
//   我方十大尊者现状：修为固定 9 转、道痕 500,000~999,999,999、外壳 9＋难以杀灭 9,999,999、三条命，
//   且「同生共死」会把怪的涨上限**同步灌给玩家上限**。
//   ⇒ 尊者若被倍率再乘一遍：血量从 9.99e6 量级抬到 4.4e7 以上，道痕区间上限 9.99e8 再乘就顶到
//     int/显示上限，并顺着同生共死把膨胀灌进玩家 —— 正是历史上出过的溢出隐患方向（见 R42 int32 溢出）。
//   ⇒ 所以：**任何数值倍率档，必须先有这道闸。**（用户 2026-12-15 指定为第 1 步）
//
// ── 手法来源：昔涟「终末」AntimakerAscensionCompatibility.cs（全文 2,051 B，已读实）──
//   照抄它四条：
//     ① 反射 `AccessTools.TypeByName` 取**别的模组**的缩放静态方法；取不到（对方没装）⇒ 静默什么都不做
//     ② 自家单位走 Prefix **返回 false** ⇒ 完全跳过对方缩放；伤害那条**同时把 __result 写成原值**，不留脏结果
//     ③ `HashSet<MethodInfo>` 去重，防 EnsureInstalled 被多次调用重复 Patch
//     ④ **独立 Harmony id**（`guwheel.antimaker.ascension`），不复用主模组 id
//
// ── ★为什么本文件不走 ModEntry 的白名单 ──
//   白名单那条链路是 `CreateClassProcessor(t).Patch()`，靠 `[HarmonyPatch]` 特性反射**本体**类型。
//   本文件挂的是**外部模组的 internal 方法**，编译期根本不存在该类型 ⇒ 只能用 `Harmony.Patch(MethodInfo, HarmonyMethod)`
//   手动挂，故与音乐盒（`MusicBoxNativeMute.Install()`）同属「刻意避开白名单」那一类。
//   ⚠ 不要因为「新补丁要登记白名单」这条纪律就把本类名加进 Group1 —— 它没有 `[HarmonyPatch]` 特性，
//     登记了只会走 `AllowExtraPatch` 里「找不到特性就 return」的空路，白登记且误导后人。
//     真正的接入点是 `ModEntry.Initialize()` 里显式调用 `GuZunzheScaleExempt.EnsureInstalled()`。
//
// ── 接入点清单（供 A28 落地时用，勿重复实现）──
//   A28 我方自建倍率函数**第一件事**就是问这道闸：
//       if (!GuZunzheScaleExempt.ShouldScale(creature)) return;   // 尊者和特殊单位不缩放
//   缩放函数本身用 `SetMaxHpInternal` + `SetCurrentHpInternal` **成对写**（银狼范式，见 GuBenchBoost.cs:69）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace GuWheelMod;

/// <summary>
/// 尊者缩放豁免闸。两条职责：
///   <see cref="ShouldScale"/> 给**我方** A28 倍率代码问路（编译期安全，零反射）；
///   <see cref="EnsureInstalled"/> 反射探测**外部模组**（银狼/昔涟等）的缩放函数并挂 Prefix。
/// 全静态无实例状态；<see cref="Installed"/> 只装去重表。
/// </summary>
internal static class GuZunzheScaleExempt
{
    /// <summary>独立 Harmony id（昔涟手法④，不复用主模组 "GuWheelMod"）。</summary>
    private const string HarmonyId = "guwheel.antimaker.ascension";

    /// <summary>日志锚点。验收就看这两类行：装载行 ＋「跳过缩放」行（方案 §七 第 1 步验收）。</summary>
    private const string Tag = "[蛊界豁免闸]";

    /// <summary>昔涟手法③：已挂过的外部缩放方法，防重复 Patch。</summary>
    private static readonly HashSet<MethodBase> Installed = new();

    /// <summary>探测过但没找到缩放方法的外部模组类名（避免每次进游戏重复刷日志）。</summary>
    private static bool _probed;

    // ────────────────────────────────────────────────────────────────
    // 一、我方内部的闸（A28 的唯一正确用法）
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 该单位**该不该**被难度数值倍率缩放。返回 false ⇒ 调用方必须原样跳过，不改血量也不改伤害。
    /// <para>豁免对象：十大尊者（含召唤出来的尊者）。判定复用 <c>GuZunzheGuard.IsZunzhe</c>，
    /// 不另起一套判据（它内部是 <c>Monster is GuZunzheMonsterBase</c> 且自带 try/catch）。</para>
    /// </summary>
    internal static bool ShouldScale(Creature? c)
    {
        bool isZunzhe;
        try
        {
            isZunzhe = GuZhenRenWujiGuzhenrenChar.GuZunzheGuard.IsZunzhe(c);
        }
        catch (Exception ex)
        {
            // 判据本身异常 ⇒ 保守当作尊者豁免（宁可少缩放，也不能把 9.99e8 道痕的尊者乘爆）。
            Log.Error(Tag + " 尊者判定异常，按豁免处理: " + ex.GetType().Name + " " + ex.Message);
            return false;
        }

        if (isZunzhe)
        {
            // ★方案 §七 纪律③：早退分支必须打日志，否则实机无法区分"没触发"和"被闸挡了"。
            // ★R199-E1（2026-12-19）：级别由 Info 降为 Debug。此分支在每次伤害计算都会命中，
            //   实机单场刷到 475,758 行（占全量 69.37%，每击杀约 913 行），把真正的报错淹掉。
            //   本体 Logger 默认 GlobalLogLevel=Info，Debug 级不写进 godot.log；
            //   需要复查时启动参数加 `-log Generic Debug` 即可原样恢复输出，**判断逻辑一行未动**。
            string name = "?";
            try { name = c?.Monster?.Id.ToString() ?? "?"; } catch { }
            Log.Debug(Tag + " 跳过缩放（尊者豁免）: " + name);
            return false;
        }
        return true;
    }

    // ────────────────────────────────────────────────────────────────
    // 二、反射挂外部模组的缩放函数（昔涟手法①②）
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 探测并挂载外部模组的进阶缩放函数。对方模组不在 ⇒ 打一行说明后什么都不做（天然兼容）。
    /// 由 <c>ModEntry.Initialize()</c> 显式调用，且调用方须自带 try/catch。
    /// </summary>
    internal static void EnsureInstalled()
    {
        if (_probed) return;
        _probed = true;

        int installed = 0;
        // 候选：已知会做「Boss 血量/伤害倍率」的外部模组缩放入口。
        // 类名与方法名全部来自已读实的源码，**不猜**：
        //   · 银狼 ExtendedAscension —— 方案 §4.2/§5.1（`AttackDamage`／`ScaleInitialHealth`）
        //   · 昔涟 Antimaker 系 —— 它自己也是这么挂银狼的（同一对方法名）
        foreach (var cand in Candidates)
        {
            var type = HarmonyLib.AccessTools.TypeByName(cand.TypeName);
            if (type == null)
            {
                // 对方模组没装 —— 今日实测就是这条：mods\ 下没有银狼也没有昔涟。
                Log.Info(Tag + " 未发现 " + cand.TypeName + "（对方模组未安装，无需豁免）");
                continue;
            }

            var health = HarmonyLib.AccessTools.Method(type, "ScaleInitialHealth");
            var damage = HarmonyLib.AccessTools.Method(type, "AttackDamage");
            installed += Install(health, nameof(SkipHealth), cand.TypeName);
            installed += Install(damage, nameof(SkipDamage), cand.TypeName);
        }

        Log.Info(installed > 0
            ? Tag + " 已挂载 " + installed + " 个外部缩放入口的尊者豁免（" + HarmonyId + "）"
            : Tag + " 外部缩放入口 0 个；我方 A28 倍率请改用 ShouldScale(creature)");
    }

    /// <summary>反射目标候选表。加新目标只动这张表，勿在 EnsureInstalled 里堆 if。</summary>
    private static readonly (string TypeName, string?)[] Candidates =
    {
        ("Silverwolf.SilverwolfCode.Character.ExtendedAscension", null),
    };

    /// <summary>昔涟手法①③：拿到方法、去重、用独立 id 手动挂 Prefix。任一步失败只打日志不抛。</summary>
    private static int Install(MethodInfo? target, string prefixName, string owner)
    {
        if (target == null) return 0;
        if (Installed.Contains(target)) return 0;   // 去重（手法③）
        try
        {
            var prefix = new HarmonyLib.HarmonyMethod(
                typeof(GuZunzheScaleExempt).GetMethod(prefixName,
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!);
            new HarmonyLib.Harmony(HarmonyId).Patch(target, prefix, null, null, null);
            Installed.Add(target);
            Log.Info(Tag + " 已豁免 " + owner + "." + target.Name);
            return 1;
        }
        catch (Exception ex)
        {
            // 挂不上不影响别的补丁；尊者最多是被对方倍率缩放了（回到没有闸之前的状态）。
            Log.Error(Tag + " 挂 " + owner + "." + target.Name + " 失败（跳过）: "
                      + ex.GetType().Name + " " + ex.Message);
            return 0;
        }
    }

    // ────────────────────────────────────────────────────────────────
    // 三、Prefix 本体（昔涟手法②）
    //
    // ★形参刻意只用 `object[]? __args` ＋ `ref decimal __result`：
    //   外部方法的**参数名**我们没读实（只读到方法名），Harmony 按名字注入会直接抛 ArgumentException。
    //   `__args` 是位置数组（不依赖参数名），从里面捞 Creature 是零耦合写法。
    //   `__result` 只在目标确实返回 decimal 时才注入；返回类型不符会被 Harmony 拒 ⇒ Install 里 catch 掉。
    // ────────────────────────────────────────────────────────────────

    /// <summary>血量缩放（对应外部 <c>ScaleInitialHealth</c>）：尊者 ⇒ 返 false 整段跳过。</summary>
    internal static bool SkipHealth(object[]? __args) => !IsZunzheIn(__args);

    /// <summary>
    /// 伤害倍率（对应外部 <c>AttackDamage</c>）：尊者 ⇒ 把 __result 写成**原值**再返 false，
    /// 不留脏结果（昔涟手法②的关键半步，只返 false 会让调用方拿到未定义返回值）。
    /// </summary>
    internal static bool SkipDamage(object[]? __args, ref decimal __result)
    {
        if (!IsZunzheIn(__args)) return true;
        __result = OriginalDamage(__args);   // 写回未缩放的原始伤害
        return false;
    }

    /// <summary>从位置参数里找 Creature 并判尊者。找不到 Creature 就放行（不干预别人逻辑）。</summary>
    private static bool IsZunzheIn(object[]? args)
    {
        if (args == null) return false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is not Creature c) continue;
            if (!ShouldScale(c)) return true;
            return false;   // 第一个 Creature 是别人家的 ⇒ 正常让对方缩放
        }
        return false;
    }

    /// <summary>取位置参数里第一个 decimal 当作原伤害；取不到就 0（宁小不大）。</summary>
    private static decimal OriginalDamage(object[]? args)
    {
        if (args == null) return 0m;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is decimal d) return d;
        }
        Log.Info(Tag + " 未在原伤害参数里取到 decimal，__result 写 0");
        return 0m;
    }
}
