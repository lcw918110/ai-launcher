using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Input;
using AiLauncher.Core;
using AiLauncher.Platform;

namespace AiLauncher.App.ViewModels;

// C01–C17 / D01–D07 / T01–T12 / F01–F07：互拷表单的全部语义
public sealed class CopyFormViewModel : ViewModelBase
{
    private readonly ITerminalLauncher terminal;
    private readonly IScriptBuilder scripts;
    private readonly IToolchainAdapter toolchain;
    private readonly IDialogService dialogs;
    private readonly INotifier notifier;
    private readonly IFileSystem files;
    private readonly IProcessRunner runner;
    private readonly IPlatformServices platform;
    private readonly string memoryPath;
    private readonly string logDir;
    private readonly string relayRoot;
    private readonly int launchWaitMs;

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

    // 目录联想 / 远端目录列表（SuggestionController 的跨平台形态）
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
    // 远端浏览列表：点条目 / 选当前目录为路径
    public ICommand SelectSuggestionCommand { get; }
    public ICommand UseRemoteDirCommand { get; }

    public CopyFormViewModel(ITerminalLauncher terminal, IScriptBuilder scripts,
        IToolchainAdapter toolchain, IDialogService dialogs, INotifier notifier, IFileSystem files,
        IProcessRunner runner, IPlatformServices platform, string memoryPath = "", string logDir = "",
        int launchWaitMs = 3000)
    {
        this.terminal = terminal; this.scripts = scripts; this.toolchain = toolchain;
        this.dialogs = dialogs; this.notifier = notifier; this.files = files; this.runner = runner;
        this.platform = platform;
        this.memoryPath = memoryPath.Length > 0 ? memoryPath
            : Path.Combine(platform.ConfigDirectory, "last-copy.json");
        this.logDir = logDir.Length > 0 ? logDir
            : Path.Combine(platform.TempDirectory, "ai-launcher-logs");
        relayRoot = Path.Combine(platform.TempDirectory, "ai-launcher-relay");
        this.launchWaitMs = launchWaitMs;
        PickSourceCommand = new RelayCommand(_ => PickInto(true));  // P
        PickTargetCommand = new RelayCommand(_ => PickInto(false)); // P
        BrowseSourceCommand = new RelayCommand(_ => Browse(Source, true));  // K / L
        BrowseTargetCommand = new RelayCommand(_ => Browse(Target, false)); // Q
        ParseCommand = new RelayCommand(_ => Parse());                      // A–H
        ToggleAdvancedCommand = new RelayCommand(_ => AdvancedVisible = !AdvancedVisible);
        StartCopyCommand = new RelayCommand(_ => StartCopy());              // F05
        SelectSuggestionCommand = new RelayCommand(p => { if (p is string s) SelectRemoteEntry(s); });
        UseRemoteDirCommand = new RelayCommand(_ => UseRemoteDir());
    }

    // F02 焦点优先：由 View 的 GotFocus 调用本方法（真人点击路径，不是直接设被测状态）
    public void NoteFocus(bool isSource) => lastFocused = isSource ? ParseTargetField.source : ParseTargetField.target;

    // C02/C05 选目录：真实系统对话框（自测注入桩）
    private async void PickInto(bool isSource)
    {
        var p = await dialogs.PickDirectoryAsync(isSource ? "选择源目录" : "选择目标目录");
        if (string.IsNullOrEmpty(p)) return;
        if (isSource) Source = p; else Target = p;
    }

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
        lastFocused = isSource ? ParseTargetField.source : ParseTargetField.target;
        browsingHost = plan.HostSpec;
        browsingPath = plan.StartPath;
        browsingIsSource = isSource;
        Status = $"正在浏览远端，请稍候… {plan.HostSpec}:{plan.StartPath}"; // T04
        Suggestions.Clear();
        var hostSpec = plan.HostSpec;
        var path = plan.StartPath;
        var ctx = SynchronizationContext.Current; // UI 线程有；自测控制台为 null
        Task.Run(() =>
        {
            var (ok, output, error) = ListRemote(hostSpec, path);
            void Apply()
            {
                if (browsingHost != hostSpec || browsingPath != path) return; // 用户已切到别处
                if (!ok) { Status = $"远端浏览失败：{(error.Length == 0 ? "无法连接" : error)}"; return; } // T05
                foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var e = line.Trim();
                    if (e.Length > 0) Suggestions.Add(e);
                }
                Status = Suggestions.Count == 0
                    ? $"远端目录为空：{path}（可直接选为远端路径）"
                    : $"已列出 {path}：共 {Suggestions.Count} 项（目录以 / 结尾）";
            }
            if (ctx is not null) ctx.Post(_ => Apply(), null); else Apply();
        });
    }

    private (bool ok, string output, string error) ListRemote(string hostSpec, string path)
    {
        try
        {
            var ssh = toolchain.Resolve("ssh");
            if (ssh.MissingHint.Length > 0) return (false, "", ssh.MissingHint);
            var (hostPart, port) = ConnectionParser.SplitHostPort(hostSpec);
            var args = new List<string>(ssh.PrefixArgs) { "-o", "BatchMode=yes", "-o", "ConnectTimeout=8" };
            if (port.Length > 0) { args.Add("-p"); args.Add(port); }
            args.Add(ConnectionParser.StripBrackets(hostPart.Length == 0 ? hostSpec : hostPart));
            args.Add("ls -1p " + RemotePathArg(path));
            var r = runner.Run(ssh.Executable, args, 12000);
            if (r.ExitCode != 0) return (false, "", r.StandardError.Trim());
            return (true, r.StandardOutput, "");
        }
        catch (Exception e) { return (false, "", e.Message); }
    }

    // 远端路径作为 shell 参数（~ 单独处理，与旧版 remotePathArg 一致）
    private string RemotePathArg(string p)
    {
        if (p == "~") return "~";
        if (p.StartsWith("~/")) return "~" + scripts.Quote(p[1..]);
        return scripts.Quote(p.Length == 0 ? "~" : p);
    }

    // 浏览选中一项：目录（ls -1p 带 /）则进入，文件则回填；文案逐字对齐 T06/T07
    public void SelectRemoteEntry(string chosen)
    {
        var isDir = chosen.EndsWith("/");
        var name = chosen.TrimEnd('/');
        var full = browsingPath == "~" ? "~/" + name
            : browsingPath == "/" ? "/" + name
            : browsingPath.TrimEnd('/') + "/" + name;
        if (isDir)
        {
            Browse(browsingHost + ":" + full, browsingIsSource);
            return;
        }
        var withHost = browsingHost + ":" + full;
        if (browsingIsSource) Source = withHost; else Target = withHost;
        Status = $"已选择远端路径 {full}"; // T06
    }

    // 把「当前列出的目录」直接选为远端路径
    private void UseRemoteDir()
    {
        if (browsingHost.Length == 0) { Status = "请先浏览远端目录"; return; }
        var withHost = browsingHost + ":" + browsingPath;
        if (browsingIsSource) Source = withHost; else Target = withHost;
        Status = $"已选择远端路径 {browsingPath}";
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
        SaveLastCopy(p); // F03
        var logPath = CopyLogs.CopyLogPath(p, logDir);
        var flavor = DetectRsyncFlavor();
        if (dir == CopyDirection.direct) { StartDirectCopy(p, logPath, flavor); return; }

        var cmd = CommandBuilder.BuildCopyCommand(new CopyConfig(Array.Empty<string>()), p,
            flavor != RsyncFlavor.none, logPath, flavor == RsyncFlavor.full, flavor == RsyncFlavor.full);
        if (cmd.Length == 0) { Status = "无法拼接命令，请检查路径格式"; return; }
        var note = dir == CopyDirection.local
            ? "本地拷贝：进行中…（Terminal 窗口查看进度）"
            : "进行中…（Terminal 窗口查看进度）";
        // 降级/受限要明说，不能静默（scp 没有断点续传，openrsync 没有进度与明细日志）
        if (dir != CopyDirection.local)
        {
            if (flavor == RsyncFlavor.none) note += "（本机无 rsync，已降级 scp，断点续传不可用）";
            else if (flavor == RsyncFlavor.openRsync) note += "（系统自带 openrsync：无单行进度与明细日志，续传仍可用）";
        }
        note += " 日志：" + Path.GetFileName(logPath);
        LaunchCopyScript(cmd, note, logPath, p);
    }

    // 双远端：先实测「源机 → 目标机」免密直连，不通再按 rsync 能力选两段续传 / tar 流
    private void StartDirectCopy(CopyParams p, string logPath, RsyncFlavor flavor)
    {
        var directOK = RunProbe(CommandBuilder.BuildDirectProbeCommand(p));
        var localOK = false;
        if (!directOK && PathSyntax.SplitRemoteSpec(p.Source) is { } s && PathSyntax.SplitRemoteSpec(p.Target) is { } t)
            localOK = RunProbe(CommandBuilder.BuildLocalProbeCommand(s.Host, s.Port)) &&
                      RunProbe(CommandBuilder.BuildLocalProbeCommand(t.Host, t.Port));
        var route = CopyPlanner.ResolveDirectRoute(directOK, localOK, p.Resume, flavor);
        switch (route)
        {
            case CopyRoute.unreachable:
                Status = "两端都不可达：源机到不了目标机，本机也登不上其中一端（先确认免密与网络）";
                return;
            case CopyRoute.direct:
            {
                var cmd = CommandBuilder.BuildCopyCommand(new CopyConfig(Array.Empty<string>()), p,
                    flavor != RsyncFlavor.none, logPath, flavor == RsyncFlavor.full, flavor == RsyncFlavor.full);
                if (cmd.Length == 0) { Status = "无法拼接命令，请检查路径格式"; return; }
                LaunchCopyScript(cmd, "直连：在源机执行 rsync（源机→目标机免密已实测通过）", logPath, p);
                return;
            }
            case CopyRoute.relayResume:
            {
                var cmd = CommandBuilder.BuildRelayResumeCommand(p, relayRoot, logPath,
                    flavor == RsyncFlavor.full, flavor == RsyncFlavor.full);
                if (cmd.Length == 0) { Status = "中转命令拼装失败，请检查两端路径"; return; }
                LaunchCopyScript(cmd,
                    "直连不通，已自动改走本机中转（两段 rsync）：源机 → 本机暂存 → 目标机，中断后再点一次即续传",
                    logPath, p);
                return;
            }
            default:
            {
                var cmd = CommandBuilder.BuildRelayCopyCommand(p);
                if (cmd.Length == 0) { Status = "中转命令拼装失败，请检查两端路径"; return; }
                const string tarNote = "（此路径下「保留属性」「断点续传」「限速」均不适用，tar 按默认行为搬运）";
                var note = !p.Resume
                    ? "直连不通，已自动改走本机中转（tar 流）：不占本地磁盘，但未勾「断点续传」故中断要重来 " + tarNote
                    : "直连不通，已自动改走本机中转（tar 流）：本机无可用 rsync，不占盘但不可续传 " + tarNote;
                LaunchCopyScript(cmd, note, logPath, p);
                return;
            }
        }
    }

    private bool RunProbe(string line) =>
        ShellRunner.RunLine(runner, platform, line).ExitCode == 0;

    private RsyncFlavor DetectRsyncFlavor()
    {
        try
        {
            var r = toolchain.Resolve("rsync");
            if (r.MissingHint.Length > 0) return RsyncFlavor.none;
            var args = new List<string>(r.PrefixArgs) { "--version" };
            var v = runner.Run(r.Executable, args);
            if (v.ExitCode != 0) return RsyncFlavor.none;
            return CopyPlanner.ParseRsyncFlavor(v.StandardOutput + "\n" + v.StandardError);
        }
        catch { return RsyncFlavor.none; }
    }

    private void LaunchCopyScript(string cmd, string note, string logPath, CopyParams p)
    {
        Status = note;
        var report = terminal.Launch(platform.TempDirectory, cmd,
            new LaunchOptions(true, logPath, $"{p.Source} → {p.Target}", "",
                new Dictionary<string, string>(), Array.Empty<string>()));
        if (!report.OpenSubmitted) { Status = report.OpenFailedNotice; return; }
        // 启动实证：open 成功 ≠ 脚本跑了，必须等 .started 标记（三平台同一模型）
        Status = WaitForMarker(report.MarkerPath, launchWaitMs)
            ? note + " · 已在终端启动（已实证）"
            : LaunchVerdict.LaunchNotStartedNotice(report.ScriptPath);
    }

    private bool WaitForMarker(string markerPath, int timeoutMs)
    {
        var waited = 0;
        while (true)
        {
            if (markerPath.Length > 0 && files.Exists(markerPath)) return true;
            if (waited >= timeoutMs) return false;
            Thread.Sleep(50);
            waited += 50;
        }
    }

    // F03 上次任务落盘/回填（last-copy.json：程序自己写的文件，格式与旧版一致）
    private void SaveLastCopy(CopyParams p)
    {
        if (memoryPath.Length == 0) return;
        try
        {
            var dict = new Dictionary<string, object>
            {
                ["source"] = p.Source,
                ["target"] = p.Target,
                ["preserveAttrs"] = p.PreserveAttrs,
                ["resume"] = p.Resume,
                ["bwlimitMBps"] = Bwlimit.Trim(),
            };
            files.WriteText(memoryPath, JsonSerializer.Serialize(dict,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* 落盘失败不影响本次拷贝 */ }
    }

    public void LoadLastCopy(string path = "")
    {
        var p = path.Length > 0 ? path : memoryPath;
        if (p.Length == 0 || !files.Exists(p)) return;
        try
        {
            using var doc = JsonDocument.Parse(files.ReadText(p));
            var r = doc.RootElement;
            var s = r.TryGetProperty("source", out var sv) ? sv.GetString() ?? "" : "";
            var t = r.TryGetProperty("target", out var tv) ? tv.GetString() ?? "" : "";
            if (s.Length == 0 && t.Length == 0) return;
            Source = s;
            Target = t;
            if (r.TryGetProperty("preserveAttrs", out var pv) && pv.ValueKind is JsonValueKind.True or JsonValueKind.False)
                Preserve = pv.GetBoolean();
            if (r.TryGetProperty("resume", out var rv) && rv.ValueKind is JsonValueKind.True or JsonValueKind.False)
                Resume = rv.GetBoolean();
            if (r.TryGetProperty("bwlimitMBps", out var bv) && bv.ValueKind == JsonValueKind.String)
                Bwlimit = bv.GetString() ?? "";
            Status = "已回填上次任务：再点「开始拷贝」即从断点继续（日志在日志目录）"; // T12
        }
        catch { /* 坏文件不崩 UI */ }
    }
}
