param(
 [string]$FixtureRoot='',
 [string]$BindingRelativePath='',
 [Parameter(Mandatory)][string]$RunId,
 [Parameter(Mandatory)][ValidateSet('before-verify','after-verify')][string]$Phase,
 [string]$AttemptId='',
 [switch]$Real,
 [string]$ApprovalFile='',
 [string]$ApprovalSha256=''
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$script:C2LibMode=$true
. ([IO.Path]::Combine($PSScriptRoot,'custody.ps1'))
$script:C2VerifyAttempt=$null
$script:C2VerifyStats=[ordered]@{files=0;directories=0;bytes=0;reparse=0}
function Get-C2RefPathId { param([byte[]]$KeyPath,[string]$Domain,[string]$Rel)
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'path-v1'; Add-C2F $f 'S' $Domain; Add-C2F $f 'S' $Rel
 return ,(Get-C2Hmac $KeyPath (ConvertTo-C2Encode $f))
}
function Get-C2RefContentTag { param([byte[]]$KeyContent,[string]$Domain,[byte[]]$PathId,[uint64]$Length,[byte[]]$Sha)
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'content-v1'; Add-C2F $f 'S' $Domain; Add-C2F $f 'X' $PathId; Add-C2F $f 'U' $Length; Add-C2F $f 'X' $Sha
 return ,(Get-C2Hmac $KeyContent (ConvertTo-C2Encode $f))
}
function Get-C2RefFileIdTag { param([byte[]]$KeyPath,[string]$Domain,[uint32]$Vol,[uint32]$IdxHi,[uint32]$IdxLo)
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'file-identity-v1'; Add-C2F $f 'S' $Domain; Add-C2F $f 'U' $Vol; Add-C2F $f 'U' $IdxHi; Add-C2F $f 'U' $IdxLo
 return ,(Get-C2Hmac $KeyPath (ConvertTo-C2Encode $f))
}
function Get-C2RefDirIdTag { param([byte[]]$KeyPath,[string]$Domain,[uint32]$Vol,[uint32]$IdxHi,[uint32]$IdxLo)
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'directory-identity-v1'; Add-C2F $f 'S' $Domain; Add-C2F $f 'U' $Vol; Add-C2F $f 'U' $IdxHi; Add-C2F $f 'U' $IdxLo
 return ,(Get-C2Hmac $KeyPath (ConvertTo-C2Encode $f))
}
function Get-C2RefJunctionIdTag { param([byte[]]$KeyPath,[string]$Domain,[byte[]]$PathId,[byte[]]$TargetPathId,[uint32]$Vol,[uint32]$IdxHi,[uint32]$IdxLo)
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'junction-identity-v1'; Add-C2F $f 'S' $Domain; Add-C2F $f 'X' $PathId; Add-C2F $f 'X' $TargetPathId; Add-C2F $f 'U' $Vol; Add-C2F $f 'U' $IdxHi; Add-C2F $f 'U' $IdxLo
 return ,(Get-C2Hmac $KeyPath (ConvertTo-C2Encode $f))
}
function Get-C2RefDomainMac { param([byte[]]$KeyContent,[object]$Domain)
 $did=Get-C2ReqString $Domain 'domainId'; if($script:C2Domains -cnotcontains $did){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $st=Get-C2ReqObject $Domain 'stats'; if($st.Count -ne $script:C2StatNames.Length){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'domain-records-v1'; Add-C2F $f 'S' $did
 foreach($n in $script:C2StatNames){ Add-C2F $f 'U' (Get-C2ReqUInt $st $n) }
 $files=Get-C2ReqArray $Domain 'files'; Add-C2F $f 'U' ([uint64]$files.Length)
 foreach($r in $files){ if($r -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'pathId') 32); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'contentTag') 32); Add-C2F $f 'U' (Get-C2ReqUInt $r 'length'); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'idTag') 32); Add-C2F $f 'U' (Get-C2ReqUInt $r 'linkCount') }
 $dirs=Get-C2ReqArray $Domain 'directories'; Add-C2F $f 'U' ([uint64]$dirs.Length)
 foreach($r in $dirs){ if($r -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'pathId') 32); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'idTag') 32); Add-C2F $f 'U' (Get-C2ReqUInt $r 'empty') }
 $js=Get-C2ReqArray $Domain 'junctions'; Add-C2F $f 'U' ([uint64]$js.Length)
 foreach($r in $js){ if($r -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'pathId') 32); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'targetPathId') 32); Add-C2F $f 'S' (Get-C2ReqString $r 'reparseType'); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'idTag') 32) }
 $mac=Get-C2Hmac $KeyContent (ConvertTo-C2Encode $f); return [Convert]::ToBase64String($mac)
}
function Get-C2RefPayloadDigest { param([object]$P)
 $f=[Collections.Generic.List[object]]::new()
 Add-C2F $f 'S' 'integrity-payload-v1'; Add-C2F $f 'S' (Get-C2ReqString $P 'format'); Add-C2F $f 'S' (Get-C2ReqString $P 'contractVersion'); Add-C2F $f 'S' (Get-C2ReqString $P 'runId'); Add-C2F $f 'S' (Get-C2ReqString $P 'keyGroupId'); Add-C2F $f 'S' (Get-C2ReqString $P 'bindingSha256'); Add-C2F $f 'S' (Get-C2ReqString $P 'coveragePolicySha256'); Add-C2F $f 'S' (Get-C2ReqString $P 'programSha256')
 $ds=Get-C2ReqArray $P 'domains'; if($ds.Length -ne 4){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'U' ([uint64]4)
 for($i=0;$i -lt 4;$i++){ $d=$ds[$i]; if($d -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $did=Get-C2ReqString $d 'domainId'; if($did -cne $script:C2Domains[$i]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'S' $did; Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $d 'recordsMac') 32); $st=Get-C2ReqObject $d 'stats'; if($st.Count -ne $script:C2StatNames.Length){ Throw-C2 'MANIFEST_AUTH_FAILED' }; foreach($n in $script:C2StatNames){ Add-C2F $f 'U' (Get-C2ReqUInt $st $n) } }
 $h=[Security.Cryptography.SHA256]::HashData((ConvertTo-C2Encode $f)); return [Convert]::ToHexString($h).ToLowerInvariant()
}
function Get-C2RefEnvelopeMac { param([byte[]]$KeyContent,[object]$E)
 $f=[Collections.Generic.List[object]]::new()
 foreach($n in 'format','contractVersion','runId','phase','attemptId','executor','timestampUtc','toolVersion','keyGroupId','bindingSha256','coveragePolicySha256','programSha256','payloadSha256'){ Add-C2F $f 'S' (Get-C2ReqString $E $n) }
 $th=Get-C2ReqObject $E 'toolHashes'; $names=[string[]]@($th.Keys); [Array]::Sort($names,[StringComparer]::Ordinal); Add-C2F $f 'S' 'audit-envelope-v1'
 $f2=[Collections.Generic.List[object]]::new(); Add-C2F $f2 'S' 'audit-envelope-v1'; Add-C2F $f2 'S' (Get-C2ReqString $E 'format'); Add-C2F $f2 'S' (Get-C2ReqString $E 'contractVersion'); Add-C2F $f2 'S' (Get-C2ReqString $E 'runId'); Add-C2F $f2 'S' (Get-C2ReqString $E 'phase'); Add-C2F $f2 'S' (Get-C2ReqString $E 'attemptId'); Add-C2F $f2 'S' (Get-C2ReqString $E 'executor'); Add-C2F $f2 'S' (Get-C2ReqString $E 'timestampUtc'); Add-C2F $f2 'S' (Get-C2ReqString $E 'toolVersion'); Add-C2F $f2 'S' (Get-C2ReqString $E 'keyGroupId'); Add-C2F $f2 'S' (Get-C2ReqString $E 'bindingSha256'); Add-C2F $f2 'S' (Get-C2ReqString $E 'coveragePolicySha256'); Add-C2F $f2 'S' (Get-C2ReqString $E 'programSha256'); Add-C2F $f2 'S' (Get-C2ReqString $E 'payloadSha256')
 Add-C2F $f2 'U' ([uint64]$names.Length); foreach($n in $names){ Add-C2F $f2 'S' $n; Add-C2F $f2 'S' (Get-C2ReqString $th $n) }
 return [Convert]::ToBase64String((Get-C2Hmac $KeyContent (ConvertTo-C2Encode $f2)))
}
function Get-C2StatInfo { param([string]$FullPath,[string]$ErrorCode)
 $s=[C2Native]::Stat($FullPath); if($null -eq $s){ Throw-C2 $ErrorCode }
 $len=([uint64]$s[5] * 4294967296) + [uint64]$s[6]
 return [pscustomobject]@{Attr=[uint32]$s[0];Vol=[uint32]$s[1];IdxHi=[uint32]$s[2];IdxLo=[uint32]$s[3];Links=[uint32]$s[4];Length=$len;Creation=[int64]$s[7];Write=[int64]$s[8]}
}
function Get-C2MetaSig([object]$St){ return ('{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}' -f $St.Attr,$St.Vol,$St.IdxHi,$St.IdxLo,$St.Links,$St.Length,$St.Creation,$St.Write) }
function Test-C2MetaEqual([object]$A,[object]$B){ return ((Get-C2MetaSig $A) -ceq (Get-C2MetaSig $B)) }
function Test-C2Excluded([string]$Rel,[object[]]$Excl){ foreach($x in $Excl){ if($Rel -ceq [string]$x){ return $true }; if($Rel.StartsWith(([string]$x) + '/',[StringComparison]::Ordinal)){ return $true } }; return $false }
function Get-C2ProgramHash { param([string]$FullPath)
 $pre=Get-C2StatInfo $FullPath 'BASELINE_DRIFT'
 if(($pre.Links -lt 1) -or (($pre.Attr -band [uint32][IO.FileAttributes]::Directory) -ne 0) -or (($pre.Attr -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0)){ Throw-C2 'BASELINE_DRIFT' }
 $fs=$null; $sha=[Security.Cryptography.SHA256]::Create(); $hash=$null
 try {
  try { $fs=[IO.File]::Open($FullPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)) } catch { Throw-C2 'BASELINE_DRIFT' }
  if([uint64]$fs.Length -ne $pre.Length){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  try { $hash=$sha.ComputeHash($fs) } catch { Throw-C2 'BASELINE_DRIFT' }
  if([uint64]$fs.Position -ne $pre.Length -or [uint64]$fs.Length -ne $pre.Length){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  $fs.Dispose(); $fs=$null
  $post=Get-C2StatInfo $FullPath 'BASELINE_DRIFT'; if(-not (Test-C2MetaEqual $pre $post)){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  return [Convert]::ToHexString($hash).ToLowerInvariant()
 } finally { if($sha){$sha.Dispose()}; if($fs){$fs.Dispose()}; if($null -ne $hash){ [Array]::Clear($hash,0,$hash.Length) } }
}
function Get-C2FileRecord { param([string]$Full,[string]$Rel,[string]$Domain,[byte[]]$KeyPath,[byte[]]$KeyContent)
 $pre=Get-C2StatInfo $Full 'FILE_READ_FAILED'
 if(($pre.Attr -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'REPARSE_UNAPPROVED' }
 if(($pre.Attr -band [uint32][IO.FileAttributes]::Directory) -ne 0){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
 $fs=$null; $sha=[Security.Cryptography.SHA256]::Create(); $hash=$null
 try {
  try { $fs=[IO.File]::Open($Full,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)) } catch [System.IO.FileNotFoundException] { Throw-C2 'FILE_CHANGED_DURING_SCAN' } catch [System.IO.DirectoryNotFoundException] { Throw-C2 'FILE_CHANGED_DURING_SCAN' } catch { Throw-C2 'FILE_READ_FAILED' }
  if([uint64]$fs.Length -ne $pre.Length){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  try { $hash=$sha.ComputeHash($fs) } catch { Throw-C2 'FILE_READ_FAILED' }
  if([uint64]$fs.Position -ne $pre.Length -or [uint64]$fs.Length -ne $pre.Length){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  $fs.Dispose(); $fs=$null
  $post=Get-C2StatInfo $Full 'FILE_READ_FAILED'; if(-not (Test-C2MetaEqual $pre $post)){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  $pb=Get-C2RefPathId $KeyPath $Domain $Rel; $ct=Get-C2RefContentTag $KeyContent $Domain $pb $pre.Length $hash; $it=Get-C2RefFileIdTag $KeyPath $Domain $pre.Vol $pre.IdxHi $pre.IdxLo
  $obj=[ordered]@{pathId=[Convert]::ToBase64String($pb);contentTag=[Convert]::ToBase64String($ct);length=[uint64]$pre.Length;idTag=[Convert]::ToBase64String($it);linkCount=[uint64]$pre.Links}
  return [pscustomobject]@{Hex=[Convert]::ToHexString($pb);Obj=$obj;IdKey=[Convert]::ToHexString($it);Links=[uint32]$pre.Links;Meta=(Get-C2MetaSig $post);Full=$Full}
 } finally { if($sha){$sha.Dispose()}; if($fs){$fs.Dispose()}; if($null -ne $hash){ [Array]::Clear($hash,0,$hash.Length) } }
}
function Get-C2JunctionInfo { param([string]$Full,[string]$Domain,[string]$Rel,$Jx,[string]$DomainRoot,[byte[]]$KeyPath)
 $st=Get-C2StatInfo $Full 'JUNCTION_DRIFT'
 if(($st.Attr -band [uint32][IO.FileAttributes]::ReparsePoint) -eq 0 -or ($st.Attr -band [uint32][IO.FileAttributes]::Directory) -eq 0){ Throw-C2 'JUNCTION_DRIFT' }
 $rp=[C2Native]::Reparse($Full); if($null -eq $rp -or $rp.Length -lt 2 -or [string]$rp[0] -cne 'A0000003'){ Throw-C2 'JUNCTION_DRIFT' }
 $trRaw=[string]$rp[1]; if([string]::IsNullOrEmpty($trRaw)){ Throw-C2 'JUNCTION_DRIFT' }
 if($trRaw.StartsWith('\??\')){ $trRaw=$trRaw.Substring(4) } elseif($trRaw.StartsWith('\\?\')){ $trRaw=$trRaw.Substring(4) }
 if(-not [IO.Path]::IsPathRooted($trRaw)){ Throw-C2 'JUNCTION_DRIFT' }
 try { $tFull=[IO.Path]::GetFullPath($trRaw) } catch { Throw-C2 'JUNCTION_DRIFT' }
 $tr=[IO.Path]::GetRelativePath($DomainRoot,$tFull)
 if([IO.Path]::IsPathRooted($tr) -or $tr -eq '..' -or $tr.StartsWith('..\')){ Throw-C2 'JUNCTION_DRIFT' }
 $trNorm=$tr.Replace('\','/')
 if($trNorm -cne $Jx.TargetRelativePath){ Throw-C2 'JUNCTION_DRIFT' }
 if($trNorm -ceq $Jx.RelativePath -or $trNorm.StartsWith($Jx.RelativePath + '/',[StringComparison]::Ordinal) -or $Jx.RelativePath.StartsWith($trNorm + '/',[StringComparison]::Ordinal)){ Throw-C2 'JUNCTION_DRIFT' }
 try { Assert-C2UnderFixtureNoReparse $DomainRoot $tFull } catch { Throw-C2 'JUNCTION_DRIFT' }
 $tst=Get-C2StatInfo $tFull 'JUNCTION_DRIFT'
 if(($tst.Attr -band [uint32][IO.FileAttributes]::Directory) -eq 0 -or ($tst.Attr -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'JUNCTION_DRIFT' }
 $raw=('{0}:{1}:{2}' -f $tst.Vol,$tst.IdxHi,$tst.IdxLo)
 $pb=Get-C2RefPathId $KeyPath $Domain $Rel; $tpb=Get-C2RefPathId $KeyPath $Domain $trNorm; $it=Get-C2RefJunctionIdTag $KeyPath $Domain $pb $tpb $tst.Vol $tst.IdxHi $tst.IdxLo
 $obj=[ordered]@{pathId=[Convert]::ToBase64String($pb);targetPathId=[Convert]::ToBase64String($tpb);reparseType='mount-point';idTag=[Convert]::ToBase64String($it)}
 return [pscustomobject]@{Hex=[Convert]::ToHexString($pb);Obj=$obj;TargetRel=$trNorm;TargetRaw=$raw;TargetFull=$tFull;Full=$Full}
}
function Add-C2NameSet { param([string]$Root,[object[]]$Excl,[string]$Domain,$Jx,[System.Collections.Generic.HashSet[string]]$Set)
 $st=[Collections.Generic.Stack[object]]::new(); $st.Push([pscustomobject]@{Dir=[IO.DirectoryInfo]::new($Root);Rel=''})
 while($st.Count -gt 0){
  $it=$st.Pop(); $dir=$it.Dir; $rel=$it.Rel; [void]$Set.Add('D|' + $rel)
  try { $entries=@($dir.EnumerateFileSystemInfos()) } catch { Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  foreach($e in $entries){
   $name=$e.Name; if([string]::IsNullOrEmpty($name) -or $name -ceq '.' -or $name -ceq '..' -or $name.IndexOf('/') -ge 0 -or $name.IndexOf('\') -ge 0 -or $name.IndexOf([char]0) -ge 0){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
   $cr=if($rel -eq ''){$name}else{$rel + '/' + $name}; if(Test-C2Excluded $cr $Excl){ continue }
   try { $attr=$e.Attributes } catch { Throw-C2 'FILE_CHANGED_DURING_SCAN' }
   if(($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0){ if($Domain -ceq 'main' -and $null -ne $Jx -and $cr -ceq $Jx.RelativePath){ [void]$Set.Add('R|' + $cr) } else { Throw-C2 'REPARSE_UNAPPROVED' }; continue }
   if(($attr -band [IO.FileAttributes]::Directory) -ne 0){ [void]$st.Push([pscustomobject]@{Dir=$e;Rel=$cr}) } else { [void]$Set.Add('F|' + $cr) }
  }
 }
}
function Get-C2SortedObjs { param($Map)
 $keys=[string[]]@($Map.Keys); [Array]::Sort($keys,[StringComparer]::Ordinal)
 foreach($k in $keys){ $Map[$k].Obj }
}
function Get-C2DomainPayload { param($Context,[string]$Domain,[byte[]]$KeyPath,[byte[]]$KeyContent)
 $cfg=$Context.Domains[$Domain]; $root=$cfg.FullRoot; $excl=$cfg.Exclusions
 Assert-C2ContextPath $Context $root
 $rst=Get-C2StatInfo $root 'ROOT_SCOPE_MISMATCH'
 if(($rst.Attr -band [uint32][IO.FileAttributes]::Directory) -eq 0 -or ($rst.Attr -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $jx=$null; if($Domain -ceq 'main' -and $null -ne $Context.RegisteredJunction){ $jx=$Context.RegisteredJunction }
 $fileMap=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
 $dirMap=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
 $juncMap=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
 $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
 $dirRaw=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
 $linkSeen=[Collections.Generic.Dictionary[string,uint64]]::new([StringComparer]::Ordinal)
 $linkN=[Collections.Generic.Dictionary[string,uint32]]::new([StringComparer]::Ordinal)
 $checks=[Collections.Generic.List[object]]::new(); $jChecks=[Collections.Generic.List[object]]::new()
 $sig=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
 $hardEntries=0; $zeroFiles=0; $emptyDirs=0; $domBytes=[uint64]0
 $stack=[Collections.Generic.Stack[object]]::new(); $stack.Push([pscustomobject]@{Dir=[IO.DirectoryInfo]::new($root);Rel=''})
 while($stack.Count -gt 0){
  $it=$stack.Pop(); $di=$it.Dir; $rel=$it.Rel; [void]$sig.Add('D|' + $rel)
  $dst=Get-C2StatInfo $di.FullName 'FILE_CHANGED_DURING_SCAN'
  if(($dst.Attr -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'REPARSE_UNAPPROVED' }
  if(($dst.Attr -band [uint32][IO.FileAttributes]::Directory) -eq 0){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  try { $entries=@($di.EnumerateFileSystemInfos()) } catch [System.UnauthorizedAccessException] { Throw-C2 'ENUMERATION_INCOMPLETE' } catch { Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  $childCount=0
  foreach($e in $entries){
   $name=$e.Name; if([string]::IsNullOrEmpty($name) -or $name -ceq '.' -or $name -ceq '..' -or $name.IndexOf('/') -ge 0 -or $name.IndexOf('\') -ge 0 -or $name.IndexOf([char]0) -ge 0){ Throw-C2 'ENUMERATION_INCOMPLETE' }
   $cr=if($rel -eq ''){$name}else{$rel + '/' + $name}; if(Test-C2Excluded $cr $excl){ continue }; $childCount++
   try { $attr=$e.Attributes } catch { Throw-C2 'FILE_CHANGED_DURING_SCAN' }
   if(($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0){
    if($Domain -ceq 'main' -and $null -ne $jx -and $cr -ceq $jx.RelativePath){
     $ji=Get-C2JunctionInfo $e.FullName $Domain $cr $jx $root $KeyPath; [void]$sig.Add('R|' + $cr)
     if(-not $seen.Add($ji.Hex) -or $juncMap.ContainsKey($ji.Hex)){ Throw-C2 'DUPLICATE_ENTRY' }
     $juncMap.Add($ji.Hex,$ji); [void]$jChecks.Add($ji); $script:C2VerifyStats['reparse']=[int]$script:C2VerifyStats['reparse']+1; continue
    } else { Throw-C2 'REPARSE_UNAPPROVED' }
   }
   if(($attr -band [IO.FileAttributes]::Directory) -ne 0){ [void]$stack.Push([pscustomobject]@{Dir=$e;Rel=$cr}); continue }
   $fr=Get-C2FileRecord $e.FullName $cr $Domain $KeyPath $KeyContent
   if(-not $seen.Add($fr.Hex) -or $fileMap.ContainsKey($fr.Hex)){ Throw-C2 'DUPLICATE_ENTRY' }
   $fileMap.Add($fr.Hex,$fr); [void]$sig.Add('F|' + $cr); [void]$checks.Add([pscustomobject]@{Full=$fr.Full;Meta=$fr.Meta})
   if($fr.Links -gt 1){ $hardEntries++ }; if([uint64]$fr.Obj['length'] -eq 0){ $zeroFiles++ }
   $domBytes=[uint64]($domBytes + [uint64]$fr.Obj['length'])
   $script:C2VerifyStats['files']=[int]$script:C2VerifyStats['files']+1; $script:C2VerifyStats['bytes']=[uint64]$script:C2VerifyStats['bytes']+[uint64]$fr.Obj['length']
   if($linkSeen.ContainsKey($fr.IdKey)){ $linkSeen[$fr.IdKey]=[uint64]$linkSeen[$fr.IdKey]+1; if($linkN[$fr.IdKey] -ne $fr.Links){ Throw-C2 'FILE_CHANGED_DURING_SCAN' } } else { $linkSeen[$fr.IdKey]=[uint64]1; $linkN[$fr.IdKey]=$fr.Links }
  }
  $empty=[uint64]0; if($childCount -eq 0){ $empty=[uint64]1; $emptyDirs++ }
  $dpb=Get-C2RefPathId $KeyPath $Domain $rel; $dit=Get-C2RefDirIdTag $KeyPath $Domain $dst.Vol $dst.IdxHi $dst.IdxLo; $dhex=[Convert]::ToHexString($dpb)
  if(-not $seen.Add($dhex) -or $dirMap.ContainsKey($dhex) -or $dirRaw.ContainsKey($rel)){ Throw-C2 'DUPLICATE_ENTRY' }
  $dobj=[ordered]@{pathId=[Convert]::ToBase64String($dpb);idTag=[Convert]::ToBase64String($dit);empty=$empty}
  $dirMap.Add($dhex,[pscustomobject]@{Hex=$dhex;Obj=$dobj}); $dirRaw.Add($rel,('{0}:{1}:{2}' -f $dst.Vol,$dst.IdxHi,$dst.IdxLo))
  [void]$checks.Add([pscustomobject]@{Full=$di.FullName;Meta=(Get-C2MetaSig $dst)}); $script:C2VerifyStats['directories']=[int]$script:C2VerifyStats['directories']+1
 }
 if($null -ne $jx){ if($jChecks.Count -ne 1){ Throw-C2 'JUNCTION_DRIFT' }; $jc=$jChecks[0]; if(-not $dirRaw.ContainsKey($jc.TargetRel)){ Throw-C2 'JUNCTION_DRIFT' }; if($dirRaw[$jc.TargetRel] -cne $jc.TargetRaw){ Throw-C2 'JUNCTION_DRIFT' } } else { if($jChecks.Count -ne 0){ Throw-C2 'JUNCTION_DRIFT' } }
 $hardGroups=0
 foreach($k in $linkSeen.Keys){ $obs=[uint64]$linkSeen[$k]; $exp=[uint64]$linkN[$k]; if($obs -ne $exp){ if($obs -lt $exp){ Throw-C2 'ENUMERATION_INCOMPLETE' } else { Throw-C2 'FILE_CHANGED_DURING_SCAN' } }; if($exp -gt 1){ $hardGroups++ } }
 $sig2=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal); Add-C2NameSet $root $excl $Domain $jx $sig2
 if(-not $sig.SetEquals($sig2)){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
 foreach($chk in $checks){ $now=Get-C2StatInfo $chk.Full 'FILE_CHANGED_DURING_SCAN'; if((Get-C2MetaSig $now) -cne $chk.Meta){ Throw-C2 'FILE_CHANGED_DURING_SCAN' } }
 foreach($jc in $jChecks){
  $rp=[C2Native]::Reparse($jc.Full); if($null -eq $rp -or $rp.Length -lt 2 -or [string]$rp[0] -cne 'A0000003'){ Throw-C2 'JUNCTION_DRIFT' }
  $rawT=[string]$rp[1]; if($rawT.StartsWith('\??\')){ $rawT=$rawT.Substring(4) } elseif($rawT.StartsWith('\\?\')){ $rawT=$rawT.Substring(4) }
  try { $tf=[IO.Path]::GetFullPath($rawT) } catch { Throw-C2 'JUNCTION_DRIFT' }
  if(-not [string]::Equals($tf,$jc.TargetFull,[StringComparison]::OrdinalIgnoreCase)){ Throw-C2 'JUNCTION_DRIFT' }
  $nt=Get-C2StatInfo $jc.TargetFull 'JUNCTION_DRIFT'; if(('{0}:{1}:{2}' -f $nt.Vol,$nt.IdxHi,$nt.IdxLo) -cne $jc.TargetRaw){ Throw-C2 'JUNCTION_DRIFT' }
 }
 $filesArr=@(Get-C2SortedObjs $fileMap); $dirsArr=@(Get-C2SortedObjs $dirMap); $jArr=@(Get-C2SortedObjs $juncMap)
 $stats=[ordered]@{fileCount=[uint64]$fileMap.Count;directoryCount=[uint64]$dirMap.Count;totalBytes=$domBytes;reparsePointCount=[uint64]$juncMap.Count;emptyDirectoryCount=[uint64]$emptyDirs;hardLinkEntries=[uint64]$hardEntries;hardLinkGroups=[uint64]$hardGroups;zeroByteFileCount=[uint64]$zeroFiles}
 $dom=[ordered]@{domainId=$Domain;files=$filesArr;directories=$dirsArr;junctions=$jArr;stats=$stats}
 $dom['recordsMac']=Get-C2RefDomainMac $KeyContent $dom
 return $dom
}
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
 $verifyHash=Get-C2FileSha256Hex $PSCommandPath
 Assert-C2ToolApproved $ctx 'custody.ps1' $custodyHash
 Assert-C2ToolApproved $ctx 'verify.ps1' $verifyHash
 $prog1=Get-C2ProgramHash $ctx.ProgramPath; if($prog1 -cne $ctx.ProgramSha256){ Throw-C2 'BASELINE_DRIFT' }
 $attempt=New-C2Attempt -Context $ctx -RunId $RunId -Phase $Phase -RequestedAttempt $AttemptId
 $script:C2VerifyAttempt=$attempt
 $keys=$null
 try {
  $keys=Read-C2KeyCustody $ctx $RunId
  $doms=[Collections.Generic.List[object]]::new()
  foreach($domain in $script:C2Domains){ try { $dom=Get-C2DomainPayload $ctx $domain $keys.KeyPath $keys.KeyContent; [void]$doms.Add($dom) } catch { if(-not $_.Exception.Data.Contains('C2Domain')){ $_.Exception.Data['C2Domain']=$domain }; throw } }
  $prog2=Get-C2ProgramHash $ctx.ProgramPath; if($prog2 -cne $ctx.ProgramSha256){ Throw-C2 'BASELINE_DRIFT' }
  $payload=[ordered]@{format='c2-integrity-payload-v1';contractVersion=$script:C2ContractVersion;runId=$RunId;keyGroupId=$keys.KeyGroupId;bindingSha256=$ctx.BindingSha256;coveragePolicySha256=$ctx.PolicySha256;programSha256=$ctx.ProgramSha256;domains=$doms.ToArray()}
  $psha=Get-C2RefPayloadDigest $payload
  $toolMap=$null; if(Test-C2RealContext $ctx){ $toolMap=$ctx.ToolHashes } else { $toolMap=[ordered]@{'custody.ps1'=$custodyHash;'verify.ps1'=$verifyHash} }
  $env=[ordered]@{format='c2-audit-envelope-v1';contractVersion=$script:C2ContractVersion;runId=$RunId;phase=$Phase;attemptId=$attempt.AttemptId;executor=(Get-C2ReqString $ctx.Binding 'executor');timestampUtc=(Get-C2UtcString);toolVersion=$script:C2ToolVersion;toolHashes=$toolMap;keyGroupId=$keys.KeyGroupId;bindingSha256=$ctx.BindingSha256;coveragePolicySha256=$ctx.PolicySha256;programSha256=$ctx.ProgramSha256;payloadSha256=$psha}
  $env['envelopeMac']=Get-C2RefEnvelopeMac $keys.KeyContent $env
  $result=[ordered]@{integrityPayload=$payload;auditEnvelope=$env}
  $json=$result | ConvertTo-Json -Depth 12 -Compress
  Complete-C2Attempt -Attempt $attempt -Json $json
  exit 0
 } finally { if($null -ne $keys){ Clear-C2KeyBytes $keys } }
} catch {
 $code='ENUMERATION_INCOMPLETE'; if($_.Exception.Data.Contains('C2Code')){ $code=[string]$_.Exception.Data['C2Code'] }
 $dom=''; if($_.Exception.Data.Contains('C2Domain')){ $dom=[string]$_.Exception.Data['C2Domain'] }
 if($null -ne $script:C2VerifyAttempt){ try { Fail-C2Attempt -Attempt $script:C2VerifyAttempt -Code $code -Domain $dom } catch {} }
 $att=''; if($null -ne $script:C2VerifyAttempt){ $att=$script:C2VerifyAttempt.AttemptId } elseif($AttemptId -match '^a[0-9]{3,}$'){ $att=$AttemptId }
 Write-C2Error -Code $code -Domain $dom -Phase $Phase -RunId $RunId -AttemptId $att -Stats $script:C2VerifyStats
 exit 1
}
