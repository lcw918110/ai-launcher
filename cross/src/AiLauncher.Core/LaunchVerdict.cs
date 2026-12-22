namespace AiLauncher.Core;

// 启动实证判定：平台中性，只依赖「标记文件」抽象；生成标记文件的脚本归 IScriptBuilder。
public static class LaunchVerdict
{
    public const int GraceSeconds = 8;

    public static string StartMarkerPath(string scriptPath) => scriptPath + ".started";

    public static LaunchStart LaunchStartVerdict(bool hasMarker, int waitedSeconds) =>
        hasMarker ? LaunchStart.started
                  : (waitedSeconds >= GraceSeconds ? LaunchStart.notStarted : LaunchStart.waiting);

    public static string LaunchNotStartedNotice(string scriptPath)
    {
        var name = Path.GetFileName(scriptPath);
        return "⚠️ 脚本没跑起来：macOS 没有把「" + name + "」交给终端"
            + "（如果弹出了「不允许 Sandbox 在终端中打开文稿」，原因就是这个：发起请求的进程处在受限沙箱里，"
            + "系统直接拒掉这次文稿交接，而且不返回任何错误码）。"
            + "脚本已留在 " + scriptPath + "，把它粘贴到终端里执行即可。";
    }

    public static string LaunchOpenFailedNotice(string scriptPath)
    {
        var tail = scriptPath.Length == 0
            ? "（脚本没写出来，检查临时目录权限后重试）"
            : "脚本已留在 " + scriptPath + "，把它粘贴到终端里执行即可。";
        return "⚠️ 没能交给终端（open 就失败了）：检查「系统设置 → 隐私与安全性」后重试。" + tail;
    }
}

public static class LoggingPolicy
{
    public static DebugLogDecision Decide(int size, int limit) =>
        size >= limit ? DebugLogDecision.rotate : DebugLogDecision.append;

    public static string RotatedLogPath(string path) => path + ".1";
}

public static class ConfigDefaults
{
    // 对应 defaultConfigJSON()["tools"]；脚本方言 env 导出行不在这里
    public static IReadOnlyList<ToolConfig> DefaultTools() => new[]
    {
        new ToolConfig("opencode", "opencode"),
        new ToolConfig("omp（Oh My Pi）", "omp",
            new[] { "--model", "mistral/deepseek-v4-1-flash-1017:max" },
            new Dictionary<string, string>
            {
                ["HTTP_PROXY"] = "http://127.0.0.1:7890",
                ["HTTPS_PROXY"] = "http://127.0.0.1:7890",
            }),
    };
}
