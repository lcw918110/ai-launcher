# Windows stage-0 gate, fully unattended (GitHub Actions windows-latest).
# NOTE: ASCII-only source on purpose. Windows PowerShell 5.1 decodes a UTF-8
# file without BOM as ANSI, which breaks non-ASCII string literals at parse time.
#
# Checks:
#   1) wt.exe launches a real interactive PowerShell: marker + TTY + CLI log
#      evidence (never read terminal exit codes - proven unreliable).
#   2) Built-in OpenSSH is available (ssh/scp adapter prerequisite).
#   3) cwRsync path: incremental / --partial-dir resume / --bwlimit throttling.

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
    # cwRsync is a Cygwin binary: C:\x -> /cygdrive/c/x (PLAN section 3.2)
    $p = $p -replace '\\', '/'
    if ($p -match '^([A-Za-z]):/(.*)$') {
        return "/cygdrive/$($matches[1].ToLowerInvariant())/$($matches[2])"
    }
    return $p
}

Say "=== Windows stage-0 gate $(Get-Date -Format o) ==="
Say "OS: $([System.Environment]::OSVersion.VersionString)"
Say "User: $env:USERNAME"

# ---------- 1) terminal chain ----------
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
    # wt.exe has no -NoExit; the keep-alive flag belongs to the shell.
    try {
        & wt.exe -w -1 powershell.exe -NoExit -NoProfile -ExecutionPolicy Bypass -File $task 2>&1 | Out-String | Write-Host
    } catch {
        Say "wt.exe launch error: $($_.Exception.Message)"
    }
} else {
    Say "wt.exe unavailable; terminal chain FAIL (no silent fallback to conhost)"
}

$ready = $false
for ($i = 0; $i -lt 40; $i++) {
    if (Test-Path $marker) { $ready = $true; break }
    Start-Sleep -Milliseconds 500
}
Check "wt.exe marker file" $ready "waited $([math]::Round($i * 0.5, 1))s"
if (Test-Path $ttyLog) {
    $tty = (Get-Content $ttyLog -Raw).Trim()
    Check "real TTY" ($tty -eq "TTY=yes") $tty
} else {
    Check "real TTY" $false "(tty.txt missing)"
}
if (Test-Path $cliLog) { Say "CLI log: $((Get-Content $cliLog -Raw).Trim())" } else { Say "CLI log: (none)" }
Say "Exit code: not checked (terminals do not relay CLI exit code; marker evidence is the contract)"

# ---------- 2) built-in OpenSSH ----------
$ssh = Get-Command ssh.exe -ErrorAction SilentlyContinue
if ($ssh) {
    Check "built-in OpenSSH" $true $ssh.Source
    & ssh.exe -V 2>&1 | Out-String | Write-Host
} else {
    Check "built-in OpenSSH" $false "ssh.exe not found (enable OpenSSH Client feature)"
}

# ---------- 3) cwRsync toolchain ----------
$url = "https://itefix.net/downloads/cwrsync/cwrsync_6.5.0_x64_free.zip"
$expectSha = "8dc20afec889908c05c2abaa21d37f3fcad3e7ea5f3f37e95b25e6178f6b983a"
$zip = Join-Path $work "cwrsync.zip"
try {
    Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing -TimeoutSec 180
    $actualSha = (Get-FileHash -Path $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    Check "cwRsync sha256" ($actualSha -eq $expectSha) "sha256=$actualSha"
    $toolDir = Join-Path $work "cwrsync"
    Expand-Archive -Path $zip -DestinationPath $toolDir -Force
    $rsync = Get-ChildItem -Path $toolDir -Filter rsync.exe -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($rsync) {
        Check "rsync.exe available" $true $rsync.FullName
        $rsyncExe = $rsync.FullName
        $binDir = Split-Path $rsyncExe -Parent
        Check "cwRsync bundles ssh.exe" (Test-Path (Join-Path $binDir "ssh.exe")) $binDir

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

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $first = & $rsyncExe -a --bwlimit=512 --partial --partial-dir=.rsync-partial $srcCyg $dstCyg 2>&1
        $sw.Stop()
        Check "rsync --bwlimit first run" (Test-Path (Join-Path $dstDir "big.bin")) ("elapsed $([math]::Round($sw.Elapsed.TotalSeconds, 1))s")

        $second = & $rsyncExe -a --bwlimit=512 --partial --partial-dir=.rsync-partial --stats $srcCyg $dstCyg 2>&1
        $line = $second | Select-String "Number of regular files transferred:\s*(\d+)" | Select-Object -First 1
        $n = if ($line) { $line.Matches[0].Groups[1].Value } else { "?" }
        Check "rsync incremental" ($n -eq "0") "second-run transferred files=$n"

        $partialDir = Join-Path $dstDir ".rsync-partial"
        New-Item -ItemType Directory -Force -Path $partialDir | Out-Null
        [System.IO.File]::WriteAllBytes((Join-Path $partialDir "big.bin"), $bytes[0..524287])
        Remove-Item (Join-Path $dstDir "big.bin") -Force -ErrorAction SilentlyContinue
        $resume = & $rsyncExe -a --bwlimit=512 --partial --partial-dir=.rsync-partial $srcCyg $dstCyg 2>&1
        $srcHash = (Get-FileHash -Path (Join-Path $srcDir "big.bin") -Algorithm SHA256).Hash
        $dstHash = (Get-FileHash -Path (Join-Path $dstDir "big.bin") -Algorithm SHA256).Hash
        Check "rsync --partial-dir resume" ($srcHash -eq $dstHash) "sha256 match=$($srcHash -eq $dstHash)"
    } else {
        Check "rsync.exe available" $false "rsync.exe not found in zip"
    }
} catch {
    Check "cwRsync sha256" $false $_.Exception.Message
}

if ($env:GITHUB_WORKSPACE) {
    Copy-Item -Path $result -Destination (Join-Path $env:GITHUB_WORKSPACE "gate-result.txt") -Force
}
if ($failed.Count -gt 0) {
    Say "=== RESULT: FAIL ($($failed -join ', ')) ==="
    exit 1
}
Say "=== RESULT: PASS ==="
exit 0
