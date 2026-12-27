// R197（2026-12-16）炼蛊功能的 Harmony 接线。
//
// ★火堆注入走的是**本体自己的分发器** Hook.ModifyRestSiteOptions：
//   RestSiteOption.Generate(player) 末尾固定调
//       Hook.ModifyRestSiteOptions(player.RunState, player, list2)
//   而 Hook.ModifyRestSiteOptions（Hook.cs:2011）内部只是遍历 runState.IterateHookListeners
//   逐个调 AbstractModel.TryModifyRestSiteOptions —— 也就是说"官方路子"是在**玩家持有的模型**
//   （遗物等）上 override 那个虚方法。那条路只有"持有对应遗物"才生效，覆盖面不足
//   （用户要的是"火堆会出现"）。故照工坊模组 CardFusion 的实证做法，直接 Postfix 这个分发器，
//   无条件挂上我们的一个入口。
//
// ★为什么图标要 Prefix get_Icon：
//   RestSiteOption.Icon 是 **非虚** 属性，且走 PreloadManager.Cache.GetTexture2D(IconPath)，
//   IconPath 由 OptionId 拼死（ui/rest_site/option_gujin.png）—— 我们包里没这张图，
//   不改图标就会在火堆按钮上抛资源缺失。Icon 非虚 ⇒ 只能 Harmony Prefix。
//   这里复用包里已实存的 res://images/relics/gu_tian_dao_relic.png（.import＋ctex 都在包内），
//   **不新增 PNG、不跑 --import、不重导 pck**（本工程缺他人 155MB 战斗背景＋142MB 视频，
//   一旦 --export-pack 会把它们抹掉，属禁区）。
//
// ★Title 不需要补丁：基类 Title 只是 new LocString("rest_site_ui","OPTION_GUJIN.name")，
//   而该键已由 GuLianLoc.EnsureInjected() 用本体公开的 LocTable.MergeWith 注入；
//   注入不成时我们干脆不注入火堆入口（见下面的 RestReady 闸），所以永不会撞上 LocException。
//   —— 少挂一个补丁就少一分风险，本项目已因多余补丁踩过多次坑。
//
// ★每个 [HarmonyPatch] 都显式写出参数类型数组。本项目历史上两次因未指定参数类型
//   撞上重载导致 AmbiguousMatchException、补丁静默不装（错误档案有案）。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>往火堆选项里挂一个「炼蛊」入口。</summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyRestSiteOptions),
    new[] { typeof(IRunState), typeof(Player), typeof(ICollection<RestSiteOption>) })]
internal static class GuLianRestSiteInjectPatch
{
    [HarmonyPostfix]
    private static void AfterModify(IRunState runState, Player player, ICollection<RestSiteOption> options)
    {
        try
        {
            if (player is null || options is null) return;
            if (!GuLianSystem.Enabled) return;

            // 文案没注入成功就不要挂 —— 基类 Title/Description 找键会抛 LocException 炸火堆界面
            GuLianLoc.EnsureInjected();
            if (!GuLianLoc.RestReady) return;

            // 幂等：同一次 Generate 里如果已经有我们的入口，不再重复加
            foreach (RestSiteOption o in options)
                if (string.Equals(o?.OptionId, GuLianLoc.OptionId, StringComparison.Ordinal)) return;

            options.Add(new GuLianRestSiteOption(player));
            GD.Print("[炼蛊] 火堆入口已挂上（当前选项数 " + options.Count + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[炼蛊] 火堆入口挂载失败（不影响原版火堆）: " + e.Message);
        }
    }
}

/// <summary>给「炼蛊」入口换图标（其余火堆选项一律原样放行）。</summary>
[HarmonyPatch(typeof(RestSiteOption), "get_Icon")]
internal static class GuLianRestSiteIconPatch
{
    [HarmonyPrefix]
    private static bool BeforeIcon(RestSiteOption __instance, ref Texture2D? __result)
    {
        try
        {
            if (__instance is null) return true;
            if (!string.Equals(__instance.OptionId, GuLianLoc.OptionId, StringComparison.Ordinal)) return true;

            var tex = GD.Load<Texture2D>(GuLianRestSiteOption.IconResPath);
            if (tex is null) return true;   // 加载不到就交回本体处理，别返回 null 让按钮黑掉
            __result = tex;
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr("[炼蛊] 图标替换失败（交回本体）: " + e.Message);
            return true;
        }
    }
}

/// <summary>
/// ★R197c：每次**进入火堆房间** ⇒ 六法次数重置（用户原话「每次进入火堆/福地……离开后重置」）。
///
/// 挂点选型（都核过反编译件 _rev_vanilla_r172/NRestSiteRoom.cs）：
///   · 不能用 Hook.ModifyRestSiteOptions / NRestSiteRoom.UpdateRestSiteOptions(:460)
///     —— 这两个在同一场火堆里会被**反复调用**（选完一项、别的模组改了选项都会再刷），
///     一旦在这儿重置，玩家炼完一次立刻被洗回可用 ＝ 等于没限制。
///   · _Ready(:308) 是 override void _Ready()，房间节点进树时跑一次 ⇒ 正合"进入火堆"语义。
///     _ExitTree(:360) 也可当"离开时重置"，但用户口径是"进炉即可用"，进房重置已足够，
///     少挂一处就少一分风险（本项目因多余补丁踩过多次坑）。
/// 方法名是 Godot 生命周期虚方法，NRestSiteRoom 自身声明了 override ⇒ AccessTools 取到的
/// 就是这一层，不存在重载；仍照本文件纪律显式写参数类型数组（空数组＝无参）。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Rooms.NRestSiteRoom), "_Ready", new System.Type[0])]
internal static class GuLianQuotaResetPatch
{
    [HarmonyPostfix]
    private static void AfterReady()
    {
        try
        {
            if (!GuLianSystem.Enabled) return;
            GuLianQuota.Reset();
        }
        catch (Exception e)
        {
            GD.PrintErr("[炼蛊·次] 火堆重置次数失败（不影响火堆本身）: " + e.Message);
        }
    }
}

