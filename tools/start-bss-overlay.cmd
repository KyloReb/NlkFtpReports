@echo off
rem Launch the always-on-top BSS compare overlay (STA required for clipboard).
start "" powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0bss-compare-overlay.ps1" %*
