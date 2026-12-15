param([Parameter(Mandatory=$true)][string]$BuildManifest)
$ErrorActionPreference="Stop"
$manifestArg=$BuildManifest
$root=(Resolve-Path (Join-Path $PSScriptRoot "../../..")).Path
. (Join-Path $PSScriptRoot "run-standard-check.ps1")
$m=Assert-BuildManifest -Path $manifestArg -ExpectedMode dpi -Root $root
$run=Join-Path $root ("dev/out/runs/"+$m.run_id+"/dpi-regression")
if(Test-Path -LiteralPath $run){Remove-Item -LiteralPath $run -Recurse -Force}
New-Item -ItemType Directory -Path $run -Force | Out-Null
$binding=Initialize-BoundTestRun -Root $root -RunDir $run -Kind "dpi-regression" -Manifest $m -ManifestPath $manifestArg
$oldReq=$env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY; $oldPriv=$env:WARNERD_UNRELEASED_DLC_FILE
$code=1;$dmp=0;$images=0;$ok=$false
try {
    $env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY="1"; Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue
    $log=Join-Path $run "host-check.log"
    Push-Location $run
    try { & cmd.exe /d /c "dev\check.bat" 2>&1 | Tee-Object -FilePath $log | Out-Host; $code=$LASTEXITCODE } finally { Pop-Location }
    $checkText=[IO.File]::ReadAllText($log,[Text.Encoding]::UTF8); $checkOk=($code -eq 0 -and $checkText.Contains("CHECK OK") -and $checkText.Contains("[10/10]"))
    $dmp=@(Get-ChildItem -LiteralPath $run -Recurse -File -Filter "*.dmp" -ErrorAction SilentlyContinue).Count
    $verifyError=""
    try { & (Join-Path $PSScriptRoot "verify-audit-images.ps1") -Run $run 2>&1 | Export-Csv (Join-Path $run "audit-images.csv") -NoTypeInformation -Encoding UTF8 } catch { $verifyError=[string]$_; }
    if(Test-Path -LiteralPath (Join-Path $run "audit-images.csv")){ $images=@(Import-Csv -LiteralPath (Join-Path $run "audit-images.csv") | Where-Object { $_.Status -eq "PASS" -or $_.Valid -eq "True" -or $_.OK -eq "True" }).Count; if($images -eq 0){$images=@(Import-Csv -LiteralPath (Join-Path $run "audit-images.csv")).Count} }
    $ok=($checkOk -and $dmp -eq 0 -and [string]::IsNullOrEmpty($verifyError) -and $images -ge 13)
    $result=[ordered]@{schema="warnerd-dpi-regression-result-v1";manifest_sha256=(Get-FileSha256Hex $manifestArg);actual_tested_exe_sha256=$binding.actual_tested_exe_sha256;check_exit_code=$code;check_ok=$checkOk;dump_count=$dmp;image_rows=$images;verify_error=$verifyError;passed=$ok;run_dir=$run}
    [IO.File]::WriteAllText((Join-Path $run "regression-result.json"),($result|ConvertTo-Json -Depth 5),(New-Object Text.UTF8Encoding($false)))
    Write-Output ("DPI_REGRESSION="+$(if($ok){"PASS"}else{"FAIL"})+" exit="+$code+" dmp="+$dmp+" images="+$images+" run="+$run)
    if(-not $ok){exit 1}else{exit 0}
} finally {
    if($null -eq $oldReq){Remove-Item Env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY -ErrorAction SilentlyContinue}else{$env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY=$oldReq}
    if($null -eq $oldPriv){Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue}else{$env:WARNERD_UNRELEASED_DLC_FILE=$oldPriv}
}
