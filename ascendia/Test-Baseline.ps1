<#
.SYNOPSIS
Plays the built server through its real sockets, on a temporary copy of the data. Stop the server first.
#>
. (Join-Path $PSScriptRoot 'Common.ps1')
Assert-DotNet10
if (-not (Test-Path -LiteralPath $ServerExe)) { throw 'The server is not built yet. Run ascendia\Build.ps1 first.' }
dotnet run --project (Join-Path $Root 'Ascendia.Smoke') --configuration Release --artifacts-path (Join-Path $Root 'host-artifacts') -- --root $Root --server $ServerExe
exit $LASTEXITCODE
