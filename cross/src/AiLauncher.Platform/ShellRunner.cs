namespace AiLauncher.Platform;

// 用平台的 shell 跑一行探测命令（平台差异只来自 IPlatformServices.ShellCommand，这里不做 OS 判断）
public static class ShellRunner
{
    public static ProcessResult RunLine(IProcessRunner runner, IPlatformServices platform, string line,
        int timeoutMs = 15000)
    {
        if (string.IsNullOrWhiteSpace(line)) return new ProcessResult(127, "", "empty command");
        var shell = platform.ShellCommand;
        var args = shell.Contains("powershell", StringComparison.OrdinalIgnoreCase)
            ? new[] { "-NoProfile", "-Command", line }
            : new[] { "-c", line };
        try { return runner.Run(shell, args, timeoutMs); }
        catch (Exception e) { return new ProcessResult(127, "", e.Message); }
    }
}
