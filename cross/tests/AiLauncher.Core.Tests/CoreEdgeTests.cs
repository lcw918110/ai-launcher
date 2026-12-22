using AiLauncher.Core;
using Xunit;

namespace AiLauncher.Core.Tests;

// 边界断言：golden 固定用例之外的鲁棒性，防止 C# 移植只背结果不背规则。
public class CoreEdgeTests
{
    [Theory]
    [InlineData("", "", "", "", "")]
    [InlineData("ssh://user:pw@host:2222/", "user", "pw", "host", "2222")]
    [InlineData("host:2222", "", "", "host", "2222")]
    [InlineData("::1", "", "", "::1", "")]
    [InlineData("192.0.2.1\tuser/pw", "user", "pw", "192.0.2.1", "")]
    [InlineData("user:pass@example.com:2222", "user", "pass", "example.com", "2222")]
    public void ParseConnections(string input, string user, string pw, string host, string port)
    {
        var c = ConnectionParser.Parse(input);
        Assert.Equal(user, c.User);
        Assert.Equal(pw, c.Password);
        Assert.Equal(host, c.Host);
        Assert.Equal(port, c.Port);
    }

    [Theory]
    [InlineData("::1", "::1", "")]
    [InlineData("[::1]:2222", "[::1]", "2222")]
    [InlineData("user@[::1]:2200", "user@[::1]", "2200")]
    [InlineData("host:notanumber", "host:notanumber", "")]
    public void SplitHostPortEdge(string input, string host, string port)
    {
        var (h, p) = ConnectionParser.SplitHostPort(input);
        Assert.Equal(host, h);
        Assert.Equal(port, p);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("  ", 0)]
    [InlineData("0", 0)]
    [InlineData("1.5", 1536)]
    [InlineData("abc", null)]
    [InlineData("1.2.3", null)]
    [InlineData("-2", null)]
    public void BwlimitEdge(string text, int? expected) =>
        Assert.Equal(expected, CopyPlanner.ParseBwlimitMBps(text));

    [Fact]
    public void ApplyHostToPathIsIdempotent()
    {
        var first = CopyPlanner.ApplyHostToPath("/data/x", "u@h");
        Assert.Equal("u@h:/data/x", first);
        Assert.Equal(first, CopyPlanner.ApplyHostToPath(first, "u@h"));
    }

    [Fact]
    public void RemoteNavigationRoundTrip()
    {
        Assert.Equal("~", PathSyntax.RemoteParent("~/a"));
        Assert.Equal("~", PathSyntax.RemoteParent("~"));
        Assert.Equal("/", PathSyntax.RemoteParent("/a"));
        Assert.Equal("/data/x", PathSyntax.RemoteJoin(PathSyntax.RemoteJoin("/data/sub", ".."), "x"));
        Assert.Equal(("dir", "sub"), PathSyntax.SplitDirAndName("/data/dir/sub") is var d
            ? (PathSyntax.DirLabel(d.Dir), d.Name) : ("", ""));
    }

    [Theory]
    [InlineData(0, 1000, "append")]
    [InlineData(999, 1000, "append")]
    [InlineData(1000, 1000, "rotate")]
    [InlineData(2000, 1000, "rotate")]
    public void LogRotationBoundary(int size, int limit, string expected) =>
        Assert.Equal(expected, LoggingPolicy.Decide(size, limit).ToString());

    [Fact]
    public void LaunchVerdictUsesMarkerNotExitCode()
    {
        Assert.Equal(LaunchStart.started, LaunchVerdict.LaunchStartVerdict(true, 999));
        Assert.Equal(LaunchStart.waiting, LaunchVerdict.LaunchStartVerdict(false, 7));
        Assert.Equal(LaunchStart.notStarted, LaunchVerdict.LaunchStartVerdict(false, 8));
    }

    [Fact]
    public void DirectRouteNeverDowngradesWithoutRsync()
    {
        Assert.Equal(CopyRoute.relayTar, CopyPlanner.ResolveDirectRoute(false, true, true, RsyncFlavor.none));
        Assert.Equal(CopyRoute.relayResume, CopyPlanner.ResolveDirectRoute(false, true, true, RsyncFlavor.openRsync));
        Assert.Equal(CopyRoute.unreachable, CopyPlanner.ResolveDirectRoute(false, false, true, RsyncFlavor.full));
    }

    [Fact]
    public void CopyOutcomeKeepsLastExitCode()
    {
        var o = CopyPlanner.ParseCopyLogOutcome("no markers\n[t] 开始\n[t] 结束，退出码 2\n[t] 结束，退出码 0");
        Assert.True(o.Started);
        Assert.True(o.Finished);
        Assert.Equal(0, o.ExitCode);
    }

    [Fact]
    public void ConfigLoaderMatchesOriginalSemantics()
    {
        var cfg = ConfigLoader.Parse("""
        {"dirs":["/a"],"tools":[{"name":"omp","cmd":"omp","args":["--model","m"],"env":{"K":"V"}},{"name":"bad"}],
         "pathPrepend":["/x"],"copy":{"defaultFlags":["--checksum"]}}
        """);
        Assert.Single(cfg.Dirs);
        Assert.Equal("/a", cfg.Dirs[0]);
        Assert.Single(cfg.Tools);
        Assert.Equal("omp", cfg.Tools[0].Name);
        Assert.Equal("--model", cfg.Tools[0].Args[0]);
        Assert.Equal("V", cfg.Tools[0].Env["K"]);
        Assert.Equal("/x", cfg.PathPrepend[0]);
        Assert.Equal("--checksum", cfg.CopyDefaultFlags[0]);

        // 合法 JSON 但缺 pathPrepend → 默认值；显式 [] → 不注入
        Assert.Equal(3, ConfigLoader.Parse("""{"dirs":[],"tools":[]}""").PathPrepend.Count);
        Assert.Empty(ConfigLoader.Parse("""{"dirs":[],"tools":[],"pathPrepend":[]}""").PathPrepend);

        // 解析失败 → 缺省配置（占位目录 + 缺省工具）
        var bad = ConfigLoader.Parse("{ not json");
        Assert.Equal("/path/to/project-a", bad.Dirs[0]);
        Assert.Equal(2, bad.Tools.Count);
        Assert.Contains("/path/to/project-a", ConfigLoader.DefaultConfigJson());
    }

    [Fact]
    public void SshConfigParseAndMatch()
    {
        var hosts = SshConfig.Parse("Host myserver\n  HostName 10.0.0.5\n  User alice\n\nHost wild*\n  HostName x\n\nHost bare\n");
        Assert.Equal(2, hosts.Count);
        Assert.Equal("alice@10.0.0.5", hosts[0].Display);
        Assert.Equal("bare", hosts[1].Display);
        Assert.Equal("alice@10.0.0.5", SshConfig.Match(hosts, "10.0.0")[0].Display);
        Assert.Empty(SshConfig.Match(hosts, "wild"));
        // 路径框：含冒号不联想；取最后一个 / 之后片段；至少 2 字符
        Assert.Equal("", SshConfig.SuggestionQuery(true, "u@host:2200"));
        Assert.Equal("abc", SshConfig.SuggestionQuery(true, "~/proj/abc"));
        Assert.Equal("", SshConfig.SuggestionQuery(false, "a"));
        Assert.Equal("ab", SshConfig.SuggestionQuery(false, " ab "));
    }

    [Fact]
    public void PrepareCopyValidatesAndNormalizesLikeOriginal()
    {
        Assert.Equal("请填写源路径和目标路径", CopyPlanner.PrepareCopy("", "", "", "", "", true, true, "").Error);
        Assert.Equal("请填写源路径", CopyPlanner.PrepareCopy("", "u@h:/x", "", "", "", true, true, "").Error);
        Assert.Equal("请填写目标路径", CopyPlanner.PrepareCopy("/a", "", "", "", "", true, true, "").Error);
        Assert.Equal("源路径看起来是远端相对路径，但未填 IP/主机",
            CopyPlanner.PrepareCopy("data", "/b", "", "", "", true, true, "").Error);
        Assert.Contains("当前填的是「abc」",
            CopyPlanner.PrepareCopy("/a", "/b", "", "", "", true, true, "abc").Error);

        var ok = CopyPlanner.PrepareCopy("data", "/b", "u", "h", "2200", true, true, "1.5");
        Assert.Equal("", ok.Error);
        Assert.Equal("u@h:2200:data", ok.Params.Source);
        Assert.Equal(CopyDirection.pull, ok.Direction);
        Assert.Equal(1536, ok.Params.BwlimitKbps);
    }
}
