using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 选人立绘的**消费端**通路（绕开类型墙）。
///
/// <para>本体 <c>CharacterModel.CharacterSelectIcon</c> 返回 <c>CompressedTexture2D</c>，
/// 而我们从磁盘加载的是 <c>ImageTexture</c> —— 不是子类，属性侧 patch 必然被拒
/// （实机日志：「的图不是 CompressedTexture2D（ImageTexture），保留本体立绘」）。</para>
///
/// <para>但真正显示它的地方是 <c>NCharacterSelectButton._icon</c>，类型是 <c>TextureRect</c>，
/// 它的 <c>Texture</c> 属性是 <c>Texture2D</c> —— <b>ImageTexture 塞得进去</b>。
/// 所以改在 <c>Init(CharacterModel, ICharacterSelectButtonDelegate)</c> 的 Postfix 覆盖。
/// 这与 mapmarker 走 <c>NMapMarker.Initialize</c> 是同一个套路。</para>
///
/// <para>锁定态（<c>IsLocked</c>）不动：那时本体显示的是灰色锁图，覆盖会让人以为已解锁。</para>
/// </summary>
internal static class GuCharArtSelectIconNode
{
    private const string LogTag = "[角色美术·选人立绘·节点] ";

    internal static readonly AccessTools.FieldRef<NCharacterSelectButton, TextureRect> IconRef =
        AccessTools.FieldRefAccess<NCharacterSelectButton, TextureRect>("_icon");

    internal static readonly AccessTools.FieldRef<NCharacterSelectButton, CharacterModel> CharRef =
        AccessTools.FieldRefAccess<NCharacterSelectButton, CharacterModel>("_character");

    internal static void Apply(NCharacterSelectButton? btn)
    {
        try
        {
            if (btn == null || !GodotObject.IsInstanceValid(btn)) return;
            // ★R834：锁态不再一律跳过 —— 若 json 配了 selectlock 槽就换自定义锁图（没配则沿用本体灰锁图）。
            bool locked = btn.IsLocked;

            TextureRect? icon = IconRef(btn);
            CharacterModel? ch = CharRef(btn);
            if (icon == null || ch == null) return;

            string role;
            try { role = ch.Id.Entry ?? ""; } catch { return; }
            if (role.Length == 0) return;

            // ★R786 修：此处原先错传 CharArtTopIconKey（ca_topicon）当开关，
            //   导致「只开选人立绘、关掉顶部头像」时消费端整条通路静默失效。
            //   选人立绘只认自己的开关 ca_selectportrait。
            Texture2D? mine = ResolveFor(role, locked);
            if (mine == null)
            {
                // 锁态没配 selectlock 是常态（20 角色里只有 CharForge 那批有锁图），不刷日志
                if (locked) return;
                // ★R834：把原因分开打（开关关 / json 无该槽 / 文件缺失），否则日志只有一句「未换」看不出根因
                if (GuCharArtIcon.WarnOnce("selicon-skip:" + role))
                    GD.Print(LogTag + role + " 未换：" + GuCharArtIcon.WhyMissing(role, GuCharArt.SlotSelectPortrait, GuModSettings.CharArtSelectPortraitKey) + "，保留本体立绘");
                return;
            }

            icon.Texture = mine;
            // 立绘是长方图，控件默认可能裁切；按比例内缩更安全
            icon.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
            icon.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;

            if (GuCharArtIcon.WarnOnce("selicon:" + role + (locked ? ":lock" : "")))
                GD.Print(LogTag + role + (locked ? " 锁定立绘已换（" : " 选人立绘已换（") + mine.GetWidth() + "×" + mine.GetHeight() + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "补丁异常（已忽略，保留本体立绘）：" + e.Message);
        }
    }

    /// <summary>
    /// ★R834：按是否锁定取图。锁态读 <c>selectlock</c> 槽（独立开关 <c>ca_selectlock</c>），
    /// 没配锁图时**返回 null**（`Apply` 随即保留本体灰锁图），绝不拿已解锁立绘顶替。
    /// </summary>
    private static Texture2D? ResolveFor(string role, bool locked)
    {
        if (!locked)
            return GuCharArtIcon.ResolveSlot(role, GuCharArt.SlotSelectPortrait, GuModSettings.CharArtSelectPortraitKey);
        if (!GuModSettings.GetBool(GuModSettings.CharArtSelectLockKey, true)) return null;
        return GuCharArtIcon.ResolveSlot(role, GuCharArt.SlotSelectLock, GuModSettings.CharArtSelectLockKey);
    }
}

/// <summary>选人按钮初始化完成后覆盖 <c>_icon.Texture</c>。</summary>
[HarmonyPatch(typeof(NCharacterSelectButton), "Init")]
internal static class GuCharArtSelectIconNodePatch
{
    private static void Postfix(NCharacterSelectButton __instance) => GuCharArtSelectIconNode.Apply(__instance);
}
