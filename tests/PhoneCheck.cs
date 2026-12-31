using System;
using System.IO;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
internal sealed partial class Launcher
{
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    async Task UiChecks(){
        string report=Host.Here("phone-test.txt");
        try{
            await Task.Delay(800);
            for(int i=0;i<100&&busy;i++)await Task.Delay(150);
            if(busy||current==null||current.Identity==""||current.Identity!=Bridge.Read(@"..\..\dist\phone.v23.id"))
                throw new Exception("Device not matched");
            options.off=options.retry=options.record=options.remember=false;
            HandleCommand(new Command{op="start"});
            for(int i=0;i<90&&!Alive();i++)await Task.Delay(150);
            if(!Alive())throw new Exception("Mirror failed");
            await Task.Delay(1200);
            if(!Prefs.Send("wake"))throw new Exception("Toolbar failed");
            TogglePrivacy();await Task.Delay(600);
            if(IsWindowVisible(view))throw new Exception("Hide failed");
            TogglePrivacy();await Task.Delay(800);
            if(!Alive()||!IsWindowVisible(view))throw new Exception("Reveal failed");
            File.WriteAllText(report,"PASS device, mirror, toolbar event, hide and reveal");
        }catch(Exception e){File.WriteAllText(report,"FAIL "+e.Message);Quit();}
    }
}
