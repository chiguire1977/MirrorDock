using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

public class Command
{
    public string op, addr, code,alias;
    public string[] changed;
    public int index;
    public Preferences options;
}
internal sealed partial class Launcher : Form
{
#if ICONCHECK
    const string Instance="Local\\ScrcpyV23IconCheck";
#elif TEST
    const string Instance="Local\\ScrcpyV23TestLauncher";
#else
    const string Instance="Local\\ScrcpyV21Launcher";
#endif
    const string Origin="https://mirror-ui.invalid/";
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetWindowText(IntPtr handle,string value);
    void RefreshTitle(){
        if(!Alive()||privateView)return;
        try{
            if(!mirror.HasExited)
                SetWindowText(view,Label(current)+(fps==""?"":"  ·  "+fps)+(pendingRecord!=null?"  ·  "+Recording():""));
        }catch{}
    }
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int msg, IntPtr wparam, IntPtr lparam);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int val,int size);
    [STAThread] static void Main()
    {
        bool first;
        using (var mutex = new Mutex(true, Instance, out first))
        {
            if (!first)
            {
                try { using (var e = EventWaitHandle.OpenExisting(Instance+"Show")) e.Set(); } catch {}
                return;
            }
            try
            {
                SetProcessDPIAware(); Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var ui = new Launcher()) Application.Run(ui);
            }
            catch (Exception e) { Log("startup "+e.GetType().Name); MessageBox.Show("启动失败，请检查运行目录和组件。\n"+e.Message,"手机投屏"); }
        }
    }
    readonly EventWaitHandle show = new EventWaitHandle(false,EventResetMode.AutoReset,Instance+"Show");
    readonly EventWaitHandle recordSignal = new EventWaitHandle(false,EventResetMode.AutoReset,Instance+"Record");
    readonly Stream iconStream=typeof(Launcher).Assembly.GetManifestResourceStream("app.ico");
    Icon windowArt, trayArt;
    readonly NotifyIcon trayIcon = new NotifyIcon();
    readonly ToolStripMenuItem toggleRecord = new ToolStripMenuItem("开始录屏"),summary = new ToolStripMenuItem("准备就绪");
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly WebView2 web = new WebView2();
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    Preferences options = new Preferences();
    CancellationTokenSource cancel = new CancellationTokenSource();
    readonly object logLock = new object();
    readonly string[] presets = { "--max-size=1024 --max-fps=30 --video-bit-rate=3M",
        "--max-size=1600 --max-fps=60 --video-bit-rate=8M","--max-size=2160 --max-fps=60 --video-bit-rate=16M" };
    Process mirror;
    Phone current;
    Search found = new Search();
    bool busy, closing, playing, changeRecord, ready;
    string pendingRecord;
    volatile string fps = "";
    string status = "正在查找手机…",lastFps="";
    int reconnect;
    static void Log(string text)
    {
        try {
            var f = Host.Here("launcher-v23.log");
            if (File.Exists(f)&&new FileInfo(f).Length>512000){ File.Copy(f,f+".1",true);File.WriteAllText(f,"");}
            File.AppendAllText(f,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+text+Environment.NewLine);
        } catch {}
    }
    Launcher()
    {
        ReloadSettings();ReadCatalog();
        Text="手机投屏  ·  scrcpy  V23";
        AutoScaleMode=AutoScaleMode.None; FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.CenterScreen;
        var box=Screen.PrimaryScreen.WorkingArea;
        MaximizedBounds=box;
        float dpi; using (var g=CreateGraphics()) dpi=g.DpiX/96f;
        double ratio=Math.Min(dpi,Math.Min((box.Width-24)/972.0,(box.Height-30)/632.0));
        ClientSize=new Size((int)(ratio*972),(int)(ratio*632));
        int corner=2;try{ DwmSetWindowAttribute(Handle,33,ref corner,4); }catch{}
        windowArt=new Icon(iconStream,SystemInformation.IconSize);
        iconStream.Position=0;
        trayArt=new Icon(iconStream,SystemInformation.SmallIconSize);
        Icon=windowArt;
        BackColor=Color.FromArgb(232,244,255);
        web.Dock=DockStyle.Fill;web.AllowExternalDrop=false;web.DefaultBackgroundColor=BackColor; Controls.Add(web);
        var ctx=new ContextMenuStrip();
        summary.Enabled=false;ctx.Items.Add(summary);
        ctx.Items.Add("投屏控制台",null,delegate{ShowPanel();});
        toggleRecord.Enabled=false;toggleRecord.Click+=delegate{RecordRequest();};ctx.Items.Add(toggleRecord);
        privacyItem.Enabled=filesItem.Enabled=false;
        privacyItem.Click+=delegate{TogglePrivacy();};ctx.Items.Add(privacyItem);
        filesItem.Click+=delegate{ShowTools("album");};ctx.Items.Add(filesItem);
        ctx.Items.Add("结束投屏并退出",null,delegate{Quit();});
        trayIcon.ContextMenuStrip=ctx;trayIcon.Icon=trayArt;trayIcon.Text=Text;trayIcon.Visible=true;
        trayIcon.DoubleClick+=delegate{ShowPanel();};
        timer.Interval=300;timer.Tick+=delegate{
            TickDesktop();
            if(show.WaitOne(0)){ShowPanel();if(playing&&!privateView&&!Prefs.Send("wake"))StartToolbar();}
            if(recordSignal.WaitOne(0)) RecordRequest();
            if (playing && lastFps!=fps) {lastFps=fps;RefreshTitle();Post(new {type="fps",value=lastFps});SetTray();}
        };timer.Start();
        FormClosing+=delegate(object sender,FormClosingEventArgs e){
            if (!closing&&playing&&options.tray&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();return;}
            closing=true;cancel.Cancel();
            if(playing)TrackMirror();if(pendingSave)WriteCatalog();
            ReleaseKeys();
            if(privateView&&Alive())PostMessage(view,0x10,IntPtr.Zero,IntPtr.Zero);
            if(mirror!=null)try{if(!mirror.HasExited&&!mirror.CloseMainWindow()&&!playing)mirror.Kill();}catch{}
        };
        FormClosed+=delegate{timer.Stop();hideSignal.Dispose();controlSignal.Dispose();trayIcon.Visible=false;trayIcon.Dispose();show.Dispose();recordSignal.Dispose();trayArt.Dispose();windowArt.Dispose();iconStream.Dispose();};
#if TEST
        StartPosition=FormStartPosition.Manual;Location=new Point(-20000,-20000);ShowInTaskbar=false;
#endif
        Shown+=async delegate{await Init();};
    }

    async Task Init()
    {
        try {
            string data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScrcpyLauncher","WebView23");
#if TEST
            data=Host.Here("WebViewData");
#endif
            var env=await CoreWebView2Environment.CreateAsync(null,data);
            await web.EnsureCoreWebView2Async(env);
            if(closing)return;
            var core=web.CoreWebView2;
            core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.AreBrowserAcceleratorKeysEnabled=false;core.Settings.IsZoomControlEnabled=false;
            core.Settings.IsStatusBarEnabled=false;core.Settings.IsPasswordAutosaveEnabled=false;
            core.Settings.IsGeneralAutofillEnabled=false;core.Settings.AreHostObjectsAllowed=false;
            core.NewWindowRequested+=(s,e)=>e.Handled=true;
            core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.NavigationStarting+=(s,e)=>e.Cancel=e.Uri!=Origin;
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(s,e)=>{
                string uri=e.Request.Uri, asset=uri==Origin?"ui.html":uri==Origin+"app.png"?"app.png":uri==Origin+"phone.png"?"phone.png":null;
                if(asset==null){e.Response=env.CreateWebResourceResponse(null,404,"Not Found","");return;}
                var stream=typeof(Launcher).Assembly.GetManifestResourceStream(asset);
                string headers="Content-Type: "+(asset=="ui.html"?"text/html; charset=utf-8":"image/png")+"\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";
                e.Response=env.CreateWebResourceResponse(stream,200,"OK",headers);
            };
            core.WebMessageReceived+=(s,e)=>{
                if(e.Source!=Origin||closing)return;
                try {string msg=e.TryGetWebMessageAsString(); if(msg.Length<=4096) HandleCommand(json.Deserialize<Command>(msg));}
                catch(Exception ex){Log("command "+ex.GetType().Name);Notify("操作未完成，请检查设置或目录权限。");}
            };
#if TEST
            core.DOMContentLoaded+=async delegate {await UiChecks();};
#endif
            core.Navigate(Origin);
        } catch(Exception e) {
            if(closing)return; Log("webview "+e.GetType().Name);
            MessageBox.Show("无法载入界面，请检查 WebView2 运行时。\n"+e.Message,"手机投屏"); Quit();
        }
    }
    void Post(object o){if(!closing&&ready)web.CoreWebView2.PostWebMessageAsJson(json.Serialize(o));}
    void Notify(string s){Post(new{type="toast",value=s});}
    void SetTray(){
        string s=privateView?"画面已隐藏 · "+Recording():playing?"投屏中 · "+Label(current)+" "+fps+(pendingRecord!=null?" · "+Recording():""):status;
        if(s.Length==0)s="手机投屏";
        summary.Text=s;trayIcon.Text=s.Substring(0,Math.Min(62,s.Length));
        toggleRecord.Enabled=!privateView&&playing&&current!=null&&current.Identity!="";
        toggleRecord.Text=pendingRecord==null?"开始录屏":"停止录屏";
    }
    void UpdateUi(string page=""){
        if(closing)return;
        SetTray();
        Post(new{type="state",page,status,busy,playing,reconnect,options,fps,recording=pendingRecord!=null,
           model=Label(current),dark=Prefs.Dark(options),canName=current!=null&&current.Identity!="",hidden=privateView,recText=Recording(),level=liveLevel,
           saved=book.Select(x=>new {name=String.IsNullOrEmpty(x.alias)?x.model:x.alias,desc=x.model}).ToArray(),usb=current!=null&&current.Usb,connection=current!=null?current.ToString():"",
           phones=found.Phones.Select(x=>new {name=Label(x),desc=x.ToString(),usb=x.Usb}).ToArray(),services=found.Services.ToArray()});
    }
    void Message(string s){status=s;UpdateUi();}
    void ShowPanel(){if(closing)return;Show();WindowState=FormWindowState.Normal;Activate();ReloadSettings();UpdateUi();}
    void Quit(){closing=true;Close();}
    void RecordRequest()
    {
        if(!Alive()||switchQuality||changeRecord||recordDialog||privateView)return;
        if(current.Identity==""){Notify("当前无法核对手机身份，暂时无法切换录屏。");return;}
        string text=pendingRecord==null?"将录制画面和可用音频至「视频 / scrcpy」。":"将结束当前录制。";
        if(Prefs.Transferring()){Notify("请等传输结束再切换录屏。");return;}
        var captured=mirror;recordDialog=true;var answer=MessageBox.Show(text+"切换录屏需重新打开投屏画面。继续吗？","手机投屏",MessageBoxButtons.OKCancel,MessageBoxIcon.Information);recordDialog=false;if(answer!=DialogResult.OK||captured!=mirror)return;
        if(Alive()&&!privateView&&!Prefs.Transferring())changeRecord=mirror.CloseMainWindow();
    }
    async void Run(Func<Task> action)
    {
        if (busy||closing)return;
        busy=true;cancel.Dispose();cancel=new CancellationTokenSource();
        try { await action(); }
        catch(OperationCanceledException){status="已取消操作";reconnect=0;Log(status);}
        catch(Exception e){ if(!closing){Log("error "+e.GetType().Name);status="操作失败，请检查连接或文件权限。";ShowPanel();Notify(status);} }
        finally{busy=false;if(!closing)UpdateUi();}
    }
    void HandleCommand(Command c)
    {
        if(c==null)return;
        switch(c.op)
        {
            case "ready":
                if(ready)return;ready=true;UpdateUi();Run(()=>Discover("init"));break;
            case "drag": if(WindowState==FormWindowState.Normal){ReleaseCapture();SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}break;
            case "min":WindowState=FormWindowState.Minimized;break;
            case "max":MaximizedBounds=Screen.FromControl(this).WorkingArea;WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;break;
            case "hide":Hide();break;
            case "close":Close();break;
            case "end":Quit();break;
            case "cancel":if(!playing){cancel.Cancel();reconnect=0;UpdateUi("home");}break;
            case "record":RecordRequest();break;
            case "privacy":TogglePrivacy();break;
            case "album":case "files":case "history":case "shot":ShowTools(c.op);break;
            case "rename":if(!busy||playing)RenamePhone(c);break;
            case "saved":Run(()=>UseSaved(c.index));break;
            case "forget":if(!busy&&c.index>=0&&c.index<book.Count){
                if(Bridge.Read("phone.v21.id")==book[c.index].id){Bridge.Save("phone.v21.id","");Bridge.Save("last_addr.txt","");}
                book.RemoveAt(c.index);WriteCatalog();UpdateUi();}break;
            case "search":Run(()=>Discover("search"));break;
            case "usb":Run(()=>Discover("usb"));break;
            case "wifi":Process.Start("ms-availablenetworks:");break;
            case "pair":Run(()=>Pair(c.addr,c.code));break;
            case "connect":Run(()=>Connect(c.addr));break;
            case "choose":
                if(!busy&&c.index>=0&&c.index<found.Phones.Count){current=found.Phones[c.index];status="设备已连接";UpdateUi("home");}break;
            case "wireless":Run(ToWifi);break;
            case "start":Run(StartCurrent);break;
            case "logs":
                var log=Host.Here("launcher-v23.log");
                Post(new {type="log",lines=File.Exists(log)?File.ReadAllLines(log).Reverse().Take(100).ToArray():new string[0]});break;
            case "detail":
                string detail=Host.Here(c.index>=1&&c.index<=5?"scrcpy-v23-"+c.index+".log":"scrcpy-v23-last.log");
                if(File.Exists(detail))Process.Start("notepad.exe","\""+detail+"\"");
                else Notify("还没有投屏运行记录。");break;
            case "images":case "videos":
                var path=Path.Combine(Environment.GetFolderPath(c.op=="images"?Environment.SpecialFolder.MyPictures:Environment.SpecialFolder.MyVideos),"scrcpy");
                Directory.CreateDirectory(path);Process.Start("explorer.exe","\""+path+"\"");break;
            case "save":SetPreferences(c);break;
        }
    }
}
