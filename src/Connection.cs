using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal sealed partial class Launcher
{
    async Task Discover(string action)
    {
        if(HasMirror()){Message("已有投屏窗口，请先关闭再查找。");return;}
        bool usb=action=="usb",all=action!="init";
        current=null;reconnect=0;found=new Search();
        Log(usb?"检测 USB 设备":"查找可用设备");
        Message(usb?"正在检测 USB 设备…":"正在查找手机…");
        found=await Task.Run(()=>new Bridge(cancel.Token).Find(usb?"":Bridge.Read("last_addr.txt"),all?"":Bridge.Read("phone.v21.id"),false));
        cancel.Token.ThrowIfCancellationRequested();
        if(usb){
            found.Phones.RemoveAll(p=>!p.Usb);found.Services.Clear();found.Selected=null;
        }
        current=found.Selected;
        if(current==null&&found.Phones.Count==1&&(usb||all))current=found.Phones[0];
        if(current!=null){
            status="设备已连接";Log(usb?"USB 设备已授权":"手机响应正常");
            UpdateUi(usb?"usbReady":action=="pair"?"home":"");
            if(!all&&options.start&&current.Identity!=""&&Bridge.Read("phone.v21.id")==current.Identity)await StartCurrent();
        }else{
            status=found.Message;
            if(usb&&found.Phones.Count==0&&!status.Contains("授权"))status="请连接数据线，并在手机上允许 USB 调试。";
            Log(found.Phones.Count>0?"等待选择设备":"未找到就绪设备");
            UpdateUi(found.Phones.Count>0||found.Services.Count>0||action=="pair"?"devices":"");
            if(usb&&!found.Phones.Any())Notify(status);
        }
    }
    async Task Pair(string addr,string code){
        if(!Bridge.Address(addr)||!Regex.IsMatch(code??"","^[0-9]{6}$")){Notify("请输入配对地址和六位数字。");return;}
        Message("正在配对…");Log("开始无线配对");
        if(!await Task.Run(()=>new Bridge(cancel.Token,15000).Pair(addr,code))){
            Log("无线配对未成功");status="配对失败，请核对配对端口和配对码。";Notify(status);return;
        }
        Log("无线配对完成");Notify("配对成功，正在查找连接地址…");
        await Task.Delay(800,cancel.Token);await Discover("pair");
    }
    async Task Connect(string addr){
        if(!Bridge.Address(addr)){Notify("请输入正确的 IPv4 地址和端口。");return;}
        Message("正在连接手机…");
        var next=await Task.Run(()=>new Bridge(cancel.Token).Connect(addr,false));
        if(next==null){status="连接失败，请核对无线调试主页上的连接端口。";Log(status);Notify(status);return;}
        current=next;
        found.Phones.RemoveAll(x=>x.Key==next.Key);found.Phones.Add(next);
        status="设备已连接";Log("无线设备响应正常");UpdateUi("home");
    }
    async Task ToWifi(){
        var phone=current;
        if(phone==null||!phone.Usb){Notify("请先选择 USB 设备。");return;}
        Message("正在将 USB 设备转为无线…");
        var p=await Task.Run(()=>new Bridge(cancel.Token,18000).Wireless(phone));
        if(p==null){status="未能转为无线，请检查热点或 Wi-Fi 后重新查找。";Notify(status);Log(status);current=null;UpdateUi("home");return;}
        current=p;found=new Search();found.Phones.Add(p);status="设备已连接";Log("USB 转无线成功");UpdateUi("home");
    }
    async Task StartCurrent(){
        var last=current;
        if(last==null){await Discover("search");return;}
        Message("正在核对手机身份…");
        var phone=await Task.Run(()=>new Bridge(cancel.Token).Probe(last.Key));
        if(phone==null||phone.Identity!=last.Identity){
            current=null;status="设备离线或身份已变化，请重新查找。";Log(status);Notify(status);UpdateUi("home");return;
        }
        cancel.Token.ThrowIfCancellationRequested();
        await Session(phone);
    }

    static bool HasMirror()
    {
        bool found = false;
        foreach (var p in Process.GetProcessesByName("scrcpy"))
            using (p) try { if (String.Equals(p.MainModule.FileName,Host.Here("scrcpy.exe"),StringComparison.OrdinalIgnoreCase)) found = true; } catch { }
        return found;
    }
    void StartToolbar()
    {
        try
        {
            if (mirror == null || mirror.HasExited) return;
            using (Process.Start(new ProcessStartInfo(Host.Here("ScrcpyToolbar_v23.exe"),current.Key + " " + mirror.Id + (options.off ? " off" : " on") + (pendingRecord==null ? "" : " rec"))
                { UseShellExecute = false, WorkingDirectory = Host.Root })) { }
        } catch { Log("toolbar-launch-failed"); }
    }
    void Output(object source, DataReceivedEventArgs e)
    {
        string line = e.Data;
        if (String.IsNullOrEmpty(line) || source != mirror) return;
        var match = Regex.Match(line, @"\b\d+(?:\.\d+)?\s+fps\b",RegexOptions.IgnoreCase);
        if (match.Success) { fps = match.Value; return; }
        string clean = line.Replace(current.Key,"[device]").Replace(Host.Root,"[app]").Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"[user]");
        clean = Regex.Replace(clean,@"\b(?:\d{1,3}\.){3}\d{1,3}:\d+","[addr]");
        if (clean.Contains("adb device") || clean.Contains(" --> ") || clean.Contains("    (usb)") || clean.Contains("    (tcpip)")) return;
        lock (logLock) try { File.AppendAllText(Host.Here("scrcpy-v23-last.log"),clean + Environment.NewLine); } catch { }
    }
    internal static bool Retry(int exit, bool opened, string id)
    { return id != "" && (exit == 2 || (!opened && exit == 1)); }

    async Task Session(Phone initial)
    {
        if (HasMirror()) { Message("请先关闭原投屏窗口。"); return; }
        changeRecord = false;
        current = initial;liveLevel=options.q;switchQuality=false;lastSwitch=0;
        bool requestRecord = options.record;
        options.record=false;
        int attempt = 0;
        string identity = initial.Identity, last = initial.Key;
        while (!closing)
        {
            if (attempt > 0)
            {
                if (attempt > 3) { current=null;reconnect=4;Log("已达到三次重试上限");Message("连接未恢复，请检查网络和授权。");ShowPanel();return;}
                reconnect=attempt;
                Message("连接中断，正在重试 " + attempt + "/3。可随时取消。"); ShowPanel();
                Log("正在重连 · 第 "+attempt+" 次");
                await Task.Delay(750 * (1 << (attempt-1)),cancel.Token);
                var r = await Task.Run(() => new Bridge(cancel.Token,8000).Find(last,identity,true));
                if (r.Selected == null) { attempt++; continue; }
                current = r.Selected;
                last = current.Key;
            }
            cancel.Token.ThrowIfCancellationRequested();
            reconnect=0;
            Message("手机已响应，正在启动投屏…");
            var opts = "--serial=" + current.Key + " --keyboard=uhid --print-fps " + presets[liveLevel];
            #if PHONECHECK
            opts="--serial="+current.Key+" --no-control --no-audio --no-power-on --window-x=-12000 --window-y=-12000 --time-limit=8 --print-fps "+presets[0];
#endif
            if(options.off) opts+=" --turn-screen-off";
            pendingRecord = null;
            if (requestRecord)
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"scrcpy");
                Directory.CreateDirectory(dir);
                pendingRecord = Path.Combine(dir,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".mp4");
                opts += " --record=\"" + pendingRecord + "\"";
            }
            lock(logLock) RotateDetail();
            fps = "";
            bool opened = false;
            int rc;
            var elapsed = Stopwatch.StartNew();
            Log("启动投屏");
            bool wasHidden=false;
            using (var p = new Process {StartInfo = Host.StartInfo("scrcpy.exe",opts)})
            {
                var logoDir=Host.Here(@"branding");
                if(File.Exists(Path.Combine(logoDir,"scrcpy.png")))p.StartInfo.EnvironmentVariables["SCRCPY_ICON_DIR"]=logoDir;
                mirror = p;
                p.OutputDataReceived += Output; p.ErrorDataReceived += Output;
                try
                {
                    p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    while (!p.HasExited && !closing)
                    {
                        if (!opened && cancel.IsCancellationRequested)
                        { try {if(!p.CloseMainWindow())p.Kill();}catch{} cancel.Token.ThrowIfCancellationRequested(); }
                        p.Refresh();
                        if (!opened && p.MainWindowHandle != IntPtr.Zero)
                        {
                            opened = playing = true;BeginView(p);
                            Log("投屏窗口就绪 · "+elapsed.ElapsedMilliseconds+" ms");
                            try { Bridge.Remember(current); } catch { Log("save-failed"); }
                            status="投屏中";reconnect=0;RefreshTitle();StartToolbar();UpdateUi("home");Hide();
                        }
                        if (!opened && elapsed.ElapsedMilliseconds > 18000)
                        { Log("window-timeout"); try { p.Kill(); } catch { } break; }
                        await Task.Delay(opened ? 300 : 90);
                    }
                    if (closing) return;
                    if(p.HasExited)p.WaitForExit();
                    rc = p.HasExited ? p.ExitCode : 1;
                    if (!opened && elapsed.ElapsedMilliseconds > 18000) rc = 1;
                    Log(rc==0?"已停止投屏":rc==2?"手机连接中断":"启动失败 · "+rc);
                }
                finally { wasHidden=privateView;EndView();mirror = null; playing = false; }
            }
            if(wasHidden){Quit();return;}
            if(changeRecord||switchQuality)
            {
                changeRecord = false;
                if(!switchQuality)requestRecord = !requestRecord;
                switchQuality=false;
                attempt = 0;
                var verified = await Task.Run(() => new Bridge(cancel.Token).Probe(last));
                if (verified == null || verified.Identity != identity)
                { Message("手机连接已经变化，请重新查找。"); ShowPanel(); return; }
                current = verified;
                continue;
            }
            if (rc == 0) { Quit(); return; }
            if (!options.retry || !Retry(rc,opened,identity))
            { Message("投屏已停止。请检查连接，详情见 scrcpy-v23-last.log。"); ShowPanel(); return; }
            if (opened && elapsed.Elapsed.TotalSeconds > 30) attempt = 0;
            attempt++;
        }
    }
}
