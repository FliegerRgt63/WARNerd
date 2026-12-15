param([switch]$Baseline)
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '../../..')
try {
    $name=if($Baseline){'baseline'}else{'candidate'}
    $out=Join-Path (Get-Location) "dev/out/dpi/$name"
    $release=(Get-FileHash WARNerd.exe).Hash
    foreach($sub in @('cache','data','shots')){
        New-Item -ItemType Directory -Force "$out/$sub" | Out-Null
    }
    foreach($sub in @('assets','background')){
        if(!(Test-Path "$out/$sub")){Copy-Item -LiteralPath $sub -Destination "$out/$sub" -Recurse}
    }
    Copy-Item cache/*stable*.json "$out/cache"
    Copy-Item cache/*stable*.deckdata.zip "$out/cache"
    if($Baseline){
        if(Test-Path "$out/WARNerd.exe.config"){throw 'Unexpected baseline config'}
        Copy-Item WARNerd.exe "$out/WARNerd.exe"
    }else{
        # Only consume compiler arguments. Never execute the root-targeting build batch.
        $src=Get-Content dev/build.bat -Raw
        $argsText=($src.Split('"%CSC%" /nologo ',[StringSplitOptions]::None)[1] -split 'set BUILD_RC=')[0]
        if(!$argsText.Contains('/out:"WARNerd.exe"')){throw 'Unexpected build layout'}
        $argsText=$argsText.Replace('/out:"WARNerd.exe"','').Replace('^','').Trim()
        if($argsText -match '/out:'){throw 'Unexpected output override'}
        $argsText + "`r`n/define:DPI_CANDIDATE`r`ndev\src\DpiWindow.cs dev\src\DisplayGeometry.cs dev\src\SettingsHost.cs dev\tools\dpi\ViewportAudit.cs dev\tools\dpi\Breakpoints.cs /resource:dev\settings\settings.html,settings.html" | Set-Content "$out/build.rsp" -Encoding ascii
        # A silent compiler leaves an old Tee-Object destination untouched.
        [IO.File]::WriteAllText("$out/build.log",'')
        & "$env:SystemRoot/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo "/win32manifest:dev\tools\dpi\app.manifest" "/out:$out/WARNerd.exe" "@$out/build.rsp" "dev\tools\dpi\Target.cs" 2>&1 | Tee-Object "$out/build.log"
        "Compiler exit $LASTEXITCODE" | Add-Content "$out/build.log"
        if($LASTEXITCODE){throw "Compiler exit $LASTEXITCODE"}
        Copy-Item "$PSScriptRoot/WARNerd.exe.config" "$out/WARNerd.exe.config"
    }
    if((Get-FileHash WARNerd.exe).Hash -ne $release){throw 'Release changed'}
    [ordered]@{release=$release;binary=(Get-FileHash "$out/WARNerd.exe").Hash;build=$name;utc=[DateTime]::UtcNow} | ConvertTo-Json | Tee-Object "$out/build.json"
}finally{Pop-Location}




