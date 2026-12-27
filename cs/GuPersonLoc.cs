// ─────────────────────────────────────────────────────────────
//  GuPersonLoc —— 人物池名字注入（R672）
//
//  靶表两张，缺一张游戏里就露内部键：
//    · monsters   ：`RW_0001.name`             → 人物中文名（荒兽池漏了 encounters，这里两表都补）
//    · encounters ：`<遭遇Entry>.title/.lossText` → 三个池化遭遇的中文标题（面板/房间标题不再显示 encounters.xxx）
//  LocManager 早期为 null（荒兽池实测要等数分钟），故后台轮询 1s×300 兜底；
//  每次 GenerateMonsters 也会再强制补一次。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuPersonLoc
{
    private const string Tag = "[人物池] ";
    private const string TableMon = "monsters";
    private const string TableEnc = "encounters";

    private static bool _done;
    private static bool _polling;

    internal static bool Ready => _done;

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

        // 1) 怪物名
        var mon = new Dictionary<string, string>(GuPersonLocTable.Entries.Length);
        foreach (var (key, zh, en) in GuPersonLocTable.Entries) mon[key] = zh;
        lm.GetTable(TableMon).MergeWith(mon);

        // 2) 遭遇标题（Entry 由本体 slugify 推得，不手写以免拼错）
        var enc = new Dictionary<string, string>();
        AddEnc(enc, typeof(GuPersonEncounterNormal), "蛊界·修士", "散修成群结队，围了上来。");
        AddEnc(enc, typeof(GuPersonEncounterElite), "蛊界·高手", "一位成名高手挡在路前。");
        AddEnc(enc, typeof(GuPersonEncounterBoss), "蛊界·枭雄", "一方枭雄现身，气息压得人喘不上气。");
        if (enc.Count > 0) lm.GetTable(TableEnc).MergeWith(enc);

        _done = true;
        string probe = LocString.GetIfExists(TableMon, GuPersonLocTable.ProbeKey)?.GetRawText() ?? "<键不存在>";
        GD.Print(Tag + "名字注入 " + mon.Count + " 条 / 遭遇标题 " + (enc.Count / 2) + " 条；探针读回=" + probe);
        return true;
    }

    private static void AddEnc(Dictionary<string, string> dict, Type t, string title, string loss)
    {
        try
        {
            string entry = ModelDb.GetId(t).Entry;
            dict[entry + ".title"] = title;
            dict[entry + ".lossText"] = loss;
        }
        catch (Exception e) { GD.PrintErr(Tag + "遭遇标题键构造失败 " + t.Name + ": " + e.Message); }
    }
}