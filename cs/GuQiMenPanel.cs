// 蛊界·奇门盘面板（2026-11-28 新增）。
// 结构照 GuManualPanel：CanvasLayer(Layer=100) 挂到 tree.Root，右键遗物开关。
// 左侧矢量盘面（GuQiMenBoard），右侧规则与成线清单。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

public sealed partial class GuQiMenPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuQiMenPanel? _inst;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuQiMenPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            GD.Print("[奇门] 盘面已打开");
        }
        catch (Exception e) { GD.PrintErr("[奇门] 打开盘面失败: " + e.Message); }
    }

    internal static void Close()
    {
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    // 站内配色（与奇门盘一致）
    private static readonly Color CInk = new(0.06f, 0.08f, 0.13f);
    private static readonly Color CCore = new(0.85f, 0.96f, 1.0f);
    private static readonly Color CBright = new(0.25f, 0.72f, 1.0f);
    private static readonly Color CClash = new(1.0f, 0.25f, 0.22f);
    private static readonly Color CMute = new(0.55f, 0.62f, 0.72f);

    private GuQiMenBoard _board = null!;
    private Label _hint = null!;
    private RichTextLabel _lines = null!;
    private Label _stat = null!;
    private readonly Button[] _posBtns = new Button[3];

    /// <summary>三个动画开关按钮：(配置键, 显示名, 按钮)。</summary>
    private readonly List<(string key, string label, Button btn)> _animBtns = new();

    /// <summary>三个位置按钮对应的取值与文案（顺序与 QimenBoardPos 一致）。</summary>
    private static readonly QimenBoardPos[] PosValues =
    {
        QimenBoardPos.TopLeft, QimenBoardPos.Center, QimenBoardPos.UnderPlayer,
    };

    private static readonly string[] PosNames = { "左上角", "战场正中", "角色脚下" };

    /// <summary>刷新三个位置按钮的选中态（当前生效的那个高亮）。</summary>
    private void RefreshPosButtons()
    {
        try
        {
            var cur = GuQiMenAttach.CurrentPos;
            for (int i = 0; i < _posBtns.Length; i++)
            {
                var b = _posBtns[i];
                if (b is null || !IsInstanceValid(b)) continue;
                bool on = PosValues[i] == cur;
                b.Text = (on ? "● " : "○ ") + PosNames[i];
                b.AddThemeColorOverride("font_color", on ? CBright : CMute);
            }
        }
        catch (Exception e) { GD.PrintErr("[奇门] 刷新位置按钮失败: " + e.Message); }
    }

    public GuQiMenPanel()
    {
        try
        {
            SetAnchorsPreset(LayoutPreset.FullRect);
            MouseFilter = MouseFilterEnum.Stop;

            // 半透明遮罩：点击遮罩关面板
            var mask = new ColorRect { Color = new Color(CInk, 0.92f) };
            mask.SetAnchorsPreset(LayoutPreset.FullRect);
            mask.MouseFilter = MouseFilterEnum.Stop;
            mask.GuiInput += (InputEvent e) =>
            {
                if (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
                    Close();
            };
            AddChild(mask);

            var root = new HBoxContainer();
            root.SetAnchorsPreset(LayoutPreset.FullRect);
            root.AddThemeConstantOverride("separation", 18);
            root.OffsetLeft = 40; root.OffsetTop = 40;
            root.OffsetRight = -40; root.OffsetBottom = -40;
            AddChild(root);

            // —— 左：矢量盘面 ——
            _board = new GuQiMenBoard { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            root.AddChild(_board);

            // —— 右：说明栏 ——
            var side = new VBoxContainer { CustomMinimumSize = new Vector2(360, 0) };
            side.AddThemeConstantOverride("separation", 10);
            root.AddChild(side);

            var title = new Label { Text = "八卦洛书 · 九宫盘" };
            title.AddThemeFontSizeOverride("font_size", 26);
            title.AddThemeColorOverride("font_color", CCore);
            side.AddChild(title);

            _stat = new Label { Text = "" };
            _stat.AddThemeFontSizeOverride("font_size", 16);
            _stat.AddThemeColorOverride("font_color", CBright);
            side.AddChild(_stat);

            var rule = new RichTextLabel
            {
                BbcodeEnabled = true,
                FitContent = true,
                CustomMinimumSize = new Vector2(0, 190),
                Text = "[b]成线之赏[/b]\n"
                     + "  横线成（三宫连横）→ 抽 1 张\n"
                     + "  竖线成（三宫连竖）→ 回 1 能量\n"
                     + "  斜线成（三宫连斜）→ 本场伤害 +15%\n"
                     + "  九宫满盘 → 全属性 +" + GuQiMenData.FullBoardAllAttributes
                     + "，+" + GuQiMenData.FullBoardBlock + " 格挡，"
                     + "敌各获其最大体力的 1/" + GuQiMenData.FullBoardMaxHpDivisor
                     + " 消亡与 1/" + GuQiMenData.FullBoardMaxHpDivisor + " 灾厄，盘面重开\n\n"
                     + "[b]落宫之法[/b]\n"
                     + "  打出一张有道属的牌，其道属对应的宫位即亮一次；\n"
                     + "  同一宫已亮则不重复结算。每场战斗重新起盘。\n"
                     + "  [color=#c8a24a]阵道式微！阵道式微！阵道式微！[/color]",
            };
            rule.AddThemeColorOverride("default_color", CMute);
            rule.AddThemeFontSizeOverride("normal_font_size", 14);
            side.AddChild(rule);

            _lines = new RichTextLabel { BbcodeEnabled = true, SizeFlagsVertical = SizeFlags.ExpandFill };
            _lines.AddThemeColorOverride("default_color", CCore);
            _lines.AddThemeFontSizeOverride("normal_font_size", 14);
            side.AddChild(_lines);

            _hint = new Label { Text = "左键空白处 / 再次右键遗物 关闭" };
            _hint.AddThemeColorOverride("font_color", CMute);
            _hint.AddThemeFontSizeOverride("font_size", 12);
            side.AddChild(_hint);

            // —— 战斗界面里的盘面位置切换（2026-11-30 用户需求）——
            var posTitle = new Label { Text = "战斗界面的盘面位置" };
            posTitle.AddThemeFontSizeOverride("font_size", 13);
            posTitle.AddThemeColorOverride("font_color", CCore);
            side.AddChild(posTitle);

            var posRow = new HBoxContainer();
            posRow.AddThemeConstantOverride("separation", 8);
            side.AddChild(posRow);

            for (int i = 0; i < 3; i++)
            {
                var val = PosValues[i];
                var b = new Button();
                b.AddThemeFontSizeOverride("font_size", 13);
                b.Pressed += () =>
                {
                    GuQiMenAttach.SavePos(val);
                    RefreshPosButtons();
                };
                posRow.AddChild(b);
                _posBtns[i] = b;
            }
            RefreshPosButtons();

            // —— 三套战斗动画的总开关（2026-12-01 用户需求）——
            //   ★为什么放进这个面板而不是做 RitsuLib 设置页：
            //     本机 RitsuLib **只有源码、没有编译产物**（躺在 mods_disabled_backup 里），
            //     本体自带的模组管理页也没有"每模组一个设置插槽"。
            //     ⇒ 唯一"用户看得见、点得到、当场生效"的入口，就是这个已经能打开的奇门面板。
            //   三个开关各自独立，关掉只停动画，不停玩法结算。
            var animTitle = new Label { Text = "战斗动画（三个独立开关）" };
            animTitle.AddThemeFontSizeOverride("font_size", 13);
            animTitle.AddThemeColorOverride("font_color", CCore);
            side.AddChild(animTitle);

            var animRow = new VBoxContainer();
            animRow.AddThemeConstantOverride("separation", 6);
            side.AddChild(animRow);

            AddAnimToggle(animRow, "八卦洛书盘", GuModSettings.QimenBoardKey,
                "九宫盘面：关掉则战斗里不显示盘（落宫玩法仍然生效）");
            AddAnimToggle(animRow, "两仪太极盘", GuModSettings.TaijiBoardKey,
                "赵怀真式阴阳鱼：关掉则不显示（纯装饰）");
            AddAnimToggle(animRow, "八门八卦阵", GuModSettings.FuheBoardKey,
                "八边形八门卦盘：关掉则不显示（点亮与奖励仍然生效）");

            var animHint = new Label { Text = "改动立即生效，不用重启游戏" };
            animHint.AddThemeFontSizeOverride("font_size", 11);
            animHint.AddThemeColorOverride("font_color", CMute);
            side.AddChild(animHint);

            RefreshAnimToggles();

            // 订阅盘面事件
            GuQiMenVisual.PalaceFlashed += OnPalace;
            GuQiMenVisual.LinesGlowed += OnLines;
            GuQiMenVisual.FullBoarded += OnFull;
            GuQiMen.Changed += Refresh;

            Refresh();
        }
        catch (Exception e) { GD.PrintErr("[奇门] 面板构造失败: " + e.Message); }
    }

    public override void _ExitTree()
    {
        try
        {
            GuQiMenVisual.PalaceFlashed -= OnPalace;
            GuQiMenVisual.LinesGlowed -= OnLines;
            GuQiMenVisual.FullBoarded -= OnFull;
            GuQiMen.Changed -= Refresh;
        }
        catch { }
    }

    /// <summary>
    /// 建一个"● 名称 / ○ 名称"的开关按钮。
    /// 点一下切换 <paramref name="key"/> 的 true/false，写盘后**立刻**刷新三套动画的可见性。
    /// </summary>
    private void AddAnimToggle(VBoxContainer row, string label, string key, string tip)
    {
        try
        {
            var b = new Button
            {
                Alignment = HorizontalAlignment.Left,
                TooltipText = tip,
            };
            b.AddThemeFontSizeOverride("font_size", 13);
            b.Pressed += () =>
            {
                try
                {
                    bool on = GuModSettings.GetBool(key);
                    GuModSettings.SetValue(key, on ? "false" : "true");
                    RefreshAnimToggles();
                    GuAnimSwitch.ApplyNow();      // 立刻作用到本场战斗，不用重开
                }
                catch (Exception e) { GD.PrintErr("[奇门] 切换动画开关失败: " + e.Message); }
            };
            row.AddChild(b);
            _animBtns.Add((key, label, b));
        }
        catch (Exception e) { GD.PrintErr("[奇门] 建动画开关失败: " + e.Message); }
    }

    /// <summary>刷新三个开关的显示（● = 开，○ = 关）。</summary>
    private void RefreshAnimToggles()
    {
        try
        {
            foreach (var (key, label, b) in _animBtns)
            {
                if (b is null || !IsInstanceValid(b)) continue;
                bool on = GuModSettings.GetBool(key);
                b.Text = (on ? "● " : "○ ") + label + (on ? "  开" : "  关");
                b.AddThemeColorOverride("font_color", on ? CBright : CMute);
            }
        }
        catch (Exception e) { GD.PrintErr("[奇门] 刷新动画开关失败: " + e.Message); }
    }

    private void OnPalace(int palace)
    {
        try { if (IsInstanceValid(_board)) _board.PlayPalaceFlash(palace); } catch { }
    }

    private void OnLines(List<int> lines)
    {
        try { if (IsInstanceValid(_board)) _board.PlayLineGlow(lines); } catch { }
    }

    private void OnFull()
    {
        try { if (IsInstanceValid(_board)) _board.PlayShock(); } catch { }
    }

    private void Refresh()
    {
        try
        {
            int cnt = GuQiMenData.Count(GuQiMen.Mask);
            if (_stat is not null)
                _stat.Text = "已亮 " + cnt + "/9　成线 " + GuQiMen.LinesFormed
                           + " 条　伤害 +" + GuQiMen.DamagePct + "%";

            if (_lines is not null)
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("[b]八线状态[/b]");
                for (int i = 0; i < GuQiMenData.Lines.Length; i++)
                {
                    bool lit = GuQiMenData.IsLineLit(GuQiMen.Mask, i);
                    var l = GuQiMenData.Lines[i];
                    string cells = GuQiMenData.Grid[l[0]] + GuQiMenData.Grid[l[1]] + GuQiMenData.Grid[l[2]] + "";
                    string mark = lit ? "[color=#40b8ff]◆ 已成[/color]" : "[color=#8b98a8]◇ 未成[/color]";
                    sb.AppendLine(GuQiMenData.LineNames[i] + "（洛书 " + cells + "） " + mark);
                }
                // 最有价值的下一步：能同时成 2 条线的空位优先
                int best = -1, bestGain = 0;
                for (int i = 0; i < 9; i++)
                {
                    if ((GuQiMen.Mask & (1 << i)) != 0) continue;
                    int test = GuQiMen.Mask | (1 << i);
                    int gain = 0;
                    for (int k = 0; k < GuQiMenData.Lines.Length; k++)
                        if (GuQiMenData.IsLineLit(test, k) && !GuQiMenData.IsLineLit(GuQiMen.Mask, k)) gain++;
                    if (gain > bestGain) { bestGain = gain; best = i; }
                }
                if (best >= 0)
                    sb.AppendLine("\n[color=#ffd166]下一步：第 " + (best + 1) + " 宫（洛书 "
                                  + GuQiMenData.Grid[best] + "）落子可成 " + bestGain + " 条线[/color]");
            }
        }
        catch (Exception e) { GD.PrintErr("[奇门] 面板刷新失败: " + e.Message); }
    }

    public override void _Input(InputEvent @event)
    {
        try
        {
            if (@event is InputEventKey k && k.Pressed && k.Keycode == Key.Escape) { Close(); GetViewport()?.SetInputAsHandled(); }
        }
        catch { }
    }
}