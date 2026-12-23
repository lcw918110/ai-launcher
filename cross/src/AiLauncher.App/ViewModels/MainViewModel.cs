using System.Collections.ObjectModel;
using System.Windows.Input;
using AiLauncher.Core;
using AiLauncher.Platform;

namespace AiLauncher.App.ViewModels;

// 顶层 VM：配置驱动的启动网格 + 互拷表单；所有绑定在顶层可达，便于接线静态检查。
public sealed class MainViewModel : ViewModelBase
{
    public MenuViewModel Menu { get; }
    public CopyFormViewModel Copy { get; }
    private readonly ITerminalLauncher terminal;
    private readonly IScriptBuilder scripts;

    public MainViewModel(PlatformServices svc, IDialogService dialogs = null, INotifier notifier = null,
        string memoryPath = "", string logDir = "", int launchWaitMs = 8000, string relayDir = "",
        string configPath = "", IClipboard clipboard = null, string homeDir = "", int pollMs = 2000)
    {
        terminal = svc.Terminal; scripts = svc.Scripts;
        dialogs ??= new TestDialogService();
        notifier ??= new TestNotifier();
        clipboard ??= new TestClipboard();
        Menu = new MenuViewModel(svc.Platform, notifier, dialogs, clipboard, svc.Files, svc.Terminal,
            svc.Scripts, configPath, logDir, relayDir, launchWaitMs);
        Copy = new CopyFormViewModel(svc.Terminal, svc.Scripts, svc.Toolchain,
            dialogs, notifier, svc.Files, svc.Runner, svc.Platform, memoryPath, logDir, launchWaitMs,
            clipboard, homeDir, pollMs, configPath);
        // 表单字段变化要转发到顶层（XAML 绑定的是 MainViewModel.Source 等代理属性）
        Copy.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CopyFormViewModel.IsBusy))
            {
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(CanStartCopy));
            }
            else if (e.PropertyName == nameof(CopyFormViewModel.Status)) OnPropertyChanged(nameof(Status));
            else OnPropertyChanged(e.PropertyName);
        };
        Menu.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MenuViewModel.Status)) OnPropertyChanged(nameof(ToolsStatus));
            if (e.PropertyName == nameof(MenuViewModel.SelectedOtherTool)) OnPropertyChanged(nameof(SelectedOtherTool));
        };
        CancelRemoteCommand = new RelayCommand(_ => { Copy.CloseBrowser(); Copy.Status = "已取消远端浏览"; });
        LaunchToolCommand = new RelayCommand(p =>
        {
            if (p is ToolLaunchItem item)
                Menu.LaunchToolInDir(item.Dir, item.Tool); // F06
        });
    }

    public ObservableCollection<DirRowViewModel> Dirs => Menu.Dirs;
    public ObservableCollection<ToolConfig> OtherTools => Menu.OtherTools;
    public ToolConfig SelectedOtherTool { get => Menu.SelectedOtherTool; set => Menu.SelectedOtherTool = value; }
    public string ToolsStatus => Menu.Status;

    // M01–M08 菜单命令（顶层代理）
    public ICommand QuitCommand => Menu.QuitCommand;
    public ICommand OpenLogDirCommand => Menu.OpenLogDirCommand;
    public ICommand OpenStagingDirCommand => Menu.OpenStagingDirCommand;
    public ICommand ClearStagingCommand => Menu.ClearStagingCommand;
    public ICommand OpenConfigCommand => Menu.OpenConfigCommand;
    public ICommand RefreshCommand => Menu.RefreshCommand;
    public ICommand LaunchToolCommand { get; }
    public ICommand LaunchOtherDirCommand => Menu.LaunchOtherDirCommand;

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
    public bool IsBusy => Copy.IsBusy;
    public bool CanStartCopy => !Copy.IsBusy;
    public bool RemoteVisible => Copy.RemoteVisible;
    public string AdvancedTitle => Copy.AdvancedTitle;
    public string AdvancedSummary => Copy.AdvancedSummary;
    public string Status => Copy.Status;
    public ObservableCollection<string> Suggestions => Copy.Suggestions;
    public ObservableCollection<SuggestionRow> HostSuggestions => Copy.HostSuggestions;
    public bool HostSuggestionsVisible => Copy.HostSuggestionsVisible;

    public ICommand PickSourceCommand => Copy.PickSourceCommand;
    public ICommand PickTargetCommand => Copy.PickTargetCommand;
    public ICommand PickSourceFileCommand => Copy.PickSourceFileCommand;
    public ICommand PickTargetFileCommand => Copy.PickTargetFileCommand;
    public ICommand BrowseSourceCommand => Copy.BrowseSourceCommand;
    public ICommand BrowseTargetCommand => Copy.BrowseTargetCommand;
    public ICommand ParseCommand => Copy.ParseCommand;
    public ICommand ToggleAdvancedCommand => Copy.ToggleAdvancedCommand;
    public ICommand StartCopyCommand => Copy.StartCopyCommand;
    public ICommand SelectSuggestionCommand => Copy.SelectSuggestionCommand;
    public ICommand UseRemoteDirCommand => Copy.UseRemoteDirCommand;
    public ICommand RemoteUpCommand => Copy.RemoteUpCommand;
    public ICommand CancelRemoteCommand { get; }
    public ICommand PickHostSuggestionCommand => Copy.PickHostSuggestionCommand;

    // 自测/视图入口：真人等价操作只走 ICommand.Execute（禁止直接设被测状态）
    public void NoteFocus(bool isSource) => Copy.NoteFocus(isSource);
    public void OnFieldEdited(TriggerField field) => Copy.OnFieldEdited(field);
    public void MoveHostSuggestion(int delta) => Copy.MoveHostSuggestion(delta);
    public void CommitHostSuggestion() => Copy.CommitHostSuggestion();
    public void DismissHostSuggestions() => Copy.DismissHostSuggestions();
    public void LoadLastCopy(string path) => Copy.LoadLastCopy(path);
    public void NotifyNotDirectory(string chosen) => Copy.NotifyNotDirectory(chosen); // T07
    public void SelectRemoteEntry(string chosen) => Copy.SelectRemoteEntry(chosen); // T06
}
