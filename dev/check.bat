@echo off
setlocal
cd /d "%~dp0.."
echo [1/10] source binding
WARNerd.exe /sourcetest
if errorlevel 1 goto fail
echo [2/10] version switch
WARNerd.exe /switchtest
if errorlevel 1 goto fail
echo [3/10] deck codec
WARNerd.exe /deckcode
if errorlevel 1 goto fail
echo [4/10] deck import
WARNerd.exe /deckimport
if errorlevel 1 goto fail
echo [5/10] deck store
WARNerd.exe /deckio
if errorlevel 1 goto fail
echo [6/10] core compare
WARNerd.exe /corecheck
if errorlevel 1 goto fail
echo [7/10] unit list audit
WARNerd.exe /unitaudit
if errorlevel 1 goto fail
echo [8/10] compare audit
WARNerd.exe /compareaudit
if errorlevel 1 goto fail
echo [9/10] deck audit
WARNerd.exe /deckaudit
if errorlevel 1 goto fail
echo [10/10] snapshot delete audit
WARNerd.exe /snapshotdeleteaudit
if errorlevel 1 goto fail
echo CHECK OK
exit /b 0

:fail
echo CHECK FAILED
exit /b 1
