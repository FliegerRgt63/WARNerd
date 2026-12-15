param([Parameter(Mandatory)][ValidateSet(96,120,144,168,192)][int]$Dpi,[switch]$Native,[switch]$Follow,[switch]$Candidate,[switch]$NoCapture,[switch]$DragFit)
if($DragFit -and (!$Candidate -or $Follow -or $NoCapture -or $Native -or $Dpi -ne 120)){throw 'DragFit requires the 125% candidate, standalone on a 1920x1080 desktop'}
if($NoCapture -and ($Follow -or $Native)){throw 'NoCapture is for the four-page WebView sweep only'}
$ErrorActionPreference='Stop'
$base=(Resolve-Path "$PSScriptRoot/../../out/dpi").Path
$source=Join-Path $base 'preview-DB9B49887C1A'
$payload=Join-Path $source 'WARNerd'
if($Candidate){$source=$payload=Join-Path $base 'candidate'}
$run="$base/live-$Dpi-$([DateTime]::UtcNow.Ticks)"
Write-Output $run
New-Item -ItemType Directory "$run/cache","$run/data","$run/shots"|Out-Null
foreach($item in 'assets','background','WARNerd.exe','WARNerd.exe.config'){Copy-Item "$payload/$item" $run -Recurse}
foreach($v in '20260825v1_stable','20260827v1_stable','20261209v1_Stable'){
    Copy-Item "$payload/cache/$v.json","$payload/cache/$v.deckdata.zip" "$run/cache"
}
$hash=(Get-FileHash "$run/WARNerd.exe").Hash
if($hash -ne (Get-Content "$source/build.json" -Raw|ConvertFrom-Json).binary){throw 'Candidate mismatch'}
$hash|Set-Content "$run/sha256.txt"
Copy-Item "$run/WARNerd.exe.config" "$run/LiveScale.exe.config"
& "$env:SystemRoot/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe "/r:$run\WARNerd.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll "/win32manifest:$PSScriptRoot\app.manifest" "/out:$run\LiveScale.exe" "$PSScriptRoot\Target.cs" "$PSScriptRoot\LiveScale.cs"
if($LASTEXITCODE){throw 'Compiler failed'}
$jobs=@("LiveScale.exe $Dpi")
if($DragFit){$jobs=@("LiveScale.exe $Dpi drag-fit")}
if($NoCapture){$jobs=@("LiveScale.exe $Dpi no-capture")}
if($Follow){$jobs=@("LiveScale.exe $Dpi follow")}
if($Native){$jobs+=@('WARNerd.exe /dpiaudit','WARNerd.exe /dialogsdpi','WARNerd.exe /settingsaudit')}
$failed=0
foreach($job in $jobs){
    Set-Content "$run/check.bat" -Encoding ascii -Value '@echo off',$job,'exit /b %errorlevel%'
    $p=Start-Process $env:ComSpec -ArgumentList '/d /c check.bat' -WorkingDirectory $run -WindowStyle Hidden -PassThru
    if(!$p.WaitForExit(600000)){throw "Timeout $($p.Id)"}
    "$job exit=$($p.ExitCode)"|Tee-Object "$run/status.log" -Append
    if($p.ExitCode){$failed++}
}
Get-Content "$run/live.log" -Tail 3
if(Get-ChildItem "$run/cache/webview2" -Recurse -File -Filter '*.dmp'){
    & "$PSScriptRoot/crash-module.ps1" -Directory $run | Tee-Object "$run/crash-module.log"
    throw 'Unexpected WebView2 crash dump in this test run'
}
if($failed){throw "Failed $failed tests"}
