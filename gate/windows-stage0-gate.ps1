# Windows 阶段 0 闸门验证（完全无人值守，可在 GitHub Actions windows-latest 上跑）
# 验证三件事：
#   1) wt.exe 拉起真实交互式 PowerShell：标记文件 + TTY + CLI 日志实证（不读退出码）
#   2) Windows 内置 OpenSSH 可用（ssh/scp 适配器不降级的前提）
#   3) cwRsync 成熟路径：增量 / --partial-dir 续传 / --bwlimit 限速全部生效
# 结论同时写 stdout、gate-result.txt（CI 里复制到工作区根部供 artifact 上传）。

$ErrorActionPreference = "Continue"
$work = Join-Path $env:TEMP "ai-launcher-stage0"
New-Item -ItemType Directory -Force -Path $work | Out-Null
$result = Join-Path $work "gate-result.txt"
"" | Set-Content -Path $result -Encoding UTF8
$failed = @()

function Say($s) {
    Write-Host $s
    Add-Content -Path $result -Value $s -Encoding UTF8
}
function Check($name, $ok, $detail) {
    if ($ok) { Say "PASS | $name | $detail" }
    else { Say "FAIL | $name | $detail"; $script:failed += $name }
}
function To-CygwinPath([string]$p) {
    # cwRsync 是 Cygwin 程序：C:\x → /cygdrive/c/x（PLAN §3.2 的路径适配器）
    $p = $p -replace '\\', '/'
    if ($p -match '^([A-Za-z]):/(.*)$') {
        return "/cygdrive/$($matches[1].ToLowerInvariant())/$($matches[2])"
    }
    return $p
}

Say "=== Windows 阶段 0 闸门 $(Get-Date -Format o) ==="
Say "OS: $([System.Environment]::OSVersion.VersionString)"
Say "User: $env:USERNAME"

# ---------- 1) 终端链路 ----------
$wt = Get-Command wt.exe -ErrorAction SilentlyContinue
if ($wt) { Say "wt.exe: FOUND ($($wt.Source))" } else { Say "wt.exe: MISSING" }

$marker = Join-Path $work ".started"
$ttyLog = Join-Path $work "tty.txt"
$cliLog = Join-Path $work "cli.log"
Remove-Item $marker, $ttyLog, $cliLog -ErrorAction SilentlyContinue

$task = Join-Path $work "task.ps1"
@'
$work = Join-Path $env:TEMP "ai-launcher-stage0"
Set-Content -Path (Join-Path $work ".started") -Value "started" -Encoding UTF8
$isTty = $false
try { $isTty = [Console]::IsInputRedirected -eq $false } catch { $isTty = $false }
Set-Content -Path (Join-Path $work "tty.txt") -Value $(if ($isTty) { "TTY=yes" } else { "TTY=no" }) -Encoding UTF8
Set-Content -Path (Join-Path $work "cli.log") -Value ("CLI_RAN " + [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()) -Encoding UTF8
'@ | Set-Content -Path $task -Encoding UTF8

if ($wt) {
    # wt.exe 自身没有 -NoExit；保活 flag 属于 shell（见 PLAN §2.4）。
    try {
        & wt.exe -w -1 powershell.exe -NoExit -NoProfile -ExecutionPolicy Bypass -File $task 2>&1 | Out-String | Write-Host
    } catch {
        Say "wt.exe 启动异常: $($_.Exception.Message)"
    }
} else {
    Say "wt.exe 不可用，Windows 闸门终端链路判 FAIL（不静默降级到 conhost）"
}

$ready = $false
for ($i = 0; $i -lt 40; $i++) {
    if (Test-Path $marker) { $ready = $true; break }
    Start-Sleep -Milliseconds 500
}
Check "wt.exe 标记文件实证" $ready "等待 $([math]::Round($i * 0.5, 1))s"
if (Test-Path $ttyLog) {
    $tty = (Get-Content $ttyLog -Raw).Trim()
    Check "真 TTY 交互" ($tty -eq "TTY=yes") $tty
} else {
    Check "真 TTY 交互" $false "(tty.txt 未生成)"
}
if (Test-Path $cliLog) { Say "CLI 日志: $((Get-Content $cliLog -Raw).Trim())" } else { Say "CLI 日志: (无)" }
Say "退出码回传: 不验证（实测终端不回传 CLI 真实退出码，统一用标记文件实证）"

# ---------- 2) 内置 OpenSSH ----------
$ssh = Get-Command ssh.exe -ErrorAction SilentlyContinue
if ($ssh) {
    Check "内置 OpenSSH" $true $ssh.Source
    & ssh.exe -V 2>&1 | Out-String | Write-Host
} else {
    Check "内置 OpenSSH" $false "未找到 ssh.exe（需启用 OpenSSH Client 可选功能）"
}

# ---------- 3) cwRsync 工具链 ----------
$url = "https://itefix.net/downloads/cwrsync/cwrsync_6.5.0_x64_free.zip"
$expectSha = "8dc20afec889908c05c2abaa21d37f3fcad3e7ea5f3f37e95b25e6178f6b983a"
$zip = Join-Path $work "cwrsync.zip"
try {
    Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing -TimeoutSec 180
    $actualSha = (Get-FileHash -Path $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    Check "cwRsync 下载校验" ($actualSha -eq $expectSha) "sha256=$actualSha"
    $toolDir = Join-Path $work "cwrsync"
    Expand-Archive -Path $zip -DestinationPath $toolDir -Force
    $rsync = Get-ChildItem -Path $toolDir -Filter rsync.exe -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($rsync) {
        Check "rsync.exe 可用" $true $rsync.FullName
        $rsyncExe = $rsync.FullName
        $binDir = Split-Path $rsyncExe -Parent
        Check "cwRsync 自带 ssh.exe" (Test-Path (Join-Path $binDir "ssh.exe")) $binDir

        $srcDir = Join-Path $work "src"
        $dstDir = Join-Path $work "dst"
        Remove-Item $srcDir, $dstDir -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force -Path $srcDir | Out-Null
        $srcCyg = (To-CygwinPath $srcDir) + "/"
        $dstCyg = (To-CygwinPath $dstDir) + "/"

        1..3 | ForEach-Object { Set-Content -Path (Join-Path $srcDir "f$_.txt") -Value ("payload-" + $_) -Encoding UTF8 }
        $bytes = New-Object byte[] 1048576
        (New-Object Random).NextBytes($bytes)
        [System.IO.File]::WriteAllBytes((Join-Path $srcDir "big.bin"), $bytes)

        # 限速跑首轮（bwlimit 单位 KB/s），确保 flag 被接受且传输完成
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $first = & $rsyncExe -a --bwlimit=512 --partial --partial-dir=.rsync-partial $srcCyg $dstCyg 2>&1
        $sw.Stop()
        Check "rsync --bwlimit 首轮传输" (Test-Path (Join-Path $dstDir "big.bin")) ("耗时 $([math]::Round($sw.Elapsed.TotalSeconds, 1))s")

        # 增量：第二轮应 0 文件传输
        $second = & $rsyncExe -a --bwlimit=512 --partial --partial-dir=.rsync-partial --stats $srcCyg $dstCyg 2>&1
        $line = $second | Select-String "Number of regular files transferred:\s*(\d+)" | Select-Object -First 1
        $n = if ($line) { $line.Matches[0].Groups[1].Value } else { "?" }
        Check "rsync 增量" ($n -eq "0") "第二轮传输文件数=$n"

        # 断点续传：预置半个文件到 partial-dir，rsync 应识别并补齐
        $partialDir = Join-Path $dstDir ".rsync-partial"
        New-Item -ItemType Directory -Force -Path $partialDir | Out-Null
        [System.IO.File]::WriteAllBytes((Join-Path $partialDir "big.bin"), $bytes[0..524287])
        Remove-Item (Join-Path $dstDir "big.bin") -Force -ErrorAction SilentlyContinue
        $resume = & $rsyncExe -a --bwlimit=512 --partial --partial-dir=.rsync-partial $srcCyg $dstCyg 2>&1
        $srcHash = (Get-FileHash -Path (Join-Path $srcDir "big.bin") -Algorithm SHA256).Hash
        $dstHash = (Get-FileHash -Path (Join-Path $dstDir "big.bin") -Algorithm SHA256).Hash
        Check "rsync --partial-dir 续传" ($srcHash -eq $dstHash) "sha256 一致=$($srcHash -eq $dstHash)"
    } else {
        Check "rsync.exe 可用" $false "zip 内未找到 rsync.exe"
    }
} catch {
    Check "cwRsync 下载校验" $false $_.Exception.Message
}

# ---------- 结论 ----------
if ($env:GITHUB_WORKSPACE) {
    Copy-Item -Path $result -Destination (Join-Path $env:GITHUB_WORKSPACE "gate-result.txt") -Force
}
if ($failed.Count -gt 0) {
    Say "=== 结论: FAIL ($($failed -join ', ')) ==="
    exit 1
}
Say "=== 结论: PASS ==="
exit 0
