$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
$base=Join-Path $root 'dev/out/dpi'
$build=Get-Content "$base/candidate/build.json" -Raw |ConvertFrom-Json
if($build.build -ne 'candidate' -or (Get-FileHash "$root/WARNerd.exe").Hash -ne $build.release){throw 'Unexpected release or build type'}
if((Get-FileHash "$base/candidate/WARNerd.exe").Hash -ne $build.binary){throw 'Unexpected candidate'}
$stage=Join-Path $base ("preview-"+$build.binary.Substring(0,12))
if(Test-Path -LiteralPath $stage){throw 'Existing preview preserved. Use a new build.'}
$target=Join-Path $stage 'WARNerd'
New-Item -ItemType Directory -Path "$target/cache","$target/data" |Out-Null
foreach($name in 'WARNerd.exe','WARNerd.exe.config','assets','background'){
    Copy-Item -LiteralPath "$base/candidate/$name" -Destination "$target/$name" -Recurse
}
foreach($version in '20260825v1_stable','20260827v1_stable','20261209v1_Stable'){
    foreach($suffix in '.json','.deckdata.zip'){
        $name=$version+$suffix
        Copy-Item -LiteralPath "$base/candidate/cache/$name" -Destination "$target/cache"
        if((Get-FileHash "$target/cache/$name").Hash -ne (Get-FileHash "$root/cache/$name").Hash){throw "Snapshot mismatch $name"}
    }
}
$rows=Get-ChildItem $target -File -Recurse|ForEach-Object{
    $relative=$_.FullName.Substring($target.Length+1)
    $hash=(Get-FileHash -LiteralPath $_.FullName).Hash
    if($hash -ne (Get-FileHash -LiteralPath "$base/candidate/$relative").Hash){throw "Copy failed $relative"}
    [pscustomobject]@{Path=$relative;Bytes=$_.Length;SHA256=$hash}
}
$rows|Export-Csv "$stage/manifest.csv" -NoTypeInformation -Encoding utf8
Copy-Item "$base/candidate/build.json" "$stage/build.json"
Write-Output "$target | $($rows.Count) verified files"
