# Windows MSIX packaging (ASCII-only for PowerShell 5.1 compatibility).
# Requires Windows SDK makeappx.exe (present on windows-latest GitHub runners).
# No Wine, no NSIS: MSIX is produced by pure Microsoft tooling.
param(
    [string]$Root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [version]$PackageVersion = '0.6.1.0'
)

$ErrorActionPreference = "Stop"
$out = Join-Path $Root "artifacts"
$pub = Join-Path $out "app-win-x64"
$stage = Join-Path $out "win-stage"
$msix = Join-Path $out "ai-launcher-cross-win-x64.msix"

if (-not (Test-Path $pub)) { throw "Run build-all.sh (or publish app-win-x64) first: $pub" }

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Copy-Item -Path (Join-Path $pub "*") -Destination $stage -Recurse -Force

# Minimal MSIX manifest: identity, capabilities, and the app executable entry.
$manifest = @'
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
         xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
         xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
         IgnorableNamespaces="uap rescap">
  <Identity Name="AiLauncherCross" Publisher="CN=AiLauncher" Version="0.6.0.0" />
  <Properties>
    <DisplayName>AI Launcher Cross</DisplayName>
    <PublisherDisplayName>AiLauncher</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.17763.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Resources>
    <Resource Language="en-US" />
  </Resources>
  <Applications>
    <Application Id="App" Executable="AiLauncher.App.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="AI Launcher Cross" Description="Cross-platform AI tool launcher"
        BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png"
        Square44x44Logo="Assets\Square44x44Logo.png" />
    </Application>
  </Applications>
  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
'@
if ($PackageVersion.Revision -lt 0 -or $PackageVersion -le [version]'0.6.0.0') { throw 'Supply a newer four-part MSIX version.' }
$manifest = $manifest.Replace('Version="0.6.0.0"', ('Version="' + $PackageVersion.ToString() + '"'))
Set-Content -Path (Join-Path $stage "AppxManifest.xml") -Value $manifest -Encoding UTF8

# Minimal 1x1 PNG assets (MSIX requires declared logo files to exist).
$assets = Join-Path $stage "Assets"
New-Item -ItemType Directory -Force -Path $assets | Out-Null
$pngB64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
foreach ($name in @("StoreLogo.png", "Square150x150Logo.png", "Square44x44Logo.png")) {
    [System.IO.File]::WriteAllBytes((Join-Path $assets $name), [Convert]::FromBase64String($pngB64))
}

# Locate makeappx.exe from the installed Windows SDK.
$makeappx = $null
$sdkRoot = "C:\Program Files (x86)\Windows Kits\10\bin"
if (Test-Path $sdkRoot) {
    $makeappx = Get-ChildItem -Path $sdkRoot -Filter "makeappx.exe" -Recurse -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $makeappx) { throw "makeappx.exe not found in Windows SDK ($sdkRoot)" }

if (Test-Path $msix) { Remove-Item $msix -Force }
& $makeappx pack /d $stage /p $msix /l
if ($LASTEXITCODE -ne 0) { throw "makeappx failed with exit code $LASTEXITCODE" }

Write-Host "Windows MSIX packaged: $msix"
