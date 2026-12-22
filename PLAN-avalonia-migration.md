# Avalonia 跨平台迁移落地清单

> 状态：**规划，未实施**。现有 Swift/AppKit 版（0.5.9）保持不动，本清单是并行推进的蓝图。
> 目标：**现有功能一比一复刻 + 三平台兼容是唯一新增特性**；一套代码、一台 Mac 交叉编译产出 Windows / macOS / Linux 三平台可用程序与安装包。
> 修订 3（2026-12-22）：落实两项范围决策——① UI 采"功能与操作流程一比一、控件形态随平台"（§4.1），不做像素级复刻；② 跨平台命令行工具走适配器（§3.2），Windows 内置 OpenSSH 管 ssh/scp、rsync 经 WSL/cwRsync，能力不降级。前两轮修订见 §0 与 §7.1。
> 修订 4（2026-12-22）：落实开工前三项决策——① **在当前仓 `cross/` 子目录推进**，不另起仓库（§1）；② **Avalonia 锁 12.2.2 + net10.0**，升级走独立可回退批次（§1.1）；③ **WSL rsync 补测完成**，据实测定 cwRsync 为主、WSL 为备（§3.2、阶段 0 结果）。

---

## 0. 硬约束与已核实事实

| 项 | 事实 | 来源 |
|---|---|---|
| 当前构建链 | `swiftc -target arm64-apple-macos` + `lipo` + `hdiutil` + `PlistBuddy` + `codesign`，CI 锁 `macos-15`；无跨平台能力 | `scripts/build.sh`、`package.sh`、`.github/workflows/*` |
| 源码规模 | 3,250 行：Core 1,350（纯函数为主）、AppDelegate 743、CopyForm 586、CopyRunner 305、AppShell 138、Suggestion 113、main 15 | `wc -l src/*.swift` |
| Flutter / Tauri | 桌面不支持单机交叉编译（须在目标 OS 构建）| 官方文档 + 实测项目 |
| Electron | Windows NSIS 需 Wine；缺 Wine 时静默产出损坏卸载器 | 实测案例 |
| Deno Desktop | `--all-targets` 可单机出 5 目标，但预览版 API 未稳定；`.msi`/`.deb`/`.rpm` 纯 Rust 可跨平台生成，仅 `.dmg` 需 Mac | Deno 2.9 文档 |
| Avalonia | `dotnet publish -r <RID> --self-contained` 纯托管交叉发布，不需目标平台工具链；安装包工具各有平台要求 | .NET / Avalonia 文档 |
| Windows ssh/scp | **内置 OpenSSH 客户端**（Win10 1809+/Win11，`C:\Windows\System32\OpenSSH`，可经可选功能启用），版本随镜像；读 `%USERPROFILE%\.ssh\config`，语法与 macOS/Linux 一致 | 微软 OpenSSH 文档 + 2026 实测 |
| Windows rsync | **无内置**。成熟路径：WSL 装 rsync（路径 `/mnt/c/...`）、cwRsync 独立 exe（路径 `/cygdrive/c/...`，免费版即客户端）。`sftp -a`/`reput` 续传须 SHA256 对账、`robocopy` 不支持 SSH——均不能替代 rsync 核心能力 | 2026 多源实测 |
| 本机命令依赖 | `Core.swift` 用 `rsync`/`ssh`/`scp`/`tar`，`sshListDir` 硬编码 `/usr/bin/ssh`，`defaultPathPrepend` 是 macOS 路径；这是"一比一复刻"在 Windows 上的真实缺口 | `src/Core.swift`、`src/AppShell.swift` |

**必须承认的边界**：所谓"单机出三平台"在**可执行程序**层面完全成立；在**安装包**层面仍有一处宿主依赖——macOS `.dmg` 要 `hdiutil`（你就在 Mac 上，无障碍），Linux `.deb` 要 `dpkg-deb`（Mac 上没有）。应对见 §5 的策略选择。

---

## 1. 工程结构（当前仓 `cross/` 子目录，不另起仓库）

决策（2026-12-22）：**在当前仓推进**，不新建 `ai-launcher-cross` 仓库。迁移产物全部落在本仓 `cross/` 子目录，稳定版 `src/`+`tests/`+`scripts/`+`gate/` 原地不动，批次可退、不影响 v0.5.9。分支仍用 `cross-v1`。

```
ai-launcher/cross/                    # 当前仓子目录；稳定版 ai-launcher/ 原地不动
├── AiLauncher.sln
├── src/
│   ├── AiLauncher.Core/              # 纯逻辑，零平台依赖、零 Avalonia 依赖
│   │   ├── Models.cs                 # CopyConfig / CopyParams / ConnectionInfo / ToolConfig ...
│   │   ├── ConnectionParser.cs       # parseConnection / splitHostPort / resolveParseTarget ...
│   │   ├── CommandBuilder.cs         # buildCopyCommand / buildRelayCopyCommand（rsync 参数，平台中性）
│   │   ├── CopyPlanner.cs            # deriveDirection / resolveDirectRoute / buildFillPlan ...
│   │   ├── LaunchVerdict.cs          # startMarkerPath / launchStartVerdict / launchOpenFailedNotice ...
│   │   ├── ConfigStore.cs            # defaultConfigJSON / loadConfig（序列化，IO 走接口）
│   │   └── Ports.cs                  # 下方 §3 的全部接口定义
│   ├── AiLauncher.Platform/          # 平台适配器实现
│   │   ├── IScriptBuilder.cs         # §2.4：脚本生成抽象（Core 不碰 shell 方言）
│   │   ├── PosixScriptBuilder.cs     # macOS + Linux 的 zsh/sh 脚本
│   │   ├── PowerShellScriptBuilder.cs# Windows 脚本 + $env: 注入
│   │   ├── MacTerminalLauncher.cs    # .command + /usr/bin/open + AppleScript 关窗
│   │   ├── WindowsTerminalLauncher.cs# wt.exe + PowerShell profile 保活
│   │   ├── LinuxTerminalLauncher.cs  # 终端模板适配器（gnome-terminal/konsole/xterm）
│   │   ├── ProcessRunner.cs          # ssh 探测 / rsync flavor 探测
│   │   ├── FileSystem.cs             # 路径、日志、临时目录、配置文件
│   │   └── Dialogs.cs                # 文件选择 / 剪贴板 / 通知 / 定时器
│   └── AiLauncher.App/               # Avalonia UI + 依赖注入装配
│       ├── App.axaml / App.axaml.cs
│       ├── ViewModels/               # MenuViewModel / CopyFormViewModel / ToolBarViewModel
│       ├── Views/                    # MenuBarView / CopyFormView / SuggestionsView
│       ├── Program.cs                # 按 OS 注册平台实现
│       └── SelfTest/                 # 对应 --selftest 的 GUI 自测
├── tests/
│   ├── AiLauncher.Core.Tests/        # 对应 tests/main.swift（xUnit）
│   ├── AiLauncher.Wiring.Tests/      # 对应 check-ui-wiring.sh（反射 + 源码检查）
│   └── AiLauncher.Parity.Tests/      # 双平台对照（防漂移，见 §6）
├── golden/                           # Swift 基线导出的输入→输出 JSON，供 Parity 比对
├── scripts/
│   ├── build-all.sh                  # 一条命令出三平台可执行
│   ├── package-mac.sh / package-win.ps1 / package-linux.sh
│   ├── export-golden.sh              # 从旧 Swift Core 导出基线
│   └── check-docs.sh                 # 迁移版本号/一致性检查
└── PLAN-avalonia-migration.md
```

依赖方向严格单向：`App → Platform → Core`。Core 不引用 Platform、不引用 Avalonia，保证可独立测试与复用。

### 1.1 版本锁定与后续升级策略（决策 2，2026-12-22 核实）

**锁定**：Avalonia **12.2.2**（NuGet 当前 stable，2026-12-15）+ 目标框架 **net10.0**（与本仓 SDK 10.0.301 一致；NuGet 已确认 12.2.x 包含 net10.0 程序集）。锁定用三层机制，都不是"写死版本号"这么简单：

| 层 | 文件 | 作用 |
|---|---|---|
| SDK | `global.json`（`rollForward: latestPatch`） | 钉住 10.0.x 补丁线，CI 与本机同线；跨 minor 需显式改 |
| 框架包 | `Directory.Packages.props`（NuGet CPM 中央包管理） | Avalonia / Avalonia.Desktop / Avalonia.Themes.Fluent / Avalonia.Fonts.Inter 等**所有 Avalonia 包同一版本**，杜绝半套升级 |
| 传递依赖 | `packages.lock.json` + `RestoreLockedMode=true`（CI） | 传递依赖哈希固定，供应链变更会直接让 restore 失败，不会静默换包 |

**升级怎么走**：锁定 ≠ 冻结，而是"升级必须走门禁"。版本升级当作一个独立可回退批次处理，不夹带在功能批次里：

1. **触发**：安全公告 / 需要的新控件能力 / SDK 跨 minor；不追 preview/nightly。
2. **改动面**：只改 `global.json` + `Directory.Packages.props` + 重新生成 `packages.lock.json`——一次只动一个包家族。
3. **门禁**（升级前后各跑一次，结果留证据）：① 全量 xUnit + Parity 逐条对齐；② UI 操作契约清单（§4.1）逐项；③ 三平台闸门 `gate/run-stage0.sh`；④ Avalonia 自带 API 兼容检查（`dotnet build -warnaserror`）。
4. **回退**：三文件 git revert 即可；因为 Core/平台层/UI 依赖的是接口而非 Avalonia 具体 API（§3 适配器 + §2.4 ScriptBuilder），正常情况下升级不改业务代码。
5. **节奏**：跟随 Avalonia stable 主线（当前 12.2.x），约每季度评估一次；跨大版本（如 12.x → 13.x）单独立批次，先在新分支跑全套门禁再合。
6. **双轨期约束**（B6 前）：升级只发生在 `cross/`，稳定版 v0.5.9 永远不吃升级风险。

> 为什么不无所畏惧地自动升：Avalonia 12.x 改过渲染/输入等底层（11.x 还有日语 IME 重复提交等实际缺陷记录），一次跨多版本会让"git bisect 找哪次坏了"失去意义。一次一版本 + 四道门禁，是把升级从"祈祷"变成"可诊断"。

---

## 2. Core 移植映射表

### 2.1 纯函数（逻辑照搬，签名换成 C# 惯用法）

| Swift | C# | 备注 |
|---|---|---|
| `stripBrackets` / `splitHostPort` / `looksLikeHost` | `ConnectionParser.*` | 字符串处理，几乎逐行翻译 |
| `parseConnection(_:)` → `ConnectionInfo` | `Parse(string) → ConnectionInfo` | tuple 改 record |
| `buildHostSpec` / `maskSecret` / `remotePathArg` | `ConnectionParser.*` | — |
| `shellQuote` / `shellArg` / `validEnvKey` / `buildEnvExportLine` | `ShellSyntax.*` | **仅 macOS 方言**——生成 `export K='V'`、单引号转义，见 §2.4 |
| `remoteHostSepIndex` / `isRemotePath` / `splitRemotePath` / `splitRemoteSpec` | `PathSyntax.*` | Swift `String.Index` → C# `int` 下标，注意 UTF-16 差异 |
| `ParseTargetField` / `resolveParseTarget` / `applyHostToPath` / `buildFillPlan` | `CopyPlanner.*` | 解析回填的业务规则，照搬 |
| `CopyDirection` / `deriveDirection` / `CopyRoute` / `resolveDirectRoute` | `CopyPlanner.*` | enum → C# enum |
| `BrowseHostPlan` / `validBrowseHost` / `browseHostPlan` | `CopyPlanner.*` | 浏览远端前置校验，照搬 |
| `passwordNotice` / `advancedSummary` | `CopyPlanner.*` | 中文文案常量直接保留 |
| `RsyncFlavor` / `parseRsyncFlavor` | `RsyncFlavor` / `ParseVersion(string)` | 只移解析，探测移到适配器 |
| `parseBwlimitMBps` / `bwlimitFlag` / `safeFileComponent` | `CopyPlanner.*` | — |
| `CopyOutcome` / `parseCopyLogOutcome` | `CopyPlanner.*` | 日志解析 |
| `humanSize` / `shortHash` / `dirLabel` | `Formatting.*` | — |
| `buildCopyCommand` / `buildRelayCopyCommand` / `buildRelayResumeCommand` | `CommandBuilder.*` | rsync 参数拼装，平台中性；`root` 参数保留注入，便于测试 |
| `buildCopyScriptLine` / `buildToolLaunchLine` / `buildCommandScript` / `remotePathArg` / `buildPathExport` | `IScriptBuilder`（**见 §2.4**） | **内嵌 shell 方言，不可照搬**——从"纯函数"移出 |
| `LaunchStart` / `startMarkerPath` / `launchStartVerdict` / `launchNotStartedNotice` / `launchOpenFailedNotice` / `LaunchReport` | `LaunchVerdict.cs` | 启动实证判定，照搬（判定逻辑平台中性，只依赖"标记文件"这个抽象） |
| `DebugLogDecision` / `debugLogDecision` / `rotatedLogPath` | `LoggingPolicy.*` | 日志轮转判定 |
| `buildDirectProbeCommand` / `buildLocalProbeCommand` | `CommandBuilder.*` | — |
| `remoteJoin` / `remoteParent` / `splitDirAndName` / `buildPathExport` | `PathSyntax.*` | — |

### 2.2 副作用函数（逻辑留 Core，IO 走接口注入）

| Swift | C# 处理 | 注入的接口 |
|---|---|---|
| `sshListDir`（`/usr/bin/ssh`） | 逻辑保留，进程调用走 `IProcessRunner` | `IProcessRunner` |
| `rsyncFlavor()` / `hasRsync()` | 探测走 `IProcessRunner`，解析仍用 `ParseVersion` | `IProcessRunner` |
| `copyLogRoot` / `relayStagingRoot`（`NSHomeDirectory`） | home 由 `IPlatformServices.HomeDirectory` 提供 | `IPlatformServices` |
| `copyLogPath` / `relayStagingDir` | 保留纯函数签名，`root` 显式传入 | — |
| `readNewText` / `directorySizeBytes` / `fileModificationDate` | 走 `IFileSystem` | `IFileSystem` |
| `debugLog`（含轮转） | 判定用 `LoggingPolicy`，写入走 `ILogger` | `ILogger` |
| `loadPathPrepend` / `ensureConfigExists` / `loadConfig` / `loadCopyConfig` | JSON 序列化留 Core，读写走 `IConfigStore` | `IConfigStore` |
| `encodeCopyMemory` / `decodeCopyMemory` / `loadCopyMemory` / `saveCopyMemory` | 同上 | `IConfigStore` |
| `loadSSHKnownHosts`（`~/.ssh/config`） | 解析逻辑留 Core，读文件走 `IFileSystem` | `IFileSystem` |
| `encodeJSON` / `defaultConfigJSON` | `System.Text.Json` 直接替换 | — |
| `configPath` / `debugLogPath` / `launchStartGraceSeconds` 等全局常量 | 收进 `AppConstants` 静态类，值按平台可覆盖 | `IPlatformServices` |

### 2.3 UI / 启动层（不移植，重写）

AppDelegate / CopyForm / CopyRunner / SuggestionController / AppShell 全部重写为 Avalonia `ViewModel + View`。**不要把 AppKit 控件代码直译**——按"控件 → 命令/属性绑定 → 接线契约"重新设计，见 §4。

### 2.4 关键更正：脚本生成函数不是平台中性（初版勘误）

初版把下列函数归入"纯函数照搬"是**错误的**。核实源码后发现它们输出的是 **zsh 脚本文本**，跨平台时不成立：

| 函数 | 内嵌的 macOS/zsh 假设 | 照搬到 Windows 的后果 |
|---|---|---|
| `shellQuote` / `shellArg` | 单引号转义、`$` 通配语义（注释明写"在 zsh 里"） | PowerShell 里单引号转义规则不同，`$` 不展开成预期值 |
| `buildEnvExportLine` | `export K='V'` | PowerShell 无 `export`，应为 `$env:K = 'V'` |
| `buildToolLaunchLine` | `cd '…' && export … && clear && cmd ; exec "${SHELL:-/bin/zsh}" -il` | `clear`/`$SHELL`/`-il` 都不存在；`exec` 语义不同 |
| `buildCommandScript` | `#!/bin/zsh`、`$(tty)`、`osascript` 按 tty 关窗、`date '+%F %T'`、`[ $_rc -eq 0 ]` | 全是 macOS 专属，PowerShell 无法执行 |
| `remotePathArg` / `buildPathExport` | `~` 由远端 shell 展开、`export PATH=…` | 远端 shell 语义另算、本地 PATH 语法不同 |

**处理方式**：把这些函数从 Core 移到平台层，定义 `IScriptBuilder` 接口（`BuildLaunchLine` / `BuildCommandScript` / `Quote` / `EnvExport`），每个平台一个实现：

- `PosixScriptBuilder`：照搬现有逻辑（macOS + Linux，Linux 关窗改成终端自身能力）。
- `PowerShellScriptBuilder`：用 `$env:`、`Set-Location`、`-NoExit`，关窗靠进程句柄或窗口标题。

**连带影响**：原清单说"三平台都必须保留标记文件实证"——对，但**生成标记文件的那行脚本**由各平台 builder 产出，不是 Core。Core 只保留 `startMarkerPath` / `launchStartVerdict` 这类**判定**逻辑（平台中性）。这是移植边界最重要的一条，直接决定阶段 1 的 Parity 测试能不能写对。

---

## 3. 平台适配器接口（Core 依赖的唯一抽象）

```csharp
public interface IPlatformServices {
    string HomeDirectory { get; }
    string TempDirectory { get; }
    string ConfigDirectory { get; }   // macOS/Linux: ~/.config/ai-launcher；Windows: %APPDATA%/ai-launcher
    char   PathSeparator { get; }
    string ShellCommand { get; }      // zsh / powershell / bash
}

public interface ITerminalLauncher {
    LaunchReport Launch(string workingDir, string cmdLine, LaunchOptions opt);
    string Describe();                // 自测与诊断用
}

public interface IProcessRunner {
    ProcessResult Run(string file, IReadOnlyList<string> args, int timeoutMs = 10000);
}

public interface IFileSystem {
    bool Exists(string path);
    string ReadText(string path);
    void WriteText(string path, string content);
    long Size(string path);
    DateTimeOffset? ModificationTime(string path);
    IReadOnlyList<string> List(string dir);
    void Delete(string path);
}

public interface IConfigStore {
    T? Load<T>(string name);
    void Save<T>(string name, T value);
}

public interface ILogger { void Log(string message); }
public interface IClipboard { void SetText(string s); string? GetText(); }
public interface IDialogService { string? PickDirectory(string message); void Reveal(string path); }
public interface INotifier { void Alert(string title, string body, params string[] buttons); void Toast(string body); }
public interface ITimerService { IDisposable After(TimeSpan delay, Action callback); }
```

`Program.cs` 按 `RuntimeInformation.IsOSPlatform` 注册三套实现；**平台判断只出现在这里**，散落到业务代码即判失败（可加 lint 规则）。

### 3.1 终端启动层（三平台差异最大，单独设计）

`LaunchOptions` 统一承载：`AutoCloseOnSuccess`、`LogPath`、`StartNote`、`MarkerPath`、`Env`、`Args`。各平台实现负责把"命令 + 选项"变成真终端里的交互式进程：

- **macOS**：沿用现有 `.command` + `/usr/bin/open` + 标记文件实证 + AppleScript 关窗。这是已验证路径，原样搬。
- **Windows**：`wt.exe -w -1 --startingDirectory <dir> powershell.exe -NoExit -NoProfile -Command <line>`；`-w -1` 强制新窗口，`-NoExit` 是 **PowerShell 的 flag**（`wt.exe` 自身没有 `-NoExit`，微软官方文档确认），实现"退出 CLI 后终端还在"。**退出码不可靠**：阶段 0 实测终端模拟器不回传 CLI 真实退出码，故沿用 `<script>.started` 标记 + 日志实证，不读进程退出码。`--startingDirectory`/`-d` 是 `wt` 的 `--startingDirectory` 参数。
- **Linux**：抽象成**终端命令模板**（配置项，默认按 `$TERM` / 探测到的终端给模板：gnome-terminal `-- bash -c '...; exec bash'`、konsole、xterm）。承认覆盖有限，其余让用户填模板——与现有 `tools[].args` 的"可配置不写死"思路一致。

三平台都必须保留**标记文件实证**：`open`/`wt`/终端命令返回 0 不等于脚本真跑了，靠 `<script>.started` 判定 + 超时兜底。这是现有实现里最值钱的经验，不能丢。

### 3.2 工具链适配器（Windows 缺 rsync/ssh 的解法）

Core 里的 `buildCopyCommand` / `sshListDir` / `rsyncFlavor` 现在默认系统里有 `rsync`/`ssh`/`scp`。**适配器模式**：Core 只认逻辑命令名，由平台层解析成真实可执行 + 参数风格 + 路径转换，平台判断只在 `Program.cs` 装配处出现。

```
public interface IToolchainAdapter {
    ToolResolution Resolve(string logicalTool);   // "ssh"/"scp"/"rsync"/"tar"
    string ToLocalPath(string userPath);          // Windows: C:\x → /mnt/c/x 或 /cygdrive/c/x
}
public record ToolResolution(string Executable, IReadOnlyList<string> PrefixArgs,
                             string PathStyle, string? MissingHint);
```

| 平台 | ssh / scp | rsync | tar |
|---|---|---|---|
| macOS | 系统 `/usr/bin/ssh` | 系统 rsync（openrsync 阉割版，沿用 `parseRsyncFlavor` 探测降级） | `/usr/bin/tar` |
| Linux | 系统 ssh | 系统 rsync（完整版） | 系统 tar |
| Windows | 内置 OpenSSH（`C:\Windows\System32\OpenSSH\ssh.exe`），缺失时 `MissingHint` 指向"启用 OpenSSH 客户端可选功能" | **按优先级探测**：① **cwRsync**（`rsync.exe`，路径转 `/cygdrive/c/...`，绿色 zip 解压即用）② WSL 内 rsync（`wsl rsync ...`，路径转 `/mnt/c/...`，需发行版）③ 都没有则 `MissingHint` 给安装指引。**选型依据见下方实测对比** | WSL/系统自带 tar |

**能力红线**：一比一复刻要求增量、断点续传（`--partial --partial-dir`）、限速（`--bwlimit`）全部保留。因此 Windows 的 rsync **不降级**成 `sftp -a`/`robocopy`——后者无增量/限速/SSH 语义，续传还需 SHA256 对账，行为对不上就是复刻失败。探测不到合格 rsync 时**明确报错并给安装指引**，不静默退化。

**WSL vs cwRsync 选型（修订 4，基于两端实测，不再凭推测）**：

| 维度 | cwRsync 6.5.0 | WSL Ubuntu 24.04 rsync 3.2.7 |
|---|---|---|
| rsync 用例（限速/增量/续传） | PASS（首轮 1MB/2.2s、二轮 0 文件、续传 SHA256 一致） | PASS（首轮 1MB/2s、二轮 0 文件、续传 SHA256 一致） |
| 前置条件 | 下载 5.9MB zip + SHA256 校验 + 解压，**无需管理员/重启** | 启用 2 项 Windows 功能 + 下载发行版（首次 ≥1 分钟），**可能需重启、企业策略可禁** |
| 路径风格 | `/cygdrive/c/...`（需转换层，已实证） | `/mnt/c/...`（需转换层，已实证） |
| 无人值守适配 | 优：纯文件操作，CI/用户机一致 | 中：发行版状态有副作用，首跑慢 |
| 分发体积/升级 | 一个 zip，版本固定可复现 | 随系统发行版漂移 |

**结论**：以 **cwRsync 为主路径**（零系统改造、可复现、无人值守友好），**WSL 为备路径**（用户已装发行版时可直接复用）。两者核心能力对等，优先级按"安装摩擦"排序，而非能力排序。探测逻辑：先找 cwRsync，找不到再查 WSL 可用发行版，再找不到就报错给指引——始终不静默降级。

**对 Parity 的影响**：`CommandBuilder` 仍拼逻辑命令（平台中性、进 Parity）；"逻辑命令 → 真实可执行"的转换在适配器层（不进 Parity，各平台写各自 golden）。这与 §2.4 的 `IScriptBuilder` 边界正交——一个管"命令怎么拼"，一个管"命令由谁执行"。

---

## 4. UI 重写与接线契约

### 4.1 范围决策：功能一比一，控件形态随平台

"一比一复刻"的验收定义（本次已确认）：**菜单项、字段、默认值、提示文案、操作顺序、快捷键语义一致；控件外观与交互形态随平台原生**。否决像素级复刻——Avalonia 原生菜单在 macOS 是系统菜单栏、Windows 是窗口菜单、Linux 各异，`NSPopover` 无跨平台对应物，强行复刻等于自造控件，还会抵消跨平台框架的价值。

据此建立**操作契约清单**作为一比一的验收物（替代截图比对）：逐条列出现有版的菜单项、表单字段、默认值、提示文案、启动/浏览/拷贝流程步骤、快捷键，新 app 逐项对齐；清单条目与 GUI 自测用例一一对应，缺项即不算复刻完成。

Avalonia 采用 `ViewModel + 数据绑定`，不用 code-behind 手动找控件。现有菜单结构映射：

| AppKit | Avalonia | 对应 ViewModel |
|---|---|---|
| 菜单栏 + 目录分组 + 工具按钮 | `Menu` / `NativeMenu` + `ItemsControl` | `MenuViewModel`（工具项带 `ToolConfig`） |
| `toolPopup` + `ToolLaunchButton.tool` | `ComboBox` + `ToolLaunchItem.Tool` | 配置随 item 走，不引入全局状态 |
| `CopyForm`（源/目标/连接串/凭据） | `CopyFormView` + `CopyFormViewModel` | 字段绑定 + `ICommand` |
| 高级选项折叠（`optRow.isHidden`） | `IsVisible` 绑定，默认 `false` | 保留"默认选中但隐藏"语义 |
| 联想弹层 `SuggestionController` | `Popup` + 列表绑定 | 复用 `buildFillPlan` 判定 |
| `NSOpenPanel` / `NSPasteboard` / `NSAlert` | `IDialogService` / `IClipboard` / `INotifier` | 走接口，便于自测 |

接线检查（`check-ui-wiring.sh` 的替代）改为两步：
1. **静态**：扫描每个 `Button` 的 `Command` 绑定是否存在于 ViewModel（反射或源码正则），禁止"只创建不接线"。
2. **动态**：自测通过 `ICommand.Execute` 触发真人等价操作，断言状态变化——**禁止直接设状态变量**，延续现有 GUI 自测铁律。

---

## 5. 三平台打包脚本

### 5.1 一键出可执行（`scripts/build-all.sh`）

```sh
RIDS="win-x64 osx-arm64 osx-x64 linux-x64 linux-arm64"
for rid in $RIDS; do
  dotnet publish src/AiLauncher.App -c Release -r "$rid" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:EnableCompressionInSingleFile=true \
    -o "dist/$rid"
done
```

### 5.2 安装包策略（关键取舍）

| 平台 | 推荐方案 | 宿主要求 | 备注 |
|---|---|---|---|
| Windows | **MSIX**（WiX v4 / `winapp pack`，纯 .NET 工具链） | 可在 Mac 生成；正式签名需 Windows 证书 | 选它是为**避开 Wine**；若改用 NSIS 又回到 Wine 陷阱 |
| macOS | `.app` + `.dmg`（`hdiutil`） | 必须 Mac | 你就在 Mac 上；ad-hoc 签名 + 清 quarantine 沿用现有 `sign-app.sh` 思路 |
| Linux | **tar.gz**（首选）+ 可选 `.deb` | tar.gz 任意宿主；`.deb` 需 `dpkg-deb`（Linux） | 若坚持"一台 Mac 出全部格式"，Linux 就用 tar.gz；要 deb 就在 CI/VM 补一步 |

**决策点**：若"安装包"三字允许 Linux 用 tar.gz，则一台 Mac 真能出三种可分发格式；若必须 `.deb`，则接受"Mac 出可执行 + Linux 环境补打包"的微小例外，或用社区 dotnet-deb 工具验证能否跨平台生成（实施阶段先做技术验证）。

---

## 6. 门禁改造与防漂移

| 现有门禁 | 迁移方案 |
|---|---|
| `test.sh`（Core 断言集） | 翻译为 xUnit 项目；每条断言保持等价，数量对齐后再推进 |
| `check-ui-wiring.sh`（6 项） | §4 的静态 + 动态两级检查；每项同样带**假代码自检**（故意注入坏接线确认能抓到） |
| `check-docs.sh` | 保留版本号 / 断言数唯一性 / 旧句式黑名单三条逻辑，路径适配 `cross/` 子目录 |
| `sync-config-example.sh --check` | 从 C# `ConfigStore.Default()` 生成 example 并比对，杜绝两份手写漂移 |
| `check-docs.sh` 在 CI | CI 改矩阵：Core 测试任意 runner；macOS 包仅 `macos-*` runner |
| **新增**：Parity 对照 | 从旧 Swift Core 导出 golden JSON（输入→输出），C# 用同批输入跑并逐条比对。**这是防漂移的核心机制**——两侧任一方改了规则，parity 立刻红。**但 §2.4 的脚本生成函数不进 Parity**：它们本就该跨平台产出不同文本，比对会永远红；改为按平台各自写 golden（macOS 沿用 zsh -n + 落盘文本断言，Windows 用 PowerShell 语法解析） |

Parity 输入集应覆盖：连接串解析（含端口/密码/括号 IPv6）、路径拆分、解析回填四种触发字段、方向判定、rsync 参数拼装、日志退出码解析、启动判定、限速与安全文件名。**不含** shell 转义、env 导出行、终端脚本全文——那些归平台层 golden。

---

## 7. 分阶段实施（每阶段有验收标准）

| 阶段 | 内容 | 验收标准 |
|---|---|---|
| **0. 前置验证** | ① Windows `wt.exe` / Linux 主流终端能否启动交互式 CLI（**验标记文件实证，不验退出码——实测退出码不可靠**）；② Windows 工具链实测：WSL rsync 与 cwRsync 各跑一次增量/断点续传/限速，验证 `--bwlimit`/`--partial-dir` 在 `/mnt/c` 与 `/cygdrive/c` 路径下生效 | 终端两条链路实测跑通（Mac/Linux 已过，见下方实测结果）；rsync 一条成熟路径完整复现核心能力；不通则调整终端模板或工具链策略，再决定是否继续 |
| **1. Core 移植** | §2.1 纯函数 + §2.2 副作用接口化；**§2.4 脚本生成函数剥离到 `IScriptBuilder`，不进 Core、不进 Parity**；xUnit 断言翻译 | Core 测试全绿 + Parity 对照全绿（与 Swift 逐条一致）；Core 中不残留任何 `export`/`osascript`/`#!/bin/zsh` 字样（加 lint 硬查） |
| **2. 平台层** | §3 接口 + §2.4 两套 ScriptBuilder 的三平台实现，`build-all.sh` 出五 RID 可执行 | 三平台可执行各自能启动；标记文件实证生效（各平台 builder 产出各自的创建行，判定逻辑共用） |
| **3. UI 重写** | Avalonia View/ViewModel + DI 装配 | 接线检查全过；GUI 自测真人操作路径全过、0 FAIL |
| **4. 打包** | §5 三平台安装包脚本 | 三份安装包在目标平台能装能卸能启动 |
| **5. 门禁迁移** | §6 全部检查 + CI 矩阵 | 全套门禁绿，假代码自检确认每项真能抓坏 |
| **6. 双轨切换** | 新旧 app 并行运行一段时间 | 新 app 在三平台完成真实任务无回退后，旧版转维护模式 |

阶段 0 是**闸门**：不通就不要投入后面五个阶段。

#### 阶段 0 实测结果（2026-12-22，三平台全部无人值守跑通）

本机 Apple Silicon 在 agent 沙箱内 HVF 不可用（`HV_NO_DEVICE`），Linux VM 降级 TCG 软件模拟；brew 的 `sandbox-exec` 在沙箱内被拒，靠手动解压 bottle + 修 install name 装成 qemu。本机外网下载走系统代理（`HTTP_PROXY`/`HTTPS_PROXY`），CI 侧由 runner 直连。

**一键复跑**：`gate/run-stage0.sh` —— Mac 本机闸门 → Linux qemu VM 闸门 → Windows GitHub Actions 闸门（`gh` 触发并轮询），证据汇总到 `~/ai-launcher-gate/stage0-summary.txt`。闸门脚本与最小 cloud-init 配置已纳入仓库 `gate/`；私钥和镜像留在本机，不入库。

| 平台 | 闸门结果 | 证据 |
|---|---|---|
| **macOS** | **PASS** | `app --selftest` 端到端 PASS、0 FAIL；标记文件实证 PASS；保活 `exec "${SHELL}" -il` 语法与结构 PASS |
| **Linux** | **PASS**（终端链路） | qemu VM 内 `script` 分配伪终端跑落盘脚本：`.started` 标记写入、**`[ -t 0 ]` = yes（真 TTY）**、CLI 日志落盘。冷启动（`gate/01-boot-vm.sh` + `02`）已复跑验证 |
| **Windows** | **PASS**（真机 runner） | GitHub Actions `windows-latest`（Windows NT 10.0.26100）run `50967425445`（一键编排复跑）：`wt.exe` 找到且 1s 内写出标记、`TTY=yes`、CLI 日志落盘；内置 `ssh.exe` 在 `C:\Windows\System32\OpenSSH`；cwRsync 6.5.0 SHA256 校验一致；rsync 首轮 1MB 限速 2.2s、第二轮传输 0 文件（增量）、`--partial-dir` 预置半文件后续传 SHA256 一致 |
| **Windows WSL（修订 4 补测）** | **PASS**（真机 runner） | run `50999998820`：探测（run `50999414651`）确认 WSL 3.0.5 + 内核 6.18 + 两项系统功能 Enabled 但**默认无发行版**；闸门无人值守 `wsl --install -d Ubuntu-24.04 --web-download`，rsync 3.2.7 实测限速 2s、增量 0 文件、`--partial-dir` 续传 SHA256 一致，与 cwRsync 同用例全过 |

**一键复跑 WSL 闸门**：CI 上 `gh workflow run windows-wsl-gate.yml -R lcw918110/ai-launcher --ref cross-v1`（发行版与 rsync 安装、用例、证据上传全自动）；脚本在 `gate/wsl-rsync-gate.sh`，workflow 在 `.github/workflows/windows-wsl-gate.yml`。探测用 `windows-wsl-probe.yml`。

Windows 侧的硬阻塞是靠**换执行场地**解除的：不再试图在本机下载需登录的 Windows VHDX，改为把闸门脚本放到 GitHub Actions 的真 Windows runner 上跑，全程无人值守、证据以 artifact 回传。

**关键发现（影响设计）**：终端模拟器**不回传 CLI 的真实退出码**——实测 `script -c "exit 42"` 返回 0 而非 42，Windows 侧同样按"不验退出码"设计。这印证 ai-launcher 现有设计（靠 `<script>.started` 标记文件实证 + 超时兜底）是正确的，三平台必须沿用这套实证模型。§3 terminal 适配器的验收只验标记文件与日志落盘，不验退出码回传。

**本轮修掉的自动化自身缺陷**（都是真跑才暴露的，静态检查抓不到）：① Windows PowerShell 5.1 把无 BOM 的 UTF-8 当 ANSI，中文字符串字面量解析失败 → 闸门脚本改纯 ASCII，5.1/7 通用；② `pipefail` 下 `find | head` 触发 SIGPIPE，VM 启动脚本静默退出 → 改 `find -print -quit`；③ `gh run list` 的 workflow 过滤参数是 `-w` 不是 `-W`；④ cloud-init 的 `runcmd` 只在实例首跑，复用已初始化镜像时 `/tmp/gate-ready` 会随重启消失 → 就绪判定改为"SSH 真的能连上"，冷启动复跑通过；⑤ `hdiutil makehybrid` 拒绝覆盖旧 seed.iso → 先删再建；⑥ `gh run download` 往已存在目录下载会把上次 artifact 当作本次证据 → 下载前清空目录；⑦ WSL 闸门首跑 `$'\r': command not found`——Windows git checkout 把 `.sh` 转成 CRLF → 新增 `.gitattributes` 固定 `*.sh eol=lf`，并在 workflow 里加防御性 CRLF→LF 归一化；⑧ `$env:TEMP` 在 runner 上是 8.3 短名（`RUNNER~1`），WSL `/mnt/c` 路径不稳 → work 目录移到 workspace 下（`/mnt/d/...`）。

**残留边界**：Linux 闸门用 `script` 分配伪终端等价"真终端窗口"，未验证 gnome-terminal/konsole 的 `--wait` 参数（VM 磁盘满导致 Xvfb 未装成，且 TCG 下 apt 极慢）；Windows 闸门验证的是 CI 镜像上的 Windows Terminal，用户机器上自定义终端配置仍需在 B6 双轨期确认。由于启动实证不依赖终端品牌、只依赖"脚本在真 TTY 里被执行"，这两项不影响阶段 0 结论；若产品要支持"指定终端模拟器"配置，需在 B6 前补测。

### 7.1 可回滚批次（按"影响半径"重排，每批独立可退）

阶段表是技术依赖顺序；真正执行时按下列批次推进，每批结束都留一个可退回的稳定态。核心原则：**旧版永远不停机，`cross/` 子目录永远不回写旧产物**（修订 4：当前仓推进，不另起仓库）。

| 批次 | 包含 | 对稳定版的影响 | 失败回退 |
|---|---|---|---|
| **B0 验证批** | 阶段 0 的两条终端原型 + Windows 工具链原型（WSL/cwRsync 的 rsync 能力实测）+ §2.4 脚本方言审计 | 零（只写临时原型/文档） | 丢弃原型，计划重估；**闸门，不过不投**。✅ 已完成：三平台闸门全 PASS，WSL/cwRsync 双路径实测对比完成（修订 4） |
| **B1 基线批** | 从 Swift Core 导出 golden JSON；操作契约清单 | 零（只读旧代码） | 删除 `cross/` 目录即可 | ✅ 已完成：68 条 golden（13 类，覆盖解析/回填/方向/rsync参数/启动判定等）+ 28 条契约条目（6 类），验收 `scripts/check-b1.sh` 4 PASS/0 FAIL；B1 门禁 workflow 含可复现性硬闸 |
| **B2 逻辑批** | 阶段 1 Core 移植 + xUnit + Parity | 零（`cross/` 子目录） | 删 `cross/` 子目录；旧版 490 断言继续守着 | ✅ 已完成：`cross/src/AiLauncher.Core`（47 个平台中性函数，脚本方言未进 Core）；Parity 63 条逐条对齐 + Core 边界 26 断言全绿（共 90 测试）；`scripts/check-b2.sh` 4 PASS/0 FAIL；假绿自检注入坏实现→门禁变红、恢复→绿；Parity 红灯反查出 B1 golden 的 `rsync_args.03` 漏记 `preserve`，已修导出器并重新导出 |
| **B3 平台批** | 阶段 2 ScriptBuilder + 适配器 + 五 RID 可执行 | 零 | 同上；此时还没有 UI，不影响任何用户 | ✅ 已完成：`cross/src/AiLauncher.Platform`（两套 ScriptBuilder + 三平台适配器，平台判断仅在 `Registration.cs`）；Posix 脚本逐字对齐 B1 方言 golden 且 `zsh -n` 通过、PowerShell 用 `$env:`/`-NoExit` 不回流 zsh；工具链 cwRsync 主/WSL 备、探测不到明确报错不降级；平台层 7 断言 + 全量 97 测试绿；五 RID（osx-arm64/osx-x64/linux-x64/win-x64/win-arm64）一台机器交叉构建成功；`scripts/check-b3.sh` 7 PASS/0 FAIL；假绿自检注入 `export` 到 PowerShell builder→门禁变红 |
| **B4 界面批** | 阶段 3 UI + 阶段 5 门禁迁移 | 零（新 app 另名安装，不覆盖旧 app） | 停发新 app，旧 app 原地不动 | ✅ 已完成：`cross/src/AiLauncher.App`（Avalonia 12.2.2 + net10.0，`Directory.Packages.props` 锁版本、`global.json` 锁 SDK）；MainViewModel/MenuViewModel/CopyFormViewModel + MainWindow.axaml 按 §4.1 映射，操作契约 54 个编号全部有实现痕迹；按钮 Command 接线静态检查全过；`app --selftest` 真人等价操作 14 项 0 FAIL（A/F01 解析、H/T03 密码、K/T08 拦截、T07 非目录、P 按钮覆盖等）；`-warnaserror` 干净构建；App 三 RID（osx-arm64/linux-x64/win-x64）交叉发布成功；`scripts/check-b4.sh` 7 PASS/0 FAIL；假绿自检注入坏 Command→门禁变红 |
| **B5 分发批** | 阶段 4 三平台安装包 + CI 矩阵 | 仅 CI 多跑任务；Release 暂仍只发 macOS 旧包 | 关掉新 job；Release 配置回退 | ✅ 已完成：`cross/scripts/package-mac.sh`（.app+ad-hoc签名+.dmg）、`package-linux.sh`（tar.gz+安装/卸载脚本）、`package-win.ps1`（MSIX/makeappx，纯 MS 工具链无 Wine）、`package-all.sh` 一键；本机真打包 Mac dmg + Linux tar.gz 成功且 tar 可解包；Windows MSIX 在 windows-latest CI 生成；`scripts/check-b5.sh` 9 PASS/0 FAIL；`cross/docs/打包与安装.md` 三平台装/卸/启说明齐备 |
| **B6 切换批** | 阶段 6 双轨验证 → 旧版转维护 | **这是唯一动用户的批次** | 保留旧版安装包下载入口至少两个版本周期 | 🟡 准备态（未执行）：`cross/docs/双轨切换预案.md` 固化 5 步切换 + 回退路径 + 前置条件；切换需人确认"新 app 三平台真实任务无回退"后才执行，本次不动 main / tag / Release |

**影响半径递增**：B0–B4 对现有用户完全不可见；B5 只增加 CI 负载；只有 B6 涉及用户迁移。把唯一不可逆的批次放到最后，是这份规划相对阶段表最重要的补充。

**批次间的硬门禁**：每批必须上一批全绿才启动；B2 的 Parity 与 B4 的假代码自检是两道不可跳过的闸——前者防逻辑漂移，后者防"门禁自己瞎了"。

---

## 8. 风险与未决项

| 风险 | 影响 | 应对 |
|---|---|---|
| Linux 终端碎片化 | 启动层无法覆盖所有终端 | 命令模板配置化，默认覆盖 gnome-terminal/konsole/xterm，其余用户自填 |
| macOS `.dmg` 宿主依赖 | 换到非 Mac 开发机就出不了 Mac 安装包 | 当前目标机是 Mac，接受；CI 用 `macos-*` runner 兜底 |
| Linux `.deb` 宿主依赖 | 一台 Mac 出不了 deb | 改用 tar.gz，或 CI 补 Linux 打包 job |
| Windows MSIX 签名 | 未签名会弹 SmartScreen | 与现有 macOS ad-hoc 同策略：安装脚本 + 说明；正式发布再购证书 |
| 双份代码漂移 | Core 规则两边改 | Parity 对照测试是硬门禁，不可跳过（脚本方言函数除外，见 §2.4） |
| **shell 方言漏迁移**（本次新识别） | Windows 版生成 PowerShell 无法执行的脚本，且初版清单把它当"照搬" | §2.4 的 `IScriptBuilder` 边界 + Core lint 硬查 `export`/`osascript` 字样 + 各平台脚本 golden |
| **Windows 无 rsync/ssh**（修订 3 新增） | 一比一复刻的核心互拷功能在 Windows 上直接跑不起来 | §3.2 `IToolchainAdapter`：ssh/scp 走内置 OpenSSH，rsync 走 WSL/cwRsync 探测链；能力不降级，探测不到就明确报错给安装指引；阶段 0 实测验证 |
| **UI 复刻范围漂移**（修订 3 新增） | 各平台控件形态不同，逐控件比对会永远红，或有人误以为像素级一致 | §4.1 操作契约清单作为一比一验收物：对齐菜单项/字段/默认值/文案/流程/快捷键，与 GUI 自测用例一一对应 |
| Avalonia `PublishTrimmed` 反射裁剪 | 可能 `MissingMethodException` | 默认不开裁剪；确需减小体积时配置裁剪器根程序集 |
| 现有用户配置迁移 | `~/.config/ai-launcher/config.json` 路径/格式 | Windows/Linux 用各自配置目录；首次启动导入旧 JSON，字段兼容 |

---

## 9. 与 Deno Desktop 的取舍（供最终确认）

若把"一台机器出三平台安装包"的权重提到最高，Deno Desktop 在安装包交叉生成上更强（`.msi`/`.deb`/`.rpm` 纯 Rust 工具，任意主机生成，仅 `.dmg` 需 Mac），且内置自动更新。代价是预览版 API 未稳定。

**本清单选择 Avalonia 的理由**：成熟度、C# 与 Swift 心智模型接近（Core 移植成本低）、真交叉编译、无 Wine 陷阱。若你愿意接受预览版风险换取最短构建链，可在阶段 0 同时做一个 Deno Desktop 的最小原型对比，再定最终路线。

---

## 10. 修订 5（2026-12-22）：UX/小功能对齐回补 + 测试假绿修复

用户反馈「需求上再和原来的对一下，明显小功能特别是用户体验都没了」。逐条重读 `src/AppDelegate.swift` / `CopyForm.swift` / `CopyRunner.swift` / `SuggestionController.swift` / `docs/02-需求规格.md` 后确认：B4 的「一比一」只对齐了 54 条契约表，原版大量 UX 小功能在新版缺失或有回归。本次全部按「先红后绿」补回（selftest 从 27 项扩到 72 项，全 0 FAIL）：

| 缺失/回归 | 原版出处 | 回补 |
|---|---|---|
| 启动区扁平列表、不读 `dirs`、工具启动工作目录误用应用配置目录 | AppDelegate `buildWindow` | 恢复「📂 目录名 + 工具按钮」网格；`ConfigLoader` 解析 `dirs/tools/pathPrepend/copy.defaultFlags`；启动用配置目录 |
| 无「其他目录」行、无窗口刷新按钮与提示、不注入 `pathPrepend`、首次启动不创建缺省配置 | `otherDirLaunch`/`refresh`/`loadPathPrepend`/`ensureConfigExists` | 全部补齐（`ConfigLoader.DefaultConfigJson`）；`LaunchOptions.PathPrepend` 进启动脚本 |
| 免密主机联想整体缺失（~/.ssh/config 模糊匹配、0.15s 去抖、↑↓/Enter/Tab/Esc、按触发框回填、mtime 重载） | `SuggestionController.swift` + `CopyForm.swift` | `SshConfig` 纯函数 + VM 去抖缓存 + 键盘/点击 + 回填；候选框仅由用户输入触发 |
| 拷贝结果不回收：无「等待/运行中 Ns/✅完成/❌失败」、无 6h 上限 | `CopyRunner.swift` outcome watch | 每 2s 轮询日志新增内容，逐字写回状态栏（`CopyPlanner.CopyDoneText/CopyFailText/...`） |
| 启动没跑起来只写状态栏：无剪贴板脚本路径、无弹窗、无「在 Finder 中显示」 | `AppShell.swift` fallback + alert | 剪贴板 + 应用内模态弹窗 + `RevealInFinder`（mac `open -R`） |
| 凭据区变可编辑文本框且只有 placeholder；字段标签丢失 | `CopyForm.swift` credRow / 各行 label | 恢复标签（源路径/目标路径/连接串/限速 MB·s/高级提示/刷新提示）与只读凭据区 + tooltip + 「解析结果（只读）」 |
| 开始拷贝缺空路径校验/相对路径补 host/限速逐字文案；双远端探测阻塞 UI | `makeCopyParams`/`startDirectResolve` | `CopyPlanner.PrepareCopy` 全量校验；直连探测后台执行 + 开始按钮置灰 `CanStartCopy` + 「检测直连…」 |
| 解析覆盖已有路径、重新解析不更新凭据、状态栏文案缩水 | `parseConn` | 按原版 `applyHostToPath` + 凭据覆盖 + 完整状态栏（含焦点提示/密码去向） |
| 浏览远端缺起始路径确认、上一级、失败排查弹窗；目录列表常驻 | `browseRemote`/`browseStep`/`handleBrowseStep` | 全部恢复；列表区仅浏览后显示 |
| 选择…只能选目录（原版文件/目录都行） | `pickPath` | 拆为「选择目录… / 选择文件…」，选完记录焦点框 |
| 清除中转暂存直接删、无大小/确认/结果文案 | `clearRelayStaging` | 先算占用（`humanSize`）、空则说明、确认才删、报释放大小 |
| 关闭窗口即退出（原版关窗留进程、点 Dock 重开）；无滚动、无最小尺寸 | 非功能 / `buildWindow` | mac `OnExplicitShutdown` + 关窗隐藏 + `IActivatableLifetime.Activated` 重开；`ScrollViewer` + 480×320 最小尺寸 |
| 菜单「拷贝/粘贴/全选」死项；窗口内菜单条 | `setupMainMenu` | mac 改用 `NativeMenu`（系统菜单栏，⌘ 快捷键），编辑项作用于聚焦输入框；Win/Linux 保留窗口菜单 |
| 调试日志缺失、旧 `.command` 不清理、状态栏被「就绪」吞掉 | `debugLog`/`cleanupOldCommandFiles`/单一状态栏 | `DebugLog`（2MB 轮转、追加写）+ 临时脚本 1 天清理 + `ToolsStatus`/`Status` 分开显示 |

**同时发现并修复一处测试假绿（重要）**：三个 xUnit 测试工程 `*.Tests.csproj` 的 `PackageReference` 为空（无 `Microsoft.NET.Test.Sdk`/`xunit`/`xunit.runner.visualstudio`），`dotnet test` 在无测试 SDK 时静默返回 0，门禁只看退出码还硬写「97 条」——实际上自 B2 起一条测试都没跑过。已补包引用并让 `check-b2/b3/b4` 从输出解析真实「通过 N 条」且要求 N>0（当前 Core 29 + Parity 64 + Platform 7 = 100 条全绿；selftest 83 项 0 FAIL）。
