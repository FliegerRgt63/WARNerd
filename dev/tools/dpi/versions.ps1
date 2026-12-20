param(
    [Parameter(Mandatory=$true)][string]$BuildManifest,
    [ValidateSet("versionsdpi","versionaudit")][string]$Audit = "versionsdpi"
)
$ErrorActionPreference="Stop"
$manifestArg=$BuildManifest
$root=(Resolve-Path (Join-Path $PSScriptRoot "../../..")).Path
. (Join-Path $PSScriptRoot "run-standard-check.ps1")
$m=Assert-BuildManifest -Path $manifestArg -ExpectedMode dpi -Root $root
$base=Join-Path $root ("dev/out/runs/"+$m.run_id+"/dpi-"+$Audit)
if(Test-Path -LiteralPath $base){Remove-Item -LiteralPath $base -Recurse -Force}
New-Item -ItemType Directory -Path $base -Force | Out-Null
$binding=Initialize-BoundTestRun -Root $root -RunDir $base -Kind ("dpi-"+$Audit) -Manifest $m -ManifestPath $manifestArg
$oldReq=$env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY; $oldPriv=$env:WARNERD_UNRELEASED_DLC_FILE
try {
    $env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY="1"; Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue
    $exe=Join-Path $base "WARNerd.exe"
    $p=Start-Process -FilePath $exe -ArgumentList ("/"+$Audit) -WorkingDirectory $base -PassThru -WindowStyle Hidden
    if(-not $p.WaitForExit(300000)){try{$p.Kill()}catch{}; throw "Timeout $Audit"}
    $p.Refresh(); $code=$p.ExitCode
    $logName=if($Audit -eq "versionaudit"){"versionaudit-log.txt"}else{"edges.log"}
    $logPath=Join-Path $base $logName
    $text=if(Test-Path -LiteralPath $logPath){[IO.File]::ReadAllText($logPath,[Text.Encoding]::UTF8)}else{""}
    $ok=($code -eq 0 -and (($Audit -eq "versionaudit" -and $text.Contains("failed=0")) -or ($Audit -eq "versionsdpi" -and $text.Contains("failures=0"))))
    $result=[ordered]@{schema="warnerd-dpi-audit-result-v1";audit=$Audit;manifest_sha256=(Get-FileSha256Hex $manifestArg);actual_tested_exe_sha256=$binding.actual_tested_exe_sha256;exit_code=$code;passed=$ok;raw_log=$logPath;log_bytes=([Text.Encoding]::UTF8.GetByteCount($text))}
    [IO.File]::WriteAllText((Join-Path $base ("result-"+$Audit+".json")),($result|ConvertTo-Json -Depth 4),(New-Object Text.UTF8Encoding($false)))
    Write-Output ("DPI_AUDIT="+$(if($ok){"PASS"}else{"FAIL"})+" audit="+$Audit+" exit="+$code+" exe="+$binding.actual_tested_exe_sha256+" run="+$base)
    if(-not $ok){exit 1}else{exit 0}
} finally {
    if($null -eq $oldReq){Remove-Item Env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY -ErrorAction SilentlyContinue}else{$env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY=$oldReq}
    if($null -eq $oldPriv){Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue}else{$env:WARNERD_UNRELEASED_DLC_FILE=$oldPriv}
}
