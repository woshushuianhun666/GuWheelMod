// ─────────────────────────────────────────────────────────────
//  GuBeastLoc —— 荒兽池怪物名注入（R669）
//  靶表：monsters（键 <Entry>.name，如 BS_0001.name）
//  与 GuSeerPowerLoc 同款：LocManager 早期为 null ⇒ 后台轮询 1.5s×40 次。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Localization;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuBeastLoc
{
    private const string Tag = "[荒兽池] ";
    private const string Table = "monsters";

    private static bool _done;
    private static bool _polling;

    internal static bool Ready => _done;

    /// <summary>可重复调用；loc 表未就绪时排队后台轮询。</summary>
    internal static void EnsureInjected()
    {
        if (_done) return;
        try
        {
            if (Inject()) return;
            StartPolling();
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + "名字注入失败: " + e.GetType().Name + " " + e.Message);
        }
    }

    private static void StartPolling()
    {
        if (_polling) return;
        _polling = true;
        Task.Run(async () =>
        {
            try
            {
                // R669b：启动慢时 60s 不够（实测 SkinSwitcher 扫包可拖到数分钟），放宽到 5 分钟。
                for (int i = 0; i < 300 && !_done; i++)
                {
                    await Task.Delay(1000).ConfigureAwait(false);
                    try { if (Inject()) break; } catch { }
                }
            }
            finally { _polling = false; }
            if (!_done) GD.Print(Tag + "名字轮询结束仍未注入（loc 表始终未就绪，等首场遭遇再补）");
        });
    }

    private static bool Inject()
    {
        if (_done) return true;
        LocManager? lm = LocManager.Instance;
        if (lm is null) return false;

        var dict = new Dictionary<string, string>(GuBeastLocTable.Entries.Length);
        foreach (var (key, name) in GuBeastLocTable.Entries) dict[key] = name;

        lm.GetTable(Table).MergeWith(dict);
        _done = true;

        string probe = LocString.GetIfExists(Table, GuBeastLocTable.ProbeKey)?.GetRawText() ?? "<键不存在>";
        GD.Print(Tag + "怪物名注入 " + dict.Count + " 条；探针读回=" + probe);
        return true;
    }
}
