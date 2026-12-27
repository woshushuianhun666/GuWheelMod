// 道痕·劲大（2026-12-14 用户需求原文）：
//   「左手高数值，右手高机制：你每回合获得你当前道痕数量一半的力量和速度和命中和暴击和闪避和
//     防御和永久增伤和永久减伤，然后将你当前道痕数量翻倍，并给予所有玩家你道痕数量一半的道痕。」
//
// 【用户补充定位】这也是**所有尊者共有的 BUFF**（十大尊者怪每场必带），
//   与「尊者常驻守护 / 难以杀灭 / 四重锁血 / 秒杀 / 生死轮回 / 先手九动」同属共有件。
//
// 【结算顺序（每回合一次）】
//   ① 读持有者当前道痕量 D
//   ② 八项属性各 +floor(D/2) 层
//   ③ 持有者道痕翻倍（怪物侧读 GuMonsterDaoHenPower；玩家侧逐道翻倍 GuDaoHen.Book）
//   ④ 所有玩家各获 floor(D/2) 道痕
//
// 【道痕读取口径（两边不是同一个东西，必须分开读）】
//   · 持有者是怪物（尊者）：道痕是单一整数，存在 GuMonsterDaoHenPower.Amount（层数即点数）
//   · 持有者是玩家：道痕是 34 条通道的字典 GuDaoHen.Book，总量 = GuDaoHen.Total
//   写码时按 Owner.IsPlayer 分流，不要混用。
//
// 【为什么用 AfterSideTurnStart 而不是 AfterPlayerTurnStart】
//   持有者是怪物，`AfterPlayerTurnStart(ctx, Player)` 只对玩家侧触发；
//   `AfterSideTurnStart(side, participants, combatState)` 是双方回合都会过的公共点，
//   且能拿到 participants 判「本回合我是否在参与名单里」。靠 side 过滤到敌方回合。
//
// 【数值不设上限（用户长期纪律）】
//   用户对「减伤没有上限限制」已明确表态，本 BUFF 同样不自行加钳。
//   ⚠ 但道痕每回合翻倍是指数增长（第 N 回合 = 初始 × 2^N），
//     道痕本体侧已有 GuMonsterDaoHen.DoublingsCap = 20 的技术保护（decimal 上限，非平衡值），
//     这里沿用同一口径：超过 20 次翻倍后不再翻倍，避免 decimal 溢出抛异常炸掉战斗。
//
// 【第42轮：补 int32 闸门（★技术保护，不是平衡钳位）】
//   R42 实机卡死的真因：DoublingsCap = 20 只防 decimal 上限（7.9e28），
//   而**下游全是 int32**：`AttackIntent.GetSingleDamage` 里 `(int)num`、
//   `PowerModel.SetAmount(int, bool)` 里入参就是 int。两者差了 19 个数量级。
//   实测尊者开局道痕已是亿级（星宿 7.01e8 / 巨阳 9.85e8 / 元始 9.90e8），
//   第 2 次翻倍即 2.8e9 > int.MaxValue(2.147e9) ⇒
//   ① `(int)Math.Max(0m, p.Amount)` 直接抛 OverflowException
//   ② 亿级力量/增伤层数让伤害 breakout，意图 hover 与动画刷新全炸
//   ③ 异常落在回合状态机（CombatManager.<ExecuteEnemyTurn>）⇒ 战斗彻底停住
//   故在此加 DaoHenIntCeiling：只保证「值能装进 int」，不改设计强度
//   （上限值 = 1e9，仍远超用户实测的任何量级，日常战斗中玩家感知不到）。
//   配方另一道保险在 GuInt32OverflowGuard.cs：给本体 GetSingleDamage 挂饱和补丁。
// 【2026-12-18 用户定案：翻倍只在战斗内有效】
//   「因为劲大的这个翻倍道痕战斗结束再给他减掉就可以了」「到上限了就不再执行了就可以」
//   ⇒ ① 到了 DoublingsCap / int32 上限就停手（本文件既有逻辑，用户已确认就这样）；
//     ② 本 BUFF 在战斗内长出来的道痕（翻倍增量 + 每回合给玩家的一半）逐道记账，
//        战斗结束由 GuDaoHenJinDaRevert 原额减回，账本只留牌 / 遗物 / 渡劫的正当收入。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 道痕·劲大：每回合把当前道痕的一半换成八项属性，然后道痕翻倍，并给所有玩家一半道痕。
/// 全部尊者共有的成长型 BUFF。
/// </summary>
public sealed class GuDaoHenJinDaPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    /// <summary>不可被清除：这是尊者共有机制件，死亡也不摘（与守护同口径）。</summary>
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    public override bool AllowNegative => false;

    /// <summary>
    /// 道痕 int32 安全上限（★技术保护，非平衡值）。
    /// 取 10 亿：仍比实测最高的元始 9.90e8 高，正常战局玩家不会感觉到「被削」，
    /// 但留足余量给「道痕翻倍」这一步：1e9 × 2 = 2e9 &lt; int.MaxValue，不抛异常。
    /// 目的只有一个——别让 int32 溢出打断战斗。
    /// </summary>
    private const int DaoHenIntCeiling = 1000000000;

    /// <summary>
    /// 永久减伤的层数上限（★第183轮，语义钳位，非强度削弱）。
    ///
    /// 第八项已从「硬甲」（每层固定扣 1 点）换成**流派境界同口径的百分比减伤**
    /// （每层 = 受到攻击伤害减少 1 个百分点），所以层数语义是**百分比**：
    /// 超过 100 没有意义，且道痕量级下 `half` 是 3 亿这种数，
    /// 直接把 3 亿层灌进 Counter 面板只会得到一串读不出来的数字。
    /// 怪物侧另有类内双保险（`GuMonsterLiuPaiReducePower` 钳到 `GuLiuPai.MonsterReduceCap`），
    /// 保证尊者永远不会变成 100% 免疫的无解局面。
    /// </summary>
    private const int ReducePercentCeiling = 100;

    /// <summary>翻倍次数计数（私有内部数据，不进存档）。</summary>
    private sealed class Data
    {
        public int Doublings;
        public int LastAppliedFloor;
    }

    protected override object InitInternalData() => new Data();

    /// <summary>
    /// 回合开始结算。
    /// 只在「敌方回合开始」且持有者确实参与本回合时结算，避免一侧回合触发两次。
    /// </summary>
    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        try
        {
            var self = Owner;
            if (self is null || self.IsDead) return;
            if (self.Monster is null && !self.IsPlayer) return;

            // 只在自己的阵营回合结算（怪物 → Enemy 侧；玩家持有者 → Player 侧）
            CombatSide mine = self.IsPlayer ? CombatSide.Player : CombatSide.Enemy;
            if (side != mine) return;

            // participants 里没有自己 ⇒ 不是我的回合（多人额外回合等场景）
            if (participants is not null && !participants.Contains(self)) return;

            var ctx = new ThrowingPlayerChoiceContext();
            var data = GetInternalData<Data>();

            // ① 读当前道痕
            int daoHen = ReadDaoHen(self);
            if (daoHen <= 0) return;

            int half = daoHen / 2;
            if (half <= 0) return;

            data.LastAppliedFloor = half;

            // ② 八项属性各 +half
            await ApplyEightAsync(self, half, ctx);

            // ③ 道痕翻倍（沿用本体侧的 20 次技术保护 + 第42轮新增 int32 闸门）
            if (data.Doublings >= GuMonsterDaoHen.DoublingsCap)
            {
                GD.Print("[蛊界劲大] " + NameOf(self) + " 已达翻倍次数上限 "
                    + GuMonsterDaoHen.DoublingsCap + "，停止翻倍（防溢出）");
            }
            else if (daoHen > DaoHenIntCeiling / 2)
            {
                // ★第42轮：再翻一倍就会越过 1e9 安全线，下游 int32 迟早炸掉战斗。
                // 这是技术保护（与 DoublingsCap 同性质），不是削弱设计强度：
                // 停手时道痕仍有 7 位数以上，八项属性照样每回合 +half。
                GD.Print("[蛊界劲大] " + NameOf(self) + " 道痕 " + daoHen
                    + " 已达 int32 安全上限（再翻倍会溢出卡死），本轮起停止翻倍");
            }
            else
            {
                data.Doublings++;
                await DoubleDaoHenAsync(self, daoHen, ctx);
            }

            // ④ 给所有玩家 +half 道痕
            GrantPlayersDaoHen(combatState, half);

            GD.Print("[蛊界劲大] " + NameOf(self) + " 道痕 " + daoHen + " → 八项属性各 +" + half
                + "，道痕翻倍至 " + ReadDaoHen(self) + "，玩家各 +" + half + "（第 "
                + data.Doublings + " 次翻倍）");
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界劲大] 结算异常: " + e.Message);
        }
    }

    // ───────────────────────── 道痕读写 ─────────────────────────

    /// <summary>读持有者当前道痕总量。怪物读 Power 层数，玩家读 34 道字典求和。</summary>
    /// <remarks>
    /// ★第42轮：原实现 `return (int)Math.Max(0m, p.Amount);` 是无保护强转。
    /// decimal 超 int.MaxValue 时 C# 的显式转换会抛 OverflowException（不饱和），
    /// 该异常会顺着回合状态机冒泡 ⇒ 战斗卡死（R42 实机）。改为饱和取值。
    /// </remarks>
    private static int ReadDaoHen(Creature c)
    {
        try
        {
            if (c.IsPlayer) return GuDaoHen.Total;

            var p = c.GetPower<GuMonsterDaoHenPower>();
            if (p is null) return 0;
            return SaturateToInt(p.Amount);
        }
        catch { return 0; }
    }

    /// <summary>decimal → int 的饱和转换：负数归 0，超上限取上限，绝不抛异常。</summary>
    private static int SaturateToInt(decimal v)
    {
        if (v <= 0m) return 0;
        if (v >= int.MaxValue) return int.MaxValue;
        return (int)v;
    }

    /// <summary>
    /// 道痕翻倍。怪物侧给同一 Power 再叠等量；玩家侧逐道翻倍（保持每道比例不变）。
    /// </summary>
    private static async Task DoubleDaoHenAsync(Creature c, int current, PlayerChoiceContext ctx)
    {
        if (current <= 0) return;

        if (c.IsPlayer)
        {
            // 玩家：逐道翻倍，不走 GuDaoHen.Add（那只能加单道）。
            // Book 是 internal 字典，本程序集内可直接读；写回后统一 Sync 一次。
            // ★第42轮：`v * 2` 是 int 乘法，超过约 10.7 亿就会溢出成负数，故先判后翻。
            foreach (var school in GuDaoHen.Book.Keys.ToList())
            {
                int v = GuDaoHen.Of(school);
                if (v <= 0) continue;
                if (v > DaoHenIntCeiling / 2) continue;   // 再翻倍必溢出，保持原值
                GuDaoHen.Book[school] = v * 2;
                // ★2026-12-18：记进"战斗内膨胀账"，战斗结束原额减回，账本不留翻倍收益。
                GuDaoHenJinDaRevert.Record(school, v);
            }
            GuDaoHenPower.Sync(GuDaoHen.Total);
            GuEconomy.Save();
            GuEconomy.Notify();
            return;
        }

        // 怪物：同量再 Apply 一次即翻倍
        await PowerCmd.Apply<GuMonsterDaoHenPower>(ctx, c, current, c, null, true);
    }

    /// <summary>给所有玩家各 +half 道痕（加到当前最多那道，与既有 AddMaxSchool 口径一致）。</summary>
    private static void GrantPlayersDaoHen(ICombatState combatState, int half)
    {
        if (half <= 0) return;
        try
        {
            if (combatState?.Players is null) return;
            foreach (var p in combatState.Players)
            {
                var c = p?.Creature;
                if (c is null || c.IsDead) continue;
                // ★2026-12-18：先按 AddMaxSchool 的口径算出"会落在哪一道"，再记账。
                //   账本实测证明玩家律道暴涨全部来自这一步（600 + 21 回合各一半 = 600×2^21），
                //   所以要减回的正是这份，而不是玩家自己被翻倍的那份。
                string school = GuDaoHenJinDaRevert.MaxSchoolNow();
                GuDaoHen.AddMaxSchool(half);
                GuDaoHenJinDaRevert.Record(school, half);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界劲大] 给玩家道痕失败: " + e.Message);
        }
    }

    // ───────────────────────── 八项属性 ─────────────────────────

    /// <summary>
    /// 八项属性各加 n 层：力量 / 速度 / 命中 / 暴击 / 闪避 / 防御 / 永久增伤 / 永久减伤。
    /// 前四项复用 GuAttributeBoost 的口径，后四项在此单独施加（它只发四项）。
    /// </summary>
    private static async Task ApplyEightAsync(Creature c, int n, PlayerChoiceContext ctx)
    {
        // ★第42轮：`PowerCmd.Apply` 最终走 `PowerModel.SetAmount(int, bool)`，入参就是 int。
        //   层数一旦超过 int.MaxValue，本体内部转换先抛 OverflowException，
        //   八项属性集体施加失败（R42 日志 `[蛊界劲大] 八项属性施加失败`）。
        //   这里钳到安全层数——是防溢出的技术保护，不是强度削弱（1e8 层已远超任何实战需求）。
        int safe = n;
        if (safe > DaoHenIntCeiling) safe = DaoHenIntCeiling;
        if (safe <= 0) return;

        decimal d = safe;
        try
        {
            // 力量（本体 StrengthPower）
            await PowerCmd.Apply<StrengthPower>(ctx, c, d, c, null, true);
            // 速度
            await PowerCmd.Apply<GuSpeedPower>(ctx, c, d, c, null, true);
            // 命中（正层自带暴击载体）
            await PowerCmd.Apply<GuAccuracyPower>(ctx, c, d, c, null, true);
            // 暴击
            await PowerCmd.Apply<GuCriticalStrikePower>(ctx, c, d, c, null, true);
            // 闪避
            await PowerCmd.Apply<GuDodgePower>(ctx, c, d, c, null, true);
            // 防御（每层受伤 -1）
            await PowerCmd.Apply<GuDefensePower>(ctx, c, d, c, null, true);
            // 永久增伤（GuDamageBoostPower 内部封顶 +200%，撞顶后不再涨，属本体既有设计）
            await PowerCmd.Apply<GuDamageBoostPower>(ctx, c, d, c, null, true);

            // ★★ 第183轮：永久减伤换口径。
            //   旧写法用 GuFlatReducePower（界面名「硬甲」，每层**固定扣 1 点**），
            //   在道痕已膨胀到千万~亿级的战场上等于**完全没有减伤效果**，
            //   所以玩家看不到"永久减伤"。
            //   用户口径：「永久减伤你看赛尔号模组的永久减伤BUFF，
            //             我们模组流派境界也会提供永久减伤BUFF」
            //   ⇒ 改用**流派境界同口径的百分比减伤**（ModifyDamageMultiplicative，
            //     每层 = 减少 1 个百分点），源出赛尔号 SeerPermanentDamageReductionPower。
            //     怪物侧用 GuMonsterLiuPaiReducePower（类内自带钳位
            //     GuLiuPai.MonsterReduceCap，保证尊者不会变成 100% 免疫的无解局面）；
            //     玩家持有者侧用 GuLiuPaiReducePower。
            //   层数钳到 100（百分比满档）：一是百分比语义下超 100 无意义，
            //   二是避免面板上出现 3 亿层这种荒谬数字（本体 SetAmount 只吃 int）。
            int pct = safe > ReducePercentCeiling ? ReducePercentCeiling : safe;
            if (pct > 0)
            {
                if (c.IsPlayer)
                    await PowerCmd.Apply<GuLiuPaiReducePower>(ctx, c, pct, c, null, true);
                else
                    await PowerCmd.Apply<GuMonsterLiuPaiReducePower>(ctx, c, pct, c, null, true);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界劲大] 八项属性施加失败: " + e.Message);
        }
    }

    private static string NameOf(Creature c)
    {
        try { return c.Monster?.GetType().Name ?? (c.IsPlayer ? "玩家" : "未知"); }
        catch { return "未知"; }
    }
}
