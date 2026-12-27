// 蛊界·遗物层：把原先堆在元石计数器上的效果拆成独立遗物。
//   GuKongQiaoRelic        空窍（初始遗物，参照 miku332/STS2-GuZhenRen 的空窍结构自研）
//   GuTianYiZuoJuRelic     「被天意做局了，资本你赢了」：生命归0 → 寿元-25、生命上限-25、复活
//   GuXianJiYangShouRelic  「爬塔加修为，献祭阳寿」：每前进一层 → 修为+1、寿元-1、2点不致死伤害
//
// ⚠ 这些是**我们自己的**类与数值，只借鉴参考模组的建模思路（抽象遗物 + 转数 + SavedProperty）。
// 注册与初始遗物替换见 GuRelicRegisterPatch。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 空窍（初始遗物）。参照参考模组：遗物承载「转数 + 修为」，用 [SavedProperty] 随存档保留。
/// 转数显示在遗物计数器上；修为满自动升转（这里只做 1→5 转的线性骨架，度劫等留待后续）。
/// </summary>
public sealed class GuKongQiaoRelic : RelicModel
{
    private int _rank = 1;
    private int _xp;

    public override RelicRarity Rarity => RelicRarity.Starter;
    public override bool ShowCounter => true;
    public override int DisplayAmount => Rank;

    /// <summary>当前转数（1..9；参考模组 1-5 凡、6-9 仙）。</summary>
    [SavedProperty]
    public int Rank
    {
        get => _rank;
        set { AssertMutable(); _rank = Math.Clamp(value, 1, 9); }
    }

    /// <summary>空窍内积累的修为点数（扣除已消耗的晋升点数后的余额）。</summary>
    [SavedProperty]
    public int Xp
    {
        get => _xp;
        set { AssertMutable(); _xp = Math.Max(0, value); }
    }

    /// <summary>
    /// 晋升到下一转所需修为点数。**照参考模组 miku332/STS2-GuZhenRen 的 NeededXp**：
    /// 1→2 需 1、2→3 需 2、3→4 需 3、4→5 需 4、5→6 需 5、
    /// 6→7 需 2、7→8 需 2、8→9 需 3（参考模组 9→10 需 int.MaxValue，即十转不可达，这里九转封顶）。
    /// </summary>
    public int NeededXp => Rank switch
    {
        1 => 1, 2 => 2, 3 => 3, 4 => 4, 5 => 5,
        6 => 2, 7 => 2, 8 => 3,
        _ => int.MaxValue,   // 九转封顶
    };

    /// <summary>已投入晋升的修为总点数（用于把全局修为换算成空窍余额）。</summary>
    [SavedProperty]
    public int XpSpent { get; set; }

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        // 统一由 GuProgress 驱动（战斗胜利也会调），避免两套逻辑打架
        GuProgress.Check(Owner);
        return Task.CompletedTask;
    }
}

/// <summary>
/// 「被天意做局了，资本你赢了」：每次生命归 0 → 寿元 -25、生命上限 -25，并复活。
/// 寿元不足 25 时不再兜底（放行死亡 → 本体判负）。
/// 真正的拦截在 GuEcoDeathBlockPatch（Hook.ShouldDie），这里只作为「持有该遗物」的凭据与展示。
/// </summary>
public sealed class GuTianYiZuoJuRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Event;
    public override bool ShowCounter => true;
    public override int DisplayAmount => GuEconomy.ShouYuan;
}

/// <summary>
/// 「爬塔加修为，献祭阳寿」：每前进一幕的每一层 → 修为 +1、寿元 -1 年、受 2 点不致死伤害。
/// 实际结算在 GuEcoFloorAdvancePatch（Hook.AfterRoomEntered），这里作为持有凭据与展示。
/// </summary>
public sealed class GuXianJiYangShouRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Event;
    public override bool ShowCounter => true;
    public override int DisplayAmount => GuEconomy.XiuWei;
}

/// <summary>
/// 「蛊界手册」（2026-11-27 用户需求）：右键翻开蛊真人手册，内含九大卷宗（纪元、战役、诗词、
/// 境界、奇蛊、杀招、仙屋、道脉、总纲）。内容来自 gu-world.pages.dev 的文字整理。
/// 本身无战斗效果，是一件纯阅读的典藏遗物。
/// </summary>
public sealed class GuManualRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => false;

    public override Task AfterRoomEntered(AbstractRoom room) => Task.CompletedTask;
}

/// <summary>
/// 「道痕谱」（2026-11-27 用户需求）：独立遗物，左键翻开 35 道道痕一览。
/// 原先是嵌在《蛊界手册》里的第二功能，用户要求拆出来单独成一件。
/// ⚠ 2026-11-29 修正（用户反馈「道痕谱没有遗物图片」）：
///   原写 IconBaseName = "gu_dao_hen_power" —— 那是 **Power 的图标名**，
///   本体 RelicModel.PackedIconPath 会去找 `images/atlases/relic_atlas.sprites/gu_dao_hen_power.tres`，
///   找不到再回退 `images/relics/gu_dao_hen_power.png`，**两处都不存在**（本模组从不提供 atlas，
///   relics 目录也没这个文件），于是走 missing_power.png 占位。
///   现改用遗物目录下真实存在的 gu_dao_hen_relic.png（由 powers 版复制而来，图案相同）。
/// </summary>
public sealed class GuDaoHenRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    public override bool ShowCounter => true;

    /// <summary>计数器 = 道痕总和，方便一眼看进度。</summary>
    public override int DisplayAmount => GuDaoHen.Total;

    protected override string IconBaseName => "gu_dao_hen_relic";

    public override Task AfterRoomEntered(AbstractRoom room) => Task.CompletedTask;

    /// <summary>
    /// 悬停说明（2026-11-29 用户要求：把流派境界 / 道痕区间 / 修为对应 / 核心说明放进道痕谱遗物）。
    ///
    /// ★为什么重写 <c>ExtraHoverTips</c> 而不是 <c>Description</c>：
    ///   1. <c>Description</c> 读本地化键 `RELIC.GU_DAO_HEN_RELIC.description`，
    ///      改文案就要改 json 并**重新导出 pck**（本项目既有硬约束：改 json 必须重导 pck）。
    ///      <c>ExtraHoverTips</c> 是代码直出字符串，零资源改动、零重打包风险。
    ///   2. 悬停浮层自动换行、可放多行；遗物描述行短，塞不下 8 档全表。
    ///   ⚠ <c>DynamicDescription</c> 不是 virtual（RelicModel.cs:93 是普通属性），无法重写。
    /// </summary>
    /// ⚠ 返回类型必须是 IEnumerable&lt;IHoverTip&gt;（RelicModel.cs:378 的 virtual 签名），
    ///   不能是 IEnumerable&lt;string&gt;；纯文本条目用 HoverTip(string) 走一个占位 LocString。
    protected override IEnumerable<IHoverTip> ExtraHoverTips
    {
        get
        {
            List<IHoverTip> list = new();
            foreach (IHoverTip t in base.ExtraHoverTips) list.Add(t);

            int top = 0;
            try { top = GuDaoHen.Max; } catch { }
            GuLiuPaiTier cur = GuLiuPai.TierOf(top);

            // 每行拼成一个纯文本 HoverTip（不换页、不占图标位）
            list.Add(GridTip("[b][color=#a02521]流派境界：" + cur.Name + "[/color][/b]（最高单道道痕 " + top.ToString("n0") + "）"
                + "\n道痕区间　" + cur.RangeText
                + "\n修为对应　" + cur.Realm
                + "\n核心能力　" + cur.Ability
                + (cur.ReducePercent > 0
                    ? "\n[color=#8a5a2b]境界效果：受到的攻击伤害永久减少 " + cur.ReducePercent + "%[/color]"
                    : "\n[color=#6d6359]境界效果：尚未踏入流派（无减伤）[/color]")));

            // 全表（让玩家知道"下一档还差多少"），当前档高亮
            System.Text.StringBuilder sb = new();
            sb.Append("[b]流派境界 · 道痕区间对照[/b]");
            foreach (GuLiuPaiTier t in GuLiuPai.Tiers)
            {
                bool hit = ReferenceEquals(t, cur);
                string line = t.Name + "　" + t.RangeText + "　减伤 " + t.ReducePercent + "%";
                sb.Append(hit ? "\n[color=#a02521][b]▶ " + line + "[/b][/color]" : "\n[color=#6d6359]　" + line + "[/color]");
            }
            sb.Append("\n[color=#8a5a2b]判定取「最高单道道痕」，非全部道痕之和。[/color]");
            list.Add(GridTip(sb.ToString()));
            return list;
        }
    }

    /// <summary>
    /// 把一段富文本包成悬停条目。
    ///
    /// ⚠ 三条硬约束（2026-11-29 实测确认，改这里前务必读）：
    ///   1. 显示端 <c>NHoverTipSet.Init</c> 用 `item is HoverTip` 硬过滤 ⇒ 自实现 IHoverTip 会被
    ///      **静默丢弃**（看不见也不报错），所以必须返回真正的 HoverTip 结构体。
    ///   2. HoverTip 没有「纯 string 正文」的公开构造；唯一吃 string 的是
    ///      `(LocString title, string description)`，但 title 会**真的显示**出来。
    ///   3. LocString 缺键不返回空串，而是走 LocManager 抛异常 ⇒ 不能编一个不存在的键。
    ///   故 title 复用一个必然存在的键（遗物自身的 title），把它当成本条的标题行用，
    ///   正文全部塞进 description，并开 ShouldOverrideTextOverflow 让它自然换行。
    /// </summary>
    private static IHoverTip GridTip(string body)
    {
        LocString loc = new LocString("relics", "GU_DAO_HEN_RELIC.title");
        return new HoverTip(loc, body) { ShouldOverrideTextOverflow = true };
    }

    /// <summary>账本变动后刷新计数器（InvokeDisplayAmountChanged 是 protected，只能自调）。</summary>
    public void NotifyAmount() { try { InvokeDisplayAmountChanged(); } catch { } }
}

/// <summary>
/// 「被道痕」（2026-11-27 用户需求的初始遗物）：你每打出一张 X 道的卡牌，
/// **永久**增加 X 道道痕 2 点，计数跨战斗保留。
///
/// 永久性的实现：数值不落在战斗状态上，而是写进 <see cref="GuDaoHen"/> 账本
/// （本体 PowerModel 会随战斗结束清空，只有账本 + 落盘 JSON 才能跨战斗、跨读档保留）。
/// 遗物计数器显示全部道痕总和，明细看《道痕谱》面板（右键蛊界手册）。
///
/// 图标复用现成的 gu_xianyuan，避免新增 png（新增图片要重新导出资源包）。
/// </summary>
public sealed class GuBeiDaoHenRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Starter;
    public override bool ShowCounter => true;

    /// <summary>计数器 = 全部道痕总和（明细在《道痕谱》面板）。</summary>
    public override int DisplayAmount => GuDaoHen.Total;

    protected override string IconBaseName => "gu_xianyuan";

    /// <summary>每次打出该累加的次数（跨战斗保留，仅用于日志与排障）。</summary>
    [SavedProperty]
    public int TimesTriggered { get; set; }

    /// <summary>账本变动后刷新计数器数字（InvokeDisplayAmountChanged 是 protected，只能自调）。</summary>
    public void NotifyAmount() { try { InvokeDisplayAmountChanged(); } catch { } }

    /// <summary>
    /// 出牌结算。钩子定义在基类 AbstractModel.cs:517，遗物天然收得到。
    /// 三道闸门：① 只算自己打出的牌；② 跳过自动打出（非玩家主动）；
    /// ③ 用 IsLastInSeries 防同一张牌连击被重复计数。
    /// </summary>
    public override Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            if (cardPlay?.Card is null) return Task.CompletedTask;
            if (cardPlay.IsAutoPlay) return Task.CompletedTask;
            if (!cardPlay.IsLastInSeries) return Task.CompletedTask;
            if (cardPlay.Player is null) return Task.CompletedTask;
            // 归属判定：本体多处用 LocalContext.IsMe 判本地玩家（见 GuEcoCardPlayedPatch），
            // 引用比较在这里不稳（遗物钩子会广播给场上所有模型，含队友的牌）。
            // 两者取或：命中任一才算，避免漏计；本地单人局不会误计他人牌。
            if (!ReferenceEquals(cardPlay.Player, Owner) && !LocalContext.IsMe(cardPlay.Player))
                return Task.CompletedTask;

            string? school = GuDaoHen.SchoolOf(cardPlay.Card);
            if (string.IsNullOrEmpty(school)) return Task.CompletedTask;   // 判不出道属 → 不加

            TimesTriggered++;
            GuDaoHen.Add(school, 2);   // Add 内部已落盘 + 同步状态 + 刷新面板
        }
        catch (Exception e) { GD.PrintErr("[被道痕] 出牌结算失败: " + e.Message); }
        return Task.CompletedTask;
    }
}

/// <summary>
/// 「养蛊囊」（2026-11-28 用户需求：备置系统的总开关遗物）。
/// 持有它才能在卡组界面把牌拖上/拖下来切换参战与备置；备置的牌不会进入战斗抽牌堆。
/// 计数器显示当前备置张数。存档只落一个 int（BenchCount），牌库顺序由本体存档天然保留。
///
/// 参照弈仙塔「用遗物做系统总开关」的做法：遗物天然随存档、有图标、可被熔毁关闭，
/// 不需要自建 per-run 存档容器。图标复用现成 png，避免为新增图片重导资源包。
/// </summary>
public sealed class GuBenchRelic : RelicModel
{
    private int _benchCount;

    public override RelicRarity Rarity => RelicRarity.Starter;
    public override bool ShowCounter => true;

    /// <summary>计数器 = 当前备置张数。</summary>
    public override int DisplayAmount => _benchCount;

    protected override string IconBaseName => "gu_xianyuan";

    /// <summary>
    /// 牌库尾部有多少张是备置牌。这是备置系统**唯一**的持久化状态。
    /// ⚠ [SavedProperty] 只支持 int/bool/string/enum/ModelId/SerializableCard 及其数组，long 会崩存档。
    /// </summary>
    [SavedProperty]
    public int BenchCount
    {
        get => _benchCount;
        set { AssertMutable(); _benchCount = Math.Max(0, value); }
    }

    public void NotifyAmount() { try { InvokeDisplayAmountChanged(); } catch { } }

    /// <summary>进房间时修一次顺序（读档、拿牌、事件删牌都可能打乱尾部不变量）。</summary>
    public override Task AfterRoomEntered(AbstractRoom room)
    {
        try { GuBench.Normalize(Owner); NotifyAmount(); }
        catch (Exception e) { GD.PrintErr("[备置] 进房间校正失败: " + e.Message); }
        return Task.CompletedTask;
    }
}

/// <summary>遗物持有判定：效果只在玩家真的持有对应遗物时才生效。</summary>
internal static class GuRelicGate
{
    private static bool Has<T>(Player? p) where T : RelicModel
    {
        if (p?.Relics is null) return false;
        foreach (var r in p.Relics)
            if (r is T && !r.IsMelted) return true;
        return false;
    }

    internal static bool HasTianYi(Player? p) => Has<GuTianYiZuoJuRelic>(p);
    internal static bool HasXianJi(Player? p) => Has<GuXianJiYangShouRelic>(p);

    /// <summary>是否持有「成尊劫」遗物（右键开启八转升九转渡劫用）。</summary>
    internal static bool HasChengZun(Player? p) => Has<GuChengZunRelic>(p);
}

/// <summary>
/// 「成尊劫」（2026-11-29 第36轮，用户需求）：八转升九转的专属大劫入口遗物。
/// 右键开启渡劫小游戏（5 个区域、总限时 5 秒、每秒扣血并永久减上限；
/// 须通过 3 个且必须含混沌小难与混沌大难；失败直接死亡、无视复活；ESC 可中途退出延迟再来）。
/// 图标复用现成 gu_xianyuan，避免新增 png 重导资源包。
/// </summary>
public sealed class GuChengZunRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Starter;

    protected override string IconBaseName => "gu_xianyuan";
}
