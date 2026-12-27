// ★2026-12-16 第194轮（用户：「召唤出来的单位你按照怪物来算就可以了，召唤出来的怪物什么BUFF他们就有什么BUFF」）
//
// 背景（反编译核实，_rev_vanilla_r172/MegaCrit.Sts2.Core.Entities.Creatures/Creature.cs）：
//   :165  public bool IsMonster => Monster != null;
//   :199  public bool IsPet     => PetOwner != null;
// 我方「前有古人」召唤体（GuGurenPet）经 PlayerCmd.AddPet 入场 ⇒ 它**同时**满足
//   IsMonster == true（它本身就是 MonsterModel）与 IsPet == true（有宠物主人）。
// 而历史上所有「给怪物挂 BUFF」的入口都写死了 `|| c.IsPet` 做排除（当时是为了让
// 其它模组的宠物不要乱吃怪物增益），结果把古人自己挡在了外面 ⇒ 玩家点了半天，
// 召唤体一个BUFF都没有。
//
// 本文件把「这个宠物是不是我方自己造的古人」收敛成一个判据，供各入口放行。
//
// ⚠ 有意**不放行**的三类，它们不是"怪物身上的BUFF"，而是打在敌方身上的负面/惩罚机制，
//   给玩家侧的古人加上去会直接害玩家：
//     · GuDaAi / GuDaAiBook      —— 「大爱」全场压制（对敌方加压，且已有"同侧不加压"判定）
//     · GuMonsterAbilityPatch    —— 「荒瘟加成」随机怪物能力（从 HittableEnemies 抽，敌方专属）
//     · GuBenchBoost.ScaleHp     —— 「备置」抬怪血（注释原文"召唤物不强化"，抬的是敌人）
//   同理 GuXianTaiKillPatch（仙胎蛊：击杀怪物给奖励）也**不放行**——那是"杀怪掉落"，
//   不是怪物身上的BUFF，放行会让玩家杀自己的召唤体刷奖励。
#nullable enable
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuGurenRules
{
    /// <summary>
    /// 这只单位是不是「前有古人」造出来的那批身体（宠物壳）。
    /// 判据取 Monster 类型而不是 PetOwner：宠物通道哪天换掉也不影响这里的判定。
    /// </summary>
    internal static bool IsGurenBody(Creature? c)
    {
        try { return c?.Monster is GuGurenPet; }
        catch { return false; }
    }

    /// <summary>
    /// 「不该被 IsPet 排除掉」——用于把守卫从 <c>c.IsPet</c> 改成 <c>c.IsPet &amp;&amp; !IsGurenBody(c)</c>。
    /// 普通宠物（其它模组的召唤物）仍按原样排除，只有古人放行。
    /// </summary>
    internal static bool NotExcludedPet(Creature? c)
    {
        try { return c is not { IsPet: true } || IsGurenBody(c); }
        catch { return true; }
    }

    /// <summary>
    /// ★★2026-12-17 第198轮（用户：「召唤出来的尊者怪物为什么没有尊者的所有 BUFF 和九转修为」）：
    /// 「按尊者算」的口径 —— 本体是尊者，<strong>或者</strong>古人壳本次扮演的就是尊者。
    /// <para/>
    /// 原先全库的尊者判据都只认类型（<c>c.Monster is GuZunzheMonsterBase</c>），
    /// 而召唤体的 Monster 恒为 <see cref="GuGurenPet"/>（只换 <c>GuLookEntry</c> 字符串、不换类型），
    /// 所以它永远落进「普通怪」分支 ⇒ 九转与尊者道痕区间全部拿不到。
    /// 实机日志：<c>[蛊界修为] 怪物 GU_GUREN_PET → 1 转（玩家 1 转）</c>、
    /// <c>[蛊界怪物] GU_GUREN_PET 修为 1 转 / 道痕 100</c>（尊者应为 9 转 / 500000~999999999）。
    /// <para/>
    /// ⚠ 本判据<strong>只用于「长在怪物身上的数值增益」</strong>（修为转数、道痕区间、四属性、
    /// 尊者登场被动、不伤害玩家的守护）。凡「作用对象是攻击者/玩家」的机制一律不走这里，
    /// 见 <see cref="CarriesZunzheHarmfulEffects"/>。
    /// </summary>
    internal static bool LooksLikeZunzhe(Creature? c)
    {
        try
        {
            if (c is null) return false;
            if (c.Monster is GuZunzheMonsterBase gr) return gr.IsZunzhe;
            return c.Monster is GuGurenPet shell && shell.LookIsZunzhe;
        }
        catch { return false; }
    }

    /// <summary>
    /// ★第198轮安全闸：这只单位是不是「玩家侧的古人壳」——它身上凡是<strong>会打到玩家</strong>
    /// 的机制必须免掉。不是古人壳（真怪物、别人的宠物）返回 false，即照常挂。
    /// <para/>
    /// 必须免掉的两项及其理由（都是"尊者全套 BUFF"里的东西，但作用对象是攻击者/玩家）：
    /// <para/>
    /// ① <strong>荆棘</strong>（<c>GuMonsterDaoHen.Thorns(daoHen) = daoHen / 100</c>，GuMonsterDaoHen.cs:302）
    /// 　 普通怪道痕 100 ⇒ 荆棘 1（日志实证）。但召唤体按尊者算后道痕 500000~999999999
    /// 　 ⇒ <strong>荆棘 5000 ~ 999 万</strong>。它挂在玩家自己的召唤体身上，
    /// 　 玩家任何 AOE／随机目标牌碰它一下，就把自己反伤秒杀。
    /// <para/>
    /// ② <strong>同生共死</strong>（<c>GuTongShengPower</c>）
    /// 　 机制是"怪物受伤→涨等量上限+回血，涨过 2^95 封顶后<strong>溢出按等量反噬玩家</strong>"
    /// 　 （GuTongShengPower.cs:156-221 注释与 <c>DamagePlayersAsync</c>）。
    /// 　 挂在自己召唤体上 = 敌人每打它一下，血就从玩家身上扣。
    /// <para/>
    /// 同理<strong>常驻守护</strong> <c>GuZunzheEternalGuardPower</c> 也不给召唤体挂：
    /// 它的 <c>Strike</c>（GuZunzheEternalGuard.cs:360-366）在
    /// 「施加者是玩家 且 来源是实体卡」时会 <c>KillOffenderAsync</c> 直接击杀施加者
    /// ⇒ 玩家打牌打自己的召唤体就暴毙。故召唤体只拿守护里不伤人的四项
    /// （无实体 / 人工制品 / 硬化外壳 / 难以杀灭），见 <c>GuZunzheGuardRefill.EnsureGurenSubsetAsync</c>。
    /// </summary>
    internal static bool CarriesZunzheHarmfulEffects(Creature? c) => IsGurenBody(c);
}
