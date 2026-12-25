$ErrorActionPreference = 'Stop'

$script:root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
Set-Location -LiteralPath $script:root
$script:utf8 = New-Object System.Text.UTF8Encoding($false)
$script:runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ', [Globalization.CultureInfo]::InvariantCulture) + '-' + $PID
$script:runRel = 'dev/out/runs/W1-06A-verify-' + $script:runId
$script:runDir = Join-Path $script:root ('dev\out\runs\W1-06A-verify-' + $script:runId)
New-Item -ItemType Directory -Force -Path $script:runDir | Out-Null
$script:logRel = $script:runRel + '/verify.log'
$script:logPath = Join-Path $script:runDir 'verify.log'
[IO.File]::WriteAllText($script:logPath, '', $script:utf8)
$script:summary = [ordered]@{}
$script:exitCode = 1

function Sanitize([string]$text) {
    if ($null -eq $text) { return '' }
    $s = $text.Replace($script:root, '<worktree>').Replace($script:root.Replace('\','/'), '<worktree>')
    $s = $s -replace '(?i)[A-Za-z]:\\[^\s"'']+', '<local-path>'
    return $s
}

function Log([string]$line) {
    [IO.File]::AppendAllText($script:logPath, $line + "`n", $script:utf8)
    Write-Output $line
}

function Fail([string]$reason) {
    throw (New-Object System.Exception ('W106A_VERIFY:' + $reason))
}

function Quote-Arg([string]$arg) {
    if ($arg.Length -eq 0) { return '""' }
    if ($arg -notmatch '[\s"]') { return $arg }
    return '"' + ($arg -replace '"', '\"') + '"'
}

function Invoke-Tool([string]$file, [string[]]$arguments, [int]$maxWaitMs = 300000) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $file
    $psi.WorkingDirectory = $script:root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $script:utf8
    $psi.StandardErrorEncoding = $script:utf8
    $psi.Arguments = (($arguments | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    if (-not $p.Start()) { Fail 'process_start_failed' }
    try {
        $errTask = $p.StandardError.ReadToEndAsync()
        $out = $p.StandardOutput.ReadToEnd()
        if (-not $p.WaitForExit($maxWaitMs)) {
            try { $p.Kill() } catch { }
            Fail 'process_timeout'
        }
        $p.WaitForExit()
        $err = $errTask.GetAwaiter().GetResult()
        return [pscustomobject]@{ ExitCode = $p.ExitCode; StdOut = $out; StdErr = $err }
    } finally { $p.Dispose() }
}

function Invoke-Compiler([string]$label, [string]$outFile, [string[]]$sources, [string[]]$extra) {
    $all = @('/nologo', '/target:exe', '/warn:4', '/codepage:65001', ('/out:' + $outFile)) + $extra + $sources
    $r = Invoke-Tool $script:csc $all
    $text = $r.StdOut + "`n" + $r.StdErr
    $warnings = ([regex]::Matches($text, 'warning CS\d+')).Count
    $errors = ([regex]::Matches($text, 'error CS\d+')).Count
    if ($r.ExitCode -ne 0 -or $warnings -ne 0 -or $errors -ne 0) {
        if ($text.Trim().Length -gt 0) { Log ('compile_' + $label + '_output=' + (Sanitize $text.Trim())) }
        Fail ('compile_' + $label + '_exit_' + $r.ExitCode + '_warnings_' + $warnings + '_errors_' + $errors)
    }
    Log ('compile_' + $label + '=PASS exit=0 errors=0 warnings=0')
}

function Get-Sha256Hex([byte[]]$bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        return ([BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant())
    } finally { $sha.Dispose() }
}

function Get-GitBlobBytes([string]$spec) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.WorkingDirectory = $script:root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.Arguments = 'cat-file blob ' + (Quote-Arg $spec)
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    if (-not $p.Start()) { Fail 'git_blob_start' }
    try {
        $ms = New-Object System.IO.MemoryStream
        try {
            $errTask = $p.StandardError.ReadToEndAsync()
            $p.StandardOutput.BaseStream.CopyTo($ms)
            $p.WaitForExit()
            $null = $errTask.GetAwaiter().GetResult()
            if ($p.ExitCode -ne 0) { Fail 'git_blob_materialize' }
            return $ms.ToArray()
        } finally { $ms.Dispose() }
    } finally { $p.Dispose() }
}

function Get-ErrorCode($result) {
    try {
        $j = $result.StdErr | ConvertFrom-Json
        if ($j -and $j.error) { return [string]$j.error.code }
    } catch { }
    return 'UNPARSED'
}

try {
    Log ('run=' + $script:runId)
    Log ('verify_log=' + $script:logRel)
    $script:csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $script:csc -PathType Leaf)) { Fail 'csc_missing' }
    $nodeCmd = Get-Command node -ErrorAction SilentlyContinue
    if (-not $nodeCmd) { Fail 'node_missing' }
    $nodeExe = $nodeCmd.Source
    $nodeVersion = (Invoke-Tool $nodeExe @('--version')).StdOut.Trim()
    Log ('tools=node:' + $nodeVersion + ' csc:net48')

    $binDir = Join-Path $script:runDir 'bin'
    $inputDir = Join-Path $script:runDir 'input'
    $policyDir = Join-Path $script:runDir 'policy-lf'
    New-Item -ItemType Directory -Force -Path $binDir, $inputDir, $policyDir | Out-Null

    # Public export inputs are materialized only from raw committed public policy bytes.
    $policySpecs = @(
        @('HEAD:data/public/released-divisions.json', 'released-divisions.json'),
        @('HEAD:data/public/division-names.csv', 'division-names.csv'),
        @('HEAD:data/public/division-en-names.csv', 'division-en-names.csv')
    )
    $hashes = @{}
    foreach ($spec in $policySpecs) {
        $bytes = Get-GitBlobBytes $spec[0]
        [IO.File]::WriteAllBytes((Join-Path $policyDir $spec[1]), $bytes)
        $hashes[$spec[1]] = Get-Sha256Hex $bytes
    }
    Log ('public_policy_bytes=LF json_sha256=' + $hashes['released-divisions.json'] + ' zh_sha256=' + $hashes['division-names.csv'] + ' en_sha256=' + $hashes['division-en-names.csv'])

    # Compile the already-merged W1-04A public exporter unmodified into the ignored run directory.
    $helperExe = Join-Path $binDir 'BuildPublicInput.exe'
    $publicExe = Join-Path $binDir 'PublicExport.exe'
    $auditExe = Join-Path $binDir 'AuditPublicBundle.exe'
    $helperSources = @(
        'dev\core\WARNOPatchNotes.cs', 'dev\core\PatchNotesTldr.cs', 'dev\core\PatchDiffJson.cs',
        'dev\core\PatchDiffCache.cs', 'dev\core\SnapshotIO.cs', 'dev\core\CacheIO.cs',
        'dev\tools\public-export\PublicExportJson.cs', 'dev\tools\public-export\BuildPublicInput.cs'
    )
    $helperRes = @(
        ('/resource:' + (Join-Path $policyDir 'released-divisions.json') + ',public.released.divisions.json'),
        ('/resource:' + (Join-Path $policyDir 'division-names.csv') + ',public.division.names.csv'),
        ('/resource:' + (Join-Path $policyDir 'division-en-names.csv') + ',public.division.en.names.csv'),
        '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:System.Web.Extensions.dll'
    )
    Invoke-Compiler 'public_input_helper' $helperExe $helperSources $helperRes
    $publicSources = @(
        'dev\tools\public-export\PublicExportJson.cs', 'dev\tools\public-export\PublicExportModel.cs',
        'dev\tools\public-export\PublicExportPolicy.cs', 'dev\tools\public-export\PublicExportSnapshot.cs',
        'dev\tools\public-export\PublicExportDeck.cs', 'dev\tools\public-export\PublicExportBuilder.cs',
        'dev\tools\public-export\PublicExportSerializer.cs', 'dev\tools\public-export\PublicExportValidator.cs',
        'dev\tools\public-export\PublicExportBundle.cs', 'dev\tools\public-export\PublicExportWeaponMeta.cs',
        'dev\tools\public-export\PublicExport.cs'
    )
    Invoke-Compiler 'public_export' $publicExe $publicSources @('/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll')
    Invoke-Compiler 'public_export_audit' $auditExe @('dev\tools\public-export\AuditPublicBundle.cs') @('/r:System.Web.Extensions.dll')

    $stableRel = '..\SteamLibrary\steamapps\common\WARNO\Mods\20261221v1_Stable'
    if ($env:WARNERD_PUBLIC_STABLE_DIR) { $stableRel = $env:WARNERD_PUBLIC_STABLE_DIR }
    $stableDir = [IO.Path]::GetFullPath((Join-Path $script:root $stableRel))
    if ((Split-Path -Leaf $stableDir) -cne '20261221v1_Stable') { Fail 'public_stable_identity_mismatch' }
    if (-not (Test-Path -LiteralPath $stableDir -PathType Container)) { Fail 'public_stable_missing' }
    $snapshot = Join-Path $inputDir '20261221v1_Stable.json'
    $deckData = Join-Path $inputDir '20261221v1_Stable.deckdata.zip'
    $meta = Join-Path $inputDir 'weapons-meta.json'
    $built = Invoke-Tool $helperExe @($stableDir, $snapshot, $deckData, $meta)
    if ($built.ExitCode -ne 0) { Fail ('public_input_build_exit_' + $built.ExitCode) }
    Log ('public_input_source=public_stable:20261221v1_Stable')
    Log ('public_input=' + (Sanitize $built.StdOut.Trim()))

    $bundleDir = Join-Path $script:runDir 'bundle'
    $exportArgs = @('export', '--snapshot', $snapshot, '--deckdata', $deckData, '--policy-dir', $policyDir,
        '--output-dir', $bundleDir, '--dataset-version', 'public-dataset-001',
        '--generated-at-utc', '2026-12-23T00:00:00Z', '--weapon-metadata', $meta)
    $exported = Invoke-Tool $publicExe $exportArgs
    if ($exported.ExitCode -ne 0) { Fail ('public_export_exit_' + $exported.ExitCode + '_' + (Get-ErrorCode $exported)) }
    $exportSummary = $exported.StdOut | ConvertFrom-Json
    if ($exportSummary.ok -ne $true -or $exportSummary.divisionCount -ne 79 -or $exportSummary.unitCount -le 0) { Fail 'public_export_summary' }
    Log ('public_export=PASS divisions=' + $exportSummary.divisionCount + ' dlcs=' + $exportSummary.dlcCount + ' units=' + $exportSummary.unitCount + ' weapons=' + $exportSummary.weaponMountCount + ' ammunition=' + $exportSummary.ammunitionCount + ' missiles=' + $exportSummary.missileCount)
    $verified = Invoke-Tool $publicExe @('verify', '--dir', $bundleDir)
    if ($verified.ExitCode -ne 0) { Fail ('public_export_verify_exit_' + $verified.ExitCode) }
    Log 'public_export_verify=PASS'
    $audit = Invoke-Tool $auditExe @($bundleDir, $snapshot)
    if ($audit.ExitCode -ne 0 -or -not $audit.StdOut.Trim().StartsWith('AUDIT_PASS ', [StringComparison]::Ordinal)) { Fail ('public_export_audit_exit_' + $audit.ExitCode) }
    Log ('public_export_audit=PASS ' + (Sanitize $audit.StdOut.Trim()))

    # Compile our strict CLI and test harnesses with warnings treated as failures.
    $cliExe = Join-Path $binDir 'DeckCodecCli.exe'
    $testsExe = Join-Path $binDir 'DeckCodecTests.exe'
    $common = @('dev\tools\public-export\PublicExportJson.cs', 'dev\tools\deck-codec-golden\DeckCodecEngine.cs')
    Invoke-Compiler 'strict_deck_codec_cli' $cliExe ($common + @('dev\tools\deck-codec-golden\DeckScreener.cs', 'dev\tools\deck-codec-golden\DeckCodecCli.cs')) @()
    Invoke-Compiler 'strict_deck_codec_tests' $testsExe ($common + @('dev\tools\deck-codec-golden\tests\DeckCodecTests.cs')) @()

    $engineReport = Join-Path $script:runDir 'engine-selftest.json'
    $parityFixture = Join-Path $script:runDir 'parity-selftest-fixture.json'
    $eng = Invoke-Tool $testsExe @('--bundle', $bundleDir, '--report', $engineReport, '--real-source', 'dev/src/Program.cs', '--parity-fixture', $parityFixture)
    if ($eng.StdOut.Trim().Length -gt 0) { Log ('engine_stdout=' + (Sanitize $eng.StdOut.Trim())) }
    if ($eng.ExitCode -ne 0) {
        if ($eng.StdErr.Trim().Length -gt 0) { Log ('engine_stderr=' + (Sanitize $eng.StdErr.Trim())) }
        Fail ('engine_selftest_exit_' + $eng.ExitCode)
    }
    $engJson = Get-Content -LiteralPath $engineReport -Raw -Encoding UTF8 | ConvertFrom-Json
    $ed = $engJson.data
    if ($engJson.ok -ne $true -or $ed.allPass -ne $true -or $ed.negativeClassCount -ne 12 -or $ed.negativePassed -ne $ed.negativeCases -or $ed.syntheticBoundaryPassed -ne $ed.syntheticBoundaryCases -or $ed.syntheticBoundaryCases -ne 13 -or $ed.positiveAllPass -ne $true -or $ed.positivePassed -ne $ed.positiveChecks -or $ed.positiveChecks -lt 10 -or $ed.maxGlobalUnitCode -ne 5348 -or $ed.defaultUnitBits -ne 13) { Fail 'engine_selftest_report' }
    if ($ed.real35.bitstream -ne 'PASS' -or $ed.real35.roundTrip -ne 'PASS') { Fail 'real35_bitstream_or_roundtrip' }
    Log ('engine_negative_matrix=PASS classes=12 cases=' + $ed.negativeCases + ' passed=' + $ed.negativePassed)
    Log ('engine_synthetic_boundaries=PASS cases=' + $ed.syntheticBoundaryCases + ' passed=' + $ed.syntheticBoundaryPassed + ' separatedFromReal=true')
    Log ('engine_positive_v110=PASS checks=' + $ed.positivePassed + '/' + $ed.positiveChecks + ' maxGlobalUnitCode=' + $ed.maxGlobalUnitCode + ' defaultUnitBits=' + $ed.defaultUnitBits)
    if ($ed.real35.publicSemantic -eq 'PASS') {
        Log ('real35_bitstream=PASS roundtrip=PASS publicSemantic=PASS cards=' + $ed.real35.cards + ' xpBits=' + $ed.real35.xpBits + ' unitBits=' + $ed.real35.unitBits + ' divisionId=' + $ed.real35.divisionId)
    } else {
        Log ('real35_bitstream=PASS roundtrip=PASS publicSemantic=DIFFERENCE reason=' + $ed.real35.semanticDifference)
    }
    $script:summary['negativeClasses'] = 12
    $script:summary['negativeCases'] = [int]$ed.negativeCases
    $script:summary['syntheticBoundaryCases'] = [int]$ed.syntheticBoundaryCases
    $script:summary['real35Cards'] = [int]$ed.real35.cards
    $script:summary['real35PublicSemantic'] = [string]$ed.real35.publicSemantic

    # Direct CLI failure must have fixed sanitized JSON only and no local path.
    $bad = Invoke-Tool $cliExe @('decode', '--bundle', $bundleDir, '--code', '@@@@')
    if ($bad.ExitCode -ne 2 -or $bad.StdOut.Trim().Length -ne 0) { Fail 'cli_error_exit_or_stdout' }
    $badJson = $bad.StdErr.Trim() | ConvertFrom-Json
    if ($badJson.ok -ne $false -or $badJson.error.code -ne 'DECK_CODEC_INVALID' -or $bad.StdErr -match '[A-Za-z]:[\\/]' -or $bad.StdErr -match '(?i)exception' -or $bad.StdErr -match '(?i) at ') { Fail 'cli_error_sanitized' }
    Log 'cli_error_sanitized=PASS exit=2 code=DECK_CODEC_INVALID top=ok,error only'

    # Public policy binding tamper checks: every mismatch must fail closed with zero data.
    $bindingDir = Join-Path $script:runDir 'policy-binding-selftest'
    $bindingReport = Join-Path $script:runDir 'policy-binding-selftest-report.json'
    $binding = Invoke-Tool $nodeExe @('dev/tools/deck-codec-golden/test/policy-binding-selftest.cjs', '--cli', $cliExe, '--bundle', $bundleDir, '--fixture', $parityFixture, '--out-dir', $bindingDir, '--report', $bindingReport)
    if ($binding.StdOut.Trim().Length -gt 0) { Log ('policy_binding_selftest_stdout=' + (Sanitize $binding.StdOut.Trim())) }
    if ($binding.ExitCode -ne 0) {
        if ($binding.StdErr.Trim().Length -gt 0) { Log ('policy_binding_selftest_stderr=' + (Sanitize $binding.StdErr.Trim())) }
        Fail ('policy_binding_selftest_exit_' + $binding.ExitCode)
    }
    $bindingJson = Get-Content -LiteralPath $bindingReport -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($bindingJson.allPass -ne $true -or $bindingJson.checks -ne 7 -or $bindingJson.passed -ne $bindingJson.checks) { Fail 'policy_binding_selftest_report' }
    Log ('policy_binding_selftest=PASS checks=' + $bindingJson.passed + '/' + $bindingJson.checks + ' fingerprints=true datasetVersion=true specialCodes=true hashSizes=true structuralFailClosed=true')

    # Screen self-test (synthetic/self-test decks are explicitly not counted as real published golden cases).
    $screenDir = Join-Path $script:runDir 'screen-selftest'
    $screenReport = Join-Path $script:runDir 'screen-selftest-report.json'
    $screen = Invoke-Tool $nodeExe @('dev/tools/deck-codec-golden/test/screen-selftest.cjs', '--cli', $cliExe, '--bundle', $bundleDir, '--fixture', $parityFixture, '--out-dir', $screenDir, '--report', $screenReport)
    if ($screen.StdOut.Trim().Length -gt 0) { Log ('screen_selftest_stdout=' + (Sanitize $screen.StdOut.Trim())) }
    if ($screen.ExitCode -ne 0) {
        if ($screen.StdErr.Trim().Length -gt 0) { Log ('screen_selftest_stderr=' + (Sanitize $screen.StdErr.Trim())) }
        Fail ('screen_selftest_exit_' + $screen.ExitCode)
    }
    $screenJson = Get-Content -LiteralPath $screenReport -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($screenJson.allPass -ne $true -or $screenJson.checks -le 0 -or $screenJson.passed -ne $screenJson.checks -or $screenJson.gates -ne 7) { Fail 'screen_selftest_report' }
    Log ('screen_selftest=PASS checks=' + $screenJson.passed + '/' + $screenJson.checks + ' acceptedSelfTestDecks=' + $screenJson.accepted + ' rejected=' + $screenJson.rejected + ' duplicateCode=' + $screenJson.duplicateCode + ' duplicateStructure=' + $screenJson.duplicateStructure + ' candidateCases=' + $screenJson.goldenCases + ' gates=' + $screenJson.gates + ' allGatesPass=falseExplicitSmallSet=true')
    $script:summary['screenChecks'] = [int]$screenJson.checks
    $script:summary['screenRejected'] = [int]$screenJson.rejected
    $script:summary['screenGoldenCases'] = [int]$screenJson.goldenCases
    $script:summary['policyBindingChecks'] = [int]$bindingJson.checks

    # Node + C# parity runner: baseline passes, all five deliberate one-sided mutations must fail non-zero.
    $parityDir = Join-Path $script:runDir 'parity-anti-proof'
    $paritySummary = Join-Path $script:runDir 'parity-selftest-report.json'
    $parity = Invoke-Tool $nodeExe @('dev/tools/deck-codec-golden/test/parity-selftest.cjs', '--runner', 'dev/tools/deck-codec-golden/parity-runner.cjs', '--js-codec', 'dev/tools/deck-codec-golden/test/stub-deck-codec.cjs', '--cs-cli', $cliExe, '--bundle', $bundleDir, '--fixture', $parityFixture, '--out-dir', $parityDir, '--report', $paritySummary)
    if ($parity.StdOut.Trim().Length -gt 0) { Log ('parity_selftest_stdout=' + (Sanitize $parity.StdOut.Trim())) }
    if ($parity.ExitCode -ne 0) {
        if ($parity.StdErr.Trim().Length -gt 0) { Log ('parity_selftest_stderr=' + (Sanitize $parity.StdErr.Trim())) }
        Fail ('parity_selftest_exit_' + $parity.ExitCode)
    }
    $parityJson = Get-Content -LiteralPath $paritySummary -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($parityJson.allPass -ne $true -or $parityJson.passed -ne 6 -or $parityJson.mutationsCaught -ne 5) { Fail 'parity_selftest_report' }
    Log ('parity_selftest=PASS baselineAndMutations=' + $parityJson.passed + '/' + $parityJson.baselineAndMutations + ' mutationsCaught=' + $parityJson.mutationsCaught + ' negativeCasesPerRun=' + $ed.negativeCases + ' stubOnly=true realJsPendingW1-06B=true')
    $script:summary['parityMutationsCaught'] = [int]$parityJson.mutationsCaught
    $script:summary['parityRuns'] = [int]$parityJson.baselineAndMutations

    Log ('W1_06A_VERIFY=PASS negativeClasses=12 negativeCases=' + $ed.negativeCases + ' syntheticBoundaryCases=' + $ed.syntheticBoundaryCases + ' real35Bitstream=PASS real35RoundTrip=PASS real35PublicSemantic=' + $ed.real35.publicSemantic + ' screenChecks=' + $screenJson.checks + ' parityRuns=' + $parityJson.baselineAndMutations + ' parityMutationsCaught=' + $parityJson.mutationsCaught)
    Log ('summary=' + ($script:summary | ConvertTo-Json -Compress))
    Log ('verify_log=' + $script:logRel)
    $script:exitCode = 0
} catch {
    $msg = $_.Exception.Message
    if ($msg -notmatch '^W106A_VERIFY:') { $msg = 'W106A_VERIFY:unexpected_' + $_.Exception.GetType().Name }
    Log ('W1_06A_VERIFY=FAIL reason=' + (Sanitize $msg))
    Log ('verify_log=' + $script:logRel)
    $script:exitCode = 1
} finally {
    # Nothing outside the ignored run directory is written by this harness.
}
exit $script:exitCode
