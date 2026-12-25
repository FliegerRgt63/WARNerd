@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0run-w106b-verify.ps1" %*
exit /b %ERRORLEVEL%
