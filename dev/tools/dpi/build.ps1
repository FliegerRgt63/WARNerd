param(
    [ValidateSet("standard","dpi")][string]$Mode = "dpi",
    [string]$RunId = ""
)
$ErrorActionPreference = "Stop"
$hostPsVersion = [string]$PSVersionTable.PSVersion
$hostPsEdition = [string]$PSVersionTable.PSEdition
$hostProcessPath = [System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
if ($hostPsEdition -ne "Desktop" -or $hostPsVersion -notmatch '^5\.1\.') { throw "build.ps1 requires native Windows PowerShell 5.1 Desktop; got $hostPsEdition $hostPsVersion" }
if ($hostProcessPath -notmatch '(?i)WindowsPowerShell[\\/]v1\.0[\\/]powershell\.exe$') { throw "Unexpected PowerShell host process: $hostProcessPath" }
$hostEvidenceLine = "HOST_PS version=$hostPsVersion edition=$hostPsEdition process=$hostProcessPath pshome=$PSHOME"
Write-Output $hostEvidenceLine
$root = (Resolve-Path (Join-Path $PSScriptRoot "../../..")).Path
$csc = Join-Path $env:SystemRoot "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) { throw "csc.exe not found: $csc" }
if ([string]::IsNullOrWhiteSpace($RunId)) { $RunId = "P0-05-build-" + [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ") }
if ($RunId -notmatch '^P0-05-[A-Za-z0-9._-]+$') { throw "RunId must start with P0-05- and contain only safe ASCII characters" }
if ($Mode -notin @("standard","dpi")) { throw "Unsupported mode $Mode" }
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Invoke-NativeChecked([string]$Exe, [string[]]$ArgList, [string]$Label) {
    & $Exe @ArgList
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "$Label failed with exit code $code" }
}
function Get-Sha256Hex([byte[]]$Bytes) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($Bytes))).Replace("-","").ToLowerInvariant() }
    finally { $sha.Dispose() }
}
function Get-TextSha256([string]$Text) { return (Get-Sha256Hex ($utf8.GetBytes($Text))) }
function Get-FileSha([string]$Path) { return (Get-Sha256Hex ([IO.File]::ReadAllBytes($Path))) }
function Get-RelativePath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $base = $root.TrimEnd('\') + '\'
    if (-not $full.StartsWith($base, [StringComparison]::OrdinalIgnoreCase)) { throw "Input escapes worktree: $Path" }
    return $full.Substring($base.Length).Replace('\','/')
}
Push-Location $root
try {
    # The release manifest is only meaningful for a frozen, clean candidate worktree.
    $head = (& git -C $root rev-parse HEAD); if ($LASTEXITCODE -ne 0) { throw "git rev-parse HEAD failed" }
    $head = ([string]$head).Trim()
    $tree = (& git -C $root rev-parse "HEAD^{tree}"); if ($LASTEXITCODE -ne 0) { throw "git rev-parse tree failed" }
    $tree = ([string]$tree).Trim()
    $dirty = @(& git -C $root status --porcelain --untracked-files=normal)
    if ($LASTEXITCODE -ne 0) { throw "git status failed" }
    if ($dirty.Count -ne 0) { throw "worktree is not clean; refusing to build a frozen manifest" }
    $policyRel = @("data/public/released-divisions.json","data/public/division-names.csv","data/public/division-en-names.csv")
    $policyHash = @{}
    foreach ($rel in $policyRel) {
        $p = Join-Path $root $rel
        if (-not (Test-Path -LiteralPath $p -PathType Leaf)) { throw "Missing public policy file $rel" }
        $policyHash[$rel] = Get-FileSha $p
    }
    $policyVersion = "public-visibility-policy-v1"
    $outDir = Join-Path $root "dev/out/runs/$RunId/build/$Mode"
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    $exeOut = Join-Path $outDir "WARNerd.exe"
    $logPath = Join-Path $outDir "build.log"
    $configRel = "dev/tools/dpi/WARNerd.exe.config"
    $configSource = Join-Path $root $configRel
    $configOut = Join-Path $outDir "WARNerd.exe.config"
    $configRequired = ($Mode -eq "dpi")
    if ($configRequired -and -not (Test-Path -LiteralPath $configSource -PathType Leaf)) { throw "DPI host config missing: $configRel" }
    if (-not $configRequired -and (Test-Path -LiteralPath $configOut)) { throw "standard output directory must not contain WARNerd.exe.config" }
    # Read-only parse of the native build command from dev/build.bat. Never run the batch: it targets the root EXE.
    $rawLines = [IO.File]::ReadAllLines((Join-Path $root "dev/build.bat"), [Text.Encoding]::UTF8)
    $start = -1
    for ($i=0; $i -lt $rawLines.Length; $i++) { if ($rawLines[$i].TrimStart().StartsWith('"%CSC%" /nologo')) { $start=$i; break } }
    if ($start -lt 0) { throw "Cannot locate csc command in dev/build.bat" }
    $joined = ""
    for ($i=$start; $i -lt $rawLines.Length; $i++) {
        $part = $rawLines[$i].TrimEnd()
        if ($part.EndsWith('^')) { $joined += $part.Substring(0,$part.Length-1).TrimEnd() + " " } else { $joined += $part; break }
    }
    $tokens = @([regex]::Matches($joined, '"[^"]*"|\S+') | ForEach-Object { $_.Value.Trim('"') })
    if ($tokens.Count -lt 5 -or $tokens[0] -ne '%CSC%') { throw "Unexpected csc command shape in dev/build.bat" }
    $baseArgs = New-Object System.Collections.ArrayList
    foreach ($t in $tokens[1..($tokens.Count-1)]) { if (-not ([string]$t).ToLowerInvariant().StartsWith('/out:')) { [void]$baseArgs.Add([string]$t) } }
    $compilerArgs = New-Object System.Collections.ArrayList
    [void]$compilerArgs.Add("/out:$exeOut")
    foreach ($a in $baseArgs) { [void]$compilerArgs.Add($a) }
    if ($Mode -eq "dpi") {
        foreach ($a in @('/define:DPI_CANDIDATE','/win32manifest:dev\tools\dpi\app.manifest','/resource:dev\settings\settings.html,settings.html','dev\src\DpiWindow.cs','dev\src\DisplayGeometry.cs','dev\src\SettingsHost.cs','dev\tools\dpi\ViewportAudit.cs','dev\tools\dpi\Breakpoints.cs','dev\tools\dpi\Target.cs')) { [void]$compilerArgs.Add($a) }
    }
    $inputSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($rel in @("dev/build.bat","dev/tools/dpi/build.ps1","dev/tools/dpi/Target.cs") + $policyRel) { [void]$inputSet.Add($rel) }
    if ($configRequired) { [void]$inputSet.Add($configRel) }
    foreach ($a in $compilerArgs) {
        $text = [string]$a
        if ($text -match '^/(?:r|reference):(.+)$') {
            $ref = $Matches[1]
            # Framework assembly simple names resolve from the compiler framework directory, not worktree files.
            if ($ref -match '[\\/]' -or (Test-Path -LiteralPath (Join-Path $root $ref) -PathType Leaf)) { [void]$inputSet.Add((Get-RelativePath (Join-Path $root $ref))) }
        }
        elseif ($text -match '^/resource:(.+)$') { $src = $Matches[1].Split(',')[0]; [void]$inputSet.Add((Get-RelativePath (Join-Path $root $src))) }
        elseif ($text -match '\.cs$' -and -not $text.StartsWith('/')) { [void]$inputSet.Add((Get-RelativePath (Join-Path $root $text))) }
    }
    $inputs = New-Object System.Collections.ArrayList
    foreach ($rel in @($inputSet | Sort-Object)) {
        $fp = Join-Path $root ($rel.Replace('/','\'))
        if (-not (Test-Path -LiteralPath $fp -PathType Leaf)) { throw "Build input missing: $rel" }
        [void]$inputs.Add([ordered]@{ path=$rel; sha256=(Get-FileSha $fp); bytes=([IO.FileInfo]$fp).Length })
    }
    $manifestText = ""
    foreach ($item in $inputs) { $manifestText += $item.path + "`t" + $item.sha256 + "`n" }
    $inputsSha = Get-TextSha256 $manifestText
    $argText = (@($compilerArgs) -join "`n")
    $argsSha = Get-TextSha256 $argText
    $compilerVersion = (Get-Item -LiteralPath $csc).VersionInfo.FileVersion
    $started = [DateTime]::UtcNow
    $raw = @(& $csc @compilerArgs 2>&1 | ForEach-Object { [string]$_ })
    $code = $LASTEXITCODE
    $warnings = @($raw | Where-Object { $_ -match '(?i)warning\s+CS\d+' }).Count
    $errors = @($raw | Where-Object { $_ -match '(?i)error\s+CS\d+' }).Count
    if ($code -ne 0 -and $errors -eq 0) { $errors = 1 }
    $exeSha = $null; $exeExists = Test-Path -LiteralPath $exeOut -PathType Leaf
    if ($exeExists) { $exeSha = Get-FileSha $exeOut }
    $configSourceSha = $null; $configSha = $null; $configBytes = $null; $configOutputForManifest = $null
    $logText = $hostEvidenceLine + "`r`n" + ($raw -join "`r`n")
    [IO.File]::WriteAllText($logPath, $logText, $utf8)
    if ($configRequired) {
        $configSourceSha = Get-FileSha $configSource
        if ($code -eq 0 -and $errors -eq 0 -and $exeExists) {
            Copy-Item -LiteralPath $configSource -Destination $configOut -Force
            if (-not (Test-Path -LiteralPath $configOut -PathType Leaf)) { throw "DPI config copy failed" }
            $configSha = Get-FileSha $configOut
            $configBytes = ([IO.FileInfo]$configOut).Length
            $configOutputForManifest = $configOut
            if ($configSha -ne $configSourceSha) { throw "DPI config copied hash differs from source" }
        }
    } elseif (Test-Path -LiteralPath $configOut) { throw "standard build must not emit WARNerd.exe.config" }
    $dirtyAfter = @(& git -C $root status --porcelain --untracked-files=normal)
    $cleanAfter = ($LASTEXITCODE -eq 0 -and $dirtyAfter.Count -eq 0)
    $manifest = [ordered]@{
        schema = "warnerd-build-manifest-v1"
        mode = $Mode
        run_id = $RunId
        built_at_utc = [DateTime]::UtcNow.ToString("o")
        git_head = $head
        git_tree_oid = $tree
        worktree_clean = $cleanAfter
        host_ps_version = $hostPsVersion
        host_ps_edition = $hostPsEdition
        host_process_path = $hostProcessPath
        host_pshome = $PSHOME
        compiler_version = $compilerVersion
        compiler_path = $csc
        compiler_args_sha256 = $argsSha
        compiler_args = @($compilerArgs)
        compiler_exit_code = $code
        warning_count = $warnings
        error_count = $errors
        exe_path = $exeOut
        exe_sha256 = $exeSha
        exe_bytes = if ($exeExists) { ([IO.FileInfo]$exeOut).Length } else { $null }
        exe_config_required = $configRequired
        exe_config_input = if ($configRequired) { $configRel } else { $null }
        exe_config_output = $configOutputForManifest
        exe_config_sha256 = $configSha
        exe_config_bytes = $configBytes
        public_policy_version = $policyVersion
        public_policy_json_sha256 = $policyHash[$policyRel[0]]
        public_policy_zh_sha256 = $policyHash[$policyRel[1]]
        public_policy_en_sha256 = $policyHash[$policyRel[2]]
        inputs_manifest_sha256 = $inputsSha
        inputs = @($inputs.ToArray())
        compiler_log = $logPath
        build_seconds = [Math]::Round(([DateTime]::UtcNow - $started).TotalSeconds, 2)
    }
    $manifestPath = Join-Path $outDir ("build-"+$Mode+".json")
    [IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 8), $utf8)
    if ($code -ne 0) { throw "Compiler exit code $code" }
    if ($warnings -ne 0 -or $errors -ne 0) { throw "Compiler reported warnings=$warnings errors=$errors" }
    if (-not $exeExists) { throw "Compiler output missing: $exeOut" }
    if ($configRequired -and ($null -eq $configSha -or $configSha -ne $configSourceSha)) { throw "DPI host config verification failed" }
    if (-not $configRequired -and (Test-Path -LiteralPath $configOut)) { throw "standard build emitted forbidden config" }
    if (-not $cleanAfter) { throw "Worktree changed during build" }
    Write-Output ("BUILD_OK mode="+$Mode+" run="+$RunId+" exe_sha256="+$exeSha+" inputs="+$inputs.Count+" config="+$(if($configRequired){$configSha}else{"absent"})+" manifest="+$manifestPath)
} finally { Pop-Location }
