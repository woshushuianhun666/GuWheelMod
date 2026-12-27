#nullable enable
// 食用怪物（R531 · 2026-12-20）
//
// 用户口径（对照创意工坊「尖塔乐事·怪物烹饪」SpireDelight）：
//   「我们是食用怪物加 250 道痕，获得一个随机遗物，可重复获取遗物。」
//
// 落点：战斗结束时，把本场**已死亡的敌人**逐只「食用」——
//   每只 → 食道道痕 +250 → 随机给 1 个遗物（不查重，可重复拿）。
//
// 开关：默认开。若要关，在 user:// 下建一个空文件 `gu_eat_monster_off.txt` 即可（下次战斗生效）。
//
// 设计取舍：
//   · 只对本模组角色（GuWheelChars.IsWuji）生效，不污染别的角色的战斗结算。
//   · 随机遗物从 ModelDb.AllAbstractModelSubtypes 里筛 RelicModel 子类，
//     排除 Mock/Test/Deprecated 与本模组自己的遗物（成尊链/仙窍链重复给会破进程）。
//   · 遗物取 canonical → ToMutable() 再 Obtain（canonical 直接给必抛 CanonicalModelException，R530 踩过）。
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatEnd))]
public static class GuEatMonsterPatch
{
    internal const int DaoHenPerCorpse = 250;
    internal const string OffFileName = "gu_eat_monster_off.txt";
    private const string Tag = "[食用怪物] ";

    // ★幂等闸（R573）：AfterCombatEnd 万一被调两次（房间重载/多人补发），不能给双份。
    private static ICombatState? _lastHandled;

    [HarmonyPostfix]
    public static void AfterCombatEnd(ICombatState? combatState)
    {
        try { _ = EatAsync(combatState); }
        catch (Exception e) { GD.PrintErr(Tag + "入口异常: " + e.Message); }
    }

    private static bool DisabledByFile()
    {
        try { return Godot.FileAccess.FileExists("user://" + OffFileName); }
        catch { return false; }
    }

    private static async Task EatAsync(ICombatState? cs)
    {
        try
        {
            if (cs is null) return;
            if (ReferenceEquals(cs, _lastHandled)) return;      // 同一场战斗只结算一次
            _lastHandled = cs;
            if (DisabledByFile()) { GD.Print(Tag + "已关闭（user://" + OffFileName + " 存在）"); return; }

            Player? me = LocalContext.GetMe(cs);
            if (me is null || !GuWheelChars.IsWuji(me)) return;
            if (me.Creature is null || !me.Creature.IsAlive) return;   // 自己死了不算吃

            var corpses = new List<Creature>();
            try
            {
                foreach (var c in cs.Enemies)
                {
                    if (c is null) continue;
                    if (c.Monster is null) continue;      // 只吃真怪物（召唤体也是怪物，照吃）
                    if (c.IsAlive) continue;
                    corpses.Add(c);
                }
            }
            catch (Exception e) { GD.PrintErr(Tag + "枚举尸体失败: " + e.Message); return; }

            if (corpses.Count == 0) return;

            GD.Print(Tag + "本场可食用尸体 " + corpses.Count + " 只");

            foreach (var c in corpses)
            {
                string whom = c.Monster?.Id?.Entry ?? c.Name ?? "?";
                try
                {
                    GuDaoHen.Add("食道", DaoHenPerCorpse);
                    GD.Print(Tag + "食用 " + whom + " → 食道道痕 +" + DaoHenPerCorpse
                             + "（当前合计 " + GuDaoHen.Total + "，食道 " + GuDaoHen.Of("食道") + "）");
                }
                catch (Exception e) { GD.PrintErr(Tag + "道痕结算失败: " + e.Message); }

                try
                {
                    var relic = PickRandomRelic(me);
                    if (relic is null) { GD.PrintErr(Tag + "没有可发放的遗物"); continue; }
                    await RelicCmd.Obtain(relic, me);
                    GD.Print(Tag + "遗物到手：" + (relic.Id?.Entry ?? relic.GetType().Name));
                }
                catch (Exception e) { GD.PrintErr(Tag + "遗物发放失败: " + e.Message); }
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + "结算异常: " + e); }
    }

    private static List<Type>? _poolCache;

    /// <summary>随机一个可获得遗物（可重复，不做持有查重）。</summary>
    /// <remarks>
    /// ★R573 定界：只从本体 <c>SharedRelicPool</c>（全角色通用池）里挑。
    ///   Ironclad/Silent/Defect/Necrobinder/Regent 的专属池给了会串角色效果，
    ///   Event/Fallback/Deprecated 池本身不是奖励品。
    ///   并过一遍 <c>RelicModel.IsAllowed(IRunState)</c>（模式/幕位限制）。
    /// </remarks>
    private static RelicModel? PickRandomRelic(Player? me)
    {
        _poolCache ??= BuildPool();
        if (_poolCache.Count == 0) return null;

        var state = me?.RunState;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            Type t = _poolCache[Random.Shared.Next(_poolCache.Count)];
            try
            {
                RelicModel? c = ModelDb.GetByIdOrNull<RelicModel>(ModelDb.GetId(t));
                if (c is null) continue;
                if (state is not null && !c.IsAllowed(state)) continue;
                return c.ToMutable();     // ★必须 ToMutable
            }
            catch (Exception e) { GD.PrintErr(Tag + "取遗物 " + t.Name + " 失败: " + e.Message); }
        }
        return null;
    }

    private static List<Type> BuildPool()
    {
        var list = new List<Type>();
        string selfNs = typeof(GuDaoHen).Namespace ?? "";
        try
        {
            foreach (Type t in ModelDb.AllAbstractModelSubtypes)
            {
                if (t is null || !t.IsSubclassOf(typeof(RelicModel)) || t.IsAbstract) continue;
                string n = t.Name;
                if (n.Contains("Mock", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("Test", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("Deprecated", StringComparison.OrdinalIgnoreCase)) continue;
                if ((t.Namespace ?? "") == selfNs) continue;      // 本模组自有遗物不参与
                try
                {
                    RelicModel? c = ModelDb.GetByIdOrNull<RelicModel>(ModelDb.GetId(t));
                    if (c is null) continue;
                    if (c.Pool.GetType().Name != "SharedRelicPool") continue;
                    list.Add(t);
                }
                catch { /* 不属于任何池的遗物：Pool 属性会抛，直接跳过 */ }
            }
        }
        catch (Exception e) { GD.PrintErr(Tag + "枚举遗物失败: " + e.Message); }
        GD.Print(Tag + "遗物候选池 " + list.Count + " 件（仅通用池）");
        return list;
    }
}
