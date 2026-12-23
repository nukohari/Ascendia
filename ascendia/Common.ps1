# Shared by the Ascendia scripts: where things are, and the checks they all make.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$OnWindows = [Environment]::OSVersion.Platform -eq 'Win32NT'
$Suffix = if ($OnWindows) { '.exe' } else { '' }
$Rid = if ($OnWindows) { 'win-x64' } else { 'linux-x64' }
$ServerExe = Join-Path $Root "Jondo Server$Suffix"
$LauncherExe = Join-Path $Root "Jondo Emulator Launcher$Suffix"
$Api = 'http://127.0.0.1:8888/api'

function Assert-DotNet10 {
    $sdks = if (Get-Command dotnet -ErrorAction SilentlyContinue) { dotnet --list-sdks } else { @() }
    if (-not ($sdks | Where-Object { $_ -match '^10\.' })) {
        throw 'The .NET 10 SDK is missing. Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and open a new terminal.'
    }
}

function Test-ServerUp {
    try { return [bool](Invoke-RestMethod "$Api/estado" -TimeoutSec 3).servicios } catch { return $false }
}
