#nullable enable
// 十尊者「召唤怪物」共用入口（第 26 轮）。
//
// 用户要求：尊者要连同对应赛尔号怪物的**召唤机制**一起复刻。
// 赛尔号原怪里带召唤的共三处，写法完全一致（源码位置）：
//   SeerMingqiGesitasiMonster.cs:2339  冥契·格斯塔丝 → 随机召 马尔斯/不灭艾恩斯/圣光斯嘉丽/不羁·弗里德
//   SeerMotalianMonster.cs:2386        莫塔里安       → 从 SinnerPool 随机召一个罪人
//   SeerSoulsonMonster.cs:2483         索伦森         → 从 SummonableMonsterTypes 随机召一个
//
// ★官方召唤四步（三处一字不差，照抄）：
//   1) 只在战斗中、且 combatState.Encounter 非空时召
//   2) slot = Encounter.GetNextSlot(combatState)  ← 让遭遇战分配空槽
//      **slot 为空就不召**（怪已经占满槽位），这是本体的硬约束，不要自己造槽
//   3) 怪物 = ModelDb.Monster<T>().ToMutable()   ← 必须 ToMutable，规范实例会被 AssertMutable 拒
//   4) await CreatureCmd.Add(怪物, combatState, 召唤者.Creature.Side, slot)
//
// ⚠ 不要用 PlayerCmd.AddPet：那是召到**玩家方**当宠物（古人那条链用的就是它），
//   敌方召唤必须用 CreatureCmd.Add + CombatSide 跟随召唤者，阵营才对。
using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuZunzheSummon
{
    /// <summary>
    /// 给召唤者召一只同阵营小怪。槽位满 / 不在战斗 / 出错时返回 null，绝不抛。
    /// </summary>
    /// <param name="summoner">召唤者（尊者自己）</param>
    /// <param name="hpPercent">召唤物血量按上限的百分比，&lt;=0 表示不缩放</param>
    internal static async Task<Creature?> SpawnAsync<T>(MonsterModel summoner, int hpPercent = 0)
        where T : MonsterModel
    {
        try
        {
            ICombatState? cs = summoner?.Creature?.CombatState;
            if (summoner is null || cs is null) return null;
            if (cs.Encounter is null) return null;

            MonsterModel proto = ModelDb.Monster<T>().ToMutable();
            Creature? ally = null;

            // ★2026-12-14 第38轮：站位不再指望槽位（用户实测「召唤怪物位置都重叠了」）。
            //   根因（与第68轮天道分裂同一坑，代码实证）：
            //   · 本体 NCombatRoom.AddCreature:555 只在 SlotName != null 时才按 Marker2D 落位，
            //     为 null 则节点停在 _enemyContainer 原点 ⇒ 几只召唤物全叠在一处；
            //   · 本模组尊者遭遇战是单怪一击式，Encounter.GetNextSlot(:241) 无空槽时返回 string.Empty；
            //   · 也不能硬塞假槽名：EncounterSlots == null 时本体 :559 直接 throw。
            //   ⇒ 照第68轮已验证的做法（GuTianDao.SplitAsync:485-492，与银狼同源）：
            //     CreateCreature 先建对象 → 登记期望站位 → CreatureCmd.Add(单参) 入场
            //     → GuSplitAddCreaturePatch 的 Postfix 里做避让落位。
            string slot = string.Empty;
            Vector2 summonerPos = Vector2.Zero;
            bool hasPos = false;
            try
            {
                var sNode = summoner.Creature.GetCreatureNode();
                if (sNode is not null) { summonerPos = sNode.GlobalPosition; hasPos = true; }
            }
            catch { }

            try
            {
                ally = cs.CreateCreature(proto, summoner.Creature.Side, null);
                if (ally is not null)
                {
                    GuSplitPlacement.Register(ally, summonerPos, hasPos, 1);
                    // ★单参重载 CreatureCmd.Add(Creature) 返回 void（CS0815），入场实体就是上面这个对象。
                    await CreatureCmd.Add(ally);
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[蛊界尊者] 召唤直接入场失败，改走槽位兜底: " + e.Message);
                ally = null;
            }

            // 兜底：极端情况造不出对象时，退回本体四参入口（站位可能重叠，但保证不会召不出来）
            if (ally is null)
            {
                slot = cs.Encounter.GetNextSlot(cs) ?? string.Empty;
                if (!string.IsNullOrEmpty(slot))
                    ally = await CreatureCmd.Add(proto, cs, summoner.Creature.Side, slot);
                if (ally is null)
                    ally = await CreatureCmd.Add(proto, cs, summoner.Creature.Side, null);
            }

            if (ally is null) return null;

            if (hpPercent > 0)
            {
                int max = ally.MaxHp * hpPercent / 100;
                if (max > 0 && max != ally.MaxHp)
                {
                    await CreatureCmd.SetMaxHp(ally, max);
                    await CreatureCmd.SetCurrentHp(ally, max);
                }
            }

            GD.Print("[蛊界尊者] " + summoner.GetType().Name + " 召唤 " + typeof(T).Name
                + "（槽 " + (string.IsNullOrEmpty(slot) ? "自动" : slot) + "，HP " + ally.MaxHp + "）");
            return ally;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界尊者] 召唤 " + typeof(T).Name + " 失败: " + e.Message);
            return null;
        }
    }

    /// <summary>该场战斗里是否已有同类召唤物（存活）。用来防止同一只被反复召唤、堆积满屏。</summary>
    internal static bool AlreadySummoned<T>(MonsterModel summoner) where T : MonsterModel
    {
        try
        {
            ICombatState? cs = summoner?.Creature?.CombatState;
            if (cs is null) return false;
            foreach (Creature c in cs.Enemies)
            {
                if (c.IsAlive && c.Monster is T) return true;
            }
            return false;
        }
        catch { return false; }
    }
}