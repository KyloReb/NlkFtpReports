@echo off
title NlkFtpReports - Network Mode
cd /d "%~dp0"

REM ── Kill old instance on port 5080 (if any) ──
for /f "tokens=5" %%a in ('netstat -ano ^| findstr ":5080" ^| findstr LISTENING') do (
    taskkill /F /PID %%a >nul 2>&1
)
timeout /t 2 /nobreak >nul

REM ── Start app in background (hidden, survives script exit) ──
set NLK_ARCHIVE_PASSWORD=nlk01
powershell -Command "Start-Process -WindowStyle Hidden -FilePath 'dotnet' -ArgumentList 'NlkFtpReports.dll --urls http://0.0.0.0:5080' -WorkingDirectory '%~dp0'"
timeout /t 3 /nobreak >nul

for /f "tokens=*" %%i in ('powershell -Command "Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.PrefixOrigin -eq 'Dhcp' } | Select-Object -First 1 -ExpandProperty IPAddress"') do set ip=%%i
echo ============================================
echo   NlkFTP Reports - Network Mode
echo ============================================
echo.
echo Your IP: %ip%
echo.
echo Access from this computer:  http://localhost:5080
echo Access from other devices:  http://%ip%:5080
echo Diagnostics: http://%ip%:5080/diagnostics
echo.
echo App is running in the background.
echo Close this window anytime - the server keeps running.
echo Run this script again to restart with the latest code.
echo ============================================
timeout /t 5 /nobreak >nul
