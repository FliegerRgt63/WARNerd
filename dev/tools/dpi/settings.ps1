$ErrorActionPreference='Stop'
$base=(Resolve-Path "$PSScriptRoot/../../out/dpi").Path
$run=Join-Path $base ("settings-"+[DateTime]::UtcNow.Ticks)
New-Item -ItemType Directory -Path "$run/data","$run/shots","$run/cache" | Out-Null
foreach($item in 'WARNerd.exe','WARNerd.exe.config','background','assets'){
    Copy-Item -LiteralPath "$base/candidate/$item" -Destination "$run/$item" -Recurse
}
Copy-Item "$base/candidate/cache/*stable*.json" "$run/cache"
Copy-Item "$base/candidate/cache/*stable*.deckdata.zip" "$run/cache"
Write-Output $run
$p=Start-Process "$run/WARNerd.exe" -ArgumentList '/settingsaudit' -WorkingDirectory $run -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(450000)){throw "Timeout PID $($p.Id)"}
Get-Content "$run/settings-audit.log" -Tail 4
if($p.ExitCode){throw "settingsaudit exit $($p.ExitCode)"}

