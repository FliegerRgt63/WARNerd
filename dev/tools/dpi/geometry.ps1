$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
Add-Type -Path "$root/dev/src/DisplayGeometry.cs"
$main=[Drawing.Rectangle]::new(0,0,1920,1020)
$negative=[Drawing.Rectangle]::new(-1920,-120,1920,1040)
$small=[Drawing.Rectangle]::new(0,0,1366,728)
$cases=0
foreach($dpi in 96,120,144,168,192){
    if([DisplayGeometry]::Scale(58,$dpi) -ne @(58,73,87,102,116)[($dpi-96)/24]){throw "top $dpi"}
    foreach($v in -1001,-1,0,1,13,100,720,1120,1280,1920){
        if([DisplayGeometry]::Logical([DisplayGeometry]::Scale($v,$dpi),$dpi) -ne $v){throw "roundtrip $v"}
    }
    $frame=[Drawing.Size]::new([DisplayGeometry]::Scale(16,$dpi),[DisplayGeometry]::Scale(38,$dpi))
    foreach($work in $main,$negative,$small){
        foreach($pref in @([Drawing.Size]::new(1120,720),[Drawing.Size]::new(1280,800),[Drawing.Size]::new(1920,1080))){
            foreach($pos in @([Drawing.Point]::new(-3500,-200),[Drawing.Point]::new(2200,1000),[Drawing.Point]::new(100,50))){
                foreach($center in $true,$false){
                    $r=[DisplayGeometry]::Fit($work,$dpi,$pref,$frame,$pos,$center,$false)
                    if(!$work.Contains($r)){throw "Out of bounds $r"}
                    if($center -and ([Math]::Abs($r.Left-$work.Left-($work.Right-$r.Right)) -gt 1 -or [Math]::Abs($r.Top-$work.Top-($work.Bottom-$r.Bottom)) -gt 1)){throw 'center'}
                    if($r.Width -ne [Math]::Min($work.Width,[int]($pref.Width*$dpi/96)+$frame.Width)){throw 'width'}
                    if($r.Height -ne [Math]::Min($work.Height,[int]($pref.Height*$dpi/96)+$frame.Height)){throw 'height'}
                    $cases++
                }
            }
        }
    }
    "dpi=$dpi cases=$cases PASS"
}
$pref=[Drawing.Size]::new(1280,800)
$pos=[Drawing.Point]::new(100,40)
for($i=0;$i -lt 3;$i++){
    $away=[DisplayGeometry]::Fit($negative,144,$pref,[Drawing.Size]::new(24,57),$pos,$false,$false)
    $back=[DisplayGeometry]::Fit($main,96,$pref,[Drawing.Size]::new(16,38),$pos,$false,$false)
    if($away -ne $negative -or $back -ne [Drawing.Rectangle]::new(100,40,1296,838)){throw "drift $away $back"}
}
"PASS arithmetic only, synthetic work areas, no physical monitor changes"
