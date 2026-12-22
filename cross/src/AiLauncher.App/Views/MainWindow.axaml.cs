using Avalonia.Controls;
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
        DataContext = new MainViewModel(svc);
    }

    // 自测用：注入假服务，避免真弹窗/真终端
    public MainWindow(MainViewModel vm)
    {
        AvaloniaXamlLoader.Load(this);
        DataContext = vm;
    }

    // 焦点记录（F02）：真人点击路径由 GotFocus 触发，自测调用 NoteFocus
    public void NoteFocus(bool isSource) => (DataContext as MainViewModel)?.NoteFocus(isSource);
}
