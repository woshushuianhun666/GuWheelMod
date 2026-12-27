// GuSeerPowerLoc.cs —— 把外部模组被挂上来的 Power 显示名统一改成「道痕·改造·N」
//
// 为什么这样做：这些常驻/招式增益真跑到的是外部模组自己的 Power 类（类名是反射键，不能改），
// 它的中文标题/描述来自外部模组的 powers 本地化表 —— 玩家悬停会看到外部文案（其中 6 条含
// 「赛尔牌 / 赛尔豆 / 皮皮」这类词）。本文件用运行时 LocTable.MergeWith 覆盖成中性名，
// 不动 pck、不改类名、不影响效果。
//
// 键规律（实测 seer/localization/zhs/powers.json）：
//   外部 Power  → SEER_POWER_<SLUG(类名)>.title
//   本体 Power  → <SLUG(类名)>.title          ← 这些不碰（本体已有正当中文名）
// 为兼容起见两套键都写一遍（多写的键没人读，无副作用）。
//
// 编号来自 GuSeerPowerAlias.g.cs：道痕·改造·1 = Names[0]，以此类推。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Localization;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSeerPowerLoc
{
    private const string Tag = "[道痕改造] ";
    private const string ProbeKey = "SEER_POWER_SEER_SOUL_BURNING_BEAST_POWER.title";
    private const string ProbeWant = "道痕·改造";       // 覆盖值的固定前缀

    /// <summary>统一描述：只讲"这是什么"，不透露来源模组，也不夹带别家术语。</summary>
    private const string Desc = "仙道改造留下的痕迹，会按原有机制自行运转，强度看层数。";

    /// <summary>别名表覆盖不到、但引擎确实会去查的三条（日志 GetRawText not found 实测）。</summary>
    private static readonly Dictionary<string, string> ExtraTitles = new()
    {
        ["SEER_EVIL_KEYWORD_POWER"] = "道痕·邪祟",
        ["SEER_RANTE_POWER"] = "道痕·战意",
        ["SEER_RECALL_POTION_POWER"] = "道痕·归返",
    };

    private static bool _done;
    private static bool _polling;

    /// <summary>可重复调用；以「探针读回」为完成判据，LocManager 未就绪时排队后台轮询。</summary>
    internal static void EnsureInjected()
    {
        try
        {
            if (ProbeOk()) { _done = true; return; }
            _done = false;
            if (Inject()) return;
            StartPolling();
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "注入失败: " + e.GetType().Name + " " + e.Message);
        }
    }

    /// <summary>探针：真的从 powers 表里读出覆盖值才算注入成功（不信任 _done 标志）。</summary>
    private static bool ProbeOk()
    {
        try
        {
            if (LocManager.Instance is null) return false;
            string? v = LocString.GetIfExists("powers", ProbeKey)?.GetRawText();
            return v != null && v.StartsWith(ProbeWant, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    private static void StartPolling()
    {
        if (_polling) return;
        _polling = true;
        Task.Run(async () =>
        {
            try
            {
                // ★R836：原来 40×1.5s=60 秒就放弃，而本体从启动到 LocManager 就绪要 5~8 分钟，
                // 实测日志留下「轮询结束仍未注入」。改成 600×2s=20 分钟，并且每次先看探针。
                for (int i = 0; i < 600 && !_done; i++)
                {
                    await Task.Delay(2000).ConfigureAwait(false);
                    try { if (ProbeOk() || Inject()) break; } catch { }
                }
            }
            finally { _polling = false; }
            if (!_done) GD.PrintErr(Tag + "轮询 20 分钟仍未注入（LocManager 始终未就绪或注入被拒）");
        });
    }

    /// <summary>返回 true 表示已注入完成。</summary>
    private static bool Inject()
    {
        if (_done) return true;
        LocManager? lm = LocManager.Instance;
        if (lm is null) return false;

        var dict = new Dictionary<string, string>();
        int renamed = 0;
        for (int i = 0; i < GuSeerPowerAlias.Names.Length; i++)
        {
            string cls = GuSeerPowerAlias.Names[i];
            if (!cls.StartsWith("Seer", StringComparison.Ordinal)) continue;   // 本体件不动

            string slug = StringHelper.Slugify(cls);
            string title = "道痕·改造·" + (i + 1);
            // ★R836-2：补第三套键。实测日志里引擎要的是 `SEER_EVIL_KEYWORD_POWER.title` 这种
            // 「前缀+全大写 slug」写法，而外部表里写的是 `SEER_POWER_SEER_XXX_POWER`，
            // 两边对不上 → GetRawText 报 not found、界面露原始键名。三套都写一遍即可覆盖。
            foreach (var entry in new[] { "SEER_POWER_" + slug, slug, slug.ToUpperInvariant() })
            {
                dict[entry + ".title"] = title;
                dict[entry + ".description"] = Desc;
                dict[entry + ".smartDescription"] = Desc;
            }
            renamed++;
        }

        // ★R836-2：这三条不在别名表里（外部表自身留空、引擎按大写键查 → 界面直接露键名），
        // 单独补中性名。键写法按日志实测（全大写、无 SEER_POWER_ 前缀）。
        foreach (var kv in ExtraTitles)
        {
            dict[kv.Key + ".title"] = kv.Value;
            dict[kv.Key + ".description"] = Desc;
            dict[kv.Key + ".smartDescription"] = Desc;
        }

        lm.GetTable("powers").MergeWith(dict);
        // 不直接认「写过就算成功」：读回探针那条，只有真读到覆盖值才收工（R836）
        bool ok = ProbeOk();
        _done = ok;

        // 真探针：读回被覆盖那条的当前值，只有读到「道痕·改造·N」才算覆盖成功
        string probeVal = LocString.GetIfExists("powers", ProbeKey)?.GetRawText() ?? "<键不存在>";
        GD.Print(Tag + "已把 " + renamed + " 种外部机制改名（写入 " + dict.Count + " 条键）；探针读回=" + probeVal + "；结论=" + (ok ? "成功" : "未生效"));
        return ok;
    }
}
