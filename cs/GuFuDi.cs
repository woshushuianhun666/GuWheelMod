// 福地 / 洞天（2026-11-26 用户需求）。
//   · 右键仙窍遗物 → 打开福地面板（背景用用户给的「九天之上·五域之下」图）
//   · 六转后**每前进一层累积 1 次**可用次数（类似篝火，可攒）
//   · 次数可花在：休息（回血）/ 锻造（升级一张牌）
//   · 修为 8 转起，福地**进化为洞天**（标题与描述变化，次数上限提高）
// 道痕永久账本也放这里（同属跨战斗修行数据）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>道痕账本兼容层：统一转发到分流派账本 GuDaoHen（2026-11-26 改为不互斥分账）。</summary>
internal static class GuDaoHenBook
{
    internal static int Total
    {
        get => GuDaoHen.Total;
        set { /* 读档由 GuDaoHen.Deserialize 负责，这里不再单独存 */ }
    }

    /// <summary>
    /// 出牌累积。
    /// ⚠ 2026-11-28 修正用户实测：「打出律道卡不加律道道痕，却加宙道道痕」。
    /// 旧写法不分牌，一律加进**当前最多**那道 —— 而仙胎蛊让 34 道各 2000 打平后，
    /// 第一名被某一道长期占住（本次存档是宙道 10456），于是每张牌都往同一道堆，
    /// 律道卡加的道痕也记到了宙道头上。
    /// 现在按**打出那张卡自己的道属**入账；判不出道属时才退回原来的「最多那道」。
    /// </summary>
    internal static void AddForCard(CardModel? card, int n)
    {
        if (n <= 0) return;
        string? school = GuDaoHen.SchoolOf(card);
        if (string.IsNullOrEmpty(school)) { Add(n); return; }
        GuDaoHen.Add(school!, n);
    }

    /// <summary>无卡牌来源的累积（渡劫奖励等）：计入玩家当前最多的一项流派（没有则律道）。</summary>
    internal static void Add(int n)
    {
        if (n <= 0) return;
        string school = GuDaoHen.Book.Count == 0
            ? "律道"
            : GuDaoHen.Book.OrderByDescending(kv => kv.Value).First().Key;
        GuDaoHen.Add(school, n);
    }

    internal static void Reset() => GuDaoHen.Reset();
}

/// <summary>福地状态与晋升联动。</summary>
internal static class GuFuDi
{
    /// <summary>可用次数（每层 +1，可累积）。</summary>
    internal static int Charges;
    /// <summary>是否已进化洞天（8 转起）。</summary>
    internal static bool IsDongTian => GuEconomy.Rank >= 8;

    /// <summary>
    /// 升仙纳气记录的「三气圆满度」（0~3）。升仙小游戏每过一劫 +1，
    /// 用户 2026-11-27：纳气吸收的三气越多，福地等级越高、初始自产仙元越多。
    /// </summary>
    internal static int QiQuality;

    /// <summary>
    /// 福地等级（用户 2026-11-27 表格）：
    ///   丁/丙等 → 下等（≤300 万亩·小型·十几颗）
    ///   乙等    → 中等（400~600 万亩·中型·二十几颗）
    ///   甲等    → 上等（700~900 万亩·大型·三十几颗）
    ///   十绝体  → 特等（1000~2000 万亩·巨型·五十几颗）
    /// 纳气圆满度可在**同档内**把面积/仙元往区间上限推，不跨档（跨档必须靠资质）。
    /// </summary>
    internal static (string grade, string area, string river, string yield) GradeInfo()
    {
        string apt = "丙等";
        try { apt = GuWheelState.Current?.Apt ?? "丙等"; } catch { }

        // 资质定档
        int tier;   // 0=下等 1=中等 2=上等 3=特等
        if (apt == "十绝体") tier = 3;
        else if (apt is "甲等九成九" or "甲等") tier = 2;
        else if (apt == "乙等") tier = 1;
        else tier = 0;

        // 纳气质量 0~3 → 同档内 3 个位置（低/中/高）
        int q = Math.Clamp(QiQuality, 0, 3);
        int pos = q == 0 ? 0 : q == 1 ? 1 : q == 2 ? 1 : 2;   // 0→低 1→中 2→中 3→高

        return tier switch
        {
            3 => (pos == 2 ? "特等福地" : "特等福地",
                  pos == 0 ? "1000~1300 万亩" : pos == 1 ? "1400~1700 万亩" : "1800~2000 万亩",
                  "巨型",
                  pos == 0 ? "五十几颗（50~53）" : pos == 1 ? "五十几颗（54~56）" : "五十几颗（57~59）"),
            2 => ("上等福地",
                  pos == 0 ? "700~760 万亩" : pos == 1 ? "770~830 万亩" : "840~900 万亩",
                  "大型",
                  pos == 0 ? "三十几颗（30~33）" : pos == 1 ? "三十几颗（34~36）" : "三十几颗（37~39）"),
            1 => ("中等福地",
                  pos == 0 ? "400~460 万亩" : pos == 1 ? "470~530 万亩" : "540~600 万亩",
                  "中型",
                  pos == 0 ? "二十几颗（20~23）" : pos == 1 ? "二十几颗（24~26）" : "二十几颗（27~29）"),
            _ => ("下等福地",
                  pos == 0 ? "≤100 万亩" : pos == 1 ? "≤200 万亩" : "≤300 万亩",
                  "小型",
                  pos == 0 ? "十几颗（10~13）" : pos == 1 ? "十几颗（14~16）" : "十几颗（17~19）"),
        };
    }

    /// <summary>福地属性的一行摘要（供面板与进入时提示用）。</summary>
    internal static string GradeSummary()
    {
        var g = GradeInfo();
        string apt = "丙等";
        try { apt = GuWheelState.Current?.Apt ?? "丙等"; } catch { }
        return g.grade + "（资质 " + apt + "，纳气 " + QiQuality + "/3）\n"
             + "面积：" + g.area + "\n"
             + "光阴支流：" + g.river + "\n"
             + "初始自产仙元：" + g.yield;
    }

    /// <summary>
    /// 是否已升仙六转（福地面板只对已升仙者有意义）。
    /// 用户 2026-11-29：仙窍福地 = 升仙六转后的产物，转数即判据。
    /// ⚠ 不用 GuAscension.Ascended：那是内存标记，读档后恒为 false。
    ///
    /// ★2026-12-01 用户新口径（放宽）：
    ///   「当前修为 ≥ 六转，或持有六/七/八/九转仙窍、十转修为，**满足一个**就能右键进福地」。
    ///   为什么必须放宽：仙窍遗物自带独立账本（GuXianQiaoRelic.Rank），
    ///   与全局 GuEconomy.Rank 是两套数，链式晋升时二者会不同步 ——
    ///   只读全局 Rank 就会出现「明明有八转仙窍却进不去」。
    /// </summary>
    internal static bool Unlocked => HighestRank() >= 6;

    /// <summary>
    /// 取「当前修为」与「身上仙窍/空窍遗物转数」的较大值。
    /// 这样无论哪一路数据更新都能开门；十转封顶天然 ≥ 6。
    /// 任何一路读失败只记日志、不抛异常，避免右键时崩界面。
    /// </summary>
    internal static int HighestRank()
    {
        int best = 0;
        try { best = GuEconomy.Rank; } catch { }

        try
        {
            var me = LocalMe();
            if (me is not null)
            {
                foreach (var r in me.Relics)
                {
                    int rr = RelicRankOf(r);
                    if (rr > best) best = rr;
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[福地] 读仙窍转数失败（已忽略）: " + e.Message); }

        return best;
    }

    /// <summary>
    /// 取本地玩家。
    /// ⚠ <c>GuFuDiPanel</c> 里另有一个同名私有 <c>Me()</c>，不在本类作用域，不能直接调。
    /// 这里按项目里已验证的写法自行解析。
    /// </summary>
    private static Player? LocalMe()
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            if (rm is null || !rm.IsInProgress) return null;
            return LocalContext.GetMe(rm.DebugOnlyGetState());
        }
        catch { return null; }
    }

    /// <summary>
    /// 从一件遗物上读「转数」。
    /// 兼容两种来源：① 蛊界自己的 GuXianQiaoRelic（有 Rank 属性）；
    /// ② 角色工程的空窍链（GuKongQiao* 系列，Rank 为 abstract 属性）。
    /// 都靠反射读 Rank，避免本工程硬引用角色工程的类型。
    /// </summary>
    private static int RelicRankOf(object? relic)
    {
        if (relic is null) return 0;
        try
        {
            var t = relic.GetType();
            string n = t.Name;
            // 只认蛊界的仙窍/空窍，别把别的遗物乱算进来
            bool ours = n.Contains("XianQiao", StringComparison.OrdinalIgnoreCase)
                     || n.Contains("KongQiao", StringComparison.OrdinalIgnoreCase);
            if (!ours) return 0;

            var p = t.GetProperty("Rank",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (p is null || p.PropertyType != typeof(int)) return 0;
            object? v = p.GetValue(relic);
            return v is int i ? i : 0;
        }
        catch { return 0; }
    }

    /// <summary>四种仙元的当前数量（账本为青提当量，按单颗折算率换算显示）。</summary>
    internal static string XianYuanLines()
    {
        long q = GuXianYuan.QingTi;
        int rank = GuEconomy.Rank;
        string Mark(int r) => r == rank ? " ▸当前" : "";
        return "青提仙元 ×" + q + "（六转）" + Mark(6) + "\n"
             + "红枣仙元 ×" + (q / 100) + "（七转）" + Mark(7) + "\n"
             + "白荔仙元 ×" + (q / 10_000) + "（八转）" + Mark(8) + "\n"
             + "黄杏仙元 ×" + (q / 1_000_000) + "（九转）" + Mark(9);
    }
    /// <summary>
    /// 次数上限。★2026-12-01 用户要求「改为没有上限，但是显示当前积累次数」⇒ 不再封顶。
    /// 保留本属性是为了兼容面板/日志里 `Charges + " / " + Cap` 的写法：
    /// 改为 <see cref="int.MaxValue"/> 后 `Charges >= Cap` 永假，即真正无上限。
    /// 显示侧已改为「累计 N 次（无上限）」，不再显示分母。
    /// </summary>
    internal static int Cap => int.MaxValue;

    /// <summary>是否无上限（面板据此切换显示文案）。</summary>
    internal static bool Uncapped => true;

    internal static string Name => IsDongTian ? "洞天" : "福地";

    internal static void OnRankUp(int rank)
    {
        if (rank == 8) GD.Print("[福地] 修为达 8 转 —— 福地进化为【洞天】！");
    }

    /// <summary>每前进一层累积一次（六转后才有）。★已改为无上限。</summary>
    internal static void OnFloor()
    {
        if (HighestRank() < 6) return;   // 2026-12-01：与 Unlocked 同一口径（修为或仙窍任一达六转）
        Charges++;
        GuEconomy.Save(); GuEconomy.Notify();
        GD.Print("[" + Name + "] 累积 1 次（当前累计 " + Charges + " 次，无上限）");
    }

    /// <summary>休息：回复 30% 最大生命（洞天 40%）。</summary>
    internal static async Task<bool> Rest(Player p)
    {
        if (Charges <= 0 || p?.Creature is null) return false;
        Charges--;
        var c = p.Creature;
        decimal heal = Math.Max(1m, c.MaxHp * (IsDongTian ? 0.4m : 0.3m));
        await CreatureCmd.Heal(c, heal);
        GuEconomy.Save(); GuEconomy.Notify();
        GD.Print("[" + Name + "] 休息 → 回复 " + (int)heal + " 生命（余 " + Charges + " 次）");
        return true;
    }

    /// <summary>锻造：升级牌组里第一张可升级的牌。</summary>
    internal static async Task<bool> Forge(Player p)
    {
        if (Charges <= 0 || p?.Deck?.Cards is null) return false;
        CardModel? target = null;
        foreach (var c in p.Deck.Cards)
        {
            try { if (c is not null && !c.IsUpgraded && c.MaxUpgradeLevel > 0) { target = c; break; } }
            catch { }
        }
        if (target is null) { GD.Print("[" + Name + "] 没有可升级的牌"); return false; }
        Charges--;
        try { CardCmd.Upgrade(target); }
        catch (Exception e) { GD.PrintErr("[" + Name + "] 锻造失败: " + e.Message); Charges++; return false; }
        GuEconomy.Save(); GuEconomy.Notify();
        GD.Print("[" + Name + "] 锻造 → 升级 " + target.Title + "（余 " + Charges + " 次）");
        await Task.CompletedTask;
        return true;
    }

    internal static void Reset() { Charges = 0; }
}

/// <summary>
/// 福地面板：背景图 + 次数 + 休息/锻造按钮。右键仙窍遗物打开，ESC/再右键关闭。
/// ⚠ Godot 派生类必须 partial 且不能嵌套。
/// </summary>
public sealed partial class GuFuDiPanel : Control
{
    private static CanvasLayer? _layer;
    private static GuFuDiPanel? _inst;

    internal static bool IsOpen => _inst is not null && GodotObject.IsInstanceValid(_inst);

    /// <summary>
    /// 用户 2026-11-27：升仙成功即进入福地，**立刻**展示福地状态
    /// （等级／面积／光阴支流／初始自产仙元）。
    /// 与 Toggle 的差别：已打开时不关闭，避免自动流程把面板关掉。
    /// </summary>
    internal static void OpenAuto()
    {
        try
        {
            if (IsOpen) return;
            var tree = (Engine.GetMainLoop() as SceneTree)?.Root;
            if (tree is null) { GD.PrintErr("[福地] 无场景树，无法自动展示"); return; }
            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuFuDiPanel();
            _layer.AddChild(_inst);
            tree.AddChild(_layer);
            GD.Print("[福地] 升仙入福地，自动展示状态：" + GuFuDi.GradeInfo().grade);
        }
        catch (Exception e) { GD.PrintErr("[福地] 自动展示失败: " + e.Message); }
    }

    internal static void Toggle(Node anyNode)
    {
        try
        {
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            if (_inst is not null && GodotObject.IsInstanceValid(_inst)) { Close(); return; }
            _layer = new CanvasLayer { Layer = 100 };
            _inst = new GuFuDiPanel();
            _layer.AddChild(_inst);
            tree.Root.AddChild(_layer);
        }
        catch (Exception e) { GD.PrintErr("[福地] 面板打开失败: " + e.Message); }
    }

    /// <summary>
    /// 未升仙六转时的提示：浮一条字，不打开面板。
    /// 用户 2026-11-29：仙窍福地只在升仙六转后才开，未到时右键只提示。
    /// </summary>
    internal static void NotifyLocked(Node anyNode)
    {
        try
        {
            var tree = anyNode?.GetTree();
            if (tree?.Root is null) return;
            var layer = new CanvasLayer { Layer = 120 };
            var label = new Label
            {
                Text = "仙窍福地未开 —— 需先升仙六转（当前 " + GuEconomy.Rank + " 转）",
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            label.AddThemeFontSizeOverride("font_size", 26);
            label.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.45f));
            label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
            label.AddThemeConstantOverride("outline_size", 6);
            label.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
            label.Position = new Vector2(-320, -180);
            label.Size = new Vector2(640, 40);
            layer.AddChild(label);
            tree.Root.AddChild(layer);

            // 1.8 秒后淡出销毁
            var timer = tree.CreateTimer(1.8);
            if (timer is not null)
            {
                timer.Timeout += () =>
                {
                    try
                    {
                        var tw = layer.CreateTween();
                        tw.TweenProperty(label, "modulate:a", 0f, 0.35f);
                        tw.TweenCallback(Callable.From(() => { try { layer.QueueFree(); } catch { } }));
                    }
                    catch { try { layer.QueueFree(); } catch { } }
                };
            }
            else
            {
                try { layer.QueueFree(); } catch { }
            }
        }
        catch (Exception e) { GD.PrintErr("[福地] 未解锁提示失败: " + e.Message); }
    }

    internal static void Close()
    {
        // 抽奖抽到「进入一场战斗」：必须在面板真正消失之后再切房间，
        // 否则 EnterRoomDebug 的 ClearScreens 会把面板连同转场一起清掉。
        bool startBattle = _inst is not null && _inst._pendingBattleOnClose;
        if (_inst is not null) _inst._pendingBattleOnClose = false;

        try { _layer?.QueueFree(); } catch { }
        _inst = null; _layer = null;

        if (startBattle) _ = StartPendingBattleAsync();
    }

    private static async Task StartPendingBattleAsync()
    {
        try
        {
            var p = Me();
            if (p is null) return;
            await GuXianLottery.TriggerPendingBattleAsync(p);
        }
        catch (Exception e) { GD.PrintErr("[福地] 待触发战斗失败: " + e.Message); }
    }

    /// <summary>底部操作背板总高：信息带96 + 按钮带56 + 结果带32 + 提示带28 + 留白</summary>
    private const float BottomBandHeight = 252f;

    private Label _info = null!;
    private Label _result = null!;
    private Label _xian = null!;
    private Label _grade = null!;
    private Button _rest = null!;
    private Button _forge = null!;
    private Button _tianyi = null!;
    private Button _daai = null!;
    private MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantInventory? _shop;

    public GuFuDiPanel()
    {
        // ★R197c：用户口径「每次进入火堆/福地……离开后重置」。
        //   福地面板每次打开都是 new GuFuDiPanel()（OpenAuto:311 / Toggle:327 两条路径都新建），
        //   所以构造函数就是"进入福地"的唯一汇聚点。炼蛊六法次数在此清零。
        try { GuLianQuota.Reset(); } catch (Exception e) { GD.PrintErr("[炼蛊·次] 福地重置失败: " + e.Message); }

        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        // 背景：用户给的九天五域图
        var bg = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        try
        {
            var tex = GD.Load<Texture2D>("res://images/gu_fudi.png");
            if (tex is not null) bg.Texture = tex;
        }
        catch (Exception e) { GD.PrintErr("[福地] 背景加载失败: " + e.Message); }
        AddChild(bg);

        // 压暗遮罩，保证文字可读
        var dim = new ColorRect { Color = new Color(0f, 0f, 0f, 0.45f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);

        var title = Mk(GuFuDi.Name + " · 九天之上，五域之下，内蕴一界", 30, new Color(0.95f, 0.88f, 0.55f));
        title.SetAnchorsPreset(LayoutPreset.TopWide);
        title.OffsetTop = 24; title.OffsetBottom = 68;
        AddChild(title);

        // ── 底部操作区背板（2026-11-28 UI 重排）──
        // 原来 _info / row / _result / hint 四者都用 BottomWide 挤在同一 Y 区间：
        // _info 只给 50px 高，但内容是 3 行（福地状态 + 抽奖累计 + 保底进度），
        // Label 不裁剪 → 文字溢出压在按钮行上，看着像按钮坏了。
        // 现在改为「背板 + 自上而下四条互不重叠的横带」，并给足行高。
        var plate = new ColorRect
        {
            Color = new Color(0.04f, 0.05f, 0.08f, 0.72f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        plate.SetAnchorsPreset(LayoutPreset.BottomWide);
        plate.OffsetTop = -BottomBandHeight; plate.OffsetBottom = 0;
        AddChild(plate);

        var plateLine = new ColorRect
        {
            Color = new Color(0.95f, 0.88f, 0.55f, 0.35f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        plateLine.SetAnchorsPreset(LayoutPreset.BottomWide);
        plateLine.OffsetTop = -BottomBandHeight; plateLine.OffsetBottom = -BottomBandHeight + 2;
        AddChild(plateLine);

        // 第 1 带：福地状态 + 抽奖累计 + 保底进度（3 行，字号 18 → 约 78px，给 96px）
        _info = Mk("", 18, new Color(0.95f, 0.95f, 0.95f));
        _info.SetAnchorsPreset(LayoutPreset.BottomWide);
        _info.OffsetTop = -244; _info.OffsetBottom = -148;
        _info.AutowrapMode = TextServer.AutowrapMode.Off;
        AddChild(_info);

        // 仙元数量（用户 2026-11-27：六/七/八/九转各自仙元颗数要显示出来）—— 左下角
        _xian = new Label
        {
            Text = "",
            HorizontalAlignment = HorizontalAlignment.Left,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _xian.AddThemeFontSizeOverride("font_size", 17);
        _xian.AddThemeColorOverride("font_color", new Color(0.75f, 0.9f, 0.7f));
        _xian.SetAnchorsPreset(LayoutPreset.BottomLeft);
        // 抬到背板之上，避免和底部按钮带抢位置（背板高 BottomBandHeight）
        _xian.OffsetLeft = 36;
        _xian.OffsetTop = -BottomBandHeight - 132; _xian.OffsetBottom = -BottomBandHeight - 12;
        AddChild(_xian);

        // 福地属性面板（用户 2026-11-27 表格：资质→等级/面积/光阴支流/初始自产仙元）—— 右下角
        _grade = new Label
        {
            Text = "",
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _grade.AddThemeFontSizeOverride("font_size", 17);
        _grade.AddThemeColorOverride("font_color", new Color(0.95f, 0.88f, 0.55f));
        _grade.SetAnchorsPreset(LayoutPreset.BottomRight);
        _grade.OffsetRight = -36;
        _grade.OffsetTop = -BottomBandHeight - 132; _grade.OffsetBottom = -BottomBandHeight - 12;
        AddChild(_grade);

        // 第 2 带：按钮行（独占 56px，上下都不与文字带相交）
        // 总宽从 1080 收到 946，窄窗口下不再互相挤压
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.SetAnchorsPreset(LayoutPreset.BottomWide);
        row.OffsetLeft = 24; row.OffsetRight = -24;
        row.OffsetTop = -142; row.OffsetBottom = -86;
        row.AddThemeConstantOverride("separation", 14);
        AddChild(row);

        // ★2026-12-16 第197轮：炼蛊六道（合炼/逆炼/升炼/平炼/残炼/炼己）。
        //   与火堆里那个「炼蛊」入口是**同一个** GuLianPanel（同一套逻辑，两处入口）。
        //   不消耗福地次数，也不消耗火堆次数 —— 用户原话「这些都不消耗火堆篝火行动次数」。
        //   放这一行的第一个位置，与休息/锻造并列但明确不吃次数（Tooltip 写死这件事）。
        var lian = new Button { Text = "炼蛊（六道）", CustomMinimumSize = new Vector2(150, 52) };
        lian.AddThemeFontSizeOverride("font_size", 19);
        lian.TooltipText = "以蛊炼蛊、以蛊炼地、以蛊炼天、以蛊炼人、以人炼蛊。\n"
            + "合炼：两只同名蛊并一只，添一层重放　　逆炼：分解还原\n"
            + "升炼：一转升二转…封顶九转（附魔升级态全保留）\n"
            + "平炼：一变二（同流派低一转）　　残炼：随机淬一道附魔（同一张牌可叠多道）\n"
            + "附魔炼：定向淬「附魔·」16 种之一，优先挑牌组里还没有的那种（凑舞台剧用）\n"
            + "炼己：遗物换更高稀有 / 熔去后三选一\n"
            + "★ 六法每次进炉各可施行一次，离炉重置；不消耗福地休息／锻造次数，也不消耗火堆行动次数。";
        lian.Pressed += () => GuLianPanel.Toggle(this);
        row.AddChild(lian);

        _rest = new Button { Text = "休息（回血）", CustomMinimumSize = new Vector2(190, 52) };
        _rest.AddThemeFontSizeOverride("font_size", 19);
        _rest.TooltipText = "消耗 1 次福地次数回复生命。次数为 0 时不可用（六转后每前进一层 +1 次）。";
        _rest.Pressed += () => { var p = Me(); if (p is not null) _ = DoRest(p); };
        row.AddChild(_rest);

        _forge = new Button { Text = "锻造（升级牌）", CustomMinimumSize = new Vector2(190, 52) };
        _forge.AddThemeFontSizeOverride("font_size", 19);
        _forge.TooltipText = "消耗 1 次福地次数升级一张牌。次数为 0 时不可用（六转后每前进一层 +1 次）。";
        _forge.Pressed += () => { var p = Me(); if (p is not null) _ = DoForge(p); };
        row.AddChild(_forge);

        // ★2026-11-29 第44轮：这是**两套独立系统**，各一个按钮（用户澄清：渴求强者换名 = 难度系统；
//   天意侵蚀 + 天道代打 = 另一套，参考赛尔号混沌化身/魔君接管）。
        // ①「要大爱是吧，要仙尊是吧！」= 渴求强者换名版：三层三轴加压 + 战后加码奖励。
        _daai = new Button { Text = "要大爱是吧，要仙尊是吧！", CustomMinimumSize = new Vector2(290, 52) };
        _daai.AddThemeFontSizeOverride("font_size", 18);
        _daai.TooltipText = "渴求强者（换名）：主动给敌人三层加压，换战后更厚的机缘。"
            + "第1层血甲、第2层增益翻倍、第3层压你气机。不消耗福地次数。";
        _daai.Pressed += () => DoDaAi();
        row.AddChild(_daai);

        // ②「天意侵蚀」= 独立系统：出牌攒侵蚀，每跨 99 层触发天道代打。
        _tianyi = new Button { Text = "天意侵蚀", CustomMinimumSize = new Vector2(180, 52) };
        _tianyi.AddThemeFontSizeOverride("font_size", 18);
        _tianyi.TooltipText = "查看本场天意侵蚀进度。每跨过 99 层，天道便代你出手："
            + "自动打出手中所有可打出的牌（优先耗能更高的），并赐下天道化身、抽 9 张牌、3 点能量。"
            + "侵蚀值由初始遗物【天意侵蚀】按出牌累积，此处不可手动增加。";
        _tianyi.Pressed += () => DoTianYiInfo();
        row.AddChild(_tianyi);

        // 沟通宝黄天（用户 2026-11-27）：功能与商店一模一样 —— 直接内嵌本体商店货盘 UI
        // （抄本体伪商人 FakeMerchant 的做法：MerchantInventory.CreateForNormalMerchant +
        //  SetMerchantInventory + merchant_inventory.tscn + Open()），不切房间，
        // 免得走商店房间额外触发一次「每层 +1修为/-1寿元/受2伤」的推进结算。
        var baohuang = new Button { Text = "沟通宝黄天（商店）", CustomMinimumSize = new Vector2(216, 52) };
        baohuang.AddThemeFontSizeOverride("font_size", 19);
        baohuang.Pressed += () => { var p = Me(); if (p is not null) OpenShop(p); };
        row.AddChild(baohuang);

        // 仙元抽奖（用户 2026-11-27 重做：原神式保底，单抽/十连）
        var lot1 = new Button { Text = "抽奖×1", CustomMinimumSize = new Vector2(140, 52) };
        lot1.AddThemeFontSizeOverride("font_size", 18);
        lot1.TooltipText = "花 1 枚仙元石抽 1 次。" + GuXianLottery.RateText();
        lot1.Pressed += () => DoLottery(false);
        row.AddChild(lot1);

        var lot10 = new Button { Text = "十连（10送1）", CustomMinimumSize = new Vector2(160, 52) };
        lot10.AddThemeFontSizeOverride("font_size", 18);
        lot10.TooltipText = "花 10 枚仙元石抽 11 次（第 11 发赠送，不扣费但保底照常累计）。仙元石不足 10 枚不可用。\n"
            + "十连不设强制升档：四道保底各自独立计数，抽到哪档只重置该档那一道。";
        lot10.Pressed += () => DoLottery(true);
        row.AddChild(lot10);

        // 第 3 带：抽奖/操作结果回显（独占 30px）
        _result = Mk("", 17, new Color(0.9f, 0.85f, 0.5f));
        _result.SetAnchorsPreset(LayoutPreset.BottomWide);
        _result.OffsetTop = -80; _result.OffsetBottom = -48;
        _result.AutowrapMode = TextServer.AutowrapMode.Off;
        AddChild(_result);

        // 第 4 带：操作提示（独占 26px，贴底）
        var hint = Mk("右键仙窍 / ESC = 关闭　·　休息与锻造各消耗 1 次福地次数，六转后每前进一层累积 1 次，无上限累积",
            14, new Color(0.8f, 0.8f, 0.8f));
        hint.SetAnchorsPreset(LayoutPreset.BottomWide);
        hint.OffsetTop = -42; hint.OffsetBottom = -14;
        AddChild(hint);

        Refresh();
    }

    private void Refresh()
    {
        _info.Text = GuFuDi.Name + "　累计次数 " + GuFuDi.Charges + " 次（无上限）"
            + "　　修为 " + GuEconomy.Rank + " 转　道痕 " + GuDaoHenBook.Total;
        _xian.Text = "── 仙元 ──\n" + GuFuDi.XianYuanLines();
        // 福地属性面板（用户 2026-11-27 表格：资质→等级/面积/光阴支流/初始自产仙元）
        _grade.Text = "── 福地属性 ──\n" + GuFuDi.GradeSummary();
        // 仙元抽奖记录（永久属性累计与保底进度）
        _info.Text += "\n── 仙元抽奖 ── " + GuXianLottery.RecordSummary(Me());
        bool can = GuFuDi.Charges > 0;
        _rest.Disabled = !can;
        _forge.Disabled = !can;
        // ① 要大爱是吧，要仙尊是吧！（难度系统，2026-11-29 第44轮恢复）
        _daai.Text = GuDaAi.Maxed ? "要大爱是吧（3/3 已极）" : "要大爱是吧（" + GuDaAi.Tier + "/3）";
        _daai.Disabled = GuDaAi.Maxed;
        _info.Text += "\n── 大爱难度 ── " + GuDaAi.Summary();

        // ② 天意侵蚀（独立系统）：本场累计值与距下次代打的距离
        int tyCur = GuTianYiEngine.GetCount(Me());
        int tyNext = ((tyCur / GuTianYiErosionPower.Threshold) + 1) * GuTianYiErosionPower.Threshold;
        _tianyi.Text = "天意侵蚀 " + tyCur;
        _tianyi.Disabled = false;
        _info.Text += "\n── 天意侵蚀 ── 本场累计 " + tyCur + " 点"
            + "　距下次【天道代打】还差 " + Math.Max(0, tyNext - tyCur) + " 点（阈值 "
            + GuTianYiErosionPower.Threshold + "）";
        // 用户 2026-11-28 报「休息/锻造点不到」：真因之一是次数耗尽被置灰，
        // 界面上没写原因，看着像按钮坏了 → 直接把原因写出来。
        const string noCharge = "▸ 福地次数已用尽";
        if (!can)
            _result.Text = noCharge + "（当前 0 次）—— 休息与锻造暂不可用，六转后每前进一层 +1 次（无上限）";
        else if (_result.Text.StartsWith(noCharge, StringComparison.Ordinal))
            _result.Text = "";
    }

    private static string AptNow()
    {
        try { return GuWheelState.Current?.Apt ?? "丙等"; } catch { return "丙等"; }
    }

    private async Task DoRest(Player p)
    {
        bool ok = await GuFuDi.Rest(p);
        _result.Text = ok ? "▸ 静修养息，伤势渐复" : "▸ 没有可用次数";
        Refresh();
    }

    private async Task DoForge(Player p)
    {
        bool ok = await GuFuDi.Forge(p);
        _result.Text = ok ? "▸ 炉火淬炼，蛊虫更进一阶" : "▸ 无次数或无可升级之牌";
        Refresh();
    }

    /// <summary>
    /// 要大爱是吧，要仙尊是吧！（2026-11-29 第44轮）——「渴求强者」的换名版难度系统。
    /// 加一层难度：三轴平均加压 + 战后按层加码奖励。**不消耗福地次数**：
    /// 这是"主动加难度换收益"，不是"花资源变强"，两件事不能混。
    /// </summary>
    private void DoDaAi()
    {
        if (GuDaAi.Maxed) { _result.Text = "▸ 天意已极（3/3），无可再降"; Refresh(); return; }
        if (!GuFuDi.Unlocked)
        {
            _result.Text = "▸ 尚未升仙六转，天意不可闻";
            Refresh();
            return;
        }
        int next = GuDaAi.Tier + 1;
        if (!GuDaAi.AddTier()) { _result.Text = "▸ 天意已极"; Refresh(); return; }

        _result.Text = "▸ 降至第 " + next + " 层：" + GuDaAi.DescFor(next);
        GD.Print("[大爱] 福地加难度 → 第 " + next + " 层（不消耗福地次数）");

        // 若正在战斗中，立刻对场上敌人补加压
        try
        {
            var me = Me();
            var st = me?.Creature?.CombatState;
            if (st is not null)
            {
                var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext();
                _ = GuDaAiCombat.ApplyToAllEnemiesAsync(st, ctx);
            }
        }
        catch (Exception e) { GD.PrintErr("[大爱] 立即加压失败: " + e.Message); }

        Refresh();
    }

    /// <summary>
    /// 天意侵蚀进度查询（2026-11-29 第43轮）。
    /// 侵蚀值**不可手动加**：只由初始遗物「每打出 1 张牌 +9」累积（见 GuTianYiRelic.cs）。
    /// 这里只把当前进度与下次代打的距离说清楚，避免玩家以为按钮坏了。
    /// </summary>
    private void DoTianYiInfo()
    {
        int cur = GuTianYiEngine.GetCount(Me());
        int t = GuTianYiErosionPower.Threshold;
        int next = ((cur / t) + 1) * t;
        _result.Text = cur <= 0
            ? "▸ 本场尚未累积天意侵蚀（持有【天意侵蚀】遗物后，每打出 1 张牌 +9）"
            : "▸ 本场累计 " + cur + " 点　再积 " + Math.Max(0, next - cur) + " 点即触发【天道代打】"
              + "（已触发 " + (cur / t) + " 次）";
        GD.Print("[天意] 查询：本场 " + cur + " 点，阈值 " + t + "，距下次 " + Math.Max(0, next - cur));
        Refresh();
    }

    /// <summary>
    /// 仙元抽奖（2026-11-28 第 2 轮改造）：19 档等权池 + 四道独立保底闸门（参照赛尔号泰坦之灵抽奖）。
    ///
    /// 关键变化：**不再直接跑逻辑**，而是构造 GuXianLotteryAction 入队到
    /// RunManager.ActionQueueSynchronizer（与出牌/用药水同一套队列）。这样多人下主机广播、
    /// 客户端还原同一动作，且可回放、可单测。结果等 CompletionTask 完成后再读，
    /// 保证读到的 LastResult 是"奖已落袋"的最终态。
    /// </summary>
    private void DoLottery(bool ten)
    {
        var p = Me();
        if (p is null) return;
        var rel = GuXianLottery.RecordOf(p);
        if (rel is null) { _result.Text = "▸ 未持有仙元石遗物"; return; }
        if (GuEconomy.XianYuanShi < (ten ? 10 : 1))
        {
            _result.Text = "▸ 仙元石不足" + (ten ? " 10 枚（十连）" : " 1 枚");
            return;
        }

        var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
        if (rm is null || !rm.IsInProgress) { _result.Text = "▸ 当前不在对局中"; return; }

        bool inCombat = false;
        try { inCombat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsInProgress; }
        catch { }

        var action = new GuXianLotteryAction(p, ten, inCombat);
        _result.Text = ten ? "▸ 十连抽取中…" : "▸ 抽取中…";
        try
        {
            rm.ActionQueueSynchronizer.RequestEnqueue(action);
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙元抽奖] 入队失败: " + e.Message);
            _result.Text = "▸ 抽取失败（见日志）";
            return;
        }

        // 动作执行完再回显（不阻塞 UI 线程）
        _ = AfterLotteryAsync(action);
    }

    private async Task AfterLotteryAsync(GuXianLotteryAction action)
    {
        try
        {
            await action.CompletionTask;
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙元抽奖] 动作异常: " + e.Message);
        }

        string txt = string.IsNullOrEmpty(action.Result) ? "▸ 抽取未产生结果" : action.Result;
        _result.Text = txt;
        Refresh();

        // 「进入一场战斗」档：不能在此刻就切房间（会 ClearScreens 把面板一起清掉），
        // 所以记在遗物上，等面板关闭时由 Close() 接走。
        var rel = GuXianLottery.RecordOf(Me());
        if (rel is not null && rel.PendingBattle > 0)
        {
            _result.Text = txt + "\n▸ 待触发战斗 ×" + rel.PendingBattle + " —— 关闭面板后立即开战";
            _pendingBattleOnClose = true;
        }
    }

    /// <summary>抽到「进入一场战斗」后，关面板时是否要接着开战。</summary>
    private bool _pendingBattleOnClose;

    /// <summary>
    /// 沟通宝黄天（用户 2026-11-27）：功能与商店一模一样。
    /// 抄本体伪商人 FakeMerchant / NFakeMerchant 的做法：标准货盘 CreateForNormalMerchant →
    /// MerchantSynchronizer.SetMerchantInventory → 实例化 res://scenes/merchant/merchant_inventory.tscn
    /// → Initialize → Open()。挂在本面板内、不切房间 —— 切真商店房间会多触发一次
    /// 「每层 +1修为/-1寿元/受2伤」的推进结算，白扣。
    /// </summary>
    private void OpenShop(Player p)
    {
        try
        {
            if (_shop is not null && GodotObject.IsInstanceValid(_shop))
            {
                _shop.Open();   // 已打开过 → 重新展开商品
                _result.Text = "▸ 宝黄天重新展开";
                return;
            }
            var inv = MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory.CreateForNormalMerchant(p);
            MegaCrit.Sts2.Core.Runs.RunManager.Instance?.MerchantSynchronizer?.SetMerchantInventory(p, inv);

            var scene = GD.Load<PackedScene>("res://scenes/merchant/merchant_inventory.tscn");
            if (scene is null) { _result.Text = "▸ 找不到商店场景"; return; }
            _shop = scene.Instantiate() as MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantInventory;
            if (_shop is null) { _result.Text = "▸ 商店场景类型不符"; return; }

            _shop.MouseFilter = MouseFilterEnum.Ignore;   // 同 NFakeMerchant，等 Open() 才接管输入
            AddChild(_shop);                              // _Ready 在入树时自动跑（内部先置 -1000 收起）
            _shop.SetAnchorsPreset(LayoutPreset.FullRect);
            _shop.Initialize(inv, MegaCrit.Sts2.Core.Rooms.MerchantRoom.Dialogue);
            _shop.Open();
            GD.Print("[福地] 沟通宝黄天 → 商店货盘已展开");
            _result.Text = "▸ 宝黄天沟通中 —— 左上返回收起，ESC 关面板";
        }
        catch (Exception e)
        {
            _result.Text = "▸ 沟通宝黄天失败";
            GD.PrintErr("[福地] 宝黄天商店打开失败: " + e.Message);
        }
    }

    private static Player? Me()
    {
        var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
        return rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape)
        { Close(); GetViewport()?.SetInputAsHandled(); }
    }

    private static Label Mk(string t, int size, Color c)
    {
        var l = new Label { Text = t, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", c);
        return l;
    }
}
