// R626 阶段B · 能力牌遗物统一分派 Hook（开战 BeforeCombatStart）。
//
// 【开关】整批读 GuAbilityRelicCatalog.Enabled（= GuModSettings.power_relics_enabled，默认关）；
//   关闭时直接返回，不持有判定、不分派。
// 【分派】遍历玩家遗物中所有 GuAbilityRelic 实例，逐件调 ApplyEffect；每件独立 try/catch。
// 【阶段B 现状】目录条目尚未绑定 RelicType、暂无落地子类，遍历结果为空；框架就位，阶段C 填类即生效。
// 【口径】与 GuSeerRelicHooks 同型：只认本地玩家，Hook Postfix，单件失败不连坐。
#nullable enable
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Runs;

namespace GuZhenRenWujiGuzhenrenChar;

[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
internal static class GuAbilityRelicCombatStartPatch
{
    [HarmonyPostfix]
    private static void AfterStart(IRunState runState, ICombatState? combatState)
        => _ = RunAsync(runState, combatState);

    private static async Task RunAsync(IRunState runState, ICombatState? combatState)
    {
        try
        {
            if (!GuAbilityRelicCatalog.Enabled) return;
            var me = runState is null ? null : LocalContext.GetMe(runState);
            if (me?.Relics is null || combatState is null) return;

            var ctx = new ThrowingPlayerChoiceContext();
            foreach (var relic in me.Relics.OfType<GuAbilityRelic>())
            {
                try
                {
                    await relic.ApplyEffect(ctx, me);
                }
                catch (Exception e)
                {
                    GD.PrintErr("[能力牌遗物] " + relic.AbilityEntry + " 开战效果失败: " + e.Message);
                }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[能力牌遗物] 开战分派失败: " + e.Message);
        }
    }
}
