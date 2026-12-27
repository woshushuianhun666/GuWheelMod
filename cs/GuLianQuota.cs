// R197c（2026-12-16）炼蛊「每次进炉限一次」配额表。
//
// ★用户原话（两轮合并后的最终口径）：
//   「这逆/升/平/残/炼己改成不是无限炼化的，每次每个只能炼化一次次数」
//   「每次进入火堆/福地，合练也一样这五个各能用一次，离开后重置，不消耗原本休息锻造的次数」
//   ⇒ 六法每种每次进炉只能用一次；合炼也受限；炼己两条按钮（换／弃）共用「炼己」一份配额；
//   ⇒ 离开火堆／离开福地即重置；**不碰本体火堆的休息/锻造次数**（OnSelect 仍 return false，
//      见 GuLianRestSiteOption，那是另一套官方账 RestSiteChoices，我方这套是独立侧账）。
//
// ★为什么"消耗"由 GuLianSystem 内部标记、而不是面板按下按钮就扣：
//   六法里有大量「未选择卡牌，作罢」「同流派寻不出蛊，原牌未动」的空转分支。
//   玩家点开又取消，不应该烧掉这一次 ⇒ 只有真正改动了牌组/遗物分支才 MarkUsed。
//
// ★重置挂点（两处，见 GuLianQuotaResetPatch 与 GuFuDiPanel 构造函数）：
//   · 火堆：NRestSiteRoom._Ready Postfix（每次进火堆房间跑一次；UpdateRestSiteOptions 不能用，
//     它在同一场火堆里会被反复调，一炼完就被洗回去）。
//   · 福地：GuFuDiPanel 构造函数（面板每次新建都跑，两条打开路径都覆盖）。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuLianQuota
{
    internal const string He = "he";       // 合炼
    internal const string Ni = "ni";       // 逆炼
    internal const string Sheng = "sheng"; // 升炼
    internal const string Ping = "ping";   // 平炼
    internal const string Can = "can";     // 残炼
    internal const string Nk = "nk";       // 附魔炼（R518：定向淬「附魔·」16 种之一）
    internal const string Ji = "ji";       // 炼己（换／弃 共用）

    /// <summary>本次进炉已用掉的方法。进程级静态 ⇒ 不做持久化：存读档后按新一次进炉算，可接受。</summary>
    private static readonly HashSet<string> Used = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>进新火堆／新开福地：清空配额。</summary>
    internal static void Reset()
    {
        int had = Used.Count;
        Used.Clear();
        if (had > 0) GD.Print("[炼蛊·次] 六法次数已重置（进入新的火堆／福地，回收 " + had + " 项）");
        // 面板可能被 Toggle 复用（不是每次都新建），这里一律刷一次，防止按钮还挂着「已用」
        try { GuLianPanel.RefreshQuotaUi(); } catch { }
    }

    /// <summary>还能不能用。</summary>
    internal static bool Available(string key)
    {
        return !string.IsNullOrEmpty(key) && !Used.Contains(key);
    }

    /// <summary>真正炼成了才标记，并顺手刷面板上的「已用」灰态。</summary>
    internal static void MarkUsed(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (Used.Add(key))
        {
            GD.Print("[炼蛊·次] 「" + NameOf(key) + "」本次已用掉，离炉后可再用");
            try { GuLianPanel.RefreshQuotaUi(); } catch { }
        }
    }

    /// <summary>按钮上那句状态说明。</summary>
    internal static string StatusOf(string key)
    {
        return Available(key) ? "本次可用" : "已用·离炉后可再用";
    }

    private static string NameOf(string key) => key switch
    {
        He => "合炼", Ni => "逆炼", Sheng => "升炼",
        Ping => "平炼", Can => "残炼", Ji => "炼己",
        _ => key,
    };
}
