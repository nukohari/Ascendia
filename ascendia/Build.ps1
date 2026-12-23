<#
.SYNOPSIS
Builds the Ascendia server and launcher and puts both at the root of the repository.
#>
. (Join-Path $PSScriptRoot 'Common.ps1')
Assert-DotNet10
if (Test-ServerUp) { throw 'The server is running. Stop it first, or its file cannot be replaced.' }

foreach ($project in 'Jondo.Unity.Server', 'Jondo.Unity.Launcher') {
    Write-Host "Building $project..."
    dotnet publish (Join-Path $Root "$project/$project.csproj") --configuration Release --runtime $Rid `
        --artifacts-path (Join-Path $Root 'host-artifacts') -p:SkipTests=true -p:SkipRootDeploy=true --nologo --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw "Building $project failed." }
    $target = if ($project -eq 'Jondo.Unity.Server') { $ServerExe } else { $LauncherExe }
    $built = Join-Path $Root "host-artifacts/publish/$project/release_$Rid/$(Split-Path $target -Leaf)"
    Copy-Item -LiteralPath $built -Destination $target -Force
}
Write-Host "Ready: $ServerExe"
Write-Host "Ready: $LauncherExe"
