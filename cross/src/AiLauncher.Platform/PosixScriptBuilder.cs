using System.Text;

namespace AiLauncher.Platform;

// macOS/Linux：照搬 Swift Core 的 zsh 方言，逐字保留（golden script_dialect 对照用）。
public class PosixScriptBuilder : IScriptBuilder
{
    public string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    private static bool ValidEnvKey(string k)
    {
        if (k.Length == 0) return false;
        if (!(char.IsLetter(k[0]) || k[0] == '_')) return false;
        return k.Skip(1).All(c => char.IsLetterOrDigit(c) || c == '_');
    }

    public string EnvExport(IReadOnlyDictionary<string, string> env) =>
        string.Join(" && ", env.Keys.OrderBy(k => k, StringComparer.Ordinal)
            .Where(ValidEnvKey)
            .Select(k => $"export {k}={Quote(env[k] ?? "")}"));

    public string BuildLaunchLine(string dir, string cmd, IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string> env)
    {
        var esc = Quote(dir);
        var envPart = EnvExport(env);
        var chain = "cd " + esc + (envPart.Length == 0 ? "" : " && " + envPart) + " && clear && " + cmd;
        var argsPart = args.Count == 0 ? "" : " " + string.Join(" ", args.Select(Argument));
        return chain + argsPart + "; exec \"${SHELL:-/bin/zsh}\" -il";
    }

    // shellArg：安全字符裸写，其余走 Quote（与 Swift shellArgSafe 同集合）
    private string Argument(string s)
    {
        const string safe = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_@%+=:,./-";
        return s.Length > 0 && s.All(safe.Contains) ? s : Quote(s);
    }

    public string BuildCommandScript(string cmdLine, IReadOnlyList<string> pathPrepend,
        bool autoCloseOnSuccess, string logPath = "", string startNote = "", string markerPath = "")
    {
        var parts = new List<string>();
        foreach (var raw in pathPrepend)
        {
            var d = raw.Trim();
            if (d.Length == 0) continue;
            parts.Add(d == "~" ? "$HOME" : d.StartsWith("~/") ? "$HOME" + d[1..] : d.Replace("\"", ""));
        }
        var pathLine = parts.Count == 0 ? "" : "export PATH=\"" + string.Join(":", parts) + ":$PATH\"";

        var lines = new List<string> { "#!/bin/zsh" };
        if (markerPath.Length > 0) lines.Add(": > " + Quote(markerPath));
        if (pathLine.Length > 0) lines.Add(pathLine);
        lines.Add("_tty=$(tty 2>/dev/null)");
        var logging = logPath.Length > 0;
        if (logging)
        {
            lines.Add("mkdir -p " + Quote(Path.GetDirectoryName(logPath)));
            lines.Add("printf '[%s] 开始 %s\\n' \"$(date '+%F %T')\" " + Quote(startNote) + " >> " + Quote(logPath));
        }
        lines.Add(cmdLine);
        if (logging || autoCloseOnSuccess) lines.Add("_rc=$?");
        if (logging)
            lines.Add("printf '[%s] 结束，退出码 %d\\n' \"$(date '+%F %T')\" \"$_rc\" >> " + Quote(logPath));
        if (autoCloseOnSuccess)
        {
            lines.Add("echo \"===== 拷贝完成（退出码 $_rc）=====\"");
            lines.Add("if [ $_rc -eq 0 ]; then");
            lines.Add("    sleep 2");
            lines.Add("    osascript -e 'tell application \"Terminal\"' \\");
            lines.Add("      -e 'try' \\");
            lines.Add("      -e 'repeat with w in windows' \\");
            lines.Add("      -e 'if (tty of selected tab of w) is \"'\"$_tty\"'\" then' \\");
            lines.Add("      -e 'close w saving no' \\");
            lines.Add("      -e 'exit repeat' \\");
            lines.Add("      -e 'end if' \\");
            lines.Add("      -e 'end repeat' \\");
            lines.Add("      -e 'end try' \\");
            lines.Add("      -e 'end tell' >/dev/null 2>&1");
            lines.Add("fi");
        }
        if (logging || autoCloseOnSuccess) lines.Add("exit $_rc");
        return string.Join("\n", lines) + "\n";
    }
}
