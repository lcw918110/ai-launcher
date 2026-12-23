using Avalonia;
using AiLauncher.App.ViewModels;
using AiLauncher.Core;
using AiLauncher.Platform;

namespace AiLauncher.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--selftest") && args.Contains("--instance-probe"))
            return InstanceGuard.Probe(args);
        if (args.Contains("--selftest") || args.Contains("--ui-selftest"))
        {
            var temp = Directory.CreateTempSubdirectory("launcher-check-");
            DebugLog.TestDirectory = temp.FullName;
            try
            {
                return args.Contains("--selftest") ? SelfTest.Run() : BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            finally { temp.Delete(true); }
        }
        if (args.Contains("--smoke"))
        {
            // 原生库加载自检：签名/权限问题只会在真正 dlopen 时暴露（--selftest 不碰渲染库）
            try { using var bmp = new SkiaSharp.SKBitmap(1, 1); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if (OperatingSystem.IsMacOS() && Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", ".ai-launcher-install.lock"))) return 3;
        using var guard = InstanceGuard.Acquire("ai-launcher.cross." + Environment.UserName);
        if (guard is null) return 0;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}

// 模型级回归。真实控件事件由 WindowChecks 独立验证。
internal static class SelfTest
{
    internal static int Run()
    {
        var fail = 0;
        void Check(string name, bool ok) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} | {name}"); if (!ok) fail++; }

        var tmpRoot = DebugLog.TestDirectory;
        Directory.CreateDirectory(tmpRoot);
        var cfgPath = Path.Combine(tmpRoot, "config.json");
        File.WriteAllText(cfgPath, """
        {
          "dirs": ["/proj/a", "/proj/b"],
          "tools": [
            { "name": "opencode", "cmd": "opencode" },
            { "name": "omp", "cmd": "omp", "args": ["--model", "x"], "env": { "HTTPS_PROXY": "http://p" } }
          ],
          "pathPrepend": ["/custom/bin"],
          "copy": { "defaultFlags": [] }
        }
        """);
        var logDir = Path.Combine(tmpRoot, "logs");
        var relayDir = Path.Combine(tmpRoot, "relay");
        var homeDir = Path.Combine(tmpRoot, "home");
        Directory.CreateDirectory(homeDir);
        var mem = Path.Combine(tmpRoot, "last-copy.json");

        var fakeRunner = new FakeRunner();
        var disk = new DiskFileSystem();
        var svc = new PlatformServices(new PosixPlatformServices(logDir, relayDir), new RecordingTerminal(),
            new PosixScriptBuilder(), new PosixToolchainAdapter(fakeRunner), fakeRunner, disk, new JsonConfigStore(disk, tmpRoot));
        var baseClip = new TestClipboard();
        var baseDlg = new TestDialogService();
        var vm = new MainViewModel(svc, baseDlg, new TestNotifier(), mem, logDir, 200, relayDir,
            cfgPath, baseClip, homeDir, 40);

        // D06 初始状态栏「就绪」/ D01/D02/D04/D05/C15
        Check("D06 状态栏初始就绪", vm.Status.Contains("就绪"));
        Check("D01 保留属性默认选中", vm.Preserve);
        Check("D02 断点续传默认选中", vm.Resume);
        Check("D04 高级选项默认收起", !vm.AdvancedVisible);
        Check("D05 折叠标题", vm.AdvancedTitle == "高级选项 ▸");
        Check("C15 tooltip 报当前值", vm.AdvancedSummary == "保留属性 ✓ · 断点续传 ✓ · 不限速");

        // A 焦点源→解析（F01/F02）
        vm.Connection = "user@h";
        vm.NoteFocus(true);
        vm.ParseCommand.Execute(null);
        Check("A 焦点源解析回填", vm.Source == "user@h:" && vm.Host == "h" && vm.User == "user");
        Check("T02 解析状态栏逐字", vm.Status.StartsWith("已解析：user@h，已填入源路径：user@h:"));

        // A2 已写好的路径保留：解析只换 host 前缀（不覆盖路径）
        vm.Source = "/tmp/keep";
        vm.Connection = "u9@h9";
        vm.NoteFocus(true);
        vm.ParseCommand.Execute(null);
        Check("A2 解析保留原路径", vm.Source == "u9@h9:/tmp/keep" && vm.Host == "h9" && vm.User == "u9");

        // A3 重新解析覆盖凭据，焦点在目标则只填目标
        vm.Source = "/tmp/x";
        vm.Connection = "u2@h2";
        vm.NoteFocus(false);
        vm.ParseCommand.Execute(null);
        Check("A3 重新解析覆盖凭据", vm.User == "u2" && vm.Host == "h2" && vm.Target == "u2@h2:" && vm.Source == "/tmp/x");

        // H 密码不落明文且一次说全（T03）
        vm.Connection = "user:pw@h3";
        vm.NoteFocus(false);
        vm.ParseCommand.Execute(null);
        Check("H 密码不落明文且一次说全", !vm.Status.Contains("pw") && vm.Status.Contains("不保存")
            && vm.Target == "user@h3:" && vm.Host == "h3");

        // K 无效路径拦截（F04/T08）：不弹输入框、不发 ssh，只写状态栏
        vm.Source = "/local/path";
        var promptsBefore = baseDlg.Prompts.Count;
        vm.BrowseSourceCommand.Execute(null);
        Check("K 无效远端路径拦下且不弹输入框", vm.Status.Contains("不是有效的远端地址") && baseDlg.Prompts.Count == promptsBefore);

        // T07 非目录提示
        vm.NotifyNotDirectory("file.txt");
        Check("T07 非目录文案", vm.Status.Contains("不是目录，无法进入"));

        // P 按钮覆盖：每个按钮 Execute 都不崩
        try
        {
            vm.PickSourceCommand.Execute(null);
            vm.PickTargetCommand.Execute(null);
            vm.PickSourceFileCommand.Execute(null);
            vm.PickTargetFileCommand.Execute(null);
            vm.ToggleAdvancedCommand.Execute(null);
            Check("D05 展开后标题", vm.AdvancedTitle == "高级选项 ▾");
            vm.RefreshCommand.Execute(null);
            vm.OpenLogDirCommand.Execute(null);
            vm.OpenStagingDirCommand.Execute(null);
            vm.OpenConfigCommand.Execute(null);
            vm.SelectSuggestionCommand.Execute("x");
            vm.UseRemoteDirCommand.Execute(null);
            vm.RemoteUpCommand.Execute(null);
            vm.PickHostSuggestionCommand.Execute("x");
            Check("P 按钮覆盖契约", true);
        }
        catch (Exception e) { Check("P 按钮覆盖契约", false); Console.WriteLine(e); }

        // T10/T11 启动失败文案
        Check("T10 没跑起来文案接线", LaunchVerdict.LaunchNotStartedNotice("/tmp/x.command").Contains("Sandbox"));
        Check("T11 打开失败文案接线", LaunchVerdict.LaunchOpenFailedNotice("/tmp/x.command").Contains("没能交给终端"));

        consoleHeader("配置驱动启动网格 / 其他目录 / 刷新");
        {
            var dlg = new TestDialogService();
            var clip = new TestClipboard();
            var term = new RecordingTerminal { WriteMarker = true };
            var menu = NewMenu(term, new FakeRunner(), dlg, clip, cfgPath, logDir, relayDir, 200);
            Check("FR-1 dirs 分组渲染", menu.Dirs.Count == 2 && menu.Dirs[0].Label == "📂 a"
                && menu.Dirs[0].Tools.Count == 2 && menu.Dirs[1].Label == "📂 b");
            Check("FR-1 其他目录下拉含全部工具", menu.OtherTools.Count == 2 && menu.SelectedOtherTool?.Name == "opencode");
            var item = menu.Dirs[0].Tools[1]; // omp：args/env
            menu.LaunchToolInDir(item.Dir, item.Tool);
            Check("F06 启动用配置目录（不是应用配置目录）", term.WorkingDir == "/proj/a");
            Check("F06 启动行带 args/env", term.LastCmd.Contains("cd '/proj/a'") && term.LastCmd.Contains("--model")
                && term.LastCmd.Contains("HTTPS_PROXY"));
            Check("FR-1 pathPrepend 注入", term.LastOpt.PathPrepend.Count == 1 && term.LastOpt.PathPrepend[0] == "/custom/bin");
            Check("F06 启动实证", WaitUntil(() => menu.Status.Contains("已启动 omp（已实证）"), 2000));

            // 启动没跑起来 → 剪贴板放脚本路径 + 弹窗（带在 Finder 中显示）
            var term2 = new RecordingTerminal { WriteMarker = false };
            var dlg2 = new TestDialogService { AlertResult = 1 }; // 选「在 Finder 中显示」
            var clip2 = new TestClipboard();
            var menu2 = NewMenu(term2, new FakeRunner(), dlg2, clip2, cfgPath, logDir, relayDir, 150);
            menu2.LaunchToolInDir(menu2.Dirs[0].Dir, menu2.Dirs[0].Tools[0].Tool);
            Check("F06 没跑起来不谎报成功", WaitUntil(() => menu2.Status.Contains("没跑起来"), 2000));
            Check("F06 没跑起来剪贴板放脚本路径", clip2.Text == term2.ScriptPath && clip2.Text.EndsWith(".command"));
            Check("F06 没跑起来弹窗", WaitUntil(() => dlg2.Alerts.Any(a => a.Title == "没能打开终端窗口"
                && a.Body.Contains("没跑起来") && a.Buttons.Contains("在 Finder 中显示")), 2000));
            Check("F06 弹窗选定位则定位脚本", WaitUntil(() => dlg2.RevealedInFinder.Contains(term2.ScriptPath), 2000));

            // 其他目录：先选 CLI，再选目录（只选目录）
            dlg.FolderResult = "/picked/dir";
            menu.LaunchOtherDirCommand.Execute(null);
            Check("FR-2 其他目录启动到选择目录", WaitUntil(() => term.WorkingDir == "/picked/dir", 2000));

            // 刷新：重读配置
            File.WriteAllText(cfgPath, """{ "dirs": ["/proj/c"], "tools": [ {"name":"opencode","cmd":"opencode"} ] }""");
            menu.RefreshCommand.Execute(null);
            Check("F07 刷新重读配置", menu.Dirs.Count == 1 && menu.Dirs[0].Label == "📂 c" && menu.OtherTools.Count == 1);

            // 文件不存在时创建缺省配置
            var newCfg = Path.Combine(tmpRoot, "newconfig", "config.json");
            var menu3 = NewMenu(new RecordingTerminal(), new FakeRunner(), new TestDialogService(),
                new TestClipboard(), newCfg, logDir, relayDir, 150);
            Check("FR-1 缺省配置首次创建", File.Exists(newCfg) && menu3.Dirs.Count == 2
                && menu3.Dirs[0].Label == "📂 project-a" && menu3.Config.PathPrepend.Count == 3);
        }

        consoleHeader("清除中转暂存（确认 + 大小）");
        {
            var dlg = new TestDialogService();
            var tempRelay = Path.Combine(tmpRoot, "relay-clear");
            Directory.CreateDirectory(tempRelay);
            File.WriteAllBytes(Path.Combine(tempRelay, "part.bin"), new byte[2048]);
            var menu = NewMenu(new RecordingTerminal(), new FakeRunner(), dlg, new TestClipboard(),
                cfgPath, logDir, tempRelay, 150);
            dlg.AlertResult = 1; // 取消
            menu.ClearStagingCommand.Execute(null);
            Check("M07 清除前先确认且报大小", WaitUntil(() => dlg.Alerts.Count == 1, 2000)
                && dlg.Alerts[0].Title == "清除中转暂存？" && dlg.Alerts[0].Body.Contains("2.0 KB")
                && Directory.Exists(tempRelay));
            dlg.AlertResult = 0; // 确认
            menu.ClearStagingCommand.Execute(null);
            Check("M07 确认后删除并报释放大小", WaitUntil(() => !Directory.Exists(tempRelay), 2000)
                && menu.Status.Contains("已清除中转暂存（释放 2.0 KB）"));
            menu.ClearStagingCommand.Execute(null);
            Check("M07 暂存为空时说明", WaitUntil(() => dlg.Alerts.Count == 3, 2000)
                && dlg.Alerts[2].Title == "中转暂存是空的");
        }

        consoleHeader("拷贝表单校验 / 直拷 / 结果回收 / 落盘回填");
        var tmp = Path.Combine(tmpRoot, "copy");
        Directory.CreateDirectory(tmp);
        var mem2 = Path.Combine(tmp, "last-copy.json");
        var logs2 = Path.Combine(tmp, "logs");
        Directory.CreateDirectory(logs2);
        var copyCfg = Path.Combine(tmp, "config.json");
        File.WriteAllText(copyCfg, """{ "dirs": [], "tools": [], "pathPrepend": ["/custom/bin"] }""");
        CopyFormViewModel NewCopy(RecordingTerminal t, FakeRunner r, IDialogService d = null,
            TestClipboard clip = null, int waitMs = 150, int pollMs = 40, string home = null, string cfg = null) =>
            new(t, new PosixScriptBuilder(), new PosixToolchainAdapter(r), d ?? new TestDialogService(),
                new TestNotifier(), new DiskFileSystem(), r, new PosixPlatformServices(), mem2, logs2,
                waitMs, clip ?? new TestClipboard(), home ?? homeDir, pollMs, cfg ?? copyCfg);

        // 校验文案
        {
            var cv = NewCopy(new RecordingTerminal(), new FakeRunner());
            cv.StartCopyCommand.Execute(null);
            Check("F05 两框都空报错", cv.Status == "请填写源路径和目标路径");
            cv.Source = "/tmp/a";
            cv.StartCopyCommand.Execute(null);
            Check("F05 缺目标报错", cv.Status == "请填写目标路径");
            cv.Source = "";
            cv.Target = "u@h:/x";
            cv.StartCopyCommand.Execute(null);
            Check("F05 缺源报错", cv.Status == "请填写源路径");
            cv.Source = "/tmp/a"; cv.Target = "/tmp/b"; cv.Bwlimit = "abc";
            cv.StartCopyCommand.Execute(null);
            Check("F05 限速非法逐字报错", cv.Status == "限速只接受数字（MB/s，可带小数），留空表示不限速；当前填的是「abc」");
            // 相对路径用解析结果补 host 前缀
            var tRel = new RecordingTerminal { WriteMarker = true };
            var cvRel = NewCopy(tRel, new FakeRunner());
            cvRel.User = "u"; cvRel.Host = "h"; cvRel.Source = "data"; cvRel.Target = "/tmp/b";
            cvRel.StartCopyCommand.Execute(null);
            Check("F05 相对路径补 host 前缀", WaitUntil(() => tRel.LastCmd != null, 2000)
                && tRel.LastCmd.Contains("u@h:data"));
        }

        // S1/S2/S3：本地拷贝 → 直拷 rsync → 标记实证 → 运行中状态 → 落盘 last-copy
        var t1 = new RecordingTerminal { WriteMarker = true };
        var r1 = new FakeRunner();
        var cv1 = NewCopy(t1, r1);
        cv1.Source = "/tmp/a";
        cv1.Target = "/tmp/b";
        cv1.StartCopyCommand.Execute(null);
        Check("S1 本地拷贝走直拷 rsync（非中转）",
            WaitUntil(() => t1.LastCmd != null, 2000)
            && t1.LastCmd.StartsWith("rsync -r -a") && !t1.LastCmd.Contains("mkdir -p"));
        Check("S1 日志路径传给了脚本", t1.LastOpt.LogPath.EndsWith(".log")
            && t1.LastCmd.Contains(t1.LastOpt.LogPath));
        Check("S1 启动实证后状态为运行中", WaitUntil(() => cv1.Status.Contains("运行中"), 2000));
        Check("S1 pathPrepend 透传到脚本", t1.LastOpt.PathPrepend.Count == 1 && t1.LastOpt.PathPrepend[0] == "/custom/bin");
        Check("S2 last-copy 落盘", File.Exists(mem2) && File.ReadAllText(mem2).Contains("/tmp/a") && File.ReadAllText(mem2).Contains("/tmp/b"));
        var cvRestore = NewCopy(t1, r1);
        cvRestore.LoadLastCopy(mem2);
        Check("S2 last-copy 回填", cvRestore.Source == "/tmp/a" && cvRestore.Target == "/tmp/b" && cvRestore.Status.Contains("已回填上次任务"));

        cvRestore.Source = "/tmp/new";
        cvRestore.LoadLastCopy(mem2);
        Check("S2 恢复不覆盖已有编辑", cvRestore.Source == "/tmp/new");
        var fast = NewCopy(new RecordingTerminal { FinishImmediately = true, WriteMarker = true }, new FakeRunner());
        fast.Source = "/tmp/small"; fast.Target = "/tmp/out";
        fast.StartCopyCommand.Execute(null);
        Check("S2 快速任务启动返回前已结束也能回收", WaitUntil(() => fast.Status.Contains("拷贝完成"), 500));
        var rejected = new RecordingTerminal { Reject = true };
        var rejectedDlg = new TestDialogService(); var rejectedClip = new TestClipboard();
        var blocked = NewCopy(rejected, new FakeRunner(), rejectedDlg, rejectedClip);
        blocked.Source = "/tmp/blocked"; blocked.Target = "/tmp/out";
        blocked.StartCopyCommand.Execute(null);
        Check("S2 终端拒绝立即提示和复制路径", rejectedDlg.Alerts.Count == 1 && rejectedClip.Text == rejected.ScriptPath);

        // S3：无 rsync → 降级 scp 且状态栏明说
        var t3 = new RecordingTerminal { WriteMarker = true };
        var r3 = new FakeRunner { RsyncAvailable = false };
        var cv3 = NewCopy(t3, r3);
        cv3.Source = "/tmp/a";
        cv3.Target = "u@h:/data";
        cv3.StartCopyCommand.Execute(null);
        Check("S3 无 rsync 降级 scp 明说", WaitUntil(() => t3.LastCmd != null, 2000)
            && t3.LastCmd.StartsWith("scp -r") && cv3.Status.Contains("已降级 scp"));

        // S4：open 提交但终端没跑（无标记无日志）→ 到时限给 Sandbox 指引 + 剪贴板 + 弹窗
        var t4 = new RecordingTerminal { WriteMarker = false };
        var r4 = new FakeRunner();
        var dlg4 = new TestDialogService();
        var clip4 = new TestClipboard();
        var cv4 = NewCopy(t4, r4, dlg4, clip4, 150);
        cv4.Source = "/tmp/a";
        cv4.Target = "/tmp/b";
        cv4.StartCopyCommand.Execute(null);
        Check("S4 无标记不谎报成功", WaitUntil(() => cv4.Status.Contains("没跑起来"), 2000) && !cv4.Status.Contains("运行中"));
        Check("S4 没跑起来剪贴板放脚本路径", clip4.Text == t4.ScriptPath && clip4.Text.EndsWith(".command"));
        Check("S4 没跑起来弹窗", WaitUntil(() => dlg4.Alerts.Any(a => a.Title == "没能打开终端窗口"), 2000));

        // S4b：拷贝完成 → 退出码 0 写回状态栏
        var t4b = new RecordingTerminal { WriteMarker = true };
        var cv4b = NewCopy(t4b, new FakeRunner());
        cv4b.Source = "/tmp/a"; cv4b.Target = "/tmp/b";
        cv4b.StartCopyCommand.Execute(null);
        WaitUntil(() => t4b.LastOpt != null, 1000);
        File.AppendAllText(t4b.LastOpt.LogPath, "[2026-12-22 10:00:00] 开始 a → b\n[2026-12-22 10:00:05] 结束，退出码 0\n");
        Check("S4b 拷贝完成写回状态栏", WaitUntil(() => cv4b.Status.StartsWith("✅ 拷贝完成（退出码 0）· 日志："), 2000));

        // S4c：拷贝失败 → 退出码非 0 写回状态栏
        var t4c = new RecordingTerminal { WriteMarker = true };
        var cv4c = NewCopy(t4c, new FakeRunner());
        cv4c.Source = "/tmp/a"; cv4c.Target = "/tmp/b";
        cv4c.StartCopyCommand.Execute(null);
        WaitUntil(() => t4c.LastOpt != null, 1000);
        File.AppendAllText(t4c.LastOpt.LogPath, "[2026-12-22 10:00:00] 开始 a → b\n[2026-12-22 10:00:09] 结束，退出码 2\n");
        Check("S4c 拷贝失败写回状态栏", WaitUntil(() => cv4c.Status.StartsWith("❌ 拷贝失败（退出码 2）· 菜单「工具 → 打开日志目录」看明细"), 2000));

        // S5：浏览远端 → 起始路径确认（默认 plan.StartPath）→ 列目录 → 选文件 / 进目录 / 上一级 / 选当前目录
        var t5 = new RecordingTerminal();
        var r5 = new FakeRunner();
        var dlg5 = new TestDialogService();
        var cv5 = NewCopy(t5, r5, dlg5);
        cv5.Source = "u@h.lan:/data";
        cv5.BrowseSourceCommand.Execute(null);
        Check("F04 浏览远端先问起始路径", WaitUntil(() => dlg5.Prompts.Count == 1, 2000)
            && dlg5.Prompts[0].Title == "浏览远端目录" && dlg5.Prompts[0].Initial == "/data");
        Check("S5 远端列表填充", WaitUntil(() => cv5.Suggestions.Count == 2, 2000)
            && cv5.Suggestions.Contains("dirA/") && cv5.Suggestions.Contains("fileB"));
        Check("S5 列出状态文案", cv5.Status.Contains("已列出 /data：共 2 项"));
        cv5.SelectRemoteEntry("fileB");
        Check("S5 点文件选为路径", cv5.Source == "u@h.lan:/data/fileB" && cv5.Status.Contains("已选择远端路径 /data/fileB"));
        Check("S5 选文件后退出浏览", !cv5.RemoteVisible && cv5.Suggestions.Count == 0);
        cv5.Source = "u@h.lan:/data";
        cv5.BrowseSourceCommand.Execute(null);
        Check("S5 重新进入浏览", WaitUntil(() => cv5.Suggestions.Count == 2, 2000));
        cv5.SelectRemoteEntry("dirA/");
        Check("S5 点目录进入下一层", WaitUntil(() => cv5.Status.Contains("已列出 /data/dirA"), 2000));
        cv5.RemoteUpCommand.Execute(null);
        Check("S5 上一级回父目录", WaitUntil(() => cv5.Status.Contains("已列出 /data：共 2 项"), 2000));
        cv5.SelectRemoteEntry("dirA/");
        WaitUntil(() => cv5.Status.Contains("已列出 /data/dirA"), 2000);
        cv5.UseRemoteDirCommand.Execute(null);
        Check("S5 选当前远端目录为路径", cv5.Source == "u@h.lan:/data/dirA" && cv5.Status.Contains("已选择远端路径 /data/dirA"));

        Check("S5 选目录后退出浏览", !cv5.RemoteVisible && cv5.Suggestions.Count == 0);
        // S5c：远端浏览失败 → 状态栏 + 失败弹窗（排查建议）
        var r5c = new FakeRunner { LsFails = true };
        var dlg5c = new TestDialogService();
        var cv5c = NewCopy(new RecordingTerminal(), r5c, dlg5c);
        cv5c.Source = "u@h.lan:/data";
        cv5c.BrowseSourceCommand.Execute(null);
        Check("S5c 远端失败文案与弹窗", WaitUntil(() => cv5c.Status.StartsWith("远端浏览失败："), 2000)
            && WaitUntil(() => dlg5c.Alerts.Any(a => a.Title == "远端浏览失败" && a.Body.Contains("ssh-copy-id")), 2000));

        // S5d：起始路径可改
        var dlg5d = new TestDialogService { PromptResult = "/opt" };
        var cv5d = NewCopy(new RecordingTerminal(), new FakeRunner(), dlg5d);
        cv5d.Source = "u@h.lan:/data";
        cv5d.BrowseSourceCommand.Execute(null);
        Check("S5d 起始路径按用户输入", WaitUntil(() => cv5d.Status.Contains("已列出 /opt"), 2000));

        // S6：选择目录 / 选择文件 分开（自测注入桩，真实 app 走 Avalonia StorageProvider）
        var cv6 = NewCopy(new RecordingTerminal(), new FakeRunner());
        cv6.PickSourceCommand.Execute(null);
        Check("S6 选目录回填", WaitUntil(() => cv6.Source == "/tmp/test-dir", 1000));
        cv6.PickSourceFileCommand.Execute(null);
        Check("S6 选文件回填", WaitUntil(() => cv6.Source == "/tmp/test-file.txt", 1000));
        cv6.PickTargetCommand.Execute(null);
        Check("S6 目标选目录回填", WaitUntil(() => cv6.Target == "/tmp/test-dir", 1000));
        // 选完路径再解析：前缀补到刚选的框（热点记录）
        cv6.Connection = "u@h";
        cv6.ParseCommand.Execute(null);
        Check("S6 选路径后解析补到该框", cv6.Target == "u@h:/tmp/test-dir");

        consoleHeader("免密主机联想（~/.ssh/config）");
        {
            var sshDir = Path.Combine(homeDir, ".ssh");
            Directory.CreateDirectory(sshDir);
            File.WriteAllText(Path.Combine(sshDir, "config"), "Host myserver\n  HostName 10.0.0.5\n  User alice\n\nHost wild*\n  HostName x\n");
            var cv7 = NewCopy(new RecordingTerminal(), new FakeRunner());
            // 连接串框：输入 >=2 字符 → 去抖后弹候选 → 选中回填（匹配 host/user/display，与原版一致按 HostName）
            cv7.Connection = "10.0.0";
            cv7.OnFieldEdited(TriggerField.conn);
            Check("F07 主机联想弹出", WaitUntil(() => cv7.HostSuggestions.Count == 1, 2000)
                && cv7.HostSuggestions[0].Text == "alice@10.0.0.5" && cv7.HostSuggestionsVisible);
            cv7.PickHostSuggestionCommand.Execute(cv7.HostSuggestions[0].Text);
            Check("F07 选中主机回填连接串与凭据", cv7.Connection == "alice@10.0.0.5" && cv7.Host == "10.0.0.5"
                && cv7.User == "alice" && cv7.Status == "已填入连接串 alice@10.0.0.5");
            Check("F07 选中后收起候选", !cv7.HostSuggestionsVisible);
            // 路径框：已有前缀时补 user@host: 前缀
            var cv7b = NewCopy(new RecordingTerminal(), new FakeRunner());
            cv7b.Source = "10.0";
            cv7b.OnFieldEdited(TriggerField.source);
            Check("F07 路径框输入也联想", WaitUntil(() => cv7b.HostSuggestions.Count == 1, 2000));
            cv7b.CommitHostSuggestion();
            Check("F07 回车采用候选并填源路径前缀", cv7b.Source == "alice@10.0.0.5:" && cv7b.Host == "10.0.0.5"
                && cv7b.Status == "已填入源路径前缀 alice@10.0.0.5");
            // 键盘移动 / Esc 收起
            var cv7c = NewCopy(new RecordingTerminal(), new FakeRunner());
            cv7c.Connection = "alice";
            cv7c.OnFieldEdited(TriggerField.conn);
            WaitUntil(() => cv7c.HostSuggestions.Count >= 1, 2000);
            cv7c.MoveHostSuggestion(1);
            cv7c.DismissHostSuggestions();
            Check("F07 Esc 收起候选", !cv7c.HostSuggestionsVisible);
            // 通配 Host 不进候选；输入远端路径（含冒号）不联想
            cv7c.Connection = "x";
            cv7c.OnFieldEdited(TriggerField.conn);
            Thread.Sleep(250);
            Check("F07 通配 Host 不进候选", !cv7c.HostSuggestionsVisible);
            cv7c.Connection = "u@host:2200";
            cv7c.OnFieldEdited(TriggerField.conn);
            Thread.Sleep(250);
            Check("F07 含冒号路径不联想", !cv7c.HostSuggestionsVisible);
            // ~/.ssh/config 改动后自动重载
            File.AppendAllText(Path.Combine(sshDir, "config"), "\nHost mysecond\n  HostName 10.0.0.9\n");
            var cv7d = NewCopy(new RecordingTerminal(), new FakeRunner());
            cv7d.Connection = "10.";
            cv7d.OnFieldEdited(TriggerField.conn);
            Check("F07 ssh/config 变更后重载", WaitUntil(() => cv7d.HostSuggestions.Count == 2, 2000));
        }

        Console.WriteLine($"----\n自测: {fail} FAIL");
        return fail == 0 ? 0 : 1;
    }

    private static void consoleHeader(string title) => Console.WriteLine($"== {title} ==");

    private static MenuViewModel NewMenu(RecordingTerminal term, FakeRunner runner, IDialogService dlg,
        IClipboard clip, string configPath, string logDir, string relayDir, int waitMs) =>
        new(new PosixPlatformServices(), new TestNotifier(), dlg, clip, new DiskFileSystem(), term,
            new PosixScriptBuilder(), configPath, logDir, relayDir, waitMs);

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
    public string WorkingDir;
    public string ScriptPath;
    public LaunchOptions LastOpt;
    public bool WriteMarker;
    public bool FinishImmediately;
    public bool Reject;
    public LaunchReport Launch(string workingDir, string cmdLine, LaunchOptions opt)
    {
        LastCmd = cmdLine; WorkingDir = workingDir; LastOpt = opt;
        var script = Path.Combine(DebugLog.TestDirectory, $"fake-{Guid.NewGuid():N}.command");
        ScriptPath = script;
        if (Reject) return LaunchReport.OpenFailed(script);
        if (FinishImmediately)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(opt.LogPath));
            File.AppendAllText(opt.LogPath, "[test] 开始 task\n[test] 结束，退出码 0\n");
        }
        var report = LaunchReport.Submitted(script);
        if (WriteMarker) File.WriteAllText(report.MarkerPath, "");
        return report;
    }
    public string Describe() => "fake";
}

internal sealed class FakeRunner : IProcessRunner
{
    public bool RsyncAvailable = true;
    public bool LsFails;
    public string RsyncVersion = "rsync  version 3.2.7  protocol version 31";
    public string LsOutput = "dirA/\nfileB\n";
    public ProcessResult Run(string file, IReadOnlyList<string> args, int timeoutMs = 10000)
    {
        var joined = string.Join(" ", args);
        if (joined.Contains("command -v rsync"))
            return RsyncAvailable ? new ProcessResult(0, "/usr/bin/rsync\n", "") : new ProcessResult(1, "", "");
        if (joined.Contains("--version")) return new ProcessResult(0, RsyncVersion, "");
        if (joined.Contains("ls -1p"))
            return LsFails ? new ProcessResult(1, "", "Permission denied") : new ProcessResult(0, LsOutput, "");
        return new ProcessResult(0, "", "");
    }
}
