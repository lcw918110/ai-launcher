using System.Globalization;
using System.Text;

namespace AiLauncher.Core;

public static class Formatting
{
    public static string HumanSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        string[] units = { "KB", "MB", "GB", "TB" };
        var v = bytes / 1024.0;
        var i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return v.ToString("F1", CultureInfo.InvariantCulture) + " " + units[i];
    }

    // djb2：与 Swift 逐字节一致（UInt64 溢出回绕），结果小写十六进制、不补零
    public static string ShortHash(string s)
    {
        ulong h = 5381;
        unchecked
        {
            foreach (var b in Encoding.UTF8.GetBytes(s)) h = (h * 33) + b;
        }
        return (h & 0xFFFFFFFUL).ToString("x", CultureInfo.InvariantCulture);
    }
}

// 传输日志命名：照搬 Swift copyLogPath（按「源 + 目标」哈希，同一任务续传复用同一文件）
public static class CopyLogs
{
    public static string CopyLogPath(CopyParams p, string root)
    {
        var raw = PathSyntax.SplitDirAndName(PathSyntax.SplitRemoteSpec(p.Source)?.Path ?? p.Source).Name;
        var safe = PathSyntax.SafeFileComponent(raw);
        var name = safe.Length == 0 ? "copy" : safe;
        return root + "/" + name + "-" + Formatting.ShortHash(p.Source + "|" + p.Target) + ".log";
    }
}
