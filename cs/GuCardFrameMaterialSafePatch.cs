// ─────────────────────────────────────────────────────────────────────────────
//  卡牌框材质兜底（第163轮，2026-12-15）
//
//  ── 现场 ──
//    点顶栏「牌组」→ NDeckViewScreen._Ready → CardPoolModel.get_FrameMaterial
//      ERROR: Cannot open file 'res://materials/cards/frames/ironclad_mat.tres'
//      ← AssetCache.LoadAsset/GetAsset ← CardPoolModel.get_FrameMaterial
//      ← NDeckViewScreen._Ready ← AddChildSafely ← NCapstoneContainer.Open
//      ← NDeckViewScreen.ShowScreen ← NTopBarDeckButton.OnRelease
//    本体的卡框材质命名是 `<角色>_cardframe_<类型>_mat.tres`（reference 包里实测：
//    astra_cardframe_attack_mat.tres / klein_cardframe_skill_mat.tres 等），
//    `ironclad_mat.tres` 这个路径在本体里根本不存在 ⇒ 某个卡池声明了错路径。
//    异常一出，AddChildSafely 截断整个牌组界面装配，表现为「点牌组直接闪退」。
//
//  ── 做法 ──
//    只对这一类「材质加载失败」做兜底：吞掉异常，__result 置空。
//    空材质卡片框会退回默认外观（不会崩），比闪退好。
//    其它异常原样抛回，不做无差别吞。
// ─────────────────────────────────────────────────────────────────────────────
using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(CardPoolModel), nameof(CardPoolModel.FrameMaterial), MethodType.Getter)]
internal static class GuCardFrameMaterialSafePatch
{
    private static int _logged;

    [HarmonyFinalizer]
    private static Exception? Finalizer(ref Material? __result, Exception? __exception)
    {
        if (__exception is null)
        {
            return null;
        }
        try
        {
            var msg = __exception.Message ?? string.Empty;
            bool assetFailure =
                __exception is MegaCrit.Sts2.Core.Assets.AssetLoadException
                || msg.Contains("previously failed to load", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("Cannot open file", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("materials/cards/frames", StringComparison.OrdinalIgnoreCase);

            if (!assetFailure)
            {
                return __exception; // 不是缺材质，别乱吞
            }

            __result = null;
            if (_logged < 3)
            {
                _logged++;
                GD.Print($"[卡框兜底] 材质缺失已跳过（牌组界面不再中断）: {msg}");
            }
            return null;
        }
        catch
        {
            return null;
        }
    }
}