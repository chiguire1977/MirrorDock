using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace ScrcpyToolbar
{
    partial class ToolbarForm
    {
        readonly Dictionary<string,EventWaitHandle> signals=new Dictionary<string,EventWaitHandle>();
        readonly EventWaitHandle inUse=new EventWaitHandle(false,EventResetMode.ManualReset,Prefs.Event("busy"));
        readonly List<string> history=new List<string>();
        Preferences settings;
        DateTime stamp;
        int poll, lastNear;
        bool concealed, dark;
        TransferWindow browser;
        Color Surface {get{return dark?Color.FromArgb(32,43,60):Color.White;}}
        Color Ink {get{return dark?Color.AliceBlue:Color.FromArgb(18,32,55);}}
        void InitTools(){
            stamp=Prefs.Stamp();settings=Prefs.Read();dark=Prefs.Dark(settings);
            pinned=settings.pin;collapsed=settings.collapsed;
            layout=settings.bottom?BarLayout.Bottom:BarLayout.Side;
            foreach(string op in new[]{"privacy","wake","shot","album","files","history"})
                signals.Add(op,new EventWaitHandle(false,EventResetMode.AutoReset,Prefs.Event(op)));
            lastNear=Environment.TickCount;
        }
        void StopTools(){
            if(browser!=null)browser.Dispose();
            history.Clear();
            foreach(var e in signals.Values)e.Dispose();
            inUse.Dispose();
        }
        void Persist(Action<Preferences> edit){
            try{Prefs.Edit(edit);}catch{stamp=DateTime.MinValue;ShowBarTip("设置保存失败");}
        }
        void SyncTools(){
            DateTime now=Prefs.Stamp();
            var p=now==stamp?settings:Prefs.Read();
            bool next=Prefs.Dark(p);
            if(now==stamp&&next==dark)return;
            stamp=now;settings=p;
            if(!p.history)history.Clear();
            if(browser!=null&&!browser.IsDisposed)browser.ApplySettings(next,p.history);
            bool repaint=next!=dark;
            if(repaint){
                dark=next;BackColor=panel.BackColor=Surface;
                foreach(var m in new[]{more,transfer}){
                    while(m.Items.Count>0)m.Items[0].Dispose();
                }
                BuildMoreMenu();
            }
            if(p.pin!=pinned){pinned=p.pin;ApplyPin();}
            if(repaint||p.collapsed!=collapsed||p.bottom!=(layout==BarLayout.Bottom)){
                collapsed=p.collapsed;layout=p.bottom?BarLayout.Bottom:BarLayout.Side;
                BuildLayout();Reveal();
            }
        }
        void Reveal(){
            lastNear=Environment.TickCount;
            if(!concealed&&!Visible&&target!=IntPtr.Zero&&!Native.IsIconic(target)&&Native.IsWindowVisible(target))Show();
        }
        void AutoHideBar(){
            var zone=Bounds;zone.Inflate(S(27),S(24));
            if(!settings.autoHide||zone.Contains(Cursor.Position)||more.Visible||transfer.Visible||imageBusy)
                Reveal();
            else if(Visible&&unchecked(Environment.TickCount-lastNear)>2600){
                Hide();
#if TEST
                if(!Visible)System.IO.File.WriteAllText(Host.Here("autohide.ok"),"OK");
#endif
            }
        }
        bool ProcessTools(){
            if(++poll%6==0&&!more.Visible&&!transfer.Visible)SyncTools();
            bool hide=signals["privacy"].WaitOne(0),wake=signals["wake"].WaitOne(0);
            if(hide||!Native.IsWindowVisible(target)){
                concealed=true;Hide();more.Close();transfer.Close();
                if(browser!=null&&!browser.IsDisposed)browser.Hide();
            }else if(wake||concealed){
                concealed=false;Reveal();
                if(wake&&collapsed)RestoreToolbar();
            }
            bool available=!concealed&&!Native.IsIconic(target);
            if(!available)Hide();
            foreach(string op in new[]{"album","files","history","shot"}){
                if(!signals[op].WaitOne(0)||concealed)continue;
                if(op=="shot")Screenshot();else OpenTransfer(op);
            }
            if(imageBusy||(browser!=null&&!browser.IsDisposed&&browser.Working))inUse.Set();else inUse.Reset();
            return available;
        }
        void OpenTransfer(string mode){
            if(concealed)return;
            if(browser==null||browser.IsDisposed)
                browser=new TransferWindow(adbSerial,history);
            browser.ApplySettings(dark,settings.history);
            browser.TopMost=pinned;
            browser.OpenPage(mode);
        }
        internal static void RememberText(List<string> items,string value){
            if(String.IsNullOrWhiteSpace(value)||value.Length>4096)return;
            items.Remove(value);items.Insert(0,value);
            if(items.Count>20)items.RemoveAt(20);
        }
        void CaptureText(){
            if(settings==null||!settings.history||concealed||target==IntPtr.Zero||!Native.IsWindowVisible(target))return;
            try{
                if(!Clipboard.ContainsText())return;
                string value=Clipboard.GetText();
                RememberText(history,value);
                if(browser!=null&&!browser.IsDisposed)browser.RefreshText();
            }catch{}
        }
    }
}