using System.Text.Json;
using System.Text.Json.Nodes;
using AiLauncher.Core;
using Xunit;

namespace AiLauncher.Parity.Tests;

// 与 Swift golden 逐条对照：script_dialect（平台相关）不进通用 Parity，见 PLAN §2.4/§6。
public class GoldenParityTests
{
    private static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    private static JsonDocument LoadGolden()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "core.json");
        Assert.True(File.Exists(path), $"golden 缺失：{path}");
        return JsonDocument.Parse(File.ReadAllText(path));
    }

    public static IEnumerable<object[]> Cases()
    {
        using var doc = LoadGolden();
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            if (c.GetProperty("platform_specific").GetBoolean()) continue;
            yield return new object[] { c.GetProperty("id").GetString()!, c.GetRawText() };
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void GoldenCase_Matches(string id, string raw)
    {
        using var parsed = JsonDocument.Parse(raw);
        var c = parsed.RootElement;
        var fn = c.GetProperty("fn").GetString()!;
        var input = c.GetProperty("input");
        var expected = JsonNode.Parse(c.GetProperty("output").GetRawText());
        var actual = Dispatcher.Run(fn, input);
        var actualNode = actual is null ? null : JsonSerializer.SerializeToNode(actual, Opts);
        Assert.True(JsonNode.DeepEquals(expected, actualNode),
            $"{id} ({fn})\n  expect: {expected?.ToJsonString()}\n  actual: {actualNode?.ToJsonString()}");
    }

    [Fact]
    public void Golden_ExcludesPlatformSpecific_AndCoversAllCategories()
    {
        using var doc = LoadGolden();
        var cases = doc.RootElement.GetProperty("cases").EnumerateArray().ToList();
        Assert.Equal(68, cases.Count);
        var platform = cases.Where(c => c.GetProperty("platform_specific").GetBoolean()).ToList();
        Assert.Equal(5, platform.Count);
        Assert.All(platform, c => Assert.Equal("script_dialect", c.GetProperty("category").GetString()));
        var portable = cases.Count(c => !c.GetProperty("platform_specific").GetBoolean());
        Assert.Equal(63, portable);
    }
}

// 分发器：golden fn 名 -> Core 公开 API。只做输入适配与输出规范化，不含任何业务规则。
internal static class Dispatcher
{
    internal static object Run(string fn, JsonElement i) => fn switch
    {
        "parseConnection" => ConnectionParser.ToGoldenDict(ConnectionParser.Parse(i.GetString()!)),
        "stripBrackets" => ConnectionParser.StripBrackets(i.GetString()!),
        "splitHostPort" => SplitHostPort(i.GetString()!),
        "looksLikeHost" => ConnectionParser.LooksLikeHost(i.GetString()!),
        "buildHostSpec" => BuildHostSpec(i),
        "maskSecret" => ConnectionParser.MaskSecret(
            i.ValueKind == JsonValueKind.String ? i.GetString()! : i.GetProperty("s").GetString()!),
        "needsParseReminder" => ConnectionParser.NeedsParseReminder(
            i.GetProperty("conn").GetString()!, i.GetProperty("user").GetString()!,
            i.GetProperty("host").GetString()!, i.GetProperty("port").GetString()!),
        "buildFillPlan" => FillPlanDict(i),
        "applyHostToPath" => CopyPlanner.ApplyHostToPath(
            i.GetProperty("path").GetString()!, i.GetProperty("hostSpec").GetString()!),
        "deriveDirection" => CopyPlanner.DeriveDirection(
            i.GetProperty("src").GetString()!, i.GetProperty("dst").GetString()!).ToString(),
        "resolveDirectRoute" => CopyPlanner.ResolveDirectRoute(
            i.GetProperty("direct").GetBoolean(), i.GetProperty("local").GetBoolean(),
            i.GetProperty("resume").GetBoolean(), Flavor(i.GetProperty("flavor").GetString()!)).ToString(),
        "browseHostPlan" => BrowseDict(CopyPlanner.BrowseHostPlan(
            i.GetProperty("field").GetString()!, i.GetProperty("credUser").GetString()!,
            i.GetProperty("credHost").GetString()!, i.GetProperty("credPort").GetString()!,
            Strings(i.GetProperty("otherPaths")), Strings(i.GetProperty("knownHosts")))),
        "validBrowseHost" => CopyPlanner.ValidBrowseHost(
            i.GetProperty("host").GetString()!, Strings(i.GetProperty("knownHosts"))),
        "buildCopyCommand" => CommandBuilder.BuildCopyCommand(
            new CopyConfig(Strings(i.GetProperty("flags"))),
            Params(i, includeBw: true),
            rsyncAvailable: true),
        "buildRelayResumeCommand" => CommandBuilder.BuildRelayResumeCommand(
            Params(i, includeBw: true), i.GetProperty("root").GetString()!),
        "buildRelayCopyCommand" => CommandBuilder.BuildRelayCopyCommand(Params(i)),
        "bwlimitFlag" => CopyPlanner.BwlimitFlag(i.GetProperty("kbps").GetInt32()),
        "parseBwlimitMBps" => CopyPlanner.ParseBwlimitMBps(i.GetProperty("text").GetString()!),
        "startMarkerPath" => LaunchVerdict.StartMarkerPath(i.GetProperty("script").GetString()!),
        "launchStartVerdict" => LaunchVerdict.LaunchStartVerdict(
            i.GetProperty("hasMarker").GetBoolean(), i.GetProperty("waited").GetInt32()).ToString(),
        "launchNotStartedNotice" => LaunchVerdict.LaunchNotStartedNotice(i.GetProperty("script").GetString()!),
        "launchOpenFailedNotice" => LaunchVerdict.LaunchOpenFailedNotice(i.GetProperty("script").GetString()!),
        "splitRemoteSpec" => SplitRemoteSpec(i.GetProperty("p").GetString()!),
        "splitRemotePath" => SplitRemotePath(i.GetProperty("p").GetString()!),
        "remoteJoin" => PathSyntax.RemoteJoin(
            i.GetProperty("base").GetString()!, i.GetProperty("name").GetString()!),
        "remoteParent" => PathSyntax.RemoteParent(i.GetProperty("p").GetString()!),
        "splitDirAndName" => DirName(i.GetProperty("p").GetString()!),
        "isRemotePath" => PathSyntax.IsRemotePath(i.GetProperty("p").GetString()!),
        "safeFileComponent" => PathSyntax.SafeFileComponent(i.GetProperty("name").GetString()!),
        "humanSize" => Formatting.HumanSize(i.GetProperty("bytes").GetInt64()),
        "shortHash" => Formatting.ShortHash(i.GetProperty("s").GetString()!),
        "dirLabel" => PathSyntax.DirLabel(i.GetProperty("path").GetString()!),
        "passwordNotice" => CopyPlanner.PasswordNotice(Info(i.GetProperty("info"))),
        "advancedSummary" => CopyPlanner.AdvancedSummary(
            i.GetProperty("preserve").GetBoolean(), i.GetProperty("resume").GetBoolean(),
            i.GetProperty("bw").GetString()!),
        "parseRsyncFlavor" => CopyPlanner.ParseRsyncFlavor(i.GetProperty("output").GetString()!).ToString(),
        "parseCopyLogOutcome" => OutcomeDict(CopyPlanner.ParseCopyLogOutcome(i.GetProperty("text").GetString()!)),
        "debugLogDecision" => LoggingPolicy.Decide(
            i.GetProperty("size").GetInt32(), i.GetProperty("limit").GetInt32()).ToString(),
        "rotatedLogPath" => LoggingPolicy.RotatedLogPath(i.GetProperty("path").GetString()!),
        "buildDirectProbeCommand" => CommandBuilder.BuildDirectProbeCommand(Params(i)),
        "buildLocalProbeCommand" => CommandBuilder.BuildLocalProbeCommand(
            i.GetProperty("host").GetString()!, i.GetProperty("port").GetString()!),
        "defaultConfigJSON" => ConfigDefaults.DefaultTools().Select(t => new Dictionary<string, object>
        {
            ["name"] = t.Name, ["cmd"] = t.Cmd,
            ["args"] = t.Args, ["env"] = t.Env,
        }).ToList(),
        _ => throw new InvalidOperationException($"未分发的 golden fn: {fn}"),
    };

    private static IReadOnlyList<string> Strings(JsonElement a) =>
        a.EnumerateArray().Select(x => x.GetString()!).ToList();

    private static CopyParams Params(JsonElement i, bool includeBw = false) => new(
        i.GetProperty("source").GetString()!, i.GetProperty("target").GetString()!,
        i.TryGetProperty("preserve", out var p) && p.GetBoolean(),
        i.TryGetProperty("resume", out var r) && r.GetBoolean(),
        includeBw && i.TryGetProperty("bwlimitKbps", out var b) ? b.GetInt32() : 0);

    private static ConnectionInfo Info(JsonElement i) => new(
        i.GetProperty("user").GetString()!,
        // B1 基线刻意脱敏：input 不带 password，但输出证明源串含密码；占位即可触发该分支
        i.TryGetProperty("password", out var pw) ? pw.GetString()! : "x",
        i.GetProperty("host").GetString()!, i.GetProperty("port").GetString()!);

    private static RsyncFlavor Flavor(string s) => s switch
    {
        "full" => RsyncFlavor.full, "openRsync" => RsyncFlavor.openRsync, _ => RsyncFlavor.none
    };

    private static Dictionary<string, object> SplitHostPort(string s)
    {
        var (h, p) = ConnectionParser.SplitHostPort(s);
        return new() { ["host"] = h, ["port"] = p };
    }

    private static string BuildHostSpec(JsonElement i) => ConnectionParser.BuildHostSpec(new ConnectionInfo(
        i.GetProperty("user").GetString()!, "", i.GetProperty("host").GetString()!, i.GetProperty("port").GetString()!));

    private static Dictionary<string, object> FillPlanDict(JsonElement i)
    {
        var e = i.GetProperty("empty");
        var trigger = i.GetProperty("trigger").GetString() switch
        {
            "source" => TriggerField.source, "target" => TriggerField.target,
            "conn" => TriggerField.conn, "host" => TriggerField.host, _ => TriggerField.none
        };
        var plan = CopyPlanner.BuildFillPlan(trigger, i.GetProperty("spec").GetString()!,
            e.GetProperty("source").GetBoolean(), e.GetProperty("target").GetBoolean(),
            e.GetProperty("conn").GetBoolean(), e.GetProperty("host").GetBoolean(),
            e.GetProperty("user").GetBoolean());
        var d = new Dictionary<string, object>();
        if (plan.SourceValue is not null) d["source"] = plan.SourceValue;
        if (plan.TargetValue is not null) d["target"] = plan.TargetValue;
        if (plan.ConnValue is not null) d["conn"] = plan.ConnValue;
        if (plan.HostValue is not null) d["host"] = plan.HostValue;
        if (plan.UserValue is not null) d["user"] = plan.UserValue;
        return d;
    }

    private static Dictionary<string, object> BrowseDict(BrowseHostPlan b) => new()
    {
        ["hostSpec"] = b.HostSpec, ["startPath"] = b.StartPath, ["error"] = b.Error, ["note"] = b.Note
    };

    private static Dictionary<string, object> OutcomeDict(CopyOutcome o)
    {
        var d = new Dictionary<string, object> { ["started"] = o.Started, ["finished"] = o.Finished };
        if (o.ExitCode is not null) d["exitCode"] = o.ExitCode.Value;
        return d;
    }

    private static object SplitRemoteSpec(string s)
    {
        var v = PathSyntax.SplitRemoteSpec(s);
        return v is null ? new Dictionary<string, object>()
            : new Dictionary<string, object> { ["host"] = v.Value.Host, ["port"] = v.Value.Port, ["path"] = v.Value.Path };
    }

    private static object SplitRemotePath(string s)
    {
        var v = PathSyntax.SplitRemotePath(s);
        return v is null ? new Dictionary<string, object>()
            : new Dictionary<string, object> { ["host"] = v.Value.Host, ["path"] = v.Value.Path };
    }

    private static object DirName(string s)
    {
        var (dir, name) = PathSyntax.SplitDirAndName(s);
        return new Dictionary<string, object> { ["dir"] = dir, ["name"] = name };
    }
}
