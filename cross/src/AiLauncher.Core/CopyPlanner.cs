using System.Globalization;

namespace AiLauncher.Core;

public static class CopyPlanner
{
    public static CopyDirection DeriveDirection(string src, string dst)
    {
        var s = PathSyntax.IsRemotePath(src);
        var d = PathSyntax.IsRemotePath(dst);
        if (s && d) return CopyDirection.direct;
        if (s) return CopyDirection.pull;
        if (d) return CopyDirection.push;
        return CopyDirection.local;
    }

    public static CopyRoute ResolveDirectRoute(bool directReachable, bool localReachable,
        bool resume, RsyncFlavor flavor)
    {
        if (directReachable) return CopyRoute.direct;
        if (!localReachable) return CopyRoute.unreachable;
        return (resume && flavor != RsyncFlavor.none) ? CopyRoute.relayResume : CopyRoute.relayTar;
    }

    public static bool ValidBrowseHost(string host, IReadOnlyList<string> knownHosts)
    {
        if (host.Length == 0) return false;
        const string allowed = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._@[]:-";
        if (host.Any(c => !allowed.Contains(c))) return false;
        var hostOnly = host;
        var at = hostOnly.LastIndexOf('@');
        if (at >= 0) hostOnly = hostOnly[(at + 1)..];
        if (hostOnly.StartsWith('[') && hostOnly.EndsWith(']')) return true;
        if (ConnectionParser.LooksLikeHost(hostOnly)) return true;
        return knownHosts.Contains(hostOnly) || knownHosts.Contains(host);
    }

    public static BrowseHostPlan BrowseHostPlan(string fieldText, string credUser, string credHost,
        string credPort, IReadOnlyList<string> otherPaths, IReadOnlyList<string> knownHosts)
    {
        var field = fieldText.Trim();
        if (field.Length > 0)
        {
            var bad = $"路径框里的「{field}」不是有效的远端地址：清空它，或先粘贴连接串点「解析」";
            if (field.Contains("://") || field.StartsWith('/') || !PathSyntax.IsRemotePath(field))
                return new BrowseHostPlan("", "", bad, "");
            var sp = PathSyntax.SplitRemoteSpec(field);
            if (sp is null || !ValidBrowseHost(sp.Value.Host, knownHosts))
                return new BrowseHostPlan("", "",
                    $"路径框里的「{field}」不是有效的远端地址：主机不在 ~/.ssh/config 里，或格式不对", "");
            var spec = sp.Value.Host + (sp.Value.Port.Length > 0 ? ":" + sp.Value.Port : "");
            return new BrowseHostPlan(spec, sp.Value.Path.Length == 0 ? "~" : sp.Value.Path, "", "");
        }
        if (credHost.Trim().Length > 0)
        {
            var spec = ConnectionParser.BuildHostSpec(new ConnectionInfo(credUser, "", credHost, credPort));
            return new BrowseHostPlan(spec, "~", "", "路径框为空，已按「解析结果」的主机浏览");
        }
        foreach (var p in otherPaths)
        {
            var v = p.Trim();
            var sp = PathSyntax.SplitRemoteSpec(v);
            if (PathSyntax.IsRemotePath(v) && sp is not null && ValidBrowseHost(sp.Value.Host, knownHosts))
            {
                var spec = sp.Value.Host + (sp.Value.Port.Length > 0 ? ":" + sp.Value.Port : "");
                return new BrowseHostPlan(spec, "~", "", "已按另一个路径框里的主机浏览");
            }
        }
        return new BrowseHostPlan("", "", "浏览远端前请先粘贴连接串并点「解析」", "");
    }

    public static string PasswordNotice(ConnectionInfo info) =>
        info.Password.Length == 0 ? "" : "；连接串里的密码不保存，请在 Terminal 按 ssh 提示输入";

    public static string AdvancedSummary(bool preserve, bool resume, string bwlimit)
    {
        var b = bwlimit.Trim();
        return $"保留属性 {(preserve ? "✓" : "✗")} · 断点续传 {(resume ? "✓" : "✗")} · " +
               (b.Length == 0 ? "不限速" : $"限速 {b} MB/s");
    }

    public static RsyncFlavor ParseRsyncFlavor(string versionOutput)
    {
        var t = versionOutput.ToLowerInvariant();
        if (t.Trim().Length == 0) return RsyncFlavor.none;
        if (t.Contains("openrsync")) return RsyncFlavor.openRsync;
        if (t.Contains("rsync version") || t.Contains("rsync  version")) return RsyncFlavor.full;
        return RsyncFlavor.openRsync;
    }

    public static int? ParseBwlimitMBps(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return 0;
        var dotCount = 0;
        foreach (var ch in t)
        {
            if (ch == '.') { dotCount++; if (dotCount > 1) return null; continue; }
            if (!char.IsDigit(ch)) return null;
        }
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var mbps)) return null;
        if (!double.IsFinite(mbps) || mbps < 0) return null;
        var kbps = (int)Math.Round(mbps * 1024, MidpointRounding.AwayFromZero);
        return kbps > 0 ? kbps : 0;
    }

    public static string BwlimitFlag(int kbps) => kbps > 0 ? $" --bwlimit={kbps}" : "";

    public static CopyOutcome ParseCopyLogOutcome(string text)
    {
        var started = false;
        int? lastExit = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.Contains("] 开始")) started = true;
            const string marker = "结束，退出码 ";
            var r = line.IndexOf(marker, StringComparison.Ordinal);
            if (r < 0) continue;
            var tail = line[(r + marker.Length)..];
            var digits = new string(tail.TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var v)) lastExit = v;
        }
        return new CopyOutcome(started, lastExit is not null, lastExit);
    }

    public static bool NeedsParseReminder(string conn, string user, string host, string port) =>
        ConnectionParser.NeedsParseReminder(conn, user, host, port);

    public static bool ResolveParseTargetIsSource(ParseTargetField lastFocused, string source, string target)
    {
        if (lastFocused != ParseTargetField.none) return lastFocused == ParseTargetField.source;
        var s = source.Trim();
        var t = target.Trim();
        if (s.Length > 0 && t.Length == 0) return false; // target
        if (s.Length == 0 && t.Length > 0) return true;  // source
        return false; // 两框都空/都有内容：target
    }

    public static string ApplyHostToPath(string path, string hostSpec)
    {
        var cur = path.Trim();
        if (cur.Length == 0) return hostSpec + ":";
        if (PathSyntax.IsRemotePath(cur))
        {
            var sp = PathSyntax.SplitRemoteSpec(cur);
            if (sp is not null) return hostSpec + ":" + sp.Value.Path;
        }
        return hostSpec + ":" + cur;
    }

    public static FillPlan BuildFillPlan(TriggerField trigger, string spec,
        bool sourceEmpty, bool targetEmpty, bool connEmpty, bool hostEmpty, bool userEmpty)
    {
        var at = spec.LastIndexOf('@');
        var user = at >= 0 ? spec[..at] : "";
        var host = at >= 0 ? spec[(at + 1)..] : spec;
        var prefix = spec + ":";
        var plan = new FillPlan();
        if (hostEmpty) plan = plan with { HostValue = host };
        if (userEmpty) plan = plan with { UserValue = user };
        switch (trigger)
        {
            case TriggerField.source: plan = plan with { SourceValue = prefix }; break;
            case TriggerField.target: plan = plan with { TargetValue = prefix }; break;
            case TriggerField.conn: plan = plan with { ConnValue = spec }; break;
            case TriggerField.host: plan = plan with { HostValue = host }; break;
            case TriggerField.none:
                if (sourceEmpty) plan = plan with { SourceValue = prefix };
                else if (targetEmpty) plan = plan with { TargetValue = prefix };
                break;
        }
        return plan;
    }
}
