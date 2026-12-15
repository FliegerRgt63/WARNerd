@echo off
setlocal
cd /d "%~dp0..\.."
set TESTDIR=_audit\patch-regression
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%TESTDIR%\cache" mkdir "%TESTDIR%\cache"
if errorlevel 1 exit /b 1
copy /y WARNerd.exe "%TESTDIR%\WARNerd.exe" >nul
if errorlevel 1 exit /b 1
for %%F in (20261016_1.json 20261023_1.json _sources.json) do (
  copy /y "cache\%%F" "%TESTDIR%\cache\%%F" >nul
  if errorlevel 1 exit /b 1
)
"%CSC%" /nologo /target:exe /out:"%TESTDIR%\PatchVerify.exe" /r:WARNerd.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:dev\dependencies\WebView2-1.0.2535.41\Microsoft.Web.WebView2.Core.dll /r:dev\dependencies\WebView2-1.0.2535.41\Microsoft.Web.WebView2.WinForms.dll dev\tools\PatchVerify.cs
if errorlevel 1 exit /b 1
"%TESTDIR%\PatchVerify.exe"
exit /b %ERRORLEVEL%
