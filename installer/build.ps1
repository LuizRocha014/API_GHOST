<#
.SYNOPSIS
  Gera o instalador da Agenda da Estética (installer\out\AgendaEstetica-Setup-<versão>.exe).

.DESCRIPTION
  1. Publica a API (win-x64, com o .NET dentro: o computador da estética não precisa instalar nada).
  2. Publica o ícone da bandeja (um .exe só).
  3. Copia o app web (servido pela API), o app do Windows e o APK do repositório do app (agenda_estetica).
     Com -CompilarApps gera esses builds antes (Flutter).
  4. Desenha o ícone (agenda.ico) e chama o Inno Setup (ISCC).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File installer\build.ps1
  powershell -ExecutionPolicy Bypass -File installer\build.ps1 -CompilarApps -Versao 1.0.1
#>
param(
  [string]$Versao = '',
  [string]$App = (Join-Path $PSScriptRoot '..\..\agenda_estetica'),
  [switch]$CompilarApps,
  [string]$Iscc = ''
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$out = Join-Path $PSScriptRoot 'out'
$stage = Join-Path $out 'stage'
if (-not $Versao) { $Versao = ([xml](Get-Content (Join-Path $root 'src\Api\Api.csproj'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
Write-Host "Agenda da Estética $Versao" -ForegroundColor Cyan

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

# ---------- 1. API ----------
Write-Host '> Publicando a API...'
& dotnet publish (Join-Path $root 'src\Api\Api.csproj') -c Release -r win-x64 --self-contained true -o (Join-Path $stage 'api') `
  -p:Version=$Versao -p:DebugType=none -p:GenerateDocumentationFile=false -nologo -v:q
if ($LASTEXITCODE -ne 0) { throw 'A publicação da API falhou.' }
Remove-Item (Join-Path $stage 'api\appsettings.Development.json') -ErrorAction SilentlyContinue

# ---------- 2. Bandeja ----------
Write-Host '> Publicando o ícone da bandeja...'
& dotnet publish (Join-Path $root 'src\Tray\Tray.csproj') -c Release -r win-x64 --self-contained true -o (Join-Path $stage 'bandeja') `
  -p:Version=$Versao -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=none -nologo -v:q
if ($LASTEXITCODE -ne 0) { throw 'A publicação do ícone da bandeja falhou.' }

# ---------- 3. Apps (Flutter) ----------
$appDir = Join-Path (Resolve-Path $App) 'app'
if ($CompilarApps) {
  Push-Location $appDir
  try {
    # O Gradle quebra com o TEMP curto do Windows (8.3): usa uma pasta de nome longo.
    $tmp = 'C:\DEV\cache\tmp'; New-Item -ItemType Directory -Force $tmp | Out-Null
    $env:TEMP = $tmp; $env:TMP = $tmp; $env:JAVA_TOOL_OPTIONS = "-Djdk.net.unixdomain.tmpdir=$tmp -Djava.io.tmpdir=$tmp"
    foreach ($target in 'web', 'windows', 'apk') {
      Write-Host "> Flutter build $target..."
      # O app sai com a mesma versão do instalador (1.2.3 -> número 10203 no Android).
      $parts = ($Versao -split '\.') + @('0', '0', '0')
      $number = [int]$parts[0] * 10000 + [int]$parts[1] * 100 + [int]$parts[2]
      & fvm flutter build $target --release --build-name=$Versao --build-number=$number
      if ($LASTEXITCODE -ne 0) { throw "flutter build $target falhou." }
    }
  }
  finally { Pop-Location }
}
$web = Join-Path $appDir 'build\web'
$win = Join-Path $appDir 'build\windows\x64\runner\Release'
$apk = Join-Path $appDir 'build\app\outputs\flutter-apk\app-release.apk'
if (-not (Test-Path (Join-Path $web 'index.html'))) { throw "Build web não encontrado em $web (use -CompilarApps)." }
Copy-Item $web (Join-Path $stage 'api\web') -Recurse
New-Item -ItemType Directory -Force (Join-Path $stage 'app'), (Join-Path $stage 'celular') | Out-Null
if (Test-Path (Join-Path $win 'agenda_estetica.exe')) { Copy-Item "$win\*" (Join-Path $stage 'app') -Recurse }
else { Write-Warning 'App do Windows não encontrado: o componente sai vazio.' }
if (Test-Path $apk) { Copy-Item $apk (Join-Path $stage 'celular\AgendaEstetica.apk') }
else { Write-Warning 'APK não encontrado: o componente sai vazio.' }
Set-Content (Join-Path $stage 'celular\Como instalar no celular.txt') -Encoding UTF8 -Value @'
Como instalar o app no celular Android
1. Copie o AgendaEstetica.apk para o celular (cabo USB, WhatsApp para você mesmo, Google Drive...).
2. Abra o arquivo no celular. Se o Android perguntar, permita "instalar apps desta fonte".
3. Abra o app e, no campo Servidor, use o endereço deste computador na rede com a porta da agenda
   (ex.: http://192.168.0.10:5000). O ícone perto do relógio mostra o endereço: botão direito > Endereços para o celular.
4. O celular precisa estar no mesmo Wi-Fi deste computador.
'@

# ---------- 4. Ícone ----------
Write-Host '> Desenhando o ícone...'
Add-Type -AssemblyName System.Drawing
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) {
  $bmp = New-Object Drawing.Bitmap $s, $s
  $g = [Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
  $r = [Math]::Max(2, [int]($s * 0.22)); $d = 2 * $r; $w = $s - 1
  $path = New-Object Drawing.Drawing2D.GraphicsPath
  $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($w - $d, 0, $d, $d, 270, 90)
  $path.AddArc($w - $d, $w - $d, $d, $d, 0, 90); $path.AddArc(0, $w - $d, $d, $d, 90, 90); $path.CloseFigure()
  $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(240, 138, 60))), $path)
  $font = New-Object Drawing.Font 'Segoe UI', ([single]($s * 0.56)), ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)
  $sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
  $g.DrawString('A', $font, (New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(22, 22, 22))), (New-Object Drawing.RectangleF 0, ([single]($s * 0.03)), $s, $s), $sf)
  $g.Dispose()
  $ms = New-Object IO.MemoryStream; $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  , $ms.ToArray()
}
$ico = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter $ico
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
  $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
  $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
  $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
[IO.File]::WriteAllBytes((Join-Path $stage 'agenda.ico'), $ico.ToArray())

# ---------- 5. Inno Setup ----------
if (-not $Iscc) {
  $Iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc) { throw 'Inno Setup 6 não encontrado (winget install JRSoftware.InnoSetup).' }
Write-Host '> Gerando o instalador...'
& $Iscc /Q "/DAppVersion=$Versao" "/DStage=$stage" (Join-Path $PSScriptRoot 'AgendaEstetica.iss')
if ($LASTEXITCODE -ne 0) { throw 'O Inno Setup falhou.' }
$setup = Get-Item (Join-Path $out "AgendaEstetica-Setup-$Versao.exe")
Write-Host ("Pronto: {0} ({1:N1} MB)" -f $setup.FullName, ($setup.Length / 1MB)) -ForegroundColor Green
