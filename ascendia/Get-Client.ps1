<#
.SYNOPSIS
Downloads the stable Dofus 3.6.10.11 client, about 12 GB, from Ankama's own servers into a folder of its own.
.DESCRIPTION
Run it again after an interruption: what is already right is kept.
#>
param([Parameter(Mandatory)] [string] $ClientDir)
. (Join-Path $PSScriptRoot 'Common.ps1')
if (-not (Test-Path -LiteralPath $LauncherExe)) { throw 'The launcher is not built yet. Run ascendia\Build.ps1 first.' }

# The folder Ankama's launcher keeps up to date would be turned into the old version.
$version = Join-Path $ClientDir 'Dofus_Data/StreamingAssets/version'
if ((Test-Path -LiteralPath $version) -and -not (Select-String -LiteralPath $version -Pattern '3\.6\.10\.11' -Quiet)) {
    throw "$ClientDir holds another version of Dofus. Choose a new folder."
}
$client = (New-Item -ItemType Directory -Force $ClientDir).FullName

$output = Join-Path ([IO.Path]::GetTempPath()) 'ascendia-client.log'
Write-Host "Downloading to $client. This can take a long time..."
$run = Start-Process -FilePath $LauncherExe -ArgumentList '--download-client', "`"$client`"" -PassThru -Wait `
    -RedirectStandardOutput $output -RedirectStandardError "$output.err"
Get-Content -LiteralPath $output, "$output.err"
if ($run.ExitCode -ne 0) { throw 'The download did not finish. Run this again to continue it.' }
