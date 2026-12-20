param([Parameter(Mandatory=$true)][string]$BuildManifest)
$ErrorActionPreference="Stop"
$manifestArg=$BuildManifest
$root=(Resolve-Path (Join-Path $PSScriptRoot "../../..")).Path
. (Join-Path $PSScriptRoot "run-standard-check.ps1")
$m=Assert-BuildManifest -Path $manifestArg -ExpectedMode dpi -Root $root
$run=Join-Path $root ("dev/out/runs/"+$m.run_id+"/dpi-suite")
if(Test-Path -LiteralPath $run){Remove-Item -LiteralPath $run -Recurse -Force}
New-Item -ItemType Directory -Path $run -Force | Out-Null
$binding=Initialize-BoundTestRun -Root $root -RunDir $run -Kind "dpi-suite" -Manifest $m -ManifestPath $manifestArg
$oldReq=$env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY; $oldPriv=$env:WARNERD_UNRELEASED_DLC_FILE
$failures=New-Object System.Collections.ArrayList; $records=New-Object System.Collections.ArrayList; $verifyOk=$false
function Invoke-DisplayAudit([string]$command){
    if($command -notmatch '^/[a-z]+( (enter|exit|verify))?$'){throw "Invalid audit name"}
    Set-Content -LiteralPath (Join-Path $run "audit.bat") -Encoding ascii -Value "@echo off`r`nWARNerd.exe $command`r`nexit /b %errorlevel%"
    $p=Start-Process -FilePath $env:ComSpec -ArgumentList "/d /c audit.bat" -WorkingDirectory $run -PassThru -WindowStyle Hidden
    if(-not $p.WaitForExit(600000)){try{$p.Kill()}catch{}; $code=124}else{$p.Refresh();$code=$p.ExitCode}
    $line="$(Get-Date -Format o) $command runnerPID=$($p.Id) exit=$code"
    $line|Tee-Object (Join-Path $run "suite.log") -Append
    [void]$records.Add([ordered]@{command=$command;exit_code=$code;pid=$p.Id;utc=[DateTime]::UtcNow.ToString("o")})
    if($code -ne 0){[void]$failures.Add($command)}
}
function Save-AuditState([string]$label){
    $dest=Join-Path $run $label; New-Item -ItemType Directory -Path $dest -Force | Out-Null
    foreach($file in @("edges.log","data/home-background.json","data/home-ui.json","data/display.json")){
        $src=Join-Path $run $file
        if(Test-Path -LiteralPath $src -PathType Leaf){Move-Item -LiteralPath $src -Destination $dest -Force}
    }
}
try {
    $env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY="1"; Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue
    Invoke-DisplayAudit "/dialogsdpi"; Save-AuditState "dialogs"
    Invoke-DisplayAudit "/settingsaudit"; Save-AuditState "settings"
    Invoke-DisplayAudit "/dpiaudit"
    Invoke-DisplayAudit "/versionsdpi"; Save-AuditState "versions"
    Invoke-DisplayAudit "/homeauditdpi"
    Invoke-DisplayAudit "/viewportaudit"
    foreach($phase in @("enter","exit","verify")){Invoke-DisplayAudit "/displayrestart $phase"}
    Save-AuditState "restart"
    $previous=$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS
    try {
        $env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=(("$previous --force-device-scale-factor=1").Trim())
        Invoke-DisplayAudit "/edgesaudit"
    } finally { $env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=$previous }
    try { & (Join-Path $PSScriptRoot "verify-edges.ps1") -Directory $run 2>&1 | Tee-Object (Join-Path $run "verify-edges.log") | Out-Host; $verifyOk=($failures.Count -eq 0); if(-not $verifyOk){$verifyOk=$false} } catch { $verifyOk=$false; [void]$failures.Add("verify-edges"); Add-Content -LiteralPath (Join-Path $run "verify-edges.log") -Value ([string]$_) -Encoding UTF8 }
    $ok=($failures.Count -eq 0 -and $verifyOk)
    $result=[ordered]@{schema="warnerd-dpi-suite-result-v1";manifest_sha256=(Get-FileSha256Hex $manifestArg);actual_tested_exe_sha256=$binding.actual_tested_exe_sha256;passed=$ok;failures=@($failures.ToArray());verify_edges_ok=$verifyOk;commands=@($records.ToArray());run_dir=$run}
    [IO.File]::WriteAllText((Join-Path $run "suite-result.json"),($result|ConvertTo-Json -Depth 8),(New-Object Text.UTF8Encoding($false)))
    Write-Output ("DPI_SUITE="+$(if($ok){"PASS"}else{"FAIL"})+" commands="+$records.Count+" failures="+$failures.Count+" run="+$run)
    if(-not $ok){exit 1}else{exit 0}
} finally {
    if($null -eq $oldReq){Remove-Item Env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY -ErrorAction SilentlyContinue}else{$env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY=$oldReq}
    if($null -eq $oldPriv){Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue}else{$env:WARNERD_UNRELEASED_DLC_FILE=$oldPriv}
}
