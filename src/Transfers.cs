using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ScrcpyToolbar
{
    internal sealed class Entry
    {
        internal string Path;
        internal bool Folder;
        internal string Name {get{return System.IO.Path.GetFileName(Path);}}
        internal Entry(string path,bool folder=false){Path=path;Folder=folder;}
    }

    // The UI can reach shared storage only. ADB push/pull arguments are not shell arguments.
    internal sealed class Storage
    {
        readonly string select;
        internal Storage(string serial){
            if(!Bridge.Valid(serial))throw new ArgumentException("无效设备");
            select="-s "+serial+" ";
        }
        internal static bool Safe(string path){
            return path!=null&&(path=="/sdcard"||path.StartsWith("/sdcard/",StringComparison.Ordinal))&&
                !path.Any(Char.IsControl)&&path.IndexOfAny(new[]{'\\','"'})<0&&
                !path.Split('/').Skip(1).Any(p=>p==""||p=="."||p=="..");
        }
        static string Quote(string path){
            if(!Safe(path))throw new IOException("文件路径无效");
            return "'"+path.Replace("'","'\\''")+"'";
        }
        string Run(string cmd,CancellationToken stop,int timeout=20000,Stream output=null){
            string result;int rc=Host.Run(select+cmd,timeout,out result,stop,null,output);
            stop.ThrowIfCancellationRequested();
            if(rc!=0)throw new IOException(rc==-1?"操作超时":"请检查手机连接、文件权限和可用空间");
            return result;
        }
        string Shell(string body,CancellationToken stop){
            return Run("shell \""+body+"\"",stop);
        }
        internal void NameItem(string directory,string previous,string name,CancellationToken stop){
            if(String.IsNullOrWhiteSpace(name)||name.StartsWith(".")||name.Contains("/")||name.Length>120)
                throw new IOException("请输入有效名称，不能含斜杠或以点开头");
            var next=Quote(directory+"/"+name);
            if(previous==null)Shell("mkdir "+next,stop);
            else{
                if(!previous.StartsWith(directory+"/",StringComparison.Ordinal)||previous.LastIndexOf('/')!=directory.Length)
                    throw new IOException("路径已变化，请刷新");
                var old=Quote(previous);
                Shell("test ! -e "+next+" && mv -n "+old+" "+next+" && test ! -e "+old,stop);
            }
        }
        internal List<Entry> Files(string path,CancellationToken stop){
            string dir=Quote(path);
            var entries=new List<Entry>();
            foreach(bool folders in new[]{true,false}){
                var lines=Shell("find -H "+dir+" -mindepth 1 -maxdepth 1 -type "+(folders?"d":"f")+" -print0",stop);
                foreach(var item in lines.Split('\0')){
                    if(Safe(item)&&item.StartsWith(path+"/",StringComparison.Ordinal)&&item.LastIndexOf('/')==path.Length)
                        entries.Add(new Entry(item,folders));
                }
            }
            return entries.OrderByDescending(x=>x.Folder).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        internal List<Entry> Photos(CancellationToken stop){
            var result=new List<Entry>();
            string raw=Shell("content query --uri content://media/external/images/media --projection _data --sort 'date_modified DESC'",stop);
            foreach(string row in raw.Split('\n')){
                var match=Regex.Match(row.TrimEnd('\r'),@"^Row: \d+ _data=(?:/storage/emulated/\d+|/sdcard)/(.+)$");
                if(!match.Success)continue;
                string path="/sdcard/"+match.Groups[1].Value;
                if(Safe(path))result.Add(new Entry(path));
            }
            if(result.Count==0&&raw.Contains("Error"))throw new IOException("媒体库不可用，请从手机文件浏览");
            return result;
        }
        internal Bitmap Thumbnail(string path,CancellationToken stop){
            using(var data=new MemoryStream()){
                Run("exec-out \"head -c 16777216 "+Quote(path)+"\"",stop,24000,data);
                if(data.Length==0||data.Length>=16777216)return null;
                data.Position=0;
                using(var src=Image.FromStream(data,false,false)){
                    if((long)src.Width*src.Height>64000000)return null;
                    if(src.PropertyIdList.Contains(274)){
                        int orientation=src.GetPropertyItem(274).Value[0];
                        if(orientation==6)src.RotateFlip(RotateFlipType.Rotate90FlipNone);
                        if(orientation==3)src.RotateFlip(RotateFlipType.Rotate180FlipNone);
                        if(orientation==8)src.RotateFlip(RotateFlipType.Rotate270FlipNone);
                    }
                    double k=Math.Min(128.0/src.Width,100.0/src.Height);
                    int w=Math.Max(1,(int)(src.Width*k)),h=Math.Max(1,(int)(src.Height*k));
                    var thumb=new Bitmap(128,100);
                    using(var g=Graphics.FromImage(thumb)){
                        g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                        g.DrawImage(src,(128-w)/2,(100-h)/2,w,h);
                    }
                    return thumb;
                }
            }
        }
        internal string Pull(string remote,string dest,CancellationToken stop){
            Quote(remote);
            string name=Path.GetFileName(remote);
            if(name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.TrimEnd(' ','.')!=name||
                Regex.IsMatch(name,@"^(CON|NUL|AUX|PRN|COM\d|LPT\d)(\.|$)",RegexOptions.IgnoreCase))
                name="手机文件_"+Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(dest);
            string temp=Path.Combine(dest,".scrcpy-"+Guid.NewGuid().ToString("N")+".part");
            try{
                Run("pull \""+remote+"\" \""+temp+"\"",stop,600000);
                string path=Path.Combine(dest,name);
                for(int i=2;File.Exists(path)||Directory.Exists(path);i++)
                    path=Path.Combine(dest,Path.GetFileNameWithoutExtension(name)+" ("+i+")"+Path.GetExtension(name));
                File.Move(temp,path);return path;
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal void Push(string local,string dest,CancellationToken stop){
            if(!File.Exists(local))throw new IOException("请选择电脑文件");
            string target=dest+"/"+Path.GetFileName(local),final=Quote(target);
            string part=dest+"/.scrcpy-"+Guid.NewGuid().ToString("N")+".part",src=Quote(part);
            if(Shell("if [ -e "+final+" ]; then echo exists; fi",stop).Trim()!="")throw new IOException("手机已有同名文件，已跳过");
            try{
                Run("push \""+local+"\" \""+part+"\"",stop,600000);
                Shell("test ! -e "+final+" && mv -n "+src+" "+final+" && test ! -e "+src,stop);
            }catch{
                try{Shell("rm -f "+src,CancellationToken.None);}catch{}
                throw;
            }
            try{Shell("am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d 'file://"+
                String.Join("/",target.Split('/').Select(Uri.EscapeDataString)).Replace("'","%27")+"' >/dev/null",stop);}catch{}
        }
    }

    internal sealed class TransferWindow : Form
    {
        readonly Storage device;
        readonly List<string> history;
        readonly ListView list=new ListView {Dock=DockStyle.Fill,MultiSelect=true,HideSelection=false,BorderStyle=BorderStyle.None,ShowItemToolTips=true,AllowDrop=true};
        readonly Label status=new Label{Dock=DockStyle.Bottom,Height=36,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        readonly Label place=new Label{Dock=DockStyle.Top,Height=38,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        readonly FlowLayoutPanel top=new FlowLayoutPanel{Dock=DockStyle.Top,Height=46,WrapContents=false};
        readonly FlowLayoutPanel bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=48,WrapContents=false};
        readonly Dictionary<string,Button> buttons=new Dictionary<string,Button>();
        CancellationTokenSource load=new CancellationTokenSource(),job;
        List<Entry> all=new List<Entry>();
        readonly HashSet<string> marked=new HashSet<string>();
        ImageList thumbs;
        string lastReport="";
        string mode="",dir="/sdcard/Download";
        int page;
        readonly List<string> temporary=new List<string>();
        bool enabled,dark,painting,loading;
        internal bool Working {get{return job!=null;}}
        bool Album {get{return mode=="album";}}
        bool TextPage {get{return mode=="history";}}
        int PageSize {get{return Album?15:200;}}
        internal TransferWindow(string serial,List<string> memory){
            device=new Storage(serial);history=memory;
            Text="手机投屏  ·  传输";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.CenterScreen;
            Font=new Font("Microsoft YaHei UI",10);
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
            ClientSize=new Size(910,630);MinimumSize=new Size(870,460);Padding=new Padding(18,12,18,9);
            Controls.AddRange(new Control[]{list,place,top,bottom,status});
            Add(top,"album","手机相册",()=>OpenPage("album"));
            Add(top,"files","手机文件",()=>OpenPage("files"));
            Add(top,"history","剪贴板历史",()=>OpenPage("history"));
            Add(top,"root","内部存储",()=>Navigate("/sdcard"));
            Add(top,"up","上一级",()=>Navigate(dir.Substring(0,dir.LastIndexOf('/'))));
            Add(top,"reload","刷新",()=>{lastReport="";Reload();});
            Add(top,"manage","管理",OpenActions);
            Add(bottom,"prev","上一页",()=>ShowPage(page-1));
            Add(bottom,"next","下一页",()=>ShowPage(page+1));
            Add(bottom,"select","全选本页",()=>{foreach(ListViewItem item in list.Items)item.Selected=true;});
            Add(bottom,"clear","取消选择",()=>{marked.Clear();list.SelectedIndices.Clear();UpdateButtons();});
            Add(bottom,"pull","下载所选",ChooseFolder);
            Add(bottom,"push","上传文件",ChooseFiles);
            Add(bottom,"copy","复制所选",CopyText);
            Add(bottom,"erase","清空历史",()=>{history.Clear();RefreshText();});
            Add(bottom,"stop","取消传输",()=>{if(job!=null)job.Cancel();});
            list.SelectedIndexChanged+=delegate{if(!painting)UpdateButtons();};
            list.ItemSelectionChanged+=(s,e)=>{
                if(painting||TextPage||e.Item==null)return;
                var item=e.Item.Tag as Entry;
                if(item==null||item.Folder)return;
                if(e.IsSelected)marked.Add(item.Path);else marked.Remove(item.Path);
                UpdateButtons();
            };
            list.DoubleClick+=delegate{
                if(Working||list.SelectedItems.Count!=1)return;
                if(TextPage){CopyText();return;}
                var item=(Entry)list.SelectedItems[0].Tag;
                if(item.Folder)Navigate(item.Path);else ChooseFolder();
            };
            list.DragEnter+=(s,e)=>{if(!Working&&mode=="files"&&e.Data.GetDataPresent(DataFormats.FileDrop)&&!exporting)e.Effect=DragDropEffects.Copy;};
            list.DragDrop+=(s,e)=>{
                if(!Working&&mode=="files"&&!exporting){
                    var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                    if(paths!=null)Transfer(paths,dir,true,false);
                }
            };
            list.ItemDrag+=delegate{if(!Working&&!TextPage&&marked.Count>0)DragFiles();};
            list.KeyDown+=(s,e)=>{
                if(e.Control&&e.KeyCode==Keys.A&&!TextPage)buttons["select"].PerformClick();
                if(e.KeyCode==Keys.Back&&mode=="files")buttons["up"].PerformClick();
            };
            FormClosing+=(s,e)=>{if(Working&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                ClearDragFiles();
                load.Cancel();if(job!=null)job.Cancel();if(thumbs!=null)thumbs.Dispose();}
            base.Dispose(disposing);
        }
        void Add(FlowLayoutPanel parent,string key,string text,Action action){
            var b=new Button{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlatStyle=FlatStyle.Flat,
                Text=text,Padding=new Padding(6,3,6,3),Margin=new Padding(0,3,8,3),Cursor=Cursors.Hand};
            b.FlatAppearance.BorderSize=0;b.Click+=delegate{action();};
            parent.Controls.Add(b);buttons.Add(key,b);
        }
        internal void ApplySettings(bool night,bool allow){
            dark=night;enabled=allow;
            ForeColor=list.ForeColor=dark?Color.AliceBlue:Color.FromArgb(25,46,74);
            BackColor=dark?Color.FromArgb(24,34,51):Color.FromArgb(238,246,255);
            list.BackColor=dark?Color.FromArgb(36,49,70):Color.White;
            if(TextPage)RefreshText();
            UpdateButtons();
        }
        void UpdateButtons(){
            foreach(var kv in buttons){
                bool active=kv.Key==mode||kv.Key=="pull"&&marked.Count>0||kv.Key=="copy"&&enabled;
                kv.Value.BackColor=active?Color.FromArgb(6,99,219):list.BackColor;
                kv.Value.ForeColor=active?Color.White:ForeColor;
                kv.Value.Enabled=!Working;
            }
            foreach(string key in new[]{"root","up","push","manage"})buttons[key].Visible=mode=="files";
            foreach(string key in new[]{"select","clear","pull","prev","next","reload"})buttons[key].Visible=!TextPage;
            buttons["copy"].Visible=buttons["erase"].Visible=TextPage;
            buttons["copy"].Enabled=enabled&&list.SelectedItems.Count==1;
            buttons["erase"].Enabled=enabled&&history.Count>0;
            if(Working)foreach(Control b in bottom.Controls)b.Visible=false;
            buttons["stop"].Visible=buttons["stop"].Enabled=Working;
            buttons["pull"].Text="下载所选 ("+marked.Count+")";
            buttons["pull"].Enabled=buttons["clear"].Enabled=marked.Count>0&&!Working;
            buttons["up"].Enabled=dir!="/sdcard"&&!Working;
            buttons["prev"].Enabled=!loading&&page>0&&!Working;
            buttons["next"].Enabled=!loading&&(page+1)*PageSize<all.Count&&!Working;
        }
        internal void OpenPage(string name){
            #if TEST
            StartPosition=FormStartPosition.Manual;Location=new Point(-18000,-18000);ShowInTaskbar=false;
            if(!Visible)Show();
#else
            if(!Visible)Show();WindowState=FormWindowState.Normal;Activate();
#endif
            if(Working)return;
            mode=name;lastReport="";Reload();
#if TEST
            SnapTest(name);
#endif
        }
        #if TEST
        async void SnapTest(string pageName){
            await Task.Delay(pageName=="album"?900:510);
            if(IsDisposed||pageName!=mode)return;
            if(Album&&list.Items.Count>1){list.Items[0].Selected=true;list.Items[1].Selected=true;
                if(marked.Count!=2)File.AppendAllText(Host.Here("test.log"),"FAILED multi\n");
            }
            using(var bitmap=new Bitmap(Width,Height)){
                DrawToBitmap(bitmap,new Rectangle(0,0,Width,Height));
                bitmap.Save(Host.Here(pageName+".png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            File.AppendAllText(Host.Here("test.log"),mode+" "+list.Items.Count+" "+(thumbs==null?0:thumbs.Images.Count)+"\n");
        }
#endif
        void Navigate(string path){if(Storage.Safe(path)){dir=path;lastReport="";Reload();}}
        CancellationToken ResetView(){
            load.Cancel();load.Dispose();load=new CancellationTokenSource();
            painting=true;
            list.Items.Clear();
            list.LargeImageList=null;
            if(thumbs!=null){thumbs.Dispose();thumbs=null;}
            list.Columns.Clear();list.MultiSelect=!TextPage;
            list.View=Album?View.LargeIcon:View.Details;
            if(Album){
                thumbs=new ImageList{ColorDepth=ColorDepth.Depth32Bit,ImageSize=new Size(128,100)};
                using(var placeholder=new Bitmap(128,100)){
                    using(var g=Graphics.FromImage(placeholder))
                    using(var pen=new Pen(dark?Color.SlateGray:Color.LightSteelBlue,2)){
                        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.DrawRectangle(pen,43,33,42,32);g.DrawEllipse(pen,69,38,7,7);
                        g.DrawLines(pen,new[]{new Point(44,60),new Point(56,46),new Point(69,60),new Point(76,53),new Point(84,61)});
                    }
                    thumbs.Images.Add(placeholder);list.LargeImageList=thumbs;
                    IntPtr handle=thumbs.Handle;
                }
            }else{
                list.Columns.Add(TextPage?"双击复制":"名称",TextPage?list.ClientSize.Width-26:list.ClientSize.Width-140);
                if(!TextPage)list.Columns.Add("类型",110);
                list.FullRowSelect=true;
            }
            painting=false;return load.Token;
        }
        async void Reload(){
            page=0;marked.Clear();all.Clear();loading=false;staged=null;
            if(TextPage){RefreshText();return;}
            var token=ResetView();loading=true;UpdateButtons();
            place.Text=Album?"手机相册":dir;status.Text="正在读取…";
            bool photo=Album;string folder=dir;
            try{
                var entries=await Task.Run(()=>photo?device.Photos(token):device.Files(folder,token));
                if(token.IsCancellationRequested)return;
                all=entries;loading=false;ShowPage(0);
            }catch(Exception ex){if(!token.IsCancellationRequested){loading=false;status.Text=ex.Message;UpdateButtons();}}
        }
        async void ShowPage(int n){
            var token=ResetView();page=n;
            var entries=all.Skip(page*PageSize).Take(PageSize).ToArray();
            painting=true;
            list.BeginUpdate();
            foreach(var entry in entries){
                var item=new ListViewItem(entry.Name,Album?0:-1){Tag=entry,ToolTipText=entry.Path};
                if(!Album)item.SubItems.Add(entry.Folder?"文件夹":"文件");
                list.Items.Add(item);
            }
            list.EndUpdate();
            foreach(ListViewItem item in list.Items)
                if(marked.Contains(((Entry)item.Tag).Path))item.Selected=true;
            painting=false;UpdateButtons();
            place.Text=(Album?"最近图片":dir)+"   ·   "+all.Count+" 项   ·   "+(page+1)+" / "+Math.Max(1,(all.Count+PageSize-1)/PageSize)+" 页";
            status.Text=lastReport!=""?lastReport:Album?"按 Ctrl 或 Shift 多选，支持跨页下载。大图或不支持的格式仅显示文件名。":"双击打开文件夹或下载文件。可拖入电脑文件，也可将所选文件拖到电脑。";
            if(!Album)return;
            for(int i=0;i<entries.Length;i++){
                try{
                    using(var b=await Task.Run(()=>device.Thumbnail(entries[i].Path,token))){
                        if(token.IsCancellationRequested)return;
                        if(b!=null){thumbs.Images.Add(b);list.Items[i].ImageIndex=thumbs.Images.Count-1;}
                    }
                }catch{if(token.IsCancellationRequested)return;}
            }
        }
        internal void RefreshText(){
            if(!TextPage)return;
            ResetView();
            place.Text=enabled?"本次投屏  ·  最近 20 条短文本，仅保存在内存中":"剪贴板历史已关闭";
            status.Text=enabled?"关闭历史或退出工具栏后自动清空。请留意复制的敏感信息。":"如需使用，请到投屏控制台的「设置 → 常规」开启。";
            if(enabled)foreach(string value in history)list.Items.Add(new ListViewItem(value.Replace('\n',' ').Replace('\r',' ')){Tag=value});
            UpdateButtons();
        }
        void CopyText(){
            if(!enabled||list.SelectedItems.Count!=1)return;
            try{Clipboard.SetText((string)list.SelectedItems[0].Tag);status.Text="已复制到电脑剪贴板";}catch{status.Text="剪贴板被占用";}
        }

        void ChooseFolder(){
            if(marked.Count==0||Working)return;
            using(var picker=new FolderBrowserDialog{Description="选择电脑保存目录，同名文件会自动改名"}){
                if(picker.ShowDialog(this)==DialogResult.OK)Transfer(marked.ToArray(),picker.SelectedPath,false,false);
            }
        }
        void ChooseFiles(){
            using(var picker=new OpenFileDialog{Multiselect=true,Title="上传到 "+dir}){
                if(picker.ShowDialog(this)==DialogResult.OK)Transfer(picker.FileNames,dir,true,false);
            }
        }
        void OpenActions(){
            var menu=new ContextMenuStrip{BackColor=list.BackColor,ForeColor=ForeColor};
            menu.Items.Add("新建文件夹",null,delegate{ChangeName(null);});
            var picked=list.SelectedItems.Count==1?list.SelectedItems[0].Tag as Entry:null;
            menu.Items.Add("重命名所选项",null,delegate{ChangeName(picked);}).Enabled=picked!=null;
            menu.Closed+=delegate{BeginInvoke((MethodInvoker)delegate{menu.Dispose();});};
            menu.Show(buttons["manage"],new Point(0,buttons["manage"].Height));
        }
        async void ChangeName(Entry entry){
            if(Working||mode!="files")return;
            string name;
            using(var dialog=new Form{Text=entry==null?"新建文件夹":"重命名",ClientSize=new Size(440,135),Font=Font,BackColor=BackColor,
                ForeColor=ForeColor,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false}){
                var field=new TextBox{Text=entry==null?"":entry.Name,Left=18,Top=20,Width=404,BackColor=list.BackColor,ForeColor=ForeColor};
                var submit=new Button{Text="确定",Left=312,Top=74,Width=110,Height=40,DialogResult=DialogResult.OK,BackColor=list.BackColor,FlatStyle=FlatStyle.Flat};
                dialog.Controls.AddRange(new Control[]{field,submit});dialog.AcceptButton=submit;
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                name=field.Text.Trim();
            }
            job=new CancellationTokenSource();var token=job.Token;
            list.Enabled=false;UpdateButtons();
            try{
                await Task.Run(()=>device.NameItem(dir,entry==null?null:entry.Path,name,token));
                lastReport=entry==null?"已创建文件夹":"已重命名";
            }catch{lastReport="操作未完成，请检查名称、同名项及目录权限。";}
            finally{job.Dispose();job=null;}
            if(!IsDisposed){list.Enabled=true;Reload();}
        }
        void ClearDragFiles(){
            foreach(string path in temporary){
                try{File.Delete(path);Directory.Delete(Path.GetDirectoryName(path));}catch{}
            }
            temporary.Clear();staged=null;
        }
        bool exporting;
        string[] staged,selection;
        void Export(){
            exporting=true;
            try{list.DoDragDrop(new DataObject(DataFormats.FileDrop,staged),DragDropEffects.Copy);}
            finally{exporting=false;}
        }
        void DragFiles(){
            if(staged!=null&&marked.SetEquals(selection)&&staged.All(File.Exists)){Export();return;}
            ClearDragFiles();
            var temp=Path.Combine(Path.GetTempPath(),"ScrcpyDrag23",Guid.NewGuid().ToString("N"));
            Transfer(marked.ToArray(),temp,false,true);
        }
        async void Transfer(string[] paths,string dest,bool upload,bool drag){
            if(Working||paths.Length==0)return;
            job=new CancellationTokenSource();var token=job.Token;
            UpdateButtons();list.Enabled=false;
            var done=new List<string>();string failure="";
            try{
                foreach(var path in paths){
                    if(token.IsCancellationRequested)break;
                    status.Text=(upload?"上传 ":drag?"正在为拖出准备文件，请按住鼠标 ":"下载 ")+(Array.IndexOf(paths,path)+1)+" / "+paths.Length+"  "+Path.GetFileName(path);
                    try{
                        string target=await Task.Run(delegate{
                            if(!upload)return device.Pull(path,dest,token);
                            device.Push(path,dest,token);return path;
                        });
                        done.Add(target);if(drag)temporary.Add(target);
                    }catch(OperationCanceledException){break;}
                    catch(Exception e){failure=e.Message;}
                }
            }finally{
                job.Dispose();job=null;
            }
            if(IsDisposed){ClearDragFiles();return;}
            list.Enabled=true;UpdateButtons();
            if(upload&&done.Count>0)Reload();
            status.Text=lastReport=(token.IsCancellationRequested?"已取消":"已完成")+" "+done.Count+" / "+paths.Length+"  "+failure;
            if(drag&&done.Count==paths.Length){
                staged=done.ToArray();selection=paths;
                status.Text="文件准备就绪，可再次拖到目标文件夹。";
                if(Visible&&(Control.MouseButtons&MouseButtons.Left)!=0)Export();
            }
        }
    }
}