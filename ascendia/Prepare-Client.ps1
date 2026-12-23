<#
.SYNOPSIS
Sets up your own Dofus 3.6.10.11 client for Ascendia: MelonLoader 0.7.3 and the required JondoFix mod.
.PARAMETER ClientDir
The folder with your Dofus.exe. Use a separate copy, not the one Ankama's launcher updates.
.NOTES
Files that belong to the 3.6.10.11 runtime are checked against Ankama's servers and fetched from there if missing.
MelonLoader's first start is long: allow up to half an hour.
#>
param([Parameter(Mandatory)] [string] $ClientDir)
. (Join-Path $PSScriptRoot 'Common.ps1')
if (-not $OnWindows) { throw 'The client mods can only be built on Windows.' }
Assert-DotNet10
if (-not (Test-Path -LiteralPath $LauncherExe)) { throw 'The launcher is not built yet. Run ascendia\Build.ps1 first.' }
$client = (Resolve-Path -LiteralPath $ClientDir).Path
if (-not (Test-Path -LiteralPath (Join-Path $client 'Dofus.exe'))) { throw "There is no Dofus.exe in $client." }

$prepare = Start-Process -FilePath $LauncherExe -ArgumentList '--prepare-client-mod-build', "`"$client`"" -Wait -PassThru
if ($prepare.ExitCode -ne 0) { throw "MelonLoader could not be prepared. See $client\MelonLoader\Latest.log." }

dotnet build (Join-Path $Root 'JondoFix/JondoFix.csproj') --configuration Release --nologo "-p:DofusClientDir=$client" -p:SkipModDeploy=true
if ($LASTEXITCODE -ne 0) { throw 'Building JondoFix failed.' }
Write-Host 'The client is ready. Choose this folder in the launcher: Settings, Dofus client.'
