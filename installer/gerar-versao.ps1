<#
.SYNOPSIS
  Gera uma versão nova do instalador da Agenda da Estética, do começo ao fim.

.DESCRIPTION
  1. Confere as ferramentas (.NET, git, Inno Setup, Flutter/FVM) e se há mudanças não commitadas.
  2. Sobe o número da versão (correção 1.0.1, novidade 1.1.0, grande 2.0.0, ou mantém) no Api.csproj e no Tray.csproj.
  3. Compila os apps (web, Windows e APK) com essa versão, publica a API e o ícone da bandeja e gera o setup (build.ps1).
  4. Monta a pasta da versão em installer\out\AgendaEstetica-<versão>: setup, "Como usar.txt", NOVIDADES.txt (commits
     desde a última versão, da API e do app) e, se pedido, a mídia do SQL Server para instalar sem internet.
  5. Opcional: copia a pasta para a área de trabalho e marca a versão no git (commit da versão + tag instalador-v<versão>,
     só local; o push é com você).

  Sem parâmetros, pergunta tudo. Com parâmetros, roda direto (ex.: num agendamento ou CI).

.EXAMPLE
  .\gerar-versao.ps1
  .\gerar-versao.ps1 -Tipo correcao -Apps -Commit -NaoPerguntar
#>
param(
  [ValidateSet('', 'correcao', 'novidade', 'grande', 'mesma')]
  [string]$Tipo = '',
  # Compila os apps do Flutter (web, Windows, APK). Sem isto, usa os builds que já existem.
  [switch]$Apps,
  # Junta a mídia do SQL Server Express (~270 MB) para instalar sem internet.
  [switch]$Sql,
  # Copia a pasta da versão para a área de trabalho.
  [switch]$AreaDeTrabalho,
  # Commit da versão + tag local instalador-v<versão>.
  [switch]$Commit,
  [string]$App = (Join-Path $PSScriptRoot '..\..\agenda_estetica'),
  [switch]$NaoPerguntar
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$out = Join-Path $PSScriptRoot 'out'
$interactive = -not $NaoPerguntar
New-Item -ItemType Directory -Force $out | Out-Null

function Title([string]$t) { Write-Host ''; Write-Host "== $t ==" -ForegroundColor Cyan }
function Ok([string]$t) { Write-Host "  [ok] $t" -ForegroundColor Green }
function Warn([string]$t) { Write-Host "  [!] $t" -ForegroundColor Yellow }
function Ask([string]$question, [bool]$default) {
  if (-not $interactive) { return $default }
  $hint = if ($default) { '[S/n]' } else { '[s/N]' }
  $a = Read-Host "  $question $hint"
  if ([string]::IsNullOrWhiteSpace($a)) { return $default }
  return $a.Trim().ToLower().StartsWith('s')
}
function Fail([string]$t) { Write-Host "  [ERRO] $t" -ForegroundColor Red; throw $t }

Write-Host ''
Write-Host '  AGENDA DA ESTÉTICA - gerar nova versão do instalador' -ForegroundColor White
Write-Host "  Repositório da API: $root"

# ---------- 1. Ferramentas ----------
Title 'Conferindo as ferramentas'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { Fail '.NET SDK não encontrado (https://dotnet.microsoft.com/download).' }
$sdk = (& dotnet --version)
if ([int]($sdk.Split('.')[0]) -lt 10) { Fail ".NET SDK ${sdk}: precisa do 10 ou mais novo." }
Ok ".NET SDK $sdk"
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { Fail 'git não encontrado.' }
Ok 'git'
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
  Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
  Warn 'Inno Setup 6 não está instalado (é ele que monta o setup.exe; gratuito).'
  if ((Ask 'Instalar agora pelo winget?' $true) -and (Get-Command winget -ErrorAction SilentlyContinue)) {
    & winget install --id JRSoftware.InnoSetup -e --accept-package-agreements --accept-source-agreements
    $iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
  }
  if (-not $iscc) { Fail 'Instale o Inno Setup 6 (https://jrsoftware.org/isdl.php) e rode de novo.' }
}
Ok "Inno Setup ($iscc)"
$appRoot = if (Test-Path $App) { (Resolve-Path $App).Path } else { Fail "Repositório do app não encontrado em $App (use -App <pasta>)." }
Ok "App: $appRoot"

# ---------- 2. Mudanças não commitadas ----------
foreach ($repo in @($root, $appRoot)) {
  $dirty = & git -C $repo status --porcelain
  if ($dirty) {
    Warn "Há mudanças não commitadas em $(Split-Path $repo -Leaf) ($(@($dirty).Count) arquivo(s)): elas entram nesta versão."
    if ($interactive -and -not (Ask 'Continuar mesmo assim?' $true)) { Fail 'Cancelado.' }
  }
}

# ---------- 3. Versão ----------
Title 'Versão'
$csprojs = @((Join-Path $root 'src\Api\Api.csproj'), (Join-Path $root 'src\Tray\Tray.csproj'))
$current = ([regex]::Match((Get-Content $csprojs[0] -Raw), '<Version>([^<]+)</Version>')).Groups[1].Value
if (-not $current) { $current = '1.0.0' }
$v = [version]$current
$next = @{
  correcao = "$($v.Major).$($v.Minor).$($v.Build + 1)"
  novidade = "$($v.Major).$($v.Minor + 1).0"
  grande   = "$($v.Major + 1).0.0"
  mesma    = $current
}
if (-not $Tipo) {
  if ($interactive) {
    Write-Host "  Versão atual: $current"
    Write-Host "    1) Correção  -> $($next.correcao)   (consertos pequenos)"
    Write-Host "    2) Novidade  -> $($next.novidade)   (funcionalidade nova)"
    Write-Host "    3) Grande    -> $($next.grande)   (mudança grande)"
    Write-Host "    4) Manter    -> $current   (só gerar de novo)"
    $choice = Read-Host '  Escolha [1]'
    $Tipo = switch ($choice) { '2' { 'novidade' } '3' { 'grande' } '4' { 'mesma' } default { 'correcao' } }
  }
  else { $Tipo = 'correcao' }
}
$version = $next[$Tipo]
Ok "Nova versão: $version ($Tipo)"

if ($interactive) {
  if (-not $PSBoundParameters.ContainsKey('Apps')) { $Apps = Ask 'Compilar os apps de novo (web, Windows e celular)? Recomendado.' $true }
  if (-not $PSBoundParameters.ContainsKey('Sql')) { $Sql = Ask 'Juntar o SQL Server Express (~270 MB) para instalar sem internet?' $false }
  if (-not $PSBoundParameters.ContainsKey('AreaDeTrabalho')) { $AreaDeTrabalho = Ask 'Copiar a versão para a área de trabalho?' $true }
  if (-not $PSBoundParameters.ContainsKey('Commit')) { $Commit = Ask "Marcar a versão no git (commit + tag instalador-v$version, sem push)?" $true }
}

$log = Join-Path $out "gerar-versao-$version.log"
Start-Transcript -Path $log -Force | Out-Null
$started = Get-Date
try {
  foreach ($p in $csprojs) {
    $text = [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8)
    $new = [regex]::Replace($text, '<Version>[^<]+</Version>', "<Version>$version</Version>", 1)
    if ($new -ne $text) { [IO.File]::WriteAllText($p, $new, (New-Object Text.UTF8Encoding(([IO.File]::ReadAllBytes($p)[0] -eq 0xEF)))) }
  }
  Ok 'Versão gravada no Api.csproj e no Tray.csproj'

  # ---------- 4. Build ----------
  Title 'Gerando (pode levar alguns minutos)'
  $buildArgs = @{ Versao = $version; App = $appRoot; Iscc = $iscc }
  if ($Apps) { $buildArgs.CompilarApps = $true }
  & (Join-Path $PSScriptRoot 'build.ps1') @buildArgs
  $setup = Join-Path $out "AgendaEstetica-Setup-$version.exe"
  if (-not (Test-Path $setup)) { Fail 'O setup não foi gerado.' }

  # ---------- 5. Pasta da versão ----------
  Title 'Montando a pasta da versão'
  $pkg = Join-Path $out "AgendaEstetica-$version"
  if (Test-Path $pkg) { Remove-Item $pkg -Recurse -Force }
  New-Item -ItemType Directory -Force $pkg | Out-Null
  Copy-Item $setup, (Join-Path $PSScriptRoot 'Como usar.txt') $pkg

  # Última versão marcada (sem tag ainda = as últimas 30 mudanças).
  $lastTag = & git -C $root tag --list 'instalador-v*' --sort=-v:refname --merged HEAD | Select-Object -First 1
  $range = if ($lastTag) { "$lastTag..HEAD" } else { '-30' }
  $since = if ($lastTag) { & git -C $root log -1 --format=%cI $lastTag } else { $null }
  $apiLog = & git -C $root log $range --no-merges --pretty='  - %s'
  $appLog = if ($since) { & git -C $appRoot log --since=$since --no-merges --pretty='  - %s' } else { & git -C $appRoot log -30 --no-merges --pretty='  - %s' }
  $notes = @(
    "AGENDA DA ESTÉTICA $version - $(Get-Date -Format 'dd/MM/yyyy HH:mm')",
    $(if ($lastTag) { "Mudanças desde $($lastTag -replace 'instalador-v', 'a versão ')" } else { 'Últimas mudanças' }),
    '',
    'Servidor (API, banco, monitor, instalador):',
    $(if ($apiLog) { $apiLog } else { '  - (sem mudanças)' }),
    '',
    'App (computador, celular e navegador):',
    $(if ($appLog) { $appLog } else { '  - (sem mudanças)' }),
    '',
    'Para atualizar um computador que já tem a Agenda: rode o setup desta versão. Banco, configuração e usuários ficam.'
  )
  Set-Content (Join-Path $pkg 'NOVIDADES.txt') -Value $notes -Encoding UTF8
  Ok 'NOVIDADES.txt'

  if ($Sql) {
    $media = Join-Path $out 'SQLEXPR_x64_ENU.exe'
    if (-not (Test-Path $media)) {
      Write-Host '  Baixando o SQL Server 2022 Express da Microsoft (~270 MB, uma vez só)...'
      & curl.exe -sSL --fail --retry 3 -o $media 'https://download.microsoft.com/download/3/8/d/38de7036-2433-4207-8eae-06e247e17b25/SQLEXPR_x64_ENU.exe'
      if ($LASTEXITCODE -ne 0) { Remove-Item $media -ErrorAction SilentlyContinue; Fail 'Download do SQL Server falhou.' }
    }
    $sig = Get-AuthenticodeSignature $media
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { Fail 'A mídia do SQL Server não tem assinatura válida da Microsoft.' }
    Copy-Item $media $pkg
    Ok 'SQL Server Express junto (o setup usa sem baixar)'
  }

  $sizeMb = (Get-ChildItem $pkg -File | Measure-Object Length -Sum).Sum / 1MB
  Ok ("Pasta: {0} ({1:N0} MB)" -f $pkg, $sizeMb)

  if ($AreaDeTrabalho) {
    $desk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Agenda da Estetica\Versões'
    New-Item -ItemType Directory -Force $desk | Out-Null
    $target = Join-Path $desk "AgendaEstetica-$version"
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    Copy-Item $pkg $target -Recurse
    Ok "Copiada para $target"
  }

  # ---------- 6. Git ----------
  if ($Commit) {
    Title 'Marcando a versão no git'
    & git -C $root add -- 'src/Api/Api.csproj' 'src/Tray/Tray.csproj'
    $staged = & git -C $root diff --cached --name-only
    if ($staged) { & git -C $root commit -m "Instalador $version" | Out-Null; Ok "Commit 'Instalador $version'" }
    if (& git -C $root tag --list "instalador-v$version") { Warn "A tag instalador-v$version já existia: mantida." }
    else { & git -C $root tag -a "instalador-v$version" -m "Instalador $version"; Ok "Tag instalador-v$version" }
    Write-Host "  Para publicar: git -C `"$root`" push --follow-tags"
  }

  Title 'Pronto'
  Write-Host ("  Versão {0} gerada em {1:N0} min." -f $version, ((Get-Date) - $started).TotalMinutes) -ForegroundColor Green
  Write-Host "  Setup: $setup"
  Write-Host "  Log:   $log"
  if ($interactive) { Start-Process explorer.exe $pkg }
}
finally {
  Stop-Transcript | Out-Null
}
