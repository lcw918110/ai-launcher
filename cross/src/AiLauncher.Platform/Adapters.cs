using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using AiLauncher.Core;

namespace AiLauncher.Platform;

// 具体平台实现不含 OS 判断（判断只在 Registration.cs 的装配处）。

public class PosixPlatformServices : IPlatformServices
{
    public string HomeDirectory => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public string TempDirectory => Path.GetTempPath();
    public string ConfigDirectory => Path.Combine(HomeDirectory, ".config", "ai-launcher");
    public char PathSeparator => '/';
    public string ShellCommand => "bash";
}

public class WindowsPlatformServices : IPlatformServices
{
    public string HomeDirectory => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public string TempDirectory => Path.GetTempPath();
    public string ConfigDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ai-launcher");
    public char PathSeparator => '\\';
    public string ShellCommand => "powershell.exe";
}

public class ProcessRunner : IProcessRunner
{
    public ProcessResult Run(string file, IReadOnlyList<string> args, int timeoutMs = 10000)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"无法启动 {file}");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { p.Kill(true); throw new TimeoutException($"{file} 超时 {timeoutMs}ms"); }
        return new ProcessResult(p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
    }
}

public class DiskFileSystem : IFileSystem
{
    public bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
    public string ReadText(string path) => File.ReadAllText(path);
    public void WriteText(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, content);
    }
    public long Size(string path) => new FileInfo(path).Length;
    public DateTimeOffset? ModificationTime(string path) => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
    public IReadOnlyList<string> List(string dir) => Directory.GetFileSystemEntries(dir);
    public void Delete(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path);
    }
}

public class JsonConfigStore : IConfigStore
{
    private readonly IFileSystem fs;
    private readonly string dir;
    public JsonConfigStore(IFileSystem fs, string dir) { this.fs = fs; this.dir = dir; }
    private string PathFor(string name) => System.IO.Path.Combine(dir, name + ".json");
    public T Load<T>(string name)
    {
        var p = PathFor(name);
        return fs.Exists(p) ? JsonSerializer.Deserialize<T>(fs.ReadText(p)) : default;
    }
    public void Save<T>(string name, T value) =>
        fs.WriteText(PathFor(name), JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
}

public class FileLogger : ILogger
{
    private readonly IFileSystem fs;
    private readonly string path;
    public FileLogger(IFileSystem fs, string path) { this.fs = fs; this.path = path; }
    public void Log(string message) => fs.WriteText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n");
}

// §3.2 工具链：Core 只认逻辑命令名，这里解析成真实可执行 + 路径风格。
public class PosixToolchainAdapter : IToolchainAdapter
{
    private readonly IProcessRunner runner;
    public PosixToolchainAdapter(IProcessRunner runner) { this.runner = runner; }

    public ToolResolution Resolve(string logicalTool) => logicalTool switch
    {
        "ssh" => new ToolResolution("/usr/bin/ssh", Array.Empty<string>(), "posix", ""),
        "scp" => new ToolResolution("/usr/bin/scp", Array.Empty<string>(), "posix", ""),
        "tar" => new ToolResolution("/usr/bin/tar", Array.Empty<string>(), "posix", ""),
        "rsync" => ResolveRsync(),
        _ => new ToolResolution(logicalTool, Array.Empty<string>(), "posix", $"未知工具：{logicalTool}")
    };

    private ToolResolution ResolveRsync()
    {
        // 只探测，不用退出码判定任务成功；这里决定的是「命令由谁执行」
        try
        {
            var r = runner.Run("/bin/sh", new[] { "-c", "command -v rsync" });
            if (r.ExitCode == 0) return new ToolResolution("rsync", Array.Empty<string>(), "posix", "");
        }
        catch { /* 探测失败按缺失处理，给明确提示 */ }
        return new ToolResolution("rsync", Array.Empty<string>(), "posix",
            "未找到 rsync：macOS 请用 Homebrew 安装，Linux 请用包管理器安装");
    }

    public string ToLocalPath(string userPath) => userPath; // POSIX 原样
}

// Windows：cwRsync 主 / WSL 备；探测不到明确报错，不降级成 sftp/robocopy。
public class WindowsToolchainAdapter : IToolchainAdapter
{
    private readonly IProcessRunner runner;
    public WindowsToolchainAdapter(IProcessRunner runner) { this.runner = runner; }

    public ToolResolution Resolve(string logicalTool)
    {
        if (logicalTool is "ssh" or "scp")
        {
            var exe = @"C:\Windows\System32\OpenSSH\" + logicalTool + ".exe";
            return new ToolResolution(exe, Array.Empty<string>(), "windows",
                "未找到 OpenSSH：请在「设置 → 应用 → 可选功能」启用 OpenSSH 客户端");
        }
        if (logicalTool == "tar")
            return new ToolResolution("tar.exe", Array.Empty<string>(), "windows", "未找到 tar.exe");
        if (logicalTool == "rsync") return ResolveRsync();
        return new ToolResolution(logicalTool, Array.Empty<string>(), "windows", $"未知工具：{logicalTool}");
    }

    private ToolResolution ResolveRsync()
    {
        // 优先级：cwRsync（/cygdrive/c）→ WSL（/mnt/c）→ 报错
        var cw = Environment.GetEnvironmentVariable("AI_LAUNCHER_CWRsync");
        if (!string.IsNullOrEmpty(cw) && File.Exists(cw))
            return new ToolResolution(cw, Array.Empty<string>(), "cygdrive", "");
        try
        {
            var r = runner.Run("where", new[] { "rsync.exe" });
            if (r.ExitCode == 0)
                return new ToolResolution("rsync.exe", Array.Empty<string>(), "cygdrive", "");
        }
        catch { /* 继续查 WSL */ }
        try
        {
            var r = runner.Run("wsl.exe", new[] { "-e", "sh", "-c", "command -v rsync" });
            if (r.ExitCode == 0)
                return new ToolResolution("wsl.exe", new[] { "-e", "rsync" }, "wsl", "");
        }
        catch { /* 下面给统一提示 */ }
        return new ToolResolution("rsync", Array.Empty<string>(), "cygdrive",
            "未找到可用的 rsync：请下载 cwRsync 解压后设置 AI_LAUNCHER_CWRsync，或安装 WSL + Ubuntu 的 rsync");
    }

    public string ToLocalPath(string userPath)
    {
        // C:\x -> /cygdrive/c/x（cwRsync）/ /mnt/c/x（WSL），由 Resolve 的 PathStyle 决定；
        // 这里做通用转换，调用方按 PathStyle 选前缀。
        if (userPath.Length >= 3 && char.IsLetter(userPath[0]) && userPath[1] == ':' && userPath[2] == '\\')
            return char.ToLowerInvariant(userPath[0]) + ":" + userPath[2..].Replace('\\', '/');
        return userPath.Replace('\\', '/');
    }
}

// 终端启动：返回 LaunchReport；实证判定由 Core 的 LaunchVerdict 统一负责。
public class PosixTerminalLauncher : ITerminalLauncher
{
    private readonly IProcessRunner runner;
    private readonly IScriptBuilder scripts;
    public PosixTerminalLauncher(IProcessRunner runner, IScriptBuilder scripts)
    { this.runner = runner; this.scripts = scripts; }

    public LaunchReport Launch(string workingDir, string cmdLine, LaunchOptions opt)
    {
        var script = Path.Combine(Path.GetTempPath(), $"ai-launcher-{Guid.NewGuid():N}.command");
        var marker = opt.MarkerPath.Length > 0 ? opt.MarkerPath : LaunchVerdict.StartMarkerPath(script);
        var body = scripts.BuildCommandScript(cmdLine, Array.Empty<string>(), opt.AutoCloseOnSuccess,
            opt.LogPath, opt.StartNote, marker);
        File.WriteAllText(script, body + "\n; exit;\n");
        try
        {
            runner.Run("/usr/bin/open", new[] { script });
            return LaunchReport.Submitted(script);
        }
        catch { return LaunchReport.OpenFailed(script); }
    }

    public string Describe() => "POSIX .command + open";
}

public class WindowsTerminalLauncher : ITerminalLauncher
{
    private readonly IProcessRunner runner;
    private readonly IScriptBuilder scripts;
    public WindowsTerminalLauncher(IProcessRunner runner, IScriptBuilder scripts)
    { this.runner = runner; this.scripts = scripts; }

    public LaunchReport Launch(string workingDir, string cmdLine, LaunchOptions opt)
    {
        var script = Path.Combine(Path.GetTempPath(), $"ai-launcher-{Guid.NewGuid():N}.ps1");
        var marker = opt.MarkerPath.Length > 0 ? opt.MarkerPath : LaunchVerdict.StartMarkerPath(script);
        File.WriteAllText(script, scripts.BuildCommandScript(cmdLine, Array.Empty<string>(),
            opt.AutoCloseOnSuccess, opt.LogPath, opt.StartNote, marker));
        var line = scripts.BuildLaunchLine(workingDir, "powershell.exe",
            new[] { "-NoExit", "-NoProfile", "-File", script }, opt.Env);
        try
        {
            runner.Run("wt.exe", new[] { "-w", "-1", "--startingDirectory", workingDir, "powershell.exe",
                "-NoExit", "-NoProfile", "-File", script });
            return LaunchReport.Submitted(script);
        }
        catch { return LaunchReport.OpenFailed(script); }
    }

    public string Describe() => "Windows Terminal wt.exe -w -1 --startingDirectory + powershell -NoExit";
}
