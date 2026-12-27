// R758（2026-12-24）地图标记的**真正**挂点：NMapMarker.Initialize(Player)
//
// ── 为什么另起一个补丁（原来的不够用）──
//   原本只 patch 了 `CharacterModel.get_MapMarker`，但那个属性的返回类型是
//   `CompressedTexture2D`（不是 Texture2D）。我们从 `icon:`/`file:` 载入的是
//   `ImageTexture`，不是它的子类，塞不进 `ref CompressedTexture2D` ——
//   那段 Postfix 在自己的类型闸里就被拦掉了，只打一行"不是 CompressedTexture2D，保留本体标记"，
//   也就是说 mapmarker 槽实际**永远不可能生效**。
//
// ── 换成消费端 ──
//   反编译实测（MegaCrit.Sts2.Core.Nodes.Screens.Map/NMapMarker.cs）：
//       public class NMapMarker : TextureRect
//       public void Initialize(Player player)
//       {
//           ...
//           base.Texture = player.Character.MapMarker;   // L105
//           base.Visible = false;
//       }
//   TextureRect.Texture 的类型是 `Texture2D`（基类），所以在这里塞 ImageTexture **合法**。
//   挂 Initialize 的 Postfix 覆盖它，mapmarker 槽就真能用磁盘图了。
//
// ── 尺寸处理（必须，否则标记会变形）──
//   本体标记约 40×40，我们给的是 256×256 头像。若不限制，TextureRect 会按纹理撑大控件，
//   同时 NMapMarker._Ready 里算过的 `_posOffset = (-Size.X*0.5, -35)` 就偏了。
//   所以置 ExpandMode = IgnoreSize（不因纹理扩展）+ StretchMode = KeepAspectCentered（等比缩进原框）。
//
// ── 安全边界 ──
//   没配 / 开关关 / 图载不进 → 一行都不改，保留本体标记；补丁自己异常 → catch，不影响地图。
#nullable enable
using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 地图上「你在这里」的小标记换成角色自定义图标。
/// 与 <see cref="GuCharArtMapMarkerPatch"/>（属性 getter 侧）并存：
/// 那个继续管"本体原图"这条路径，这个管"我们的图"这条路径，互不干扰。
/// </summary>
[HarmonyPatch(typeof(NMapMarker), nameof(NMapMarker.Initialize))]
internal static class GuCharArtMapMarkerNodePatch
{
    private const string LogTag = "[角色美术·地图标记] ";

    [HarmonyPostfix]
    private static void After(NMapMarker __instance, Player player)
    {
        try
        {
            if (__instance == null || player == null) return;

            string role;
            try { role = player.Character?.Id.Entry ?? ""; } catch { return; }

            Texture2D? mine = GuCharArtIcon.ResolveSlot(
                role, GuCharArt.SlotMapMarker, GuModSettings.CharArtMapMarkerKey);
            if (mine == null) return;

            __instance.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
            __instance.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
            __instance.Texture = mine;

            GD.Print(LogTag + role + " 已换成自定义标记（" + mine.GetWidth() + "×" + mine.GetHeight() + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + "节点替换异常（已忽略，保留原图）：" + e.Message);
        }
    }
}
