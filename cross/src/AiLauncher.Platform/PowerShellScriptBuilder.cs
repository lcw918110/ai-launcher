using System.Text;

namespace AiLauncher.Platform;

// Windows：PowerShell 方言，不用 export/exec $SHELL；-NoExit 属于 powershell.exe（不是 wt.exe）。
public class PowerShellScriptBuilder : IScriptBuilder
{
    public string Quote(string s) => "'" + s.Replace("'", "''") + "'";

    private static bool ValidEnvKey(string k)
    {
        if (k.Length == 0) return false;
        if (!(char.IsLetter(k[0]) || k[0] == '_')) return false;
        return k.Skip(1).All(c => char.IsLetterOrDigit(c) || c == '_');
    }

    public string EnvExport(IReadOnlyDictionary<string, string> env)
    {
        var parts = env.Keys.OrderBy(k => k, StringComparer.Ordinal)
            .Where(ValidEnvKey)
            .Select(k => $"$env:{k} = {Quote(env[k] ?? "")}");
        return string.Join("; ", parts);
    }

    public string BuildLaunchLine(string dir, string cmd, IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string> env)
    {
        var sb = new StringBuilder();
        sb.Append("Set-Location -LiteralPath ").Append(Quote(dir));
        var envPart = EnvExport(env);
        if (envPart.Length > 0) sb.Append("; ").Append(envPart);
        sb.Append("; Clear-Host; & ").Append(cmd);
        if (args.Count > 0)
        {
            foreach (var a in args)
                sb.Append(' ').Append(a.Length > 0 && (a.Contains(' ') || a.Contains('\'') || a.Contains('"'))
                    ? Quote(a) : a);
        }
        // 退出 CLI 后留在交互式 PowerShell（终端窗口不消失）
        sb.Append("; Write-Host 'Press Enter to exit'; Read-Host | Out-Null");
        return sb.ToString();
    }

    public string BuildCommandScript(string cmdLine, IReadOnlyList<string> pathPrepend,
        bool autoCloseOnSuccess, string logPath = "", string startNote = "", string markerPath = "")
    {
        var lines = new List<string> { "$ErrorActionPreference = 'Continue'" };
        if (markerPath.Length > 0) lines.Add("New-Item -ItemType File -Force -Path " + Quote(markerPath) + " | Out-Null");
        var parts = pathPrepend.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d =>
            d == "~" ? "$env:USERPROFILE" : d.StartsWith("~/") ? "$env:USERPROFILE" + d[1..] : d);
        if (parts.Any()) lines.Add("$env:PATH = " + string.Join(";", parts) + ";$env:PATH");
        var logging = logPath.Length > 0;
        if (logging)
        {
            lines.Add("New-Item -ItemType Directory -Force -Path " + Quote(Path.GetDirectoryName(logPath)) + " | Out-Null");
            lines.Add("Add-Content -Path " + Quote(logPath) + " -Value (\"[{0}] 开始 {1}\" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), " + Quote(startNote) + ")");
        }
        lines.Add(cmdLine);
        lines.Add("$rc = $LASTEXITCODE");
        if (logging)
            lines.Add("Add-Content -Path " + Quote(logPath) + " -Value (\"[{0}] 结束，退出码 {1}\" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $rc)");
        if (autoCloseOnSuccess)
            lines.Add("if ($rc -eq 0) { Write-Host '===== 拷贝完成 ====='; Start-Sleep -Seconds 2 }");
        // Windows 不靠终端退出码判定；标记文件 + 日志是实证，保持窗口可读
        lines.Add("Write-Host (\"退出码: $rc\")");
        return string.Join("\r\n", lines) + "\r\n";
    }
}
