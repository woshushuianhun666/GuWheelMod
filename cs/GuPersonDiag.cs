// ─────────────────────────────────────────────────────────────
//  GuPersonDiag —— 人物池开机自检（R673）
//
//  为什么要有它：荒兽池那批坑里最致命的一条是「写出来的东西没人验证」——
//  常驻 0 条、修为写死、道痕按玩家转数，全靠读代码猜。这里在游戏启动、
//  模型第一次装载时把关键口径打一行日志，玩家（和后续接手的人）一眼能看出对没对：
//    · 到底注册了多少只、档位分布
//    · 常驻池有几条、派发规则是什么、抽 3 只出来看实际包内容
//    · 道痕档位（按怪物自己的转数），以及血气/荆棘的换算
//  ★ 只在 Boot() 第一次调用时打印一次，不影响性能。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Threading;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuPersonDiag
{
    private static int _booted;

    internal static void Boot()
    {
        if (Interlocked.Exchange(ref _booted, 1) == 1) return;
        try
        {
            var types = GuPersonRegistry.MonsterTypes;
            GD.Print("[人物池] 注册 共 " + types.Length + " 只（普通 " + GuPersonData.Normal.Length
                     + " / 精英 " + GuPersonData.Elite.Length + " / 枭雄 " + GuPersonData.Boss.Length
                     + "）；修为 " + GuPersonData.RankMin + "~" + GuPersonData.RankMax
                     + " 转（Fnv1a(类名|本局种子)，同局稳定、换局即变）");

            int pool = GuBeastPassive.Pool.Length;
            GD.Print("[人物池] 常驻池 " + pool + " 条（我方常驻总表，已剔本体通用件）；"
                     + "派发 = 修为≥7 抽 2 条 / 6 转抽 1 条，按 Fnv1a(类名|转数) 稳定，不查类名表");

            // 抽样 3 只（取榜单前 3：Entry 与类名一一对应，Rw_xxxx）
            for (int i = 0; i < types.Length && i < 3; i++)
            {
                string cls = types[i].Name;
                var rec = GuPersonData.Get(cls);
                var pack = GuPersonPassive.PackFor(cls, 7);
                GD.Print("[人物池] 抽样 " + cls + "《" + (rec?.Name ?? "?") + "》"
                         + (rec is null ? "" : (rec.Tier + " 档 皮肤=" + (rec.Skin.Length > 0 ? rec.Skin : "骨骼回退")))
                         + " 常驻=" + (pack is null || pack.Count == 0 ? "无" : string.Join(",", pack)));
            }

            GD.Print("[人物池] 道痕档位（按自身转数结算，不吃玩家转数±1）："
                     + "6转 500~8250 / 7转 9000~31750 / 8转 36000~405000"
                     + " ⇒ 道痕·血气 额外生命 = 道痕/2，荆棘 = 道痕/100，攻击段数 = 2^(道痕/1000) 封顶 10 段");
            GD.Print("[人物池] 注入范围：蛊界幕第 2 幕起（GuTemplateAct 且非 GuAct1Wangu）；原版幕不注入");
        }
        catch (Exception e) { GD.PrintErr("[人物池] 自检失败：" + e.Message); }

        // ★R675：再数一遍「我方怪物总数」（荒兽+人物+修士+尊者+其它），用户口径要能一眼看到 1000+
        try { GuMonsterTally.Report(); } catch { }
    }
}