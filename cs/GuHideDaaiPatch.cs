// ─────────────────────────────────────────────────────────────────────────────
//  隐藏气道的「大爱仙尊」角色位（第146轮，2026-12-15）
//
//  ── 背景 ──
//    用户要求把气道（qidao）的「大爱仙尊」从选人列表里删掉，但保留它的卡池/遗物
//    （口径 A：只摘角色注册）。
//    气道线上 dll（v0.9.5, 2026-12-13 19:26, 157,184 B）已比我们手上的 12-10 源码副本
//    新（源码里找不到 "NCharacterSelectButton"/"定场诗层" 等新日志串），
//    重编译气道 = 降级并丢掉选人焦点/定场诗层补丁，故不动气道 dll，
//    改由本方在运行时把该角色从 ModelDb.AllCharacters 里滤掉。
//
//  ── 效果 ──
//    选人列表不再出现「大爱仙尊」；DaaiXianZunCardPool / DaaiXianZunRelic 仍在包里，
//    旧存档不受影响，随时可以删掉本文件回滚。
//
//  ⚠ 必须登记 ModEntry.cs 的 Group1 白名单，否则 PatchAll 会静默跳过（历史踩坑 3 次）。
// ─────────────────────────────────────────────────────────────────────────────
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(ModelDb), nameof(ModelDb.AllCharacters))]
internal static class GuHideDaaiPatch
{
    [HarmonyPostfix]
    private static void Postfix(ref IEnumerable<CharacterModel> __result)
    {
        try
        {
            if (__result == null) return;
            // 只滤气道的大爱仙尊：entry 形如 daai_xian_zun / DAAI_XIAN_ZUN
            __result = __result.Where(c => c != null && !IsDaai(c)).ToList();
        }
        catch (Exception)
        {
            // 任何异常都不能让 AllCharacters 变成抛异常（否则选人界面直接空）
        }
    }

    private static bool IsDaai(CharacterModel c)
    {
        string entry;
        try { entry = c.Id.Entry ?? ""; }
        catch (Exception) { return false; }
        return entry.IndexOf("daai", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}