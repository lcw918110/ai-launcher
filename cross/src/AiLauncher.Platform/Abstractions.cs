using AiLauncher.Core;

namespace AiLauncher.Platform;

// §3 平台适配器接口：Core 依赖的唯一抽象；业务代码只见接口，不见 OS 判断。

public interface IPlatformServices
{
    string HomeDirectory { get; }
    string TempDirectory { get; }
    string ConfigDirectory { get; }
    char PathSeparator { get; }
    string ShellCommand { get; }
}

public sealed record LaunchOptions(
    bool AutoCloseOnSuccess,
    string LogPath,
    string StartNote,
    string MarkerPath,
    IReadOnlyDictionary<string, string> Env,
    IReadOnlyList<string> Args);

public interface ITerminalLauncher
{
    LaunchReport Launch(string workingDir, string cmdLine, LaunchOptions opt);
    string Describe();
}

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

public interface IProcessRunner
{
    ProcessResult Run(string file, IReadOnlyList<string> args, int timeoutMs = 10000);
}

public interface IFileSystem
{
    bool Exists(string path);
    string ReadText(string path);
    void WriteText(string path, string content);
    long Size(string path);
    DateTimeOffset? ModificationTime(string path);
    IReadOnlyList<string> List(string dir);
    void Delete(string path);
}

public interface IConfigStore
{
    T Load<T>(string name);
    void Save<T>(string name, T value);
}

public interface ILogger { void Log(string message); }
public interface IClipboard { void SetText(string s); string GetText(); }
public interface IDialogService { Task<string> PickDirectoryAsync(string message); void Reveal(string path); }
public interface INotifier { void Alert(string title, string body, params string[] buttons); void Toast(string body); }
public interface ITimerService { IDisposable After(TimeSpan delay, Action callback); }

// §2.4 脚本方言：Core 不碰，平台各实现一套
public interface IScriptBuilder
{
    string Quote(string s);                       // 命令参数转义
    string EnvExport(IReadOnlyDictionary<string, string> env);
    string BuildLaunchLine(string dir, string cmd, IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string> env);
    string BuildCommandScript(string cmdLine, IReadOnlyList<string> pathPrepend,
        bool autoCloseOnSuccess, string logPath = "", string startNote = "", string markerPath = "");
}

public sealed record ToolResolution(string Executable, IReadOnlyList<string> PrefixArgs,
    string PathStyle, string MissingHint);

public interface IToolchainAdapter
{
    ToolResolution Resolve(string logicalTool);   // "ssh"/"scp"/"rsync"/"tar"
    string ToLocalPath(string userPath);
}
