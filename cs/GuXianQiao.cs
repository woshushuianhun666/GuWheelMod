// 升仙后的遗物（用户 2026-11-25 计划3）。
//   GuXianQiaoRelic     仙窍：升仙成功后由空窍替换而来（沿用转数/修为字段）
//   GuXianFanYouBieRelic 仙凡有别：仙后使用六转以下蛊虫不消耗能量
// 替换走 RelicCmd.Replace 并搬运字段（参考模组同套做法）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>仙窍（六转起）。结构与空窍一致，转数上限 9。</summary>
public sealed class GuXianQiaoRelic : RelicModel
{
    private int _rank = 6;
    private int _xp;
    private int _xpSpent;

    public override RelicRarity Rarity => RelicRarity.Ancient;
    public override bool ShowCounter => true;
    public override int DisplayAmount => Rank;

    [SavedProperty]
    public int Rank
    {
        get => _rank;
        set { AssertMutable(); _rank = Math.Clamp(value, 6, 9); }
    }

    [SavedProperty]
    public int Xp
    {
        get => _xp;
        set { AssertMutable(); _xp = Math.Max(0, value); }
    }

    [SavedProperty]
    public int XpSpent
    {
        get => _xpSpent;
        set { AssertMutable(); _xpSpent = Math.Max(0, value); }
    }

    /// <summary>仙窍晋升点数（照参考模组：6→7 需 2、7→8 需 2、8→9 需 3）。</summary>
    public int NeededXp => Rank switch { 6 => 2, 7 => 2, 8 => 3, _ => int.MaxValue };

    /// <summary>8 转起福地进化为洞天（用户 2026-11-26）。遗物 Title 是 LocString。</summary>
    public override MegaCrit.Sts2.Core.Localization.LocString Title =>
        new MegaCrit.Sts2.Core.Localization.LocString("relics",
            Rank >= 8 ? "GU_XIAN_QIAO_RELIC.title_dongtian" : "GU_XIAN_QIAO_RELIC.title");

    /// <summary>晋升后刷新计数器显示（本体只在 DisplayAmountChanged 时重画数字）。</summary>
    internal void NotifyRankChanged()
    {
        try { InvokeDisplayAmountChanged(); }
        catch (Exception e) { Godot.GD.PrintErr("[蛊界仙窍] 刷新计数失败: " + e.Message); }
    }

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        GuProgress.Check(Owner);
        return Task.CompletedTask;
    }
}

/// <summary>
/// 仙凡有别：升仙后，使用**六转以下**的蛊虫（卡牌）不消耗能量。
/// 卡名转数由 GuEconomy.CardTurn 解析（「一转…」→1）；解析不到转数的牌视为 0 转，同样免费。
/// </summary>
public sealed class GuXianFanYouBieRelic : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Ancient;

    public override bool TryModifyEnergyCostInCombat(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = originalCost;
        try
        {
            if (!GuAscension.Ascended) return false;
            if (card is null || originalCost <= 0m) return false;
            if (GuEconomy.CardTurn(card) >= 6) return false;   // 六转及以上照常付费
            modifiedCost = 0m;
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙凡有别] 免费判定失败: " + e.Message);
            return false;
        }
    }
}

/// <summary>升仙时的遗物替换：空窍 → 仙窍，并发放「仙凡有别」。</summary>
internal static class GuXianQiao
{
    internal static void Upgrade()
    {
        try
        {
            var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            Player? p = rm is not null && rm.IsInProgress ? LocalContext.GetMe(rm.DebugOnlyGetState()) : null;
            if (p is null) { GD.PrintErr("[升仙] 找不到本地玩家，仙窍未替换"); return; }

            // 2026-11-27 去重：角色工程装了「空窍链」（GuKongQiao5 在场）→ 六转仙窍由链自行
            // 晋升接管，这里不再造旧仙窍，只发「仙凡有别」加成遗物。
            bool chainMode = false;
            foreach (var r in p.Relics)
                if (r.GetType().Name.StartsWith("GuKongQiao", StringComparison.Ordinal) ||
                    r.GetType().Name.StartsWith("GuXianQiao", StringComparison.Ordinal))
                { chainMode = true; break; }
            if (chainMode)
            {
                bool hasF = false;
                foreach (var r in p.Relics) if (r is GuXianFanYouBieRelic) { hasF = true; break; }
                if (!hasF) _ = RelicCmd.Obtain(ModelDb.Relic<GuXianFanYouBieRelic>().ToMutable(), p);
                GD.Print("[升仙] 检测到空窍链，旧仙窍换发已跳过（链将自行晋升六转）");
                return;
            }

            GuKongQiaoRelic? kq = null;
            foreach (var r in p.Relics) if (r is GuKongQiaoRelic k) { kq = k; break; }

            // ⚠ BUGFIX 2026-11-26：ModelDb.Relic<T>() 返回**只读原型**，直接拿去 Replace/Obtain
            // 会抛 "Canonical model ... used in incorrect place"（日志实证）→ 仙窍没上场 → 永远卡 5 转。
            // 必须先 ToMutable() 拿可变副本（参考模组同做法）。
            var xq = (GuXianQiaoRelic)ModelDb.Relic<GuXianQiaoRelic>().ToMutable();
            int carrySpent = kq?.XpSpent ?? 0;
            int carryXp = kq?.Xp ?? 0;
            if (kq is not null)
            {
                // 搬运修为账本，转数至少 6（仙凡之别）
                xq.XpSpent = carrySpent;
                xq.Xp = carryXp;
                xq.Rank = Math.Max(6, kq.Rank);
                _ = ReplaceAsync(kq, xq, carrySpent, carryXp, p);
            }
            else
            {
                xq.Rank = 6;
                _ = RelicCmd.Obtain(xq, p);
                GD.Print("[升仙] 未找到空窍，直接获得仙窍");
            }
            GuEconomy.Rank = Math.Max(6, GuEconomy.Rank);

            // 发放「仙凡有别」（已有则跳过）
            bool has = false;
            foreach (var r in p.Relics) if (r is GuXianFanYouBieRelic) { has = true; break; }
            if (!has) _ = RelicCmd.Obtain(ModelDb.Relic<GuXianFanYouBieRelic>().ToMutable(), p);
        }
        catch (Exception e) { GD.PrintErr("[升仙] 遗物替换失败: " + e.Message); }
    }

    /// <summary>
    /// 替换完成后**回读校验**：本体 Replace 可能克隆模型，字段未必带过去。
    /// 拿到真正在玩家身上的那个实例再补一次账本，并立刻驱动晋升检查。
    /// </summary>
    private static async Task ReplaceAsync(GuKongQiaoRelic kq, GuXianQiaoRelic xq, int spent, int xp, Player p)
    {
        try
        {
            await RelicCmd.Replace(kq, xq);
            GuXianQiaoRelic? live = null;
            foreach (var r in p.Relics) if (r is GuXianQiaoRelic x) { live = x; break; }
            if (live is null) { GD.PrintErr("[升仙] 替换后玩家身上没有仙窍！"); return; }
            if (live.XpSpent != spent) live.XpSpent = spent;
            if (live.Xp != xp) live.Xp = xp;
            if (live.Rank < 6) live.Rank = 6;
            GuEconomy.Rank = live.Rank;
            GD.Print("[升仙] 空窍 → 仙窍（" + live.Rank + " 转，修为余 " + live.Xp + "）");
            GuProgress.Check(p);
        }
        catch (Exception e) { GD.PrintErr("[升仙] 仙窍替换收尾失败: " + e.Message); }
    }
}
