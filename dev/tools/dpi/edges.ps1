param([ValidateSet('system','1','1.25','1.5','1.75','2')][string]$Renderer='system')
$ErrorActionPreference='Stop'
$base=(Resolve-Path "$PSScriptRoot/../../out/dpi").Path
$run=Join-Path $base ("edges-"+[DateTime]::UtcNow.Ticks)
New-Item -ItemType Directory -Path "$run/data","$run/shots","$run/cache" | Out-Null
foreach($item in 'WARNerd.exe','WARNerd.exe.config','background','assets'){
    Copy-Item -LiteralPath "$base/candidate/$item" -Destination "$run/$item" -Recurse
}
Copy-Item "$base/candidate/cache/*stable*.json" "$run/cache"
Copy-Item "$base/candidate/cache/*stable*.deckdata.zip" "$run/cache"
Write-Output $run
$original=$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS
try {
    if($Renderer -ne 'system'){$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS="$original --force-device-scale-factor=$Renderer".Trim()}
    "renderer=$Renderer" | Set-Content "$run/renderer.txt"
    $p=Start-Process "$run/WARNerd.exe" -ArgumentList '/edgesaudit' -WorkingDirectory $run -PassThru -WindowStyle Hidden
}finally{$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=$original}
if(!$p.WaitForExit(450000)){throw "Timeout PID $($p.Id)"}
Get-Content "$run/edges.log" -Tail 4
if($p.ExitCode){throw "edgesaudit exit $($p.ExitCode)"}
& "$PSScriptRoot/verify-edges.ps1" -Directory $run

