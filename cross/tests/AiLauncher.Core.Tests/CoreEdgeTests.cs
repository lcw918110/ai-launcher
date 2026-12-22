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
}
