$ErrorActionPreference='Stop'
Push-Location "$PSScriptRoot/../../.."
try {
    $base=(Resolve-Path dev/out/dpi).Path
    $run=Join-Path $base ("check-"+[DateTime]::UtcNow.Ticks)
    New-Item -ItemType Directory -Path "$run/data","$run/shots","$run/cache","$run/dev" | Out-Null
    foreach($item in 'WARNerd.exe','WARNerd.exe.config','assets','background','build.json'){
        Copy-Item -LiteralPath "$base/candidate/$item" -Destination "$run/$item" -Recurse
    }
    # The legacy source/switch/compare audits require these two snapshots by name.
    foreach($file in '_sources.json','20261016_1.json','20261023_1.json'){
        Copy-Item -LiteralPath "cache/$file" -Destination "$run/cache"
    }
    Copy-Item data/unit-portraits.json "$run/data"
    Copy-Item dev/check.bat "$run/dev"
    Write-Output $run
    & "$run/dev/check.bat" 2>&1 | Tee-Object "$run/check.log"
    if($LASTEXITCODE){throw "check.bat exit $LASTEXITCODE"}
    foreach($test in 'sourcetest','switchtest','deckcode','deckimport','deckio','corecheck','unitaudit','compareaudit','deckaudit','snapshotdeleteaudit'){
        $f=Get-Item "$run/$test-log.txt"
        if(!$f.Length){throw "Empty log $test"}
        Get-Content $f.FullName -Tail 1
    }
    if(Get-ChildItem "$run/cache/webview2" -Recurse -File -Filter '*.dmp' -ErrorAction SilentlyContinue){
        & "$PSScriptRoot/crash-module.ps1" -Directory $run | Tee-Object "$run/crash-module.log"
        throw 'Functional checks completed but WebView2 crashed'
    }
    & "$PSScriptRoot/verify-audit-images.ps1" -Run $run | Export-Csv "$run/audit-images.csv" -NoTypeInformation -Encoding UTF8
    $warnings=@(Select-String -LiteralPath "$run/check.log" -SimpleMatch "can't open file for write !")
    if($warnings.Count){Write-Warning "$($warnings.Count) write warning(s) in $run/check.log. All 13 required images decoded. Review warnings separately."}
}finally{Pop-Location}
