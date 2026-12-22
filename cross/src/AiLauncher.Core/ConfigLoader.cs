using System.Text.Encodings.Web;
using System.Text.Json;

namespace AiLauncher.Core;

// 配置读取（纯函数）：与原版 loadConfig/loadPathPrepend/loadCopyConfig 语义一致。
public static class ConfigLoader
{
    // 原版 defaultPathPrepend
    public static IReadOnlyList<string> DefaultPathPrepend { get; } =
        new[] { "~/.bun/bin", "/opt/homebrew/bin", "/usr/local/bin" };

    public static AppConfig Defaults() => new(
        new[] { "/path/to/project-a", "/path/to/project-b" },
        ConfigDefaults.DefaultTools(),
        DefaultPathPrepend,
        Array.Empty<string>());

    // 首次启动写出的缺省配置（对应原版 defaultConfigJSON；不含任何本机/内网信息）
    public static string DefaultConfigJson()
    {
        var obj = new Dictionary<string, object>
        {
            ["dirs"] = new[] { "/path/to/project-a", "/path/to/project-b" },
            ["tools"] = new object[]
            {
                new Dictionary<string, object> { ["name"] = "opencode", ["cmd"] = "opencode" },
                new Dictionary<string, object>
                {
                    ["name"] = "omp（Oh My Pi）",
                    ["cmd"] = "omp",
                    ["args"] = new[] { "--model", "mistral/deepseek-v4-1-flash-1017:max" },
                    ["env"] = new Dictionary<string, string>
                    {
                        ["HTTP_PROXY"] = "http://127.0.0.1:7890",
                        ["HTTPS_PROXY"] = "http://127.0.0.1:7890",
                    },
                },
            },
            ["pathPrepend"] = DefaultPathPrepend.ToArray(),
            ["copy"] = new Dictionary<string, object> { ["defaultFlags"] = Array.Empty<string>() },
        };
        return JsonSerializer.Serialize(obj, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }) + "\n";
    }

    // 解析 config.json 文本；无法解析时返回 Defaults()（对应原版 loadConfig 的 guard 失败分支）。
    // 合法 JSON 但缺字段：dirs/tools 缺省为空数组，pathPrepend 缺省为默认值（显式 [] 表示不注入）。
    public static AppConfig Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Defaults();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return Defaults();
            var root = doc.RootElement;
            var dirs = root.TryGetProperty("dirs", out var d) && d.ValueKind == JsonValueKind.Array
                ? d.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString() ?? "").ToList()
                : new List<string>();
            var tools = root.TryGetProperty("tools", out var t) && t.ValueKind == JsonValueKind.Array
                ? ParseTools(t)
                : new List<ToolConfig>();
            IReadOnlyList<string> pathPrepend = DefaultPathPrepend;
            if (root.TryGetProperty("pathPrepend", out var p) && p.ValueKind == JsonValueKind.Array)
                pathPrepend = p.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString() ?? "").ToList();
            var flags = new List<string>();
            if (root.TryGetProperty("copy", out var c) && c.ValueKind == JsonValueKind.Object &&
                c.TryGetProperty("defaultFlags", out var f) && f.ValueKind == JsonValueKind.Array)
                flags = f.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString() ?? "").ToList();
            return new AppConfig(dirs, tools, pathPrepend, flags);
        }
        catch
        {
            return Defaults();
        }
    }

    private static List<ToolConfig> ParseTools(JsonElement arr)
    {
        var list = new List<ToolConfig>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString() ?? "" : "";
            var cmd = item.TryGetProperty("cmd", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString() ?? "" : "";
            if (name.Length == 0 || cmd.Length == 0) continue;
            var args = item.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString() ?? "").ToList()
                : (IReadOnlyList<string>)Array.Empty<string>();
            var env = new Dictionary<string, string>();
            if (item.TryGetProperty("env", out var e) && e.ValueKind == JsonValueKind.Object)
                foreach (var kv in e.EnumerateObject())
                    if (kv.Value.ValueKind == JsonValueKind.String)
                        env[kv.Name] = kv.Value.GetString() ?? "";
            list.Add(new ToolConfig(name, cmd, args, env));
        }
        return list;
    }
}
