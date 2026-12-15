param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference='Stop'
$report=Get-Content -LiteralPath (Join-Path $Directory edges.log)
if($report[-1] -notmatch 'failures=0$' -or ($report -match ' FAIL ')){ throw 'Incomplete or failed edge run' }
$records=foreach($line in $report){
    if($line -match '^\S+ ((unit|compare|deck|patch)-(zh|en)-(\d+)(-\w+)?) (native|simulated) (\{.*\})$'){
        $id=$Matches[1];$w=[int]$Matches[4];$mode=$Matches[6];$m=$Matches[7]|ConvertFrom-Json
        if(!$m.ok -or $m.w -ne $w -or $m.overflow -gt 1 -or !$m.reachable -or @($m.clipped).Count){throw "Invalid record $line"}
        [PSCustomObject]@{id=$id;width=$w;height=$m.h;viewport=$mode;report=$m.report;columns=$m.cols}
    }
}
$table=@{unit=980,820,640;compare=1160,980,780;deck=1020,780;patch=1180,980,960}
foreach($page in $table.Keys){
    foreach($bp in $table[$page]){
        foreach($lang in 'zh','en'){
            foreach($offset in -1,0,1){
                $id="$page-$lang-"+($bp+$offset)
                if($records.id -notcontains $id){throw "Missing $id"}
                if($page -eq 'compare' -and $offset){
                    $mode=if($offset -gt 0){'same'}else{'cross'}
                    if($records.id -notcontains "$id-$mode"){throw "Missing $id-$mode"}
                }
                if($page -eq 'deck' -and ($records.id -notcontains "$id-new" -or $records.id -notcontains "$id-import")){throw "Missing dialog $id"}
                if($page -eq 'patch' -and !($report -match " $id export .*""pass"":true")){throw "Missing export $id"}
            }
        }
    }
}
if(!($report -match 'patch requested=Unit_') -or !($report -match 'deck cap .*"pass":true') -or !($report -match 'deck-export .*"ok":true')){throw 'Incomplete interaction probes'}
$records|Export-Csv (Join-Path $Directory 'verified-edges.csv') -NoTypeInformation -Encoding utf8
"Verified $($records.Count) rows plus deck export"
