// 成尊劫面板（2026-11-29 第36轮）：5 条横向进度条，每条一个区域，游标自动来回。
// 交互同「三气平衡」：点击左键或按空格落定当前条，落点落在该条平衡区内即算通过该区域。
//
// 难度设计（用户要「每次都要大变，要有难度」）：
//   · **每次开局平衡区位置与宽度都随机重掷**（含宽度随机收窄）⇒ 不能凭肌肉记忆；
//   · 平衡区宽度随「已通过数」递减（越到后面越窄），且各区域基础宽度不同：
//       混沌小难 / 混沌大难 = 最窄（禁区，必须过，所以最难）
//       混沌归墟 / 法则崩解 / 寿蛊消失 = 中等
//   · 游标速度逐条加快。
//
// 规则（用户确认的口径）：
//   · 整场**总限时 5 秒**，超时=失败=直接死（无视复活）；
//   · 通过判据 = 任意 3 个，**且必须包含「混沌小难」与「混沌大难」**；
//   · 5 秒到点时若未达成 → 即便过了 3 个但缺禁区，也算失败；
//   · ESC 中途退出 = 延迟渡劫，不致死（面板 Close(false) 且不结算）。
//
// ⚠ Godot 派生类必须 partial 且不能嵌套。
#nullable enable
using System;
using System.Collections.Generic;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>成尊劫面板：5 条区域进度条 + 总倒计时。</summary>
public sealed partial class GuChengZunPanel : Control
{
    /// <summary>回调：true=渡劫成功；false=失败（致死）或中途退出（由外层区分）。</summary>
    internal Action<bool>? Closed;

    /// <summary>★用户主动 ESC 退出（＝延迟渡劫，不致死）。外层据此区分「失败致死」与「改日再来」。</summary>
    internal bool Cancelled;

    private readonly decimal _baseMaxHp;

    // ── 每个区域的运行态 ──
    private sealed class Bar
    {
        internal string Name = "";
        internal bool MustPass;          // 是否禁区（混沌小难/混沌大难）
        internal float Center;           // 平衡区中心 0..1
        internal float Half;             // 平衡区半宽
        internal float Cursor;           // 游标 0..1
        internal float Dir = 1f;
        internal float Speed;
        internal bool Done;              // 已落定
        internal bool Passed;            // 落定是否命中
        internal Control? Node;
        internal ColorRect? ZoneRect;
        internal ColorRect? CursorRect;
        internal Label? StateLabel;
    }

    private readonly List<Bar> _bars = new();
    private readonly Random _rnd = new();

    private double _left;                // 剩余秒数
    private bool _finished;
    private bool _draining;

    // 颜色
    private static readonly Color CInk = new(0.16f, 0.13f, 0.11f);
    private static readonly Color CPaper = new(0.05f, 0.04f, 0.06f);
    private static readonly Color CSeal = new(0.62f, 0.13f, 0.12f);
    private static readonly Color CGold = new(0.83f, 0.69f, 0.22f);
    private static readonly Color CZone = new(0.20f, 0.55f, 0.30f);
    private static readonly Color CZoneMust = new(0.55f, 0.35f, 0.10f);
    private static readonly Color CMute = new(0.60f, 0.56f, 0.48f);

    private Label _timer = null!;
    private Label _progress = null!;
    private Label _hint = null!;

    public GuChengZunPanel(decimal baseMaxHp)
    {
        _baseMaxHp = baseMaxHp;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var bg = new ColorRect { Color = CPaper, MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var head = new ColorRect { Color = CSeal };
        head.SetAnchorsPreset(LayoutPreset.TopWide);
        head.OffsetBottom = 78;
        head.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(head);

        var title = new Label
        {
            Text = "成 尊 劫",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 34);
        title.AddThemeColorOverride("font_color", new Color(0.97f, 0.94f, 0.86f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 6; title.OffsetBottom = 46;
        AddChild(title);

        _timer = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _timer.AddThemeFontSizeOverride("font_size", 20);
        _timer.AddThemeColorOverride("font_color", new Color(0.98f, 0.85f, 0.55f));
        _timer.SetAnchorsPreset(LayoutPreset.TopWide);
        _timer.OffsetTop = 48; _timer.OffsetBottom = 76;
        AddChild(_timer);

        _progress = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _progress.AddThemeFontSizeOverride("font_size", 17);
        _progress.AddThemeColorOverride("font_color", CGold);
        _progress.SetAnchorsPreset(LayoutPreset.TopWide);
        _progress.OffsetTop = 86; _progress.OffsetBottom = 112;
        AddChild(_progress);

        // 5 条区域
        var box = new VBoxContainer();
        box.SetAnchorsPreset(LayoutPreset.FullRect);
        box.OffsetLeft = 90; box.OffsetRight = -90;
        box.OffsetTop = 130; box.OffsetBottom = -110;
        box.AddThemeConstantOverride("separation", 14);
        AddChild(box);

        float[] baseSpeeds = { 0.85f, 0.95f, 1.05f, 1.15f, 1.30f };
        // 基础半宽：禁区最窄
        float[] baseHalf = { 0.055f, 0.085f, 0.085f, 0.085f, 0.050f };

        for (int i = 0; i < GuChengZunTribulation.Zones.Length; i++)
        {
            string zoneName = GuChengZunTribulation.Zones[i];
            bool must = zoneName == GuChengZunTribulation.MustPassA
                     || zoneName == GuChengZunTribulation.MustPassB;
            var bar = new Bar
            {
                Name = zoneName,
                MustPass = must,
                Speed = baseSpeeds[i],
            };
            // ★每次随机大变：中心全幅随机，半宽在基础值上下浮动（禁区更窄）
            bar.Center = 0.22f + (float)_rnd.NextDouble() * 0.56f;
            bar.Half = baseHalf[i] * (0.8f + (float)_rnd.NextDouble() * 0.5f);
            bar.Cursor = (float)_rnd.NextDouble();
            bar.Dir = _rnd.Next(2) == 0 ? -1f : 1f;

            BuildBar(box, bar, 56f);
            _bars.Add(bar);
        }

        _hint = new Label
        {
            Text = "左键 / 空格 = 落定当前标尺　·　ESC = 暂时退出（可延迟再来，不致死）\n"
                 + "通过 3 个区域且必须含「混沌小难」与「混沌大难」；5 秒内未达成 = 身死道消，无视复活",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _hint.AddThemeFontSizeOverride("font_size", 13);
        _hint.AddThemeColorOverride("font_color", CMute);
        _hint.SetAnchorsPreset(LayoutPreset.BottomWide);
        _hint.OffsetLeft = 60; _hint.OffsetRight = -60;
        _hint.OffsetTop = -96; _hint.OffsetBottom = -14;
        AddChild(_hint);

        _left = GuChengZunTribulation.TotalSeconds;
        RefreshProgress();
    }

    private void BuildBar(Container parent, Bar bar, float height)
    {
        var row = new VBoxContainer();
        row.AddThemeConstantOverride("separation", 2);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 10);
        var name = new Label { Text = bar.Name, CustomMinimumSize = new Vector2(110, 0) };
        name.AddThemeFontSizeOverride("font_size", 17);
        name.AddThemeColorOverride("font_color", bar.MustPass ? new Color(0.95f, 0.62f, 0.35f) : CGold);
        head.AddChild(name);

        var tag = new Label { Text = bar.MustPass ? "【禁区·必须通过】" : "【可选】" };
        tag.AddThemeFontSizeOverride("font_size", 13);
        tag.AddThemeColorOverride("font_color", bar.MustPass ? CSeal : CMute);
        head.AddChild(tag);

        bar.StateLabel = new Label { Text = "未落定" };
        bar.StateLabel.AddThemeFontSizeOverride("font_size", 13);
        bar.StateLabel.AddThemeColorOverride("font_color", CMute);
        head.AddChild(bar.StateLabel);

        row.AddChild(head);

        // 条本体
        var track = new Control { CustomMinimumSize = new Vector2(0, height), MouseFilter = MouseFilterEnum.Ignore };
        row.AddChild(track);

        var trackBg = new ColorRect { Color = new Color(0.13f, 0.12f, 0.14f) };
        trackBg.SetAnchorsPreset(LayoutPreset.FullRect);
        trackBg.MouseFilter = MouseFilterEnum.Ignore;
        track.AddChild(trackBg);

        bar.ZoneRect = new ColorRect
        {
            Color = bar.MustPass ? CZoneMust : CZone,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        bar.ZoneRect.SetAnchorsPreset(LayoutPreset.FullRect);
        track.AddChild(bar.ZoneRect);

        bar.CursorRect = new ColorRect
        {
            Color = new Color(0.98f, 0.93f, 0.70f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        bar.CursorRect.SetAnchorsPreset(LayoutPreset.FullRect);
        track.AddChild(bar.CursorRect);

        bar.Node = track;
        parent.AddChild(row);
    }

    /// <summary>把 0..1 的比例换算成 track 内的像素矩形（每帧随尺寸变化重算，窗口缩放不错位）。</summary>
    private static void PlaceRect(ColorRect rect, Control track, float from01, float to01)
    {
        float w = track.Size.X;
        float h = track.Size.Y;
        float x0 = Mathf.Clamp(from01, 0f, 1f) * w;
        float x1 = Mathf.Clamp(to01, 0f, 1f) * w;
        rect.Position = new Vector2(x0, 0);
        rect.Size = new Vector2(Math.Max(2f, x1 - x0), h);
    }

    public override void _Process(double delta)
    {
        if (_finished) return;

        // ── 总倒计时 ──
        _left -= delta;
        _timer.Text = "剩余 " + Math.Max(0f, (float)_left).ToString("0.0") + " 秒　·　每秒 -"
                    + GuChengZunTribulation.PerSecondDamage() + " 生命与最大体力";

        // ── 每秒结算扣血/扣上限 ──
        if (_left <= 0)
        {
            Finish(false);
            return;
        }
        TickDrain(delta);

        // ── 游标运动 ──
        foreach (var bar in _bars)
        {
            if (bar.Done || bar.Node is null) continue;
            bar.Cursor += bar.Dir * bar.Speed * (float)delta;
            if (bar.Cursor >= 1f) { bar.Cursor = 1f; bar.Dir = -1f; }
            else if (bar.Cursor <= 0f) { bar.Cursor = 0f; bar.Dir = 1f; }

            PlaceRect(bar.ZoneRect!, bar.Node, bar.Center - bar.Half, bar.Center + bar.Half);
            PlaceRect(bar.CursorRect!, bar.Node, bar.Cursor - 0.006f, bar.Cursor + 0.006f);
        }

        // 全部落定 → 立刻判定
        if (_bars.TrueForAll(b => b.Done)) Finish(JudgePass());
    }

    private double _drainAcc;

    private void TickDrain(double delta)
    {
        _drainAcc += delta;
        while (_drainAcc >= 1.0)
        {
            _drainAcc -= 1.0;
            if (!_draining)
            {
                _draining = true;
                _ = DrainAsync();
            }
        }
    }

    private async System.Threading.Tasks.Task DrainAsync()
    {
        try { await GuChengZunTribulation.DrainOnce(); }
        catch (Exception e) { GD.PrintErr("[成尊劫] 扣血失败: " + e.Message); }
        finally { _draining = false; }
    }

    /// <summary>落定当前第一个未落定的区域。</summary>
    private void LandNext()
    {
        if (_finished) return;
        Bar? bar = _bars.Find(b => !b.Done);
        if (bar is null) return;

        bar.Done = true;
        bar.Passed = Math.Abs(bar.Cursor - bar.Center) <= bar.Half;

        // 落定后把该条游标染绿/红并停住
        if (bar.CursorRect is not null)
            bar.CursorRect.Color = bar.Passed ? new Color(0.55f, 0.95f, 0.55f) : new Color(0.95f, 0.35f, 0.35f);
        if (bar.StateLabel is not null)
        {
            bar.StateLabel.Text = bar.Passed ? "▸ 已渡" : "▸ 失手";
            bar.StateLabel.AddThemeColorOverride("font_color",
                bar.Passed ? new Color(0.55f, 0.95f, 0.55f) : new Color(0.95f, 0.45f, 0.45f));
        }

        // 难度递增：后面的区域平衡区再收窄一点（"每次都要大变，要有难度"）
        foreach (var b in _bars)
            if (!b.Done) b.Half = Math.Max(0.022f, b.Half * 0.92f);

        RefreshProgress();
    }

    private void RefreshProgress()
    {
        int passed = _bars.Count(b => b.Done && b.Passed);
        bool hasA = _bars.Exists(b => b.Done && b.Passed && b.Name == GuChengZunTribulation.MustPassA);
        bool hasB = _bars.Exists(b => b.Done && b.Passed && b.Name == GuChengZunTribulation.MustPassB);
        _progress.Text = "已通过 " + passed + " / " + GuChengZunTribulation.NeedPass
                       + "　·　混沌小难 " + (hasA ? "✔" : "✘")
                       + "　混沌大难 " + (hasB ? "✔" : "✘");
    }

    /// <summary>判定：任意 3 个通过，且必须含混沌小难 + 混沌大难。</summary>
    private bool JudgePass()
    {
        int passed = _bars.Count(b => b.Done && b.Passed);
        bool hasA = _bars.Exists(b => b.Done && b.Passed && b.Name == GuChengZunTribulation.MustPassA);
        bool hasB = _bars.Exists(b => b.Done && b.Passed && b.Name == GuChengZunTribulation.MustPassB);
        bool ok = passed >= GuChengZunTribulation.NeedPass && hasA && hasB;
        GD.Print("[成尊劫] 判定：通过 " + passed + " 个，混沌小难 " + (hasA ? "过" : "未过")
                 + "，混沌大难 " + (hasB ? "过" : "未过") + " → " + (ok ? "渡劫成功" : "渡劫失败"));
        return ok;
    }

    private void Finish(bool ok)
    {
        if (_finished) return;
        _finished = true;
        SetProcess(false);
        Closed?.Invoke(ok);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (_finished) return;
        if (e is InputEventKey k && k.Pressed && !k.Echo)
        {
            if (k.Keycode == Key.Escape)
            {
                // ★中途退出 = 延迟渡劫，不致死。外层收到 false 但要求"未结算"时不处决。
                GD.Print("[成尊劫] 中途退出，延迟渡劫（不致死）");
                _finished = true;
                Cancelled = true;
                SetProcess(false);
                Closed?.Invoke(false);
                GetViewport()?.SetInputAsHandled();
                return;
            }
            if (k.Keycode == Key.Space || k.Keycode == Key.Enter)
            {
                LandNext();
                GetViewport()?.SetInputAsHandled();
            }
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (_finished) return;
        if (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
        {
            LandNext();
            AcceptEvent();
        }
    }
}