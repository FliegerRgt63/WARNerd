param([Parameter(Mandatory)][string]$Directory)
# Only report the instruction's module and offset. Do not copy process memory or full paths.
$ErrorActionPreference='Stop'
function Read-DumpUInt32([int]$index){[BitConverter]::ToUInt32($bytes,$index)}
foreach($file in Get-ChildItem -LiteralPath "$Directory/cache/webview2" -File -Filter '*.dmp' -Recurse){
    $bytes=[IO.File]::ReadAllBytes($file.FullName)
    if((Read-DumpUInt32 0) -ne 0x504d444d){throw 'Not a minidump'}
    $stream=Read-DumpUInt32 12
    $modules=$exception=0
    for($i=0;$i -lt (Read-DumpUInt32 8);$i++){
        switch(Read-DumpUInt32 $stream){
            4 {$modules=Read-DumpUInt32 ($stream+8)}
            6 {$exception=Read-DumpUInt32 ($stream+8)}
        }
        $stream+=12
    }
    if(!$exception -or !$modules){continue}
    $address=[BitConverter]::ToUInt64($bytes,$exception+24)
    for($j=0;$j -lt (Read-DumpUInt32 $modules);$j++){
        $entry=$modules+4+108*$j
        $start=[BitConverter]::ToUInt64($bytes,$entry)
        if($address -lt $start -or $address -ge ($start+(Read-DumpUInt32 ($entry+8)))){continue}
        $pos=Read-DumpUInt32 ($entry+20)
        $module=[IO.Path]::GetFileName([Text.Encoding]::Unicode.GetString($bytes,$pos+4,(Read-DumpUInt32 $pos)))
        '{0:o} {1} 0x{2:X8} {3}+0x{4:X}' -f $file.LastWriteTime,$file.Name,(Read-DumpUInt32 ($exception+8)),$module,($address-$start)
        break
    }
}
