#nullable disable
// 流派卡包：选人界面「展开式」勾选条 + 不选不许开局（R1081 / 2026-12-27）
//
// ── 用户口径（逐条对应实现）──
//   ①「你直接像前有古人 助战面板 展开 一样，流派卡包也是一个面板展开点进去让玩家选」
//      ⇒ 完全照 GuAssistSelect（前有古人助战名单）那套做法：patch
//        NCharacterSelectScreen.OnSubmenuOpened 的 Postfix，延迟一帧把一块
//        PanelContainer 挂进选人界面，默认收成一条标题栏，点「展开 ▸」才铺开。
//   ②「玩家不选流派包就进入不了游戏」
//      ⇒ patch 同屏 OnEmbarkPressed（「开始」按钮的回调）的 Prefix：
//        未确认选择就 return false 拦下，并顺手把面板打开让他选。
//   ③「那个对应的卡包后面也要显示有几张卡牌」
//      ⇒ 每行「包名 + N 张 + 开关」，张数走 GuCardPack.CountOf（与道痕谱同一套判据）。
//
// ── 为什么不复用已有的 GuCardPackPanel（全屏面板）──
//   全屏面板仍然保留（Ctrl+P / 设置页 / 道痕谱三个入口都指向它，52 个包铺开更好看），
//   但它是「整屏盖住」的，选人界面里盖住角色立绘很别扭。这里做的是一块**就地悬浮条**，
//   跟助战条并列、共用同一个状态机（GuCardPack 的 OffSet / IsOn / Toggle），
//   两处改任一处另一边立刻一致 —— 不新增第二份配置。
//
// ── 状态位为什么单开 card_packs_confirmed ──
//   card_packs_off 缺省空串＝「全开」，跟「玩家认真选过、决定全都要」数据上一模一样。
//   没有显式确认位就分不出「没选过」和「全选」，门禁也就无从判起。
//
// ── 兜底原则：绝不把玩家锁死 ──
//   ①读配置抛异常 ⇒ GuCardPack.Confirmed 返回 true（放行）；
//   ②面板开不出来（拿不到 SceneTree.Root）⇒ 放行 + 记一行 Error，宁可漏拦也不卡人；
//   ③拦下时若面板已开着，用 Open() 而不是 Toggle()，不会把面板关掉。
#nullable enable
using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>选人界面左上角的「流派卡包」展开条（做法同 GuAssistSelectPatch 的助战条）。</summary>
[HarmonyPatch(typeof(NCharacterSelectScreen), "OnSubmenuOpened")]
internal static class GuCardPackGatePatch
{
    private const string BarName = "GuCardPackGateBar";

    private static bool _queued;
    private static bool _expanded;          // 默认收起：不挡角色立绘
    private static Node? _host;

    /// <summary>玩家手动展开/收起后重画一次（选人界面可能已经关掉，所以先判有效性）。</summary>
    internal static void Refresh()
    {
        try
        {
            if (_host is null || !GodotObject.IsInstanceValid(_host)) return;
            _queued = false;
            Rebuild(_host);
        }
        catch (Exception e) { GD.PrintErr("[道包] 刷新选人界面卡包条失败: " + e.Message); }
    }

    /// <summary>门禁拦人时把条子铺开，让玩家立刻看到该点什么。</summary>
    internal static void ExpandOnSelectScreen()
    {
        try
        {
            _expanded = true;
            Refresh();
        }
        catch { }
    }

    private static void Postfix(NCharacterSelectScreen __instance)
    {
        try
        {
            if (_queued) return;
            _queued = true;
            Node self = __instance;
            Callable.From(() => Rebuild(self)).CallDeferred();
        }
        catch (Exception e) { _queued = false; GD.PrintErr("[道包] 注入选人界面失败: " + e.Message); }
    }

    private static void Rebuild(Node self)
    {
        try
        {
            if (self is null || !GodotObject.IsInstanceValid(self)) return;
            _host = self;
            self.GetNodeOrNull(BarName)?.QueueFree();
            PanelContainer panel = Build();
            self.AddChild(panel);
            panel.MoveToFront();
            // 只在未确认时喊一声，避免每局都刷屏
            if (!GuCardPack.Confirmed)
                GD.Print("[道包] 选人界面卡包条已注入：尚未确认流派卡包选择（不选会被拦在开局之外）");
        }
        catch (Exception e) { GD.PrintErr("[道包] 构建选人界面卡包条失败: " + e.Message); }
        finally { _queued = false; }
    }

    private static PanelContainer Build()
    {
        bool confirmed = GuCardPack.Confirmed;
        bool expanded = _expanded || !confirmed;      // 没确认过就强制铺开

        var panel = new PanelContainer
        {
            Name = BarName,
            ZIndex = 21,
            CustomMinimumSize = expanded ? new Vector2(376f, 0f) : Vector2.Zero,
        };
        panel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        // 助战条在 (26,96)、收起态高约 40 ⇒ 这里让到 150，两条不叠
        panel.Position = new Vector2(26f, 150f);

        var bg = new StyleBoxFlat
        {
            BgColor = new Color(0.06f, 0.05f, 0.05f, expanded ? 0.90f : 0.50f),
            BorderColor = confirmed
                ? new Color(0.83f, 0.69f, 0.22f, 0.60f)
                : new Color(0.92f, 0.42f, 0.30f, 0.85f),
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8,
            CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
        };
        bg.SetBorderWidthAll(2);
        bg.SetContentMarginAll(8);
        panel.AddThemeStyleboxOverride("panel", bg);

        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 6);
        panel.AddChild(outer);

        // ── 标题行（收起态唯一可见的部分）──
        var titleBar = new HBoxContainer();
        titleBar.AddThemeConstantOverride("separation", 8);
        outer.AddChild(titleBar);

        var title = new Label
        {
            Text = confirmed ? "流派卡包" : "⚠ 请先选择流派卡包",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        title.AddThemeFontSizeOverride("font_size", 16);
        title.AddThemeColorOverride("font_color",
            confirmed ? new Color(0.83f, 0.69f, 0.22f) : new Color(0.95f, 0.45f, 0.35f));
        titleBar.AddChild(title);

        bool wasExpanded = expanded;
        var toggleBtn = new Button { Text = expanded ? "收起 ▾" : "展开 ▸" };
        toggleBtn.AddThemeFontSizeOverride("font_size", 13);
        toggleBtn.Pressed += () =>
        {
            _expanded = !wasExpanded;
            Refresh();
        };
        titleBar.AddChild(toggleBtn);

        if (!expanded) return panel;

        // ── 摘要：已启用几个包 ──
        var sum = new Label { Text = PackSummary() };
        sum.AddThemeFontSizeOverride("font_size", 13);
        sum.AddThemeColorOverride("font_color", new Color(0.78f, 0.72f, 0.58f));
        outer.AddChild(sum);

        // ── 工具栏：全开 / 全关 ──
        var tools = new HBoxContainer();
        tools.AddThemeConstantOverride("separation", 8);
        outer.AddChild(tools);

        var allOn = new Button { Text = "全开" };
        allOn.AddThemeFontSizeOverride("font_size", 13);
        allOn.Pressed += () => { try { GuCardPack.SetAll(true); GuCardPack.SetAllRoles(true); } catch { } Refresh(); };
        tools.AddChild(allOn);

        var allOff = new Button { Text = "全关" };
        allOff.AddThemeFontSizeOverride("font_size", 13);
        allOff.Pressed += () => { try { GuCardPack.SetAll(false); GuCardPack.SetAllRoles(false); } catch { } Refresh(); };
        tools.AddChild(allOff);

        var openBig = new Button { Text = "打开完整面板" };
        openBig.AddThemeFontSizeOverride("font_size", 13);
        openBig.Pressed += () =>
        {
            try
            {
                Node? root = (Engine.GetMainLoop() as SceneTree)?.Root;
                if (root != null) GuCardPackPanel.Open(root);
            }
            catch (Exception e) { GD.PrintErr("[道包] 打开完整面板失败: " + e.Message); }
        };
        tools.AddChild(openBig);

        // ── 滚动列表：流派包 + 本体角色包，每行「包名 + N 张 + 开关」──
        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0f, 300f),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        outer.AddChild(scroll);

        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(list);

        AddHeaderRow(list, "—— 流派（道）包 ——");
        string[] daos;
        try { daos = GuCardPack.DaoPacks; } catch { daos = Array.Empty<string>(); }
        foreach (string p in daos) AddPackRow(list, p);

        try
        {
            string[] roles = GuCardPack.RolePacks;
            if (roles != null && roles.Length > 0)
            {
                AddHeaderRow(list, "—— 杀戮尖塔2 本体角色包 ——");
                foreach (string p in roles) AddPackRow(list, p);
            }
        }
        catch (Exception e) { GD.PrintErr("[道包] 角色包列表读取失败（跳过该段）: " + e.Message); }

        // ── 确认位 ──
        var confirm = new Button { Text = confirmed ? "✔ 已确认选择（点此重新确认）" : "✔ 确认选择 · 允许开局" };
        confirm.AddThemeFontSizeOverride("font_size", 15);
        confirm.Pressed += () =>
        {
            try
            {
                GuCardPack.SetConfirmed(true);
                GD.Print("[道包] 玩家已确认流派卡包选择 → 放行开局");
                _expanded = false;
                Refresh();
            }
            catch (Exception e) { GD.PrintErr("[道包] 确认失败: " + e.Message); }
        };
        outer.AddChild(confirm);

        var note = new Label
        {
            Text = "点行尾按钮切换。关掉的包，其卡牌不会出现在本局的战斗奖励与商店。",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(360f, 0f),
        };
        note.AddThemeFontSizeOverride("font_size", 12);
        note.AddThemeColorOverride("font_color", new Color(0.55f, 0.50f, 0.44f));
        outer.AddChild(note);

        return panel;
    }

    private static string PackSummary()
    {
        try
        {
            int daoOn = 0, daoAll = 0;
            try
            {
                string[] d = GuCardPack.DaoPacks;
                daoAll = d.Length;
                foreach (string p in d) if (GuCardPack.IsOn(p)) daoOn++;
            }
            catch { }

            int roleOn = 0, roleAll = 0;
            try
            {
                string[] r = GuCardPack.RolePacks;
                roleAll = r.Length;
                foreach (string p in r) if (GuCardPack.IsOn(p)) roleOn++;
            }
            catch { }

            return "流派包 已选 " + daoOn + "/" + daoAll
                 + (roleAll > 0 ? "　·　角色包 已选 " + roleOn + "/" + roleAll : "")
                 + (GuCardPack.Confirmed ? "" : "　·　未确认");
        }
        catch { return ""; }
    }

    private static void AddHeaderRow(VBoxContainer list, string text)
    {
        var h = new Label { Text = text };
        h.AddThemeFontSizeOverride("font_size", 13);
        h.AddThemeColorOverride("font_color", new Color(0.72f, 0.56f, 0.30f));
        list.AddChild(h);
    }

    /// <summary>一行：包名 + N 张 + 开关按钮。张数走 CountOf，与道痕谱/完整面板同一套判据。</summary>
    private static void AddPackRow(VBoxContainer list, string pack)
    {
        bool on = true;
        try { on = GuCardPack.IsOn(pack); } catch { }

        int n = 0;
        try { n = GuCardPack.CountOf(pack); } catch { }

        // 道包张数要等道痕统计建完表；没好就先写「统计中」，绝不写 0 张/— 误导人
        bool ready = true;
        try { ready = GuCardPack.IsRolePack(pack) || GuCardPack.DaoCountsReady; } catch { }
        string cntText = !ready ? "统计中" : (n > 0 ? (n + " 张") : "0 张");

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        list.AddChild(row);

        var name = new Label
        {
            Text = pack,
            CustomMinimumSize = new Vector2(150f, 0f),
            ClipText = true,
        };
        name.AddThemeFontSizeOverride("font_size", 14);
        name.AddThemeColorOverride("font_color", on ? new Color(0.90f, 0.86f, 0.78f) : new Color(0.48f, 0.45f, 0.41f));
        row.AddChild(name);

        var cnt = new Label
        {
            Text = cntText,
            CustomMinimumSize = new Vector2(58f, 0f),
        };
        cnt.AddThemeFontSizeOverride("font_size", 13);
        cnt.AddThemeColorOverride("font_color", on ? new Color(0.78f, 0.62f, 0.30f) : new Color(0.48f, 0.45f, 0.41f));
        row.AddChild(cnt);

        string pk = pack;
        bool cur = on;
        var btn = new Button
        {
            Text = on ? "启用中" : "已停用",
            CustomMinimumSize = new Vector2(76f, 0f),
        };
        btn.AddThemeFontSizeOverride("font_size", 12);
        btn.AddThemeColorOverride("font_color", on ? new Color(0.45f, 0.85f, 0.50f) : new Color(0.55f, 0.52f, 0.48f));
        btn.Pressed += () =>
        {
            try { GuCardPack.Toggle(pk); } catch (Exception e) { GD.PrintErr("[道包] 切换失败: " + e.Message); }
            Refresh();
        };
        row.AddChild(btn);
    }
}

/// <summary>
/// 「不选流派包就不许开局」。拦的是选人界面「开始」按钮的回调 OnEmbarkPressed(NButton)，
/// 它是 _embarkButton.Released 的唯一处理函数（本体 NCharacterSelectScreen.cs:140 连接）。
/// Prefix 不声明原方法参数：Harmony 允许，语义就是「只要不返回 true 就别执行原方法」。
/// </summary>
[HarmonyPatch(typeof(NCharacterSelectScreen), "OnEmbarkPressed")]
internal static class GuCardPackEmbarkGatePatch
{
    private static bool Prefix()
    {
        try
        {
            if (GuCardPack.Confirmed)
            {
                // ★放行前必须把面板收掉：面板是盖在画面上的不透明全屏层，
                //   带着它进战斗就是「一进去就黑屏、点哪里都没反应」。
                GuCardPackPanel.Close();
                return true;
            }

            Node? root = (Engine.GetMainLoop() as SceneTree)?.Root;
            if (root is null) return true;                  // 兜底：开不出面板就放行，绝不锁死玩家

            GuCardPackGatePatch.ExpandOnSelectScreen();      // 先把选人界面那条铺开
            GuCardPackPanel.Open(root);                      // 再给完整面板（可滚动、52 包全在）
            GD.Print("[道包] 未确认流派卡包选择 → 已拦下开局并弹出勾选面板");
            return false;
        }
        catch (Exception e)
        {
            GD.PrintErr("[道包] 开局门禁异常（已放行，不卡人）: " + e.Message);
            return true;
        }
    }
}