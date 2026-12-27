// 道痕·劲大「战斗内膨胀回滚」（2026-12-18 用户指令原文）：
//   「1\ 因为劲大的这个翻倍道痕战斗结束再给他减掉就可以了」
//   「到上限了就不再执行了就可以」
//
// 【为什么必须连"给玩家一半"一起减，而不只是翻倍】
//   2026-12-18 账本实测 律道 1,258,291,212 = 600 + 600×(2^21−1) = 600×2^21，
//   正好等于「底子 600 + 21 个回合各收到尊者道痕的一半」的累加（多出的 12 = 6 张律道卡 ×2）。
//   也就是说玩家账本的暴涨**不是玩家自己被翻倍**（全工程只有 JinDaPower:214 写 Book 翻倍，
//   那是"玩家持有劲大"的分支，本局没走），而是每回合从指数增长的尊者身上分走一半
//   （GuDaoHenJinDaPower.GrantPlayersDaoHen → GuDaoHen.AddMaxSchool）。
//   两者同属「劲大在战斗里长出来的道痕」，一并记账、一并减回。
//
// 【只减自己加的那部分】
//   逐道记账（道 → 本场劲大一共加了多少），战斗结束只把这份减掉；
//   玩家本场靠牌 / 遗物 / 渡劫正常拿到的道痕一分不动。
//   减法带 0 下限：绝不出现负数（负数会让 Max 判回「普通」、100% 减伤丢失，比暴涨更致命）。
//
// 【为什么挂 Hook.AfterCombatEnd】
//   与 GuEconomyPatch.cs:190 / GuFuheBoard.cs:533 同一挂载体，全工程既有先例；
//   ⚠ 补丁类必须登记进 ModEntry.Group1，否则 dll 里躺着也一次不装（第38/51轮事故同型）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Hooks;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 劲大在战斗内长出来的道痕账（逐道），战斗结束时原额减回。
/// </summary>
internal static class GuDaoHenJinDaRevert
{
    private static readonly Dictionary<string, int> _added = new(StringComparer.Ordinal);

    /// <summary>当前"最多那道"（与 GuDaoHen.AddMaxSchool 的选择口径完全一致，选之前算）。</summary>
    internal static string MaxSchoolNow()
        => GuDaoHen.Book.Count == 0
            ? "律道"
            : GuDaoHen.Book.OrderByDescending(kv => kv.Value).First().Key;

    /// <summary>记一笔：劲大给某道加了 n 点。</summary>
    internal static void Record(string school, int n)
    {
        if (n <= 0 || string.IsNullOrEmpty(school)) return;
        _added.TryGetValue(school, out int cur);
        _added[school] = cur + n;
    }

    /// <summary>本场劲大还没减回去的累计量（诊断用）。</summary>
    internal static int PendingTotal => _added.Values.Sum();

    /// <summary>
    /// 把劲大在战斗内加的道痕原额减掉。可重复调用（第二次无事发生）。
    /// 只动 _added 里记过的道，逐道带 0 下限。
    /// </summary>
    internal static void Revert(string reason)
    {
        if (_added.Count == 0) return;
        try
        {
            int removed = 0;
            var parts = new List<string>();
            foreach (var kv in _added.ToList())
            {
                int cur = GuDaoHen.Of(kv.Key);
                int cut = kv.Value < cur ? kv.Value : cur;   // 0 下限：绝不扣成负数
                if (cut <= 0) continue;
                GuDaoHen.Book[kv.Key] = cur - cut;
                removed += cut;
                parts.Add(kv.Key + " −" + cut);
            }
            _added.Clear();

            GuDaoHenPower.Sync(GuDaoHen.Total);
            GuEconomy.Save();
            GuEconomy.Notify();

            GD.Print("[蛊界劲大·回滚] " + reason + "：战斗内膨胀减回 " + removed
                + "（" + string.Join("，", parts) + "），现总量 " + GuDaoHen.Total);
        }
        catch (Exception e)
        {
            _added.Clear();
            GD.PrintErr("[蛊界劲大·回滚] 失败: " + e.Message);
        }
    }
}

/// <summary>战斗结束：把劲大在战斗内长出来的道痕减回。</summary>
[HarmonyLib.HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
internal static class GuDaoHenJinDaRevertPatch
{
    private static void Postfix(MegaCrit.Sts2.Core.Combat.ICombatState? combatState)
    {
        GuDaoHenJinDaRevert.Revert("战斗结束");
    }
}