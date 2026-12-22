using Avalonia.Controls;
using Avalonia.Platform.Storage;
using AiLauncher.Platform;

namespace AiLauncher.App;

// 平台无关的服务桩：自测注入假实现（真人等价操作：只走 ICommand.Execute），不碰真实弹窗。
public sealed class TestDialogService : IDialogService
{
    public Task<string> PickDirectoryAsync(string message) => Task.FromResult<string>("/tmp/test-dir");
    public void Reveal(string path) { }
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

// 真实系统交互：选目录走 Avalonia StorageProvider，打开目录/配置文件走 Launcher（平台由 Avalonia 分派）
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
}

public sealed class SilentNotifier : INotifier
{
    public void Alert(string title, string body, params string[] buttons) { }
    public void Toast(string body) { }
}
