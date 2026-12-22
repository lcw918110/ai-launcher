// B1 golden 基线导出器：只依赖 src/Core.swift（纯逻辑层，无 AppKit）。
// 编译：swiftc -O src/Core.swift scripts/export-golden.swift -o /tmp/ai-launcher-export-golden
// 运行：/tmp/ai-launcher-export-golden <输出路径>
// 用例输入取自 tests/main.swift 的真实断言，不是凭空造的假数据。
// 每条用例记录 input（可复现的输入）与 output（当前 Swift 实现的真实输出），
// 供 C# Parity 逐条比对。script_dialect 类标注 platform_specific=true，不进通用 Parity。
import Foundation

var cases: [[String: Any]] = []
func add(_ id: String, _ fn: String, _ category: String,
         _ input: Any, _ output: Any, platformSpecific: Bool = false) {
    cases.append([
        "id": id, "fn": fn, "category": category,
        "input": input, "output": output,
        "platform_specific": platformSpecific,
    ])
}

// 把枚举/可选值转成稳定字符串，避免 JSONSerialization 对自定义类型无能为力
func dirName(_ d: CopyDirection) -> String { d.rawValue }
func routeName(_ r: CopyRoute) -> String {
    switch r { case .direct: return "direct"; case .relayResume: return "relayResume"
               case .relayTar: return "relayTar"; case .unreachable: return "unreachable" }
}
func flavorName(_ f: RsyncFlavor) -> String {
    switch f { case .none: return "none"; case .openRsync: return "openRsync"; case .full: return "full" }
}
func launchName(_ l: LaunchStart) -> String {
    switch l { case .started: return "started"; case .waiting: return "waiting"; case .notStarted: return "notStarted" }
}
func planDict(_ p: FillPlan) -> [String: Any] {
    var d: [String: Any] = [:]
    if let v = p.sourceValue { d["source"] = v }
    if let v = p.targetValue { d["target"] = v }
    if let v = p.connValue { d["conn"] = v }
    if let v = p.hostValue { d["host"] = v }
    if let v = p.userValue { d["user"] = v }
    return d
}
func browseDict(_ b: BrowseHostPlan) -> [String: Any] {
    ["hostSpec": b.hostSpec, "startPath": b.startPath, "error": b.error, "note": b.note]
}
func outcomeDict(_ o: CopyOutcome) -> [String: Any] {
    var d: [String: Any] = ["started": o.started, "finished": o.finished]
    if let c = o.exitCode { d["exitCode"] = c }
    return d
}
// ConnectionInfo 稳定字典（password 一律脱敏，不进 golden）
func connDict(_ c: ConnectionInfo) -> [String: Any] {
    ["user": c.user, "host": c.host, "port": c.port]
}

// ================= parse（连接串解析 / 脱敏）=================
let p1 = parseConnection("user:pass@example.com:2222")
add("parse.01", "parseConnection", "parse", "user:pass@example.com:2222", connDict(p1))
let p2 = parseConnection("user@[::1]:2200")
add("parse.02", "parseConnection", "parse", "user@[::1]:2200", connDict(p2))
add("parse.03", "parseConnection", "parse", "root@192.168.1.5", connDict(parseConnection("root@192.168.1.5")))
add("parse.04", "stripBrackets", "parse", "[::1]", stripBrackets("[::1]"))
add("parse.05", "stripBrackets", "parse", "user@[::1]", stripBrackets("user@[::1]"))
add("parse.06", "splitHostPort", "parse", "host:2222", ["host": splitHostPort("host:2222").host, "port": splitHostPort("host:2222").port])
add("parse.07", "looksLikeHost", "parse", "example.com", looksLikeHost("example.com"))
add("parse.08", "looksLikeHost", "parse", "user@host", looksLikeHost("user@host"))
add("parse.09", "buildHostSpec", "parse", connDict(p1), buildHostSpec(p1))
add("parse.10", "maskSecret", "parse", "abcdef123456", maskSecret("abcdef123456"))
add("parse.11", "needsParseReminder", "parse", ["conn": "user@h", "user": "", "host": "h", "port": ""],
    needsParseReminder(conn: "user@h", user: "", host: "h", port: ""))

// ================= fill（解析回填规则）=================
add("fill.01", "buildFillPlan", "fill",
    ["trigger": "source", "spec": "u@h", "empty": ["source": true, "target": true, "conn": true, "host": false, "user": false]],
    planDict(buildFillPlan(trigger: .source, spec: "u@h", sourceEmpty: true, targetEmpty: true, connEmpty: true, hostEmpty: false, userEmpty: false)))
add("fill.02", "buildFillPlan", "fill",
    ["trigger": "conn", "spec": "u@h", "empty": ["source": false, "target": false, "conn": true, "host": true, "user": true]],
    planDict(buildFillPlan(trigger: .conn, spec: "u@h", sourceEmpty: false, targetEmpty: false, connEmpty: true, hostEmpty: true, userEmpty: true)))
add("fill.03", "buildFillPlan", "fill",
    ["trigger": "none", "spec": "u@h", "empty": ["source": true, "target": false, "conn": false, "host": false, "user": false]],
    planDict(buildFillPlan(trigger: .none, spec: "u@h", sourceEmpty: true, targetEmpty: false, connEmpty: false, hostEmpty: false, userEmpty: false)))
add("fill.04", "applyHostToPath", "fill", ["path": "/data/x", "hostSpec": "u@h"],
    applyHostToPath("/data/x", hostSpec: "u@h"))

// ================= direction（方向推导 / 直连判定 / 浏览前置）=================
add("direction.01", "deriveDirection", "direction", ["src": "/tmp/a", "dst": "u@h:/tmp/b"],
    dirName(deriveDirection(src: "/tmp/a", dst: "u@h:/tmp/b")))
add("direction.02", "deriveDirection", "direction", ["src": "u@h:/a", "dst": "/tmp/b"],
    dirName(deriveDirection(src: "u@h:/a", dst: "/tmp/b")))
add("direction.03", "deriveDirection", "direction", ["src": "u1@h1:/a", "dst": "u2@h2:/b"],
    dirName(deriveDirection(src: "u1@h1:/a", dst: "u2@h2:/b")))
add("direction.04", "resolveDirectRoute", "direction",
    ["direct": false, "local": true, "resume": true, "flavor": "full"],
    routeName(resolveDirectRoute(directReachable: false, localReachable: true, resume: true, rsyncFlavor: .full)))
add("direction.05", "resolveDirectRoute", "direction",
    ["direct": false, "local": true, "resume": false, "flavor": "full"],
    routeName(resolveDirectRoute(directReachable: false, localReachable: true, resume: false, rsyncFlavor: .full)))
add("direction.06", "browseHostPlan", "direction",
    ["field": "u@h:/data", "credUser": "", "credHost": "", "credPort": "", "otherPaths": [], "knownHosts": ["h"]],
    browseDict(browseHostPlan(fieldText: "u@h:/data", credUser: "", credHost: "", credPort: "", otherPaths: [], knownHosts: ["h"])))
add("direction.07", "browseHostPlan", "direction",
    ["field": "/local/path", "credUser": "", "credHost": "", "credPort": "", "otherPaths": [], "knownHosts": []],
    browseDict(browseHostPlan(fieldText: "/local/path", credUser: "", credHost: "", credPort: "", otherPaths: [], knownHosts: [])))
add("direction.08", "validBrowseHost", "direction", ["host": "h", "knownHosts": ["h"]],
    validBrowseHost("h", knownHosts: ["h"]))

// ================= rsync_args（rsync 参数拼装 / 限速）=================
let cfg1 = CopyConfig(defaultFlags: ["--exclude=.DS_Store"])
let params1 = CopyParams(source: "/tmp/a", target: "u@h:/tmp/b", preserveAttrs: true, resume: true, bwlimitKbps: 512)
add("rsync_args.01", "buildCopyCommand", "rsync_args",
    ["flags": cfg1.defaultFlags, "source": params1.source, "target": params1.target,
     "preserve": true, "resume": true, "bwlimitKbps": 512, "rsync": "full"],
    buildCopyCommand(cfg: cfg1, params: params1, rsyncAvailable: true))
let params2 = CopyParams(source: "u@h:/a", target: "/tmp/b", preserveAttrs: false, resume: false, bwlimitKbps: 0)
add("rsync_args.02", "buildCopyCommand", "rsync_args",
    ["flags": [], "source": params2.source, "target": params2.target,
     "preserve": false, "resume": false, "bwlimitKbps": 0, "rsync": "full"],
    buildCopyCommand(cfg: CopyConfig(defaultFlags: []), params: params2, rsyncAvailable: true))
let params3 = CopyParams(source: "u1@h1:/a", target: "u2@h2:/b", preserveAttrs: true, resume: true, bwlimitKbps: 1024)
add("rsync_args.03", "buildRelayResumeCommand", "rsync_args",
    ["source": params3.source, "target": params3.target, "preserve": true, "resume": true, "bwlimitKbps": 1024, "root": "/tmp/stage"],
    buildRelayResumeCommand(params: params3, root: "/tmp/stage"))
add("rsync_args.04", "buildRelayCopyCommand", "rsync_args",
    ["source": params3.source, "target": params3.target],
    buildRelayCopyCommand(params: params3))
add("rsync_args.05", "bwlimitFlag", "rsync_args", ["kbps": 512], bwlimitFlag(512))
add("rsync_args.06", "bwlimitFlag", "rsync_args", ["kbps": 0], bwlimitFlag(0))
add("rsync_args.07", "parseBwlimitMBps", "rsync_args", ["text": "0.5"], parseBwlimitMBps("0.5") as Any)
add("rsync_args.08", "parseBwlimitMBps", "rsync_args", ["text": "-1"], parseBwlimitMBps("-1") as Any)

// ================= launch_verdict（启动实证判定）=================
add("launch_verdict.01", "startMarkerPath", "launch_verdict",
    ["script": "/tmp/x.command"], startMarkerPath(for: "/tmp/x.command"))
add("launch_verdict.02", "launchStartVerdict", "launch_verdict",
    ["hasMarker": true, "waited": 0], launchName(launchStartVerdict(hasMarker: true, waitedSeconds: 0)))
add("launch_verdict.03", "launchStartVerdict", "launch_verdict",
    ["hasMarker": false, "waited": 0], launchName(launchStartVerdict(hasMarker: false, waitedSeconds: 0)))
add("launch_verdict.04", "launchStartVerdict", "launch_verdict",
    ["hasMarker": false, "waited": 999], launchName(launchStartVerdict(hasMarker: false, waitedSeconds: 999)))
add("launch_verdict.05", "launchNotStartedNotice", "launch_verdict",
    ["script": "/tmp/x.command"], launchNotStartedNotice(scriptPath: "/tmp/x.command"))
add("launch_verdict.06", "launchOpenFailedNotice", "launch_verdict",
    ["script": "/tmp/x.command"], launchOpenFailedNotice(scriptPath: "/tmp/x.command"))

// ================= path（路径拆分 / 拼接）=================
add("path.01", "splitRemoteSpec", "path", ["p": "u@h:2222:/data/x"],
    splitRemoteSpec("u@h:2222:/data/x").map { ["host": $0.host, "port": $0.port, "path": $0.path] } as Any)
add("path.02", "splitRemotePath", "path", ["p": "u@h:/data/x"],
    splitRemotePath("u@h:/data/x").map { ["host": $0.host, "path": $0.path] } as Any)
add("path.03", "remoteJoin", "path", ["base": "/data", "name": "sub dir"], remoteJoin(base: "/data", name: "sub dir"))
add("path.04", "remoteParent", "path", ["p": "/data/sub/x"], remoteParent("/data/sub/x"))
add("path.05", "splitDirAndName", "path", ["p": "/data/sub/x"],
    ["dir": splitDirAndName("/data/sub/x").dir, "name": splitDirAndName("/data/sub/x").name])
add("path.06", "isRemotePath", "path", ["p": "u@h:/x"], isRemotePath("u@h:/x"))
add("path.07", "safeFileComponent", "path", ["name": "a/b c"], safeFileComponent("a/b c"))

// ================= format（文案 / 大小 / 哈希）=================
add("format.01", "humanSize", "format", ["bytes": 1536], humanSize(1536))
add("format.02", "humanSize", "format", ["bytes": 0], humanSize(0))
add("format.03", "shortHash", "format", ["s": "abc"], shortHash("abc"))
add("format.04", "maskSecret", "format", ["s": "x"], maskSecret("x"))
add("format.05", "dirLabel", "format", ["path": "/tmp/a"], dirLabel("/tmp/a"))
add("format.06", "passwordNotice", "format", ["info": connDict(p1)], passwordNotice(p1))
add("format.07", "advancedSummary", "format", ["preserve": true, "resume": true, "bw": "0.5"],
    advancedSummary(preserve: true, resume: true, bwlimit: "0.5"))

// ================= rsync_flavor（版本解析）=================
add("rsync_flavor.01", "parseRsyncFlavor", "rsync_flavor",
    ["output": "rsync  version 3.2.7  protocol version 31"],
    flavorName(parseRsyncFlavor("rsync  version 3.2.7  protocol version 31")))
add("rsync_flavor.02", "parseRsyncFlavor", "rsync_flavor",
    ["output": "openrsync 0.1"], flavorName(parseRsyncFlavor("openrsync 0.1")))
add("rsync_flavor.03", "parseRsyncFlavor", "rsync_flavor", ["output": ""], flavorName(parseRsyncFlavor("")))

// ================= log_parse（日志结果解析）=================
add("log_parse.01", "parseCopyLogOutcome", "log_parse",
    ["text": "[11/11 22:01:00] 开始 cp\n[11/11 22:01:09] 结束，退出码 0"],
    outcomeDict(parseCopyLogOutcome("[11/11 22:01:00] 开始 cp\n[11/11 22:01:09] 结束，退出码 0")))
add("log_parse.02", "parseCopyLogOutcome", "log_parse",
    ["text": "no markers here"], outcomeDict(parseCopyLogOutcome("no markers here")))
add("log_parse.03", "parseCopyLogOutcome", "log_parse",
    ["text": "[t] 开始\n[t] 结束，退出码 1\n[t] 结束，退出码 0"],
    outcomeDict(parseCopyLogOutcome("[t] 开始\n[t] 结束，退出码 1\n[t] 结束，退出码 0")))

// ================= logging（日志轮转判定）=================
add("logging.01", "debugLogDecision", "logging", ["size": 100, "limit": 1000],
    debugLogDecision(size: 100, limit: 1000) == .rotate ? "rotate" : "append")
add("logging.02", "debugLogDecision", "logging", ["size": 2000, "limit": 1000],
    debugLogDecision(size: 2000, limit: 1000) == .rotate ? "rotate" : "append")
add("logging.03", "rotatedLogPath", "logging", ["path": "/tmp/debug.log"], rotatedLogPath("/tmp/debug.log"))

// ================= probe_command（探测命令拼装）=================
add("probe_command.01", "buildDirectProbeCommand", "probe_command",
    ["source": params1.source, "target": params1.target], buildDirectProbeCommand(params: params1))
add("probe_command.02", "buildLocalProbeCommand", "probe_command",
    ["host": "h", "port": "2222"], buildLocalProbeCommand(host: "h", port: "2222"))

// ================= script_dialect（macOS zsh 方言基线，平台相关，不进通用 Parity）=================
add("script_dialect.01", "shellQuote", "script_dialect", ["s": "a'b$c"], shellQuote("a'b$c"), platformSpecific: true)
add("script_dialect.02", "shellArg", "script_dialect", ["s": "a b"], shellArg("a b"), platformSpecific: true)
add("script_dialect.03", "buildEnvExportLine", "script_dialect",
    ["env": ["HTTP_PROXY": "http://127.0.0.1:7890"]],
    buildEnvExportLine(["HTTP_PROXY": "http://127.0.0.1:7890"]), platformSpecific: true)
add("script_dialect.04", "buildToolLaunchLine", "script_dialect",
    ["dir": "/tmp/d", "cmd": "omp", "args": ["--model", "m"], "env": ["K": "V"]],
    buildToolLaunchLine(dir: "/tmp/d", cmd: "omp", args: ["--model", "m"], env: ["K": "V"]), platformSpecific: true)
add("script_dialect.05", "buildPathExport", "script_dialect",
    ["dirs": ["~/.bun/bin", "/opt/homebrew/bin"]], buildPathExport(["~/.bun/bin", "/opt/homebrew/bin"]), platformSpecific: true)

// ================= 配置默认值 =================
add("config.01", "defaultConfigJSON", "config", ["kind": "tools"],
    (defaultConfigJSON()["tools"] as? [[String: Any]])?.map { t in
        ["name": t["name"] as? String ?? "", "cmd": t["cmd"] as? String ?? "",
         "args": t["args"] ?? [], "env": t["env"] ?? [:]]
    } ?? [])

// ================= 组装并写出 =================
guard CommandLine.arguments.count >= 2 else {
    fputs("usage: export-golden <output.json>\n", stderr); exit(2)
}
let outPath = CommandLine.arguments[1]
let root: [String: Any] = [
    "schema": 1,
    "source": "src/Core.swift",
    "source_version": "0.5.9",
    "note": "Swift Core 真实输出基线；C# Parity 逐条比对。script_dialect 类平台相关，不进通用 Parity。",
    "cases": cases,
]
guard let data = try? JSONSerialization.data(withJSONObject: root, options: [.prettyPrinted, .sortedKeys]) else {
    fputs("JSON 序列化失败\n", stderr); exit(3)
}
guard let text = String(data: data, encoding: .utf8) else {
    fputs("UTF-8 编码失败\n", stderr); exit(3)
}
do {
    try (text + "\n").write(toFile: outPath, atomically: true, encoding: .utf8)
} catch {
    fputs("写入失败: \(error)\n", stderr); exit(4)
}
print("导出 \(cases.count) 条 golden 用例 -> \(outPath)")
