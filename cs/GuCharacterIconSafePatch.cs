// ─────────────────────────────────────────────────────────────────────────────
//  角色选人图标兜底（第169轮，2026-12-15）
//
//  ── 背景（实机日志，点「标准模式」黑屏） ──
//    ERROR: System.InvalidCastException: Unable to cast object of type
//           'Godot.ImageTexture' to type 'Godot.CompressedTexture2D'
//      at CharacterModel.get_CharacterSelectIcon_Patch1(CharacterModel this)
//      at NCharacterSelectButton.Init_Patch2(...)
//      at NCharacterSelectScreen.InitCharacterButtons_Patch3(...)
//      at NCharacterSelectScreen._Ready_Patch5(...)
//
//  本体里这个 getter 是
//      ResourceLoader.Load<CompressedTexture2D>(CharacterSelectIconPath, null, Reuse)
//  说明有别的补丁把路径指到了"运行时用 Image 拼出来的贴图"（ImageTexture），
//  泛型强转必然炸；炸在 _Ready 里 ⇒ 选人界面整页建不出来 ⇒ 黑屏。
//
//  ── 做法 ──
//  HarmonyFinalizer：只把 InvalidCastException / NullReferenceException 收成 null。
//  TextureRect.Texture 允许 null（按钮只是没有图，不会崩），界面能继续装配。
//  其它异常原样抛出，不做无差别吞。日志打 `[角色图标兜底]`。
//
//  ⚠ 必须登记 ModEntry.cs 的 Group1，否则静默不安装（历史踩坑）。
// ─────────────────────────────────────────────────────────────────────────────
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(CharacterModel), nameof(CharacterModel.CharacterSelectIcon), MethodType.Getter)]
internal static class GuCharacterSelectIconSafePatch
{
    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, ref CompressedTexture2D __result)
    {
        if (__exception is InvalidCastException || __exception is NullReferenceException)
        {
            GD.Print($"[角色图标兜底] 选人图强转失败已跳过：{__exception.GetType().Name} {__exception.Message}");
            __result = null;
            return null;
        }
        return __exception;
    }
}

[HarmonyPatch(typeof(CharacterModel), nameof(CharacterModel.CharacterSelectLockedIcon), MethodType.Getter)]
internal static class GuCharacterSelectLockedIconSafePatch
{
    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, ref CompressedTexture2D __result)
    {
        if (__exception is InvalidCastException || __exception is NullReferenceException)
        {
            GD.Print($"[角色图标兜底] 锁定选人图强转失败已跳过：{__exception.GetType().Name}");
            __result = null;
            return null;
        }
        return __exception;
    }
}