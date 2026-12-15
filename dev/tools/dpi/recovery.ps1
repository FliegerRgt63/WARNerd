param([switch]$CloseBrowser,[switch]$DisplayFallback,[switch]$Settings,[switch]$Patch,[switch]$Candidate)
$ErrorActionPreference='Stop'
$base=(Resolve-Path "$PSScriptRoot/../../out/dpi").Path
$source=Join-Path $base 'preview-DB9B49887C1A'
$payload=Join-Path $source 'WARNerd'
if($Settings -or $Patch -or $Candidate){$source=$payload=Join-Path $base 'candidate'}
$run="$base/recovery-$([DateTime]::UtcNow.Ticks)"
Write-Output $run
New-Item -ItemType Directory "$run/cache","$run/data"|Out-Null
foreach($item in 'assets','background','WARNerd.exe','WARNerd.exe.config'){
    Copy-Item "$payload/$item" $run -Recurse
}
if($Patch){Copy-Item "$payload/cache/*stable*.json","$payload/cache/*stable*.deckdata.zip" "$run/cache"}
else{Copy-Item "$payload/cache/20261209v1_Stable.json" "$run/cache"}
$hash=(Get-FileHash "$run/WARNerd.exe").Hash
if($hash -ne (Get-Content "$source/build.json" -Raw|ConvertFrom-Json).binary){throw 'Candidate mismatch'}
$hash|Set-Content "$run/sha256.txt"
Copy-Item "$run/WARNerd.exe.config" "$run/CheckRecovery.exe.config"
& "$env:SystemRoot/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe "/r:$run/WARNerd.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "/win32manifest:$PSScriptRoot\app.manifest" "/out:$run/CheckRecovery.exe" "$PSScriptRoot\Target.cs" "$PSScriptRoot\CheckRecovery.cs"
if($LASTEXITCODE){throw 'Compiler failed'}
$invoke=if($DisplayFallback){'CheckRecovery.exe display'}elseif($CloseBrowser){'CheckRecovery.exe close'}else{'CheckRecovery.exe'}
if($Settings){$invoke='CheckRecovery.exe settings'}
if($Patch){$invoke='CheckRecovery.exe patch'}
Set-Content "$run/check.bat" -Encoding ascii -Value '@echo off',$invoke,'exit /b %errorlevel%'
$p=Start-Process $env:ComSpec -ArgumentList '/d /c check.bat' -WorkingDirectory $run -WindowStyle Hidden -PassThru
if(!$p.WaitForExit(150000)){throw "Timeout $($p.Id)"}
Get-Content "$run/recovery.log" -Tail 6
if($p.ExitCode -eq 2){throw 'State restored but unexpected exit count or extra browser replacement'}
if($p.ExitCode){throw 'Recovery failed'}

