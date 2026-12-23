using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

sealed class SettingsPage : Page
{
    readonly AppForm owner;
    readonly WebView2 web = new WebView2();
    public bool Ready, Failed;
    public SettingsPage(AppForm form) : base("系统设置")
    {
        owner = form;
        web.Dock = DockStyle.Fill;
        web.DefaultBackgroundColor = Color.FromArgb(16,17,17);
        Controls.Add(web);
    }
    protected override void Draw(Graphics g, Rectangle r) { g.Clear(Endfield.BgBase); }
    public async void Start()
    {
        try
        {
            EmbeddedWebView.PrepareLoader();
            var opts = new CoreWebView2EnvironmentOptions("--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=CalculateNativeWinOcclusion");
            var env = await CoreWebView2Environment.CreateAsync(null, EmbeddedWebView.UserDataFolder, opts);
            if (IsDisposed) return;
            await web.EnsureCoreWebView2Async(env);
            if (IsDisposed) return;
            var core = web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) {
                if (e.Uri != "about:blank" && !e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.ProcessFailed += delegate(object sender,CoreWebView2ProcessFailedEventArgs e) {
                if(IsDisposed || !ReferenceEquals(sender,core))return;
                if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                   e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)
                    Fail("WebView2 "+e.ProcessFailedKind+" ("+e.ExitCode+")",true);
            };
            core.WebMessageReceived += delegate(object s, CoreWebView2WebMessageReceivedEventArgs e) {
                if (Failed || IsDisposed || e.Source != "about:blank") return;
                string json = e.WebMessageAsJson;
                BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) owner.SettingsMessage(this, json); });
            };
            string assets = Path.Combine(Application.StartupPath, "assets");
            if (Directory.Exists(assets)) core.SetVirtualHostNameToFolderMapping("warnerd-assets.local", assets, CoreWebView2HostResourceAccessKind.Allow);
            if (Directory.Exists(HomeBackgroundStore.BackgroundDir)) core.SetVirtualHostNameToFolderMapping("warnerd-background.local",HomeBackgroundStore.BackgroundDir,CoreWebView2HostResourceAccessKind.Allow);
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("settings.html")))
                core.NavigateToString(reader.ReadToEnd().Replace("../../assets/fonts/", "https://warnerd-assets.local/fonts/"));
            await Task.Delay(15000);
            if (!IsDisposed && !Ready) Fail("Settings page timeout",true);
        }
        catch(Exception ex) { Fail(ex.Message); }
    }
    void Fail(string error,bool recoverable=false)
    {
        if (Failed || IsDisposed || Disposing || owner.IsDisposed) return;
        error=W104cHostBridge.SanitizeErrorMessage(error,"设置页面出现异常，已切换兼容模式。");
        Failed = true;
        Ready=false;
        if(!owner.IsHandleCreated||owner.Disposing)return;
        owner.BeginInvoke((MethodInvoker)delegate { owner.SettingsFailed(this, error,recoverable); });
    }
    public void Post(object obj)
    {
        if (Failed || IsDisposed || web.IsDisposed) return;
        try
        {
            string json=new JavaScriptSerializer().Serialize(obj);
            json=W104cHostBridge.RedactLocalPathsInJsonText(json);
            web.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch(Exception ex) { Fail(ex.Message,true); }
    }
    public Task<string> Eval(string script) { return web.CoreWebView2.ExecuteScriptAsync(script); }
    public async Task CapturePage(string file)
    {
        using(var stream = File.Create(file))
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
    }
}

public partial class AppForm
{
    sealed class Options
    {
        public int mode, theme, corners, layout, art, language, shade;
        public string size;
        public bool remember;
        public Size Parse()
        {
            int w,h;
            string[] pair=(size??"").Split('x');
            if(pair.Length!=2 || !int.TryParse(pair[0],out w) || !int.TryParse(pair[1],out h) ||
               w<1120 || h<720 || w>7680 || h>4320 || mode<0 || mode>1 || theme<0 || theme>1 ||
               corners<0 || corners>1 || layout<0 || layout>1 || shade<0 || shade>100)
                throw new InvalidDataException("Invalid display settings");
            return new Size(w,h);
        }
    }
    SettingsPage preferences;
    Options unsavedSettings;
    string unsavedArt;
    int settingsRestarts;
    string settingsFault;
    bool legacySettings, rememberPosition=true;
    Page beforeSettings;
    string oldCrumb;
    List<string> artFiles;
    readonly JavaScriptSerializer codec = new JavaScriptSerializer();
    static string DisplayPath { get { return Path.Combine(Application.StartupPath, "data", "display.json"); } }
    sealed class WindowSnapshot
    {
        public string monitor;
        public int x,y,width,height;
        public bool full,max,remember,cyan,round,english;
    }
    sealed class Trial
    {
        public WindowSnapshot original;
        public int mode;
        public Size target;
        public Stopwatch clock=Stopwatch.StartNew();
        public Timer timer=new Timer {Interval=15000};
    }
    Trial displayTrial;
    WindowSnapshot windowed;
    WindowSnapshot SnapshotWindow()
    {
        bool full=FormBorderStyle==FormBorderStyle.None;
        var rect=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
        var screen=Screen.FromRectangle(rect);
        return new WindowSnapshot { monitor=screen.DeviceName,
            x=full&&windowed!=null?windowed.x:Dip(rect.Left-screen.WorkingArea.Left),
            y=full&&windowed!=null?windowed.y:Dip(rect.Top-screen.WorkingArea.Top),
            width=preferredClient.Width,height=preferredClient.Height,full=full,
            max=WindowState==FormWindowState.Maximized,remember=rememberPosition,
            cyan=Endfield.Wuling,round=Endfield.Radius>0,english=AppState.DetailEnglish };
    }
    void RestoreWindow(WindowSnapshot w,bool startup)
    {
        Screen target=Screen.FromHandle(Handle);
        if(!startup||w.remember)
            foreach(var s in Screen.AllScreens) if(s.DeviceName==w.monitor)target=s;
        WindowState=FormWindowState.Normal;
        MinimumSize=Size.Empty;
        FormBorderStyle=w.full?FormBorderStyle.None:FormBorderStyle.Sizable;
        preferredClient=new Size(w.width,w.height);
        if(w.full)windowed=w;
        if(Screen.FromHandle(Handle).DeviceName!=target.DeviceName)
            Bounds=target.WorkingArea;
        chromeDpi=DeviceDpi;
        if(!w.full)Location=new Point(target.WorkingArea.Left+Px(w.x),target.WorkingArea.Top+Px(w.y));
        ApplyMonitor(startup&&!w.remember,false);
        if(!w.full&&w.max)WindowState=FormWindowState.Maximized;
    }
    void SaveDisplay(WindowSnapshot snapshot=null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DisplayPath));
        string tmp=DisplayPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(tmp,codec.Serialize(snapshot??SnapshotWindow()));
            if(File.Exists(DisplayPath))File.Replace(tmp,DisplayPath,null);
            else File.Move(tmp,DisplayPath);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    bool LoadDisplay()
    {
        if(!File.Exists(DisplayPath))return false;
        try{
            var w=codec.Deserialize<WindowSnapshot>(File.ReadAllText(DisplayPath));
            if(w.width<1120||w.width>7680||w.height<720||w.height>4320||Math.Abs((long)w.x)>100000||Math.Abs((long)w.y)>100000)return false;
            rememberPosition=w.remember;
            RestoreWindow(w,true);
            Endfield.SetPalette(w.cyan);
            Endfield.SetRound(w.round);
            ApplyTheme();
            SetLang(w.english);
            return true;
        }catch(Exception e){Toast(e.Message);return false;}
    }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        bool trial=displayTrial!=null;
        StopTrial();
        if(!trial&&!SuppressCloseGuard&&File.Exists(DisplayPath)){
            try{SaveDisplay();}catch(Exception ex){Debug.WriteLine(ex.Message);}
        }
        base.OnFormClosed(e);
    }
    void BeginTrial(Options opt,Size size)
    {
        if(displayTrial!=null)throw new InvalidOperationException("Trial already active");
        displayTrial=new Trial {original=SnapshotWindow(),target=size,mode=opt.mode};
        displayTrial.timer.Tick+=delegate{CancelTrial();};
        displayTrial.timer.Start();
        var next=SnapshotWindow();
        next.max=false;
        next.width=size.Width;next.height=size.Height;next.full=opt.mode==1;
        RestoreWindow(next,false);
    }
    void StopTrial()
    {
        var run=displayTrial;
        displayTrial=null;
        if(run!=null){run.timer.Stop();run.timer.Dispose();}
    }
    void CancelTrial()
    {
        if(displayTrial==null)return;
        var prev=displayTrial.original;
        StopTrial();
        RestoreWindow(prev,false);
        if(unsavedSettings!=null){
            unsavedSettings.mode=prev.full?1:0;
            unsavedSettings.size=prev.width+"x"+prev.height;
        }
        if(preferences!=null)preferences.Post(new {type="restore"});
    }
    void SettingsChrome()
    {
        bool en=AppState.DetailEnglish;
        lblCrumb.Text=en?" / SETTINGS":" / 系统设置";
        btnBack.Text=en?"← BACK":"← 返回";
        btnVersions.Visible=false;
        chipVersion.Enabled=false;
        RefreshSidebarButton();
        LayoutChrome();
    }
    static void WaitForSettings(Func<bool> done,int ms)
    {
        var watch=Stopwatch.StartNew();
        while(!done()){
            if(watch.ElapsedMilliseconds>ms)throw new TimeoutException("Settings audit");
            Application.DoEvents();
            System.Threading.Thread.Sleep(10);
        }
    }
    string RunSettingsScript(string script)
    {
        var page=preferences;
        if(page==null || page.Failed || !page.Ready || page.IsDisposed)
            throw new InvalidOperationException(settingsFault??"Settings not ready");
        var task=page.Eval(script);
        WaitForSettings(()=>task.IsCompleted,5000);
        if(page!=preferences || page.Failed)
            throw new InvalidOperationException(settingsFault??"Settings page replaced");
        return task.Result;
    }
    public int AuditSettings()
    {
        string log=Path.Combine(Application.StartupPath,"settings-audit.log");
        Action<string> record=s=>File.AppendAllText(log,s+Environment.NewLine);
        try{
            ShowInTaskbar=false;
            Opacity=0;
            Show();
            record("START "+DateTime.UtcNow.ToString("s")+" dpi="+DeviceDpi);
            OpenSettings();
            WaitForSettings(()=>legacySettings || (preferences!=null && preferences.Ready),55000);
            if(legacySettings)throw new Exception(lblStatus.Text);
            var delay=Task.Delay(800);
            WaitForSettings(()=>delay.IsCompleted,2000);
            record(RunSettingsScript("({width:innerWidth,height:innerHeight,dpr:devicePixelRatio,files:pictures.length,imgs:[...document.images].map(i=>i.naturalWidth),hidden:document.querySelector('header').offsetHeight===0,fonts:document.fonts.status})"));
            var shot=preferences.CapturePage(Path.Combine(Application.StartupPath,"shots","settings.png"));
            WaitForSettings(()=>shot.IsCompleted,5000);
            shot.GetAwaiter().GetResult();
            SetLang(false);
            SetLanguagePublic(true);
            WaitForSettings(()=>RunSettingsScript("draft.language")=="1",3000);
            var original=Bounds;
            RunSettingsScript("$('mode').children[1].click();$('save').click()");
            WaitForSettings(()=>displayTrial!=null,3000);
            record("fullscreen "+Bounds);
            if(Bounds!=Screen.FromHandle(Handle).Bounds)throw new Exception("Full screen bounds");
            RunSettingsScript("$('rollback').click()");
            WaitForSettings(()=>displayTrial==null,3000);
            if(Bounds!=original)throw new Exception("Rollback "+Bounds+" expected "+original);
            record("rollback "+Bounds);
            RunSettingsScript("$('mode').children[1].click();$('save').click()");
            WaitForSettings(()=>displayTrial!=null,3000);
            SetLanguagePublic(false);
            var saved=codec.Deserialize<WindowSnapshot>(File.ReadAllText(DisplayPath));
            if(saved.full||saved.english)throw new Exception("Language committed a trial");
            RunSettingsScript("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true,cancelable:true}))");
            WaitForSettings(()=>displayTrial==null,3000);
            if(Bounds!=original)throw new Exception("Esc rollback");
            SetLanguagePublic(true);
            record("Esc and language isolation PASS");
            RunSettingsScript("$('corners').children[1-draft.corners].click();$('size').value='1120x720';$('size').dispatchEvent(new Event('change'));$('save').click();clearInterval(trial.interval)");
            WaitForSettings(()=>displayTrial!=null,3000);
            Stopwatch elapsed=Stopwatch.StartNew();
            record("size trial "+ClientSize);
            WaitForSettings(()=>displayTrial==null,19000);
            if(settingsRestarts>0){
                WaitForSettings(()=>legacySettings || (preferences!=null && preferences.Ready),22000);
                bool recovered=!legacySettings && Bounds==original &&
                    RunSettingsScript("!trial && changed('corners') && !changed('size')")=="true";
                record("interrupted "+settingsFault+" recovered="+recovered+" bounds="+Bounds);
                throw new InvalidOperationException("WebView interrupted. Not a clean timeout test.");
            }
            WaitForSettings(()=>RunSettingsScript("!trial && changed('corners') && !changed('size')")=="true",3000);
            if(elapsed.ElapsedMilliseconds<14500 || Bounds!=original) throw new Exception("Native timer rollback failed");
            record("native timeout ms="+elapsed.ElapsedMilliseconds+" "+Bounds);
            RunSettingsScript("if(pictures.length>1)$('film').children[1].click();$('save').click()");
            WaitForSettings(()=>RunSettingsScript("$('save').disabled && !edits().length")=="true",4000);
            if(!File.Exists(DisplayPath))throw new Exception("Not saved");
            if(artFiles.Count>1 && (HomeBackgroundStore.FileName!=artFiles[1] || HomeBackgroundStore.Image==null))throw new Exception("Background not applied");
            record("background "+HomeBackgroundStore.FileName);
            var finalShot=preferences.CapturePage(Path.Combine(Application.StartupPath,"shots","settings-en.png"));
            WaitForSettings(()=>finalShot.IsCompleted,5000);
            finalShot.GetAwaiter().GetResult();
            RequestSettingsBack();
            WaitForSettings(()=>preferences==null,3000);
            if(current!=home)throw new Exception("Wrong return page");
            record("PASS");
            return 0;
        }catch(Exception e){record("FAIL "+e);return 1;}
        finally{Close();}
    }
    public int AuditRestart(string phase)
    {
        string log=Path.Combine(Application.StartupPath,"restart.log");
        Action<string> record=s=>File.AppendAllText(log,phase+" "+s+Environment.NewLine);
        try
        {
            if(phase!="enter" && phase!="exit" && phase!="verify")throw new ArgumentException("Unknown phase");
            Opacity=0; ShowInTaskbar=false;
            Show();
            var screen=Screen.FromHandle(Handle);
            record("pid="+Process.GetCurrentProcess().Id+" dpi="+DeviceDpi+" initial="+Bounds+" style="+FormBorderStyle);
            if(phase=="enter")
            {
                Location=new Point(screen.WorkingArea.Left+Px(36),screen.WorkingArea.Top);
                SetLang(true);
            }
            else
            {
                if(!Endfield.Wuling||Endfield.Radius<=0||!AppState.DetailEnglish||HomeUiMode.Layout!=HomeLayout.Hardcore)
                    throw new Exception("Appearance not restored");
                if(phase=="exit" && (Bounds!=screen.Bounds||FormBorderStyle!=FormBorderStyle.None))
                    throw new Exception("Fullscreen not restored");
                if(phase=="verify"){
                    if(FormBorderStyle!=FormBorderStyle.Sizable||!screen.WorkingArea.Contains(Bounds)||
                       preferredClient!=new Size(1120,720)||Math.Abs(Left-screen.WorkingArea.Left-Px(36))>1)
                        throw new Exception("Window placement or preference mismatch");
                    record("PASS restored client="+ClientSize);
                    return 0;
                }
            }
            ShowVersions();
            btnGear.PerformClick();
            WaitForSettings(()=>legacySettings || (preferences!=null && preferences.Ready),20000);
            if(legacySettings)throw new Exception("Fallback");
            if(phase=="enter")
                RunSettingsScript("$('theme').children[1].click();$('corners').children[1].click();$('layout').children[1].click();$('mode').children[1].click();$('save').click()");
            else
                RunSettingsScript("$('mode').children[0].click();$('size').value='1120x720';$('size').dispatchEvent(new Event('change'));$('save').click()");
            WaitForSettings(()=>displayTrial!=null,4000);
            record("trial="+Bounds+" style="+FormBorderStyle);
            RunSettingsScript("$('keep').click()");
            WaitForSettings(()=>displayTrial==null,4000);
            WaitForSettings(()=>RunSettingsScript("!edits().length && !trial")=="true",4000);
            var state=codec.Deserialize<WindowSnapshot>(File.ReadAllText(DisplayPath));
            if(state.full!=(phase=="enter")||!state.english||!state.cyan||!state.round||!state.remember)throw new Exception("Bad persisted state");
            if(phase=="exit" && (state.width!=1120||state.height!=720))throw new Exception("Size not saved");
            btnBack.PerformClick();
            WaitForSettings(()=>preferences==null,3000);
            if(current!=versions)throw new Exception("Wrong navigation stack");
            record("PASS saved="+Bounds+" monitor="+state.monitor+" offset="+state.x+","+state.y);
            return 0;
        }catch(Exception e){record("FAIL "+e);return 1;}
        finally{Close();}
    }
    void ShowPreferences()
    {
        if(preferences!=null) return;
        settingsRestarts=0;
        settingsFault=null;
        unsavedSettings=null;
        unsavedArt=null;
        beforeSettings=current;
        oldCrumb=lblCrumb.Text;
        pendingHomeEntry=current==home?home.ActiveEntry:-1;
        pageFocusBeforeSettings=current.LastFocusedChild;
        MountSettings();
    }
    void MountSettings()
    {
        preferences=new SettingsPage(this);
        preferences.Visible=false;
        host.Controls.Add(preferences);
        ShowPage(preferences);
        SettingsChrome();
        preferences.Start();
    }
    void RequestSettingsBack()
    {
        if(displayTrial!=null) { CancelTrial(); return; }
        if(!preferences.Ready) LeaveSettings();
        else preferences.Post(new {type="back"});
    }
    void LeaveSettings()
    {
        if(preferences==null)return;
        CancelTrial();
        var old=preferences;
        ShowPage(beforeSettings);
        preferences=null;
        unsavedSettings=null;
        unsavedArt=null;
        host.Controls.Remove(old);
        old.Dispose();
        chipVersion.Enabled=true;
        lblCrumb.Text=oldCrumb;
        SetLang(AppState.DetailEnglish);
        SettingsClosed(current);
    }
    internal void SettingsFailed(SettingsPage source,string error,bool recoverable)
    {
        if(source!=preferences||IsDisposed||Disposing)return;
        settingsFault=error;
        Debug.WriteLine(error);
        CancelTrial();
        if(recoverable && current==source && settingsRestarts<2){
            settingsRestarts++;
            MountSettings();
            host.Controls.Remove(source);
            source.Dispose();
            return;
        }
        LeaveSettings();
        legacySettings=true;
        OpenSettings();
        Toast("Settings fallback: "+error);
    }
    Options CurrentOptions()
    {
        return new Options { mode=FormBorderStyle==FormBorderStyle.None?1:0,
            size=preferredClient.Width+"x"+preferredClient.Height,remember=rememberPosition,
            theme=Endfield.Wuling?1:0,corners=Endfield.Radius>0?1:0,layout=HomeUiMode.Layout==HomeLayout.Hardcore?1:0,
            language=AppState.DetailEnglish?1:0,art=Math.Max(0,artFiles.FindIndex(f=>string.Equals(f,HomeBackgroundStore.FileName,StringComparison.OrdinalIgnoreCase))),
            shade=HomeBackgroundStore.Overlay };
    }
    static int OptionInt(Dictionary<string,object> d,string key,int fallback)
    {
        object v;
        if(d==null || !d.TryGetValue(key,out v) || v==null)return fallback;
        if(v is int)return (int)v;
        if(v is long){long l=(long)v;if(l>=int.MinValue && l<=int.MaxValue)return (int)l;}
        if(v is decimal){decimal m=(decimal)v;if(m==decimal.Truncate(m) && m>=int.MinValue && m<=int.MaxValue)return (int)m;}
        if(v is double){double x=(double)v;if(x==Math.Truncate(x) && x>=int.MinValue && x<=int.MaxValue)return (int)x;}
        throw new InvalidDataException("Invalid display settings");
    }
    static bool OptionBool(Dictionary<string,object> d,string key,bool fallback)
    {
        object v;
        if(d==null || !d.TryGetValue(key,out v) || v==null)return fallback;
        if(v is bool)return (bool)v;
        throw new InvalidDataException("Invalid display settings");
    }
    static string OptionString(Dictionary<string,object> d,string key,string fallback)
    {
        object v;
        if(d==null || !d.TryGetValue(key,out v) || v==null)return fallback;
        if(v is string)return (string)v;
        throw new InvalidDataException("Invalid display settings");
    }
    static Options ReadOptions(Dictionary<string,object> payload)
    {
        object settingsObj=null;
        if(payload==null || !payload.TryGetValue("settings",out settingsObj) || settingsObj==null)
            throw new InvalidDataException("Invalid display settings");
        Dictionary<string,object> d=settingsObj as Dictionary<string,object>;
        if(d==null)throw new InvalidDataException("Invalid display settings");
        return new Options {
            mode=OptionInt(d,"mode",0),theme=OptionInt(d,"theme",0),corners=OptionInt(d,"corners",0),
            layout=OptionInt(d,"layout",0),art=OptionInt(d,"art",0),language=OptionInt(d,"language",0),
            shade=OptionInt(d,"shade",0),size=OptionString(d,"size",""),remember=OptionBool(d,"remember",false)
        };
    }
    partial void BroadcastSettingsLanguage(bool en)
    {
        if(preferences!=null && current==preferences)
        {
            SettingsChrome();
            preferences.Post(new {type="language",language=en?1:0});
        }
    }
    internal void SettingsMessage(SettingsPage source,string json)
    {
        if(source!=preferences || current!=source || source.Failed || IsDisposed)return;
        string action; Dictionary<string,object> payload; string errorCode; string envelopeId; long envelopeSeq; bool isV1;
        if(!W104cHostBridge.TryNormalizeClientRequest(json,true,out action,out payload,out errorCode,out envelopeId,out envelopeSeq,out isV1))
        {
            string code=string.IsNullOrEmpty(errorCode)?"CONTRACT_SCHEMA_INVALID":errorCode;
            string detail=code=="ACTION_FORBIDDEN"?"不支持的操作。":"消息格式无效，已拒绝。";
            if(isV1)
                source.Post(W104cHostBridge.BuildBridgeErrorResponse(envelopeId,envelopeSeq,action,code,detail,
                    code=="ACTION_FORBIDDEN"?"action_not_in_allowlist":"invalid_message"));
            else
                source.Post(new {type="error",message=detail,code=code});
            return;
        }
        try
        {
            if(action=="settings.init"){
                artFiles=HomeBackgroundStore.ListFiles();
                artFiles.Insert(0,"");
                var saved=CurrentOptions();
                if(unsavedSettings!=null){
                    int index=artFiles.FindIndex(f=>string.Equals(f,unsavedArt,StringComparison.OrdinalIgnoreCase));
                    unsavedSettings.art=index<0?saved.art:index;
                    unsavedSettings.language=saved.language;
                }
                source.Post(new {type="init",files=artFiles,settings=saved,draft=unsavedSettings,recovered=settingsRestarts>0});
                return;
            }
            if(action=="settings.ready"){source.Ready=true;return;}
            if(!source.Ready)return;
            if(action=="settings.restore"){CancelTrial();return;}
            if(action=="settings.leave"){LeaveSettings();return;}
            if(action!="settings.trial" && action!="settings.apply" && action!="settings.draft")return;
            var opt=ReadOptions(payload);
            Size requested=opt.Parse();
            if(opt.art<0 || opt.art>=artFiles.Count)throw new InvalidDataException("Invalid background");
            if(action=="settings.draft"||action=="settings.trial"){
                if(displayTrial!=null)return;
                unsavedSettings=opt;
                unsavedArt=artFiles[opt.art];
                if(action=="settings.trial")BeginTrial(opt,requested);
                return;
            }
            if(displayTrial!=null){
                if(displayTrial.clock.ElapsedMilliseconds>=15000 || displayTrial.mode!=opt.mode || displayTrial.target!=requested)
                    throw new InvalidOperationException("Display trial expired");
            }else if(opt.mode!=CurrentOptions().mode || (opt.mode==0 && requested!=preferredClient))
                throw new InvalidOperationException("Try the display settings first");
            string error;
            if((opt.art!=CurrentOptions().art || opt.shade!=HomeBackgroundStore.Overlay) &&
               !HomeBackgroundStore.Apply(artFiles[opt.art],opt.shade,out error))throw new IOException(error);
            rememberPosition=opt.remember;
            Endfield.SetPalette(opt.theme==1);
            Endfield.SetRound(opt.corners==1);
            SetHomeLayout(opt.layout==1?HomeLayout.Hardcore:HomeLayout.Briefing);
            ApplyTheme();
            SaveDisplay();
            ThemePreference.Save();
            StopTrial();
            unsavedSettings=null;
            unsavedArt=null;
            source.Post(new {type="saved",settings=CurrentOptions()});
        }
        catch(Exception ex){
            CancelTrial();
            source.Post(new {type="error",message=W104cHostBridge.SettingsFailureMessage(ex)});
        }
    }
}
