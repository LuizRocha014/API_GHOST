@echo off
setlocal
title Agenda da Estetica - API
cd /d "%~dp0"

rem Sobe a API da Agenda da Estetica na porta 5000, aberta para a rede (celular e cameras), e abre o navegador
rem quando ela responder. Uso: subir-api.bat            (abre o navegador)
rem                          subir-api.bat /sem-navegador

echo.
echo  ==============================================
echo    Agenda da Estetica - subindo a API
echo  ==============================================
echo.

where dotnet >nul 2>nul
if errorlevel 1 (
  echo  [ERRO] O .NET SDK nao esta instalado. Baixe em https://dotnet.microsoft.com/download
  pause
  exit /b 1
)

rem Ja esta rodando?
netstat -ano | findstr /r /c:":5000 .*LISTENING" >nul
if not errorlevel 1 (
  echo  A API ja esta rodando na porta 5000.
  if /i not "%~1"=="/sem-navegador" start "" http://localhost:5000
  timeout /t 5 >nul
  exit /b 0
)

rem Banco: SQL Server Express precisa estar ligado.
sc query "MSSQL$SQLEXPRESS" | findstr /c:"RUNNING" >nul
if errorlevel 1 (
  echo  O SQL Server Express esta parado. Tentando ligar...
  net start "MSSQL$SQLEXPRESS" >nul 2>nul
  sc query "MSSQL$SQLEXPRESS" | findstr /c:"RUNNING" >nul
  if errorlevel 1 (
    echo  [ERRO] Nao consegui ligar o SQL Server. Abra este arquivo como administrador
    echo         ou ligue o servico "SQL Server (SQLEXPRESS)" em services.msc.
    pause
    exit /b 1
  )
)

rem App web servido pela propria API (se o build web existir).
set "WEB=%~dp0..\agenda_estetica\app\build\web"
if exist "%WEB%\index.html" (
  set "Web__Path=%WEB%"
) else (
  echo  Aviso: build web do app nao encontrado; so a API vai subir.
)
set "Agenda__RelogioDemo="

echo  Enderecos para entrar no app:
echo    Neste computador:  http://localhost:5000
for /f "usebackq delims=" %%i in (`powershell -NoProfile -Command "Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' -and $_.PrefixOrigin -ne 'WellKnown' } | ForEach-Object { $_.IPAddress }"`) do echo    Pela rede (celular): http://%%i:5000
echo.
echo  Para parar a API, feche esta janela ou aperte Ctrl+C.
echo.

if /i not "%~1"=="/sem-navegador" (
  start "" /b powershell -NoProfile -WindowStyle Hidden -Command "for($i=0;$i -lt 180;$i++){try{Invoke-WebRequest http://localhost:5000/health -UseBasicParsing -TimeoutSec 2 | Out-Null; Start-Process 'http://localhost:5000'; break}catch{Start-Sleep 1}}"
)

dotnet run --project src\Api --launch-profile rede
echo.
echo  A API parou.
pause
