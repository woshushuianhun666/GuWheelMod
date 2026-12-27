// 北冥冰魄体·对敌缓慢（用户 2026-11-27 实测反馈修复）。
//
// 用户反馈：「北冥冰魄体时给自己施加的缓慢，没有给敌人施加缓慢」
//   · 原因：存档遗物 WujimozunRelic5 的自定义描述写明「回合开始时给与所有敌人一层缓慢，
//     你每打出四张牌时所有敌人缓慢buff翻倍」，但 GuBody 里**从未实现这条**，
//     只给了魂魄上限与免疫标记 → 表现为「没有给敌人施加缓慢」。
//     （玩家身上看到的缓慢来自**天劫**「迟缓」劫难，按用户要求保持原样不动。）
//
// ⚠ 本体 SlowPower 语义（gameproj\src\Core\Models\Powers\SlowPower.cs 逐行核对）：
//   · 真实效果 = 持有者**自己受到的伤害** ×(1 + 0.1 × SlowAmount)，仅 props.IsPoweredAttack() 时生效；
//   · SlowAmount 只在该生物**自己打出卡牌**时 +1（AfterCardPlayed），
//     并在每个「所属方回合开始」清零（AfterSideTurnStart）；
//   · 敌人不出牌（用招式）→ 只调用 PowerCmd.Apply 的话 SlowAmount 恒为 0：
//     图标显示 0，且完全没有增伤作用。
//   · 计数器 Amount（层数）与 SlowAmount（本回合累计的十百分点）是两条独立数据，
//     DisplayAmount 属性 = SlowAmount × 10（图标显示百分比）。
//   → 所以这里在 Apply 之后**显式写 SlowAmount**：玩家回合内被缓慢的敌人确实多承受
//     10%×层数 伤害（对玩家输出有真实增益）；敌方回合开始按本体规则清零，属正常设定。
//
// 效果边界（诚实声明）：翻倍 = 把 SlowAmount ×2；若已被敌方回合清零则按 1 层处理，
// 避免「越翻倍越少」的观感。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuShijueSlow
{
    /// <summary>全体存活敌人各 +amount 层缓慢（北冥冰魄体：每回合开始 1 层）。</summary>
    internal static async Task ToAllFoes(Player p, int amount)
    {
        foreach (Creature? foe in LivingFoes(p))
            await AddOne(p, foe, amount);
    }

    /// <summary>全体存活敌人缓慢翻倍（北冥冰魄体：玩家每打出 4 张牌）。</summary>
    internal static async Task DoubleAllFoes(Player p)
    {
        var foes = LivingFoes(p);
        if (foes.Count == 0) return;
        foreach (Creature? foe in foes)
        {
            try
            {
                if (foe is null || !foe.IsAlive) continue;
                SlowPower? pw = foe.GetPower<SlowPower>();
                if (pw is null) { await AddOne(p, foe, 1); continue; }   // 没有缓慢 → 视为 1 层
                int cur = Read(pw);
                int now = Math.Max(1, cur * 2);
                Write(pw, now);
                GD.Print("[十绝体] 北冥冰魄体：全体敌人缓慢翻倍（" + cur + " → " + now + "）");
            }
            catch (Exception e) { GD.PrintErr("[十绝体] 缓慢翻倍失败: " + e.Message); }
        }
    }

    private static async Task AddOne(Player p, Creature? foe, int amount)
    {
        try
        {
            if (p is null || foe is null || !foe.IsAlive || amount <= 0) return;
            var ctx = new HookPlayerChoiceContext(p, LocalContext.NetId ?? 0UL, GameActionType.Combat);
            // 先走本体施加（负责图标、免疫判定、UI 刷新；敌人已有实例时累加计数器）
            SlowPower? pw = await PowerCmd.Apply<SlowPower>(ctx, foe, amount, p.Creature, null, false);
            if (pw is null) return;                        // 被免疫 / 战斗收尾 → 不处理
            Write(pw, Read(pw) + amount);                  // 再补上本体不会替敌人累加的 SlowAmount
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 施加敌人缓慢失败: " + e.Message); }
    }

    private static int Read(SlowPower pw)
    {
        try { return pw.DynamicVars["SlowAmount"].IntValue; } catch { return 0; }
    }

    /// <summary>同步写 SlowAmount 与其派生显示值；不动计数器 Amount（由本体施加流程负责）。</summary>
    private static void Write(SlowPower pw, int slow)
    {
        try
        {
            slow = Math.Clamp(slow, 0, 99);
            pw.DynamicVars["SlowAmount"].BaseValue = slow;
            pw.DynamicVars["DisplayAmount"].BaseValue = slow * 10m;
        }
        catch (Exception e) { GD.PrintErr("[十绝体] 写缓慢层数失败: " + e.Message); }
    }

    private static List<Creature> LivingFoes(Player p)
    {
        try
        {
            return p?.Creature?.CombatState?.HittableEnemies?
                .Where(c => c is not null && c.IsAlive).ToList() ?? new List<Creature>();
        }
        catch { return new List<Creature>(); }
    }
}
