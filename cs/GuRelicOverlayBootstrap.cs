// 本体叠加链旁路挂载（R472）。
//
// 叠加框架的 Hook 接线层是 GuOverlay*Patch 系列（带 [HarmonyPatch] 特性），它们不在
// ModEntry 的 Group1/Group2 白名单内，扫描器会静默跳过（skipped++），导致 Hook 从未注册、
// 战斗内 RunAsync/EnsureCopy 从不被调用、本体副本从不克隆。
//
// 本 Bootstrap 遍历执行程序集内「名字以 GuOverlay 开头且带 HarmonyPatch 特性」的类，
// 逐个主动 CreateClassProcessor.Patch()；每类独立 try/catch，一条挂不上不连坐其余。
// 扫描器对白名单外类本就 skip，本挂载是唯一接入点，不会重复打补丁。
#nullable enable

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>叠加链 Hook 接线层旁路挂载引导。</summary>
internal static class GuRelicOverlayBootstrap
{
    /// <summary>挂载全部 GuOverlay*Patch；返回成功/失败计数。</summary>
    internal static void Attach(HarmonyLib.Harmony harmony)
    {
        int ok = 0, fail = 0;
        var failed = new List<string>();
        try
        {
            var asm = System.Reflection.Assembly.GetExecutingAssembly();
            foreach (var t in asm.GetTypes())
            {
                if (!t.Name.StartsWith("GuOverlay", StringComparison.Ordinal)) continue;
                if (t.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), true).Length == 0) continue;
                try
                {
                    harmony.CreateClassProcessor(t).Patch();
                    ok++;
                }
                catch (Exception ex)
                {
                    fail++;
                    failed.Add(t.Name + ": " + ex.Message);
                    GuRelicOverlay.Log("叠加链补丁挂载失败 " + t.Name + ": " + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            GuRelicOverlay.Log("叠加链旁路挂载遍历异常: " + ex.Message);
        }

        GD.Print($"[本体叠加] 叠加链旁路挂载完成：成功 {ok} / 失败 {fail}");
        if (failed.Count > 0)
            GD.PrintErr("[本体叠加] 挂载失败明细: " + string.Join(" | ", failed));
    }
}
