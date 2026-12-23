using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using AiLauncher.App.Views;

namespace AiLauncher.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (desktop.Args?.Contains("--ui-selftest") == true)
            {
                WindowChecks.Start(desktop);
                base.OnFrameworkInitializationCompleted();
                return;
            }
            if (OperatingSystem.IsMacOS())
            {
                // 非功能：关窗不退出进程，点 Dock 图标可再打开
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                desktop.MainWindow = new MainWindow();
                if (desktop is IActivatableLifetime activatable)
                {
                    activatable.Activated += (_, _) =>
                    {
                        if (desktop.MainWindow is { } w) { w.Show(); w.Activate(); }
                    };
                }
            }
            else
            {
                desktop.MainWindow = new MainWindow();
            }
            if (desktop.Args?.Contains("--preview-build") == true)
                desktop.MainWindow.Title += " · 跨平台验收版";
        }
        base.OnFrameworkInitializationCompleted();
    }
}
