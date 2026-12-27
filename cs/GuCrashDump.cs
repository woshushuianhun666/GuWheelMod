#nullable enable
// 进程内崩溃转储（R579 · 2026-12-20）
//
// 对应「综合模组优化」包里的 Sts2CrashCapture.exe —— 那个是独立的原生小工具（MZ 头、非 .NET，
// 内含 MiniDump 字样），靠外部进程在游戏崩溃后抓 dump。
//
// 我们不挂外部进程，直接在模组内做同样的活：
//   挂 AppDomain.UnhandledException（+ TaskScheduler.UnobservedTaskException 只记文本），
//   用 dbghelp.dll 的 MiniDumpWriteDump 把**当前进程**的内存写成一个 .dmp，
//   与 godot.log 同目录（user://logs），旁边再写一份 .txt 存异常全文。
//
// 类型选择：
//   默认 MiniDumpWithDataSegs | WithThreadInfo | WithIndirectlyReferencedMemory（几十 ~ 一两百 MB，够看调用栈与对象）
//   要全量：在 user:// 建空文件 gu_crash_full.txt ⇒ 改用 MiniDumpWithFullMemory（可能几百 MB ~ 1 GB+）
//
// 限制：MiniDumpWriteDump 用的是导出表里的 dbghelp.dll（系统自带），无需管理员权限，
//      也不注册 WER；进程若被强杀（任务管理器结束进程）不会触发。
#nullable enable
#if WORKSHOP_BUILD
// ★R863 工坊合规构建：崩溃转储用 dbghelp.dll / kernel32.dll 的 P/Invoke，
//   属 MegaCrit rule 1「原生代码」禁区，工坊版整块剔除，只留空壳供 ModEntry 调用。
namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuCrashDump
{
    internal static void Install() { }
}
#else
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuCrashDump
{
    private const string Tag = "[崩溃转储] ";
    private const string FullFlagName = "gu_crash_full.txt";

    private const uint MiniDumpNormal = 0x00000000;
    private const uint MiniDumpWithDataSegs = 0x00000001;
    private const uint MiniDumpWithFullMemory = 0x00000002;
    private const uint MiniDumpWithHandleData = 0x00000004;
    private const uint MiniDumpWithIndirectlyReferencedMemory = 0x00000040;
    private const uint MiniDumpWithThreadInfo = 0x00001000;

    [DllImport("dbghelp.dll", SetLastError = true)]
    private static extern bool MiniDumpWriteDump(
        IntPtr hProcess, uint processId, IntPtr hFile, uint dumpType,
        IntPtr exceptionParam, IntPtr userStreamParam, IntPtr callbackParam);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    private static bool _installed;
    private static int _dumping;

    internal static void Install()
    {
        if (_installed) return;
        _installed = true;
        try
        {
            AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
            TaskScheduler.UnobservedTaskException += OnUnobservedTask;
            GD.Print(Tag + "已挂载；崩溃时写 dump 到 " + DumpDir());
        }
        catch (Exception e) { GD.PrintErr(Tag + "挂载失败: " + e.Message); }
    }

    private static string UserDir()
    {
        try { return ProjectSettings.GlobalizePath("user://"); }
        catch { return AppContext.BaseDirectory; }
    }

    private static string DumpDir()
    {
        try
        {
            string dir = Path.Combine(UserDir(), "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch { return AppContext.BaseDirectory; }
    }

    private static void OnUnobservedTask(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        try { GD.PrintErr(Tag + "未观察的任务异常: " + e.Exception); }
        catch { }
    }

    private static void OnUnhandled(object? sender, UnhandledExceptionEventArgs e)
    {
        if (Interlocked.Exchange(ref _dumping, 1) == 1) return;   // 只写一次
        try
        {
            string dir = DumpDir();
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string dmp = Path.Combine(dir, "gu_crash_" + stamp + ".dmp");
            string txt = Path.Combine(dir, "gu_crash_" + stamp + ".txt");

            try
            {
                string exText = (e.ExceptionObject as Exception)?.ToString() ?? "unknown (not an Exception)";
                File.WriteAllText(txt, "IsTerminating=" + e.IsTerminating + "\n\n" + exText);
            }
            catch { }

            uint type = MiniDumpWithDataSegs | MiniDumpWithThreadInfo | MiniDumpWithIndirectlyReferencedMemory;
            try
            {
                if (File.Exists(Path.Combine(UserDir(), FullFlagName)))
                    type = MiniDumpWithFullMemory | MiniDumpWithThreadInfo | MiniDumpWithHandleData;
            }
            catch { }

            using var fs = new FileStream(dmp, System.IO.FileMode.Create, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None);
            bool ok = MiniDumpWriteDump(GetCurrentProcess(), (uint)System.Environment.ProcessId,
                                        fs.SafeFileHandle.DangerousGetHandle(), type,
                                        IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (ok) GD.PrintErr(Tag + "已写 dump: " + dmp);
            else GD.PrintErr(Tag + "写 dump 失败，Win32=" + Marshal.GetLastWin32Error() + "（文本已落 " + txt + "）");
        }
        catch (Exception ex)
        {
            try { GD.PrintErr(Tag + "dump 过程自身异常: " + ex.Message); } catch { }
        }
    }
}
#endif
