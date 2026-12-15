const {spawn}=require('child_process'),fs=require('fs'),path=require('path'),{pathToFileURL}=require('url')
const temp=process.env.TEMP,dir=fs.mkdtempSync(path.join(temp,'warnqa-'))
const chrome=spawn('C:/Program Files/Google/Chrome/Application/chrome.exe',['--headless=new','--disable-gpu','--remote-debugging-port=0','--no-first-run','--user-data-dir='+dir,'about:blank'],{windowsHide:true,stdio:'ignore'})
const delay=n=>new Promise(r=>setTimeout(r,n))
;(async()=>{
const f=path.join(dir,"DevToolsActivePort")
for(let i=0;i<100&&!fs.existsSync(f);i++)await delay(100)
const port=fs.readFileSync(f,'utf8').split('\n')[0].trim()
const page=(await (await fetch('http://127.0.0.1:'+port+'/json/list')).json()).find(x=>x.type==='page')
const ws=new WebSocket(page.webSocketDebuggerUrl)
await new Promise(r=>ws.onopen=r)
let seq=0,callbacks={}
ws.onmessage=e=>{const m=JSON.parse(e.data);if(m.id)callbacks[m.id](m.result);if(m.method==='Runtime.exceptionThrown') console.error('ERROR',m.params.exceptionDetails.exception.description)}
const send=(method,params={})=>new Promise(res=>{callbacks[++seq]=res;ws.send(JSON.stringify({method,params,id:seq}))})
const js=async expression=>{const x=await send('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true,userGesture:true});if(x.exceptionDetails)throw Error(x.exceptionDetails.exception.description);return x.result.value}
const size=async(width,height,dpr=1)=>{await send('Emulation.setDeviceMetricsOverride',{width,height,mobile:false,deviceScaleFactor:dpr,screenWidth:1920,screenHeight:1080});await delay(90)}
await send('Runtime.enable')
await size(1280,800)
await send('Page.navigate',{url:pathToFileURL(path.resolve('dev/settings/settings.html')).href+'?host=1'})
await delay(850)
await js('document.fonts.ready.then(()=>true)')
const verify=async expr=>{if(!await js(expr))throw Error(expr)}
await verify("$('reset').disabled && $('save').disabled")
await js("$('expand').click();$('closeLarge').blur()")
await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Tab',code:'Tab',windowsVirtualKeyCode:9})
await verify("document.activeElement===$('closeLarge')")
await js("$('closeLarge').click();$('theme').children[1].click()")
await verify("!$('reset').disabled")
let count=0
for(const dpr of [1,1.25,1.5,1.75,2])
for(const [width,height] of [[Math.min(1280,Math.floor(1920/dpr)-16),Math.min(716,Math.floor(1020/dpr)-125)],[Math.floor(1920/dpr),Math.floor(1080/dpr)-84],[390,600]]){
 await size(width,height,dpr)
 for(const t of [0,1])for(const i of [0,1]){
  await js("$('theme').children["+t+"].click()")
  await verify('Math.abs(devicePixelRatio-'+dpr+')<.001 && draft.theme==='+t)
  await js("$('language').children["+i+"].click()")
  const metrics=await js("(()=>{const m=document.querySelector('main'),f=document.querySelector('footer');m.scrollTop=0;const b=$('save').getBoundingClientRect().bottom;m.scrollTop=m.scrollHeight;return [b<=innerHeight,b===$('save').getBoundingClientRect().bottom,m.scrollWidth<=m.clientWidth,document.querySelector('.credits').getBoundingClientRect().bottom<=f.getBoundingClientRect().top+1,document.querySelector('header').offsetHeight===0]})()")
  console.log(dpr,width,height,t,i,metrics)
  count++
  if(!metrics.every(Boolean))throw Error("layout")
 }
}
await js("$('corners').children[1].click()")
console.log('cases',count)
await verify("getComputedStyle(document.querySelector('.row.changed'),'::before').left==='-9px'")
await js("$('reset').click()")
await verify("$('reset').disabled && draft.language===1")
await js("$('mode').children[1].click();$('save').click()")
await verify('!!trial')
await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Escape',code:'Escape',windowsVirtualKeyCode:27})
await verify('!trial && draft.mode===0')
console.log('PASS preview focus, reset, layout, Esc')
// Exercise scroll and focus in a short viewport, independently of the native trial timer.
await size(946,394,1.25)
await js(`$('corners').children[1-draft.corners].click()
  $('expand').scrollIntoView({block:'center'})
  $('expand').focus()
  window.scrollBefore=document.querySelector('main').scrollTop
  $('expand').click();$('closeLarge').blur()`)
const keyPress=async(key,code)=>{
  for(const type of ['keyDown','keyUp'])
    await send('Input.dispatchKeyEvent',{type,key,code:key,windowsVirtualKeyCode:code})
}
await keyPress('Tab',9)
await verify("document.activeElement===$('closeLarge') && !trial")
await keyPress('Escape',27)
await verify(`document.activeElement===$('expand') && $('large').hidden && changed('corners') &&
  scrollBefore>0 && Math.abs(document.querySelector('main').scrollTop-scrollBefore)<=1 &&
  $('expand').getBoundingClientRect().bottom<=document.querySelector('footer').getBoundingClientRect().top+1`)
console.log('PASS scrolled preview focus, Esc and draft')
await js(`$('size').value='1120x720';$('size').dispatchEvent(new Event('change'));$('save').click()`)
await verify("!!trial && changed('size')")
await delay(15500)
await verify(`!trial && !changed('size') && changed('corners') && draft.language===1 &&
  $('corners').closest('.row').classList.contains('changed') &&
  !$('size').closest('.row').classList.contains('changed') && !$('reset').disabled`)
console.log('PASS short window timeout, language, draft and indicators')
await send('Browser.close');ws.close()
})().catch(e=>{console.error(e);chrome.kill();process.exit(1)})
