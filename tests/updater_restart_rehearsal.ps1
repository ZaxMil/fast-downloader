# Integration test: run the updater without -SkipRestart using a slow test backend.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $root
$version = [regex]::Match((Get-Content 'src/Program.cs' -Raw), 'CurrentAppVersion = "([^"]+)"').Groups[1].Value
if (-not $version) { throw 'Missing version.' }
$work = Join-Path $env:RUNNER_TEMP ('FastDownloader-Restart-Rehearsal-' + [guid]::NewGuid().ToString('N'))
$installedDir = Join-Path $work 'installed'
$stagedDir = Join-Path $work 'payload'
New-Item -Path $installedDir, $stagedDir -ItemType Directory -Force | Out-Null
$targetExe = Join-Path $installedDir 'FastDownloader.exe'
$newExe = Join-Path $stagedDir 'FastDownloader.exe'
$sourceFile = Join-Path $work 'FakeFastDownloader.cs'
$statusFile = Join-Path $work 'last-update.json'
$helper = (Resolve-Path 'scripts/apply-update.ps1').Path
$extensionZip = (Resolve-Path 'fast-downloader-extension.zip').Path
$uiZip = (Resolve-Path 'fast-downloader-ui.zip').Path
$csc = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:SystemRoot 'Microsoft.NET/Framework/v4.0.30319/csc.exe' }
if (-not (Test-Path $csc)) { throw 'C# compiler unavailable.' }

$testHost = @'
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Text;
using System.Threading;
namespace FastDownloader {
    public class UpdateManager {
        public const string CurrentAppVersion = "__VERSION__";
    }
    public class UpdaterRehearsalHost {
        public static void Main() {
            Thread.Sleep(3500);
            var listener = new TcpListener(IPAddress.Loopback, 6801);
            listener.Start();
            while (true) {
                using (TcpClient client = listener.AcceptTcpClient()) {
                    client.ReceiveTimeout = 4000;
                    using (NetworkStream network = client.GetStream()) {
                        using (var reader = new StreamReader(network, Encoding.ASCII, false, 4096, true)) {
                            string line;
                            while ((line = reader.ReadLine()) != null && line.Length > 0) { }
                        }
                        string body = "{\"app\":{\"currentVersion\":\"__VERSION__\",\"processId\":" + Process.GetCurrentProcess().Id + "}}";
                        byte[] json = Encoding.UTF8.GetBytes(body);
                        string header = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + json.Length + "\r\nConnection: close\r\n\r\n";
                        byte[] prefix = Encoding.ASCII.GetBytes(header);
                        network.Write(prefix, 0, prefix.Length);
                        network.Write(json, 0, json.Length);
                    }
                }
            }
        }
    }
}
'@.Replace('__VERSION__', $version)
[IO.File]::WriteAllText($sourceFile, $testHost, (New-Object Text.UTF8Encoding($false)))
$resource = (Resolve-Path 'ui/index.html').Path
& $csc /nologo /target:exe "/out:$newExe" "/resource:$resource,FastDownloader.TestUi" $sourceFile
if ($LASTEXITCODE -ne 0) { throw 'Test host compiler failed.' }
if ((Get-Item $newExe).Length -lt 50000) { throw 'Test executable too small.' }
'OLD_VERSION_BINARY' | Set-Content -Path $targetExe

try {
    $args = @(
        '-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass',
        '-File',$helper,
        '-TargetPid','999999',
        '-TargetExe',$targetExe,
        '-NewExe',$newExe,
        '-ExtensionZip',$extensionZip,
        '-UiZip',$uiZip,
        '-ExpectedVersion',$version,
        '-StatusFile',$statusFile,
        '-RestartTimeoutSeconds','28'
    )
    & powershell.exe @args
    if ($LASTEXITCODE -ne 0) {
        $report = if (Test-Path $statusFile) { Get-Content $statusFile -Raw } else { '<none>' }
        $log = if (Test-Path (Join-Path $work 'update.log')) { (Get-Content (Join-Path $work 'update.log') -Tail 20) -join [Environment]::NewLine } else { '<none>' }
        throw ("Live updater restart rehearsal failed: " + $report + [Environment]::NewLine + $log)
    }
    $record = Get-Content $statusFile -Raw | ConvertFrom-Json
    if ($record.status -ne 'success') { throw "Helper did not verify restart: $($record.message)" }
    $api = Invoke-RestMethod -Uri 'http://127.0.0.1:6801/api/update/status' -TimeoutSec 4
    if ($api.app.currentVersion -ne $version) { throw 'New running app reported wrong version.' }
    $ownerPid = [int]$api.app.processId
    $proc = Get-Process -Id $ownerPid -ErrorAction Stop
    if ($proc.HasExited -or [IO.Path]::GetFullPath($proc.Path) -ne [IO.Path]::GetFullPath($targetExe)) {
        throw 'API process is not the expected installed executable.'
    }
    if ((Get-FileHash $targetExe).Hash -ne (Get-FileHash $newExe).Hash) {
        throw 'Verified app executable does not match staged payload.'
    }
    $manifest = Get-Content (Join-Path $installedDir 'extension/manifest.json') -Raw | ConvertFrom-Json
    if ($manifest.version -ne $version) { throw 'Verified extension version mismatch.' }
    if (-not (Test-Path (Join-Path $installedDir 'ui/index.html'))) { throw 'UI package missing after restart.' }
    $firstPid = $ownerPid
    $restartArgs = @(
        '-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass',
        '-File',$helper,
        '-TargetPid',[string]$firstPid,
        '-TargetExe',$targetExe,
        '-NewExe',$targetExe,
        '-ExtensionZip',$extensionZip,
        '-UiZip',$uiZip,
        '-ExpectedVersion',$version,
        '-StatusFile',$statusFile,
        '-RestartTimeoutSeconds','28',
        '-RestartOnly'
    )
    & powershell.exe @restartArgs
    if ($LASTEXITCODE -ne 0) {
        $report = if (Test-Path $statusFile) { Get-Content $statusFile -Raw } else { '<none>' }
        $log = if (Test-Path (Join-Path $work 'update.log')) { (Get-Content (Join-Path $work 'update.log') -Tail 20) -join [Environment]::NewLine } else { '<none>' }
        throw ("Restart-only rehearsal failed: " + $report + [Environment]::NewLine + $log)
    }
    $restartStatus = Get-Content $statusFile -Raw | ConvertFrom-Json
    if ($restartStatus.status -ne 'success') { throw "Restart-only helper did not verify success: $($restartStatus.message)" }
    $restartApi = Invoke-RestMethod -Uri 'http://127.0.0.1:6801/api/update/status' -TimeoutSec 4
    $restartPid = [int]$restartApi.app.processId
    if ($restartPid -eq $firstPid) { throw 'Restart-only helper did not replace the old process.' }
    $restartProc = Get-Process -Id $restartPid -ErrorAction Stop
    if ($restartProc.HasExited -or [IO.Path]::GetFullPath($restartProc.Path) -ne [IO.Path]::GetFullPath($targetExe)) {
        throw 'Restart-only API is not served by the installed executable.'
    }
    Write-Host "PASS: Full update and standalone restart both verified (PID $firstPid -> $restartPid)."

}
finally {
    # Only kill our test host, never a production FastDownloader instance.
    Get-CimInstance Win32_Process | Where-Object {
        $_.Name -eq 'FastDownloader.exe' -and
        [string]::Equals($_.ExecutablePath, $targetExe, [StringComparison]::OrdinalIgnoreCase)
    } | ForEach-Object {
        Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
    }
}

# Keep the Windows CI release gate tied to the exact updater regression that
# reproduced the user's PID/socket handover failure. Execute in its own
# PowerShell process so no mocked Get-Process/Get-NetTCPConnection functions
# leak into the live restart rehearsal above.
& powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'updater_edge_cases.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Updater listener race/rollback regression suite failed.' }

# Compatibility gate: the actual v0.1.31 embedded updater must stage the new
# Windows assets in place, without changing existing settings or downloads.
$legacyRoot = Join-Path $env:RUNNER_TEMP ('FluxGet-Legacy-Upgrade-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $legacyRoot -Force | Out-Null
try {
    $legacyRelease = Invoke-RestMethod -Uri 'https://api.github.com/repos/ZaxMil/fast-downloader/releases/tags/v0.1.31' -Headers @{ 'User-Agent' = 'FluxGet-Compatibility-CI'; 'Accept' = 'application/vnd.github+json' }
    $legacyAsset = @($legacyRelease.assets | Where-Object { $_.name -eq 'FastDownloader.exe' })
    if ($legacyAsset.Count -ne 1 -or $legacyAsset[0].digest -notmatch '^sha256:[a-fA-F0-9]{64}$') { throw 'Missing verified legacy Windows executable' }
    $legacyExe = Join-Path $legacyRoot 'legacy-source.exe'
    Invoke-WebRequest -Uri 'https://github.com/ZaxMil/fast-downloader/releases/download/v0.1.31/FastDownloader.exe' -OutFile $legacyExe
    if ((Get-FileHash $legacyExe -Algorithm SHA256).Hash -ine $legacyAsset[0].digest.Substring(7)) { throw 'Legacy executable digest mismatch' }
    $extractScript = Join-Path $legacyRoot 'extract-helper.ps1'
    @'
param([string]$SourceExe, [string]$Destination)
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFile($SourceExe)
$resource = $assembly.GetManifestResourceStream('FastDownloader.updater.ps1')
if (-not $resource) { throw 'Legacy updater resource missing' }
try {
    $file = [IO.File]::Create($Destination)
    try { $resource.CopyTo($file) } finally { $file.Dispose() }
} finally { $resource.Dispose() }
'@ | Set-Content -Path $extractScript -Encoding UTF8
    $legacyHelper = Join-Path $legacyRoot 'apply-legacy.ps1'
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $extractScript -SourceExe $legacyExe -Destination $legacyHelper
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $legacyHelper)) { throw 'Could not extract legacy updater' }
    $installed = Join-Path $legacyRoot 'installed'
    New-Item -ItemType Directory -Path $installed -Force | Out-Null
    $installedExe = Join-Path $installed 'FastDownloader.exe'
    Copy-Item $legacyExe $installedExe
    $settings = Join-Path $installed 'settings.json'
    $downloads = Join-Path $installed 'downloads'
    New-Item -ItemType Directory -Path $downloads -Force | Out-Null
    $sentinel = Join-Path $downloads 'existing-download.bin'
    '{"autoCapture":false}' | Set-Content -Path $settings
    'existing-user-download' | Set-Content -Path $sentinel
    $settingsHash = (Get-FileHash $settings).Hash
    $downloadHash = (Get-FileHash $sentinel).Hash
    $legacyStatus = Join-Path $legacyRoot 'status.json'
    $candidateExe = (Resolve-Path 'FastDownloader.exe').Path
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $legacyHelper -TargetPid 999999 -TargetExe $installedExe -NewExe $candidateExe -ExtensionZip $extensionZip -UiZip $uiZip -ExpectedVersion $version -StatusFile $legacyStatus -SkipRestart
    if ($LASTEXITCODE -ne 0) { throw 'v0.1.31 embedded updater rejected candidate' }
    $record = Get-Content $legacyStatus -Raw | ConvertFrom-Json
    if ($record.status -ne 'success') { throw 'Legacy update did not report success' }
    if ((Get-FileHash $installedExe).Hash -ne (Get-FileHash $candidateExe).Hash) { throw 'Legacy update installed the wrong binary' }
    if ((Get-FileHash $settings).Hash -ne $settingsHash -or (Get-FileHash $sentinel).Hash -ne $downloadHash) { throw 'Legacy update changed user data' }
    if ((Get-Content (Join-Path $installed 'extension/manifest.json') -Raw | ConvertFrom-Json).version -ne $version) { throw 'Legacy update extension version mismatch' }
    Write-Host "PASS: v0.1.31 embedded updater staged $version and preserved existing settings/downloads."
} finally {
    Remove-Item -LiteralPath $legacyRoot -Recurse -Force -ErrorAction SilentlyContinue
}
