// ═══════════════════════════════════════════════════════════════════════════
//  A29 三界归寂 —— 每幕三个首领点位
//
//  本体事实（全部读自 _rev_vanilla_r172，即线上 sts2.dll v0.115.0 反编译件）：
//    · ActMap 是 public abstract（ActMap.cs:9），
//      ActMap.cs:13  public abstract MapPoint BossMapPoint { get; }
//      ActMap.cs:21  public virtual  MapPoint? SecondBossMapPoint => null;   ← 无 backing field
//      ★本体**没有**第三首领设施 ⇒ 第三点只能侧挂台账（CWT）＋透出补丁。
//    · StandardActMap 是 public sealed（StandardActMap.cs:13），SavedActMap 是 public sealed（SavedActMap.cs:16），
//      两者都 override 了 SecondBossMapPoint（StandardActMap.cs:71 / SavedActMap.cs:22）⇒ 有 backing field 可反射写。
//      本体自己只在 hasSecondBoss 时造第二点（StandardActMap.cs:100-103，row = 行数+1）。
//    · ActMap.GetPoint(MapCoord) virtual（:113）、GetPoint(int,int)（:118，两个重载 ⇒ Patch 必须给参数类型数组）、
//      HasPoint(MapCoord)（:154）、IsInMap（:139，PointType is Boss or Ancient 直接 return true ⇒ 第三点不必写进 Grid）。
//
//  ★★我方比赛尔号多做的两步（都是"会永久卡死玩家"级）：
//   1) 点亮第三王节点。本体 RecalculateTravelability（NMapScreen.cs:928）在
//      「最后访问点 == 第一王 coord」时把 _secondBossPointNode 置 Travelable 后**立即 return**（:947-952），
//      第三王节点是我们在 SetMap Postfix 里事后塞进 _mapPointDictionary 的 ⇒ 本体永远不会点亮它。
//      不点亮 ⇒ 玩家看得见却点不动 ⇒ 配上拦通关补丁就把整局卡死。
//      NMapPoint.State 是 public（NMapPoint.cs:220），MapPointState 在 Core.Map（Untravelable/Travelable/Traveled）。
//   2) 拦通关的 targetCount 用**实际建成的王点数**，不用配置数。
//      若本幕 AllBossEncounters 池不足（只有 1 个首领遇 ⇒ 第二/第三挑不出来），
//      按配置数 3 去要求 ⇒ 玩家永远打不满 ⇒ 永远进不了下一幕。赛尔号用配置数（SeerBossRewardsProceedPatch.cs:56）有此隐患。
//
//  ★照抄会编译失败／会当场崩的两处（已改）：
//    · NBossMapPoint.Create 本体是 **4 参**（NBossMapPoint.cs:163）
//      Create(MapPoint point, NMapScreen screen, EncounterModel bossEncounter, IRunState runState)
//      —— 赛尔号那份用的是 3 参（更老版本）⇒ 照抄必 CS1501。
//    · 第 3 参 bossEncounter **不能传 null**：NBossMapPoint._Ready（:174+）直接解引用
//      _bossEncounter.BossNodeSpineResource / BossNodePath ⇒ 传 null 当场崩地图界面。
//      ⇒ 挑不到第三首领遇就**不建节点**，只打 Warn。
//    · 赛尔号 SeerBossRewardsProceedPatch.cs:124 写 TaskHelper.RunSafely(instance.ProceedFromTerminalRewardsScreen())，
//      而该方法返回 void（RunManager.cs:1535）⇒ 编译不过。我方改用 Async 版（:1543 public async Task）。
//
//  有意裁剪（代价如实记录）：
//    · 不接赛尔号的地图背景延长（SeerBossMapBgExtension 9KB）⇒ 第三王画在 Y≈-2322，
//      可能落在原背景可视区外。⚠实机若"看不见第三王"即此因，届时再决定是否补背景延长。
//    · 不做顶栏第三个 Boss 图标（NTopBarBossIcon* 5 件）⇒ 顶栏只显示两个王。
//    · 不用 RitsuLib 存档通道 ⇒ MapPoint 本身进不了存档，读档后由 SetMap Prefix / RemoveStaleVisitedMapCoords Prefix 重新 Ensure。
//    · 与 GujieMap 地图接管共存：按 map.GetType().Name 白名单放行（只认 StandardActMap / SavedActMap）。
//
//  实机状态：⚠**未实机**。本项改地图拓扑＋通关流程，是 A11–A30 里风险最高的一项，必须单独验一幕。
// ═══════════════════════════════════════════════════════════════════════════
#nullable enable
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>A29 侧挂台账与工具。第三/动态第二首领点位都存在这里，本体毫不知情。</summary>
internal static class GuAscA29ThreeRealms
{
    internal const string Tag = "[蛊界难度]";

    /// <summary>三个王节点的排布口径（抄赛尔号：整体缩 0.9 的坐标系里三行间距 300）。</summary>
    internal const float LayoutScale = 0.9f;
    internal const float BossRowY = -1980f * LayoutScale;
    internal const float SecondRowY = -2280f * LayoutScale;
    internal const float ThirdRowY = -2280f * LayoutScale - 300f * LayoutScale;
    internal const float BossNodeScale = 0.75f;

    private const string SecondBackingField = "<SecondBossMapPoint>k__BackingField";

    /// <summary>只在这些图上生效。GujieMap 线会接管地图，不认得的图一律不碰。</summary>
    private static readonly string[] AllowedMapTypeNames = { "StandardActMap", "SavedActMap" };

    private static readonly ConditionalWeakTable<ActMap, MapPoint> ThirdTable = new();
    private static readonly ConditionalWeakTable<ActMap, MapPoint> SecondDynamicTable = new();

    internal static bool Enabled() => GuDifficulty.Has(GuDifficulty.LvThreeRealms);

    internal static bool IsAllowedMap(ActMap? map)
    {
        try
        {
            if (map == null) return false;
            string? name = map.GetType().Name;
            for (int i = 0; i < AllowedMapTypeNames.Length; i++)
                if (name == AllowedMapTypeNames[i]) return true;
            return false;
        }
        catch { return false; }
    }

    internal static MapPoint? GetThird(ActMap? map)
    {
        try { if (map == null) return null; return ThirdTable.TryGetValue(map, out var p) ? p : null; }
        catch { return null; }
    }

    /// <summary>本体 SecondBossMapPoint 读不到时的兜底（反射写失败时用这条）。</summary>
    internal static MapPoint? GetSecondDynamic(ActMap? map)
    {
        try { if (map == null) return null; return SecondDynamicTable.TryGetValue(map, out var p) ? p : null; }
        catch { return null; }
    }

    private static void Put(ConditionalWeakTable<ActMap, MapPoint> t, ActMap map, MapPoint pt)
    {
        // CWT 同一 key 重复 Add 会抛 ⇒ 必须先 Remove（与赛尔号 Set* 同一做法）
        t.Remove(map);
        t.Add(map, pt);
    }

    /// <summary>反射写本体 backing field，并**回读校验**。不等就报 false（调用方回落到 CWT＋getter 补丁）。</summary>
    internal static bool TryWriteSecond(ActMap map, MapPoint pt)
    {
        try
        {
            FieldInfo? f = AccessTools.Field(map.GetType(), SecondBackingField);
            if (f == null) return false;
            f.SetValue(map, pt);
            return map.SecondBossMapPoint != null && map.SecondBossMapPoint.coord == pt.coord;
        }
        catch (Exception ex)
        {
            Log.Warn(GuAscA29ThreeRealms.Tag + " A29 写第二首领 backing field 异常，回落侧挂台账: " + ex.Message, 2);
            return false;
        }
    }

    /// <summary>
    /// 幂等确保本幕有第二（动态）与第三首领点位。返回实际建成的王点数（1~3）。
    /// ★挑不到对应首领遇就不建点 ⇒ 返回值与拦通关的 targetCount 同源，绝不会要求玩家打不存在的王。
    /// </summary>
    internal static int Ensure(RunState? state, ActMap? map)
    {
        int count = 1;                                    // 本体第一王恒存在
        try
        {
            if (!Enabled()) return count;
            if (state == null || map == null) return count;
            if (!IsAllowedMap(map)) return count;
            var act = state.Act;
            if (act == null || map.BossMapPoint == null) return count;

            // ── 第二点：本体有就用，没有就照本体口径自己造（col 取中列，row = 行数+1）──
            MapPoint? second = map.SecondBossMapPoint;
            if (second == null) second = GetSecondDynamic(map);
            if (second == null)
            {
                if (act.SecondBossEncounter == null) return count;      // 池子不够 ⇒ 到此为止
                second = new MapPoint(map.BossMapPoint.coord.col, map.BossMapPoint.coord.row + 1)
                {
                    PointType = MapPointType.Boss
                };
                map.BossMapPoint.AddChildPoint(second);
                Put(SecondDynamicTable, map, second);                   // 先记侧挂，保证 getter 补丁能透出
                if (TryWriteSecond(map, second))
                {
                    Log.Info(GuAscA29ThreeRealms.Tag + " A29 三界归寂: 第二首领点位已写入本体属性 (col=" + second.coord.col
                             + " row=" + second.coord.row + ")", 2);
                }
                else
                {
                    Log.Warn(GuAscA29ThreeRealms.Tag + " A29 三界归寂: 第二首领点位写本体属性失败，仅走侧挂台账透出（地图渲染依赖此值，需留意）", 2);
                }
            }
            count = 2;

            // ── 第三点：只进 CWT，靠 GetPoint/HasPoint/getter 三个补丁透出 ──
            if (GetThird(map) != null) return count;
            var thirdEnc = PickThird(state, act);
            if (thirdEnc == null)
            {
                Log.Info(GuAscA29ThreeRealms.Tag + " A29 三界归寂: 本幕首领遇池不足，第三王不建（目标首领数按实际 " + count + " 计）", 2);
                return count;
            }
            var third = new MapPoint(second.coord.col, second.coord.row + 1)
            {
                PointType = MapPointType.Boss
            };
            second.AddChildPoint(third);                                // ★走法不改：挂成第二王的子点，本体 MapTravel 自然认路
            Put(ThirdTable, map, third);
            Log.Info(GuAscA29ThreeRealms.Tag + " A29 三界归寂: 第三首领点位已建 (col=" + third.coord.col + " row=" + third.coord.row
                     + " 首领 " + thirdEnc.Id.Entry + ")，本幕目标首领数 " + (count + 1), 2);
            return count + 1;
        }
        catch (Exception ex)
        {
            Log.Warn(GuAscA29ThreeRealms.Tag + " A29 Ensure 异常，按已建成数量继续: " + ex.Message, 2);
            return count;
        }
    }

    /// <summary>第三首领遇：排除已给第一/第二的，用局种子派生的独立随机源挑 ⇒ 不消耗局内随机流、多人一致。</summary>
    internal static EncounterModel? PickThird(RunState? state, ActModel? act)
    {
        try
        {
            if (state == null || act == null) return null;
            if (act.BossEncounter == null) return null;
            var pool = new System.Collections.Generic.List<EncounterModel>();
            foreach (var e in act.AllBossEncounters)
            {
                if (e == null) continue;
                if (e.Id == act.BossEncounter.Id) continue;
                if (act.SecondBossEncounter != null && e.Id == act.SecondBossEncounter.Id) continue;
                pool.Add(e);
            }
            if (pool.Count == 0) return null;
            ulong seed = state.Rng.Seed + (ulong)state.CurrentActIndex * 31337UL + 929UL;
            return new MegaCrit.Sts2.Core.Random.Rng(seed).NextItem(pool);
        }
        catch (Exception ex)
        {
            Log.Warn(GuAscA29ThreeRealms.Tag + " A29 挑第三首领遇异常: " + ex.Message, 2);
            return null;
        }
    }

    /// <summary>本幕**实际**有几个王（拦通关的 targetCount 就用它，不用配置数）。</summary>
    internal static int CountRealBosses(RunState? state, ActMap? map)
    {
        try
        {
            if (state == null || map == null) return 0;
            int n = 0;
            if (map.BossMapPoint != null) n++;
            if (map.SecondBossMapPoint != null || GetSecondDynamic(map) != null) n++;
            if (GetThird(map) != null) n++;
            return n;
        }
        catch { return 0; }
    }

    /// <summary>某个王点是否已被打过（当前所在点也算，因为结算屏弹出时可能还没写进 VisitedMapCoords）。</summary>
    internal static bool IsBossPointDone(RunState state, MapPoint? pt)
    {
        try
        {
            if (pt == null) return false;
            foreach (var c in state.VisitedMapCoords) if (c == pt.coord) return true;
            if (state.CurrentMapCoord.HasValue && state.CurrentMapCoord.Value == pt.coord) return true;
            return false;
        }
        catch { return false; }
    }
}

// ───────────────────────────────────────────────────────────────────────────
//  透出补丁：本体读 SecondBossMapPoint / GetPoint / HasPoint 时把第三点让它看见
//  ★ActMap.cs:21 的 SecondBossMapPoint 是 virtual，派生 override 会覆盖基类实现
//   ⇒ 必须三个类各挂一次（挂基类拦不到派生），这也是赛尔号挂三个的原因。
// ───────────────────────────────────────────────────────────────────────────
[HarmonyPatch(typeof(ActMap), "get_SecondBossMapPoint")]
internal static class GuAscA29SecondBossActMapPatch
{
    private static void Postfix(ActMap __instance, ref MapPoint? __result)
    {
        if (__result != null) return;
        if (!GuAscA29ThreeRealms.Enabled()) return;
        var pt = GuAscA29ThreeRealms.GetSecondDynamic(__instance);
        if (pt != null) __result = pt;
    }
}

[HarmonyPatch(typeof(StandardActMap), "get_SecondBossMapPoint")]
internal static class GuAscA29SecondBossStandardPatch
{
    private static void Postfix(StandardActMap __instance, ref MapPoint? __result)
    {
        if (__result != null) return;
        if (!GuAscA29ThreeRealms.Enabled()) return;
        var pt = GuAscA29ThreeRealms.GetSecondDynamic(__instance);
        if (pt != null) __result = pt;
    }
}

[HarmonyPatch(typeof(SavedActMap), "get_SecondBossMapPoint")]
internal static class GuAscA29SecondBossSavedPatch
{
    private static void Postfix(SavedActMap __instance, ref MapPoint? __result)
    {
        if (__result != null) return;
        if (!GuAscA29ThreeRealms.Enabled()) return;
        var pt = GuAscA29ThreeRealms.GetSecondDynamic(__instance);
        if (pt != null) __result = pt;
    }
}

/// <summary>★两个 GetPoint 重载 ⇒ 必须显式给参数类型，否则 AmbiguousMatchException 静默漏装（错误 62）。</summary>
[HarmonyPatch(typeof(ActMap), "GetPoint", new[] { typeof(int), typeof(int) })]
internal static class GuAscA29GetPointPatch
{
    private static void Postfix(ActMap __instance, int col, int row, ref MapPoint? __result)
    {
        if (__result != null) return;
        if (!GuAscA29ThreeRealms.Enabled()) return;
        var third = GuAscA29ThreeRealms.GetThird(__instance);
        if (third != null && third.coord.col == col && third.coord.row == row) __result = third;
    }
}

[HarmonyPatch(typeof(ActMap), "GetPoint", new[] { typeof(MapCoord) })]
internal static class GuAscA29GetPointCoordPatch
{
    private static void Postfix(ActMap __instance, MapCoord coord, ref MapPoint? __result)
    {
        if (__result != null) return;
        if (!GuAscA29ThreeRealms.Enabled()) return;
        var third = GuAscA29ThreeRealms.GetThird(__instance);
        if (third != null && third.coord == coord) __result = third;
    }
}

[HarmonyPatch(typeof(ActMap), "HasPoint", new[] { typeof(MapCoord) })]
internal static class GuAscA29HasPointPatch
{
    private static void Postfix(ActMap __instance, MapCoord coord, ref bool __result)
    {
        if (__result) return;
        if (!GuAscA29ThreeRealms.Enabled()) return;
        var third = GuAscA29ThreeRealms.GetThird(__instance);
        if (third != null && third.coord == coord) __result = true;
    }
}

// ───────────────────────────────────────────────────────────────────────────
//  注入战斗：进第三（或动态第二）王时把 EncounterModel 直接喂给本体
//  本体 RunManager.cs:1044  case RoomType.Boss:
//      return new CombatRoom((model as EncounterModel) ?? State.Act.PullNextEncounter(roomType).ToMutable(), State);
//  ⇒ model 非空即绕开本体抽首领（ToMutable 定义在 EncounterModel.cs:316）
// ───────────────────────────────────────────────────────────────────────────
[HarmonyPatch(typeof(RunManager), "CreateRoom")]
internal static class GuAscA29CreateRoomPatch
{
    private static void Prefix(RunManager __instance, RoomType roomType, ref AbstractModel? model)
    {
        try
        {
            if (roomType != RoomType.Boss || model != null) return;
            if (!GuAscA29ThreeRealms.Enabled()) return;
            var state = __instance?.DebugOnlyGetState();
            if (state == null || state.Map == null || state.Act == null) return;

            var third = GuAscA29ThreeRealms.GetThird(state.Map);
            if (GuAscA29ThreeRealms.IsBossPointDone(state, third))
            {
                var enc = GuAscA29ThreeRealms.PickThird(state, state.Act);
                if (enc != null)
                {
                    model = enc.IsCanonical ? enc.ToMutable() : enc;
                    Log.Info(GuAscA29ThreeRealms.Tag + " A29 三界归寂命中: 注入第三首领遇 " + enc.Id.Entry + "（坐标 " + third!.coord + "）", 2);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn(GuAscA29ThreeRealms.Tag + " A29 CreateRoom 注入异常，按本体原逻辑建房: " + ex.Message, 2);
        }
    }
}

// ───────────────────────────────────────────────────────────────────────────
//  拦通关：本幕王没打满就不许进下一幕
//  本体 NRewardsScreen.cs:566 private void OnProceedButtonPressed(NButton _) ⇒ 前缀返回 bool 拦截
//  _isTerminal 是 private bool（:301）⇒ 用 Traverse 读
//  ★本体 CheckWinCondition（CombatManager.cs:1488）只管本场结束、不管冒险结束 ⇒ 打完第一王不会直接通关，本拦截有真实必要
//  ★赛尔号在此处写 TaskHelper.RunSafely(ProceedFromTerminalRewardsScreen())，该方法返回 void ⇒ 编译不过；我方用 Async 版
// ───────────────────────────────────────────────────────────────────────────
[HarmonyPatch(typeof(NRewardsScreen), "OnProceedButtonPressed")]
internal static class GuAscA29BlockProceedPatch
{
    private static bool Prefix(NRewardsScreen __instance)
    {
        try
        {
            if (!GuAscA29ThreeRealms.Enabled()) return true;
            var rm = RunManager.Instance;
            var state = rm?.DebugOnlyGetState();
            if (state == null || state.CurrentRoom == null || state.Map == null || state.Act == null) return true;
            if (state.CurrentRoom.RoomType != RoomType.Boss) return true;

            bool terminal = Traverse.Create(__instance).Field<bool>("_isTerminal").Value;
            if (!terminal) return true;

            var map = state.Map;
            int target = GuAscA29ThreeRealms.CountRealBosses(state, map);
            int done = 0;
            if (GuAscA29ThreeRealms.IsBossPointDone(state, map.BossMapPoint)) done++;
            var second = map.SecondBossMapPoint ?? GuAscA29ThreeRealms.GetSecondDynamic(map);
            if (GuAscA29ThreeRealms.IsBossPointDone(state, second)) done++;
            if (GuAscA29ThreeRealms.IsBossPointDone(state, GuAscA29ThreeRealms.GetThird(map))) done++;

            // 本体自己的台账取 max（RoomSet.bossEncountersVisited 是 public int，RoomSet.cs:28）
            int vanilla = Traverse.Create(state.Act).Field<RoomSet>("_rooms").Value?.bossEncountersVisited ?? 0;
            if (vanilla > done) done = vanilla;

            Log.Info(GuAscA29ThreeRealms.Tag + " A29 三界归寂结算: 已击败 " + done + "/" + target + "，当前坐标 " + state.CurrentMapCoord, 2);
            if (done >= target)
            {
                Log.Info(GuAscA29ThreeRealms.Tag + " A29 三界归寂: 本幕首领已全部击败，放行进入下一幕", 2);
                return true;
            }

            Log.Info(GuAscA29ThreeRealms.Tag + " A29 三界归寂命中: 本幕仍有未击败首领（" + done + "/" + target + "），拦下结算屏放回地图", 2);
            NOverlayStack.Instance?.Remove(__instance);
            var screen = NMapScreen.Instance;
            if (screen != null)
            {
                screen.SetTravelEnabled(true);
                screen.Open(false);
            }
            else
            {
                Log.Warn(GuAscA29ThreeRealms.Tag + " A29 地图屏不在，改为直接推进（可能跳过未打的王）", 2);
                if (rm != null) TaskHelper.RunSafely(rm.ProceedFromTerminalRewardsScreenAsync());
            }
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn(GuAscA29ThreeRealms.Tag + " A29 拦通关异常，放行本体原流程: " + ex.Message, 2);
            return true;
        }
    }
}

// ───────────────────────────────────────────────────────────────────────────
//  渲染：把第三王节点画出来、重排三王、重画连线、点亮第三王
//  本体 NMapScreen.cs:742 public void SetMap(ActMap map, ulong seed, bool clearDrawings)
//  本体只渲染两个王（:776/:780-787），且 RecalculateTravelability(:928) 点亮第二王后立即 return（:951）
//  ⇒ 第三王必须由本补丁点亮，否则看得见点不动 ⇒ 配合上面的拦通关会永久卡死。
// ───────────────────────────────────────────────────────────────────────────
[HarmonyPatch(typeof(NMapScreen), "SetMap")]
internal static class GuAscA29SetMapPatch
{
    private static void Prefix(NMapScreen __instance, ActMap map)
    {
        try
        {
            if (!GuAscA29ThreeRealms.Enabled()) return;
            GuAscA29ThreeRealms.Ensure(RunManager.Instance?.DebugOnlyGetState(), map);
        }
        catch (Exception ex)
        {
            Log.Warn(GuAscA29ThreeRealms.Tag + " A29 SetMap Prefix 建点异常: " + ex.Message, 2);
        }
    }

    [HarmonyPriority(0)]
    private static void Postfix(NMapScreen __instance, ActMap map)
    {
        try
        {
            if (!GuAscA29ThreeRealms.Enabled()) return;
            var state = RunManager.Instance?.DebugOnlyGetState();
            if (state == null || map == null) return;
            var third = GuAscA29ThreeRealms.GetThird(map);
            if (third == null) return;

            var tv = Traverse.Create(__instance);
            var points = tv.Field<Control>("_points").Value;                       // NMapScreen.cs:508
            var dict = tv.Field<System.Collections.Generic.Dictionary<MapCoord, NMapPoint>>("_mapPointDictionary").Value; // :552
            var bossNode = tv.Field<NBossMapPoint?>("_bossPointNode").Value;       // :512
            var secondNode = tv.Field<NBossMapPoint?>("_secondBossPointNode").Value; // :514
            if (points == null || dict == null || bossNode == null) return;

            // ── 三王 X 取普通点 X 的中值，Y 三行、统一缩 0.75 ──
            float x = bossNode.Position.X;
            var xs = dict.Values.OfType<NNormalMapPoint>().Select(n => n.Position.X).ToList();
            if (xs.Count >= 2) x = (xs.Min() + xs.Max()) * 0.5f;
            var scale = new Vector2(GuAscA29ThreeRealms.BossNodeScale, GuAscA29ThreeRealms.BossNodeScale);
            bossNode.Position = new Vector2(x, GuAscA29ThreeRealms.BossRowY);
            bossNode.Scale = scale;
            if (secondNode != null)
            {
                secondNode.Position = new Vector2(x, GuAscA29ThreeRealms.SecondRowY);
                secondNode.Scale = scale;
            }

            // ── 第三王节点：已存在就复用，否则建（★Create 是 4 参，bossEncounter 不能为 null）──
            NMapPoint? exist = null;
            dict.TryGetValue(third.coord, out exist);
            var thirdNode = exist as NBossMapPoint;
            if (thirdNode == null)
            {
                var enc = GuAscA29ThreeRealms.PickThird(state, state.Act);
                if (enc == null)
                {
                    Log.Warn(GuAscA29ThreeRealms.Tag + " A29 挑不到第三首领遇，不建节点（避免 _Ready 解引用空崩地图）", 2);
                    return;
                }
                thirdNode = NBossMapPoint.Create(third, __instance, enc, state);
                points.AddChildSafely(thirdNode);
                dict[third.coord] = thirdNode;
            }
            thirdNode.Position = new Vector2(x, GuAscA29ThreeRealms.ThirdRowY);
            thirdNode.Scale = scale;

            // ── 删掉旧的三段连线，重画（本体 DrawPaths 是 private，反射调）──
            var paths = tv.Field<System.Collections.Generic.Dictionary<(MapCoord, MapCoord), System.Collections.Generic.IReadOnlyList<TextureRect>>>("_paths").Value; // :554
            if (paths != null && map.BossMapPoint != null)
            {
                var kill = new System.Collections.Generic.List<(MapCoord, MapCoord)>();
                foreach (var kv in paths)
                {
                    bool hit = kv.Key.Item1 == map.BossMapPoint.coord || kv.Key.Item2 == map.BossMapPoint.coord
                            || (map.SecondBossMapPoint != null && (kv.Key.Item1 == map.SecondBossMapPoint.coord || kv.Key.Item2 == map.SecondBossMapPoint.coord))
                            || kv.Key.Item1 == third.coord || kv.Key.Item2 == third.coord;
                    if (!hit) continue;
                    kill.Add(kv.Key);
                    foreach (var seg in kv.Value)
                    {
                        var parent = ((Node)seg).GetParent();
                        if (parent != null) parent.RemoveChild(seg);
                        ((Node)seg).QueueFree();
                    }
                }
                foreach (var k in kill) paths.Remove(k);
            }
            foreach (var kv in dict)
            {
                var node = kv.Value;
                if (node?.Point == null || map.BossMapPoint == null) continue;
                if (node.Point.Children.Contains(map.BossMapPoint))
                    tv.Method("DrawPaths", new object?[] { node, node.Point }).GetValue();
            }
            tv.Method("DrawPaths", new object?[] { bossNode, map.BossMapPoint }).GetValue();
            if (secondNode != null && map.SecondBossMapPoint != null)
                tv.Method("DrawPaths", new object?[] { secondNode, map.SecondBossMapPoint }).GetValue();

            // ── 已走过的线重染回原色（本体 SetMap 早于我们，不重染会看着像没走过）──
            if (paths != null && state.Act != null)
            {
                var tickScale = tv.Field<Vector2>("_tickTraveledScale").Value;     // :576 static readonly
                var visited = state.VisitedMapCoords;
                for (int i = 0; i + 1 < visited.Count; i++)
                {
                    if (!paths.TryGetValue((visited[i], visited[i + 1]), out var segs) || segs == null) continue;
                    foreach (var seg in segs)
                    {
                        seg.Modulate = state.Act.MapTraveledColor;                 // ActModel.cs:84 abstract Color
                        seg.Scale = tickScale;
                    }
                }
            }

            // ── ★点亮第三王：本体 RecalculateTravelability 点亮第二王后就 return，永远轮不到这里 ──
            // 条件：第三王自身没打过，且第二王（或第二王的上一跳）已达成 ⇒ 玩家此刻应该能点它。
            if (!GuAscA29ThreeRealms.IsBossPointDone(state, third))
            {
                bool secondCleared = GuAscA29ThreeRealms.IsBossPointDone(state, map.BossMapPoint);
                bool secondDone = GuAscA29ThreeRealms.IsBossPointDone(state, map.SecondBossMapPoint)
                               || GuAscA29ThreeRealms.IsBossPointDone(state, GuAscA29ThreeRealms.GetSecondDynamic(map));
                if (secondCleared && secondDone)
                {
                    thirdNode.State = MapPointState.Travelable;                     // NMapPoint.cs:220 public
                    Log.Info(GuAscA29ThreeRealms.Tag + " A29 三界归寂: 第三首领点位已点亮，玩家可前往", 2);
                }
            }
            else
            {
                thirdNode.State = MapPointState.Traveled;
            }

            // ── 手柄焦点链（本体 NMapScreen.cs:702 的写法：右侧是 NodePath）──
            if (secondNode != null)
            {
                bossNode.FocusNeighborTop = ((Node)secondNode).GetPath();
                secondNode.FocusNeighborBottom = ((Node)bossNode).GetPath();
                secondNode.FocusNeighborTop = ((Node)thirdNode).GetPath();
            }
            thirdNode.FocusNeighborBottom = ((Node)(secondNode ?? bossNode)).GetPath();
            thirdNode.FocusNeighborTop = ((Node)thirdNode).GetPath();
            thirdNode.FocusNeighborLeft = ((Node)thirdNode).GetPath();
            thirdNode.FocusNeighborRight = ((Node)thirdNode).GetPath();

            Log.Info(GuAscA29ThreeRealms.Tag + " A29 三界归寂渲染完成: 三王 X=" + x + " Y=(" + GuAscA29ThreeRealms.BossRowY + ","
                     + GuAscA29ThreeRealms.SecondRowY + "," + GuAscA29ThreeRealms.ThirdRowY + ") 第三点 " + third.coord, 2);
        }
        catch (Exception ex)
        {
            Log.Warn(GuAscA29ThreeRealms.Tag + " A29 SetMap 渲染三王异常，地图保持原样: " + ex.Message, 2);
        }
    }
}

// ───────────────────────────────────────────────────────────────────────────
//  读档兜底：MapPoint 进不了存档 ⇒ 本体清理过期坐标时顺手把点重新 Ensure 回来
//  RunState.RemoveStaleVisitedMapCoords(ActMap) 是 public（RunState.cs:684）
// ───────────────────────────────────────────────────────────────────────────
[HarmonyPatch(typeof(RunState), "RemoveStaleVisitedMapCoords")]
internal static class GuAscA29RemoveStalePatch
{
    private static void Postfix(RunState __instance, ActMap map)
    {
        try
        {
            if (!GuAscA29ThreeRealms.Enabled()) return;
            GuAscA29ThreeRealms.Ensure(__instance, map);
        }
        catch (Exception ex)
        {
            Log.Warn(GuAscA29ThreeRealms.Tag + " A29 读档补建点位异常: " + ex.Message, 2);
        }
    }
}
