#nullable enable
// 选星界面（R472，2026-12-19）
//
// 为什么自建：本体 `MegaCrit.Sts2.Core.Commands.CardSelectCmd` 只能选**卡**（FromSimpleGrid /
// FromCombatPile / FromDeck* 全都要 CardModel），`RelicSelectCmd` 只能选遗物，
// 没有「给一堆非卡对象让玩家挑一个」的通用命令（已 `ilspycmd -t` 核过 16 个公开方法）。
// 所以「点亮哪一颗星」只能自己画一屏按钮 —— 工程里已有大量同款先例
// （GuDaoHenPanel / GuConfigPanel / GuFuDiPanel 都是 CanvasLayer + Control 全屏面板）。
//
// 交互口径（与卡面文本一致）：
//   · 候选 > 1 → 弹面板，玩家点一颗；单候选取消弹面板直接返回（避免无意义点击）
//   · 25 秒不点 → 自动选第一颗并留日志，绝不允许把战斗卡死在这里
//   · 面板还开着又来一次请求（连锁出牌）→ 直接给第一颗，不叠面板
#nullable disable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using GuShiXing;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>「点亮哪一颗星」的一屏按钮选择界面。</summary>
public sealed partial class GuSealPickPanel : Control
{
    private const double TimeoutSeconds = 25.0;

    private static TaskCompletionSource<SealKind?>? _tcs;
    private static GuSealPickPanel? _inst;
    private static CanvasLayer? _layer;
    private static SealKind[] _cands = Array.Empty<SealKind>();

    private double _elapsed;
    private Label? _tip;
    private string _prompt = "";
    private int _count = 1;

    public GuSealPickPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
    }

    /// <summary>请求玩家从候选里点亮一颗星；面板不可用/单候选时直接返回第一颗。</summary>
    internal static async Task<SealKind?> RequestAsync(SealKind[] candidates, string prompt, int count)
    {
        if (candidates == null || candidates.Length == 0) return null;
        if (candidates.Length == 1) return candidates[0];
        if (_tcs != null)
        {
            GD.Print("[刻星] 已有选星面板在等 ⇒ 直接取第一颗");
            return candidates[0];
        }

        var tcs = new TaskCompletionSource<SealKind?>();
        _tcs = tcs;
        _cands = candidates;
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree?.Root == null) throw new Exception("SceneTree 不可用");
            _layer = new CanvasLayer { Layer = 110 };
            _inst = new GuSealPickPanel();
            _inst._prompt = prompt;
            _inst._count = count;
            _inst.Build();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            GD.Print("[刻星] 选星界面已开：" + candidates.Length + " 个候选");
        }
        catch (Exception e)
        {
            GD.PrintErr("[刻星] 选星界面打开失败，取第一颗: " + e.Message);
            tcs.TrySetResult(candidates[0]);
            _tcs = null;
        }
        return await tcs.Task;
    }

    /// <summary>外部强制收尾（离开战斗/换场时）。</summary>
    internal static void Abandon()
    {
        if (_tcs != null && _cands.Length > 0) _tcs.TrySetResult(_cands[0]);
        _tcs = null;
        Close();
    }

    private void Build()
    {
        var shade = new ColorRect { Color = new Color(0f, 0f, 0f, 0.62f), MouseFilter = MouseFilterEnum.Stop };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(shade);

        var center = new CenterContainer();
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);

        var panel = new PanelContainer();
        panel.CustomMinimumSize = new Vector2(760, 0);
        center.AddChild(panel);

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.12f, 0.11f, 0.16f, 0.98f),
            BorderColor = new Color(0.62f, 0.52f, 0.24f),
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
            ContentMarginLeft = 22, ContentMarginRight = 22,
            ContentMarginTop = 18, ContentMarginBottom = 18,
        };
        style.SetBorderWidth(Side.Top, 2);
        style.SetBorderWidth(Side.Bottom, 2);
        style.SetBorderWidth(Side.Left, 2);
        style.SetBorderWidth(Side.Right, 2);
        panel.AddThemeStyleboxOverride("panel", style);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 12);
        panel.AddChild(box);

        var title = new Label
        {
            Text = string.IsNullOrEmpty(_prompt) ? "点亮哪一颗星？" : _prompt,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 26);
        title.AddThemeColorOverride("font_color", new Color(0.97f, 0.92f, 0.80f));
        box.AddChild(title);

        var sub = new Label
        {
            Text = "本阵将点亮 " + Math.Max(1, _count) + " 颗（按演化顺序排列）",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        sub.AddThemeFontSizeOverride("font_size", 14);
        sub.AddThemeColorOverride("font_color", new Color(0.72f, 0.68f, 0.60f));
        box.AddChild(sub);

        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 10);
        box.AddChild(grid);

        foreach (SealKind k in _cands)
        {
            var btn = new Button
            {
                CustomMinimumSize = new Vector2(236, 104),
                Text = MakeButtonText(k),
                Alignment = HorizontalAlignment.Center,
            };
            btn.AddThemeFontSizeOverride("font_size", 15);
            SealKind captured = k;
            btn.Pressed += () => Resolve(captured);
            grid.AddChild(btn);
        }

        _tip = new Label
        {
            Text = "点击以点亮　·　" + TimeoutSeconds + " 秒未选则自动取第一颗",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _tip.AddThemeFontSizeOverride("font_size", 13);
        _tip.AddThemeColorOverride("font_color", new Color(0.62f, 0.58f, 0.52f));
        box.AddChild(_tip);
    }

    private static string MakeButtonText(SealKind k)
    {
        string desc = SealNames.Describe(k);
        // 按钮上只放两行：名字（带演化阶）+ 一句数值，长描述读不全就交给卡面
        string line2 = desc;
        int dot = desc.IndexOf('。');
        if (dot > 0 && dot < desc.Length - 1) line2 = desc.Substring(0, dot + 1);
        if (line2.Length > 30) line2 = line2.Substring(0, 29) + "…";
        return "第 " + SealNames.Stage(k) + " 阶　" + SealNames.Title(k) + "\n" + line2;
    }

    private void Resolve(SealKind k)
    {
        if (_tcs != null) _tcs.TrySetResult(k);
        _tcs = null;
        Close();
        GD.Print("[刻星] 玩家点亮「" + SealNames.Title(k) + "」");
    }

    private static void Close()
    {
        try { _layer?.QueueFree(); } catch { }
        _layer = null;
        _inst = null;
        _cands = Array.Empty<SealKind>();
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        if (_tip != null && _tcs != null)
        {
            int left = Math.Max(0, (int)Math.Ceiling(TimeoutSeconds - _elapsed));
            _tip.Text = "点击以点亮　·　" + left + " 秒后自动取第一颗";
        }
        if (_elapsed < TimeoutSeconds) return;
        if (_tcs != null && _cands.Length > 0)
        {
            GD.Print("[刻星] 选星超时 ⇒ 自动取第一颗「" + SealNames.Title(_cands[0]) + "」");
            if (_tcs != null) _tcs.TrySetResult(_cands[0]);
            _tcs = null;
        }
        Close();
    }
}
