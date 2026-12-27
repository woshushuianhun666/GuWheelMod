// 蛊界转盘·UI 层：开局转盘小游戏（CanvasLayer 全屏自绘）+ 金框属性框（F9 开关）。
// 复刻参考物《蛊界转盘 v1.3.1》：按盘顺序抽取、加权随机、AUTO/快模式、
// 叙事框逐行「▸ 盘名 →【结果】」。数据/权重全部来自 GuWheelData.cs。
//
// 与参考物的两处刻意差异（用户 2026-11-25 指定）：
//   1) 重抽次数可配置：3 次 / 10 次 / 无限（默认 3），转盘界面上直接切换并记住选择；
//   2) 落地后不自动进下一盘 —— 先停在结果上让你决定「重抽」还是「下一盘」。
//
// ⚠ Godot 约束：派生自 GodotObject 的类不能是嵌套类（源生成器不支持），
//   所以 GuWheelDraw 是顶层类，不要挪进 GuWheelPanel 里面。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

// =====================================================================
// 重抽次数配置（可改：3 / 10 / 无限），落盘记住选择
// =====================================================================
public static class GuWheelConfig
{
    /// <summary>0 = 重抽 3 次（默认），1 = 重抽 10 次，2 = 无限次。</summary>
    public static int RerollIndex = 0;

    /// <summary>本局可用的重抽次数；-1 = 无限。</summary>
    public static int RerollMax => RerollIndex switch { 1 => 10, 2 => -1, _ => 3 };

    public static string RerollLabel => RerollIndex switch { 1 => "重抽 10 次", 2 => "重抽 无限", _ => "重抽 3 次" };

    private const string Path = "user://guwheel_config.json";
    private static bool _loaded;

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!FileAccess.FileExists(Path)) return;
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
            if (f is null) return;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return;
            var d = parsed.AsGodotDictionary();
            int i = (int)d["rerollIndex"];
            if (i >= 0 && i <= 2) RerollIndex = i;
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 配置读取失败（用默认值）: " + e.Message); }
    }

    public static void Save()
    {
        try
        {
            var d = new Godot.Collections.Dictionary { ["rerollIndex"] = RerollIndex };
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(d));
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 配置保存失败: " + e.Message); }
    }
}

// =====================================================================
// 结果持久化：静态字段 + user:// JSON 双轨（游戏没有 per-run 自定义容器，见备忘㉓）
// =====================================================================
public static class GuWheelState
{
    public static GuRollResult? Current;
    public static string CurrentSeed = "";

    private const string Path = "user://guwheel_save.json";

    public static void Save(GuRollResult r, string seed)
    {
        Current = r; CurrentSeed = seed;
        try
        {
            var d = new Godot.Collections.Dictionary
            {
                ["seed"] = seed,
                ["age"] = r.Age, ["life"] = r.Life, ["tal"] = r.Tal, ["dao"] = r.Dao,
                ["mor"] = r.Mor, ["apt"] = r.Apt, ["aptBody"] = r.AptBody, ["name"] = r.Name,
                ["realmTurn"] = r.RealmTurn, ["realmStage"] = r.RealmStage,
                ["tianYi"] = r.TianYi, ["reroll"] = r.RerollUsed,
                ["log"] = string.Join("\n", r.Log)
            };
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Write);
            f?.StoreString(Json.Stringify(d));
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 命数存档失败: " + e.Message); }
    }

    /// <summary>读档回读：seed 不匹配（不是同一局）就忽略。</summary>
    public static bool Load(string seed)
    {
        if (seed.Length == 0) return false;
        try
        {
            if (!FileAccess.FileExists(Path)) return false;
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
            if (f is null) return false;
            var parsed = Json.ParseString(f.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return false;
            var d = parsed.AsGodotDictionary();
            if (((string?)d["seed"]) != seed) return false;
            var r = new GuRollResult
            {
                Age = (int)d["age"], Life = (int)d["life"], Tal = (string)d["tal"], Dao = (string)d["dao"],
                Mor = (string)d["mor"], Apt = (string)d["apt"], AptBody = (string?)d["aptBody"] ?? "",
                Name = (string?)d["name"] ?? "",
                RealmTurn = (int)d["realmTurn"], RealmStage = (string)d["realmStage"],
                TianYi = (string)d["tianYi"], RerollUsed = (int)d["reroll"]
            };
            foreach (string line in ((string?)d["log"] ?? "").Split('\n'))
                if (line.Length > 0) r.Log.Add(line);
            Current = r; CurrentSeed = seed;
            return true;
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 命数读档失败: " + e.Message); return false; }
    }

    /// <summary>资质 → 真元上限（未开窍保底 100，保证角色还能打牌；其余按成数折算 1000 上限）。</summary>
    public static int StarCapOf(GuRollResult r) =>
        r.Apt == "未开窍" ? 100 : (int)Math.Round(1000.0 * GuWheelData.AptFraction(r.Apt));

    /// <summary>当前这局的真元上限；没转过盘就用满上限（不惩罚读档丢数据的情况）。</summary>
    public static int StarCapNow()
    {
        var r = Current;
        return r is null ? 1000 : StarCapOf(r);
    }
}

// =====================================================================
// HUD 管理：转盘层 / 属性框层
// =====================================================================
internal static class GuWheelHud
{
    internal static GuWheelPanel? Wheel;
    internal static GuAttrPanel? Attr;
    private static CanvasLayer? _attrLayer;

    /// <summary>开局弹转盘（挂在场景树 Root 上，全屏拦输入）。</summary>
    internal static void ShowWheel(Node anyNode)
    {
        try
        {
            SceneTree? tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            if (Wheel is not null && GodotObject.IsInstanceValid(Wheel)) return;

            GuWheelConfig.Load();
            var layer = new CanvasLayer { Layer = 100 };
            var panel = new GuWheelPanel();
            layer.AddChild(panel);
            tree.Root.AddChild(layer);
            Wheel = panel;
            panel.Closed = () =>
            {
                if (GodotObject.IsInstanceValid(layer)) layer.QueueFree();
                Wheel = null;
                EnsureAttrHud(tree);
            };
            GD.Print("[蛊界转盘] 已弹出（重抽模式 = " + GuWheelConfig.RerollLabel + "）");
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 弹出失败（不影响开局）: " + e.Message); }
    }

    /// <summary>属性框 HUD（常驻节点但默认隐藏，F9 开关）。幂等。</summary>
    internal static void EnsureAttrHud(SceneTree? tree)
    {
        try
        {
            if (_attrLayer is not null && GodotObject.IsInstanceValid(_attrLayer)) return;
            if (tree?.Root is null) return;
            _attrLayer = new CanvasLayer { Layer = 99 };
            Attr = new GuAttrPanel();
            _attrLayer.AddChild(Attr);
            tree.Root.AddChild(_attrLayer);
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 属性框挂载失败（已忽略）: " + e.Message); }
    }

    /// <summary>战斗界面起来时调用：确保 HUD 在、命数已读回。</summary>
    internal static void OnCombatReady(Node node, string seed)
    {
        try
        {
            if (GuWheelState.Current is null) GuWheelState.Load(seed);
            EnsureAttrHud(node?.GetTree());
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 战斗 HUD 准备失败（已忽略）: " + e.Message); }
    }
}

// =====================================================================
// 转盘自绘控件（顶层类：Godot 不支持嵌套的 GodotObject 子类）
// =====================================================================
public sealed partial class GuWheelDraw : Control
{
    internal GuWheelPanel P = null!;

    public override void _Draw()
    {
        if (P is null) return;
        GuWheel wheel = P.Cur;
        if (wheel.Sectors.Count == 0) return;

        Vector2 c = Size / 2 + new Vector2(0, -12);
        float r = Math.Min(Size.X, Size.Y) / 2 - 16f;
        Font font = ThemeDB.FallbackFont;

        double total = 0;
        foreach (GuSector s in wheel.Sectors) total += s.W;
        if (total <= 0) return;

        float a = P.Rot;
        for (int i = 0; i < wheel.Sectors.Count; i++)
        {
            GuSector s = wheel.Sectors[i];
            float span = (float)(s.W / total * Math.PI * 2);
            bool landed = !P.Spinning && i == P.LandedIdx;

            // 扇形（扇区角跨度按权重比例 —— 视觉宽度=实际概率，所见即所得）
            var pts = new List<Vector2> { c };
            int seg = Math.Max(2, (int)(span / 0.10f));
            for (int k = 0; k <= seg; k++)
            {
                float t = a + span * k / seg;
                pts.Add(c + new Vector2(Mathf.Cos(t), Mathf.Sin(t)) * r);
            }
            Color col = GuHex(s.Color);
            if (landed) col = col.Lightened(0.28f);
            DrawColoredPolygon(pts.ToArray(), col);

            // 扇区文字（中角、半径 0.62 处，水平画，白字带描边感）
            float mid = a + span / 2;
            Vector2 tp = c + new Vector2(Mathf.Cos(mid), Mathf.Sin(mid)) * r * 0.62f;
            DrawString(font, tp - new Vector2(44, -5), s.Label, HorizontalAlignment.Center, 88, landed ? 17 : 15,
                landed ? new Color(1f, 0.95f, 0.6f) : new Color(1, 1, 1, 0.94f));

            // 分隔线
            DrawLine(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r * 0.22f,
                     c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r,
                     new Color(0.05f, 0.04f, 0.03f, 0.55f), 1.5f);
            a += span;
        }

        // 外圈金环 + 内圈
        DrawArc(c, r + 6, 0, Mathf.Pi * 2, 120, new Color(0.83f, 0.69f, 0.22f), 5f);
        DrawArc(c, r * 0.2f, 0, Mathf.Pi * 2, 40, new Color(0.83f, 0.69f, 0.22f, 0.8f), 2f);

        // 指针（正上方三角）：静止时红，旋转时亮金
        Vector2 tip = c + new Vector2(0, -r - 4);
        DrawColoredPolygon(new[] { tip + new Vector2(0, 24), tip + new Vector2(-12, 0), tip + new Vector2(12, 0) },
            P.Spinning ? new Color(1f, 0.87f, 0.25f) : new Color(0.9f, 0.22f, 0.16f));
    }

    internal static Color GuHex(string h)
    {
        try { return new Color(h); } catch { return new Color(0.3f, 0.4f, 0.6f); }
    }
}

// =====================================================================
// 转盘面板（开局小游戏）
// =====================================================================
public sealed partial class GuWheelPanel : Control
{
    internal Action? Closed;
    private CanvasLayer? _riteLayer;

    private enum Phase { Idle, Spinning, Landed, Done }

    // ---- 流程步骤 ----
    private sealed class Step
    {
        public Func<GuWheel> Build = () => new GuWheel();
        public Action<GuWheelPanel, GuSector> Commit = (_, _) => { };
    }

    private readonly GuRollResult _work = new();
    private readonly List<string> _plain = new();
    private readonly List<Step> _steps = new();
    private int _stepIdx;
    private GuWheel _cur = new();
    private readonly Random _rng = new();

    // ---- 模式 ----
    private bool _auto;
    private bool _fast;
    private bool _anySpin;
    private int _rerollLeft = 3;      // -1 = 无限
    private int _rerollMaxCfg = 3;
    private double _autoDelay = -1;

    // ---- 旋转动画 ----
    private Phase _phase = Phase.Idle;
    private float _rotFrom, _rotTo, _rotT, _rotDur = 2.2f;
    private float _rot;
    private int _pendingIdx = -1;

    // ---- 控件 ----
    private Label _title = null!;
    private Button _btnSpin = null!, _btnReroll = null!, _btnAuto = null!, _btnFast = null!, _btnNext = null!, _btnSkip = null!;
    private OptionButton _optReroll = null!;
    private RichTextLabel _log = null!;
    private GuWheelDraw _wheelArea = null!;

    private const float WheelR = 210f;

    public GuWheelPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;   // 拦住底下游戏的点击

        var bg = new ColorRect { Color = new Color(0.035f, 0.025f, 0.05f, 0.94f), MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        _title = MkLabel("蛊界转盘 · 开窍定命", 30, new Color(0.83f, 0.69f, 0.22f));
        _title.SetAnchorsPreset(LayoutPreset.TopWide);
        _title.OffsetTop = 22; _title.OffsetBottom = 68;
        AddChild(_title);

        _wheelArea = new GuWheelDraw { P = this, MouseFilter = MouseFilterEnum.Ignore };
        _wheelArea.SetAnchorsPreset(LayoutPreset.Center);
        _wheelArea.OffsetLeft = -WheelR - 30; _wheelArea.OffsetRight = WheelR + 30;
        _wheelArea.OffsetTop = -WheelR - 46; _wheelArea.OffsetBottom = WheelR - 20;
        AddChild(_wheelArea);

        // 按钮行：AUTO | 开转 | 快 | 重抽 x/y | 下一盘
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.SetAnchorsPreset(LayoutPreset.BottomWide);
        row.OffsetTop = -162; row.OffsetBottom = -116;
        row.AddThemeConstantOverride("separation", 12);
        AddChild(row);

        _btnAuto = MkBtn("AUTO");
        _btnAuto.Pressed += ToggleAuto;
        _btnSpin = MkBtn("开 转");
        _btnSpin.Pressed += Spin;
        _btnFast = MkBtn("快");
        _btnFast.Pressed += ToggleFast;
        _btnReroll = MkBtn("重抽 3/3");
        _btnReroll.Disabled = true;
        _btnReroll.Pressed += Reroll;
        _btnNext = MkBtn("下一盘");
        _btnNext.Disabled = true;
        _btnNext.Pressed += Next;
        _btnSkip = MkBtn("跳过演出");
        _btnSkip.Pressed += SkipShow;
        foreach (Button b in new[] { _btnAuto, _btnSpin, _btnFast, _btnReroll, _btnNext, _btnSkip }) row.AddChild(b);

        // 第二行：重抽次数设置（用户可改：3 / 10 / 无限）
        var row2 = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row2.SetAnchorsPreset(LayoutPreset.BottomWide);
        row2.OffsetTop = -112; row2.OffsetBottom = -104 + 30;
        row2.AddThemeConstantOverride("separation", 10);
        AddChild(row2);
        var cfgLabel = MkLabel("重抽次数：", 16, new Color(0.72f, 0.66f, 0.55f));
        cfgLabel.HorizontalAlignment = HorizontalAlignment.Right;
        row2.AddChild(cfgLabel);
        _optReroll = new OptionButton();
        _optReroll.AddItem("3 次（默认）", 0);
        _optReroll.AddItem("10 次", 1);
        _optReroll.AddItem("无限次", 2);
        _optReroll.AddThemeFontSizeOverride("font_size", 16);
        _optReroll.ItemSelected += OnRerollCfg;
        row2.AddChild(_optReroll);
        var hint = MkLabel("　空格=开转 · R=重抽 · 回车=下一盘 · S=跳过演出", 15, new Color(0.55f, 0.5f, 0.42f));
        hint.HorizontalAlignment = HorizontalAlignment.Left;
        row2.AddChild(hint);

        // 叙事框（照抄 HTML：白底圆角，逐行 ▸ 盘名 →【结果】）
        var logPanel = new PanelContainer();
        logPanel.SetAnchorsPreset(LayoutPreset.BottomWide);
        logPanel.OffsetLeft = 130; logPanel.OffsetRight = -130;
        logPanel.OffsetTop = -62; logPanel.OffsetBottom = -14;
        var sb = new StyleBoxFlat
        {
            BgColor = new Color(0.97f, 0.96f, 0.92f),
            CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12,
            CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12
        };
        sb.SetContentMarginAll(12);
        logPanel.AddThemeStyleboxOverride("panel", sb);
        _log = new RichTextLabel { ScrollFollowing = true, BbcodeEnabled = true, MouseFilter = MouseFilterEnum.Ignore };
        _log.AddThemeFontSizeOverride("normal_font_size", 15);
        _log.AddThemeColorOverride("default_color", new Color(0.12f, 0.1f, 0.08f));
        logPanel.AddChild(_log);
        AddChild(logPanel);

        GuWheelConfig.Load();
        _optReroll.Selected = GuWheelConfig.RerollIndex;
        ApplyRerollCfg();

        BuildSteps();
        LoadStep();
        Say("[color=#8C8C8C]命数未定，转盘开窍。逐一落定：寿元 · 才情 · 道心 · 道德 · 资质 · 天意。[/color]",
            "命数未定，转盘开窍。");
    }

    // ---------------- 重抽次数设置 ----------------
    private void OnRerollCfg(long idx)
    {
        GuWheelConfig.RerollIndex = (int)idx;
        GuWheelConfig.Save();
        ApplyRerollCfg();
        Say("[color=#2471A3]▸ 重抽次数已设为【" + GuWheelConfig.RerollLabel + "】（本局立即生效）[/color]",
            "重抽次数设为 " + GuWheelConfig.RerollLabel);
    }

    private void ApplyRerollCfg()
    {
        _rerollMaxCfg = GuWheelConfig.RerollMax;
        _rerollLeft = _rerollMaxCfg;
        RefreshRerollBtn();
        // 开转过之后就不让中途改（避免刷次数），改完这局剩下的盘也不再变动
        _optReroll.Disabled = _anySpin;
    }

    private void RefreshRerollBtn()
    {
        _btnReroll.Text = _rerollLeft < 0 ? "重抽 ∞" : "重抽 " + _rerollLeft + "/" + _rerollMaxCfg;
        _btnReroll.Disabled = _phase != Phase.Landed || (_rerollLeft == 0);
    }

    // ---------------- 流程定义 ----------------
    private void BuildSteps()
    {
        _steps.Add(new Step { Build = GuWheelData.AgeWheel, Commit = (p, s) =>
        {
            int age = int.Parse(s.Label.Split(' ')[0]);
            p._work.Age = age;
            p._work.Life = Math.Max(1, 100 - Math.Max(age, 16));
            p.Say("▸ 年龄盘（定寿元） →【" + age + " 岁 · 寿元 " + p._work.Life + "】");
        }});
        _steps.Add(new Step { Build = GuWheelData.TalWheel, Commit = (p, s) =>
        {
            p._work.Tal = s.Label;
            p.Say("▸ 才情盘 →【" + s.Label + "】（流派上限 " + GuWheelData.SchoolCap(s.Label) + " 道）");
        }});
        _steps.Add(new Step { Build = GuWheelData.DaoWheel, Commit = (p, s) =>
        {
            p._work.Dao = s.Label;
            p.Say("▸ 道心盘 →【" + s.Label + "】");
        }});
        _steps.Add(new Step { Build = GuWheelData.MorWheel, Commit = (p, s) =>
        {
            p._work.Mor = s.Label;
            p.Say("▸ 道德盘 →【" + s.Label + "】");
        }});
        _steps.Add(new Step { Build = GuWheelData.AptWheel, Commit = (p, s) =>
        {
            p._work.Apt = s.Label;
            if (s.Label == "十绝体")
            {
                p._work.AptBody = GuWheelData.ShiJueTi[p._rng.Next(GuWheelData.ShiJueTi.Length)];
                p.Say("[color=#D4AF37]▸ 空窍资质盘 →【十绝体 · " + p._work.AptBody + "】" + GuWheelData.ShiJueTiNote(p._work.AptBody) + "[/color]");
            }
            else p.Say("▸ 空窍资质盘 →【" + s.Label + "】（真元上限 " + GuWheelState.StarCapOf(p._work) + "）");
        }});
        // 蛊师等级盘（定境界）已按用户要求（2026-11-25）删除：不再抽境界，属性框固定显示「凡人」。
        _steps.Add(new Step { Build = GuWheelData.TianYiWheel, Commit = (p, s) =>
        {
            p._work.TianYi = s.Label;
            p.Say("▸ 天意眷顾盘 →【" + s.Label + "】");
            if (p._work.Apt == "十绝体")
            {
                p._work.TianYi = "微眷";
                p.Say("[color=#6C3483]▸ 十绝体气运上限为零，天意眷顾归为【微眷】。[/color]");
            }
        }});
    }

    private void LoadStep()
    {
        _cur = _steps[_stepIdx].Build();
        _title.Text = _cur.Name + "　（" + (_stepIdx + 1) + "/" + _steps.Count + "）";
        _phase = Phase.Idle;
        _pendingIdx = -1;
        _btnSpin.Disabled = false;
        _btnSpin.Text = "开 转";
        _btnSkip.Visible = true;
        _btnSkip.Disabled = false;
        _btnNext.Disabled = true;
        _btnNext.Text = _stepIdx + 1 < _steps.Count ? "下一盘" : "踏 上 修 行 路";
        RefreshRerollBtn();
        _wheelArea.QueueRedraw();
    }

    // ---------------- 旋转 ----------------
    private void Spin()
    {
        if (_phase != Phase.Idle) return;
        _anySpin = true;
        _optReroll.Disabled = true;   // 开转后锁定设置
        _pendingIdx = GuWheelData.WeightedPick(_cur.Sectors, _rng);
        StartRotation();
    }

    private void Reroll()
    {
        if (_phase != Phase.Landed || _rerollLeft == 0) return;
        if (_rerollLeft > 0) _rerollLeft--;
        _work.RerollUsed++;
        _pendingIdx = GuWheelData.WeightedPick(_cur.Sectors, _rng);
        Say("[color=#2471A3]▸ " + _cur.Name + " 重抽" + (_rerollLeft < 0 ? "（无限次）" : "（余 " + _rerollLeft + " 次）") + "[/color]",
            _cur.Name + " 重抽");
        StartRotation();
    }

    private void Next()
    {
        // BUGFIX 2026-11-25：全部盘转完后（Done）此按钮即「踏上修行路」，点击应关闭转盘；
        // 此前只有键盘回车走了 Done 分支，鼠标点击被 Landed 判断吞掉 → 点了没动静、
        // 且全屏层一直盖住底下游戏界面（先古之民等选项也点不到）。
        if (_phase == Phase.Done) { OpenRite(); return; }
        if (_phase != Phase.Landed) return;
        if (_stepIdx + 1 < _steps.Count) { _stepIdx++; LoadStep(); }
        else FinishAll();
    }

    private void StartRotation()
    {
        // 扇区角跨度按权重比例 → 终角要让目标扇区中心对准正上方的指针
        double total = 0;
        foreach (GuSector s in _cur.Sectors) total += s.W;
        double acc = 0;
        for (int i = 0; i < _pendingIdx; i++) acc += _cur.Sectors[i].W;
        float center = (float)((acc + _cur.Sectors[_pendingIdx].W / 2) / total * Math.PI * 2);

        float target = -Mathf.Pi / 2 - center;
        float from = _rot % (Mathf.Pi * 2);
        float delta = target - from;
        while (delta < Mathf.Pi * 6) delta += Mathf.Pi * 2;

        _rotFrom = from; _rotTo = from + delta; _rotT = 0;
        _rotDur = _fast ? 0.6f : 2.2f;
        _phase = Phase.Spinning;
        _btnSpin.Disabled = true;
        _btnNext.Disabled = true;
        RefreshRerollBtn();
    }

    public override void _Process(double delta)
    {
        if (_phase == Phase.Spinning)
        {
            _rotT += (float)delta / _rotDur;
            if (_rotT >= 1f)
            {
                _rotT = 1f; _rot = _rotTo;
                Land();
            }
            else
            {
                float e = 1f - Mathf.Pow(1f - _rotT, 3f);   // ease-out cubic
                _rot = _rotFrom + (_rotTo - _rotFrom) * e;
            }
            _wheelArea.QueueRedraw();
        }
        if (_autoDelay >= 0)
        {
            _autoDelay -= delta;
            if (_autoDelay < 0) { _autoDelay = -1; TryAuto(); }
        }
    }

    private void Land()
    {
        _phase = Phase.Landed;
        _steps[_stepIdx].Commit(this, _cur.Sectors[_pendingIdx]);
        _btnSpin.Disabled = true;
        RefreshRerollBtn();
        // 停在这里等你决定：重抽 or 下一盘（AUTO 才自动往前）
        _btnNext.Disabled = false;
        _btnNext.GrabFocus();
        _wheelArea.QueueRedraw();
        if (_auto) _autoDelay = 0.45;
    }

    private void TryAuto()
    {
        if (!_auto) return;
        if (_phase == Phase.Idle) Spin();
        else if (_phase == Phase.Landed) Next();     // AUTO 不用重抽，直接推进（照抄 HTML）
    }

    private void FinishAll()
    {
        _phase = Phase.Done;
        _work.Log.Clear();
        _work.Log.AddRange(_plain);
        Say("[color=#D4AF37]══ 命数已定 ══[/color]", "══ 命数已定 ══");
        Say("寿元【" + _work.Life + "】　天意【" + _work.TianYi + "】",
            "寿元 " + _work.Life + "，天意 " + _work.TianYi);
        Say("才情【" + _work.Tal + "】　道心【" + _work.Dao + "】　道德【" + _work.Mor + "】　资质【" +
            (_work.AptBody.Length > 0 ? "十绝体·" + _work.AptBody : _work.Apt) + "】",
            "才情 " + _work.Tal + "，道心 " + _work.Dao + "，道德 " + _work.Mor + "，资质 " + _work.Apt);
        Say("真元上限【" + GuWheelState.StarCapOf(_work) + "】　共重抽 " + _work.RerollUsed + " 次",
            "真元上限 " + GuWheelState.StarCapOf(_work));
        Say("[color=#8C8C8C]按 F9 可随时查看命数属性框。[/color]", "");
        _btnSpin.Visible = false; _btnReroll.Visible = false; _btnAuto.Visible = false;
        _btnFast.Visible = false; _btnSkip.Visible = false; _optReroll.Disabled = true;
        _btnNext.Text = "踏 上 修 行 路";
        _btnNext.Disabled = false;
        _btnNext.GrabFocus();
        SaveNow();
        // 2026-11-27：寿元落定 → 写入经济账本作为基线（此后十绝体 -33%、每层 -1 都在账本结算，
        // F9 面板统一读账本）。BodyPaid 标记保证每局只落一次。
        try
        {
            if (GuEconomy.BodyPaid.Add("wheel:life"))
            {
                GuEconomy.ShouYuanCap = _work.Life;
                GuEconomy.ShouYuan = _work.Life;
                GuEconomy.Save();
                GD.Print("[蛊界转盘] 寿元落定 → 账本基线 " + _work.Life);
                // 用户 2026-11-27：寿元为 0 一律判定游戏失败（含开局摇出 0 寿元）。
                // 此处刚选完命数、多半在地图界面，判死场景不安全 → 记待处理，
                // 首场战斗第一个回合开始时由 GuEcoTurnStartPatch 兜底执行。
                GuShouYuanDeath.Check("命数面板寿元 " + _work.Life, safeNow: false);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 寿元账本同步失败: " + e.Message); }
        // 资质=十绝体 → 自动获得对应体质遗物（用户 2026-11-26）
        try
        {
            if (_work.Apt == "十绝体" && _work.AptBody.Length > 0)
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var pl = rm is not null && rm.IsInProgress
                    ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
                GuBodyGrant.Grant(pl, _work.AptBody);
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 十绝体遗物发放失败: " + e.Message); }
    }

    private void SaveNow()
    {
        try
        {
            string seed = GuWheelState.CurrentSeed;
            if (seed.Length == 0)
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                if (rm is not null && rm.IsInProgress)
                    seed = rm.DebugOnlyGetState()?.Rng?.StringSeed ?? "";
            }
            _work.Log.Clear();
            _work.Log.AddRange(_plain);
            GuWheelState.Save(_work, seed);
        }
        catch (Exception e) { GD.PrintErr("[蛊界转盘] 命数保存失败: " + e.Message); }
    }

    private void ToggleAuto()
    {
        _auto = !_auto;
        _btnAuto.Text = _auto ? "AUTO·开" : "AUTO";
        if (_auto) _autoDelay = 0.2;
    }

    private void ToggleFast()
    {
        _fast = !_fast;
        _btnFast.Text = _fast ? "快·开" : "快";
    }

    /// <summary>
    /// 跳过转盘演出：当前盘（未抽则按同一加权随机抽、抽好则把旋转拨到终点）立刻落定，
    /// 之后每盘都不播旋转动画直接结算，最后直接进入“命数已定”。
    /// 只省动画，不改概率与结算规则（抽签仍走 GuWheelData.WeightedPick / 各盘 Commit）。
    /// </summary>
    private void SkipShow()
    {
        if (_phase == Phase.Done) return;
        _anySpin = true;
        _optReroll.Disabled = true;
        _autoDelay = -1;   // 取消 AUTO 的延时推进，避免与跳过抢流程

        // 当前盘
        if (_phase == Phase.Spinning) { _rotT = 1f; _rot = _rotTo; Land(); }
        else if (_phase == Phase.Idle)
        {
            _pendingIdx = GuWheelData.WeightedPick(_cur.Sectors, _rng);
            StartRotation();
            _rotT = 1f; _rot = _rotTo;
            Land();
        }

        // 剩余各盘：换盘 → 同一加权随机 → 不播动画直接落定
        while (_stepIdx + 1 < _steps.Count)
        {
            _stepIdx++;
            LoadStep();
            _pendingIdx = GuWheelData.WeightedPick(_cur.Sectors, _rng);
            StartRotation();
            _rotT = 1f; _rot = _rotTo;
            Land();
        }
        FinishAll();
    }

    // ---------------- 键盘 ----------------
    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey k || !k.Pressed || k.Echo) return;
        if (_phase == Phase.Done)
        {
            if (k.Keycode == Key.Enter || k.Keycode == Key.KpEnter) { OpenRite(); GetViewport()?.SetInputAsHandled(); }
            return;
        }
        switch (k.Keycode)
        {
            case Key.Space: Spin(); GetViewport()?.SetInputAsHandled(); break;
            case Key.R: Reroll(); GetViewport()?.SetInputAsHandled(); break;
            case Key.S: SkipShow(); GetViewport()?.SetInputAsHandled(); break;
            case Key.Enter:
            case Key.KpEnter: Next(); GetViewport()?.SetInputAsHandled(); break;
        }
    }

    /// <summary>转盘落定后弹出开窍演出；演完（含取名）再关闭转盘层。</summary>
    private void OpenRite()
    {
        if (_riteLayer is not null && GodotObject.IsInstanceValid(_riteLayer)) return;
        var tree = GetTree();
        if (tree?.Root is null) return;

        var layer = new CanvasLayer { Layer = 101 };
        var rite = new HopeGuRiteScreen { CustomMinimumSize = Size };
        rite.PendingApt = _work.Apt;                 // 资质交给演出自己在 _Ready 接手（挂层前同步 StartRite 会 NRE）
        rite.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        rite.Finished += OnRiteFinished;
        layer.AddChild(rite);
        _riteLayer = layer;
        // busy 期不能直接 AddChild：走 CallDeferred 幂等挂载；StartRite 由 _Ready 接手，不在挂载前同步调
        tree.Root.CallDeferred(Node.MethodName.AddChild, layer);
    }

    /// <summary>演出完成：回写名号与最终结果，释放演出层后关闭转盘。</summary>
    private void OnRiteFinished(int fen, int stacks, string name)
    {
        // 名号仅落我方存档与 HUD/叙事显示，不写本体玩家显示名；资质以转盘七档为准，演出不覆盖。
        _work.Name = name;
        SaveNow();
        if (_riteLayer is not null && GodotObject.IsInstanceValid(_riteLayer))
            _riteLayer.QueueFree();
        _riteLayer = null;
        CloseSelf();
    }

    private void CloseSelf()
    {
        SaveNow();
        Action? cb = Closed;
        Closed = null;
        cb?.Invoke();
    }

    // ---------------- 文本 ----------------
    private void Say(string bbcode, string? plain = null)
    {
        _log.AppendText(bbcode + "\n");
        if (plain is not null && plain.Length > 0) _plain.Add(plain);
    }

    // ---------------- 供绘制控件读 ----------------
    internal float Rot => _rot;
    internal GuWheel Cur => _cur;
    internal bool Spinning => _phase == Phase.Spinning;
    internal int LandedIdx => _phase == Phase.Landed || _phase == Phase.Done ? _pendingIdx : -1;

    // ---------------- 小件 ----------------
    private static Label MkLabel(string text, int size, Color c)
    {
        var l = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", c);
        return l;
    }

    private static Button MkBtn(string text)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(118, 42) };
        b.AddThemeFontSizeOverride("font_size", 18);
        return b;
    }
}

// =====================================================================
// 属性框（仿 MC 百科金框卷轴风：两列彩色字段，F9 开关）
// =====================================================================
public sealed partial class GuAttrPanel : Control
{
    private readonly PanelContainer _box;
    private readonly GridContainer _grid;
    private bool _shown;

    public GuAttrPanel()
    {
        // 根 Control 常驻可见（否则隐藏后收不到 F9），只切换里面的 _box
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;   // 绝不挡游戏操作

        _box = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _box.SetAnchorsPreset(LayoutPreset.Center);
        _box.CustomMinimumSize = new Vector2(620, 0);
        var sb = new StyleBoxFlat
        {
            BgColor = new Color(0.10f, 0.07f, 0.05f, 0.96f),
            BorderColor = new Color(0.83f, 0.69f, 0.22f),
            CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12,
            CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12
        };
        sb.SetBorderWidthAll(3);
        sb.SetContentMarginAll(24);
        _box.AddThemeStyleboxOverride("panel", sb);
        AddChild(_box);

        var vbox = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        vbox.AddThemeConstantOverride("separation", 8);
        _box.AddChild(vbox);

        var title = new Label { Text = "── 蛊师命数 ──", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        title.AddThemeFontSizeOverride("font_size", 24);
        title.AddThemeColorOverride("font_color", new Color(0.83f, 0.69f, 0.22f));
        vbox.AddChild(title);
        vbox.AddChild(new HSeparator());

        _grid = new GridContainer { Columns = 4, MouseFilter = MouseFilterEnum.Ignore };
        _grid.AddThemeConstantOverride("h_separation", 10);
        _grid.AddThemeConstantOverride("v_separation", 5);
        vbox.AddChild(_grid);

        vbox.AddChild(new HSeparator());
        var note = new Label
        {
            Text = "F9 开合 · 数据来自开局「蛊界转盘」",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        note.AddThemeFontSizeOverride("font_size", 13);
        note.AddThemeColorOverride("font_color", new Color(0.62f, 0.56f, 0.45f));
        vbox.AddChild(note);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey k || !k.Pressed || k.Echo || k.Keycode != Key.F9) return;
        GetViewport()?.SetInputAsHandled();
        if (!_shown)
        {
            if (GuWheelState.Current is null)
            {
                GD.Print("[蛊界转盘] F9：本局还没有命数数据（没走过开局转盘）");
                return;
            }
            Rebuild();
        }
        _shown = !_shown;
        _box.Visible = _shown;
    }

    private void Rebuild()
    {
        foreach (Node ch in _grid.GetChildren()) { _grid.RemoveChild(ch); ch.QueueFree(); }
        GuRollResult? r = GuWheelState.Current;
        if (r is null) return;

        var fields = new List<(string K, string V, Color C)>
        {
            ("名号", r.Name.Length > 0 ? r.Name : "无名蛊师", Gold),
            ("性别", "男", White),
            ("生命", "20", White),
            ("真元上限", GuWheelState.StarCapOf(r).ToString(), Cyan),
            ("精力", "100", White),
            ("魂魄", "100", White),
            // 寿元读经济账本（十绝体 -33%、每层 -1 都在这里结算），不再读转盘落定的静态值
            ("寿元", GuEconomy.ShouYuan + "/" + GuEconomy.ShouYuanCap, Green),
            ("人气", "1", White),
            ("境界", RealmNow(), Gold),   // 2026-11-27 用户要求：境界随转数变化（一转到九转）
            ("体质", r.AptBody.Length > 0 ? r.AptBody : "无", r.AptBody.Length > 0 ? Gold : Gray),
            ("资质", r.Apt, r.Apt == "十绝体" ? Gold : r.Apt == "未开窍" ? Red : Cyan),
            ("才情", r.Tal, Grade(r.Tal)),
            ("道心", r.Dao, Grade(r.Dao)),
            ("道德", r.Mor, Grade(r.Mor)),
            ("气运", r.TianYi, r.TianYi == "钟爱" ? Gold : r.TianYi == "眷顾" ? Green : Gray),
            ("地域", "南疆", White),
            ("念头", "2.7", White),
        };

        // 两列布局：每行 2 个字段（名 + 值 ×2 = 4 格）
        for (int i = 0; i < fields.Count; i += 2)
        {
            AddField(fields[i]);
            if (i + 1 < fields.Count) AddField(fields[i + 1]);
            else { _grid.AddChild(Mk("", White)); _grid.AddChild(Mk("", White)); }
        }
    }

    /// <summary>境界名（用户 2026-11-27 要求动态）：1~5 转=N转·凡人，6~8 转=N转·蛊仙，9 转=九转·尊者。</summary>
    private static string RealmNow()
    {
        int rk = GuEconomy.Rank;
        if (rk < 1) return "未开窍";
        if (rk > 9) rk = 9;
        string t = "一二三四五六七八九"[rk - 1] + "转";
        return rk switch { < 6 => t + " · 凡人", < 9 => t + " · 蛊仙", _ => "九转 · 尊者" };
    }

    private void AddField((string K, string V, Color C) f)
    {
        _grid.AddChild(Mk(f.K + ": ", new Color(0.76f, 0.69f, 0.52f)));
        var v = Mk(f.V, f.C);
        v.CustomMinimumSize = new Vector2(140, 0);
        _grid.AddChild(v);
    }

    private static Label Mk(string t, Color c)
    {
        var l = new Label { Text = t, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", 18);
        l.AddThemeColorOverride("font_color", c);
        return l;
    }

    private static readonly Color White = new(0.92f, 0.90f, 0.85f);
    private static readonly Color Gold = new(0.83f, 0.69f, 0.22f);
    private static readonly Color Green = new(0.28f, 0.75f, 0.40f);
    private static readonly Color Red = new(0.85f, 0.30f, 0.25f);
    private static readonly Color Cyan = new(0.42f, 0.74f, 0.87f);
    private static readonly Color Gray = new(0.60f, 0.60f, 0.60f);

    private static Color Grade(string g) => g switch
    {
        "EX" or "SSS" => Gold,
        "SS" or "S" => Green,
        "A" or "B" => Cyan,
        "C" or "D" => White,
        _ => Red
    };
}
