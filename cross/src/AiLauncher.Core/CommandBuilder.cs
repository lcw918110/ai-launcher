using System.Text;

namespace AiLauncher.Core;

// 命令拼装：平台中性（拼的是逻辑命令；生成脚本/终端方言不在这里）。
// 单引号转义这里是「命令参数」语义，rsync/ssh 在 POSIX shell 里执行时需要；
// 启动脚本（export / exec $SHELL）在 IScriptBuilder 平台层，不进 Core。
public static class CommandBuilder
{
    private static string Q(string s) => "'" + s.Replace("'", "'\\''") + "'";

    public static string BuildCopyCommand(CopyConfig cfg, CopyParams p, bool rsyncAvailable,
        string logPath = "", bool useProgress2 = true, bool useLogFile = true)
    {
        var srcRemote = PathSyntax.IsRemotePath(p.Source);
        var dstRemote = PathSyntax.IsRemotePath(p.Target);
        const string recursive = " -r";
        var preserve = p.PreserveAttrs ? " -a" : "";
        var resume = p.Resume ? " --partial --partial-dir=.rsync-partial" : "";
        var bw = CopyPlanner.BwlimitFlag(p.BwlimitKbps);
        var extra = cfg.DefaultFlags.Count == 0 ? "" : " " + string.Join(" ", cfg.DefaultFlags);
        var progress = useProgress2 ? " --info=progress2" : "";

        if (srcRemote && dstRemote)
        {
            var s = PathSyntax.SplitRemoteSpec(p.Source);
            var t = PathSyntax.SplitRemoteSpec(p.Target);
            if (s is null || t is null) return "";
            var inner = new StringBuilder("rsync").Append(recursive).Append(preserve)
                .Append(resume).Append(progress).Append(bw).Append(extra);
            if (t.Value.Port.Length > 0) inner.Append(" -e ").Append(Q($"ssh -p {t.Value.Port}"));
            inner.Append(' ').Append(Q(s.Value.Path))
                 .Append(' ').Append(Q(t.Value.Host + ":" + t.Value.Path));
            var ssh = new StringBuilder("ssh -t");
            if (s.Value.Port.Length > 0) ssh.Append(" -p ").Append(s.Value.Port);
            return ssh.Append(' ').Append(Q(ConnectionParser.StripBrackets(s.Value.Host)))
                      .Append(' ').Append(Q(inner.ToString())).ToString();
        }

        if (rsyncAvailable)
        {
            var log = useLogFile && logPath.Length > 0 ? " --log-file=" + Q(logPath) : "";
            var baseCmd = new StringBuilder("rsync").Append(recursive).Append(preserve)
                .Append(resume).Append(progress).Append(bw).Append(log).Append(extra);
            var srcArg = p.Source;
            var dstArg = p.Target;
            var ports = new List<string>();
            if (srcRemote && PathSyntax.SplitRemoteSpec(p.Source) is { } sp)
            {
                srcArg = sp.Host + ":" + sp.Path;
                if (sp.Port.Length > 0) ports.Add(sp.Port);
            }
            if (dstRemote && PathSyntax.SplitRemoteSpec(p.Target) is { } tp)
            {
                dstArg = tp.Host + ":" + tp.Path;
                if (tp.Port.Length > 0) ports.Add(tp.Port);
            }
            if (ports.Count > 0) baseCmd.Append(" -e ").Append(Q($"ssh -p {ports[0]}"));
            return baseCmd.Append(' ').Append(Q(srcArg)).Append(' ').Append(Q(dstArg)).ToString();
        }

        var scp = new StringBuilder(" -r");
        if (p.PreserveAttrs) scp.Append(" -p");
        if (p.BwlimitKbps > 0) scp.Append($" -l {p.BwlimitKbps * 8}");
        var sArg = p.Source;
        var dArg = p.Target;
        var scpPorts = new List<string>();
        if (srcRemote && PathSyntax.SplitRemoteSpec(p.Source) is { } ssp)
        {
            sArg = ssp.Host + ":" + ssp.Path;
            if (ssp.Port.Length > 0) scpPorts.Add(ssp.Port);
        }
        if (dstRemote && PathSyntax.SplitRemoteSpec(p.Target) is { } dtp)
        {
            dArg = dtp.Host + ":" + dtp.Path;
            if (dtp.Port.Length > 0) scpPorts.Add(dtp.Port);
        }
        if (scpPorts.Count > 0) scp.Append($" -P {scpPorts[0]}");
        return "scp" + scp.Append(' ').Append(Q(sArg)).Append(' ').Append(Q(dArg));
    }

    public static string BuildRelayResumeCommand(CopyParams p, string root,
        string logPath = "", bool useProgress2 = true, bool useLogFile = true)
    {
        var s = PathSyntax.SplitRemoteSpec(p.Source);
        var t = PathSyntax.SplitRemoteSpec(p.Target);
        if (s is null || t is null || s.Value.Path.Length == 0 || t.Value.Path.Length == 0) return "";
        var stage = RelayStagingDir(p, root);
        var name = PathSyntax.SplitDirAndName(s.Value.Path).Name;
        const string recursive = " -r";
        var preserve = p.PreserveAttrs ? " -a" : "";
        var resume = p.Resume ? " --partial --partial-dir=.rsync-partial" : "";
        var log = useLogFile && logPath.Length > 0 ? " --log-file=" + Q(logPath) : "";
        var flags = new StringBuilder(recursive).Append(preserve).Append(resume)
            .Append(useProgress2 ? " --info=progress2" : "")
            .Append(CopyPlanner.BwlimitFlag(p.BwlimitKbps)).Append(log).ToString();

        static string SshE(string host, string port) =>
            port.Length == 0 ? "" : " -e " + Q($"ssh -p {port}");
        var (tdir, tname) = PathSyntax.SplitDirAndName(t.Value.Path);
        var targetBase = tname == name ? tdir : t.Value.Path;
        var tdst = targetBase.EndsWith('/') ? targetBase : targetBase + "/";
        var download = "rsync" + flags + SshE(s.Value.Host, s.Value.Port) + " " +
            Q(s.Value.Host + ":" + s.Value.Path) + " " + Q(stage + "/");
        var rsyncPath = "mkdir -p " + Q(targetBase) + " && rsync";
        var upload = "rsync" + flags + SshE(t.Value.Host, t.Value.Port) +
            " --rsync-path=" + Q(rsyncPath) + " " +
            Q(stage + "/" + name) + " " + Q(t.Value.Host + ":" + tdst);
        return "mkdir -p " + Q(stage) + " && " + download + " && " + upload +
               " && echo '中转完成，清理本机暂存' && rm -rf " + Q(stage);
    }

    public static string BuildRelayCopyCommand(CopyParams p)
    {
        var s = PathSyntax.SplitRemoteSpec(p.Source);
        var t = PathSyntax.SplitRemoteSpec(p.Target);
        if (s is null || t is null || s.Value.Path.Length == 0 || t.Value.Path.Length == 0) return "";
        var (_, sname) = PathSyntax.SplitDirAndName(s.Value.Path);
        var (tdir, tname) = PathSyntax.SplitDirAndName(t.Value.Path);
        var unpackDir = tname == sname ? tdir : t.Value.Path;
        var srcSsh = "ssh" + (s.Value.Port.Length > 0 ? $" -p {s.Value.Port}" : "");
        var dstSsh = "ssh" + (t.Value.Port.Length > 0 ? $" -p {t.Value.Port}" : "");
        var srcCmd = "tar -cf - -C " + Q(PathSyntax.SplitDirAndName(s.Value.Path).Dir) + " " + Q(sname);
        var dstCmd = "mkdir -p " + Q(unpackDir) + " && tar -xf - -C " + Q(unpackDir);
        return srcSsh + " " + Q(ConnectionParser.StripBrackets(s.Value.Host)) + " " + Q(srcCmd) +
               " | " + dstSsh + " " + Q(ConnectionParser.StripBrackets(t.Value.Host)) + " " + Q(dstCmd);
    }

    public static string BuildDirectProbeCommand(CopyParams p)
    {
        var s = PathSyntax.SplitRemoteSpec(p.Source);
        var t = PathSyntax.SplitRemoteSpec(p.Target);
        if (s is null || t is null || s.Value.Path.Length == 0 || t.Value.Path.Length == 0) return "";
        const string opts = "-o BatchMode=yes -o ConnectTimeout=5 -o ConnectionAttempts=1";
        var inner = new StringBuilder("command -v rsync >/dev/null 2>&1 && ssh ").Append(opts);
        if (t.Value.Port.Length > 0) inner.Append(" -p ").Append(t.Value.Port);
        inner.Append(' ').Append(Q(ConnectionParser.StripBrackets(t.Value.Host))).Append(" true");
        var outer = new StringBuilder("ssh ").Append(opts);
        if (s.Value.Port.Length > 0) outer.Append(" -p ").Append(s.Value.Port);
        return outer.Append(' ').Append(Q(ConnectionParser.StripBrackets(s.Value.Host)))
                    .Append(' ').Append(Q(inner.ToString())).ToString();
    }

    public static string BuildLocalProbeCommand(string host, string port = "")
    {
        if (host.Length == 0) return "";
        var hostPart = ConnectionParser.StripBrackets(ConnectionParser.SplitHostPort(host).Host);
        var cmd = new StringBuilder("ssh -o BatchMode=yes -o ConnectTimeout=5 -o ConnectionAttempts=1");
        if (port.Length > 0) cmd.Append(" -p ").Append(port);
        return cmd.Append(' ').Append(Q(hostPart.Length == 0 ? host : hostPart)).Append(" true").ToString();
    }

    public static string RelayStagingDir(CopyParams p, string root)
    {
        var raw = PathSyntax.SplitRemoteSpec(p.Source)?.Path ?? "";
        var safe = PathSyntax.SafeFileComponent(PathSyntax.SplitDirAndName(raw).Name);
        var dir = (safe.Length == 0 ? "relay" : safe) + "-" + Formatting.ShortHash(p.Source + "|" + p.Target);
        return root + "/" + dir;
    }
}
