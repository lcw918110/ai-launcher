using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Input;
using AiLauncher.Core;
using AiLauncher.Platform;

namespace AiLauncher.App.ViewModels;

// C01–C17 / D01–D07 / T01–T12 / F01–F07：互拷表单的全部语义（对齐原版 CopyForm.swift / CopyRunner.swift）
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
    private readonly IClipboard clipboard;
    private readonly string memoryPath;
    private readonly string logDir;
    private readonly string relayRoot;
    private readonly string configPath;
    private readonly string sshConfigPath;
    private readonly int launchWaitMs;
    private readonly int pollMs;
    private readonly SynchronizationContext ui;

    private string source = "", target = "", conn = "", user = "", host = "", port = "";
    private string bwlimit = "", status = "就绪"; // D06 / D03 限速留空=不限速
    private bool preserve = true, resume = true;  // D01 / D02 / C13 断点续传
    private bool advancedVisible;                  // D04 默认收起
    private bool isBusy;                           // 直连探测期间禁用开始按钮
    private ParseTargetField lastFocused = ParseTargetField.none;
    private TriggerField lastEdited = TriggerField.none;
    private string pickedText;
    private TriggerField lastPickedField = TriggerField.none;
    private CancellationTokenSource suggestCts;

    // 免密主机（~/.ssh/config）缓存
    private IReadOnlyList<SshHost> sshHosts = Array.Empty<SshHost>();
    private DateTimeOffset? sshHostsMTime;
    private bool sshHostsLoaded;
    private int hostSuggestionIndex = -1;

    // 浏览远端状态
    private string browsingHost = "", browsingPath = "";
    private bool browsingIsSource;
    private bool isBrowsingRemote;
    private bool remoteVisible;
    private CancellationTokenSource outcomeCts;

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
    public bool IsBusy { get => isBusy; set { isBusy = value; OnPropertyChanged(nameof(IsBusy)); } }
    public bool RemoteVisible { get => remoteVisible; private set { if (remoteVisible == value) return; remoteVisible = value; OnPropertyChanged(nameof(RemoteVisible)); } }
    public string Status { get => status; set { status = value; OnPropertyChanged(nameof(Status)); } }
    public string AdvancedTitle => AdvancedVisible ? "高级选项 ▾" : "高级选项 ▸"; // D05
    public string AdvancedSummary => CopyPlanner.AdvancedSummary(Preserve, Resume, Bwlimit); // C15 tooltip

    // 远端目录列表（浏览远端后逐项显示）
    public ObservableCollection<string> Suggestions { get; } = new();
    // 免密主机联想候选（~/.ssh/config，实时筛选）
    public ObservableCollection<SuggestionRow> HostSuggestions { get; } = new();
    public bool HostSuggestionsVisible => HostSuggestions.Count > 0;

    // C02/C05 选择本地目录 / 文件
    public ICommand PickSourceCommand { get; }
    public ICommand PickTargetCommand { get; }
    public ICommand PickSourceFileCommand { get; }
    public ICommand PickTargetFileCommand { get; }
    // C03/C06 浏览远端
    public ICommand BrowseSourceCommand { get; }
    public ICommand BrowseTargetCommand { get; }
    // C08 解析
    public ICommand ParseCommand { get; }
    // C15 折叠
    public ICommand ToggleAdvancedCommand { get; }
    // C16 开始拷贝
    public ICommand StartCopyCommand { get; }
    // 远端浏览列表：点条目 / 选当前目录为路径 / 上一级
    public ICommand SelectSuggestionCommand { get; }
    public ICommand UseRemoteDirCommand { get; }
    public ICommand RemoteUpCommand { get; }
    // 免密主机联想：点击候选
    public ICommand PickHostSuggestionCommand { get; }

    public CopyFormViewModel(ITerminalLauncher terminal, IScriptBuilder scripts,
        IToolchainAdapter toolchain, IDialogService dialogs, INotifier notifier, IFileSystem files,
        IProcessRunner runner, IPlatformServices platform, string memoryPath = "", string logDir = "",
        int launchWaitMs = 8000, IClipboard clipboard = null, string homeDir = "",
        int pollMs = 2000, string configPath = "")
    {
        this.terminal = terminal; this.scripts = scripts; this.toolchain = toolchain;
        this.dialogs = dialogs; this.notifier = notifier; this.files = files; this.runner = runner;
        this.platform = platform;
        this.clipboard = clipboard ?? new TestClipboard();
        this.memoryPath = memoryPath.Length > 0 ? memoryPath
            : Path.Combine(platform.ConfigDirectory, "last-copy.json");
        this.logDir = logDir.Length > 0 ? logDir : platform.LogDirectory;
        relayRoot = platform.RelayDirectory;
        this.configPath = configPath.Length > 0 ? configPath
            : Path.Combine(platform.ConfigDirectory, "config.json");
        var home = homeDir.Length > 0 ? homeDir : platform.HomeDirectory;
        sshConfigPath = Path.Combine(home, ".ssh", "config");
        this.launchWaitMs = launchWaitMs;
        this.pollMs = pollMs;
        ui = SynchronizationContext.Current;

        PickSourceCommand = new RelayCommand(_ => PickInto(true, false));  // P
        PickTargetCommand = new RelayCommand(_ => PickInto(false, false)); // P
        PickSourceFileCommand = new RelayCommand(_ => PickInto(true, true));
        PickTargetFileCommand = new RelayCommand(_ => PickInto(false, true));
        BrowseSourceCommand = new RelayCommand(_ => Browse(true));  // K / L
        BrowseTargetCommand = new RelayCommand(_ => Browse(false)); // Q
        ParseCommand = new RelayCommand(_ => Parse());              // A–H
        ToggleAdvancedCommand = new RelayCommand(_ => AdvancedVisible = !AdvancedVisible);
        StartCopyCommand = new RelayCommand(_ => StartCopy());      // F05
        SelectSuggestionCommand = new RelayCommand(p => { if (p is string s) SelectRemoteEntry(s); });
        UseRemoteDirCommand = new RelayCommand(_ => UseRemoteDir());
        RemoteUpCommand = new RelayCommand(_ => RemoteUp());
        PickHostSuggestionCommand = new RelayCommand(p => { if (p is string s) PickHostSuggestion(s); });
    }

    private void Post(Action action)
    {
        if (ui is not null) ui.Post(_ => action(), null); else action();
    }

    // F02 焦点优先：由 View 的 GotFocus 调用本方法（真人点击路径，不是直接设被测状态）
    public void NoteFocus(bool isSource) => lastFocused = isSource ? ParseTargetField.source : ParseTargetField.target;

    // 输入框内容变化（由 View 的 TextChanged 调用）：记录触发框 + 去抖后刷新免密主机联想
    public void OnFieldEdited(TriggerField field)
    {
        if (field == TriggerField.source) NoteFocus(true);
        else if (field == TriggerField.target) NoteFocus(false);
        if (field == TriggerField.none) return;
        DismissHostSuggestions();
        var echo = field == lastPickedField && pickedText == FieldText(field);
        lastPickedField = TriggerField.none;
        if (echo) return;
        lastEdited = field;
        var cts = new CancellationTokenSource();
        suggestCts = cts;
        _ = Task.Delay(150, cts.Token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            Post(() => { if (!cts.IsCancellationRequested && lastEdited == field) RefreshHostSuggestions(field); });
        }, TaskScheduler.Default);
    }

    // —— 免密主机联想（~/.ssh/config 实时筛选）——
    public void ReloadSshHostsIfNeeded()
    {
        DateTimeOffset? mtime = null;
        try { mtime = files.Exists(sshConfigPath) ? files.ModificationTime(sshConfigPath) : null; } catch { }
        if (sshHostsLoaded && mtime == sshHostsMTime) return;
        sshHostsMTime = mtime;
        sshHostsLoaded = true;
        try { sshHosts = files.Exists(sshConfigPath) ? SshConfig.Parse(files.ReadText(sshConfigPath)) : Array.Empty<SshHost>(); }
        catch { sshHosts = Array.Empty<SshHost>(); }
        DebugLog.Write($"[互拷] 重载免密主机 {sshHosts.Count} 台");
    }

    private IReadOnlyList<string> KnownHostList()
    {
        ReloadSshHostsIfNeeded();
        var list = new List<string>();
        foreach (var h in sshHosts) { list.Add(h.Host); list.Add(h.Display); }
        return list;
    }

    private string FieldText(TriggerField field) => field switch
        {
            TriggerField.source => Source,
            TriggerField.target => Target,
            TriggerField.conn => Connection,
            _ => "",
        };
    private void RefreshHostSuggestions(TriggerField field)
    {
        var text = FieldText(field);
        var isPathField = field is TriggerField.source or TriggerField.target;
        var query = SshConfig.SuggestionQuery(isPathField, text);
        if (query.Length == 0) { ClearHostSuggestions(); return; }
        ReloadSshHostsIfNeeded();
        var matches = SshConfig.Match(sshHosts, query, 10);
        HostSuggestions.Clear();
        for (var i = 0; i < matches.Count; i++)
            HostSuggestions.Add(new SuggestionRow(matches[i].Display, i == 0));
        hostSuggestionIndex = matches.Count > 0 ? 0 : -1;
        OnPropertyChanged(nameof(HostSuggestionsVisible));
    }

    public void ClearHostSuggestions()
    {
        if (HostSuggestions.Count == 0) return;
        HostSuggestions.Clear();
        hostSuggestionIndex = -1;
        OnPropertyChanged(nameof(HostSuggestionsVisible));
    }

    public void MoveHostSuggestion(int delta)
    {
        if (HostSuggestions.Count == 0) return;
        var cur = hostSuggestionIndex < 0 ? 0 : hostSuggestionIndex;
        var next = Math.Clamp(cur + delta, 0, HostSuggestions.Count - 1);
        for (var i = 0; i < HostSuggestions.Count; i++) HostSuggestions[i].Selected = i == next;
        hostSuggestionIndex = next;
    }

    public void CommitHostSuggestion()
    {
        if (hostSuggestionIndex < 0 || hostSuggestionIndex >= HostSuggestions.Count) return;
        PickHostSuggestion(HostSuggestions[hostSuggestionIndex].Text);
    }

    public void DismissHostSuggestions()
    {
        suggestCts?.Cancel();
        lastEdited = TriggerField.none;
        ClearHostSuggestions();
    }

    // 选中免密主机：按触发框填回，并补空的用户名/主机名（原版 applySSHHostToFields + buildFillPlan）
    public void PickHostSuggestion(string spec)
    {
        var trigger = lastEdited;
        var plan = CopyPlanner.BuildFillPlan(trigger, spec,
            string.IsNullOrWhiteSpace(Source), string.IsNullOrWhiteSpace(Target),
            string.IsNullOrWhiteSpace(Connection), string.IsNullOrWhiteSpace(Host),
            string.IsNullOrWhiteSpace(User));
        if (plan.SourceValue is not null) Source = plan.SourceValue;
        if (plan.TargetValue is not null) Target = plan.TargetValue;
        if (plan.ConnValue is not null) Connection = plan.ConnValue;
        if (plan.HostValue is not null) Host = plan.HostValue;
        if (plan.UserValue is not null) User = plan.UserValue;
        var filled = trigger switch
        {
            TriggerField.source => "源路径前缀",
            TriggerField.target => "目标路径前缀",
            TriggerField.conn => "连接串",
            TriggerField.host => "主机",
            _ => "路径前缀",
        };
        Status = $"已填入{filled} {spec}";
        DebugLog.Write($"[互拷] 免密机器带入: {spec} 触发框={filled}");
        lastPickedField = trigger;
        pickedText = FieldText(trigger);
        DismissHostSuggestions();
    }

    // C02/C05 选本地路径：目录与文件分开（源路径可能是单个文件）
    private async void PickInto(bool isSource, bool isFile)
    {
        var message = (isSource ? "选择源" : "选择目标") + (isFile ? "文件" : "目录");
        var p = isFile ? await dialogs.PickFileAsync(message) : await dialogs.PickDirectoryAsync(message);
        if (string.IsNullOrEmpty(p)) return;
        if (isSource) { Source = p; lastFocused = ParseTargetField.source; }
        else { Target = p; lastFocused = ParseTargetField.target; }
    }

    // F01 解析连接串：解析 → 回填 → 联动凭据 → 路径框按焦点补 host 前缀 → 状态栏一次说全
    public void Parse()
    {
        var raw = Connection.Trim();
        var info = ConnectionParser.Parse(raw);
        if (info.Host.Length == 0)
        {
            Status = "无法识别连接串，请检查格式"; // T01
            DebugLog.Write($"[互拷] 连接串解析失败（长度 {raw.Length}）");
            return;
        }
        User = info.User;
        Host = info.Host;
        Port = info.Port;
        // 密码绝不进路径（rsync 不认 URL 里的密码，还会把明文摊在命令行上）
        var spec = ConnectionParser.BuildHostSpec(new ConnectionInfo(info.User, "", info.Host, info.Port));
        var parsed = $"已解析：{spec}";
        DebugLog.Write($"[互拷] 连接串解析成功: user={info.User} host={info.Host} port={info.Port} pass={ConnectionParser.MaskSecret(info.Password)}");

        var isSource = CopyPlanner.ResolveParseTargetIsSource(lastFocused, Source, Target);
        var filled = CopyPlanner.ApplyHostToPath(isSource ? Source : Target, spec);
        if (isSource) Source = filled; else Target = filled;
        var name = isSource ? "源路径" : "目标路径";
        var hint = lastFocused == ParseTargetField.none ? "（焦点在哪就补哪：点一下路径框再解析）" : "";
        Status = $"{parsed}，已填入{name}：{filled}{hint}{CopyPlanner.PasswordNotice(info)}"; // T02/T03
    }

    // F04 浏览远端：前置校验拦下脏输入 → 询问起始路径 → ssh 列目录（后台）→ 逐层进入/上一级/选为路径
    private async void Browse(bool isSource)
    {
        if (isBrowsingRemote) { Status = "正在浏览远端，请稍候…"; return; }
        var fieldText = isSource ? Source : Target;
        var other = isSource ? Target : Source;
        var plan = CopyPlanner.BrowseHostPlan(fieldText, User, Host, Port, new[] { other }, KnownHostList());
        if (plan.Error.Length > 0)
        {
            Status = plan.Error; // T08/T09
            DebugLog.Write($"[互拷] 浏览远端被前置校验拦下: {plan.Error}");
            return;
        }
        lastFocused = isSource ? ParseTargetField.source : ParseTargetField.target;
        var start = await dialogs.PromptAsync("浏览远端目录",
            $"主机 {plan.HostSpec}\n输入远端起始路径，之后可逐层「进入下一层 / 上一级」", plan.StartPath);
        if (start is null) return; // 取消
        var path = start.Trim();
        if (path.Length == 0) path = "~";
        browsingIsSource = isSource;
        RemoteStep(plan.HostSpec, path, plan.Note);
    }

    // 列「一层」：ssh 放后台线程执行（ConnectTimeout 最长 8 秒，同步跑主线程会卡死窗口）
    private void RemoteStep(string hostSpec, string path, string note = "")
    {
        isBrowsingRemote = true;
        browsingHost = hostSpec;
        browsingPath = path;
        RemoteVisible = false;
        Status = (note.Length == 0 ? "" : note + "；") +
                 $"正在列出远端目录…（{hostSpec}:{path}）"; // T04
        Suggestions.Clear();
        var ctx = ui;
        Task.Run(() =>
        {
            var (ok, output, error) = ListRemote(hostSpec, path);
            void Apply()
            {
                if (browsingHost != hostSpec || browsingPath != path) return; // 用户已切到别处
                isBrowsingRemote = false;
                if (!ok)
                {
                    Status = $"远端浏览失败：{(error.Length == 0 ? "无法连接" : error)}"; // T05
                    DebugLog.Write($"[互拷] 远端浏览失败 host={hostSpec} path={path} err={error}");
                    _ = dialogs.AlertAsync("远端浏览失败",
                        "无法列出远端目录，可能原因：\n· 未配置 ssh 免密（请先 ssh-copy-id 到目标机）\n· 主机/端口错误\n· 网络不通\n\n" +
                        $"错误信息：{error}\n\n你也可以直接在路径框手动填写 user@host:路径。", "知道了");
                    return;
                }
                foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var e = line.Trim();
                    if (e.Length > 0) Suggestions.Add(e);
                }
                RemoteVisible = true;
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

    // 浏览选中一项：目录（ls -1p 带 /）则进入，文件则回填；文案逐字对齐 T06
    public void SelectRemoteEntry(string chosen)
    {
        var isDir = chosen.EndsWith("/");
        var name = chosen.TrimEnd('/');
        var full = PathSyntax.RemoteJoin(browsingPath, name);
        if (isDir)
        {
            RemoteStep(browsingHost, full);
            return;
        }
        var withHost = browsingHost + ":" + full;
        if (browsingIsSource) Source = withHost; else Target = withHost;
        CloseBrowser();
        Status = $"已选择远端路径 {full}"; // T06
        DebugLog.Write($"[互拷] 远端浏览选中 host={browsingHost} path={full}");
    }

    // 把「当前列出的目录」直接选为远端路径
    private void UseRemoteDir()
    {
        if (browsingHost.Length == 0) { Status = "请先浏览远端目录"; return; }
        var withHost = browsingHost + ":" + browsingPath;
        if (browsingIsSource) Source = withHost; else Target = withHost;
        Status = $"已选择远端路径 {browsingPath}";
        CloseBrowser();
    }

    public void CloseBrowser()
    {
        RemoteVisible = false;
        Suggestions.Clear();
        browsingHost = browsingPath = "";
    }

    // 上一级：remoteParent（~ 与 / 到顶不动）
    private void RemoteUp()
    {
        if (browsingHost.Length == 0) { Status = "请先浏览远端目录"; return; }
        RemoteStep(browsingHost, PathSyntax.RemoteParent(browsingPath));
    }

    public void NotifyNotDirectory(string chosen) => Status = $"「{chosen}」不是目录，无法进入；可直接把它选为路径"; // T07

    // F05 开始拷贝：读表单 → 校验/补全 → 方向 → 路由 → 命令 → 脚本 → 轮询日志回收结果
    private async void StartCopy()
    {
        // 连接串粘了却没点「解析」：命令根本不读它，静默开跑等于吞掉用户输入，先拦一下说清楚
        if (CopyPlanner.NeedsParseReminder(Connection, User, Host, Port))
        {
            Status = "连接串还没解析：点「解析」后再开始（否则这次会忽略它）";
            return;
        }
        var prep = CopyPlanner.PrepareCopy(Source, Target, User, Host, Port, Preserve, Resume, Bwlimit);
        if (prep.Error.Length > 0) { Status = prep.Error; return; }
        var p = prep.Params;
        var dir = prep.Direction;
        var cfg = LoadConfig();
        var logPath = CopyLogs.CopyLogPath(p, logDir);
        SaveLastCopy(p); // F03
        var flavor = DetectRsyncFlavor();
        var pathPrepend = cfg.PathPrepend;
        if (dir == CopyDirection.direct) { await StartDirectCopyAsync(p, logPath, flavor, pathPrepend); return; }

        var cmd = CommandBuilder.BuildCopyCommand(new CopyConfig(cfg.CopyDefaultFlags), p,
            flavor != RsyncFlavor.none, logPath, flavor == RsyncFlavor.full, flavor == RsyncFlavor.full);
        if (cmd.Length == 0) { Status = "无法拼接命令，请检查路径格式"; return; }
        DebugLog.Write($"[互拷] 方向={dir} rsync={flavor} 拼装命令: {cmd}");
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
        LaunchCopyScript(cmd, note, logPath, p, pathPrepend);
    }

    // 双远端：后台实测「源机 → 目标机」免密直连（不阻塞界面），不通再按 rsync 能力选两段续传 / tar 流
    private async Task StartDirectCopyAsync(CopyParams p, string logPath, RsyncFlavor flavor, IReadOnlyList<string> pathPrepend)
    {
        IsBusy = true;
        Status = "检测直连：源机 → 目标机 …";
        var directProbe = CommandBuilder.BuildDirectProbeCommand(p);
        DebugLog.Write($"[互拷] 直连探测命令: {directProbe}");
        var directOK = false;
        var localOK = false;
        await Task.Run(() =>
        {
            directOK = RunProbe(directProbe);
            if (!directOK && PathSyntax.SplitRemoteSpec(p.Source) is { } s &&
                PathSyntax.SplitRemoteSpec(p.Target) is { } t)
            {
                // 中转的前提是本机两端都登得上；源机到不了目标机时，只能靠本机各连一次
                localOK = RunProbe(CommandBuilder.BuildLocalProbeCommand(s.Host, s.Port)) &&
                          RunProbe(CommandBuilder.BuildLocalProbeCommand(t.Host, t.Port));
            }
        });
        IsBusy = false;
        var route = CopyPlanner.ResolveDirectRoute(directOK, localOK, p.Resume, flavor);
        var cfg = LoadConfig();
        switch (route)
        {
            case CopyRoute.unreachable:
                Status = "两端都不可达：源机到不了目标机，本机也登不上其中一端（先确认免密与网络）";
                return;
            case CopyRoute.direct:
            {
                var cmd = CommandBuilder.BuildCopyCommand(new CopyConfig(cfg.CopyDefaultFlags), p,
                    flavor != RsyncFlavor.none, logPath, flavor == RsyncFlavor.full, flavor == RsyncFlavor.full);
                if (cmd.Length == 0) { Status = "无法拼接命令，请检查路径格式"; return; }
                DebugLog.Write($"[互拷] 直连（实测通过）: {cmd}");
                LaunchCopyScript(cmd, "直连：在源机执行 rsync（源机→目标机免密已实测通过）", logPath, p, pathPrepend);
                return;
            }
            case CopyRoute.relayResume:
            {
                var cmd = CommandBuilder.BuildRelayResumeCommand(p, relayRoot, logPath,
                    flavor == RsyncFlavor.full, flavor == RsyncFlavor.full);
                if (cmd.Length == 0) { Status = "中转命令拼装失败，请检查两端路径"; return; }
                DebugLog.Write($"[互拷] 续传式中转（直连不通）: {cmd}");
                LaunchCopyScript(cmd,
                    "直连不通，已自动改走本机中转（两段 rsync）：源机 → 本机暂存 → 目标机，中断后再点一次即续传",
                    logPath, p, pathPrepend);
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
                DebugLog.Write($"[互拷] tar 流中转（直连不通）: {cmd}");
                LaunchCopyScript(cmd, note, logPath, p, pathPrepend);
                return;
            }
        }
    }

    private bool RunProbe(string line) =>
        ShellRunner.RunLine(runner, platform, line).ExitCode == 0;

    private AppConfig LoadConfig()
    {
        try { return ConfigLoader.Parse(configPath.Length > 0 && files.Exists(configPath) ? files.ReadText(configPath) : ""); }
        catch { return ConfigLoader.Defaults(); }
    }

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

    private void LaunchCopyScript(string cmd, string note, string logPath, CopyParams p,
        IReadOnlyList<string> pathPrepend)
    {
        outcomeCts?.Cancel();
        var offset = 0;
        try { if (files.Exists(logPath)) offset = files.ReadText(logPath).Length; } catch { }
        Status = note;
        var report = terminal.Launch(platform.TempDirectory, cmd,
            new LaunchOptions(true, logPath, $"{p.Source} → {p.Target}", "",
                new Dictionary<string, string>(), Array.Empty<string>(), pathPrepend));
        if (!report.OpenSubmitted)
        {
            Status = report.OpenFailedNotice;
            if (report.ScriptPath.Length > 0) clipboard.SetText(report.ScriptPath);
            NotifyBlocked("没能打开终端窗口", Status, report.ScriptPath);
            return;
        }
        BeginOutcomeWatch(report, logPath, note, offset);
    }

    // 结果回收：每 2 秒轮询日志新增内容，把退出码写回状态栏（原版 beginOutcomeWatch + pollCopyOutcome）
    private void BeginOutcomeWatch(LaunchReport report, string logPath, string baseStatus, int offset)
    {
        var cts = new CancellationTokenSource();
        outcomeCts = cts;
        var token = cts.Token;
        var startedAt = DateTime.UtcNow;
        var hasStarted = false;
        DebugLog.Write($"[互拷] 开始回收结果: {logPath} 起始 offset={offset}");
        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(pollMs, token).ConfigureAwait(false);
                    string text = "";
                    try
                    {
                        if (files.Exists(logPath))
                        {
                            var all = files.ReadText(logPath);
                            if (all.Length > offset) { text = all[offset..]; offset = all.Length; }
                        }
                    }
                    catch { /* 日志暂不可读时按无新增处理 */ }
                    var outcome = CopyPlanner.ParseCopyLogOutcome(text);
                    if (outcome.Started) hasStarted = true;
                    if (!hasStarted && report.MarkerPath.Length > 0 && files.Exists(report.MarkerPath)) hasStarted = true;
                    var name = Path.GetFileName(logPath);

                    if (outcome.Finished && outcome.ExitCode is int code)
                    {
                        cts.Cancel();
                        DebugLog.Write($"[互拷] 结果回收: 退出码 {code} 日志 {name}");
                        var final = code == 0 ? CopyPlanner.CopyDoneText(name) : CopyPlanner.CopyFailText(code, name);
                        Post(() => { if (outcomeCts == cts) Status = final; });
                        return;
                    }

                    var elapsedMs = (int)(DateTime.UtcNow - startedAt).TotalMilliseconds;
                    if (elapsedMs > 6 * 3600 * 1000) { cts.Cancel(); return; }
                    if (!hasStarted && elapsedMs >= launchWaitMs)
                    {
                        cts.Cancel();
                        var notice = LaunchVerdict.LaunchNotStartedNotice(report.ScriptPath);
                        DebugLog.Write($"[互拷] {launchWaitMs}ms 仍无启动证据，判定没跑起来: {report.ScriptPath}");
                        clipboard.SetText(report.ScriptPath);
                        Post(() =>
                        {
                            Status = notice;
                            NotifyBlocked("没能打开终端窗口", notice, report.ScriptPath);
                        });
                        return;
                    }
                    var secs = (int)(DateTime.UtcNow - startedAt).TotalSeconds;
                    var textStatus = hasStarted
                        ? CopyPlanner.CopyRunningText(baseStatus, secs)
                        : CopyPlanner.CopyWaitingText(baseStatus);
                    Post(() => { if (!token.IsCancellationRequested) Status = textStatus; });
                }
            }
            catch (OperationCanceledException) { /* 被新任务取消 */ }
            catch (Exception e) { DebugLog.Write($"[互拷] 结果回收异常: {e.Message}"); }
        });
    }

    private async void NotifyBlocked(string title, string notice, string scriptPath)
    {
        if (scriptPath.Length == 0) { await dialogs.AlertAsync(title, notice, "好"); return; }
        var idx = await dialogs.AlertAsync(title, notice, "好", "在 Finder 中显示");
        if (idx == 1) dialogs.RevealInFinder(scriptPath);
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
        if (!string.IsNullOrEmpty(Source) || !string.IsNullOrEmpty(Target)) return;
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
            Status = $"已回填上次任务：再点「开始拷贝」即从断点继续（日志在 {logDir}）"; // T12
            DebugLog.Write($"[互拷] 回填上次任务: {s} → {t}");
        }
        catch { /* 坏文件不崩 UI */ }
    }
}

// 免密主机候选行（键盘 ↑↓ 有可见选中态：前缀 ▸）
public sealed class SuggestionRow : ViewModelBase
{
    private bool selected;
    public string Text { get; }
    public string Display => (Selected ? "▸ " : "   ") + Text;
    public bool Selected
    {
        get => selected;
        set { selected = value; OnPropertyChanged(nameof(Selected)); OnPropertyChanged(nameof(Display)); }
    }
    public SuggestionRow(string text, bool selected) { Text = text; this.selected = selected; }
}
