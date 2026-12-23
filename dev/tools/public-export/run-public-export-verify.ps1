$ErrorActionPreference = 'Stop'

$script:root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
Set-Location -LiteralPath $script:root
$script:utf8 = New-Object System.Text.UTF8Encoding($false)
$script:runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ', [Globalization.CultureInfo]::InvariantCulture) + '-' + $PID
$script:runDir = Join-Path 'dev\out\runs' ('W1-04A-verify-' + $script:runId)
New-Item -ItemType Directory -Force -Path $script:runDir | Out-Null
$script:logPath = Join-Path $script:runDir 'verify.log'
$script:logDisplay = ($script:runDir -replace '\\', '/') + '/verify.log'
[IO.File]::WriteAllText($script:logPath, '', $script:utf8)
$script:negativeCases = 0

function Log([string]$line) {
    [IO.File]::AppendAllText($script:logPath, $line + "`n", $script:utf8)
    Write-Output $line
}

function Fail([string]$message) {
    throw ('W1_04A_ASSERT:' + $message)
}

function Get-Sha256Bytes([byte[]]$bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash($bytes)
        return ([BitConverter]::ToString($hash).Replace('-', '').ToLowerInvariant())
    } finally { $sha.Dispose() }
}

function Get-Sha256File([string]$path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $fs = [IO.File]::OpenRead($path)
    try { $hash = $sha.ComputeHash($fs); return ([BitConverter]::ToString($hash).Replace('-', '').ToLowerInvariant()) }
    finally { $fs.Dispose(); $sha.Dispose() }
}

function Invoke-Tool([string]$file, [string[]]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $file
    $psi.WorkingDirectory = $script:root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $script:utf8
    $psi.StandardErrorEncoding = $script:utf8
    $quoted = @()
    foreach ($a in $arguments) {
        if ($a -match '[\s"]') { $quoted += ('"' + ($a -replace '"', '\"') + '"') } else { $quoted += $a }
    }
    $psi.Arguments = ($quoted -join ' ')
    $p = [System.Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEnd()
    $err = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    return [pscustomobject]@{ ExitCode = $p.ExitCode; StdOut = $out; StdErr = $err }
}

function Get-CompilerResult([string]$label, [string]$exeOut, [string[]]$compileArgs) {
    $all = @('/nologo', '/target:exe', '/warn:4', '/codepage:65001', ('/out:' + $exeOut)) + $compileArgs
    $r = Invoke-Tool $script:csc $all
    $text = $r.StdOut + "`n" + $r.StdErr
    $warnings = ([regex]::Matches($text, '\bwarning CS\d+')).Count
    $errors = ([regex]::Matches($text, '\berror CS\d+')).Count
    if ($r.ExitCode -ne 0 -or $warnings -ne 0 -or $errors -ne 0) {
        Fail ("compile_" + $label + "_exit_$($r.ExitCode)_warnings_$warnings_errors_$errors")
    }
    Log ("compile_" + $label + "=OK exit=0 errors=0 warnings=0")
}

function Get-GitBlobBytes([string]$spec) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.WorkingDirectory = $script:root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.Arguments = 'cat-file blob ' + $spec
    $p = [System.Diagnostics.Process]::Start($psi)
    $ms = New-Object System.IO.MemoryStream
    $p.StandardOutput.BaseStream.CopyTo($ms)
    $err = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) { Fail 'git_blob_materialize' }
    return $ms.ToArray()
}

function Get-ErrorCode($result) {
    try {
        $j = $result.StdErr | ConvertFrom-Json
        if ($j -and $j.error) { return [string]$j.error.code }
    } catch { }
    return 'UNPARSED'
}

function Get-ExportArgs([string]$outDir) {
    $a = @('export', '--snapshot', $script:snapshotPath, '--deckdata', $script:deckPath,
        '--policy-dir', $script:policyDir, '--output-dir', $outDir,
        '--dataset-version', 'public-dataset-001', '--generated-at-utc', '2026-12-23T00:00:00Z')
    if ($script:metaPath) { $a += @('--weapon-metadata', $script:metaPath) }
    return $a
}

function Assert-ErrorSanitized($result, [string]$label, [int]$expectedExit, [string]$expectedCode) {
    if ($result.ExitCode -ne $expectedExit) { Fail ($label + '_exit_' + $result.ExitCode + '_expected_' + $expectedExit) }
    if ($result.StdOut.Trim().Length -ne 0) { Fail ($label + '_stdout_not_empty') }
    $errText = $result.StdErr.Trim()
    $j = $null
    try { $j = $errText | ConvertFrom-Json } catch { Fail ($label + '_stderr_not_json') }
    $topKeys = @($j.PSObject.Properties.Name)
    $errKeys = @($j.error.PSObject.Properties.Name)
    if ($topKeys.Count -ne 2 -or $errKeys.Count -ne 2 -or $j.ok -ne $false -or [string]$j.error.code -ne $expectedCode -or [string]::IsNullOrWhiteSpace([string]$j.error.message)) {
        Fail ($label + '_error_shape')
    }
    if ($errText -match '[A-Za-z]:[\\/]' -or $errText -match '(?i)exception' -or $errText -match '(?i)\bat\s+[A-Za-z0-9_.]+\(' -or $errText.Contains("`r")) {
        Fail ($label + '_error_not_sanitized')
    }
}

function Assert-Negative([string]$label, [string[]]$cliArgs, [int]$expectedExit, [string]$expectedCode, [string]$outDir, [string]$bundleDir) {
    $r = Invoke-Tool $script:cli $cliArgs
    Assert-ErrorSanitized $r $label $expectedExit $expectedCode
    if ($outDir) {
        if (Test-Path -LiteralPath $outDir) { Fail ($label + '_output_residue') }
    }
    if ($bundleDir) {
        if (-not (Test-Path -LiteralPath $bundleDir)) { Fail ($label + '_bundle_missing') }
    }
    $script:negativeCases++
    Log ('negative_' + $label + '=PASS exit=' + $expectedExit + ' code=' + $expectedCode + ' output_absent=true error_sanitized=true')
}

try {
    $script:csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $script:csc)) { Fail 'csc_missing' }
    $binDir = Join-Path $script:runDir 'bin'
    New-Item -ItemType Directory -Force -Path $binDir | Out-Null
    $script:cli = Join-Path $binDir 'PublicExport.exe'
    $helperExe = Join-Path $binDir 'BuildPublicInput.exe'
    $auditExe = Join-Path $binDir 'AuditPublicBundle.exe'

    Log ('run=' + $script:runId)
    Log ('log=' + $script:logDisplay)

    # Resolve the frozen public policy from committed blobs so Git CRLF checkout conversion cannot alter LF bytes.
    $script:policyDir = Join-Path $script:runDir 'policy-lf'
    New-Item -ItemType Directory -Force -Path $script:policyDir | Out-Null
    $policySpecs = @(
        @('HEAD:data/public/released-divisions.json', 'released-divisions.json'),
        @('HEAD:data/public/division-names.csv', 'division-names.csv'),
        @('HEAD:data/public/division-en-names.csv', 'division-en-names.csv')
    )
    $policyHashes = @{}
    foreach ($spec in $policySpecs) {
        $bytes = Get-GitBlobBytes $spec[0]
        [IO.File]::WriteAllBytes((Join-Path $script:policyDir $spec[1]), $bytes)
        $policyHashes[$spec[1]] = Get-Sha256Bytes $bytes
        if ($bytes.Length -gt 2) {
            $crCount = 0
            foreach ($b in $bytes) { if ($b -eq 13) { $crCount++ } }
            if ($crCount -ne 0) { Fail 'policy_lf_materialize' }
        }
    }
    Log ('public_policy_bytes=LF json_sha256=' + $policyHashes['released-divisions.json'] + ' zh_sha256=' + $policyHashes['division-names.csv'] + ' en_sha256=' + $policyHashes['division-en-names.csv'])

    $commonSources = @(
        'dev\core\WARNOPatchNotes.cs', 'dev\core\PatchNotesTldr.cs', 'dev\core\PatchDiffJson.cs',
        'dev\core\PatchDiffCache.cs', 'dev\core\SnapshotIO.cs', 'dev\core\CacheIO.cs',
        'dev\tools\public-export\PublicExportJson.cs', 'dev\tools\public-export\BuildPublicInput.cs'
    )
    $helperRes = @(
        ('/resource:' + $script:policyDir + '\released-divisions.json,public.released.divisions.json'),
        ('/resource:' + $script:policyDir + '\division-names.csv,public.division.names.csv'),
        ('/resource:' + $script:policyDir + '\division-en-names.csv,public.division.en.names.csv'),
        '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:System.Web.Extensions.dll'
    )
    Get-CompilerResult 'input_helper' $helperExe ($helperRes + $commonSources)

    $cliSources = @(
        'dev\tools\public-export\PublicExportJson.cs', 'dev\tools\public-export\PublicExportModel.cs',
        'dev\tools\public-export\PublicExportPolicy.cs', 'dev\tools\public-export\PublicExportSnapshot.cs',
        'dev\tools\public-export\PublicExportDeck.cs', 'dev\tools\public-export\PublicExportBuilder.cs',
        'dev\tools\public-export\PublicExportSerializer.cs', 'dev\tools\public-export\PublicExportValidator.cs',
        'dev\tools\public-export\PublicExportBundle.cs', 'dev\tools\public-export\PublicExportWeaponMeta.cs',
        'dev\tools\public-export\PublicExport.cs'
    )
    Get-CompilerResult 'public_export' $script:cli (@('/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll') + $cliSources)
    Get-CompilerResult 'independent_audit' $auditExe @('/r:System.Web.Extensions.dll', 'dev\tools\public-export\AuditPublicBundle.cs')

    # Try the shared public cache first; when its latest Stable predates the 79-division policy,
    # materialize a pure-public snapshot from the named public Stable source into this ignored run directory.
    $script:snapshotPath = $null
    $script:deckPath = $null
    $script:metaPath = $null
    $inputSource = ''
    $cacheDir = [IO.Path]::GetFullPath((Join-Path $script:root '..\WARNerd\cache'))
    if (Test-Path -LiteralPath $cacheDir) {
        $candidates = @(Get-ChildItem -LiteralPath $cacheDir -Filter '*_Stable.json' -File | Sort-Object Name -Descending)
        if ($candidates.Count -gt 0) {
            $cand = $candidates[0]
            $candZip = [IO.Path]::ChangeExtension($cand.FullName, '.deckdata.zip')
            if (Test-Path -LiteralPath $candZip) {
                $probeOut = Join-Path $script:runDir 'cache-probe'
                $probeArgs = @('export', '--snapshot', $cand.FullName, '--deckdata', $candZip,
                    '--policy-dir', $script:policyDir, '--output-dir', $probeOut,
                    '--dataset-version', 'public-dataset-001', '--generated-at-utc', '2026-12-23T00:00:00Z')
                $probe = Invoke-Tool $script:cli $probeArgs
                $probeCode = ''
                if ($probe.ExitCode -eq 0) { $probeCode = 'OK' } else { $probeCode = Get-ErrorCode $probe }
                Log ('cache_probe snapshot=' + $cand.Name + ' exit=' + $probe.ExitCode + ' code=' + $probeCode)
                if ($probe.ExitCode -eq 0) {
                    $script:snapshotPath = $cand.FullName
                    $script:deckPath = $candZip
                    $inputSource = 'public_cache:' + $cand.BaseName
                } else {
                    if (Test-Path -LiteralPath $probeOut) { Remove-Item -LiteralPath $probeOut -Recurse -Force }
                }
            }
        }
    }
    if (-not $script:snapshotPath) {
        $stableRel = '..\SteamLibrary\steamapps\common\WARNO\Mods\20261221v1_Stable'
        if ($env:WARNERD_PUBLIC_STABLE_DIR) { $stableRel = $env:WARNERD_PUBLIC_STABLE_DIR }
        $stableDir = [IO.Path]::GetFullPath((Join-Path $script:root $stableRel))
        if (-not (Test-Path -LiteralPath $stableDir -PathType Container)) { Fail 'public_stable_missing' }
        $inputDir = Join-Path $script:runDir 'input'
        New-Item -ItemType Directory -Force -Path $inputDir | Out-Null
        $script:snapshotPath = Join-Path $inputDir '20261221v1_Stable.json'
        $script:deckPath = Join-Path $inputDir '20261221v1_Stable.deckdata.zip'
        $script:metaPath = Join-Path $inputDir 'weapons-meta.json'
        $built = Invoke-Tool $helperExe @($stableDir, $script:snapshotPath, $script:deckPath, $script:metaPath)
        if ($built.ExitCode -ne 0) { Fail ('public_input_build_exit_' + $built.ExitCode) }
        Log ('public_input=' + $built.StdOut.Trim())
        $inputSource = 'public_stable:' + (Split-Path $stableDir -Leaf)
    }
    Log ('input_source=' + $inputSource)

    $outA = Join-Path $script:runDir 'bundle-a'
    $outB = Join-Path $script:runDir 'bundle-b'
    $runA = Invoke-Tool $script:cli (Get-ExportArgs $outA)
    if ($runA.ExitCode -ne 0) { Fail ('export_a_exit_' + $runA.ExitCode + '_' + (Get-ErrorCode $runA)) }
    $summaryA = $runA.StdOut | ConvertFrom-Json
    if ($summaryA.ok -ne $true -or $summaryA.mode -ne 'export' -or $summaryA.divisionCount -ne 79 -or $summaryA.dlcCount -ne 16 -or $summaryA.unitCount -le 0) {
        Fail 'export_a_summary'
    }
    Log ('export_a=PASS divisions=' + $summaryA.divisionCount + ' dlcs=' + $summaryA.dlcCount + ' units=' + $summaryA.unitCount + ' weapons=' + $summaryA.weaponMountCount + ' ammunition=' + $summaryA.ammunitionCount + ' missiles=' + $summaryA.missileCount)

    $runB = Invoke-Tool $script:cli (Get-ExportArgs $outB)
    if ($runB.ExitCode -ne 0) { Fail ('export_b_exit_' + $runB.ExitCode + '_' + (Get-ErrorCode $runB)) }
    $same = $true
    $fileNames = @('manifest.json', 'units.json', 'codec-map.json')
    foreach ($name in $fileNames) {
        $pa = Join-Path $outA $name
        $pb = Join-Path $outB $name
        if ((Get-Sha256File $pa) -ne (Get-Sha256File $pb) -or (Get-Item -LiteralPath $pa).Length -ne (Get-Item -LiteralPath $pb).Length) { $same = $false }
    }
    if (-not $same) { Fail 'fixed_clock_not_byte_reproducible' }
    Log 'fixed_clock_reproducibility=PASS byte_identical=true files=3'

    $verifyA = Invoke-Tool $script:cli @('verify', '--dir', $outA)
    if ($verifyA.ExitCode -ne 0) { Fail ('verify_a_exit_' + $verifyA.ExitCode + '_' + (Get-ErrorCode $verifyA)) }
    Log 'cli_verify_a=PASS'

    $auditA = Invoke-Tool $auditExe @($outA, $script:snapshotPath)
    if ($auditA.ExitCode -ne 0 -or -not $auditA.StdOut.Trim().StartsWith('AUDIT_PASS ')) { Fail ('independent_audit_a_' + $auditA.ExitCode) }
    Log ('independent_audit_a=' + $auditA.StdOut.Trim())

    $auditB = Invoke-Tool $auditExe @($outB, $script:snapshotPath)
    if ($auditB.ExitCode -ne 0 -or -not $auditB.StdOut.Trim().StartsWith('AUDIT_PASS ')) { Fail ('independent_audit_b_' + $auditB.ExitCode) }
    Log ('independent_audit_b=' + $auditB.StdOut.Trim())
    $extPattern = 'splashSuppressNonEmpty=(\d+) dispersionMinNonEmpty=(\d+) dispersionMaxNonEmpty=(\d+) expectedSplashSuppressNonEmpty=(\d+) expectedDispersionMinNonEmpty=(\d+) expectedDispersionMaxNonEmpty=(\d+) inputAmmoExtensionsChecked=1'
    $extA = [regex]::Match($auditA.StdOut.Trim(), $extPattern)
    $extB = [regex]::Match($auditB.StdOut.Trim(), $extPattern)
    if (-not $extA.Success -or -not $extB.Success) { Fail 'ammo_extensions_audit_counts_missing' }
    if ($extA.Groups[1].Value -ne $extB.Groups[1].Value -or $extA.Groups[2].Value -ne $extB.Groups[2].Value -or $extA.Groups[3].Value -ne $extB.Groups[3].Value) {
        Fail 'ammo_extensions_audit_counts_not_reproducible'
    }
    Log ('ammo_extensions_nonempty splashSuppress=' + $extA.Groups[1].Value + '/' + $summaryA.ammunitionCount + ' dispersionMin=' + $extA.Groups[2].Value + '/' + $summaryA.ammunitionCount + ' dispersionMax=' + $extA.Groups[3].Value + '/' + $summaryA.ammunitionCount + ' expectedSplashSuppress=' + $extA.Groups[4].Value + ' expectedDispersionMin=' + $extA.Groups[5].Value + ' expectedDispersionMax=' + $extA.Groups[6].Value + ' inputConsistency=true')

    # Independent manifest size/SHA-256 recomputation (no exporter validator reuse).
    $manifestText = [IO.File]::ReadAllText((Join-Path $outA 'manifest.json'), $script:utf8)
    $manifest = $manifestText | ConvertFrom-Json
    if (@($manifest.files).Count -ne 2) { Fail 'manifest_files_count_recompute' }
    foreach ($f in $manifest.files) {
        $p = Join-Path $outA ([string]$f.path)
        $actualLen = (Get-Item -LiteralPath $p).Length
        $actualHash = Get-Sha256File $p
        if ($actualLen -ne [long]$f.sizeBytes -or $actualHash -ne [string]$f.sha256) { Fail ('manifest_recompute_' + [string]$f.path) }
    }
    $manifestHash = Get-Sha256File (Join-Path $outA 'manifest.json')
    if ($manifestHash -ne [string]$summaryA.manifestSha256) { Fail 'manifest_summary_hash' }
    Log ('manifest_independent_recompute=PASS sizeBytes=' + (Get-Item -LiteralPath (Join-Path $outA 'manifest.json')).Length + ' sha256=' + $manifestHash)

    # Negative matrix: policy missing/corrupt/synthetic key, source pollution filter, mapping conflict,
    # hard-size limit, missing structural input, and integrity size/hash tamper.
    $negDir = Join-Path $script:runDir 'negative'
    New-Item -ItemType Directory -Force -Path $negDir | Out-Null
    $goodSnap = $script:snapshotPath
    $goodDeck = $script:deckPath
    $goodMeta = $script:metaPath
    $datasetFixed = @('--dataset-version', 'public-dataset-001', '--generated-at-utc', '2026-12-23T00:00:00Z')

    $pm = Join-Path $negDir 'policy-missing'
    Copy-Item -LiteralPath $script:policyDir -Destination $pm -Recurse
    Remove-Item -LiteralPath (Join-Path $pm 'division-en-names.csv') -Force
    $pmOut = Join-Path $negDir 'out-policy-missing'
    $argsPm = @('export', '--snapshot', $goodSnap, '--deckdata', $goodDeck, '--policy-dir', $pm, '--output-dir', $pmOut) + $datasetFixed
    Assert-Negative 'policy_missing' $argsPm 3 'POLICY_FAIL_CLOSED' $pmOut ''

    $pc = Join-Path $negDir 'policy-corrupt'
    Copy-Item -LiteralPath $script:policyDir -Destination $pc -Recurse
    $pcJsonPath = Join-Path $pc 'released-divisions.json'
    $pcText = [IO.File]::ReadAllText($pcJsonPath, $script:utf8)
    $pcText2 = $pcText.Replace('"releasedDivisionCount": 79', '"releasedDivisionCount": 78')
    if ($pcText2 -eq $pcText) { Fail 'policy_corrupt_fixture' }
    [IO.File]::WriteAllText($pcJsonPath, $pcText2, $script:utf8)
    $pcOut = Join-Path $negDir 'out-policy-corrupt'
    $argsPc = @('export', '--snapshot', $goodSnap, '--deckdata', $goodDeck, '--policy-dir', $pc, '--output-dir', $pcOut) + $datasetFixed
    Assert-Negative 'policy_corrupt' $argsPc 3 'POLICY_FAIL_CLOSED' $pcOut ''

    $ps = Join-Path $negDir 'policy-synthetic-key'
    Copy-Item -LiteralPath $script:policyDir -Destination $ps -Recurse
    [IO.File]::AppendAllText((Join-Path $ps 'division-en-names.csv'), "TEST_UNLISTED_0001,PLACEHOLDER`n", $script:utf8)
    $psOut = Join-Path $negDir 'out-policy-synthetic-key'
    $argsPs = @('export', '--snapshot', $goodSnap, '--deckdata', $goodDeck, '--policy-dir', $ps, '--output-dir', $psOut) + $datasetFixed
    Assert-Negative 'policy_synthetic_unlisted_key' $argsPs 3 'POLICY_FAIL_CLOSED' $psOut ''

    $pollSnap = Join-Path $negDir 'source-synthetic-unlisted.json'
    $sourceText = [IO.File]::ReadAllText($goodSnap, $script:utf8)
    $pollText = $sourceText.Replace('"units":[', '"units":[{"i":"TEST_UNLISTED_0001","n":"TEST_UNLISTED_0001"},')
    $pollText = $pollText.Replace('"tokens":{', '"tokens":{"TEST_UNLISTED_0001":"TEST_UNLISTED_0001",')
    if ($pollText -eq $sourceText) { Fail 'source_pollution_fixture' }
    [IO.File]::WriteAllText($pollSnap, $pollText, $script:utf8)
    $pollOut = Join-Path $negDir 'out-source-pollution'
    $pollArgs = @('export', '--snapshot', $pollSnap, '--deckdata', $goodDeck, '--policy-dir', $script:policyDir, '--output-dir', $pollOut) + $datasetFixed
    $pollRun = Invoke-Tool $script:cli $pollArgs
    if ($pollRun.ExitCode -ne 0) { Fail ('synthetic_source_export_exit_' + $pollRun.ExitCode) }
    foreach ($name in $fileNames) {
        $txt = [IO.File]::ReadAllText((Join-Path $pollOut $name), $script:utf8)
        if ($txt.IndexOf('TEST_UNLISTED_0001', [StringComparison]::Ordinal) -ge 0) { Fail ('synthetic_source_leaken_in_' + $name) }
    }
    $pollSummary = $pollRun.StdOut | ConvertFrom-Json
    if ($pollSummary.divisionCount -ne 79 -or $pollSummary.unitCount -ne $summaryA.unitCount) { Fail 'synthetic_source_projection_count' }
    $script:negativeCases++
    Log 'negative_synthetic_unlisted_source_projection=PASS exit=0 filtered=true output_clean=true'

    $conflictZip = Join-Path $negDir 'mapping-conflict.deckdata.zip'
    Copy-Item -LiteralPath $goodDeck -Destination $conflictZip
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::Open($conflictZip, [IO.Compression.ZipArchiveMode]::Update)
    try {
        $entry = $zip.GetEntry('Decks/DeckSerializer.ndf')
        if ($null -eq $entry) { Fail 'mapping_conflict_entry' }
        $reader = New-Object IO.StreamReader($entry.Open(), $script:utf8)
        $serText = $reader.ReadToEnd()
        $reader.Dispose()
        $unitIndex = $serText.IndexOf('UnitIds', [StringComparison]::Ordinal)
        if ($unitIndex -lt 0) { Fail 'mapping_conflict_layout' }
        $open = $serText.IndexOf('[', $unitIndex)
        if ($open -lt 0) { Fail 'mapping_conflict_layout' }
        $serText2 = $serText.Substring(0, $open + 1) + "`n        (Descriptor_Unit_FOB_BEL, 16000000)," + $serText.Substring($open + 1)
        $entry.Delete()
        $newEntry = $zip.CreateEntry('Decks/DeckSerializer.ndf')
        $writer = New-Object IO.StreamWriter($newEntry.Open(), $script:utf8)
        $writer.Write($serText2)
        $writer.Dispose()
    } finally { $zip.Dispose() }
    $conflictOut = Join-Path $negDir 'out-mapping-conflict'
    $argsConflict = @('export', '--snapshot', $goodSnap, '--deckdata', $conflictZip, '--policy-dir', $script:policyDir, '--output-dir', $conflictOut) + $datasetFixed
    Assert-Negative 'mapping_conflict' $argsConflict 3 'POLICY_FAIL_CLOSED' $conflictOut ''

    $limitOut = Join-Path $negDir 'out-payload-limit'
    $argsLimit = @('export', '--snapshot', $goodSnap, '--deckdata', $goodDeck, '--policy-dir', $script:policyDir, '--output-dir', $limitOut, '--max-units-bytes', '1024') + $datasetFixed
    Assert-Negative 'payload_limit' $argsLimit 5 'PAYLOAD_TOO_LARGE' $limitOut ''

    $missingSnap = Join-Path $negDir 'missing-snapshot.json'
    $missingOut = Join-Path $negDir 'out-missing-snapshot'
    $argsMissing = @('export', '--snapshot', $missingSnap, '--deckdata', $goodDeck, '--policy-dir', $script:policyDir, '--output-dir', $missingOut) + $datasetFixed
    Assert-Negative 'missing_snapshot' $argsMissing 2 'CONTRACT_SCHEMA_INVALID' $missingOut ''

    $tamperSizeDir = Join-Path $negDir 'tamper-size'
    Copy-Item -LiteralPath $outA -Destination $tamperSizeDir -Recurse
    $appendPath = Join-Path $tamperSizeDir 'units.json'
    $fs = [IO.File]::Open($appendPath, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { $fs.WriteByte([byte]120) } finally { $fs.Dispose() }
    Assert-Negative 'tamper_size' @('verify', '--dir', $tamperSizeDir) 4 'INTEGRITY_SIZE_MISMATCH' '' $tamperSizeDir

    $tamperHashDir = Join-Path $negDir 'tamper-hash'
    Copy-Item -LiteralPath $outA -Destination $tamperHashDir -Recurse
    $tamperHashPath = Join-Path $tamperHashDir 'units.json'
    $tb = [IO.File]::ReadAllBytes($tamperHashPath)
    $latin1 = [Text.Encoding]::GetEncoding(28591)
    $tbText = $latin1.GetString($tb)
    $unitPos = $tbText.IndexOf('Unit_', [StringComparison]::Ordinal)
    if ($unitPos -lt 0) { Fail 'tamper_hash_fixture' }
    $tb[$unitPos] = [byte][char]'X'
    [IO.File]::WriteAllBytes($tamperHashPath, $tb)
    Assert-Negative 'tamper_hash' @('verify', '--dir', $tamperHashDir) 4 'INTEGRITY_HASH_MISMATCH' '' $tamperHashDir

    $stagingResidue = @(Get-ChildItem -LiteralPath $script:runDir -Directory -Recurse -Filter '*.staging-*' -ErrorAction SilentlyContinue)
    if ($stagingResidue.Count -ne 0) { Fail 'staging_residue' }
    foreach ($failedOut in @($pmOut, $pcOut, $psOut, $conflictOut, $limitOut, $missingOut)) {
        if (Test-Path -LiteralPath $failedOut) { Fail 'failed_output_residue' }
    }
    Log 'failed_output_residue=0 staging_residue=0'

    $manifestSize = (Get-Item -LiteralPath (Join-Path $outA 'manifest.json')).Length
    $unitsSize = (Get-Item -LiteralPath (Join-Path $outA 'units.json')).Length
    $codecSize = (Get-Item -LiteralPath (Join-Path $outA 'codec-map.json')).Length
    Log ('W1_04A_VERIFY=PASS divisions=79 dlcs=16 units=' + $summaryA.unitCount + ' weapons=' + $summaryA.weaponMountCount + ' ammunition=' + $summaryA.ammunitionCount + ' missiles=' + $summaryA.missileCount + ' negativeCases=' + $script:negativeCases)
    Log ('artifacts manifestBytes=' + $manifestSize + ' unitsBytes=' + $unitsSize + ' codecMapBytes=' + $codecSize + ' manifestSha256=' + $summaryA.manifestSha256 + ' unitsSha256=' + $summaryA.unitsSha256 + ' codecMapSha256=' + $summaryA.codecMapSha256)
    Log ('verify_log=' + $script:logDisplay)
    exit 0
}
catch {
    $reason = $_.Exception.Message
    if ($reason -notmatch '^W1_04A_ASSERT:' -and $reason -notmatch '^[A-Za-z0-9_@.:=-]+$') { $reason = 'unexpected_runtime_error' }
    if ($reason.Length -gt 240) { $reason = $reason.Substring(0, 240) }
    Log ('W1_04A_VERIFY=FAIL reason=' + $reason)
    Log ('verify_log=' + $script:logDisplay)
    exit 1
}
