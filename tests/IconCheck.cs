using System;
using System.IO;
using System.Threading.Tasks;
using System.Drawing.Imaging;
using Microsoft.Web.WebView2.Core;

internal sealed partial class Launcher
{
    async Task UiChecks()
    {
        try {
            await Task.Delay(1300);
            File.WriteAllText(Host.Here("icons.log"),"window "+Icon.Width+" tray "+trayIcon.Icon.Width+"\n");
            using(var t=trayIcon.Icon.ToBitmap()) t.Save(Host.Here("Tray.png"),ImageFormat.Png);
            using(var b=new System.Drawing.Bitmap(224,88)){
                using(var g=System.Drawing.Graphics.FromImage(b)){
                    g.Clear(System.Drawing.Color.White);
                    g.DrawIcon(trayIcon.Icon,8,32);
                    g.DrawIcon(Icon,46,20);
                    using(var app=System.Drawing.Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath))
                        g.DrawIcon(app,115,20);
                }
                b.Save(Host.Here("Native.png"),ImageFormat.Png);
            }
            foreach(var name in new[]{"Home","About"}) {
                if(name=="About")await web.CoreWebView2.ExecuteScriptAsync("go('prefs');section=4;render()");
                await Task.Delay(360);
                string ok=await web.CoreWebView2.ExecuteScriptAsync(
                    "document.querySelectorAll('img.logo').length==="+(name=="Home"?"1":"2")+"&&[...document.querySelectorAll('img.logo')].every(i=>i.naturalWidth===256&&i.complete)");
                File.AppendAllText(Host.Here("icons.log"),name+" "+ok+"\n");
                using(var f=File.Create(Host.Here(name+".png")))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,f);
            }
        } catch(Exception ex){ File.AppendAllText(Host.Here("icons.log"),ex.ToString()); }
        finally{Quit();}
    }
}
