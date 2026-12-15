param([string]$ResumeDialogs)
$ErrorActionPreference='Stop'
$base=(Resolve-Path "$PSScriptRoot/../../out/dpi").Path
$build=Get-Content "$base/candidate/build.json" -Raw|ConvertFrom-Json
if($ResumeDialogs){
    if($ResumeDialogs -notmatch '^dialogs-[0-9]+$'){throw 'Expected a disposable dialog run'}
    $run=Join-Path $base $ResumeDialogs
    if(!(Test-Path "$run/edges.log") -or (Get-Content "$run/edges.log" -Tail 1) -notmatch 'failures=0$'){throw 'Missing successful dialog audit'}
    foreach($name in 'data','cache','shots'){
        if((Get-Item "$run/$name").Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link'}
    }
    if(Get-ChildItem "$run/data" -Force|Where-Object Name -ne 'home-background.json'){throw 'Not a clean dialog run'}
}else{
    $run=Join-Path $base ("suite-"+[DateTime]::UtcNow.Ticks)
    New-Item -ItemType Directory "$run/data","$run/cache","$run/shots"|Out-Null
    foreach($name in 'assets','background','WARNerd.exe','WARNerd.exe.config'){
        Copy-Item -LiteralPath "$base/candidate/$name" -Destination "$run/$name" -Recurse
    }
    Copy-Item "$base/candidate/cache/*stable*.json","$base/candidate/cache/*stable*.deckdata.zip" "$run/cache"
}
if((Get-FileHash "$run/WARNerd.exe").Hash -ne $build.binary){throw 'Mismatched candidate'}
Copy-Item "$base/candidate/build.json" "$run/build.json"
$failures=@()
function Invoke-DisplayAudit([string]$command){
    if($command -notmatch '^/[a-z]+( (enter|exit|verify))?$'){throw 'Invalid audit name'}
    Set-Content -LiteralPath "$run/audit.bat" -Encoding ascii -Value "@echo off`r`nWARNerd.exe $command`r`nexit /b %errorlevel%"
    $p=Start-Process $env:ComSpec -ArgumentList '/d /c audit.bat' -WorkingDirectory $run -PassThru -WindowStyle Hidden
    if(!$p.WaitForExit(600000)){throw "Timeout PID $($p.Id)"}
    $line="$(Get-Date -Format o) $command runnerPID=$($p.Id) exit=$($p.ExitCode)"
    $line|Tee-Object "$run/suite.log" -Append
    if($p.ExitCode){$script:failures+=$command}
}
function Save-AuditState([string]$label){
    $dest=New-Item -ItemType Directory "$run/$label"
    foreach($file in 'edges.log','data/home-background.json','data/home-ui.json','data/display.json'){
        if(Test-Path -LiteralPath "$run/$file"){Move-Item -LiteralPath "$run/$file" -Destination $dest.FullName}
    }
}
Write-Output $run
if(!$ResumeDialogs){Invoke-DisplayAudit '/dialogsdpi'}
Save-AuditState 'dialogs'
Invoke-DisplayAudit '/settingsaudit'
Save-AuditState 'settings'
Invoke-DisplayAudit '/dpiaudit'
Invoke-DisplayAudit '/versionsdpi'
Save-AuditState 'versions'
Invoke-DisplayAudit '/homeauditdpi'
Invoke-DisplayAudit '/viewportaudit'
foreach($phase in 'enter','exit','verify'){Invoke-DisplayAudit "/displayrestart $phase"}
Save-AuditState 'restart'
$previous=$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS
try{
    $env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS="$previous --force-device-scale-factor=1".Trim()
    Invoke-DisplayAudit '/edgesaudit'
}finally{$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=$previous}
& "$PSScriptRoot/verify-edges.ps1" -Directory $run
if($failures.Count){throw ($failures -join ',')}
