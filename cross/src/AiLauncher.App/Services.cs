using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AiLauncher.Platform;
using IClipboard = AiLauncher.Platform.IClipboard;

namespace AiLauncher.App;

// 平台无关的服务桩：自测注入假实现（真人等价操作：只走 ICommand.Execute），不碰真实弹窗。
public sealed class TestDialogService : IDialogService
{
    public string FolderResult = "/tmp/test-dir";
    public string FileResult = "/tmp/test-file.txt";
    public string PromptResult = null; // null = 模拟「不改输入直接点确定」，回填 initial
    public int AlertResult = 0;
    public List<string> Revealed = new();
    public List<string> RevealedInFinder = new();
    public List<(string Title, string Body, string[] Buttons, int Result)> Alerts = new();
    public List<(string Title, string Initial, string Result)> Prompts = new();

    public Task<string> PickDirectoryAsync(string message) => Task.FromResult(FolderResult);
    public Task<string> PickFileAsync(string message) => Task.FromResult(FileResult);
    public void Reveal(string path) => Revealed.Add(path);
    public void RevealInFinder(string path) => RevealedInFinder.Add(path);
    public Task<int> AlertAsync(string title, string body, params string[] buttons)
    {
        Alerts.Add((title, body, buttons, AlertResult));
        return Task.FromResult(AlertResult);
    }
    public Task<string> PromptAsync(string title, string body, string initial)
    {
        var r = PromptResult ?? initial;
        Prompts.Add((title, initial, r));
        return Task.FromResult(r);
    }
}

public sealed class TestNotifier : INotifier
{
    public void Alert(string title, string body, params string[] buttons) { }
    public void Toast(string body) { }
}

public sealed class TestClipboard : IClipboard
{
    public string Text = "";
    public void SetText(string s) => Text = s;
    public string GetText() => Text;
}

// 真实系统交互：选择框走 Avalonia StorageProvider；打开目录/配置文件走 Launcher（平台由 Avalonia 分派）；
// 提示框/输入框用应用内模态窗口（与原版 NSAlert 语义一致：标题+说明+按钮，返回按钮下标 / 输入文本）。
public sealed class AvaloniaDialogService : IDialogService
{
    private readonly Func<TopLevel> top;
    public AvaloniaDialogService(Func<TopLevel> top) { this.top = top; }

    public async Task<string> PickDirectoryAsync(string message)
    {
        var t = top();
        if (t?.StorageProvider is null) return null;
        var folders = await t.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = message, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<string> PickFileAsync(string message)
    {
        var t = top();
        if (t?.StorageProvider is null) return null;
        var files = await t.StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions { Title = message, AllowMultiple = false });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public void Reveal(string path)
    {
        var t = top();
        if (t?.Launcher is null) return;
        if (Directory.Exists(path)) { _ = t.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path)); return; }
        if (File.Exists(path)) { _ = t.Launcher.LaunchFileInfoAsync(new FileInfo(path)); return; }
        // 文件还不存在（如 config.json 尚未创建）→ 打开它所在目录
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            _ = t.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
    }

    public void RevealInFinder(string path)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("open")
                {
                    ArgumentList = { "-R", path },
                    UseShellExecute = false,
                });
                return;
            }
        }
        catch { /* 走下面的目录兜底 */ }
        var dir = File.Exists(path) ? Path.GetDirectoryName(path) : path;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        if (top()?.Launcher is { } launcher)
            _ = launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
    }

    public async Task<int> AlertAsync(string title, string body, params string[] buttons)
    {
        var owner = top() as Window;
        if (owner is null) return buttons.Length > 0 ? 0 : -1;
        if (buttons.Length == 0) buttons = new[] { "好" };
        var dlg = NewDialog(title);
        var result = -1;
        var stack = new StackPanel { Margin = new Thickness(18), Spacing = 14 };
        stack.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap });
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        for (var i = 0; i < buttons.Length; i++)
        {
            var idx = i;
            var b = new Button { Content = buttons[i], MinWidth = 76 };
            b.Click += (_, _) => { result = idx; dlg.Close(); };
            row.Children.Add(b);
        }
        stack.Children.Add(row);
        dlg.Content = stack;
        await dlg.ShowDialog(owner);
        return result;
    }

    public async Task<string> PromptAsync(string title, string body, string initial)
    {
        var owner = top() as Window;
        if (owner is null) return initial;
        var dlg = NewDialog(title);
        string result = null;
        var stack = new StackPanel { Margin = new Thickness(18), Spacing = 12 };
        stack.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap });
        var input = new TextBox { Text = initial ?? "" };
        stack.Children.Add(input);
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var ok = new Button { Content = "列出", MinWidth = 76, IsDefault = true };
        var cancel = new Button { Content = "取消", MinWidth = 76, IsCancel = true };
        ok.Click += (_, _) => { result = input.Text ?? ""; dlg.Close(); };
        cancel.Click += (_, _) => { result = null; dlg.Close(); };
        row.Children.Add(ok);
        row.Children.Add(cancel);
        stack.Children.Add(row);
        dlg.Content = stack;
        dlg.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        await dlg.ShowDialog(owner);
        return result;
    }

    private static Window NewDialog(string title) => new()
    {
        Title = title,
        Width = 480,
        SizeToContent = SizeToContent.Height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        CanResize = false,
        ShowInTaskbar = false,
    };
}

public sealed class AvaloniaClipboard : IClipboard
{
    private readonly Func<TopLevel> top;
    private string last = "";
    public AvaloniaClipboard(Func<TopLevel> top) { this.top = top; }
    public void SetText(string s)
    {
        last = s;
        var c = top()?.Clipboard;
        if (c is null) return;
        Dispatcher.UIThread.Post(() => _ = Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(c, s));
    }
    public string GetText() => last;
}

public sealed class SilentNotifier : INotifier
{
    public void Alert(string title, string body, params string[] buttons) { }
    public void Toast(string body) { }
}
