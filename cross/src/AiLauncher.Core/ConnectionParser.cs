using System.Globalization;

namespace AiLauncher.Core;

public static class ConnectionParser
{
    // 去掉 IPv6 方括号：[::1] -> ::1；兼容 user@[::1]，只剥主机部分
    public static string StripBrackets(string host)
    {
        var at = host.LastIndexOf('@');
        if (at >= 0)
            return host[..(at + 1)] + StripBrackets(host[(at + 1)..]);
        if (host.StartsWith('[') && host.EndsWith(']') && host.Length >= 2)
            return host[1..^1];
        return host;
    }

    // IPv6：方括号后冒号拆端口；裸 IPv6（>=2 冒号）整体视为主机；端口必须纯数字
    public static (string Host, string Port) SplitHostPort(string hostPart)
    {
        var close = hostPart.LastIndexOf(']');
        if (close >= 0)
        {
            var host = hostPart[..(close + 1)];
            var after = close + 1;
            if (after >= hostPart.Length || hostPart[after] != ':') return (host, "");
            var p = hostPart[(after + 1)..];
            return (p.Length > 0 && p.All(char.IsDigit)) ? (host, p) : (host, "");
        }
        if (hostPart.Count(c => c == ':') > 1) return (hostPart, "");
        var colon = hostPart.LastIndexOf(':');
        if (colon >= 0)
        {
            var h = hostPart[..colon];
            var p = hostPart[(colon + 1)..];
            if (p.Length > 0 && p.All(char.IsDigit)) return (h, p);
        }
        return (hostPart, "");
    }

    public static bool LooksLikeHost(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        var parts = s.Split('.');
        if (parts.Length == 4 && parts.All(p => p.Length > 0 && p.All(char.IsDigit))) return true;
        return s.Contains('.') && !s.Contains('@') && !s.Contains(':') && !s.Contains('/');
    }

    public static ConnectionInfo Parse(string input)
    {
        var s = input.Trim();
        if (s.Length == 0) return new ConnectionInfo();
        var sshIdx = s.IndexOf("ssh://", StringComparison.OrdinalIgnoreCase);
        if (sshIdx >= 0) s = s[(sshIdx + "ssh://".Length)..];
        s = s.TrimEnd('/');

        var user = "";
        var password = "";
        var hostPart = "";
        var hostFirstMatched = false;
        char[] seps = { '\t', ' ', ':', ',', ';', '|' };
        foreach (var sep in seps)
        {
            var idx = s.IndexOf(sep);
            if (idx < 0) continue;
            var first = s[..idx].Trim();
            var rest = s[(idx + 1)..].Trim();
            if (!LooksLikeHost(first) || rest.Length == 0) continue;
            if (sep == ':' && rest.All(char.IsDigit)) continue; // host:2222 是端口，不是用户名
            hostPart = first;
            var slash = rest.IndexOf('/');
            var colon2 = rest.IndexOf(':');
            var pipe = rest.IndexOf('|');
            if (slash >= 0) { user = rest[..slash]; password = rest[(slash + 1)..]; }
            else if (colon2 >= 0) { user = rest[..colon2]; password = rest[(colon2 + 1)..]; }
            else if (pipe >= 0) { user = rest[..pipe]; password = rest[(pipe + 1)..]; }
            else user = rest;
            hostFirstMatched = true;
            break;
        }

        if (!hostFirstMatched)
        {
            var at = s.LastIndexOf('@');
            if (at >= 0)
            {
                var userInfo = s[..at];
                hostPart = s[(at + 1)..];
                var colon = userInfo.IndexOf(':');
                if (colon >= 0) { user = userInfo[..colon]; password = userInfo[(colon + 1)..]; }
                else user = userInfo;
            }
            else hostPart = s;
        }

        var (host, port) = SplitHostPort(hostPart);
        return new ConnectionInfo(user, password, host, port);
    }

    public static bool NeedsParseReminder(string conn, string user, string host, string port)
    {
        if (string.IsNullOrWhiteSpace(conn.Trim())) return false;
        return user.Trim().Length == 0 && host.Trim().Length == 0 && port.Trim().Length == 0;
    }

    public static string BuildHostSpec(ConnectionInfo info)
    {
        var host = info.Host + (info.Port.Length > 0 ? ":" + info.Port : "");
        return info.User.Length > 0 ? info.User + "@" + host : host;
    }

    public static string MaskSecret(string s) => s.Length == 0 ? "" : "***";

    // 仅供 Parity 分发使用：把 ConnectionInfo 变成 golden 的脱敏字典（不含 password）
    public static Dictionary<string, object> ToGoldenDict(ConnectionInfo c) => new()
    {
        ["user"] = c.User, ["host"] = c.Host, ["port"] = c.Port,
    };
}
