// ── 进阶上限保活：不让读档校验把 30 夹回 10 ──
// 轮次：R1201（2026-12-29）
//
// 日志实证（17:5x godot.log L9622-9631）：
//   [WARN] Progress parse: ValidationError { Path = CharStats.[27], Message = MaxAscension (30) exceeds allowed (10), clamping }
// 根因：本体 ProgressState.ClampCharacterStatsFields(CharacterStats, DeserializationContext)
//       写死 10 上限，读档时把存档里的 30/30/30 全夹成 10 → 大厅与继续游戏卡片都显示「进阶 10」。
// 做法：Prefix 先存三个字段原值，Postfix 再把 >10 的值写回去。
//       只放宽这三个字段，不动其它字段的合法性校验，也不改升阶解锁逻辑。
#nullable enable
using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Saves;

namespace GuWheelMod;

[HarmonyPatch(typeof(ProgressState), "ClampCharacterStatsFields")]
internal static class GuAscKeepClampPatch
{
    private static void Prefix(CharacterStats stats, ref int[] __state)
    {
        __state = new[] { stats.MaxAscension, stats.HighestAscensionWon, stats.PreferredAscension };
    }

    private static void Postfix(CharacterStats stats, int[] __state)
    {
        try
        {
            if (__state is null || __state.Length < 3) return;
            bool changed = false;
            if (__state[0] > stats.MaxAscension) { stats.MaxAscension = __state[0]; changed = true; }
            if (__state[1] > stats.HighestAscensionWon) { stats.HighestAscensionWon = __state[1]; changed = true; }
            if (__state[2] > stats.PreferredAscension) { stats.PreferredAscension = __state[2]; changed = true; }
            if (changed)
            {
                Log.Info("[蛊界·进阶] 读档校验已放过原生 10 上限：Max=" + stats.MaxAscension
                         + " / HighestWon=" + stats.HighestAscensionWon
                         + " / Preferred=" + stats.PreferredAscension, 2);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[蛊界·进阶] 还原上限失败: " + ex.Message, 2);
        }
    }
}
