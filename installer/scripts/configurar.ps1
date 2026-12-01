<#
.SYNOPSIS
  Configura a API da Agenda da Estética como serviço do Windows (usado pelo instalador; pode rodar de novo).

.DESCRIPTION
  1. Cria (ou atualiza) o serviço "AgendaEstetica" numa conta virtual (NT SERVICE\AgendaEstetica), com início automático
     e religamento sozinho se cair.
  2. Pastas de dados, logs e backups com permissão para o serviço e para o SQL Server (que grava o .bak).
  3. Api.exe instalar: configuração, banco (migrações), empresa, filial, dono e acesso do serviço ao banco.
  4. Protege o arquivo de configuração (tem a chave dos logins).
  5. Libera a porta no firewall (opcional), liga o serviço e espera a API responder.
  Termina com RESULTADO=OK ou RESULTADO=ERRO.
#>
param(
  [Parameter(Mandatory)] [string]$App,
  [Parameter(Mandatory)] [string]$Respostas,
  [switch]$Firewall,
  # Atualização: o banco e o dono já existem (a API aplica as migrações novas ao ligar).
  [switch]$Atualizar,
  [string]$Resultado = '',
  [string]$Log = "$env:ProgramData\AgendaEstetica\instalacao.log"
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force (Split-Path $Log) | Out-Null
Start-Transcript -Path $Log -Append | Out-Null
$exit = 0
$message = ''
$service = 'AgendaEstetica'
$account = "NT SERVICE\$service"

function Grant([string]$path, [string]$who, [string]$rights) {
  if (-not $path) { return }
  New-Item -ItemType Directory -Force $path | Out-Null
  & icacls.exe $path /grant "${who}:(OI)(CI)$rights" /T /C /Q | Out-Null
  if ($LASTEXITCODE -ne 0) { Write-Warning "Não consegui dar permissão a $who em $path (icacls $LASTEXITCODE)." }
}

try {
  $a = Get-Content $Respostas -Raw -Encoding UTF8 | ConvertFrom-Json
  $api = Join-Path $App 'api'
  $exe = Join-Path $api 'Api.exe'
  if (-not (Test-Path $exe)) { throw "Api.exe não encontrado em $api." }
  $port = [int]$a.porta
  $data = if ($a.pastaDados) { $a.pastaDados } else { Join-Path $env:ProgramData 'AgendaEstetica' }
  $backups = if ($a.backupPasta) { $a.backupPasta } else { Join-Path $data 'backups' }

  # Porta ocupada por outro programa?
  $busy = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
    Where-Object { (Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).Path -ne $exe }
  if ($busy) {
    $who = (Get-Process -Id ($busy | Select-Object -First 1).OwningProcess -ErrorAction SilentlyContinue).ProcessName
    throw "A porta $port já está em uso por outro programa ($who). Escolha outra porta no instalador."
  }

  # ---------- 1. Serviço ----------
  $existing = Get-Service -Name $service -ErrorAction SilentlyContinue
  if ($existing) {
    Write-Host 'Atualizando o serviço...'
    if ($existing.Status -ne 'Stopped') { Stop-Service $service -Force; $existing.WaitForStatus('Stopped', '00:01:00') }
    & sc.exe config $service binPath= "`"$exe`"" start= delayed-auto obj= $account DisplayName= 'Agenda da Estética' | Out-Host
  }
  else {
    Write-Host 'Criando o serviço...'
    & sc.exe create $service binPath= "`"$exe`"" start= delayed-auto obj= $account DisplayName= 'Agenda da Estética' | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Não consegui criar o serviço (sc $LASTEXITCODE)." }
  }
  & sc.exe description $service ("API da Agenda da Estética (agenda, WhatsApp, estacionamento e app web). Monitor: http://localhost:$port/monitor") | Out-Null
  # Se cair: religa em 5 s, 15 s e 60 s; a contagem zera depois de um dia.
  & sc.exe failure $service reset= 86400 actions= restart/5000/restart/15000/restart/60000 | Out-Null
  & sc.exe failureflag $service 1 | Out-Null
  # Quem usa o computador (usuário conectado) pode ligar, desligar e reiniciar pelo painel, sem pedir administrador.
  $sd = (& sc.exe sdshow $service | Where-Object { $_ -match '^D:' } | Select-Object -First 1)
  if ($sd) {
    $sd = ($sd -replace '\(A;;[A-Z]+;;;IU\)', '') -replace '^D:', 'D:(A;;CCLCSWRPWPDTLOCRRC;;;IU)'
    & sc.exe sdset $service $sd | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Warning "Não consegui liberar o painel para ligar e desligar (sc sdset $LASTEXITCODE)." }
  }

  # ---------- 2. Pastas e permissões ----------
  Grant $data $account 'M'
  Grant (Join-Path $data 'logs') $account 'M'
  # O painel (usuário comum) lê o histórico de liga/desliga e os logs.
  Grant (Join-Path $data 'logs') '*S-1-5-32-545' 'RX'
  Grant $backups $account 'M'
  # O SQL Server (na mesma máquina) é quem grava o .bak.
  $server = [string]$a.servidor
  $instance = if ($server -match '\\(.+)$') { $Matches[1] } else { 'MSSQLSERVER' }
  $sqlAccount = if ($instance -eq 'MSSQLSERVER') { 'NT SERVICE\MSSQLSERVER' } else { "NT SERVICE\MSSQL`$$instance" }
  $local = $server -match '^(\.|localhost|\(local\)|127\.0\.0\.1|' + [regex]::Escape($env:COMPUTERNAME) + ')([\\,]|$)'
  if ($local -and (Get-Service -Name ($sqlAccount -replace '^NT SERVICE\\', '') -ErrorAction SilentlyContinue)) { Grant $backups $sqlAccount 'M' }
  if ($a.backupCopia) { Grant $a.backupCopia $account 'M' }
  & icacls.exe $api /grant "${account}:(OI)(CI)RX" /T /C /Q | Out-Null

  # ---------- 3. Banco, empresa, dono e configuração ----------
  if ($Atualizar -and (Test-Path (Join-Path $api 'appsettings.Production.json'))) {
    Write-Host 'Atualização: configuração e banco mantidos.'
  }
  else {
    Write-Host 'Preparando o banco de dados...'
    $out = & $exe instalar --arquivo $Respostas 2>&1
    $out | ForEach-Object { Write-Host $_ }
    if (-not ($out -match 'RESULTADO=OK')) { throw (($out | Where-Object { "$_" -match 'ERRO' }) -join ' ') }
  }

  # ---------- 4. Configuração só para administradores, SYSTEM e o serviço ----------
  $settings = Join-Path $api 'appsettings.Production.json'
  $admins = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544').Translate([Security.Principal.NTAccount]).Value
  $system = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-18').Translate([Security.Principal.NTAccount]).Value
  & icacls.exe $settings /inheritance:r /grant:r "${admins}:F" "${system}:F" "${account}:R" /Q | Out-Null

  # ---------- 5. Firewall ----------
  Get-NetFirewallRule -Group 'AgendaEstetica' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
  if ($Firewall) {
    New-NetFirewallRule -DisplayName "Agenda da Estética (porta $port)" -Group 'AgendaEstetica' -Direction Inbound -Protocol TCP `
      -LocalPort $port -Action Allow -Profile Domain, Private | Out-Null
    Write-Host "Firewall: porta $port liberada nas redes privadas."
  }

  # ---------- 6. Liga e espera responder ----------
  Write-Host 'Ligando a API...'
  Start-Service $service
  $ok = $false
  for ($i = 0; $i -lt 90 -and -not $ok; $i++) {
    Start-Sleep -Seconds 2
    try { $r = Invoke-WebRequest "http://localhost:$port/health" -UseBasicParsing -TimeoutSec 5; $ok = $r.StatusCode -eq 200 } catch { }
    if ((Get-Service $service).Status -eq 'Stopped') { break }
  }
  if (-not $ok) {
    $tail = Get-ChildItem (Join-Path $data 'logs') -Filter 'api-*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
    $hint = if ($tail) { (Get-Content $tail.FullName -Tail 15) -join "`n" } else { 'Veja o Visualizador de Eventos (Aplicativo, origem AgendaEstetica).' }
    throw "A API não respondeu em http://localhost:$port/health.`n$hint"
  }
  Write-Host "API no ar: http://localhost:$port (monitor em /monitor)"
  Write-Host 'RESULTADO=OK'
}
catch {
  Write-Host "ERRO: $($_.Exception.Message)"
  Write-Host 'RESULTADO=ERRO'
  $exit = 1
  $message = $_.Exception.Message
}
finally {
  if (Test-Path $Respostas) { Remove-Item $Respostas -Force -ErrorAction SilentlyContinue }
  Stop-Transcript | Out-Null
  # O instalador espera por este arquivo: OK ou o erro.
  if ($Resultado) { Set-Content -Path $Resultado -Value $(if ($exit -eq 0) { 'OK' } else { 'ERRO: ' + ($message -replace '\s*\r?\n\s*', ' | ') }) -Encoding UTF8 }
}
exit $exit
