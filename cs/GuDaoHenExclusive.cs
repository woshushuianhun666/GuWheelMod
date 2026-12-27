// 「道痕互斥」状态（2026-12-14 第39轮 用户需求）
//
// ── 用户原话 ──
//   「这种（王者系）什么系的删除文本就可以了，改成另一个单独注册 BUFF「道痕互斥」」
//
// ── 背景 ──
//   元素属性 BUFF 的描述原来长这样：
//     「你的攻击视为王者系（律道）。攻击被克目标伤害 ×1.5 … 多属性同时存在时，
//       仅序号最小的属性参与结算。」
//   其中「王者系」是赛尔号原作的属性名（律道 ↔ 王者系），蛊界语境里没有这个说法，
//   而且"多属性只取序号最小"这条规则被塞在每条属性描述的末尾，玩家很难注意到。
//   ⇒ 文案已在 powers.json 里清理（36 条 description 去掉「XX系」，
//     互斥规则从 36 条尾部移走），这里补上承接这条规则的新 BUFF。
//
// ── 本类 ──
//   纯展示型：不参与任何结算（互斥规则实际由 GuElementPowerBase.ModifyDamageMultiplicative
//   里那句 `if (own[0] != Element) return 1m;` 保证，逻辑早就在跑，只是没有名字没有图标）。
//   什么时候挂：身上同时有 ≥2 种元素属性时挂 1 层，用于向玩家解释"为什么只有一种属性生效"。
#nullable enable
using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 道痕互斥：身上多种属性并存时，只有序号最小的那一种参与克制结算，其余仅作展示。
/// </summary>
public sealed class GuDaoHenExclusivePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    /// <summary>Single：只是规则说明，不叠层。</summary>
    public override PowerStackType StackType => PowerStackType.Single;

    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => !Owner.IsEnemy;

    /// <summary>身上是否已经有这条说明（遍历 `Powers` 而不是走泛型 `GetPower`，避免 API 差异）。</summary>
    internal static bool HasIt(Creature? c)
    {
        if (c is null) return false;
        try
        {
            foreach (var p in c.Powers)
            {
                if (p is GuDaoHenExclusivePower) return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>数一数身上挂了几种元素属性。</summary>
    internal static int CountElements(Creature? c)
    {
        if (c is null) return 0;
        int n = 0;
        try
        {
            foreach (var p in c.Powers)
            {
                if (p is GuElementPowerBase) n++;
            }
        }
        catch { }
        return n;
    }

    /// <summary>
    /// ★统一挂载入口：≥2 种元素属性时补一条说明；≤1 种时不挂（也不主动删，随战斗结束清）。
    /// 幂等：已有则直接返回，避免每场重复 apply。
    /// 只对玩家挂（怪物侧有自己的一整套数值面板，不需要这条解释）。
    /// </summary>
    internal static async Task SyncAsync(Creature? c)
    {
        if (c is null || c.IsDead || c.IsEnemy) return;
        if (CountElements(c) < 2) return;
        if (HasIt(c)) return;
        try
        {
            var ctx = new ThrowingPlayerChoiceContext();
            await PowerCmd.Apply<GuDaoHenExclusivePower>(ctx, c, 1m, c, null, true);
        }
        catch (Exception e)
        {
            GD.PrintErr("[道痕互斥] 挂载失败: " + e.Message);
        }
    }
}
