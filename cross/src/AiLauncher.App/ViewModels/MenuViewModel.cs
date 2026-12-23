using System.Collections.ObjectModel;
using System.Windows.Input;
using AiLauncher.Core;
using AiLauncher.Platform;

namespace AiLauncher.App.ViewModels;

// M01–M08 / K01–K03 / F06 / F07：菜单栏 + 配置驱动的启动网格（dirs × tools）+ 其他目录 + 刷新
public sealed class MenuViewModel : ViewModelBase
{
    private readonly IPlatformServices platform;
    private readonly INotifier notifier;
    private readonly IDialogService dialogs;
    private readonly IClipboard clipboard;
    private readonly IFileSystem files;
    private readonly ITerminalLauncher terminal;
    private readonly IScriptBuilder scripts;
    private readonly string configPath;
    private readonly string logDir;
    private readonly string relayDir;
    private readonly int launchWaitMs;
    private readonly SynchronizationContext ui;
    private string status = "就绪"; // D06 / C17
    private AppConfig config = ConfigLoader.Defaults();
    private ToolConfig selectedOtherTool;

    public ObservableCollection<DirRowViewModel> Dirs { get; } = new();
    public ObservableCollection<ToolConfig> OtherTools { get; } = new();
    public AppConfig Config => config;

    public string Status { get => status; set { status = value; OnPropertyChanged(nameof(Status)); } }
    public ToolConfig SelectedOtherTool
    {
        get => selectedOtherTool;
        set { selectedOtherTool = value; OnPropertyChanged(nameof(SelectedOtherTool)); }
    }

    // M01 (K01 ⌘Q→Ctrl+Q)；平台快捷键语义一致、物理键随平台
    public ICommand QuitCommand { get; }
    // M05 工具「打开日志目录」
    public ICommand OpenLogDirCommand { get; }
    // M06 工具「打开中转暂存目录」
    public ICommand OpenStagingDirCommand { get; }
    // M07 工具「清除中转暂存…」
    public ICommand ClearStagingCommand { get; }
    // M08 工具「打开配置文件」
    public ICommand OpenConfigCommand { get; }
    // F07 刷新（重读配置）
    public ICommand RefreshCommand { get; }
    // FR-2 其他目录：下拉选 CLI → 选目录 → 启动
    public ICommand LaunchOtherDirCommand { get; }

    public MenuViewModel(IPlatformServices platform, INotifier notifier, IDialogService dialogs,
        IClipboard clipboard, IFileSystem files, ITerminalLauncher terminal, IScriptBuilder scripts,
        string configPath = "", string logDir = "", string relayDir = "", int launchWaitMs = 8000)
    {
        this.platform = platform; this.notifier = notifier; this.dialogs = dialogs;
        this.clipboard = clipboard; this.files = files;
        this.terminal = terminal; this.scripts = scripts;
        this.configPath = configPath.Length > 0 ? configPath : Path.Combine(platform.ConfigDirectory, "config.json");
        this.logDir = logDir.Length > 0 ? logDir : platform.LogDirectory;
        this.relayDir = relayDir.Length > 0 ? relayDir : platform.RelayDirectory;
        this.launchWaitMs = launchWaitMs;
        ui = SynchronizationContext.Current;

        QuitCommand = new RelayCommand(_ => Environment.Exit(0));
        OpenLogDirCommand = new RelayCommand(_ => { EnsureDir(this.logDir); dialogs.Reveal(this.logDir); });
        OpenStagingDirCommand = new RelayCommand(_ => { EnsureDir(this.relayDir); dialogs.Reveal(this.relayDir); });
        ClearStagingCommand = new RelayCommand(_ => ClearStaging());
        OpenConfigCommand = new RelayCommand(_ => { EnsureConfigExists(); dialogs.Reveal(this.configPath); });
        RefreshCommand = new RelayCommand(_ => ReloadTools());
        LaunchOtherDirCommand = new RelayCommand(_ => LaunchOtherDir());
        ReloadTools();
    }

    private static void EnsureDir(string dir)
    {
        try { Directory.CreateDirectory(dir); } catch { /* 建目录失败交给 Reveal 兜底 */ }
    }

    // FR-1 文件不存在时按内置缺省创建配置（对应原版 ensureConfigExists）
    public void EnsureConfigExists()
    {
        if (configPath.Length == 0 || files.Exists(configPath)) return;
        try { files.WriteText(configPath, ConfigLoader.DefaultConfigJson()); }
        catch { /* 写不出缺省配置时仍可继续用内置缺省渲染 */ }
    }

    // 读取 config.json → dirs / tools / pathPrepend / copy.defaultFlags
    public void ReloadTools()
    {
        EnsureConfigExists();
        try { config = ConfigLoader.Parse(configPath.Length > 0 ? files.ReadText(configPath) : ""); }
        catch { config = ConfigLoader.Defaults(); }
        Dirs.Clear();
        foreach (var dir in config.Dirs)
        {
            var row = new DirRowViewModel(dir);
            foreach (var t in config.Tools) row.Tools.Add(new ToolLaunchItem(dir, t));
            Dirs.Add(row);
        }
        OtherTools.Clear();
        foreach (var t in config.Tools) OtherTools.Add(t);
        SelectedOtherTool = OtherTools.Count > 0 ? OtherTools[0] : null;
        DebugLog.Write($"[配置] 重载完成 dirs={string.Join(",", config.Dirs)} tools={config.Tools.Count} pathPrepend={string.Join(":", config.PathPrepend)}");
    }

    // F06 工具启动：cd 到配置里的目录 → args/env + pathPrepend → 终端 → 标记实证
    public void LaunchToolInDir(string dir, ToolConfig t)
    {
        var line = scripts.BuildLaunchLine(dir, t.Cmd, t.Args, t.Env);
        DebugLog.Write($"[启动] dir={dir} cmd={t.Cmd} args={t.Args.Count} env={t.Env.Count}");
        var report = terminal.Launch(dir, line, new LaunchOptions(false, "", $"启动 {t.Name}", "",
            t.Env, t.Args, config.PathPrepend));
        if (!report.OpenSubmitted)
        {
            if (report.ScriptPath.Length > 0) clipboard.SetText(report.ScriptPath);
            Status = report.OpenFailedNotice;
            NotifyBlocked("没能打开终端窗口", report.OpenFailedNotice, report.ScriptPath);
            return;
        }
        Status = $"正在启动 {t.Name}…";
        WatchLaunchStart(report, t.Name);
    }

    // 启动实证：非阻塞轮询标记文件；到时限仍无标记 → 剪贴板放脚本路径 + 弹窗说明 + 可定位脚本
    private void WatchLaunchStart(LaunchReport report, string toolName)
    {
        var marker = report.MarkerPath;
        _ = Task.Run(async () =>
        {
            var waited = 0;
            while (waited < launchWaitMs)
            {
                if (marker.Length > 0 && files.Exists(marker)) break;
                await Task.Delay(50);
                waited += 50;
            }
            if (marker.Length > 0 && files.Exists(marker))
            {
                Post(() => Status = $"已启动 {toolName}（已实证）");
                return;
            }
            var notice = LaunchVerdict.LaunchNotStartedNotice(report.ScriptPath);
            DebugLog.Write($"[启动] 到时限仍无标记，判定没跑起来: {report.ScriptPath}");
            clipboard.SetText(report.ScriptPath);
            Post(() =>
            {
                Status = notice;
                NotifyBlocked("没能打开终端窗口", notice, report.ScriptPath);
            });
        });
    }

    // 被拦下时用我们自己的弹窗替代那个看不懂的系统提示：说清原因，并给出「在 Finder 中显示」
    private async void NotifyBlocked(string title, string notice, string scriptPath)
    {
        if (scriptPath.Length == 0) { await dialogs.AlertAsync(title, notice, "好"); return; }
        var idx = await dialogs.AlertAsync(title, notice, "好", "在 Finder 中显示");
        if (idx == 1) dialogs.RevealInFinder(scriptPath);
    }

    private void Post(Action action)
    {
        if (ui is not null) ui.Post(_ => action(), null); else action();
    }

    // FR-2 其他目录：先选 CLI（下拉），再弹出目录选择面板（只选目录）
    private async void LaunchOtherDir()
    {
        var tool = SelectedOtherTool;
        if (tool is null) { Status = "没有可用工具，请检查配置文件"; return; }
        var dir = await dialogs.PickDirectoryAsync("选择要在哪个目录启动 CLI");
        if (string.IsNullOrEmpty(dir)) return;
        LaunchToolInDir(dir, tool);
    }

    // M07 清除中转暂存：先报占用与后果，确认后才删（空则说明为什么空）
    private async void ClearStaging()
    {
        var bytes = DirectorySizeBytes(relayDir);
        if (bytes == 0)
        {
            await dialogs.AlertAsync("中转暂存是空的",
                $"{relayDir}\n\n中转成功时程序会自动清理暂存；留下的只可能是中断未续完的任务。", "好");
            return;
        }
        var idx = await dialogs.AlertAsync("清除中转暂存？",
            $"将删除 {Formatting.HumanSize(bytes)}：{relayDir}\n\n这是未完成的中转留下的一半数据，删掉后这些任务下次要从头传。",
            "清除", "取消");
        if (idx != 0) return;
        try
        {
            if (Directory.Exists(relayDir)) Directory.Delete(relayDir, true);
            Status = $"已清除中转暂存（释放 {Formatting.HumanSize(bytes)}）";
        }
        catch
        {
            Status = $"清除失败，可手动删除：{relayDir}";
        }
    }

    // 目录占用：递归，软链接不跟（与原版 directorySizeBytes 一致）
    public static long DirectorySizeBytes(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        try
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var f in Directory.EnumerateFiles(path, "*", opts))
            {
                try { total += new FileInfo(f).Length; } catch { /* 统计失败跳过该项 */ }
            }
        }
        catch { /* 权限不足等按已统计部分 */ }
        return total;
    }

    [Obsolete("保留旧调用方签名，内部转 LaunchToolInDir")]
    public void LaunchTool(int index, ITerminalLauncher ts, IScriptBuilder sb)
    {
        if (index < 0 || index >= OtherTools.Count) return;
        LaunchToolInDir(platform.ConfigDirectory, OtherTools[index]);
    }
}

public sealed class DirRowViewModel : ViewModelBase
{
    public string Dir { get; }
    public string Label => "📂 " + PathSyntax.DirLabel(Dir);
    public ObservableCollection<ToolLaunchItem> Tools { get; } = new();
    public DirRowViewModel(string dir) { Dir = dir; }
}

public sealed class ToolLaunchItem
{
    public string Dir { get; }
    public ToolConfig Tool { get; }
    public string Name => Tool.Name; // C17 菜单显示名跟随 ToolConfig
    public ToolLaunchItem(string dir, ToolConfig tool) { Dir = dir; Tool = tool; }
}
