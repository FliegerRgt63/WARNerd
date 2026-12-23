@echo off
setlocal EnableExtensions
cd /d "%~dp0..\..\.."
if errorlevel 1 exit /b 9
powershell -NoProfile -ExecutionPolicy Bypass -File "dev\tools\public-export\run-public-export-verify.ps1"
set "RC=%ERRORLEVEL%"
exit /b %RC%
