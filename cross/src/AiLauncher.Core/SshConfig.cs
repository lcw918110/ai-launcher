namespace AiLauncher.Core;

// ~/.ssh/config 免密主机解析与联想（原版 loadSSHKnownHosts / suggestionQuery / 模糊匹配）
public static class SshConfig
{
    public static IReadOnlyList<SshHost> Parse(string content)
    {
        var hosts = new List<SshHost>();
        if (string.IsNullOrEmpty(content)) return hosts;
        var curHost = "";
        var curHostName = "";
        var curUser = "";
        void Flush()
        {
            if (curHost.Length > 0)
            {
                // 跳过通配符 Host（如 Host *）与注释
                if (!curHost.Contains('*') && !curHost.Contains('?'))
                {
                    var hn = curHostName.Length == 0 ? curHost : curHostName;
                    hosts.Add(new SshHost(hn, curUser));
                }
            }
            curHost = ""; curHostName = ""; curUser = "";
        }
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) { Flush(); continue; }
            if (line.StartsWith('#')) continue;
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var key = parts[0].ToLowerInvariant();
            var value = parts[1];
            switch (key)
            {
                case "host":
                    Flush();
                    curHost = value;
                    break;
                case "hostname":
                    curHostName = value;
                    break;
                case "user":
                    curUser = value;
                    break;
            }
        }
        Flush();
        return hosts;
    }

    // 模糊匹配：host / user / user@host 包含输入片段（与原版 filter 一致）
    public static IReadOnlyList<SshHost> Match(IReadOnlyList<SshHost> hosts, string query, int limit = 10)
    {
        if (string.IsNullOrEmpty(query)) return Array.Empty<SshHost>();
        return hosts.Where(h => h.Host.Contains(query) || h.User.Contains(query) || h.Display.Contains(query))
            .Take(limit).ToList();
    }

    // 取联想查询词；返回空串表示当前不该联想（原版 suggestionQuery）
    public static string SuggestionQuery(bool isPathField, string input)
    {
        var q = input.Trim();
        if (isPathField)
        {
            // 已在写远端路径（user@host:path）就不再联想主机
            if (q.Contains(':')) return "";
            var slash = q.LastIndexOf('/');
            if (slash >= 0) q = q[(slash + 1)..];
        }
        return q.Length >= 2 ? q : "";
    }
}
