using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;

static partial class Program
{
    static WebView2 FindBrowser(Control parent)
    {
        if (!parent.Visible) return null;
        if (parent is WebView2) return (WebView2)parent;
        foreach(Control child in parent.Controls) {
            var match=FindBrowser(child);
            if(match!=null)return match;
        }
        return null;
    }

    static int HomeAudit()
    {
        string log=Path.Combine(Application.StartupPath,"home-dpi.log");
        int errors=0;
        using(var f=new AppForm()){
            ShowHeadless(f);
            f.MinimumSize=Size.Empty;
            foreach(var layout in new[]{HomeLayout.Briefing,HomeLayout.Hardcore})
            foreach(bool english in new[]{false,true}){
                HomeUiMode.Layout=layout;
                var home=f.HomePageForTest;
                home.SetLayout();
                f.ShowHome();
                f.SetPaletteForShot(english);
                f.SetLanguageForTest(english);
                foreach(var size in new[]{new Size(1280,780),new Size(1260,640),new Size(946,478)}){
                    f.ClientSize=new Size((size.Width*f.DeviceDpi+48)/96,(size.Height*f.DeviceDpi+48)/96);
                    Pump(160);
                    string tag=layout+"-"+size.Width+(english?"-en":"-zh");
                    int count=0;
                    foreach(Control child in home.Controls){
                        if(!child.Visible)continue;
                        count++;
                        var r=child.Bounds;
                        if(!home.ClientRectangle.Contains(r)||home.GetChildAtPoint(new Point(r.Left+r.Width/2,r.Top+r.Height/2))!=child){
                            errors++; Log(log,tag+" unreachable "+r);
                        }
                        foreach(Control other in home.Controls)
                            if(other!=child&&other.Visible&&r.IntersectsWith(other.Bounds)){errors++;Log(log,tag+" overlap "+r);}
                    }
                    if(count!=(layout==HomeLayout.Briefing?8:4))errors++;
                    Log(log,tag+" size="+home.ClientSize+" controls="+count);
                    Shot(f,Path.Combine(Application.StartupPath,"shots",tag+".png"));
                }
            }
            f.Close();
        }
        Log(log,"errors="+errors);
        return errors==0?0:1;
    }

    static int ViewportAudit()
    {
        string log=Path.Combine(Application.StartupPath,"viewport.log");
        int errors=0;
        try {
            using(var f=new AppForm()){
                ShowHeadless(f);
                f.MinimumSize=Size.Empty;
                f.SetVersion("20261209v1_Stable",false);
                foreach(string page in new[]{"unit","compare","deck","patch"}){
                    if(page=="unit"){f.ShowSection(0);Pump(450);f.UnitPageForTest.DebugSelectUnit("Unit_M1A1_Abrams_US");}
                    if(page=="compare")f.ShowCompare("Unit_M1A1_Abrams_US");
                    if(page=="deck")f.ShowSection(1);
                    if(page=="patch"){f.ShowSection(2);Pump(600);f.GeneratePatchForShot();}
                    bool ready=false;
                    bool failedFast=false;
                    for(int i=0;i<900&&!ready;i++){
                        Pump(100);
                        ready=page=="unit"?f.UnitPageForTest.WebReadyForShot:page=="compare"?f.ComparePageForTest.WebReadyForShot:page=="deck"?f.DeckPageForTest.WebReadyForShot:f.PatchReadyForShot();
                        if(page=="patch"&&!ready&&!f.PatchRunningForShot()){Log(log,"patch FAILED status="+f.PatchStatusForShot());errors++;failedFast=true;break;}
                    }
                    var browser=FindBrowser(f.CurrentPageForTest);
                    if(!ready||browser==null){if(!failedFast)Log(log,page+" NOT READY status="+(page=="patch"?f.PatchStatusForShot():""));errors++;continue;}
                    browser.CoreWebView2.ProcessFailed+=(s,e)=>{Log(log,"WebView2 "+e.ProcessFailedKind+" "+e.Reason+" exit="+e.ExitCode);errors++;};
                    if(page=="unit"){
                        var roster=f.UnitPageForTest;
                        roster.DebugFilter("Marder",null,null);
                        Pump(400);
                        f.Height+=roster.PartialHeightAdjustment;
                        Pump(300);
                        // WinForms/DPI non-client rounding can leave a small residual overflow.
                        // Calibrate the form height to the audit's intended two-pixel overflow without relaxing its assertion.
                        for(int tune=0;tune<8;tune++){
                            var dm=System.Text.RegularExpressions.Regex.Match(roster.DebugState(),@"\bmax=(\d+)");
                            if(!dm.Success)break;
                            int mx=int.Parse(dm.Groups[1].Value);if(mx==2)break;
                            f.Height+=(mx-2);Pump(300);
                        }
                        Log(log,"Marder "+roster.AuditPartialClick());
                        Pump(500);
                        var toggle=browser.CoreWebView2.ExecuteScriptAsync(@"(()=>{
                          const head=()=>document.querySelector('[data-toggle-card]');
                          if(!head())return false;
                          const card=()=>head().closest('.card').classList.contains('collapsed');
                          const before=card();head().click();const changed=card()!==before;head().click();
                          return changed && card()===before;
                        })()");
                        for(int j=0;j<100&&!toggle.IsCompleted;j++)Pump(50);
                        if(!toggle.IsCompleted||toggle.Result!="true")errors++;
                        Log(log,"fold-toggle="+(toggle.IsCompleted?toggle.Result:"timeout"));
                        roster.DebugClearFilters();
                        roster.DebugSelectUnit("Unit_M1A1_Abrams_US");
                    }
                    foreach(bool en in new[]{false,true}){
                        f.SetPaletteForShot(en); f.SetLanguageForTest(en);
                        foreach(var size in new[]{new Size(1280,780),new Size(1260,640),new Size(1120,600),new Size(946,478)}){
                            f.ClientSize=new Size((int)Math.Round(size.Width*f.DeviceDpi/96.0),(int)Math.Round(size.Height*f.DeviceDpi/96.0));
                            Pump(450);
                            string tag=page+"-"+size.Width+(en?"-en":"-zh");
                            if(page=="unit"){
                                Log(log,tag+" "+f.UnitPageForTest.AuditRosterHits());
                            }
                            var core=browser.CoreWebView2;
                            var t=core.ExecuteScriptAsync(@"(()=>{let d=document.documentElement,b=document.body;return {w:innerWidth,h:innerHeight,dpr:devicePixelRatio,overflow:Math.max(d.scrollWidth,b.scrollWidth)>innerWidth+1,blank:b.innerText.trim().length<20,cut:[...document.querySelectorAll('button,input,select')].filter(x=>{let r=x.getBoundingClientRect();return r.width&&r.height&&r.top>=0&&r.top<innerHeight&&(r.right>innerWidth+2||r.left< -2)}).slice(0,6).map(x=>x.id||x.className)}})()");
                            for(int j=0;j<100&&!t.IsCompleted;j++)Pump(50);
                            if(!t.IsCompleted)throw new TimeoutException(tag);
                            Log(log,tag+" z="+browser.ZoomFactor+" "+t.Result);
                            if(page=="patch"){
                                var bars=core.ExecuteScriptAsync(@"(()=>{const box=s=>document.querySelector(s).getBoundingClientRect(),a=box('.balance-box'),b=box('.view-tabs');return a.right<=b.left+1||a.bottom<=b.top+1||b.bottom<=a.top+1})()");
                                for(int j=0;j<100&&!bars.IsCompleted;j++)Pump(50);
                                if(!bars.IsCompleted||bars.Result!="true"){Log(log,tag+" KPI collision or timeout");errors++;}
                                var a=core.ExecuteScriptAsync("(()=>{let r=document.getElementById('mainScroll').getBoundingClientRect();return Math.floor(Math.min(innerHeight,r.bottom)-Math.max(0,r.top))})()");
                                for(int j=0;j<100&&!a.IsCompleted;j++)Pump(50);
                                if(!a.IsCompleted)throw new TimeoutException(tag);
                                Log(log,tag+" visibleReport="+a.Result);
                                if(int.Parse(a.Result)<130)errors++;
                                var menu=core.ExecuteScriptAsync(@"(()=>{
                                  const by=id=>document.getElementById(id), b=by('dlcBtn'), p=by('dlcPanel'), m=by('mainScroll');
                                  m.scrollTop=m.scrollHeight;
                                  b.click();
                                  const first=p.querySelector('input'), last=by('dlcClearBtn'), r=p.getBoundingClientRect(), q=b.getBoundingClientRect();
                                  const entered=first && document.activeElement===first;
                                  last.focus(); last.scrollIntoView({block:'nearest'});
                                  const end=last.getBoundingClientRect();
                                  last.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape', bubbles:true}));
                                  m.scrollTop=0;
                                  return {pass:!!entered && r.top>=0 && r.bottom<=innerHeight && (r.bottom<=q.top || r.top>=q.bottom)
                                    && end.bottom<=r.bottom+1 && end.top>=r.top-1 && document.activeElement===b && !p.offsetHeight,
                                    y:r.y,height:r.height,end:end.bottom,outer:document.querySelector('.app').scrollHeight-innerHeight};
                                })()");
                                for(int j=0;j<100&&!menu.IsCompleted;j++)Pump(50);
                                if(!menu.IsCompleted)throw new TimeoutException(tag);
                                Log(log,tag+" menu="+menu.Result);
                                if(!menu.Result.Contains("\"pass\":true"))errors++;
                                Pump(180);
                            }
                            if(!t.Result.Contains("\"overflow\":false")||!t.Result.Contains("\"blank\":false")||browser.ZoomFactor!=1)errors++;
                            if(size.Width==946||size.Width==1260){
                                using(var s=new MemoryStream()){
                                    var c=core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,s);
                                    for(int j=0;j<100&&!c.IsCompleted;j++)Pump(50);
                                    if(!c.IsCompleted||c.IsFaulted||s.Length<1000)throw new IOException(tag);
                                    File.WriteAllBytes(Path.Combine(Application.StartupPath,"shots",tag+".png"),s.ToArray());
                                    if(page=="unit"){
                                        var bounds=f.UnitPageForTest.WebBoundsForShot();
                                        Shot(f,Path.Combine(Application.StartupPath,"shots",tag+"-composite.png"),s.ToArray(),bounds);
                                    }
                                }
                            }
                        }
                    }
                }
                f.Close();
            }
        }catch(Exception ex){Log(log,ex.ToString());errors++;}
        Log(log,"errors="+errors);
        return errors==0?0:1;
    }
}
