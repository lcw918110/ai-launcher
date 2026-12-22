using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Controls;
using AiLauncher.Platform;

namespace AiLauncher.App.ViewModels;

// 顶层 VM：菜单 + 互拷表单 + 工具启动（F06）；所有绑定在顶层可达，便于接线静态检查。
public sealed class MainViewModel : ViewModelBase
{
    public MenuViewModel Menu { get; }
    public CopyFormViewModel Copy { get; }
    private readonly ITerminalLauncher terminal;
    private readonly IScriptBuilder scripts;

    public MainViewModel(PlatformServices svc, IDialogService dialogs = null, INotifier notifier = null,
        string memoryPath = "", string logDir = "", int launchWaitMs = 3000)
    {
        terminal = svc.Terminal; scripts = svc.Scripts;
        dialogs ??= new TestDialogService();
        notifier ??= new TestNotifier();
        Menu = new MenuViewModel(svc.Platform, notifier, dialogs);
        Copy = new CopyFormViewModel(svc.Terminal, svc.Scripts, svc.Toolchain,
            dialogs, notifier, svc.Files, svc.Runner, svc.Platform, memoryPath, logDir, launchWaitMs);
        LaunchToolCommand = new RelayCommand(p =>
        {
            if (p is Control tag && tag.Tag is ToolLaunchItem item)
                Menu.LaunchTool(Menu.Tools.IndexOf(item), terminal, scripts); // F06
        });
    }

    public ObservableCollection<ToolLaunchItem> Tools => Menu.Tools;

    // M01–M08 菜单命令（顶层代理）
    public ICommand QuitCommand => Menu.QuitCommand;
    public ICommand OpenLogDirCommand => Menu.OpenLogDirCommand;
    public ICommand OpenStagingDirCommand => Menu.OpenStagingDirCommand;
    public ICommand ClearStagingCommand => Menu.ClearStagingCommand;
    public ICommand OpenConfigCommand => Menu.OpenConfigCommand;
    public ICommand RefreshCommand => Menu.RefreshCommand;
    public ICommand LaunchToolCommand { get; }

    // C01–C17 / D01–D07 表单字段与命令（顶层代理）
    public string Source { get => Copy.Source; set => Copy.Source = value; }
    public string Target { get => Copy.Target; set => Copy.Target = value; }
    public string Connection { get => Copy.Connection; set => Copy.Connection = value; }
    public string User { get => Copy.User; set => Copy.User = value; }
    public string Host { get => Copy.Host; set => Copy.Host = value; }
    public string Port { get => Copy.Port; set => Copy.Port = value; }
    public string Bwlimit { get => Copy.Bwlimit; set => Copy.Bwlimit = value; }
    public bool Preserve { get => Copy.Preserve; set => Copy.Preserve = value; }
    public bool Resume { get => Copy.Resume; set => Copy.Resume = value; }
    public bool AdvancedVisible { get => Copy.AdvancedVisible; set => Copy.AdvancedVisible = value; }
    public string AdvancedTitle => Copy.AdvancedTitle;
    public string AdvancedSummary => Copy.AdvancedSummary;
    public string Status => Copy.Status.Length > 0 ? Copy.Status : Menu.Status;
    public ObservableCollection<string> Suggestions => Copy.Suggestions;

    public ICommand PickSourceCommand => Copy.PickSourceCommand;
    public ICommand PickTargetCommand => Copy.PickTargetCommand;
    public ICommand BrowseSourceCommand => Copy.BrowseSourceCommand;
    public ICommand BrowseTargetCommand => Copy.BrowseTargetCommand;
    public ICommand ParseCommand => Copy.ParseCommand;
    public ICommand ToggleAdvancedCommand => Copy.ToggleAdvancedCommand;
    public ICommand StartCopyCommand => Copy.StartCopyCommand;
    public ICommand SelectSuggestionCommand => Copy.SelectSuggestionCommand;
    public ICommand UseRemoteDirCommand => Copy.UseRemoteDirCommand;

    // 自测入口：真人等价操作只走 ICommand.Execute（禁止直接设被测状态）
    public void NoteFocus(bool isSource) => Copy.NoteFocus(isSource);
    public void LoadLastCopy(string path) => Copy.LoadLastCopy(path);
    public void NotifyNotDirectory(string chosen) => Copy.NotifyNotDirectory(chosen); // T07
    public void SelectRemoteEntry(string chosen) => Copy.SelectRemoteEntry(chosen); // T06
}
