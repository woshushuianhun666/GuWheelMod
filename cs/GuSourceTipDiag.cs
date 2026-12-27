// ─────────────────────────────────────────────────────────────
//  GuSourceTipDiag —— 「来自哪个Mod？赛尔号 (seer)」这行的开关自检（R772）
//
//  用户诉求（2026-12-24）：道痕改造 Power 的 tooltip 上那两行
//  「来自哪个Mod？ / 赛尔号 (seer)」玩家无论如何都不该看到。
//  这行不是我们画的字，是 RitsuLib 的 ContentSourceHoverTipFactory 按内容归属自动追加上去的；
//  它受 RitsuLib 自己的设置项 `mod_source_hover_tips_enabled` 控制。
//  所以处置是**改设置**而不是改代码：把该键置 false，全局不再追加来源行。
//
//  这个类只做一件事：启动时把这个键的**实际生效值**打到日志里。
//  免得下次又只能靠「截图里没看见」来推断开关到底有没有吃到。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;

namespace GuWheelMod;

internal static class GuSourceTipDiag
{
    private const string ModId = "com.ritsukage.sts2-RitsuLib";
    private const string Key = "mod_source_hover_tips_enabled";

    internal static void LogEffective(string tag)
    {
        try
        {
            string? path = FindSettings();
            if (path == null)
            {
                Log.Warn("[来源标签] 找不到 RitsuLib 的 settings.json，无法核对「" + Key + "」");
                return;
            }
            string text = File.ReadAllText(path);
            bool? v = ReadBool(text);
            if (v == null)
            {
                Log.Warn("[来源标签] " + Key + " 未写入（用框架默认值）⇒ 来源行是否显示取决于框架默认；"
                         + "想彻底不显示，请在该文件里显式写 \"false\"。文件=" + path);
                return;
            }
            Log.Info("[来源标签] RitsuLib " + Key + " = " + (v.Value ? "true（会显示「赛尔号 (seer)」）" : "false（来源行已隐藏）")
                     + "｜来源=" + (tag ?? "启动") + "｜文件=" + path);
        }
        catch (Exception ex)
        {
            Log.Warn("[来源标签] 核对开关失败: " + ex.Message);
        }
    }

    private static string? FindSettings()
    {
        // mod_data 在 %APPDATA%\SlayTheSpire2\steam\<steamid>\mod_data\<modid>\settings.json
        string root = Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
            "SlayTheSpire2", "steam");
        if (!Directory.Exists(root)) return null;

        var stack = new Stack<string>();
        stack.Push(root);
        int guard = 0;
        while (stack.Count > 0 && guard++ < 2000)
        {
            string cur = stack.Pop();
            string direct = Path.Combine(cur, "mod_data", ModId, "settings.json");
            if (File.Exists(direct)) return direct;
            try
            {
                foreach (var d in Directory.GetDirectories(cur)) stack.Push(d);
            }
            catch { /* 权限不足的目录直接跳过 */ }
        }
        return null;
    }

    /// <summary>从扁平 JSON 里抠出该键的布尔值；只认 "false"/"true"，找不到返回 null。</summary>
    private static bool? ReadBool(string json)
    {
        int i = json.IndexOf("\"" + Key + "\"", StringComparison.Ordinal);
        if (i < 0) return null;
        int colon = json.IndexOf(':', i);
        if (colon < 0) return null;
        string rest = json.Substring(colon + 1, Math.Min(24, json.Length - colon - 1)).TrimStart();
        if (rest.StartsWith("true", StringComparison.OrdinalIgnoreCase)) return true;
        if (rest.StartsWith("false", StringComparison.OrdinalIgnoreCase)) return false;
        return null;
    }
}
