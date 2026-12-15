<#
.SYNOPSIS
    WARNerd ticket scope and parallel-work gate (PowerShell 5.1 compatible).
.DESCRIPTION
    Workflow gate (layer 2), not an OS permission boundary.
    Checks complete NUL-delimited changed path lists on all 4+1 Git surfaces,
    including deleted paths and both sides of renames. Every required Git
    command must succeed. Missing/malformed tickets, a missing or invalid base
    commit, and missing/inconsistent shared coordination state fail closed.
    Concurrency compares exact paths directly; wildcard pairs are blocked
    unless their concrete leading path components prove them disjoint.

    Git cannot see ignored/private files. This script does not claim to cover
    local writes outside tracked/staged/untracked-visible Git surfaces; such
    files require a separate approved SHA-256 baseline audit.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$WorktreeDir,
    [Parameter(Mandatory = $true)][string]$TicketFile,
    [string]$CoordinationDir = "D:\WARNerd-Coordination",
    [string]$MainBeforeMerge = "",
    [string]$MergeCommit = "",
    [string]$ReportJson = "",
    [string]$GitExecutable = "git"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
$script:Utf8Strict = New-Object System.Text.UTF8Encoding($false, $true)
$script:Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$script:ReportPath = $ReportJson
$violations = New-Object System.Collections.ArrayList
$gitChecks = New-Object System.Collections.ArrayList
$allowedStatuses = @("PENDING", "DISPATCHED", "ACKNOWLEDGED", "IN_PROGRESS", "REVIEW", "ACCEPTED", "MERGED", "REWORK", "BLOCKED")
$surfaces = [ordered]@{
    committed_from_base = @()
    unstaged_worktree   = @()
    staged_index        = @()
    untracked_new       = @()
    final_merge_diff    = @()
}
$ticketData = $null
$coordState = [ordered]@{}
$worktreeFull = ""

function Add-Violation([string]$Surface, [string]$File, [string]$Detail) {
    [void]$violations.Add([PSCustomObject]@{ Surface = $Surface; File = $File; Detail = $Detail })
}

function ConvertTo-WinArg([string]$Arg) {
    if ($Arg.Length -eq 0) { return '""' }
    if ($Arg -notmatch '[\s"]') { return $Arg }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    $slashes = 0
    for ($i = 0; $i -lt $Arg.Length; $i++) {
        $ch = $Arg[$i]
        if ($ch -eq '\') { $slashes++ }
        elseif ($ch -eq '"') {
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

function Invoke-GitRaw([string[]]$GitArgs) {
    if (-not (Test-Path -LiteralPath $worktreeFull -PathType Container)) { throw [System.IO.DirectoryNotFoundException]::new("worktree_missing") }
    $all = @("-c", "core.quotepath=false", "-c", "core.fsmonitor=false", "-c", "core.pager=cat") + $GitArgs
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $GitExecutable
    $psi.Arguments = (@($all | ForEach-Object { ConvertTo-WinArg $_ }) -join " ")
    $psi.WorkingDirectory = $worktreeFull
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
        try { $stdout = Read-StdoutBounded $proc.StandardOutput.BaseStream ([int]64MB) }
        catch {
            try { if (-not $proc.HasExited) { $proc.Kill() } } catch {}
            throw
        }
        if (-not $proc.WaitForExit(120000)) {
            try { $proc.Kill() } catch {}
            throw [System.TimeoutException]::new("process_timeout")
        }
        $proc.WaitForExit()
        [void]$errTask.GetAwaiter().GetResult()
        if ($null -eq $stdout) { $stdout = New-Object byte[] 0 }
        return [PSCustomObject]@{ ExitCode = $proc.ExitCode; Bytes = $stdout }
    } finally { $proc.Dispose() }
}

function Invoke-RequiredGit([string]$CheckName, [string[]]$GitArgs) {
    $rec = [ordered]@{ check = $CheckName; exit_code = $null }
    try {
        $r = Invoke-GitRaw $GitArgs
        $rec.exit_code = $r.ExitCode
        [void]$gitChecks.Add([PSCustomObject]$rec)
        if ($r.ExitCode -ne 0) {
            Add-Violation "git_required_command" "*" ("Required Git check '" + $CheckName + "' failed with exit code " + $r.ExitCode)
            return $null
        }
        return $r
    } catch {
        $rec.error_type = $_.Exception.GetType().Name
        [void]$gitChecks.Add([PSCustomObject]$rec)
        Add-Violation "git_required_command" "*" ("Required Git check '" + $CheckName + "' failed: " + $rec.error_type)
        return $null
    }
}

function Read-TextFileStrict([string]$Path, [int]$Limit) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw [System.IO.FileNotFoundException]::new("file_missing") }
    $fs = New-Object System.IO.FileStream($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
        if ($fs.Length -gt $Limit) { throw [System.InvalidOperationException]::new("file_too_large") }
        $ms = New-Object System.IO.MemoryStream
        try { $fs.CopyTo($ms); $bytes = $ms.ToArray() } finally { $ms.Dispose() }
    } finally { $fs.Dispose() }
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        return $script:Utf8Strict.GetString($bytes, 3, $bytes.Length - 3)
    }
    return $script:Utf8Strict.GetString($bytes)
}

function Strip-YamlComment([string]$Line) {
    $sb = New-Object System.Text.StringBuilder
    $quote = [char]0
    for ($i = 0; $i -lt $Line.Length; $i++) {
        $c = $Line[$i]
        if ($quote -ne [char]0) {
            [void]$sb.Append($c)
            if ($quote -eq [char]'"') {
                if ($c -eq '\' -and ($i + 1) -lt $Line.Length) { $i++; [void]$sb.Append($Line[$i]) }
                elseif ($c -eq '"') { $quote = [char]0 }
            } else {
                if ($c -eq "'") {
                    if (($i + 1) -lt $Line.Length -and $Line[$i + 1] -eq "'") { $i++; [void]$sb.Append("'") }
                    else { $quote = [char]0 }
                }
            }
        } else {
            if ($c -eq '"' -or $c -eq "'") { $quote = $c; [void]$sb.Append($c) }
            elseif ($c -eq '#' -and ($i -eq 0 -or [char]::IsWhiteSpace($Line[$i - 1]))) { break }
            else { [void]$sb.Append($c) }
        }
    }
    if ($quote -ne [char]0) { throw [System.InvalidOperationException]::new("unterminated_yaml_quote") }
    return $sb.ToString().TrimEnd()
}

function Convert-YamlScalar([string]$Raw) {
    $v = $Raw.Trim()
    if ($v.Length -eq 0) { return "" }
    if ($v.StartsWith('"')) {
        $sb = New-Object System.Text.StringBuilder
        $closed = $false
        for ($i = 1; $i -lt $v.Length; $i++) {
            $c = $v[$i]
            if ($c -eq '"') {
                if ($i -ne ($v.Length - 1)) { throw [System.InvalidOperationException]::new("trailing_yaml_scalar") }
                $closed = $true
                break
            }
            if ($c -eq '\') {
                $i++
                if ($i -ge $v.Length) { throw [System.InvalidOperationException]::new("truncated_yaml_escape") }
                $e = $v[$i]
                switch ($e) {
                    '"' { [void]$sb.Append('"') }
                    '\' { [void]$sb.Append('\') }
                    '/' { [void]$sb.Append('/') }
                    'n' { [void]$sb.Append("`n") }
                    'r' { [void]$sb.Append("`r") }
                    't' { [void]$sb.Append("`t") }
                    default { throw [System.InvalidOperationException]::new("unsupported_yaml_escape") }
                }
            } else { [void]$sb.Append($c) }
        }
        if (-not $closed) { throw [System.InvalidOperationException]::new("unterminated_yaml_scalar") }
        return $sb.ToString()
    }
    if ($v.StartsWith("'")) {
        if ($v.Length -lt 2 -or -not $v.EndsWith("'")) { throw [System.InvalidOperationException]::new("unterminated_yaml_scalar") }
        $inner = $v.Substring(1, $v.Length - 2)
        # YAML single-quoted scalars escape a quote by doubling it; all other
        # characters (including backslashes) are literal.
        $sb = New-Object System.Text.StringBuilder
        for ($i = 0; $i -lt $inner.Length; $i++) {
            if ($inner[$i] -eq "'") {
                if (($i + 1) -lt $inner.Length -and $inner[$i + 1] -eq "'") { [void]$sb.Append("'"); $i++ }
                else { throw [System.InvalidOperationException]::new("invalid_single_quote_scalar") }
            } else { [void]$sb.Append($inner[$i]) }
        }
        return $sb.ToString()
    }
    if ($v.StartsWith("[") -or $v.StartsWith("{") -or $v.StartsWith("|") -or $v.StartsWith(">") -or $v.StartsWith("&") -or $v.StartsWith("*") -or $v.StartsWith("!")) {
        throw [System.InvalidOperationException]::new("unsupported_yaml_construct")
    }
    return $v
}

function Read-Ticket([string]$Path) {
    $text = Read-TextFileStrict $Path ([int]4MB)
    $lines = $text -split "\r\n|\n|\r"
    $scalar = @{}
    $lists = @{}
    $section = $null
    $sectionKind = $null
    for ($ln = 0; $ln -lt $lines.Length; $ln++) {
        $raw = [string]$lines[$ln]
        if ([string]::IsNullOrWhiteSpace($raw)) { continue }
        $trimStart = $raw.TrimStart()
        if ($trimStart.StartsWith("#")) { continue }
        $indent = $raw.Length - $trimStart.Length
        $clean = Strip-YamlComment $raw
        if ([string]::IsNullOrWhiteSpace($clean)) { continue }
        if ($indent -eq 0) {
            if ($clean -notmatch '^([A-Za-z_][A-Za-z0-9_]*):(?:\s+(.*))?$') { throw [System.InvalidOperationException]::new("invalid_yaml_key_line") }
            $key = $Matches[1]
            $rest = ""
            if ($Matches.Count -gt 2 -and $null -ne $Matches[2]) { $rest = ([string]$Matches[2]).Trim() }
            if ($scalar.ContainsKey($key) -or $lists.ContainsKey($key)) { throw [System.InvalidOperationException]::new("duplicate_yaml_key") }
            $section = $key
            if ($rest.Length -eq 0) {
                $lists[$key] = New-Object System.Collections.ArrayList
                $sectionKind = "pending_list_or_nested"
            } elseif ($rest -eq "[]") {
                $lists[$key] = New-Object System.Collections.ArrayList
                $sectionKind = "flow_empty"
            } else {
                $val = Convert-YamlScalar $rest
                if ($val -is [array]) { throw [System.InvalidOperationException]::new("unexpected_yaml_array") }
                $scalar[$key] = [string]$val
                $sectionKind = "scalar"
            }
        } else {
            if ($null -eq $section) { throw [System.InvalidOperationException]::new("orphan_indented_yaml") }
            $t = $clean.TrimStart()
            if ($sectionKind -eq "scalar" -or $sectionKind -eq "flow_empty") { throw [System.InvalidOperationException]::new("unexpected_indented_yaml") }
            if ($section -eq "depends_on") { $sectionKind = "nested_dependency"; continue }
            if ($t.StartsWith("-")) {
                if ($sectionKind -eq "nested_dependency") { throw [System.InvalidOperationException]::new("invalid_dependency_yaml") }
                $itemRaw = $t.Substring(1).TrimStart()
                if ($itemRaw.Length -eq 0 -or $itemRaw -match '^[A-Za-z_][A-Za-z0-9_]*:') { throw [System.InvalidOperationException]::new("non_scalar_list_item") }
                $item = Convert-YamlScalar $itemRaw
                [void]$lists[$section].Add([string]$item)
                $sectionKind = "list"
            } else {
                if ($sectionKind -eq "pending_list_or_nested" -and $t -match '^[A-Za-z_][A-Za-z0-9_]*:') {
                    $sectionKind = "nested_mapping"
                } else { throw [System.InvalidOperationException]::new("invalid_indented_yaml") }
            }
        }
    }
    return [PSCustomObject]@{ Scalar = $scalar; Lists = $lists }
}

function Get-NormalizedPath([string]$Path) {
    $p = $Path -replace '\\', '/'
    while ($p.StartsWith("./")) { $p = $p.Substring(2) }
    return $p
}

function Convert-GlobToRegex([string]$Pattern) {
    $p = Get-NormalizedPath $Pattern
    if ($p.EndsWith("/")) { $p = $p + "**" }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('^')
    $i = 0
    while ($i -lt $p.Length) {
        $c = $p[$i]
        if ($c -eq '*') {
            if (($i + 1) -lt $p.Length -and $p[$i + 1] -eq '*') {
                $i += 2
                while ($i -lt $p.Length -and $p[$i] -eq '*') { $i++ }
                if ($i -lt $p.Length -and $p[$i] -eq '/') {
                    [void]$sb.Append('(?:.*/)?')
                    $i++
                } else { [void]$sb.Append('.*') }
                continue
            }
            [void]$sb.Append('[^/]*')
        } elseif ($c -eq '?') { [void]$sb.Append('[^/]') }
        else { [void]$sb.Append([regex]::Escape([string]$c)) }
        $i++
    }
    [void]$sb.Append('$')
    return $sb.ToString()
}

function Test-PathMatch([string]$Path, [string]$Pattern) {
    $normPath = Get-NormalizedPath $Path
    $normPat = Get-NormalizedPath $Pattern
    $rx = Convert-GlobToRegex $normPat
    $opts = [System.Text.RegularExpressions.RegexOptions]::IgnoreCase -bor [System.Text.RegularExpressions.RegexOptions]::CultureInvariant
    # Exact literal paths are anchored to the path exactly as written. A
    # wildcard pattern with no slash (for example *VIP*) is a basename/segment
    # glob and therefore applies at any depth, including directory names.
    if ($normPat.IndexOf('/') -lt 0 -and -not (Test-PatternIsLiteral $normPat)) {
        foreach ($segment in ($normPath -split '/')) {
            if ($segment.Length -gt 0 -and [regex]::IsMatch($segment, $rx, $opts)) { return $true }
        }
        return $false
    }
    return [regex]::IsMatch($normPath, $rx, $opts)
}

function Test-IsAllowed([string]$Path, [object]$Patterns) {
    foreach ($pat in @($Patterns)) { if (Test-PathMatch $Path ([string]$pat)) { return $true } }
    return $false
}

function Test-PatternIsLiteral([string]$Pattern) {
    return ($Pattern.IndexOfAny([char[]]@('*', '?', '[')) -lt 0)
}

function Test-PatternsMayOverlap([string]$A, [string]$B) {
    $a = Get-NormalizedPath $A
    $b = Get-NormalizedPath $B
    # Match Convert-GlobToRegex: a trailing slash denotes a whole subtree.
    if ($a.EndsWith('/')) { $a = $a + '**' }
    if ($b.EndsWith('/')) { $b = $b + '**' }
    $aIsLit = Test-PatternIsLiteral $a
    $bIsLit = Test-PatternIsLiteral $b
    if ($aIsLit -and $bIsLit) { return $a.Equals($b, [System.StringComparison]::OrdinalIgnoreCase) }
    if ($aIsLit) { return Test-PathMatch $a $b }
    if ($bIsLit) { return Test-PathMatch $b $a }
    # A slashless wildcard can match a basename or directory name at any
    # depth, so it cannot be proven disjoint from an arbitrary other glob.
    if ($a.IndexOf('/') -lt 0 -or $b.IndexOf('/') -lt 0) { return $true }
    # Both contain wildcards. Only declare disjoint when concrete leading
    # components differ; every uncertain wildcard pair is treated as overlap.
    $as = $a -split '/'
    $bs = $b -split '/'
    $n = [Math]::Min($as.Length, $bs.Length)
    for ($i = 0; $i -lt $n; $i++) {
        $atWild = -not (Test-PatternIsLiteral $as[$i])
        $btWild = -not (Test-PatternIsLiteral $bs[$i])
        if (-not $atWild -and -not $btWild) {
            if (-not $as[$i].Equals($bs[$i], [System.StringComparison]::OrdinalIgnoreCase)) { return $false }
        } else { return $true }
    }
    return $true
}

function Convert-NameStatus([byte[]]$Bytes) {
    $text = $script:Utf8Strict.GetString($Bytes)
    $tokens = @($text -split [char]0 | Where-Object { $_.Length -gt 0 })
    $out = New-Object System.Collections.ArrayList
    $i = 0
    while ($i -lt $tokens.Count) {
        $st = [string]$tokens[$i]
        if ($st -notmatch '^[A-Z][0-9]*$') { throw [System.InvalidOperationException]::new("invalid_name_status") }
        $i++
        if ($st[0] -eq 'R' -or $st[0] -eq 'C') {
            if (($i + 1) -ge $tokens.Count) { throw [System.InvalidOperationException]::new("truncated_name_status") }
            [void]$out.Add([PSCustomObject]@{ Status = $st; Path = [string]$tokens[$i]; Role = "source" })
            [void]$out.Add([PSCustomObject]@{ Status = $st; Path = [string]$tokens[$i + 1]; Role = "destination" })
            $i += 2
        } else {
            if ($i -ge $tokens.Count) { throw [System.InvalidOperationException]::new("truncated_name_status") }
            [void]$out.Add([PSCustomObject]@{ Status = $st; Path = [string]$tokens[$i]; Role = "path" })
            $i++
        }
    }
    return $out.ToArray()
}

function Convert-NulPaths([byte[]]$Bytes) {
    $text = $script:Utf8Strict.GetString($Bytes)
    return @($text -split [char]0 | Where-Object { $_.Length -gt 0 })
}

$taskId = "<UNREADABLE>"
$ticketValid = $false

try {
    $worktreeFull = ([System.IO.Path]::GetFullPath($WorktreeDir)).TrimEnd('\', '/')
    $ticketFull = ([System.IO.Path]::GetFullPath($TicketFile)).TrimEnd('\', '/')
    $coordFull = ([System.IO.Path]::GetFullPath($CoordinationDir)).TrimEnd('\', '/')

    # ---- Shared coordination state and target ticket ----------------------
    $ticketsDir = Join-Path $coordFull "tickets"
    $boardFile = Join-Path $coordFull "BOARD.md"
    $lockFile = Join-Path $coordFull "locks\coord.lock"
    $coordOk = $true
    if (-not (Test-Path -LiteralPath $coordFull -PathType Container)) { Add-Violation "coordination_state" "*" "CoordinationDir is missing"; $coordOk = $false }
    if (-not (Test-Path -LiteralPath $ticketsDir -PathType Container)) { Add-Violation "coordination_state" "*" "Coordination tickets directory is missing"; $coordOk = $false }
    if (-not (Test-Path -LiteralPath (Join-Path $coordFull "locks") -PathType Container)) { Add-Violation "coordination_state" "*" "Coordination locks directory is missing"; $coordOk = $false }
    if (Test-Path -LiteralPath $lockFile) { Add-Violation "coordination_state" "*" "Coordination write lock exists; concurrent state is not stable"; $coordOk = $false }
    $boardText = ""
    if (-not (Test-Path -LiteralPath $boardFile -PathType Leaf)) { Add-Violation "coordination_state" "*" "BOARD.md is missing"; $coordOk = $false }
    else {
        try {
            $boardText = Read-TextFileStrict $boardFile ([int]8MB)
            if ([string]::IsNullOrWhiteSpace($boardText)) { Add-Violation "coordination_state" "*" "BOARD.md is empty"; $coordOk = $false }
        } catch { Add-Violation "coordination_state" "*" "BOARD.md could not be read as valid UTF-8"; $coordOk = $false }
    }
    $coordState["coordination_dir"] = $coordFull
    $coordState["coordination_state_valid"] = $coordOk
    $coordState["lock_absent"] = (-not (Test-Path -LiteralPath $lockFile))

    if (-not (Test-Path -LiteralPath $ticketFull -PathType Leaf)) {
        Add-Violation "ticket" $ticketFull "TicketFile is missing"
    } else {
        try {
            $parsed = Read-Ticket $ticketFull
            $sc = $parsed.Scalar; $ls = $parsed.Lists
            if (-not $sc.ContainsKey("task_id") -or -not $sc.ContainsKey("status") -or -not $sc.ContainsKey("owner") -or -not $sc.ContainsKey("base_commit")) {
                throw [System.InvalidOperationException]::new("missing_required_scalar_field")
            }
            if ([string]::IsNullOrWhiteSpace($sc["task_id"]) -or $sc["task_id"] -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$') { throw [System.InvalidOperationException]::new("invalid_task_id") }
            if ($allowedStatuses -notcontains $sc["status"].ToUpperInvariant()) { throw [System.InvalidOperationException]::new("invalid_status") }
            if ([string]::IsNullOrWhiteSpace($sc["owner"])) { throw [System.InvalidOperationException]::new("invalid_owner") }
            if (-not $ls.ContainsKey("allowed_files") -or $ls["allowed_files"].Count -eq 0) { throw [System.InvalidOperationException]::new("missing_allowed_files") }
            if (-not $ls.ContainsKey("forbidden_scope")) { throw [System.InvalidOperationException]::new("missing_forbidden_scope") }
            foreach ($ap in $ls["allowed_files"]) { if ([string]::IsNullOrWhiteSpace($ap)) { throw [System.InvalidOperationException]::new("empty_allowed_pattern") } }
            $taskId = $sc["task_id"]
            $ticketData = [PSCustomObject]@{
                task_id = $taskId; status = $sc["status"].ToUpperInvariant(); owner = $sc["owner"]; base_commit = [string]$sc["base_commit"]
                allowed_files = @($ls["allowed_files"]); forbidden_scope = @($ls["forbidden_scope"])
                bootstrap_exception = ($sc.ContainsKey("bootstrap_exception") -and $sc["bootstrap_exception"].ToLowerInvariant() -eq "true")
            }
            $ticketValid = $true
            # Bind the runtime ticket to BOARD.md when board content is readable.
            if (-not [string]::IsNullOrWhiteSpace($boardText)) {
                $row = @($boardText -split "\r\n|\n|\r" | Where-Object { $_ -match ('^\|\s*`' + [regex]::Escape($taskId) + '`\s*\|') })
                if ($row.Count -eq 0) { Add-Violation "coordination_state" $taskId "Task has no BOARD.md row" }
                else {
                    $cols = @($row[0].Trim().Trim('|').Split('|') | ForEach-Object { $_.Trim().Trim('`') })
                    if ($cols.Count -lt 5 -or $cols[4].ToUpperInvariant() -ne $ticketData.status) {
                        Add-Violation "coordination_state" $taskId "BOARD.md status disagrees with runtime ticket"
                    }
                }
            }
        } catch {
            Add-Violation "ticket" $ticketFull ("Ticket is missing required fields or is invalid YAML subset: " + $_.Exception.Message)
        }
    }

    # ---- Required Git probes ----------------------------------------------
    $rootRes = Invoke-RequiredGit "worktree_inside_git" @("rev-parse", "--is-inside-work-tree")
    $headOid = $null
    if ($null -ne $rootRes) {
        try {
            if ($script:Utf8Strict.GetString($rootRes.Bytes).Trim() -ne "true") { Add-Violation "git_required_command" "*" "Worktree is not inside a Git work tree" }
        } catch { Add-Violation "git_required_command" "*" "Git repository probe returned invalid UTF-8" }
    }
    $topRes = Invoke-RequiredGit "worktree_toplevel" @("rev-parse", "--show-toplevel")
    if ($null -ne $topRes) {
        try {
            $topFull = ([System.IO.Path]::GetFullPath($script:Utf8Strict.GetString($topRes.Bytes).Trim())).TrimEnd('\', '/')
            if (-not $topFull.Equals($worktreeFull, [System.StringComparison]::OrdinalIgnoreCase)) { Add-Violation "git_required_command" "*" "WorktreeDir is not the Git worktree root" }
        } catch { Add-Violation "git_required_command" "*" "Git toplevel probe returned unusable output" }
    }
    $headRes = Invoke-RequiredGit "resolve_HEAD" @("rev-parse", "--verify", "HEAD^{commit}")
    if ($null -ne $headRes) {
        try {
            $hv = $script:Utf8Strict.GetString($headRes.Bytes).Trim()
            if ($hv -match '^[0-9a-fA-F]{40,64}$') { $headOid = $hv.ToLowerInvariant() }
            else { Add-Violation "git_required_command" "*" "HEAD did not resolve to a full commit object id" }
        } catch { Add-Violation "git_required_command" "*" "HEAD probe returned invalid UTF-8" }
    }

    # ---- Surface 1: base_commit..HEAD -------------------------------------
    if ($ticketValid) {
        if ([string]::IsNullOrWhiteSpace($ticketData.base_commit)) {
            Add-Violation "base_commit" "*" "Required base_commit is missing"
        } elseif ($ticketData.base_commit -eq "PRE_GIT_BOOTSTRAP") {
            if (-not $ticketData.bootstrap_exception -or $ticketData.task_id -ne "P0-03") {
                Add-Violation "base_commit" "*" "PRE_GIT_BOOTSTRAP is valid only for the explicitly authorized P0-03 bootstrap ticket"
            }
            $coordState["bootstrap_exception_used"] = ($ticketData.bootstrap_exception -and $ticketData.task_id -eq "P0-03")
        } elseif ($ticketData.base_commit -notmatch '^[0-9a-fA-F]{40}([0-9a-fA-F]{24})?$') {
            Add-Violation "base_commit" "*" "Required base_commit is not a full hexadecimal commit SHA"
        } else {
            $baseRes = Invoke-RequiredGit "resolve_base_commit" @("rev-parse", "--verify", ($ticketData.base_commit + "^{commit}"))
            if ($null -ne $baseRes) {
                $baseOid = ""
                try { $baseOid = $script:Utf8Strict.GetString($baseRes.Bytes).Trim().ToLowerInvariant() } catch { Add-Violation "git_required_command" "*" "Base commit probe returned invalid UTF-8" }
                if ($baseOid -notmatch '^[0-9a-fA-F]{40,64}$' -or -not $baseOid.Equals($ticketData.base_commit.ToLowerInvariant(), [System.StringComparison]::Ordinal)) {
                    Add-Violation "base_commit" "*" "base_commit does not resolve exactly to a commit"
                } elseif ($null -ne $headOid) {
                    $anc = Invoke-RequiredGit "base_is_ancestor_of_HEAD" @("merge-base", "--is-ancestor", $baseOid, $headOid)
                    if ($null -eq $anc) {
                        # Non-zero from merge-base was already recorded as a failed required command.
                    } else {
                        $d1 = Invoke-RequiredGit "diff_base_to_HEAD" @("diff", "--name-status", "-z", "--no-renames", "--no-ext-diff", "--no-relative", ($baseOid + ".." + $headOid))
                        if ($null -ne $d1) {
                            try { $surfaces.committed_from_base = @(Convert-NameStatus $d1.Bytes) }
                            catch { Add-Violation "git_required_command" "*" "Committed diff returned malformed or non-UTF-8 NUL records" }
                        }
                    }
                }
            }
        }
    }

    # ---- Surfaces 2, 3 and 4 are mandatory regardless of ticket validity ----
    $d2 = Invoke-RequiredGit "diff_unstaged_worktree" @("diff", "--name-status", "-z", "--no-renames", "--no-ext-diff", "--no-relative")
    if ($null -ne $d2) { try { $surfaces.unstaged_worktree = @(Convert-NameStatus $d2.Bytes) } catch { Add-Violation "git_required_command" "*" "Unstaged diff returned malformed or non-UTF-8 NUL records" } }
    $d3 = Invoke-RequiredGit "diff_cached_index" @("diff", "--cached", "--name-status", "-z", "--no-renames", "--no-ext-diff", "--no-relative")
    if ($null -ne $d3) { try { $surfaces.staged_index = @(Convert-NameStatus $d3.Bytes) } catch { Add-Violation "git_required_command" "*" "Staged diff returned malformed or non-UTF-8 NUL records" } }
    $d4 = Invoke-RequiredGit "ls_untracked_nonignored" @("ls-files", "--others", "--exclude-standard", "-z")
    if ($null -ne $d4) { try { $surfaces.untracked_new = @(Convert-NulPaths $d4.Bytes) } catch { Add-Violation "git_required_command" "*" "Untracked listing returned invalid UTF-8" } }

    # ---- Surface 5: optional final merge result ---------------------------
    if (([string]::IsNullOrWhiteSpace($MainBeforeMerge)) -xor ([string]::IsNullOrWhiteSpace($MergeCommit))) {
        Add-Violation "final_merge_diff" "*" "Both MainBeforeMerge and MergeCommit are required together"
    } elseif (-not [string]::IsNullOrWhiteSpace($MainBeforeMerge)) {
        if ($MainBeforeMerge -notmatch '^[0-9a-fA-F]{7,64}$' -or $MergeCommit -notmatch '^[0-9a-fA-F]{7,64}$') {
            Add-Violation "final_merge_diff" "*" "Final merge bounds must be hexadecimal commit ids"
            [void]$gitChecks.Add([PSCustomObject]@{ check = "final_merge_bounds_format"; exit_code = 1 })
        } else {
            $rBefore = Invoke-RequiredGit "resolve_main_before_merge" @("rev-parse", "--verify", ($MainBeforeMerge + "^{commit}"))
            $rMerge = Invoke-RequiredGit "resolve_merge_commit" @("rev-parse", "--verify", ($MergeCommit + "^{commit}"))
            $bo = $null; $mo = $null
            if ($null -ne $rBefore) { try { $bo = $script:Utf8Strict.GetString($rBefore.Bytes).Trim() } catch { Add-Violation "final_merge_diff" "*" "MainBeforeMerge resolution returned invalid UTF-8" } }
            if ($null -ne $rMerge) { try { $mo = $script:Utf8Strict.GetString($rMerge.Bytes).Trim() } catch { Add-Violation "final_merge_diff" "*" "MergeCommit resolution returned invalid UTF-8" } }
            if ($null -ne $bo -and $null -ne $mo) {
                $d5 = Invoke-RequiredGit "diff_final_merge_result" @("diff", "--name-status", "-z", "--no-renames", "--no-ext-diff", "--no-relative", ($bo + ".." + $mo))
                if ($null -ne $d5) { try { $surfaces.final_merge_diff = @(Convert-NameStatus $d5.Bytes) } catch { Add-Violation "final_merge_diff" "*" "Final merge diff returned malformed or non-UTF-8 NUL records" } }
            }
        }
    }

    # ---- Scope checks over every touched path on every surface -------------
    if ($ticketValid) {
        foreach ($surfaceName in @($surfaces.Keys)) {
            foreach ($entry in @($surfaces[$surfaceName])) {
                $f = if ($entry -is [string]) { [string]$entry } else { [string]$entry.Path }
                if ([string]::IsNullOrEmpty($f)) { continue }
                if (Test-IsAllowed $f $ticketData.forbidden_scope) {
                    Add-Violation $surfaceName $f "Touched path matches forbidden_scope"
                } elseif (-not (Test-IsAllowed $f $ticketData.allowed_files)) {
                    Add-Violation $surfaceName $f "Touched path is outside ticket allowed_files"
                }
            }
        }
    }

    # ---- Parallel tickets: exact paths first, wildcard ambiguity blocks ----
    $activeStatuses = @("DISPATCHED", "ACKNOWLEDGED", "IN_PROGRESS", "REVIEW", "REWORK")
    $siblingCount = 0
    if (Test-Path -LiteralPath $ticketsDir -PathType Container) {
        foreach ($tf in @(Get-ChildItem -LiteralPath $ticketsDir -Filter "*.yaml" -File)) {
            if ([System.IO.Path]::GetFullPath($tf.FullName).Equals($ticketFull, [System.StringComparison]::OrdinalIgnoreCase)) { continue }
            $siblingCount++
            $other = $null
            try {
                $op = Read-Ticket $tf.FullName
                $osc = $op.Scalar; $ols = $op.Lists
                if (-not $osc.ContainsKey("task_id") -or -not $osc.ContainsKey("status") -or -not $osc.ContainsKey("owner") -or -not $ols.ContainsKey("allowed_files") -or $ols["allowed_files"].Count -eq 0) {
                    throw [System.InvalidOperationException]::new("missing_sibling_ticket_fields")
                }
                $ost = ([string]$osc["status"]).ToUpperInvariant()
                if ($allowedStatuses -notcontains $ost) { throw [System.InvalidOperationException]::new("invalid_sibling_status") }
                $other = [PSCustomObject]@{ task_id = [string]$osc["task_id"]; status = $ost; owner = [string]$osc["owner"]; allowed_files = @($ols["allowed_files"]) }
            } catch {
                Add-Violation "coordination_state" $tf.Name "Sibling ticket is unreadable or invalid; cannot safely decide concurrency"
                continue
            }
            if (($activeStatuses -contains $other.status) -and $ticketValid -and $other.task_id -ne $ticketData.task_id) {
                foreach ($myPat in $ticketData.allowed_files) {
                    foreach ($oPat in $other.allowed_files) {
                        if (Test-PatternsMayOverlap ([string]$myPat) ([string]$oPat)) {
                            Add-Violation "parallel_ticket_overlap" ([string]$myPat) ("Overlaps active ticket " + $other.task_id + " (owner=" + $other.owner + ", status=" + $other.status + ") pattern '" + $oPat + "'")
                        }
                    }
                }
            }
        }
    }
    $coordState["sibling_ticket_files_checked"] = $siblingCount

    $passed = ($violations.Count -eq 0)
    $report = [ordered]@{
        timestamp_utc = (Get-Date).ToUniversalTime().ToString("o")
        task_id = $taskId
        ticket_valid = $ticketValid
        owner = if ($ticketValid) { $ticketData.owner } else { $null }
        base_commit = if ($ticketValid) { $ticketData.base_commit } else { $null }
        worktree_dir = $worktreeFull
        git_checks = @($gitChecks)
        coordination = $coordState
        surfaces = $surfaces
        ignored_private_files_covered = $false
        coverage_note = "Git scope covers only tracked commits, unstaged, staged and untracked non-ignored paths. Explicitly ignored files and private local directories require a separate approved SHA-256 baseline audit."
        passed = $passed
        violation_count = $violations.Count
        violations = @($violations)
    }
    if (-not [string]::IsNullOrWhiteSpace($script:ReportPath)) {
        $parent = Split-Path -Parent $script:ReportPath
        if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path -LiteralPath $parent -PathType Container)) { [void](New-Item -ItemType Directory -Path $parent -Force) }
        $tmp = $script:ReportPath + ".tmp." + $PID
        [System.IO.File]::WriteAllText($tmp, ($report | ConvertTo-Json -Depth 10), $script:Utf8NoBom)
        if (Test-Path -LiteralPath $script:ReportPath -PathType Leaf) { Remove-Item -LiteralPath $script:ReportPath -Force }
        [System.IO.File]::Move($tmp, $script:ReportPath)
    }
    $st = if ($passed) { "PASS" } else { "FAIL-CLOSED" }
    Write-Output ("TICKET_SCOPE_GATE=" + $st + " Task=" + $taskId + " Committed=" + @($surfaces.committed_from_base).Count + " Unstaged=" + @($surfaces.unstaged_worktree).Count + " Staged=" + @($surfaces.staged_index).Count + " Untracked=" + @($surfaces.untracked_new).Count + " MergeDiff=" + @($surfaces.final_merge_diff).Count + " GitChecks=" + $gitChecks.Count + " Violations=" + $violations.Count)
    foreach ($v in $violations) { Write-Output ("  [BLOCK] " + $v.Surface + " | " + $v.File + " | " + $v.Detail) }
    if ($passed) { exit 0 } else { exit 1 }
} catch {
    $et = $_.Exception.GetType().Name
    if ($null -ne $_.Exception.InnerException) { $et = $et + "/" + $_.Exception.InnerException.GetType().Name }
    try {
        [void]$violations.Add([PSCustomObject]@{ Surface = "gate_fail_closed"; File = "*"; Detail = ("Fail-closed exception type: " + $et) })
        $report = [ordered]@{
            timestamp_utc = (Get-Date).ToUniversalTime().ToString("o"); task_id = $taskId; worktree_dir = $worktreeFull
            git_checks = @($gitChecks); surfaces = $surfaces; ignored_private_files_covered = $false
            coverage_note = "Git scope excludes ignored/private files; a separate SHA-256 baseline audit is required."
            passed = $false; violation_count = $violations.Count; violations = @($violations); error_type = $et
        }
        if (-not [string]::IsNullOrWhiteSpace($script:ReportPath)) {
            $parent = Split-Path -Parent $script:ReportPath
            if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path -LiteralPath $parent -PathType Container)) { [void](New-Item -ItemType Directory -Path $parent -Force) }
            [System.IO.File]::WriteAllText($script:ReportPath, ($report | ConvertTo-Json -Depth 10), $script:Utf8NoBom)
        }
    } catch {}
    Write-Output ("TICKET_SCOPE_GATE=FAIL-CLOSED ErrorType=" + $et + " Violations=" + $violations.Count)
    if ($env:WARNERD_GATE_DEBUG -eq "1") { Write-Output ("DEBUG_STACK=" + $_.ScriptStackTrace) }
    exit 1
}
