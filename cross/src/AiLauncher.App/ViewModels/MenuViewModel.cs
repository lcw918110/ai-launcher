using System.Collections.ObjectModel;
using System.Windows.Input;
using AiLauncher.Core;
using AiLauncher.Platform;

namespace AiLauncher.App.ViewModels;

// M01–M08 / K01–K03 / F07：菜单栏 + 工具项 + 刷新配置
public sealed class MenuViewModel : ViewModelBase
{
    private readonly IPlatformServices platform;
    private readonly INotifier notifier;
    private readonly IDialogService dialogs;
    private string status = "就绪"; // D06 / C17

    public ObservableCollection<ToolLaunchItem> Tools { get; } = new();
    public string Status { get => status; set { status = value; OnPropertyChanged(nameof(Status)); } }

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

    public MenuViewModel(IPlatformServices platform, INotifier notifier, IDialogService dialogs)
    {
        this.platform = platform; this.notifier = notifier; this.dialogs = dialogs;
        QuitCommand = new RelayCommand(_ => Environment.Exit(0));
        OpenLogDirCommand = new RelayCommand(_ => dialogs.Reveal(Path.Combine(platform.TempDirectory, "ai-launcher-logs")));
        OpenStagingDirCommand = new RelayCommand(_ => dialogs.Reveal(Path.Combine(platform.TempDirectory, "ai-launcher-relay")));
        ClearStagingCommand = new RelayCommand(_ =>
        {
            var dir = Path.Combine(platform.TempDirectory, "ai-launcher-relay");
            if (Directory.Exists(dir)) { Directory.Delete(dir, true); Status = "中转暂存已清除"; }
            else Status = "中转暂存目录不存在，无需清除";
        });
        OpenConfigCommand = new RelayCommand(_ => dialogs.Reveal(Path.Combine(platform.ConfigDirectory, "config.json")));
        RefreshCommand = new RelayCommand(_ => ReloadTools());
        ReloadTools();
    }

    private void ReloadTools()
    {
        Tools.Clear();
        var path = Path.Combine(platform.ConfigDirectory, "config.json");
        var tools = ConfigDefaults.DefaultTools(); // 与 C# 默认值一致，config 存在时由 ConfigStore 覆盖（B4 后续接）
        if (File.Exists(path))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("tools", out var arr))
                {
                    tools = arr.EnumerateArray().Select(t => new ToolConfig(
                        t.GetProperty("name").GetString() ?? "",
                        t.GetProperty("cmd").GetString() ?? "",
                        t.TryGetProperty("args", out var a) ? a.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : Array.Empty<string>(),
                        t.TryGetProperty("env", out var e) ? e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "") : new Dictionary<string, string>())).ToList();
                }
            }
            catch { /* 配置坏掉时保持默认值，不让 UI 崩 */ }
        }
        foreach (var t in tools) Tools.Add(new ToolLaunchItem(t));
    }

    public void LaunchTool(int index, ITerminalLauncher terminal, IScriptBuilder scripts)
    {
        if (index < 0 || index >= Tools.Count) return;
        var t = Tools[index].Tool;
        var line = scripts.BuildLaunchLine(platform.ConfigDirectory, t.Cmd, t.Args, t.Env);
        var report = terminal.Launch(platform.ConfigDirectory, line,
            new LaunchOptions(false, "", $"启动 {t.Name}", "", t.Env, t.Args));
        if (!report.OpenSubmitted) { Status = report.OpenFailedNotice; return; }
        // 启动实证：open 成功 ≠ 终端真的执行了脚本，等 .started 标记（超时给 Sandbox 指引）
        var waited = 0;
        while (waited <= 3000 && !File.Exists(report.MarkerPath)) { Thread.Sleep(50); waited += 50; }
        Status = File.Exists(report.MarkerPath)
            ? $"已启动 {t.Name}（已实证）"
            : LaunchVerdict.LaunchNotStartedNotice(report.ScriptPath);
    }
}

public sealed class ToolLaunchItem
{
    public ToolConfig Tool { get; }
    public string Name => Tool.Name; // C17 菜单显示名跟随 ToolConfig
    public ToolLaunchItem(ToolConfig tool) { Tool = tool; }
}
