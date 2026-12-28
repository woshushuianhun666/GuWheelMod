// ─────────────────────────────────────────────────────────────────────────────
//  进阶难度上限解锁补丁（第 54 轮，2026-12-11）
//
//  目的：把本体写死 10 的进阶上限抬到 GuDifficulty.MaxLevel（20），让 A11+ 能真正选中、
//        能存进存档、能读回来、不会在读档/选角/胜利结算时被悄悄砍回 10。
//
//  ── 本体把上限卡在 10 的**全部**位置（逐个 grep 核实，一个都不能漏）──
//    ① AscensionManager.GetMaxAllowed(GameMode)       :34  非 Blitz 返回 10 / Blitz 5
//       ↑ 这是最关键的一处：RunState.FromSerializable :312 会调 ClampToMode，
//         ClampToMode :47 = Math.Clamp(level, 0, GetMaxAllowed(mode))。
//         ⇒ **改这一处，读档砍级问题一次性解决**（赛尔号没改这里，所以它多补了 5 个别的点）。
//    ② ProgressState.ClampAscension(value, max, ...)  :211-214 四处调用传字面量 10/10/5/5
//    ③ ProgressState.ClampCharacterStatsFields        :943 MaxAscension>10→10
//                                                     :949 PreferredAscension>10→10
//    ④ ProgressSaveManager.IncrementSingleplayerAscension :1012  `MaxAscension < 10`
//    ⑤ ProgressSaveManager.IncrementMultiplayerAscension  :1035  `MaxMultiplayerAscension < 10`
//    ⑥ StartRunLobby.BeginRunLocally  :544  单机时 Ascension = Min(Ascension, charStats.MaxAscension)
//    ⑦ NAscensionPanel.SetMaxAscension(int)   :203  面板上限
//
//  ── 本文件的策略：能改「上限来源」就不改「判定结果」──
//    ① 用 Postfix 改 GetMaxAllowed 的返回值 ⇒ 同时救活 ClampToMode（读档链路）
//    ② 用 Prefix 接管 ClampAscension，把 max 参数抬到 20（只抬，不降低 —— Blitz 的 5 保持 5）
//    ③ 用 Prefix 备份 + Postfix 还原（**不整体接管**）：原方法逐字段钳制，
//       MaxAscension / PreferredAscension 超 10 一律写成 10（:943/:949）。
//       整体接管风险大（字段多、易漏）；改为「进方法前记住原值 → 跑完若被砍成 10
//       且原值 ≤20，就恢复」。只救 ≤20 的值，超界脏值不救 ⇒ 保留原有防护。
//       ⚠ 这处不补的后果很实在：通关 A13 时 MaxAscension 写 13，下次启动读档
//         立刻被砍回 10 ⇒ 玩家**永远选不到 A11 以上**（存档钳制是硬闸门）。
//    ④⑤ 用 Prefix 接管，上限改 20（游戏只调一次，逻辑简短，接管安全）
//    ⑥ 不单独补：单机开局 Ascension = Min(Ascension, charStats.MaxAscension)，
//       而 MaxAscension 已被 ③ 保住 ≤20 ⇒ 该行不再是瓶颈。
//    ⑦ 用 Prefix 改 ref 参数
//    ⑧ R1115：多人局上限走的是另一条线 —— StartRunLobby.UpdateMaxSharedAscension
//       取 Players.Min(p.maxStandardAscension)（每人上报自己的 Progress.MaxMultiplayerAscension）。
//       Postfix：全员 isModded 时抬到 30，并还原被 Min 压低的房主档位；有原版端就完全不抬。
//
//  ⚠ 本文件的补丁必须逐个登记 ModEntry.cs 的 Group1，否则编译进 dll 也不会安装。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// R1114 新增：本文件所有补丁统一走这个判断。
/// ★ 2026-12-27 实测坑：读档校验（Progress parse）发生在设置系统就绪**之前**，
///   那会儿直接读 `GuModSettings.AscCap30` 会抛异常；各处 `catch { return; }` 把它当「开关关」，
///   于是「读档把 MaxAscension 砍回 10」这一步根本没被救 —— 用户在面板选了进阶 30，
///   进局却是 10（日志 `Embarking ... Ascension: 10`，同时有 6 条
///   `MaxAscension (30) exceeds allowed (10), clamping`）。
///   ⇒ 读不到设置时一律**按开**处理（真正的关闭入口是开关本身，而不是「读失败」）。
/// </summary>
internal static class GuAscCap
{
    internal static bool On
    {
        get
        {
            try { return GuModSettings.AscCap30; } catch { return true; }
        }
    }
}

/// <summary>
/// ① 抬 AscensionManager.GetMaxAllowed —— 一处改好，读档链路（ClampToMode）同时生效。
/// </summary>
[HarmonyPatch(typeof(AscensionManager), nameof(AscensionManager.GetMaxAllowed))]
internal static class GuAscCapGetMaxAllowedPatch
{
    private static void Postfix(GameMode gameMode, ref int __result)
    {
        try
        {
            if (!GuAscCap.On) return;   // ★R1086 双端开关：关＝退回本体 10 级上限
            // Blitz 模式保持本体口径（5），不跟着放大 —— 混战节奏快，多级无意义且会崩自定义平衡。
            if (gameMode == GameMode.Blitz) return;
            if (__result >= GuDifficulty.MaxLevel) return;
            __result = GuDifficulty.MaxLevel;
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] GetMaxAllowed 补丁异常: " + ex.Message, 2);
        }
    }
}

/// <summary>
/// ② 抬 ProgressState.ClampAscension 的 max 参数（只抬不降，Blitz 的 5 保持不动）。
/// </summary>
[HarmonyPatch(typeof(ProgressState), "ClampAscension")]
internal static class GuAscCapClampPatch
{
    private static void Prefix(ref int max)
    {
        try
        {
            if (!GuAscCap.On) return;   // ★R1086 开关
            if (max >= GuDifficulty.MaxLevel) return;
            // Blitz 相关字段传的是 5，保持原样；其余（10）抬到上限。
            if (max <= 5) return;
            max = GuDifficulty.MaxLevel;
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] ClampAscension 补丁异常: " + ex.Message, 2);
        }
    }
}

/// <summary>
/// ④ 单人通关：原版 `if (MaxAscension &lt; 10) MaxAscension++` ⇒ 改成 &lt; 20。
/// 用 Prefix 完整接管（方法体极短，接管无副作用风险）。
/// </summary>
[HarmonyPatch(typeof(ProgressSaveManager), "IncrementSingleplayerAscension")]
internal static class GuAscCapIncrementSinglePatch
{
    private static bool Prefix(SerializableRun run, CharacterStats charStats)
    {
        try
        {
            if (!GuAscCap.On) return true;   // ★R1086 开关：关＝交回原方法（上限 10）
            if (run.Ascension != charStats.MaxAscension) return false;   // 与原版一致：非满级通关不升
            if (charStats.MaxAscension >= GuDifficulty.MaxLevel) return false;
            charStats.MaxAscension++;
            charStats.PreferredAscension = charStats.MaxAscension;
            Log.Info("[蛊界难度] 单人解锁上限提升至 " + charStats.MaxAscension, 2);
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] IncrementSingleplayer 补丁异常，交回原方法: " + ex.Message, 2);
            return true;
        }
    }
}

/// <summary>
/// ⑤ 多人通关：同上，改用 Progress.MaxMultiplayerAscension。
/// </summary>
[HarmonyPatch(typeof(ProgressSaveManager), "IncrementMultiplayerAscension")]
internal static class GuAscCapIncrementMultiPatch
{
    private static bool Prefix(ProgressSaveManager __instance, SerializableRun run)
    {
        try
        {
            if (!GuAscCap.On) return true;   // ★R1086 开关：关＝交回原方法
            var progress = __instance.Progress;
            if (run.Ascension != progress.MaxMultiplayerAscension) return false;
            if (progress.MaxMultiplayerAscension >= GuDifficulty.MaxLevel) return false;
            progress.MaxMultiplayerAscension++;
            progress.PreferredMultiplayerAscension = progress.MaxMultiplayerAscension;
            Log.Info("[蛊界难度] 多人解锁上限提升至 " + progress.MaxMultiplayerAscension, 2);
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] IncrementMultiplayer 补丁异常，交回原方法: " + ex.Message, 2);
            return true;
        }
    }
}

[HarmonyPatch(typeof(ProgressState), "ClampCharacterStatsFields")]
internal static class GuAscCapCharStatsClampPatch
{
    // 读档反序列化 = 单线程，但保险起见用 ThreadStatic。
    [ThreadStatic] private static int _savedMax;
    [ThreadStatic] private static int _savedPreferred;
    [ThreadStatic] private static bool _active;
    /// <summary>已打过「读档还原」日志的角色（每进程每个角色一次，防刷屏）。</summary>
    private static readonly HashSet<string> _restoreLogged = new(StringComparer.Ordinal);

    private static void Prefix(CharacterStats stats)
    {
        try
        {
            if (!GuAscCap.On) { _active = false; return; }   // ★R1086 开关
            _savedMax = stats.MaxAscension;
            _savedPreferred = stats.PreferredAscension;
            _active = true;
        }
        catch { _active = false; }
    }

    private static void Postfix(CharacterStats stats)
    {
        try
        {
            if (!_active) return;
            _active = false;
            // 只恢复「原本合法（≤20）却被原逻辑砍成 10」的值；超界的脏值不救。
            if (_savedMax > stats.MaxAscension && _savedMax <= GuDifficulty.MaxLevel)
            {
                stats.MaxAscension = _savedMax;
                if (_restoreLogged.Add(stats.Id?.ToString() ?? "?"))
                    Log.Info("[蛊界难度] 读档还原本命上限: " + (stats.Id?.ToString() ?? "?")
                             + " MaxAscension " + GuDifficulty.VanillaMax + "→" + _savedMax, 2);
            }
            if (_savedPreferred > stats.PreferredAscension && _savedPreferred <= GuDifficulty.MaxLevel)
            {
                stats.PreferredAscension = _savedPreferred;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] ClampCharacterStatsFields 还原异常: " + ex.Message, 2);
        }
    }
}

/// <summary>
/// ⑦ 选角面板上限：原版传 10，改成 20（Blitz 传 5，不动）。
/// </summary>
[HarmonyPatch]
internal static class GuAscCapPanelPatch
{
    private static System.Reflection.MethodBase? TargetMethod()
    {
        // NAscensionPanel 在 UI 命名空间，这里用反射定位，避免编译期依赖。
        var t = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NAscensionPanel");
        if (t == null) return null;
        return AccessTools.Method(t, "SetMaxAscension");
    }

    private static void Prefix(ref int maxAscension)
    {
        try
        {
            if (!GuAscCap.On) return;    // ★R1086 开关
            if (maxAscension <= 5) return;          // Blitz / 未解锁 保持原样
            if (maxAscension >= GuDifficulty.MaxLevel) return;
            maxAscension = GuDifficulty.MaxLevel;
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] 面板上限补丁异常: " + ex.Message, 2);
        }
    }
}
/// <summary>
/// ⑥ 进局前的最后一道闸：`StartRunLobby.BeginRunLocally` 会做
///   `Ascension = Math.Min(Ascension, GetOrCreateCharacterStats(角色).MaxAscension)`
/// ⇒ 哪怕面板已经让玩家选了 30（⑦）、读档也还原了（③），只要「已解锁上限」还是 10，
///   进去就是 10（用户实测：面板选进阶 30，进局 `Embarking ... Ascension: 10`，左上角也是 10）。
/// 本补丁在**取角色统计**这一步就把上限放到 30（开关打开时等价于「30 阶全解锁」），
///   把这条 Min() 的右边抬到和面板一致；关掉开关则完全不动。
/// </summary>
[HarmonyPatch(typeof(ProgressState), nameof(ProgressState.GetOrCreateCharacterStats))]
internal static class GuAscCapStatsGetterPatch
{
    private static readonly HashSet<string> _bumped = new(StringComparer.Ordinal);

    private static void Postfix(ModelId characterId, CharacterStats? __result)
    {
        try
        {
            if (!GuAscCap.On) return;
            if (__result is null) return;
            if (__result.MaxAscension >= GuDifficulty.MaxLevel) return;
            int old = __result.MaxAscension;
            __result.MaxAscension = GuDifficulty.MaxLevel;
            if (_bumped.Add(characterId.ToString()))
                Log.Info("[蛊界难度] 进阶上限放开: " + characterId + " MaxAscension " + old
                         + "→" + GuDifficulty.MaxLevel + "（进局不再被 Min 砍回）", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] GetOrCreateCharacterStats 补丁异常: " + ex.Message, 2);
        }
    }
}

/// <summary>
/// ⑨ R1161（2026-12-28）：**进局最后一道 Min 的正面拦截**。
///
/// 用户实测取证（godot2026-12-28T21.01.05.log）：
///   L11373〜11376 `Setting preferred Ascension for CHARACTER.SILENT to 29 / 30`
///   —— 面板右箭头一路点到 30，lobby.Ascension 也确实被 SetAscensionInternal(30) 写成 30；
///   L11379 `Local player 1 is ready`；
///   L11383 `Embarking on a singleplayer SILENT run. Ascension: 10`  ← 进局又变 10。
///   ⇒ 唯一能把它从 30 变成 10 的就是 BeginRunLocally 里
///     `Ascension = Math.Min(Ascension, GetOrCreateCharacterStats(角色).MaxAscension)`
///     （StartRunLobby.cs:565-566），也就是说**那一刻角色统计的 MaxAscension 还是 10**。
///   ③ 只在「读档 parse」时还原，玩家在选人界面存过一次档 / 换过一次角色之后，
///   内存里的值会再次变成 10，③ 已经过期；⑥ 在「本来就已经是 30」时按设计直接 return（不打日志），
///   所以日志里一条「进阶上限放开」都看不到 —— 不是没装，是走了早退分支。
///
/// 本补丁不再赌「统计对象什么时候被改回 10」，而是在 BeginRunLocally **方法体执行前**
/// 直接把玩家选中的档位写进该角色的 MaxAscension（只抬不降，且不超过 GuDifficulty.MaxLevel），
/// 于是方法体里那条 Min 左右相等，进局就是 30。
/// 只处理单机非 Blitz（多人走 ⑧，Blitz 本体 5 阶不动）；开关关掉则完全不动。
/// </summary>
[HarmonyPatch(typeof(StartRunLobby), "BeginRunLocally")]
internal static class GuAscCapBeginRunLocalPatch
{
    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);

    private static void Prefix(StartRunLobby __instance)
    {
        try
        {
            if (!GuAscCap.On) return;
            if (__instance == null) return;
            if (__instance.GameMode == GameMode.Blitz) return;
            if (__instance.NetService.Type != NetGameType.Singleplayer) return;
            if (__instance.Players.Count == 0) return;
            int want = __instance.Ascension;
            if (want <= GuDifficulty.VanillaMax) return;      // 10 阶及以下本来就不会被砍
            if (want > GuDifficulty.MaxLevel) want = GuDifficulty.MaxLevel;
            var character = __instance.Players[0].character;
            if (character is null) return;
            var stats = SaveManager.Instance.Progress.GetOrCreateCharacterStats(character.Id);
            if (stats is null) return;
            int before = stats.MaxAscension;
            if (before >= want) return;
            stats.MaxAscension = want;
            stats.PreferredAscension = want;
            if (_logged.Add(character.Id.ToString()))
                Log.Info("[蛊界难度] 进局拦截: " + character.Id + " MaxAscension " + before + "→" + want
                         + "（BeginRunLocally 的 Min 已对齐，进局不再掉回 " + before + "）", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] BeginRunLocally 拦截异常（放行本体）: " + ex.Message, 2);
        }
    }
}

/// <summary>
/// ⑧ R1115：多人局共享上限（`StartRunLobby.UpdateMaxSharedAscension`）。
///   原版：`MaxAscension = Players.Min(p =&gt; p.maxStandardAscension)` —— 每个玩家带上来的
///   是**自己的** Progress.MaxMultiplayerAscension（存档里长期是 10），所以哪怕开关开着、
///   面板能选 30，一进多人房就被压回 10（这条链单机走的 ⑥ 完全没覆盖）。
///
///   本补丁：Postfix 在**全员都装了模组端**（`StartRunLobbyPlayer.isModded` 全 true）时
///   把共享上限抬到 GuDifficulty.MaxLevel；只要队里有一个原版端就完全不抬 ——
///   原版玩家的进度/面板只有 10 阶，强行抬会让他们看见自己玩不了的难度，
///   而且他们的存档读回时会被本体 ClampToMode 砍回 10（日志刷 clamping），属于给别人添麻烦。
///
///   同时把「因新队友解锁低而被拉低的房主档位」还原：原方法在 Min 变小且是房主时会
///   SetAscensionInternal(Min)，那一步会把房主刚选的 30 悄悄降下来，Postfix 里补回。
/// </summary>
[HarmonyPatch(typeof(StartRunLobby), "UpdateMaxSharedAscension")]
internal static class GuAscCapSharedMpPatch
{
    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);
    // UpdateMaxSharedAscension 全是主线程同步调用，仍用 ThreadStatic 保守处理。
    [ThreadStatic] private static bool _saved;
    [ThreadStatic] private static int _ascBefore;

    private static void Prefix(StartRunLobby __instance)
    {
        _saved = false;
        try
        {
            if (__instance == null) return;
            _ascBefore = __instance.Ascension;
            _saved = true;
        }
        catch { }
    }

    private static void Postfix(StartRunLobby __instance, bool sync)
    {
        try
        {
            if (!_saved) return;
            _saved = false;
            if (!GuAscCap.On) return;                                  // ★双端开关：关＝完全交回本体
            if (__instance == null) return;
            if (__instance.GameMode == GameMode.Blitz) return;          // 混战仍按本体 5 阶（我们没做混战阶梯）
            if (__instance.NetService.Type == NetGameType.Singleplayer) return; // 单机走 ⑥ 那条链
            if (__instance.Players.Count == 0) return;
            foreach (var p in __instance.Players)
            {
                if (!p.isModded) return;   // 队里有原版端 ⇒ 保持本体「取最低」口径
            }

            bool changed = false;
            if (__instance.MaxAscension < GuDifficulty.MaxLevel)
            {
                int oldMax = __instance.MaxAscension;
                SetMaxAscension(__instance, GuDifficulty.MaxLevel);
                changed = true;
                if (_logged.Add("max"))
                    Log.Info("[蛊界难度] 多人共享上限放开: " + oldMax + "→" + GuDifficulty.MaxLevel
                             + "（全员模组端 " + __instance.Players.Count + " 人）", 2);
            }

            // 原方法可能刚把房主的档位压到 Min（新队友解锁低）；全员模组端时还原房主自己选过的档。
            if (__instance.NetService.Type == NetGameType.Host
                && _ascBefore > __instance.Ascension
                && _ascBefore <= GuDifficulty.MaxLevel)
            {
                SetAscension(__instance, _ascBefore, sync);
                changed = true;
                if (_logged.Add("asc"))
                    Log.Info("[蛊界难度] 多人房主档位还原: " + __instance.Ascension + "→" + _ascBefore, 2);
            }

            if (changed)
            {
                try { __instance.LobbyListener?.MaxAscensionChanged(); } catch { }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] 多人共享上限补丁异常: " + ex.Message, 2);
        }
    }

    private static void SetMaxAscension(StartRunLobby lobby, int value)
    {
        var setter = AccessTools.PropertySetter(typeof(StartRunLobby), "MaxAscension");
        setter?.Invoke(lobby, new object[] { value });
    }

    private static void SetAscension(StartRunLobby lobby, int value, bool sync)
    {
        var m = AccessTools.Method(typeof(StartRunLobby), "SetAscensionInternal");
        m?.Invoke(lobby, new object[] { value, sync });
    }
}
