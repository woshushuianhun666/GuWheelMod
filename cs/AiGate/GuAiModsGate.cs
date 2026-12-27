#nullable enable
// R1012 AI 队友总闸（2026-12-26）
//
// 用户口径：「我们的AI和尖塔搭子是默认关闭的，可以在 mod 配置，和蛊界配置台开关」。
// 两个第三方 AI 队友模组（都已装进 mods/）各给一个开关，**默认 false＝关**，两侧同键同默认：
//   · 设置页  GuSettingsPage.BuildAiTeammatesSection  → ai_teammate_enabled / spiremate_enabled
//   · 配置台  GuConfigRelic.AllRows                   → 同两个键
// 本文件负责把这两个值变成真实效果（不是只写个开关摆着）。
//
// 为什么能只挂一个点就整模组停住（源码核对，不是猜）：
//   AiTeammate（github buzhiqiandehua-del/sts2-ai-teammate）
//     `src/ObserverMode.cs` → `public static class ObserverMode`
//       `public static bool IsObserverOnlyActive()`（无参重载）是它自己的统一「零介入」闸门，
//       全仓 424 处判它（RewardBackendFlow / CoopPhaseScheduler / 战斗与 UI 全覆盖）。
//       ⇒ Prefix 里把结果钉成 true → 它整体退回「只观察不干涉」，等价于这个模组没装。
//       注意还有 `IsObserverOnlyActive(ObserverModeConfig, ObserverRuntimeInfo)` 双参重载，
//       必须按 Type.EmptyTypes 精确取无参那个。
//   SpireMate（github SupaNeko/SpireMate）
//     `src/Team.cs` → `internal sealed partial class Team`
//       `internal static void Update(ulong now)` 是它唯一的每帧主循环：
//       先 `team.Step(now)`（Step → Decide → 出牌/选牌/走图/商店），再跑 joint 协调器。
//       ⇒ Prefix 返回 false 就等于整局不给机器人做任何决策。
//       代价（写进两处 Hint）：**已经加了搭子的对局中途关掉，那些座位会原地不动**。
//       所以两条 Hint 都写明「开局前决定」。
//
// 挂载方式：不进 ModEntry 的 Group1/2/3 白名单（那些类必须编译期存在，且 PatchAll 任一失败会整体回滚），
//   改成「逐帧探型」探针（同 GuShiXingAttach 的做法）：本模组 Initialize 早于后续 DLL 加载，
//   等类型真的出现再 patch，幂等、每处各自 try/catch，挂不上只打一行日志，绝不影响本体。
using System;
using System.Reflection;
using Godot;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

public static class GuAiModsGate
{
    private const string LogTag = "[AI队友]";
    private const string AiTeammateObserverType = "AiTeammate.ObserverMode";
    private const string AiTeammateObserverMethod = "IsObserverOnlyActive";
    private const string SpireMateTeamType = "SpireMate.Team";
    private const string SpireMateUpdateMethod = "Update";

    private static bool _aiPatched;
    private static bool _smPatched;
    private static bool _aiWarned;
    private static bool _smWarned;

    /// <summary>两个闸门都挂上了（或对应模组不存在）＝探针可以自拆。</summary>
    internal static bool Settled => _aiPatched && _smPatched;

    /// <summary>把探针塞进场景树根，等两个第三方类型出现再挂 Prefix。</summary>
    internal static void Attach(Harmony harmony)
    {
        try
        {
            // 实测（2026-12-26 00:30 日志）：AiTeammate、SpireMate 的 `Finished mod initialization`
            //   都排在我们前面 ⇒ 进到这里时两个类型多半已经在 AppDomain 里，先直挂一次，
            //   省掉等帧；真没加载上再走逐帧探型兜底。
            TryPatch(harmony);
            if (Settled)
            {
                GD.Print(LogTag + " 两个总闸都已直挂成功（无需探型）");
                return;
            }

            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root == null)
            {
                GD.PrintErr(LogTag + " 无场景树，探型兜底也起不来 —— AI 队友总闸本次未生效（见上面逐条日志）");
                return;
            }
            var probe = new GuAiModsGateProbe { Name = "GuAiModsGateProbe" };
            probe.Bind(harmony);
            tree.Root.CallDeferred(Node.MethodName.AddChild, probe);
            GD.Print($"{LogTag} 探型兜底已挂载（配置：AiTeammate={OnOff(GuModSettings.AiTeammateEnabled)} "
                     + $"SpireMate={OnOff(GuModSettings.SpireMateEnabled)}，默认都是关）");
        }
        catch (Exception e)
        {
            GD.PrintErr(LogTag + " 总闸挂载失败（已跳过）: " + e.Message);
        }
    }

    private static string OnOff(bool v) => v ? "开" : "关";

    /// <summary>幂等：已挂过的不再挂；类型没出现就等下一帧。每帧由探针调用。</summary>
    internal static void TryPatch(Harmony harmony)
    {
        if (!_aiPatched) PatchAiTeammate(harmony);
        if (!_smPatched) PatchSpireMate(harmony);
    }

    private static void PatchAiTeammate(Harmony harmony)
    {
        try
        {
            Type? t = AccessTools.TypeByName(AiTeammateObserverType);
            if (t == null)
            {
                if (!_aiWarned) { _aiWarned = true; GD.Print(LogTag + " 暂未找到 " + AiTeammateObserverType + "（若一直没挂上，确认 mods 里装了 AiTeammate）"); }
                return;   // 没装 / 还没加载，下一帧再试
            }
            MethodInfo? m = t.GetMethod(AiTeammateObserverMethod,
                BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (m == null)
            {
                if (!_aiWarned)
                {
                    _aiWarned = true;
                    GD.PrintErr($"{LogTag} {AiTeammateObserverType}.{AiTeammateObserverMethod}() 没找到无参重载，"
                                + "AiTeammate 总闸挂不上（开关只写配置、不生效）；跳过，不影响其它功能");
                }
                return;
            }
            MethodInfo prefix = typeof(GuAiModsGate).GetMethod(nameof(Prefix_AiObserver),
                BindingFlags.Static | BindingFlags.NonPublic)!;
            harmony.Patch(m, prefix: new HarmonyMethod(prefix));
            _aiPatched = true;
            GD.Print($"{LogTag} 已挂 {AiTeammateObserverType}.{AiTeammateObserverMethod}()"
                     + $" —— 当前 {(GuModSettings.AiTeammateEnabled ? "开：放行它自己判断" : "关：强制只观察不干涉")}");
        }
        catch (Exception e)
        {
            if (!_aiWarned) { _aiWarned = true; GD.PrintErr(LogTag + " AiTeammate 总闸挂载异常: " + e.Message); }
        }
    }

    private static void PatchSpireMate(Harmony harmony)
    {
        try
        {
            Type? t = AccessTools.TypeByName(SpireMateTeamType);
            if (t == null)
            {
                if (!_smWarned) { _smWarned = true; GD.Print(LogTag + " 暂未找到 " + SpireMateTeamType + "（若一直没挂上，确认 mods 里装了 SpireMate）"); }
                return;
            }
            MethodInfo? m = t.GetMethod(SpireMateUpdateMethod,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new[] { typeof(ulong) }, null);
            if (m == null)
            {
                if (!_smWarned)
                {
                    _smWarned = true;
                    GD.PrintErr($"{LogTag} {SpireMateTeamType}.{SpireMateUpdateMethod}(ulong) 没找到，"
                                + "尖塔搭子总闸挂不上（开关只写配置、不生效）；跳过，不影响其它功能");
                }
                return;
            }
            MethodInfo prefix = typeof(GuAiModsGate).GetMethod(nameof(Prefix_SpireMateUpdate),
                BindingFlags.Static | BindingFlags.NonPublic)!;
            harmony.Patch(m, prefix: new HarmonyMethod(prefix));
            _smPatched = true;
            GD.Print($"{LogTag} 已挂 {SpireMateTeamType}.{SpireMateUpdateMethod}(ulong)"
                     + $" —— 当前 {(GuModSettings.SpireMateEnabled ? "开：主循环照跑" : "关：主循环不跑，搭子座位不做决策")}");
        }
        catch (Exception e)
        {
            if (!_smWarned) { _smWarned = true; GD.PrintErr(LogTag + " 尖塔搭子总闸挂载异常: " + e.Message); }
        }
    }

    // ── 两个 Prefix：开关每帧现读，改完配置当场生效，不用重启 ────────────────
    private static bool Prefix_AiObserver(ref bool __result)
    {
        if (GuModSettings.AiTeammateEnabled) return true;   // 放行它自己的判断
        __result = true;                                    // 钉死在「只观察」
        return false;
    }

    private static bool Prefix_SpireMateUpdate() => GuModSettings.SpireMateEnabled;
}

/// <summary>逐帧探型：两个第三方 AI 模组都挂上后自拆；上限 600 帧。</summary>
public sealed partial class GuAiModsGateProbe : Node
{
    private HarmonyLib.Harmony? _harmony;
    private int _frames;
    private const int MaxFrames = 600;

    internal void Bind(HarmonyLib.Harmony harmony) => _harmony = harmony;

    public override void _Process(double delta)
    {
        try
        {
            if (_harmony == null) { QueueFree(); return; }
            if (++_frames < 5) return;
            GuAiModsGate.TryPatch(_harmony);
            if (GuAiModsGate.Settled)
            {
                GD.Print("[AI队友] 两个总闸都已挂好（AiTeammate / SpireMate），探针退出");
                QueueFree();
                return;
            }
            if (_frames > MaxFrames)
            {
                GD.PrintErr("[AI队友] 探型达上限，仍有 AI 模组类型没出现（确认 mods 里是否装了 AiTeammate / SpireMate）");
                QueueFree();
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[AI队友] 探型异常: " + e.Message);
            QueueFree();
        }
    }
}
