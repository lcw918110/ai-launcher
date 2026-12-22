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

// 一次启动的结果（值类型，避免全局可变状态串味）；open 提交成功 ≠ 脚本真的跑了
public sealed record LaunchReport(bool OpenSubmitted, string ScriptPath, string MarkerPath)
{
    public static LaunchReport Submitted(string scriptPath) =>
        new(true, scriptPath, LaunchVerdict.StartMarkerPath(scriptPath));
    public static LaunchReport OpenFailed(string scriptPath) =>
        new(false, scriptPath, LaunchVerdict.StartMarkerPath(scriptPath));
    public string OpenFailedNotice => OpenSubmitted ? "" : LaunchVerdict.LaunchOpenFailedNotice(ScriptPath);
}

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

// 配置里的 dirs / tools / pathPrepend / copy.defaultFlags（原版 loadConfig/loadPathPrepend/loadCopyConfig）
public sealed record AppConfig(
    IReadOnlyList<string> Dirs,
    IReadOnlyList<ToolConfig> Tools,
    IReadOnlyList<string> PathPrepend,
    IReadOnlyList<string> CopyDefaultFlags);

// 免密主机（原版 SSHHost：host 为实际连接地址 HostName，无 HostName 时为 Host 别名）
public sealed record SshHost(string Host, string User)
{
    public string Display => User.Length == 0 ? Host : User + "@" + Host;
    public string Spec => Display;
}

// 开始拷贝前的表单校验与归一化结果（原版 makeCopyParams）
public sealed record CopyPrepResult(CopyParams Params, CopyDirection Direction, string Error);
