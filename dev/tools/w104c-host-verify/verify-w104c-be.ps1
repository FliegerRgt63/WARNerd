# W1-04C-BE host bridge / offline data island / egress redaction verification.
# Must run under native Windows PowerShell 5.1 Desktop (build.ps1 requires it).
param([string]$RunId = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version 2.0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$root = (Resolve-Path (Join-Path $PSScriptRoot "../../..")).Path
$csc = Join-Path $env:SystemRoot "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$ps51 = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) { throw "csc.exe not found: $csc" }
if (-not (Test-Path -LiteralPath $ps51 -PathType Leaf)) { throw "Windows PowerShell 5.1 not found: $ps51" }
if ($PSVersionTable.PSEdition -ne "Desktop" -or [string]$PSVersionTable.PSVersion -notmatch '^5\.1\.') {
    throw "verify-w104c-be.ps1 requires native Windows PowerShell 5.1 Desktop"
}
if ([string]::IsNullOrWhiteSpace($RunId)) { $RunId = "P0-05-w104c-be-" + [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ") }
if ($RunId -notmatch '^P0-05-[A-Za-z0-9._-]+$') { throw "RunId must start with P0-05- and contain only safe ASCII characters" }

function Get-Sha256Hex([string]$Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($Path)))).Replace("-", "").ToLowerInvariant() }
    finally { $sha.Dispose() }
}
function Get-TextSha256Hex([string]$Text) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes($Text)))).Replace("-", "").ToLowerInvariant() }
    finally { $sha.Dispose() }
}
function Get-GitOutput([string[]]$GitArgs) {
    $old = $ErrorActionPreference; $ErrorActionPreference = "Continue"
    try { $out = @(& git -C $root @GitArgs 2>&1); $code = $LASTEXITCODE } finally { $ErrorActionPreference = $old }
    if ($code -ne 0) { throw ("git " + ($GitArgs -join " ") + " failed: " + ($out -join " ")) }
    return (($out | ForEach-Object { [string]$_ }) -join "`n").Trim()
}

$runRoot = Join-Path $root ("dev/out/runs/" + $RunId)
if (Test-Path -LiteralPath $runRoot) { throw "Run directory already exists: $runRoot" }
$verifyDir = Join-Path $runRoot "verify"
New-Item -ItemType Directory -Path $verifyDir -Force | Out-Null
$mainLog = Join-Path $verifyDir "verify.log"
Start-Transcript -LiteralPath $mainLog -Force | Out-Null

$rootExe = Join-Path $root "WARNerd.exe"
$rootExeExistedBefore = Test-Path -LiteralPath $rootExe -PathType Leaf
$rootExeShaBefore = if ($rootExeExistedBefore) { Get-Sha256Hex $rootExe } else { "" }
$script:exitCode = 0
try {
    $head = Get-GitOutput @("rev-parse", "HEAD")
    $tree = Get-GitOutput @("rev-parse", "HEAD^{tree}")
    $dirty = @(& git -C $root status --porcelain --untracked-files=normal)
    if ($LASTEXITCODE -ne 0 -or $dirty.Count -ne 0) { throw "Worktree is not clean; commit before frozen build verification" }
    Write-Output ("W104C_VERIFY_START run=" + $RunId + " head=" + $head + " tree=" + $tree)

    $buildScript = Join-Path $root "dev/tools/dpi/build.ps1"
    $manifests = @{}
    $results = [ordered]@{ run_id = $RunId; head = $head; tree = $tree; started_utc = [DateTime]::UtcNow.ToString("o") }

    foreach ($mode in @("standard", "dpi")) {
        $consoleLog = Join-Path $verifyDir ("build-" + $mode + ".console.log")
        $lines = @(& $ps51 -NoProfile -ExecutionPolicy Bypass -File $buildScript -Mode $mode -RunId $RunId 2>&1 | ForEach-Object { [string]$_ })
        $buildExit = $LASTEXITCODE
        [IO.File]::WriteAllLines($consoleLog, $lines, $utf8)
        if ($buildExit -ne 0) { throw ("Frozen build failed for mode " + $mode + " exit=" + $buildExit + " log=" + $consoleLog) }
        $manifestPath = Join-Path $runRoot ("build/" + $mode + "/build-" + $mode + ".json")
        if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw "Build manifest missing: $manifestPath" }
        $m = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($m.schema -ne "warnerd-build-manifest-v1" -or $m.mode -ne $mode) { throw "Unexpected build manifest schema/mode: $mode" }
        if ($m.git_head -ne $head -or $m.git_tree_oid -ne $tree) { throw "Build manifest is not bound to HEAD/tree: $mode" }
        if (-not [bool]$m.worktree_clean) { throw "Build manifest worktree_clean is not true: $mode" }
        if ([int]$m.compiler_exit_code -ne 0 -or [int]$m.warning_count -ne 0 -or [int]$m.error_count -ne 0) { throw "Build is not 0 error / 0 warning: $mode" }
        $exePath = [string]$m.exe_path
        if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) { throw "Build exe missing: $exePath" }
        $actualExeSha = Get-Sha256Hex $exePath
        if ($actualExeSha -ne ([string]$m.exe_sha256).ToLowerInvariant()) { throw "Build exe SHA-256 differs from manifest: $mode" }
        if (-not ($exePath.Replace('\','/').StartsWith(($root.Replace('\','/') + "/dev/out/"), [StringComparison]::OrdinalIgnoreCase))) { throw "Build output escaped dev/out: $exePath" }
        $compilerLog = [string]$m.compiler_log
        if (-not (Test-Path -LiteralPath $compilerLog -PathType Leaf)) { throw "Compiler log missing: $compilerLog" }
        $manifests[$mode] = $m
        $results["build_" + $mode] = [ordered]@{ exit_code = 0; warnings = 0; errors = 0; exe_path = $exePath; exe_sha256 = $actualExeSha; manifest = $manifestPath; compiler_log = $compilerLog; console_log = $consoleLog }
        Write-Output ("BUILD_MODE=" + $mode + " exit=0 warnings=0 errors=0 sha256=" + $actualExeSha + " log=" + $compilerLog)
    }

    $rootExeExistedAfter = Test-Path -LiteralPath $rootExe -PathType Leaf
    $rootExeShaAfter = if ($rootExeExistedAfter) { Get-Sha256Hex $rootExe } else { "" }
    if ($rootExeExistedBefore -ne $rootExeExistedAfter -or $rootExeShaBefore -ne $rootExeShaAfter) { throw "Root WARNerd.exe changed during verification" }
    Write-Output ("ROOT_EXE_UNCHANGED existed=" + $rootExeExistedAfter + " sha256=" + $(if ($rootExeExistedAfter) { $rootExeShaAfter } else { "absent" }))

    # ---- Unit harness against the frozen DPI assembly ----
    $dpiExe = [string]$manifests["dpi"].exe_path
    $harnessDir = Join-Path $verifyDir "host-tests"
    New-Item -ItemType Directory -Path $harnessDir -Force | Out-Null
    $harnessWarned = Join-Path $harnessDir "WARNerd.exe"
    Copy-Item -LiteralPath $dpiExe -Destination $harnessWarned -Force
    if ((Get-Sha256Hex $harnessWarned) -ne (Get-Sha256Hex $dpiExe)) { throw "Harness copy of WARNerd.exe hash mismatch" }
    $harnessExe = Join-Path $harnessDir "W104cHostVerify.exe"
    $harnessSrc = Join-Path $PSScriptRoot "HostVerifyHarness.cs"
    $compileLog = Join-Path $harnessDir "harness-compile.log"
    $cscArgs = @("/nologo", "/warn:4", "/target:exe", "/codepage:65001", ("/out:" + $harnessExe), "/r:System.Web.Extensions.dll", "/r:System.Core.dll", ("/r:" + $harnessWarned), $harnessSrc)
    $compileLines = @(& $csc @cscArgs 2>&1 | ForEach-Object { [string]$_ })
    $compileExit = $LASTEXITCODE
    [IO.File]::WriteAllLines($compileLog, $compileLines, $utf8)
    $compileWarnings = @($compileLines | Where-Object { $_ -match '(?i)warning\s+CS\d+' }).Count
    if ($compileExit -ne 0 -or $compileWarnings -ne 0) { throw ("Harness compile failed exit=" + $compileExit + " warnings=" + $compileWarnings + " log=" + $compileLog) }
    $testLog = Join-Path $harnessDir "host-verify-tests.log"
    Push-Location $harnessDir
    try { $testLines = @(& $harnessExe 2>&1 | ForEach-Object { [string]$_ }); $testExit = $LASTEXITCODE } finally { Pop-Location }
    [IO.File]::WriteAllLines($testLog, $testLines, $utf8)
    if ($testExit -ne 0) { throw ("Host verify tests failed exit=" + $testExit + " log=" + $testLog) }
    $passLines = @($testLines | Where-Object { $_ -match '^W104C_HOST_VERIFY_TESTS=PASS' })
    if ($passLines.Count -lt 1) { throw "Host verify tests did not report PASS" }
    Write-Output ("HOST_VERIFY_TESTS=PASS log=" + $testLog)
    $results["host_tests"] = [ordered]@{ exit_code = 0; log = $testLog; compile_log = $compileLog }

    # ---- Isolated DPI desktop regression (/dpiaudit + /settingsaudit) ----
    $regDir = Join-Path $verifyDir "regression-dpi"
    New-Item -ItemType Directory -Path $regDir -Force | Out-Null
    foreach ($sub in @("assets", "background", "cache", "data", "data/public", "shots", "dev")) { New-Item -ItemType Directory -Path (Join-Path $regDir $sub) -Force | Out-Null }
    Copy-Item -LiteralPath $dpiExe -Destination (Join-Path $regDir "WARNerd.exe") -Force
    $dpiConfig = Join-Path (Split-Path -Parent $dpiExe) "WARNerd.exe.config"
    if (-not (Test-Path -LiteralPath $dpiConfig -PathType Leaf)) { throw "DPI config missing beside build exe" }
    Copy-Item -LiteralPath $dpiConfig -Destination (Join-Path $regDir "WARNerd.exe.config") -Force
    Copy-Item -Path (Join-Path $root "assets\*") -Destination (Join-Path $regDir "assets") -Recurse -Force
    foreach ($rel in @("data/public/released-divisions.json", "data/public/division-names.csv", "data/public/division-en-names.csv")) {
        $dest = Join-Path $regDir ($rel.Replace('/', '\'))
        $parent = Split-Path -Parent $dest; if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
        Copy-Item -LiteralPath (Join-Path $root ($rel.Replace('/', '\'))) -Destination $dest -Force
    }
    $regExe = Join-Path $regDir "WARNerd.exe"
    if ((Get-Sha256Hex $regExe) -ne ([string]$manifests["dpi"].exe_sha256).ToLowerInvariant()) { throw "Isolated regression exe SHA-256 mismatch" }

    $oldReq = $env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY
    $oldPriv = $env:WARNERD_UNRELEASED_DLC_FILE
    $regResults = [ordered]@{ dir = $regDir; exe_sha256 = (Get-Sha256Hex $regExe); commands = @() }
    try {
        $env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY = "1"
        Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue
        foreach ($audit in @("/dpiaudit", "/settingsaudit")) {
            $safeName = $audit.TrimStart('/')
            $bat = Join-Path $regDir ("audit-" + $safeName + ".bat")
            [IO.File]::WriteAllText($bat, "@echo off`r`nWARNerd.exe " + $audit + "`r`nexit /b %errorlevel%`r`n", [System.Text.Encoding]::ASCII)
            # /settingsaudit relies on a pre-existing 15s native Windows Forms timer rollback check
            # that can race under load. Retry (max 2 attempts) only for that exact known signature,
            # preserving the failed attempt log; any other failure is reported immediately.
            $maxAttempts = if ($audit -eq "/settingsaudit") { 2 } else { 1 }
            $auditExit = 1
            for ($attempt = 1; $attempt -le $maxAttempts; $attempt++) {
                $beforeIds = @(Get-Process -Name "WARNerd" -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
                $p = Start-Process -FilePath $env:ComSpec -ArgumentList ('/d /c "' + $bat + '"') -WorkingDirectory $regDir -PassThru -WindowStyle Hidden
                $finished = $p.WaitForExit(600000)
                if (-not $finished) { try { $p.Kill() } catch { }; throw ("Isolated audit timed out: " + $audit) }
                $p.Refresh(); $auditExit = $p.ExitCode
                $afterIds = @(Get-Process -Name "WARNerd" -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
                $newIds = @($afterIds | Where-Object { $beforeIds -notcontains $_ })
                if ($newIds.Count -ne 0) { throw ("Stranded WARNerd process after " + $audit + ": " + ($newIds -join ",")) }
                $entry = [ordered]@{ command = $audit; attempt = $attempt; exit_code = $auditExit; pid = $p.Id; utc = [DateTime]::UtcNow.ToString("o") }
                $regResults.commands += $entry
                Write-Output ("REGRESSION " + $audit + " attempt=" + $attempt + " exit=" + $auditExit)
                if ($auditExit -eq 0) { break }
                $flakySignature = $false
                if ($audit -eq "/settingsaudit" -and $attempt -lt $maxAttempts) {
                    $attemptLog = Join-Path $regDir "settings-audit.log"
                    if (Test-Path -LiteralPath $attemptLog -PathType Leaf) {
                        $attemptText = Get-Content -LiteralPath $attemptLog -Raw -Encoding UTF8
                        if ($attemptText -match 'Native timer rollback failed') { $flakySignature = $true }
                        Copy-Item -LiteralPath $attemptLog -Destination (Join-Path $regDir ("settings-audit.attempt" + $attempt + ".log")) -Force
                    }
                }
                if ($flakySignature) {
                    if (Test-Path -LiteralPath (Join-Path $regDir "data/display.json")) { Remove-Item -LiteralPath (Join-Path $regDir "data/display.json") -Force }
                    Write-Output ("REGRESSION_RETRY " + $audit + " after known timing-sensitive rollback signature (attempt " + $attempt + ")")
                    continue
                }
                throw ("Isolated audit failed: " + $audit + " exit=" + $auditExit)
            }
            if ($auditExit -ne 0) { throw ("Isolated audit failed: " + $audit + " exit=" + $auditExit) }
        }
        $dpiLog = Join-Path $regDir "dpi-window.log"
        if (-not (Test-Path -LiteralPath $dpiLog -PathType Leaf)) { throw "dpi-window.log missing after /dpiaudit" }
        $dpiText = Get-Content -LiteralPath $dpiLog -Raw -Encoding UTF8
        if ($dpiText -notmatch 'startup .*valid=True' -or $dpiText -notmatch 'minimum-en .*valid=True') { throw "dpi-window.log lacks startup/minimum-en valid=True" }
        if ($dpiText -match 'valid=False') { throw "dpi-window.log contains valid=False" }
        $settingsLog = Join-Path $regDir "settings-audit.log"
        if (-not (Test-Path -LiteralPath $settingsLog -PathType Leaf)) { throw "settings-audit.log missing after /settingsaudit" }
        $settingsText = Get-Content -LiteralPath $settingsLog -Raw -Encoding UTF8
        if ($settingsText -notmatch '(?m)^PASS\s*$' -and $settingsText -notmatch 'PASS') { throw "settings-audit.log does not contain PASS" }
        if ($settingsText -match '(?m)FAIL ') { throw "settings-audit.log contains FAIL" }
        $regResults["dpi_window_log"] = $dpiLog
        $regResults["settings_audit_log"] = $settingsLog
        Write-Output ("REGRESSION_LOGS dpi=" + $dpiLog + " settings=" + $settingsLog)
    } finally {
        if ($null -eq $oldReq) { Remove-Item Env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY -ErrorAction SilentlyContinue } else { $env:WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY = $oldReq }
        if ($null -eq $oldPriv) { Remove-Item Env:WARNERD_UNRELEASED_DLC_FILE -ErrorAction SilentlyContinue } else { $env:WARNERD_UNRELEASED_DLC_FILE = $oldPriv }
    }
    $results["regression"] = $regResults

    $rootExeExistedFinal = Test-Path -LiteralPath $rootExe -PathType Leaf
    $rootExeShaFinal = if ($rootExeExistedFinal) { Get-Sha256Hex $rootExe } else { "" }
    if ($rootExeExistedBefore -ne $rootExeExistedFinal -or $rootExeShaBefore -ne $rootExeShaFinal) { throw "Root WARNerd.exe changed during verification" }
    $dirtyEnd = @(& git -C $root status --porcelain --untracked-files=normal)
    if ($LASTEXITCODE -ne 0 -or $dirtyEnd.Count -ne 0) { throw "Worktree became dirty during verification (residue): $($dirtyEnd -join '; ')" }
    $results["finished_utc"] = [DateTime]::UtcNow.ToString("o")
    $results["result"] = "PASS"
    $summaryPath = Join-Path $verifyDir "summary.json"
    [IO.File]::WriteAllText($summaryPath, ($results | ConvertTo-Json -Depth 10), $utf8)
    Write-Output ("W104C_BE_VERIFY=PASS run=" + $RunId + " summary=" + $summaryPath + " log=" + $mainLog)
}
catch {
    $script:exitCode = 1
    $message = [string]$_
    if ($_.Exception -ne $null -and $_.Exception.Message) { $message = $_.Exception.Message }
    Write-Output ("W104C_BE_VERIFY=FAIL " + $message)
    try { [IO.File]::AppendAllText($mainLog, ("W104C_BE_VERIFY=FAIL " + $message + "`r`n"), $utf8) } catch { }
}
finally {
    try { Stop-Transcript | Out-Null } catch { }
}
if ($script:exitCode -ne 0) { exit 1 }
exit 0
