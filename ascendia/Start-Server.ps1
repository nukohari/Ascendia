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
else {
    # A file from before Ascendia had rates gets them once, and one from before a later setting gets that one.
    # The server writes every name whenever it saves, so what was changed in its window is never touched.
    $saved = Get-Content -Raw -Encoding UTF8 -LiteralPath $settings | ConvertFrom-Json
    $example = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'server_settings.example.json') | ConvertFrom-Json
    $beforeRates = -not $saved.PSObject.Properties['AlternateExperienceBonusPercent']
    # JondoEmu's additions and starting kit came out together: a file from before that gets Ascendia's values once.
    $jondo = 'JondoAdditions', 'SimulatedPlayers', 'EnableLobbyBots', 'RandomLoot', 'Hardcore', 'OpenWorld', 'HavenBagLottery',
        'StartingKamas', 'StartingScrollStats', 'StartingAdventurerSet'
    $beforeCleanup = -not $saved.PSObject.Properties['JondoAdditions']
    # Free zaaps came with all of them known: a file from before has the visits it asked for switched off once.
    $beforeZaaps = -not $saved.PSObject.Properties['FreeZaaps']
    $new = @($example.PSObject.Properties | Where-Object {
        $_.Name -notin 'ServerName', 'WelcomeMessage' -and ($beforeRates -or ($beforeCleanup -and $_.Name -in $jondo) -or ($beforeZaaps -and $_.Name -eq 'RequireZaapDiscovery') -or -not $saved.PSObject.Properties[$_.Name]) })
    if ($new.Count -gt 0) {
        $copy = "$settings.before-$(Get-Date -Format yyyyMMdd-HHmmss)"
        Copy-Item -LiteralPath $settings -Destination $copy
        foreach ($setting in $new) { $saved | Add-Member -Force -NotePropertyName $setting.Name -NotePropertyValue $setting.Value }
        [IO.File]::WriteAllText($settings, ($saved | ConvertTo-Json -Depth 32))
        Write-Host "Added to ${settings}: $($new.Name -join ', '). The old file is $copy"
    }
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
