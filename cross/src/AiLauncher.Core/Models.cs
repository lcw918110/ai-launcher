namespace AiLauncher.Core;

// 对应 Swift Core 的值类型；规则不变，只为 C# 惯用法换签名。

public sealed record ConnectionInfo(
    string User = "",
    string Password = "",
    string Host = "",
    string Port = "");

public sealed record ToolConfig(string Name, string Cmd,
    IReadOnlyList<string> Args = null, IReadOnlyDictionary<string, string> Env = null)
{
    public IReadOnlyList<string> Args { get; } = Args ?? Array.Empty<string>();
    public IReadOnlyDictionary<string, string> Env { get; } = Env ??
        new Dictionary<string, string>();
}

public sealed record CopyConfig(IReadOnlyList<string> DefaultFlags)
{
    public CopyConfig() : this(Array.Empty<string>()) { }
}

public sealed record CopyParams(
    string Source, string Target, bool PreserveAttrs, bool Resume, int BwlimitKbps = 0);

public sealed record BrowseHostPlan(
    string HostSpec, string StartPath, string Error, string Note);

public sealed record CopyOutcome(bool Started, bool Finished, int? ExitCode);

public sealed record FillPlan
{
    public string SourceValue { get; init; }
    public string TargetValue { get; init; }
    public string ConnValue { get; init; }
    public string HostValue { get; init; }
    public string UserValue { get; init; }
}

public enum CopyDirection { push, pull, direct, local }
public enum CopyRoute { direct, relayResume, relayTar, unreachable }
public enum RsyncFlavor { none, openRsync, full }
public enum LaunchStart { started, waiting, notStarted }
public enum TriggerField { source, target, conn, host, none }
public enum ParseTargetField { none, source, target }
public enum DebugLogDecision { append, rotate }
