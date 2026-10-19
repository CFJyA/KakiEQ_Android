@echo off
:: Verificar privilegios de Administrador
net session >nul 2>&1
if %errorLevel% neq 0 (
    echo Solicitando permisos de Administrador...
    powershell -Command "Start-Process '%~0' -Verb RunAs"
    exit /b
)

echo ====================================================
echo  Limpiando bloqueos de servidores de Google...
echo ====================================================

powershell -Command "(Get-Content C:\Windows\System32\drivers\etc\hosts) | Where-Object { $_ -notmatch 'google' -and $_ -notmatch 'gvt1' } | Set-Content C:\Windows\System32\drivers\etc\hosts"
ipconfig /flushdns

echo.
echo ====================================================
echo  listo! Los servidores de Google han sido desbloqueados.
echo  Ahora ya puedes reintentar la descarga en Visual Studio.
echo ====================================================
pause
