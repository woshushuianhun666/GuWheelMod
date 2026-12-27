// 怪物侧「修为/道痕」体系（2026-11-29 用户需求，第 17 轮）。
//
// 用户四条需求（原话要点）：
//   ① 为所有怪物加载一个「显示当前修为转数」的 BUFF，并注册这张 BUFF 表；
//   ② 为所有怪物添加道痕 BUFF，怪物道痕增伤与玩家同源：每 1000 道痕让攻击段数 ×2；
//   ③ 怪物获得「当前道痕数量一半」的生命值加成 BUFF；
//   ④ 怪物获得「道痕数量 ÷ 100」的荆棘层数，参考赛尔号模组写法。
//   追加约束：怪物段数超过 10 之后**直接结算伤害**（不再逐段播放）。
//
// ── 道痕数量口径（用户 2026-11-29 精确表，严格照抄，不做压缩）──
//   一转 100 / 二转 200 / 三转 300 / 四转 400 / 五转 500（用户补充：一转100，二转200，以此类推）
//   六转巅峰  500 ~ 8,250
//   七转      9,000 ~ 31,750
//   八转      39,000 / 一次万劫 53,000 / 二次万劫 252,250 / 八转巅峰 339,000
//   亚仙尊    400,000
//   九转      500,000
//   「道痕数量可以在范围内随机，怪物修为可以细分对应上面的道痕数量范围」
//   ⇒ 六转/七转各拆四小境（初期/中期/高阶/巅峰）各占一段区间；八转按四个既有档位各取一小段随机带。
//
// ── 与玩家侧的关系（★重要，避免出现两套口径）──
//   玩家侧倍率是 GuDaoHen.MultiplierFor：每 100 点 +10%，与「每 1000 点 ×2」等价（1000 点 = 10×10% = 2.0）。
//   怪物侧按用户本轮口述「每 1000 道痕攻击段数 ×2」，是**指数**口径，比玩家侧猛得多：
//     8,250 道痕 → 2^8 = 256 段；339,000 道痕 → 2^339（天文数字）。
//   用户明确要求「表值全量直用、都不限、按公式算」，故**不做数值压缩**；
//   但 2^n 必须防溢出（decimal 上限 7.9e28），故只对「翻倍次数」设技术上限 DoublingsCap = 20
//   （≈ 1,048,576 倍），这是防崩溃的硬边界、不是平衡设计，可通过配置项调整。
//
// ── 段数 > 10「直接结算伤害」的实现方式（★本轮关键设计）──
//   本体钩子 ModifyAttackHitCount 只能改**段数**，没法在钩子里"把剩余段数折成一次伤害"。
//   若真返回 256 段，AttackCommand.cs:556 的 for 循环会逐段播 256 次攻击动画，卡死且体验崩坏。
//   ⇒ 等价拆解：**段数夹到 10，剩余倍率走伤害乘区**
//       理论段数 H = 2^floor(道痕/1000)
//       H ≤ 10  → 段数 = H，伤害倍率 1
//       H > 10  → 段数 = 10，伤害倍率 = H / 10
//     总伤害 = 单段伤害 × H 两种口径完全一致，但只播 10 段动画。
//   用户原话「超过 10 之后就直接结算伤害」正是这个语义：不逐段演，直接按总量结算。
//
// ── 注册方式 ──
//   本体 ModelDb.AllAbstractModelSubtypes 自动扫描模组程序集里的 PowerModel 子类，
//   **不加任何特性、不手动 Inject**（手动会 DuplicateModelException）。本条与 GuBuffRegistry 一致。
//   荆棘不造新类：直接施加本体 ThornsPower（赛尔号 SeerAnnieMonster / SeerCactusMonster 也是这么做的）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>怪物修为转数：层数 = 当前转数，纯展示用（实际结算在 GuMonsterDaoHen）。</summary>
public sealed class GuMonsterRankPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>转数是正数，不允许负层。</summary>
    public override bool AllowNegative => false;
}

/// <summary>
/// 怪物道痕：层数 = 该怪当前道痕点数。
/// 同时承担「攻击段数」结算（ModifyAttackHitCount + 伤害乘区补偿），见文件头说明。
/// </summary>
public sealed class GuMonsterDaoHenPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;

    protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
    {
        new DynamicVar("Hits", 1m),
        new DynamicVar("BonusDamage", 1m),
    };

    /// <summary>理论段数对应的实际段数（≤10）与剩余伤害倍率，供描述显示。</summary>
    public override LocString Description
    {
        get
        {
            LocString loc = base.Description;
            GuMonsterDaoHen.Split(AmountInt(), out int hits, out decimal bonus);
            loc.Add("Hits", hits);
            loc.Add("BonusDamage", bonus);
            return loc;
        }
    }

    private int AmountInt()
    {
        try { return (int)Math.Max(0m, Amount); } catch { return 0; }
    }

    /// <summary>
    /// 段数：只在「本怪自己攻击」时生效。
    /// H ≤ 10 直接返回 H；H > 10 夹到 10（剩余倍率在 ModifyDamageMultiplicative 里补）。
    /// </summary>
    public override int ModifyAttackHitCount(AttackCommand attack, int hitCount)
    {
        try
        {
            if (attack?.Attacker is null || attack.Attacker != Owner) return hitCount;
            GuMonsterDaoHen.Split(AmountInt(), out int hits, out _);
            return hits > 0 ? hits : hitCount;
        }
        catch { return hitCount; }
    }

    /// <summary>
    /// 段数被夹到 10 之后的补偿：把 H/10 的伤害一次性打进这一击。
    /// 只加「有威力的攻击」，不给中毒/反伤这类 Unpowered 伤害放大（与本体口径一致）。
    /// </summary>
    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        try
        {
            if (dealer is null || dealer != Owner) return 1m;
            if (!props.IsPoweredAttack()) return 1m;
            GuMonsterDaoHen.Split(AmountInt(), out _, out decimal bonus);
            return bonus <= 1m ? 1m : bonus;
        }
        catch { return 1m; }
    }
}

/// <summary>
/// 怪物道痕生命加成载体：层数 = 已获得的额外生命上限（= 道痕 / 2）。
/// 只负责显示与记录，真实加血在施加时走 CreatureCmd.GainMaxHp。
/// 做成独立 BUFF 而不是默默改血，是为了让玩家看得见「这个血量是哪来的」。
/// </summary>
public sealed class GuMonsterDaoHenHpPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;
}

/// <summary>怪物道痕体系：数值表、随机取数、段数换算、统一施加。</summary>
internal static class GuMonsterDaoHen
{
    /// <summary>
    /// 2^n 的翻倍次数上限（技术保护，非平衡值）。2^20 ≈ 104.8 万倍，
    /// 再大 decimal 也只是浪费，且 339,000 道痕本来是 2^339（远超 decimal 上限会直接抛异常）。
    /// </summary>
    internal const int DoublingsCap = 20;

    /// <summary>段数超过这个值就不再逐段播放，改为一次性结算（用户本轮明确要求）。</summary>
    internal const int MaxAnimatedHits = 10;

    /// <summary>生命加成除数：生命加成 = 道痕 / 2。</summary>
    internal const decimal HpDivisor = 2m;

    /// <summary>荆棘除数：荆棘层数 = 道痕 / 100。</summary>
    internal const decimal ThornsDivisor = 100m;

    /// <summary>
    /// 转数 → 道痕区间（低、高）。八转按四个既有档位各给一条带，亚仙尊与九转各一条。
    /// 六转/七转拆四小境，对应「怪物修为可以细分」。
    /// </summary>
    private static readonly (int Turn, string Stage, int Lo, int Hi)[] Ladder =
    {
        // 六转（表：500 ~ 8,250）
        (6, "初期", 500, 2000),
        (6, "中期", 2000, 4000),
        (6, "高阶", 4000, 6000),
        (6, "巅峰", 6000, 8250),
        // 七转（表：9,000 ~ 31,750）
        (7, "初期", 9000, 14000),
        (7, "中期", 14000, 20000),
        (7, "高阶", 20000, 26000),
        (7, "巅峰", 26000, 31750),
        // 八转（表：39,000 / 一次万劫 53,000 / 二次万劫 252,250 / 巅峰 339,000）
        (8, "八转", 36000, 42000),
        (8, "一次万劫", 48000, 58000),
        (8, "二次万劫", 240000, 265000),
        (8, "巅峰", 325000, 350000),
        // 亚仙尊（表：400,000）
        (8, "亚仙尊", 395000, 405000),
        // 九转（表：500,000）
        (9, "九转", 490000, 510000),
    };

    private static readonly Random Rng = new();

    // ═══════════════════════════════════════════════════════════════════
    //  十大尊者专属（2026-12-01 用户需求）
    //  「我们模组十大尊者BOSS修为无论什么时候，只要出现在战斗中，修为就是锁死九转修为。
    //    道痕区间是 500000 到尖塔的最大数值，但是不用溢出道痕数量。」
    //
    //  口径落实：
    //    · 修为：固定 9 转，**不参与玩家转数 ±1 随机、也不吃仙胎蛊 +1**（见 GuMonsterRank.Of）。
    //      "无论什么时候出现"靠两条既有入场路径自动覆盖 —— 开战已在场走
    //      GuEcoMonsterAttrStartPatch，战斗中召唤走 GuEcoMonsterRankPatch，两条都汇到 DaoHenOf。
    //    · 道痕：在 [500000, 999999999] 闭区间随机。
    //      上限取本体 `Really.bigNumber = 999999999`（MegaCrit.Sts2.Core.Helpers.Really，
    //      源码注释原话「Really big for games, but not big enough to come close to overflowing int」），
    //      即「尖塔的最大数值」，同时也满足"不用溢出"——不取 int.MaxValue，不给 2^n 结算留溢出隐患。
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>十大尊者固定修为转数（用户要求「锁死九转」）。</summary>
    internal const int ZunzheTurn = 9;

    /// <summary>尊者道痕区间下限（用户给定 500,000）。</summary>
    internal const int ZunzheDaoHenLo = 500_000;

    /// <summary>
    /// 尊者道痕区间上限＝本体数值硬上限 999,999,999（<c>Really.bigNumber</c>）。
    /// 不取 <see cref="int.MaxValue"/>：本体各处（PowerModel.Apply / Creature.SetMaxHpInternal /
    /// DynamicVar）都按 999,999,999 钳位，取更大只会被静默截断、还会让 HpBonus 溢出。
    /// </summary>
    internal const int ZunzheDaoHenHi = MegaCrit.Sts2.Core.Helpers.Really.bigNumber;

    /// <summary>
    /// 十大尊者取道痕：在 [500000, 999999999] 内随机一次并固定。
    /// 上限 +1 后仍在 int 范围内（1,000,000,000 &lt; 2,147,483,647），不会溢出。
    /// </summary>
    internal static int RollZunzhe(out string stage)
    {
        stage = "九转尊者";
        int v = Rng.Next(ZunzheDaoHenLo, ZunzheDaoHenHi + 1);
        // 生命加成 = 道痕/2，必须留出与本体血量相加后不被 999,999,999 截断的余量说明：
        //   本体 SetMaxHpInternal 会把结果钳到 999,999,999，属既有硬上限、不改。
        return v;
    }

    /// <summary>
    /// 按转数取道痕：先在该转数对应的所有档位里随机挑一档，再在档内区间随机。
    /// 一转~五转（用户 2026-11-29 补充）：**一转 100、二转 200、以此类推**，即 转数 × 100 固定值，
    /// 恰好与六转起点 500 接上，不跳变。
    /// </summary>
    internal static int Roll(int turn, out string stage)
    {
        // ★R671：0 转 = 野兽（普通），按设定就是「还没修行」，不该被 Math.Max(1,…,) 抬成一转 100 道痕。
        if (turn <= 0)
        {
            stage = "野兽";
            return 0;
        }

        if (turn < 6)
        {
            int t = Math.Max(1, turn);
            stage = t + "转";
            return t * 100;
        }

        var pool = new List<(int Turn, string Stage, int Lo, int Hi)>();
        foreach (var e in Ladder)
        {
            // 九转档只在 9 转取，八转档（含亚仙尊）在 8 转取；超出表的高转沿用最高一档
            if (e.Turn == Math.Min(turn, 9)) pool.Add(e);
        }
        if (pool.Count == 0)
        {
            var last = Ladder[Ladder.Length - 1];
            pool.Add(last);
        }

        var pick = pool[Rng.Next(pool.Count)];
        stage = pick.Stage;
        int v = Rng.Next(pick.Lo, pick.Hi + 1);
        return v;
    }

    /// <summary>理论段数 H = 2^floor(道痕/1000)，翻倍次数上限 DoublingsCap。</summary>
    internal static long TheoreticalHits(int daoHen)
    {
        if (daoHen < 1000) return 1;
        int doublings = daoHen / 1000;
        if (doublings > DoublingsCap) doublings = DoublingsCap;
        return 1L << doublings;
    }

    /// <summary>
    /// 段数拆解：hits 为实际播放段数（≤10），bonus 为剩余伤害倍率。
    /// H ≤ 10 → (H, 1)；H > 10 → (10, H/10)。总伤害恒等于单段 × H。
    /// </summary>
    internal static void Split(int daoHen, out int hits, out decimal bonus)
    {
        long h = TheoreticalHits(daoHen);
        if (h <= MaxAnimatedHits)
        {
            hits = (int)Math.Max(1L, h);
            bonus = 1m;
            return;
        }
        hits = MaxAnimatedHits;
        bonus = (decimal)h / MaxAnimatedHits;
    }

    /// <summary>生命加成 = 道痕 / 2（向下取整）。</summary>
    internal static decimal HpBonus(int daoHen) => Math.Floor(daoHen / HpDivisor);

    /// <summary>荆棘层数 = 道痕 / 100（向下取整）。</summary>
    internal static decimal Thorns(int daoHen) => Math.Floor(daoHen / ThornsDivisor);

    // ══════════════════════════════════════════════════════════════
    //  复活后自愈（2026-12-14 第38轮）
    //
    //  用户反馈：「尊者死亡复活后为什么没有道痕了」。
    //  根因链（已核本体源码）：
    //    ① 复苏不走「摘除→重加」，是**同一个 Creature 原地回满血**
    //       （GuZunzheEternalGuard.AfterPreventingDeath / GuHardToKillPower.AfterPreventingDeath
    //        都只做 SetCurrentHp，不动 Powers）；玩家侧走 GuEcoDeathBlockPatch 的同步 Postfix。
    //    ② 但本体 `Creature.RemoveAllPowersAfterDeath()`（Creature.cs:672-675）
    //       会把所有 `ShouldPowerBeRemovedAfterOwnerDeath()==true` 的 Power 全摘掉。
    //       修为/道痕/道痕·血气/荆棘/同生共死/元素属性**都没覆写这个开关** ⇒ 默认 true ⇒ 死亡即清空。
    //    ③ 上游 `ApplyDaoHenAsync`（GuEconomyPatch.cs:616-630）带着 `Box.DaoHenApplied`
    //       「每场每怪只装一次」的闸门，复活时不会再跑 ⇒ 摘掉就再也不回来了。
    //  ⇒ 正确修法不是改闸门（会让入场重复叠层），而是**复活后单独核对一次**：
    //     按 Box 里已经固定下来的道痕点数，把缺的项补齐，已有的不动（只补不减）。
    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 复活后把道痕体系核对一遍：修为 / 道痕 / 道痕·血气 / 荆棘 / 同生共死 / 元素属性。
    /// ★只补不减、只补缺不重加，可安全重复调用。
    /// ★元素属性只在完全没有时补 1 个，避免「1.5 倍克制变 2.25」。
    /// </summary>
    internal static async Task RestoreAfterReviveAsync(Creature c, int turn, int daoHen)
    {
        // ★第194轮：上游 GuMonsterRank.ApplyDaoHenAsync 已放行我方古人，
        //   这里若仍写死 IsPet 会二次拦掉（调用链上任何一环排除都等于没挂）。
        if (c is null || c.IsDead || !GuGurenRules.NotExcludedPet(c)) return;
        if (daoHen <= 0) return;

        var ctx = new ThrowingPlayerChoiceContext();
        string who = SafeEntry(c);

        // ① 修为
        try
        {
            var rank = c.GetPower<GuMonsterRankPower>();
            if (rank is null) await PowerCmd.Apply<GuMonsterRankPower>(ctx, c, turn, c, null, true);
            else if (rank.Amount < turn) await PowerCmd.ModifyAmount(ctx, rank, turn - rank.Amount, c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[蛊界道痕自愈] " + who + " 修为失败: " + e.Message); }

        // ② 道痕
        try
        {
            var dh = c.GetPower<GuMonsterDaoHenPower>();
            if (dh is null) await PowerCmd.Apply<GuMonsterDaoHenPower>(ctx, c, daoHen, c, null, true);
            else if (dh.Amount < daoHen) await PowerCmd.ModifyAmount(ctx, dh, daoHen - dh.Amount, c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[蛊界道痕自愈] " + who + " 道痕失败: " + e.Message); }

        // ③ 道痕·血气（生命上限加成）。这里**只补状态层数**，不重跑 GainMaxHp：
        //    复活走的是 SetCurrentHp / SetMaxHpInternal，上限本身多数情况下还在；
        //    若上限确已掉，下一回合的 EnsureAllAsync 也不会补，故这里顺带把上限抬回去。
        decimal hp = HpBonus(daoHen);
        if (hp > 0m)
        {
            try
            {
                var hpPow = c.GetPower<GuMonsterDaoHenHpPower>();
                if (hpPow is null)
                {
                    await PowerCmd.Apply<GuMonsterDaoHenHpPower>(ctx, c, hp, c, null, true);
                    GuMaxHpRaisePass.Open(c);
                    try { await CreatureCmd.GainMaxHp(c, hp); }
                    finally { GuMaxHpRaisePass.Close(); }
                }
                else if (hpPow.Amount < hp)
                {
                    decimal delta = hp - hpPow.Amount;
                    await PowerCmd.ModifyAmount(ctx, hpPow, delta, c, null, true);
                    GuMaxHpRaisePass.Open(c);
                    try { await CreatureCmd.GainMaxHp(c, delta); }
                    finally { GuMaxHpRaisePass.Close(); }
                }
            }
            catch (Exception e) { GD.PrintErr("[蛊界道痕自愈] " + who + " 道痕生命失败: " + e.Message); }
        }

        // ④ 荆棘（★第198轮：玩家召唤体不挂，理由见 ApplyAsync 同位置注释）
        bool skipHarmful = GuGurenRules.CarriesZunzheHarmfulEffects(c);
        decimal th = Thorns(daoHen);
        if (th > 0m && !skipHarmful)
        {
            try
            {
                var thorn = c.GetPower<ThornsPower>();
                if (thorn is null) await PowerCmd.Apply<ThornsPower>(ctx, c, th, c, null, true);
                else if (thorn.Amount < th) await PowerCmd.ModifyAmount(ctx, thorn, th - thorn.Amount, c, null, true);
            }
            catch (Exception e) { GD.PrintErr("[蛊界道痕自愈] " + who + " 荆棘失败: " + e.Message); }
        }

        // ⑤ 同生共死（★第198轮：同样不挂给玩家召唤体，它会按溢出反噬玩家）
        if (!skipHarmful)
        try
        {
            if (c.GetPower<GuTongShengPower>() is null)
                await PowerCmd.Apply<GuTongShengPower>(ctx, c, GuTongShengPower.NormalRounds, c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[蛊界道痕自愈] " + who + " 同生共死失败: " + e.Message); }

        // ⑥ 元素属性：✅ 只在完全没有时补 1 个，绝不叠加（叠加会让克制倍率复利）。
        try
        {
            if (!HasAnyElementPower(c))
            {
                GuElementType elem = GuElementChart.DeriveFromDaoHen(daoHen, turn);
                PowerModel? model = GuElementPowers.ModelOf(elem);
                if (model is not null)
                {
                    PowerModel mutable = model.ToMutable();
                    await PowerCmd.Apply(ctx, mutable, c, 1m, c, null, true);
                    GD.Print("[蛊界道痕自愈] " + who + " 补回属性 → " + GuElementChart.NameOf(elem));
                }
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界道痕自愈] " + who + " 元素属性失败: " + e.Message); }

        GD.Print("[蛊界道痕自愈] " + who + " 复活后核对完成（修为 " + turn + " / 道痕 " + daoHen + "）");
    }

    /// <summary>身上是否已有任意一个元素属性 BUFF（用于避免元素属性叠加）。</summary>
    private static bool HasAnyElementPower(Creature c)
    {
        try
        {
            foreach (PowerModel p in c.Powers)
            {
                if (p is GuElementPowerBase) return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// 给一只怪物装齐四项：修为转数、道痕、道痕生命、荆棘。
    /// 由 GuMonsterRank.ApplyDaoHenAsync 调用，两条入场路径共用（Box 标记保证每场只装一次）。
    ///
    /// ★2026-11-29 第19轮：四项**逐步隔离**（每项独立 try/catch）。
    ///   高转怪的道痕可达 50 万，生命加成 25 万、荆棘 5000 层，都是极端数值；
    ///   任一项抛异常或不兼容（例如荆棘挂在怪物身上触发反伤循环）都不该连累其余项，
    ///   更不能把异常抛回 Harmony 钩子把玩家卡死在半截状态。每步都打日志，出问题能一眼定位是哪一项。
    /// </summary>
    internal static async Task ApplyAsync(Creature c, int turn, int daoHen)
    {
        // ★第194轮：这是道痕体系的**落地函数**，上游放开、这里不放开等于没挂。
        if (c is null || !c.IsAlive || !GuGurenRules.NotExcludedPet(c)) return;
        var ctx = new ThrowingPlayerChoiceContext();
        string who = SafeEntry(c);

        // ① 修为转数（显示层数 = 转数）
        try
        {
            await PowerCmd.Apply<GuMonsterRankPower>(ctx, c, turn, c, null, true);
            // ★2026-11-29 第37轮（用户实测后修正）：
            //   原先把台词挂在"拿到修为 BUFF"这一刻，于是**开战瞬间五个怪全喊一遍**，
            //   玩家看到的就是"一进战斗满屏气泡"，而不是自己点出来的。
            //   用户原话：「怪物要你点击怪物，就会发出……这个气泡话」⇒ 触发点改为**点击怪物**，
            //   实现见文件末尾 `GuMonsterClickTalkPatch`（挂 NCreature.OnFocus）。
            //   这里不再自动说话。
        }
        catch (Exception e) { GD.PrintErr("[蛊界怪物] " + who + " 修为增益失败: " + e.Message); }

        // ② 道痕（层数 = 道痕点数）
        //   ★R671：0 转野兽 daoHen=0，不挂 0 层 BUFF（挂 0 层只会在 UI 上多一个空图标）。
        if (daoHen > 0)
        try
        {
            await PowerCmd.Apply<GuMonsterDaoHenPower>(ctx, c, daoHen, c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[蛊界怪物] " + who + " 道痕增益失败: " + e.Message); }

        // ③ 道痕生命：额外生命上限 = 道痕/2，先加上限再回满同等血量
        decimal hp = HpBonus(daoHen);
        if (hp > 0m)
        {
            try
            {
                await PowerCmd.Apply<GuMonsterDaoHenHpPower>(ctx, c, hp, c, null, true);
                // ⚠ GainMaxHp 内部是 SetMaxHp + Heal，且对非玩家单位不会写地图统计（CreatureCmd.cs:915-926）
                // ★第119轮：给守卫四开定向放行。尊者「胜利未解锁」期间，GainMaxHp 会在
                //   SetMaxHpInternal 被整段钳回原值（曾致日志打「生命 +223912861」实际加 0）。
                //   闸只认这只 c，finally 必关；非尊者本来就不被守卫四拦，行为不变。
                GuMaxHpRaisePass.Open(c);
                try { await CreatureCmd.GainMaxHp(c, hp); }
                finally { GuMaxHpRaisePass.Close(); }
            }
            catch (Exception e) { GD.PrintErr("[蛊界怪物] " + who + " 道痕生命失败: " + e.Message); }
        }

        // ④ 荆棘：直接用本体 ThornsPower（赛尔号同手法，不自造类）
        //   ★★第198轮安全闸：玩家自己召唤的古人壳**不挂荆棘**。
        //   因为按尊者口径算之后道痕是 500000~999999999 ⇒ 荆棘 5000~999 万（Thorns=道痕/100），
        //   它长在玩家自己的召唤体身上，玩家 AOE 碰一下就把自己反伤秒杀。裁定见 GuGurenRules。
        decimal th = Thorns(daoHen);
        if (th > 0m && !GuGurenRules.CarriesZunzheHarmfulEffects(c))
        {
            try
            {
                await PowerCmd.Apply<ThornsPower>(ctx, c, th, c, null, true);
            }
            catch (Exception e) { GD.PrintErr("[蛊界怪物] " + who + " 荆棘失败: " + e.Message); }
        }

        // ⑤ 同生共死（用户 2026-12-11）：与修为/道痕/道痕生命/荆棘并列的第 5 项。
        //   挂在这里的理由：ApplyDaoHenAsync 的两条入场路径（开战已在场 BeforeCombatStart、
        //   战斗中新增 AfterCreatureAddedToCombat）都汇到本函数 ⇒ **召唤的、生成的怪同样覆盖**；
        //   且上游 DaoHenApplied 闸门已保证每场每怪只进一次，不会重复叠层。
        //   独立 try/catch：同前四项，任一项失败不连累其余，也不把异常抛回 Harmony 钩子。
        //   ★★第198轮安全闸：同样不挂给玩家召唤体 —— 本 BUFF 的设计是
        //   「涨不动的溢出按等量反噬玩家」（GuTongShengPower.cs:156-221 + DamagePlayersAsync），
        //   挂在玩家自己的召唤体上等于敌人打它一下、血从玩家身上扣。
        if (!GuGurenRules.CarriesZunzheHarmfulEffects(c))
        try
        {
            await PowerCmd.Apply<GuTongShengPower>(ctx, c, GuTongShengPower.NormalRounds, c, null, true);
        }
        catch (Exception e) { GD.PrintErr("[蛊界怪物] " + who + " 同生共死失败: " + e.Message); }

        // ⑥ 元素属性（第 62 轮）：给怪物挂 1 个本命属性，否则玩家侧的克制倍率
        //   ElementsOf(守方).Count == 0 → 恒返回 1.0，整套 1.5/0.75 克制表就成了死代码。
        //
        //   取值规则：用 ①② 已经 roll 好的 daoHen/turn 做**确定性哈希**派生，不新建随机源。
        //   好处是同一只怪永远同一个属性（重开这场战斗也不会变），且不消费 RNG、不打乱
        //   既有道痕/转数的随机序列。见 GuElementChart.DeriveFromDaoHen。
        //
        //   挂 1 个而不是 2 个：赛尔号双属性是图鉴里配死的，我方怪物没有配置表；
        //   挂 2 个会让「取序号最小者结算」这条规则替玩家做了一次隐形选择，反而更难预期。
        try
        {
            GuElementType elem = GuElementChart.DeriveFromDaoHen(daoHen, turn);
            PowerModel? model = GuElementPowers.ModelOf(elem);
            if (model is not null)
            {
                // ★★ 2026-12-14 第37轮修复：原来直接把 ModelOf 的返回值塞进 Apply。
                //   `GuElementPowers.ModelOf` 取的是 ModelDb 里的 **canonical**（IsMutable==false）实例，
                //   `PowerCmd.Apply` 进门第一件事就是 `power.AssertMutable()`（PowerCmd.cs:122）
                //   ⇒ 抛 `CanonicalModelException: ... used in incorrect place`，被外层 catch 吞掉
                //   ⇒ **每只怪的元素属性从未挂上过**（godot.log 5 处：SHRINKER_BEETLE / 幽魂 / 乐土 /
                //     元始 / 元莲），克制表恒 1.0，整套 1.5 / 0.75 全是死代码。
                //   本体 `AbstractModel.cs:165` 注释明确要求「几乎总是该用 ToMutable()/ClonePreservingMutability()」。
                PowerModel mutable = model.ToMutable();
                await PowerCmd.Apply(ctx, mutable, c, 1m, c, null, true);
                GD.Print("[蛊界怪物] " + who + " 属性 → " + GuElementChart.NameOf(elem));
            }
        }
        catch (Exception e) { GD.PrintErr("[蛊界怪物] " + who + " 元素属性失败: " + e.Message); }

        Split(daoHen, out int hits, out decimal bonus);
        GD.Print("[蛊界怪物] " + who + " 修为 " + turn + " 转 / 道痕 " + daoHen
                 + " → 段数 " + hits + (bonus > 1m ? " ×伤害 " + bonus.ToString("0.##") : "")
                 + " / 生命 +" + hp + " / 荆棘 " + th + " / 同生共死 ✓");    }

    /// <summary>取怪物 Entry，取不到不抛。</summary>
    private static string SafeEntry(Creature c)
    {
        try { return c.ModelId.Entry ?? "?"; } catch { return "?"; }
    }
}

/// <summary>
/// 怪物台词：**鼠标点击怪物**才说「上修逆伐下修，弱智就是要狠狠羞辱强者口牙！」，
/// 同时弹红色气泡 + 播放语音（2026-11-29 第38轮，按用户两次实测反馈修正）。
///
/// ── 为什么从 OnFocus 改成挂 Hitbox 的点击 ──
///   第37轮挂的是 `NCreature.OnFocus`。但读本体源码（NCreature._Ready:839-843）发现：
///   `OnFocus` 同时被 `FocusEntered` / **`MouseEntered`** 触发 ⇒ 鼠标一划过怪物就说，
///   用户看到的是"打着牌呢怪自己喊了"，还被理解成"打牌指定怪物触发"，完全不是要的语义。
///   正解：在 `%Hitbox`（Control）上自己连一个鼠标按下回调 —— 只有**真的按下左键**才说。
///   不使用 GuiInput 补丁：Hitbox 本体的 MouseFilter 会被 SetIsInteractableInternal 改，
///   信号连接比 Harmony 更稳，也不干扰本体对 Hitbox 的既有处理。
///
/// ⚠ 三条硬约束（历史踩坑）：
///   ① UI 生命周期回调里不做全量模型枚举（曾因此卡死）；
///   ② 气泡/音效失败绝不能影响点击与后续战斗逻辑 —— 全 try/catch；
///   ③ 只对"有修为 BUFF 的怪物"说话，玩家和宠物闭嘴。
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NCreature), "_Ready")]
public static class GuMonsterClickTalkPatch
{
    /// <summary>已经挂过点击监听的怪（按实例哈希），避免 _Ready 重入重复连信号。</summary>
    private static readonly HashSet<int> Hooked = new();

    /// <summary>两次台词的最小间隔（秒），防手滑狂点刷屏。</summary>
    private const double Cooldown = 0.35;
    private static readonly Dictionary<int, double> LastTalk = new();

    [HarmonyLib.HarmonyPostfix]
    private static void AfterReady(MegaCrit.Sts2.Core.Nodes.Combat.NCreature __instance)
    {
        try
        {
            if (__instance is null) return;
            int key = __instance.GetHashCode();
            if (Hooked.Contains(key)) return;

            Control? hitbox = __instance.Hitbox;
            if (hitbox is null) return;

            // GuiInput 是 Control 的虚方法；Godot C# 里直接连信号拿不到"按下"，故用
            // `GuiInput` 信号（Control 自带 "gui_input" 信号）——
            // 注意：MouseFilter=Ignore 时收不到，但 Hitbox 可交互时是 Stop(0)。
            hitbox.GuiInput += (InputEvent e) =>
            {
                try
                {
                    if (e is not InputEventMouseButton mb || !mb.Pressed) return;
                    if (mb.ButtonIndex != MouseButton.Left) return;
                    Speak(__instance);
                }
                catch { }
            };

            Hooked.Add(key);
            if (Hooked.Count > 256) Hooked.Clear();
        }
        catch (Exception e) { GD.PrintErr("[蛊界怪物] 挂点击台词失败: " + e.Message); }
    }

    /// <summary>让这只怪说话（气泡 + 语音）。</summary>
    private static void Speak(MegaCrit.Sts2.Core.Nodes.Combat.NCreature node)
    {
        try
        {
            Creature? c = node?.Entity;
            if (c is null || c.IsDead || c.IsPet || !c.IsMonster) return;

            // 只有被我们加了「修为」BUFF 的怪物才说话
            bool ranked = false;
            try
            {
                if (c.Powers is not null)
                    foreach (var p in c.Powers)
                        if (p is GuMonsterRankPower) { ranked = true; break; }
            }
            catch { return; }
            if (!ranked) return;

            // 冷却
            int key = c.GetHashCode();
            double now = Godot.Time.GetTicksMsec() / 1000.0;
            if (LastTalk.TryGetValue(key, out double last) && now - last < Cooldown) return;
            LastTalk[key] = now;
            if (LastTalk.Count > 128) LastTalk.Clear();

            // ① 气泡
            try
            {
                var line = new MegaCrit.Sts2.Core.Localization.LocString(
                    "powers", "GU_MONSTER_RANK_POWER.speech");
                MegaCrit.Sts2.Core.Commands.TalkCmd.Play(
                    line, c, MegaCrit.Sts2.Core.Nodes.Vfx.VfxColor.Red);
            }
            catch (Exception e) { GD.PrintErr("[蛊界怪物] 点击台词气泡失败: " + e.Message); }

            // ② 语音
            try { GuVoice.Play("monster_rank"); }
            catch (Exception e) { GD.PrintErr("[蛊界怪物] 点击台词语音失败: " + e.Message); }

            string who = "?";
            try { who = c.ModelId.Entry ?? "?"; } catch { }
            GD.Print("[蛊界怪物] 点击台词: " + who);
        }
        catch { }
    }
}
