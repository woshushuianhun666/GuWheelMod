// ─────────────────────────────────────────────────────────────
//  GuMonsterTally —— 我方怪物总数自检（R675）
//
//  用户口径（2026-12-22）：「我们模组现在怪物有 1000 多个了吧」——
//  这话不能靠人记，必须由程序自己数一遍打出来，而且数「程序集里真实存在的类」，
//  不是数数据表行数（荒兽表曾经 511 行、类也 511 个，但一个都没进池，数表会骗人）。
//  分类只按继承链判断，新增池子只要挂到 GuSeer54MonsterBase 下就自动被统计进来。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuMonsterTally
{
    private static int _done;

    /// <summary>数一遍本程序集内的具体怪物类并打日志（幂等，只打一次）。</summary>
    internal static void Report()
    {
        if (System.Threading.Interlocked.Exchange(ref _done, 1) == 1) return;
        try
        {
            var asm = typeof(GuPersonMonsterBase).Assembly;
            int beast = 0, person = 0, seer54 = 0, zun = 0, other = 0;
            var others = new List<string>();

            // ★容错：程序集里若有个别类型加载失败，GetTypes 会整体抛错 ⇒ 退回「能拿到多少算多少」，
            //   免得一个坏类型让整条统计消失（荒兽池那次「一条常驻都没有」就是被一行 return 吞掉的）。
            Type?[] types;
            try { types = asm.GetTypes(); }
            catch (System.Reflection.ReflectionTypeLoadException ex)
            {
                types = ex.Types;
                GD.PrintErr("[怪物总表] 部分类型加载失败，按可读类型统计：" + ex.LoaderExceptions?.Length);
            }

            foreach (var t in types)
            {
                if (t is null || t.IsAbstract || !typeof(MonsterModel).IsAssignableFrom(t)) continue;
                // ★R734 顺序修正：继承链是 GuZunzheMonsterBase → GuSeer54MonsterBase → (荒兽/人物)，
                //   先判尊者会把「直接挂在 54 修士基类下的 54 只」整族算进尊者（实测打出「54修士 0 + 尊者 64」）。
                //   判定必须由最具体到最宽泛：荒兽 → 人物 → 54修士 → 尊者。
                if (typeof(GuBeastMonsterBase).IsAssignableFrom(t)) beast++;
                else if (typeof(GuPersonMonsterBase).IsAssignableFrom(t)) person++;
                else if (typeof(GuSeer54MonsterBase).IsAssignableFrom(t)) seer54++;
                else if (typeof(GuZunzheMonsterBase).IsAssignableFrom(t)) zun++;
                else { other++; if (others.Count < 8) others.Add(t.Name); }
            }

            int total = beast + person + seer54 + zun + other;
            GD.Print("[怪物总表] 荒兽 " + beast + " + 人物 " + person + " + 54修士 " + seer54
                     + " + 尊者 " + zun + " + 其它 " + other + " = " + total + " 只（本程序集实际存在的怪物类）");
            if (other > 0) GD.Print("[怪物总表] 其它类：" + string.Join("、", others) + (other > others.Count ? " …" : ""));

            int pools = GuBeastData.Normal.Length + GuBeastData.Elite.Length + GuBeastData.Boss.Length
                      + GuPersonData.Normal.Length + GuPersonData.Elite.Length + GuPersonData.Boss.Length;
            // ★R745：「入池」原来只算荒兽+人物 = 986，把修士 54 漏在外面 ——
            //   修士走的是 GuSeer54Registry.EncounterTypes（54 个专版遭遇），确实入池，必须计入总数。
            int seerPool = GuSeer54Registry.EncounterTypes.Length;
            GD.Print("[怪物总表] 池内档位：荒兽 普通" + GuBeastData.Normal.Length + "/精英" + GuBeastData.Elite.Length
                     + "/枭雄" + GuBeastData.Boss.Length + "；人物 普通" + GuPersonData.Normal.Length
                     + "/精英" + GuPersonData.Elite.Length + "/枭雄" + GuPersonData.Boss.Length
                     + "；修士专版遭遇 " + seerPool + " 个；合计入池 " + (pools + seerPool)
                     + " 只（荒兽+人物 " + pools + " + 修士 " + seerPool + "）");

            // ★R763：三个池子的**生效开关**必须开机就打出来。以前只有荒兽池有开关，人物/修士只有
            //   文件旗标；现在三池同键（gu_beast_pool / gu_person_pool / gu_seer54_pool），
            //   但玩家改了设置页之后「到底哪几个池是开的」在日志里查不到 ⇒ 排障时只能猜。
            try
            {
                GD.Print("[怪物总表] 池开关：荒兽=" + (GuModSettings.GuBeastPoolEnabled ? "开" : "关")
                         + " 人物=" + (GuModSettings.GuPersonPoolEnabled ? "开" : "关")
                         + " 修士54=" + (GuModSettings.GuSeer54PoolEnabled ? "开" : "关")
                         + "（设置页 / 配置台同键，改完下一次进幕生效）");
            }
            catch (Exception e) { GD.PrintErr("[怪物总表] 读池开关失败：" + e.Message); }
        }
        catch (Exception e) { GD.PrintErr("[怪物总表] 统计失败：" + e.GetType().Name + " " + e.Message); }
    }
}