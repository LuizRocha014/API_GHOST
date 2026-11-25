<#
.SYNOPSIS
  Tira o serviço da Agenda da Estética (usado pelo desinstalador).

.DESCRIPTION
  Para e apaga o serviço, tira as regras de firewall, fecha o ícone da bandeja e tira o acesso do serviço ao banco.
  Com -ApagarBanco também apaga o banco de dados e os logs. Os backups (.bak) nunca são apagados.
#>
param(
  [Parameter(Mandatory)] [string]$App,
  [switch]$ApagarBanco,
  [string]$Log = "$env:ProgramData\AgendaEstetica\desinstalacao.log"
)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force (Split-Path $Log) | Out-Null
Start-Transcript -Path $Log -Append | Out-Null
$service = 'AgendaEstetica'
try {
  Get-Process AgendaMonitor -ErrorAction SilentlyContinue | Stop-Process -Force
  $svc = Get-Service -Name $service -ErrorAction SilentlyContinue
  if ($svc -and $svc.Status -ne 'Stopped') { Stop-Service $service -Force; $svc.WaitForStatus('Stopped', '00:01:00') }

  $exe = Join-Path $App 'api\Api.exe'
  if (Test-Path $exe) {
    $flags = @('desinstalar', '--conta', "NT SERVICE\$service")
    if ($ApagarBanco) { $flags += '--apagar-banco' }
    & $exe @flags 2>&1 | ForEach-Object { Write-Host $_ }
  }
  if ($svc) { & sc.exe delete $service | Out-Host }
  Get-NetFirewallRule -Group 'AgendaEstetica' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
  if ($ApagarBanco) { Remove-Item (Join-Path $env:ProgramData 'AgendaEstetica\logs') -Recurse -Force -ErrorAction SilentlyContinue }
  Write-Host 'RESULTADO=OK'
}
finally {
  Stop-Transcript | Out-Null
}
