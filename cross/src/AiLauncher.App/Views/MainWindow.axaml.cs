using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using AiLauncher.App.ViewModels;
using AiLauncher.Platform;

namespace AiLauncher.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        var svc = PlatformServices.Build();
        var vm = new MainViewModel(svc, new AvaloniaDialogService(() => this), new SilentNotifier());
        DataContext = vm;
        // F03 启动回填上次任务（last-copy.json，与旧版同路径同格式）
        vm.LoadLastCopy(Path.Combine(svc.Platform.ConfigDirectory, "last-copy.json"));
    }

    // 自测用：注入假服务，避免真弹窗/真终端
    public MainWindow(MainViewModel vm)
    {
        AvaloniaXamlLoader.Load(this);
        DataContext = vm;
    }

    // 焦点记录（F02）：真人点到源/目标框时由 GotFocus 触发
    private void OnSourceGotFocus(object sender, FocusChangedEventArgs e) => (DataContext as MainViewModel)?.NoteFocus(true);
    private void OnTargetGotFocus(object sender, FocusChangedEventArgs e) => (DataContext as MainViewModel)?.NoteFocus(false);

    // 自测调用入口
    public void NoteFocus(bool isSource) => (DataContext as MainViewModel)?.NoteFocus(isSource);
}
