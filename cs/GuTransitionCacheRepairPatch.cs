// ─────────────────────────────────────────────────────────────────────────────
//  转场兜底 v3（第 242 轮，2026-12-16）—— 换掉方法，不再跟缓存讲道理
//
//  ── 两轮实机失败留下的硬证据 ──
//    R240：Prefix 写回缓存 → SetMaterial 仍 ObjectDisposedException（'Godot.ShaderMaterial'）
//    R242：v2 改"每次新造 + 真探针"，18 条路径自测 18/18 OK（Ensure→GetMaterial→SetMaterial 全通），
//          但**实机点出发依旧原文崩溃**，且崩溃点仍是 FadeOut 第 139 行那句
//              base.Material = PreloadManager.Cache.GetMaterial(transitionPath);
//  ⇒ 结论：`AssetCache.GetMaterial` 这条路本身不可信。它内部是
//      TryGetValue → IsInstanceValid → Reuse 重载 → 返回；IsInstanceValid 对"已 Dispose 但包装还在"的对象
//      会给出错误答案，而 Reuse 还可能把排队待释放的那个实例又发回来。我们写进去的东西也随时会被
//      `UnloadAssets` / `UnloadMissedCacheAssets` 的 end-of-frame Dispose 抹掉。
//      在缓存外面做任何"修补"都拦不住这一句。
//
//  ── v3 做法：整段换掉 FadeOut / FadeIn 的方法体（只针对我方 18 个角色）──
//  Prefix 返回 false 接管，自己复刻本体逻辑，但材质**不经缓存**：
//      ResourceLoader.Load(本体 fade 材质, CacheMode.Ignore) → 真探针 GetShaderParameter("threshold")
//  拿到就挂在节点上并自己补间 threshold；拿不到就只做 modulate 淡入淡出、照常结束。
//  全程 try/catch，**任何异常都吞掉**，绝不让开局被打断。
//  本体角色 / 别人的定制转场路径一律 return true，走原方法，零影响。
//
//  ── 自测（崩溃点原样复现）──
//  `mods\GuWheelMod\selftest_transition.txt` 存在时，初始化阶段对 18 条路径各跑一次
//  "Ensure→GetMaterial→Control.SetMaterial"，打 `[转场自测] …OK/FAIL`。测完删 flag。
//
//  ⚠ 三个补丁类必须登记 ModEntry.cs 的 Group1 白名单，否则静默不装。
// ─────────────────────────────────────────────────────────────────────────────
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Saves;      // SaveManager
using MegaCrit.Sts2.Core.Settings;   // FastModeType
using MegaCrit.Sts2.Core.Nodes;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuTransitionRepair
{
    private const string VanillaFade = "res://materials/transitions/fade_transition_mat.tres";

    private static readonly StringName ThresholdParam = new("threshold");
    private static readonly NodePath ThresholdTweenPath = new("shader_parameter/threshold");

    // 我方角色 = 缺 *_transition_mat.tres 的那 18 个。只认这些。
    private static readonly string[] KnownIds =
    {
        "daai_xian_zun_character", "daotian_mo_zun_character", "emperor_armor_character",
        "feng_jin_huang", "feng_jiu_ge", "honglian_mo_zun_character", "juyang_xian_zun_character",
        "kuangman_mo_zun_character", "letu_xian_zun_character", "tao_zhu", "tu_shi_cheng",
        "wu_shuai", "wu_yong", "wuji_mo_zun_character", "xingxiu_xian_zun_character",
        "youhun_mo_zun_character", "yuan_shi_xian_zun_character", "yuanlian_xian_zun_character",
    };

    private static readonly List<Resource> Pinned = new();
    private static readonly Dictionary<string, int> LogCount = new();

    // NTransition 私有成员反射句柄
    private static readonly AccessTools.FieldRef<NTransition, Control> SimpleRef =
        AccessTools.FieldRefAccess<NTransition, Control>("_simpleTransition");
    private static readonly AccessTools.FieldRef<NTransition, Control> GradientRef =
        AccessTools.FieldRefAccess<NTransition, Control>("_gradientTransition");
    private static readonly AccessTools.FieldRef<NTransition, Tween> TweenRef =
        AccessTools.FieldRefAccess<NTransition, Tween>("_tween");
    private static readonly AccessTools.FieldRef<NTransition, bool> InTransitionRef =
        AccessTools.FieldRefAccess<NTransition, bool>("<InTransition>k__BackingField");

    internal static bool IsKnown(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (path.IndexOf("_transition_mat", StringComparison.OrdinalIgnoreCase) < 0) return false;
        foreach (string id in KnownIds)
        {
            if (path.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }

    /// <summary>造一份全新 fade 材质并用真探针验活；失败返回 null。</summary>
    internal static ShaderMaterial BuildFresh()
    {
        try
        {
            var m = ResourceLoader.Load<ShaderMaterial>(VanillaFade, null, ResourceLoader.CacheMode.Ignore);
            if (m == null) return null;
            m.GetShaderParameter(ThresholdParam);   // 真 native 调用：僵尸对象在这里就抛
            Pinned.Add(m);
            return m;
        }
        catch (Exception e)
        {
            Log($"[转场修复] 造材质探针失败：{e.GetType().Name} {e.Message}", null);
            return null;
        }
    }

    /// <summary>缓存侧顺手修补（给预载/其它消费者用；FadeOut/FadeIn 已不再依赖它）。</summary>
    internal static void Ensure(string transitionPath)
    {
        if (!IsKnown(transitionPath)) return;
        try
        {
            AssetCache cache = PreloadManager.Cache;
            if (cache == null) return;
            Material cur = null;
            try { cur = cache.GetMaterial(transitionPath); } catch { cur = null; }
            if (cur is ShaderMaterial sm && Probe(sm)) return;

            ShaderMaterial fresh = BuildFresh();
            if (fresh == null) return;
            cache.SetAsset(transitionPath, fresh);
            Log($"[转场修复] 缓存已换成新造 fade 材质：{transitionPath}", null);
        }
        catch (Exception e)
        {
            Log($"[转场修复] 缓存修补异常：{e.GetType().Name} {e.Message} @ {transitionPath}", null);
        }
    }

    internal static bool Probe(ShaderMaterial m)
    {
        try { m.GetShaderParameter(ThresholdParam); return true; }
        catch { return false; }
    }

    /// <summary>
    /// 接管版转场。绝不抛异常：材质拿不到就只做 modulate 淡入淡出，流程照常走完。
    /// </summary>
    internal static async Task SafeFade(NTransition node, float time, bool fadeOut, CancellationToken? cancelToken)
    {
        try
        {
            if (node == null || !GodotObject.IsInstanceValid(node))
            {
                return;
            }
            time = Mathf.Max(0.01f, time);

            bool instant = false;
            try { instant = SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant; }
            catch { instant = false; }

            if (instant)
            {
                InTransitionRef(node) = fadeOut;
                node.Visible = false;
                if (!fadeOut) node.MouseFilter = Control.MouseFilterEnum.Ignore;
                return;
            }

            if (fadeOut) InTransitionRef(node) = true;

            Control simple = null, grad = null;
            Tween oldTween = null;
            try
            {
                simple = SimpleRef(node);
                grad = GradientRef(node);
                oldTween = TweenRef(node);
            }
            catch (Exception e)
            {
                Log($"[转场修复] 取私有成员失败：{e.GetType().Name} {e.Message}", null);
            }

            Tween tween = null;
            if (simple != null && GodotObject.IsInstanceValid(simple))
            {
                Color c = simple.Modulate; c.A = 0f; simple.Modulate = c;
                if (grad != null && GodotObject.IsInstanceValid(grad))
                {
                    Color g = grad.Modulate; g.A = 0f; grad.Modulate = g;
                }
                try { oldTween?.Kill(); } catch { }
                tween = node.CreateTween().SetParallel();
                TweenProperty(tween, simple, 1f, time, fadeOut);
                if (grad != null && GodotObject.IsInstanceValid(grad))
                {
                    TweenProperty(tween, grad, fadeOut ? 1f : 0f, time, fadeOut);
                }
                try { TweenRef(node) = tween; } catch { }
            }

            // ── 材质：只信自己新造的那份，绝不经过 AssetCache ──
            ShaderMaterial mat = BuildFresh();
            if (mat != null)
            {
                try
                {
                    node.Material = mat;
                    mat.SetShaderParameter(ThresholdParam, fadeOut ? 0f : 1f);
                    if (tween != null)
                    {
                        tween.TweenProperty(mat, ThresholdTweenPath, fadeOut ? 1f : 0f, time)
                             .SetEase(fadeOut ? Tween.EaseType.In : Tween.EaseType.In)
                             .SetTrans(fadeOut ? Tween.TransitionType.Quad : Tween.TransitionType.Cubic);
                    }
                }
                catch (Exception e)
                {
                    Log($"[转场修复] 挂材质失败（已跳过材质，仅淡入淡出）：{e.GetType().Name} {e.Message}", null);
                    mat = null;
                }
            }

            // ── 等这段时间走完（等价本体那圈 AwaitProcessFrame 轮询）──
            SceneTree tree = null;
            try { tree = node.GetTree(); } catch { tree = null; }
            if (tree != null)
            {
                double t = 0.0;
                while (t < time)
                {
                    if (cancelToken.HasValue && cancelToken.Value.IsCancellationRequested) break;
                    t += node.GetProcessDeltaTime();
                    await node.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                    if (!fadeOut && t / time > 0.75) InTransitionRef(node) = false;
                }
            }

            if (fadeOut)
            {
                node.MouseFilter = Control.MouseFilterEnum.Stop;
                try { mat?.SetShaderParameter(ThresholdParam, 1f); } catch { }
            }
            else
            {
                InTransitionRef(node) = false;
                node.MouseFilter = Control.MouseFilterEnum.Ignore;
                try { mat?.SetShaderParameter(ThresholdParam, 0f); } catch { }
            }
        }
        catch (Exception e)
        {
            Log($"[转场修复] 接管转场异常（已吞，继续）：{e.GetType().Name} {e.Message}", null);
            try { if (fadeOut) InTransitionRef(node) = true; else InTransitionRef(node) = false; } catch { }
        }
    }

    private static void TweenProperty(Tween tween, Control target, float to, float time, bool easeIn)
    {
        try
        {
            Tween.TransitionType trans = easeIn ? Tween.TransitionType.Quad : Tween.TransitionType.Cubic;
            tween.TweenProperty(target, "modulate:a", to, time).SetEase(Tween.EaseType.In).SetTrans(trans);
        }
        catch (Exception e)
        {
            Log($"[转场修复] 补间失败：{e.GetType().Name} {e.Message}", null);
        }
    }

    internal static void Log(string msg, string key)
    {
        key ??= msg;
        if (!LogCount.TryGetValue(key, out int n)) n = 0;
        if (n >= 3) { LogCount[key] = n + 1; return; }
        LogCount[key] = n + 1;
        GD.Print(msg + (n == 0 ? "" : $"（第 {n + 1} 次）"));
    }
}

[HarmonyPatch(typeof(NTransition), nameof(NTransition.FadeOut))]
internal static class GuTransitionRepairFadeOutPatch
{
    private static bool Prefix(NTransition __instance, ref Task __result, float time, string transitionPath,
        Nullable<CancellationToken> cancelToken)
    {
        if (!GuTransitionRepair.IsKnown(transitionPath)) return true;   // 非我方角色 → 走本体原方法
        try
        {
            GuTransitionRepair.Ensure(transitionPath);
            __result = GuTransitionRepair.SafeFade(__instance, time, true, cancelToken);
        }
        catch (Exception e)
        {
            GuTransitionRepair.Log($"[转场修复] 接管 FadeOut 失败，回落本体：{e.GetType().Name} {e.Message}", null);
            return true;
        }
        return false;
    }
}

[HarmonyPatch(typeof(NTransition), nameof(NTransition.FadeIn))]
internal static class GuTransitionRepairFadeInPatch
{
    private static bool Prefix(NTransition __instance, ref Task __result, float time, string transitionPath,
        Nullable<CancellationToken> cancelToken)
    {
        if (!GuTransitionRepair.IsKnown(transitionPath)) return true;
        try
        {
            GuTransitionRepair.Ensure(transitionPath);
            __result = GuTransitionRepair.SafeFade(__instance, time, false, cancelToken);
        }
        catch (Exception e)
        {
            GuTransitionRepair.Log($"[转场修复] 接管 FadeIn 失败，回落本体：{e.GetType().Name} {e.Message}", null);
            return true;
        }
        return false;
    }
}

/// <summary>崩溃点原样复现自测：Ensure → GetMaterial → Control.SetMaterial（放 flag 文件才跑）。</summary>
internal static class GuTransitionSelfTest
{
    private static bool _done;

    private static readonly string[] Ids =
    {
        "daai_xian_zun_character", "daotian_mo_zun_character", "emperor_armor_character",
        "feng_jin_huang", "feng_jiu_ge", "honglian_mo_zun_character", "juyang_xian_zun_character",
        "kuangman_mo_zun_character", "letu_xian_zun_character", "tao_zhu", "tu_shi_cheng",
        "wu_shuai", "wu_yong", "wuji_mo_zun_character", "xingxiu_xian_zun_character",
        "youhun_mo_zun_character", "yuan_shi_xian_zun_character", "yuanlian_xian_zun_character",
    };

    internal static void RunIfFlagged()
    {
        if (_done) return;
        _done = true;
        try
        {
            string flag = ProjectSettings.GlobalizePath("res://mods/GuWheelMod/selftest_transition.txt");
            if (!System.IO.File.Exists(flag)) return;

            GD.Print("[转场自测] 开始：18 条路径 × Ensure→GetMaterial→Control.SetMaterial");
            int ok = 0, fail = 0;
            foreach (string id in Ids)
            {
                string p = "res://materials/transitions/" + id + "_transition_mat.tres";
                try
                {
                    GuTransitionRepair.Ensure(p);
                    Material m = PreloadManager.Cache.GetMaterial(p);
                    var probe = new Control();
                    probe.SetMaterial(m);          // ← 本体崩溃点
                    probe.Free();
                    GD.Print($"[转场自测] OK   {id} ({m?.GetType().Name ?? "null"})");
                    ok++;
                }
                catch (Exception e)
                {
                    GD.Print($"[转场自测] FAIL {id} {e.GetType().Name}: {e.Message}");
                    fail++;
                }
            }
            GD.Print($"[转场自测] 结束：OK {ok} / FAIL {fail}");
        }
        catch (Exception e)
        {
            GD.Print($"[转场自测] 自身异常：{e.GetType().Name} {e.Message}");
        }
    }
}