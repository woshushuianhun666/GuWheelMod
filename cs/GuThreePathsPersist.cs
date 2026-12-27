// ─────────────────────────────────────────────────────────────────────────────
//  蛊界·三元问道 · 跨进程存续（R1011 / 2026-12-26）
//
// ── 要解决什么 ──
//  GuThreePathsState 全是静态字段、不写存档。同进程内存档读档没事（字段还在内存里），
//  但**退出游戏再读档**时静态字段回到默认值 ⇒
//    · AddPointUnlocked=false  → 本心岔「加点」入口直接消失；
//    · LayerOverride=0         → 人意岔的尊者四重守护 9 层削弱失效；
//    · FiredThisRun=false      → 三元事件可被再触发一次；
//    · TotalTianYi/RenYi/Cards → 成尊进度归零。
//
// ── 为什么不用「写进 SerializableRun」──
//  本体 SerializableRun 留给模组的两个扩展槽都是**硬编码字段**，没有通用键值槽：
//    SerializableExtraRunFields    = StartedWithNeow / TestSubjectKills / FreedRepy / UsedDebugCommand
//    SerializableExtraPlayerFields = CardShopRemovalsUsed / WongoPoints / CccomboBadgeUnlocked /
//                                    DamageDealt / DebuffsApplied / IsPlayingRotatingCharacter
//  要加字段就得改本体 dll，跟版本升级硬冲突 ⇒ 不走。
//
// ── 为什么不用「从遗物反推」──
//  天意 GuTianYiRelic / 人意 GuRenYiShiRelic 确实只由三元事件发放（R936 已从初始清单摘掉），
//  可以反推那两岔；但「人定胜天」GuRenDingShengTianRelic 仍按
//  GuModSettings.RenDingGrantedTo 默认发放（rending_all_chars 默认 true）⇒ 开局就有，
//  不能当本心岔的凭证。故三岔统一走独立账本，同一套判据。
//
// ── 落盘口径 ──
//  文件：user://guwheel_sanyuan.json
//        （与 GuAtomSnapshot / GuCampfire / GuBenchSettings 同一套写法）
//  门闸：schema 版本 + runSeed 必须与本局一致；不一致＝别的局/旧文件 ⇒ 当没读到，状态清零，
//        避免上一局「人意 9 层」串到新局。
//  不存：AddPointUsedThisCombat / SnapshotTaken / Snap* —— 全是「本场战斗内」的临时态，
//        读档后本就该是干净的。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>三元问道 run 级账本的落盘 / 还原。</summary>
internal static class GuThreePathsPersist
{
    private const int SchemaVersion = 1;

    /// <summary>
    /// 每局一个账本文件（按 seed 派生），多存档槽互不覆盖。
    /// 单文件方案实测有坑：玩家开第二局（别的 seed）一进房间就会把上一局的账本盖掉，
    /// 回头再读上一局的档就变成「无账本 → 清零」。
    /// </summary>
    private static string PathFor(string runSeed)
    {
        // FNV-1a 32 位：跨进程稳定。不能用 string.GetHashCode() —— .NET Core 会加随机盐，
        // 同一个 seed 每次启动算出不同的值，账本就永远读不回来。
        uint h = 2166136261u;
        foreach (char c in runSeed) { h ^= c; h *= 16777619u; }
        return "user://guwheel_sanyuan_" + h.ToString("x8") + ".json";
    }

    /// <summary>把当前静态账本写盘。why 只用于日志（选完岔／战斗结束／进节点…）。</summary>
    internal static void Save(string? runSeed, string why = "")
    {
        if (string.IsNullOrEmpty(runSeed)) return;
        try
        {
            var root = new Godot.Collections.Dictionary
            {
                ["schema"] = SchemaVersion,
                ["runSeed"] = runSeed,
                ["oath"] = (int)GuThreePathsState.Oath,
                ["fired"] = GuThreePathsState.FiredThisRun,
                ["addPointUnlocked"] = GuThreePathsState.AddPointUnlocked,
                ["layerOverride"] = GuZunzheGuard.LayerOverride,
                ["tianyi"] = GuThreePathsState.TotalTianYi,
                ["renyi"] = GuThreePathsState.TotalRenYi,
                ["cards"] = GuThreePathsState.CardsPlayed,
                ["selfPick"] = GuThreePathsState.SelfPick,
                ["chengzunGranted"] = GuThreePathsState.ChengZunGranted,
                ["savedAtUnix"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
            using var f = FileAccess.Open(PathFor(runSeed), FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(root));
            GD.Print("[蛊界三元] 账本已存盘（" + (why.Length == 0 ? "手动" : why) + "）：誓约 "
                     + GuThreePathsState.Oath + " / 加点解锁 " + GuThreePathsState.AddPointUnlocked
                     + " / 守护覆盖 " + GuZunzheGuard.LayerOverride
                     + " / 天意 " + GuThreePathsState.TotalTianYi
                     + " / 人意 " + GuThreePathsState.TotalRenYi
                     + " / 牌数 " + GuThreePathsState.CardsPlayed);
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 账本存盘失败: " + e.Message); }
    }

    /// <summary>按本局 seed 还原账本；返回 false＝没有可用账本（调用方负责清零）。</summary>
    internal static bool LoadFromDisk(string? runSeed)
    {
        if (string.IsNullOrEmpty(runSeed)) return false;
        try
        {
            string path = PathFor(runSeed);
            if (!FileAccess.FileExists(path)) return false;
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (f is null) return false;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return false;
            var d = parsed.AsGodotDictionary();

            if (!d.ContainsKey("schema") || (int)d["schema"] != SchemaVersion) return false;
            if (!d.ContainsKey("runSeed") || (string?)d["runSeed"] != runSeed) return false;

            GuThreePathsState.Oath = (GuOath)(int)d["oath"];
            GuThreePathsState.FiredThisRun = (bool)d["fired"];
            GuThreePathsState.AddPointUnlocked = (bool)d["addPointUnlocked"];
            GuZunzheGuard.LayerOverride = (int)d["layerOverride"];
            GuThreePathsState.TotalTianYi = (int)d["tianyi"];
            GuThreePathsState.TotalRenYi = (int)d["renyi"];
            GuThreePathsState.CardsPlayed = (int)d["cards"];
            GuThreePathsState.SelfPick = (int)d["selfPick"];
            GuThreePathsState.ChengZunGranted = (int)d["chengzunGranted"];

            // 战斗内临时态一律不还原：读档后从干净态重新计。
            GuThreePathsState.AddPointUsedThisCombat = false;
            GuThreePathsState.SnapshotTaken = false;
            GuThreePathsState.SnapMaxHp = GuThreePathsState.SnapCurHp = 0;
            GuThreePathsState.SnapStrength = GuThreePathsState.SnapDex = GuThreePathsState.SnapFocus = 0;
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界三元] 账本读盘失败（按无账本处理）: " + e.Message);
            return false;
        }
    }

    /// <summary>给调用方省一次判空：从玩家拿本局 seed。</summary>
    internal static string SeedOf(Player? player)
    {
        try { return player?.RunState?.Rng?.StringSeed ?? ""; }
        catch { return ""; }
    }

    /// <summary>从 RunState 拿本局 seed。</summary>
    internal static string SeedOf(IRunState? runState)
    {
        try { return runState?.Rng?.StringSeed ?? ""; }
        catch { return ""; }
    }
}

/// <summary>
/// 读档还原：与 GuAtomLoadRunPatch 同一落点（RunManager.SetUpSavedSingleplayer）。
/// 读档不经 NGame.StartNewSingleplayerRun，所以不会走 GuThreePathsResetPatch，
/// 这里必须自己判「文件里的 seed 是不是本局」。
/// </summary>
[HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpSavedSingleplayer))]
public static class GuThreePathsLoadPatch
{
    [HarmonyPostfix]
    private static void AfterLoadRun(RunManager __instance)
    {
        try
        {
            if (__instance is null || !__instance.IsInProgress) return;
            var state = __instance.DebugOnlyGetState();
            string seed = GuThreePathsPersist.SeedOf(state);
            if (seed.Length == 0) return;

            if (GuThreePathsPersist.LoadFromDisk(seed))
            {
                GD.Print("[蛊界三元] 读档还原：誓约 " + GuThreePathsState.Oath
                         + " / 加点解锁 " + GuThreePathsState.AddPointUnlocked
                         + " / 守护覆盖 " + GuZunzheGuard.LayerOverride
                         + " / 天意 " + GuThreePathsState.TotalTianYi
                         + " / 人意 " + GuThreePathsState.TotalRenYi
                         + " / 牌数 " + GuThreePathsState.CardsPlayed);
            }
            else
            {
                // 同 seed 无账本 / 账本属于别的局 ⇒ 清零，防止上一局余留串味。
                GuThreePathsState.ResetForNewRun();
                GD.Print("[蛊界三元] 读档：本局无账本（seed " + seed + "）→ 状态清零");
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界三元] 读档还原失败: " + e.Message); }
    }
}