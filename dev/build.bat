@echo off
setlocal
cd /d "%~dp0.."
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc not found: %CSC%
  exit /b 1
)

if not exist "dev\src\EndfieldTheme.cs" (
  echo missing dependency: dev\src\EndfieldTheme.cs
  exit /b 1
)
for %%F in (infantry tank plane helicopter towed_artillery self_propelled_artillery rocket_artillery truck building apc) do (
  if not exist "assets\unit-thumbnails\%%F.png" (
    echo missing dependency: assets\unit-thumbnails\%%F.png
    exit /b 1
  )
)
for %%F in (tunguska-left-reference ks19-left-reference) do (
  if not exist "assets\unit-thumbnails\%%F.png" (
    echo missing dependency: assets\unit-thumbnails\%%F.png
    exit /b 1
  )
)
for %%F in (cmd reco1 reco2 reco3) do (
  if not exist "assets\role-icons\%%F.png" (
    echo missing dependency: assets\role-icons\%%F.png
    exit /b 1
  )
)
for %%F in (assets\fonts\warnerd-fonts.css assets\fonts\space-grotesk-latin-700-normal.woff2 assets\fonts\plex-sc\IBMPlexSansSC-Regular-000.woff2) do (
  if not exist "%%F" (
    echo missing dependency: %%F
    exit /b 1
  )
)
for %%F in (dev\deck-handoff\deck-builder-view.html) do (
  if not exist "%%F" (
    echo missing dependency: %%F
    exit /b 1
  )
)
for %%F in (assets\fonts\ttf\IBMPlexSansSC-Regular.ttf assets\fonts\ttf\SpaceGrotesk-Bold.ttf) do (
  if not exist "%%F" (
    echo missing dependency: %%F
    exit /b 1
  )
)
for %%F in (Microsoft.Web.WebView2.Core.dll Microsoft.Web.WebView2.WinForms.dll WebView2Loader-x64.dll WebView2Loader-x86.dll) do (
  if not exist "dev\dependencies\WebView2-1.0.2535.41\%%F" (
    echo missing dependency: dev\dependencies\WebView2-1.0.2535.41\%%F
    exit /b 1
  )
)

"%CSC%" /nologo /warn:4 /target:winexe /codepage:65001 /out:"WARNerd.exe" ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll ^
  /r:dev\dependencies\WebView2-1.0.2535.41\Microsoft.Web.WebView2.Core.dll /r:dev\dependencies\WebView2-1.0.2535.41\Microsoft.Web.WebView2.WinForms.dll ^
  /resource:dev\dependencies\WebView2-1.0.2535.41\Microsoft.Web.WebView2.Core.dll,WebView2.Core.dll ^
  /resource:dev\dependencies\WebView2-1.0.2535.41\Microsoft.Web.WebView2.WinForms.dll,WebView2.WinForms.dll ^
  /resource:dev\dependencies\WebView2-1.0.2535.41\WebView2Loader-x64.dll,WebView2.Loader.x64.dll ^
  /resource:dev\dependencies\WebView2-1.0.2535.41\WebView2Loader-x86.dll,WebView2.Loader.x86.dll ^
  /resource:data\public\released-divisions.json,public.released.divisions.json ^
  /resource:data\public\division-names.csv,public.division.names.csv ^
  /resource:data\public\division-en-names.csv,public.division.en.names.csv ^
  /resource:assets\unit-thumbnails\infantry.png,thumbnail.infantry.png ^
  /resource:assets\unit-thumbnails\tank.png,thumbnail.tank.png ^
  /resource:assets\splash-logo.png,splash.logo.png ^
  /resource:assets\unit-thumbnails\plane.png,thumbnail.plane.png ^
  /resource:assets\unit-thumbnails\helicopter.png,thumbnail.helicopter.png ^
  /resource:assets\unit-thumbnails\towed_artillery.png,thumbnail.towed_artillery.png ^
  /resource:assets\unit-thumbnails\self_propelled_artillery.png,thumbnail.self_propelled_artillery.png ^
  /resource:assets\unit-thumbnails\rocket_artillery.png,thumbnail.rocket_artillery.png ^
  /resource:assets\unit-thumbnails\truck.png,thumbnail.truck.png ^
  /resource:assets\unit-thumbnails\building.png,thumbnail.building.png ^
  /resource:assets\unit-thumbnails\apc.png,thumbnail.apc.png ^
  /resource:assets\unit-thumbnails\tunguska-left-reference.png,thumbnail.air_defense_mobile.png ^
  /resource:assets\unit-thumbnails\ks19-left-reference.png,thumbnail.air_defense_towed.png ^
  /resource:dev\unit-detail-handoff\unit-detail-view.html,unit.detail.view.html ^
  /resource:dev\compare-handoff\unit-compare-view.html,unit.compare.view.html ^
  /resource:dev\patch-notes-handoff\studio.html,patch.studio.html ^
  /resource:dev\deck-handoff\deck-builder-view.html,deck.builder.view.html ^
  dev\src\Program.cs dev\src\StartupSplash.cs dev\src\Ui.cs dev\src\UnitRoleClassifier.cs dev\src\HomePage.cs dev\src\HomeBackground.cs dev\src\VersionPage.cs dev\src\SectionPages.cs ^
  dev\src\DivisionCatalog.cs dev\src\DivisionPickerForm.cs dev\src\DeckStore.cs ^
  dev\src\DeckModels.cs dev\src\DeckService.cs dev\src\DeckCodec.cs dev\src\DeckCodeDialog.cs dev\src\OptionPicker.cs dev\src\PopupHost.cs dev\src\SnapshotService.cs dev\src\SnapshotStore.cs dev\src\UnitCompareForm.cs dev\src\UnitDetailPanel.cs dev\src\UnitDetailWebPanel.cs dev\src\UnitCompareWebPanel.cs dev\src\UnitDeckWebPanel.cs dev\src\UnitThumbnail.cs dev\src\UnitPortraits.cs dev\src\EmbeddedWebView.cs dev\src\PatchReport.cs ^
  dev\core\WARNOPatchNotes.cs dev\core\PatchNotesTldr.cs dev\core\PatchDiffJson.cs dev\core\PatchDiffCache.cs dev\core\CacheIO.cs dev\core\SnapshotIO.cs ^
  dev\src\EndfieldTheme.cs
set BUILD_RC=%ERRORLEVEL%
echo exit=%BUILD_RC%
exit /b %BUILD_RC%
