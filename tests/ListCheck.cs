using System;
using System.Windows.Forms;
using System.Reflection;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using ScrcpyToolbar;
class ListCheck{
    [STAThread] static int Main(){
        Application.EnableVisualStyles();Control.CheckForIllegalCrossThreadCalls=true;
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var type=typeof(TransferWindow);
        var win=new TransferWindow("fake",new List<string>());
        win.StartPosition=FormStartPosition.Manual;win.Location=new Point(-20000,-20000);win.ShowInTaskbar=false;
        win.ApplySettings(true,false);
        var list=(ListView)type.GetField("list",flags).GetValue(win);
        bool ok=false;
        win.Shown+=async delegate{
            try{
                for(int i=0;i<4;i++){
                    win.OpenPage("files");
                    for(int j=0;j<200&&list.Items.Count<3;j++)await Task.Delay(25);
                    if(list.Items.Count!=3)throw new Exception("list count");
                    foreach(ListViewItem item in list.Items)item.Selected=true;
                    if(((HashSet<string>)type.GetField("marked",flags).GetValue(win)).Count!=2)throw new Exception("selection");
                    list.Enabled=false;list.Enabled=true;
                }
                ok=true;
            }catch(Exception e){Console.WriteLine(e.Message);}
            finally{win.Close();}
        };
        Application.Run(win);
        if(ok)Console.WriteLine("PASS refresh and reselect");
        return ok?0:1;
    }
}