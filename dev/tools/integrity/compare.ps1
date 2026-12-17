param(
 [string]$FixtureRoot='',
 [string]$BindingRelativePath='',
 [Parameter(Mandatory)][string]$RunId,
 [Parameter(Mandatory)][ValidateSet('prebind','final')][string]$Action,
 [switch]$Real,
 [string]$ApprovalFile='',
 [string]$ApprovalSha256=''
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$script:C2LibMode=$true
. ([IO.Path]::Combine($PSScriptRoot,'custody.ps1'))
function Get-C2UtcDate([string]$Text){
 $dt=[DateTimeOffset]::MinValue
 if(-not [DateTimeOffset]::TryParseExact($Text,'yyyy-MM-ddTHH:mm:ss.fffffffZ',[Globalization.CultureInfo]::InvariantCulture,[Globalization.DateTimeStyles]::AssumeUniversal,[ref]$dt)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 return $dt
}
function Test-C2BytesEqual([byte[]]$A,[byte[]]$B){
 if($A.Length -ne $B.Length){ return $false }
 $d=0; for($i=0;$i -lt $A.Length;$i++){ $d=$d -bor ($A[$i] -bxor $B[$i]) }
 return ($d -eq 0)
}
function Get-C2ProgramHash { param([string]$FullPath)
 $pre=Get-C2StatInfoCompare $FullPath 'BASELINE_DRIFT'
 if(($pre.Links -lt 1) -or (($pre.Attr -band [uint32][IO.FileAttributes]::Directory) -ne 0) -or (($pre.Attr -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0)){ Throw-C2 'BASELINE_DRIFT' }
 $fs=$null; $sha=[Security.Cryptography.SHA256]::Create(); $hash=$null
 try {
  try { $fs=[IO.File]::Open($FullPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)) } catch { Throw-C2 'BASELINE_DRIFT' }
  if([uint64]$fs.Length -ne $pre.Length){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  try { $hash=$sha.ComputeHash($fs) } catch { Throw-C2 'BASELINE_DRIFT' }
  if([uint64]$fs.Position -ne $pre.Length -or [uint64]$fs.Length -ne $pre.Length){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  $fs.Dispose(); $fs=$null
  $post=Get-C2StatInfoCompare $FullPath 'BASELINE_DRIFT'
  if((('{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}' -f $pre.Attr,$pre.Vol,$pre.IdxHi,$pre.IdxLo,$pre.Links,$pre.Length,$pre.Creation,$pre.Write) -cne ('{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}' -f $post.Attr,$post.Vol,$post.IdxHi,$post.IdxLo,$post.Links,$post.Length,$post.Creation,$post.Write))){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  return [Convert]::ToHexString($hash).ToLowerInvariant()
 } finally { if($sha){$sha.Dispose()}; if($fs){$fs.Dispose()}; if($null -ne $hash){ [Array]::Clear($hash,0,$hash.Length) } }
}
function Get-C2StatInfoCompare { param([string]$FullPath,[string]$ErrorCode)
 $s=[C2Native]::Stat($FullPath); if($null -eq $s){ Throw-C2 $ErrorCode }
 $len=([uint64]$s[5] * 4294967296) + [uint64]$s[6]
 return [pscustomobject]@{Attr=[uint32]$s[0];Vol=[uint32]$s[1];IdxHi=[uint32]$s[2];IdxLo=[uint32]$s[3];Links=[uint32]$s[4];Length=$len;Creation=[int64]$s[7];Write=[int64]$s[8]}
}
function Assert-C2ActualToolHash { param($Context,[string]$Name,[string]$Hash)
 if($Name -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 Assert-C2ToolApproved $Context $Name $Hash
 $p=[IO.Path]::Combine($PSScriptRoot,$Name)
 if(-not [IO.File]::Exists($p)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2FileSha256Hex $p) -cne $Hash){ Throw-C2 'MANIFEST_AUTH_FAILED' }
}
function Assert-C2DomainPayload {
 param([object]$D,[string]$Did,[byte[]]$KeyContent)
 foreach($k in 'domainId','files','directories','junctions','stats','recordsMac'){ if($D -isnot [System.Collections.Specialized.OrderedDictionary] -or -not $D.Contains($k)){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 if($D.Count -ne 6 -or (Get-C2ReqString $D 'domainId') -cne $Did){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $st=Get-C2ReqObject $D 'stats'; if($st.Count -ne $script:C2StatNames.Length){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 foreach($n in $script:C2StatNames){ [void](Get-C2ReqUInt $st $n) }
 $files=Get-C2ReqArray $D 'files'; $dirs=Get-C2ReqArray $D 'directories'; $js=Get-C2ReqArray $D 'junctions'
 $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
 $dirPaths=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
 $idGroups=[Collections.Generic.Dictionary[string,int]]::new([StringComparer]::Ordinal)
 $idLinks=[Collections.Generic.Dictionary[string,uint64]]::new([StringComparer]::Ordinal)
 $sum=[uint64]0; $hardEntries=0; $zeroFiles=0; $emptyCount=0; $last=''
 foreach($r in $files){
  if($r -isnot [System.Collections.Specialized.OrderedDictionary] -or $r.Count -ne 5){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $p=Get-C2ReqString $r 'pathId'; $ct=Get-C2ReqString $r 'contentTag'; $len=Get-C2ReqUInt $r 'length'; $idt=Get-C2ReqString $r 'idTag'; $lc=Get-C2ReqUInt $r 'linkCount'
  $pb=ConvertFrom-C2Base64 $p 32; [void](ConvertFrom-C2Base64 $ct 32); [void](ConvertFrom-C2Base64 $idt 32)
  $hex=[Convert]::ToHexString($pb); if($last -ne '' -and [StringComparer]::Ordinal.Compare($last,$hex) -ge 0){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $last=$hex
  if(-not $seen.Add($hex)){ Throw-C2 'MANIFEST_AUTH_FAILED' }; if($lc -lt 1){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $sum=[uint64]($sum + $len); if($len -eq 0){ $zeroFiles++ }; if($lc -gt 1){ $hardEntries++ }
  if($idGroups.ContainsKey($idt)){ $idGroups[$idt]=$idGroups[$idt]+1; if($idLinks[$idt] -ne $lc){ Throw-C2 'MANIFEST_AUTH_FAILED' } } else { $idGroups.Add($idt,1); $idLinks.Add($idt,$lc) }
 }
 $last=''
 foreach($r in $dirs){
  if($r -isnot [System.Collections.Specialized.OrderedDictionary] -or $r.Count -ne 3){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $p=Get-C2ReqString $r 'pathId'; $idt=Get-C2ReqString $r 'idTag'; $em=Get-C2ReqUInt $r 'empty'
  $pb=ConvertFrom-C2Base64 $p 32; [void](ConvertFrom-C2Base64 $idt 32); if($em -ne 0 -and $em -ne 1){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $hex=[Convert]::ToHexString($pb); if($last -ne '' -and [StringComparer]::Ordinal.Compare($last,$hex) -ge 0){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $last=$hex
  if(-not $seen.Add($hex)){ Throw-C2 'MANIFEST_AUTH_FAILED' }; [void]$dirPaths.Add($p); if($em -eq 1){ $emptyCount++ }
 }
 $last=''
 foreach($r in $js){
  if($r -isnot [System.Collections.Specialized.OrderedDictionary] -or $r.Count -ne 4){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $p=Get-C2ReqString $r 'pathId'; $tp=Get-C2ReqString $r 'targetPathId'; $rt=Get-C2ReqString $r 'reparseType'; $idt=Get-C2ReqString $r 'idTag'
  if($rt -cne 'mount-point'){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $pb=ConvertFrom-C2Base64 $p 32; [void](ConvertFrom-C2Base64 $tp 32); [void](ConvertFrom-C2Base64 $idt 32)
  if(-not $dirPaths.Contains($tp)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $hex=[Convert]::ToHexString($pb); if($last -ne '' -and [StringComparer]::Ordinal.Compare($last,$hex) -ge 0){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $last=$hex
  if(-not $seen.Add($hex)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 }
 $groups=0
 foreach($k in $idGroups.Keys){ $obs=[uint64]$idGroups[$k]; $exp=[uint64]$idLinks[$k]; if($obs -ne $exp){ Throw-C2 'MANIFEST_AUTH_FAILED' }; if($exp -gt 1){ $groups++ } }
 $chk=[ordered]@{fileCount=[uint64]$files.Length;directoryCount=[uint64]$dirs.Length;totalBytes=$sum;reparsePointCount=[uint64]$js.Length;emptyDirectoryCount=[uint64]$emptyCount;hardLinkEntries=[uint64]$hardEntries;hardLinkGroups=[uint64]$groups;zeroByteFileCount=[uint64]$zeroFiles}
 foreach($n in $script:C2StatNames){ if((Get-C2ReqUInt $st $n) -ne [uint64]$chk[$n]){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 $stored=ConvertFrom-C2Base64 (Get-C2ReqString $D 'recordsMac') 32
 $computed=ConvertFrom-C2Base64 (Get-C2DomainMac $KeyContent $D) 32
 if(-not (Test-C2BytesEqual $stored $computed)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
}
function Read-C2ResultEnvelope {
 param($Context,[string]$RunId,[string]$ExpectedPhase,[string]$ExpectedAttempt,[string]$ResultPath,$Keys)
 if(-not [IO.File]::Exists($ResultPath)){ Throw-C2 'RECOVERY_UNSAFE' }
 $root=Read-C2JsonFileStrict $ResultPath 67108864
 if($root -isnot [System.Collections.Specialized.OrderedDictionary] -or $root.Count -ne 2 -or -not ($root.Contains('integrityPayload') -and $root.Contains('auditEnvelope'))){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $p=Get-C2ReqObject $root 'integrityPayload'; $e=Get-C2ReqObject $root 'auditEnvelope'
 if($p.Count -ne 8 -or -not ($p.Contains('format') -and $p.Contains('contractVersion') -and $p.Contains('runId') -and $p.Contains('keyGroupId') -and $p.Contains('bindingSha256') -and $p.Contains('coveragePolicySha256') -and $p.Contains('programSha256') -and $p.Contains('domains'))){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 foreach($k in 'format','contractVersion','runId','phase','attemptId','executor','timestampUtc','toolVersion','toolHashes','keyGroupId','bindingSha256','coveragePolicySha256','programSha256','payloadSha256','envelopeMac'){ if(-not $e.Contains($k)){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 if($e.Count -ne 15){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $primary=if($ExpectedPhase -ceq 'before-main' -or $ExpectedPhase -ceq 'after-main'){ 'scan.ps1' } else { 'verify.ps1' }
 if((Get-C2ReqString $e 'format') -cne 'c2-audit-envelope-v1'){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $e 'contractVersion') -cne $script:C2ContractVersion){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $e 'runId') -cne $RunId -or (Get-C2ReqString $e 'phase') -cne $ExpectedPhase -or (Get-C2ReqString $e 'attemptId') -cne $ExpectedAttempt){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $e 'executor') -cne (Get-C2ReqString $Context.Binding 'executor')){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 [void](Get-C2UtcDate (Get-C2ReqString $e 'timestampUtc'))
 if((Get-C2ReqString $e 'toolVersion') -cne $script:C2ToolVersion){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $e 'keyGroupId') -cne $Keys.KeyGroupId){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $e 'bindingSha256') -cne $Context.BindingSha256 -or (Get-C2ReqString $e 'coveragePolicySha256') -cne $Context.PolicySha256 -or (Get-C2ReqString $e 'programSha256') -cne $Context.ProgramSha256){ Throw-C2 'BASELINE_DRIFT' }
 if((Get-C2ReqString $e 'payloadSha256') -notmatch '^[0-9a-f]{64}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $th=Get-C2ReqObject $e 'toolHashes'
 if(Test-C2RealContext $Context){
  if($th.Count -ne 5 -or -not ($th.Contains('custody.ps1') -and $th.Contains('scan.ps1') -and $th.Contains('verify.ps1') -and $th.Contains('compare.ps1') -and $th.Contains('tests/run.ps1'))){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  foreach($tn in @('custody.ps1','scan.ps1','verify.ps1','compare.ps1','tests/run.ps1')){ if((Get-C2ReqString $th $tn) -cne (Get-C2ReqString $Context.ToolHashes $tn)){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 } else {
  if($th.Count -ne 2 -or -not ($th.Contains('custody.ps1') -and $th.Contains($primary))){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  Assert-C2ActualToolHash $Context 'custody.ps1' (Get-C2ReqString $th 'custody.ps1')
  Assert-C2ActualToolHash $Context $primary (Get-C2ReqString $th $primary)
 }
 $storedMac=ConvertFrom-C2Base64 (Get-C2ReqString $e 'envelopeMac') 32
 $calcMac=ConvertFrom-C2Base64 (Get-C2EnvelopeMac $Keys.KeyContent $e) 32
 if(-not (Test-C2BytesEqual $storedMac $calcMac)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $p 'format') -cne 'c2-integrity-payload-v1' -or (Get-C2ReqString $p 'contractVersion') -cne $script:C2ContractVersion){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $p 'runId') -cne $RunId -or (Get-C2ReqString $p 'keyGroupId') -cne $Keys.KeyGroupId){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $p 'bindingSha256') -cne (Get-C2ReqString $e 'bindingSha256') -or (Get-C2ReqString $p 'coveragePolicySha256') -cne (Get-C2ReqString $e 'coveragePolicySha256') -or (Get-C2ReqString $p 'programSha256') -cne (Get-C2ReqString $e 'programSha256')){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $ds=Get-C2ReqArray $p 'domains'; if($ds.Length -ne 4){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 for($i=0;$i -lt 4;$i++){ Assert-C2DomainPayload $ds[$i] $script:C2Domains[$i] $Keys.KeyContent }
 if((Get-C2PayloadDigest $p) -cne (Get-C2ReqString $e 'payloadSha256')){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 return [pscustomobject]@{Payload=$p;Envelope=$e;PayloadSha=(Get-C2ReqString $e 'payloadSha256');EnvelopeMac=(Get-C2ReqString $e 'envelopeMac');ResultPath=$ResultPath}
}
function Assert-C2PayloadEqual { param([object]$A,[object]$B)
 foreach($n in 'format','contractVersion','runId','keyGroupId','bindingSha256','coveragePolicySha256','programSha256'){ if((Get-C2ReqString $A $n) -cne (Get-C2ReqString $B $n)){ Throw-C2 'INTEGRITY_MISMATCH' } }
 $da=Get-C2ReqArray $A 'domains'; $db=Get-C2ReqArray $B 'domains'
 if($da.Length -ne 4 -or $db.Length -ne 4){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 for($i=0;$i -lt 4;$i++){
  $a=$da[$i]; $b=$db[$i]
  if((Get-C2ReqString $a 'domainId') -cne (Get-C2ReqString $b 'domainId') -or (Get-C2ReqString $a 'recordsMac') -cne (Get-C2ReqString $b 'recordsMac')){ Throw-C2 'INTEGRITY_MISMATCH' }
  $sa=Get-C2ReqObject $a 'stats'; $sb=Get-C2ReqObject $b 'stats'
  foreach($n in $script:C2StatNames){ if((Get-C2ReqUInt $sa $n) -ne (Get-C2ReqUInt $sb $n)){ Throw-C2 'INTEGRITY_MISMATCH' } }
  $fa=Get-C2ReqArray $a 'files'; $fb=Get-C2ReqArray $b 'files'; if($fa.Length -ne $fb.Length){ Throw-C2 'INTEGRITY_MISMATCH' }
  for($j=0;$j -lt $fa.Length;$j++){ foreach($n in 'pathId','contentTag','idTag'){ if((Get-C2ReqString $fa[$j] $n) -cne (Get-C2ReqString $fb[$j] $n)){ Throw-C2 'INTEGRITY_MISMATCH' } }; foreach($n in 'length','linkCount'){ if((Get-C2ReqUInt $fa[$j] $n) -ne (Get-C2ReqUInt $fb[$j] $n)){ Throw-C2 'INTEGRITY_MISMATCH' } } }
  $dira=Get-C2ReqArray $a 'directories'; $dirb=Get-C2ReqArray $b 'directories'; if($dira.Length -ne $dirb.Length){ Throw-C2 'INTEGRITY_MISMATCH' }
  for($j=0;$j -lt $dira.Length;$j++){ foreach($n in 'pathId','idTag'){ if((Get-C2ReqString $dira[$j] $n) -cne (Get-C2ReqString $dirb[$j] $n)){ Throw-C2 'INTEGRITY_MISMATCH' } }; if((Get-C2ReqUInt $dira[$j] 'empty') -ne (Get-C2ReqUInt $dirb[$j] 'empty')){ Throw-C2 'INTEGRITY_MISMATCH' } }
  $ja=Get-C2ReqArray $a 'junctions'; $jb=Get-C2ReqArray $b 'junctions'; if($ja.Length -ne $jb.Length){ Throw-C2 'INTEGRITY_MISMATCH' }
  for($j=0;$j -lt $ja.Length;$j++){ foreach($n in 'pathId','targetPathId','reparseType','idTag'){ if((Get-C2ReqString $ja[$j] $n) -cne (Get-C2ReqString $jb[$j] $n)){ Throw-C2 'INTEGRITY_MISMATCH' } } }
 }
}
function Get-C2PhaseAttemptInfo {
 param($Context,[string]$RunId,[string]$Phase)
 $empty=[pscustomobject]@{Phase=$Phase;Attempts=@();Selected=$null}
 $runDir=[IO.Path]::Combine($Context.ReceiptsRoot,$RunId)
 if(-not [IO.Directory]::Exists($runDir)){ return $empty }
 Assert-C2ContextPath $Context $runDir
 $evDir=[IO.Path]::Combine($runDir,'events')
 if(-not [IO.Directory]::Exists($evDir)){ return $empty }
 Assert-C2ContextPath $Context $evDir
 if([IO.File]::Exists([IO.Path]::Combine($evDir,($Phase + '.terminal')))){ Throw-C2 'RECOVERY_UNSAFE' }
 $task=Get-C2ReqString $Context.Binding 'taskId'
 $evPat='^' + [regex]::Escape($Phase) + '-(a[0-9]{3,})\.events\.jsonl$'
 $resPat='^' + [regex]::Escape($task) + '-integrity-' + [regex]::Escape($RunId) + '-' + [regex]::Escape($Phase) + '-(a[0-9]{3,})\.json$'
 $evList=[Collections.Generic.List[object]]::new()
 foreach($p in [IO.Directory]::GetFiles($evDir)){ $fn=[IO.Path]::GetFileName($p); $m=[regex]::Match($fn,$evPat); if($m.Success){ [void]$evList.Add([pscustomobject]@{Num=[int]$m.Groups[1].Value.Substring(1);Attempt=$m.Groups[1].Value;Path=$p}) } }
 $evArr=@($evList | Sort-Object Num)
 $resMap=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
 foreach($p in [IO.Directory]::GetFiles($runDir)){ $fn=[IO.Path]::GetFileName($p); $m=[regex]::Match($fn,$resPat); if($m.Success){ $a=$m.Groups[1].Value; if($resMap.ContainsKey($a)){ Throw-C2 'RECOVERY_UNSAFE' }; $resMap.Add($a,$p) } }
 $attList=[Collections.Generic.List[object]]::new(); $completed=0; $selected=$null; $expected=1
 foreach($ef in $evArr){
  if($ef.Num -ne $expected){ Throw-C2 'RECOVERY_UNSAFE' }; $expected++
  try { $lines=[IO.File]::ReadAllLines($ef.Path,[Text.UTF8Encoding]::new($false,$true)) } catch { Throw-C2 'RECOVERY_UNSAFE' }
  if($null -eq $lines -or $lines.Length -eq 0){ Throw-C2 'RECOVERY_UNSAFE' }
  $status='INCOMPLETE'; $startedUtc=''; $terminalUtc=''; $code=''; $startedAt=$null; $terminalAt=$null; $termSeen=$false; $first=$true
  foreach($ln in $lines){
   if([string]::IsNullOrWhiteSpace($ln)){ Throw-C2 'RECOVERY_UNSAFE' }
   $ev=$null; try { $ev=ConvertFrom-C2Json $ln } catch { Throw-C2 'RECOVERY_UNSAFE' }
   if($ev -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'RECOVERY_UNSAFE' }
   $en=Get-C2ReqString $ev 'event'; $ts=Get-C2ReqString $ev 'timestampUtc'; $er=Get-C2ReqString $ev 'runId'; $ep=Get-C2ReqString $ev 'phase'; $ea=Get-C2ReqString $ev 'attemptId'
   if($er -cne $RunId -or $ep -cne $Phase -or $ea -cne $ef.Attempt){ Throw-C2 'RECOVERY_UNSAFE' }
   $dt=Get-C2UtcDate $ts
   if($first){ if($en -cne 'STARTED'){ Throw-C2 'RECOVERY_UNSAFE' }; $first=$false; $startedUtc=$ts; $startedAt=$dt; continue }
   if($en -cne 'COMPLETED' -and $en -cne 'FAILED' -and $en -cne 'INCOMPLETE'){ Throw-C2 'RECOVERY_UNSAFE' }
   if($termSeen){ Throw-C2 'RECOVERY_UNSAFE' }
   $termSeen=$true; $terminalUtc=$ts; $terminalAt=$dt; $status=$en
   if($en -ceq 'FAILED'){ if($ev.Contains('code')){ $code=Get-C2ReqString $ev 'code' }; if($script:C2TerminalCodes -ccontains $code){ Throw-C2 'RECOVERY_UNSAFE' } }
  }
  if($first){ Throw-C2 'RECOVERY_UNSAFE' }
  if(-not $termSeen){ $status='INCOMPLETE'; $terminalUtc=''; $terminalAt=$startedAt }
  $rp=''
  if($status -ceq 'COMPLETED'){ if(-not $resMap.ContainsKey($ef.Attempt)){ Throw-C2 'RECOVERY_UNSAFE' }; $rp=$resMap[$ef.Attempt]; $completed++; if($completed -gt 1){ Throw-C2 'RECOVERY_UNSAFE' } }
  else { if($resMap.ContainsKey($ef.Attempt)){ Throw-C2 'RECOVERY_UNSAFE' } }
  $ao=[pscustomobject]@{AttemptId=$ef.Attempt;Status=$status;StartedUtc=$startedUtc;StartedAt=$startedAt;TerminalUtc=$terminalUtc;TerminalAt=$terminalAt;Code=$code;ResultPath=$rp}
  [void]$attList.Add($ao); if($status -ceq 'COMPLETED'){ $selected=$ao }
 }
 $attSet=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
 foreach($a in $attList){ [void]$attSet.Add($a.AttemptId) }
 foreach($k in $resMap.Keys){ if(-not $attSet.Contains($k)){ Throw-C2 'RECOVERY_UNSAFE' } }
 if($null -ne $selected -and $selected.AttemptId -cne $attList[$attList.Count-1].AttemptId){ Throw-C2 'RECOVERY_UNSAFE' }
 return [pscustomobject]@{Phase=$Phase;Attempts=$attList.ToArray();Selected=$selected}
}
function Get-C2AttemptAuditDigest { param([string]$RunId,[object[]]$Infos)
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'attempt-audit-v1'; Add-C2F $f 'S' $RunId; Add-C2F $f 'U' ([uint64]$Infos.Length)
 foreach($info in $Infos){ Add-C2F $f 'S' $info.Phase; $aa=@($info.Attempts); Add-C2F $f 'U' ([uint64]$aa.Length); foreach($a in $aa){ Add-C2F $f 'S' $a.AttemptId; Add-C2F $f 'S' $a.Status; Add-C2F $f 'S' $a.StartedUtc; Add-C2F $f 'S' $a.TerminalUtc; Add-C2F $f 'S' $a.Code } }
 return Get-C2Sha256Hex (ConvertTo-C2Encode $f)
}
function Get-C2ComparePath { param($Context,[string]$RunId,[string]$Kind)
 if($Kind -cne 'prebind' -and $Kind -cne 'final'){ Throw-C2 'RECOVERY_UNSAFE' }
 return [IO.Path]::Combine($Context.ReceiptsRoot,$RunId,((Get-C2ReqString $Context.Binding 'taskId') + '-integrity-' + $RunId + '-' + $Kind + '.json'))
}
function Get-C2PrebindMac { param([byte[]]$KeyContent,[object]$R)
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'prebind-record-v1'
 foreach($n in 'format','contractVersion','runId','keyGroupId','bindingSha256','coveragePolicySha256','programSha256','executor','timestampUtc','attemptsDigest'){ Add-C2F $f 'S' (Get-C2ReqString $R $n) }
 $b=Get-C2ReqArray $R 'bound'; Add-C2F $f 'U' ([uint64]$b.Length)
 foreach($x in $b){ if($x -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'S' (Get-C2ReqString $x 'phase'); Add-C2F $f 'S' (Get-C2ReqString $x 'attemptId'); Add-C2F $f 'S' (Get-C2ReqString $x 'envelopeMac'); Add-C2F $f 'S' (Get-C2ReqString $x 'payloadSha256') }
 return [Convert]::ToBase64String((Get-C2Hmac $KeyContent (ConvertTo-C2Encode $f)))
}
function Get-C2FinalMac { param([byte[]]$KeyContent,[object]$R)
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'final-receipt-v1'
 foreach($n in 'format','contractVersion','runId','keyGroupId','bindingSha256','coveragePolicySha256','programSha256','executor','timestampUtc','prebindMac','payloadSha256','attemptsDigest'){ Add-C2F $f 'S' (Get-C2ReqString $R $n) }
 $ph=Get-C2ReqArray $R 'phases'; Add-C2F $f 'U' ([uint64]$ph.Length)
 foreach($x in $ph){ if($x -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'S' (Get-C2ReqString $x 'phase'); Add-C2F $f 'S' (Get-C2ReqString $x 'attemptId'); Add-C2F $f 'S' (Get-C2ReqString $x 'envelopeMac') }
 if($R.Contains('retentionUntilUtc')){ Add-C2F $f 'S' 'retention-v1'; Add-C2F $f 'S' (Get-C2ReqString $R 'retentionUntilUtc'); Add-C2F $f 'S' (Get-C2ReqString $R 'retentionPolicy') }
 return [Convert]::ToBase64String((Get-C2Hmac $KeyContent (ConvertTo-C2Encode $f)))
}
function Assert-C2FinalGate { param($Context,[string]$FixtureRoot,[string]$BindingRelativePath)
 if(Test-C2RealContext $Context){
  $c2=Resolve-C2RealContext -ApprovalFile $Context.ApprovalFile -ApprovalSha256 $Context.ApprovalSha256 -ToolDir $PSScriptRoot -RunId $Context.RunId
  if($c2.BindingSha256 -cne $Context.BindingSha256 -or $c2.PolicySha256 -cne $Context.PolicySha256 -or $c2.ProgramSha256 -cne $Context.ProgramSha256 -or $c2.CustodyRoot -cne $Context.CustodyRoot -or $c2.ReceiptsRoot -cne $Context.ReceiptsRoot){ Throw-C2 'BASELINE_DRIFT' }
  return
 }
 $p=Get-C2ProgramHash $Context.ProgramPath; if($p -cne $Context.ProgramSha256){ Throw-C2 'BASELINE_DRIFT' }
 $c2=Read-C2Binding -FixtureRoot $FixtureRoot -BindingRelativePath $BindingRelativePath
 if($c2.BindingSha256 -cne $Context.BindingSha256 -or $c2.PolicySha256 -cne $Context.PolicySha256 -or $c2.ProgramSha256 -cne $Context.ProgramSha256){ Throw-C2 'BASELINE_DRIFT' }
}
function Invoke-C2ComparePrebind { param($Context,[string]$RunId,$Keys)
 $prePath=Get-C2ComparePath $Context $RunId 'prebind'; $finPath=Get-C2ComparePath $Context $RunId 'final'
 if([IO.File]::Exists($prePath) -or [IO.File]::Exists($finPath)){ Throw-C2 'RECOVERY_UNSAFE' }
 $am=Get-C2PhaseAttemptInfo $Context $RunId 'after-main'; $av=Get-C2PhaseAttemptInfo $Context $RunId 'after-verify'
 if((@($am.Attempts).Length -ne 0) -or (@($av.Attempts).Length -ne 0)){ Throw-C2 'RECOVERY_UNSAFE' }
 $bm=Get-C2PhaseAttemptInfo $Context $RunId 'before-main'; $bv=Get-C2PhaseAttemptInfo $Context $RunId 'before-verify'
 if($null -eq $bm.Selected -or $null -eq $bv.Selected){ Throw-C2 'RECOVERY_UNSAFE' }
 $r1=Read-C2ResultEnvelope $Context $RunId 'before-main' $bm.Selected.AttemptId $bm.Selected.ResultPath $Keys
 $r2=Read-C2ResultEnvelope $Context $RunId 'before-verify' $bv.Selected.AttemptId $bv.Selected.ResultPath $Keys
 Assert-C2PayloadEqual $r1.Payload $r2.Payload
 if($r1.PayloadSha -cne $r2.PayloadSha){ Throw-C2 'INTEGRITY_MISMATCH' }
 $now=Get-C2UtcString; $nowDt=Get-C2UtcDate $now
 foreach($info in $bm,$bv){ foreach($a in @($info.Attempts)){ if($a.StartedAt -gt $nowDt -or $a.TerminalAt -gt $nowDt){ Throw-C2 'RECOVERY_UNSAFE' } } }
 $digest=Get-C2AttemptAuditDigest $RunId @($bm,$bv)
 $b1=[ordered]@{phase='before-main';attemptId=$bm.Selected.AttemptId;envelopeMac=$r1.EnvelopeMac;payloadSha256=$r1.PayloadSha}
 $b2=[ordered]@{phase='before-verify';attemptId=$bv.Selected.AttemptId;envelopeMac=$r2.EnvelopeMac;payloadSha256=$r2.PayloadSha}
 $rec=[ordered]@{format='c2-prebind-v1';contractVersion=$script:C2ContractVersion;runId=$RunId;keyGroupId=$Keys.KeyGroupId;bindingSha256=$Context.BindingSha256;coveragePolicySha256=$Context.PolicySha256;programSha256=$Context.ProgramSha256;executor=(Get-C2ReqString $Context.Binding 'executor');timestampUtc=$now;attemptsDigest=$digest;bound=@($b1,$b2)}
 $rec['prebindMac']=Get-C2PrebindMac $Keys.KeyContent $rec
 Assert-C2FinalGate $Context $FixtureRoot $BindingRelativePath
 Write-C2NewFile $prePath ($rec | ConvertTo-Json -Depth 8 -Compress)
}
function Invoke-C2CompareFinal { param($Context,[string]$RunId,$Keys)
 $prePath=Get-C2ComparePath $Context $RunId 'prebind'; $finPath=Get-C2ComparePath $Context $RunId 'final'
 if([IO.File]::Exists($finPath)){ Throw-C2 'RECOVERY_UNSAFE' }
 if(-not [IO.File]::Exists($prePath)){ Throw-C2 'RECOVERY_UNSAFE' }
 $pre=Read-C2JsonFileStrict $prePath 67108864
 foreach($k in 'format','contractVersion','runId','keyGroupId','bindingSha256','coveragePolicySha256','programSha256','executor','timestampUtc','attemptsDigest','bound','prebindMac'){ if($pre -isnot [System.Collections.Specialized.OrderedDictionary] -or -not $pre.Contains($k)){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 if($pre.Count -ne 12 -or (Get-C2ReqString $pre 'format') -cne 'c2-prebind-v1' -or (Get-C2ReqString $pre 'contractVersion') -cne $script:C2ContractVersion){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $pre 'runId') -cne $RunId -or (Get-C2ReqString $pre 'keyGroupId') -cne $Keys.KeyGroupId -or (Get-C2ReqString $pre 'executor') -cne (Get-C2ReqString $Context.Binding 'executor')){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $pre 'bindingSha256') -cne $Context.BindingSha256 -or (Get-C2ReqString $pre 'coveragePolicySha256') -cne $Context.PolicySha256 -or (Get-C2ReqString $pre 'programSha256') -cne $Context.ProgramSha256){ Throw-C2 'BASELINE_DRIFT' }
 $preTime=Get-C2UtcDate (Get-C2ReqString $pre 'timestampUtc')
 if((Get-C2ReqString $pre 'attemptsDigest') -notmatch '^[0-9a-f]{64}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $bnd=Get-C2ReqArray $pre 'bound'; if($bnd.Length -ne 2){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 for($i=0;$i -lt 2;$i++){ $x=$bnd[$i]; if($x -isnot [System.Collections.Specialized.OrderedDictionary] -or $x.Count -ne 4){ Throw-C2 'MANIFEST_AUTH_FAILED' }; if((Get-C2ReqString $x 'phase') -cne $script:C2Phases[$i]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; if((Get-C2ReqString $x 'attemptId') -notmatch '^a[0-9]{3,}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' }; [void](ConvertFrom-C2Base64 (Get-C2ReqString $x 'envelopeMac') 32); if((Get-C2ReqString $x 'payloadSha256') -notmatch '^[0-9a-f]{64}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 $storedPre=ConvertFrom-C2Base64 (Get-C2ReqString $pre 'prebindMac') 32; $calcPre=ConvertFrom-C2Base64 (Get-C2PrebindMac $Keys.KeyContent $pre) 32
 if(-not (Test-C2BytesEqual $storedPre $calcPre)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $infos=[Collections.Generic.List[object]]::new()
 foreach($phase in $script:C2Phases){ $inf=Get-C2PhaseAttemptInfo $Context $RunId $phase; if($null -eq $inf.Selected){ Throw-C2 'RECOVERY_UNSAFE' }; [void]$infos.Add($inf) }
 $beforeDigest=Get-C2AttemptAuditDigest $RunId @($infos[0],$infos[1])
 if($beforeDigest -cne (Get-C2ReqString $pre 'attemptsDigest')){ Throw-C2 'RECOVERY_UNSAFE' }
 for($i=0;$i -lt 2;$i++){ foreach($a in @($infos[$i].Attempts)){ if($a.StartedAt -gt $preTime -or $a.TerminalAt -gt $preTime){ Throw-C2 'RECOVERY_UNSAFE' } } }
 for($i=2;$i -lt 4;$i++){ foreach($a in @($infos[$i].Attempts)){ if($a.StartedAt -lt $preTime){ Throw-C2 'RECOVERY_UNSAFE' } } }
 $results=[Collections.Generic.List[object]]::new()
 for($i=0;$i -lt 2;$i++){
  $b=$bnd[$i]; $inf=$infos[$i]
  if($inf.Selected.AttemptId -cne (Get-C2ReqString $b 'attemptId')){ Throw-C2 'RECOVERY_UNSAFE' }
  $re=Read-C2ResultEnvelope $Context $RunId $script:C2Phases[$i] $inf.Selected.AttemptId $inf.Selected.ResultPath $Keys
  if($re.EnvelopeMac -cne (Get-C2ReqString $b 'envelopeMac') -or $re.PayloadSha -cne (Get-C2ReqString $b 'payloadSha256')){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  [void]$results.Add($re)
 }
 for($i=2;$i -lt 4;$i++){ $inf=$infos[$i]; [void]$results.Add((Read-C2ResultEnvelope $Context $RunId $script:C2Phases[$i] $inf.Selected.AttemptId $inf.Selected.ResultPath $Keys)) }
 $base=$results[0]
 for($i=1;$i -lt 4;$i++){ Assert-C2PayloadEqual $base.Payload $results[$i].Payload; if($base.PayloadSha -cne $results[$i].PayloadSha){ Throw-C2 'INTEGRITY_MISMATCH' } }
 if($base.PayloadSha -cne (Get-C2ReqString $bnd[0] 'payloadSha256') -or $base.PayloadSha -cne (Get-C2ReqString $bnd[1] 'payloadSha256')){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $now=Get-C2UtcString; $nowDt=Get-C2UtcDate $now
 foreach($r in $results){ if((Get-C2UtcDate (Get-C2ReqString $r.Envelope 'timestampUtc')) -gt $nowDt){ Throw-C2 'RECOVERY_UNSAFE' } }
 $phArr=[Collections.Generic.List[object]]::new()
 for($i=0;$i -lt 4;$i++){ [void]$phArr.Add([ordered]@{phase=$script:C2Phases[$i];attemptId=$infos[$i].Selected.AttemptId;envelopeMac=$results[$i].EnvelopeMac}) }
 $allDigest=Get-C2AttemptAuditDigest $RunId $infos.ToArray()
 $rec=[ordered]@{format='c2-final-receipt-v1';contractVersion=$script:C2ContractVersion;runId=$RunId;keyGroupId=$Keys.KeyGroupId;bindingSha256=$Context.BindingSha256;coveragePolicySha256=$Context.PolicySha256;programSha256=$Context.ProgramSha256;executor=(Get-C2ReqString $Context.Binding 'executor');timestampUtc=$now;prebindMac=(Get-C2ReqString $pre 'prebindMac');payloadSha256=$base.PayloadSha;attemptsDigest=$allDigest;phases=$phArr.ToArray()}
 if(Test-C2RealContext $Context){ $rec['retentionUntilUtc']=([DateTime]::UtcNow.AddDays(7).ToString('yyyy-MM-ddTHH:mm:ss.fffffffZ',[Globalization.CultureInfo]::InvariantCulture)); $rec['retentionPolicy']='default-7d-extend-on-dispute-review' }
 $rec['finalMac']=Get-C2FinalMac $Keys.KeyContent $rec
 Assert-C2FinalGate $Context $FixtureRoot $BindingRelativePath
 Write-C2NewFile $finPath ($rec | ConvertTo-Json -Depth 8 -Compress)
}
$exitCode=1
try {
 if($Real){
  if(-not [string]::IsNullOrEmpty($FixtureRoot) -or -not [string]::IsNullOrEmpty($BindingRelativePath) -or [string]::IsNullOrEmpty($ApprovalFile) -or [string]::IsNullOrEmpty($ApprovalSha256)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  $ctx=Resolve-C2RealContext -ApprovalFile $ApprovalFile -ApprovalSha256 $ApprovalSha256 -ToolDir $PSScriptRoot -RunId $RunId
 } else {
  if([string]::IsNullOrEmpty($FixtureRoot) -or [string]::IsNullOrEmpty($BindingRelativePath) -or -not [string]::IsNullOrEmpty($ApprovalFile) -or -not [string]::IsNullOrEmpty($ApprovalSha256)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  $ctx=Read-C2Binding -FixtureRoot $FixtureRoot -BindingRelativePath $BindingRelativePath
 }
 Assert-C2RunId $RunId
 $custodyHash=Get-C2FileSha256Hex ([IO.Path]::Combine($PSScriptRoot,'custody.ps1'))
 $compareHash=Get-C2FileSha256Hex $PSCommandPath
 Assert-C2ToolApproved $ctx 'custody.ps1' $custodyHash
 Assert-C2ToolApproved $ctx 'compare.ps1' $compareHash
 if((Get-C2ProgramHash $ctx.ProgramPath) -cne $ctx.ProgramSha256){ Throw-C2 'BASELINE_DRIFT' }
 $keys=$null
 try {
  $keys=Read-C2KeyCustody $ctx $RunId
  if($Action -ceq 'prebind'){ Invoke-C2ComparePrebind $ctx $RunId $keys } else { Invoke-C2CompareFinal $ctx $RunId $keys }
  $exitCode=0
 } finally { if($null -ne $keys){ Clear-C2KeyBytes $keys } }
} catch {
 $code='RECOVERY_UNSAFE'; if($_.Exception.Data.Contains('C2Code')){ $code=[string]$_.Exception.Data['C2Code'] }
 Write-C2Error -Code $code -Domain '' -Phase '' -RunId $RunId -AttemptId ''
 $exitCode=1
}
exit $exitCode
