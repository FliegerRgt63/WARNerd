using System;
using System.Windows.Forms;
using System.Threading;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Drawing;
using System.Web.Script.Serialization;

class LiveScale {
    const BindingFlags any=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static Assembly asm=typeof(AppForm).Assembly;
    static Type program=asm.GetType("Program");
    static void Log(string s){File.AppendAllText("live.log",DateTime.Now.ToString("HH:mm:ss.fff")+" "+s+Environment.NewLine);}
    static void Assert(bool b,string s){if(!b)throw new Exception(s);}
    static void Pump(int ms){var t=Stopwatch.StartNew();do{Application.DoEvents();Thread.Sleep(8);}while(t.ElapsedMilliseconds<ms);}
    static void Until(Func<bool> f,int sec){var t=Stopwatch.StartNew();while(!f()){Pump(60);if(t.Elapsed.TotalSeconds>sec)throw new TimeoutException("waiting for page");}}
    static int Follow(AppForm f){
        int last=0,errors=0;var timer=Stopwatch.StartNew();
        f.ShowSection(0);
        var u=f.UnitPageForTest;
        Until(()=>u.WebReadyForShot,40);
        u.DebugFilter("Marder",null,null);u.DebugSelectUnit("Unit_Marder_1A3_reco_RFA");
        while(timer.Elapsed.TotalMinutes<9){
            Pump(120);
            if(f.DeviceDpi==last)continue;
            Pump(1800);last=f.DeviceDpi;
            try{
                var work=Screen.FromHandle(f.Handle).WorkingArea;
                Log("changed "+last+" bounds="+f.Bounds+" work="+work+" client="+f.ClientSize+" "+u.DebugState());
                Assert(work.Contains(f.Bounds)&&u.DebugState().Contains("selected=Unit_Marder_1A3_reco_RFA "),"window or selection lost");
                Log((string)u.GetType().GetMethod("AuditRosterHits",any).Invoke(u,null));
                Test(f,"transition-"+last,last);
            }catch(Exception e){errors++;Log("FAIL "+e.GetBaseException().Message);}
            if(last==120)break;
        }
        f.Close();Log("transition errors="+errors);return errors==0&&last==120?0:1;
    }
    static bool skipCapture;
    static void Test(AppForm f,string page,int dpi){
        var current=f.CurrentPageForTest;
        var view=(Control)program.GetMethod("FindBrowser",any).Invoke(null,new object[]{current});
        Assert(view!=null&&!view.IsDisposed,page+" missing or disposed");
        var core=view.GetType().GetProperty("CoreWebView2").GetValue(view,null);
        Assert(core!=null,page+" browser not ready");
        var zoom=Convert.ToDouble(view.GetType().GetProperty("ZoomFactor").GetValue(view,null));
        Assert(zoom==1&&f.DeviceDpi==dpi,page+" zoom/dpi changed");
        string js=@"(()=>{const d=document.documentElement,m=document.querySelector('#mainScroll'),r=x=>x.getBoundingClientRect(),a=document.querySelector('.balance-box'),b=document.querySelector('.view-tabs');
          let cut=[...document.querySelectorAll('input,button,select')].filter(x=>{const v=r(x);return v.height&&v.width&&v.bottom>0&&v.top<innerHeight&&(v.left< -2||v.right>innerWidth+2)&&!x.closest('[hidden]')});
          return [devicePixelRatio,innerWidth,innerHeight,d.scrollWidth<=innerWidth+1&&document.body.scrollWidth<=innerWidth+1,document.body.innerText.trim().length>20,cut.length,m?innerHeight-r(m).top:999,!a||!b||r(a).right<=r(b).left+1||r(a).bottom<=r(b).top+1]})()";
        var task=(Task<string>)core.GetType().GetMethod("ExecuteScriptAsync").Invoke(core,new object[]{js});
        Until(()=>task.IsCompleted,12);
        var result=task.GetAwaiter().GetResult();
        Log(page+" zoom="+zoom+" "+result);
        Assert(!view.IsDisposed && view==(Control)program.GetMethod("FindBrowser",any).Invoke(null,new object[]{current}),page+" browser replaced during measurement");
        var v=new JavaScriptSerializer().Deserialize<object[]>(result);
        Assert(v!=null && v.Length==8,page+" interrupted geometry probe");
        if(!skipCapture)using(var s=new MemoryStream()){
            var method=core.GetType().GetMethod("CapturePreviewAsync");
            var capture=(Task)method.Invoke(core,new object[]{Enum.Parse(method.GetParameters()[0].ParameterType,"Png",true),s});
            Until(()=>capture.IsCompleted,12);capture.GetAwaiter().GetResult();
            File.WriteAllBytes("shots/"+page+".png",s.ToArray());
        }
        Assert(Math.Abs(Convert.ToDouble(v[0])-dpi/96.0)<0.01&&(bool)v[3]&&(bool)v[4]&&Convert.ToInt32(v[5])==0&&Convert.ToDouble(v[6])>=120&&(bool)v[7],page+" geometry");
    }
    static int DragFit(AppForm f){
        // Simulate the order of WinForms events on one real work area, not a monitor swap.
        var type=typeof(AppForm);
        var pref=type.GetField("preferredClient",any);
        var begin=type.GetMethod("OnResizeBegin",any);
        var end=type.GetMethod("OnResizeEnd",any);
        var evt=new object[]{EventArgs.Empty};
        var large=new Size(2560,1440);
        pref.SetValue(f,large);
        f.MinimumSize=Size.Empty;
        f.ClientSize=new Size(2080,1200);
        begin.Invoke(f,evt);
        type.GetMethod("ScheduleMonitorUpdate",any).Invoke(f,null);
        Pump(250);
        end.Invoke(f,evt);
        Log("simulated move + work-area fit: client="+f.ClientSize+" preferred="+pref.GetValue(f));
        Assert(Screen.FromHandle(f.Handle).WorkingArea.Contains(f.Bounds),"work area");
        Assert(large.Equals(pref.GetValue(f)),"automatic fit overwrote preferred size");
        begin.Invoke(f,evt);
        f.Width-=80;
        end.Invoke(f,evt);
        var expected=new Size(DisplayGeometry.Logical(f.ClientSize.Width,f.DeviceDpi),large.Height);
        Log("manual width only: preferred="+pref.GetValue(f));
        Assert(expected.Width>=1120&&expected.Equals(pref.GetValue(f)),"manual width");
        Log("PASS simulated move and manual width");
        return 0;
    }
    [STAThread] static int Main(string[] args){
        int errors=0;
        try{
            int dpi=int.Parse(args[0]);
            skipCapture=args.Length==2 && args[1]=="no-capture";
            if(skipCapture)Log("diagnostic: geometry only, CapturePreviewAsync disabled");
            asm.GetType("EmbeddedWebView").GetMethod("Register",any).Invoke(null,null);
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            asm.GetType("AppState").GetField("CacheDir",any).SetValue(null,Path.GetFullPath("cache"));
            AppForm.SuppressCloseGuard=true;
            using(var f=new AppForm()){
                f.Opacity=0;f.ShowInTaskbar=false;f.Show();Pump(450);
                var work=Screen.FromHandle(f.Handle).WorkingArea;
                Log("dpi="+f.DeviceDpi+" work="+work+" bounds="+f.Bounds+" client="+f.ClientSize);
                Assert(f.DeviceDpi==dpi&&work.Contains(f.Bounds),"initial screen");
                if(args.Length==2&&args[1]=="drag-fit")return DragFit(f);
                f.SetVersion("20261209v1_Stable",false);
                if(args.Length==2&&args[1]=="follow")return Follow(f);
                foreach(var key in new[]{"unit","compare","deck","patch"}){
                    if(key=="unit"){f.ShowSection(0);Pump(400);f.UnitPageForTest.DebugSelectUnit("Unit_M1A1_Abrams_US");}
                    if(key=="compare")f.ShowCompare("Unit_M1A1_Abrams_US");
                    if(key=="deck")f.ShowSection(1);
                    if(key=="patch"){f.ShowSection(2);Pump(600);f.GeneratePatchForShot();}
                    Func<bool> ready=()=>key=="unit"?f.UnitPageForTest.WebReadyForShot:key=="compare"?f.ComparePageForTest.WebReadyForShot:key=="deck"?f.DeckPageForTest.WebReadyForShot:f.PatchReadyForShot();
                    Until(ready,100);
                    foreach(bool en in new[]{false,true})foreach(bool cyan in new[]{false,true}){
                        f.SetLanguageForTest(en);f.SetPaletteForShot(cyan);Pump(520);
                        var tag=key+(en?"-en":"-zh")+(cyan?"-cyan":"-yellow");
                        try{Test(f,tag,dpi);}
                        catch(Exception ex){
                            Log("FAIL "+tag+" "+ex.Message);errors++;
                            if(ex.Message.EndsWith(" geometry"))continue;
                            try{Pump(1200);Until(ready,15);Test(f,tag,dpi);Log("recovered "+tag);}
                            catch(Exception retry){Log("retry failed "+tag+" "+retry.Message);}
                        }
                    }
                }
                f.Close();
            }
        }catch(Exception e){Log(e.ToString());errors++;}
        Log("errors="+errors);return errors==0?0:1;
    }
}
