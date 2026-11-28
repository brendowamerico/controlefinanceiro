@echo off
rem Gera o instalador com dois cliques. A politica de scripts do Windows (AllSigned) bloqueia o .ps1 aberto direto;
rem aqui ele roda com permissao so para esta execucao, sem mudar a configuracao do computador.
chcp 65001 > nul
cd /d "%~dp0.."
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0gerar-instalador.ps1" %*
echo.
if errorlevel 1 (echo Houve um erro: veja a mensagem acima.) else (echo Concluido.)
pause