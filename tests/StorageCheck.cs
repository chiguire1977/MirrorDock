using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Drawing;
using System.Drawing.Imaging;
using ScrcpyToolbar;
using System.Windows.Forms;
using System.Reflection;
using System.Threading.Tasks;
using System.Collections.Generic;
class StorageCheck {
    static void Check(bool ok,string what){if(!ok)throw new Exception(what);Console.WriteLine("PASS "+what);}
    static async Task WaitReady(Func<bool> ready){
        var sw=System.Diagnostics.Stopwatch.StartNew();
        do{
            if(!(SynchronizationContext.Current is WindowsFormsSynchronizationContext))throw new Exception("Invalid UI context");
            if(ready())return;
            await Task.Delay(30);
        }while(sw.ElapsedMilliseconds<30000);
        throw new Exception("Transfer UI timeout");
    }
    static void CheckDrop(string key,string dir,string local,string path){
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var type=typeof(TransferWindow);
        using(var win=new TransferWindow(key,new List<string>())){
            win.StartPosition=FormStartPosition.Manual;win.Location=new Point(-20000,-20000);win.ShowInTaskbar=false;
            win.ApplySettings(true,false);
            var list=(ListView)type.GetField("list",flags).GetValue(win);
            type.GetField("dir",flags).SetValue(win,dir);
            Exception failure=null;
            win.Shown+=async delegate{
            try{
            win.OpenPage("files");
            await WaitReady(()=>list.Items.Count==1);
            var two=Path.Combine(local,"drop.png");
            File.Copy(path,two);
            var data=new DataObject(DataFormats.FileDrop,new string[]{two});
            var drag=new DragEventArgs(data,1,10,10,DragDropEffects.Copy,DragDropEffects.None);
            typeof(Control).GetMethod("OnDragEnter",flags).Invoke(list,new object[]{drag});
            Check(drag.Effect==DragDropEffects.Copy,"drag-in accepted");
            typeof(Control).GetMethod("OnDragDrop",flags).Invoke(list,new object[]{drag});
            await WaitReady(()=>!win.Working&&list.Items.Count==2);
            Check(list.Items.Cast<ListViewItem>().Any(i=>i.Text=="drop.png"),"drop upload and refresh");
            foreach(ListViewItem item in list.Items)item.Selected=true;
            var marked=(HashSet<string>)type.GetField("marked",flags).GetValue(win);
            Check(marked.Count==2,"select both");
            var output=Path.Combine(local,"out");
            type.GetMethod("Transfer",flags).Invoke(win,new object[]{marked.ToArray(),output,false,false});
            await WaitReady(()=>!win.Working);
            Check(Directory.GetFiles(output).Length==2&&Directory.GetFiles(output).All(f=>File.ReadAllBytes(f).SequenceEqual(File.ReadAllBytes(path))),"multi download bytes");
            foreach(string f in Directory.GetFiles(output))File.Delete(f);
            Directory.Delete(output);
             }catch(Exception ex){failure=ex;}
            finally{win.Close();}
            };
            Application.Run(win);
            if(failure!=null)throw failure;
        }
    }
    [STAThread] static int Main(string[] args){
        Application.EnableVisualStyles();Control.CheckForIllegalCrossThreadCalls=true;
        string root="/sdcard/Download/scrcpyV23_"+Guid.NewGuid().ToString("N");
        string local=Host.Here("sample_"+Guid.NewGuid().ToString("N"));
        var token=CancellationToken.None;
        bool made=false;
        string result;
        try{
            var phone=new Bridge(token).Probe(args[0]);
            Check(phone!=null&&phone.Identity!=""&&phone.Identity==File.ReadAllText(args[1]).Trim(),"matched device");
            var d=new Storage(phone.Key);
            Check(d.Files("/sdcard",token).Any(x=>x.Folder&&x.Name=="Download"),"storage root");
            Check(!Storage.Safe("/sdcard/../data")&&!Storage.Safe("/sdcard/x\"")&&!Storage.Safe("/sdcard/a\\b"),"path validation");
            made=Host.Run("-s "+phone.Key+" shell mkdir "+root,6000,out result)==0;
            Check(made,"isolated directory");Directory.CreateDirectory(local);
            d.NameItem(root,null,"临时目录",token);
            d.NameItem(root,root+"/临时目录","重命名",token);
            Check(d.Files(root,token).Any(x=>x.Folder&&x.Name=="重命名"),"mkdir and rename");
            Check(Host.Run("-s "+phone.Key+" shell rmdir "+root+"/重命名",6000,out result)==0,"remove test subdirectory");
            string name="测试 A's $1 & (2).png",path=Path.Combine(local,name);
            using(var b=new Bitmap(340,200)){
                using(var g=Graphics.FromImage(b)){g.Clear(Color.AliceBlue);g.FillEllipse(Brushes.SteelBlue,115,45,110,110);}
                b.Save(path,ImageFormat.Png);
            }
            d.Push(path,root,token);
            bool skip=false;try{d.Push(path,root,token);}catch(IOException){skip=true;}
            Check(skip,"no overwrite");
            var files=d.Files(root,token);
            Check(files.Count==1&&files[0].Name==name,"list / unicode / quoting");
            using(var t=d.Thumbnail(files[0].Path,token))Check(t!=null&&t.Width==128&&t.GetPixel(64,50).B>100,"thumbnail");
            var pulled=d.Pull(files[0].Path,local,token);
            Check(path!=pulled&&File.ReadAllBytes(pulled).SequenceEqual(File.ReadAllBytes(path)),"pull / collision / bytes");
            CheckDrop(phone.Key,root,local,path);
            Check(d.Photos(token).Any(p=>p.Path==root+"/"+name),"MediaStore album");
            return 0;
        }catch(Exception e){Console.WriteLine(e.ToString());return 1;}
        finally{
            if(made){
                int rc=Host.Run("-s "+args[0]+" shell \"rmdir "+root+"/临时目录 "+root+"/重命名 2>/dev/null; rm -f "+root+"/*.png && rmdir "+root+" && test ! -e "+root+"\"",6000,out result);
                Console.WriteLine((rc==0?"PASS ":"FAIL ")+"cleanup");
            }
            string output=Path.Combine(local,"out");
            if(Directory.Exists(output)){foreach(string f in Directory.GetFiles(output))File.Delete(f);Directory.Delete(output);}
            if(Directory.Exists(local))foreach(string f in Directory.GetFiles(local))File.Delete(f);
            if(Directory.Exists(local))Directory.Delete(local);
        }
    }
}