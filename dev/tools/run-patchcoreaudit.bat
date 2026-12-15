@echo off
setlocal
cd /d "%~dp0..\.."
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc not found: %CSC%
  exit /b 1
)
if not exist "dev\out" mkdir "dev\out"
"%CSC%" -nologo -target:exe -codepage:65001 -warn:4 -out:"dev\out\patchcoreaudit.exe" ^
  -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll -r:System.Web.Extensions.dll ^
  dev\core\WARNOPatchNotes.cs dev\core\PatchNotesTldr.cs dev\core\PatchDiffJson.cs dev\core\PatchDiffCache.cs dev\core\SnapshotIO.cs ^
  dev\tools\patchcoreaudit.cs
set BUILD_RC=%ERRORLEVEL%
if not "%BUILD_RC%"=="0" (
  echo compile exit=%BUILD_RC%
  exit /b %BUILD_RC%
)
"dev\out\patchcoreaudit.exe"
set RUN_RC=%ERRORLEVEL%
echo compile exit=0 run exit=%RUN_RC%
exit /b %RUN_RC%
