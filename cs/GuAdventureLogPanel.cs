// ─────────────────────────────────────────────────────────────────────────────
//  蛊界纪事 · 冒险日志面板（R1037 · 2026-12-26）
//
// 【为什么单独一个面板】
//   用户：「蛊界万象里的冒险日志……独立出来单独做成一个所有角色通用初始遗物」。
//   原来只能按 F1 开蛊界万象、再点侧栏「冒险日志」页签；本面板把**日志这一件事**
//   单独拎出来，点遗物直达，不经过控制台外壳。
//
// 【数据双源（都不会抛）】
//   ① GuWanxiang.Systems.Journal（public static，反射）：
//      ExportText() 出全文、Export(title) 直接落盘 txt 并返回路径。
//   ② 我方 GuJournal（同程序集 internal）：蛊界万象没装时的兜底，渲染最近 N 条。
//
// 【风格】与道痕谱／手册一致：宣纸底 + 朱红头 + 底部提示，Esc 合上。
// ⚠ Godot 派生类必须 partial 且不能嵌套。
// ─────────────────────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Godot;
using GuWheelMod.GuSystem;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>蛊界纪事·冒险日志：只读滚屏，可复制全文、导出 txt。</summary>
public sealed partial class GuAdventureLogPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuAdventureLogPanel? _inst;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    internal static void Toggle(Node? anyNode)
    {
        try
        {
            if (IsOpen) { Close(); return; }
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            _layer = new CanvasLayer { Layer = 162 };
            _inst = new GuAdventureLogPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
            GD.Print("[纪事] 面板已打开");
        }
        catch (Exception e) { GD.PrintErr("[纪事] 面板打开失败: " + e.Message); }
    }

    internal static void Close()
    {
        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;
    }

    private static readonly Color CInk = new(0.16f, 0.13f, 0.11f);
    private static readonly Color CPaper = new(0.93f, 0.90f, 0.84f);
    private static readonly Color CSeal = new(0.65f, 0.15f, 0.13f);
    private static readonly Color CGold = new(0.55f, 0.42f, 0.15f);
    private static readonly Color CMute = new(0.42f, 0.38f, 0.33f);

    private Label _sub = null!;
    private Label _body = null!;
    private Label _status = null!;
    private string _cache = "";

    public GuAdventureLogPanel()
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
            Text = "蛊 界 纪 事",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        title.AddThemeFontSizeOverride("font_size", 34);
        title.AddThemeColorOverride("font_color", new Color(0.97f, 0.94f, 0.86f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 8; title.OffsetBottom = 50;
        AddChild(title);

        _sub = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _sub.AddThemeFontSizeOverride("font_size", 14);
        _sub.AddThemeColorOverride("font_color", new Color(0.95f, 0.86f, 0.72f));
        _sub.SetAnchorsPreset(LayoutPreset.TopWide);
        _sub.OffsetTop = 50; _sub.OffsetBottom = 74;
        AddChild(_sub);

        var close = new Button { Text = "✕" };
        close.AddThemeFontSizeOverride("font_size", 22);
        close.SetAnchorsPreset(LayoutPreset.TopRight);
        close.OffsetLeft = -60; close.OffsetRight = -14;
        close.OffsetTop = 14; close.OffsetBottom = 56;
        close.Pressed += Close;
        AddChild(close);

        // ── 工具条：复制 / 导出 / 刷新 / 万象原页 ──
        var bar = new HBoxContainer();
        bar.SetAnchorsPreset(LayoutPreset.TopWide);
        bar.OffsetTop = 80; bar.OffsetBottom = 114;
        bar.OffsetLeft = 20; bar.OffsetRight = -20;
        bar.AddThemeConstantOverride("separation", 10);
        AddChild(bar);

        bar.AddChild(MakeBtn("复制全文", CopyAll));
        bar.AddChild(MakeBtn("导出 txt", ExportFile));
        bar.AddChild(MakeBtn("刷新", Refresh));

        _status = new Label { Text = "", VerticalAlignment = VerticalAlignment.Center };
        _status.AddThemeFontSizeOverride("font_size", 14);
        _status.AddThemeColorOverride("font_color", CGold);
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.MouseFilter = MouseFilterEnum.Ignore;
        bar.AddChild(_status);

        // ── 正文 ──
        var scroll = new ScrollContainer();
        scroll.SetAnchorsPreset(LayoutPreset.FullRect);
        scroll.OffsetTop = 122; scroll.OffsetLeft = 20; scroll.OffsetRight = -20; scroll.OffsetBottom = -46;
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        AddChild(scroll);

        _body = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            VerticalAlignment = VerticalAlignment.Top,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _body.AddThemeFontSizeOverride("font_size", 15);
        _body.AddThemeColorOverride("font_color", CInk);
        scroll.AddChild(_body);

        var hint = new Label
        {
            Text = "左右键点遗物 / ESC = 合上　·　纪事只读，不会改写存档",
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

    private static Button MakeBtn(string text, Action onPress)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(104, 0) };
        b.AddThemeFontSizeOverride("font_size", 15);
        b.Pressed += onPress;
        return b;
    }

    private void Refresh()
    {
        try
        {
            var (head, text) = BuildText();
            _sub.Text = head;
            _cache = text;
            _body.Text = text;
            _status.Text = "";
        }
        catch (Exception e)
        {
            _sub.Text = "读取失败";
            _body.Text = "日志读取异常：" + e.GetType().Name + " " + e.Message;
            _cache = "";
        }
    }

    private void CopyAll()
    {
        try
        {
            if (string.IsNullOrEmpty(_cache)) { _status.Text = "没有可复制的内容"; return; }
            DisplayServer.ClipboardSet(_cache);
            _status.Text = "已复制 " + _cache.Length + " 字到剪贴板";
        }
        catch (Exception e) { _status.Text = "复制失败：" + e.Message; }
    }

    private void ExportFile()
    {
        try
        {
            // 先走蛊界万象自己的 Export（写 user://guwanxiang/冒险日志_时间.txt）
            string? p = TryWanxiangExport();
            if (!string.IsNullOrEmpty(p))
            {
                _status.Text = "已导出：" + p;
                return;
            }

            // 兜底：自己落盘到 user://gu_adventure_log_时间.txt
            if (string.IsNullOrEmpty(_cache)) { _status.Text = "没有可导出的内容"; return; }
            string dir = ProjectSettings.GlobalizePath("user://");
            string path = System.IO.Path.Combine(dir, $"gu_adventure_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            System.IO.File.WriteAllText(path, _cache, new UTF8Encoding(true));
            _status.Text = "已导出：" + path;
        }
        catch (Exception e) { _status.Text = "导出失败：" + e.Message; }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape)
        {
            Close();
            GetViewport()?.SetInputAsHandled();
        }
    }

    // ══════════════ 数据源 ══════════════

    /// <summary>返回（副标题, 正文）。优先蛊界万象，退化到我方 GuJournal。</summary>
    private static (string head, string body) BuildText()
    {
        // ── R1038：先把「我方纪事」取一次。它是系统的账本，也是批注的依据；
        //    即便正文走蛊界万象，批注仍用我方这份——两套账不混，注释只作旁白。 ──
        int mineTotal = 0;
        IReadOnlyList<GuJournalEntry> mine = Array.Empty<GuJournalEntry>();
        try { mineTotal = GuJournal.Count; mine = GuJournal.Recent(400); } catch { }

        string sysName = GuSysJournalView.HeadLine(GuSysIdentity.Current);

        string? wx = TryWanxiangText();
        if (!string.IsNullOrWhiteSpace(wx))
        {
            string head = "数据源：蛊界万象 · 冒险日志"
                        + "　·　战斗记录 " + SafeFightCount() + " 场"
                        + "　·　" + RunProgress();
            var sb = new StringBuilder(wx);
            AppendSysNote(sb, mine, mineTotal);
            return (sysName + "　｜　" + head, sb.ToString());
        }

        // 退化：我方 GuJournal
        var b = new StringBuilder();
        b.AppendLine("蛊界纪事 · 冒险日志");
        b.AppendLine(new string('=', 48));
        b.AppendLine("记录时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        b.AppendLine("进度：" + RunProgress());
        b.AppendLine("数据源：GuWheelMod · 本地纪事（未检测到蛊界万象，战斗逐步回放不可用）");
        b.AppendLine(new string('-', 48));

        if (mineTotal == 0)
        {
            b.AppendLine();
            b.AppendLine("本局还没有记录。");
            b.AppendLine("打一张牌、拿一次金币、过一间房，这里就会开始记事。");
            AppendSysNote(b, mine, mineTotal);
            return (sysName + "　｜　数据源：本地纪事 · 0 条", b.ToString());
        }

        foreach (var e in mine)
        {
            b.Append("第 ").Append(e.Floor).Append(" 层");
            if (e.Turn > 0) b.Append(" · 第 ").Append(e.Turn).Append(" 回合");
            b.Append("　").Append(KindZh(e.Kind)).Append("　").AppendLine(e.Text);
        }

        AppendSysNote(b, mine, mineTotal);

        return (sysName + "　｜　数据源：本地纪事 · 共 " + mineTotal + " 条（显示最近 " + mine.Count + " 条）",
                b.ToString());
    }

    /// <summary>
    /// 正文末尾的「系统批注」：翻完账，它得说两句。
    /// 数字全部来自真纪事；本函数任何异常都吞掉——批注写不出来，账还得能看。
    /// </summary>
    private static void AppendSysNote(StringBuilder sb, IReadOnlyList<GuJournalEntry> list, int total)
    {
        try
        {
            int maxFloor = 0, combats = 0, choices = 0;
            if (list is not null)
                foreach (var e in list)
                {
                    if (e.Floor > maxFloor) maxFloor = e.Floor;
                    if (string.Equals(e.Kind, "combat", StringComparison.Ordinal)) combats++;
                    if (GuSysJournalView.IsChoice(e.Kind)) choices++;
                }

            var id = GuSysIdentity.Current;
            sb.AppendLine();
            sb.AppendLine(new string('-', 48));
            sb.AppendLine("── 系统批注 ──　" + (id is null ? "万象" : id.Signature + " " + id.Code));
            foreach (var line in GuSysJournalView.SideNote(id, total, maxFloor, combats, choices))
                sb.AppendLine(line);
            sb.AppendLine("（批注是它自己写的，改不了，删不掉。）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[纪事] 系统批注生成失败（不影响正文）: " + e.Message);
        }
    }

    private static string KindZh(string kind) => GuSysJournalView.KindZh(kind);

    private static string RunProgress()
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            if (rm is null || !rm.IsInProgress) return "不在对局中";
            var st = rm.DebugOnlyGetState();
            return "第 " + (st.CurrentActIndex + 1) + " 幕　第 " + st.TotalFloor + " 层　进阶 " + st.AscensionLevel;
        }
        catch { return "进度未知"; }
    }

    private static int SafeFightCount()
    {
        try
        {
            var t = FindWanxiangType("GuWanxiang.Systems.Journal");
            var f = t?.GetField("Fights", BindingFlags.Public | BindingFlags.Static);
            if (f?.GetValue(null) is System.Collections.ICollection c) return c.Count;
            if (f?.GetValue(null) is System.Collections.IEnumerable en)
            {
                int i = 0;
                foreach (var _ in en) i++;
                return i;
            }
        }
        catch { }
        return 0;
    }

    private static Type? FindWanxiangType(string fullName)
    {
        var direct = Type.GetType(fullName + ", GuWanxiang", false);
        if (direct is not null) return direct;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var t = asm.GetType(fullName, false);
                if (t is not null) return t;
            }
            catch { }
        }
        return null;
    }

    /// <summary>反射取 GuWanxiang.Systems.Journal.ExportText()（public static string）。</summary>
    private static string? TryWanxiangText()
    {
        try
        {
            var t = FindWanxiangType("GuWanxiang.Systems.Journal");
            if (t is null) return null;
            var m = t.GetMethod("ExportText", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (m is null) return null;
            return m.Invoke(null, null) as string;
        }
        catch (Exception e)
        {
            GD.Print("[纪事] 蛊界万象日志不可用，退化本地纪事: " + e.GetType().Name + " " + e.Message);
            return null;
        }
    }

    /// <summary>反射调 GuWanxiang.Systems.Journal.Export(string)，返回写出的文件路径。</summary>
    private static string? TryWanxiangExport()
    {
        try
        {
            var t = FindWanxiangType("GuWanxiang.Systems.Journal");
            if (t is null) return null;
            var m = t.GetMethod("Export", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (m is null) return null;
            string r = m.Invoke(null, new object[] { "蛊界纪事" }) as string ?? "";
            // Export 失败时返回的是「写文件失败：…」这类文案，不是路径
            return r.Contains("失败") ? null : r;
        }
        catch { return null; }
    }
}