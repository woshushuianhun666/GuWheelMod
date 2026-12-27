#nullable enable
// 道包勾选面板（R1071 / 2026-12-27）
//
// 用户口径：「50 多个道或者流派的卡包，玩家自由勾选哪些加入游戏；没加入的不会出现在本局」。
// 视觉照《道痕谱》（宣纸底 + 朱红头 + 底部提示 + ESC 关闭），避免像两个东西。
//
// 数据来源全部单一真值：
//   · 包清单 = GuCardPack.All（= 道痕账本 48 道 + 魅道/情道/飞行道 + 未归类）
//   · 每包张数 = GuDaoHenCardLabel.CountCardsOf（与卡面「道属」行同一套统计）
//   · 开关状态 = GuCardPack.IsOn / SetOn（写进 user://gu_settings.json 的 card_packs_off）
//
// ⚠ Godot 派生类必须 partial 且不能嵌套。
#nullable disable
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>道包（流派卡包）勾选面板。</summary>
public sealed partial class GuCardPackPanel : Control
{
    private static CanvasLayer _layer;
    private static GuCardPackPanel _inst;

    /// <summary>打开时所在的场景。用于「换了场景就自己撤掉」的守卫（见 _Process）。</summary>
    private Node _sceneAtOpen;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            // 从设置页按钮调进来时没有现成节点：退回主循环的根（同一棵场景树）
            SceneTree st = anyNode?.GetTree() ?? (Engine.GetMainLoop() as SceneTree);
            Node tree = st?.Root;
            if (tree == null) return;
            // ★挂到「当前场景」而不是根：场景被换掉时这里跟着一起 free，
            //   不会出现「面板开着、人已经进了战斗、整块不透明面板一直盖着画面」的假死黑屏。
            //   拿不到当前场景时退回根（宁可挂根，也要保证面板能出来）。
            Node host = st?.CurrentScene is Node cs && GodotObject.IsInstanceValid(cs) ? cs : tree;
            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuCardPackPanel { _sceneAtOpen = st?.CurrentScene };
            _layer.AddChild(_inst);
            host.AddChild(_layer);
            GD.Print("[道包] 勾选面板已打开（" + GuCardPack.All.Length + " 包，已关 "
                     + GuCardPack.OffSet.Count + " 个）｜" + GuCardPack.Summary());
        }
        catch (Exception e) { GD.PrintErr("[道包] 面板打开失败: " + e.Message); }
    }

    /// <summary>
    /// 场景守卫：面板是叠在场景树上的独立 CanvasLayer，切场景不会被顺带清掉。
    /// 一旦检测到「当前场景已经不是我打开时那个」，立刻自己关掉 ——
    /// 否则玩家从选人界面/主菜单打开面板、直接开始游戏后，画面会被整块不透明面板盖住，
    /// 看起来就是「进入战斗就黑屏、点哪里都没反应」。
    /// </summary>
    public override void _Process(double delta)
    {
        try
        {
            SceneTree st = GetTree();
            if (st != null)
            {
                Node cur = st.CurrentScene;
                if (cur is not null && GodotObject.IsInstanceValid(cur)
                    && GodotObject.IsInstanceValid(_sceneAtOpen) && cur != _sceneAtOpen)
                {
                    GD.Print("[道包] 场景已切换，自动关闭勾选面板（防止盖住战斗画面）");
                    Close();
                    return;
                }
            }

            // ★张数补刷：面板是「构建那一刻」就把每行文案写死的，而道痕建表是逐帧进行的
            //   （DaoAutoMapBootstrap）。选人界面刚打开面板时表可能还没建完，那几行会停在
            //   「统计中」；表建完之后如果不重画，玩家看到的永远是「统计中」——
            //   这就是「卡包后面要显示有几张卡牌」一直看不到的直接原因。
            //   这里只在 false→true 那一刻刷一次，之后不再触发。
            bool ready;
            try { ready = GuCardPack.DaoCountsReady; } catch { ready = false; }
            if (ready && !_countsWereReady)
            {
                _countsWereReady = true;
                GD.Print("[道包] 道痕建表已完成 → 刷新面板张数");
                Refresh();
            }
        }
        catch { }
    }

    /// <summary>上一次看到的「道痕建表是否已就绪」；用于 false→true 时补刷张数。</summary>
    private bool _countsWereReady;

    internal static void Close()
    {
        // 先断掉场景守卫的判据，避免 _Process 在 QueueFree 生效前又跑一遍 Close
        try { if (_inst is not null) _inst._sceneAtOpen = null; } catch { }
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    /// <summary>
    /// 确保面板是打开状态（门禁拦人时用）。
    /// 不能直接调 Toggle —— Toggle 在已打开时是「关掉」，门禁撞上面板正开着就会把面板关掉，
    /// 玩家反而看不到该选什么。
    /// </summary>
    internal static void Open(Node anyNode)
    {
        try { if (!IsOpen) Toggle(anyNode); }
        catch (Exception e) { GD.PrintErr("[道包] 面板打开失败: " + e.Message); }
    }

    private static readonly Color CInk = new(0.16f, 0.13f, 0.11f);
    private static readonly Color CPaper = new(0.93f, 0.90f, 0.84f);
    private static readonly Color CSeal = new(0.65f, 0.15f, 0.13f);
    private static readonly Color CGold = new(0.55f, 0.42f, 0.15f);
    private static readonly Color CMute = new(0.42f, 0.38f, 0.33f);
    private static readonly Color COn = new(0.15f, 0.45f, 0.20f);

    private Label _sum;
    private VBoxContainer _body;
    private Button _roleGuardBtn;   // 角色包总闸按钮（文案随状态变化）
    private Button _soloBtn;        // 角色卡判定模式按钮（联动 / 只看角色包）

    public GuCardPackPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var bg = new ColorRect { Color = CPaper, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var head = new ColorRect { Color = CSeal };
        head.SetAnchorsPreset(LayoutPreset.TopWide);
        head.OffsetBottom = 76;
        head.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(head);

        var title = new Label
        {
            Text = "道 包 · 流派勾选",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 34);
        title.AddThemeColorOverride("font_color", new Color(0.97f, 0.94f, 0.86f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 8; title.OffsetBottom = 50;
        AddChild(title);

        _sum = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _sum.AddThemeFontSizeOverride("font_size", 14);
        _sum.AddThemeColorOverride("font_color", new Color(0.95f, 0.86f, 0.72f));
        _sum.SetAnchorsPreset(LayoutPreset.TopWide);
        _sum.OffsetTop = 50; _sum.OffsetBottom = 74;
        AddChild(_sum);

        var close = new Button { Text = "✕" };
        close.AddThemeFontSizeOverride("font_size", 22);
        close.SetAnchorsPreset(LayoutPreset.TopRight);
        close.OffsetLeft = -60; close.OffsetRight = -14;
        close.OffsetTop = 14; close.OffsetBottom = 56;
        close.Pressed += Close;
        AddChild(close);

        // 全开 / 全关
        var bar = new HBoxContainer();
        bar.SetAnchorsPreset(LayoutPreset.TopWide);
        bar.OffsetTop = 82; bar.OffsetBottom = 116;
        bar.OffsetLeft = 20; bar.OffsetRight = -20;
        bar.AddThemeConstantOverride("separation", 10);
        AddChild(bar);

        var allOn = new Button { Text = "流派全开" };
        allOn.AddThemeFontSizeOverride("font_size", 16);
        allOn.Pressed += () => { GuCardPack.SetAll(true); Refresh(); };
        bar.AddChild(allOn);

        var allOff = new Button { Text = "流派全关" };
        allOff.AddThemeFontSizeOverride("font_size", 16);
        allOff.Pressed += () => { GuCardPack.SetAll(false); Refresh(); };
        bar.AddChild(allOff);

        var roleOn = new Button { Text = "角色包全开" };
        roleOn.AddThemeFontSizeOverride("font_size", 16);
        roleOn.Pressed += () => { GuCardPack.SetAllRoles(true); Refresh(); };
        bar.AddChild(roleOn);

        var roleOff = new Button { Text = "角色包全关" };
        roleOff.AddThemeFontSizeOverride("font_size", 16);
        roleOff.Pressed += () => { GuCardPack.SetAllRoles(false); Refresh(); };
        bar.AddChild(roleOff);

        // 角色包总闸（独立开关）：关掉＝角色维度整体放行，玩家照常只按流派包玩
        _roleGuardBtn = new Button { Text = "角色包过滤：开" };
        _roleGuardBtn.AddThemeFontSizeOverride("font_size", 16);
        _roleGuardBtn.Pressed += () =>
        {
            try { GuModSettings.SetValue(GuModSettings.RolePackGuardKey, GuCardPack.RoleGuardOn ? "false" : "true"); }
            catch (Exception e) { GD.PrintErr("[道包] 切换角色包总闸失败: " + e.Message); }
            Refresh();
        };
        bar.AddChild(_roleGuardBtn);

        // 角色卡判定模式（用户可选）：联动＝要同时满足「角色包开着 + 流派包开着」；单独＝只看角色包
        _soloBtn = new Button { Text = "角色卡判定：与流派联动" };
        _soloBtn.AddThemeFontSizeOverride("font_size", 16);
        _soloBtn.Pressed += () =>
        {
            try { GuModSettings.SetValue(GuModSettings.RolePackSoloKey, GuCardPack.RoleSoloMode ? "false" : "true"); }
            catch (Exception e) { GD.PrintErr("[道包] 切换角色卡判定模式失败: " + e.Message); }
            Refresh();
        };
        bar.AddChild(_soloBtn);

        // ★R1081：确认位。玩家不按这个，选人界面「开始」会被门禁拦下（用户令：不选就进不了游戏）。
        //   按下＝写入 card_packs_confirmed=true 并收起面板；之后随时可按 Ctrl+P 回来改，改完再点一次。
        var confirm = new Button { Text = GuCardPack.Confirmed ? "✔ 已确认（点此重新确认）" : "✔ 确认选择" };
        confirm.AddThemeFontSizeOverride("font_size", 16);
        confirm.Pressed += () =>
        {
            try
            {
                GuCardPack.SetConfirmed(true);
                GD.Print("[道包] 玩家已确认流派卡包选择 → 放行开局");
                Close();
            }
            catch (Exception e) { GD.PrintErr("[道包] 确认失败: " + e.Message); }
        };
        bar.AddChild(confirm);

        var tip = new Label { Text = "点一下切换；关掉的包，其卡牌不会出现在本局的战斗奖励与商店。" };
        tip.AddThemeFontSizeOverride("font_size", 14);
        tip.AddThemeColorOverride("font_color", CMute);
        bar.AddChild(tip);

        var scroll = new ScrollContainer();
        scroll.SetAnchorsPreset(LayoutPreset.FullRect);
        scroll.OffsetTop = 122; scroll.OffsetLeft = 20; scroll.OffsetRight = -20; scroll.OffsetBottom = -46;
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        AddChild(scroll);

        _body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _body.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_body);

        var hint = new Label
        {
            Text = "未归类 = 判不出道属的卡　·　关掉某道 = 该道卡牌本局不进奖励与商店　·　关掉某角色包 = 该角色整池都不出现　·　「与流派联动/只看角色包」决定角色卡要不要同时满足流派条件　·　ESC = 关闭",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        hint.AddThemeFontSizeOverride("font_size", 13);
        hint.AddThemeColorOverride("font_color", CMute);
        hint.SetAnchorsPreset(LayoutPreset.BottomWide);
        hint.OffsetTop = -38; hint.OffsetBottom = -10;
        AddChild(hint);

        Refresh();
    }

    private void Refresh()
    {
        foreach (Node c in _body.GetChildren())
        {
            _body.RemoveChild(c);   // 立刻摘掉：QueueFree 要到帧末才生效，不摘会叠出重影
            c.QueueFree();
        }
        _sum.Text = GuCardPack.Summary();

        // 两个开关按钮的文案跟随真实状态（不靠点击记忆）
        if (_roleGuardBtn != null)
            _roleGuardBtn.Text = GuCardPack.RoleGuardOn ? "角色包过滤：开" : "角色包过滤：关";
        if (_soloBtn != null)
            _soloBtn.Text = GuCardPack.RoleSoloMode ? "角色卡判定：只看角色包" : "角色卡判定：与流派联动";

        AddSection("流派卡包（" + GuCardPack.DaoPacks.Length + "）　关掉的流派，其卡牌不进本局奖励与商店",
                   GuCardPack.DaoPacks);

        if (GuCardPack.RolePacks.Length > 0)
        {
            AddSection("本体角色卡包（" + GuCardPack.RolePacks.Length + "）　关掉某个角色，那个角色的牌一律不出现",
                       GuCardPack.RolePacks);
        }
    }

    private void AddSection(string header, string[] packs)
    {
        var h = new Label { Text = header, CustomMinimumSize = new Vector2(0, 28) };
        h.AddThemeFontSizeOverride("font_size", 15);
        h.AddThemeColorOverride("font_color", CSeal);
        _body.AddChild(h);

        var grid = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 16);
        grid.AddThemeConstantOverride("v_separation", 6);
        _body.AddChild(grid);

        foreach (string pack in packs) AddRow(grid, pack);
    }

    private void AddRow(GridContainer grid, string pack)
    {
        bool on = GuCardPack.IsOn(pack);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);

        var name = new Label { Text = pack, CustomMinimumSize = new Vector2(84, 0) };
        name.AddThemeFontSizeOverride("font_size", 16);
        name.AddThemeColorOverride("font_color", on ? CInk : CMute);
        row.AddChild(name);

        int n = 0;
        try { n = GuCardPack.CountOf(pack); } catch { }
        // 道包张数要等道痕统计建完表；没好就写「统计中」，不写 0 张/— 误导人
        bool ready = true;
        try { ready = GuCardPack.IsRolePack(pack) || GuCardPack.DaoCountsReady; } catch { }
        var cnt = new Label
        {
            Text = !ready ? "统计中" : (n > 0 ? (n + " 张") : "0 张"),
            CustomMinimumSize = new Vector2(64, 0),
        };
        cnt.AddThemeFontSizeOverride("font_size", 14);
        cnt.AddThemeColorOverride("font_color", on ? CGold : CMute);
        row.AddChild(cnt);

        string p = pack;
        var btn = new Button { Text = on ? "启用中" : "已停用", CustomMinimumSize = new Vector2(78, 0) };
        btn.AddThemeFontSizeOverride("font_size", 14);
        btn.AddThemeColorOverride("font_color", on ? COn : CMute);
        btn.Pressed += () => { GuCardPack.Toggle(p); Refresh(); };
        row.AddChild(btn);

        grid.AddChild(row);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape)
        {
            Close();
            GetViewport()?.SetInputAsHandled();
        }
    }
}