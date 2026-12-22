using System.Runtime.InteropServices;
using AiLauncher.Core;

namespace AiLauncher.Platform;

// 平台判断唯一出现处：其余业务代码只见接口。Program.cs/测试通过 Build() 取服务。
public sealed class PlatformServices
{
    public IPlatformServices Platform { get; }
    public ITerminalLauncher Terminal { get; }
    public IScriptBuilder Scripts { get; }
    public IToolchainAdapter Toolchain { get; }
    public IProcessRunner Runner { get; }
    public IFileSystem Files { get; }
    public IConfigStore Config { get; }

    private PlatformServices(IPlatformServices platform, ITerminalLauncher terminal,
        IScriptBuilder scripts, IToolchainAdapter toolchain, IProcessRunner runner,
        IFileSystem files, IConfigStore config)
    {
        Platform = platform; Terminal = terminal; Scripts = scripts; Toolchain = toolchain;
        Runner = runner; Files = files; Config = config;
    }

    public static PlatformServices Build()
    {
        IProcessRunner runner = new ProcessRunner();
        IFileSystem files = new DiskFileSystem();
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var platform = new WindowsPlatformServices();
            IScriptBuilder scripts = new PowerShellScriptBuilder();
            return new PlatformServices(platform, new WindowsTerminalLauncher(runner, scripts), scripts,
                new WindowsToolchainAdapter(runner), runner, files,
                new JsonConfigStore(files, platform.ConfigDirectory));
        }
        // macOS 与 Linux 共用 POSIX 方言；终端实现均为「落盘脚本 + 交给系统」
        // 日志/暂存目录沿用原版 macOS 约定（~/Library/...），Linux 走 XDG 风格目录
        IPlatformServices posixPlatform = RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
            ? new PosixPlatformServices(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "ai-launcher"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches", "ai-launcher", "relay"))
            : new PosixPlatformServices();
        IScriptBuilder posixScripts = new PosixScriptBuilder();
        return new PlatformServices(posixPlatform, new PosixTerminalLauncher(runner, posixScripts),
            posixScripts, new PosixToolchainAdapter(runner), runner, files,
            new JsonConfigStore(files, posixPlatform.ConfigDirectory));
    }
}
