using System;
using System.IO;
using System.Threading.Tasks;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
internal sealed partial class Launcher
{
    async Task Check(string expression){
        string result=await web.CoreWebView2.ExecuteScriptAsync(expression);
        File.AppendAllText(Host.Here("test.log"),expression+" "+result+"\n");
        if(result!="true")throw new Exception(expression);
    }
    async Task Press(string op){
        await Check("(()=>{let el=document.querySelector('[data-do=\""+op+"\"]');if(!el||el.disabled)return false;el.click();return true})()");
        await Task.Delay(180);
    }
    async Task Snap(string file){
        await Task.Delay(250);
        using(var f=File.Create(Host.Here(file+".png")))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,f);
    }
    async Task FitPage(){
        await Check("Array.from(document.querySelectorAll('main button, main select, main input')).every(b=>b.getBoundingClientRect().bottom<=innerHeight+1)");
    }
    static void Expect(bool value,string what){
        if(!value)throw new Exception(what);
        File.AppendAllText(Host.Here("test.log"),"PASS "+what+"\n");
    }
    async Task UiChecks(){
        try{
            int bad=0,good=0,l=2;
            for(int i=0;i<3;i++)l=NextLevel(l,2,400,ref bad,ref good);
            Expect(l==1,"reduce");
            for(int i=0;i<6;i++)l=NextLevel(l,2,80,ref bad,ref good);
            Expect(l==2,"recover");
            var r=Fit(new KnownDevice{width=900,height=900,left=-70,top=900},new System.Drawing.Rectangle(-500,10,500,450));
            Expect(r.X==-500&&r.Y==10&&r.Height==450,"screen fallback");
            uint mod,k;
            Expect(DecodeKey("Ctrl+Alt+7",out mod,out k)&&k==55&&!DecodeKey("F2",out mod,out k),"custom keys");
            Expect(!BindKeys(new[]{"Ctrl+Alt+F8","Ctrl+Alt+F8","",""},false),"conflict");
            await Task.Delay(1500);await Snap("Home");
            await Check("state.model==='测试手机'&&!state.busy");
            await Press("pair");await Snap("Pair");
            await Check("(()=>{document.querySelector('#addr').value='192.0.2.11:37123';document.querySelectorAll('.digits input').forEach((x,i)=>x.value=i);return true})()");
            await Press("paired");await Task.Delay(2200);await Check("page==='home'&&state.model==='测试手机'&&!state.busy");
            await Press("usb");await Snap("USB");
            Environment.SetEnvironmentVariable("V21_FAKE","usb");
            await Press("wired");await Task.Delay(900);await Check("modal==='usbReady'&&state.usb");
            await Press("cancel");Environment.SetEnvironmentVariable("V21_FAKE","one");
            await Press("search");await Task.Delay(1150);
            await Press("prefs");await Snap("Settings");await FitPage();await Press("q2");
            await Press("tab0");await FitPage();
            await Check("(()=>{let t=$('theme');t.value='dark';t.dispatchEvent(new Event('input',{bubbles:true}));return document.body.classList.contains('dark')})()");
            await Snap("Dark");await Press("tab2");await FitPage();await Press("tab3");await FitPage();
            await Check("(()=>{let key=document.querySelector('.key');key.dispatchEvent(new KeyboardEvent('keydown',{ctrlKey:true,altKey:true,code:'Digit7',bubbles:true}));return draft.keys[0]==='Ctrl+Alt+7'})()");
            await Snap("Keys");await Press("tab4");await FitPage();await Press("save");
            await Check("opts.theme==='dark'&&opts.keys[0]==='Ctrl+Alt+7'");
            await Press("rename");await Check("($('alias').value='客厅手机')==='客厅手机'");await Press("setName");
            await Check("state.model==='客厅手机'");await Press("savedList");await Snap("Saved");await Press("saved:0");await Task.Delay(850);
            await Check("opts.q===2");await Press("logs");await Snap("Logs");await Press("home");
            await Press("start");
            for(int i=0;i<50&&!playing;i++)await Task.Delay(100);
            Expect(Alive(),"mirror");
            ShowPanel();await Task.Delay(300);await FitPage();await Snap("Console");
            Expect(registered,"hotkeys");
            var sample=Host.Here("mock-size.tmp");File.WriteAllBytes(sample,new byte[1048576]);
            pendingRecord=sample;options.adaptive=true;lastProbe=-6000;slow=2;
            ProbeLink();Expect(!probing&&!switchQuality&&Recording().Contains("1.0 MB"),"record size and adaptive lock");
            pendingRecord=null;options.adaptive=false;File.Delete(sample);
            PostMessage(Handle,0x312,(IntPtr)210,IntPtr.Zero);await Task.Delay(550);
            Expect(privateView,"privacy");
            PostMessage(Handle,0x312,(IntPtr)210,IntPtr.Zero);await Task.Delay(550);
            Expect(!privateView,"restore");ShowPanel();
            Prefs.Edit(p=>{p.bottom=true;p.pin=true;p.theme="light";});
            await Task.Delay(1200);
            Expect(options.pin&&options.bottom,"cross process settings");
            Expect(Prefs.Send("album"),"toolbar album");
            await Task.Delay(1150);
            Expect(Prefs.Send("files"),"toolbar files");
            await Task.Delay(850);
            Expect(Prefs.Send("history"),"toolbar history");
            await Task.Delay(650);
            Expect(!options.history,"history default");
            await Task.Delay(950);
            Expect(File.Exists(Host.Here("autohide.ok")),"toolbar hidden");
            Expect(Prefs.Send("wake"),"wake");
            for(int i=0;i<120&&reconnect==0;i++)await Task.Delay(100);
            if(reconnect>0)await Snap("Retry");
            // Let the fake mirror exit with code 2 once, then 0. A normal exit closes the host.
        }catch(Exception e){File.AppendAllText(Host.Here("test.log"),"FAILED "+e.Message+"\n");Quit();}
    }
}