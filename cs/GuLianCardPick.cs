// R197-b（2026-12-16）炼蛊六法的自绘选牌面板。
//
// ★为什么要自己画选牌，而不用本体 CardSelectCmd.FromDeckGeneric：
//   本体 FromDeckGeneric 会 Push NDeckCardSelectScreen → NCardGrid.InitGrid，
//   渲染卡格时对每张卡调 CardModel 升级态；同场只要装了 CardFusion，它的
//   FusedCard.OnUpgrade() 会命中 0.115 已改签名的 UpgradeInternal() ⇒ MissingMethodException，
//   这个异常被本体 TaskHelper.LogTaskExceptions 吞掉，选牌屏的 TaskCompletionSource 永不完成
//   ⇒ 我方 await 永久挂起 ⇒ 面板锁死（实机证据：godot.log 第 16670/16695/16698 行）。
//   自绘面板不 Push 任何本体 overlay、不渲染 NCardGrid ⇒ 根本不触发 CardFusion 的炸点，
//   且点击即时返回 ⇒ 满足用户「其他炼法也要立刻生效」。
//
// ★只读 CardModel 的纯 getter（Title / Type / Rarity / CurrentStarCost / IsUpgraded），
//   绝不碰 Upgrade / UpgradeInternal，也不写任何状态；选完只做名字回显。
//
// ★Godot 纪律：派生自 Godot 类型的类必须 partial、且不能嵌套在别的类里。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 炼蛊自绘多选面板。Ask 返回的 Task 在玩家点「确认」或取消后完成。
/// 取消（点空白 / ESC / 取消按钮）返回空表 ⇒ 调用方据此不改动任何卡。
/// min/max 控制可选张数：不足 min 时确认按钮不生效。
/// </summary>
public sealed partial class GuLianCardPick : Control
{
    private static CanvasLayer? _layer;
    private static GuLianCardPick? _inst;

    private readonly List<CardModel> _selected = new();
    private Label _count = null!;
    private TaskCompletionSource<List<CardModel>>? _tcs;
    private int _min = 1;
    private int _max = 1;

    internal static Task<List<CardModel>> Ask(string prompt, List<CardModel> deck, int min, int max)
    {
        var tcs = new TaskCompletionSource<List<CardModel>>();
        try
        {
            var root = (Engine.GetMainLoop() as SceneTree)?.Root;
            if (root is null || deck is null || deck.Count == 0)
            {
                tcs.TrySetResult(new List<CardModel>());
                return tcs.Task;
            }
            if (max < min) max = min;
            if (min < 0) min = 0;
            if (max < 1) max = 1;

            _layer = new CanvasLayer { Layer = 120 };
            _inst = new GuLianCardPick();
            _inst._tcs = tcs;
            _inst._min = min;
            _inst._max = max;
            _inst.Build(prompt, deck);
            _layer.AddChild(_inst);
            root.AddChild(_layer);
        }
        catch (Exception e)
        {
            GD.PrintErr("[炼蛊] 选牌面板失败: " + e.Message);
            tcs.TrySetResult(new List<CardModel>());
        }
        return tcs.Task;
    }

    private void Build(string prompt, List<CardModel> deck)
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        // 点背景＝取消
        var dim = new ColorRect { Color = new Color(0f, 0f, 0f, 0.82f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        dim.GuiInput += ev => { if (ev is InputEventMouseButton mb && mb.Pressed) FinishCancel(); };
        AddChild(dim);

        var title = Mk(prompt, 26, new Color(0.98f, 0.84f, 0.45f));
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 60; title.OffsetBottom = 116;
        AddChild(title);

        _count = Mk(CountText(), 18, new Color(0.92f, 0.88f, 0.78f));
        _count.SetAnchorsPreset(LayoutPreset.TopWide);
        _count.OffsetTop = 120; _count.OffsetBottom = 150;
        AddChild(_count);

        var scroll = new ScrollContainer();
        scroll.SetAnchorsPreset(LayoutPreset.Center);
        scroll.OffsetLeft = -460; scroll.OffsetRight = 460;
        scroll.OffsetTop = -250; scroll.OffsetBottom = 180;
        AddChild(scroll);

        var col = new VBoxContainer();
        col.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        col.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(col);

        foreach (CardModel c in deck)
        {
            if (c is null) continue;
            CardModel capture = c;
            var b = new Button { Text = LabelOf(c), CustomMinimumSize = new Vector2(880, 50), Alignment = HorizontalAlignment.Left };
            b.AddThemeFontSizeOverride("font_size", 18);
            b.Pressed += () => Toggle(capture, b);
            col.AddChild(b);
        }

        var row = new HBoxContainer();
        row.SetAnchorsPreset(LayoutPreset.Center);
        row.OffsetLeft = -460; row.OffsetRight = 460;
        row.OffsetTop = 200; row.OffsetBottom = 250;
        row.AddThemeConstantOverride("separation", 20);
        AddChild(row);

        var ok = new Button { Text = "确认", CustomMinimumSize = new Vector2(420, 50) };
        ok.AddThemeFontSizeOverride("font_size", 20);
        ok.AddThemeColorOverride("font_color", new Color(0.98f, 0.86f, 0.5f));
        ok.Pressed += FinishOk;
        row.AddChild(ok);

        var cancel = new Button { Text = "取消（什么都不炼）", CustomMinimumSize = new Vector2(420, 50) };
        cancel.AddThemeFontSizeOverride("font_size", 20);
        cancel.Pressed += FinishCancel;
        row.AddChild(cancel);
    }

    private string LabelOf(CardModel c)
    {
        string name = SafeName(c);
        string tag = "";
        try
        {
            int turn = GuEconomy.CardTurn(c);
            if (turn >= 1) tag += " · " + turn + "转";
            string? school = GuDaoHen.SchoolOf(c);
            if (!string.IsNullOrEmpty(school)) tag += " · " + school;
            if (c.IsUpgraded) tag += " · 已升";
        }
        catch { }
        return name + tag;
    }

    private void Toggle(CardModel c, Button b)
    {
        // ★引用比较：本体卡对象可能重写 Equals，同名两张会被判成同一张 ⇒ 必须逐实例区分。
        int idx = IndexOf(c);
        if (idx >= 0)
        {
            _selected.RemoveAt(idx);
            b.Text = LabelOf(c);
        }
        else
        {
            if (_selected.Count >= _max)
            {
                _count.Text = "最多只能选 " + _max + " 张。";
                return;
            }
            _selected.Add(c);
            b.Text = "✓ " + LabelOf(c);
        }
        _count.Text = CountText();
    }

    private int IndexOf(CardModel c)
    {
        for (int i = 0; i < _selected.Count; i++)
            if (ReferenceEquals(_selected[i], c)) return i;
        return -1;
    }

    private string CountText()
        => _min == _max
            ? "已选 " + _selected.Count + " / " + _min + " 张"
            : "已选 " + _selected.Count + " 张（需 " + _min + "~" + _max + " 张）";

    private void FinishOk()
    {
        if (_selected.Count < _min)
        {
            _count.Text = "至少要选 " + _min + " 张。";
            return;
        }
        Finish(new List<CardModel>(_selected));
    }

    private void FinishCancel() => Finish(new List<CardModel>());

    private void Finish(List<CardModel> picked)
    {
        try
        {
            _tcs?.TrySetResult(picked);
            GD.Print("[炼蛊] 自绘选牌：" + (picked.Count == 0 ? "取消" : string.Join("、", picked.Select(SafeName))));
        }
        catch (Exception e) { GD.PrintErr("[炼蛊] 选牌收尾异常: " + e.Message); }
        finally
        {
            try { _layer?.QueueFree(); } catch { }
            _inst = null;
            _layer = null;
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape)
        {
            FinishCancel();
            GetViewport()?.SetInputAsHandled();
        }
    }

    private static string SafeName(CardModel c)
    {
        try { return c.Title; } catch { return c.Id.Entry; }
    }

    private static Label Mk(string t, int size, Color c)
    {
        var l = new Label { Text = t, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", c);
        l.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        l.AddThemeConstantOverride("outline_size", 4);
        return l;
    }
}
