param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$expected = @{
    unit = 'cnsearch','empty','single-row'
    compare = 'cross','missing','narrow','same'
    deck = 'before-plus','count-full','narrow-new','narrow-pool','new','search-empty'
}
$images = foreach($page in 'unit','compare','deck'){
    $tail = Get-Content -LiteralPath "$Run/${page}audit-log.txt" -Tail 1
    if($tail -notmatch '\bfailed=0\s*$'){throw "Incomplete $page audit: $tail"}
    foreach($suffix in $expected[$page]){
        $file=Get-Item -LiteralPath "$Run/shots/$page-$suffix.png"
        $pic=[Drawing.Bitmap]::new($file.FullName)
        try {
            if($pic.Width -lt 100 -or $pic.Height -lt 100){throw $file.Name}
            $null=$pic.GetPixel($pic.Width-1,$pic.Height-1)
            [pscustomobject]@{Name=$file.Name;Width=$pic.Width;Height=$pic.Height;SHA256=(Get-FileHash -LiteralPath $file.FullName).Hash}
        } finally { $pic.Dispose() }
    }
}
$images
