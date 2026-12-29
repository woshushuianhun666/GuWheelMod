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
            int old = __result;
            __result = GuDifficulty.MaxLevel;
            if (_logged.Add(gameMode.ToString()))
                Log.Info("[蛊界难度] GetMaxAllowed 补丁已生效: " + gameMode + " " + old + "→" + __result, 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] GetMaxAllowed 补丁异常: " + ex.Message, 2);
        }
    }

    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);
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
    /// <summary>已打过一次「读档放过 30」日志的角色（每进程每角色一次，防刷屏）。</summary>
    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);
    private static bool _selfCheck;

    /// <summary>
    /// R1211（2026-12-29）改法：**照赛尔号 mod 的做法整体接管**（`return false` 跳过原方法），
    /// 不再「存原值 → 跑原方法 → 写回」。
    /// 旧写回法的两个实证毛病：
    ///  ① 每次启动照样刷一屏 `MaxAscension (30) exceeds allowed (10), clamping`（用户日志 L 有多条），
    ///     玩家看到就等于「进阶又被砍回 10」；
    ///  ② 与 GuAscKeepClampPatch 两个补丁叠在同一个方法上（都是 Prefix 存值 + Postfix 写回），
    ///     执行顺序一变就互相抵消 —— R1201 装了却「读档校验已放过」只出现 4 次、其余 35 条依旧 clamping。
    /// 现在只留一条路：自己按 0~MaxLevel(30) 夹一遍，然后把原方法整段跳过。原方法里的其它字段
    /// 合法性校验逐条照抄（负数归零），只有 10 换成 30 —— 与赛尔号 mod ClampCharacterStatsFieldsPatch 同构。
    /// </summary>
    private static bool Prefix(CharacterStats stats)
    {
        try
        {
            if (!GuAscCap.On) return true;      // 开关关＝完全交回本体（上限 10）
            if (stats is null) return true;

            ClampModeStats(stats.StandardStats);
            ClampModeStats(stats.StandardStatsMultiplayer);
            ClampModeStats(stats.BlitzStats);
            ClampModeStats(stats.BlitzStatsMultiplayer);
            ClampModeStats(stats.DreadStats);
            ClampModeStats(stats.DreadStatsMultiplayer);

            if (stats.BestSingleplayerDreadWinStreakThisVersion < 0) stats.BestSingleplayerDreadWinStreakThisVersion = 0;
            if (stats.BestSingleplayerDreadWinStreakOldVersion < 0) stats.BestSingleplayerDreadWinStreakOldVersion = 0;
            if (stats.CurrentSingleplayerDreadWinStreak < 0) stats.CurrentSingleplayerDreadWinStreak = 0;
            if (stats.BestMultiplayerDreadWinStreakThisVersion < 0) stats.BestMultiplayerDreadWinStreakThisVersion = 0;
            if (stats.BestMultiplayerDreadWinStreakOldVersion < 0) stats.BestMultiplayerDreadWinStreakOldVersion = 0;
            if (stats.CurrentMultiplayerDreadWinStreak < 0) stats.CurrentMultiplayerDreadWinStreak = 0;
            if (stats.Playtime < 0) stats.Playtime = 0L;

            int before = stats.MaxAscension;
            if (stats.MaxAscension < 0) stats.MaxAscension = 0;
            if (stats.MaxAscension > GuDifficulty.MaxLevel) stats.MaxAscension = GuDifficulty.MaxLevel;
            if (stats.PreferredAscension < 0) stats.PreferredAscension = 0;
            if (stats.PreferredAscension > GuDifficulty.MaxLevel) stats.PreferredAscension = GuDifficulty.MaxLevel;
            if (stats.HighestAscensionWon < 0) stats.HighestAscensionWon = 0;
            if (stats.HighestAscensionWon > GuDifficulty.MaxLevel) stats.HighestAscensionWon = GuDifficulty.MaxLevel;

            string id = stats.Id?.ToString() ?? "?";
            if (!_selfCheck)
            {
                _selfCheck = true;
                Log.Info("[蛊界难度] 读档放开补丁已生效（整体接管 ClampCharacterStatsFields，上限 "
                         + GuDifficulty.MaxLevel + "）", 2);
            }
            if (before > GuDifficulty.VanillaMax && _logged.Add(id))
                Log.Info("[蛊界难度] 读档放过进阶上限: " + id + " Max=" + stats.MaxAscension
                         + " / Preferred=" + stats.PreferredAscension, 2);
            return false;   // 原方法整段跳过
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] ClampCharacterStatsFields 接管异常，交回原方法: " + ex.Message, 2);
            return true;
        }
    }

    private static void ClampModeStats(MegaCrit.Sts2.Core.Saves.CharacterModeStats stats)
    {
        if (stats.FastestWinTime < -1) stats.FastestWinTime = -1L;
        if (stats.TotalWins < 0) stats.TotalWins = 0;
        if (stats.TotalLosses < 0) stats.TotalLosses = 0;
        if (stats.BestWinStreak < 0) stats.BestWinStreak = 0L;
        if (stats.CurrentWinStreak < 0) stats.CurrentWinStreak = 0L;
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
            int old = maxAscension;
            maxAscension = GuDifficulty.MaxLevel;
            if (_logged.Add("panel"))
                Log.Info("[蛊界难度] 选角面板上限补丁已生效: " + old + "→" + maxAscension, 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] 面板上限补丁异常: " + ex.Message, 2);
        }
    }

    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);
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
            if (__instance.GameMode == GameMode.Dread) return;   // Dread 本体写死 10，暂不碰
            if (__instance.NetService.Type != NetGameType.Singleplayer) return;
            if (__instance.Players.Count == 0) return;
            var character = __instance.Players[0].character;
            if (character is null) return;
            var stats = SaveManager.Instance.Progress.GetOrCreateCharacterStats(character.Id);
            if (stats is null) return;

            string key = character.Id.ToString();
            int pick = GuAscPick.Get(key);
            int lobbyAscBefore = __instance.Ascension;
            int lobbyMaxBefore = __instance.MaxAscension;
            int statMaxBefore = stats.MaxAscension;
            int statPrefBefore = stats.PreferredAscension;

            // ① 上限：一律抬到 MaxLevel(30)。2026-12-29 21:27 日志实证：面板 Max ascension changed to 30，
            //   但本方法体跑完 __instance.MaxAscension 仍是 10、stats.MaxAscension 也是 10 —— 说明
            //   「角色统计的上限」在某处被按 10 重算过；这里不再赌它，进局前无条件抬一次。
            if (stats.MaxAscension < GuDifficulty.MaxLevel) stats.MaxAscension = GuDifficulty.MaxLevel;
            try
            {
                var maxSetter = AccessTools.PropertySetter(typeof(StartRunLobby), "MaxAscension");
                maxSetter?.Invoke(__instance, new object[] { GuDifficulty.MaxLevel });
            }
            catch (Exception exMax)
            {
                Log.Warn("[蛊界难度] 进局抬大厅上限失败: " + exMax.Message, 2);
            }

            // ② 档位：用户在选角界面点过的值（GuAscPick 记录）优先，且不低于大厅当前值。
            //   本体 BeginRunForAllPlayers → UpdatePreferredAscension 会把 preferred 写回当前 Asc，
            //   所以「点了 30 → 换角色 → 换回来」时档位会被 10 覆盖；这里在进局前补回。
            int want = Math.Max(pick, lobbyAscBefore);
            if (want > GuDifficulty.MaxLevel) want = GuDifficulty.MaxLevel;
            if (want > __instance.Ascension)
            {
                try
                {
                    var setter = AccessTools.Method(typeof(StartRunLobby), "SetAscensionInternal");
                    setter?.Invoke(__instance, new object[] { want, false });
                }
                catch (Exception exAsc)
                {
                    Log.Warn("[蛊界难度] 进局补档位失败: " + exAsc.Message, 2);
                }
            }
            if (stats.PreferredAscension < want) stats.PreferredAscension = want;

            Log.Info("[蛊界难度] 进局强排: " + character.Id
                     + " 大厅Asc " + lobbyAscBefore + "→" + __instance.Ascension
                     + " / 大厅Max " + lobbyMaxBefore + "→" + __instance.MaxAscension
                     + " / stats.Max " + statMaxBefore + "→" + stats.MaxAscension
                     + " / stats.Pref " + statPrefBefore + "→" + stats.PreferredAscension
                     + " / 记忆档位=" + pick, 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] BeginRunLocally 拦截异常（放行本体）: " + ex.Message, 2);
        }
    }

    /// <summary>
    /// R1211：本体跑完 BeginRunLocally 后，把「最终写进 run 的档位」打出来 —— 这一行就是
    /// 「选 30 进局却是 10」的终审证据。若 Ascension 仍 &lt; 玩家所选，说明还有别的闸没排掉。
    /// </summary>
    private static void Postfix(StartRunLobby __instance)
    {
        try
        {
            if (__instance == null) return;
            Log.Info("[蛊界难度] 进局终值: 模式=" + __instance.GameMode
                     + " Ascension=" + __instance.Ascension
                     + " MaxAscension=" + __instance.MaxAscension
                     + " 玩家数=" + __instance.Players.Count, 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] 进局终值日志异常: " + ex.Message, 2);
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

/// <summary>
/// ⑩ R1211（2026-12-29）：**选角后大厅档位取证 + 补齐**。
///
/// 本体 `StartRunLobby.SetSingleplayerAscensionAfterCharacterChanged(charId)` 是「玩家选完角色 →
/// 面板与大厅拿到档位」的唯一入口，本体自己会打
///   `{charId} ascension set to preferred: {Ascension}`
/// 用户日志里这一行从来没出现过，说明要么没走到这个方法，要么本体的 Info 被日志级别过滤掉。
/// 本补丁在它跑完之后把三个真实数字打出来（本体口径不可见 ⇒ 我们自己造证据）：
///   lobby.MaxAscension / lobby.Ascension / 该角色 stats.MaxAscension / PreferredAscension
/// 并在「存档里明明 30、大厅却被压到 10」时把大厅补回 30（只抬不降，且不超过 MaxLevel），
/// 免得玩家每次都要重开一把才知道到底哪一格被砍。
/// 单机非 Blitz 限定；开关关掉完全不动。
/// </summary>
[HarmonyPatch(typeof(StartRunLobby), "SetSingleplayerAscensionAfterCharacterChanged")]
internal static class GuAscCapSelectDiagnosePatch
{
    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);

    private static void Postfix(StartRunLobby __instance, ModelId characterId)
    {
        try
        {
            if (!GuAscCap.On) return;
            if (__instance == null) return;
            if (__instance.GameMode == GameMode.Blitz || __instance.GameMode == GameMode.Dread) return;
            if (__instance.NetService.Type != NetGameType.Singleplayer) return;

            var stats = SaveManager.Instance.Progress.GetOrCreateCharacterStats(characterId);
            int sMax = stats?.MaxAscension ?? -1;
            int sPref = stats?.PreferredAscension ?? -1;
            int pick = GuAscPick.Get(characterId.ToString());   // 用户在界面点过的最新手选档位

            bool fixedIt = false;
            // 目标档位：用户点过的值优先（>0 才算点过），否则用存档 preferred；都不能超过上限
            int baseWant = pick > 0 ? pick : sPref;
            int cap = Math.Max(sMax, __instance.MaxAscension);
            if (cap <= 0) cap = GuDifficulty.MaxLevel;
            int want = Math.Min(Math.Max(baseWant, 0), Math.Min(cap, GuDifficulty.MaxLevel));

            if (sMax >= GuDifficulty.VanillaMax && __instance.MaxAscension < sMax)
            {
                var setter = AccessTools.PropertySetter(typeof(StartRunLobby), "MaxAscension");
                setter?.Invoke(__instance, new object[] { sMax });
                fixedIt = true;
            }
            if (want > __instance.Ascension && want <= GuDifficulty.MaxLevel)
            {
                var m = AccessTools.Method(typeof(StartRunLobby), "SetAscensionInternal");
                m?.Invoke(__instance, new object[] { want, true });
                fixedIt = true;
            }

            if (_logged.Add(characterId + (fixedIt ? "#fix" : "")))
                Log.Info("[蛊界难度] 选角后档位: " + characterId
                         + " lobby.Max=" + __instance.MaxAscension
                         + " lobby.Asc=" + __instance.Ascension
                         + " stats.Max=" + sMax + " stats.Pref=" + sPref
                         + " 记忆档位=" + pick
                         + (fixedIt ? "  → 已补回" : ""), 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] 选角后档位取证异常: " + ex.Message, 2);
        }
    }
}

/// <summary>
/// ⑪ R1213（2026-12-29 21:34）：**用户手选档位记忆（按角色）**。
///
/// 为什么要记：本体 `StartRunLobby.SetAscensionInternal(asc, sync=true)` 每次都会调
/// `UpdatePreferredAscension()`，把 preferred 直接写成「当前大厅档位」；而
/// ① 换角色（`SetSingleplayerAscensionAfterCharacterChanged`）会把大厅档位换成新角色的 preferred；
/// ② `BeginRunForAllPlayers` 开场前又调一次 `UpdatePreferredAscension()`。
/// ⇒ 「点满 30 → 去看了别的角色 → 换回来 / 直接开始」这条最自然的路，30 会被 10 覆盖掉，
///   用户看到的就是「面板明明能到 30，进局还是 10」（21:27 日志 L11054 点过 30、L11131 仍是 10）。
/// 这里只做一件事：把玩家**在界面里真正点过**的那个值按角色记下来（内存级、进程内有效），
/// 换角色与进局前用它把档位补回来。不做持久化 —— 存档里的 preferred 仍是本体的口径。
/// </summary>
internal static class GuAscPick
{
    private static readonly Dictionary<string, int> Picks = new(StringComparer.Ordinal);

    internal static void Record(string? key, int value)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (value < 0) return;
        if (value > GuDifficulty.MaxLevel) value = GuDifficulty.MaxLevel;
        Picks[key!] = value;
    }

    internal static int Get(string? key)
    {
        if (string.IsNullOrEmpty(key)) return 0;
        int v;
        return Picks.TryGetValue(key!, out v) ? v : 0;
    }
}

/// <summary>
/// ⑪-1 记录：`StartRunLobby.SyncAscensionChange(int)` 是选角界面改档位的**唯一入口**
/// （本体里它只被 UI 调用；内部走 SetAscensionInternal）。Postfix 记下用户这次点的值。
/// </summary>
[HarmonyPatch(typeof(StartRunLobby), "SyncAscensionChange")]
internal static class GuAscCapSyncAscensionRecordPatch
{
    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);

    private static void Postfix(StartRunLobby __instance, int ascension)
    {
        try
        {
            if (!GuAscCap.On) return;
            if (__instance == null) return;
            if (__instance.GameMode == GameMode.Blitz || __instance.GameMode == GameMode.Dread) return;
            if (__instance.NetService.Type != NetGameType.Singleplayer) return;
            if (__instance.Players.Count == 0) return;
            var character = __instance.Players[0].character;
            if (character is null) return;

            string key = character.Id.ToString();
            GuAscPick.Record(key, ascension);
            if (_logged.Add(key + "=" + ascension))
                Log.Info("[蛊界难度] 记忆用户档位: " + key + " = " + ascension, 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] 档位记录异常: " + ex.Message, 2);
        }
    }
}

/// <summary>
/// ⑪-2 守卫：`UpdatePreferredAscension()` 会把 preferred 覆盖成「当前大厅档位」。
/// Prefix 里先按记忆档位把大厅档位补回去，本体再写 preferred 时写的才是玩家真要的值。
/// 只在「记忆值 > 当前大厅档位且不超过当前上限」时抬，绝不降 —— 玩家自己点小仍然是玩家自己的选择。
/// 注意：这里用 `SetAscensionInternal(..., sync:false)`，它不会再回调 UpdatePreferredAscension，无递归。
/// </summary>
[HarmonyPatch(typeof(StartRunLobby), "UpdatePreferredAscension")]
internal static class GuAscCapPreferredGuardPatch
{
    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);

    private static void Prefix(StartRunLobby __instance)
    {
        try
        {
            if (!GuAscCap.On) return;
            if (__instance == null) return;
            if (__instance.GameMode == GameMode.Blitz || __instance.GameMode == GameMode.Dread) return;
            if (__instance.NetService.Type != NetGameType.Singleplayer) return;
            if (__instance.Players.Count == 0) return;
            var character = __instance.Players[0].character;
            if (character is null) return;

            string key = character.Id.ToString();
            int pick = GuAscPick.Get(key);
            if (pick <= 0) return;
            if (pick <= __instance.Ascension) return;                       // 已是玩家要的档位
            if (__instance.MaxAscension < pick) return;                     // 上限不够就不硬塞
            if (pick > GuDifficulty.MaxLevel) pick = GuDifficulty.MaxLevel;

            var m = AccessTools.Method(typeof(StartRunLobby), "SetAscensionInternal");
            m?.Invoke(__instance, new object[] { pick, false });
            if (_logged.Add(key + "=" + pick))
                Log.Info("[蛊界难度] 写 preferred 前补回档位: " + key + " → " + pick, 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界难度] preferred 守卫异常: " + ex.Message, 2);
        }
    }
}
