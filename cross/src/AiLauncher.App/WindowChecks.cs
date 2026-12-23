using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using AiLauncher.App.Views;
using AiLauncher.App.ViewModels;
using AiLauncher.Platform;

namespace AiLauncher.App;

internal static class WindowChecks
{
    public static void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var root = DebugLog.TestDirectory;
        Directory.CreateDirectory(Path.Combine(root, ".ssh"));
        File.WriteAllText(Path.Combine(root, ".ssh", "config"), string.Concat(Enumerable.Range(1, 10).Select(i => $"Host test{i}\n User alice\n")));
        var term = new RecordingTerminal { WriteMarker = true };
        var runner = new FakeRunner();
        var fs = new DiskFileSystem();
        var services = new PlatformServices(new PosixPlatformServices(), term, new PosixScriptBuilder(),
            new PosixToolchainAdapter(runner), runner, fs, new JsonConfigStore(fs, root));
        var memory = Path.Combine(root, "last-copy.json");
        var config = Path.Combine(root, "config.json");
        File.WriteAllText(config, """{"dirs":["/one","/two","/three","/four"],"tools":[{"name":"demo","cmd":"demo"}]}""");
        var vm = new MainViewModel(services, homeDir: root, configPath: config, memoryPath: memory, logDir: root, relayDir: root);
        // 仅统计候选行，滚动条模板自身也含 Button。
        static IEnumerable<Button> Rows(Popup p) => p.Child.GetVisualDescendants().OfType<Button>().Where(x => x.DataContext is SuggestionRow);
        var w = new MainWindow(vm) { Height = 410, ShowActivated = false, ShowInTaskbar = false, Title = "窗口回归（临时配置）" };
        desktop.MainWindow = w;
        w.Opened += async (_, _) =>
        {
            var failures = 0;
            void Check(string name, bool pass) { Console.WriteLine((pass ? "PASS " : "FAIL ") + name); if (!pass) failures++; }
            try
            {
                await Task.Delay(250);
                var boxes = w.GetVisualDescendants().OfType<TextBox>().Where(b => !b.IsReadOnly && b.IsEffectivelyVisible).Take(3).ToArray();
                var popup = w.FindControl<Popup>("HostPopup");
                void Type(TextBox b, string s) { b.SelectAll(); b.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = s }); }
                void KeyPress(Control b, Key k) => b.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = k });
                async Task AwaitRows(TextBox field, string input)
                {
                    Type(field, input);
                    // 冷启动首次渲染含字体加载，等待实际布局完成；超时仍然判失败。
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    while (timer.ElapsedMilliseconds < 1800 && field.IsFocused &&
                        (!popup.IsOpen || popup.Child.Bounds.Height <= 0 || Rows(popup).Count() != 10))
                        await Task.Delay(25);
                    if (!field.IsFocused || !popup.IsOpen)
                        Console.WriteLine($"Input diagnostic: active={w.IsActive}, focus={field.IsFocused}, rows={vm.HostSuggestions.Count}, open={popup.IsOpen}");
                }
                for (int i = 0; i < 3; i++)
                {
                    var b = boxes[i];
                    b.Focus(); b.BringIntoView(); await Task.Delay(70);
                    await AwaitRows(b, "te");
                    Check($"field {i}: anchored visible results", b.IsFocused && popup?.IsOpen == true && popup.PlacementTarget == b && popup.Child.Bounds.Height > 0 && Rows(popup).Count(x => x.IsEffectivelyVisible) == 10 && Rows(popup).First().Classes.Contains("active"));
                    KeyPress(b, Key.Down); KeyPress(b, i == 1 ? Key.Tab : Key.Enter); await Task.Delay(200);
                    Check($"field {i}: select 2 and keep caret", b.Text == "alice@test2" + (i == 2 ? "" : ":") && b.CaretIndex == b.Text.Length && b.IsFocused && !vm.HostSuggestionsVisible);
                    await AwaitRows(b, "ali");
                    Check($"field {i}: immediate retype", vm.HostSuggestionsVisible && popup.IsOpen);
                    for (int j = 0; j < 9; j++) KeyPress(b, Key.Down);
                    bool LastRowInView()
                    {
                        var row = Rows(popup).LastOrDefault();
                        var scroll = popup.Child.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                        return row?.Classes.Contains("active") == true && scroll?.Offset.Y > 0 &&
                            row.TranslatePoint(default, scroll) is { Y: >= 0 } p && row.Bounds.Height > 0 &&
                            p.Y + row.Bounds.Height <= scroll.Bounds.Height + 1;
                    }
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (!LastRowInView() && clock.ElapsedMilliseconds < 1500) await Task.Delay(20);
                    Check($"field {i}: scroll selection", LastRowInView());
                    KeyPress(b,Key.Escape); await Task.Delay(50);
                    Check($"field {i}: escape", !vm.HostSuggestionsVisible && popup?.IsOpen == false);
                }
                Type(boxes[2],"test"); await Task.Delay(60); boxes[0].Focus(); await Task.Delay(280);
                Check("blur during debounce", !vm.HostSuggestionsVisible);
                await AwaitRows(boxes[0], "test"); Check("popup before blur", popup.IsOpen); boxes[1].Focus(); await Task.Delay(60);
                Check("blur after opening", !vm.HostSuggestionsVisible);
                var buttons = w.GetVisualDescendants().OfType<Button>().ToList();
                void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                var advanced = buttons.Single(x => x.Command == vm.ToggleAdvancedCommand);
                var limit = w.GetVisualDescendants().OfType<TextBox>().Single(x => x.PlaceholderText == "不限");
                void Press(Button b)
                {
                    b.Focus(); KeyPress(b, Key.Space);
                    b.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
                }
                bool InView(Control c)
                {
                    var pos = c.TranslatePoint(default, w);
                    return c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Bounds.Height > 0 && pos is { X: >= 0, Y: >= 0 } p &&
                        p.Y + c.Bounds.Height <= w.ClientSize.Height && p.X + c.Bounds.Width <= w.ClientSize.Width;
                }
                var preserve = buttons.OfType<CheckBox>().Single(b => Equals(b.Content,"保留属性"));
                var resume = buttons.OfType<CheckBox>().Single(b => Equals(b.Content,"断点续传"));
                var start = buttons.Single(x => x.Command == vm.StartCopyCommand);
                Check("initially folded", !limit.IsEffectivelyVisible && !preserve.IsEffectivelyVisible && !resume.IsEffectivelyVisible);
                advanced.BringIntoView(); await Task.Delay(150);
                Press(advanced); await Task.Delay(240);
                Check("advanced expands inside viewport", InView(preserve) && InView(resume) && InView(limit) && InView(start));
                Check("original defaults", preserve.IsChecked == true && resume.IsChecked == true && string.IsNullOrEmpty(limit.Text));
                Press(preserve); Check("independent preserve", !vm.Preserve && vm.Resume);
                Press(resume); limit.Focus(); Type(limit,"1.5");
                Press(buttons.Single(x => x.Command == vm.RefreshCommand)); await Task.Delay(100);
                Check("refresh keeps options", !vm.Preserve && !vm.Resume && vm.Bwlimit == "1.5" && limit.Text == "1.5");
                Press(advanced); await Task.Delay(150);
                Check("advanced folds with current tooltip", !limit.IsEffectivelyVisible && ToolTip.GetTip(advanced)?.ToString() == "保留属性 ✗ · 断点续传 ✗ · 限速 1.5 MB/s");
                boxes[1].Focus();
                await AwaitRows(boxes[1], "te");
                var third = Rows(popup).ElementAtOrDefault(2);
                if (third != null) Click(third);
                Check("click third row", boxes[1].Text == "alice@test3:" && !vm.HostSuggestionsVisible);
                boxes[2].Focus();
                Type(boxes[2],"alice@test9");
                Press(buttons.Single(x => x.Command == vm.ParseCommand));
                Check("parse updates visible target", boxes[1].Text == "alice@test9:");
                Check("parsed host updates", w.GetVisualDescendants().OfType<TextBox>().Any(x => x.IsReadOnly && x.Text == "test9"));
                Check("status updates", vm.Status.Length > 0 && w.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == vm.Status));
                boxes[0].Focus(); Type(boxes[0], "t"); await Task.Delay(260);
                Check("short input", !popup.IsOpen);
                Type(boxes[0], "alice@test1:/test"); await Task.Delay(260);
                Check("no suggestions inside remote path", !popup.IsOpen);
                Type(boxes[0], "/tmp/from"); Type(boxes[1], "/tmp/to");
                Press(start); await Task.Delay(100);
                Check("folded values reach terminal", term.LastCmd is { } cmd && cmd.Contains("--bwlimit=1536") && cmd.Contains(" -r") && !cmd.Contains(" -a") && !cmd.Contains("--partial"));
                using var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(memory));
                var last = saved.RootElement;
                Check("last task options", !last.GetProperty("preserveAttrs").GetBoolean() && !last.GetProperty("resume").GetBoolean() && last.GetProperty("bwlimitMBps").GetString() == "1.5");
                boxes[0].Focus(); Type(boxes[0], "/tmp/new"); Press(buttons.Single(x => x.Command == vm.RefreshCommand));
                Check("refresh never overwrites edits", boxes[0].Text == "/tmp/new");
                w.Width = 480; w.Height = 320; await Task.Delay(180);
                advanced.BringIntoView(); await Task.Delay(120); Press(advanced); await Task.Delay(220);
                Check("small window all options reachable", InView(preserve) && InView(resume) && InView(limit) && InView(start));
                Check("small window path fields reachable", boxes.All(b => b.Bounds.Width >= 100));
                Check("small window parsed values not clipped", w.GetVisualDescendants().OfType<TextBox>().Where(b=>b.IsReadOnly).All(b => b.TranslatePoint(default,w)?.X + b.Bounds.Width <= w.ClientSize.Width));
                term.LastCmd = null; limit.Focus(); Type(limit,"bad"); Press(start); await Task.Delay(180);
                Check("invalid rate visible and blocked", term.LastCmd == null && vm.Status.Contains("限速") && w.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == vm.Status && InView(x)));
                Press(preserve); Press(resume); limit.Focus(); Type(limit,"2"); Press(start);
                Check("enabled flags reach terminal", term.LastCmd is { } full && full.Contains(" -a") && full.Contains("--partial-dir=.rsync-partial") && full.Contains("--bwlimit=2048"));
                Type(boxes[0], "alice@test1:/data"); Press(buttons.Single(x => x.Command == vm.BrowseSourceCommand)); await Task.Delay(280);
                var cancel = w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => Equals(b.Content,"取消") && b.IsEffectivelyVisible);
                Check("remote browser visible with cancel", vm.RemoteVisible && cancel != null && InView(cancel));
                if (cancel != null) Press(cancel);
                Check("cancel without changing source", !vm.RemoteVisible && boxes[0].Text == "alice@test1:/data");
                var launch = w.GetVisualDescendants().OfType<Button>().Where(b => Equals(b.Content,"demo")).ToList();
                Check("four configured launch buttons", launch.Count == 4 && launch.All(b => b.Command != null));
                if (launch.Count == 4) Press(launch[2]);
                Check("configured working directory", term.WorkingDir == "/three" && term.LastCmd.Contains("demo"));
                var other = buttons.Single(x => x.Command == vm.LaunchOtherDirCommand);
                other.BringIntoView(); await Task.Delay(120);
                Check("other directory button fits", InView(other));
                File.WriteAllText(config, """{"dirs":["/new"],"tools":[{"name":"demo-long-tool-one","cmd":"one"},{"name":"demo-long-tool-two","cmd":"two"},{"name":"demo-long-tool-three","cmd":"three"}]}""");
                Press(buttons.Single(x => x.Command == vm.RefreshCommand)); await Task.Delay(180);
                var tools = w.GetVisualDescendants().OfType<Button>().Where(b => b.Command == vm.LaunchToolCommand).ToList();
                Check("reload wraps all tools within window width", tools.Count == 3 && tools.All(b => b.TranslatePoint(default,w)?.X + b.Bounds.Width <= w.ClientSize.Width));
                Check("refresh keeps paths and limits", boxes[0].Text == "alice@test1:/data" && limit.Text == "2");
            }
            catch (Exception ex) { failures++; Console.Error.WriteLine(ex); }
            Console.WriteLine($"UI failures: {failures}");
            desktop.Shutdown(failures == 0 ? 0 : 1);
        };
    }
}
