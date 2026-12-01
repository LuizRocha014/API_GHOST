<#
.SYNOPSIS
  Instala o SQL Server Express sem interação (usado pelo instalador da Agenda da Estética).

.DESCRIPTION
  - Se a instância já existe, só confere se o serviço está ligado.
  - Mídia: o SQLEXPR_x64_*.exe ao lado do instalador (instalação sem internet) ou o download oficial da Microsoft
    (~270 MB), sempre conferindo a assinatura digital da Microsoft.
  - Autenticação do Windows; administradores da máquina são administradores do SQL Server. TCP ligado e SQL Browser
    automático (para conectar por .\INSTANCIA ou pela rede).
  - Cada passo sai com horário no log (instalacao-sql.log). O setup da Microsoft roda com /INDICATEPROGRESS, que
    escreve o andamento detalhado em instalacao-sql-detalhe.log; o instalador mostra os dois ao vivo na tela.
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
$folder = Split-Path $Log
New-Item -ItemType Directory -Force $folder | Out-Null
$detail = Join-Path $folder 'instalacao-sql-detalhe.log'
$t0 = Get-Date

# Grava direto no arquivo (sem Start-Transcript, que segura o arquivo): a tela do instalador lê enquanto escreve.
function Say([string]$text) {
  $line = '[{0:HH:mm:ss}] {1}' -f (Get-Date), $text
  Write-Host $line
  $fs = [IO.File]::Open($Log, 'Append', 'Write', 'ReadWrite')
  $w = New-Object IO.StreamWriter($fs, (New-Object Text.UTF8Encoding $true))
  $w.WriteLine($line); $w.Dispose()
}

$exit = 0
$message = ''
$trust = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\WinTrust\Trust Providers\Software Publishing'
$oldTrust = $null
$trustChanged = $false
try {
  Say "Instalação do SQL Server Express ($Instance). Windows: $([Environment]::OSVersion.VersionString)."
  $serviceName = if ($Instance -eq 'MSSQLSERVER') { 'MSSQLSERVER' } else { "MSSQL`$$Instance" }
  if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    Say "SQL Server ($Instance) já instalado neste computador: só confiro se está ligado."
  }
  else {
    $work = Join-Path $env:ProgramData 'AgendaEstetica\sqlexpress'
    New-Item -ItemType Directory -Force $work | Out-Null
    $free = [math]::Round((Get-PSDrive ($env:SystemDrive.TrimEnd(':'))).Free / 1GB, 1)
    Say "Espaço livre no disco ${env:SystemDrive}: $free GB."
    if ($free -lt 3) { throw "Pouco espaço no disco $($env:SystemDrive) ($free GB). O SQL Server precisa de uns 3 GB livres." }

    $media = $null
    if ($Midia -and (Test-Path $Midia)) { $media = Get-Item $Midia }
    if (-not $media) { $media = Get-ChildItem $work -Filter 'SQLEXPR*_x64_*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 }
    if (-not $media) {
      $url = 'https://download.microsoft.com/download/3/8/d/38de7036-2433-4207-8eae-06e247e17b25/SQLEXPR_x64_ENU.exe'
      $target = Join-Path $work 'SQLEXPR_x64_ENU.exe'
      Say 'Baixando o SQL Server 2022 Express da Microsoft (~270 MB)...'
      [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
      $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
      if ($curl) { & curl.exe -sSL --fail --retry 3 -o $target $url; if ($LASTEXITCODE -ne 0) { throw "Download falhou (curl $LASTEXITCODE). Sem internet: coloque o SQLEXPR_x64_ENU.exe ao lado do instalador." } }
      else { Invoke-WebRequest -Uri $url -OutFile $target -UseBasicParsing }
      $media = Get-Item $target
      Say ('Download concluído: {0:N0} MB.' -f ($media.Length / 1MB))
    }
    else { Say "Mídia encontrada: $($media.FullName)." }

    Say 'Conferindo a assinatura digital da Microsoft...'
    $sig = Get-AuthenticodeSignature $media.FullName
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
      throw "Assinatura digital inválida em $($media.FullName) ($($sig.Status))."
    }
    Say "Assinatura ok (versão $($media.VersionInfo.ProductVersion))."

    # Sem internet, o Windows tenta consultar na rede a revogação do certificado de cada arquivo assinado e espera
    # cada tentativa esgotar o tempo: o setup do SQL Server passa de 40 minutos. Durante a instalação, desliga essa
    # consulta (só para este usuário) e devolve o valor original no fim.
    $online = $false
    try { $online = (New-Object Net.Sockets.TcpClient).ConnectAsync('crl.microsoft.com', 80).Wait(4000) } catch { $online = $false }
    if (-not $online) {
      Say 'Sem internet: desligando a consulta de revogação de certificados durante a instalação (fica mais rápido).'
      $oldTrust = (Get-ItemProperty -Path $trust -Name State -ErrorAction SilentlyContinue).State
      New-Item -Path $trust -Force | Out-Null
      Set-ItemProperty -Path $trust -Name State -Value 0x23e00 -Type DWord
      $trustChanged = $true
    }
    else { Say 'Com internet.' }

    $setupDir = Join-Path $work 'setup'
    if (-not (Test-Path (Join-Path $setupDir 'setup.exe'))) {
      Say 'Extraindo a mídia (1 a 3 minutos)...'
      $t = Get-Date
      $p = Start-Process $media.FullName -ArgumentList '/q', "/x:`"$setupDir`"" -Wait -PassThru -WindowStyle Hidden
      if ($p.ExitCode -ne 0) { throw "A extração falhou (código $($p.ExitCode))." }
      Say ('Extraído em {0:N1} min.' -f ((Get-Date) - $t).TotalMinutes)
    }

    # "Administradores" muda de nome conforme o idioma do Windows: pelo SID.
    $admins = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544').Translate([Security.Principal.NTAccount]).Value
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $setupArgs = @(
      '/Q', '/INDICATEPROGRESS', '/ACTION=Install', '/IACCEPTSQLSERVERLICENSETERMS', '/FEATURES=SQLEngine',
      "/INSTANCENAME=$Instance", "/SQLSYSADMINACCOUNTS=`"$admins`" `"$me`"", '/SQLSVCSTARTUPTYPE=Automatic',
      '/TCPENABLED=1', '/NPENABLED=0', '/BROWSERSVCSTARTUPTYPE=Automatic', '/UPDATEENABLED=0', '/SUPPRESSPRIVACYSTATEMENTNOTICE'
    )
    Say 'Instalando o SQL Server (o andamento detalhado da Microsoft aparece abaixo)...'
    $t = Get-Date
    Remove-Item $detail, "$detail.err" -ErrorAction SilentlyContinue
    $p = Start-Process (Join-Path $setupDir 'setup.exe') -ArgumentList $setupArgs -Wait -PassThru -NoNewWindow `
      -RedirectStandardOutput $detail -RedirectStandardError "$detail.err"
    $mins = ((Get-Date) - $t).TotalMinutes
    Say ('Setup do SQL Server terminou com código {0} em {1:N1} min.' -f $p.ExitCode, $mins)
    if ($p.ExitCode -ne 0 -and $p.ExitCode -ne 3010) {
      $summary = Get-ChildItem "$env:ProgramFiles\Microsoft SQL Server\*\Setup Bootstrap\Log\Summary.txt" -ErrorAction SilentlyContinue | Select-Object -First 1
      $why = if ($summary) { (Get-Content $summary.FullName | Select-String -Pattern 'Exit message|Exit facility|Exit error code' | ForEach-Object { $_.Line.Trim() }) -join ' | ' } else { '' }
      throw "A instalação do SQL Server falhou (código $($p.ExitCode)). $why Log: $env:ProgramFiles\Microsoft SQL Server\160\Setup Bootstrap\Log"
    }
    if ($p.ExitCode -eq 3010) { Say 'Instalado; o Windows pede reinicialização para concluir algumas partes (pode reiniciar depois).' }
  }

  Say 'Ligando o SQL Server e o SQL Browser...'
  $svc = Get-Service -Name $serviceName
  if ($svc.StartType -eq 'Disabled') { Set-Service -Name $serviceName -StartupType Automatic }
  if ($svc.Status -ne 'Running') { Start-Service -Name $serviceName; (Get-Service $serviceName).WaitForStatus('Running', '00:01:00') }
  Set-Service -Name 'SQLBrowser' -StartupType Automatic -ErrorAction SilentlyContinue
  Start-Service -Name 'SQLBrowser' -ErrorAction SilentlyContinue
  Say ('SQL Server pronto. Tempo total: {0:N1} min.' -f ((Get-Date) - $t0).TotalMinutes)
  Write-Host 'RESULTADO=OK'
}
catch {
  $exit = 1
  $message = $_.Exception.Message
  Say "ERRO: $message"
  Write-Host 'RESULTADO=ERRO'
}
finally {
  if ($trustChanged) {
    if ($null -ne $oldTrust) { Set-ItemProperty -Path $trust -Name State -Value $oldTrust -Type DWord }
    else { Remove-ItemProperty -Path $trust -Name State -ErrorAction SilentlyContinue }
  }
  # O instalador espera por este arquivo: OK ou o erro.
  if ($Resultado) { Set-Content -Path $Resultado -Value $(if ($exit -eq 0) { 'OK' } else { 'ERRO: ' + ($message -replace '\s*\r?\n\s*', ' | ') }) -Encoding UTF8 }
}
exit $exit
