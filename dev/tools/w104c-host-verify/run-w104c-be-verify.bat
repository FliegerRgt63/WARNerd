@echo off
setlocal
set "PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PS%" (
  echo W104C_BE_VERIFY=FAIL Windows PowerShell 5.1 not found
  exit /b 1
)
"%PS%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0verify-w104c-be.ps1" %*
set "RC=%ERRORLEVEL%"
echo W104C_BE_VERIFY_EXIT=%RC%
exit /b %RC%
