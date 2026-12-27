// ─────────────────────────────────────────────────────────────────────────────
//  转场材质兜底（第170轮，2026-12-15）
//
//  ── 背景（实机日志，选好人点「出发」卡住/黑屏） ──
//    [ERROR] Exception starting singleplayer run :
//      MegaCrit.Sts2.Core.Assets.AssetLoadException:
//        Asset previously failed to load: res://materials/transitions/xiuluo_kaijia_transition_mat.tres
//      at AssetCache.GetMaterial ← NTransition.FadeOut ← StartNewSingleplayerRun
//
//  气道角色（XiuluoKaijia 等）的 `_transition_mat.tres` 不在 pck 里，第一次加载失败后
//  AssetCache 会把它标成"previously failed"，之后每次进图都直接抛，永远进不去。
//
//  ── 为什么要兜 ──
//  NTransition.FadeOut 里是这样用它的：
//      base.Material = PreloadManager.Cache.GetMaterial(transitionPath);
//      if (!(material is ShaderMaterial transitionMaterial)) { Log.Warn(...); return; }
//  也就是**返回 null 只会跳过转场动画，不会崩**。
//
//  ── 做法 ──
//  只兜 `materials/transitions` 这一类路径上的 AssetLoadException，结果置 null，打 `[转场兜底]`；
//  其它路径/其它异常原样抛出（不要无差别吞，会把真正的资源错误藏掉）。
//
//  ⚠ 必须登记 ModEntry.cs 的 Group1，否则静默不安装。
// ─────────────────────────────────────────────────────────────────────────────
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(AssetCache), nameof(AssetCache.GetMaterial))]
internal static class GuTransitionMaterialSafePatch
{
    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, string path, ref Material __result)
    {
        if (__exception is AssetLoadException
            && path != null
            && path.Contains("materials/transitions", StringComparison.OrdinalIgnoreCase))
        {
            GD.Print($"[转场兜底] 转场材质缺失，已跳过转场动画：{path}");
            __result = null;
            return null;
        }
        return __exception;
    }
}