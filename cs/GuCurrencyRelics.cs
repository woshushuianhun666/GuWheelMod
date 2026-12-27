// 元石 / 仙元石 做成**真遗物**（用户 2026-11-27：之前是 HUD 自绘计数器，两轮调整仍不满意，
// 明确要"和遗物一样大、各自独立"）。遗物栏由本体统一渲染 60×60 图标、自动排列，天然等大且分离。
//   · 元石遗物：计数器=元石数量；左键 100 元石→1 修为；右键 3 元石→1 能量。
//   · 仙元石遗物：计数器=仙元石数量；左键 1 亿元石→凝 1 仙元石；右键 1 仙元石→散作 1 亿元石。
// 点击操作仍走 GuEcoRelicRightClickPatch（挂 NClickableControl._GuiInput，按遗物类型分流）。
// 账本仍在 GuEconomy（跨战斗/跨房间持久），遗物只是显示与操作入口。
#nullable enable
using System;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>元石遗物（图标复用 res://images/relics/gu_yuanshi.png）。</summary>
public sealed class GuYuanShiRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Ancient;
    public override bool ShowCounter => true;
    public override int DisplayAmount => (int)Math.Min(int.MaxValue, GuEconomy.YuanShi);
    protected override string IconBaseName => "gu_yuanshi";

    /// <summary>账本变动后刷新计数器数字（本体 InvokeDisplayAmountChanged 是 protected，只能自调）。</summary>
    public void NotifyAmount() { try { InvokeDisplayAmountChanged(); } catch { } }
}

/// <summary>仙元石遗物（图标复用 res://images/relics/gu_xianyuan.png，纠缠之缘）。</summary>
public sealed class GuXianYuanShiRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Ancient;
    public override bool ShowCounter => true;
    public override int DisplayAmount => (int)Math.Min(int.MaxValue, GuEconomy.XianYuanShi);
    protected override string IconBaseName => "gu_xianyuan";

    // —— 仙元抽奖记录（用户 2026-11-27：永久属性记载在仙元石遗物上，战斗开始时发放）——
    // ⚠ [SavedProperty] 只认 int/bool/string 等白名单，不认 long（写档会炸整局中断，见踩坑15）
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermStrength { get; set; }        // 永久力量层数
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermDexterity { get; set; }       // 永久敏捷
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermThorns { get; set; }          // 永久荆棘
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermIntangible { get; set; }      // 永久无实体
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermBuffer { get; set; }          // 永久缓冲
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermSlippery { get; set; }        // 永久滑溜
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int Vigor12 { get; set; }             // 抽到「最大体力+12」的次数（上限已即时加过）
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int Hand3 { get; set; }               // 抽到「天外道痕 手牌上限+3」的层数

    // —— 2026-11-28 第 2 轮：18 档奖池新增记账（全部为「层数」，战斗开始统一发放）——
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermDamageReduce { get; set; }    // 永久减伤层数（每层 -2% 受到伤害）
    // 2026-11-28 第 3 轮（参考赛尔号 SeerPermanentDamageBoostPower）：永久增伤，与减伤对称。
    // 发放入口刻意**不动 19 档抽奖权重**（用户既定概率口径），改由「战斗胜利成长」发放，见 GuAttributeGrowth。
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermDamageBoost { get; set; }     // 永久增伤层数（每层 +2% 造成伤害）
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermMaxEnergy { get; set; }       // 永久能量上限 +N
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermSummon { get; set; }          // 开局召唤前有古人 N 只
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermRegen { get; set; }           // 开局再生 N 层
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermRitual { get; set; }          // 开局仪式 N 层
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermArtifact { get; set; }        // 开局人工制品 N 层
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermCatalyst { get; set; }        // 开局触媒 N 层（毒翻倍）
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermOrbSlot { get; set; }         // 开局充能球栏位 +N
    /// <summary>
    /// 永久「禁忌魔典」层数（用户 2026-11-28：抽奖抽到禁忌魔典改为**直接加 BUFF**，
    /// 不再往牌组塞那张 2 费永恒卡）。口径参考赛尔号——它给的是**永久计数**
    /// （SeerCurrencyManager.GetPermanentForbiddenGrimoire），不是发一张卡。
    /// 每层＝每场战斗结束多 1 次「移除牌组一张牌」奖励（本体 ForbiddenGrimoirePower
    /// 的 AfterCombatEnd 按 Amount 逐层 AddExtraReward(CardRemovalReward)）。
    /// </summary>
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PermGrimoire { get; set; }
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PendingBattle { get; set; }       // 抽到「进入一场战斗」待触发次数

    // —— 四道独立保底闸门（对齐赛尔号：每道各自累计、各自清零，互不干扰）——
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PityHand { get; set; }            // → 天外道痕 手牌上限+3（12 抽必出）
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PityEnergy { get; set; }          // → 能量上限+1（15 抽必出）
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PityDamage { get; set; }          // → 永久减伤（20 抽必出）
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int PityDaoHen { get; set; }          // → 最多道痕+500（25 抽必出）
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int TotalSpins { get; set; }          // 累计抽奖次数（仅展示）

    // 旧版双池保底，保留字段用于老存档兼容，新版不再写入
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int Pity5 { get; set; }
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty] public int Pity4 { get; set; }

    /// <summary>永久增伤的成长上限（100 层 = +200%，与 GuDamageBoostPower.MaxBoost 对齐）。</summary>
    internal const int MaxDamageBoostStacks = 100;

    /// <summary>
    /// 2026-11-28 第 3 轮：每场战斗胜利，永久增伤 +1 层（战意淬炼）。
    /// 刻意不走抽奖档位 —— 19 档权重 Σ=10000 与四道保底是用户定稿口径，不擅改。
    /// 遗物 ShouldReceiveCombatHooks=true（RelicModel.cs:429），本体胜利时自动调到这里；
    /// 层数记在遗物上随局存档，下一场由 GuXianLottery.ApplyAtCombatStart 重新发放成 Power。
    /// </summary>
    public override Task AfterCombatVictory(MegaCrit.Sts2.Core.Rooms.CombatRoom room)
    {
        try
        {
            if (PermDamageBoost < MaxDamageBoostStacks)
            {
                PermDamageBoost++;
                GD.Print("[仙元战意] 胜利淬炼 → 永久增伤 " + PermDamageBoost + " 层（+" + (PermDamageBoost * 2) + "%）");
            }
        }
        catch (Exception e) { Godot.GD.PrintErr("[仙元战意] 成长失败: " + e.Message); }
        return Task.CompletedTask;
    }

    public void NotifyAmount() { try { InvokeDisplayAmountChanged(); } catch { } }
}

/// <summary>账本变化时刷新两只货币遗物的计数器数字。</summary>
internal static class GuCurrencyRelics
{
    internal static void RefreshAll()
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var p = rm is not null && rm.IsInProgress
                ? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (p?.Relics is null) return;
            foreach (var r in p.Relics)
            {
                if (r is GuYuanShiRelic y) y.NotifyAmount();
                else if (r is GuXianYuanShiRelic x) x.NotifyAmount();
                else if (r is GuBeiDaoHenRelic b) b.NotifyAmount();   // 2026-11-27：道痕总和随账本刷新
            }
        }
        catch { }
    }

    /// <summary>老档补发：已在局中但没有这两只遗物的，进场时补上（新档由初始遗物补丁发放）。</summary>
    internal static void Ensure(Player? p)
    {
        try
        {
            if (p?.Relics is null) return;
            bool hasY = false, hasX = false;
            foreach (var r in p.Relics)
            {
                if (r is GuYuanShiRelic) hasY = true;
                else if (r is GuXianYuanShiRelic) hasX = true;
            }
            if (!hasY) _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain(ModelDb.Relic<GuYuanShiRelic>().ToMutable(), p);
            if (!hasX) _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain(ModelDb.Relic<GuXianYuanShiRelic>().ToMutable(), p);
        }
        catch (Exception e) { Godot.GD.PrintErr("[蛊界货币] 遗物补发失败: " + e.Message); }
    }
}
