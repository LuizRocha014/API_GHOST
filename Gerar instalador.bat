@echo off
rem Gera uma versao nova do instalador da Agenda da Estetica (pergunta o tipo de versao e o resto).
rem Resultado: installer\out\AgendaEstetica-<versao>\ (setup, Como usar, NOVIDADES).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\gerar-versao.ps1" %*
echo.
pause
