using Avalonia;
using AiLauncher.App.ViewModels;
using AiLauncher.Platform;

namespace AiLauncher.App;

public static class Program
{
    // [STAThread] 仅 Windows 需要；Linux/macOS 忽略，保持单入口
    public static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest.Run();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

    internal static MainViewModel BuildTestViewModel()
    {
        var svc = PlatformServices.Build();
        return new MainViewModel(svc);
    }
}

// GUI 自测：真人等价操作（只走 ICommand.Execute + 焦点记录），禁止直接设被测状态变量。
internal static class SelfTest
{
    internal static int Run()
    {
        var fail = 0;
        void Check(string name, bool ok) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} | {name}"); if (!ok) fail++; }
        var vm = Program.BuildTestViewModel();

        // D06 初始状态栏「就绪」
        Check("D06 状态栏初始就绪", vm.Status.Contains("就绪"));
        // D01/D02/D04 默认选中但收起
        Check("D01 保留属性默认选中", vm.Preserve);
        Check("D02 断点续传默认选中", vm.Resume);
        Check("D04 高级选项默认收起", !vm.AdvancedVisible);
        Check("D05 折叠标题", vm.AdvancedTitle == "高级选项 ▸");
        Check("C15 tooltip 报当前值", vm.AdvancedSummary == "保留属性 ✓ · 断点续传 ✓ · 不限速");

        // A 焦点源→解析（F01/F02）
        vm.Connection = "user@h"; // 连接串只含 user@host，路径在路径框（F01）
        vm.NoteFocus(true);
        vm.ParseCommand.Execute(null);
        Check("A 焦点源解析回填", vm.Source == "user@h:" && vm.Host == "h" && vm.User == "user");
        Check("T02 解析状态栏", vm.Status.Contains("已填入"));

        // H 密码一次说全（T03）
        vm.Connection = "user:pw@h2";
        vm.NoteFocus(false);
        vm.ParseCommand.Execute(null);
        Check("H 密码不落明文且一次说全", !vm.Status.Contains("pw") && vm.Status.Contains("不保存"));

        // K 无效路径拦截（F04/T08）：不发起 ssh，只写状态栏
        vm.Source = "/local/path";
        vm.BrowseSourceCommand.Execute(null);
        Check("K 无效远端路径拦下", vm.Status.Contains("不是有效的远端地址"));

        // T07 非目录提示（真人等价：调用 VM 的选中判定入口，不直接设状态）
        vm.NotifyNotDirectory("file.txt");
        Check("T07 非目录文案", vm.Status.Contains("不是目录，无法进入"));

        // P 按钮覆盖：每个按钮 Execute 都不崩
        try
        {
            vm.PickSourceCommand.Execute(null);
            vm.PickTargetCommand.Execute(null);
            vm.ToggleAdvancedCommand.Execute(null);
            Check("D05 展开后标题", vm.AdvancedTitle == "高级选项 ▾");
            vm.RefreshCommand.Execute(null);
            vm.OpenLogDirCommand.Execute(null);
            vm.OpenStagingDirCommand.Execute(null);
            vm.ClearStagingCommand.Execute(null);
            vm.OpenConfigCommand.Execute(null);
            Check("P 按钮覆盖契约", true);
        }
        catch (Exception e) { Check("P 按钮覆盖契约", false); Console.WriteLine(e); }

        // T10/T11 启动失败文案（Core 既有的 launch 判定，App 直接消费）
        Check("T10 没跑起来文案接线", AiLauncher.Core.LaunchVerdict.LaunchNotStartedNotice("/tmp/x.command").Contains("Sandbox"));
        Check("T11 打开失败文案接线", AiLauncher.Core.LaunchVerdict.LaunchOpenFailedNotice("/tmp/x.command").Contains("没能交给终端"));
        Console.WriteLine($"----\n自测: {fail} FAIL");
        return fail == 0 ? 0 : 1;
    }
}
