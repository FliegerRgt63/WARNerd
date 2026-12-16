param([string]$BuildManifest = "")
$ErrorActionPreference = "Stop"
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Get-FileSha256Hex([string]$Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($Path)))).Replace("-","").ToLowerInvariant() }
    finally { $sha.Dispose() }
}
function Get-TextSha256Hex([string]$Text) { $sha=[Security.Cryptography.SHA256]::Create(); try{return ([BitConverter]::ToString($sha.ComputeHash((New-Object Text.UTF8Encoding($false)).GetBytes($Text)))).Replace("-","").ToLowerInvariant()}finally{$sha.Dispose()} }
function Get-GitOutput([string]$Root,[string[]]$GitArgs) {
    $old=$ErrorActionPreference; $ErrorActionPreference="Continue"
    try { $out=@(& git -C $Root @GitArgs 2>&1); $code=$LASTEXITCODE } finally { $ErrorActionPreference=$old }
    if($code -ne 0){throw "git $($GitArgs -join ' ') failed: $($out -join ' ')"}
    return (($out | ForEach-Object {[string]$_}) -join "`n").Trim()
}
function Get-PublicPolicyFiles([string]$Root) {
    return [ordered]@{ version="public-visibility-policy-v1"; json="data/public/released-divisions.json"; zh="data/public/division-names.csv"; en="data/public/division-en-names.csv"; root=$Root }
}
function Assert-BuildManifest {
    param([Parameter(Mandatory)][string]$Path,[Parameter(Mandatory)][ValidateSet("standard","dpi")][string]$ExpectedMode,[Parameter(Mandatory)][string]$Root)
    if(-not (Test-Path -LiteralPath $Path -PathType Leaf)){throw "Build manifest not found: $Path"}
    $m=Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    $required=@("schema","mode","run_id","git_head","git_tree_oid","worktree_clean","host_ps_version","host_ps_edition","host_process_path","host_pshome","compiler_version","compiler_args_sha256","compiler_args","compiler_exit_code","warning_count","error_count","exe_path","exe_sha256","exe_config_required","exe_config_input","exe_config_output","exe_config_sha256","exe_config_bytes","public_policy_version","public_policy_json_sha256","public_policy_zh_sha256","public_policy_en_sha256","inputs_manifest_sha256","inputs")
    foreach($k in $required){ if(@($m.PSObject.Properties.Name) -notcontains $k){throw "Build manifest missing field $k"} }
    if($m.schema -ne "warnerd-build-manifest-v1"){throw "Unexpected build manifest schema"}
    if($m.mode -ne $ExpectedMode){throw "Build manifest mode mismatch: expected $ExpectedMode got $($m.mode)"}
    if([string]$m.host_ps_edition -ne "Desktop" -or [string]$m.host_ps_version -notmatch '^5\.1\.'){throw "Manifest lacks native Windows PowerShell 5.1 Desktop host evidence"}
    if([string]$m.host_process_path -notmatch '(?i)WindowsPowerShell[\\/]v1\.0[\\/]powershell\.exe$'){throw "Manifest host_process_path is not Windows PowerShell 5.1"}
    if([string]::IsNullOrWhiteSpace([string]$m.host_pshome)){throw "Manifest host_pshome missing"}
    if(-not $m.worktree_clean){throw "Build manifest worktree_clean is not true"}
    if([int]$m.compiler_exit_code -ne 0 -or [int]$m.warning_count -ne 0 -or [int]$m.error_count -ne 0){throw "Build manifest compiler counts are not zero"}
    $head=Get-GitOutput $Root @("rev-parse","HEAD"); $tree=Get-GitOutput $Root @("rev-parse","HEAD^{tree}")
    if($head -ne $m.git_head){throw "Manifest git_head differs from worktree HEAD"}
    if($tree -ne $m.git_tree_oid){throw "Manifest git_tree_oid differs from worktree tree"}
    $dirty=@(& git -C $Root status --porcelain --untracked-files=normal); if($LASTEXITCODE -ne 0 -or $dirty.Count -ne 0){throw "Worktree is not clean at runtime verification"}
    if($m.public_policy_version -ne "public-visibility-policy-v1"){throw "Manifest public policy version mismatch"}
    $pairs=@(@("public_policy_json_sha256","data/public/released-divisions.json"),@("public_policy_zh_sha256","data/public/division-names.csv"),@("public_policy_en_sha256","data/public/division-en-names.csv"))
    foreach($pair in $pairs){ $actual=Get-FileSha256Hex (Join-Path $Root $pair[1]); if($actual -ne [string]$m.($pair[0])){throw "Manifest public policy hash mismatch: $($pair[1])"} }
    $argText=(@($m.compiler_args) -join "`n"); if((Get-TextSha256Hex $argText) -ne $m.compiler_args_sha256){throw "compiler_args_sha256 mismatch"}
    $lines=New-Object System.Collections.ArrayList; $seen=New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach($it in @($m.inputs)){
        $rel=[string]$it.path
        if($rel -match '(^|/)\.\.(/|$)' -or $rel.StartsWith('/') -or $rel -match '^[A-Za-z]:'){throw "Unsafe input path in manifest: $rel"}
        if(-not $seen.Add($rel)){throw "Duplicate input path $rel"}
        $fp=Join-Path $Root ($rel.Replace('/','\'))
        if(-not (Test-Path -LiteralPath $fp -PathType Leaf)){throw "Manifest input missing: $rel"}
        $actual=Get-FileSha256Hex $fp; $size=([IO.FileInfo]$fp).Length
        if($actual -ne [string]$it.sha256 -or $size -ne [long]$it.bytes){throw "Manifest input hash/bytes mismatch: $rel"}
        [void]$lines.Add($rel+"`t"+$actual+"`n")
    }
    if($seen.Count -lt 10){throw "Manifest input set unexpectedly short"}
    foreach($rel in @("data/public/released-divisions.json","data/public/division-names.csv","data/public/division-en-names.csv","dev/tools/dpi/build.ps1","dev/src/EndfieldTheme.cs")){if(-not $seen.Contains($rel)){throw "Manifest missing required input $rel"}}
    $dict=@{}; foreach($kv in $m.inputs){$dict[[string]$kv.path]=$kv}
    foreach($rel in @("data/public/released-divisions.json","data/public/division-names.csv","data/public/division-en-names.csv")){
        if($dict[$rel].sha256 -ne (Get-FileSha256Hex (Join-Path $Root $rel))){throw "Manifest policy input hash mismatch $rel"}
    }
    $recalc=Get-TextSha256Hex (($lines -join "")); if($recalc -ne $m.inputs_manifest_sha256){throw "inputs_manifest_sha256 mismatch"}
    if([string]$m.exe_sha256 -notmatch '^[0-9a-fA-F]{64}$'){throw "Manifest exe_sha256 malformed"}
    if(-not (Test-Path -LiteralPath ([string]$m.exe_path) -PathType Leaf)){throw "Manifest compiled EXE missing"}
    $actualExe=Get-FileSha256Hex ([string]$m.exe_path); if($actualExe -ne ([string]$m.exe_sha256).ToLowerInvariant()){throw "Compiled EXE actual SHA-256 differs from manifest"}
    $configRel="dev/tools/dpi/WARNerd.exe.config"
    $expectedConfigOut=Join-Path (Split-Path -Parent ([string]$m.exe_path)) "WARNerd.exe.config"
    if($ExpectedMode -eq "dpi"){
        if(-not [bool]$m.exe_config_required){throw "DPI manifest does not require WARNerd.exe.config"}
        if([string]$m.exe_config_input -ne $configRel){throw "DPI manifest config input relative path mismatch"}
        if([string]::IsNullOrWhiteSpace([string]$m.exe_config_output) -or [IO.Path]::GetFullPath([string]$m.exe_config_output) -ine [IO.Path]::GetFullPath($expectedConfigOut)){throw "DPI manifest config output path mismatch"}
        $configSource=Join-Path $Root $configRel
        if(-not (Test-Path -LiteralPath $configSource -PathType Leaf)){throw "Read-only DPI config source missing"}
        $configSourceSha=Get-FileSha256Hex $configSource
        if(-not $seen.Contains($configRel)){throw "DPI manifest inputs omit read-only config source"}
        if($dict[$configRel].sha256 -ne $configSourceSha -or [long]$dict[$configRel].bytes -ne ([IO.FileInfo]$configSource).Length){throw "DPI manifest config input hash/bytes mismatch"}
        if([string]$m.exe_config_sha256 -ne $configSourceSha){throw "DPI manifest config SHA-256 differs from read-only source"}
        if(-not (Test-Path -LiteralPath ([string]$m.exe_config_output) -PathType Leaf)){throw "DPI built WARNerd.exe.config missing"}
        $builtConfigSha=Get-FileSha256Hex ([string]$m.exe_config_output)
        if($builtConfigSha -ne $configSourceSha){throw "DPI built WARNerd.exe.config SHA-256 mismatch"}
        if([long]$m.exe_config_bytes -ne ([IO.FileInfo]([string]$m.exe_config_output)).Length){throw "DPI built config byte count mismatch"}
    } else {
        if([bool]$m.exe_config_required){throw "Standard manifest must not require a host config"}
        if(-not [string]::IsNullOrWhiteSpace([string]$m.exe_config_input) -or -not [string]::IsNullOrWhiteSpace([string]$m.exe_config_output) -or -not [string]::IsNullOrWhiteSpace([string]$m.exe_config_sha256)){throw "Standard manifest must not bind WARNerd.exe.config"}
        if($seen.Contains($configRel)){throw "Standard manifest inputs must not include DPI config source"}
        if(Test-Path -LiteralPath $expectedConfigOut){throw "Standard build directory must not contain WARNerd.exe.config"}
    }
    return $m
}
function Copy-FrozenInput {
    param([string]$Source,[string]$Dest,[string]$Role,[System.Collections.ArrayList]$Bindings)
    if(-not (Test-Path -LiteralPath $Source -PathType Leaf)){throw "Frozen input missing: $Source"}
    $parent=Split-Path -Parent $Dest; if(-not (Test-Path -LiteralPath $parent -PathType Container)){New-Item -ItemType Directory -Path $parent -Force | Out-Null}
    Copy-Item -LiteralPath $Source -Destination $Dest -Force
    $h=Get-FileSha256Hex $Dest
    if((Get-FileSha256Hex $Source) -ne $h){throw "Copy hash mismatch for $Role"}
    [void]$Bindings.Add([ordered]@{ role=$Role; source=$Source; run_relative=($Dest.Substring($script:BindingRunRoot.Length).TrimStart('\','/').Replace('\','/')); sha256=$h; bytes=([IO.FileInfo]$Dest).Length })
}
function Initialize-BoundTestRun {
    param([string]$Root,[string]$RunDir,[string]$Kind,$Manifest,[string]$ManifestPath)
    # Host-specific frozen fixture roots are supplied outside Git (same boundary as private scan rules).
    $backup=$env:WARNERD_FROZEN_BACKUP_ROOT
    $sourceUnits=$env:WARNERD_READONLY_UNITS_CSV
    $stableRoot=$env:WARNERD_STABLE_PUBLIC_ROOT
    if([string]::IsNullOrWhiteSpace($backup)-or [string]::IsNullOrWhiteSpace($sourceUnits)-or [string]::IsNullOrWhiteSpace($stableRoot)){throw "Frozen fixture environment is required: WARNERD_FROZEN_BACKUP_ROOT / WARNERD_READONLY_UNITS_CSV / WARNERD_STABLE_PUBLIC_ROOT"}
    if(-not (Test-Path -LiteralPath $backup -PathType Container)){throw "Frozen backup snapshot unavailable"}
    if(-not (Test-Path -LiteralPath $sourceUnits -PathType Leaf)){throw "Readonly UNITS.csv unavailable"}
    foreach($sub in @("assets","background","cache","data","shots","dev")){New-Item -ItemType Directory -Path (Join-Path $RunDir $sub) -Force | Out-Null}
    foreach($sub in @("assets","background")){Copy-Item -LiteralPath (Join-Path $backup $sub) -Destination (Join-Path $RunDir $sub) -Recurse -Force}
    $runExe=Join-Path $RunDir "WARNerd.exe"; Copy-Item -LiteralPath ([string]$Manifest.exe_path) -Destination $runExe -Force
    $actualExe=Get-FileSha256Hex $runExe; if($actualExe -ne ([string]$Manifest.exe_sha256).ToLowerInvariant()){throw "Isolated run EXE hash differs from manifest"}
    $script:BindingRunRoot=$RunDir; $bind=New-Object System.Collections.ArrayList
    $runConfig=Join-Path $RunDir "WARNerd.exe.config"; $boundConfigSha=$null
    if($Manifest.mode -eq "dpi"){
        $sourceConfig=Join-Path $Root "dev/tools/dpi/WARNerd.exe.config"
        $sourceConfigSha=Get-FileSha256Hex $sourceConfig
        if([string]$Manifest.exe_config_sha256 -ne $sourceConfigSha){throw "DPI isolated binding config source SHA-256 mismatch"}
        $builtConfig=[string]$Manifest.exe_config_output
        if([string]::IsNullOrWhiteSpace($builtConfig) -or -not (Test-Path -LiteralPath $builtConfig -PathType Leaf)){throw "DPI built host config unavailable for isolated copy"}
        if((Get-FileSha256Hex $builtConfig) -ne $sourceConfigSha){throw "DPI built host config hash mismatch before isolated copy"}
        Copy-FrozenInput $builtConfig $runConfig "dpi-host-config" $bind
        $boundConfigSha=Get-FileSha256Hex $runConfig
        if($boundConfigSha -ne $sourceConfigSha -or $boundConfigSha -ne [string]$Manifest.exe_config_sha256){throw "DPI isolated host config SHA-256 binding mismatch"}
    } else {
        if(Test-Path -LiteralPath $runConfig){throw "Standard isolated run directory must not contain WARNerd.exe.config"}
    }
    Copy-FrozenInput (Join-Path $Root "dev/check.bat") (Join-Path $RunDir "dev/check.bat") "check.bat" $bind
    Copy-FrozenInput (Join-Path $backup "data/unit-portraits.json") (Join-Path $RunDir "data/unit-portraits.json") "unit-portraits.json" $bind
    # Frozen source metadata is copied as an input template; run-local copy adds explicit public stable source paths only.
    $tpl=Join-Path $backup "cache/_sources.json"; $runSources=Join-Path $RunDir "cache/_sources.json"
    Copy-FrozenInput $tpl $runSources "sources-template" $bind
    $obj=Get-Content -LiteralPath $runSources -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach($name in @("20260825v1_stable","20260827v1_stable","20261209v1_Stable")){
        $dir=Join-Path $stableRoot $name
        if(-not (Test-Path -LiteralPath (Join-Path $dir "GameData") -PathType Container) -and -not (Test-Path -LiteralPath (Join-Path $dir "base.zip") -PathType Leaf)){throw "Stable public fixture directory unavailable: $name"}
        $obj | Add-Member -NotePropertyName $name -NotePropertyValue ([PSCustomObject]@{src="dir";fp="";zip="";date="$(if($name -eq '20260825v1_stable'){'2026-08-25'}elseif($name -eq '20260827v1_stable'){'2026-08-27'}else{'2026-12-09'})";dir=$dir}) -Force
    }
    [IO.File]::WriteAllText($runSources,($obj|ConvertTo-Json -Depth 8 -Compress),$utf8)
    [void]$bind.Add([ordered]@{ role="run-sources-augmented"; run_relative="cache/_sources.json"; sha256=(Get-FileSha256Hex $runSources); bytes=([IO.FileInfo]$runSources).Length })
    foreach($name in @("20260825v1_stable.json","20260825v1_stable.deckdata.zip","20260827v1_stable.json","20260827v1_stable.deckdata.zip","20261209v1_Stable.json","20261209v1_Stable.deckdata.zip","20261016_1.json","20261023_1.json")){
        Copy-FrozenInput (Join-Path $backup "cache/$name") (Join-Path $RunDir "cache/$name") ("snapshot:"+$name) $bind
    }
    # The launched EXE must read external public policy in strict mode.
    foreach($rel in @("data/public/released-divisions.json","data/public/division-names.csv","data/public/division-en-names.csv")){
        Copy-FrozenInput (Join-Path $Root $rel) (Join-Path $RunDir $rel) ("public-policy:"+$rel) $bind
    }
    $binding=[ordered]@{
        schema="warnerd-test-inputs-binding-v1"; created_at_utc=[DateTime]::UtcNow.ToString("o"); kind=$Kind; run_dir=$RunDir
        manifest_path=$ManifestPath; manifest_sha256=(Get-FileSha256Hex $ManifestPath)
        git_head=$Manifest.git_head; git_tree_oid=$Manifest.git_tree_oid; compiled_exe_source=$Manifest.exe_path
        compiled_exe_bytes=([IO.FileInfo]$runExe).Length; actual_tested_exe_sha256=$actualExe
        frozen_snapshot_root=$backup; readonly_external_units_csv=$sourceUnits; readonly_external_units_csv_sha256=(Get-FileSha256Hex $sourceUnits)
        exe_config_required=($Manifest.mode -eq "dpi"); exe_config_sha256=$boundConfigSha
        public_policy_version=$Manifest.public_policy_version; public_policy_json_sha256=$Manifest.public_policy_json_sha256; public_policy_zh_sha256=$Manifest.public_policy_zh_sha256; public_policy_en_sha256=$Manifest.public_policy_en_sha256
        inputs=@($bind.ToArray())
    }
    [IO.File]::WriteAllText((Join-Path $RunDir "test-inputs-binding.json"),($binding|ConvertTo-Json -Depth 8),$utf8)
    if((Get-FileSha256Hex (Join-Path $RunDir "WARNerd.exe")) -ne ([string]$Manifest.exe_sha256).ToLowerInvariant()){throw "EXE changed after binding"}
    if($Manifest.mode -eq "dpi"){if(-not (Test-Path -LiteralPath $runConfig -PathType Leaf) -or (Get-FileSha256Hex $runConfig) -ne $sourceConfigSha){throw "DPI run config changed after binding"}}
    elseif(Test-Path -LiteralPath $runConfig){throw "Standard run config unexpectedly present after binding"}
    return $binding
}
if($MyInvocation.InvocationName -ne '.'){
    $root=(Resolve-Path (Join-Path $PSScriptRoot "../../..")).Path
    try {
        $m=Assert-BuildManifest -Path $BuildManifest -ExpectedMode standard -Root $root
        $runDir=Join-Path $root ("dev/out/runs/"+$m.run_id+"/standard-check")
        if(Test-Path -LiteralPath $runDir){Remove-Item -LiteralPath $runDir -Recurse -Force}
        New-Item -ItemType Directory -Path $runDir -Force | Out-Null
        $binding=Initialize-BoundTestRun -Root $root -RunDir $runDir -Kind "standard-check" -Manifest $m -ManifestPath $BuildManifest
        $oldReq=$env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY; $oldPriv=$env:WARNERD_UNRELEASED_DLC_FILE
        try {
            $env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY="1"; Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue
            $log=Join-Path $runDir "host-check.log"
            Push-Location $runDir
            try { & cmd.exe /d /c "dev\check.bat" 2>&1 | Tee-Object -FilePath $log | Out-Host; $code=$LASTEXITCODE } finally { Pop-Location }
        } finally {
            if($null -eq $oldReq){Remove-Item Env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY -ErrorAction SilentlyContinue}else{$env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY=$oldReq}
            if($null -eq $oldPriv){Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue}else{$env:WARNERD_UNRELEASED_DLC_FILE=$oldPriv}
        }
        $txt=[IO.File]::ReadAllText($log,[Text.Encoding]::UTF8); $ok=($code -eq 0 -and $txt.Contains("CHECK OK") -and $txt.Contains("[10/10]"))
        [IO.File]::WriteAllText((Join-Path $runDir "host-check-evidence.json"),([ordered]@{schema="warnerd-host-check-evidence-v1";kind="standard";manifest_sha256=(Get-FileSha256Hex $BuildManifest);actual_tested_exe_sha256=$binding.actual_tested_exe_sha256;exit_code=$code;check_ok_marker=$txt.Contains("CHECK OK");ten_steps=$txt.Contains("[10/10]");passed=$ok;raw_log=$log}|ConvertTo-Json -Depth 4),$utf8)
        Write-Output ("STANDARD_CHECK="+$(if($ok){"PASS"}else{"FAIL"})+" exit="+$code+" run="+$runDir)
        if(-not $ok){exit 1}else{exit 0}
    } catch { Write-Error $_; exit 1 }
}
