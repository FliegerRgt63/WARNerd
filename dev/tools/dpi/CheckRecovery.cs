using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
class CheckRecovery {
    static int exits,swaps;
    static void Failed(object sender,EventArgs args){
        var type=args.GetType();
        var kind=Convert.ToString(type.GetProperty("ProcessFailedKind").GetValue(args,null));
        Log("ProcessFailed "+kind+" "+type.GetProperty("ExitCode").GetValue(args,null));
        if(kind=="BrowserProcessExited")exits++;
    }
    static void Observe(Control view){
        var core=view.GetType().GetProperty("CoreWebView2").GetValue(view,null);
        var ev=core.GetType().GetEvent("ProcessFailed");
        var handler=Delegate.CreateDelegate(ev.EventHandlerType,typeof(CheckRecovery).GetMethod("Failed",all));
        ev.RemoveEventHandler(core,handler);
        ev.AddEventHandler(core,handler);
    }
    const BindingFlags all=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static void Log(string s){File.AppendAllText("recovery.log",DateTime.Now.ToString("HH:mm:ss.fff")+" "+s+Environment.NewLine);}
    static void Wait(int ms){var w=Stopwatch.StartNew();do{Application.DoEvents();Thread.Sleep(10);}while(w.ElapsedMilliseconds<ms);}
    static void Require(bool ok,string what){if(!ok)throw new Exception(what);}
    static Control Browser(UnitDetailWebPanel panel){return (Control)typeof(UnitDetailWebPanel).GetField("browser",all).GetValue(panel);}
    static string Eval(Control view,string js){
        var core=view.GetType().GetProperty("CoreWebView2").GetValue(view,null);
        var t=(Task<string>)core.GetType().GetMethod("ExecuteScriptAsync").Invoke(core,new object[]{js});
        for(int i=0;i<200&&!t.IsCompleted;i++)Wait(40);
        Require(t.IsCompleted,"script timeout");return t.Result;
    }
    static Control Ready(UnitDetailWebPanel p,string name){
        for(int i=0;i<250;i++){
            Wait(80);Require(!p.Failed,"fallback");
            if(!p.IsReady)continue;
            var b=Browser(p);
            var state=Eval(b,"[document.querySelector('.hero-name')?.innerText,document.querySelector('.vet-btn.active')?.dataset.vet,innerWidth,document.documentElement.scrollWidth<=innerWidth]");
            if(state.Contains(name)&&state.EndsWith("true]")){Log(state);return b;}
        }
        throw new Exception("not ready "+name);
    }
    static void CloseTestBrowser(Control view){
        var core=view.GetType().GetProperty("CoreWebView2").GetValue(view,null);
        var env=core.GetType().GetProperty("Environment").GetValue(core,null);
        var profile=Convert.ToString(env.GetType().GetProperty("UserDataFolder").GetValue(env,null));
        Require(new DirectoryInfo(Application.StartupPath).Name.StartsWith("recovery-") &&
            String.Equals(Path.GetFullPath(profile).TrimEnd('\\'),Path.GetFullPath(@"cache\webview2\profile"),StringComparison.OrdinalIgnoreCase),"unexpected browser profile");
        Observe(view);
        var t=(Task<string>)core.GetType().GetMethod("CallDevToolsProtocolMethodAsync").Invoke(core,new object[]{"Browser.close","{}"});
        for(int i=0;i<100&&!view.IsDisposed;i++)Wait(80);
        if(t.IsFaulted)Log("close response "+t.Exception.GetBaseException().Message);
        Require(view.IsDisposed,"test browser did not close");
    }
    static object Call(AppForm f,string name,params object[] args){
        return typeof(AppForm).GetMethod(name,all).Invoke(f,args);
    }
    static void Field(object item,string key,object value){item.GetType().GetField(key,all).SetValue(item,value);}
    static object Member(object o,string name){return o.GetType().GetField(name,all).GetValue(o);}
    static Control SettingsView(AppForm f){
        for(int i=0;i<250;i++){
            Wait(80);
            object p=Member(f,"preferences");
            if(p!=null&&(bool)Member(p,"Ready"))return (Control)Member(p,"web");
        }
        throw new TimeoutException("Settings did not become ready: "+Member(f,"settingsFault"));
    }
    static int TestPatch(AppForm f){
        f.Opacity=0;f.ShowInTaskbar=false;f.Show();Wait(350);
        f.SetVersion("20261209v1_Stable",false);f.ShowSection(2);Wait(600);f.GeneratePatchForShot();
        for(int i=0;i<900&&!f.PatchReadyForShot();i++)Wait(100);
        Require(f.PatchReadyForShot(),"initial report missing");
        var page=f.CurrentPageForTest;
        var b=(Control)Member(page,"browser");
        string script="['rcVerText','cntDiv','cntUnit','cntTldr'].map(id=>document.getElementById(id).textContent)";
        string expected=Eval(b,script);
        var report=Member(page,"html");
        var rev=Member(page,"revision");
        Log("initial "+expected+" revision="+rev);
        Require(expected.Contains((string)Member(page,"reportOld"))&&expected.Contains((string)Member(page,"reportNew")),"bad version");
        CloseTestBrowser(b);
        for(int i=0;i<450&&!f.PatchReadyForShot();i++)Wait(100);
        Require(f.PatchReadyForShot(),"restored report missing");
        var next=(Control)Member(page,"browser");
        Require(b!=next&&b.IsDisposed,"browser not replaced");
        Require(report==Member(page,"html")&&rev.Equals(Member(page,"revision")),"report recomputed");
        Require(Eval(next,script)==expected,"wrong restored report");
        Eval(next,"document.querySelector('[data-view=unit]').click()");Wait(450);
        Require(Eval(next,"document.querySelector('[data-view=unit]').classList.contains('on')")=="true","unit tab");
        Log("restored and interactive PASS "+expected+" exits="+exits);
        f.Close();return exits==1&&(int)Member(page,"patchRestarts")==1?0:2;
    }
    static int TestSettings(AppForm f){
        f.Opacity=0;f.ShowInTaskbar=false;f.Show();Wait(350);
        var bounds=f.Bounds; Call(f,"ShowPreferences");
        var b=SettingsView(f);
        string changes="$('corners').children[1-draft.corners].click();$('film').children[draft.art===1?2:1].click();";
        Eval(b,changes);Wait(300);
        var expected=Eval(b,"[draft.corners,draft.art,draft.language]");
        Require(Eval(b,"changed('art')&&changed('corners')")=="true","draft missing");
        CloseTestBrowser(b); b=SettingsView(f);
        Require(Eval(b,"[draft.corners,draft.art,draft.language]")==expected,"idle draft lost");
        Log("idle recovery PASS "+expected);
        Eval(b,"$('mode').children[1].click();$('save').click()");Wait(450);
        Require(Member(f,"displayTrial")!=null&&f.FormBorderStyle==FormBorderStyle.None,"not fullscreen");
        CloseTestBrowser(b); b=SettingsView(f);
        Require(Member(f,"displayTrial")==null&&f.Bounds==bounds&&f.FormBorderStyle!=FormBorderStyle.None,"bad rollback");
        Require(Eval(b,"[draft.corners,draft.art,draft.language]")==expected,"trial draft lost");
        Require(Eval(b,"!trial&&!changed('mode')&&!changed('size')&&changed('art')&&changed('corners')")=="true","wrong draft after recovery");
        Require(!File.Exists("data/display.json")&&!File.Exists("data/home-background.json"),"automatic save");
        Log("fullscreen recovery PASS "+bounds);
        Eval(b,"$('save').click()");Wait(550);
        Require(Eval(b,"!edits().length")=="true"&&File.Exists("data/display.json"),"cannot save");
        Call(f,"RequestSettingsBack");Wait(450);
        Require(Member(f,"preferences")==null&&f.CurrentPageForTest==f.HomePageForTest,"cannot return");
        f.Close();Log("save and return PASS exits="+exits);return exits==2?0:2;
    }
    static int TestDisplay(AppForm f){
        string path=Path.Combine(Application.StartupPath,"data","display.json");
        Require(new DirectoryInfo(Application.StartupPath).Name.StartsWith("recovery-")&&!File.Exists(path),"expected disposable profile");
        foreach(bool full in new[]{false,true})foreach(int off in new[]{-4000,4000}){
            string saved="{\"monitor\":\"missing-test-display\",\"width\":2560,\"height\":1440,\"remember\":true,\"x\":"+off+",\"y\":"+off+",\"full\":"+(full?"true":"false")+"}";
            File.WriteAllText(path,saved);
            Require((bool)Call(f,"LoadDisplay"),"load settings");Wait(300);
            var s=Screen.FromHandle(f.Handle);
            Require(full?f.Bounds==s.Bounds:s.WorkingArea.Contains(f.Bounds),"startup outside current screen");
            var opt=Activator.CreateInstance(typeof(AppForm).GetNestedType("Options",BindingFlags.NonPublic),true);
            Field(opt,"mode",full?0:1);
            Call(f,"BeginTrial",opt,new Size(1120,720));Wait(250);
            Require(full?s.WorkingArea.Contains(f.Bounds):s.Bounds==f.Bounds,"trial location");
            var trial=typeof(AppForm).GetField("displayTrial",all).GetValue(f);
            var prior=trial.GetType().GetField("original",all).GetValue(trial);
            Field(prior,"monitor","removed-during-trial");Field(prior,"x",off);Field(prior,"y",off);
            Call(f,"CancelTrial");Wait(300);
            Require(full?f.Bounds==s.Bounds:s.WorkingArea.Contains(f.Bounds),"restore outside current screen");
            Require((f.FormBorderStyle==FormBorderStyle.None)==full,"mode lost");
            Require((Size)typeof(AppForm).GetField("preferredClient",all).GetValue(f)==new Size(2560,1440),"preferred size lost");
            Require(File.ReadAllText(path)==saved,"trial overwrote display.json");
            Log("missing display full="+full+" offset="+off+" dpi="+f.DeviceDpi+" restored="+f.Bounds+" PASS");
        }
        f.Close();return 0;
    }
    [STAThread] static int Main(string[] args){
        try{
            var asm=typeof(AppForm).Assembly;
            asm.GetType("EmbeddedWebView").GetMethod("Register",all).Invoke(null,null);
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            asm.GetType("AppState").GetField("CacheDir",all).SetValue(null,Path.GetFullPath("cache"));
            typeof(AppForm).GetField("SuppressCloseGuard",all).SetValue(null,true);
            using(var f=new AppForm()){
                if(args.Length==1&&args[0]=="settings")return TestSettings(f);
                if(args.Length==1&&args[0]=="patch")return TestPatch(f);
                asm.GetType("Program").GetMethod("ShowHeadless",all).Invoke(null,new object[]{f});
                if(args.Length==1&&args[0]=="display")return TestDisplay(f);
                f.MinimumSize=Size.Empty;
                f.SetVersion("20261209v1_Stable",false);f.ShowSection(0);Wait(500);
                var u=f.UnitPageForTest;u.DebugSelectUnit("Unit_M1A1_Abrams_US");
                var p=(UnitDetailWebPanel)typeof(UnitPage).GetField("webDetail",all).GetValue(u);
                var b=Ready(p,"ABRAMS");
                for(int i=0;i<2;i++){
                    f.SetLanguageForTest(i==1); f.SetPaletteForShot(i==1);Wait(350);
                    Eval(b,"document.querySelector('[data-vet=\"2\"]').click()");Wait(350);
                    Require(p.LastVetLevel==2,"vet before");
                    if(args.Length==1&&args[0]=="close")CloseTestBrowser(b);
                    else typeof(UnitDetailWebPanel).GetMethod("RecoverBrowser",all).Invoke(p,new object[]{"audit"});
                    var next=Ready(p,"ABRAMS");
                    Require(next!=b&&b.IsDisposed,"browser replacement");b=next;
                    Require(Eval(b,"document.querySelector('.vet-btn.active').dataset.vet")=="\"2\"","vet after");
                    Log("replacement "+i+" PASS");
                    Observe(b);
                    foreach(int width in new[]{1280,1260,1120,946,1120,1260,1280}){
                        f.ClientSize=new Size(width*f.DeviceDpi/96,(width==946?478:630)*f.DeviceDpi/96);Wait(450);
                        var actual=Ready(p,"ABRAMS");
                        if(actual!=b){
                            Require(b.IsDisposed,"old webview still active");
                            b=actual;Observe(b);swaps++;Log("unplanned recovery "+swaps);
                        }
                        Require(Eval(b,"document.querySelector('.vet-btn.active').dataset.vet")=="\"2\"","vet after resize");
                    }
                    u.DebugFilter("Marder",null,null);Wait(300);u.DebugSelectUnit("Unit_Marder_1A3_reco_RFA");
                    Ready(p,"MARDER");
                    Require(Eval(b,"(()=>{let h=()=>document.querySelector('[data-toggle-card]'),c=()=>h().closest('.card').classList.contains('collapsed'),before=c();h().click();let changed=c()!=before;h().click();return changed&&c()==before})()")=="true","toggle");
                    u.DebugClearFilters();u.DebugSelectUnit("Unit_M1A1_Abrams_US");Ready(p,"ABRAMS");Log("search and toggle PASS");
                }
                f.Close();
            }
            Log("recovery PASS exits="+exits+" unplanned="+swaps);
            return swaps>0||exits!=(args.Length==1?2:0)?2:0;
        }catch(Exception e){Log(e.ToString());return 1;}
    }
}
