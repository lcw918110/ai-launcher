using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using AiLauncher.App.ViewModels;
using AiLauncher.Core;
using AiLauncher.Platform;

namespace AiLauncher.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        var svc = PlatformServices.Build();
        var clipboard = new AvaloniaClipboard(() => this);
        var vm = new MainViewModel(svc, new AvaloniaDialogService(() => this), new SilentNotifier(),
            clipboard: clipboard);
        DataContext = vm;
        // F03 启动回填上次任务（last-copy.json，与旧版同路径同格式）
        vm.LoadLastCopy(Path.Combine(svc.Platform.ConfigDirectory, "last-copy.json"));
        InitPlatformBehavior();
    }

    // 自测用：注入假服务，避免真弹窗/真终端
    public MainWindow(MainViewModel vm)
    {
        AvaloniaXamlLoader.Load(this);
        DataContext = vm;
        InitPlatformBehavior();
    }

    // 平台快捷键语义：macOS ⌘，Win/Linux Ctrl（M02–M04 / K02）
    private void InitPlatformBehavior()
    {
        var mod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (this.FindControl<MenuItem>("QuitItem") is { } quit) quit.InputGesture = new KeyGesture(Key.Q, mod);
        if (this.FindControl<MenuItem>("CopyItem") is { } copy) copy.InputGesture = new KeyGesture(Key.C, mod);
        if (this.FindControl<MenuItem>("PasteItem") is { } paste) paste.InputGesture = new KeyGesture(Key.V, mod);
        if (this.FindControl<MenuItem>("SelectAllItem") is { } all) all.InputGesture = new KeyGesture(Key.A, mod);

        if (OperatingSystem.IsMacOS())
        {
            // macOS：菜单进系统菜单栏（原版 NSMenu 形态），窗口里不再占一行
            SetupMacNativeMenu(mod);
            // 非功能：关窗口不退出进程，点 Dock 图标可再打开
            Closing += (_, e) => { e.Cancel = true; Hide(); };
        }
    }

    // macOS 系统菜单栏（文件/编辑/工具，与窗口菜单同语义同命令）
    private void SetupMacNativeMenu(KeyModifiers mod)
    {
        var vm = Vm;
        if (vm is null) return;
        var file = new NativeMenuItem("文件") { Menu = new NativeMenu() };
        file.Menu.Add(new NativeMenuItem("退出 AI 启动器") { Command = vm.QuitCommand, Gesture = new KeyGesture(Key.Q, mod) });

        var edit = new NativeMenuItem("编辑") { Menu = new NativeMenu() };
        var copy = new NativeMenuItem("拷贝") { Gesture = new KeyGesture(Key.C, mod) };
        copy.Click += (_, _) => FocusedTextBox()?.Copy();
        var paste = new NativeMenuItem("粘贴") { Gesture = new KeyGesture(Key.V, mod) };
        paste.Click += (_, _) => FocusedTextBox()?.Paste();
        var selectAll = new NativeMenuItem("全选") { Gesture = new KeyGesture(Key.A, mod) };
        selectAll.Click += (_, _) => FocusedTextBox()?.SelectAll();
        edit.Menu.Add(copy);
        edit.Menu.Add(paste);
        edit.Menu.Add(selectAll);

        var tools = new NativeMenuItem("工具") { Menu = new NativeMenu() };
        tools.Menu.Add(new NativeMenuItem("打开日志目录") { Command = vm.OpenLogDirCommand });
        tools.Menu.Add(new NativeMenuItem("打开中转暂存目录") { Command = vm.OpenStagingDirCommand });
        tools.Menu.Add(new NativeMenuItem("清除中转暂存…") { Command = vm.ClearStagingCommand });
        tools.Menu.Add(new NativeMenuItemSeparator());
        tools.Menu.Add(new NativeMenuItem("打开配置文件") { Command = vm.OpenConfigCommand });

        var menu = new NativeMenu();
        menu.Add(file);
        menu.Add(edit);
        menu.Add(tools);
        NativeMenu.SetMenu(this, menu);
        // 窗口里那行菜单只留给 Win/Linux
        if (this.FindControl<Menu>("MainMenu") is { } controlMenu) controlMenu.IsVisible = false;
    }

    private MainViewModel Vm => DataContext as MainViewModel;

    // 焦点记录（F02）：真人点到源/目标框时由 GotFocus 触发
    private void OnSourceGotFocus(object sender, FocusChangedEventArgs e) => Vm?.NoteFocus(true);
    private void OnTargetGotFocus(object sender, FocusChangedEventArgs e) => Vm?.NoteFocus(false);

    // 输入变化 → 免密主机联想（去抖 0.15s 在 VM 内）；只认用户正在输入的框，程序回填不弹候选
    private void OnSourceTextChanged(object sender, TextChangedEventArgs e)
    { if (sender is TextBox { IsFocused: true }) Vm?.OnFieldEdited(TriggerField.source); }
    private void OnTargetTextChanged(object sender, TextChangedEventArgs e)
    { if (sender is TextBox { IsFocused: true }) Vm?.OnFieldEdited(TriggerField.target); }
    private void OnConnectionTextChanged(object sender, TextChangedEventArgs e)
    { if (sender is TextBox { IsFocused: true }) Vm?.OnFieldEdited(TriggerField.conn); }

    // 候选框键盘：↑↓ 移动、Enter/Tab 采用、Esc 收起（原版 control(_:textView:doCommandBy:)）
    private void OnFieldKeyDown(object sender, KeyEventArgs e)
    {
        var vm = Vm;
        if (vm is null || !vm.HostSuggestionsVisible) return;
        switch (e.Key)
        {
            case Key.Down: vm.MoveHostSuggestion(1); e.Handled = true; break;
            case Key.Up: vm.MoveHostSuggestion(-1); e.Handled = true; break;
            case Key.Enter:
            case Key.Tab: vm.CommitHostSuggestion(); e.Handled = true; break;
            case Key.Escape: vm.DismissHostSuggestions(); e.Handled = true; break;
        }
    }

    // 编辑菜单（M02–M04）：系统文本拷贝/粘贴/全选，作用于当前聚焦的输入框
    private TextBox FocusedTextBox() =>
        (FocusManager?.GetFocusedElement() as TextBox);

    private void OnCopyMenu(object sender, RoutedEventArgs e) => FocusedTextBox()?.Copy();
    private void OnPasteMenu(object sender, RoutedEventArgs e) => FocusedTextBox()?.Paste();
    private void OnSelectAllMenu(object sender, RoutedEventArgs e) => FocusedTextBox()?.SelectAll();

    // 自测调用入口
    public void NoteFocus(bool isSource) => Vm?.NoteFocus(isSource);
}
