using System.Text;

namespace AiLauncher.Core;

public static class PathSyntax
{
    // 「主机 与 路径」之间的冒号位置（兼容 IPv6）
    public static int RemoteHostSepIndex(string p)
    {
        var close = p.LastIndexOf(']');
        if (close >= 0)
        {
            var after = close + 1;
            return after < p.Length && p[after] == ':' ? after : -1;
        }
        var idx = p.IndexOf(':');
        if (idx < 0 || idx == 0) return -1; // 以冒号开头（裸 IPv6）不算
        return idx;
    }

    public static bool IsRemotePath(string p)
    {
        if (p.StartsWith('/')) return false;
        var idx = RemoteHostSepIndex(p);
        if (idx < 0) return false;
        return !p[..idx].Contains('/');
    }

    public static (string Host, string Path)? SplitRemotePath(string p)
    {
        var idx = RemoteHostSepIndex(p);
        if (idx < 0) return null;
        return (p[..idx], p[(idx + 1)..]);
    }

    public static (string Host, string Port, string Path)? SplitRemoteSpec(string p)
    {
        var idx = RemoteHostSepIndex(p);
        if (idx < 0) return null;
        var host = p[..idx];
        var rest = p[(idx + 1)..];
        var colon2 = rest.IndexOf(':');
        if (colon2 >= 0)
        {
            var maybePort = rest[..colon2];
            if (maybePort.Length > 0 && maybePort.All(char.IsDigit))
                return (host, maybePort, rest[(colon2 + 1)..]);
        }
        return (host, "", rest);
    }

    public static string RemoteJoin(string basePath, string name)
    {
        if (name.Length == 0) return basePath;
        if (name == "..") return RemoteParent(basePath);
        if (name == ".") return basePath.Length == 0 ? "~" : basePath;
        if (name.StartsWith('/')) return name;
        if (basePath.Length == 0) return name;
        if (basePath == "/") return "/" + name;
        return basePath.EndsWith('/') ? basePath + name : basePath + "/" + name;
    }

    public static string RemoteParent(string path)
    {
        if (path.Length == 0) return "~";
        var p = path;
        while (p.Length > 1 && p.EndsWith('/')) p = p[..^1];
        if (p is "~" or "/") return p;
        if (p.StartsWith("~/"))
        {
            var rest = p[2..];
            var idx = rest.LastIndexOf('/');
            return idx < 0 ? "~" : "~/" + rest[..idx];
        }
        if (p.StartsWith('/'))
        {
            var idx = p.LastIndexOf('/');
            return idx <= 0 ? "/" : p[..idx];
        }
        var i = p.LastIndexOf('/');
        return i < 0 ? "." : (i == 0 ? "/" : p[..i]);
    }

    public static (string Dir, string Name) SplitDirAndName(string path)
    {
        var p = path;
        while (p.Length > 1 && p.EndsWith('/')) p = p[..^1];
        if (p.Length == 0 || p == "/") return ("/", ".");
        var idx = p.LastIndexOf('/');
        if (idx < 0) return (".", p);
        var dir = idx == 0 ? "/" : p[..idx];
        var name = p[(idx + 1)..];
        return (dir, name.Length == 0 ? "." : name);
    }

    // 对应 NSString.lastPathComponent：末尾斜杠先剥掉，"/" 返回 "/"，无斜杠返回原名
    public static string DirLabel(string path)
    {
        var p = path;
        while (p.Length > 1 && p.EndsWith('/')) p = p[..^1];
        if (p.Length == 0) return "";
        if (p == "/") return "/";
        var idx = p.LastIndexOf('/');
        return idx < 0 ? p : p[(idx + 1)..];
    }

    public static string SafeFileComponent(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name)
            sb.Append(char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '_');
        var safe = sb.ToString();
        return safe.Replace(".", "").Length == 0 ? "" : safe;
    }
}
