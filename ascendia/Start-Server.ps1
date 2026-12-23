<#
.SYNOPSIS
Starts the Ascendia server for this computer only and waits until it accepts players.
.PARAMETER Headless
Without the server window. Its output stays in this terminal and Ctrl+C stops it.
#>
param([switch] $Headless)
. (Join-Path $PSScriptRoot 'Common.ps1')
if (-not (Test-Path -LiteralPath $ServerExe)) { throw 'The server is not built yet. Run ascendia\Build.ps1 first.' }
if (Test-ServerUp) { Write-Host 'The server is already running.'; return }

# Phase 1 is local only, whatever this terminal or the user profile carries.
Remove-Item Env:JONDO_PUBLIC_BIND -ErrorAction SilentlyContinue
$env:JONDO_EMULATOR_ROOT = $Root

$config = Join-Path $Root 'config'
$settings = Join-Path $config 'server_settings.json'
if (-not (Test-Path -LiteralPath $settings)) {
    New-Item -ItemType Directory -Force $config | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'server_settings.example.json') -Destination $settings
    Write-Host "Created $settings"
}

if ($Headless) { & $ServerExe --headless; exit $LASTEXITCODE }

$process = Start-Process -FilePath $ServerExe -WorkingDirectory $Root -PassThru
Write-Host 'Starting. The first start also unpacks the world database...'
$deadline = (Get-Date).AddMinutes(5)
while (-not (Test-ServerUp)) {
    if ($process.HasExited) { throw "The server closed with code $($process.ExitCode). See the logs folder." }
    if ((Get-Date) -gt $deadline) { throw 'The server was not ready after five minutes. See its window and the logs folder.' }
    Start-Sleep -Seconds 1
}
Write-Host 'Ascendia is online on this computer.'
