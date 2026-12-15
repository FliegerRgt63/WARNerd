@echo off
setlocal
cd /d "%~dp0..\.."
set TESTDIR=_audit\deck-fixes-regression
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%TESTDIR%" mkdir "%TESTDIR%"
copy /y WARNerd.exe "%TESTDIR%\WARNerd.exe" >nul
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /out:"%TESTDIR%\DeckFixVerify.exe" /r:WARNerd.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll dev\tools\DeckFixVerify.cs
if errorlevel 1 exit /b 1
"%TESTDIR%\DeckFixVerify.exe"
exit /b %ERRORLEVEL%
