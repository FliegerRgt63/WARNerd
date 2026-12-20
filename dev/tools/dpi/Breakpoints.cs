using System;
using System.Windows.Forms;
using System.IO;
using System.Reflection;
using System.Drawing;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Threading;
class Breakpoints {
    static readonly Assembly asm=typeof(AppForm).Assembly;
    static Type program=asm.GetType("Program");
    const BindingFlags hidden=BindingFlags.NonPublic|BindingFlags.Static;
    static AppForm f;
    static object core;
    static int failures;
    static bool simulated;
    static void Metrics(int width,int height){
        var w=(Microsoft.Web.WebView2.Core.CoreWebView2)core;
        string json=width==0?"{}":"{\"width\":"+width+",\"height\":"+height+",\"mobile\":false,\"deviceScaleFactor\":1}";
        var op=w.CallDevToolsProtocolMethodAsync(width==0?"Emulation.clearDeviceMetricsOverride":"Emulation.setDeviceMetricsOverride",json);
        for(int i=0;i<100&&!op.IsCompleted;i++)Wait(50);
        if(!op.IsCompleted)throw new TimeoutException("metrics");
        op.GetAwaiter().GetResult();
        simulated=width!=0;
        Wait(120);
    }
    static void Note(string text){ File.AppendAllText(Path.Combine(Application.StartupPath,"edges.log"),DateTime.Now.ToString("HH:mm:ss.fff")+" "+text+Environment.NewLine); }
    static void Verify(bool ok,string label){if(!ok){Note("FAIL "+label);failures++;}}
    static void Wait(int ms){
        var watch=Stopwatch.StartNew();do{Application.DoEvents(); Thread.Sleep(8);}while(watch.ElapsedMilliseconds<ms);
    }
    static string Eval(string expression){
        var task=(Task<string>)core.GetType().GetMethod("ExecuteScriptAsync").Invoke(core,new object[]{"(()=>{"+expression+"})()"});
        for(int j=0;!task.IsCompleted&&j<100;j++)Wait(50);
        if(!task.IsCompleted)throw new TimeoutException("eval");
        if(task.Result=="null" && expression.StartsWith("return inner"))throw new InvalidOperationException("WebView returned null: "+expression);
        return task.Result;
    }
    static bool Until(string expression,int ticks){
        for(int i=0;i<ticks;i++){if(Eval(expression)=="true")return true;Wait(100);}return false;
    }
    static void Attach(string page){
        Wait(500);
        for(int j=0;j<900;j++){
            if(page=="patch"&&!f.PatchReadyForShot()&&!f.PatchRunningForShot()){
                string status="patch FAILED status="+f.PatchStatusForShot();
                Note(status);
                throw new InvalidOperationException(status);
            }
            var web=(Control)program.GetMethod("FindBrowser",hidden).Invoke(null,new object[]{f.CurrentPageForTest});
            if(web!=null){
                core=web.GetType().GetProperty("CoreWebView2").GetValue(web,null);
                if(core!=null) ((Microsoft.Web.WebView2.Core.CoreWebView2)core).ProcessFailed-=OnFailure;
                if(core!=null) ((Microsoft.Web.WebView2.Core.CoreWebView2)core).ProcessFailed+=OnFailure;
                if(core!=null && (page!="patch"||f.PatchReadyForShot()) &&
                   Eval("return !!document.querySelector('"+(page=="unit"?"[data-toggle-card]":page=="compare"?"[data-mode]":page=="deck"?"#hNewDeck":"#mainScroll")+"')")=="true"){
                    Note(page+" ready dpi="+f.DeviceDpi+" zoom="+web.GetType().GetProperty("ZoomFactor").GetValue(web,null));
                    return;
                }
            }
            Wait(100);
        }
        throw new TimeoutException(page=="patch"?page+" status="+f.PatchStatusForShot():page);
    }
    static void OnFailure(object sender,Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedEventArgs e){
        Note("FAIL WebView2 "+e.ProcessFailedKind+" "+e.Reason+" exit="+e.ExitCode); failures++;
    }
    static void Resize(int target,int h){
        if(simulated)Metrics(0,0);
        for(int i=0;i<4;i++){
            int dw=target-int.Parse(Eval("return innerWidth")),dh=h-int.Parse(Eval("return innerHeight"));
            if(dw==0&&dh==0)break;
            f.ClientSize=new Size(f.ClientSize.Width+(int)Math.Round(dw*f.DeviceDpi/96.0),f.ClientSize.Height+(int)Math.Round(dh*f.DeviceDpi/96.0));
            Wait(140);
        }
        Wait(70);
        int actual=int.Parse(Eval("return innerWidth"));
        if(actual!=target){
            Note("native width "+actual+"; supplementing CSS target "+target+" by renderer emulation");
            Metrics(target,h);
        }
    }
    static void Inspect(string label,int width){
        string result=Eval(@"const q=s=>document.querySelector(s),r=x=>x.getBoundingClientRect(),d=document.documentElement;
          const controls=[...document.querySelectorAll('button,select,input')].filter(x=>{let b=r(x);return b.height>0&&b.width>0&&b.top>=0&&b.top<innerHeight&&(b.left< -1||b.right>innerWidth+1)&&!x.closest('[hidden]')});
          const m=q('#mainScroll'),hero=q('.vs-hero'),bal=q('.balance-box'),tabs=q('.view-tabs');
          if(bal&&tabs&&r(bal).right>r(tabs).left+1&&r(bal).bottom>r(tabs).top+1&&r(tabs).bottom>r(bal).top+1) controls.push(bal);
          const cols=hero?getComputedStyle(hero).gridTemplateColumns.split(' ').length:0;
          const modal=q('.modal-backdrop.open .modal-foot');
          const reachable=!modal||[...modal.querySelectorAll('button')].every(b=>{let z=r(b);return z.top>=0&&z.bottom<=innerHeight+1&&b.contains(document.elementFromPoint(z.x+z.width/2,z.y+z.height/2))});
          return {ok:innerWidth==="+width+@" && d.scrollWidth<=innerWidth+1 && document.body.scrollWidth<=innerWidth+1 && reachable && (!m||innerHeight-r(m).top>=120) && (!hero||(innerWidth<=980?cols===1:cols>1)),
          w:innerWidth,h:innerHeight,dpr:devicePixelRatio,overflow:d.scrollWidth-innerWidth,clipped:controls.slice(0,3).map(x=>x.id||x.className),cols,reachable,report:m?Math.round(innerHeight-r(m).top):null}");
        Note(label+(simulated?" simulated ":" native ")+result); Verify(result.Contains("\"ok\":true")&&result.Contains("\"clipped\":[]"),label);
    }
    static void Modal(string id,string tag,int width){
        Eval("document.getElementById('"+id+"').click()");
        Wait(100);
        Verify(Eval("return !!document.querySelector('.modal-backdrop.open .modal-foot button')")=="true",tag+" footer");
        Inspect(tag,width);
        Eval("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");
    }
    static void Matrix(string page,int[] widths){
        foreach(bool en in new[]{false,true}){
            f.SetLanguageForTest(en); f.SetPaletteForShot(!en); Wait(450);
            foreach(int bp in widths)foreach(int delta in new[]{1,0,-1}){
                int width=bp+delta; Resize(width,394);
                string label=page+"-"+(en?"en":"zh")+"-"+width;
                Inspect(label,width);
                if(page=="deck"){
                    Modal("hNewDeck",label+"-new",width);
                    Modal("hImport",label+"-import",width);
                }
                if(page=="compare"&&delta!=0){
                    var mode=delta==1?"same":"cross";
                    Eval("document.querySelector('[data-mode="+mode+"]').click()");
                    bool changed=Until("const a=window.__warnerdCompare.getState();return !!(a.idA&&a.idB&&a.mode==='"
                        +mode+"'&&document.querySelector('.active[data-mode="+mode+"]')&&document.querySelector('.vs-hero'))",100);
                    Verify(changed,label+" switch "+mode);
                    Inspect(label+"-"+mode,width);
                    Eval("let s=document.getElementById('pageScroll');s.scrollTop=s.scrollHeight");
                    Wait(130);
                    Verify(Eval("let b=document.querySelector('#btnScrollTop');if(!b||!b.offsetWidth)return false;let r=b.getBoundingClientRect();b.click();return r.right<=innerWidth+1&&r.top>=0")=="true",label+" sticky");
                    Eval("document.getElementById('pageScroll').scrollTop=0");
                }
                if(page=="patch"){
                    var menu=Eval(@"let b=document.getElementById('btnExport');b.click();
                      let buttons=[...document.querySelectorAll('[data-exp]')],details=buttons.map(x=>{
                        x.focus();x.scrollIntoView({block:'nearest'});let r=x.getBoundingClientRect(),z=document.elementFromPoint(r.x+r.width/2,r.y+r.height/2);
                        return {y:Math.round(r.top),bottom:Math.round(r.bottom),hit:!!(r.width&&r.top>=0&&r.bottom<=innerHeight+1&&r.left>=0&&r.right<=innerWidth+1&&x.contains(z))}});
                      document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}));return {pass:details.length===3&&details.every(x=>x.hit)&&document.activeElement===b,details}");
                    Note(label+" export "+menu);
                    Verify(menu.Contains("\"pass\":true"),label+" export");
                }
            }
        }
        if(simulated)Metrics(0,0);
    }
    static void PatchActions(){
        Resize(946,394);
        Inspect("patch-en-946",946);
        var pick=Eval(@"let q=s=>document.querySelector(s),before=q('#rcVerText').innerText,old=q('#valOld').innerText;
            q('#btnOld').click();
            let next=[...document.querySelectorAll('#pickerOld [data-pick-id]')].find(x=>x.dataset.pickId&&x.dataset.pickId!==old&&x.dataset.pickId!==q('#valNew').innerText);
            if(!next)return false;
            next.scrollIntoView({block:'nearest'});next.click();q('#btnExport').click();
            const ok=q('#valOld').innerText!==old&&q('#rcVerText').innerText===before&&q('#expTarget').innerText.includes(old);
            document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}));q('#btnOld').click();
            [...document.querySelectorAll('#pickerOld [data-pick-id]')].find(x=>x.dataset.pickId===old).click();return ok");
        Verify(pick=="true","patch stale export "+pick);
        if(pick!="true" || Eval(@"const s=window.__R10__.getState();
            return !s.stale && s.phase==='ready' && !!s.loadedOld && !!s.loadedNew &&
                s.oldVer===s.loadedOld && s.newVer===s.loadedNew;")!="true")
            throw new InvalidOperationException("patch default report not restored");
        Note("D02 default report restored after stale export check");
        BindScrollReport();
        ProbeDeepLink();
        f.SetVersion("20261209v1_Stable",false);
    }

    // Only the deep-link fixture is pinned. The export probe above uses the default pair.
    const string ScrollPair = "const oldId='20260827v1_stable', newId='20261209v1_Stable';";
    const string ScrollIdentity = ScrollPair + @"
        const s=window.__R10__.getState();
        const bound=s.phase==='ready' && !s.stale && s.lang==='en' &&
            s.oldVer===oldId && s.newVer===newId && s.loadedOld===oldId && s.loadedNew===newId;";

    static void BindScrollReport(){
        string started=Eval(ScrollPair+@"
            function choose(side,id){
                const button=document.getElementById('btn'+side);
                if(!button || button.disabled)return false;
                button.click();
                const items=document.querySelectorAll('#picker'+side+' [data-pick-id]');
                const item=Array.from(items).find(x=>x.dataset.pickId===id);
                if(!item || item.disabled)return false;
                item.scrollIntoView({block:'nearest'});
                item.click();
                return document.getElementById('val'+side).textContent===id;
            }
            if(!choose('Old',oldId)||!choose('New',newId))return false;
            const gen=document.getElementById('btnGenerate');
            if(!gen || gen.disabled)return false;
            gen.click();
            return window.__R10__.getState().phase==='loading';");
        if(started!="true")throw new InvalidOperationException("D02 stable pair unavailable or generation not started");
        var timer=Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<90000){
            string result=Eval(ScrollIdentity+@"
                if(s.phase==='loading')return 'WAIT';
                if(!bound)return 'MISMATCH';
                return s.loadedOld+' -> '+s.loadedNew;").Trim('"');
            if(result=="MISMATCH" || result=="null")throw new InvalidOperationException("D02 loaded report mismatch");
            if(result!="WAIT" && f.PatchReadyForShot()){
                Note("D02 loaded="+result);
                if(Eval(@"const tab=document.querySelector('[data-view=unit]');
                    tab.click();return tab.classList.contains('on');")!="true")
                    throw new InvalidOperationException("D02 unit view unavailable");
                return;
            }
            Wait(100);
        }
        throw new TimeoutException("D02 stable report");
    }

    // Re-enter WebView between steps so scroll, animation frames and ResizeObserver can run.
    // Only act on the third identical layout sample. Check the live offset before clicking.
    static void ProbeDeepLink(){
        const string sample=ScrollIdentity+@"
            const m=document.getElementById('mainScroll');
            const count=document.getElementById('cntUnit').textContent.trim();
            const view=window.__PATCH_APP__.getState();
            if(!bound || view.synthetic!==false || view.view!=='unit' || view.unitScrollerTotal!==Number(count)
               || !m || !m.querySelector('#virtViewport') || !/^[1-9]\d*$/.test(count)
               || innerWidth!==946 || innerHeight!==394 || m.clientHeight<=0)return 'INVALID';
            const top=m.scrollTop, h=m.clientHeight, content=m.scrollHeight, max=content-h;
            const links=m.querySelectorAll('[data-open-unit]');
            const key=[count,h,content,top,links.length].join(',');
            const reply=(status,id='')=>[status,key,max,id].join('|');
            if(key!==previous)return reply('WAIT');
            if(top>=1000 && max>=1000){
                const r=m.getBoundingClientRect();
                for(const link of links){
                    const b=link.getBoundingClientRect(), x=b.left+b.width/2, y=b.top+b.height/2;
                    if(b.width<=0 || b.height<=0 || x<=r.left || x>=r.right || y<=r.top || y>=r.bottom)continue;
                    const hit=document.elementFromPoint(x,y);
                    if(!hit || !link.contains(hit))continue;
                    const id=link.dataset.openUnit;
                    if(!id || !id.startsWith('Unit_') || id.length<=5)return reply('INVALID');
                    hit.click();
                    return reply('CLICK',id);
                }
            }
            if(top>=max-0.5)return reply(top<1000?'SHORT':'MISS');
            m.scrollTop=Math.min(max,top+Math.max(h-20,80));
            return reply('STEP');";
        var timer=Stopwatch.StartNew();
        string previous="", last="";
        int steps=0;
        while(steps<240 && timer.ElapsedMilliseconds<60000){
            string[] p=Eval("const previous='"+previous+"';"+sample).Trim('"').Split('|');
            if(p.Length!=4 || !System.Text.RegularExpressions.Regex.IsMatch(p[1],@"^\d+,\d+,\d+,\d+(\.\d+)?,\d+$"))
                throw new InvalidOperationException("D02 invalid report, geometry or count");
            if(p[0]=="WAIT"){
                previous=last==p[1]?p[1]:"";
                last=p[1];
                Wait(45);
                continue;
            }
            string[] values=p[1].Split(',');
            string metrics=" units="+values[0]+" clientHeight="+values[1]+" scrollHeight="+values[2]+
                " maxScroll="+p[2]+" scrollTop="+values[3]+" steps="+steps;
            if(steps==0 || p[0]!="STEP")Note("D02 "+p[0]+metrics);
            if(p[0]=="STEP"){
                previous=last="";
                steps++;
                Wait(45);
                continue;
            }
            string id=p[3];
            bool clicked=p[0]=="CLICK" && id.StartsWith("Unit_",StringComparison.Ordinal) && id.Length>5 &&
                double.Parse(values[3],System.Globalization.CultureInfo.InvariantCulture)>=1000 && int.Parse(p[2])>=1000;
            if(!clicked)throw new InvalidOperationException("D02 deep scroll or visible hit failed");
            // Preserve the existing verify-edges marker without recording a unit identifier.
            Note("patch requested="+id.Substring(0,5)+"[redacted]");
            bool detail=false,selected=false;
            int confirmed=0;
            for(int i=0;i<120;i++){
                detail=f.UnitPageForTest!=null && f.CurrentPageForTest==f.UnitPageForTest;
                selected=detail && f.UnitPageForTest.DebugState().Contains("selected="+id+" ");
                confirmed=selected?confirmed+1:0;
                if(confirmed==3)break;
                Wait(100);
            }
            selected=confirmed==3;
            Note("D02 click="+clicked+" detail="+detail+" selected="+selected);
            Verify(clicked && detail && selected,"patch scroll to detail");
            return;
        }
        throw new TimeoutException("D02 scroll did not settle or step limit reached");
    }

    static void DeckActions(){
        Resize(946,394);
        Eval("document.getElementById('hNewDeck').click(); document.querySelector('[data-pick-div]').click();document.getElementById('mConfirm').click()");
        if(!Until("return !!document.querySelector('#poolBody [data-add-unit]')",160)){Verify(false,"empty pool");return;}
        var add=Eval(@"const choose=()=>[...document.querySelectorAll('#poolBody [data-add-unit]')].filter(x=>!x.disabled&&x.textContent.includes('Add'));
          let b=choose().find(x=>/^[1-3]\/\d+$/.test(x.parentElement.querySelector('.pack-badge').innerText.trim()));
          if(!b)return {pass:false,why:'no target'};
          const key=b.dataset.addUnit, n=parseInt(b.parentElement.querySelector('.pack-badge').innerText);
          const lookup=()=>choose().find(x=>x.dataset.addUnit===key);
          for(let i=0;i<n;i++){b=lookup();if(!b)break;b.scrollIntoView({block:'center'});b.click()}
          const full=window.__warnerdDeck.getState().cardCount,hidden=!lookup();
          const rm=document.querySelector('[data-rm-card]');if(rm){rm.scrollIntoView({block:'center'});rm.click()}
          return {pass:full===n&&hidden&&!!lookup()&&window.__warnerdDeck.getState().cardCount===n-1,full,n,hidden,restored:!!lookup()}");
        Note("deck cap "+add);Verify(add.Contains("\"pass\":true"),"deck cap");
        Eval("window.__warnerdDeck.openExport()");
        Wait(500);
        Verify(Eval("return !!document.querySelector('#mDone')")=="true","export button");
        Inspect("deck-export",946);
        Eval("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");
    }
    static void Run(){
        using(f=new AppForm()){
            program.GetMethod("ShowHeadless",hidden).Invoke(null,new object[]{f});
            f.MinimumSize=Size.Empty; f.SetVersion("20261209v1_Stable",false);
#if D02_TARGETED
            // Isolated developer build only. No runtime option can reduce the full suite.
            f.SetLanguageForTest(true);
            f.SetPaletteForShot(false);
            f.ShowSection(2);
            Wait(600);
            f.GeneratePatchForShot();
            Attach("patch");
            PatchActions();
#else
            f.ShowSection(0);Wait(450);f.UnitPageForTest.DebugSelectUnit("Unit_M1A1_Abrams_US");
            Attach("unit");Matrix("unit",new[]{980,820,640});
            f.ShowCompare("Unit_M1A1_Abrams_US");Attach("compare");Matrix("compare",new[]{1160,980,780});
            f.ShowSection(2);Wait(600);f.GeneratePatchForShot();Attach("patch");Matrix("patch",new[]{1180,980,960});PatchActions();
            f.ShowSection(1);Attach("deck");Matrix("deck",new[]{1020,780});DeckActions();
#endif
            f.Close();
        }
    }
    internal static int Versions(){
        using(f=new AppForm()){
            program.GetMethod("ShowHeadless",hidden).Invoke(null,new object[]{f});
            f.MinimumSize=Size.Empty;
            f.ShowVersions();Wait(500);
            var page=f.VersionPageForTest;
            foreach(bool en in new[]{false,true}){
                f.SetLanguageForTest(en);f.SetPaletteForShot(en);
                foreach(var size in new[]{new Size(1280,780),new Size(1260,640),new Size(946,478)}){
                    f.ClientSize=new Size((size.Width*f.DeviceDpi+48)/96,(size.Height*f.DeviceDpi+48)/96);
                    Wait(300);
                    string tag="archive-"+size.Width+(en?"-en":"-zh");
                    var list=(ListView)page.GetType().GetField("list",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(page);
                    var last=list.Items[list.Items.Count-1];last.EnsureVisible();last.Selected=true;last.Focused=true;Wait(160);
                    var rect=last.Bounds;
                    Verify(list.GetItemAt(15,rect.Top+rect.Height/2)==last&&rect.Bottom<=list.ClientSize.Height+1,tag+" last");
                    int width=0;foreach(ColumnHeader h in list.Columns)width+=h.Width;
                    Verify(Math.Abs(width-list.ClientSize.Width)<=1,tag+" columns");
                    foreach(Control b in page.Controls)if(b.Visible&&b is Button)
                        Verify(page.ClientRectangle.Contains(b.Bounds)&&page.GetChildAtPoint(new Point(b.Left+b.Width/2,b.Top+b.Height/2))==b,tag+" "+b.Text);
                    Note(tag+" "+page.DebugMetrics()+" "+page.DebugState());
                    Program.Shot(f,Path.Combine(Application.StartupPath,"shots",tag+".png"));
                }
            }
            f.Close();
        }
        Note("failures="+failures);return failures==0?0:1;
    }
    internal static int Dialogs(){
        var rows=new System.Collections.Generic.List<DivisionItem>();
        for(int i=0;i<35;i++)rows.Add(new DivisionItem{Id="Demo"+i,En="Sample Division "+i,Zh="测试师团 "+i,Country="DE",MaxAP=50});
        foreach(bool confirm in new[]{false,true})
        foreach(string kind in new[]{"division","code","background"}){
            using(Form d=kind=="division"?(Form)new DivisionPickerForm(rows,"Demo0"):kind=="code"?(Form)new DeckCodeDialog("代码"):new HomeBackgroundForm()){
                d.Opacity=0;d.ShowInTaskbar=false;
                d.StartPosition=FormStartPosition.Manual;
                var wa=Screen.PrimaryScreen.WorkingArea;
                d.Location=new Point(wa.Right-50,wa.Bottom-50);
                d.Show();Wait(250);
                string tag=kind+(confirm?"-ok":"-cancel");
                Verify(Screen.FromHandle(d.Handle).WorkingArea.Contains(d.Bounds),tag+" screen");
                Note(tag+" dpi="+d.DeviceDpi+" bounds="+d.Bounds);
                foreach(Control c in d.Controls){
                    if(c is TextBox && kind=="code")c.Text="demo";
                    if(c is ListBox){
                        var list=(ListBox)c;
                        list.SelectedIndex=list.Items.Count-1;
                        var r=list.GetItemRectangle(list.SelectedIndex);
                        Verify(list.IndexFromPoint(10,r.Top+r.Height/2)==list.SelectedIndex,tag+" last item");
                    }
                    Verify(d.ClientRectangle.Contains(c.Bounds),tag+" outside "+c.Bounds);
                    foreach(Control o in d.Controls)if(o!=c&&o.Visible&&c.Bounds.IntersectsWith(o.Bounds))
                        Verify(false,tag+" overlap "+c.Bounds+" "+o.Bounds);
                }
                Wait(180);
                Program.Shot(d,Path.Combine(Application.StartupPath,"shots",tag+".png"));
                if(kind=="division"){
                    var picker=(DivisionPickerForm)d;
                    picker.SetQuery("Demo34");
                    var e=new KeyEventArgs(confirm?Keys.Enter:Keys.Escape);
                    typeof(DivisionPickerForm).GetMethod("TxtKeyDown",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(d,new object[]{null,e});
                    Verify(!d.Visible&&(confirm?picker.Selected!=null&&picker.Selected.Id=="Demo34":picker.Selected==null),tag);
                }else{
                    (confirm?d.AcceptButton:d.CancelButton).PerformClick();
                    Wait(160);
                    Verify(!d.Visible&&d.DialogResult==(confirm?DialogResult.OK:DialogResult.Cancel),tag);
                }
            }
        }
        Note("failures="+failures);return failures==0?0:1;
    }
    internal static int Audit(){
        try{Run();}catch(Exception e){Note(e.ToString());failures++;}
        Note("failures="+failures);return failures==0?0:1;
    }
}
