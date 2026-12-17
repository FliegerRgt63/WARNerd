Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
try { Add-Type -AssemblyName System.Text.Json -ErrorAction Stop } catch {}
$script:C2ContractVersion='1.1'
$script:C2ToolVersion='1.1.0'
$script:C2Domains=@('candidate','main','backup','private_baseline')
$script:C2Phases=@('before-main','before-verify','after-main','after-verify')
$script:C2FixtureMarker='C2-SYNTHETIC-FIXTURE-V1'
$script:C2MarkerFile='.c2-synthetic-fixture'
$script:C2StatNames=@('fileCount','directoryCount','totalBytes','reparsePointCount','emptyDirectoryCount','hardLinkEntries','hardLinkGroups','zeroByteFileCount')
$script:C2TerminalCodes=@('FILE_CHANGED_DURING_SCAN','BASELINE_DRIFT','INTEGRITY_MISMATCH','DUPLICATE_ENTRY','REPARSE_UNAPPROVED','JUNCTION_DRIFT','ROOT_SCOPE_MISMATCH','MANIFEST_AUTH_FAILED')
if(-not ('C2Native' -as [type])){
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class C2Native {
 [StructLayout(LayoutKind.Sequential)] public struct FT { public uint Lo; public uint Hi; }
 [StructLayout(LayoutKind.Sequential)] public struct Info { public uint Attr; public FT Creation; public FT Access; public FT Write; public uint Vol; public uint SizeHi; public uint SizeLo; public uint Links; public uint IdxHi; public uint IdxLo; }
 [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] public static extern IntPtr CreateFileW(string p,uint a,uint s,IntPtr sa,uint c,uint f,IntPtr t);
 [DllImport("kernel32.dll", SetLastError=true)] public static extern bool GetFileInformationByHandle(IntPtr h,out Info i);
 [DllImport("kernel32.dll", SetLastError=true)] public static extern bool DeviceIoControl(IntPtr h,uint c,IntPtr ib,uint il,IntPtr ob,uint ol,out uint br,IntPtr ov);
 [DllImport("kernel32.dll", SetLastError=true)] public static extern bool CloseHandle(IntPtr h);
 public static long[] Stat(string p) {
  IntPtr h=CreateFileW(p,0x80,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero);
  if(h==new IntPtr(-1)) return null;
  try {
   Info i;
   if(!GetFileInformationByHandle(h,out i)) return null;
   long cr=((long)i.Creation.Hi<<32)|i.Creation.Lo;
   long wr=((long)i.Write.Hi<<32)|i.Write.Lo;
   long ac=((long)i.Access.Hi<<32)|i.Access.Lo;
   return new long[]{(long)i.Attr,(long)i.Vol,(long)i.IdxHi,(long)i.IdxLo,(long)i.Links,(long)i.SizeHi,(long)i.SizeLo,cr,wr,ac};
  } finally { CloseHandle(h); }
 }
 public static string[] Reparse(string p) {
  IntPtr h=CreateFileW(p,0x80,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero);
  if(h==new IntPtr(-1)) return null;
  try {
   IntPtr buf=Marshal.AllocHGlobal(32768);
   try {
    uint br;
    if(!DeviceIoControl(h,0x000900A8,IntPtr.Zero,0,buf,32768,out br,IntPtr.Zero)) return null;
    uint tag=(uint)Marshal.ReadInt32(buf,0);
    string tagS=tag.ToString("X8");
    string target=null;
    if(tag==0xA0000003u){
     ushort so=(ushort)Marshal.ReadInt16(buf,8);
     ushort sl=(ushort)Marshal.ReadInt16(buf,10);
     ushort po=(ushort)Marshal.ReadInt16(buf,12);
     ushort pl=(ushort)Marshal.ReadInt16(buf,14);
     if(sl>0) target=Marshal.PtrToStringUni(IntPtr.Add(buf,16+so),sl/2);
     else if(pl>0) target=Marshal.PtrToStringUni(IntPtr.Add(buf,16+po),pl/2);
    }
    return new string[]{tagS,target};
   } finally { Marshal.FreeHGlobal(buf); }
  } finally { CloseHandle(h); }
 }
}
'@
}
function New-C2Error([string]$Code){ $e=[System.Exception]::new($Code); $e.Data['C2Code']=$Code; return $e }
function Throw-C2([string]$Code){ throw (New-C2Error $Code) }
function Get-C2UtcString { [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffffffZ',[Globalization.CultureInfo]::InvariantCulture) }
function Get-C2Sha256Hex([byte[]]$Bytes){ $h=[Security.Cryptography.SHA256]::HashData($Bytes); return [Convert]::ToHexString($h).ToLowerInvariant() }
function Get-C2RandomHex([int]$Count){ $b=New-Object byte[] $Count; $r=[Security.Cryptography.RandomNumberGenerator]::Create(); try { $r.GetBytes($b) } finally { $r.Dispose() }; return [Convert]::ToHexString($b).ToLowerInvariant() }
function Get-C2Hmac([byte[]]$Key,[byte[]]$Data){ $h=[Security.Cryptography.HMACSHA256]::new($Key); try { $r=$h.ComputeHash($Data) } finally { $h.Dispose() }; return ,$r }
function Add-C2F { param($List,[string]$Tag,$Value) [void]$List.Add([pscustomobject]@{Tag=$Tag;Value=$Value}) }
function ConvertTo-C2Encode {
 param([object[]]$Fields)
 $ms=[IO.MemoryStream]::new(); $enc=[Text.UTF8Encoding]::new($false,$true)
 try {
  foreach($f in $Fields){
   $tag=[string]$f.Tag; $payload=$null
   if($tag -ceq 'S'){ if($f.Value -isnot [string]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $payload=$enc.GetBytes([string]$f.Value) }
   elseif($tag -ceq 'U'){ $n=[uint64]0; if($f.Value -is [uint64]){ $n=$f.Value } elseif(($f.Value -is [int]) -or ($f.Value -is [int64]) -or ($f.Value -is [int32]) -or ($f.Value -is [int16]) -or ($f.Value -is [sbyte])){ if([int64]$f.Value -lt 0){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $n=[uint64]$f.Value } elseif(($f.Value -is [byte]) -or ($f.Value -is [uint16]) -or ($f.Value -is [uint32])){ $n=[uint64]$f.Value } else { Throw-C2 'MANIFEST_AUTH_FAILED' }; $payload=New-Object byte[] 8; for($i=7;$i -ge 0;$i--){ $payload[$i]=[byte]($n -band 255); $n=$n -shr 8 } }
   elseif($tag -ceq 'X'){ if($f.Value -isnot [byte[]]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $payload=[byte[]]$f.Value }
   else { Throw-C2 'MANIFEST_AUTH_FAILED' }
   $len=[uint64]$payload.Length; $hdr=New-Object byte[] 9; $hdr[0]=[byte][char]$tag
   for($i=8;$i -ge 1;$i--){ $hdr[$i]=[byte]($len -band 255); $len=$len -shr 8 }
   $ms.Write($hdr,0,9); if($payload.Length -gt 0){ $ms.Write($payload,0,$payload.Length) }
  }
  $out=$ms.ToArray()
 } finally { $ms.Dispose() }
 return ,$out
}
function Test-C2RelPath {
 param([string]$Path,[switch]$AllowEmpty)
 if([string]::IsNullOrEmpty($Path)){ return [bool]$AllowEmpty }
 if($Path.IndexOf('\') -ge 0 -or $Path.IndexOf([char]0) -ge 0 -or [IO.Path]::IsPathRooted($Path)){ return $false }
 if($Path -match '[*?]'){ return $false }
 foreach($c in $Path.Split('/')){ if($c.Length -eq 0 -or $c -ceq '.' -or $c -ceq '..' -or $c.IndexOf(':') -ge 0){ return $false } }
 return $true
}
function Test-C2Token([string]$Value){ if([string]::IsNullOrEmpty($Value)){ return $false }; if($Value -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$'){ return $false }; return ($Value -notmatch '\.\.') }
function Test-C2PathInside([string]$Parent,[string]$Child){
 $rel=[IO.Path]::GetRelativePath($Parent,$Child)
 if([IO.Path]::IsPathRooted($rel)){ return $false }
 if($rel -eq ''){ return $true }
 if($rel -eq '..' -or $rel.StartsWith('..' + [IO.Path]::DirectorySeparatorChar)){ return $false }
 return $true
}
function Resolve-C2UnderRoot {
 param([string]$Root,[string]$Rel)
 if(-not (Test-C2RelPath $Rel)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $full=[IO.Path]::GetFullPath([IO.Path]::Combine($Root,$Rel.Replace('/','\')))
 if(-not (Test-C2PathInside $Root $full)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 return $full
}
function Assert-C2NoReparseAncestors([string]$Full){
 $root=[IO.Path]::GetPathRoot($Full)
 if([string]::IsNullOrEmpty($root) -or $root.StartsWith('\\')){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 try { $at=[IO.File]::GetAttributes($root) } catch { Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if(($at -band [IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'REPARSE_UNAPPROVED' }
 $cur=$root.TrimEnd('\','/'); $rest=$Full.Substring($root.Length)
 foreach($c in $rest.Split([char[]]@('\','/'),[StringSplitOptions]::RemoveEmptyEntries)){
  $cur=$cur + '\' + $c
  try { $at=[IO.File]::GetAttributes($cur) } catch { Throw-C2 'ROOT_SCOPE_MISMATCH' }
  if(($at -band [IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'REPARSE_UNAPPROVED' }
 }
}
function Assert-C2UnderFixtureNoReparse {
 param([string]$Root,[string]$Full,[switch]$FinalMayNotExist)
 $rel=[IO.Path]::GetRelativePath($Root,$Full)
 if([IO.Path]::IsPathRooted($rel) -or $rel -eq '..' -or $rel.StartsWith('..' + [IO.Path]::DirectorySeparatorChar)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if($rel -eq ''){ return }
 $parts=$rel.Split([char[]]@('\','/'),[StringSplitOptions]::RemoveEmptyEntries)
 for($i=0;$i -lt $parts.Length;$i++){
  $cur=[IO.Path]::Combine($Root,$parts[0..$i] -join '\')
  try { $at=[IO.File]::GetAttributes($cur) } catch {
   if($FinalMayNotExist -and $i -eq ($parts.Length-1)){ return }
   Throw-C2 'ROOT_SCOPE_MISMATCH'
  }
  if(($at -band [IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'REPARSE_UNAPPROVED' }
 }
}
function Assert-C2FixtureRoot([string]$Path){
 if([string]::IsNullOrEmpty($Path) -or -not [IO.Path]::IsPathRooted($Path)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $fx=[IO.Path]::GetFullPath($Path)
 if($fx.Length -gt 3 -and $fx.EndsWith([IO.Path]::DirectorySeparatorChar)){ $fx=$fx.TrimEnd('\','/') }
 Assert-C2NoReparseAncestors $fx
 if(-not [IO.Directory]::Exists($fx)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $marker=[IO.Path]::Combine($fx,$script:C2MarkerFile)
 try { $at=[IO.File]::GetAttributes($marker) } catch { Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if(($at -band [IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'REPARSE_UNAPPROVED' }
 if(($at -band [IO.FileAttributes]::Directory) -ne 0){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 try { $raw=[IO.File]::ReadAllBytes($marker) } catch { Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if($raw.Length -gt 128){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 try { $txt=[Text.UTF8Encoding]::new($false,$true).GetString($raw) } catch { Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if($txt.TrimEnd("`r","`n") -cne $script:C2FixtureMarker){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 return $fx
}
function Assert-C2Key { param([object]$Obj,[string]$Name)
 if($null -eq $Obj -or $Obj -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if(-not $Obj.Contains($Name)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
}
function Get-C2Req { param($Obj,[string]$Name) Assert-C2Key $Obj $Name; $v=$Obj[$Name]; return ,$v }
function Get-C2ReqString { param($Obj,[string]$Name) $v=Get-C2Req $Obj $Name; if($v -isnot [string]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; return $v }
function Get-C2ReqBool { param($Obj,[string]$Name) $v=Get-C2Req $Obj $Name; if($v -isnot [bool]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; return $v }
function Get-C2ReqUInt { param($Obj,[string]$Name) $v=Get-C2Req $Obj $Name; if(($v -is [int]) -or ($v -is [int64]) -or ($v -is [int32]) -or ($v -is [int16]) -or ($v -is [sbyte])){ if([int64]$v -lt 0){ Throw-C2 'MANIFEST_AUTH_FAILED' }; return [uint64]$v }; if(($v -is [byte]) -or ($v -is [uint16]) -or ($v -is [uint32]) -or ($v -is [uint64])){ return [uint64]$v }; Throw-C2 'MANIFEST_AUTH_FAILED' }
function Get-C2ReqArray { param($Obj,[string]$Name) $v=Get-C2Req $Obj $Name; if($v -isnot [object[]]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; return ,$v }
function Get-C2ReqObject { param($Obj,[string]$Name) $v=Get-C2Req $Obj $Name; if($v -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; return $v }
function ConvertFrom-C2Base64 { param([string]$Text,[int]$Expected=-1)
 if($null -eq $Text -or $Text -notmatch '^[A-Za-z0-9+/]*={0,2}$' -or ($Text.Length % 4) -ne 0){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 try { $b=[Convert]::FromBase64String($Text) } catch { Throw-C2 'MANIFEST_AUTH_FAILED' }
 if($Expected -ge 0 -and $b.Length -ne $Expected){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 return ,$b
}
function ConvertFrom-C2JsonElement {
 param($E)
 $k=$E.ValueKind
 if($k -eq [Text.Json.JsonValueKind]::Object){
  $d=[System.Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
  foreach($p in $E.EnumerateObject()){ if($d.Contains($p.Name)){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $d[$p.Name]=ConvertFrom-C2JsonElement $p.Value }
  return $d
 }
 if($k -eq [Text.Json.JsonValueKind]::Array){
  $l=[Collections.Generic.List[object]]::new()
  foreach($it in $E.EnumerateArray()){ [void]$l.Add((ConvertFrom-C2JsonElement $it)) }
  $a=$l.ToArray(); return ,$a
 }
 if($k -eq [Text.Json.JsonValueKind]::String){ return $E.GetString() }
 if($k -eq [Text.Json.JsonValueKind]::Number){
  $i=0L; if($E.TryGetInt64([ref]$i)){ if($i -ge 0){ return [uint64]$i } else { return [int64]$i } }
  $u=0UL; if($E.TryGetUInt64([ref]$u)){ return $u }
  $db=0.0; if($E.TryGetDouble([ref]$db)){ return $db }
  Throw-C2 'MANIFEST_AUTH_FAILED'
 }
 if($k -eq [Text.Json.JsonValueKind]::True -or $k -eq [Text.Json.JsonValueKind]::False){ return $E.GetBoolean() }
 if($k -eq [Text.Json.JsonValueKind]::Null){ return $null }
 Throw-C2 'MANIFEST_AUTH_FAILED'
}
function ConvertFrom-C2Json { param([string]$Json)
 $doc=$null
 try { $doc=[Text.Json.JsonDocument]::Parse($Json) } catch { Throw-C2 'MANIFEST_AUTH_FAILED' }
 try { return (ConvertFrom-C2JsonElement $doc.RootElement) } finally { $doc.Dispose() }
}
function ConvertFrom-C2Utf8Bytes([byte[]]$Bytes){ return [Text.UTF8Encoding]::new($false,$true).GetString($Bytes) }
function Read-C2JsonFileStrict { param([string]$Path,[long]$MaxBytes=1048576)
 try { $raw=[IO.File]::ReadAllBytes($Path) } catch { Throw-C2 'MANIFEST_AUTH_FAILED' }
 if($raw.Length -gt $MaxBytes){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 try { $txt=ConvertFrom-C2Utf8Bytes $raw } catch { Throw-C2 'MANIFEST_AUTH_FAILED' }
 return (ConvertFrom-C2Json $txt)
}
function Get-C2PathId { param([byte[]]$KeyPath,[string]$DomainId,[string]$RelativePath)
 if($script:C2Domains -cnotcontains $DomainId){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if(-not (Test-C2RelPath $RelativePath -AllowEmpty)){ Throw-C2 'DUPLICATE_ENTRY' }
 $f=[Collections.Generic.List[object]]::new()
 Add-C2F $f 'S' 'path-v1'; Add-C2F $f 'S' $DomainId; Add-C2F $f 'S' $RelativePath
 return ,(Get-C2Hmac $KeyPath (ConvertTo-C2Encode $f))
}
function Get-C2ContentTag { param([byte[]]$KeyContent,[string]$DomainId,[byte[]]$PathId,[uint64]$Length,[byte[]]$Sha256)
 $f=[Collections.Generic.List[object]]::new()
 Add-C2F $f 'S' 'content-v1'; Add-C2F $f 'S' $DomainId; Add-C2F $f 'X' $PathId; Add-C2F $f 'U' $Length; Add-C2F $f 'X' $Sha256
 return ,(Get-C2Hmac $KeyContent (ConvertTo-C2Encode $f))
}
function Get-C2FileIdTag { param([byte[]]$KeyPath,[string]$DomainId,[uint32]$Vol,[uint32]$IdxHi,[uint32]$IdxLo)
 $f=[Collections.Generic.List[object]]::new()
 Add-C2F $f 'S' 'file-identity-v1'; Add-C2F $f 'S' $DomainId; Add-C2F $f 'U' $Vol; Add-C2F $f 'U' $IdxHi; Add-C2F $f 'U' $IdxLo
 return ,(Get-C2Hmac $KeyPath (ConvertTo-C2Encode $f))
}
function Get-C2DirIdTag { param([byte[]]$KeyPath,[string]$DomainId,[uint32]$Vol,[uint32]$IdxHi,[uint32]$IdxLo)
 $f=[Collections.Generic.List[object]]::new()
 Add-C2F $f 'S' 'directory-identity-v1'; Add-C2F $f 'S' $DomainId; Add-C2F $f 'U' $Vol; Add-C2F $f 'U' $IdxHi; Add-C2F $f 'U' $IdxLo
 return ,(Get-C2Hmac $KeyPath (ConvertTo-C2Encode $f))
}
function Get-C2JunctionIdTag { param([byte[]]$KeyPath,[string]$DomainId,[byte[]]$PathId,[byte[]]$TargetPathId,[uint32]$Vol,[uint32]$IdxHi,[uint32]$IdxLo)
 $f=[Collections.Generic.List[object]]::new()
 Add-C2F $f 'S' 'junction-identity-v1'; Add-C2F $f 'S' $DomainId; Add-C2F $f 'X' $PathId; Add-C2F $f 'X' $TargetPathId; Add-C2F $f 'U' $Vol; Add-C2F $f 'U' $IdxHi; Add-C2F $f 'U' $IdxLo
 return ,(Get-C2Hmac $KeyPath (ConvertTo-C2Encode $f))
}
function Get-C2PolicyDigest { param([object]$Binding)
 $domObj=Get-C2ReqObject $Binding 'domains'; $f=[Collections.Generic.List[object]]::new()
 Add-C2F $f 'S' 'coverage-policy-v1'; Add-C2F $f 'S' (Get-C2ReqString $Binding 'contractVersion')
 foreach($domain in $script:C2Domains){
  $dc=Get-C2ReqObject $domObj $domain
  Add-C2F $f 'S' $domain; Add-C2F $f 'S' (Get-C2ReqString $dc 'relativeRoot')
  $ex=Get-C2ReqArray $dc 'exclusions'; $exs=[string[]]$ex; [Array]::Sort($exs,[StringComparer]::Ordinal)
  Add-C2F $f 'U' ([uint64]$exs.Length); foreach($x in $exs){ Add-C2F $f 'S' $x }
 }
 $j=Get-C2Req $Binding 'registeredJunction'
 if($null -eq $j){ Add-C2F $f 'S' ''; Add-C2F $f 'S' '' }
 else { $jo=Get-C2ReqObject $Binding 'registeredJunction'; Add-C2F $f 'S' (Get-C2ReqString $jo 'relativePath'); Add-C2F $f 'S' (Get-C2ReqString $jo 'targetRelativePath') }
 return Get-C2Sha256Hex (ConvertTo-C2Encode $f)
}
function Read-C2Binding { param([string]$FixtureRoot,[string]$BindingRelativePath)
 $fx=Assert-C2FixtureRoot $FixtureRoot
 if(-not (Test-C2RelPath $BindingRelativePath)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $bp=Resolve-C2UnderRoot $fx $BindingRelativePath
 Assert-C2UnderFixtureNoReparse $fx $bp
 if(-not [IO.File]::Exists($bp)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 try { $raw=[IO.File]::ReadAllBytes($bp) } catch { Throw-C2 'MANIFEST_AUTH_FAILED' }
 if($raw.Length -gt 1048576){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $bsha=Get-C2Sha256Hex $raw
 try { $txt=ConvertFrom-C2Utf8Bytes $raw } catch { Throw-C2 'MANIFEST_AUTH_FAILED' }
 $b=ConvertFrom-C2Json $txt
 if($b -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $b 'contractVersion') -cne $script:C2ContractVersion){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if(-not (Get-C2ReqBool $b 'synthetic')){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 foreach($n in 'taskId','executor'){ if(-not (Test-C2Token (Get-C2ReqString $b $n))){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 $domObj=Get-C2ReqObject $b 'domains'
 if($domObj.Count -ne 4){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $domMap=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
 $rootList=[Collections.Generic.List[object]]::new()
 foreach($domain in $script:C2Domains){
  if(-not $domObj.Contains($domain)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $dc=Get-C2ReqObject $domObj $domain
  if($dc.Count -ne 2 -or -not $dc.Contains('relativeRoot') -or -not $dc.Contains('exclusions')){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $rr=Get-C2ReqString $dc 'relativeRoot'
  if(-not (Test-C2RelPath $rr)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  $full=Resolve-C2UnderRoot $fx $rr
  Assert-C2UnderFixtureNoReparse $fx $full
  try { $at=[IO.File]::GetAttributes($full) } catch { Throw-C2 'ROOT_SCOPE_MISMATCH' }
  if(($at -band [IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'REPARSE_UNAPPROVED' }
  if(($at -band [IO.FileAttributes]::Directory) -eq 0){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  $ex=Get-C2ReqArray $dc 'exclusions'; $exList=[Collections.Generic.List[string]]::new(); $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
  foreach($x in $ex){ if($x -isnot [string]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $xs=[string]$x; if(-not (Test-C2RelPath $xs)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }; if(-not $seen.Add($xs)){ Throw-C2 'MANIFEST_AUTH_FAILED' }; [void]$exList.Add($xs) }
  $want=@(); if($domain -ceq 'candidate'){ $want=@('.git','generated-run') } elseif($domain -ceq 'main'){ $want=@('.git') }
  $got=[string[]]$exList.ToArray(); [Array]::Sort($got,[StringComparer]::Ordinal); $ws=[string[]]$want; [Array]::Sort($ws,[StringComparer]::Ordinal)
  if($got.Length -ne $ws.Length){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  for($ei=0;$ei -lt $ws.Length;$ei++){ if($got[$ei] -cne $ws[$ei]){ Throw-C2 'ROOT_SCOPE_MISMATCH' } }
  $cfg=[pscustomobject]@{Domain=$domain;RelativeRoot=$rr;FullRoot=$full;Exclusions=[string[]]$exList.ToArray()}
  $domMap.Add($domain,$cfg); [void]$rootList.Add($cfg)
 }
 for($i=0;$i -lt $rootList.Count;$i++){ for($j=$i+1;$j -lt $rootList.Count;$j++){ if((Test-C2PathInside $rootList[$i].FullRoot $rootList[$j].FullRoot) -or (Test-C2PathInside $rootList[$j].FullRoot $rootList[$i].FullRoot)){ Throw-C2 'ROOT_SCOPE_MISMATCH' } } }
 foreach($rn in 'custodyRelativePath','receiptsRelativePath'){ $r=Get-C2ReqString $b $rn; if(-not (Test-C2RelPath $r)){ Throw-C2 'ROOT_SCOPE_MISMATCH' } }
 $custRoot=Resolve-C2UnderRoot $fx (Get-C2ReqString $b 'custodyRelativePath')
 $recRoot=Resolve-C2UnderRoot $fx (Get-C2ReqString $b 'receiptsRelativePath')
 foreach($d in $custRoot,$recRoot){ Assert-C2UnderFixtureNoReparse $fx $d; try { $at=[IO.File]::GetAttributes($d) } catch { Throw-C2 'ROOT_SCOPE_MISMATCH' }; if(($at -band [IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'REPARSE_UNAPPROVED' }; if(($at -band [IO.FileAttributes]::Directory) -eq 0){ Throw-C2 'ROOT_SCOPE_MISMATCH' } }
 if((Test-C2PathInside $custRoot $recRoot) -or (Test-C2PathInside $recRoot $custRoot)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 foreach($cfg in $rootList){ foreach($d in $custRoot,$recRoot){ if((Test-C2PathInside $cfg.FullRoot $d) -or (Test-C2PathInside $d $cfg.FullRoot)){ Throw-C2 'ROOT_SCOPE_MISMATCH' } }; if((Test-C2PathInside $cfg.FullRoot $bp) -or (Test-C2PathInside $custRoot $bp) -or (Test-C2PathInside $recRoot $bp)){ Throw-C2 'ROOT_SCOPE_MISMATCH' } }
 $prRel=Get-C2ReqString $b 'programRelativePath'
 if(-not (Test-C2RelPath $prRel)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $prog=Resolve-C2UnderRoot $fx $prRel
 Assert-C2UnderFixtureNoReparse $fx $prog -FinalMayNotExist
 if(-not [IO.File]::Exists($prog)){ Throw-C2 'BASELINE_DRIFT' }
 if((Test-C2PathInside $custRoot $prog) -or (Test-C2PathInside $recRoot $prog)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $prSha=Get-C2ReqString $b 'programSha256'
 if($prSha -notmatch '^[0-9a-f]{64}$'){ Throw-C2 'BASELINE_DRIFT' }
 $jv=Get-C2Req $b 'registeredJunction'; $jx=$null
 if($null -ne $jv){
  $jo=Get-C2ReqObject $b 'registeredJunction'
  if($jo.Count -ne 2 -or -not $jo.Contains('relativePath') -or -not $jo.Contains('targetRelativePath')){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $jr=Get-C2ReqString $jo 'relativePath'; $tr=Get-C2ReqString $jo 'targetRelativePath'
  if(-not (Test-C2RelPath $jr) -or -not (Test-C2RelPath $tr)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  if($jr -cne 'alias-view' -or $tr -cne 'real/target'){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  if($jr -ceq $tr -or $tr.StartsWith($jr + '/',[StringComparison]::Ordinal) -or $jr.StartsWith($tr + '/',[StringComparison]::Ordinal)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  $mainCfg=$domMap['main']; $tFull=Resolve-C2UnderRoot $mainCfg.FullRoot $tr
  if(-not (Test-C2PathInside $mainCfg.FullRoot $tFull)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  $jx=[pscustomobject]@{RelativePath=$jr;TargetRelativePath=$tr;TargetFull=$tFull}
 }
 $tools=Get-C2ReqObject $b 'tools'
 if($tools.Count -lt 1){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 foreach($k in $tools.Keys){ $kn=[string]$k; if($kn -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' }; $hv=Get-C2ReqString $tools $kn; if($hv -notmatch '^[0-9a-f]{64}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 $pol=Get-C2PolicyDigest $b
 return [pscustomobject]@{FixtureRoot=$fx;BindingPath=$bp;Binding=$b;BindingSha256=$bsha;PolicySha256=$pol;Domains=$domMap;CustodyRoot=$custRoot;ReceiptsRoot=$recRoot;ProgramPath=$prog;ProgramSha256=$prSha;RegisteredJunction=$jx}
}
function Assert-C2ToolApproved { param($Context,[string]$Name,[string]$Hash)
 $tools=Get-C2ReqObject $Context.Binding 'tools'
 if(-not $tools.Contains($Name)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $tools $Name) -cne $Hash){ Throw-C2 'MANIFEST_AUTH_FAILED' }
}
function Assert-C2RunId([string]$RunId){ if(-not (Test-C2Token $RunId)){ Throw-C2 'RECOVERY_UNSAFE' } }
function Get-C2FileSha256Hex { param([string]$Path,[long]$MaxBytes=67108864)
 $fs=$null; $sha=[Security.Cryptography.SHA256]::Create()
 try { try { $fs=[IO.File]::Open($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read) } catch { Throw-C2 'MANIFEST_AUTH_FAILED' }; $h=$sha.ComputeHash($fs); return [Convert]::ToHexString($h).ToLowerInvariant() } finally { if($sha){$sha.Dispose()}; if($fs){$fs.Dispose()} }
}
function Protect-C2Key([byte[]]$Key){
 if($null -eq $Key -or $Key.Length -ne 32){ Throw-C2 'KEY_UNAVAILABLE' }
 try { $sec=ConvertTo-SecureString -String ([Convert]::ToBase64String($Key)) -AsPlainText -Force; try { $hex=ConvertFrom-SecureString -SecureString $sec } finally { $sec.Dispose() }; return $hex } catch { Throw-C2 'KEY_UNAVAILABLE' }
}
function Unprotect-C2Key([string]$Hex){
 try {
  $sec=ConvertTo-SecureString -String $Hex
  try { $ptr=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec); try { $b64=[Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) } } finally { $sec.Dispose() }
  $key=[Convert]::FromBase64String($b64)
  if($key.Length -ne 32){ [Array]::Clear($key,0,$key.Length); Throw-C2 'KEY_UNAVAILABLE' }
  return ,$key
 } catch { if($_.Exception.Data.Contains('C2Code')){ throw }; Throw-C2 'KEY_UNAVAILABLE' }
}
function Clear-C2KeyBytes([object]$KeyObj){
 if($null -eq $KeyObj){ return }
 foreach($n in 'KeyPath','KeyContent'){ $b=$KeyObj.$n; if($b -is [byte[]]){ [Array]::Clear($b,0,$b.Length) } }
}
function Write-C2NewFile { param([string]$Path,[string]$Text)
 if([IO.File]::Exists($Path) -or [IO.Directory]::Exists($Path)){ Throw-C2 'RECOVERY_UNSAFE' }
 $bytes=[Text.UTF8Encoding]::new($false).GetBytes($Text); $fs=$null
 try { try { $fs=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None) } catch { Throw-C2 'RECOVERY_UNSAFE' }; $fs.Write($bytes,0,$bytes.Length); $fs.Flush($true) } finally { if($fs){$fs.Dispose()} }
}
function Get-C2ReceiptRunDir { param($Context,[string]$RunId,[switch]$Create)
 Assert-C2RunId $RunId
 $dir=[IO.Path]::Combine($Context.ReceiptsRoot,$RunId)
 Assert-C2ContextPath $Context $dir -FinalMayNotExist
 if($Create){
  if([IO.File]::Exists($dir)){ Throw-C2 'RECOVERY_UNSAFE' }
  if(-not [IO.Directory]::Exists($dir)){ try { [void][IO.Directory]::CreateDirectory($dir) } catch { Throw-C2 'RECOVERY_UNSAFE' } }
 Assert-C2ContextPath $Context $dir
  try { $at=[IO.File]::GetAttributes($dir) } catch { Throw-C2 'RECOVERY_UNSAFE' }
  if(($at -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or ($at -band [IO.FileAttributes]::Directory) -eq 0){ Throw-C2 'RECOVERY_UNSAFE' }
 }
 return $dir
}
function Get-C2EventsDir { param($Context,[string]$RunId,[switch]$Create)
 $runDir=Get-C2ReceiptRunDir $Context $RunId -Create:$Create
 $ev=[IO.Path]::Combine($runDir,'events')
 Assert-C2ContextPath $Context $ev -FinalMayNotExist
 if($Create){
  if([IO.File]::Exists($ev)){ Throw-C2 'RECOVERY_UNSAFE' }
  if(-not [IO.Directory]::Exists($ev)){ try { [void][IO.Directory]::CreateDirectory($ev) } catch { Throw-C2 'RECOVERY_UNSAFE' } }
 Assert-C2ContextPath $Context $ev
  try { $at=[IO.File]::GetAttributes($ev) } catch { Throw-C2 'RECOVERY_UNSAFE' }
  if(($at -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or ($at -band [IO.FileAttributes]::Directory) -eq 0){ Throw-C2 'RECOVERY_UNSAFE' }
 }
 return $ev
}
function Add-C2AttemptEvent { param([string]$EventPath,[string]$EventName,[string]$RunId,[string]$Phase,[string]$AttemptId,[string]$Code='',[string]$Domain='')
 $o=[ordered]@{event=$EventName;timestampUtc=(Get-C2UtcString);runId=$RunId;phase=$Phase;attemptId=$AttemptId}
 if(-not [string]::IsNullOrEmpty($Code)){ $o['code']=$Code }; if(-not [string]::IsNullOrEmpty($Domain)){ $o['domain']=$Domain }
 $line=($o | ConvertTo-Json -Depth 4 -Compress) + "`n"
 $bytes=[Text.UTF8Encoding]::new($false).GetBytes($line); $fs=$null
 try { try { $fs=[IO.File]::Open($EventPath,[IO.FileMode]::Append,[IO.FileAccess]::Write,[IO.FileShare]::Read) } catch { Throw-C2 'RECOVERY_UNSAFE' }; $fs.Write($bytes,0,$bytes.Length); $fs.Flush($true) } finally { if($fs){$fs.Dispose()} }
}
function New-C2Attempt { param($Context,[string]$RunId,[string]$Phase,[string]$RequestedAttempt='')
 Assert-C2RunId $RunId
 if($script:C2Phases -cnotcontains $Phase){ Throw-C2 'RECOVERY_UNSAFE' }
 $runDir=Get-C2ReceiptRunDir $Context $RunId -Create
 $evDir=Get-C2EventsDir $Context $RunId -Create
 $term=[IO.Path]::Combine($evDir,($Phase + '.terminal'))
 if([IO.File]::Exists($term)){ Throw-C2 'RECOVERY_UNSAFE' }
 $task=Get-C2ReqString $Context.Binding 'taskId'
 $occ=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal); $max=0; $completed=$false; $poison=$false
 $evPat='^' + [regex]::Escape($Phase) + '-(a[0-9]{3,})\.events\.jsonl$'
 foreach($p in [IO.Directory]::GetFiles($evDir)){
  $fn=[IO.Path]::GetFileName($p); $m=[regex]::Match($fn,$evPat)
  if(-not $m.Success){ continue }
  $att=$m.Groups[1].Value; [void]$occ.Add($att); $n=[int]$att.Substring(1); if($n -gt $max){ $max=$n }
  try { $lines=[IO.File]::ReadAllLines($p,[Text.UTF8Encoding]::new($false,$true)) } catch { Throw-C2 'RECOVERY_UNSAFE' }
  foreach($ln in $lines){ if([string]::IsNullOrWhiteSpace($ln)){ continue }; $ev=ConvertFrom-C2Json $ln; $en=Get-C2ReqString $ev 'event'; if($en -ceq 'COMPLETED'){ $completed=$true }; if($en -ceq 'FAILED'){ $c=''; if($ev.Contains('code') -and $ev['code'] -is [string]){ $c=[string]$ev['code'] }; if($script:C2TerminalCodes -ccontains $c){ $poison=$true } } }
 }
 $resPat='^' + [regex]::Escape($task) + '-integrity-' + [regex]::Escape($RunId) + '-' + [regex]::Escape($Phase) + '-(a[0-9]{3,})\.json$'
 foreach($p in [IO.Directory]::GetFiles($runDir)){
  $fn=[IO.Path]::GetFileName($p); $m=[regex]::Match($fn,$resPat)
  if(-not $m.Success){ continue }
  $att=$m.Groups[1].Value; [void]$occ.Add($att); $n=[int]$att.Substring(1); if($n -gt $max){ $max=$n }
 }
 if($completed -or $poison){ Throw-C2 'RECOVERY_UNSAFE' }
 $nextNum=$max+1; $attempt='a' + $nextNum.ToString('000')
 if(-not [string]::IsNullOrEmpty($RequestedAttempt)){
  if($RequestedAttempt -notmatch '^a[0-9]{3,}$'){ Throw-C2 'RECOVERY_UNSAFE' }
  $rn=[int]$RequestedAttempt.Substring(1)
  if($occ.Contains($RequestedAttempt) -or $rn -ne $nextNum){ Throw-C2 'RECOVERY_UNSAFE' }
  $attempt=$RequestedAttempt
 }
 $evPath=[IO.Path]::Combine($evDir,($Phase + '-' + $attempt + '.events.jsonl'))
 try { $fs=[IO.File]::Open($evPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None); $fs.Dispose() } catch { Throw-C2 'RECOVERY_UNSAFE' }
 try { Add-C2AttemptEvent -EventPath $evPath -EventName 'STARTED' -RunId $RunId -Phase $Phase -AttemptId $attempt } catch { Throw-C2 'RECOVERY_UNSAFE' }
 $resPath=[IO.Path]::Combine($runDir,($task + '-integrity-' + $RunId + '-' + $Phase + '-' + $attempt + '.json'))
 return [pscustomobject]@{RunId=$RunId;Phase=$Phase;AttemptId=$attempt;EventsDir=$evDir;EventPath=$evPath;ResultPath=$resPath}
}
function Fail-C2Attempt { param($Attempt,[string]$Code,[string]$Domain='')
 if($null -eq $Attempt){ return }
 try { Add-C2AttemptEvent -EventPath $Attempt.EventPath -EventName 'FAILED' -RunId $Attempt.RunId -Phase $Attempt.Phase -AttemptId $Attempt.AttemptId -Code $Code -Domain $Domain } catch {}
 if($script:C2TerminalCodes -ccontains $Code){
  $term=[IO.Path]::Combine($Attempt.EventsDir,($Attempt.Phase + '.terminal'))
  if(-not [IO.File]::Exists($term)){ try { $j=[ordered]@{code=$Code;runId=$Attempt.RunId;phase=$Attempt.Phase}; Write-C2NewFile $term ($j | ConvertTo-Json -Compress) } catch {} }
 }
}
function Complete-C2Attempt { param($Attempt,[string]$Json)
 if([IO.File]::Exists($Attempt.ResultPath)){ Throw-C2 'RECOVERY_UNSAFE' }
 $bytes=[Text.UTF8Encoding]::new($false).GetBytes($Json); $fs=$null
 try { try { $fs=[IO.File]::Open($Attempt.ResultPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None) } catch { Throw-C2 'RECOVERY_UNSAFE' }; $fs.Write($bytes,0,$bytes.Length); $fs.Flush($true) } finally { if($fs){$fs.Dispose()} }
 Add-C2AttemptEvent -EventPath $Attempt.EventPath -EventName 'COMPLETED' -RunId $Attempt.RunId -Phase $Attempt.Phase -AttemptId $Attempt.AttemptId
}
function Get-C2KeyCustodyRecord { param($Context,[string]$RunId)
 Assert-C2RunId $RunId
 $dir=[IO.Path]::Combine($Context.CustodyRoot,$RunId)
 if(-not [IO.Directory]::Exists($dir)){ Throw-C2 'KEY_UNAVAILABLE' }
 Assert-C2ContextPath $Context $dir
 $rec=$null
 try { $rec=Read-C2JsonFileStrict ([IO.Path]::Combine($dir,'custody.json')) } catch { Throw-C2 'KEY_UNAVAILABLE' }
 if($rec -isnot [System.Collections.Specialized.OrderedDictionary] -or $rec.Count -ne 4 -or -not ($rec.Contains('keyGroupId') -and $rec.Contains('lifecycle') -and $rec.Contains('authorizedSubject') -and $rec.Contains('wrappers'))){ Throw-C2 'KEY_UNAVAILABLE' }
 $kg=Get-C2ReqString $rec 'keyGroupId'; if($kg -notmatch '^[0-9a-f]{32}$'){ Throw-C2 'KEY_UNAVAILABLE' }
 if((Get-C2ReqString $rec 'lifecycle') -cne 'active'){ Throw-C2 'KEY_UNAVAILABLE' }
 if((Get-C2ReqString $rec 'authorizedSubject') -cne (Get-C2ReqString $Context.Binding 'executor')){ Throw-C2 'KEY_UNAVAILABLE' }
 $w=Get-C2ReqArray $rec 'wrappers'; if($w.Length -ne 2){ Throw-C2 'KEY_UNAVAILABLE' }
 $wm=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
 foreach($e in $w){ if($e -isnot [System.Collections.Specialized.OrderedDictionary] -or $e.Count -ne 2){ Throw-C2 'KEY_UNAVAILABLE' }; $n=Get-C2ReqString $e 'name'; $h=Get-C2ReqString $e 'sha256'; if($n -cne 'path-key.dpapi' -and $n -cne 'content-key.dpapi'){ Throw-C2 'KEY_UNAVAILABLE' }; if($wm.ContainsKey($n)){ Throw-C2 'KEY_UNAVAILABLE' }; $wm.Add($n,$h) }
 if(-not ($wm.ContainsKey('path-key.dpapi') -and $wm.ContainsKey('content-key.dpapi'))){ Throw-C2 'KEY_UNAVAILABLE' }
 $texts=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
 foreach($n in 'path-key.dpapi','content-key.dpapi'){
  $p=[IO.Path]::Combine($dir,$n); Assert-C2ContextPath $Context $p
  if(-not [IO.File]::Exists($p)){ Throw-C2 'KEY_UNAVAILABLE' }
  try { $raw=[IO.File]::ReadAllBytes($p) } catch { Throw-C2 'KEY_UNAVAILABLE' }
  if($raw.Length -gt 65536){ Throw-C2 'KEY_UNAVAILABLE' }
  if((Get-C2Sha256Hex $raw) -cne $wm[$n]){ Throw-C2 'KEY_UNAVAILABLE' }
  try { $texts.Add($n,(ConvertFrom-C2Utf8Bytes $raw)) } catch { Throw-C2 'KEY_UNAVAILABLE' }
 }
 return [pscustomobject]@{RunId=$RunId;Dir=$dir;KeyGroupId=$kg;KeyPathText=$texts['path-key.dpapi'];KeyContentText=$texts['content-key.dpapi']}
}
function Read-C2KeyCustody { param($Context,[string]$RunId)
 $r=Get-C2KeyCustodyRecord $Context $RunId; $kp=$null; $kc=$null
 try { $kp=Unprotect-C2Key $r.KeyPathText; $kc=Unprotect-C2Key $r.KeyContentText } catch { if($null -ne $kp){ [Array]::Clear($kp,0,$kp.Length) }; if($null -ne $kc){ [Array]::Clear($kc,0,$kc.Length) }; Throw-C2 'KEY_UNAVAILABLE' }
 return [pscustomobject]@{RunId=$RunId;KeyGroupId=$r.KeyGroupId;KeyPath=$kp;KeyContent=$kc}
}
function New-C2KeyCustody { param($Context,[string]$RunId)
 Assert-C2RunId $RunId
 $dir=[IO.Path]::Combine($Context.CustodyRoot,$RunId)
 if([IO.Directory]::Exists($dir) -or [IO.File]::Exists($dir)){ Throw-C2 'RECOVERY_UNSAFE' }
 Assert-C2ContextPath $Context $dir -FinalMayNotExist
 try { [void][IO.Directory]::CreateDirectory($dir) } catch { Throw-C2 'KEY_UNAVAILABLE' }
 Assert-C2ContextPath $Context $dir
 $kp=New-Object byte[] 32; $kc=New-Object byte[] 32; $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 try {
  $rng.GetBytes($kp); $rng.GetBytes($kc)
  $ph=Protect-C2Key $kp; $ch=Protect-C2Key $kc
  $pRaw=[Text.UTF8Encoding]::new($false).GetBytes($ph); $cRaw=[Text.UTF8Encoding]::new($false).GetBytes($ch)
  $pPath=[IO.Path]::Combine($dir,'path-key.dpapi'); $cPath=[IO.Path]::Combine($dir,'content-key.dpapi')
  Write-C2NewFile $pPath $ph; Write-C2NewFile $cPath $ch
  $kg=Get-C2RandomHex 16
  $rec=[ordered]@{keyGroupId=$kg;lifecycle='active';authorizedSubject=(Get-C2ReqString $Context.Binding 'executor');wrappers=@([ordered]@{name='path-key.dpapi';sha256=(Get-C2Sha256Hex $pRaw)},[ordered]@{name='content-key.dpapi';sha256=(Get-C2Sha256Hex $cRaw)})}
  Write-C2NewFile ([IO.Path]::Combine($dir,'custody.json')) ($rec | ConvertTo-Json -Depth 5 -Compress)
 } catch { if($_.Exception.Data.Contains('C2Code')){ throw }; Throw-C2 'KEY_UNAVAILABLE' } finally { $rng.Dispose(); [Array]::Clear($kp,0,$kp.Length); [Array]::Clear($kc,0,$kc.Length) }
}
function Remove-C2KeyCustody { param($Context,[string]$RunId,[switch]$Approved)
 if(-not $Approved){ Throw-C2 'RECOVERY_UNSAFE' }
 $r=Get-C2KeyCustodyRecord $Context $RunId; $dir=$r.Dir
 if(-not [string]::Equals([IO.Path]::GetDirectoryName($dir),$Context.CustodyRoot,[StringComparison]::OrdinalIgnoreCase)){ Throw-C2 'RECOVERY_UNSAFE' }
 $runDir=Get-C2ReceiptRunDir $Context $RunId -Create
 $task=Get-C2ReqString $Context.Binding 'taskId'
 $receipt=[IO.Path]::Combine($runDir,($task + '-integrity-' + $RunId + '-custody-destroy.json'))
 if([IO.File]::Exists($receipt)){ Throw-C2 'RECOVERY_UNSAFE' }
 try { $entries=@([IO.DirectoryInfo]::new($dir).EnumerateFileSystemInfos()) } catch { Throw-C2 'RECOVERY_UNSAFE' }
 foreach($e in $entries){ if(($e.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){ Throw-C2 'RECOVERY_UNSAFE' }; if($e -is [IO.DirectoryInfo]){ Throw-C2 'RECOVERY_UNSAFE' } }
 try { [IO.Directory]::Delete($dir,$true) } catch { Throw-C2 'RECOVERY_UNSAFE' }
 $out=[ordered]@{format='c2-custody-destroy-v1';runId=$RunId;keyGroupId=$r.KeyGroupId;status='destroyed';timestampUtc=(Get-C2UtcString)}
 Write-C2NewFile $receipt ($out | ConvertTo-Json -Compress)
}
function Get-C2DomainMac { param([byte[]]$KeyContent,[object]$Domain)
 $did=Get-C2ReqString $Domain 'domainId'; if($script:C2Domains -cnotcontains $did){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $st=Get-C2ReqObject $Domain 'stats'; if($st.Count -ne $script:C2StatNames.Length){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $f=[Collections.Generic.List[object]]::new(); Add-C2F $f 'S' 'domain-records-v1'; Add-C2F $f 'S' $did
 foreach($n in $script:C2StatNames){ Add-C2F $f 'U' (Get-C2ReqUInt $st $n) }
 $files=Get-C2ReqArray $Domain 'files'; Add-C2F $f 'U' ([uint64]$files.Length)
 foreach($r in $files){
  if($r -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'pathId') 32); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'contentTag') 32)
  Add-C2F $f 'U' (Get-C2ReqUInt $r 'length'); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'idTag') 32); Add-C2F $f 'U' (Get-C2ReqUInt $r 'linkCount')
 }
 $dirs=Get-C2ReqArray $Domain 'directories'; Add-C2F $f 'U' ([uint64]$dirs.Length)
 foreach($r in $dirs){ if($r -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'pathId') 32); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'idTag') 32); Add-C2F $f 'U' (Get-C2ReqUInt $r 'empty') }
 $js=Get-C2ReqArray $Domain 'junctions'; Add-C2F $f 'U' ([uint64]$js.Length)
 foreach($r in $js){ if($r -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'pathId') 32); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'targetPathId') 32); Add-C2F $f 'S' (Get-C2ReqString $r 'reparseType'); Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $r 'idTag') 32) }
 $mac=Get-C2Hmac $KeyContent (ConvertTo-C2Encode $f); return [Convert]::ToBase64String($mac)
}
function Get-C2PayloadDigest { param([object]$Payload)
 $f=[Collections.Generic.List[object]]::new()
 Add-C2F $f 'S' 'integrity-payload-v1'; Add-C2F $f 'S' (Get-C2ReqString $Payload 'format'); Add-C2F $f 'S' (Get-C2ReqString $Payload 'contractVersion'); Add-C2F $f 'S' (Get-C2ReqString $Payload 'runId'); Add-C2F $f 'S' (Get-C2ReqString $Payload 'keyGroupId'); Add-C2F $f 'S' (Get-C2ReqString $Payload 'bindingSha256'); Add-C2F $f 'S' (Get-C2ReqString $Payload 'coveragePolicySha256'); Add-C2F $f 'S' (Get-C2ReqString $Payload 'programSha256')
 $doms=Get-C2ReqArray $Payload 'domains'; if($doms.Length -ne 4){ Throw-C2 'MANIFEST_AUTH_FAILED' }; Add-C2F $f 'U' ([uint64]4)
 for($i=0;$i -lt 4;$i++){
  $d=$doms[$i]; if($d -isnot [System.Collections.Specialized.OrderedDictionary]){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $did=Get-C2ReqString $d 'domainId'; if($did -cne $script:C2Domains[$i]){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  Add-C2F $f 'S' $did; Add-C2F $f 'X' (ConvertFrom-C2Base64 (Get-C2ReqString $d 'recordsMac') 32)
  $st=Get-C2ReqObject $d 'stats'; if($st.Count -ne $script:C2StatNames.Length){ Throw-C2 'MANIFEST_AUTH_FAILED' }; foreach($n in $script:C2StatNames){ Add-C2F $f 'U' (Get-C2ReqUInt $st $n) }
 }
 $h=[Security.Cryptography.SHA256]::HashData((ConvertTo-C2Encode $f)); return [Convert]::ToHexString($h).ToLowerInvariant()
}
function Get-C2EnvelopeMac { param([byte[]]$KeyContent,[object]$Envelope)
 $f=[Collections.Generic.List[object]]::new()
 Add-C2F $f 'S' 'audit-envelope-v1'; Add-C2F $f 'S' (Get-C2ReqString $Envelope 'format'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'contractVersion'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'runId'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'phase'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'attemptId'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'executor'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'timestampUtc'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'toolVersion'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'keyGroupId'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'bindingSha256'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'coveragePolicySha256'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'programSha256'); Add-C2F $f 'S' (Get-C2ReqString $Envelope 'payloadSha256')
 $th=Get-C2ReqObject $Envelope 'toolHashes'; $names=[string[]]@($th.Keys); [Array]::Sort($names,[StringComparer]::Ordinal); Add-C2F $f 'U' ([uint64]$names.Length)
 foreach($n in $names){ Add-C2F $f 'S' $n; Add-C2F $f 'S' (Get-C2ReqString $th $n) }
 $mac=Get-C2Hmac $KeyContent (ConvertTo-C2Encode $f); return [Convert]::ToBase64String($mac)
}
function Write-C2Error { param([string]$Code,[string]$Domain='',[string]$Phase='',[string]$RunId='',[string]$AttemptId='',[object]$Stats=$null)
 $sr='redacted'; if($RunId -match '^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$' -and $RunId -notmatch '\.\.'){ $sr=$RunId }
 $sa=''; if($AttemptId -match '^a[0-9]{3,}$'){ $sa=$AttemptId }
 $o=[ordered]@{status='failed';code=$Code;domain=$Domain;phase=$Phase;runId=$sr;attemptId=$sa}
 if($null -ne $Stats){ $o['stats']=$Stats }
 [Console]::Error.WriteLine(($o | ConvertTo-Json -Depth 4 -Compress))
}
function Test-C2RealContext { param($Context)
 if($null -eq $Context){ return $false }
 if($Context.PSObject.Properties.Name -contains 'Mode' -and [string]$Context.Mode -ceq 'real'){ return $true }
 return $false
}
function Assert-C2ContextPath { param($Context,[string]$Path,[switch]$FinalMayNotExist)
 if(-not (Test-C2RealContext $Context)){ Assert-C2UnderFixtureNoReparse $Context.FixtureRoot $Path -FinalMayNotExist:$FinalMayNotExist; return }
 $full=[IO.Path]::GetFullPath($Path).TrimEnd('\','/')
 foreach($dn in $script:C2Domains){
  if([string]::Equals($full,$Context.Domains[$dn].FullRoot,[StringComparison]::OrdinalIgnoreCase)){
   Assert-C2NoReparseAncestors $full
   $st=[C2Native]::Stat($full); if($null -eq $st){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
   $at=[uint32]$st[0]; if((($at -band [uint32][IO.FileAttributes]::Directory) -eq 0) -or (($at -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
   $id=$Context.RootIdentities[$dn]; if(([uint32]$st[1] -ne [uint32]$id.Vol) -or ([uint32]$st[2] -ne [uint32]$id.IdxHi) -or ([uint32]$st[3] -ne [uint32]$id.IdxLo)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
   return
  }
 }
 $base=$null; $bid=$null
 if(Test-C2PathInside $Context.CustodyRoot $full){ $base=$Context.CustodyRoot; $bid=$Context.CustodyRootIdentity } elseif(Test-C2PathInside $Context.ReceiptsRoot $full){ $base=$Context.ReceiptsRoot; $bid=$Context.ReceiptsRootIdentity } else { Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $bs=[C2Native]::Stat($base); if($null -eq $bs){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if(([uint32]$bs[1] -ne [uint32]$bid.Vol) -or ([uint32]$bs[2] -ne [uint32]$bid.IdxHi) -or ([uint32]$bs[3] -ne [uint32]$bid.IdxLo)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 Assert-C2UnderFixtureNoReparse $base $full -FinalMayNotExist:$FinalMayNotExist
}
function Get-C2RealPathInfo { param($Obj)
 if($Obj -isnot [System.Collections.Specialized.OrderedDictionary] -or $Obj.Count -ne 4 -or -not ($Obj.Contains('path') -and $Obj.Contains('volumeSerial') -and $Obj.Contains('fileIndexHigh') -and $Obj.Contains('fileIndexLow'))){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $p=Get-C2ReqString $Obj 'path'
 if([string]::IsNullOrEmpty($p) -or -not [IO.Path]::IsPathFullyQualified($p) -or $p.StartsWith('\\') -or $p.StartsWith('//') -or $p -notmatch '^[A-Za-z]:[\\/]'){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 try { $full=[IO.Path]::GetFullPath($p).TrimEnd('\','/') } catch { Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if($full.Length -le 3){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $v=Get-C2ReqUInt $Obj 'volumeSerial'; $ih=Get-C2ReqUInt $Obj 'fileIndexHigh'; $il=Get-C2ReqUInt $Obj 'fileIndexLow'
 if($v -gt 4294967295 -or $ih -gt 4294967295 -or $il -gt 4294967295){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 return [pscustomobject]@{Path=$full;Vol=[uint32]$v;IdxHi=[uint32]$ih;IdxLo=[uint32]$il}
}
function Get-C2RealFileHash { param([string]$FullPath)
 $pre=[C2Native]::Stat($FullPath); if($null -eq $pre){ Throw-C2 'BASELINE_DRIFT' }
 if((([uint32]$pre[0] -band [uint32][IO.FileAttributes]::Directory) -ne 0) -or (([uint32]$pre[0] -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0) -or ([uint32]$pre[4] -lt 1)){ Throw-C2 'BASELINE_DRIFT' }
 $preSig=('{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}' -f $pre[0],$pre[1],$pre[2],$pre[3],$pre[4],$pre[5],$pre[6],$pre[7],$pre[8])
 $len0=([uint64]$pre[5] * 4294967296) + [uint64]$pre[6]
 $fs=$null; $sha=[Security.Cryptography.SHA256]::Create(); $hash=$null
 try {
  try { $fs=[IO.File]::Open($FullPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)) } catch { Throw-C2 'BASELINE_DRIFT' }
  if([uint64]$fs.Length -ne $len0){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  try { $hash=$sha.ComputeHash($fs) } catch { Throw-C2 'BASELINE_DRIFT' }
  if([uint64]$fs.Position -ne $len0 -or [uint64]$fs.Length -ne $len0){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  $fs.Dispose(); $fs=$null
  $post=[C2Native]::Stat($FullPath); if($null -eq $post){ Throw-C2 'BASELINE_DRIFT' }
  $postSig=('{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}' -f $post[0],$post[1],$post[2],$post[3],$post[4],$post[5],$post[6],$post[7],$post[8])
  if($preSig -cne $postSig){ Throw-C2 'FILE_CHANGED_DURING_SCAN' }
  return [Convert]::ToHexString($hash).ToLowerInvariant()
 } finally { if($sha){$sha.Dispose()}; if($fs){$fs.Dispose()}; if($null -ne $hash){ [Array]::Clear($hash,0,$hash.Length) } }
}
function Read-C2RealApproval { param([string]$ApprovalFile,[string]$ApprovalSha256,[string]$ToolDir)
 if([string]::IsNullOrEmpty($ApprovalFile) -or [string]::IsNullOrEmpty($ApprovalSha256) -or [string]::IsNullOrEmpty($ToolDir)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if($ApprovalSha256 -notmatch '^[0-9a-f]{64}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if([string]::IsNullOrEmpty($ApprovalFile) -or -not [IO.Path]::IsPathFullyQualified($ApprovalFile) -or $ApprovalFile.StartsWith('\\') -or $ApprovalFile.StartsWith('//') -or $ApprovalFile -notmatch '^[A-Za-z]:[\\/]'){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 try { $ap=[IO.Path]::GetFullPath($ApprovalFile).TrimEnd('\','/') } catch { Throw-C2 'ROOT_SCOPE_MISMATCH' }
 Assert-C2NoReparseAncestors $ap
 if(-not [IO.File]::Exists($ap)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 try { $raw=[IO.File]::ReadAllBytes($ap) } catch { Throw-C2 'MANIFEST_AUTH_FAILED' }
 if($raw.Length -gt 1048576){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $sha=Get-C2Sha256Hex $raw; if($sha -cne $ApprovalSha256){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 try { $txt=ConvertFrom-C2Utf8Bytes $raw } catch { Throw-C2 'MANIFEST_AUTH_FAILED' }
 $a=ConvertFrom-C2Json $txt
 if($a -isnot [System.Collections.Specialized.OrderedDictionary] -or $a.Count -ne 13){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 foreach($k in @('format','contractVersion','taskId','runId','executor','frozenBaseline','tools','roots','custodyRoot','receiptsRoot','registeredJunction','programRelativePath','programSha256')){ if(-not $a.Contains($k)){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 if((Get-C2ReqString $a 'format') -cne 'c2-real-approval-v1' -or (Get-C2ReqString $a 'contractVersion') -cne $script:C2ContractVersion){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 foreach($n in @('taskId','runId','executor')){ if(-not (Test-C2Token (Get-C2ReqString $a $n))){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 $fb=Get-C2ReqObject $a 'frozenBaseline'; if($fb.Count -ne 2 -or -not ($fb.Contains('commit') -and $fb.Contains('tree'))){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 foreach($fn in @('commit','tree')){ $fv=Get-C2ReqString $fb $fn; if($fv -notmatch '^[0-9a-f]{7,64}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' } }
 $tools=Get-C2ReqObject $a 'tools'; if($tools.Count -ne 5){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 foreach($tn in @('custody.ps1','scan.ps1','verify.ps1','compare.ps1','tests/run.ps1')){
  if(-not $tools.Contains($tn)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $th=Get-C2ReqString $tools $tn; if($th -notmatch '^[0-9a-f]{64}$'){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  $tp=if($tn -ceq 'tests/run.ps1'){ [IO.Path]::Combine($ToolDir,'tests','run.ps1') } else { [IO.Path]::Combine($ToolDir,$tn) }
  if(-not [IO.File]::Exists($tp)){ Throw-C2 'MANIFEST_AUTH_FAILED' }
  if((Get-C2FileSha256Hex $tp) -cne $th){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 }
 $roots=Get-C2ReqObject $a 'roots'; if($roots.Count -ne 4 -or -not ($roots.Contains('candidate') -and $roots.Contains('main') -and $roots.Contains('backup') -and $roots.Contains('private_baseline'))){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 foreach($dn in $script:C2Domains){ [void](Get-C2RealPathInfo (Get-C2ReqObject $roots $dn)) }
 [void](Get-C2RealPathInfo (Get-C2ReqObject $a 'custodyRoot'))
 [void](Get-C2RealPathInfo (Get-C2ReqObject $a 'receiptsRoot'))
 $j=Get-C2ReqObject $a 'registeredJunction'; if($j.Count -ne 2 -or -not ($j.Contains('relativePath') -and $j.Contains('targetRelativePath'))){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $jr=Get-C2ReqString $j 'relativePath'; $jt=Get-C2ReqString $j 'targetRelativePath'
 if(-not (Test-C2RelPath $jr) -or -not (Test-C2RelPath $jt)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if($jr -ceq $jt -or $jt.StartsWith($jr + '/',[StringComparison]::Ordinal) -or $jr.StartsWith($jt + '/',[StringComparison]::Ordinal)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if((-not [string]::Equals($jr,'dev/out/phase2-20261209-164746/phase1-warning-probe/assets',[StringComparison]::Ordinal)) -or (-not [string]::Equals($jt,'assets',[StringComparison]::Ordinal))){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 if((Get-C2ReqString $a 'programRelativePath') -cne 'WARNerd.exe'){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 if((Get-C2ReqString $a 'programSha256') -notmatch '^[0-9a-f]{64}$'){ Throw-C2 'BASELINE_DRIFT' }
 return [pscustomobject]@{Approval=$a;ApprovalFile=$ap;ApprovalSha256=$sha;Tools=$tools}
}
function Resolve-C2RealContext { param([string]$ApprovalFile,[string]$ApprovalSha256,[string]$ToolDir,[string]$RunId)
 $ra=Read-C2RealApproval -ApprovalFile $ApprovalFile -ApprovalSha256 $ApprovalSha256 -ToolDir $ToolDir
 $a=$ra.Approval
 if((Get-C2ReqString $a 'runId') -cne $RunId){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $domMap=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
 $rootIds=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
 $allPaths=[Collections.Generic.List[object]]::new(); $allIdKeys=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
 $roots=Get-C2ReqObject $a 'roots'
 foreach($dn in $script:C2Domains){
  $ri=Get-C2RealPathInfo (Get-C2ReqObject $roots $dn); $full=$ri.Path
  Assert-C2NoReparseAncestors $full
  $st=[C2Native]::Stat($full); if($null -eq $st){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  $at=[uint32]$st[0]; if((($at -band [uint32][IO.FileAttributes]::Directory) -eq 0) -or (($at -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  if(([uint32]$st[1] -ne [uint32]$ri.Vol) -or ([uint32]$st[2] -ne [uint32]$ri.IdxHi) -or ([uint32]$st[3] -ne [uint32]$ri.IdxLo)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  if(-not $allIdKeys.Add(('{0}:{1}:{2}' -f [uint32]$st[1],[uint32]$st[2],[uint32]$st[3]))){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  [void]$allPaths.Add([pscustomobject]@{Name=$dn;Path=$full})
  $ex=@(); if($dn -ceq 'candidate'){ $ex=@('.git','dev/out/runs') } elseif($dn -ceq 'main'){ $ex=@('.git') }
  $domMap.Add($dn,[pscustomobject]@{Domain=$dn;FullRoot=$full;Exclusions=[string[]]$ex}); $rootIds.Add($dn,[pscustomobject]@{Vol=$ri.Vol;IdxHi=$ri.IdxHi;IdxLo=$ri.IdxLo})
 }
 $ci=Get-C2RealPathInfo (Get-C2ReqObject $a 'custodyRoot'); $rici=Get-C2RealPathInfo (Get-C2ReqObject $a 'receiptsRoot')
 foreach($pair in @(@('custody',$ci),@('receipts',$rici))){
  $nm=$pair[0]; $it=$pair[1]; $full=$it.Path
  Assert-C2NoReparseAncestors $full
  $st=[C2Native]::Stat($full); if($null -eq $st){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  $at=[uint32]$st[0]; if((($at -band [uint32][IO.FileAttributes]::Directory) -eq 0) -or (($at -band [uint32][IO.FileAttributes]::ReparsePoint) -ne 0)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  if(([uint32]$st[1] -ne [uint32]$it.Vol) -or ([uint32]$st[2] -ne [uint32]$it.IdxHi) -or ([uint32]$st[3] -ne [uint32]$it.IdxLo)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  if(-not $allIdKeys.Add(('{0}:{1}:{2}' -f [uint32]$st[1],[uint32]$st[2],[uint32]$st[3]))){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  [void]$allPaths.Add([pscustomobject]@{Name=$nm;Path=$full})
 }
 for($i=0;$i -lt $allPaths.Count;$i++){ for($j=$i+1;$j -lt $allPaths.Count;$j++){ if((Test-C2PathInside $allPaths[$i].Path $allPaths[$j].Path) -or (Test-C2PathInside $allPaths[$j].Path $allPaths[$i].Path)){ Throw-C2 'ROOT_SCOPE_MISMATCH' } } }
 foreach($ap in $allPaths){ if(Test-C2PathInside $ap.Path $ra.ApprovalFile){ Throw-C2 'ROOT_SCOPE_MISMATCH' } }
 $mainRoot=$domMap['main'].FullRoot
 $j=Get-C2ReqObject $a 'registeredJunction'; $jr=Get-C2ReqString $j 'relativePath'; $jt=Get-C2ReqString $j 'targetRelativePath'
 $tFull=Resolve-C2UnderRoot $mainRoot $jt; if(-not (Test-C2PathInside $mainRoot $tFull)){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $jx=[pscustomobject]@{RelativePath=$jr;TargetRelativePath=$jt;TargetFull=$tFull}
 $progRel=Get-C2ReqString $a 'programRelativePath'; if($progRel -cne 'WARNerd.exe'){ Throw-C2 'MANIFEST_AUTH_FAILED' }
 $prog=Resolve-C2UnderRoot $mainRoot $progRel
 Assert-C2UnderFixtureNoReparse $mainRoot $prog -FinalMayNotExist
 if(-not [IO.File]::Exists($prog)){ Throw-C2 'BASELINE_DRIFT' }
 $progSha=Get-C2ReqString $a 'programSha256'; if((Get-C2RealFileHash $prog) -cne $progSha){ Throw-C2 'BASELINE_DRIFT' }
 $pf=[Collections.Generic.List[object]]::new(); Add-C2F $pf 'S' 'real-coverage-policy-v1'; Add-C2F $pf 'S' $script:C2ContractVersion
 $fb=Get-C2ReqObject $a 'frozenBaseline'; Add-C2F $pf 'S' (Get-C2ReqString $fb 'commit'); Add-C2F $pf 'S' (Get-C2ReqString $fb 'tree')
 foreach($dn in $script:C2Domains){ $cfg=$domMap[$dn]; Add-C2F $pf 'S' $dn; Add-C2F $pf 'S' $cfg.FullRoot; $exs=[string[]]$cfg.Exclusions; [Array]::Sort($exs,[StringComparer]::Ordinal); Add-C2F $pf 'U' ([uint64]$exs.Length); foreach($ex in $exs){ Add-C2F $pf 'S' $ex } }
 Add-C2F $pf 'S' $jr; Add-C2F $pf 'S' $jt; Add-C2F $pf 'S' $progRel; Add-C2F $pf 'S' $progSha
 $policySha=Get-C2Sha256Hex (ConvertTo-C2Encode $pf)
 $bindingObj=[ordered]@{contractVersion=$script:C2ContractVersion;taskId=(Get-C2ReqString $a 'taskId');executor=(Get-C2ReqString $a 'executor');programSha256=$progSha;tools=$ra.Tools}
 return [pscustomobject]@{Mode='real';RunId=$RunId;Approval=$a;ApprovalFile=$ra.ApprovalFile;ApprovalSha256=$ra.ApprovalSha256;Binding=$bindingObj;BindingSha256=$ra.ApprovalSha256;PolicySha256=$policySha;Domains=$domMap;RegisteredJunction=$jx;CustodyRoot=$ci.Path;ReceiptsRoot=$rici.Path;ProgramPath=$prog;ProgramSha256=$progSha;ToolHashes=$ra.Tools;RootIdentities=$rootIds;CustodyRootIdentity=[pscustomobject]@{Vol=$ci.Vol;IdxHi=$ci.IdxHi;IdxLo=$ci.IdxLo};ReceiptsRootIdentity=[pscustomobject]@{Vol=$rici.Vol;IdxHi=$rici.IdxHi;IdxLo=$rici.IdxLo};FrozenBaseline=$fb}
}
function Invoke-C2CustodyCli { param([object[]]$Arguments)
 $opt=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal); $i=0
 while($i -lt $Arguments.Count){
  $a=[string]$Arguments[$i]
  if($a.StartsWith('-')){ $n=$a.Substring(1); if($n -ceq 'ApproveDestroy' -or $n -ceq 'Real'){ $opt[$n]=$true; $i++ } else { if($i+1 -ge $Arguments.Count){ Throw-C2 'ROOT_SCOPE_MISMATCH' }; $opt[$n]=[string]$Arguments[$i+1]; $i+=2 } } else { Throw-C2 'ROOT_SCOPE_MISMATCH' }
 }
 $isReal=$opt.ContainsKey('Real') -and $opt['Real']
 if($isReal){
  foreach($req in @('ApprovalFile','ApprovalSha256','Action','RunId')){ if(-not $opt.ContainsKey($req)){ Throw-C2 'ROOT_SCOPE_MISMATCH' } }
  if($opt.ContainsKey('FixtureRoot') -or $opt.ContainsKey('BindingRelativePath')){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
  $toolDir=[IO.Path]::GetDirectoryName($PSCommandPath)
  $ctx=Resolve-C2RealContext -ApprovalFile $opt['ApprovalFile'] -ApprovalSha256 $opt['ApprovalSha256'] -ToolDir $toolDir -RunId $opt['RunId']
  $act=$opt['Action']
  if($act -ceq 'init'){ New-C2KeyCustody $ctx $opt['RunId'] }
  elseif($act -ceq 'status'){ [void](Get-C2KeyCustodyRecord $ctx $opt['RunId']) }
  elseif($act -ceq 'destroy'){ Throw-C2 'RECOVERY_UNSAFE' }
  else { Throw-C2 'ROOT_SCOPE_MISMATCH' }
  return
 }
 foreach($req in @('FixtureRoot','BindingRelativePath','Action','RunId')){ if(-not $opt.ContainsKey($req)){ Throw-C2 'ROOT_SCOPE_MISMATCH' } }
 if($opt.ContainsKey('ApprovalFile') -or $opt.ContainsKey('ApprovalSha256')){ Throw-C2 'ROOT_SCOPE_MISMATCH' }
 $ctx=Read-C2Binding $opt['FixtureRoot'] $opt['BindingRelativePath']
 $ch=Get-C2FileSha256Hex $PSCommandPath
 Assert-C2ToolApproved $ctx 'custody.ps1' $ch
 $act=$opt['Action']
 if($act -ceq 'init'){ New-C2KeyCustody $ctx $opt['RunId'] }
 elseif($act -ceq 'status'){ [void](Get-C2KeyCustodyRecord $ctx $opt['RunId']) }
 elseif($act -ceq 'destroy'){ $ap=$opt.ContainsKey('ApproveDestroy') -and $opt['ApproveDestroy']; Remove-C2KeyCustody $ctx $opt['RunId'] -Approved:$ap }
 else { Throw-C2 'ROOT_SCOPE_MISMATCH' }
}
$c2lib=Get-Variable -Name C2LibMode -ValueOnly -ErrorAction SilentlyContinue
if(($null -eq $c2lib -or $c2lib -ne $true) -and $MyInvocation.InvocationName -ne '.'){
 try { Invoke-C2CustodyCli -Arguments $args; exit 0 } catch {
  $code='ROOT_SCOPE_MISMATCH'; if($_.Exception.Data.Contains('C2Code')){ $code=[string]$_.Exception.Data['C2Code'] }
  Write-C2Error -Code $code -Stats ([ordered]@{}); exit 1
 }
}
