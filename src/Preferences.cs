using System;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;
public class Preferences
{
    public int q=1;
    public bool retry=true,off,pin,bottom,tray=true,start,notify=true,record;
    public bool remember=true,autoHide=true,collapsed,history,adaptive;
    public string theme="system";
    public string[] keys=new[]{"Ctrl+Alt+F8","Ctrl+Alt+F9","Ctrl+Alt+F10","Ctrl+Alt+F11"};
}
internal static class Prefs
{
    internal const string FileName="prefs.v23.json";
    static string PathName {get{return Host.Here(FileName);}}
    internal static bool Dark(Preferences p) {
        if(p.theme!="system")return p.theme=="dark";
        try{return (int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0;}catch{return false;}
    }
    internal static Preferences Read(){
        var j=new JavaScriptSerializer();Preferences p=null;
        bool old=!File.Exists(PathName);
        try{p=j.Deserialize<Preferences>(File.ReadAllText(old?Host.Here("prefs.v22.json"):PathName));}catch{}
        if(p==null)p=new Preferences();
        if(old){
            p.pin=Bridge.Read("ScrcpyToolbar22.pin")=="1";
            p.bottom=Bridge.Read("ScrcpyToolbar22.layout")=="bottom";
            p.collapsed=Bridge.Read("ScrcpyToolbar22.min")=="1";
        }
        if(p.q<0||p.q>2)p.q=1;
        if(p.theme!="dark"&&p.theme!="light")p.theme="system";
        if(p.keys==null||p.keys.Length!=4)p.keys=new Preferences().keys;
        p.record=false;
        return p;
    }
    // Both processes merge only the fields the operator actually changed.
    internal static Preferences Edit(Action<Preferences> change){
        using(var m=new Mutex(false,Event("Prefs"))){
            try{if(!m.WaitOne(1800))throw new IOException("设置正被使用");}catch(AbandonedMutexException){}
            try{
                var p=Read();change(p);p.record=false;
                Bridge.Save(FileName,new JavaScriptSerializer().Serialize(p));return p;
            }finally{m.ReleaseMutex();}
        }
    }
    internal static DateTime Stamp(){return File.GetLastWriteTimeUtc(PathName);}
    internal static string Event(string op){
#if TEST
        return @"Local\ScrcpyV23Test_"+op;
#else
        return @"Local\ScrcpyV23_"+op;
#endif
    }
    internal static bool Transferring(){
        try{using(var e=EventWaitHandle.OpenExisting(Event("busy")))return e.WaitOne(0);}catch{return false;}
    }
    internal static bool Send(string op) {
        try{using(var e=EventWaitHandle.OpenExisting(Event(op)))return e.Set();}catch{return false;}
    }
}