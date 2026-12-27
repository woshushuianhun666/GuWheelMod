using System;
using Godot;

namespace GuWheelMod;

/// <summary>
/// ★R948 · 跨会话 JIT 档案（复刻「更流畅的杀戮尖塔2」的 smoother-jit-v1.cache 思路）
///
/// 原理：System.Runtime.ProfileOptimization 让 .NET 把「这次 JIT 了哪些方法」记到磁盘，
/// 下次启动读回来，改由后台线程并行预编译 —— 多核机器上能明显削掉启动期的串行 JIT。
/// 对本游戏尤其有用：开局有那么几十秒全耗在给一堆 mod 的方法做 JIT / detour 编译上。
///
/// 纪律：
///  - 只在本模组初始化早期调用一次；
///  - 档案目录放在 user://（%APPDATA%\Godot\app_userdata\Slay the Spire 2\），
///    文件名带版本号，日后换档案名即可失效重学；
///  - 任何异常一律吞掉，绝不影响启动；
///  - user://gu_perf_off.txt 存在（性能诊断全关）时不动。
/// </summary>
internal static class GuJitProfile
{
    private const string ProfileName = "guwheel-jit-v1";
    private static int _installed;

    internal static void Install()
    {
        if (_installed != 0) return;
        _installed = 1;
        try
        {
            if (FileAccess.FileExists("user://gu_perf_off.txt"))
            {
                GD.Print("[JIT档案] 检测到 gu_perf_off.txt，跳过跨会话 JIT 档案");
                return;
            }

            string dir = ProjectSettings.GlobalizePath("user://");
            if (string.IsNullOrEmpty(dir)) return;
            global::System.IO.Directory.CreateDirectory(dir);

            // 先取消（避免重复 Start 抛异常），再开新档案
            try { System.Runtime.ProfileOptimization.SetProfileRoot(dir); } catch { }
            System.Runtime.ProfileOptimization.StartProfile(ProfileName);
            GD.Print("[JIT档案] 已启用跨会话 JIT 档案 dir=" + dir + " 档案=" + ProfileName);
        }
        catch (Exception e)
        {
            try { GD.Print("[JIT档案] 启用失败（忽略）：" + e.GetType().Name + " " + e.Message); } catch { }
        }
    }
}
