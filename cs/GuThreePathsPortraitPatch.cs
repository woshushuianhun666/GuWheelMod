// ─────────────────────────────────────────────────────────────────────────────
//  三元问道·立绘兜底补丁（R966 / 2026-12-25）
//
//  ── 用户报的现象 ──
//    「这个事件还是没有」「三元问道事件在游戏里根本没触发」
//
//  ── 真根因（godot.log 21101~21140 / 23135 实证）──
//    事件**其实已经触发了**：
//      21101 [蛊界三元] 必读触发：本局第一次事件已替换为三元问道（原：SeerWoundedJungleOverlord）
//      21102 [蛊界三元] 就绪复核（新局后）：事件 OK, Entry=GU_THREE_PATHS_EVENT ／ 天意 OK …
//      21104 [INFO] [Sukuna] event pick: GU_THREE_PATHS_EVENT act=0 room=0 net=1
//    但紧接着：
//      21107 ERROR: No loader found for resource: res://images/events/gu_three_paths_event.png
//      21130 MegaCrit.Sts2.Core.Assets.AssetLoadException: Asset previously failed to load:
//              res://images/events/gu_three_paths_event.png
//      21131   at EventModel.CreateInitialPortrait_Patch1(...)   ← NEventLayout.InitializeVisuals 调这里
//      23135 [WARN] [EventSynchronizer] Beginning new event EVENT.ROOM_FULL_OF_CHEESE,
//              but event EVENT.GU_THREE_PATHS_EVENT …   ← 事件被丢弃、退回随机事件
//    ⇒ 立绘 png 不在包里 ⇒ 预加载失败并写入失败缓存 ⇒ 事件房间初始化直接抛 AssetLoadException
//      ⇒ 整间事件被换掉。玩家眼里就是「这个事件从来没出现」。
//
//  ── 为什么改这个私有 getter 就能修 ──
//    本体 EventModel（反编译 :205）：
//        private string InitialPortraitPath =>
//            ImageHelper.GetImagePath("events/" + base.Id.Entry.ToLowerInvariant() + ".png");
//    它被两处消费：GetAssetPaths（:465 预加载清单）与 CreateInitialPortrait（:387 真正贴图）。
//    两处都走同一 getter ⇒ Postfix 换掉返回值，预加载与显示就一起修好，
//    也不需要重打 975MB 的 pck 去塞一张新 png（用户明令不生图，我们没有这张美术）。
//
//  ── 兜底图选谁 ──
//    用我方**已经在包里、已验证可加载**的事件图 res://images/events/gu_fork_event.png
//    （pck 里连 .import 与 .godot/imported/*.ctex 都在，同批的 gu_element_attribute_event.png 亦然）。
//    语义也贴：那张图本来就是「分岔路」事件用的，三元问道正好是三岔。
//
//  ── 只认自己的事件 ──
//    结果串里必须含 gu_three_paths_event，其余任何事件（含本体的）一行都不改；
//    真图上架后（pck 里出现同名 png）本补丁自动让位（ResourceLoader.Exists 为真就原样返回）。
#nullable enable
using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 三元问道的立绘缺失兜底：把不存在的 res://images/events/gu_three_paths_event.png
/// 换成包里已有的 gu_fork_event.png，避免 AssetLoadException 把整个事件顶掉。
/// </summary>
[HarmonyPatch(typeof(EventModel), "get_InitialPortraitPath")]
internal static class GuThreePathsPortraitPatch
{
    private const string OwnMark = "gu_three_paths_event";
    private const string MissingPath = "res://images/events/gu_three_paths_event.png";
    private const string Fallback = "res://images/events/gu_fork_event.png";

    private static bool _logged;

    /// <summary>启动自检用：一眼看出「真图在不在包、兜底会不会生效」（不需要真进事件房）。</summary>
    public static string Describe()
    {
        try
        {
            bool fallbackOk = ResourceLoader.Exists(Fallback);
            if (ResourceLoader.Exists(MissingPath))
                return "立绘：真图在包（" + MissingPath + "）";
            return "立绘：真图缺失 → 兜底 " + Fallback
                 + "（兜底资源可加载=" + fallbackOk + "；补丁已装，事件不会被立绘异常顶掉）";
        }
        catch (Exception e) { return "立绘：探测失败（" + e.GetType().Name + "）"; }
    }

    [HarmonyPostfix]
    private static void After(ref string __result)
    {
        try
        {
            if (string.IsNullOrEmpty(__result)) return;
            if (__result.IndexOf(OwnMark, StringComparison.OrdinalIgnoreCase) < 0) return;
            if (ResourceLoader.Exists(__result)) return;      // 真图进包后自动让位

            __result = Fallback;
            if (!_logged)
            {
                _logged = true;
                GD.Print("[蛊界三元] 立绘兜底：gu_three_paths_event.png 不在包里 → 改用 " + Fallback
                         + "（否则 AssetLoadException 会把整间事件顶成随机事件）");
            }
        }
        catch (Exception e)
        {
            // 兜底失败也不能抛：本方法在事件房间初始化的调用链上，抛出等于事件直接消失。
            GD.PrintErr("[蛊界三元] 立绘兜底异常（保留原路径）: " + e.Message);
        }
    }
}