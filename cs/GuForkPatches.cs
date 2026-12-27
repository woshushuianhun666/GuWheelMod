// 蛊界岔路：① 进幕前劫持弹选幕事件 ② 借壳幕的资源路径重定向 ③ 换幕工具。
// 只借参考模组（Act Like It 2）的思路，代码自写；点位与本体源码逐条核对过。
//
// ⚠ 本文件所有补丁都由 ModEntry 逐个 CreateClassProcessor 打（不用 PatchAll，
//   任一失败会回滚全部补丁导致整模组静默失效）。
#nullable enable
namespace GuWheelMod;

using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;

/// <summary>
/// 重入闸门：换完幕要真去调本体 EnterAct，那时必须先放行一次，否则无限递归。
/// </summary>
internal static class GuForkGate
{
    public static bool SkipNextFork;
}

/// <summary>
/// 劫持 RunManager.EnterAct：**每次换幕前**都插一次岔路事件
/// （原定之路 / 入蛊界舆图 / 直面建筑师；最后一条第 3 幕之后才有）。
/// 本体 State 属性是 private，取运行状态一律用公开的 DebugOnlyGetState()。
/// </summary>
[HarmonyPatch(typeof(RunManager), "EnterAct")]
public static class GuForkEnterActPatch
{
    private static bool Prefix(int currentActIndex, bool doTransition, ref Task __result)
    {
        try
        {
            var mgr = RunManager.Instance;
            var state = mgr?.DebugOnlyGetState();
            if (state == null || state.Players.Count > 1) return true;   // 联机不改，避免房客不同步

            if (GuForkGate.SkipNextFork)
            {
                GuForkGate.SkipNextFork = false;
                return true;
            }

            // 新局（第 1 幕）重置「已入蛊界」标记
            if (currentActIndex == 0) GuCampaign.EnteredGu = false;

            // 十四幕：第一次换幕前把幕表扩到 14 幕（幂等；扩不出来就按原版幕数走）
            if (currentActIndex >= 1) GuCampaign.EnsureActCount(state);

            if (currentActIndex < 0 || currentActIndex >= state.Acts.Count) return true;

            // 口径（2026-12-22 用户第二次修正）：**每一次换幕都要弹**，不再只问一次。
            // 选项：原定之路 / 入蛊界舆图 / 直面建筑师（第 3 幕之后每一幕才有）。
            if (currentActIndex >= 1 && GuForkActs.CanonicalForSlot(currentActIndex) != null)
            {
                if (state.GameMode is GameMode.None or GameMode.Blitz) return true;  // 特殊模式不打断
                __result = RunForkThenEnterAct(currentActIndex, doTransition);
                return false;
            }
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod] 岔路劫持失败，本幕按原版进入：" + e.Message);
            return true;
        }
    }

    private static async Task RunForkThenEnterAct(int actIndex, bool doTransition)
    {
        var mgr = RunManager.Instance;
        var state = mgr?.DebugOnlyGetState();
        if (mgr == null || state == null) return;

        GuForkSession.Begin(actIndex);
        try
        {
            await mgr.FadeOut();
            ClearScreens();
            await mgr.EnterRoom(new MegaCrit.Sts2.Core.Rooms.EventRoom(ModelDb.Event<GuForkEvent>()));
            await mgr.FadeIn(showTransition: false);
            await GuForkSession.WaitForChoiceAsync();

            if (GuForkSession.ChoseArchitect)
            {
                // 直接闯建筑师：不走 EnterAct，本局在此收束（本体正统终局事件）。
                await EnterArchitectRoom();
                return;
            }

            if (GuForkSession.ChoseGuAct)
            {
                GuCampaign.EnteredGu = true;
                ApplyGuAct(actIndex, grantPickReward: true);
            }
        }
        catch (Exception e)
        {
            // 岔路自身出问题时也必须进幕，否则玩家卡在黑屏
            GD.PrintErr("[GuWheelMod] 岔路流程异常，按原版进入本幕：" + e.Message);
        }
        finally
        {
            // 进建筑师那条路不会再有 EnterAct，闸门必须放回 false，否则会吞掉下一局的岔路
            var architect = GuForkSession.ChoseArchitect;
            GuForkSession.End();
            GuForkGate.SkipNextFork = !architect;
        }

        await mgr.EnterAct(actIndex, doTransition);
    }

    /// <summary>
    /// 直面建筑师：照参考模组 Act Like It 2 的 EnterArchitectVictory 做法——
    /// 淡出 → 清屏 → 直接进本体 <c>TheArchitect</c> 事件房 → 淡入。
    /// 注意：这里**不调 EnterAct**，也不留 SkipNextFork（本局不再有下一次换幕）。
    /// </summary>
    private static async Task EnterArchitectRoom()
    {
        var mgr = RunManager.Instance;
        if (mgr == null) return;

        GuForkGate.SkipNextFork = false;
        await mgr.FadeOut();
        ClearScreens();
        await mgr.EnterRoom(new MegaCrit.Sts2.Core.Rooms.EventRoom(
            MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.TheArchitect>()));
        await mgr.FadeIn(showTransition: true);
        GD.Print("[GuWheelMod] 岔路选择「直面建筑师」：已进入 TheArchitect 终局事件，本局不再换代幕");
    }

    private static void ClearScreens()
    {
        try
        {
            NOverlayStack.Instance?.Clear();
            NCapstoneContainer.Instance?.Close();
            NMapScreen.Instance?.Close(animateOut: false);
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod] 岔路清屏失败（忽略）：" + e.Message);
        }
    }

    /// <summary>
    /// 把当前幕槽位的实例换成蛊界幕，并照本体规则重生成房间。
    /// 本体规则（RunManager.GenerateRooms 第 808-831 行）：共享先贤子集 → GenerateRooms
    /// → 教程期修正发现顺序 → 终幕且双 Boss 升阶时补第二 Boss。
    /// 由岔路里选了「入蛊界舆图」时调用（<paramref name="grantPickReward"/> = true 才给元石）。
    /// </summary>
    internal static void ApplyGuAct(int actIndex, bool grantPickReward = false)
    {
        var mgr = RunManager.Instance;
        var state = mgr?.DebugOnlyGetState();
        if (mgr == null || state == null) return;

        try
        {
            var canonical = GuForkActs.CanonicalForSlot(actIndex);
            if (canonical == null) return;

            ActModel oldAct = state.Acts[actIndex];
            ActModel next = canonical.ToMutable();

            // 搬旧幕的共享先贤子集（字段是 private，无 getter）
            var field = typeof(ActModel).GetField("_sharedAncientSubset",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (field?.GetValue(oldAct) is List<AncientEventModel> subset)
            {
                next.SetSharedAncientSubset(subset);
            }

            next.GenerateRooms(state);
            if (mgr.ShouldApplyTutorialModifications())
            {
                next.ApplyDiscoveryOrderModifications(state.UnlockState);
            }
            if (actIndex == state.Acts.Count - 1 && mgr.AscensionManager.HasLevel(AscensionLevel.DoubleBoss))
            {
                var pool = next.AllBossEncounters.Where(e => e.Id != next.BossEncounter.Id);
                var second = state.Rng.UpFront.NextItem(pool);
                if (second != null) next.SetSecondBossEncounter(second);
            }

            // Acts 是 private setter，整体替换 List（照本体 SetActDebug 的写法）
            var list = state.Acts.ToList();
            list[actIndex] = next;
            SetActs(state, list);

            if (grantPickReward) GrantPickReward();
            GD.Print("[GuWheelMod] 第 " + (actIndex + 1) + " 幕已换成蛊界幕（" + GuCampaign.DomainOfSlot(actIndex) + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod] 换蛊界幕失败，本幕保持原版：" + e.Message);
        }
    }

    private static void SetActs(RunState state, List<ActModel> acts)
    {
        var prop = typeof(RunState).GetProperty("Acts",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var setter = prop?.GetSetMethod(true);
        if (setter == null)
        {
            GD.PrintErr("[GuWheelMod] 找不到 RunState.Acts 的 setter，无法换幕");
            return;
        }
        setter.Invoke(state, new object[] { acts });
    }

    /// <summary>
    /// 选蛊界幕的小补偿：**加元石数量**（用户 2026-11-29 第28轮指出：
    /// 「每一幕到下一幕选择的岔路给原石是直接给原石遗物了，而不是给一原石」）。
    /// 旧实现 `RelicCmd.Obtain(GuYuanShiRelic)` 是错的——元石遗物只是**计数器载体**，
    /// 它本身不代表余额；发放一枚遗物既不增加 GuEconomy.YuanShi，还会在遗物栏多出一格。
    /// 正确做法：直接 `GuEconomy.AddYuanShi(1)` + `RefreshAll` 刷新计数器显示。
    /// </summary>
    private static void GrantPickReward()
    {
        try
        {
            var mgr = RunManager.Instance;
            var state = mgr?.DebugOnlyGetState();
            var me = LocalContext.GetMe(state);
            if (me == null) return;
            GuZhenRenWujiGuzhenrenChar.GuEconomy.AddYuanShi(1);
            GuZhenRenWujiGuzhenrenChar.GuCurrencyRelics.RefreshAll();
            GD.Print("[蛊界转盘] 岔路选幕奖励：元石 +1（现 " + GuZhenRenWujiGuzhenrenChar.GuEconomy.YuanShi + "）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[GuWheelMod] 岔路奖励发放失败（不影响流程）：" + e.Message);
        }
    }
}

/// <summary>
/// 借壳幕的资源路径重定向：ActModel 这 5 个路径属性都是普通属性（非 virtual），
/// 基类按 Id.Entry 拼路径会指向不存在的文件，只能 Prefix 拦 getter 转给模板幕。
/// （点位清单与参考模组已实机验证的 TemplateActAssetPathPatch 一致）
/// </summary>
[HarmonyPatch]
public static class GuForkActPathPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.PropertyGetter(typeof(ActModel), nameof(ActModel.RestSiteBackgroundPath));
        yield return AccessTools.PropertyGetter(typeof(ActModel), nameof(ActModel.MapTopBgPath));
        yield return AccessTools.PropertyGetter(typeof(ActModel), nameof(ActModel.MapMidBgPath));
        yield return AccessTools.PropertyGetter(typeof(ActModel), nameof(ActModel.MapBotBgPath));
        yield return AccessTools.PropertyGetter(typeof(ActModel), nameof(ActModel.BackgroundScenePath));
    }

    private static bool Prefix(ActModel __instance, MethodBase __originalMethod, ref string __result)
    {
        var tpl = GuForkActs.TemplateOf(__instance);
        if (tpl == null) return true;

        switch (__originalMethod.Name)
        {
            case "get_RestSiteBackgroundPath": __result = tpl.RestSiteBackgroundPath; break;
            case "get_MapTopBgPath": __result = tpl.MapTopBgPath; break;
            case "get_MapMidBgPath": __result = tpl.MapMidBgPath; break;
            case "get_MapBotBgPath": __result = tpl.MapBotBgPath; break;
            case "get_BackgroundScenePath": __result = tpl.BackgroundScenePath; break;
            default: return true;
        }
        return false;
    }
}

/// <summary>
/// 战斗背景图层清单：BackgroundAssets 构造按目录名扫图层，蛊界幕没有自己目录会抛
/// "could not find directory ..."，故整份转给模板幕生成。
/// </summary>
[HarmonyPatch(typeof(ActModel), nameof(ActModel.GenerateBackgroundAssets))]
public static class GuForkBackgroundAssetsPatch
{
    private static bool Prefix(ActModel __instance, Rng rng, ref MegaCrit.Sts2.Core.Rooms.BackgroundAssets __result)
    {
        var tpl = GuForkActs.TemplateOf(__instance);
        if (tpl == null) return true;
        __result = tpl.GenerateBackgroundAssets(rng);
        return false;
    }
}
