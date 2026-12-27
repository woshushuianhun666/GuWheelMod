// 蛊界转盘 · 本体设置界面「皮肤调节」页（R1049 建 / R1070 修「点了没反应」）
//
// 玩家点游戏本体「设置」→ 顶栏第五个 tab「皮肤调节」：静态立绘 X/Y 位移、Z 缩放、高度、
// 动画帧率、更新率上限、播哪个动作，全部滑块即时生效。
//
// R1070 修的两处硬伤（原版从未注入成功，日志两次 ObjectDisposedException）：
//   A. 原实现克隆本体 %SoundSettings 里的 NMasterVolumeSlider 当样式模板，再 Set("script", null) 想摘掉音量绑定。
//      NMasterVolumeSlider 是 C# 类（[ScriptPath]），Set("script") 会直接把该 C# 实例解绑销毁，
//      于是紧接着 row.AddChild(holder) 就抛 ObjectDisposedException（栈：GodotObject.GetPtr ← Node.AddChild ← AddSlider）。
//      → 现在滑块不再碰本体控件，改用 Godot 原生 HSlider；文本用 RichTextLabel（本体主题里有中文字体）。
//   B. Register() 原本排在所有 AddSlider 之后，第一行一抛异常，tab 已挂到顶栏、_tabs 却没登记、Released 也没接，
//      表现就是「点不动、进不去」。→ 现在先注册再填内容，且每行各自 try/catch，一行坏掉不影响 tab 可点。
//
// 目录结构（与本体一致）：
//   NSettingsTabManager
//     ├ General / Graphics / Sound / Input / GuSkinTweakTab      ← 克隆 Input 改名
//     ├ %GeneralSettings … %InputSettings / GuSkinTweakPanel      ← 克隆 %InputSettings 清空
//     └ _tabs: Dictionary<NSettingsTab, NSettingsPanel>           ← 反射 Add 进去
//
// 数值全部读写 GuModSettings 的 ca_* 键（与模组设置页、蛊界配置台三端同源 user://gu_settings.json）。
// 稳健原则：全程 try/catch，注入失败只记一行日志，绝不拖垮设置界面。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(NSettingsTabManager), "_Ready")]
internal static class GuSkinTabPatch
{
    private const string Tag = "[皮肤调节页]";

    [HarmonyPostfix]
    private static void Postfix(NSettingsTabManager __instance)
    {
        try
        {
            Build(__instance);
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 注入失败（已忽略，设置界面照常可用）: " + e);
        }
    }

    private static void Build(NSettingsTabManager mgr)
    {
        if (mgr.HasNode("GuSkinTweakTab")) return;

        var inputTab = mgr.GetNodeOrNull<NSettingsTab>("Input");
        if (inputTab is null)
        {
            GD.PrintErr(Tag + " 没找到 Input tab，跳过注入");
            return;
        }

        var tplPanel = mgr.GetNodeOrNull<NSettingsPanel>("%InputSettings");
        if (tplPanel is null)
        {
            GD.PrintErr(Tag + " 没找到 %InputSettings，跳过注入");
            return;
        }
        var panelParent = tplPanel.GetParent();
        if (panelParent is null)
        {
            GD.PrintErr(Tag + " %InputSettings 没有父节点，跳过注入");
            return;
        }

        // ── 1) 新 tab（克隆 Input，插在它右边）──
        if (inputTab.Duplicate() is not NSettingsTab newTab)
        {
            GD.PrintErr(Tag + " tab 克隆失败");
            return;
        }
        newTab.Name = "GuSkinTweakTab";
        newTab.UniqueNameInOwner = false;
        mgr.AddChild(newTab);
        mgr.MoveChild(newTab, inputTab.GetIndex() + 1);
        try { newTab.SetLabel("皮肤调节"); }
        catch (Exception e) { GD.PrintErr(Tag + " 设置 tab 标题失败: " + e.Message); }

        // ── 2) 新面板（克隆 %InputSettings，清空内容）──
        if (tplPanel.Duplicate() is not NSettingsPanel panel)
        {
            GD.PrintErr(Tag + " 面板克隆失败");
            newTab.QueueFree();
            return;
        }
        panel.Name = "GuSkinTweakPanel";
        panel.UniqueNameInOwner = false;
        // ★R1077（2026-12-27 · E-944）：必须在 AddChild **之前**把克隆面板里的子节点清空。
        //   现场：ADD 后面板里的 NInputSettingsEntry 会在 _Ready 里查 `Dictionary.FindValue(key)`，
        //   克隆体上那个 key 是 null ⇒ 每个输入项抛一次 ArgumentNullException（godot.log 里连刷 30+ 次，
        //   栈顶 NInputSettingsEntry._Ready ← GuSkinTweakTab.Build 的 AddChild）。
        //   _Ready 在 AddChild 时同步触发，所以清理顺序不能颠倒。
        ClearClone(panel);
        panelParent.AddChild(panel);
        panel.Visible = false;

        // ── 3) 先注册，再填内容（关键顺序：内容出错也要能点开）──
        Register(mgr, newTab, panel);

        var box = panel.GetNodeOrNull<VBoxContainer>("VBoxContainer");
        if (box is null)
        {
            GD.PrintErr(Tag + " 新面板没有 VBoxContainer，内容留空");
            return;
        }
        foreach (Node c in new List<Node>(box.GetChildren()))
        {
            box.RemoveChild(c);
            c.QueueFree();
        }
        box.AddThemeConstantOverride("separation", 8);

        // ── 4) 八行滑块，逐行独立 try/catch ──
        int ok = 0, bad = 0;
        void Row(string label, double min, double max, double step,
                 Func<double> get, Action<double> set, Func<double, string> fmt)
        {
            try
            {
                AddRow(box, label, min, max, step, get, set, fmt);
                ok++;
            }
            catch (Exception e)
            {
                bad++;
                GD.PrintErr(Tag + " 行[" + label + "]建失败，跳过: " + e.Message);
            }
        }

        Row("静态立绘（篝火/商店）总开关",
            0, 1, 1,
            () => GuModSettings.CharArtStaticEnabled ? 1 : 0,
            v => GuModSettings.SetValue(GuModSettings.CharArtStaticKey, Math.Round(v) >= 0.5 ? "true" : "false"),
            v => v >= 0.5 ? "开" : "关");

        Row("静态立绘 · X 偏移（左右）",
            -400, 400, 5,
            () => GuModSettings.CharArtStaticX,
            v => GuModSettings.SetValue(GuModSettings.CharArtStaticXKey, ((int)Math.Round(v)).ToString()),
            v => ((int)Math.Round(v)).ToString() + " px");

        Row("静态立绘 · Y 偏移（上下）",
            -400, 400, 5,
            () => GuModSettings.CharArtStaticY,
            v => GuModSettings.SetValue(GuModSettings.CharArtStaticYKey, ((int)Math.Round(v)).ToString()),
            v => ((int)Math.Round(v)).ToString() + " px");

        Row("静态立绘 · Z 缩放（100＝原样）",
            30, 300, 5,
            () => GuModSettings.CharArtStaticZ,
            v => GuModSettings.SetValue(GuModSettings.CharArtStaticZKey, ((int)Math.Round(v)).ToString()),
            v => ((int)Math.Round(v)).ToString() + " %");

        Row("静态立绘 · 高度（0＝按场景自适应）",
            0, 800, 10,
            () => GuModSettings.CharArtStaticHeight,
            v => GuModSettings.SetValue(GuModSettings.CharArtStaticHKey, ((int)Math.Round(v)).ToString()),
            v => v <= 0.5 ? "自动" : ((int)Math.Round(v)).ToString() + " px");

        Row("静态立绘 · 动画帧率（0＝静止）",
            0, 30, 1,
            () => GuModSettings.CharArtAnimFps,
            v => GuModSettings.SetValue(GuModSettings.CharArtAnimFpsKey, ((int)Math.Round(v)).ToString()),
            v => v <= 0.5 ? "静止" : ((int)Math.Round(v)).ToString() + " fps");

        Row("立绘更新率上限（0＝不限）",
            0, 90, 30,
            () => GuModSettings.CharArtRefreshLimit,
            v => GuModSettings.SetValue(GuModSettings.CharArtRefreshKey, ((int)Math.Round(v / 30.0) * 30).ToString()),
            v => v <= 0.5 ? "不限" : ((int)Math.Round(v / 30.0) * 30).ToString() + " fps");

        Row("静态立绘 · 播哪个动作",
            0, 5, 1,
            () => GuModSettings.GetInt(GuModSettings.CharArtAnimActionKey, 0),
            v => GuModSettings.SetValue(GuModSettings.CharArtAnimActionKey, ((int)Math.Round(v)).ToString()),
            v => (int)Math.Round(v) switch
            {
                1 => "攻击1",
                2 => "攻击2",
                3 => "施法",
                4 => "大招",
                5 => "受击",
                _ => "待机 idle",
            });

        GD.Print(Tag + " 已注入：tab=皮肤调节，行数=" + ok + "，失败=" + bad);
    }

    /// <summary>
    /// 加一行「名称 + HSlider + 数值」。刻意只用 Godot 原生控件：
    /// 本体滑块是 C# 场景类，克隆后会重新 _Ready 去绑主音量，摘脚本又会抛 ObjectDisposedException。
    /// </summary>
    /// <summary>
    /// 克隆面板在 AddChild 之前先把所有 VBoxContainer 的子树摘掉。
    /// 理由：本体 %InputSettings 里的 NInputSettingsEntry 一旦进树就会在 _Ready 里查 key，
    /// 克隆体上 key 为 null ⇒ 每项一次 ArgumentNullException（E-941）。摘掉后 _Ready 根本不会跑到。
    /// </summary>
    private static void ClearClone(Node root)
    {
        try
        {
            if (root is null) return;

            // ① 所有 VBoxContainer 的子节点全摘（面板内容区，本来就是我们要重填的地方）
            var boxes = new List<VBoxContainer>();
            CollectBoxes(root, boxes);
            foreach (var box in boxes)
            {
                foreach (Node c in new List<Node>(box.GetChildren()))
                {
                    box.RemoveChild(c);
                    c.QueueFree();
                }
            }

            // ② 兜底：名字里带 NInputSettings 的节点（输入项）无论挂在哪一层都摘掉 —— 它们一进树就查 key
            var inputs = new List<Node>();
            CollectInputEntries(root, inputs);
            foreach (var n in inputs)
            {
                var p = n.GetParent();
                if (p is null) continue;
                p.RemoveChild(n);
                n.QueueFree();
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 克隆面板预清空失败（已忽略）: " + e.Message);
        }
    }

    private static void CollectInputEntries(Node n, List<Node> outList)
    {
        if (n.GetType().Name.Contains("NInputSettings")) outList.Add(n);
        foreach (Node c in n.GetChildren()) CollectInputEntries(c, outList);
    }

    private static void CollectBoxes(Node n, List<VBoxContainer> outList)
    {
        if (n is VBoxContainer vb) outList.Add(vb);
        foreach (Node c in n.GetChildren()) CollectBoxes(c, outList);
    }

    private static void AddRow(
        VBoxContainer box,
        string label,
        double min, double max, double step,
        Func<double> get,
        Action<double> set,
        Func<double, string> fmt)
    {
        var row = new HBoxContainer { Name = "Row_" + Math.Abs(label.GetHashCode()).ToString("x") };
        row.AddThemeConstantOverride("separation", 14);

        double v0;
        try { v0 = get(); }
        catch { v0 = min; }
        if (double.IsNaN(v0)) v0 = min;
        v0 = Math.Clamp(v0, min, max);

        var nameLbl = new RichTextLabel
        {
            Name = "Name",
            BbcodeEnabled = false,
            ScrollActive = false,
            FitContent = false,
            Text = label,
        };
        nameLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        nameLbl.SizeFlagsStretchRatio = 0.52f;
        nameLbl.CustomMinimumSize = new Vector2(240, 28);
        row.AddChild(nameLbl);

        var slider = new HSlider
        {
            Name = "Slider",
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = v0,
        };
        slider.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        slider.SizeFlagsStretchRatio = 0.33f;
        slider.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        slider.CustomMinimumSize = new Vector2(180, 24);
        row.AddChild(slider);

        var valLbl = new RichTextLabel
        {
            Name = "Value",
            BbcodeEnabled = false,
            ScrollActive = false,
            FitContent = false,
            Text = fmt(v0),
        };
        valLbl.CustomMinimumSize = new Vector2(120, 28);
        valLbl.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        row.AddChild(valLbl);

        slider.ValueChanged += v =>
        {
            try { valLbl.Text = fmt(v); }
            catch { /* 显示失败不影响写配置 */ }
            try { set(v); }
            catch (Exception e) { GD.PrintErr(Tag + " 写配置失败: " + e.Message); }
        };

        box.AddChild(row);
    }

    /// <summary>
    /// 反射进 NSettingsTabManager 的私有字典 _tabs，并把 tab 的 Released 接到私有 SwitchTabTo。
    /// 本体的 SwitchTabTo 同时维护「当前面板显示/隐藏」与滚动容器内容，必须走它，不能自己切 Visible。
    /// </summary>
    private static void Register(NSettingsTabManager mgr, NSettingsTab tab, NSettingsPanel panel)
    {
        var dictField = AccessTools.Field(typeof(NSettingsTabManager), "_tabs");
        var dict = dictField?.GetValue(mgr);
        if (dict is null)
        {
            GD.PrintErr(Tag + " 取不到 _tabs 字典，皮肤调节页只能显示不能切页");
            return;
        }

        try
        {
            var containsKey = dict.GetType().GetMethod("ContainsKey", new[] { typeof(NSettingsTab) });
            var already = containsKey is not null && (bool)(containsKey.Invoke(dict, new object[] { tab }) ?? false);
            if (already)
            {
                GD.PrintErr(Tag + " _tabs 里已有该 tab，跳过登记");
            }
            else
            {
                var add = dict.GetType().GetMethod("Add", new[] { typeof(NSettingsTab), typeof(NSettingsPanel) });
                if (add is null)
                {
                    GD.PrintErr(Tag + " _tabs 没有 Add(NSettingsTab,NSettingsPanel)");
                }
                else
                {
                    add.Invoke(dict, new object[] { tab, panel });
                }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 登记 _tabs 失败: " + e.Message);
        }

        try
        {
            var switchMi = AccessTools.Method(typeof(NSettingsTabManager), "SwitchTabTo", new[] { typeof(NSettingsTab) });
            if (switchMi is not null)
            {
                var del = (Action<NSettingsTab>)Delegate.CreateDelegate(typeof(Action<NSettingsTab>), mgr, switchMi);
                tab.Connect(NClickableControl.SignalName.Released, Callable.From(del));
                return;
            }

            // 兜底：走 Godot 方法名调用（本体已把 SwitchTabTo 注册进 InvokeGodotClassMethod）
            tab.Connect(NClickableControl.SignalName.Released, Callable.From<NSettingsTab>(t =>
            {
                try { mgr.Call("SwitchTabTo", t); }
                catch (Exception e) { GD.PrintErr(Tag + " 切页失败: " + e.Message); }
            }));
        }
        catch (Exception e)
        {
            GD.PrintErr(Tag + " 接 SwitchTabTo 失败（tab 会显示但点了不切）: " + e.Message);
        }
    }
}