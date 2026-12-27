// 覆盖生成版 StarCapPatch：真元上限不再固定 1000，而是跟随开局转盘抽到的「资质」。
// 资质成数见 GuWheelData.AptFraction（十绝体十成=1000 … 丁等两至三成≈250，未开窍保底 100）。
// 没走过转盘 / 数据丢失时 StarCapNow() 回落 1000，不惩罚玩家。
#nullable enable
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(PlayerCmd), nameof(PlayerCmd.GainStars))]
public static class GuMasterForgeStarCapPatch
{
    /// <summary>前缀：把增量夹到「还能装多少」。返回 true = 照常跑原方法（只改 ref 参数）。</summary>
    public static bool Prefix(Player player, ref decimal amount)
    {
        if (amount <= 0m) return true;
        if (player?.Creature is null) return true;
        // ★2026-12-16 第193轮：原用 IsWuji，但"没放配置文件＝全员"，于是**所有角色**的星辉
        // 都被本补丁夹上限、到顶后增量被改成 0 ⇒ 其他角色的「获得星辉」卡牌全部失效。
        // 换成 UsesGuEconomy：只有真正携带蛊界经济遗物（元石/仙元石/真元计数条）的角色才钳制。
        if (!GuWheelChars.UsesGuEconomy(player)) return true;  // 其余角色：本体星辉资源完全归还，一律不动

        // 基础上限来自开局转盘的资质（未转盘 = 1000）
        int cap = GuWheelState.StarCapNow();
        if (cap <= 0) cap = 1000;   // 兜底：配置异常时退回满上限（生成版常量类命名空间随存档变，不能编译期引用）

        // 运行时加成：那个隐藏状态的层数（「增加额外资源量上限值」效果涨的就是它）。
        // 生成类名随配置存档变化，用反射按类名后缀找（GuWheelChars.ForgeCapBonus）。
        cap += GuWheelChars.ForgeCapBonus(player.Creature);

        int room = cap - player.PlayerCombatState.Stars;
        if (room <= 0) { amount = 0m; return true; }     // 已经到顶：一点都别加
        if (amount <= (decimal)room) return true;         // 装得下：原样放行，不动任何数
        amount = (decimal)room;
        return true;
    }
}
