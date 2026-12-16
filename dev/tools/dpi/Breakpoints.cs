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
        Eval("document.querySelector('[data-view=unit]').click()");
        Wait(400);
        string clickProbe=Eval(@"let m=document.getElementById('mainScroll');
            if(!m)return 'ERROR|0|0|';
            const r=m.getBoundingClientRect();
            const max=Math.max(0,Math.round(m.scrollHeight-m.clientHeight));
            const step=Math.max(m.clientHeight-20,80);
            while(m.scrollTop<1000){
              const prev=m.scrollTop;
              m.scrollTop=Math.min(prev+step,max);
              m.getBoundingClientRect();
              if(m.scrollTop<=prev)break;
            }
            if(m.scrollTop<1000)return 'SHORT|'+Math.round(m.scrollTop)+'|'+max+'|';
            for(let pass=0;pass<240;pass++){
              if(m.scrollTop>=1000){
                for(const x of m.querySelectorAll('[data-open-unit]')){
                  let b=x.getBoundingClientRect(),y=b.y+b.height/2,z=document.elementFromPoint(b.x+b.width/2,y);
                  if(y>r.top&&y<r.bottom&&x.contains(z)){
                    const uid=x.dataset.openUnit,clickedAt=Math.round(m.scrollTop);
                    z.click();
                    return 'CLICK|'+clickedAt+'|'+max+'|'+uid;
                  }
                }
              }
              if(m.scrollTop>=max-1)break;
              m.scrollTop=Math.min(m.scrollTop+step,max);
              m.getBoundingClientRect();
            }
            return 'MISS|'+Math.round(m.scrollTop)+'|'+max+'|';").Trim('"');
        string[] probe=clickProbe.Split('|');
        string id=probe.Length>=4?probe[3].Trim():"";
        int clickedScroll=0,maxScroll=0;
        if(probe.Length>=3){int.TryParse(probe[1],out clickedScroll);int.TryParse(probe[2],out maxScroll);}
        Note("patch scroll probe="+(probe.Length>0?probe[0]:"INVALID")+" requested="+id+" scrollTop="+clickedScroll+" maxScroll="+maxScroll);
        for(int i=0;i<120&&f.CurrentPageForTest!=f.UnitPageForTest;i++)Wait(100);
        Wait(400);
        Verify(probe.Length>0&&probe[0]=="CLICK"&&clickedScroll>=1000&&maxScroll>=1000&&id.Length>3&&f.CurrentPageForTest==f.UnitPageForTest&&f.UnitPageForTest.DebugState().Contains("selected="+id+" "),"patch scroll to detail");
        f.SetVersion("20261209v1_Stable",false);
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
            f.ShowSection(0);Wait(450);f.UnitPageForTest.DebugSelectUnit("Unit_M1A1_Abrams_US");
            Attach("unit");Matrix("unit",new[]{980,820,640});
            f.ShowCompare("Unit_M1A1_Abrams_US");Attach("compare");Matrix("compare",new[]{1160,980,780});
            f.ShowSection(2);Wait(600);f.GeneratePatchForShot();Attach("patch");Matrix("patch",new[]{1180,980,960});PatchActions();
            f.ShowSection(1);Attach("deck");Matrix("deck",new[]{1020,780});DeckActions();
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
