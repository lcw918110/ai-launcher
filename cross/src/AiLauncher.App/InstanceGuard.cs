using System.Diagnostics;

namespace AiLauncher.App;

internal static class InstanceGuard
{
    public static Mutex Acquire(string name)
    {
        var handle = new Mutex(false, name, out var created);
        if (created) return handle;
        handle.Dispose();
        return null;
    }

    // 使用随机测试命名空间，不能退出或干扰用户的真实窗口。
    public static int Probe(string[] args)
    {
        if (args.Length == 3 && Guid.TryParseExact(args[2], "N", out var key))
        {
            using var child = Acquire($"launcher-test-{key:N}");
            return child == null ? 17 : 0;
        }
        if (args.Length != 2) return 2;
        var id = Guid.NewGuid().ToString("N");
        int Attempt()
        {
            var info = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
            if (Path.GetFileNameWithoutExtension(info.FileName) == "dotnet")
                info.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
            foreach (var arg in new[] { "--selftest", "--instance-probe", id }) info.ArgumentList.Add(arg);
            using var child = Process.Start(info);
            if (!child.WaitForExit(15000)) { child.Kill(); child.WaitForExit(); return -1; }
            return child.ExitCode;
        }
        using (var first = Acquire("launcher-test-" + id))
            if (first == null || Attempt() != 17) return 1;
        if (Attempt() != 0) return 1;
        Console.WriteLine("INSTANCE PASS");
        return 0;
    }
}
