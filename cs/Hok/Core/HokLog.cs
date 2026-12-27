// 日志门面（原版放在 ModEntry.cs 里，并入后 ModEntry 不再存在，这里单独成文件）
#nullable enable
namespace GuZhenRenWujiGuzhenrenChar.Hok.Core;

public static class HokLog
{
    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);

    private static void Write(string level, string msg)
    {
        try { GD.Print($"[HokEquip][{level}] {msg}"); }
        catch { try { Console.WriteLine($"[HokEquip][{level}] {msg}"); } catch { } }
    }
}