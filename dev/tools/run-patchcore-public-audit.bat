@echo off
setlocal EnableExtensions
set "RUN_ID=%~1"
set "STD_MANIFEST=%~2"
set "DPI_MANIFEST=%~3"
set "HOST_EVIDENCE=%~4"
if not defined RUN_ID exit /b 2
if not "%RUN_ID:~0,6%"=="P0-05-" (
  echo Run id must start with P0-05-
  exit /b 2
)
for %%I in ("%~dp0..\..") do set "ROOT=%%~fI"
set "OUT=%ROOT%\dev\out\runs\%RUN_ID%\patchcore-public"
set "TOOLDIR=%OUT%\tool"
set "EXE=%TOOLDIR%\patchcore-public-audit.exe"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%TOOLDIR%" mkdir "%TOOLDIR%"
if not exist "%CSC%" (
  echo csc not found: %CSC%
  exit /b 1
)
pushd "%ROOT%"
"%CSC%" /nologo /warn:4 /codepage:65001 /out:"%EXE%" ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll ^
  /resource:data\public\released-divisions.json,public.released.divisions.json ^
  /resource:data\public\division-names.csv,public.division.names.csv ^
  /resource:data\public\division-en-names.csv,public.division.en.names.csv ^
  dev\core\WARNOPatchNotes.cs dev\core\PatchNotesTldr.cs dev\core\PatchDiffJson.cs dev\core\PatchDiffCache.cs dev\core\SnapshotIO.cs ^
  dev\tools\patchcore-public-audit.cs > "%TOOLDIR%\compile.log" 2>&1
set "COMPILE_RC=%ERRORLEVEL%"
if not "%COMPILE_RC%"=="0" (
  type "%TOOLDIR%\compile.log"
  popd
  exit /b %COMPILE_RC%
)
"%EXE%" "%ROOT%" "%OUT%" "%STD_MANIFEST%" "%DPI_MANIFEST%" "%HOST_EVIDENCE%"
set "RUN_RC=%ERRORLEVEL%"
echo patchcore-public compile_exit=0 run_exit=%RUN_RC% out=%OUT%
popd
exit /b %RUN_RC%
