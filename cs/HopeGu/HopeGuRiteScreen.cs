// HopeGuRiteScreen.cs —— 开窍大典的界面外壳：入泉 → 聚蛊 → 开窍 → 结果
//
// 复刻自《蛊界永生》src/ui/kaiqiao_panel.gd 的三段式流程与“按住前行”交互：
//   · 按住不放，每 0.45 秒自动迈一步；松手立即停步（原作 hint：“松手停步”）
//   · 十/二十/三十/四十步有岸上人声，是本作最强的“围观感”来源，必须保留
//   · 结果页只给三件事：步数、资质、元海占空窍多少
//   · “再入元泉”只留更好的那份（原作 KeepBetter）
//
// 本文件只依赖 Godot 4 + HopeGuWalkStage，不含任何 STS2 API 调用，
// 因此在 STS2 模组里属于“可直接搬走”的独立界面；要挂进游戏需要一个接线层（见 README）。
// 未编译验证：当前 Linux 云主机无 dotnet SDK。

using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar
{
    public partial class HopeGuRiteScreen : PanelContainer
    {
        [Signal] public delegate void FinishedEventHandler(int fen, int stacks, string name);

        // —— 水墨青绿配色，直接取自原作的 ui_tokens.gd ——
        private static readonly Color KqBg = new("0B2529");
        private static readonly Color KqText = new("E0E3D0");
        private static readonly Color KqTitle = new("EEE3BD");
        private static readonly Color KqGold = new("DFCF9A");
        private static readonly Color KqGoldHi = new("F0DFAA");
        private static readonly Color KqSage = new("A9AF88");
        private static readonly Color KqMuted = new("93AAA0");
        private static readonly Color KqDim = new("58796F");
        private static readonly Color KqRule = new("35584E");
        private static readonly Color KqBtn = new("214E4A");
        private static readonly Color KqBtnLine = new("A2B798");
        private static readonly Color KqBtnText = new("F5E9C6");

        // 岸上人声：原作 BEATS 表（步数 → [说话人, 台词]）
        private static readonly System.Collections.Generic.Dictionary<int, (string Who, string Line)> Beats = new()
        {
            [1] = ("", "无形的压力迎面而来，脚步渐渐沉重。"),
            [3] = ("", "微光汇入体内，压力随之减轻。"),
            [6] = ("", "光点汇向脐下，渐渐凝成一团。"),
            [10] = ("岸上", "有人低声道：“十步了，有资质。”"),
            [14] = ("", "水中的花间，又升起点点微光。"),
            [20] = ("岸上", "“二十步！”岸上响起一阵低语。"),
            [25] = ("", "越往深处，迎面的压力越重。"),
            [30] = ("岸上", "“三十步了……”岸上一阵骚动。"),
            [35] = ("", "双腿沉重，每一步都愈发艰难。"),
            [40] = ("岸上", "岸上鸦雀无声。"),
            [45] = ("", "腹中光团愈发明亮，元泉近在眼前。"),
        };

        // 家老的唱名，随档位变脸：丁敷衍、丙平淡、乙热络、甲失态
        private static readonly System.Collections.Generic.Dictionary<string, string> Cry = new()
        {
            ["丁"] = "“{步}步，丁等资质。”他一边记录，一边伸手搭上你的肩：“元海{海}。”",
            ["丙"] = "“{步}步，丙等资质。”他伸手搭在你肩上，凝神一探：“元海{海}。”",
            ["乙"] = "“好！{步}步，乙等资质！”他快步上前，搭住你的肩膀：“元海{海}，可大力栽培！”",
            ["甲"] = "“{步}步……甲等！甲等资质！”他的手都在发颤：“元海{海}！”",
        };

        private static readonly System.Collections.Generic.Dictionary<string, string> React = new()
        {
            ["丁"] = "岸上响起几声叹息。",
            ["丙"] = "岸上议论声起，又很快平息。",
            ["乙"] = "隔岸的少年们看得目瞪口呆。",
            ["甲"] = "花海寂静了一瞬，随即一片哗然。",
        };

        private const float HoldRepeat = 0.45f;   // 按住时自动迈步的间隔

        private enum UiPhase { Entry, Gather, Reveal, Result }

        private HopeGuWalkStage _stage;
        private UiPhase _phase = UiPhase.Entry;
        private bool _holding;
        private float _holdTimer;

        /// <summary>挂层前由转盘写入的七档资质原文；_Ready 接手后开演。</summary>
        public string PendingApt = "";

        private Label _title, _subtitle, _caption, _line, _who, _hint;
        private Label _grade, _sea, _infoSteps, _infoGrade, _infoSea;
        private Button _go, _again, _skip;
        private VBoxContainer _infoBox, _resultBox;
        private VBoxContainer _nodeBox;
        private Button _pushBtn, _holdBtn;
        private Label _infoStacks;
        private readonly Random _rng = new();

        private int _fen;        // 隐藏资质（开演时定，演完才揭）
        private int _keptFen = -1;  // 上一回落下的资质
        private string _aptLabel = ""; // 转盘七档资质原文（结果页直显）
        private LineEdit _nameEdit;    // 玩家自取名号（仅我方存档与 HUD 显示）
        private bool _confirming;      // R1017：结果页确认保险丝，防止重复 EmitSignal

        /// <summary>
        /// R1017 兜底：实机走到「空窍初成」结果页时，主按钮「就此开窍」点下去毫无反应，
        /// 键盘也无响应，玩家直接卡死进不了游戏。这里不依赖按钮的 Pressed，
        /// 直接吃回车/空格与任意左键（点输入框除外——那是玩家在自报名号）。
        /// </summary>
        public override void _Input(InputEvent e)
        {
            if (_phase != UiPhase.Result) return;
            if (e is InputEventKey k && k.Pressed && !k.Echo && (k.Keycode == Key.Enter || k.Keycode == Key.Space))
            {
                GD.Print("[开窍] 结果页收到按键 → Confirm");
                Confirm();
                return;
            }
            if (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
            {
                if (_nameEdit != null && _nameEdit.IsVisibleInTree() && _nameEdit.GetGlobalRect().HasPoint(mb.Position)) return;
                GD.Print($"[开窍] 结果页收到点击 ({mb.Position.X:0},{mb.Position.Y:0}) → Confirm");
                Confirm();
            }
        }

        public override void _Ready()
        {
            var sb = new StyleBoxFlat { BgColor = KqBg };
            AddThemeStyleboxOverride("panel", sb);

            var col = new VBoxContainer();
            col.AddThemeConstantOverride("separation", 6);
            AddChild(col);

            // 标题行
            var hd = new HBoxContainer();
            _title = MakeLabel("开窍大典 · 月兰花海", 20, KqTitle);
            _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            hd.AddChild(_title);
            _skip = Flat("跳过演出", KqMuted);
            _skip.Pressed += () => _stage?.SkipToEnd();
            hd.AddChild(_skip);
            col.AddChild(hd);

            _subtitle = MakeLabel("今日，踏上修行之路", 13, KqMuted);
            col.AddChild(_subtitle);

            // 演出舞台
            _stage = new HopeGuWalkStage { CustomMinimumSize = new Vector2(0, 420) };
            _stage.SizeFlagsVertical = SizeFlags.ExpandFill;
            _stage.StepTaken += OnStep;
            _stage.BurstStarted += OnBurst;
            _stage.Revealed += OnRevealed;
            _stage.NodeReached += OnNodeReached;
            col.AddChild(_stage);

            _caption = MakeLabel("", 15, KqSage);
            col.AddChild(_caption);

            // 结果块（默认隐藏）
            _resultBox = new VBoxContainer();
            _grade = MakeLabel("", 34, KqGoldHi);
            _sea = MakeLabel("", 14, KqMuted);
            _resultBox.AddChild(MakeLabel("空窍已开", 13, KqSage));
            _resultBox.AddChild(_grade);
            _resultBox.AddChild(_sea);
            _resultBox.AddChild(MakeLabel("自报名号", 13, KqSage));
            _nameEdit = new LineEdit { PlaceholderText = "为自己取个名号（可留空）", MaxLength = 12 };
            _nameEdit.AddThemeFontSizeOverride("font_size", 15);
            _nameEdit.AddThemeColorOverride("font_color", KqText);
            _resultBox.AddChild(_nameEdit);
            _resultBox.Visible = false;
            col.AddChild(_resultBox);

            // v2：咬牙抉择区（默认隐藏，走到 10/20/30 步才出现）
            _nodeBox = new VBoxContainer();
            _nodeBox.AddThemeConstantOverride("separation", 6);
            _pushBtn = Outline("咬牙再进一步", KqGoldHi);
            _pushBtn.Pressed += PushOnce;
            _nodeBox.AddChild(_pushBtn);
            _holdBtn = Outline("稳住，继续走", KqSage);
            _holdBtn.Pressed += HoldSteady;
            _nodeBox.AddChild(_holdBtn);
            _nodeBox.Visible = false;
            col.AddChild(_nodeBox);

            // 台词
            _who = MakeLabel("", 13, KqSage);
            _line = MakeLabel("", 16, KqText);
            _line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            col.AddChild(_who);
            col.AddChild(_line);

            // 三项数值
            _infoBox = new VBoxContainer();
            var row = new HBoxContainer();
            _infoSteps = InfoCell(row, "步数");
            _infoGrade = InfoCell(row, "资质");
            _infoSea = InfoCell(row, "元海");
            _infoStacks = InfoCell(row, "反噬");
            _infoBox.AddChild(row);
            _infoBox.Visible = false;
            col.AddChild(_infoBox);

            // 按钮
            _go = Outline("按住前行", KqGold);
            _go.ButtonDown += OnGoDown;
            _go.ButtonUp += () => { _holding = false; };
            _go.Pressed += Step;
            col.AddChild(_go);

            _again = Outline("再入元泉", KqGold);
            _again.Visible = false;
            _again.Pressed += Reroll;
            col.AddChild(_again);

            _hint = MakeLabel("松手停步", 12, KqDim);
            col.AddChild(_hint);

            StartRite(PendingApt);
        }

        // ================= 流程 =================

        /// <summary>开一场新的开窍。apt 为转盘七档资质原文；fixedFen 仅用于压测极端档位。</summary>
        public void StartRite(string apt, int? fixedFen = null)
        {
            if (_stage is null) { PendingApt = apt ?? ""; return; }   // 还没入树，先存着，等 _Ready 接手
            _aptLabel = apt ?? "";
            _fen = fixedFen ?? HopeGuRite.FenFromApt(_aptLabel);
            GD.Print($"[开窍] StartRite apt={_aptLabel} fen={_fen} burst={HopeGuRite.BurstSteps(_fen)}");
            _stage.Setup(_aptLabel, _fen);
            _phase = UiPhase.Entry;
            _holding = false;
            _holdTimer = 0f;
            _resultBox.Visible = false;
            _infoBox.Visible = false;
            _again.Visible = false;
            _nodeBox.Visible = false;
            _go.Disabled = false;
            _skip.Visible = true;
            _title.Text = "开窍大典 · 月兰花海";
            _subtitle.Text = "今日，踏上修行之路";
            _caption.Text = "月兰花海";
            _line.Text = "“下一位。淌过暗河，走进花海——能走多远，就走多远。”";
            _who.Text = "学堂家老";
            _go.Text = "按住前行";
            _hint.Text = "松手停步";
        }

        public override void _Process(double delta)
        {
            if (_holding && _phase == UiPhase.Gather)
            {
                _holdTimer += (float)delta;
                if (_holdTimer >= HoldRepeat)
                {
                    _holdTimer = 0f;
                    _stage.StepForward();
                }
            }

            if (_phase == UiPhase.Reveal && _stage.Phase == HopeGuWalkStage.StagePhase.Done)
                ShowResult();
        }

        private void OnGoDown()
        {
            if (_phase == UiPhase.Entry)
            {
                _phase = UiPhase.Gather;
                _title.Text = "向元泉深处前行";
                _subtitle.Text = "希望蛊随脚步汇入体内。";
                _go.Text = "按住继续";
            }
            if (_phase != UiPhase.Gather) return;
            _holding = true;
            _holdTimer = HoldRepeat;  // 按下立刻先迈一步，手感才跟手
        }

        private void Step()
        {
            if (_phase == UiPhase.Entry)
            {
                _phase = UiPhase.Gather;
                _stage.StepForward();
                return;
            }
            if (_phase == UiPhase.Gather) _stage.StepForward();
            else if (_phase == UiPhase.Result) Confirm();
        }

        private void OnStep(int n)
        {
            if (Beats.TryGetValue(n, out var b))
            {
                _who.Text = b.Who;
                _line.Text = b.Line;
            }
            _caption.Text = $"第{HopeGuRite.Cn(n)}步";
            if (_phase == UiPhase.Gather && _stage.Walk >= _stage.Burst)
                _go.Text = "空窍正在形成";
        }

        // ===== v2：咬牙节点 =====

        /// <summary>走到 10/20/30 步，演出停住，等人做决定。</summary>
        private void OnNodeReached(int nodeIndex, int step)
        {
            _holding = false;
            _holdTimer = 0f;
            _go.Disabled = true;

            // 节点文案按位置变脸：越往后越难，语气越沉
            _who.Text = "学堂家老";
            _line.Text = nodeIndex switch
            {
                0 => "“十步了。”家老的声音从岸上传来，“还站得住，就再走一步。”",
                1 => "“二十步。”四下静下来，“再往前，靠的不是腿了。”",
                _ => "“三十步……”家老顿了很久，“这一步迈出去，没人能替你收回来。”",
            };
            _hint.Text = $"第{HopeGuRite.Cn(step)}步 · 咬牙可再涨元海，代价是反噬";

            bool can = HopeGuRite.CanPush(_stage.Fen, _stage.Stacks, _stage.Stacks);
            int lo = 2, hi = 4;
            _pushBtn.Visible = can;
            _pushBtn.Text = can
                ? $"咬牙再进一步（元海 +{lo}~{hi}，反噬 +{HopeGuRite.Cn(_stage.Stacks + 1)}层）"
                : "已至极限";
            _holdBtn.Text = "稳住，继续走";
            _nodeBox.Visible = true;
        }

        private void PushOnce()
        {
            if (_phase != UiPhase.Gather && _phase != UiPhase.Entry) return;
            int gain = HopeGuRite.PushGain(_rng);
            _stage.PushAtNode(gain);
            _nodeBox.Visible = false;
            _go.Disabled = false;
            _go.Text = "按住继续";
            _hint.Text = $"牙齿咬得发酸，元海又涨了{HopeGuRite.Cn(gain)}分——经脉里传来一阵刺痛。";
            _who.Text = "";
            _line.Text = "你听见自己心跳的声音。";
        }

        private void HoldSteady()
        {
            _stage.ResumeAfterNode();
            _nodeBox.Visible = false;
            _go.Disabled = false;
            _go.Text = "按住继续";
            _hint.Text = "你选择稳妥。花海在脚下继续向前。";
        }

        private void OnBurst()
        {
            _phase = UiPhase.Reveal;
            _holding = false;
            _who.Text = "";
            _line.Text = "腹中光团骤然膨胀，轰然炸开——";
            _title.Text = "一点微光，化为天地";
            _subtitle.Text = "光团炸开，空窍初生。";
            _go.Disabled = true;
        }

        private void OnRevealed()
        {
            ShowResult();
        }

        private void ShowResult()
        {
            if (_phase == UiPhase.Result) return;
            _phase = UiPhase.Result;

            var r = new AptitudeResult(_stage.Fen, _stage.Stacks);
            string grade = r.Grade;
            string sea = r.Sea;
            // 结果页主资质直显转盘七档原文；Cry/React 反应仍按内部档位单字取口吻
            string shownGrade = string.IsNullOrEmpty(_aptLabel) ? $"{grade}等" : _aptLabel;

            _resultBox.Visible = true;
            _grade.Text = $"{shownGrade}资质";
            _sea.Text = $"元海占空窍{sea}";
            _title.Text = "空窍初成";
            _subtitle.Text = React.TryGetValue(grade, out var react) ? react : "";
            _caption.Text = "";

            _who.Text = "学堂家老";
            _line.Text = Cry[grade].Replace("{步}", HopeGuRite.Cn(r.Steps)).Replace("{海}", sea);

            _infoBox.Visible = true;
            _infoSteps.Text = $"{HopeGuRite.Cn(r.Steps)}步";
            _infoGrade.Text = shownGrade;
            _infoSea.Text = sea;
            _infoStacks.Text = r.Stacks <= 0 ? "无" : $"{HopeGuRite.Cn(r.Stacks)}层";

            int zyMax = HopeGuRite.ZhenYuanMax(r.Fen, 1f, 0f, r.Stacks);
            int zyInit = HopeGuRite.InitZhenYuan(r.Fen, r.Stacks);
            _sea.Text = $"元海占空窍{sea} · 真元上限{zyMax}（开局灌注{zyInit}）";

            _skip.Visible = false;
            _go.Disabled = false;
            _go.Text = "就此开窍";
            _hint.Text = "两份资质择一留下，不会变差";
            _again.Visible = true;
            _again.Text = _keptFen < 0 ? "再入元泉（余一次）" : "再入元泉（已用）";
            _again.Disabled = _keptFen >= 0;
        }

        private void Reroll()
        {
            if (_keptFen >= 0) return;
            _keptFen = _stage.Fen;   // 记住这一局最终的元海（含咬牙）
            StartRite(_aptLabel);   // 重新走一遍，速度可调快
            _stage.WalkSpeed = 4f;
        }

        private void Confirm()
        {
            if (_confirming) return;
            _confirming = true;
            int final = _keptFen >= 0 ? HopeGuRite.KeepBetter(_keptFen, _stage.Fen) : _stage.Fen;
            string name = (_nameEdit?.Text ?? "").Trim();
            if (string.IsNullOrEmpty(name)) name = "无名蛊师";
            EmitSignal(SignalName.Finished, final, _stage.Stacks, name);
            // 接线层：在这里把 final 与名号写进角色存档（真元上限、每时辰回真元、司命簿记录）
            QueueFree();
        }

        // ================= 小控件 =================

        private static Label MakeLabel(string text, int size, Color color)
        {
            var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            l.AddThemeFontSizeOverride("font_size", size);
            l.AddThemeColorOverride("font_color", color);
            return l;
        }

        private static Button Flat(string text, Color color)
        {
            var b = new Button { Text = text, Flat = true };
            b.AddThemeColorOverride("font_color", color);
            b.AddThemeColorOverride("font_hover_color", color);
            b.AddThemeFontSizeOverride("font_size", 12);
            return b;
        }

        private static Button Outline(string text, Color color)
        {
            var b = new Button { Text = text, CustomMinimumSize = new Vector2(0, 48) };
            b.AddThemeColorOverride("font_color", color);
            b.AddThemeColorOverride("font_hover_color", KqBtnText);
            b.AddThemeColorOverride("font_pressed_color", KqBtnText);
            b.AddThemeFontSizeOverride("font_size", 17);

            StyleBoxFlat Box(Color bg, Color line) => new()
            {
                BgColor = bg,
                BorderColor = line,
                BorderWidthTop = 1, BorderWidthBottom = 1, BorderWidthLeft = 1, BorderWidthRight = 1,
                CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3,
                CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3,
                ContentMarginLeft = 12, ContentMarginRight = 12,
            };
            b.AddThemeStyleboxOverride("normal", Box(Colors.Transparent, KqRule));
            b.AddThemeStyleboxOverride("hover", Box(Colors.Transparent, KqBtnLine));
            b.AddThemeStyleboxOverride("pressed", Box(KqBtn, KqBtnLine));
            b.AddThemeStyleboxOverride("disabled", Box(KqBtn, KqRule));
            return b;
        }

        private static Label InfoCell(HBoxContainer row, string name)
        {
            var cell = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            cell.AddChild(MakeLabel(name, 12, KqMuted));
            var v = MakeLabel("—", 18, KqGold);
            cell.AddChild(v);
            row.AddChild(cell);
            return v;
        }
    }
}