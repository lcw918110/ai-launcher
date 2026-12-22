using Avalonia;
using AiLauncher.App.ViewModels;
using AiLauncher.Core;
using AiLauncher.Platform;

namespace AiLauncher.App;

public static class Program
{
    // [STAThread] 仅 Windows 需要；Linux/macOS 忽略，保持单入口
    public static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest.Run();
        if (args.Contains("--smoke"))
        {
            // 原生库加载自检：签名/权限问题只会在真正 dlopen 时暴露（--selftest 不碰渲染库）
            try { using var bmp = new SkiaSharp.SKBitmap(1, 1); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

    // 自测用假服务：真弹窗/真终端/真配置目录一概不碰（写临时目录）
    internal static MainViewModel BuildTestViewModel()
    {
        var svc = PlatformServices.Build();
        var tmp = Path.Combine(Path.GetTempPath(), "ai-launcher-selftest-" + Guid.NewGuid().ToString("N"));
        return new MainViewModel(svc, null, null, Path.Combine(tmp, "last-copy.json"),
            Path.Combine(tmp, "logs"), 150);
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
            vm.SelectSuggestionCommand.Execute("x");
            vm.UseRemoteDirCommand.Execute(null);
            Check("P 按钮覆盖契约", true);
        }
        catch (Exception e) { Check("P 按钮覆盖契约", false); Console.WriteLine(e); }

        // T10/T11 启动失败文案（Core 既有的 launch 判定，App 直接消费）
        Check("T10 没跑起来文案接线", LaunchVerdict.LaunchNotStartedNotice("/tmp/x.command").Contains("Sandbox"));
        Check("T11 打开失败文案接线", LaunchVerdict.LaunchOpenFailedNotice("/tmp/x.command").Contains("没能交给终端"));

        // ===== S 组：真实使用路径（假终端/假进程/临时目录，不碰真弹窗与真 Terminal）=====
        var tmp = Path.Combine(Path.GetTempPath(), "ai-launcher-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        var mem = Path.Combine(tmp, "last-copy.json");
        var logs = Path.Combine(tmp, "logs");
        CopyFormViewModel NewCopy(RecordingTerminal t, FakeRunner r, int waitMs = 150) =>
            new(t, new PosixScriptBuilder(), new PosixToolchainAdapter(r), new TestDialogService(),
                new TestNotifier(), new DiskFileSystem(), r, new PosixPlatformServices(), mem, logs, waitMs);

        // S1/S2/S3：本地拷贝 → 直拷 rsync 命令（不是中转）→ 标记实证 → 落盘 last-copy
        var t1 = new RecordingTerminal { WriteMarker = true };
        var r1 = new FakeRunner();
        var cv1 = NewCopy(t1, r1);
        cv1.Source = "/tmp/a";
        cv1.Target = "/tmp/b";
        cv1.StartCopyCommand.Execute(null);
        Check("S1 本地拷贝走直拷 rsync（非中转）",
            t1.LastCmd is not null && t1.LastCmd.StartsWith("rsync -r -a") && !t1.LastCmd.Contains("mkdir -p"));
        Check("S1 日志路径传给了脚本", t1.LastOpt.LogPath.EndsWith(".log") && t1.LastOpt.LogPath.Contains(t1.LastCmd.Split("--log-file=")[1].Split(' ')[0].Trim('\'')));
        Check("S1 启动实证通过文案", cv1.Status.Contains("已在终端启动（已实证）"));
        Check("S2 last-copy 落盘", File.Exists(mem) && File.ReadAllText(mem).Contains("/tmp/a") && File.ReadAllText(mem).Contains("/tmp/b"));
        var cvRestore = NewCopy(t1, r1);
        cvRestore.LoadLastCopy(mem);
        Check("S2 last-copy 回填", cvRestore.Source == "/tmp/a" && cvRestore.Target == "/tmp/b" && cvRestore.Status.Contains("已回填上次任务"));

        // S3：无 rsync → 降级 scp 且状态栏明说
        var t3 = new RecordingTerminal { WriteMarker = true };
        var r3 = new FakeRunner { RsyncAvailable = false };
        var cv3 = NewCopy(t3, r3);
        cv3.Source = "/tmp/a";
        cv3.Target = "u@h:/data";
        cv3.StartCopyCommand.Execute(null);
        Check("S3 无 rsync 降级 scp 明说", t3.LastCmd is not null && t3.LastCmd.StartsWith("scp -r") && cv3.Status.Contains("已降级 scp"));

        // S4：open 提交但终端没跑（无标记）→ 状态栏给 Sandbox 指引，不谎报成功
        var t4 = new RecordingTerminal { WriteMarker = false };
        var r4 = new FakeRunner();
        var cv4 = NewCopy(t4, r4);
        cv4.Source = "/tmp/a";
        cv4.Target = "/tmp/b";
        cv4.StartCopyCommand.Execute(null);
        Check("S4 无标记不谎报成功", cv4.Status.Contains("没跑起来") && !cv4.Status.Contains("已实证"));

        // S5：浏览远端 → 列出目录 → 点文件选为路径 / 点目录进入下一层 / 选当前目录
        var t5 = new RecordingTerminal();
        var r5 = new FakeRunner();
        var cv5 = NewCopy(t5, r5);
        cv5.Source = "u@h.lan:/data";
        cv5.BrowseSourceCommand.Execute(null);
        Check("S5 远端列表填充", WaitUntil(() => cv5.Suggestions.Count == 2, 2000)
            && cv5.Suggestions.Contains("dirA/") && cv5.Suggestions.Contains("fileB"));
        Check("S5 列出状态文案", cv5.Status.Contains("已列出 /data：共 2 项"));
        cv5.SelectRemoteEntry("fileB");
        Check("S5 点文件选为路径", cv5.Source == "u@h.lan:/data/fileB" && cv5.Status.Contains("已选择远端路径 /data/fileB"));
        cv5.SelectRemoteEntry("dirA/");
        Check("S5 点目录进入下一层", WaitUntil(() => cv5.Status.Contains("已列出 /data/dirA"), 2000));
        cv5.UseRemoteDirCommand.Execute(null);
        Check("S5 选当前远端目录为路径", cv5.Source == "u@h.lan:/data/dirA" && cv5.Status.Contains("已选择远端路径 /data/dirA"));

        // S6：选目录命令（自测注入桩，真实 app 走 Avalonia StorageProvider）
        var cv6 = NewCopy(new RecordingTerminal(), new FakeRunner());
        cv6.PickSourceCommand.Execute(null);
        cv6.PickTargetCommand.Execute(null);
        Check("S6 选目录回填", cv6.Source == "/tmp/test-dir" && cv6.Target == "/tmp/test-dir");

        Console.WriteLine($"----\n自测: {fail} FAIL");
        return fail == 0 ? 0 : 1;
    }

    private static bool WaitUntil(Func<bool> cond, int timeoutMs)
    {
        var waited = 0;
        while (!cond() && waited < timeoutMs) { Thread.Sleep(25); waited += 25; }
        return cond();
    }
}

internal sealed class RecordingTerminal : ITerminalLauncher
{
    public string LastCmd;
    public LaunchOptions LastOpt;
    public bool WriteMarker;
    public LaunchReport Launch(string workingDir, string cmdLine, LaunchOptions opt)
    {
        LastCmd = cmdLine; LastOpt = opt;
        var script = Path.Combine(Path.GetTempPath(), $"fake-{Guid.NewGuid():N}.command");
        var report = LaunchReport.Submitted(script);
        if (WriteMarker) File.WriteAllText(report.MarkerPath, "");
        return report;
    }
    public string Describe() => "fake";
}

internal sealed class FakeRunner : IProcessRunner
{
    public bool RsyncAvailable = true;
    public string RsyncVersion = "rsync  version 3.2.7  protocol version 31";
    public string LsOutput = "dirA/\nfileB\n";
    public ProcessResult Run(string file, IReadOnlyList<string> args, int timeoutMs = 10000)
    {
        var joined = string.Join(" ", args);
        if (joined.Contains("command -v rsync"))
            return RsyncAvailable ? new ProcessResult(0, "/usr/bin/rsync\n", "") : new ProcessResult(1, "", "");
        if (joined.Contains("--version")) return new ProcessResult(0, RsyncVersion, "");
        if (joined.Contains("ls -1p")) return new ProcessResult(0, LsOutput, "");
        return new ProcessResult(0, "", "");
    }
}
