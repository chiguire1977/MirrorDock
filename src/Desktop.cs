using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
public class KnownDevice
{
    public string id,model,alias="",address="",monitor="";
    public int left,top,width,height;
    public bool zoom;
}
internal sealed partial class Launcher
{
    const string Catalog="devices.v23.json";
    List<KnownDevice> book=new List<KnownDevice>();
    KnownDevice activeDevice;
    DateTime lastWrite=DateTime.MinValue,observed;
    bool pendingSave,privateView,switchQuality,registered,recordDialog;
    IntPtr view;
    int liveLevel,loop;
    long openedAt;
    readonly Stopwatch uptime=Stopwatch.StartNew();
    readonly ToolStripMenuItem privacyItem=new ToolStripMenuItem("隐藏投屏");
    readonly ToolStripMenuItem filesItem=new ToolStripMenuItem("相册与文件");
    readonly EventWaitHandle hideSignal=new EventWaitHandle(false,EventResetMode.AutoReset,Prefs.Event("hide"));
    readonly EventWaitHandle controlSignal=new EventWaitHandle(false,EventResetMode.AutoReset,Prefs.Event("control"));
    [StructLayout(LayoutKind.Sequential)] struct WindowBounds {public int L,T,R,B;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out WindowBounds r);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr h,int code);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,uint message,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    bool Alive(){
        uint pid;return playing&&view!=IntPtr.Zero&&IsWindow(view)&&mirror!=null&&!mirror.HasExited&&
            GetWindowThreadProcessId(view,out pid)!=0&&pid==(uint)mirror.Id;
    }
    void ReadCatalog(){
        try{book=json.Deserialize<List<KnownDevice>>(Bridge.Read(Catalog))??new List<KnownDevice>();}catch{}
        book.RemoveAll(x=>x==null||string.IsNullOrEmpty(x.id));
    }
    void WriteCatalog(){
        try{Bridge.Save(Catalog,json.Serialize(book));pendingSave=false;}
        catch{Log("无法保存设备布局");}
        lastWrite=DateTime.UtcNow;
    }
    string Label(Phone p) {
        if(p==null)return "";
        var d=book.Find(x=>x.id==p.Identity);
        return d==null||String.IsNullOrWhiteSpace(d.alias)?p.Model:d.alias;
    }
    KnownDevice Remember(Phone p){
        if(p==null||String.IsNullOrEmpty(p.Identity))return null;
        var d=book.Find(x=>x.id==p.Identity)??new KnownDevice{id=p.Identity};
        book.Remove(d);book.Insert(0,d);
        if(book.Count>30)book.RemoveRange(30,book.Count-30);
        d.model=p.Model;
        if(Bridge.Address(p.Key))d.address=p.Key;
        WriteCatalog();return d;
    }
    void RenamePhone(Command c){
        if(current==null||current.Identity==""){Notify("设备没有稳定标识，无法保存名称。");return;}
        var d=Remember(current);
        string value=(c.alias??"").Trim();
        if(value.Length>24||value.Any(Char.IsControl)){Notify("名称最多 24 个字符。");return;}
        d.alias=value;WriteCatalog();RefreshTitle();UpdateUi("home");
    }
    async Task UseSaved(int i){
        if(i<0||i>=book.Count)return;
        var d=book[i];Message("核对已记住的设备…");
        var result=await Task.Run(()=>new Bridge(cancel.Token).Find(d.address,d.id,true));
        cancel.Token.ThrowIfCancellationRequested();
        var p=result.Selected??result.Phones.Find(x=>x.Identity==d.id);
        if(p==null){status="该设备未连接，请检查网络或 USB 授权。";Notify(status);return;}
        found=result;current=p;status="设备已连接";UpdateUi("home");
    }
    internal static Rectangle Fit(KnownDevice d,Rectangle work){
        double k=Math.Min(1,Math.Min((double)work.Width/Math.Max(1,d.width),(double)work.Height/Math.Max(1,d.height)));
        int w=Math.Max(1,(int)(d.width*k)),h=Math.Max(1,(int)(d.height*k));
        return new Rectangle(work.Left+Math.Max(0,Math.Min(work.Width-w,d.left)),work.Top+Math.Max(0,Math.Min(work.Height-h,d.top)),w,h);
    }
    void RestoreMirror(){
        var d=activeDevice;
        if(!Alive()||!options.remember||d==null||d.width<120||d.height<100)return;
        var screen=Screen.AllScreens.FirstOrDefault(x=>x.DeviceName==d.monitor)??Screen.PrimaryScreen;
        var r=Fit(d,screen.WorkingArea);
        SetWindowPos(view,IntPtr.Zero,r.X,r.Y,r.Width,r.Height,0x14);
        if(d.zoom)ShowWindowAsync(view,3);
    }
    void TrackMirror(){
        var d=activeDevice;WindowBounds b;
        if(!Alive()||privateView||!options.remember||d==null||IsIconic(view)||!GetWindowRect(view,out b))return;
        var r=Rectangle.FromLTRB(b.L,b.T,b.R,b.B);
        if(r.Width<120||r.Height<100||!Screen.AllScreens.Any(s=>s.WorkingArea.IntersectsWith(r)))return;
        bool zoom=IsZoomed(view);
        if(d.zoom!=zoom){d.zoom=zoom;pendingSave=true;}
        if(!zoom||d.width==0){
            var s=Screen.FromRectangle(r);var a=s.WorkingArea;
            if(d.monitor!=s.DeviceName||d.left!=r.Left-a.Left||d.top!=r.Top-a.Top||d.width!=r.Width||d.height!=r.Height){
                d.monitor=s.DeviceName; d.left=r.Left-a.Left;d.top=r.Top-a.Top;d.width=r.Width;d.height=r.Height;pendingSave=true;
            }
        }
        if(pendingSave&&(DateTime.UtcNow-lastWrite).TotalSeconds>1.2)WriteCatalog();
    }
    void TogglePrivacy(){
        if(!Alive()||recordDialog||switchQuality||changeRecord)return;
        if(!privateView)TrackMirror();
        privateView=!privateView;
        ShowWindowAsync(view,privateView?0:(IsIconic(view)?9:5));
        if(privateView){Hide();Prefs.Send("privacy");}
        else if(!Prefs.Send("wake"))StartToolbar();
        privacyItem.Text=privateView?"恢复投屏":"隐藏投屏";
        UpdateUi();
    }
    void ShowTools(string name){
        if(!Alive()||privateView){Notify("请先显示投屏画面。");return;}
        if(!Prefs.Send(name))Notify("工具栏正在启动，请稍后重试。");
    }
    void ReleaseKeys(){
        if(registered&&IsHandleCreated) for(int i=0;i<4;i++)UnregisterHotKey(Handle,210+i);
        registered=false;
    }
    static bool DecodeKey(string s,out uint mods,out uint key){
        mods=0x4000;key=0;
        if(String.IsNullOrEmpty(s))return true;
        var parts=s.Split('+');Keys k;
        string name=parts.Last();if(name.Length==1&&Char.IsDigit(name[0]))name="D"+name;
        if(!Enum.TryParse<Keys>(name,true,out k)||!String.Equals(k.ToString(),name,StringComparison.OrdinalIgnoreCase))return false;
        key=(uint)k;
        if(!((key>=65&&key<=90)||(key>=112&&key<=123)||(key>=48&&key<=57)))return false;
        for(int j=0;j<parts.Length-1;j++){
            switch(parts[j]){case "Ctrl":mods|=2;break;case "Alt":mods|=1;break;case "Shift":mods|=4;break;default:return false;}
        }
        return (mods&3)!=0;
    }
    bool BindKeys(string[] keys,bool keep){
        if(keys==null||keys.Length!=4)return false;
        ReleaseKeys();registered=true;
        for(int i=0;i<4;i++){
            uint mod,key;
            if(!DecodeKey(keys[i],out mod,out key)||(key!=0&&!RegisterHotKey(Handle,i+210,mod,key))){
                ReleaseKeys();return false;
            }
        }
        if(!keep)ReleaseKeys();
        return true;
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312&&playing){
            switch(m.WParam.ToInt32()){
                case 210:TogglePrivacy();break;
                case 211:if(Visible&&WindowState!=FormWindowState.Minimized)Hide();else ShowPanel();break;
                case 212:ShowTools("shot");break;
                case 213:if(!privateView)RecordRequest();break;
            }
            return;
        }
        base.WndProc(ref m);
    }
    void SetPreferences(Command c){
        if(c.options==null||c.options.q<0||c.options.q>2)return;
        bool keyChange=c.changed!=null&&c.changed.Contains("keys")&&(c.options.keys==null||!options.keys.SequenceEqual(c.options.keys));
        if(keyChange&&!BindKeys(c.options.keys,playing)){
            if(playing)BindKeys(options.keys,true);
            Notify("快捷键有重复、格式错误或被占用，请换一个组合。");UpdateUi();return;
        }
        try{
            var fields=c.changed??new string[0];
            var edited=Prefs.Edit(delegate(Preferences p){
                foreach(var f in typeof(Preferences).GetFields())
                    if(fields.Contains(f.Name)&&f.Name!="record"&&f.Name!="collapsed")f.SetValue(p,f.GetValue(c.options));
            });
            edited.record=fields.Contains("record")?c.options.record:options.record;
            options=edited;observed=Prefs.Stamp();
            UpdateUi(c.code=="settings"?"home":"");
            if(c.code=="settings"&&options.notify)Notify("已保存。启动画质和熄屏选项下次投屏生效。");
        }catch{if(keyChange&&playing)BindKeys(options.keys,true);throw;}
    }
    void ReloadSettings(){
        bool once=options.record;
        options=Prefs.Read();options.record=once;observed=Prefs.Stamp();
    }
    void BeginView(Process p){
        view=p.MainWindowHandle;openedAt=uptime.ElapsedMilliseconds;
        activeDevice=Remember(current);RestoreMirror();privateView=false;
        privacyItem.Enabled=filesItem.Enabled=true;
        privacyItem.Text="隐藏投屏";
        if(!BindKeys(options.keys,true)){
            // A single collision should not disable the other actions.
            registered=true;
            for(int i=0;i<4;i++){
                uint mod,key;
                if(DecodeKey(options.keys[i],out mod,out key)&&key!=0)RegisterHotKey(Handle,i+210,mod,key);
            }
            Log("快捷键冲突，请在设置中修改");
            trayIcon.ShowBalloonTip(3000,"手机投屏","全局快捷键存在冲突，请在设置中更换。",ToolTipIcon.Warning);
        }
        lastProbe=uptime.ElapsedMilliseconds; slow=fast=0;
    }
    void EndView(){
        if(pendingSave)WriteCatalog();
        ReleaseKeys();privacyItem.Enabled=filesItem.Enabled=false;
        view=IntPtr.Zero;activeDevice=null;privateView=false;pendingRecord=null;
    }
    string Recording(){
        if(!playing||pendingRecord==null)return "";
        long bytes=0;try{bytes=new FileInfo(pendingRecord).Length;}catch{}
        return "录制 "+TimeSpan.FromMilliseconds(uptime.ElapsedMilliseconds-openedAt).ToString(@"hh\:mm\:ss")+" · "+(bytes/1048576.0).ToString("0.0")+" MB";
    }
    void TickDesktop(){
        if(closing)return;
        if(controlSignal.WaitOne(0))ShowPanel();
        if(hideSignal.WaitOne(0))TogglePrivacy();
        if(++loop%3==0&&Prefs.Stamp()!=observed){ReloadSettings();UpdateUi();}
        if(!Alive())return;
        TrackMirror();
        if(loop%3==0){
            RefreshTitle();SetTray();
            if(Visible)Post(new{type="metrics",value=Recording(),level=liveLevel});
            ProbeLink();
        }
    }
    long lastProbe,lastSwitch;
    int slow,fast;bool probing;
    internal static int NextLevel(int level,int max,int ms,ref int bad,ref int good){
        bad=ms>=350?bad+1:0;good=ms>=0&&ms<=135?good+1:0;
        if(bad>=3)return Math.Min(max,Math.Max(0,level-1));
        if(good>=6)return Math.Min(max,level+1);
        return level;
    }
    async void ProbeLink(){
        long now=uptime.ElapsedMilliseconds;
        if(probing||!options.adaptive||current.Usb||current.Identity==""||pendingRecord!=null||
           Prefs.Transferring()||switchQuality||changeRecord||recordDialog||privateView||IsIconic(view)||now-lastProbe<5000||now-lastSwitch<60000&&lastSwitch!=0)return;
        probing=true;lastProbe=now;var owner=mirror;string key=current.Key;
        try{
            var ms=await Task.Run(delegate{
                string output;var watch=Stopwatch.StartNew();
                int rc=Host.Run("-s "+key+" shell echo OK",1800,out output);
                return rc==0&&output.Trim()=="OK"?(int)watch.ElapsedMilliseconds:-1;
            });
            if(owner!=mirror||!Alive()||privateView||recordDialog||changeRecord||pendingRecord!=null||!options.adaptive||IsIconic(view))return;
            int next=NextLevel(liveLevel,options.q,ms,ref slow,ref fast);
            if(next==liveLevel||ms<0||Prefs.Transferring())return;
            TrackMirror();switchQuality=mirror.CloseMainWindow();
            if(switchQuality){liveLevel=next;lastSwitch=uptime.ElapsedMilliseconds;Log("智能画质切换至 "+new[]{"流畅","均衡","高清"}[next]);}
        }catch{Log("画质检测暂不可用");}
        finally{probing=false;}
    }
    void RotateDetail(){
        try{
            for(int n=5;n>0;n--){
                string src=Host.Here(n==1?"scrcpy-v23-last.log":"scrcpy-v23-"+(n-1)+".log");
                if(File.Exists(src))File.Copy(src,Host.Here("scrcpy-v23-"+n+".log"),true);
            }
            File.WriteAllText(Host.Here("scrcpy-v23-last.log"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+Environment.NewLine);
        }catch{Log("运行日志归档失败");}
    }
}