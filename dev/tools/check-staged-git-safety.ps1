<#
.SYNOPSIS
    WARNerd staged-content safety gate (PowerShell 5.1 compatible, fail-closed).
.DESCRIPTION
    Workflow gate (layer 2), not an OS permission boundary.

    The gate ignores the working tree in Git mode. It snapshots the index into
    a tree object, enumerates the complete NUL-delimited staged change list
    (including deletions, type changes and both halves of renames), and scans
    blob bytes from that exact tree. It binds its verdict to the reviewed tree
    OID and can compare that OID with an actual commit passed to -VerifyCommit.

    Private local path/name patterns and unreleased vocabulary are mandatory
    inputs that must live outside the repository. Approved binary SHA-256
    values and baseline warning exceptions come from -PolicyFile. Baseline
    exceptions match path, rule, line number, exact line hash AND exact
    approved whole-file hash; there are no whole-file governance exemptions.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$RepoDir,
    [Parameter(Mandatory = $true)][string]$AllowlistFile,
    [Parameter(Mandatory = $true)][string]$SensitiveTermsFile,
    [Parameter(Mandatory = $true)][string]$LocalPatternsFile,
    [Parameter(Mandatory = $true)][string]$PolicyFile,
    [ValidateSet("Commit1Baseline", "Commit2Governance", "Strict")]
    [string]$Mode = "Strict",
    [string]$ReportJson = "",
    [string]$DryRunRoot = "",
    [string]$VerifyCommit = "",
    [string]$ExpectedTreeOid = "",
    [string]$GitExecutable = "git"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
$script:ReportPath = $ReportJson
$script:Utf8Strict = New-Object System.Text.UTF8Encoding($false, $true)
$script:Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$script:MaxPolicyBytes = 16777216
$script:MaxListBytes = 4194304
$script:MaxGitBytes = 67108864
$script:MaxBlobBytes = 33554432
$script:MaxBinaryBytes = 10485760
$script:MaxTextBytes = 33554432

function Get-Sha256Hex([byte[]]$Bytes) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $digest = $sha.ComputeHash($Bytes)
        return ([System.BitConverter]::ToString($digest)).Replace("-", "").ToUpperInvariant()
    } finally { $sha.Dispose() }
}

function Get-TextSha256([string]$s) {
    return (Get-Sha256Hex ($script:Utf8Strict.GetBytes($s)))
}

function ConvertTo-WinArg([string]$Arg) {
    if ($Arg.Length -eq 0) { return '""' }
    if ($Arg -notmatch '[\s"]') { return $Arg }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    $slashes = 0
    for ($i = 0; $i -lt $Arg.Length; $i++) {
        $ch = $Arg[$i]
        if ($ch -eq '\') {
            $slashes++
        } elseif ($ch -eq '"') {
            [void]$sb.Append(('\' * (($slashes * 2) + 1)))
            [void]$sb.Append('"')
            $slashes = 0
        } else {
            if ($slashes -gt 0) { [void]$sb.Append(('\' * $slashes)) }
            [void]$sb.Append($ch)
            $slashes = 0
        }
    }
    if ($slashes -gt 0) { [void]$sb.Append(('\' * ($slashes * 2))) }
    [void]$sb.Append('"')
    return $sb.ToString()
}

function Read-StdoutBounded([System.IO.Stream]$Stream, [int]$Limit) {
    $ms = New-Object System.IO.MemoryStream
    try {
        $buf = New-Object byte[] 65536
        while ($true) {
            $n = $Stream.Read($buf, 0, $buf.Length)
            if ($n -le 0) { break }
            if (($ms.Length + $n) -gt $Limit) { throw [System.InvalidOperationException]::new("bounded_stream_overflow") }
            $ms.Write($buf, 0, $n)
        }
        return $ms.ToArray()
    } finally { $ms.Dispose() }
}

function Invoke-ProcessBytes {
    param(
        [Parameter(Mandatory = $true)][string]$FileName,
        [Parameter(Mandatory = $true)][string]$Arguments,
        [Parameter(Mandatory = $true)][string]$WorkingDirectory,
        [int]$MaxOutput = 67108864,
        [int]$TimeoutMs = 120000
    )
    if (-not (Test-Path -LiteralPath $WorkingDirectory -PathType Container)) {
        throw [System.InvalidOperationException]::new("working_directory_unavailable")
    }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FileName
    $psi.Arguments = $Arguments
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.EnvironmentVariables["GIT_PAGER"] = "cat"
    $psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0"
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    try {
        if (-not $proc.Start()) { throw [System.InvalidOperationException]::new("process_start_failed") }
        $errTask = $proc.StandardError.ReadToEndAsync()
        try {
            $stdout = Read-StdoutBounded $proc.StandardOutput.BaseStream $MaxOutput
        } catch {
            try { if (-not $proc.HasExited) { $proc.Kill() } } catch {}
            throw
        }
        if (-not $proc.WaitForExit($TimeoutMs)) {
            try { $proc.Kill() } catch {}
            throw [System.TimeoutException]::new("process_timeout")
        }
        $proc.WaitForExit()
        $stderr = $errTask.GetAwaiter().GetResult()
        if ($null -eq $stdout) { $stdout = New-Object byte[] 0 }
        return [PSCustomObject]@{ ExitCode = $proc.ExitCode; Bytes = $stdout; StdErrLength = $stderr.Length }
    } finally { $proc.Dispose() }
}

function Invoke-Git {
    param([string[]]$GitArgs, [int]$MaxOutput = 67108864, [switch]$Text)
    $all = @("-c", "core.quotepath=false", "-c", "core.fsmonitor=false", "-c", "core.pager=cat") + $GitArgs
    $quoted = @($all | ForEach-Object { ConvertTo-WinArg $_ })
    $r = Invoke-ProcessBytes -FileName $GitExecutable -Arguments ($quoted -join " ") -WorkingDirectory $repoFull -MaxOutput $MaxOutput
    if ($Text -and $r.ExitCode -eq 0) {
        $r | Add-Member -NotePropertyName Text -NotePropertyValue ($script:Utf8Strict.GetString($r.Bytes))
    }
    return $r
}

function Read-FileBounded([string]$Path, [int]$Limit) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw [System.IO.FileNotFoundException]::new("required_file_missing")
    }
    $fs = New-Object System.IO.FileStream($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
        if ($fs.Length -gt $Limit) { throw [System.InvalidOperationException]::new("file_size_limit_exceeded") }
        $ms = New-Object System.IO.MemoryStream
        try {
            $fs.CopyTo($ms)
            return $ms.ToArray()
        } finally { $ms.Dispose() }
    } finally { $fs.Dispose() }
}

function Read-TextStrict([byte[]]$Bytes) {
    if ($Bytes.Length -ge 3 -and $Bytes[0] -eq 0xEF -and $Bytes[1] -eq 0xBB -and $Bytes[2] -eq 0xBF) {
        return $script:Utf8Strict.GetString($Bytes, 3, $Bytes.Length - 3)
    }
    if ($Bytes.Length -ge 2 -and $Bytes[0] -eq 0xFF -and $Bytes[1] -eq 0xFE) {
        $enc = New-Object System.Text.UnicodeEncoding($false, $false, $true)
        return $enc.GetString($Bytes, 2, $Bytes.Length - 2)
    }
    if ($Bytes.Length -ge 2 -and $Bytes[0] -eq 0xFE -and $Bytes[1] -eq 0xFF) {
        $enc = New-Object System.Text.UnicodeEncoding($true, $false, $true)
        return $enc.GetString($Bytes, 2, $Bytes.Length - 2)
    }
    return $script:Utf8Strict.GetString($Bytes)
}

function Resolve-FullNorm([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw [System.ArgumentException]::new("empty_path") }
    return ([System.IO.Path]::GetFullPath($Path)).TrimEnd('\', '/')
}

function Test-OutsideRepo([string]$Path) {
    $prefix = $repoFull.TrimEnd('\', '/') + '\'
    return -not ($Path.Equals($repoFull, [System.StringComparison]::OrdinalIgnoreCase) -or
        $Path.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase))
}

function Add-Violation([string]$Rule, [string]$File, [object[]]$Lines, [string]$Detail) {
    if ($null -eq $Lines) { $Lines = @() }
    [void]$violations.Add([PSCustomObject]@{ Rule = $Rule; File = $File; Lines = @($Lines); Detail = $Detail })
}

function Write-Report {
    param([bool]$Passed, [hashtable]$Extra)
    if ([string]::IsNullOrWhiteSpace($script:ReportPath)) { return }
    # Never swallow a requested report-write failure: callers depend on the
    # report as the reviewed-tree binding evidence.
    $state = [ordered]@{}
    foreach ($k in $script:ReportState.Keys) { $state[$k] = $script:ReportState[$k] }
    if ($null -ne $Extra) { foreach ($k in $Extra.Keys) { $state[$k] = $Extra[$k] } }
    $state["passed"] = $Passed
    $state["violation_count"] = $violations.Count
    $state["warning_count"] = $warnings.Count
    $state["violations"] = @($violations)
    $state["warnings"] = @($warnings)
    $json = $state | ConvertTo-Json -Depth 8
    $parent = Split-Path -Parent $script:ReportPath
    if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path -LiteralPath $parent -PathType Container)) {
        [void](New-Item -ItemType Directory -Path $parent -Force)
    }
    $tmp = $script:ReportPath + ".tmp." + $PID
    [System.IO.File]::WriteAllText($tmp, $json, $script:Utf8NoBom)
    if (Test-Path -LiteralPath $script:ReportPath -PathType Leaf) { Remove-Item -LiteralPath $script:ReportPath -Force }
    [System.IO.File]::Move($tmp, $script:ReportPath)
}

$violations = New-Object System.Collections.ArrayList
$warnings = New-Object System.Collections.ArrayList
$script:ReportState = [ordered]@{}
$reviewedTree = ""

try {
    $repoFull = Resolve-FullNorm $RepoDir
    if (-not (Test-Path -LiteralPath $repoFull -PathType Container)) { throw [System.IO.DirectoryNotFoundException]::new("repo_missing") }
    $script:ReportState = [ordered]@{
        timestamp_utc = (Get-Date).ToUniversalTime().ToString("o")
        mode = $Mode
        dry_run = (-not [string]::IsNullOrEmpty($DryRunRoot))
        repo_dir = $repoFull
        allowlist_file = ""
        policy_file = ""
        local_patterns_file = ""
        reviewed_tree_oid = $null
        expected_tree_oid = $null
        verified_commit = $null
        verified_commit_tree_oid = $null
        commit_tree_matches = $null
        change_count = 0
        changes = @()
        staged_file_count = 0
        scanned_text_files = 0
        scanned_binary_files = 0
        external_terms_loaded = 0
        private_patterns_loaded = 0
        approved_binary_hashes_loaded = 0
        index_sha256_before = $null
        index_sha256_after = $null
        index_unchanged_during_audit = $null
    }

    $allowFull = Resolve-FullNorm $AllowlistFile
    $policyFull = Resolve-FullNorm $PolicyFile
    $termsFull = Resolve-FullNorm $SensitiveTermsFile
    $localFull = Resolve-FullNorm $LocalPatternsFile
    $script:ReportState.allowlist_file = $allowFull
    $script:ReportState.policy_file = $policyFull
    $script:ReportState.local_patterns_file = $localFull

    if (-not (Test-OutsideRepo $termsFull)) { throw [System.InvalidOperationException]::new("sensitive_terms_inside_repo") }
    if (-not (Test-OutsideRepo $localFull)) { throw [System.InvalidOperationException]::new("local_patterns_inside_repo") }

    # External protected vocabulary. Invalid UTF-8, unreadable input or zero usable entries is fatal.
    $termsText = Read-TextStrict (Read-FileBounded $termsFull $script:MaxListBytes)
    $termSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $termMatchers = New-Object System.Collections.ArrayList
    $termRecordCount = 0
    foreach ($rawLine in ($termsText -split "\r\n|\n|\r")) {
        $s = $rawLine.Trim([char]0xFEFF).Trim()
        if ($s.Length -eq 0 -or $s.StartsWith("#")) { continue }
        $termRecordCount++
        $loadedForRecord = 0
        foreach ($part in [regex]::Split($s, '[\t,|;]+')) {
            $t = $part.Trim()
            # Short general-language labels are not distinctive search terms. Every real
            # record must still yield at least one term of four or more characters.
            if ($t.Length -lt 4) { continue }
            if ($termSet.Add($t)) {
                $tag = ("TERM_{0:D2}" -f ($termMatchers.Count + 1))
                $pat = '(?<![A-Za-z0-9_])' + [regex]::Escape($t) + '(?![A-Za-z0-9_])'
                $rx = [System.Text.RegularExpressions.Regex]::new($pat, ([System.Text.RegularExpressions.RegexOptions]::IgnoreCase -bor [System.Text.RegularExpressions.RegexOptions]::CultureInvariant))
                [void]$termMatchers.Add([PSCustomObject]@{ Tag = $tag; Regex = $rx })
                $loadedForRecord++
            } elseif ($termSet.Contains($t)) { $loadedForRecord++ }
        }
        if ($loadedForRecord -eq 0) { throw [System.InvalidOperationException]::new("empty_term_record") }
    }
    if ($termMatchers.Count -eq 0 -or $termRecordCount -eq 0) { throw [System.InvalidOperationException]::new("zero_terms_loaded") }
    $script:ReportState.external_terms_loaded = $termMatchers.Count

    # Private local identifiers live only in this external file. Rules are compiled once;
    # report tags never contain the rule text or matched bytes.
    $localText = Read-TextStrict (Read-FileBounded $localFull $script:MaxListBytes)
    $localMatchers = New-Object System.Collections.ArrayList
    foreach ($rawLine in ($localText -split "\r\n|\n|\r")) {
        $s = $rawLine.Trim([char]0xFEFF).Trim()
        if ($s.Length -eq 0 -or $s.StartsWith("#")) { continue }
        if ($s.Length -gt 2048) { throw [System.InvalidOperationException]::new("local_pattern_too_long") }
        try {
            $rx = [System.Text.RegularExpressions.Regex]::new($s, ([System.Text.RegularExpressions.RegexOptions]::IgnoreCase -bor [System.Text.RegularExpressions.RegexOptions]::CultureInvariant))
        } catch { throw [System.InvalidOperationException]::new("invalid_local_pattern") }
        [void]$localMatchers.Add([PSCustomObject]@{ Tag = ("PRIVATE_PATTERN_{0:D2}" -f ($localMatchers.Count + 1)); Regex = $rx })
    }
    if ($localMatchers.Count -eq 0) { throw [System.InvalidOperationException]::new("zero_private_patterns") }
    $script:ReportState.private_patterns_loaded = $localMatchers.Count

    # Machine-readable public policy: approved binary hashes + content-bound baseline warnings.
    $policyBytes = Read-FileBounded $policyFull $script:MaxPolicyBytes
    $policyText = Read-TextStrict $policyBytes
    try { $policy = $policyText | ConvertFrom-Json } catch { throw [System.InvalidOperationException]::new("invalid_policy_json") }
    if ($null -eq $policy -or @($policy.PSObject.Properties.Name) -notcontains "tier_b_binary_sha256" -or @($policy.PSObject.Properties.Name) -notcontains "known_baseline_exceptions" -or @($policy.PSObject.Properties.Name) -notcontains "approved_marker_exceptions") {
        throw [System.InvalidOperationException]::new("policy_schema_missing")
    }
    $approvedBinary = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([System.StringComparer]::Ordinal)
    foreach ($prop in $policy.tier_b_binary_sha256.PSObject.Properties) {
        $bp = $prop.Name -replace '\\', '/'
        $bh = ([string]$prop.Value).ToUpperInvariant()
        if ($bh -notmatch '^[0-9A-F]{64}$' -or $approvedBinary.ContainsKey($bp)) { throw [System.InvalidOperationException]::new("invalid_binary_policy") }
        $approvedBinary[$bp] = $bh
    }
    if ($approvedBinary.Count -eq 0) { throw [System.InvalidOperationException]::new("zero_approved_binaries") }
    $script:ReportState.approved_binary_hashes_loaded = $approvedBinary.Count
    $baselineExceptions = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([System.StringComparer]::Ordinal)
    foreach ($ex in @($policy.known_baseline_exceptions)) {
        foreach ($need in @("path", "rule", "line", "line_sha256", "approved_file_sha256")) {
            if (@($ex.PSObject.Properties.Name) -notcontains $need) { throw [System.InvalidOperationException]::new("invalid_baseline_exception") }
        }
        if ([int]$ex.line -lt 1 -or ([string]$ex.line_sha256) -notmatch '^[0-9A-Fa-f]{64}$' -or ([string]$ex.approved_file_sha256) -notmatch '^[0-9A-Fa-f]{64}$') {
            throw [System.InvalidOperationException]::new("invalid_baseline_exception_hash")
        }
        $ek = ([string]$ex.path -replace '\\', '/') + "|" + ([string]$ex.rule) + "|" + ([int]$ex.line).ToString()
        if ($baselineExceptions.ContainsKey($ek)) { throw [System.InvalidOperationException]::new("duplicate_baseline_exception") }
        $baselineExceptions[$ek] = [PSCustomObject]@{
            Rule = [string]$ex.rule; Path = ([string]$ex.path -replace '\\', '/'); Line = [int]$ex.line
            LineSha256 = ([string]$ex.line_sha256).ToUpperInvariant(); FileSha256 = ([string]$ex.approved_file_sha256).ToUpperInvariant()
        }
    }
    # Intentional marker literals in governance policy text are accepted only
    # at an exact path/rule/line with both the line digest and whole-file digest
    # matching the approved governance asset. They remain visible as warnings.
    $approvedMarkerExceptions = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([System.StringComparer]::Ordinal)
    foreach ($ex in @($policy.approved_marker_exceptions)) {
        foreach ($need in @("path", "rule", "line", "line_sha256", "approved_file_sha256")) {
            if (@($ex.PSObject.Properties.Name) -notcontains $need) { throw [System.InvalidOperationException]::new("invalid_approved_marker_exception") }
        }
        if ([int]$ex.line -lt 1 -or ([string]$ex.line_sha256) -notmatch '^[0-9A-Fa-f]{64}$' -or ([string]$ex.approved_file_sha256) -notmatch '^[0-9A-Fa-f]{64}$') {
            throw [System.InvalidOperationException]::new("invalid_approved_marker_exception_hash")
        }
        $ek = ([string]$ex.path -replace '\\', '/') + "|" + ([string]$ex.rule) + "|" + ([int]$ex.line).ToString()
        if ($approvedMarkerExceptions.ContainsKey($ek)) { throw [System.InvalidOperationException]::new("duplicate_approved_marker_exception") }
        $approvedMarkerExceptions[$ek] = [PSCustomObject]@{
            Rule = [string]$ex.rule; Path = ([string]$ex.path -replace '\\', '/'); Line = [int]$ex.line
            LineSha256 = ([string]$ex.line_sha256).ToUpperInvariant(); FileSha256 = ([string]$ex.approved_file_sha256).ToUpperInvariant()
        }
    }

    # Explicit path allowlist (never a directory wildcard).
    $allowBytes = Read-FileBounded $allowFull $script:MaxListBytes
    $allowText = Read-TextStrict $allowBytes
    $allowlist = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    $allowlistOrdered = New-Object System.Collections.ArrayList
    foreach ($rawLine in ($allowText -split "\r\n|\n|\r")) {
        $p = $rawLine.Trim([char]0xFEFF).Trim()
        if ($p.Length -eq 0 -or $p.StartsWith("#")) { continue }
        $p = $p -replace '\\', '/'
        if ($p.StartsWith("/") -or $p -match '^[A-Za-z]:' -or @($p -split '/') -contains "..") { throw [System.InvalidOperationException]::new("invalid_allowlist_path") }
        if (-not $allowlist.Add($p)) { throw [System.InvalidOperationException]::new("duplicate_allowlist_path") }
        [void]$allowlistOrdered.Add($p)
    }
    if ($allowlistOrdered.Count -eq 0) { throw [System.InvalidOperationException]::new("empty_allowlist") }

    $textExts = @(".cs", ".html", ".htm", ".js", ".cjs", ".mjs", ".css", ".json", ".md", ".txt", ".bat", ".cmd", ".ps1", ".py", ".csv", ".xml", ".config", ".manifest", ".yml", ".yaml", ".gitignore", ".svg")
    $rxSecret = [System.Text.RegularExpressions.Regex]::new('(ghp_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|sk-[A-Za-z0-9]{20,}|AIza[0-9A-Za-z\-_]{30,}|Bearer\s+[A-Za-z0-9\-._~+/]+=*|AKIA[0-9A-Z]{16}|-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----)')
    $rxUserPath = [System.Text.RegularExpressions.Regex]::new('(?i)(?:[A-Za-z]:[\\/]+Users[\\/]+[^\\/\s"'']+|[A-Za-z]:[\\/]+Documents and Settings[\\/]+[^\\/\s]+)')
    $rxVip = [System.Text.RegularExpressions.Regex]::new('(?i)(\u9ED1\u9E1F|\bblackbirds?\b|2026\d+v\d+_VIP)')
    $rxHttpUrl = [System.Text.RegularExpressions.Regex]::new('(?i)https?://([^/:?#;"''\s<>`\)\]}]+)')
    $embeddedHtmlTemplates = @(
        "dev/unit-detail-handoff/unit-detail-view.html",
        "dev/compare-handoff/unit-compare-view.html",
        "dev/patch-notes-handoff/studio.html",
        "dev/patch-notes-handoff/report-template.html",
        "dev/deck-handoff/deck-builder-view.html",
        "dev/settings/settings.html"
    )
    $forbiddenRx = [System.Text.RegularExpressions.Regex]::new('(?i)(^|/)(?:\.git/|cache/|unit-icons/|dev/out/|background/|shots/|public-dist/|audit-manifests/|.*\.orig$|.*\.pyc$|.*unreleased-dlc.*|.*VIP.*|patchcoreaudit\.cs$)')

    $isDryRun = -not [string]::IsNullOrEmpty($DryRunRoot)
    $changes = New-Object System.Collections.ArrayList
    $treeEntries = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([System.StringComparer]::Ordinal)
    $indexPath = $null
    $isGitMode = -not $isDryRun
    $verifyOnly = $false

    if ($isGitMode) {
        $rr = Invoke-Git @("rev-parse", "--is-inside-work-tree") -Text
        if ($rr.ExitCode -ne 0 -or $rr.Text.Trim() -ne "true") { throw [System.InvalidOperationException]::new("not_a_git_worktree") }

        $ip = Invoke-Git @("rev-parse", "--git-path", "index") -Text
        if ($ip.ExitCode -ne 0) { throw [System.InvalidOperationException]::new("git_index_path_failed") }
        $indexPath = $ip.Text.Trim()
        if (-not [System.IO.Path]::IsPathRooted($indexPath)) { $indexPath = Join-Path $repoFull $indexPath }
        $indexPath = [System.IO.Path]::GetFullPath($indexPath)
        if (-not (Test-Path -LiteralPath $indexPath -PathType Leaf)) { throw [System.InvalidOperationException]::new("git_index_missing") }

        $wt = Invoke-Git @("write-tree") -Text
        if ($wt.ExitCode -ne 0) { throw [System.InvalidOperationException]::new("git_write_tree_failed") }
        $reviewedTree = $wt.Text.Trim()
        if ($reviewedTree -notmatch '^[0-9a-fA-F]{40}([0-9a-fA-F]{24})?$') { throw [System.InvalidOperationException]::new("invalid_tree_oid") }
        $script:ReportState.reviewed_tree_oid = $reviewedTree.ToLowerInvariant()
        if (-not [string]::IsNullOrWhiteSpace($ExpectedTreeOid)) {
            if ($ExpectedTreeOid -notmatch '^[0-9a-fA-F]{40}([0-9a-fA-F]{24})?$') {
                Add-Violation "INVALID_EXPECTED_TREE_OID" "*" @() "ExpectedTreeOid must be a full hexadecimal Git tree id"
            } else {
                $script:ReportState.expected_tree_oid = $ExpectedTreeOid.ToLowerInvariant()
                if (-not $ExpectedTreeOid.Equals($reviewedTree, [System.StringComparison]::OrdinalIgnoreCase)) {
                    Add-Violation "EXPECTED_TREE_OID_MISMATCH" "*" @() "Reviewed index tree differs from the previously approved tree OID"
                }
            }
        }
        $script:ReportState.index_sha256_before = Get-Sha256Hex (Read-FileBounded $indexPath ([int]64MB))

        $d = Invoke-Git @("diff", "--cached", "--name-status", "-z", "--no-renames", "--no-ext-diff", "--no-relative")
        if ($d.ExitCode -ne 0) { throw [System.InvalidOperationException]::new("git_diff_cached_failed") }
        $dt = $script:Utf8Strict.GetString($d.Bytes)
        $tokens = @($dt -split [char]0 | Where-Object { $_.Length -gt 0 })
        $i = 0
        while ($i -lt $tokens.Count) {
            $st = [string]$tokens[$i]
            if ($st -notmatch '^[A-Z][0-9]*$') { throw [System.InvalidOperationException]::new("unexpected_diff_status_token") }
            $i++
            if ($st[0] -eq 'R' -or $st[0] -eq 'C') {
                if (($i + 1) -ge $tokens.Count) { throw [System.InvalidOperationException]::new("truncated_diff_output") }
                $src = [string]$tokens[$i]; $dst = [string]$tokens[$i + 1]; $i += 2
                [void]$changes.Add([PSCustomObject]@{ Status = $st[0].ToString(); Path = $src; SourcePath = $src; DestinationPath = $dst })
                [void]$changes.Add([PSCustomObject]@{ Status = $st[0].ToString(); Path = $dst; SourcePath = $src; DestinationPath = $dst })
            } else {
                if ($i -ge $tokens.Count) { throw [System.InvalidOperationException]::new("truncated_diff_output") }
                $p = [string]$tokens[$i]; $i++
                [void]$changes.Add([PSCustomObject]@{ Status = $st[0].ToString(); Path = $p; SourcePath = $null; DestinationPath = $null })
            }
        }
        $script:ReportState.change_count = $changes.Count
        $script:ReportState.changes = @($changes | ForEach-Object { [PSCustomObject]@{ Status = $_.Status; Path = $_.Path } })
        if ($changes.Count -eq 0 -and [string]::IsNullOrWhiteSpace($VerifyCommit)) { throw [System.InvalidOperationException]::new("no_staged_changes") }
        if ($changes.Count -eq 0 -and -not [string]::IsNullOrWhiteSpace($VerifyCommit)) {
            $verifyOnly = $true
            if ([string]::IsNullOrWhiteSpace($ExpectedTreeOid)) {
                Add-Violation "VERIFY_ONLY_REQUIRES_EXPECTED_TREE" "*" @() "Clean-index verification requires the previously reviewed -ExpectedTreeOid; an unscanned HEAD cannot be approved"
            }
        }

        $lt = Invoke-Git @("ls-tree", "-r", "-z", $reviewedTree)
        if ($lt.ExitCode -ne 0) { throw [System.InvalidOperationException]::new("git_ls_tree_failed") }
        $records = @(($script:Utf8Strict.GetString($lt.Bytes)) -split [char]0 | Where-Object { $_.Length -gt 0 })
        foreach ($rec in $records) {
            if ($rec -notmatch '^([0-7]{6}) ([a-z]+) ([0-9a-fA-F]{40,64})\t([\s\S]+)$') { throw [System.InvalidOperationException]::new("unexpected_ls_tree_record") }
            $entryMode = $Matches[1]; $entryType = $Matches[2]; $oid = $Matches[3]; $tp = $Matches[4]
            if ($treeEntries.ContainsKey($tp)) { throw [System.InvalidOperationException]::new("duplicate_tree_path") }
            $treeEntries[$tp] = [PSCustomObject]@{ Mode = $entryMode; Type = $entryType; Oid = $oid; Path = $tp }
        }
    } else {
        $dryFull = Resolve-FullNorm $DryRunRoot
        if (-not (Test-Path -LiteralPath $dryFull -PathType Container)) { throw [System.IO.DirectoryNotFoundException]::new("dryrun_root_missing") }
        foreach ($p in $allowlistOrdered) { [void]$changes.Add([PSCustomObject]@{ Status = "A"; Path = $p; SourcePath = $null; DestinationPath = $null }) }
        $script:ReportState.change_count = $changes.Count
        $script:ReportState.changes = @($changes | ForEach-Object { [PSCustomObject]@{ Status = $_.Status; Path = $_.Path } })
    }

    $changedPaths = New-Object System.Collections.ArrayList
    foreach ($ch in $changes) {
        $f = [string]$ch.Path
        if ($ch.Status -eq "D") {
            Add-Violation "STAGED_DELETE" $f @() "Deletion is never an approved staged content change"
            continue
        }
        if ($ch.Status -ne "A" -and $ch.Status -ne "M") {
            Add-Violation ("UNSUPPORTED_STAGED_STATUS_" + $ch.Status) $f @() "Stage status requires explicit safety review; only A and M are accepted"
            continue
        }
        if ($changedPaths -notcontains $f) { [void]$changedPaths.Add($f) }
    }

    foreach ($f in $changedPaths) {
        if (-not $allowlist.Contains($f)) { Add-Violation "NOT_IN_ALLOWLIST" $f @() "Changed path is not present in explicit allowlist" }
        if ($forbiddenRx.IsMatch($f)) { Add-Violation "FORBIDDEN_PATH_PATTERN" $f @() "Path matched a forbidden repository pattern" }
    }
    if (-not $verifyOnly -and ($Mode -eq "Commit1Baseline" -or $Mode -eq "Commit2Governance")) {
        $changeSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
        foreach ($f in $changedPaths) { [void]$changeSet.Add($f) }
        foreach ($expected in $allowlistOrdered) {
            if (-not $changeSet.Contains($expected)) { Add-Violation "MISSING_EXPECTED_FILE" $expected @() "Expected allowlist file is not staged" }
        }
        foreach ($f in $changeSet) {
            if (-not $allowlist.Contains($f)) { continue }
        }
        if (-not $isGitMode -and $changedPaths.Count -ne $allowlistOrdered.Count) {
            Add-Violation "ALLOWLIST_COUNT_MISMATCH" "*" @() "Dry-run staged path count differs from allowlist count"
        }
    }

    $scannedTextCount = 0
    $scannedBinaryCount = 0
    foreach ($rel in $changedPaths) {
        $bytes = $null
        if ($isGitMode) {
            if (-not $treeEntries.ContainsKey($rel)) {
                Add-Violation "TREE_BLOB_MISSING" $rel @() "Reviewed tree has no regular blob for changed path"
                continue
            }
            $ent = $treeEntries[$rel]
            if ($ent.Mode -eq "120000" -or $ent.Mode -eq "160000" -or $ent.Type -ne "blob") {
                Add-Violation "UNSUPPORTED_TREE_ENTRY" $rel @() "Symlink, submodule or non-blob tree entries are not accepted"
                continue
            }
            if ($ent.Mode -ne "100644" -and $ent.Mode -ne "100755") {
                Add-Violation "UNEXPECTED_TREE_MODE" $rel @() "Tree entry mode is not a regular file"
                continue
            }
            try {
                $se = Invoke-Git @("cat-file", "blob", $ent.Oid) -MaxOutput $script:MaxBlobBytes
                if ($se.ExitCode -ne 0) { Add-Violation "GIT_BLOB_READ_FAILED" $rel @() "git cat-file failed for reviewed tree blob"; continue }
                $bytes = $se.Bytes
            } catch {
                Add-Violation "BLOB_READ_OR_LIMIT_FAILED" $rel @() ("Blob could not be read within safety limit: " + $_.Exception.GetType().Name)
                continue
            }
        } else {
            $diskPath = Join-Path $dryFull ($rel -replace '/', '\')
            if (-not (Test-Path -LiteralPath $diskPath -PathType Leaf)) {
                Add-Violation "DRYRUN_FILE_MISSING" $rel @() "Missing regular file on DryRunRoot"
                continue
            }
            try { $bytes = Read-FileBounded $diskPath $script:MaxBlobBytes }
            catch { Add-Violation "DRYRUN_READ_FAILED" $rel @() ("File read failed: " + $_.Exception.GetType().Name); continue }
        }

        $ext = [System.IO.Path]::GetExtension($rel).ToLowerInvariant()
        $base = [System.IO.Path]::GetFileName($rel)
        $isText = ($textExts -contains $ext) -or ($base -eq ".gitignore")
        $actualSha = Get-Sha256Hex $bytes

        if (-not $isText) {
            $scannedBinaryCount++
            if ($bytes.Length -gt $script:MaxBinaryBytes) {
                Add-Violation "BINARY_TOO_LARGE" $rel @() ("Binary exceeds 10 MiB limit (" + $bytes.Length + " bytes)")
            }
            if (-not $approvedBinary.ContainsKey($rel)) {
                Add-Violation "BINARY_HASH_NOT_APPROVED" $rel @() "No approved SHA-256 exists for this binary path"
            } elseif ($approvedBinary[$rel] -ne $actualSha) {
                Add-Violation "BINARY_SHA256_MISMATCH" $rel @() ("Approved binary digest does not match reviewed blob (actual=" + $actualSha + ")" )
            }
            continue
        }

        if ($bytes.Length -gt $script:MaxTextBytes) {
            Add-Violation "TEXT_TOO_LARGE" $rel @() "Text blob exceeds safety read limit"
            continue
        }
        $scannedTextCount++
        $content = $null
        try { $content = Read-TextStrict $bytes }
        catch {
            Add-Violation "TEXT_DECODE_FAILED" $rel @() "Text blob is not valid strict UTF-8/UTF-16"
            continue
        }
        $lines = $content -split "\r\n|\n|\r"
        $termHits = New-Object System.Collections.ArrayList
        $secretLines = New-Object System.Collections.ArrayList
        $localPathLines = New-Object System.Collections.ArrayList
        $vipLines = New-Object System.Collections.ArrayList
        $vipWarnLines = New-Object System.Collections.ArrayList
        $approvedMarkerLines = New-Object System.Collections.ArrayList
        $publicUrlLines = New-Object System.Collections.ArrayList
        $privatePatternHits = @{}

        for ($i = 0; $i -lt $lines.Length; $i++) {
            $lineno = $i + 1
            $line = [string]$lines[$i]
            foreach ($tm in $termMatchers) {
                if ($tm.Regex.IsMatch($line)) { [void]$termHits.Add("$($tm.Tag)@L$lineno") }
            }
            if ($rxSecret.IsMatch($line) -or $rxUserPath.IsMatch($line)) { [void]$secretLines.Add($lineno) }
            foreach ($lm in $localMatchers) {
                if ($lm.Regex.IsMatch($line)) {
                    if (-not $privatePatternHits.ContainsKey($lm.Tag)) { $privatePatternHits[$lm.Tag] = New-Object System.Collections.ArrayList }
                    [void]$privatePatternHits[$lm.Tag].Add($lineno)
                    [void]$localPathLines.Add($lineno)
                }
            }
            if ($rxVip.IsMatch($line)) {
                $approvedWarn = $false
                $approvedMarker = $false
                $ek = $rel + "|VIP_OR_INTERNAL_MARKER|" + $lineno.ToString()
                if ($approvedMarkerExceptions.ContainsKey($ek)) {
                    $mx = $approvedMarkerExceptions[$ek]
                    if ($mx.FileSha256 -eq $actualSha -and $mx.LineSha256 -eq (Get-TextSha256 $line)) { $approvedMarker = $true }
                }
                if ($approvedMarker) {
                    [void]$approvedMarkerLines.Add($lineno)
                } elseif ($Mode -eq "Commit1Baseline" -and $baselineExceptions.ContainsKey($ek)) {
                    $ex = $baselineExceptions[$ek]
                    if ($ex.FileSha256 -eq $actualSha -and $ex.LineSha256 -eq (Get-TextSha256 $line)) { $approvedWarn = $true }
                }
                if ($approvedWarn) { [void]$vipWarnLines.Add($lineno) }
                elseif (-not $approvedMarker) { [void]$vipLines.Add($lineno) }
            }
            if ($embeddedHtmlTemplates -contains $rel) {
                foreach ($m in $rxHttpUrl.Matches($line)) {
                    $hostName = $m.Groups[1].Value.ToLowerInvariant()
                    if (-not $hostName.EndsWith(".local")) { [void]$publicUrlLines.Add("L$lineno($hostName)") }
                }
            }
        }
        if ($termHits.Count -gt 0) { Add-Violation "UNRELEASED_TERM_LEAK" $rel @($termHits | Select-Object -First 15) "Matched redacted external protected term(s)" }
        if ($secretLines.Count -gt 0) { Add-Violation "SECRET_OR_USER_PATH" $rel @($secretLines | Select-Object -Unique | Select-Object -First 10) "Matched credential/token or user-profile path pattern" }
        foreach ($tag in ($privatePatternHits.Keys | Sort-Object)) {
            Add-Violation $tag $rel @($privatePatternHits[$tag] | Select-Object -Unique | Select-Object -First 10) "Matched external private local identifier rule (value redacted)"
        }
        if ($vipLines.Count -gt 0) { Add-Violation "VIP_OR_INTERNAL_MARKER" $rel @($vipLines | Select-Object -First 10) "Matched unexpected internal marker" }
        if ($approvedMarkerLines.Count -gt 0) { [void]$warnings.Add([PSCustomObject]@{ Rule = "APPROVED_EXACT_MARKER_PATTERN"; File = $rel; Lines = @($approvedMarkerLines); Detail = "Exact whole-file and line content hashes match an approved governance pattern definition" }) }
        if ($vipWarnLines.Count -gt 0) { [void]$warnings.Add([PSCustomObject]@{ Rule = "KNOWN_BASELINE_WARN"; File = $rel; Lines = @($vipWarnLines); Detail = "Approved baseline content-hash-bound warning; scheduled for Step 0.5" }) }
        if ($publicUrlLines.Count -gt 0) { Add-Violation "OFFLINE_HTML_PUBLIC_URL" $rel @($publicUrlLines | Select-Object -First 10) "Embedded desktop HTML contains non-.local URL" }
    }

    $script:ReportState.staged_file_count = $changedPaths.Count
    $script:ReportState.scanned_text_files = $scannedTextCount
    $script:ReportState.scanned_binary_files = $scannedBinaryCount

    if ($isGitMode) {
        $wt2 = Invoke-Git @("write-tree") -Text
        if ($wt2.ExitCode -ne 0) { Add-Violation "GIT_FINAL_WRITE_TREE_FAILED" "*" @() "Final tree binding command failed" }
        else {
            $finalTree = $wt2.Text.Trim()
            if (-not $finalTree.Equals($reviewedTree, [System.StringComparison]::OrdinalIgnoreCase)) { Add-Violation "INDEX_TREE_CHANGED_DURING_AUDIT" "*" @() "Current index no longer snapshots to the reviewed tree OID" }
        }
        $script:ReportState.index_sha256_after = Get-Sha256Hex (Read-FileBounded $indexPath ([int]64MB))
        $idxSame = $script:ReportState.index_sha256_before -eq $script:ReportState.index_sha256_after
        $script:ReportState.index_unchanged_during_audit = $idxSame
        if (-not $idxSame) { Add-Violation "INDEX_FILE_CHANGED_DURING_AUDIT" "*" @() "Git index file bytes changed while the gate was auditing" }

        if (-not [string]::IsNullOrWhiteSpace($VerifyCommit)) {
            if ($VerifyCommit -notmatch '^(HEAD|[0-9a-fA-F]{7,64})$') {
                Add-Violation "INVALID_VERIFY_COMMIT" "*" @() "VerifyCommit must be HEAD or a hexadecimal commit id"
            } else {
                $resolved = Invoke-Git @("rev-parse", "--verify", ($VerifyCommit + "^{commit}")) -Text
                if ($resolved.ExitCode -ne 0 -or $resolved.Text.Trim() -notmatch '^[0-9a-fA-F]{40,64}$') {
                    Add-Violation "VERIFY_COMMIT_FAILED" "*" @() "Requested commit could not be resolved"
                } else {
                    $commitOid = $resolved.Text.Trim().ToLowerInvariant()
                    $ct = Invoke-Git @("rev-parse", "--verify", ($commitOid + "^{tree}")) -Text
                    if ($ct.ExitCode -ne 0 -or $ct.Text.Trim() -notmatch '^[0-9a-fA-F]{40,64}$') {
                        Add-Violation "VERIFY_COMMIT_TREE_FAILED" "*" @() "Commit tree could not be resolved"
                    } else {
                        $commitTree = $ct.Text.Trim().ToLowerInvariant()
                        $script:ReportState.verified_commit = $commitOid
                        $script:ReportState.verified_commit_tree_oid = $commitTree
                        $treeMatches = $commitTree.Equals($reviewedTree.ToLowerInvariant(), [System.StringComparison]::Ordinal)
                        $script:ReportState.commit_tree_matches = $treeMatches
                        if (-not $treeMatches) { Add-Violation "COMMIT_TREE_MISMATCH" "*" @() "Actual commit tree differs from reviewed safe tree" }
                    }
                }
            }
        }
    }

    $passed = ($violations.Count -eq 0)
    Write-Report $passed $null
    $statusText = if ($passed) { "PASS" } else { "FAIL-CLOSED" }
    Write-Output ("GIT_SAFETY_GATE=" + $statusText + " Mode=" + $Mode + " Tree=" + $script:ReportState.reviewed_tree_oid + " Changes=" + $changes.Count + " TextScanned=" + $scannedTextCount + " BinaryScanned=" + $scannedBinaryCount + " TermsLoaded=" + $termMatchers.Count + " PrivateRules=" + $localMatchers.Count + " BinaryHashes=" + $approvedBinary.Count + " Violations=" + $violations.Count + " Warnings=" + $warnings.Count)
    foreach ($w in $warnings) { Write-Output ("  [WARN] " + $w.Rule + " | " + $w.File + " | lines=" + ($w.Lines -join ",")) }
    foreach ($v in $violations) { Write-Output ("  [BLOCK] " + $v.Rule + " | " + $v.File + " | hits=" + ($v.Lines -join ",")) }
    if ($passed) { exit 0 } else { exit 1 }
} catch {
    $et = $_.Exception.GetType().Name
    if ($null -ne $_.Exception.InnerException) { $et = $et + "/" + $_.Exception.InnerException.GetType().Name }
    $detail = "Fail-closed exception type: " + $et
    try { [void]$violations.Add([PSCustomObject]@{ Rule = "GATE_FAIL_CLOSED"; File = "*"; Lines = @(); Detail = $detail }) } catch {}
    $extra = @{ error_type = $et }
    try { Write-Report $false $extra } catch {}
    Write-Output ("GIT_SAFETY_GATE=FAIL-CLOSED ErrorType=" + $et + " Violations=" + $violations.Count)
    if ($env:WARNERD_GATE_DEBUG -eq "1") { Write-Output ("DEBUG_STACK=" + $_.ScriptStackTrace) }
    exit 1
}
