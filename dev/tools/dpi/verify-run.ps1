param([Parameter(Mandatory)][string]$Suite,[Parameter(Mandatory)][string]$Regression,[string]$Viewports=$Suite)
$ErrorActionPreference='Stop'
$base=(Resolve-Path "$PSScriptRoot/../../out/dpi").Path
$build=Get-Content "$base/candidate/build.json" -Raw|ConvertFrom-Json
if((Get-FileHash "$base/../../../WARNerd.exe").Hash -ne $build.release){throw 'Release changed'}
foreach($dir in @($Suite,$Regression,$Viewports|Select-Object -Unique)){
    if((Get-FileHash "$dir/WARNerd.exe").Hash -ne $build.binary){throw "Mismatch $dir"}
    $images=foreach($file in Get-ChildItem "$dir/shots" -File -Filter '*.png'){
        $pic=[Drawing.Bitmap]::new($file.FullName)
        try{
            if($pic.Width -lt 100 -or $pic.Height -lt 100){throw $file.Name}
            $null=$pic.GetPixel($pic.Width-1,$pic.Height-1)
            [pscustomobject]@{Name=$file.Name;Width=$pic.Width;Height=$pic.Height;SHA256=(Get-FileHash $file.FullName).Hash}
        }finally{$pic.Dispose()}
    }
    $images | Export-Csv "$dir/images.csv" -NoTypeInformation -Encoding utf8
    "Decoded $($images.Count) PNGs in $dir"
    if($dir -eq $Regression -and $images.Count -ne 13){throw 'Incomplete regression images'}
}
foreach($test in 'sourcetest','switchtest','deckcode','deckimport','deckio','corecheck','unitaudit','compareaudit','deckaudit','snapshotdeleteaudit'){
    $tail=Get-Content "$Regression/$test-log.txt" -Tail 1
    if(!$tail -or $tail -match '(failed|bad)=[1-9]'){throw $test}
}
if((Get-Content "$Regression/check.log" -Tail 1) -ne 'CHECK OK'){throw 'Legacy audit incomplete'}
$lines=Get-Content "$Viewports/viewport.log"
foreach($page in 'unit','compare','deck','patch'){
    foreach($lang in 'zh','en'){
        foreach($width in 1280,1260,1120,946){
            $tag="$page-$width-$lang"
            $row=@($lines -match " $tag z=1 ")
            if($row.Count -ne 1){throw $tag}
            $m=($row[0] -split ' z=1 ')[1]|ConvertFrom-Json
            if($m.overflow -or $m.blank -or $m.cut.Count){throw $tag}
        }
    }
}
if($lines[-1] -notmatch 'errors=0$' -or @($lines -match 'menu=.*"pass":true').Count -ne 8 -or !($lines -match 'fold-toggle=true')){throw 'Viewport audit incomplete'}
foreach($name in 'dialogs/edges','versions/edges','home-dpi','settings-audit','restart'){
    if((Get-Content "$Suite/$name.log" -Tail 1) -notmatch 'failures=0$|errors=0$|PASS'){throw $name}
}
& "$PSScriptRoot/verify-edges.ps1" -Directory $Suite
"Verified $($build.binary) / release unchanged"
