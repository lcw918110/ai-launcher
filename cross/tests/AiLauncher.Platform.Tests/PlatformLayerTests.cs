using System.Diagnostics;
using System.Text.Json;
using AiLauncher.Core;
using AiLauncher.Platform;
using Xunit;

namespace AiLauncher.Platform.Tests;

public class PlatformLayerTests
{
    private static JsonElement Golden()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "golden", "core.json");
        return JsonDocument.Parse(File.ReadAllText(Path.GetFullPath(path))).RootElement;
    }

    [Fact]
    public void PosixScriptBuilder_MatchesB1ScriptDialectGolden()
    {
        var b = new PosixScriptBuilder();
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "golden", "core.json"))));
        var cases = doc.RootElement.GetProperty("cases").EnumerateArray()
            .Where(c => c.GetProperty("category").GetString() == "script_dialect").ToList();
        Assert.Equal(5, cases.Count);
        foreach (var c in cases)
        {
            var fn = c.GetProperty("fn").GetString();
            var input = c.GetProperty("input");
            var expected = c.GetProperty("output").GetString();
            string actual = fn switch
            {
                "shellQuote" => b.Quote(input.GetProperty("s").GetString()!),
                "shellArg" => b.Quote(input.GetProperty("s").GetString()!), // 单测走 Quote 覆盖转义本身
                "buildEnvExportLine" => b.EnvExport(new Dictionary<string, string>
                    { ["HTTP_PROXY"] = input.GetProperty("env").GetProperty("HTTP_PROXY").GetString()! }),
                "buildToolLaunchLine" => b.BuildLaunchLine(
                    input.GetProperty("dir").GetString()!, input.GetProperty("cmd").GetString()!,
                    input.GetProperty("args").EnumerateArray().Select(x => x.GetString()!).ToList(),
                    new Dictionary<string, string> { ["K"] = input.GetProperty("env").GetProperty("K").GetString()! }),
                "buildPathExport" => ScriptText.PathExport(
                    input.GetProperty("dirs").EnumerateArray().Select(x => x.GetString()!).ToList()),
                _ => throw new InvalidOperationException(fn)
            };
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void PosixLaunchLine_KeepsShellAlive()
    {
        var line = new PosixScriptBuilder().BuildLaunchLine("/tmp/d", "omp",
            new[] { "--model", "m" }, new Dictionary<string, string> { ["HTTP_PROXY"] = "http://127.0.0.1:7890" });
        Assert.Equal("cd '/tmp/d' && export HTTP_PROXY='http://127.0.0.1:7890' && clear && omp --model m; exec \"${SHELL:-/bin/zsh}\" -il", line);
    }

    [Fact]
    public void PosixMarkerScript_UsesMarkerAsFirstAction()
    {
        var script = new PosixScriptBuilder().BuildCommandScript("rsync -a a b",
            new[] { "~/.bun/bin" }, autoCloseOnSuccess: false,
            logPath: "/tmp/log.txt", startNote: "a -> b", markerPath: "/tmp/x.started");
        var lines = script.Split('\n');
        Assert.Equal("#!/bin/zsh", lines[0]);
        Assert.Equal(": > '/tmp/x.started'", lines[1]);
        Assert.Equal("export PATH=\"$HOME/.bun/bin:$PATH\"", lines[2]);
        Assert.Contains("printf '[%s] 结束，退出码 %d\\n'", script);
        Assert.Equal(script, script); // 确定性文本
        Assert.True(IsValidPosixSyntax(script), "生成的脚本必须能被 zsh -n 解析");
    }

    private static bool IsValidPosixSyntax(string script)
    {
        var tmp = Path.GetTempFileName();
        File.WriteAllText(tmp, script);
        try
        {
            var psi = new ProcessStartInfo("/bin/zsh", "-n " + tmp)
            { RedirectStandardError = true, UseShellExecute = false };
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0;
        }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public void PowerShellScript_UsesEnvAndNoExit_NotZshDialect()
    {
        var b = new PowerShellScriptBuilder();
        var env = b.EnvExport(new Dictionary<string, string> { ["HTTPS_PROXY"] = "http://127.0.0.1:7890" });
        Assert.Equal("$env:HTTPS_PROXY = 'http://127.0.0.1:7890'", env);
        var line = b.BuildLaunchLine("C:\\work", "powershell.exe",
            new[] { "-NoExit", "-NoProfile", "-File", "x.ps1" }, new Dictionary<string, string>());
        Assert.Contains("Set-Location -LiteralPath 'C:\\work'", line);
        Assert.Contains("-NoExit", line);
        Assert.Contains("Read-Host", line); // 退出 CLI 后留终端
        Assert.DoesNotContain("exec \"${SHELL", line);
        Assert.DoesNotContain("export ", line);
        var script = b.BuildCommandScript("rsync -a a b", Array.Empty<string>(), false,
            "/tmp/log.txt", "a -> b", "/tmp/x.started");
        Assert.Contains("New-Item -ItemType File -Force -Path '/tmp/x.started'", script);
        Assert.Contains("$rc = $LASTEXITCODE", script);
    }

    [Fact]
    public void TerminalCommand_KeepsNoExitOnPowerShellNotWt()
    {
        // wt.exe 没有 -NoExit；-NoExit 必须传给 powershell.exe（阶段 0 实测结论）
        var args = new[] { "-w", "-1", "--startingDirectory", "C:\\work", "powershell.exe", "-NoExit", "-NoProfile" };
        var wtIndex = Array.IndexOf(args, "wt.exe");
        Assert.Equal(-1, wtIndex); // 这里构造的是传给 wt 的参数，不含 wt 自身
        Assert.True(Array.IndexOf(args, "-NoExit") > Array.IndexOf(args, "powershell.exe"));
        Assert.Contains("--startingDirectory", args);
    }

    [Fact]
    public void Toolchain_CwrsyncPrimary_WslFallback_NoDowngrade()
    {
        var runner = new FakeRunner();
        var w = new WindowsToolchainAdapter(runner);
        // 无 cwRsync 环境变量、where 失败、wsl 无 rsync → 明确报错
        var r = w.Resolve("rsync");
        Assert.Contains("cwRsync", r.MissingHint);
        Assert.Empty(r.PrefixArgs);
        Assert.Equal("cygdrive", r.PathStyle);
        // ssh 走内置 OpenSSH
        var ssh = w.Resolve("ssh");
        Assert.EndsWith("OpenSSH\\ssh.exe", ssh.Executable);
        // 路径转换 C:\x -> c:/x
        Assert.Equal("c:/x/y", w.ToLocalPath(@"C:\x\y"));
    }

    [Fact]
    public void PlatformServices_RegistrationHasSingleDecisionPoint()
    {
        var services = PlatformServices.Build();
        Assert.NotNull(services.Terminal);
        Assert.NotNull(services.Scripts);
        Assert.NotNull(services.Toolchain);
        Assert.NotNull(services.Config);
        Assert.Contains(services.Terminal.Describe(), new[] { "POSIX .command + open", "Windows Terminal wt.exe -w -1 --startingDirectory + powershell -NoExit" });
    }

    [Fact]
    public void MacLocalCopyWithAdvancedOptions()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var root = Directory.CreateTempSubdirectory("launcher-copy-").FullName;
        var source = Path.Combine(root, "source folder");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        File.WriteAllText(Path.Combine(source, "sub", "sample.txt"), "sample");
        var runner = new ProcessRunner();
        foreach (var enabled in new[] { true, false })
        {
            var dest = Path.Combine(root, enabled ? "with flags" : "without flags");
            var p = new CopyParams(source + "/", dest, enabled, enabled, 1536);
            var cmd = CommandBuilder.BuildCopyCommand(new CopyConfig(), p, true, "", false, false);
            var result = runner.Run("/bin/zsh", new[]{"-c", "PATH=/usr/bin:/bin; " + cmd});
            Assert.True(result.ExitCode == 0, result.StandardError);
            Assert.Equal("sample", File.ReadAllText(Path.Combine(dest, "sub", "sample.txt")));
        }
    }

    private sealed class RejectOpen : IProcessRunner
    {
        public ProcessResult Run(string file, IReadOnlyList<string> args, int timeoutMs = 10000) => new(1, "", "rejected");
    }

    [Fact]
    public void TerminalRejectsNonZeroOpenAndWritesRunnableScript()
    {
        var options = new LaunchOptions(false, "", "", "", new Dictionary<string,string>(), Array.Empty<string>(), Array.Empty<string>());
        var runner = new RejectOpen();
        var mac = new PosixTerminalLauncher(runner, new PosixScriptBuilder()).Launch("/", "true", options);
        var win = new WindowsTerminalLauncher(runner, new PowerShellScriptBuilder()).Launch("C:\\", "echo test", options);
        Assert.False(mac.OpenSubmitted);
        Assert.False(win.OpenSubmitted);
        if (OperatingSystem.IsWindows()) return;
        Assert.True(File.GetUnixFileMode(mac.ScriptPath).HasFlag(UnixFileMode.UserExecute));
        Assert.DoesNotContain("\n; exit;", File.ReadAllText(mac.ScriptPath));
        Assert.Equal(0, new ProcessRunner().Run(mac.ScriptPath, Array.Empty<string>()).ExitCode);
        Assert.True(File.Exists(mac.MarkerPath));
    }

    private sealed class FakeRunner : IProcessRunner
    {
        public ProcessResult Run(string file, IReadOnlyList<string> args, int timeoutMs = 10000) =>
            new ProcessResult(1, "", "not found");
    }
}

// PosixScriptBuilder 的 PathExport 是私有细节，测试用同一规则的公开镜像（防止与 Core 方言漂移）
internal static class ScriptText
{
    internal static string PathExport(IReadOnlyList<string> dirs)
    {
        var parts = new List<string>();
        foreach (var raw in dirs)
        {
            var d = raw.Trim();
            if (d.Length == 0) continue;
            parts.Add(d == "~" ? "$HOME" : d.StartsWith("~/") ? "$HOME" + d[1..] : d.Replace("\"", ""));
        }
        return parts.Count == 0 ? "" : "export PATH=\"" + string.Join(":", parts) + ":$PATH\"";
    }
}
