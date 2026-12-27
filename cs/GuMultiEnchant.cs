// 蛊界·多重附魔核心（自研，思路参考 MultiEnchantmentMod / EnchantLib，代码零复制）
// 需求：一张牌可挂任意多个附魔，不再受本体「一牌一附魔」限制，数量不限。
//
// ★ 为什么这样设计（改动前必读，2026-11-28 全部经反编译源码核实）
//   本体 CardModel.Enchantment 是「单槽 + private set」，而且**至少 12 处直接读它**：
//     Hook.ModifyDamage(:1537) / Hook.ModifyBlock(:1364)   → 伤害、格挡加成
//     DamageVar:31 / BlockVar:31 / ExtraDamageVar / OstyDamageVar → 卡面数值预览
//     CardCmd.cs:571~590                                   → 附魔施加与冲突检测
//     CardModel.cs:2108                                    → 出牌后调 OnPlay
//     NCard.cs:435                                         → 卡面附魔图标
//     RunState.cs:588 / CombatState:478                    → 钩子监听器集合
//     CardModel.cs:2437                                    → 存档
//   若把主槽让给「第 N 个附魔」，上面每一条都会看错。
//   ⇒ 所以：**第 1 个附魔永远放本体主槽**（本体流程零改动、无需任何补丁）；
//           **第 2 个起放本文件的侧表**，由 4 个补丁把侧表"接"进本体管道。
//
// ★ 侧表附魔怎么生效（4 个补丁，见文件末尾）
//   1. 数值  Hook.ModifyDamage / Hook.ModifyBlock  Postfix  ← Sharp/Nimble 这类加成
//   2. 出牌  CardModel.OnPlayWrapper               Postfix  ← Slither 这类出牌逻辑
//   3. 存档  CardModel.ToSerializable / FromSerializable     ← 借 SerializableCard.Props
//   4. 克隆  CardModel.CreateCloneForPlayer        Postfix  ← 进战斗卡牌会被克隆
//   ⚠ 侧表附魔**不能**靠 Enchant*Additive 自动生效：那两个钩子只认 card.Enchantment 主槽。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 侧表里的一条额外附魔。⚠ 每条必须持有**自己独立的附魔实例**：
/// <see cref="EnchantmentModel.Card"/> 的 setter 规定一个实例只能绑一张牌
/// （EnchantmentModel.cs:151「Enchantments cannot be moved from one card to another」），
/// 且它要按这张牌的 Pile/Owner 做判断，共享实例会串台。
/// </summary>
internal sealed class GuExtraEnchant
{
    public ModelId? Id;        // 附魔 ModelId，跨存档唯一标识
    public string Name = "";   // 诊断用类名，读档异常时也能看出是什么
    public int Amount = 1;

    /// <summary>这张牌专属的附魔实例。首次访问时创建并绑定到 <paramref name="card"/>。</summary>
    internal EnchantmentModel? Bind(CardModel card)
    {
        if (_inst is not null) return _inst;
        if (Id is null) return null;
        // ⚠ EnchantmentModel.Card 的 getter 开头就是 AssertMutable()，而 ApplyInternal 还会对
        //   卡牌本身 AssertMutable。ModelDb 里的原型卡是不可变的，硬绑会抛异常 —— 直接放弃。
        //   原型卡本来也不该带额外附魔，返回 null 即可。
        if (!card.IsMutable) return null;
        try
        {
            EnchantmentModel inst = ModelDb.GetById<EnchantmentModel>(Id).ToMutable();
            inst.Amount = Amount;
            // ApplyInternal 会 AssertMutable + 设 Card；不用它是因为它要求 Card 必须为空，
            // 而这里实例是新建的，直接走同样的两步即可。
            inst.ApplyInternal(card, Amount);
            _inst = inst;
        }
        catch (Exception e)
        {
            GuMultiEnchant.Log($"[多重附魔] 实例化失败 {Name}：{e.GetType().Name} {e.Message}");
            _inst = null;
        }
        return _inst;
    }

    private EnchantmentModel? _inst;

    internal void Unbind()
    {
        try { _inst?.ClearInternal(); } catch { /* 模型已不可变，忽略 */ }
        _inst = null;
    }
}

/// <summary>多重附魔侧表。纯静态，无初始化、无生命周期。</summary>
internal static class GuMultiEnchant
{
    /// <summary>存档键名。改这个值 = 老存档的额外附魔读不回来。</summary>
    private const string PropsKey = "gu_extra_ench";

    private static readonly ConditionalWeakTable<CardModel, List<GuExtraEnchant>> Table = new();

    // ══ 日志：同一条只打一次，不刷屏 ══
    private static readonly HashSet<string> LoggedOnce = new();
    internal static bool Verbose;

    internal static void Log(string msg)
    {
        try
        {
            if (!Verbose && !LoggedOnce.Add(msg)) return;
            Console.WriteLine(msg);
        }
        catch { /* 日志不许影响主流程 */ }
    }

    // ───────────────────────── 读 ─────────────────────────

    internal static IReadOnlyList<GuExtraEnchant> Peek(CardModel? card)
    {
        if (card is null) return Array.Empty<GuExtraEnchant>();
        return Table.TryGetValue(card, out List<GuExtraEnchant>? list)
            ? (IReadOnlyList<GuExtraEnchant>)list
            : Array.Empty<GuExtraEnchant>();
    }

    internal static List<GuExtraEnchant> Ensure(CardModel card)
    {
        if (Table.TryGetValue(card, out List<GuExtraEnchant>? list)) return list;
        list = new List<GuExtraEnchant>();
        Table.Add(card, list);
        return list;
    }

    /// <summary>这张牌的全部附魔：主槽在前，侧表在后。可能含 null 之外的失效实例（已过滤）。</summary>
    internal static List<EnchantmentModel> All(CardModel? card)
    {
        List<EnchantmentModel> result = new(4);
        if (card is null) return result;
        if (card.Enchantment is not null) result.Add(card.Enchantment);
        foreach (GuExtraEnchant e in Peek(card))
        {
            if (e.Bind(card) is { } inst) result.Add(inst);
        }
        return result;
    }

    /// <summary>侧表附魔实例（不含主槽），供补丁转发数值/出牌用。</summary>
    internal static List<EnchantmentModel> Extras(CardModel? card)
    {
        List<EnchantmentModel> result = new(4);
        if (card is null) return result;
        foreach (GuExtraEnchant e in Peek(card))
        {
            if (e.Bind(card) is { } inst) result.Add(inst);
        }
        return result;
    }

    internal static bool HasAny(CardModel? card)
        => card is not null && (card.Enchantment is not null || Peek(card).Count > 0);

    /// <summary>是否已带该类型附魔（主槽或侧表）。</summary>
    internal static bool AlreadyHas(CardModel? card, Type type)
    {
        if (card is null) return false;
        if (card.Enchantment?.GetType() == type) return true;
        return Peek(card).Any(e => e.Bind(card)?.GetType() == type);
    }

    /// <summary>附加魔总个数（主槽算 1 个）。</summary>
    internal static int Count(CardModel? card)
    {
        if (card is null) return 0;
        return (card.Enchantment is null ? 0 : 1) + Peek(card).Count;
    }

    // ───────────────────────── 写 ─────────────────────────

    /// <summary>
    /// 给卡牌追加附魔，数量不限。返回实际挂上的模型；失败返回 null。
    /// 主槽空 → 走本体 CardCmd.Enchant（历史/视觉/事件全兼容）；
    /// 主槽占用 → 同类型叠层，异类型进侧表。
    /// </summary>
    internal static EnchantmentModel? Add(CardModel card, EnchantmentModel enchantment, int amount = 1)
    {
        if (card is null || enchantment is null) return null;
        amount = Math.Max(1, amount);

        try
        {
            if (!CanApplyType(enchantment, card)) return null;

            // ① 主槽空着 —— 交给本体，什么都不用我们管
            if (card.Enchantment is null)
            {
                EnchantmentModel? r = MegaCrit.Sts2.Core.Commands.CardCmd.Enchant(enchantment.ToMutable(), card, amount);
                Packed.Remove(card);
                return r;
            }

            // ② 主槽同类型 —— 本体语义也是直接加层
            if (card.Enchantment.GetType() == enchantment.GetType())
            {
                card.Enchantment.Amount += amount;
                Refresh(card);
                return card.Enchantment;
            }

            // ③ 主槽是别的类型 —— 进侧表
            List<GuExtraEnchant> list = Ensure(card);
            Type t = enchantment.GetType();
            // 按 Id 判同种（比类名可靠：类名可能被模组重名，Id 带类别前缀）
            GuExtraEnchant? same = list.FirstOrDefault(e => e.Id is not null && e.Id.Equals(enchantment.Id));
            if (same is not null)
            {
                same.Amount += amount;
                if (same.Bind(card) is { } inst) inst.Amount = same.Amount;
                Refresh(card);
                Packed.Remove(card);
                return same.Bind(card);
            }

            // ⚠ 同一种附魔只占一个槽位，靠 Amount 累加层数，**绝不重复 Add 同类型条目**。
            //   原因：Hook 补丁是按条目遍历后调 EnchantDamageAdditive，
            //   同类型出现两条会让 Sharp 这类「返回 base.Amount」的附魔算成两份。
            //   本体对主槽的处理也是「同类型直接 Amount +=」。
            list.Add(new GuExtraEnchant { Id = enchantment.Id, Name = t.Name, Amount = amount });

            Refresh(card);
            Packed.Remove(card);
            Log($"[多重附魔] {card.Id} 共 {Count(card)} 个附魔（侧表 {list.Count} 条）");
            return list[^1].Bind(card);
        }
        catch (Exception e)
        {
            Log($"[多重附魔] Add 失败 {card.Id}：{e.GetType().Name} {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// ★R197c：给外部（残炼选池）用的公开判定。
    /// 残炼原先直接用 e.CanEnchant(card) 筛池 ⇒ 一旦这张牌已有附魔，本体那句
    /// 「已有附魔就否决」（EnchantmentModel.cs:296）会让整池被清空，
    /// 于是玩家看到「寻不出一条能淬进的残道」——这正是"一张牌不能多重附魔"的真凶。
    /// 侧表本来就是为绕开这句而造的 ⇒ 筛池必须走这里，不能走本体 CanEnchant。
    /// </summary>
    internal static bool CanApply(EnchantmentModel enchantment, CardModel card)
        => enchantment is not null && card is not null && CanApplyType(enchantment, card);

    /// <summary>
    /// 只判「这个附魔能不能附到这类牌」。绕开 CanEnchant 里「已有附魔就否决」那条
    /// （EnchantmentModel.cs:296），以及 Nimble 之类在 CanEnchant 里追加的卡面条件。
    /// </summary>
    private static bool CanApplyType(EnchantmentModel enchantment, CardModel card)
    {
        try
        {
            if (!enchantment.CanEnchantCardType(card.Type)) return false;
            // 主槽空时 CanEnchant 自身就够（本体语义完整）；主槽占用时不能再问它
            if (card.Enchantment is null) return enchantment.CanEnchant(card);
            return true;
        }
        catch (Exception e)
        {
            Log($"[多重附魔] 可附判定异常，按可附处理：{e.GetType().Name}");
            return true;
        }
    }

    internal static void ClearExtras(CardModel card)
    {
        if (!Table.TryGetValue(card, out List<GuExtraEnchant>? list)) return;
        foreach (GuExtraEnchant e in list) e.Unbind();
        list.Clear();
        Packed.Remove(card);
    }

    /// <summary>重算这张牌的数值。RecalculateValues 内部先 Reset 再算，幂等。</summary>
    internal static void Refresh(CardModel card)
    {
        try
        {
            card.Enchantment?.RecalculateValues();
            foreach (EnchantmentModel e in Extras(card)) e.RecalculateValues();
            card.DynamicVars.RecalculateForUpgradeOrEnchant();
        }
        catch (Exception e)
        {
            Log($"[多重附魔] Refresh 失败 {card.Id}：{e.GetType().Name}");
        }
    }

    // ───────────── 战斗克隆：侧表跟着走 ─────────────

    /// <summary>
    /// 把源牌的额外附魔抄给目标牌。本体 DeepCloneFields 只重建主槽，侧表得我们自己搬。
    /// </summary>
    internal static void CopyTo(CardModel? from, CardModel? to)
    {
        if (from is null || to is null || ReferenceEquals(from, to)) return;
        IReadOnlyList<GuExtraEnchant> src = Peek(from);
        if (src.Count == 0) return;
        try
        {
            List<GuExtraEnchant> dst = Ensure(to);
            foreach (GuExtraEnchant e in dst) e.Unbind();
            dst.Clear();
            foreach (GuExtraEnchant e in src)
            {
                dst.Add(new GuExtraEnchant { Id = e.Id, Name = e.Name, Amount = e.Amount });
            }
            Packed.Remove(to);
            Refresh(to);
        }
        catch (Exception e)
        {
            Log($"[多重附魔] CopyTo 失败 {from.Id}→{to.Id}：{e.GetType().Name}");
        }
    }

    // ───────────── 存档：SerializableCard.Props 通道 ─────────────
    // ⚠ CardModel 本身**没有** Props 属性（只有 ToSerializable 里写进 SerializableCard.Props），
    //   所以运行期侧表就是唯一真相，打包只作为「写档缓存」。

    private static readonly ConditionalWeakTable<CardModel, PackedBox> Packed = new();
    private sealed class PackedBox { public string Value = ""; }

    /// <summary>打包格式：<c>类别.条目:层数|类别.条目:层数</c>（ModelId.ToString 用点连接）。</summary>
    internal static string Pack(CardModel card)
    {
        return string.Join("|", Peek(card)
            .Where(e => e.Id is not null)
            .Select(e => $"{e.Id}:{e.Amount}"));
    }

    /// <summary>写档时取打包串。空表返回 null（补丁就不写这个键）。</summary>
    internal static string? PackedOf(CardModel? card)
    {
        if (card is null) return null;
        string fresh = Pack(card);
        if (fresh.Length == 0) return null;
        Packed.AddOrUpdate(card, new PackedBox { Value = fresh });
        return fresh;
    }

    /// <summary>读档还原。解析不了的条目跳过，绝不抛给本体。</summary>
    internal static void RestorePacked(CardModel? card, string packed)
    {
        if (card is null || string.IsNullOrEmpty(packed)) return;
        try
        {
            List<GuExtraEnchant> into = Ensure(card);
            foreach (GuExtraEnchant e in into) e.Unbind();
            into.Clear();
            foreach (string part in packed.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = part.LastIndexOf(':');
                if (colon <= 0) continue;
                string idText = part[..colon];
                if (!int.TryParse(part[(colon + 1)..], out int amt)) continue;
                ModelId id;
                try { id = ModelId.Deserialize(idText); }
                catch { continue; }  // 附魔模组被卸载等情况，静默跳过
                into.Add(new GuExtraEnchant { Id = id, Name = idText, Amount = Math.Max(1, amt) });
            }
        }
        catch (Exception e)
        {
            Log($"[多重附魔] 解包失败 {card.Id}：{e.GetType().Name}");
        }
    }

    /// <summary>补丁两侧共用的键名。</summary>
    internal static string Key => PropsKey;

    /// <summary>
    /// 战斗结束统一解绑所有侧表附魔实例（保留账本条目本身，数据不丢）。
    /// 目的：实例上攥着 Card 引用，战斗克隆销毁后若不松手，后续任何访问都会撞 AssertMutable。
    /// 下次用到时会按账本重新 Bind，不影响功能。
    /// </summary>
    internal static void UnbindAll()
    {
        int n = 0;
        foreach (KeyValuePair<CardModel, List<GuExtraEnchant>> kv in Table)
        {
            foreach (GuExtraEnchant e in kv.Value)
            {
                e.Unbind();
                n++;
            }
        }
        if (n > 0) Log($"[多重附魔] 战斗结束解绑 {n} 条");
    }
}