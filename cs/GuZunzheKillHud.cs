// ═══════════════════════════════════════════════════════════════════
//  尊者「击杀台账 ＋ 大数字 HUD」（2026-12-15 第183轮 / 第191轮修）
//
//  ── 用户需求（原话）──
//    「我就想要这样的效果，并且显示你被击杀了多少次，还有尊者的伤害」
//    「和这样大的数字一样显示」（附战斗截图：屏幕左侧 23887880 / 29196296 那种巨大数字）
//    「尊者击杀你多少次都可以」
//    「改成每个尊者击杀99次就会自动给出坏结局，不用等你回合结束才自动前进下一层」
//    「尊者应该每个尊者独立计数」（第191轮）
//    「而且我这边没有显示这样的伤害计数」（第191轮，附截图 ⇒ 面板整块看不见）
//
//  ── 本文件做两件事 ──
//    ① GuZunzheKillTracker：静态台账
//         · 玩家被击杀总次数（全场累计，不设上限 —— 用户明确"多少次都可以"）
//         · **每位尊者各自**击杀了几次（按对象引用分桶，"各 99 次"判定用）
//         · 尊者对玩家造成的累计伤害
//    ② GuZunzheKillHudLayer：战斗内覆盖层，用**巨大字号**画这几个数。
//
//  ── 为什么计数必须放静态台账，不能只放 Power 实例字段 ──
//    本体 `Hook.ShouldDie`（Hook.cs:2350-2370）遍历监听者，**第一个**返回 false 的
//    就被当成 preventer 并结束遍历；`Hook.AfterPreventingDeath`（:1107-1114）
//    也只回调**那一个** preventer。
//    ⇒ 十位尊者并存时，永远只有遍历顺序最前那位被回调，
//      各实例自己的 `_killCount` 不可能各自走到 99 ⇒ 旧实现做不到"每尊者各 99"。
//    ⇒ 改为：由"真正打死玩家的那位尊者"在 `AfterDamageGiven` 里主动上报。
//      可行性已实测：`CreatureCmd.cs:438` 先调 `Hook.AfterDamageGiven`，
//      `:440` 才判 `result.WasTargetKilled` 分流，`:457` 才真正 `Kill(...)`；
//      `DamageResult.WasTargetKilled`（DamageResult.cs:112）在回调里已可用。
//
//  ── 为什么按对象引用分桶，不用 CombatId ──
//    `Creature.CombatId` 是 `uint?`（Creature.cs:99），可空 ⇒ 未赋值时会归到同一桶，
//    把不同尊者的计数混在一起。`Creature` 未覆写 Equals/GetHashCode
//    （Creature.cs 全文零命中）⇒ `ReferenceEqualityComparer` 是最稳的身份键。
//
//  ── ★第191轮：为什么之前"挂载成功但界面完全看不见" ──
//    R189 日志有 `[蛊界击杀HUD] 覆盖层已挂上（CanvasLayer 102）`，
//    但用户截图里一个像素都没有。三个原因叠加，逐个修掉：
//      ① **中文字形缺失**（主因）：Label 只设了 font_size / font_color / outline，
//         没设 `font`。挂在 `tree.Root` 下的裸 CanvasLayer 拿不到场景主题字体，
//         Godot 退回内置 fallback 字体（**不含中文**）⇒ 中文全变空白。
//         修法：显式 `AddThemeFontOverride("font", room.GetThemeDefaultFont())`，
//         拿不到时再抄场上任一 Label 的 font override（与 `GuEnergyCounterSafePatch`
//         的 ResolveFont 同一套兜底），最后退 `ThemeDB.FallbackFont`。
//      ② **层级偏低**：102 只是比普通层高，本体 `NGlobalUi`（Overlays/CardPreview）
//         与浮字特效仍在之上，大数字区域容易被压住。改 `Layer = 200`。
//      ③ **没有底板**：截图证明那块区域正好叠着本体巨大的伤害浮字，
//         纯文字无底色时完全糊在一起。补一块半透明深色底板。
//
//  ── ★第191轮：逐位独立计数（用户明确要求）──
//    旧实现只显示 `TopKillerName + TopKillerCount`（杀得最多的那一位）。
//    现在 `GuZunzheKillTracker.Snapshot()` 返回全部尊者条目，
//    HUD 逐行列出「幽魂魔尊 4 / 99」「星宿仙尊 2 / 99」。
//
//  ── 挂载载体（用我方已实机跑通的手法，不用未公开接口）──
//    照 `GuChengZunTribulation.cs:106-109`：`new CanvasLayer { Layer = 200 }`
//    ＋ `AddChild(面板)` ＋ `tree.Root.AddChild(layer)`。
//    面板本身是 `Control` ＋ `MouseFilterEnum.Ignore`（同 `GuChengZunPanel`），
//    完全不挡出牌、拖牌、点遗物。
//
//  ── 安全边界 ──
//    · 所有入口全 try/catch，任何异常只打日志，绝不上抛到战斗流程。
//    · 战斗房间离场必拆必清，不留到地图界面。
// ═══════════════════════════════════════════════════════════════════
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 尊者击杀台账（全场共享）。
/// </summary>
internal static class GuZunzheKillTracker
{
    /// <summary>玩家被击杀的**总**次数（全场累计，不设上限）。</summary>
    internal static int TotalPlayerKills;

    /// <summary>尊者对玩家造成的累计伤害。</summary>
    internal static long TotalZunzheDamage;

    /// <summary>已有尊者达到 99 次时置真，供 HUD 提示"坏结局将至"。</summary>
    internal static bool AnyKillerReachedThreshold;

    /// <summary>台账变化时回调 HUD（可能为 null）。</summary>
    internal static Action? OnChanged;

    /// <summary>各位尊者各自的击杀次数，键＝尊者 Creature 对象（引用相等）。</summary>
    private static readonly Dictionary<object, int> PerKiller = new(ReferenceEqualityComparer.Instance);

    /// <summary>各位尊者的显示名，与 <see cref="PerKiller"/> 同键。</summary>
    private static readonly Dictionary<object, string> KillerName = new(ReferenceEqualityComparer.Instance);

    /// <summary>本场战斗开始时清零。</summary>
    internal static void ResetForNewCombat()
    {
        try
        {
            TotalPlayerKills = 0;
            TotalZunzheDamage = 0L;
            AnyKillerReachedThreshold = false;
            PerKiller.Clear();
            KillerName.Clear();
            OnChanged?.Invoke();
        }
        catch (Exception e) { Log("台账清零失败: " + e.Message); }
    }

    /// <summary>
    /// 记一笔"某尊者打死了玩家"。
    /// </summary>
    /// <param name="killer">造成致死的尊者（null 则只计入总数）。</param>
    /// <param name="threshold">单尊者的坏结局阈值（99）。</param>
    /// <returns>该尊者自己的累计击杀数（用于日志与"是否已满 99"判定）。</returns>
    internal static int NoteKill(Creature? killer, int threshold)
    {
        int mine = 0;
        try
        {
            TotalPlayerKills++;

            if (killer is not null)
            {
                PerKiller.TryGetValue(killer, out mine);
                mine++;
                PerKiller[killer] = mine;
                if (!KillerName.ContainsKey(killer)) KillerName[killer] = SafeName(killer);
                if (mine >= threshold) AnyKillerReachedThreshold = true;
            }

            OnChanged?.Invoke();
        }
        catch (Exception e) { Log("击杀记账失败: " + e.Message); }
        return mine;
    }

    /// <summary>记一笔尊者对玩家造成的伤害（大数字展示用）。</summary>
    internal static void NoteDamage(long damage)
    {
        try
        {
            if (damage <= 0L) return;
            TotalZunzheDamage += damage;
            OnChanged?.Invoke();
        }
        catch { /* 纯展示，静默 */ }
    }

    /// <summary>查某位尊者已经击杀了几次（Power 实例读它，避免各算各的）。</summary>
    internal static int KillCountOf(Creature? killer)
    {
        try
        {
            if (killer is null) return 0;
            PerKiller.TryGetValue(killer, out int v);
            return v;
        }
        catch { return 0; }
    }

    /// <summary>一位尊者的独立计数快照（HUD 逐行显示用）。</summary>
    internal readonly struct KillerEntry
    {
        internal readonly string Name;
        internal readonly int Count;
        internal KillerEntry(string name, int count) { Name = name; Count = count; }
    }

    /// <summary>
    /// ★第191轮：取**全部**尊者的独立计数（按次数降序），供 HUD 逐位显示。
    /// 旧实现只暴露 TopKiller 一位，用户要求"每个尊者独立计数"都看得见。
    /// </summary>
    internal static List<KillerEntry> Snapshot()
    {
        var list = new List<KillerEntry>();
        try
        {
            foreach (var kv in PerKiller)
            {
                string name = "尊者";
                if (KillerName.TryGetValue(kv.Key, out string? n) && !string.IsNullOrEmpty(n)) name = n;
                list.Add(new KillerEntry(name, kv.Value));
            }
            // 次数多的排前面，同次数按名字稳定排序（避免每帧跳动）
            list.Sort((a, b) =>
            {
                int c = b.Count.CompareTo(a.Count);
                return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
            });
        }
        catch (Exception e) { Log("快照失败: " + e.Message); }
        return list;
    }

    /// <summary>目前杀得最多的那位尊者的次数（HUD 副行用）。</summary>
    internal static int TopKillerCount
    {
        get
        {
            try
            {
                int best = 0;
                foreach (var kv in PerKiller) if (kv.Value > best) best = kv.Value;
                return best;
            }
            catch { return 0; }
        }
    }

    /// <summary>目前杀得最多的那位尊者的名字（HUD 副行用）。</summary>
    internal static string TopKillerName
    {
        get
        {
            try
            {
                object? bestKey = null;
                int best = 0;
                foreach (var kv in PerKiller)
                {
                    if (kv.Value <= best) continue;
                    best = kv.Value;
                    bestKey = kv.Key;
                }
                if (bestKey is not null && KillerName.TryGetValue(bestKey, out string? n) && !string.IsNullOrEmpty(n)) return n;
                return "尊者";
            }
            catch { return "尊者"; }
        }
    }

    private static string SafeName(Creature c)
    {
        try { return string.IsNullOrWhiteSpace(c.Name) ? "尊者" : c.Name; }
        catch { return "尊者"; }
    }

    private static void Log(string msg)
    {
        try { GD.PrintErr("[蛊界击杀台账] " + msg); } catch { }
    }
}

/// <summary>
/// 战斗内大数字面板：巨大字号显示「你被击杀 N 次」「尊者累计伤害 M」，
/// 并**逐行列出每位尊者各自的击杀进度**（用户第191轮要求）。
///
/// 字号刻意做到与本体伤害浮字同量级（用户截图里那种 8 位大数）。
/// 整层 <see cref="MouseFilterEnum.Ignore"/>，不挡出牌/拖牌/点遗物。
/// </summary>
internal sealed partial class GuZunzheKillHudLayer : Control
{
    /// <summary>大数字字号（用户要"和那样大的数字一样显示"）。</summary>
    private const int BigFont = 74;
    private const int MidFont = 44;
    private const int SmallFont = 22;

    /// <summary>面板左上角锚点（避开顶部血条/右上时间，落在左侧中部）。</summary>
    private static readonly Vector2 PanelPos = new(24f, 96f);

    private readonly Label _kills;
    private readonly Label _damage;
    private readonly Label _perKiller;
    private readonly ColorRect _backdrop;

    /// <summary>
    /// ★R199-E3（2026-12-19）：脏标记。原本 `GuZunzheKillTracker.OnChanged` 直接指向
    /// <see cref="Refresh"/>，于是**每记一笔伤害/击杀都同步重画一次**（`NoteDamage` 在每次
    /// 打在玩家身上的伤害后都会调用）。尊者一场动辄上千段伤害 ⇒ 同一帧内重复重绘多次，
    /// 每次都要重建「逐位尊者进度」整段文本（<see cref="GuZunzheKillTracker.Snapshot"/> 要
    /// 新建 List ＋ 排序 ＋ StringBuilder），既拖慢主线程又让大数字在同一帧里跳变。
    /// ⇒ 记账侧只置位，真正的重绘挪到 <see cref="_Process"/>，每帧最多一次。
    /// </summary>
    private bool _dirty;

    public GuZunzheKillHudLayer()
    {
        Name = "GuZunzheKillHud";
        // 铺满屏幕但不拦鼠标 —— 出牌、拖牌、点遗物全部照常。
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        // ★第191轮②：半透明深色底板。截图证明这块区域正叠着本体巨大的伤害浮字，
        //   纯文字无底色会完全糊在一起（这是"看不见"的第三个原因）。
        _backdrop = new ColorRect
        {
            Color = new Color(0.03f, 0.02f, 0.05f, 0.55f),
            MouseFilter = MouseFilterEnum.Ignore,
            Position = PanelPos + new Vector2(-12f, -8f),
            Size = new Vector2(560f, 340f),
        };
        AddChild(_backdrop);

        _kills = MakeLabel(BigFont, new Color(1f, 0.42f, 0.36f));
        AddChild(_kills);

        _damage = MakeLabel(MidFont, new Color(1f, 0.86f, 0.52f));
        AddChild(_damage);

        _perKiller = MakeLabel(SmallFont, new Color(0.86f, 0.9f, 1f));
        AddChild(_perKiller);

        Place(_kills, PanelPos + new Vector2(4f, 0f));
        Place(_damage, PanelPos + new Vector2(8f, 108f));
        Place(_perKiller, PanelPos + new Vector2(8f, 176f));

        Refresh();
    }

    /// <summary>
    /// ★第191轮①：显式灌字体。裸 CanvasLayer 拿不到场景主题字体，
    /// 默认 fallback 字体**不含中文** ⇒ 面板文字全是空白，这就是"挂上了看不见"的主因。
    /// </summary>
    internal void ApplyFont(Font? font)
    {
        try
        {
            if (font is null) return;
            foreach (Label l in new[] { _kills, _damage, _perKiller })
            {
                if (l is null || !GodotObject.IsInstanceValid(l)) continue;
                l.AddThemeFontOverride("font", font);
            }
        }
        catch (Exception e)
        {
            try { GD.PrintErr("[蛊界击杀HUD] 灌字体失败（沿用默认）: " + e.Message); } catch { }
        }
    }

    private static Label MakeLabel(int fontSize, Color color)
    {
        var l = new Label
        {
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        l.AddThemeFontSizeOverride("font_size", fontSize);
        l.AddThemeColorOverride("font_color", color);
        // 深色描边，保证大数字在任何背景上都读得清（本体浮字同思路）。
        l.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.03f, 0.05f, 0.98f));
        l.AddThemeConstantOverride("outline_size", 10);
        return l;
    }

    private static void Place(Control c, Vector2 pos)
    {
        c.SetAnchorsPreset(LayoutPreset.TopLeft);
        c.Position = pos;
    }

    /// <summary>
    /// 记账回调入口（E3）：只置脏位。真正的重绘由 <see cref="_Process"/> 每帧最多做一次。
    /// </summary>
    internal void MarkDirty() => _dirty = true;

    /// <summary>
    /// ★R199-E3：帧末合并刷新。同一帧内无论记了多少笔伤害/击杀，这里只重画一次。
    /// 全程 try/catch —— 纯表现层，绝不允许把战斗流程打断。
    /// </summary>
    public override void _Process(double delta)
    {
        if (!_dirty) return;
        _dirty = false;
        Refresh();
    }

    /// <summary>按台账重画三个数 ＋ 每尊者独立进度。</summary>
    public void Refresh()
    {
        try
        {
            _kills.Text = "你被击杀 " + GuZunzheKillTracker.TotalPlayerKills + " 次";
            _damage.Text = "尊者累计伤害 " + GuZunzheKillTracker.TotalZunzheDamage;

            // ★第191轮③：逐位列出每位尊者各自的计数（不再只显示杀最多的那一位）
            List<GuZunzheKillTracker.KillerEntry> all = GuZunzheKillTracker.Snapshot();
            if (all.Count == 0)
            {
                _perKiller.Text = "尚无尊者击杀记录（每位满 99 次触发坏结局）";
            }
            else
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < all.Count; i++)
                {
                    if (i > 0) sb.Append('\n');
                    GuZunzheKillTracker.KillerEntry e = all[i];
                    sb.Append(e.Name).Append(' ').Append(e.Count).Append(" / 99");
                    if (e.Count >= 99) sb.Append("  → 坏结局");
                }
                _perKiller.Text = sb.ToString();
            }
        }
        catch (Exception e)
        {
            try { GD.PrintErr("[蛊界击杀HUD] 刷新失败: " + e.Message); } catch { }
        }
    }

    public override void _ExitTree()
    {
        base._ExitTree();
        try { GuZunzheKillTracker.OnChanged = null; } catch { }
    }
}

/// <summary>
/// HUD 装配器：战斗开始时挂上、离场时拆掉。
///
/// ★ 下面两个补丁类都必须登记进 <c>ModEntry</c> 的 Group1 白名单，
///   否则会"装上但零触发"（ModEntry.cs:104 / :616 注释：带 [HarmonyPatch]
///   但不在 Group1/Group2 的类直接跳过 —— 第51轮音乐盒、第121轮都踩过）。
/// </summary>
internal static class GuZunzheKillHudHost
{
    /// <summary>★第191轮②：从 102 抬到 200 —— 要压在 NGlobalUi 与伤害浮字之上。</summary>
    private const int HudLayer = 200;

    private static CanvasLayer? _layer;
    private static GuZunzheKillHudLayer? _hud;

    /// <summary>幂等：确保全局有且只有一层 HUD。</summary>
    internal static void EnsureAttached(NCombatRoom? room)
    {
        try
        {
            if (_layer is not null && GodotObject.IsInstanceValid(_layer))
            {
                _hud?.Refresh();
                return;
            }
            if (room is null || !GodotObject.IsInstanceValid(room)) return;

            var tree = room.GetTree();
            var root = tree?.Root;
            if (root is null || !GodotObject.IsInstanceValid(root)) return;

            var layer = new CanvasLayer { Layer = HudLayer };
            var hud = new GuZunzheKillHudLayer();

            // ★第191轮①：字体必须在 AddChild 之前/之后都行，但要在首帧绘制前灌好。
            //   NCombatRoom : Control ⇒ 能取到游戏主题字体（自带中文字形回退链）。
            Font? font = null;
            try { font = room.GetThemeDefaultFont(); } catch { }
            font ??= ResolveFontFromScene(root);
            try { font ??= ThemeDB.FallbackFont; } catch { }
            if (font is not null) hud.ApplyFont(font);

            layer.AddChild(hud);
            root.AddChild(layer);

            _layer = layer;
            _hud = hud;
            // ★R199-E3：订阅「置脏位」而不是「同步重绘」。
            GuZunzheKillTracker.OnChanged = hud.MarkDirty;
            hud.Refresh();

            GD.Print("[蛊界击杀HUD] 覆盖层已挂上（CanvasLayer " + HudLayer
                     + "，字体=" + (font is null ? "未取到" : font.GetType().Name)
                     + "，可见=" + hud.Visible + "）");
        }
        catch (Exception e)
        {
            try { GD.PrintErr("[蛊界击杀HUD] 挂载失败（不影响战斗）: " + e.Message); } catch { }
        }
    }

    /// <summary>
    /// 兜底抄字体：扫场上任一设了 font override 的 Label（与 `GuEnergyCounterSafePatch.ResolveFont` 同法）。
    /// </summary>
    private static Font? ResolveFontFromScene(Node root)
    {
        try
        {
            foreach (Node n in root.FindChildren("*", "Label", true, false))
            {
                if (n is not Control c) continue;
                if (!c.HasThemeFontOverride("font")) continue;
                Font? f = c.GetThemeFont("font");
                if (f is not null) return f;
            }
        }
        catch { }
        return null;
    }

    /// <summary>战斗房间离场：拆 HUD ＋ 清台账，不带脏数据进下一场。</summary>
    internal static void Detach(NCombatRoom? room)
    {
        try
        {
            GuZunzheKillTracker.OnChanged = null;
            GuZunzheKillTracker.ResetForNewCombat();
            if (_layer is not null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
            _layer = null;
            _hud = null;
        }
        catch (Exception e)
        {
            try { GD.PrintErr("[蛊界击杀HUD] 拆除失败（不影响流程）: " + e.Message); } catch { }
        }
    }
}
