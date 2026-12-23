<#
.SYNOPSIS
Asks the running server to save and close. Needs an administrator account of the server.
#>
param([pscredential] $Credential)
. (Join-Path $PSScriptRoot 'Common.ps1')
if (-not (Test-ServerUp)) { Write-Host 'The server is not running.'; return }
if (-not $Credential) { $Credential = Get-Credential -Message 'Ascendia administrator account' }

function Send([string] $Route, [hashtable] $Body) {
    Invoke-RestMethod "$Api/$Route" -Method Post -ContentType 'application/json; charset=utf-8' -Body ($Body | ConvertTo-Json)
}
$session = Send 'entrar' @{ usuario = $Credential.UserName; clave = $Credential.GetNetworkCredential().Password }
if (-not $session.bien) { throw "Login refused: $($session.motivo)" }
Send 'apagar' @{ token = $session.token } | Out-Null

$deadline = (Get-Date).AddMinutes(1)
while (Test-ServerUp) {
    if ((Get-Date) -gt $deadline) { throw 'The server still answers after a minute.' }
    Start-Sleep -Milliseconds 500
}
Write-Host 'The server has stopped.'
