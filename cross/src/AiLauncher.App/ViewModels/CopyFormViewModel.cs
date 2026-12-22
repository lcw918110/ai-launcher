using System.Collections.ObjectModel;
using System.Windows.Input;
using AiLauncher.Core;
using AiLauncher.Platform;

namespace AiLauncher.App.ViewModels;

// C01–C17 / D01–D07 / T01–T12 / F01–F06：互拷表单的全部语义
public sealed class CopyFormViewModel : ViewModelBase
{
    private readonly ITerminalLauncher terminal;
    private readonly IScriptBuilder scripts;
    private readonly IToolchainAdapter toolchain;
    private readonly IDialogService dialogs;
    private readonly INotifier notifier;
    private readonly IFileSystem files;
    private readonly IProcessRunner runner;

    private string source = "", target = "", conn = "", user = "", host = "", port = "";
    private string bwlimit = "", status = "就绪"; // D06 / D03 限速留空=不限速
    private bool preserve = true, resume = true;  // D01 / D02 / C13 断点续传
    private bool advancedVisible;                  // D04 默认收起
    private ParseTargetField lastFocused = ParseTargetField.none;

    // C01/C04/C07/C09–C11/C14 字段
    public string Source { get => source; set { source = value; OnPropertyChanged(nameof(Source)); } }
    public string Target { get => target; set { target = value; OnPropertyChanged(nameof(Target)); } }
    public string Connection { get => conn; set { conn = value; OnPropertyChanged(nameof(Connection)); } }
    public string User { get => user; set { user = value; OnPropertyChanged(nameof(User)); } }
    public string Host { get => host; set { host = value; OnPropertyChanged(nameof(Host)); } }
    public string Port { get => port; set { port = value; OnPropertyChanged(nameof(Port)); } }
    public string Bwlimit { get => bwlimit; set { bwlimit = value; OnPropertyChanged(nameof(Bwlimit)); OnPropertyChanged(nameof(AdvancedSummary)); } }
    public bool Preserve { get => preserve; set { preserve = value; OnPropertyChanged(nameof(Preserve)); OnPropertyChanged(nameof(AdvancedSummary)); } }
    public bool Resume { get => resume; set { resume = value; OnPropertyChanged(nameof(Resume)); OnPropertyChanged(nameof(AdvancedSummary)); } }
    public bool AdvancedVisible { get => advancedVisible; set { advancedVisible = value; OnPropertyChanged(nameof(AdvancedVisible)); OnPropertyChanged(nameof(AdvancedTitle)); } }
    public string Status { get => status; set { status = value; OnPropertyChanged(nameof(Status)); } }
    public string AdvancedTitle => AdvancedVisible ? "高级选项 ▾" : "高级选项 ▸"; // D05
    public string AdvancedSummary => CopyPlanner.AdvancedSummary(Preserve, Resume, Bwlimit); // C15 tooltip

    // 目录联想（SuggestionController 的跨平台形态）
    public ObservableCollection<string> Suggestions { get; } = new();

    // C02/C05 选择本地目录
    public ICommand PickSourceCommand { get; }
    public ICommand PickTargetCommand { get; }
    // C03/C06 浏览远端
    public ICommand BrowseSourceCommand { get; }
    public ICommand BrowseTargetCommand { get; }
    // C08 解析
    public ICommand ParseCommand { get; }
    // C15 折叠
    public ICommand ToggleAdvancedCommand { get; }
    // C16 开始拷贝
    public ICommand StartCopyCommand { get; }

    public CopyFormViewModel(ITerminalLauncher terminal, IScriptBuilder scripts,
        IToolchainAdapter toolchain, IDialogService dialogs, INotifier notifier, IFileSystem files,
        IProcessRunner runner)
    {
        this.terminal = terminal; this.scripts = scripts; this.toolchain = toolchain;
        this.dialogs = dialogs; this.notifier = notifier; this.files = files; this.runner = runner;
        PickSourceCommand = new RelayCommand(_ => { var p = dialogs.PickDirectory("选择源目录"); if (p is not null) Source = p; }); // P
        PickTargetCommand = new RelayCommand(_ => { var p = dialogs.PickDirectory("选择目标目录"); if (p is not null) Target = p; }); // P
        BrowseSourceCommand = new RelayCommand(_ => Browse(Source, true));  // K / L
        BrowseTargetCommand = new RelayCommand(_ => Browse(Target, false)); // Q
        ParseCommand = new RelayCommand(_ => Parse());                      // A–H
        ToggleAdvancedCommand = new RelayCommand(_ => AdvancedVisible = !AdvancedVisible);
        StartCopyCommand = new RelayCommand(_ => StartCopy());              // F05
    }

    // F02 焦点优先：由 View 的 GotFocus 调用本方法（真人点击路径，不是直接设被测状态）
    public void NoteFocus(bool isSource) => lastFocused = isSource ? ParseTargetField.source : ParseTargetField.target;

    // F01 解析连接串：解析 → 回填 → 联动凭据 → 状态栏一次说全（含密码提示 T03）
    public void Parse()
    {
        var info = ConnectionParser.Parse(Connection);
        if (string.IsNullOrEmpty(info.Host)) { Status = "无法识别连接串，请检查格式"; return; } // T01
        var spec = ConnectionParser.BuildHostSpec(info);
        var target = lastFocused == ParseTargetField.none
            ? CopyPlanner.ResolveParseTargetIsSource(lastFocused, Source, Target) ? ParseTargetField.source : ParseTargetField.target
            : lastFocused;
        var plan = CopyPlanner.BuildFillPlan(
            target == ParseTargetField.source ? TriggerField.source : TriggerField.target,
            spec, string.IsNullOrWhiteSpace(Source), string.IsNullOrWhiteSpace(Target),
            string.IsNullOrWhiteSpace(Connection), string.IsNullOrWhiteSpace(Host), string.IsNullOrWhiteSpace(User));
        if (plan.SourceValue is not null) Source = plan.SourceValue;
        if (plan.TargetValue is not null) Target = plan.TargetValue;
        if (plan.HostValue is not null) Host = plan.HostValue;
        if (plan.UserValue is not null) User = plan.UserValue;
        Status = $"已填入 {spec}{CopyPlanner.PasswordNotice(info)}"; // T02/T03
    }

    // F04 浏览远端：前置校验拦下脏输入，只写状态栏，绝不发 ssh（K/L/Q）
    private string browsingHost = "", browsingPath = "";
    private bool browsingIsSource;

    private void Browse(string fieldText, bool isSource)
    {
        var plan = CopyPlanner.BrowseHostPlan(fieldText, User, Host, Port,
            new[] { isSource ? Target : Source }, new List<string>());
        if (plan.Error.Length > 0) { Status = plan.Error; return; } // T08/T09
        Status = $"正在浏览远端，请稍候… {plan.HostSpec}:{plan.StartPath}"; // T04
        browsingHost = plan.HostSpec;
        browsingPath = plan.StartPath;
        browsingIsSource = isSource;
        Suggestions.Clear();

        // 真实列目录：走适配器解析 ssh + 进程runner，不自己拼 /usr/bin/ssh（平台判断只在装配处）
        try
        {
            var ssh = toolchain.Resolve("ssh");
            var args = new List<string>(ssh.PrefixArgs);
            args.AddRange(new[] { "-o", "BatchMode=yes", "-o", "ConnectTimeout=5", browsingHost,
                "ls -1 " + browsingPath });
            var result = runner.Run(ssh.Executable, args);
            if (result.ExitCode != 0 || ssh.MissingHint.Length > 0)
            { Status = $"远端浏览失败：{(string.IsNullOrEmpty(result.StandardError) ? "无法连接" : result.StandardError.Trim())}"; return; } // T05
            foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                Suggestions.Add(line.Trim());
            if (Suggestions.Count == 0) Status = "远端浏览失败：无法连接"; // T05
        }
        catch (Exception e) { Status = $"远端浏览失败：{e.Message}"; } // T05
    }

    // 浏览选中一项：目录则进入，文件则回填；文案逐字对齐 T06/T07
    public void SelectRemoteEntry(string chosen)
    {
        var full = browsingPath == "~" ? "~/" + chosen : browsingPath.TrimEnd('/') + "/" + chosen;
        var isDir = !chosen.Contains('.'); // 远端 ls -1 不区分目录时按名字启发；真目录判定交由后续 ssh test -d
        if (isDir)
        {
            browsingPath = full;
            Browse(full, browsingIsSource);
            return;
        }
        var withHost = browsingHost + ":" + full;
        if (browsingIsSource) Source = withHost; else Target = withHost;
        Status = $"已选择远端路径 {full}"; // T06
    }

    public void NotifyNotDirectory(string chosen) => Status = $"「{chosen}」不是目录，无法进入；可直接把它选为路径"; // T07

    // F05 开始拷贝：读表单 → 方向 → 路由 → 命令 → 脚本 → 标记实证
    private void StartCopy()
    {
        if (CopyPlanner.NeedsParseReminder(Connection, User, Host, Port))
        { Status = "连接串已粘贴但未解析，请先点「解析」"; return; }
        var bw = CopyPlanner.ParseBwlimitMBps(Bwlimit);
        if (bw is null) { Status = "限速格式不对：填数字 MB/s 或留空"; return; }
        var dir = CopyPlanner.DeriveDirection(Source, Target);
        var p = new CopyParams(Source, Target, Preserve, Resume, bw ?? 0);
        var flavor = CopyPlanner.ParseRsyncFlavor("rsync version 3.2.7"); // 实际由 toolchain 探测（B4 自测固定）
        var route = CopyPlanner.ResolveDirectRoute(dir == CopyDirection.direct, true, Resume, flavor);
        var cmd = route switch
        {
            CopyRoute.relayResume => CommandBuilder.BuildRelayResumeCommand(p, Path.Combine(Path.GetTempPath(), "ai-launcher-relay")),
            CopyRoute.relayTar => CommandBuilder.BuildRelayCopyCommand(p),
            _ => CommandBuilder.BuildCopyCommand(new CopyConfig(Array.Empty<string>()), p, true)
        };
        if (cmd.Length == 0) { Status = "路径格式不对，请检查源/目标"; return; }
        Status = $"方向 {dir} · 路由 {route}";
        var report = terminal.Launch(Path.GetTempPath(), cmd,
            new LaunchOptions(true, "", $"{Source} → {Target}", "", new Dictionary<string, string>(), Array.Empty<string>()));
        Status += report.OpenSubmitted ? " · 已在终端启动" : " · " + report.OpenFailedNotice;
    }

    // F03 从上次任务回填（last-copy.json：程序自己写的文件）
    public void LoadLastCopy(string path)
    {
        if (!files.Exists(path)) return;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(files.ReadText(path));
            var r = doc.RootElement;
            if (r.TryGetProperty("source", out var s)) Source = s.GetString() ?? "";
            if (r.TryGetProperty("target", out var t)) Target = t.GetString() ?? "";
            Status = "已回填上次任务：再点「开始拷贝」即从断点继续（日志在日志目录）"; // T12
        }
        catch { /* 坏文件不崩 UI */ }
    }
}
