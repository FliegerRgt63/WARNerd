$ErrorActionPreference='Stop'
$base=(Resolve-Path "$PSScriptRoot/../../out/dpi").Path
$run=Join-Path $base ("restart-"+[DateTime]::UtcNow.Ticks)
New-Item -ItemType Directory -Path "$run/data","$run/shots","$run/cache" | Out-Null
foreach($item in 'WARNerd.exe','WARNerd.exe.config','background','assets'){
    Copy-Item -LiteralPath "$base/candidate/$item" -Destination "$run/$item" -Recurse
}
Copy-Item "$base/candidate/cache/*stable*.json" "$run/cache"
Copy-Item "$base/candidate/cache/*stable*.deckdata.zip" "$run/cache"
Write-Output $run
foreach($phase in 'enter','exit','verify'){
    $p=Start-Process "$run/WARNerd.exe" -ArgumentList '/displayrestart',$phase -WorkingDirectory $run -PassThru -WindowStyle Hidden
    if(!$p.WaitForExit(150000)){throw "Timeout PID $($p.Id)"}
    Get-Content -LiteralPath "$run/restart.log" -Tail 3
    if($p.ExitCode -ne 0){throw "Exit $($p.ExitCode) in $phase"}
}
