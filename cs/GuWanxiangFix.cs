// ── 蛊界万象面板：把「敌人遭遇 / 事件房间」两页的英文常量名换成中文名，并把我们 14 幕的遭遇补进去 ──
// 轮次：R1201（2026-12-29）
//
// 【问题（用户截图 + 反编译取证）】
//   GuWanxiang.UI.WanxiangPanel.BuildEnemies  L3332：UiKit.B(Id.Entry, …) —— 按钮文字直接用原始 id
//   GuWanxiang.UI.WanxiangPanel.BuildRooms    L3399：同样用 Id.Entry（事件页）
//   而卡牌/遗物/药水/能力页都过了 NameFix.Of(title, id)，所以那几页是中文的。
//   ⇒ 只有这两页「满屏 AEONGLASS_BOSS / GU_ZHEN_REN_EVENT_…」。
//
// 【第二个坑】BuildEnemies 的数据源是 ModelDb.AllEncounters，
//   而 AllEncounters = Acts.SelectMany(act => act.Encounters) —— 只有本体那 4 幕。
//   我们蛊界 14 幕不在 ModelDb.Acts 里，所以我们的遭遇一条都不出现。
//   ⇒ 补一节「蛊界遭遇」，从 ModelDb.All 里筛我们自己的 EncounterModel。
//
// 【做法】不动 GuWanxiang.dll（没有源码树，改了会随更新丢）：
//   ①Postfix BuildEnemies / BuildRooms：把 root 里文字 == 已注册 id 的按钮改成中文名（tooltip 保留 id）
//   ②BuildEnemies 之后追加「蛊界遭遇」分区，点一下走本体 RunManager.EnterRoomDebug 直接进那场战斗
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuWheelMod;

internal static class GuWanxiangFix
{
    private const string PanelTypeName = "GuWanxiang.UI.WanxiangPanel";
    private const string HarmonyId = "guwheelmod.wanxiangfix";
    private const string OurSection = "蛊界遭遇";

    private static bool _applied;
    private static bool _mapBuilt;
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<EncounterModel> OurEncounters = new();

    internal static void Apply()
    {
        if (_applied) return;
        try
        {
            var panel = FindType(PanelTypeName);
            if (panel is null)
            {
                // 我们启动得比蛊界万象的程序集加载还早（实测：我们挂在分组补丁时装，日志里
                // GuWanxiang 的 UI 是 L9418 才建）。不监听就别指望挂上——之前就是这样静默退出了。
                WatchAssemblyLoad();
                return;
            }

            var harmony = new Harmony(HarmonyId);
            int n = 0;

            var enemies = panel.GetMethod("BuildEnemies", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (enemies != null)
            {
                harmony.Patch(enemies, postfix: new HarmonyMethod(typeof(GuWanxiangFix).GetMethod(nameof(EnemiesPostfix),
                    BindingFlags.Static | BindingFlags.NonPublic)));
                n++;
            }
            var rooms = panel.GetMethod("BuildRooms", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (rooms != null)
            {
                harmony.Patch(rooms, postfix: new HarmonyMethod(typeof(GuWanxiangFix).GetMethod(nameof(RoomsPostfix),
                    BindingFlags.Static | BindingFlags.NonPublic)));
                n++;
            }

            _applied = n > 0;
            Log.Info("[蛊界·万象面板] 已接管蛊界万象的「敌人遭遇 / 事件房间」两页（补丁 " + n
                     + " 处）：英文 id 换中文名，并补一节蛊界遭遇", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·万象面板] 挂载失败（面板照常可用）: " + ex.Message, 2);
        }
    }

    private static bool _watching;
    private static void WatchAssemblyLoad()
    {
        if (_watching) return;
        _watching = true;
        AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
        {
            try
            {
                if (_applied) return;
                if (FindType(PanelTypeName) is not null) Apply();
            }
            catch { }
        };
        Log.Info("[蛊界·万象面板] 蛊界万象程序集还没加载，已挂 AssemblyLoad 监听，加载后再补挂", 2);
    }

    private static void EnemiesPostfix(VBoxContainer root)
    {
        try
        {
            EnsureMap();
            RenameButtons(root);
            AppendOurEncounters(root);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·万象面板] 敌人遭遇页改名/注入失败: " + ex.Message, 2);
        }
    }

    private static void RoomsPostfix(VBoxContainer root)
    {
        try
        {
            EnsureMap();
            RenameButtons(root);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·万象面板] 事件页改名失败: " + ex.Message, 2);
        }
    }

    private static void RenameButtons(Node node)
    {
        if (node is Button btn)
        {
            string t = (btn.Text ?? string.Empty).Trim();
            if (t.Length > 0 && Names.TryGetValue(t, out var zh) && !string.IsNullOrWhiteSpace(zh))
            {
                btn.Text = zh;
                btn.TooltipText = t;
            }
        }
        foreach (var c in node.GetChildren()) RenameButtons(c);
    }

    private static void AppendOurEncounters(Node root)
    {
        if (OurEncounters.Count == 0) return;
        if (HasText(root, OurSection)) return;

        var box = new VBoxContainer();
        box.AddChild(new Label { Text = OurSection + " · 我方 14 幕（共 " + OurEncounters.Count + " 场，点一下直接进）" });
        var grid = new GridContainer { Columns = 3 };
        foreach (var enc in OurEncounters)
        {
            var e = enc;
            string id = e.Id.Entry ?? "";
            string label = LocalTitle(e);
            var btn = new Button { Text = label.Length > 0 ? label : id, TooltipText = id };
            btn.Pressed += () => EnterEncounter(e);
            grid.AddChild(btn);
        }
        box.AddChild(grid);
        root.AddChild(box);
        Log.Info("[蛊界·万象面板] 敌人遭遇页已补入蛊界遭遇 " + OurEncounters.Count + " 场", 2);
    }

    private static void EnterEncounter(EncounterModel enc)
    {
        try
        {
            var runMgrT = FindType("MegaCrit.Sts2.Core.Runs.RunManager");
            object? inst = runMgrT?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (inst is null) { Log.Warn("[蛊界·万象面板] 没拿到 RunManager.Instance，无法直达", 2); return; }
            var m = runMgrT!.GetMethod("EnterRoomDebug", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (m is null) { Log.Warn("[蛊界·万象面板] RunManager.EnterRoomDebug 不存在，版本变了", 2); return; }

            var ps = m.GetParameters();
            object?[] args = new object?[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                if (i == 0) args[i] = enc.RoomType;
                else if (i == 1) args[i] = Enum.ToObject(ps[i].ParameterType, 0);
                else if (i == 2) args[i] = enc.ToMutable();
                else args[i] = i == 3 ? (object)true : (ps[i].HasDefaultValue ? ps[i].DefaultValue : null);
            }
            object? ret = m.Invoke(inst, args);
            if (ret is System.Threading.Tasks.Task t)
                t.ContinueWith(x => { if (x.IsFaulted) Log.Warn("[蛊界·万象面板] 进场失败: " + x.Exception?.GetBaseException().Message, 2); });
            Log.Info("[蛊界·万象面板] 直达遭遇 " + (enc.Id.Entry ?? ""), 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·万象面板] 直达遭遇异常: " + ex.Message, 2);
        }
    }

    /// <summary>id → 中文名表：从 ModelDb.All 的 EncounterModel / EventModel 取 Title；取不到就留空（保留 id）。</summary>
    private static void EnsureMap()
    {
        if (_mapBuilt) return;
        try
        {
            foreach (var m in ModelDb.All)
            {
                if (m is null) continue;
                bool isEnc = m is EncounterModel;
                if (!isEnc && m is not EventModel) continue;
                string id = ((AbstractModel)m).Id.Entry ?? "";
                if (id.Length == 0) continue;
                string zh = TitleOf(m);
                if (zh.Length > 0) Names[id] = zh;
                if (isEnc && IsOurEncounter((EncounterModel)m)) OurEncounters.Add((EncounterModel)m);
            }
            _mapBuilt = true;
            Log.Info("[蛊界·万象面板] 名字表已建：" + Names.Count + " 条；蛊界遭遇 " + OurEncounters.Count + " 场", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·万象面板] 建名字表失败: " + ex.Message, 2);
        }
    }

    private static bool IsOurEncounter(EncounterModel e)
    {
        string id = e.Id.Entry ?? string.Empty;
        if (id.StartsWith("GU_", StringComparison.OrdinalIgnoreCase)) return true;
        string? ns = e.GetType().Namespace;
        if (ns != null && ns.StartsWith("Gu", StringComparison.Ordinal)) return true;
        string n = e.GetType().Name;
        return n.StartsWith("Gu", StringComparison.Ordinal) || n.Contains("Zunzhe", StringComparison.Ordinal);
    }

    private static string LocalTitle(object model)
    {
        string t = TitleOf(model);
        if (t.Length > 0) return t;
        try { return ((AbstractModel)model).Id.Entry ?? ""; } catch { return ""; }
    }

    private static string TitleOf(object model)
    {
        try
        {
            var p = model.GetType().GetProperty("Title", BindingFlags.Instance | BindingFlags.Public);
            object? v = p?.GetValue(model);
            if (v is null) return "";
            var m = v.GetType().GetMethod("GetFormattedText", Type.EmptyTypes);
            string s = m != null ? (m.Invoke(v, null) as string ?? "") : (v.ToString() ?? "");
            s = s.Trim();
            if (s.Contains("LocString") || s == "NOPE") return "";
            return s;
        }
        catch { return ""; }
    }

    private static bool HasText(Node node, string needle)
    {
        if (node is Label l && l.Text.Contains(needle)) return true;
        if (node is Button b && b.Text.Contains(needle)) return true;
        foreach (var c in node.GetChildren())
            if (HasText(c, needle)) return true;
        return false;
    }

    private static Type? FindType(string fullName)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var t = asm.GetType(fullName, false);
                if (t != null) return t;
            }
            catch { }
        }
        return null;
    }
}
