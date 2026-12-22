using AiLauncher.Platform;

namespace AiLauncher.App;

// 平台无关的服务桩：真实系统交互由 Platform 层的 IDialogService/INotifier 实现提供。
// B4 用可注入的假实现跑自测（真人等价操作：只走 ICommand.Execute），不碰真实弹窗。
public sealed class TestDialogService : IDialogService
{
    public string PickDirectory(string message) => "/tmp/test-dir";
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
