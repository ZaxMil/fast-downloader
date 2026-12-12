$ErrorActionPreference = 'Stop'
# The shipped executable targets .NET Framework, including System.Web.Extensions.
# PowerShell 7 hosts CoreCLR and cannot execute its legacy JSON serializer reliably.
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    $desktopHost = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    if (-not (Test-Path -LiteralPath $desktopHost)) { throw 'Windows PowerShell is required for .NET Framework runtime tests.' }
    & $desktopHost -NoLogo -NoProfile -NonInteractive -File $PSCommandPath
    if ($LASTEXITCODE -ne 0) { throw "Framework runtime tests failed (exit $LASTEXITCODE)." }
    return
}
$Root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $Root 'FastDownloader.exe'
if (-not (Test-Path $exe)) { throw 'Compile the native app before running recovery logic tests.' }
$asm = [Reflection.Assembly]::LoadFrom($exe)
$engine = $asm.GetType('FastDownloader.EngineManager', $true)
$updater = $asm.GetType('FastDownloader.UpdateManager', $true)
$flags = [Reflection.BindingFlags]'NonPublic,Static'
function Invoke-Helper($type, $name, [object[]]$parameters) {
    $method = $type.GetMethod($name, $flags)
    if (-not $method) { throw "Helper method missing: $name" }
    return $method.Invoke($null, $parameters)
}
function Assert-Equal($actual, $expected, $name) {
    if ($actual -ne $expected) { throw "FAIL $name : expected '$expected', got '$actual'" }
    Write-Host "PASS $name"
}
Assert-Equal (Invoke-Helper $engine 'IsExtractorChallengeFailure' @('ERROR: challenge solving failed')) $true 'JS challenge classified'
Assert-Equal (Invoke-Helper $engine 'IsExtractorChallengeFailure' @('ERROR: a.addOnDisposeCallback is not a function')) $true 'Known JS player mismatch classified'
Assert-Equal (Invoke-Helper $engine 'IsExtractorChallengeFailure' @('HTTP Error 403')) $false '403 is not an extractor mismatch'
Assert-Equal (Invoke-Helper $engine 'IsAccessFailure' @('Sign in to confirm your identity')) $true 'Auth error never auto-heals'
Assert-Equal (Invoke-Helper $engine 'IsAccessFailure' @('HTTP Error 404: Not Found')) $true 'Deleted source not auto-retried'
Assert-Equal (Invoke-Helper $engine 'GetDownloadFailureMessage' @('ERROR: Requested format is not available', 1)) 'Selected quality is unavailable. Choose another quality and retry.' 'Unavailable quality is actionable'
$log = 'https://example.com/video?token=PRIVATE&sig=HIDDEN' + [Environment]::NewLine + 'Authorization: Bearer SECRET'
$redacted = Invoke-Helper $engine 'SanitizeVideoDiagnostic' @($log)
if ($redacted -match 'PRIVATE|HIDDEN|Bearer SECRET') { throw 'FAIL sensitive strings leaked' }
Write-Host 'PASS confidential URL and header data redacted'
$asset = New-Object 'System.Collections.Generic.Dictionary[string,object]'
$asset.Add('name','yt-dlp.exe')
$asset.Add('digest',('sha256:' + ('a' * 64)))
$assets = New-Object System.Collections.ArrayList
[void]$assets.Add($asset)
$release = New-Object 'System.Collections.Generic.Dictionary[string,object]'
$release.Add('assets', $assets)
$digestMethod = $updater.GetMethod('GetOfficialReleaseDigest', $flags)
$digestArgs = New-Object 'System.Object[]' 1
$digestArgs[0] = $release.PSObject.BaseObject
Assert-Equal ($digestMethod.Invoke($null, $digestArgs)) ('a' * 64) 'Official SHA-256 digest parsed'
Write-Host 'PASS runtime logic tests; no network or user files accessed'

$probe = $asm.GetType('FastDownloader.UrlProbeHelper', $true)
$origin = [Uri]'https://example.com/file'
Assert-Equal (Invoke-Helper $probe 'CanForwardProbeHeaders' @($origin, [Uri]'https://example.com/next', $true)) $true 'Same HTTPS origin retains probe headers'
Assert-Equal (Invoke-Helper $probe 'CanForwardProbeHeaders' @($origin, [Uri]'https://cdn.example.com/next', $true)) $false 'Sibling host loses probe headers'
Assert-Equal (Invoke-Helper $probe 'CanForwardProbeHeaders' @($origin, [Uri]'https://example.com:8443/next', $true)) $false 'Different port loses probe headers'
Assert-Equal (Invoke-Helper $probe 'CanForwardProbeHeaders' @($origin, [Uri]'http://example.com/next', $true)) $false 'Downgrade loses probe headers'
Assert-Equal (Invoke-Helper $probe 'CanForwardProbeHeaders' @($origin, [Uri]'https://example.com/next', $false)) $false 'Trust cannot be restored after cross-origin redirect'
Assert-Equal (Invoke-Helper $probe 'CanForwardProbeHeaders' @($origin, [Uri]'https://user@example.com/next', $true)) $false 'Userinfo destination loses probe headers'

Assert-Equal (Invoke-Helper $engine 'IsSafeDirectHandoff' @('https://example.com/file','sid=fixture','Agent','https://example.com/')) $true 'HTTPS cookie handoff accepted'
Assert-Equal (Invoke-Helper $engine 'IsSafeDirectHandoff' @('http://example.com/file','','Agent','')) $true 'Public HTTP download accepted'
Assert-Equal (Invoke-Helper $engine 'IsSafeDirectHandoff' @('http://example.com/file','sid=fixture','','')) $false 'Plaintext cookie handoff rejected'
Assert-Equal (Invoke-Helper $engine 'IsSafeDirectHandoff' @('https://user:pass@example.com/file','','','')) $false 'Embedded credentials rejected'
Assert-Equal (Invoke-Helper $engine 'IsSafeDirectHandoff' @('file:///C:/fixture','','','')) $false 'Non-HTTP destination rejected'
Assert-Equal (Invoke-Helper $engine 'IsSafeDirectHandoff' @('https://example.com/file',"sid=fixture`r`nX-Test: injected",'','')) $false 'Cookie header injection rejected'
Assert-Equal (Invoke-Helper $engine 'IsSafeDirectHandoff' @('https://example.com/file','',"Agent`nX-Test: injected",'')) $false 'User agent injection rejected'
Assert-Equal (Invoke-Helper $engine 'IsSafeDirectHandoff' @('https://example.com/file','','',"ref`rX-Test: injected")) $false 'Referer injection rejected'

# Refresh JSON-RPC errors must not be interpreted as successful HTTP responses.
Assert-Equal (Invoke-Helper $engine 'ReadRefreshRpcResult' @('{"id":"fixture","result":"gid"}','fixture')) 'gid' 'Refresh accepts matching result'
Assert-Equal (Invoke-Helper $engine 'ReadRefreshRpcResult' @('{"id":"fixture","error":{"code":1,"message":"failed"}}','fixture')) $null 'Refresh rejects RPC error'
Assert-Equal (Invoke-Helper $engine 'ReadRefreshRpcResult' @('{"id":"other","result":"gid"}','fixture')) $null 'Refresh rejects mismatched response'
Assert-Equal (Invoke-Helper $engine 'ReadRefreshRpcResult' @('{"id":"fixture"}','fixture')) $null 'Refresh rejects missing result'
Assert-Equal (Invoke-Helper $engine 'RefreshRpcSucceeded' @('OK','gid')) $false 'Unexpected acknowledgment rejected'
Assert-Equal (Invoke-Helper $engine 'RefreshRpcSucceeded' @('gid','gid')) $true 'Matching acknowledgment accepted'
$counts = New-Object System.Collections.ArrayList
[void]$counts.Add([int]1)
[void]$counts.Add([int]0)
$countArgs = New-Object 'System.Object[]' 1
$countArgs[0] = $counts.PSObject.BaseObject
Assert-Equal ($engine.GetMethod('RefreshUriAdded',$flags).Invoke($null,$countArgs)) $false 'No added URI is failure'
$counts[1] = [int]1
Assert-Equal ($engine.GetMethod('RefreshUriAdded',$flags).Invoke($null,$countArgs)) $true 'One added URI acknowledged'
