// 「仙道杀招 命败」——骇入式面板卡（2026-11-28 用户需求）。
//
// 需求（用户原话）：可以修改**自己的属性、金币、buff**，也可以修改**怪物的意图和属性**、
//                 **队友的属性**；代码完全参考银狼的骇入机制。
//
// 参考手法（只借思路，结论出处 reference\silverwolf\银狼模组-专项机制深读.md §E、工作笔记 §八）：
//   1. 字段表**从目标现有状态推导**，不硬编码怪物表（银狼 SilverwolfHackingRules.cs:854-928）
//      —— 怪物表会随本体版本失效，推导式永远可用。
//   2. **可改性判据**：DisplayAmount == Amount && StackType != Single 才开放改数值，
//      否则只给「删除」（银狼 :912-918）。因为派生型 buff 改完下一帧就被自己的逻辑覆盖回去。
//   3. **校验函数返回 string，空串=成功**（银狼 Apply/Quote 复用同一函数）——省掉错误码体系。
//   4. 定价单点集中在 Rate()，改一处即可平衡（银狼 ScoreRate）。
//   5. 落地分派照银狼：hp→SetCurrentHp、block→Gain/LoseBlock、gold→SetGold、
//      buff→SetAmount(不走 PowerCmd.ModifyAmount，避开别的模组的加减成)、删除→PowerCmd.Remove、
//      stun→CreatureCmd.Stun(enemy, NextMove.Id)，最后刷新意图 UI。
//   6. **改完手工补链路**（银狼 :14 条）：AfterPowerAmountChanged → ShouldRemoveDueToAmount
//      → PowerCmd.Remove → InvokeDisplayAmountChanged 刷 UI。
//
// 与银狼的差异（有意）：银狼用「隐藏分」当骇入货币；本项目没有隐藏分体系，
// 改用**元石**（GuEconomy 账本，本模组的既有货币）支付，符合"效果挂账本/遗物"的既定口径。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.ValueProps;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>面板里一行可改的字段。</summary>
public sealed class GuMingBaiField
{
    public string Key = "";
    public string Label = "";
    public int Current;
    public int Min;
    public int Max = 99;
    /// <summary>只能删除、不能改数值（派生型 buff）。</summary>
    public bool RemoveOnly;
    /// <summary>这一行的单价（元石）。</summary>
    public int Rate = 1;
    /// <summary>buff 行的目标实例（按银狼做法：每次现查，不长期缓存引用）。</summary>
    public PowerModel? Power;
}

/// <summary>一次提交里的单项改动。</summary>
public sealed record GuMingBaiChange(string Key, int Before, int After);

/// <summary>
/// 命败的效果数据与结算。面板只负责收集改动，落地全在这里，方便复用与排查。
/// </summary>
public static class GuMingBaiRules
{
    /// <summary>本战斗内被改过攻击的怪物 → 该招每个意图槽位的 (伤害delta, 次数) 覆盖。弱表：怪物销毁自动释放。</summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Creature, Dictionary<int, (int DmgDelta, int Hits)>> AttackEdits = new();

    /// <summary>被改招式的**原始意图数组快照**（首次改时存）。显示与落地都以快照为基准，
    /// 否则第二次改会读到第一次生成的假意图，delta 会滚雪球（银狼 Original 快照同理）。</summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Creature, GuMingBaiSnap> Snapshots = new();

    /// <summary>本场是否用过命败（面板关闭后仍保留，供日志与排查）。</summary>
    internal static int TimesUsed;

    // ---------------- 字段表（推导式，不硬编码怪物） ----------------

    /// <summary>
    /// 推导一个目标当前可改的字段。me = 玩家自己（用来判断金币/元石这类玩家专属字段）。
    /// </summary>
    public static List<GuMingBaiField> Build(Creature me, Creature target)
    {
        var list = new List<GuMingBaiField>();
        bool isMe = ReferenceEquals(me, target);
        bool isEnemy = target.IsPlayer || target.PetOwner is not null ? false : true;

        // 生命 / 护甲：所有单位都能改
        list.Add(new GuMingBaiField
        {
            Key = "hp", Label = "生命", Current = target.CurrentHp, Min = 0, Max = 9999, Rate = Rate("hp")
        });
        list.Add(new GuMingBaiField
        {
            Key = "block", Label = "护甲", Current = target.Block, Min = 0, Max = 9999, Rate = Rate("block")
        });

        // 金币：只有玩家有（宠物没有 Player）
        if (target.Player is Player pl)
        {
            list.Add(new GuMingBaiField
            {
                Key = "gold", Label = "金币", Current = pl.Gold, Min = 0, Max = 99999, Rate = Rate("gold")
            });
        }

        // 元石：本模组账本，属于"自己"
        if (isMe)
            list.Add(new GuMingBaiField
            {
                Key = "yuanshi", Label = "元石", Current = GuEconomy.YuanShi, Min = 0, Max = 999999, Rate = Rate("gold")
            });

        // buff：照银狼的可改性判据
        foreach (PowerModel p in target.Powers)
        {
            if (p is null) continue;
            string slug = p.GetType().Name;
            bool derivable = p.DisplayAmount != p.Amount || p.StackType == PowerStackType.Single;
            list.Add(new GuMingBaiField
            {
                Key = "power:" + slug,
                Label = "增益·" + SafeTitle(p),
                Current = p.DisplayAmount,
                Min = 0,
                Max = 999,
                RemoveOnly = derivable,          // 派生型只给删除
                Rate = Rate("power"),
                Power = p
            });
            if (derivable)
                list.Add(new GuMingBaiField
                {
                    Key = "remove:power:" + slug, Label = "消除·" + SafeTitle(p),
                    Current = 0, Min = 0, Max = 1, Rate = Rate("remove"), Power = p
                });
        }

        // 怪物的意图：伤害 / 打击次数 / 眩晕
        if (isEnemy && target.Monster is not null)
        {
            var move = target.Monster.NextMove;
            var intents = move?.Intents;
            if (intents is not null)
            {
                for (int i = 0; i < intents.Count; i++)
                {
                    if (intents[i] is not AttackIntent atk) continue;
                    int shown = ReadShownDamage(target, atk);
                    int hits = atk.Repeats <= 0 ? 1 : atk.Repeats;
                    // 一招可能含多个攻击槽位，标签必须带序号：否则面板出现多行同名，玩家分不清改的是哪一段
                    int seq = intents.Take(i).Count(x => x is AttackIntent) + 1;
                    list.Add(new GuMingBaiField
                    {
                        Key = "damage:" + i,
                        Label = "下招·每击伤害" + (seq > 1 ? "#" + seq : ""),
                        Current = shown, Min = 0, Max = 9999,
                        Rate = Rate("damage")
                    });
                    if (hits > 1 || HasHitCountField(target, i))
                        list.Add(new GuMingBaiField
                        {
                            Key = "hits:" + i,
                            Label = "下招·打击次数" + (seq > 1 ? "#" + seq : ""),
                            Current = hits, Min = 1, Max = 20,
                            Rate = Rate("hits")
                        });
                }
                // 银狼只在"非攻击招"开放眩晕；用户要求能改怪物意图，攻击招也应能晕掉，
                // 故我们放宽为：只要当前不是眩晕状态就能买（价格 20 元石做平衡）。
                bool canStun = !intents.Any(x => x is StunIntent) && target.CanReceivePowers;
                if (canStun)
                    list.Add(new GuMingBaiField
                    {
                        Key = "stun", Label = "眩晕（本招跳过）", Current = 0, Min = 0, Max = 1, Rate = Rate("stun")
                    });
            }
        }
        return list;
    }

    /// <summary>单价（元石）。集中一处，方便调平衡——照银狼 ScoreRate 的做法。</summary>
    public static int Rate(string key)
    {
        if (key == "hp") return 2;
        if (key == "block") return 2;
        if (key == "gold") return 3;
        if (key == "power") return 4;
        if (key == "remove") return 8;
        if (key == "damage") return 4;
        if (key == "hits") return 6;
        if (key == "stun") return 20;
        return 2;
    }

    // ---------------- 校验（空串 = 通过） ----------------

    /// <summary>
    /// 提交前校验。照银狼：返回错误文案，空串表示可以落地；UI 直接显示返回值，省一套错误码。
    /// 同时做 CAS 式校验：Before 与当前实际值不符说明中途状态漂了，要求重读。
    /// </summary>
    public static string Validate(Creature me, Creature target, List<GuMingBaiField> fields, List<GuMingBaiChange> changes)
    {
        if (changes.Count == 0) return "没有改动";
        foreach (GuMingBaiChange c in changes)
        {
            GuMingBaiField? f = fields.FirstOrDefault(x => x.Key == c.Key);
            if (f is null) return "字段已失效：" + c.Key;
            if (f.RemoveOnly && !c.Key.StartsWith("remove:", StringComparison.Ordinal))
                return f.Label + " 由其他效果驱动，只能消除，不能改数值";
            if (c.After < f.Min || c.After > f.Max) return f.Label + " 超出范围";
            if (c.Key.StartsWith("power:", StringComparison.Ordinal))
            {
                PowerModel? live = FindPower(target, c.Key);
                if (live is null) return f.Label + " 已消失，请重选目标";
                if (live.DisplayAmount != c.Before) return f.Label + " 数值已变动，请重读";
            }
            if (c.Key.StartsWith("damage:", StringComparison.Ordinal) || c.Key.StartsWith("hits:", StringComparison.Ordinal))
            {
                // 怪物出招后 NextMove 会换，Before 对不上就要求重读（银狼 CAS 思路）
                if (IntentsChanged(target, c.Key)) return "怪物已更换招式，请重读";
                // ⚠ 光判断"还是不是同一招"不够：面板开着期间若力量/脆弱等改了意图读数，
                // 我们反算 delta 用的是旧基准，落地后实际伤害与玩家所见不符 → 必须像 buff 一样比对数值。
                int idx = Idx(c.Key);
                var its = target.Monster?.NextMove?.Intents;
                if (its is not null && idx >= 0 && idx < its.Count && its[idx] is AttackIntent a)
                {
                    int live = c.Key.StartsWith("damage:", StringComparison.Ordinal)
                        ? ReadShownDamage(target, a)
                        : (a.Repeats <= 0 ? 1 : a.Repeats);
                    if (live != c.Before) return f.Label + " 数值已变动，请重读";
                }
            }
        }
        int cost = Cost(changes);
        if (cost > GuEconomy.YuanShi) return "元石不足：需要 " + cost + "，现有 " + GuEconomy.YuanShi;
        return "";
    }

    /// <summary>本次提交的总价（元石）。每个字段按改动幅度计价一次，不按 ± 次数计。</summary>
    public static int Cost(List<GuMingBaiChange> changes)
    {
        int sum = 0;
        foreach (GuMingBaiChange c in changes) sum += Math.Max(1, c.After == c.Before ? 0 : 1) * RateOf(c.Key);
        return sum;
    }

    private static int RateOf(string key)
    {
        if (key.StartsWith("remove:power:", StringComparison.Ordinal)) return Rate("remove");
        if (key.StartsWith("power:", StringComparison.Ordinal)) return Rate("power");
        if (key.StartsWith("damage:", StringComparison.Ordinal)) return Rate("damage");
        if (key.StartsWith("hits:", StringComparison.Ordinal)) return Rate("hits");
        return Rate(key);
    }

    // ---------------- 落地 ----------------

    /// <summary>扣费 + 逐条落地。返回空串=全部成功。</summary>
    public static async Task<string> ApplyAsync(PlayerChoiceContext ctx, Creature me, Creature target, List<GuMingBaiChange> changes)
    {
        int cost = Cost(changes);
        if (cost > GuEconomy.YuanShi) return "元石不足：需要 " + cost + "，现有 " + GuEconomy.YuanShi;
        GuEconomy.AddYuanShi(-cost);
        TimesUsed++;
        int refund = 0;   // 落地时发现做不到的项，按同一单价退回

        bool stun = changes.Any(c => c.Key == "stun" && c.After == 1);
        foreach (GuMingBaiChange c in changes)
        {
            if (c.Key == "stun") continue;                     // 单独处理，放最后
            if (c.After == c.Before && !c.Key.StartsWith("remove:", StringComparison.Ordinal)) continue;

            if (c.Key.StartsWith("remove:power:", StringComparison.Ordinal))
            {
                PowerModel? p = FindPower(target, c.Key.Substring("remove:".Length));
                if (p is not null) await PowerCmd.Remove(p);
                else refund += RateOf(c.Key);
                continue;
            }
            if (c.Key.StartsWith("power:", StringComparison.Ordinal))
            {
                PowerModel? p = FindPower(target, c.Key);
                if (p is null) { refund += RateOf(c.Key); continue; }
                // 照银狼：直接 SetAmount，不走 PowerCmd.ModifyAmount（那条路会被其他模组的加减成改写）
                p.SetAmount(c.After, true);   // 内含 DisplayAmountChanged + InvokePowerModified
                // 手工补本体只在 PowerCmd 路径里才发的那一环（银狼第 14 条）
                if (target.CombatState is ICombatState cs2)
                    await Hook.AfterPowerAmountChanged(cs2, ctx, p, c.After - c.Before, me, null);
                if (p.ShouldRemoveDueToAmount()) await PowerCmd.Remove(p);
                continue;
            }
            switch (c.Key)
            {
                case "hp":
                    if (c.After <= 0) await CreatureCmd.Kill(target);
                    else await CreatureCmd.SetCurrentHp(target, c.After);
                    break;
                case "block":
                    if (c.After > target.Block) await CreatureCmd.GainBlock(target, c.After - target.Block, ValueProp.Move, null, true);
                    else if (c.After < target.Block) await CreatureCmd.LoseBlock(ctx, target, target.Block - c.After, null);
                    break;
                case "gold":
                    if (target.Player is Player pl) await PlayerCmd.SetGold(c.After, pl);
                    break;
                case "yuanshi":
                    GuEconomy.AddYuanShi(c.After - GuEconomy.YuanShi);
                    break;
                default:
                    bool ok = false;
                    if (c.Key.StartsWith("damage:", StringComparison.Ordinal)) ok = ApplyAttackEdit(target, Idx(c.Key), c.After, null);
                    else if (c.Key.StartsWith("hits:", StringComparison.Ordinal)) ok = ApplyAttackEdit(target, Idx(c.Key), null, c.After);
                    if (!ok) refund += RateOf(c.Key);   // 实现不了的改动不能白收钱
                    break;
            }
        }
        if (stun && target.Monster is not null)
            await CreatureCmd.Stun(target, target.Monster.NextMove.Id);   // 传当前招 Id：眩晕打断本招，下回合重打同一招

        await GuMingBaiUi.Refresh(target);
        // 扣费在循环之前统一做，所以任何"落地时发现做不到"的项必须原路退钱
        if (refund > 0)
        {
            GuEconomy.AddYuanShi(refund);
            return "有改动无法实现，已退回 " + refund + " 元石";
        }
        return "";
    }

    private static int Idx(string key)
    {
        int p = key.IndexOf(':');
        return p >= 0 && int.TryParse(key.Substring(p + 1), out int i) ? i : 0;
    }

    /// <summary>把攻击意图的覆盖值记进账本（真正落地在 GuMingBaiAttackPatch）。返回 false = 这项做不到，调用方退费。</summary>
    private static bool ApplyAttackEdit(Creature target, int intentIdx, int? dmgShown, int? hits)
    {
        if (target.Monster is null) return false;
        MoveState? mv = target.Monster.NextMove;
        var intents = mv?.Intents;
        if (mv is null || intents is null || intentIdx >= intents.Count) return false;

        if (!AttackEdits.TryGetValue(target, out var map))
        {
            map = new Dictionary<int, (int, int)>();
            AttackEdits.Add(target, map);
            // 首次编辑：存原始意图快照（银狼 SilverwolfHackedMove.Original 的等价物）
            GuMingBaiEdit.Snapshot(target, mv);
        }
        map.TryGetValue(intentIdx, out var cur);
        if (dmgShown.HasValue)
        {
            // ⚠ 反算基准**必须取快照里的原始意图**：ApplyIntentDisplay 已把这个槽位的意图换成
            // "原始+delta" 的新对象，若读当前意图的 DamageCalc，第二次改就会把上次的 delta
            // 再算一遍（基准漂移，越改越偏）。落地侧（GuMingBaiAttackPatch）写的也是
            // AttackCommand 自己的 _damagePerHit + delta，两边都以原始值为基准才对得上。
            int rawBase = RawDamage(intents[intentIdx]);
            if (Snapshots.TryGetValue(target, out var snap) && snap.Move == mv
                && intentIdx < snap.Original.Length && snap.Original[intentIdx] is AttackIntent origSnap)
                rawBase = RawDamage(origSnap);

            int want = dmgShown.Value;
            int delta = GuMingBaiMath.SolveDelta(target, rawBase, want);
            // ⚠ 反算失败（返回 int.MinValue）时**必须放弃这一项**：若把 MinValue 当增量写进账本，
            // AttackCommand 的 Prefix 会反射把 _damagePerHit 改成天文负数，直接炸伤害。
            if (delta == int.MinValue)
            {
                // 这一项做不到：保持原 delta 不动（若之前改过，仍保留之前那次成功的改动），只把次数改动应用上
                if (hits.HasValue) cur.Hits = hits.Value;
                map[intentIdx] = cur;
                GuMingBaiEdit.ApplyIntentDisplay(target, intentIdx, cur);
                return false;
            }
            cur.DmgDelta = delta;
        }
        if (hits.HasValue) cur.Hits = hits.Value;
        map[intentIdx] = cur;

        // 立刻把面板显示改掉（银狼：新建 MultiAttackIntent + 闭包加 delta，再反射写回 Intents）
        GuMingBaiEdit.ApplyIntentDisplay(target, intentIdx, cur);
        return true;
    }

    /// <summary>取意图"未加工"的原始伤害（DamageCalc 的原值，不含 Hook 加减成）。</summary>
    internal static int RawDamage(AbstractIntent intent)
        => intent is AttackIntent a ? (int)(a.DamageCalc?.Invoke() ?? 0m) : 0;

    /// <summary>面板该显示多少 = 走一遍本体 UI 同一套 Hook.ModifyDamage（和怪物头顶意图一致）。</summary>
    internal static int ReadShownDamage(Creature owner, AttackIntent atk)
    {
        try
        {
            // 直接调本体意图自身的读数函数：它内部就走 Hook.ModifyDamage，
            // 与怪物头顶显示走同一条代码路径 → 面板数字天然等于游戏显示。
            IReadOnlyList<Creature>? foes = owner.CombatState?.HittableEnemies;
            IEnumerable<Creature> targets = foes is { Count: > 0 } ? foes : Array.Empty<Creature>();
            return Math.Max(0, atk.GetSingleDamage(targets, owner));
        }
        catch { return (int)(atk.DamageCalc?.Invoke() ?? 0m); }
    }

    /// <summary>
    /// 银狼要求"招式 IL 里出现过 WithHitCount"才开放改次数——那是因为它用 Transpiler 绑定 call site。
    /// 我们走 AttackCommand.Execute Prefix 直接反射写 _hitCount（本体 AttackCommand.cs:53 默认 1，
    /// Execute 在 :556 读它），任何招式都吃得下这个写入，所以无需该门禁。
    /// </summary>
    private static bool HasHitCountField(Creature target, int idx) => true;

    private static bool IntentsChanged(Creature target, string key)
    {
        int idx = Idx(key);
        var intents = target.Monster?.NextMove?.Intents;
        return intents is null || idx >= intents.Count || intents[idx] is not AttackIntent;
    }

    /// <summary>按 Key 现查实例（银狼：不缓存 PowerModel 引用，用完再查一次，避免拿到已销毁实例）。</summary>
    private static PowerModel? FindPower(Creature target, string key)
    {
        string slug = key.StartsWith("power:", StringComparison.Ordinal) ? key.Substring("power:".Length) : key;
        return target.Powers.FirstOrDefault(p => p is not null && p.GetType().Name == slug);
    }

    private static string SafeTitle(PowerModel p)
    {
        try { return p.Title.GetFormattedText(); } catch { return p.GetType().Name; }
    }
}

/// <summary>反算 delta：让「面板显示值」与「实际打出伤害」一致。照银狼的试值 + 二分。</summary>
internal static class GuMingBaiMath
{
    /// <summary>返回使显示值 == want 的 delta；找不到返回 int.MinValue（调用方放弃这一项）。</summary>
    internal static int SolveDelta(Creature dealer, int rawBase, int want)
    {
        int Eval(int raw) => EvalShown(dealer, raw);
        int cur = Eval(rawBase);
        int guess = rawBase + (want - cur);
        if (Eval(guess) == want) return guess - rawBase;

        // 二分（银狼用 60 轮，这里同量级）
        long lo = rawBase - 1_000_000_000L, hi = rawBase + 1_000_000_000L;
        for (int i = 0; i < 60 && lo <= hi; i++)
        {
            long mid = (lo + hi) / 2;
            int got = Eval((int)mid);
            if (got == want) return (int)(mid - rawBase);
            if (got < want) lo = mid + 1; else hi = mid - 1;
        }
        return int.MinValue;
    }

    private static int EvalShown(Creature dealer, int raw)
    {
        // ⚠ 必须把候选值 raw 真的喂进本体 Hook.ModifyDamage —— 之前直接转发 GetSingleDamage()，
        // 它内部读的是"当前意图自己的 DamageCalc"，完全忽略 raw，导致二分在同一个数上原地打转、
        // 永远反算不出 delta（改伤害会静默失效）。这里按本体意图读数函数 AttackIntent.GetSingleDamage
        // （AttackIntent.cs:84-93）的同一条路径自己走一遍，只把入参换成候选原始值，保证与头顶显示同源。
        try
        {
            Player? me = LocalContext.GetMe(dealer.CombatState);
            if (me is null) return Math.Max(0, raw);
            decimal n = Hook.ModifyDamage(me.RunState, me.Creature.CombatState, me.Creature, dealer,
                raw, ValueProp.Move, null, null, ModifyDamageHookType.All, CardPreviewMode.None, out _);
            return Math.Max(0, (int)n);
        }
        catch { return Math.Max(0, raw); }
    }
}

/// <summary>首次编辑时抓的意图快照（弱表的值必须是引用类型，故不用元组）。</summary>
public sealed class GuMingBaiSnap
{
    public MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState Move;
    public AbstractIntent[] Original;
    public GuMingBaiSnap(MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine.MoveState move, AbstractIntent[] orig)
    { Move = move; Original = orig; }
}
