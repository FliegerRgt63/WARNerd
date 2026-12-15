param([Parameter(Mandatory)][ValidateSet('A','B','C','fixed')][string]$Group,[int]$Count=3,[string]$Build="preview-DB9B49887C1A/WARNerd")
$ErrorActionPreference='Stop'
$base=(Resolve-Path "$PSScriptRoot/../../out/dpi").Path
$src=Join-Path $base $Build
$hash=(Get-FileHash "$src/WARNerd.exe").Hash
if($Group -ne 'fixed' -and $hash -ne 'DB9B49887C1A9F4967D7FCBE5668D723E5CBE2E295AC2AF0E36C4079242EADB1'){throw 'Baseline mismatch'}
$root="$base/compat-$Group-$([DateTime]::UtcNow.Ticks)"
New-Item -ItemType Directory $root|Out-Null
Write-Output $root
$hash|Set-Content "$root/sha256.txt"
foreach($i in 1..$Count){
    $run=[IO.Path]::GetFullPath("$root/$i")
    New-Item -ItemType Directory "$run/data","$run/shots","$run/cache"|Out-Null
    foreach($file in 'WARNerd.exe','WARNerd.exe.config','assets','background'){Copy-Item "$src/$file" "$run/" -Recurse}
    Copy-Item "$src/cache/*stable*.json","$src/cache/*stable*.deckdata.zip" "$run/cache"
    if((Get-FileHash "$run/WARNerd.exe").Hash -ne $hash){throw 'Bad copy'}
    $initial=(Get-Service NahimicService).Status.ToString()
    if(($Group -eq 'B') -ne ($initial -eq 'Stopped')){throw "Service state unexpected $initial"}
    Set-Content "$run/check.bat" -Encoding ascii -Value '@echo off','WARNerd.exe /settingsaudit','exit /b %errorlevel%'
    $p=Start-Process $env:ComSpec -ArgumentList '/d /c check.bat' -WorkingDirectory $run -WindowStyle Hidden -PassThru
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $tracked=@{};$states=@()
    while(!$p.WaitForExit(850)){
        if($clock.Elapsed.TotalSeconds -gt 65){throw "Timeout runner $($p.Id)"}
        $states+=(Get-Service NahimicService).Status.ToString()
        $wv=Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'"|Where-Object { $_.CommandLine -and $_.CommandLine.Contains($run+'\cache\webview2\profile') -and $_.CommandLine -notmatch '--type=' }
        foreach($proc in $wv){
            $id=[int]$proc.ProcessId
            try{
                $modules=(Get-Process -Id $id).Modules
                if(!$modules.Count){continue}
                $osd=$modules|Where-Object ModuleName -eq 'NahimicOSD.dll'
                $ver=if($osd){$osd.FileVersionInfo.FileVersion}else{'absent'}
                if(!$tracked.ContainsKey($id) -or $osd){$tracked[$id]=$ver}
                "$(Get-Date -Format o) browser=$id modules=$($modules.Count) osd=$ver"|Add-Content "$run/modules.log"
            }catch{}
        }
    }
    $states+=(Get-Service NahimicService).Status.ToString()
    $dump=@(& "$PSScriptRoot/crash-module.ps1" -Directory $run)
    $dump|Set-Content "$run/crash-module.log"
    $audit=Get-Content "$run/settings-audit.log" -Tail 1
    $line="case=$i service=$initial/$((($states|Sort-Object -Unique) -join ',')) exit=$($p.ExitCode) browsers=$($tracked.Count) osd=$($tracked.Values -join ',') dumps=$($dump.Count) result=$audit"
    $line|Tee-Object "$root/summary.log" -Append
}
