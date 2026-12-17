Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$script:Total=0; $script:Passed=0; $script:Failed=0; $script:LastPrinted=$false
function Write-C2Out([string]$Text){ [Console]::Out.WriteLine($Text) }
function Get-C2SafeCode([string]$Code){ $s=[regex]::Replace([string]$Code,'[^A-Za-z0-9_]','_'); if($s.Length -gt 40){ $s=$s.Substring(0,40) }; return $s }
function Get-C2ScriptCode([string]$Name){ switch ($Name.ToLowerInvariant()){ 'run.ps1'{ 'TEST' } 'custody.ps1'{ 'CUSTODY' } 'scan.ps1'{ 'SCAN' } 'verify.ps1'{ 'VERIFY' } 'compare.ps1'{ 'COMPARE' } default { 'OTHER' } } }
function Assert-C2 {
 param([bool]$Ok,[string]$ScriptCode='TEST',[string]$Code='TEST_FAIL')
 $script:Total++; $id='T{0:D2}' -f $script:Total; $line=0
 try { $line=[int]$MyInvocation.ScriptLineNumber } catch { $line=0 }
 $sc=Get-C2SafeCode $ScriptCode; $cd=Get-C2SafeCode $Code
 if($Ok){ $script:Passed++; Write-C2Out ("{0} PASS" -f $id); return }
 $script:Failed++; $script:LastPrinted=$true; Write-C2Out ("{0} FAIL line={1} script={2} code={3}" -f $id,$line,$sc,$cd)
 $e=[System.Exception]::new('TEST_FAIL'); $e.Data['C2Code']=$cd; throw $e
}
function Test-C2ByteEq([byte[]]$A,[byte[]]$B){ if($A.Length -ne $B.Length){ return $false }; for($i=0;$i -lt $A.Length;$i++){ if($A[$i] -ne $B[$i]){ return $false } }; return $true }
function Get-C2TestFileSha([string]$Path){ $h=[Security.Cryptography.SHA256]::HashData([IO.File]::ReadAllBytes($Path)); return [Convert]::ToHexString($h).ToLowerInvariant() }
function Add-C2IndField {
 param($Ms,[string]$Tag,$Val)
 $payload=$null
 if($Tag -ceq 'S'){ $payload=[Text.UTF8Encoding]::new($false,$true).GetBytes([string]$Val) }
 elseif($Tag -ceq 'U'){ $n=[uint64]$Val; $payload=New-Object byte[] 8; for($i=7;$i -ge 0;$i--){ $payload[$i]=[byte]($n -band 255); $n=$n -shr 8 } }
 elseif($Tag -ceq 'X'){ $payload=[byte[]]$Val }
 else { throw [System.Exception]::new('BAD_TAG') }
 $len=[uint64]$payload.Length; $hdr=New-Object byte[] 9; $hdr[0]=[byte][char]$Tag
 for($i=8;$i -ge 1;$i--){ $hdr[$i]=[byte]($len -band 255); $len=$len -shr 8 }
 $Ms.Write($hdr,0,9); if($payload.Length -gt 0){ $Ms.Write($payload,0,$payload.Length) }
}
function Get-C2IndEncode([object[]]$Fields){
 $ms=[IO.MemoryStream]::new()
 try { foreach($f in $Fields){ Add-C2IndField $ms ([string]$f.T) $f.V }; $out=$ms.ToArray() } finally { $ms.Dispose() }
 return ,$out
}
function Invoke-C2Child {
 param([string]$ScriptName,[string[]]$ArgList)
 $psi=[Diagnostics.ProcessStartInfo]::new(); $psi.FileName=$script:PsExe; $psi.UseShellExecute=$false; $psi.CreateNoWindow=$true; $psi.RedirectStandardOutput=$true; $psi.RedirectStandardError=$true
 foreach($x in @('-NoLogo','-NoProfile','-NonInteractive','-File',[IO.Path]::Combine($script:ToolDir,$ScriptName))){ [void]$psi.ArgumentList.Add($x) }
 foreach($x in $ArgList){ [void]$psi.ArgumentList.Add($x) }
 $p=[Diagnostics.Process]::Start($psi); $out=$p.StandardOutput.ReadToEnd(); $err=$p.StandardError.ReadToEnd(); $p.WaitForExit()
 return [pscustomobject]@{ExitCode=$p.ExitCode;Stdout=$out;Stderr=$err}
}
function Get-C2ResultCode {
 param($Res)
 if($Res.ExitCode -eq 0){ return 'OK' }
 foreach($ln in ([string]$Res.Stderr -split "`r?`n")){
  $t=$ln.Trim(); if($t.Length -eq 0 -or -not $t.StartsWith('{')){ continue }
  try { $o=ConvertFrom-Json -InputObject $t -ErrorAction Stop; if($o.PSObject.Properties.Name -contains 'code'){ return [string]$o.code } } catch {}
 }
 return 'NO_CODE'
}
function Test-C2Success { param($Res) return ($Res.ExitCode -eq 0 -and $Res.Stdout.Length -eq 0 -and $Res.Stderr.Length -eq 0) }
function Test-C2ExpectedError {
 param($Res,[string]$Expected,[string]$Forbidden='')
 if($Res.ExitCode -eq 0){ return $false }
 if((Get-C2ResultCode $Res) -cne $Expected){ return $false }
 if($Res.Stdout.Length -ne 0){ return $false }
 $t=[string]$Res.Stderr.Trim(); if($t.Length -eq 0){ return $false }
 $lines=@($t -split "`r?`n"); if($lines.Length -ne 1){ return $false }
 if($Forbidden -and $t.Contains($Forbidden)){ return $false }
 foreach($bad in 'path-key.dpapi','content-key.dpapi','C2-SYNTHETIC-PRIVATE-CONTENT-MARKER','   at '){ if($t.Contains($bad)){ return $false } }
 return $true
}
function Invoke-C2TestCustody { param([string]$Fx,[string]$Bind,[string]$Run,[string]$Act,[switch]$Approve)
 $a=[Collections.Generic.List[string]]::new(); foreach($x in @('-FixtureRoot',$Fx,'-BindingRelativePath',$Bind,'-RunId',$Run,'-Action',$Act)){ [void]$a.Add($x) }; if($Approve){ [void]$a.Add('-ApproveDestroy') }
 return Invoke-C2Child 'custody.ps1' $a.ToArray()
}
function Invoke-C2Scan { param([string]$Fx,[string]$Bind,[string]$Run,[string]$Phase)
 $a=[string[]]@('-FixtureRoot',$Fx,'-BindingRelativePath',$Bind,'-RunId',$Run,'-Phase',$Phase); return Invoke-C2Child 'scan.ps1' $a
}
function Invoke-C2Verify { param([string]$Fx,[string]$Bind,[string]$Run,[string]$Phase)
 $a=[string[]]@('-FixtureRoot',$Fx,'-BindingRelativePath',$Bind,'-RunId',$Run,'-Phase',$Phase); return Invoke-C2Child 'verify.ps1' $a
}
function Invoke-C2Compare { param([string]$Fx,[string]$Bind,[string]$Run,[string]$Act)
 $a=[string[]]@('-FixtureRoot',$Fx,'-BindingRelativePath',$Bind,'-RunId',$Run,'-Action',$Act); return Invoke-C2Child 'compare.ps1' $a
}
function Test-C2TextHas { param([string]$Path,[string[]]$Needles)
 if(-not [IO.File]::Exists($Path)){ return $false }
 $t=[IO.File]::ReadAllText($Path,[Text.UTF8Encoding]::new($false,$true))
 foreach($n in $Needles){ if(-not $t.Contains($n)){ return $false } }
 return $true
}
function Set-C2File { param([string]$Path,[string]$Text)
 $d=[IO.Path]::GetDirectoryName($Path); if(-not [string]::IsNullOrEmpty($d)){ [void][IO.Directory]::CreateDirectory($d) }
 [IO.File]::WriteAllText($Path,$Text,[Text.UTF8Encoding]::new($false))
}
function Set-C2Binding {
 param([string]$Root,[string]$Name,[string]$ProgramSha,[object]$Tools,[string]$JRel='',[string]$JTgt='',[string]$BackupRoot='domains/backup',[string[]]$CandidateExcl=@('.git','generated-run'))
 $domains=[ordered]@{
  candidate=[ordered]@{relativeRoot='domains/candidate';exclusions=$CandidateExcl}
  main=[ordered]@{relativeRoot='domains/main';exclusions=@('.git')}
  backup=[ordered]@{relativeRoot=$BackupRoot;exclusions=@()}
  private_baseline=[ordered]@{relativeRoot='domains/private_baseline';exclusions=@()}
 }
 $j=$null; if(-not [string]::IsNullOrEmpty($JRel)){ $j=[ordered]@{relativePath=$JRel;targetRelativePath=$JTgt} }
 $b=[ordered]@{contractVersion='1.1';synthetic=$true;taskId='C2T';executor='synthetic-owner';domains=$domains;registeredJunction=$j;custodyRelativePath='custody';receiptsRelativePath='receipts';programRelativePath='programs/formal-program.bin';programSha256=$ProgramSha;tools=$Tools}
 $txt=$b | ConvertTo-Json -Depth 8 -Compress
 Set-C2File ([IO.Path]::Combine($Root,$Name)) $txt
}
function New-C2Fixture {
 param([string]$Mode='valid')
 $root=[IO.Path]::Combine($script:TempRoot,('fx-' + [Guid]::NewGuid().ToString('N')))
 [void][IO.Directory]::CreateDirectory($root)
 [IO.File]::WriteAllText([IO.Path]::Combine($root,'.c2-synthetic-fixture'),'C2-SYNTHETIC-FIXTURE-V1',[Text.UTF8Encoding]::new($false))
 $domains=[IO.Path]::Combine($root,'domains'); $cand=[IO.Path]::Combine($domains,'candidate'); $main=[IO.Path]::Combine($domains,'main'); $backup=[IO.Path]::Combine($domains,'backup'); $priv=[IO.Path]::Combine($domains,'private_baseline')
 foreach($d in $domains,$cand,$main,$backup,$priv,[IO.Path]::Combine($root,'custody'),[IO.Path]::Combine($root,'receipts'),[IO.Path]::Combine($root,'programs')){ [void][IO.Directory]::CreateDirectory($d) }
 $candRootFile=[IO.Path]::Combine($cand,'root.txt'); Set-C2File $candRootFile 'C2-SYNTHETIC-PRIVATE-CONTENT-MARKER'
 [IO.File]::WriteAllBytes([IO.Path]::Combine($cand,'zero.bin'),[byte[]]@())
 [void][IO.Directory]::CreateDirectory([IO.Path]::Combine($cand,'emptydir'))
 Set-C2File ([IO.Path]::Combine($cand,'.git','config')) 'ignored'
 Set-C2File ([IO.Path]::Combine($cand,'generated-run','out.bin')) 'ignored'
 Set-C2File ([IO.Path]::Combine($cand,'nested','.git','keep.txt')) 'nested-included'
 Set-C2File ([IO.Path]::Combine($cand,'nested','data.txt')) 'nested'
 $hidden=[IO.Path]::Combine($cand,'hidden.txt'); Set-C2File $hidden 'hidden'; [IO.File]::SetAttributes($hidden,[IO.FileAttributes]::Hidden)
 $links=[IO.Path]::Combine($cand,'links'); [void][IO.Directory]::CreateDirectory($links)
 $hbase=[IO.Path]::Combine($links,'base.bin'); Set-C2File $hbase 'hardlink-content'
 $null=New-Item -ItemType HardLink -Path ([IO.Path]::Combine($links,'copy.bin')) -Target $hbase -ErrorAction Stop
 Set-C2File ([IO.Path]::Combine($main,'main.txt')) 'main'
 Set-C2File ([IO.Path]::Combine($main,'.git','HEAD')) 'ignored-main'
 $targetDir=[IO.Path]::Combine($main,'real','target'); [void][IO.Directory]::CreateDirectory($targetDir)
 Set-C2File ([IO.Path]::Combine($targetDir,'target.txt')) 'target-content'
 Set-C2File ([IO.Path]::Combine($backup,'backup.bin')) 'backup'
 Set-C2File ([IO.Path]::Combine($priv,'base.txt')) 'private-baseline'
 $jRel=''; $jTgt=''
 if($Mode -ceq 'valid' -or $Mode -ceq 'drift'){ $jRel='alias-view'; $jTgt='real/target' }
 if($Mode -ceq 'valid'){ $null=New-Item -ItemType Junction -Path ([IO.Path]::Combine($main,'alias-view')) -Target $targetDir -ErrorAction Stop }
 elseif($Mode -ceq 'drift'){
  $other=[IO.Path]::Combine($main,'real','other'); [void][IO.Directory]::CreateDirectory($other); Set-C2File ([IO.Path]::Combine($other,'other.txt')) 'other'
  $null=New-Item -ItemType Junction -Path ([IO.Path]::Combine($main,'alias-view')) -Target $other -ErrorAction Stop
 }
 elseif($Mode -ceq 'unapproved'){
  $ct=[IO.Path]::Combine($cand,'targetdir'); [void][IO.Directory]::CreateDirectory($ct); Set-C2File ([IO.Path]::Combine($ct,'x.txt')) 'x'
  $null=New-Item -ItemType Junction -Path ([IO.Path]::Combine($cand,'bad-link')) -Target $ct -ErrorAction Stop
 }
 $prog=[IO.Path]::Combine($root,'programs','formal-program.bin'); Set-C2File $prog 'C2-SYNTHETIC-FORMAL-PROGRAM-V1'
 $progSha=Get-C2TestFileSha $prog
 Set-C2Binding -Root $root -Name 'binding.json' -ProgramSha $progSha -Tools $script:ToolMap -JRel $jRel -JTgt $jTgt
 return [pscustomobject]@{Root=$root;BindingRel='binding.json';Receipts=[IO.Path]::Combine($root,'receipts');Custody=[IO.Path]::Combine($root,'custody');CandidateRoot=$cand;CandidateRootFile=$candRootFile;MainRoot=$main;ProgramPath=$prog;ProgramSha=$progSha;TaskId='C2T'}
}
function Remove-C2TestTree {
 param([string]$Path)
 if([string]::IsNullOrEmpty($Path)){ throw [System.Exception]::new('CLEANUP_TARGET') }
 $full=[IO.Path]::GetFullPath($Path).TrimEnd('\','/'); $sys=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\','/'); $leaf=[IO.Path]::GetFileName($full)
 if(-not [IO.Path]::IsPathRooted($full) -or $full -eq $sys -or -not (Test-C2PathInside $sys $full) -or -not $leaf.StartsWith('c2tests-')){ throw [System.Exception]::new('CLEANUP_UNSAFE') }
 if(-not [IO.File]::Exists($full) -and -not [IO.Directory]::Exists($full)){ return }
 $at=[IO.File]::GetAttributes($full); if(($at -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or ($at -band [IO.FileAttributes]::Directory) -eq 0){ throw [System.Exception]::new('CLEANUP_UNSAFE') }
 $dirs=[Collections.Generic.List[string]]::new(); $st=[Collections.Generic.Stack[string]]::new(); $st.Push($full)
 while($st.Count -gt 0){
  $d=$st.Pop(); [void]$dirs.Add($d); $entries=@([IO.Directory]::EnumerateFileSystemEntries($d))
  foreach($e in $entries){
   $ea=[IO.File]::GetAttributes($e)
   if(($ea -band [IO.FileAttributes]::ReparsePoint) -ne 0){
    if(($ea -band [IO.FileAttributes]::Directory) -ne 0){ [IO.Directory]::Delete($e,$false) } else { [IO.File]::Delete($e) }
   } elseif(($ea -band [IO.FileAttributes]::Directory) -ne 0){ $st.Push($e) } else { [IO.File]::Delete($e) }
  }
 }
 for($i=$dirs.Count-1;$i -ge 0;$i--){ if([IO.Directory]::Exists($dirs[$i])){ [IO.Directory]::Delete($dirs[$i],$false) } }
 if([IO.Directory]::Exists($full) -or [IO.File]::Exists($full)){ throw [System.Exception]::new('CLEANUP_REMAINS') }
}
$script:ToolDir=Split-Path -Parent $PSScriptRoot
$script:PsExe=[IO.Path]::Combine($PSHOME,'pwsh.exe'); if(-not [IO.File]::Exists($script:PsExe)){ $script:PsExe='pwsh' }
$exitCode=1; $script:TempRoot=$null
try {
 $script:C2LibMode=$true
 . ([IO.Path]::Combine($script:ToolDir,'custody.ps1'))
 $script:ToolMap=[ordered]@{}
 foreach($n in 'custody.ps1','scan.ps1','verify.ps1','compare.ps1'){ $script:ToolMap[$n]=Get-C2TestFileSha ([IO.Path]::Combine($script:ToolDir,$n)) }
 $vec=Get-C2IndEncode @([pscustomobject]@{T='S';V='path-v1'},[pscustomobject]@{T='U';V=[uint64]72623859790382856},[pscustomobject]@{T='X';V=[byte[]]@(0,255,1)})
 $fl=[Collections.Generic.List[object]]::new()
 [void]$fl.Add([pscustomobject]@{Tag='S';Value='path-v1'}); [void]$fl.Add([pscustomobject]@{Tag='U';Value=[uint64]72623859790382856}); [void]$fl.Add([pscustomobject]@{Tag='X';Value=[byte[]]@(0,255,1)})
 $cust=ConvertTo-C2Encode $fl.ToArray()
 Assert-C2 (Test-C2ByteEq $vec $cust) 'CUSTODY' 'ENCODE_VECTOR'
 $kp=New-Object byte[] 32; $kc=New-Object byte[] 32; $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 try {
  $rng.GetBytes($kp); $rng.GetBytes($kc)
  $pf=@([pscustomobject]@{T='S';V='path-v1'},[pscustomobject]@{T='S';V='candidate'},[pscustomobject]@{T='S';V='dir/file.bin'})
  $pe=Get-C2IndEncode $pf; $hm=[Security.Cryptography.HMACSHA256]::new($kp)
  try { $indPath=$hm.ComputeHash($pe) } finally { $hm.Dispose() }
  $custPath=Get-C2PathId $kp 'candidate' 'dir/file.bin'
  $data=[Text.UTF8Encoding]::new($false).GetBytes('synthetic-content-bytes'); $sha=[Security.Cryptography.SHA256]::HashData($data)
  $cf=@([pscustomobject]@{T='S';V='content-v1'},[pscustomobject]@{T='S';V='candidate'},[pscustomobject]@{T='X';V=$indPath},[pscustomobject]@{T='U';V=[uint64]$data.Length},[pscustomobject]@{T='X';V=$sha})
  $ce=Get-C2IndEncode $cf; $hm2=[Security.Cryptography.HMACSHA256]::new($kc)
  try { $indTag=$hm2.ComputeHash($ce) } finally { $hm2.Dispose() }
  $custTag=Get-C2ContentTag $kc 'candidate' $custPath ([uint64]$data.Length) $sha
  Assert-C2 ((Test-C2ByteEq $indPath $custPath) -and (Test-C2ByteEq $indTag $custTag)) 'CUSTODY' 'HMAC_VECTOR'
 } finally { $rng.Dispose(); [Array]::Clear($kp,0,$kp.Length); [Array]::Clear($kc,0,$kc.Length) }
 $dupCode='NO_CODE'
 try { [void](ConvertFrom-C2Json '{"a":1,"a":2}') } catch { if($_.Exception.Data.Contains('C2Code')){ $dupCode=[string]$_.Exception.Data['C2Code'] } }
 Assert-C2 ($dupCode -ceq 'MANIFEST_AUTH_FAILED') 'CUSTODY' $dupCode
 Assert-C2 ((Test-C2RelPath 'docs/a.txt') -and -not (Test-C2RelPath 'a/*') -and -not (Test-C2RelPath 'a/../b')) 'CUSTODY' 'REL_PATH'
 $verifySrcPath=[IO.Path]::Combine($script:ToolDir,'verify.ps1')
 $tokens=$null; $errors=$null
 $verifyAst=[Management.Automation.Language.Parser]::ParseFile($verifySrcPath,[ref]$tokens,[ref]$errors)
 Assert-C2 ((@($errors).Count -eq 0) -and ($null -ne $verifyAst)) 'VERIFY' 'KAT_PARSE'
 $katF1=@($verifyAst.FindAll({ param($n) ($n -is [Management.Automation.Language.FunctionDefinitionAst]) -and ($n.Name -ceq 'Get-C2RefPathId') -and ($n.Parent -is [Management.Automation.Language.NamedBlockAst]) -and ($n.Parent.Parent -is [Management.Automation.Language.ScriptBlockAst]) },$true))
 $katF2=@($verifyAst.FindAll({ param($n) ($n -is [Management.Automation.Language.FunctionDefinitionAst]) -and ($n.Name -ceq 'Get-C2RefContentTag') -and ($n.Parent -is [Management.Automation.Language.NamedBlockAst]) -and ($n.Parent.Parent -is [Management.Automation.Language.ScriptBlockAst]) },$true))
 Assert-C2 (($katF1.Count -eq 1) -and ($katF2.Count -eq 1)) 'VERIFY' 'KAT_AST_SELECT'
 $katCode='param([byte[]]$k1,[byte[]]$k2,[string]$dom,[string]$rel,[uint64]$len,[byte[]]$sha)' + "`n" + $katF1[0].Extent.Text + "`n" + $katF2[0].Extent.Text + "`n" + '$p=Get-C2RefPathId $k1 $dom $rel; $c=Get-C2RefContentTag $k2 $dom $p $len $sha; [pscustomobject]@{PathHex=([Convert]::ToHexString($p).ToUpperInvariant());TagHex=([Convert]::ToHexString($c).ToUpperInvariant())}'
 $tokens2=$null; $errors2=$null
 $null=[Management.Automation.Language.Parser]::ParseInput($katCode,[ref]$tokens2,[ref]$errors2)
 Assert-C2 (@($errors2).Count -eq 0) 'VERIFY' 'KAT_BLOCK_PARSE'
 $katSb=[scriptblock]::Create($katCode)
 $katKeyPath=New-Object byte[] 32; $katKeyContent=New-Object byte[] 32
 for($ki=0;$ki -lt 32;$ki++){ $katKeyPath[$ki]=[byte]$ki; $katKeyContent[$ki]=[byte]($ki+32) }
 $katSha=[Security.Cryptography.SHA256]::HashData([Text.Encoding]::ASCII.GetBytes('abc'))
 $katOut=& $katSb $katKeyPath $katKeyContent 'candidate' 'dir/file.bin' ([uint64]3) $katSha
 Assert-C2 (([string]$katOut.PathHex) -ceq '87C5BEDD51492A34537CA78D52EBA3D5829897CF03F25131A18C8E216C327619') 'VERIFY' 'KAT_PATHID'
 Assert-C2 (([string]$katOut.TagHex) -ceq '60A7F7500AA90823E92BD6A50CBB76A023553F732B57F1C59E1824E4FA08D182') 'VERIFY' 'KAT_CONTENTTAG'
 $cwdT=[IO.Path]::GetFullPath((Get-Location).Path).TrimEnd('\','/'); $toolT=[IO.Path]::GetFullPath($script:ToolDir).TrimEnd('\','/'); $sysT=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\','/')
 if([string]::IsNullOrEmpty($sysT) -or -not [IO.Path]::IsPathRooted($sysT) -or -not [IO.Directory]::Exists($sysT) -or $sysT.Length -le 3){ throw [System.Exception]::new('TEMP_UNSAFE') }
 if((Test-C2PathInside $cwdT $sysT) -or (Test-C2PathInside $toolT $sysT)){ throw [System.Exception]::new('TEMP_UNSAFE') }
 $script:TempRoot=[IO.Path]::Combine($sysT,('c2tests-' + [Guid]::NewGuid().ToString('N')))
 if([IO.Directory]::Exists($script:TempRoot) -or [IO.File]::Exists($script:TempRoot) -or (Test-C2PathInside $cwdT $script:TempRoot) -or (Test-C2PathInside $toolT $script:TempRoot)){ throw [System.Exception]::new('TEMP_UNSAFE') }
 [void][IO.Directory]::CreateDirectory($script:TempRoot)
 $pos=New-C2Fixture 'valid'
 $rid='R'+[Guid]::NewGuid().ToString('N').Substring(0,12)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $rid 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $runDir=[IO.Path]::Combine($pos.Receipts,$rid)
 $resA=[IO.Path]::Combine($runDir,("C2T-integrity-$rid-before-main-a001.json"))
 $resAv=[IO.Path]::Combine($runDir,("C2T-integrity-$rid-before-verify-a001.json"))
 $resB=[IO.Path]::Combine($runDir,("C2T-integrity-$rid-after-main-a001.json"))
 $resBv=[IO.Path]::Combine($runDir,("C2T-integrity-$rid-after-verify-a001.json"))
 $preP=[IO.Path]::Combine($runDir,("C2T-integrity-$rid-prebind.json"))
 $finP=[IO.Path]::Combine($runDir,("C2T-integrity-$rid-final.json"))
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $rid 'before-main'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resA)) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $rid 'before-verify'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resAv)) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $rid 'prebind'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($preP)) 'COMPARE' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $rid 'after-main'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resB)) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $rid 'after-verify'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resBv)) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $rid 'final'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($finP)) 'COMPARE' (Get-C2ResultCode $r)
 $resTxt=[IO.File]::ReadAllText($resA,[Text.UTF8Encoding]::new($false,$true))
 Assert-C2 (-not $resTxt.Contains($pos.Root) -and -not $resTxt.Contains('root.txt') -and -not $resTxt.Contains('C2-SYNTHETIC-PRIVATE-CONTENT-MARKER') -and -not $resTxt.Contains('path-key.dpapi')) 'SCAN' 'RESULT_LEAK'
 $finTxt=[IO.File]::ReadAllText($finP,[Text.UTF8Encoding]::new($false,$true))
 Assert-C2 (-not $finTxt.Contains($pos.Root) -and -not $finTxt.Contains('C2-SYNTHETIC-PRIVATE-CONTENT-MARKER') -and -not $finTxt.Contains('path-key.dpapi')) 'COMPARE' 'RECEIPT_LEAK'
 $beforeA=[IO.File]::ReadAllBytes($resA)
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $rid 'before-main'
 $afterA=[IO.File]::ReadAllBytes($resA)
 Assert-C2 ((Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $pos.Root) -and (Test-C2ByteEq $beforeA $afterA)) 'SCAN' (Get-C2ResultCode $r)
 $domSub=[IO.Path]::Combine($pos.Root,'domains')
 $r=Invoke-C2Scan $domSub $pos.BindingRel $rid 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $domSub) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $pos.Root '../outside.json' $rid 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $pos.Root) 'SCAN' (Get-C2ResultCode $r)
 $badTools=[ordered]@{}; foreach($k in $script:ToolMap.Keys){ $badTools[$k]=$script:ToolMap[$k] }; $badTools['scan.ps1']=('0'*64)
 Set-C2Binding -Root $pos.Root -Name 'binding-bad-tool.json' -ProgramSha $pos.ProgramSha -Tools $badTools -JRel 'alias-view' -JTgt 'real/target'
 $r=Invoke-C2Scan $pos.Root 'binding-bad-tool.json' $rid 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $pos.Root) 'SCAN' (Get-C2ResultCode $r)
 Set-C2Binding -Root $pos.Root -Name 'binding-bad-prog.json' -ProgramSha ('0'*64) -Tools $script:ToolMap -JRel 'alias-view' -JTgt 'real/target'
 $r=Invoke-C2Scan $pos.Root 'binding-bad-prog.json' $rid 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'BASELINE_DRIFT' $pos.Root) 'SCAN' (Get-C2ResultCode $r)
 Set-C2Binding -Root $pos.Root -Name 'binding-overlap.json' -ProgramSha $pos.ProgramSha -Tools $script:ToolMap -JRel 'alias-view' -JTgt 'real/target' -BackupRoot 'domains/candidate'
 $r=Invoke-C2Scan $pos.Root 'binding-overlap.json' $rid 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $pos.Root) 'SCAN' (Get-C2ResultCode $r)
 Set-C2Binding -Root $pos.Root -Name 'binding-bad-excl.json' -ProgramSha $pos.ProgramSha -Tools $script:ToolMap -JRel 'alias-view' -JTgt 'real/target' -CandidateExcl @('.git','generated-run','root.txt')
 $r=Invoke-C2Scan $pos.Root 'binding-bad-excl.json' $rid 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $pos.Root) 'SCAN' (Get-C2ResultCode $r)
 Set-C2Binding -Root $pos.Root -Name 'binding-bad-junction.json' -ProgramSha $pos.ProgramSha -Tools $script:ToolMap -JRel 'other-view' -JTgt 'real/target'
 $r=Invoke-C2Scan $pos.Root 'binding-bad-junction.json' $rid 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $pos.Root) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $rid 'before-verify'; Assert-C2 ($r.ExitCode -ne 0 -and $r.Stdout.Length -eq 0) 'SCAN' 'PHASE_NOT_ALLOWED'
 $ridNK='NK'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridNK 'before-main'
 $evNK=[IO.Path]::Combine($pos.Receipts,$ridNK,'events','before-main-a001.events.jsonl')
 Assert-C2 ((Test-C2ExpectedError $r 'KEY_UNAVAILABLE' $pos.Root) -and (Test-C2TextHas $evNK @('"event":"STARTED"','"event":"FAILED"','"code":"KEY_UNAVAILABLE"')) -and -not [IO.File]::Exists([IO.Path]::Combine($pos.Receipts,$ridNK,("C2T-integrity-$ridNK-before-main-a001.json")))) 'SCAN' (Get-C2ResultCode $r)
 $fxU=New-C2Fixture 'unapproved'; $ridU='U'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $fxU.Root $fxU.BindingRel $ridU 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $fxU.Root $fxU.BindingRel $ridU 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'REPARSE_UNAPPROVED' $fxU.Root) 'SCAN' (Get-C2ResultCode $r)
 $fxD=New-C2Fixture 'drift'; $ridD='D'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $fxD.Root $fxD.BindingRel $ridD 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $fxD.Root $fxD.BindingRel $ridD 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'JUNCTION_DRIFT' $fxD.Root) 'SCAN' (Get-C2ResultCode $r)
 $ridR='R'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridR 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $runR=[IO.Path]::Combine($pos.Receipts,$ridR); $evRDir=[IO.Path]::Combine($runR,'events'); [void][IO.Directory]::CreateDirectory($evRDir)
 $evR1=[IO.Path]::Combine($evRDir,'before-main-a001.events.jsonl')
 $started=[ordered]@{event='STARTED';timestampUtc=(Get-C2UtcString);runId=$ridR;phase='before-main';attemptId='a001'} | ConvertTo-Json -Compress
 [IO.File]::WriteAllText($evR1,($started + "`n"),[Text.UTF8Encoding]::new($false))
 $resR1=[IO.Path]::Combine($runR,("C2T-integrity-$ridR-before-main-a001.json"))
 $resR2=[IO.Path]::Combine($runR,("C2T-integrity-$ridR-before-main-a002.json"))
 $evR2=[IO.Path]::Combine($evRDir,'before-main-a002.events.jsonl')
 $preR=[IO.Path]::Combine($runR,("C2T-integrity-$ridR-prebind.json"))
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridR 'before-main'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resR2) -and -not [IO.File]::Exists($resR1) -and (Test-C2TextHas $evR1 @('"event":"STARTED"')) -and -not [IO.File]::ReadAllText($evR1).Contains('COMPLETED') -and (Test-C2TextHas $evR2 @('"event":"COMPLETED"'))) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $ridR 'before-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridR 'prebind'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($preR)) 'COMPARE' (Get-C2ResultCode $r)
 $preBytes=[IO.File]::ReadAllBytes($preR)
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridR 'prebind'; $preBytes2=[IO.File]::ReadAllBytes($preR)
 Assert-C2 ((Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $pos.Root) -and (Test-C2ByteEq $preBytes $preBytes2)) 'COMPARE' (Get-C2ResultCode $r)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridR 'destroy'; Assert-C2 (Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $pos.Root) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridR 'destroy' -Approve; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $desR=[IO.Path]::Combine($runR,("C2T-integrity-$ridR-custody-destroy.json"))
 Assert-C2 ((-not [IO.Directory]::Exists([IO.Path]::Combine($pos.Custody,$ridR))) -and [IO.File]::Exists($desR)) 'CUSTODY' 'DESTROY_ARTIFACT'
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridR 'final'; Assert-C2 (Test-C2ExpectedError $r 'KEY_UNAVAILABLE' $pos.Root) 'COMPARE' (Get-C2ResultCode $r)
 $ridK1='K'+[Guid]::NewGuid().ToString('N').Substring(0,10); $ridK2='K'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridK1 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridK2 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $k1=[IO.Path]::Combine($pos.Custody,$ridK1,'path-key.dpapi'); $k2=[IO.Path]::Combine($pos.Custody,$ridK2,'path-key.dpapi'); $kt=[IO.Path]::Combine($pos.Custody,$ridK1,'swap.tmp')
 [IO.File]::Move($k1,$kt); [IO.File]::Move($k2,$k1); [IO.File]::Move($kt,$k2)
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridK1 'before-main'
 Assert-C2 ((Test-C2ExpectedError $r 'KEY_UNAVAILABLE' $pos.Root) -and -not [IO.File]::Exists([IO.Path]::Combine($pos.Receipts,$ridK1,("C2T-integrity-$ridK1-before-main-a001.json")))) 'SCAN' (Get-C2ResultCode $r)
 $ridT='T'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridT 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $runT=[IO.Path]::Combine($pos.Receipts,$ridT); $resT=[IO.Path]::Combine($runT,("C2T-integrity-$ridT-before-main-a001.json"))
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridT 'before-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $ridT 'before-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $txtT=[IO.File]::ReadAllText($resT,[Text.UTF8Encoding]::new($false,$true)); $idx=$txtT.IndexOf('"envelopeMac":"')
 Assert-C2 ($idx -ge 0) 'TEST' 'TAMPER_PREP'
 $at=$idx + '"envelopeMac":"'.Length; $ch=$txtT[$at]; $repc=if($ch -ceq 'A'){'B'}else{'A'}
 $newT=$txtT.Substring(0,$at)+$repc+$txtT.Substring($at+1); [IO.File]::WriteAllText($resT,$newT,[Text.UTF8Encoding]::new($false))
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridT 'prebind'
 Assert-C2 ((Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $pos.Root) -and -not [IO.File]::Exists([IO.Path]::Combine($runT,("C2T-integrity-$ridT-prebind.json")))) 'COMPARE' (Get-C2ResultCode $r)
 $evTDir=[IO.Path]::Combine($runT,'events'); [void][IO.Directory]::CreateDirectory($evTDir)
 $termT=[IO.Path]::Combine($evTDir,'after-main.terminal'); Set-C2File $termT '{"code":"FILE_CHANGED_DURING_SCAN"}'
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridT 'after-main'
 Assert-C2 ((Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $pos.Root) -and [IO.File]::Exists($termT)) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridT 'final'
 Assert-C2 ((Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $pos.Root) -and -not [IO.File]::Exists([IO.Path]::Combine($runT,("C2T-integrity-$ridT-final.json")))) 'COMPARE' (Get-C2ResultCode $r)
 $fxI=New-C2Fixture 'valid'; $ridI='I'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $fxI.Root $fxI.BindingRel $ridI 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $fxI.Root $fxI.BindingRel $ridI 'before-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $fxI.Root $fxI.BindingRel $ridI 'before-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $fxI.Root $fxI.BindingRel $ridI 'prebind'; Assert-C2 (Test-C2Success $r) 'COMPARE' (Get-C2ResultCode $r)
 [IO.File]::AppendAllText($fxI.CandidateRootFile,"`npost-prebind-change",[Text.UTF8Encoding]::new($false))
 $r=Invoke-C2Scan $fxI.Root $fxI.BindingRel $ridI 'after-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $fxI.Root $fxI.BindingRel $ridI 'after-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $fxI.Root $fxI.BindingRel $ridI 'final'
 $finI=[IO.Path]::Combine($fxI.Receipts,$ridI,("C2T-integrity-$ridI-final.json"))
 Assert-C2 ((Test-C2ExpectedError $r 'INTEGRITY_MISMATCH' $fxI.Root) -and -not [IO.File]::Exists($finI)) 'COMPARE' (Get-C2ResultCode $r)
 $fxM=New-C2Fixture 'valid'; $ridM='M'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $fxM.Root $fxM.BindingRel $ridM 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $fxM.Root $fxM.BindingRel $ridM 'before-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $fxM.Root $fxM.BindingRel $ridM 'before-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $fxM.Root $fxM.BindingRel $ridM 'prebind'; Assert-C2 (Test-C2Success $r) 'COMPARE' (Get-C2ResultCode $r)
 [IO.File]::Delete([IO.Path]::Combine($fxM.CandidateRoot,'nested','data.txt'))
 $r=Invoke-C2Scan $fxM.Root $fxM.BindingRel $ridM 'after-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $fxM.Root $fxM.BindingRel $ridM 'after-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $fxM.Root $fxM.BindingRel $ridM 'final'
 $finM=[IO.Path]::Combine($fxM.Receipts,$ridM,("C2T-integrity-$ridM-final.json"))
 Assert-C2 ((Test-C2ExpectedError $r 'INTEGRITY_MISMATCH' $fxM.Root) -and -not [IO.File]::Exists($finM)) 'COMPARE' (Get-C2ResultCode $r)
 Assert-C2 ((Test-C2PathInside $sysT $script:TempRoot) -and -not (Test-C2PathInside $cwdT $script:TempRoot) -and -not (Test-C2PathInside $toolT $script:TempRoot)) 'TEST' 'TEMP_ISOLATION'
 $toolsNoCust=[ordered]@{}; foreach($n in @('scan.ps1','verify.ps1','compare.ps1')){ $toolsNoCust[$n]=$script:ToolMap[$n] }
 Set-C2Binding -Root $pos.Root -Name 'binding-no-custody-tool.json' -ProgramSha $pos.ProgramSha -Tools $toolsNoCust -JRel 'alias-view' -JTgt 'real/target'
 $toolsBadCust=[ordered]@{}; foreach($n in $script:ToolMap.Keys){ $toolsBadCust[$n]=$script:ToolMap[$n] }; $toolsBadCust['custody.ps1']=('0'*64)
 Set-C2Binding -Root $pos.Root -Name 'binding-bad-custody-hash.json' -ProgramSha $pos.ProgramSha -Tools $toolsBadCust -JRel 'alias-view' -JTgt 'real/target'
 $ridCA='A'+[Guid]::NewGuid().ToString('N').Substring(0,10); $ridCB='B'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $pos.Root 'binding-no-custody-tool.json' $ridCA 'init'
 Assert-C2 ((Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $pos.Root) -and -not [IO.Directory]::Exists([IO.Path]::Combine($pos.Custody,$ridCA))) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestCustody $pos.Root 'binding-bad-custody-hash.json' $ridCB 'init'
 Assert-C2 ((Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $pos.Root) -and -not [IO.Directory]::Exists([IO.Path]::Combine($pos.Custody,$ridCB))) 'CUSTODY' (Get-C2ResultCode $r)
 $ridCC='C'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridCC 'init'
 Assert-C2 ((Test-C2Success $r) -and [IO.Directory]::Exists([IO.Path]::Combine($pos.Custody,$ridCC))) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestCustody $pos.Root 'binding-bad-custody-hash.json' $ridCC 'status'
 Assert-C2 (Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $pos.Root) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridCC 'status'
 Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestCustody $pos.Root 'binding-no-custody-tool.json' $ridCC 'destroy' -Approve
 Assert-C2 ((Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $pos.Root) -and [IO.Directory]::Exists([IO.Path]::Combine($pos.Custody,$ridCC))) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridCC 'destroy' -Approve
 Assert-C2 ((Test-C2Success $r) -and -not [IO.Directory]::Exists([IO.Path]::Combine($pos.Custody,$ridCC))) 'CUSTODY' (Get-C2ResultCode $r)
 $btxt=[IO.File]::ReadAllText([IO.Path]::Combine($pos.Root,'binding.json'),[Text.UTF8Encoding]::new($false,$true))
 $dupTxt=$btxt.Replace('{"contractVersion":"1.1"','{"contractVersion":"1.1","contractVersion":"1.1"')
 Assert-C2 ($dupTxt.Length -gt $btxt.Length) 'TEST' 'DUP_BINDING_PREP'
 Set-C2File ([IO.Path]::Combine($pos.Root,'binding-dup-key.json')) $dupTxt
 $r=Invoke-C2Verify $pos.Root 'binding-dup-key.json' $rid 'before-verify'
 Assert-C2 (Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $pos.Root) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root 'binding-bad-excl.json' $rid 'before-verify'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $pos.Root) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root 'binding-bad-junction.json' $rid 'before-verify'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $pos.Root) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $ridK2 'before-verify'
 Assert-C2 ((Test-C2ExpectedError $r 'KEY_UNAVAILABLE' $pos.Root) -and -not [IO.File]::Exists([IO.Path]::Combine($pos.Receipts,$ridK2,("C2T-integrity-$ridK2-before-verify-a001.json")))) 'VERIFY' (Get-C2ResultCode $r)
 $ridUV='V'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $fxU.Root $fxU.BindingRel $ridUV 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $fxU.Root $fxU.BindingRel $ridUV 'before-verify'
 Assert-C2 (Test-C2ExpectedError $r 'REPARSE_UNAPPROVED' $fxU.Root) 'VERIFY' (Get-C2ResultCode $r)
 $ridPM='P'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridPM 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridPM 'before-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $ridPM 'before-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $runPM=[IO.Path]::Combine($pos.Receipts,$ridPM); $evPMDir=[IO.Path]::Combine($runPM,'events'); [void][IO.Directory]::CreateDirectory($evPMDir)
 $markPM=[IO.Path]::Combine($evPMDir,'after-main.terminal'); Set-C2File $markPM '{"code":"FILE_CHANGED_DURING_SCAN"}'
 $prePM=[IO.Path]::Combine($runPM,("C2T-integrity-$ridPM-prebind.json"))
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridPM 'prebind'
 Assert-C2 ((Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $pos.Root) -and -not [IO.File]::Exists($prePM)) 'COMPARE' (Get-C2ResultCode $r)
 [IO.File]::Delete($markPM)
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridPM 'prebind'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($prePM)) 'COMPARE' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridPM 'after-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $ridPM 'after-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $markPM2=[IO.Path]::Combine($evPMDir,'after-verify.terminal'); Set-C2File $markPM2 '{"code":"FILE_CHANGED_DURING_SCAN"}'
 $finPM=[IO.Path]::Combine($runPM,("C2T-integrity-$ridPM-final.json"))
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridPM 'final'
 Assert-C2 ((Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $pos.Root) -and -not [IO.File]::Exists($finPM)) 'COMPARE' (Get-C2ResultCode $r)
 $ridPF='Q'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridPF 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $runPF=[IO.Path]::Combine($pos.Receipts,$ridPF); $evPFDir=[IO.Path]::Combine($runPF,'events'); [void][IO.Directory]::CreateDirectory($evPFDir)
 $evPF1=[IO.Path]::Combine($evPFDir,'before-main-a001.events.jsonl')
 $stPF=[ordered]@{event='STARTED';timestampUtc=(Get-C2UtcString);runId=$ridPF;phase='before-main';attemptId='a001'} | ConvertTo-Json -Compress
 [IO.File]::WriteAllText($evPF1,($stPF + "`n"),[Text.UTF8Encoding]::new($false))
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridPF 'before-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $ridPF 'before-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $failPF=[ordered]@{event='FAILED';timestampUtc=(Get-C2UtcString);runId=$ridPF;phase='before-main';attemptId='a001';code='FILE_CHANGED_DURING_SCAN'} | ConvertTo-Json -Compress
 [IO.File]::AppendAllText($evPF1,($failPF + "`n"),[Text.UTF8Encoding]::new($false))
 $prePF=[IO.Path]::Combine($runPF,("C2T-integrity-$ridPF-prebind.json"))
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridPF 'prebind'
 Assert-C2 ((Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $pos.Root) -and -not [IO.File]::Exists($prePF)) 'COMPARE' (Get-C2ResultCode $r)
 $ridVR='V'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridVR 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $runVR=[IO.Path]::Combine($pos.Receipts,$ridVR); $evVRDir=[IO.Path]::Combine($runVR,'events'); [void][IO.Directory]::CreateDirectory($evVRDir)
 $evVR1=[IO.Path]::Combine($evVRDir,'before-verify-a001.events.jsonl')
 $stVR=[ordered]@{event='STARTED';timestampUtc=(Get-C2UtcString);runId=$ridVR;phase='before-verify';attemptId='a001'} | ConvertTo-Json -Compress
 [IO.File]::WriteAllText($evVR1,($stVR + "`n"),[Text.UTF8Encoding]::new($false))
 $resVR1=[IO.Path]::Combine($runVR,("C2T-integrity-$ridVR-before-verify-a001.json"))
 $resVR2=[IO.Path]::Combine($runVR,("C2T-integrity-$ridVR-before-verify-a002.json"))
 $evVR2=[IO.Path]::Combine($evVRDir,'before-verify-a002.events.jsonl')
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridVR 'before-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $ridVR 'before-verify'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resVR2) -and -not [IO.File]::Exists($resVR1) -and (Test-C2TextHas $evVR1 @('"event":"STARTED"')) -and -not [IO.File]::ReadAllText($evVR1).Contains('COMPLETED') -and (Test-C2TextHas $evVR2 @('"event":"COMPLETED"'))) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridVR 'prebind'; Assert-C2 (Test-C2Success $r) 'COMPARE' (Get-C2ResultCode $r)
 $ridFT='F'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $r=Invoke-C2TestCustody $pos.Root $pos.BindingRel $ridFT 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridFT 'before-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $ridFT 'before-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridFT 'prebind'; Assert-C2 (Test-C2Success $r) 'COMPARE' (Get-C2ResultCode $r)
 $runFT=[IO.Path]::Combine($pos.Receipts,$ridFT); $evFTDir=[IO.Path]::Combine($runFT,'events'); [void][IO.Directory]::CreateDirectory($evFTDir)
 $evFTA1=[IO.Path]::Combine($evFTDir,'after-main-a001.events.jsonl')
 $stFT=[ordered]@{event='STARTED';timestampUtc=(Get-C2UtcString);runId=$ridFT;phase='after-main';attemptId='a001'} | ConvertTo-Json -Compress
 [IO.File]::WriteAllText($evFTA1,($stFT + "`n"),[Text.UTF8Encoding]::new($false))
 $r=Invoke-C2Scan $pos.Root $pos.BindingRel $ridFT 'after-main'; Assert-C2 (Test-C2Success $r) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Verify $pos.Root $pos.BindingRel $ridFT 'after-verify'; Assert-C2 (Test-C2Success $r) 'VERIFY' (Get-C2ResultCode $r)
 $failFT=[ordered]@{event='FAILED';timestampUtc=(Get-C2UtcString);runId=$ridFT;phase='after-main';attemptId='a001';code='FILE_CHANGED_DURING_SCAN'} | ConvertTo-Json -Compress
 [IO.File]::AppendAllText($evFTA1,($failFT + "`n"),[Text.UTF8Encoding]::new($false))
 $finFT=[IO.Path]::Combine($runFT,("C2T-integrity-$ridFT-final.json"))
 $r=Invoke-C2Compare $pos.Root $pos.BindingRel $ridFT 'final'
 Assert-C2 ((Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $pos.Root) -and -not [IO.File]::Exists($finFT)) 'COMPARE' (Get-C2ResultCode $r)
 $lockDir=[IO.Path]::Combine($script:TempRoot,('c2tests-lock-' + [Guid]::NewGuid().ToString('N'))); [void][IO.Directory]::CreateDirectory($lockDir)
 $lockFile=[IO.Path]::Combine($lockDir,'hold.bin'); [IO.File]::WriteAllBytes($lockFile,[byte[]]@(1))
 $hold=$null; $lockFail=$false
 try { $hold=[IO.File]::Open($lockFile,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None); try { Remove-C2TestTree $lockDir } catch { $lockFail=$true } } finally { if($null -ne $hold){ $hold.Dispose() } }
 Assert-C2 ($lockFail -and [IO.Directory]::Exists($lockDir)) 'TEST' 'CLEANUP_FAILURE_PATH'
 $lockOk=$false; try { Remove-C2TestTree $lockDir; $lockOk=(-not [IO.Directory]::Exists($lockDir)) } catch { $lockOk=$false }
 Assert-C2 $lockOk 'TEST' 'CLEANUP_RETRY_OK'
 $script:RealToolMap=[ordered]@{}
 foreach($rn in @('custody.ps1','scan.ps1','verify.ps1','compare.ps1')){ $script:RealToolMap[$rn]=$script:ToolMap[$rn] }
 $script:RealToolMap['tests/run.ps1']=Get-C2TestFileSha ([IO.Path]::Combine($script:ToolDir,'tests','run.ps1'))
 function Get-C2TestRootInfo { param([string]$Path)
  $full=[IO.Path]::GetFullPath($Path).TrimEnd('\','/'); $s=[C2Native]::Stat($full); if($null -eq $s){ throw [System.Exception]::new('ROOT_INFO') }
  return [ordered]@{path=$full;volumeSerial=[uint64]([uint32]$s[1]);fileIndexHigh=[uint64]([uint32]$s[2]);fileIndexLow=[uint64]([uint32]$s[3])}
 }
 function Copy-C2TestRoots { param([object]$RootMap)
  $o=[ordered]@{}; foreach($d in @('candidate','main','backup','private_baseline')){ $r=$RootMap[$d]; $o[$d]=[ordered]@{path=$r['path'];volumeSerial=$r['volumeSerial'];fileIndexHigh=$r['fileIndexHigh'];fileIndexLow=$r['fileIndexLow']} }; return $o
 }
 function Write-C2TestRealApproval { param([string]$ApprovalDir,[string]$Name,[string]$RunId,[string]$Executor='synthetic-owner',[object]$Tools,[object]$Roots,[object]$CustodyRoot,[object]$ReceiptsRoot,[string]$JunctionRel='dev/out/phase2-20261209-164746/phase1-warning-probe/assets',[string]$JunctionTarget='assets',[string]$ProgramSha,[switch]$AddForbiddenExclusions)
  $a=[ordered]@{format='c2-real-approval-v1';contractVersion='1.1';taskId='C2R';runId=$RunId;executor=$Executor;frozenBaseline=[ordered]@{commit=('a'*40);tree=('b'*40)};tools=$Tools;roots=$Roots;custodyRoot=$CustodyRoot;receiptsRoot=$ReceiptsRoot;registeredJunction=[ordered]@{relativePath=$JunctionRel;targetRelativePath=$JunctionTarget};programRelativePath='WARNerd.exe';programSha256=$ProgramSha}
  if($AddForbiddenExclusions){ $a['exclusions']=@('root.txt') }
  $p=[IO.Path]::Combine($ApprovalDir,$Name); Set-C2File $p ($a | ConvertTo-Json -Depth 10 -Compress)
  return [pscustomobject]@{ApprovalFile=$p;ApprovalSha=(Get-C2TestFileSha $p)}
 }
 function New-C2RealFixture { param([string]$Mode='valid')
  $root=[IO.Path]::Combine($script:TempRoot,('rfx-' + [Guid]::NewGuid().ToString('N'))); [void][IO.Directory]::CreateDirectory($root)
  $cand=[IO.Path]::Combine($root,'candidate'); $main=[IO.Path]::Combine($root,'main'); $backup=[IO.Path]::Combine($root,'backup'); $priv=[IO.Path]::Combine($root,'private_baseline'); $cust=[IO.Path]::Combine($root,'custody'); $rec=[IO.Path]::Combine($root,'receipts'); $appr=[IO.Path]::Combine($root,'approvals')
  foreach($d in @($cand,$main,$backup,$priv,$cust,$rec,$appr)){ [void][IO.Directory]::CreateDirectory($d) }
  Set-C2File ([IO.Path]::Combine($cand,'root.txt')) 'real-candidate-root'
  Set-C2File ([IO.Path]::Combine($cand,'.git','config')) 'ignored-real'
  Set-C2File ([IO.Path]::Combine($cand,'dev','out','runs','out.bin')) 'ignored-runs'
  Set-C2File ([IO.Path]::Combine($cand,'dev','keep.txt')) 'kept-dev'
  [void][IO.Directory]::CreateDirectory([IO.Path]::Combine($cand,'emptydir'))
  Set-C2File ([IO.Path]::Combine($main,'main.txt')) 'real-main'
  Set-C2File ([IO.Path]::Combine($main,'.git','HEAD')) 'ignored-main'
  $prog=[IO.Path]::Combine($main,'WARNerd.exe'); Set-C2File $prog 'C2-SYNTHETIC-WARNerd-EXE-V1'
 $target=[IO.Path]::Combine($main,'assets'); [void][IO.Directory]::CreateDirectory($target); Set-C2File ([IO.Path]::Combine($target,'target.txt')) 'real-target'
  Set-C2File ([IO.Path]::Combine($backup,'backup.bin')) 'real-backup'
  Set-C2File ([IO.Path]::Combine($priv,'base.txt')) 'real-private'
 $jRel='dev/out/phase2-20261209-164746/phase1-warning-probe/assets'; $jTgt='assets'; $jFull=[IO.Path]::Combine($main,($jRel.Replace('/','\')))
 [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($jFull))
 if($Mode -ceq 'drift'){ $other=[IO.Path]::Combine($main,'real','other'); [void][IO.Directory]::CreateDirectory($other); Set-C2File ([IO.Path]::Combine($other,'other.txt')) 'other'; $null=New-Item -ItemType Junction -Path $jFull -Target $other -ErrorAction Stop }
  elseif($Mode -ceq 'unapproved'){ $ct=[IO.Path]::Combine($cand,'targetdir'); [void][IO.Directory]::CreateDirectory($ct); Set-C2File ([IO.Path]::Combine($ct,'x.txt')) 'x'; $null=New-Item -ItemType Junction -Path ([IO.Path]::Combine($cand,'bad-link')) -Target $ct -ErrorAction Stop }
 else { $null=New-Item -ItemType Junction -Path $jFull -Target $target -ErrorAction Stop }
  $progSha=Get-C2TestFileSha $prog
  $roots=[ordered]@{candidate=(Get-C2TestRootInfo $cand);main=(Get-C2TestRootInfo $main);backup=(Get-C2TestRootInfo $backup);private_baseline=(Get-C2TestRootInfo $priv)}
  $custInfo=Get-C2TestRootInfo $cust; $recInfo=Get-C2TestRootInfo $rec; $rid='R'+[Guid]::NewGuid().ToString('N').Substring(0,10)
  $ap=Write-C2TestRealApproval -ApprovalDir $appr -Name 'approval.json' -RunId $rid -Tools $script:RealToolMap -Roots $roots -CustodyRoot $custInfo -ReceiptsRoot $recInfo -JunctionRel $jRel -JunctionTarget $jTgt -ProgramSha $progSha
  return [pscustomobject]@{Root=$root;CandidateRoot=$cand;MainRoot=$main;BackupRoot=$backup;PrivateRoot=$priv;CustodyRoot=$cust;ReceiptsRoot=$rec;ApprovalDir=$appr;ApprovalFile=$ap.ApprovalFile;ApprovalSha=$ap.ApprovalSha;RunId=$rid;RootInfos=$roots;CustodyRootInfo=$custInfo;ReceiptsRootInfo=$recInfo;ProgramPath=$prog;ProgramSha=$progSha;JunctionRel=$jRel;JunctionTarget=$jTgt}
 }
 function Invoke-C2TestRealCustody { param([string]$ApprovalFile,[string]$ApprovalSha,[string]$RunId,[string]$Act,[switch]$Approve)
  $a=[Collections.Generic.List[string]]::new(); foreach($x in @('-Real','-ApprovalFile',$ApprovalFile,'-ApprovalSha256',$ApprovalSha,'-RunId',$RunId,'-Action',$Act)){ [void]$a.Add($x) }; if($Approve){ [void]$a.Add('-ApproveDestroy') }; return Invoke-C2Child 'custody.ps1' $a.ToArray()
 }
 function Invoke-C2TestRealScan { param([string]$ApprovalFile,[string]$ApprovalSha,[string]$RunId,[string]$Phase)
  return Invoke-C2Child 'scan.ps1' ([string[]]@('-Real','-ApprovalFile',$ApprovalFile,'-ApprovalSha256',$ApprovalSha,'-RunId',$RunId,'-Phase',$Phase))
 }
 function Invoke-C2TestRealVerify { param([string]$ApprovalFile,[string]$ApprovalSha,[string]$RunId,[string]$Phase)
  return Invoke-C2Child 'verify.ps1' ([string[]]@('-Real','-ApprovalFile',$ApprovalFile,'-ApprovalSha256',$ApprovalSha,'-RunId',$RunId,'-Phase',$Phase))
 }
 function Invoke-C2TestRealCompare { param([string]$ApprovalFile,[string]$ApprovalSha,[string]$RunId,[string]$Act)
  return Invoke-C2Child 'compare.ps1' ([string[]]@('-Real','-ApprovalFile',$ApprovalFile,'-ApprovalSha256',$ApprovalSha,'-RunId',$RunId,'-Action',$Act))
 }
 $rfx=New-C2RealFixture 'valid'
 $r=Invoke-C2TestRealCustody $rfx.ApprovalFile $rfx.ApprovalSha $rfx.RunId 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $rr=[IO.Path]::Combine($rfx.ReceiptsRoot,$rfx.RunId)
 $resRA=[IO.Path]::Combine($rr,("C2R-integrity-$($rfx.RunId)-before-main-a001.json")); $resRAv=[IO.Path]::Combine($rr,("C2R-integrity-$($rfx.RunId)-before-verify-a001.json"))
 $resRB=[IO.Path]::Combine($rr,("C2R-integrity-$($rfx.RunId)-after-main-a001.json")); $resRBv=[IO.Path]::Combine($rr,("C2R-integrity-$($rfx.RunId)-after-verify-a001.json"))
 $preR=[IO.Path]::Combine($rr,("C2R-integrity-$($rfx.RunId)-prebind.json")); $finR=[IO.Path]::Combine($rr,("C2R-integrity-$($rfx.RunId)-final.json"))
 $r=Invoke-C2TestRealScan $rfx.ApprovalFile $rfx.ApprovalSha $rfx.RunId 'before-main'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resRA)) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealVerify $rfx.ApprovalFile $rfx.ApprovalSha $rfx.RunId 'before-verify'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resRAv)) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealCompare $rfx.ApprovalFile $rfx.ApprovalSha $rfx.RunId 'prebind'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($preR)) 'COMPARE' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealScan $rfx.ApprovalFile $rfx.ApprovalSha $rfx.RunId 'after-main'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resRB)) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealVerify $rfx.ApprovalFile $rfx.ApprovalSha $rfx.RunId 'after-verify'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($resRBv)) 'VERIFY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealCompare $rfx.ApprovalFile $rfx.ApprovalSha $rfx.RunId 'final'; Assert-C2 ((Test-C2Success $r) -and [IO.File]::Exists($finR)) 'COMPARE' (Get-C2ResultCode $r)
 $rrt=[IO.File]::ReadAllText($resRA,[Text.UTF8Encoding]::new($false,$true))
 Assert-C2 (-not $rrt.Contains($rfx.Root) -and -not $rrt.Contains('WARNerd.exe') -and -not $rrt.Contains($rfx.JunctionRel) -and -not $rrt.Contains(('"' + $rfx.JunctionTarget + '"'))) 'SCAN' 'REAL_RESULT_LEAK'
 $rft=[IO.File]::ReadAllText($finR,[Text.UTF8Encoding]::new($false,$true))
 Assert-C2 ((Test-C2TextHas $finR @('"retentionUntilUtc"','"retentionPolicy"')) -and -not $rft.Contains($rfx.Root)) 'COMPARE' 'REAL_RETENTION'
 $r=Invoke-C2TestRealCustody $rfx.ApprovalFile $rfx.ApprovalSha $rfx.RunId 'destroy' -Approve
 Assert-C2 ((Test-C2ExpectedError $r 'RECOVERY_UNSAFE' $rfx.Root) -and [IO.Directory]::Exists([IO.Path]::Combine($rfx.CustodyRoot,$rfx.RunId))) 'CUSTODY' (Get-C2ResultCode $r)
 $ridJL='J'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $apJL=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-other-location.json' -RunId $ridJL -Tools $script:RealToolMap -Roots $rfx.RootInfos -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel 'dev/out/phase2-20261209-164746/phase1-warning-probe/other-assets' -JunctionTarget 'assets' -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apJL.ApprovalFile $apJL.ApprovalSha $ridJL 'before-main'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $ridJT='K'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $apJT=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-other-target.json' -RunId $ridJT -Tools $script:RealToolMap -Roots $rfx.RootInfos -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel 'dev/out/phase2-20261209-164746/phase1-warning-probe/assets' -JunctionTarget 'other-target' -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apJT.ApprovalFile $apJT.ApprovalSha $ridJT 'before-main'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 Assert-C2 ((-not [IO.File]::Exists([IO.Path]::Combine($rfx.ReceiptsRoot,$ridJL,("C2R-integrity-$ridJL-before-main-a001.json")))) -and (-not [IO.File]::Exists([IO.Path]::Combine($rfx.ReceiptsRoot,$ridJT,("C2R-integrity-$ridJT-before-main-a001.json"))))) 'SCAN' 'REAL_PAIR_ARTIFACT'
 $shBaseRel='dev/out/phase2-20261209-164746/phase1-warning-probe/assets'; $shRel=$shBaseRel.Insert(1,[string][char]0x00AD)
 $ridSH1='L'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $apSH1=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-soft-hyphen-location.json' -RunId $ridSH1 -Tools $script:RealToolMap -Roots $rfx.RootInfos -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel $shRel -JunctionTarget 'assets' -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apSH1.ApprovalFile $apSH1.ApprovalSha $ridSH1 'before-main'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $shBaseTgt='assets'; $shTgt=$shBaseTgt.Insert(3,[string][char]0x00AD)
 $ridSH2='M'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $apSH2=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-soft-hyphen-target.json' -RunId $ridSH2 -Tools $script:RealToolMap -Roots $rfx.RootInfos -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel 'dev/out/phase2-20261209-164746/phase1-warning-probe/assets' -JunctionTarget $shTgt -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apSH2.ApprovalFile $apSH2.ApprovalSha $ridSH2 'before-main'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Child 'scan.ps1' ([string[]]@('-Real','-FixtureRoot',$rfx.CandidateRoot,'-BindingRelativePath','binding.json','-ApprovalFile',$rfx.ApprovalFile,'-ApprovalSha256',$rfx.ApprovalSha,'-RunId',$rfx.RunId,'-Phase','before-main'))
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2Child 'scan.ps1' ([string[]]@('-FixtureRoot',$pos.Root,'-BindingRelativePath',$pos.BindingRel,'-ApprovalFile',$rfx.ApprovalFile,'-ApprovalSha256',$rfx.ApprovalSha,'-RunId',$rfx.RunId,'-Phase','before-main'))
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $pos.Root) 'SCAN' (Get-C2ResultCode $r)
 $apT=[IO.Path]::Combine($rfx.ApprovalDir,'approval-tampered.json'); Set-C2File $apT ([IO.File]::ReadAllText($rfx.ApprovalFile,[Text.UTF8Encoding]::new($false,$true)) + ' ')
 $r=Invoke-C2TestRealScan $apT $rfx.ApprovalSha $rfx.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealCompare $apT $rfx.ApprovalSha $rfx.RunId 'prebind'; Assert-C2 (Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $rfx.Root) 'COMPARE' (Get-C2ResultCode $r)
 $badRT=[ordered]@{}; foreach($rn in $script:RealToolMap.Keys){ $badRT[$rn]=$script:RealToolMap[$rn] }; $badRT['scan.ps1']=('f'*64)
 $apBT=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-bad-tool.json' -RunId $rfx.RunId -Tools $badRT -Roots $rfx.RootInfos -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel $rfx.JunctionRel -JunctionTarget $rfx.JunctionTarget -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apBT.ApprovalFile $apBT.ApprovalSha $rfx.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $apXE=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-extra-exclusions.json' -RunId $rfx.RunId -Tools $script:RealToolMap -Roots $rfx.RootInfos -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel $rfx.JunctionRel -JunctionTarget $rfx.JunctionTarget -ProgramSha $rfx.ProgramSha -AddForbiddenExclusions
 $r=Invoke-C2TestRealScan $apXE.ApprovalFile $apXE.ApprovalSha $rfx.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'MANIFEST_AUTH_FAILED' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $rm=Copy-C2TestRoots $rfx.RootInfos; $rm['candidate']['path']=[IO.Path]::Combine($rfx.Root,'missing-candidate')
 $apMR=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-missing-root.json' -RunId $rfx.RunId -Tools $script:RealToolMap -Roots $rm -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel $rfx.JunctionRel -JunctionTarget $rfx.JunctionTarget -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apMR.ApprovalFile $apMR.ApprovalSha $rfx.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $reRoots=Copy-C2TestRoots $rfx.RootInfos; $reRoots['candidate']['path']='..\candidate'
 $apER=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-escaped-root.json' -RunId $rfx.RunId -Tools $script:RealToolMap -Roots $reRoots -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel $rfx.JunctionRel -JunctionTarget $rfx.JunctionTarget -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apER.ApprovalFile $apER.ApprovalSha $rfx.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealCustody $rfx.ApprovalFile $rfx.ApprovalSha $rfx.RunId 'status'
 Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $ridInc='N'+[Guid]::NewGuid().ToString('N').Substring(0,10)
 $inc1=Copy-C2TestRoots $rfx.RootInfos; $inc1['candidate']['path']='\synthetic\candidate'
 $apI1=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-root-incomplete-1.json' -RunId $ridInc -Tools $script:RealToolMap -Roots $inc1 -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel $rfx.JunctionRel -JunctionTarget $rfx.JunctionTarget -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apI1.ApprovalFile $apI1.ApprovalSha $ridInc 'before-main'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $inc2=Copy-C2TestRoots $rfx.RootInfos; $inc2['candidate']['path']='C:synthetic\candidate'
 $apI2=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-root-incomplete-2.json' -RunId $ridInc -Tools $script:RealToolMap -Roots $inc2 -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel $rfx.JunctionRel -JunctionTarget $rfx.JunctionTarget -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apI2.ApprovalFile $apI2.ApprovalSha $ridInc 'before-main'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealScan '\synthetic\approval.json' $rfx.ApprovalSha $ridInc 'before-main'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealScan 'C:synthetic\approval.json' $rfx.ApprovalSha $ridInc 'before-main'
 Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $incResult=[IO.Path]::Combine($rfx.ReceiptsRoot,$ridInc,("C2R-integrity-$ridInc-before-main-a001.json"))
 Assert-C2 (-not [IO.File]::Exists($incResult)) 'SCAN' 'INCOMPLETE_PATH_ARTIFACT'
 $roRoots=Copy-C2TestRoots $rfx.RootInfos; $roRoots['backup']=$roRoots['candidate']
 $apOR=Write-C2TestRealApproval -ApprovalDir $rfx.ApprovalDir -Name 'approval-overlap-root.json' -RunId $rfx.RunId -Tools $script:RealToolMap -Roots $roRoots -CustodyRoot $rfx.CustodyRootInfo -ReceiptsRoot $rfx.ReceiptsRootInfo -JunctionRel $rfx.JunctionRel -JunctionTarget $rfx.JunctionTarget -ProgramSha $rfx.ProgramSha
 $r=Invoke-C2TestRealScan $apOR.ApprovalFile $apOR.ApprovalSha $rfx.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfx.Root) 'SCAN' (Get-C2ResultCode $r)
 $rfxRP=New-C2RealFixture 'valid'; $oldCand=$rfxRP.CandidateRoot + '-old'; [IO.Directory]::Move($rfxRP.CandidateRoot,$oldCand); [void][IO.Directory]::CreateDirectory($rfxRP.CandidateRoot); Set-C2File ([IO.Path]::Combine($rfxRP.CandidateRoot,'root.txt')) 'replacement'
 $r=Invoke-C2TestRealScan $rfxRP.ApprovalFile $rfxRP.ApprovalSha $rfxRP.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'ROOT_SCOPE_MISMATCH' $rfxRP.Root) 'SCAN' (Get-C2ResultCode $r)
 $rfxP=New-C2RealFixture 'valid'; Set-C2File $rfxP.ProgramPath 'tampered-program'
 $r=Invoke-C2TestRealScan $rfxP.ApprovalFile $rfxP.ApprovalSha $rfxP.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'BASELINE_DRIFT' $rfxP.Root) 'SCAN' (Get-C2ResultCode $r)
 $rfxU=New-C2RealFixture 'unapproved'
 $r=Invoke-C2TestRealCustody $rfxU.ApprovalFile $rfxU.ApprovalSha $rfxU.RunId 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealScan $rfxU.ApprovalFile $rfxU.ApprovalSha $rfxU.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'REPARSE_UNAPPROVED' $rfxU.Root) 'SCAN' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealVerify $rfxU.ApprovalFile $rfxU.ApprovalSha $rfxU.RunId 'before-verify'; Assert-C2 (Test-C2ExpectedError $r 'REPARSE_UNAPPROVED' $rfxU.Root) 'VERIFY' (Get-C2ResultCode $r)
 $rfxD=New-C2RealFixture 'drift'
 $r=Invoke-C2TestRealCustody $rfxD.ApprovalFile $rfxD.ApprovalSha $rfxD.RunId 'init'; Assert-C2 (Test-C2Success $r) 'CUSTODY' (Get-C2ResultCode $r)
 $r=Invoke-C2TestRealScan $rfxD.ApprovalFile $rfxD.ApprovalSha $rfxD.RunId 'before-main'; Assert-C2 (Test-C2ExpectedError $r 'JUNCTION_DRIFT' $rfxD.Root) 'SCAN' (Get-C2ResultCode $r)
 $exitCode=0
} catch {
 if(-not $script:LastPrinted){
  $script:Total++; $script:Failed++
  $line=0; try { $line=[int]$_.InvocationInfo.ScriptLineNumber } catch { $line=0 }
  $sc='TEST'
  try { $bn=[IO.Path]::GetFileName([string]$_.InvocationInfo.ScriptName); $sc=Get-C2ScriptCode $bn } catch {}
  $code='FATAL'
  try { if($_.Exception.Data.Contains('C2Code')){ $code=[string]$_.Exception.Data['C2Code'] } else { $code=$_.Exception.GetType().Name } } catch {}
  $code=Get-C2SafeCode $code
  Write-C2Out ("FATAL line={0} script={1} code={2}" -f $line,$sc,$code)
 }
 $exitCode=1
} finally {
 if($null -ne $script:TempRoot){ $cleanupOk=$false; $cl=0; try { Remove-C2TestTree $script:TempRoot; $cleanupOk=(-not [IO.Directory]::Exists($script:TempRoot)) } catch { $cleanupOk=$false; try { $cl=[int]$_.InvocationInfo.ScriptLineNumber } catch { $cl=0 } }; if(-not $cleanupOk){ $script:Total++; $script:Failed++; Write-C2Out ("T{0:D2} FAIL line={1} script=TEST code=CLEANUP_FAILED" -f $script:Total,$cl); $exitCode=1 } }
}
Write-C2Out ("SUMMARY total={0} passed={1} failed={2}" -f $script:Total,$script:Passed,$script:Failed)
exit $exitCode
