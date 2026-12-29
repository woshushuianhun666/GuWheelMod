// ── 蛊界万象面板：敌人遭遇 / 事件房间 两页换成中文名；补「蛊界遭遇」与「蛊界怪物」两节 ──
// 轮次：R1203（2026-12-29，接 R1202）
//
// 【R1202 的实测结果（用户截图）】
//   改名生效了一半：尊者那 10 条已经是中文（encounters.json 里确实有它们），
//   但 62 条荒兽/人物/妖寿遭遇显示成 `encounters.GU_BEAST_ENCOUNTER_NORMAL.title`——
//   因为 encounters.json 只有 10 个键，其余遭遇 LocString 不存在，Title 直接吐键名。
//   ⇒ 名字必须走「本地化键存在性」判定 + 我方怪物中文名表兜底，不能只信 Title。
//
// 【为什么「就 72 个怪物」】那一页是**遭遇**(EncounterModel)，不是怪物(MonsterModel)：
//   我们 72 场遭遇，每场 1~3 只怪；1000+ 是 MonsterModel 的总量。
//   ⇒ 补一节「蛊界怪物」，把怪物逐只列出来（名字走我方表），让面板里能直接看到全量。
//
// 【做法】不改 GuWanxiang.dll（没有源码树）：
//   ①Postfix BuildEnemies / BuildRooms：文字 == 已注册 id 的按钮改成中文名（tooltip 留 id）
//   ②BuildEnemies 之后追加「蛊界遭遇」（可点直达）与「蛊界怪物」（全量名单）
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using GuZhenRenWujiGuzhenrenChar;

namespace GuWheelMod;

internal static class GuWanxiangFix
{
    private const string PanelTypeName = "GuWanxiang.UI.WanxiangPanel";
    private const string HarmonyId = "guwheelmod.wanxiangfix";
    private const string SecEncounters = "蛊界遭遇";
    private const string SecMonsters = "蛊界怪物";

    private static bool _applied;
    private static bool _mapBuilt;
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<EncounterModel> OurEncounters = new();
    private static readonly List<MonsterModel> OurMonsters = new();
    private static Dictionary<string, string>? _beast;

    internal static void Apply()
    {
        if (_applied) return;
        try
        {
            var panel = FindType(PanelTypeName);
            if (panel is null)
            {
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
                     + " 处）：id 换中文名，并补蛊界遭遇/蛊界怪物两节", 2);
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
            try { if (!_applied && FindType(PanelTypeName) is not null) Apply(); } catch { }
        };
        Log.Info("[蛊界·万象面板] 蛊界万象程序集还没加载，已挂 AssemblyLoad 监听，加载后再补挂", 2);
    }

    private static void EnemiesPostfix(VBoxContainer root)
    {
        try
        {
            EnsureMap();
            RenameButtons(root);
            AppendSections(root);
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
        if (node.HasMeta("gu_ours")) return;   // 我方注入的分区不再递归（省下上千节点遍历）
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

    private static void AppendSections(Node root)
    {
        if (!HasText(root, SecEncounters)) AppendEncounterSection(root);
        if (!HasText(root, SecMonsters)) AppendMonsterSection(root);
    }

    private static void AppendEncounterSection(Node root)
    {
        if (OurEncounters.Count == 0) return;
        if (_encBox is not null && GodotObject.IsInstanceValid(_encBox))
        {
            if (_encBox.GetParent() is null) root.AddChild(_encBox);
            return;
        }
        var box = new VBoxContainer();
        box.SetMeta("gu_ours", true);
        box.AddChild(new Label { Text = SecEncounters + " · 我方 14 幕（共 " + OurEncounters.Count + " 场，点一下直接进）" });
        var grid = new GridContainer { Columns = 3 };
        foreach (var enc in OurEncounters)
        {
            var e = enc;
            string id = e.Id.Entry ?? "";
            var btn = new Button { Text = EncounterLabel(e), TooltipText = id };
            btn.Pressed += () => EnterEncounter(e);
            grid.AddChild(btn);
        }
        box.AddChild(grid);
        root.AddChild(box);
        _encBox = box;
        Log.Info("[蛊界·万象面板] 敌人遭遇页已补入蛊界遭遇 " + OurEncounters.Count + " 场", 2);
    }

    // ── 蛊界怪物名单（照皮肤切换器的两条优化成果搬过来） ──
    //   ① 不自动展开：整页默认只挂一条折叠头，玩家点了才建表（SkinSwitcher 重面板那次就是自动展开把页面冻住）
    //   ② 全量快照 + 同步重建：名字只在 EnsureMap 时算一次进 _monSnap，搜索只对快照做字符串包含，
    //      不在每次按键时重跑上千次 LocString.Exists / GetFormattedText（SkinSwitcher 长下拉那次的坑正是边过滤边取数）
    //   ③ 首屏 200 条 + 「再显示 200」分批，避免一帧造上千 Control
    private const int MonsterPage = 200;
    private static VBoxContainer? _encBox;
    private static VBoxContainer? _monBox;
    private static readonly List<(string Name, string Id)> _monSnap = new();

    private static void AppendMonsterSection(Node root)
    {
        if (OurMonsters.Count == 0) return;

        if (_monBox is not null && GodotObject.IsInstanceValid(_monBox))
        {
            if (_monBox.GetParent() is null) root.AddChild(_monBox);
            return;
        }

        var box = new VBoxContainer();
        box.SetMeta("gu_ours", true);

        var toggle = new Button
        {
            Text = "▶ " + SecMonsters + " · 逐只名单（共 " + _monSnap.Count + " 只，点开看）",
            TooltipText = "默认收起，点一下才建表——上千条一次性铺开会卡住这一帧",
        };
        box.AddChild(toggle);

        var body = new VBoxContainer { Visible = false };
        box.AddChild(body);

        var search = new LineEdit
        {
            PlaceholderText = "搜名字或 ID，例如「鼠」「BS_0001」（留空看全部）",
            ClearButtonEnabled = true,
        };
        body.AddChild(search);

        var listBox = new VBoxContainer();
        body.AddChild(listBox);

        // ── 行节点池化：按需只加不删，搜索/翻页只改文本，不再 QueueFree 重建 ──
        var grid = new GridContainer { Columns = 4 };
        listBox.AddChild(grid);
        var rows = new List<Label>(MonsterPage);

        void EnsureRows(int need)
        {
            while (rows.Count < need)
            {
                var lb = new Label { Visible = false, MouseFilter = Control.MouseFilterEnum.Pass };
                rows.Add(lb);
                grid.AddChild(lb);
            }
        }
        EnsureRows(MonsterPage);

        var more = new VBoxContainer();
        body.AddChild(more);

        // ── 分页条：上一页 / 第 x / N 页 / 下一页（用户按「下一页」的直觉来，不用「再显示」）──
        var pageBar = new HBoxContainer();
        var prev = new Button { Text = "◀ 上一页" };
        var pageLbl = new Label { HorizontalAlignment = HorizontalAlignment.Center, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var next = new Button { Text = "下一页 ▶" };
        pageBar.AddChild(prev);
        pageBar.AddChild(pageLbl);
        pageBar.AddChild(next);
        more.AddChild(pageBar);

        var totalLbl = new Label();
        more.AddChild(totalLbl);

        // ── 搜索去抖 200ms：敲字时不再每个字符重排一次 ──
        var debounce = new Timer { WaitTime = 0.2, OneShot = true, Autostart = false };
        body.AddChild(debounce);

        string filter = string.Empty;
        int page = 0;
        var hits = new List<(string Name, string Id)>(MonsterPage);

        int RebuildHits()
        {
            hits.Clear();
            for (int i = 0; i < _monSnap.Count; i++)
            {
                var row = _monSnap[i];
                if (filter.Length != 0
                    && row.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0
                    && row.Id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                hits.Add(row);
            }
            return hits.Count;
        }

        void Render()
        {
            int total = RebuildHits();
            int pages = Math.Max(1, (total + MonsterPage - 1) / MonsterPage);
            if (page >= pages) page = pages - 1;
            if (page < 0) page = 0;

            int start = page * MonsterPage;
            EnsureRows(MonsterPage);
            for (int i = 0; i < MonsterPage; i++)
            {
                var lb = rows[i];
                int idx = start + i;
                if (idx >= hits.Count) { lb.Visible = false; continue; }
                var row = hits[idx];
                lb.Visible = true;
                if (lb.Text != row.Name) lb.Text = row.Name;
                if (lb.TooltipText != row.Id) lb.TooltipText = row.Id;
            }

            prev.Disabled = page <= 0;
            next.Disabled = page >= pages - 1;
            pageLbl.Text = "第 " + (page + 1) + " / " + pages + " 页";
            totalLbl.Text = filter.Length == 0
                ? "共 " + total + " 只（每页 " + MonsterPage + " 只）"
                : "匹配 " + total + " 只";
        }

        prev.Pressed += () => { if (page > 0) { page--; Render(); } };
        next.Pressed += () => { page++; Render(); };
        search.TextChanged += s =>
        {
            filter = (s ?? string.Empty).Trim();
            page = 0;
            debounce.Stop();
            debounce.Start();
        };
        debounce.Timeout += () => Render();

        toggle.Pressed += () =>
        {
            body.Visible = !body.Visible;
            toggle.Text = (body.Visible ? "▼ " : "▶ ") + SecMonsters + " · 逐只名单（共 " + _monSnap.Count + " 只）";
            if (body.Visible) Render();
        };

        root.AddChild(box);
        _monBox = box;
        Log.Info("[蛊界·万象面板] 敌人遭遇页已补入折叠式蛊界怪物名单 " + _monSnap.Count
                 + " 只（默认收起，展开后首屏 " + MonsterPage + "，带搜索）", 2);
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

    // ── 名字解析：本地化键存在性 → 我方怪物中文名表 → 原始 id ──

    private static void EnsureMap()
    {
        if (_mapBuilt) return;
        try
        {
            foreach (var m in ModelDb.All)
            {
                if (m is null) continue;
                if (m is EncounterModel enc)
                {
                    string id = enc.Id.Entry ?? "";
                    if (id.Length == 0) continue;
                    Names[id] = EncounterLabel(enc);
                    if (IsOurs(id, enc.GetType().Name)) OurEncounters.Add(enc);
                }
                else if (m is EventModel ev)
                {
                    string id = ev.Id.Entry ?? "";
                    if (id.Length == 0) continue;
                    Names[id] = LocName("events", id) ?? id;
                }
                else if (m is MonsterModel mon)
                {
                    string id = mon.Id.Entry ?? "";
                    if (id.Length == 0) continue;
                    if (IsOurs(id, mon.GetType().Name))
                    {
                        OurMonsters.Add(mon);
                        _monSnap.Add((MonsterName(mon), id));   // 名字只在这里算一次，搜索只查这份快照
                    }
                }
            }
            // ── 名单真正的来源：我方两张数据表（荒兽池 511 + 人物池 475），
            //    ModelDb 里的 MonsterModel 只有几十只（荒兽/人物是按遭遇动态生成的，不注册成模型），
            //    所以只扫 ModelDb 会显示「共 21 只」——这就是用户看到没有下一页按钮的原因。
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in _monSnap) seen.Add(r.Id);
            int nb = 0, np = 0;
            try
            {
                foreach (var b in GuBeastData.All)
                    if (!string.IsNullOrWhiteSpace(b.Entry) && seen.Add(b.Entry)) { _monSnap.Add((b.Name, b.Entry)); nb++; }
            }
            catch (Exception ex) { Log.Warn("[蛊界·万象面板] 读荒兽池失败: " + ex.Message, 2); }
            try
            {
                foreach (var p in GuPersonData.All)
                    if (!string.IsNullOrWhiteSpace(p.Entry) && seen.Add(p.Entry)) { _monSnap.Add((p.Name, p.Entry)); np++; }
            }
            catch (Exception ex) { Log.Warn("[蛊界·万象面板] 读人物池失败: " + ex.Message, 2); }

            // 荒兽池按档位/编号排序，找人方便
            _monSnap.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            _mapBuilt = true;
            Log.Info("[蛊界·万象面板] 名字表已建：" + Names.Count + " 条；蛊界遭遇 " + OurEncounters.Count
                     + " 场；蛊界怪物 " + _monSnap.Count + " 只（ModelDb " + OurMonsters.Count
                     + " + 荒兽池 " + nb + " + 人物池 " + np + "）", 2);
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·万象面板] 建名字表失败: " + ex.Message, 2);
        }
    }

    /// <summary>遭遇名：本地化键在就用它；不在就拼里面怪物的中文名（“双尾鼠”“双尾鼠 等 3 只”）。</summary>
    private static string EncounterLabel(EncounterModel enc)
    {
        string id = enc.Id.Entry ?? "";
        string? loc = LocName("encounters", id);
        if (loc != null) return loc;

        try
        {
            var names = new List<string>();
            foreach (var mon in enc.AllPossibleMonsters)
            {
                if (mon is null) continue;
                names.Add(MonsterName(mon));
                if (names.Count >= 2) break;
            }
            if (names.Count == 1) return names[0];
            if (names.Count >= 2) return names[0] + " 等";
        }
        catch { }
        return id;
    }

    private static string MonsterName(MonsterModel mon)
    {
        string id = mon.Id.Entry ?? "";
        string cn = GuMonsterLoc.CnNameOf(id);
        if (!string.IsNullOrWhiteSpace(cn)) return cn;

        _beast ??= BuildBeastTable();
        if (_beast.TryGetValue(id, out var v) && !string.IsNullOrWhiteSpace(v)) return v;

        string? loc = LocName("monsters", id);
        if (loc != null) return loc;
        return id;
    }

    private static Dictionary<string, string> BuildBeastTable()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach ((string key, string name) in GuBeastLocTable.Entries)
            {
                string k = key.EndsWith(".name", StringComparison.OrdinalIgnoreCase) ? key.Substring(0, key.Length - 5) : key;
                d[k] = name;
            }
        }
        catch { }
        return d;
    }

    /// <summary>LocString 的反射入口只查一次（原来每取一个名字都要扫一遍全部程序集，1000 只怪就是 2000 次）。</summary>
    private static Type? _locT;
    private static MethodInfo? _locExists;
    private static MethodInfo? _locGet;
    private static MethodInfo? _locFmt;
    private static bool _locProbed;

    private static void ProbeLoc()
    {
        if (_locProbed) return;
        _locProbed = true;
        _locT = FindType("MegaCrit.Sts2.Core.Localization.LocString");
        if (_locT is null) return;
        _locExists = _locT.GetMethod("Exists", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string) }, null);
        _locGet = _locT.GetMethod("GetIfExists", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string) }, null);
        _locFmt = _locT.GetMethod("GetFormattedText", Type.EmptyTypes);
    }

    /// <summary>只在键真的存在时返回文本；键不存在返回 null（本体的 Title 会吐键名，不能直接用）。</summary>
    private static string? LocName(string table, string id)
    {
        try
        {
            if (!_locProbed) ProbeLoc();
            if (_locT is null || _locGet is null) return null;
            string key = table == "monsters" ? id + ".name" : id + ".title";
            if (_locExists != null && !(bool)(_locExists.Invoke(null, new object[] { table, key }) ?? false)) return null;
            object? ls = _locGet.Invoke(null, new object[] { table, key });
            if (ls is null) return null;
            string s = ((_locFmt?.Invoke(ls, null) as string) ?? "").Trim();
            if (s.Length == 0 || LooksLikeKey(s)) return null;
            return s;
        }
        catch { return null; }
    }

    private static bool LooksLikeKey(string s)
    {
        if (s.Contains(".title") || s.Contains(".name") || s.Contains(".description")) return true;
        if (s.StartsWith("encounters.", StringComparison.OrdinalIgnoreCase)) return true;
        if (s.StartsWith("monsters.", StringComparison.OrdinalIgnoreCase)) return true;
        if (s.StartsWith("events.", StringComparison.OrdinalIgnoreCase)) return true;
        if (s == "NOPE" || s.Contains("LocString")) return true;
        return false;
    }

    private static bool IsOurs(string id, string typeName)
    {
        if (id.StartsWith("GU_", StringComparison.OrdinalIgnoreCase)) return true;
        if (typeName.StartsWith("Gu", StringComparison.Ordinal)) return true;
        return typeName.Contains("Zunzhe", StringComparison.Ordinal);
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
