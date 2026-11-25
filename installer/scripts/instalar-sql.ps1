<#
.SYNOPSIS
  Instala o SQL Server Express sem interação (usado pelo instalador da Agenda da Estética).

.DESCRIPTION
  - Se a instância já existe, só confere se o serviço está ligado.
  - Mídia: o SQLEXPR_x64_*.exe ao lado do instalador (instalação sem internet) ou o download oficial da Microsoft
    (~270 MB), sempre conferindo a assinatura digital da Microsoft.
  - Autenticação do Windows; administradores da máquina são administradores do SQL Server. TCP ligado e SQL Browser
    automático (para conectar por .\INSTANCIA ou pela rede).
  Termina com RESULTADO=OK ou RESULTADO=ERRO (e código de saída 0/1).
#>
param(
  [string]$Instance = 'SQLEXPRESS',
  [string]$Midia = '',
  [string]$Resultado = '',
  [string]$Log = "$env:ProgramData\AgendaEstetica\instalacao-sql.log"
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
New-Item -ItemType Directory -Force (Split-Path $Log) | Out-Null
Start-Transcript -Path $Log -Append | Out-Null
$exit = 0
$message = ''
try {
  $serviceName = if ($Instance -eq 'MSSQLSERVER') { 'MSSQLSERVER' } else { "MSSQL`$$Instance" }
  if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    Write-Host "SQL Server ($Instance) já instalado."
  }
  else {
    $work = Join-Path $env:ProgramData 'AgendaEstetica\sqlexpress'
    New-Item -ItemType Directory -Force $work | Out-Null
    $media = $null
    if ($Midia -and (Test-Path $Midia)) { $media = Get-Item $Midia }
    if (-not $media) { $media = Get-ChildItem $work -Filter 'SQLEXPR*_x64_*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 }
    if (-not $media) {
      $url = 'https://download.microsoft.com/download/3/8/d/38de7036-2433-4207-8eae-06e247e17b25/SQLEXPR_x64_ENU.exe'
      $target = Join-Path $work 'SQLEXPR_x64_ENU.exe'
      Write-Host 'Baixando o SQL Server 2022 Express da Microsoft (~270 MB)...'
      [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
      $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
      if ($curl) { & curl.exe -sSL --fail --retry 3 -o $target $url; if ($LASTEXITCODE -ne 0) { throw "Download falhou (curl $LASTEXITCODE)." } }
      else { Invoke-WebRequest -Uri $url -OutFile $target -UseBasicParsing }
      $media = Get-Item $target
    }
    $sig = Get-AuthenticodeSignature $media.FullName
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
      throw "Assinatura digital inválida em $($media.FullName) ($($sig.Status))."
    }
    Write-Host "Mídia: $($media.FullName) ($($media.VersionInfo.ProductVersion))"

    $setupDir = Join-Path $work 'setup'
    if (-not (Test-Path (Join-Path $setupDir 'setup.exe'))) {
      Write-Host 'Extraindo...'
      $p = Start-Process $media.FullName -ArgumentList '/q', "/x:`"$setupDir`"" -Wait -PassThru
      if ($p.ExitCode -ne 0) { throw "A extração falhou (código $($p.ExitCode))." }
    }

    # "Administradores" muda de nome conforme o idioma do Windows: pelo SID.
    $admins = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544').Translate([Security.Principal.NTAccount]).Value
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    Write-Host "Instalando a instância $Instance (alguns minutos)..."
    $setupArgs = @(
      '/Q', '/ACTION=Install', '/IACCEPTSQLSERVERLICENSETERMS', '/FEATURES=SQLEngine', "/INSTANCENAME=$Instance",
      "/SQLSYSADMINACCOUNTS=`"$admins`" `"$me`"", '/SQLSVCSTARTUPTYPE=Automatic', '/TCPENABLED=1', '/NPENABLED=0',
      '/BROWSERSVCSTARTUPTYPE=Automatic', '/UPDATEENABLED=0'
    )
    $p = Start-Process (Join-Path $setupDir 'setup.exe') -ArgumentList $setupArgs -Wait -PassThru
    if ($p.ExitCode -ne 0 -and $p.ExitCode -ne 3010) {
      throw "A instalação do SQL Server falhou (código $($p.ExitCode)). Log: C:\Program Files\Microsoft SQL Server\160\Setup Bootstrap\Log"
    }
    if ($p.ExitCode -eq 3010) { Write-Warning 'Instalado; o Windows pede reinicialização para concluir algumas partes.' }
  }

  $svc = Get-Service -Name $serviceName
  if ($svc.StartType -eq 'Disabled') { Set-Service -Name $serviceName -StartupType Automatic }
  if ($svc.Status -ne 'Running') { Start-Service -Name $serviceName; (Get-Service $serviceName).WaitForStatus('Running', '00:01:00') }
  Set-Service -Name 'SQLBrowser' -StartupType Automatic -ErrorAction SilentlyContinue
  Start-Service -Name 'SQLBrowser' -ErrorAction SilentlyContinue
  Write-Host 'RESULTADO=OK'
}
catch {
  Write-Host "ERRO: $($_.Exception.Message)"
  Write-Host 'RESULTADO=ERRO'
  $exit = 1
  $message = $_.Exception.Message
}
finally {
  Stop-Transcript | Out-Null
  # O instalador espera por este arquivo: OK ou o erro.
  if ($Resultado) { Set-Content -Path $Resultado -Value $(if ($exit -eq 0) { 'OK' } else { 'ERRO: ' + ($message -replace '\s*\r?\n\s*', ' | ') }) -Encoding UTF8 }
}
exit $exit
