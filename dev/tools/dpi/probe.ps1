param([ValidateSet('baseline','candidate')]$Build='candidate',[ValidateSet('home','versions','homehard')]$Page='home',
      [int]$ObservePid=0,[ValidateRange(1,600)][int]$Seconds=30)
$ErrorActionPreference='Stop'
$out=(Resolve-Path "$PSScriptRoot/../../out/dpi/$Build").Path
if(!('WindowProbe' -as [type])){
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class WindowProbe {
    delegate bool Visit(IntPtr h,IntPtr data);
    [DllImport("user32")]static extern bool EnumWindows(Visit v,IntPtr d);
    [DllImport("user32")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
    [DllImport("user32")]static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
    [DllImport("user32")]static extern bool AreDpiAwarenessContextsEqual(IntPtr a,IntPtr b);
    [DllImport("user32")]static extern bool GetWindowRect(IntPtr h,[Out]int[] rect);
    [DllImport("user32")]static extern bool GetClientRect(IntPtr h,[Out]int[] rect);
    [DllImport("user32")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr mode);
    [DllImport("user32")]static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32")]static extern int GetSystemMetrics(int id);
    public static string Read(uint pid){
        string result=null;
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try{
            EnumWindows(delegate(IntPtr h,IntPtr data){
                uint id;
                GetWindowThreadProcessId(h,out id);
                if(pid!=id)return true;
                int[] r=new int[4],c=new int[4];
                GetWindowRect(h,r);GetClientRect(h,c);
                if(c[2]<700 || c[3]<350)return true;
                var ctx=GetWindowDpiAwarenessContext(h);
                string[] names={"unknown","unaware","system","per-monitor","per-monitor-v2","unaware-gdi"};
                int mode=0;
                for(int i=1;i<names.Length;i++)if(AreDpiAwarenessContextsEqual(ctx,new IntPtr(-i)))mode=i;
                result=String.Format("context={0} dpi={1} outer={2}x{3} client={4}x{5} monitors={6} primary={7}x{8}",
                    names[mode],GetDpiForWindow(h),r[2]-r[0],r[3]-r[1],c[2],c[3],GetSystemMetrics(80),GetSystemMetrics(0),GetSystemMetrics(1))
                    +" origin="+r[0]+","+r[1];
                return false;
            },IntPtr.Zero);
        }finally{SetThreadDpiAwarenessContext(old);}
        return result;
    }
}
'@
}
if($ObservePid){
    $proc=Get-Process -Id $ObservePid
    $hash=(Get-Content "$out/build.json" -Raw|ConvertFrom-Json).binary
    if(!$hash -or $proc.ProcessName -ne 'WARNerd' -or (Get-FileHash -LiteralPath $proc.Path).Hash -ne $hash){throw 'Unexpected build'}
    $log=Join-Path (Split-Path $out) ("monitor-"+[DateTime]::UtcNow.Ticks+".log")
    "pid=$ObservePid sha256=$hash" | Tee-Object $log
    $last=$null
    $timer=[Diagnostics.Stopwatch]::StartNew()
    while(!$proc.HasExited -and $timer.Elapsed.TotalSeconds -lt $Seconds){
        $reading=[WindowProbe]::Read($ObservePid)
        if($reading -and $reading -ne $last){
            "$(Get-Date -Format o) $reading" | Tee-Object $log -Append
            $last=$reading
        }
        Start-Sleep -Milliseconds 150
    }
    if(!$last){throw 'No matching window'}
    return
}
$shot="shots/$Page-$([DateTime]::UtcNow.Ticks).png"
$proc=Start-Process -FilePath "$out/WARNerd.exe" -WorkingDirectory $out -WindowStyle Hidden -ArgumentList '/shot',$Page,$shot -PassThru
$reading=$null
while(!$proc.HasExited -and !$reading -and (Get-Date) -lt $proc.StartTime.AddSeconds(12)){
    $reading=[WindowProbe]::Read($proc.Id)
    Start-Sleep -Milliseconds 30
}
if(!$proc.WaitForExit(18000)){throw "Probe timeout PID $($proc.Id)"}
if(!$reading -or $proc.ExitCode -or !(Test-Path "$out/$shot")){throw "No measurement or screenshot. Exit $($proc.ExitCode)"}
"$Build $Page $reading $shot" | Tee-Object "$out/probe.log" -Append
