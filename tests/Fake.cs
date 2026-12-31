using System;
using System.Threading;
using System.IO;
using System.Windows.Forms;
using System.Drawing;

class Fake
{
    [STAThread] static int Main(string[] a)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        string mode = Environment.GetEnvironmentVariable("V21_FAKE");
        string key = "192.0.2.11:5555";
        string other = "192.0.2.12:42222";
        if (String.IsNullOrEmpty(mode)) return 9;
        if (a.Length==2 && a[0]==key) { File.AppendAllText("toolbar",String.Join(" ",a)+"\n"); return 0; }
        if (a[0].StartsWith("--serial="))
        {
            bool first = !File.Exists("opened");
            File.AppendAllText("opened", String.Join(" ",a)+"\n");
            if (mode == "error") return 1;
            var form = new Form { Text = "V21 fake mirror", StartPosition=FormStartPosition.Manual,
                Location = new Point(-20000,-20000), Size = new Size(300,500), ShowInTaskbar = true, Opacity = 0.01, ShowIcon = false };
            var timer = new System.Windows.Forms.Timer {Interval=first?9800:1800};
            timer.Tick += delegate { form.Close(); };
            timer.Start();
            Application.Run(form);
            return first ? 2 : 0;
        }
        if (a[0]=="hang") { Console.WriteLine("start"); Thread.Sleep(9000); return 0; }
        if (a[0]=="flood") { Console.Write(new string('a',200000)); Console.Error.Write(new string('b',200000)); return 0; }
        if (a[0]=="binary") { Console.OpenStandardOutput().Write(new byte[]{0,255,13,10},0,4); return 0; }
        File.AppendAllText("calls",String.Join(" ",a)+"\n");
        if (a[0]=="pair") { if (a.Length==2 && Console.ReadLine()=="012345") Console.WriteLine("Successfully paired"); return 0; }
        if (a[0]=="devices")
        {
            Console.WriteLine("List of devices attached");
            if (mode=="usb") Console.WriteLine("USBTEST\tdevice");
            else if (mode!="empty") Console.WriteLine(key+"\t"+(mode=="offline" ? "offline" : mode=="denied" ? "unauthorized" : "device"));
            if(mode=="two") Console.WriteLine(other+"\tdevice");
        }
        if(a[0]=="mdns" && mode=="change") Console.WriteLine("host\t_adb-tls-connect._tcp.\t"+other);
        if(a[0]=="-s")
        {
            if(a[2]=="exec-out"&&a[3].Contains("head -c")){
                using(var bitmap=new Bitmap(320,180)){
                    using(var g=Graphics.FromImage(bitmap)){g.Clear(Color.LightSteelBlue);g.FillEllipse(Brushes.RoyalBlue,96,25,130,130);}
                    using(var ms=new MemoryStream()){bitmap.Save(ms,System.Drawing.Imaging.ImageFormat.Png);ms.WriteTo(Console.OpenStandardOutput());}
                }
                return 0;
            }
            if(a[2]=="get-state") Console.WriteLine(mode=="empty" ? "offline":"device");
            if(a[2]=="shell")
            {
                if(a[3].StartsWith("content query")){
                    for(int i=0;i<18;i++)Console.WriteLine("Row: "+i+" _data=/storage/emulated/0/Pictures/示例 "+(i+1)+".png");
                }
                else if(a[3].StartsWith("find -H"))Console.Write(a[3].Contains("-type d")?"/sdcard/Download/照片\0":"/sdcard/Download/样本.png\0/sdcard/Download/文档.pdf\0");
                else if(a[3]=="ip") Console.WriteLine("inet 192.0.2.11/24");
                else if(mode=="bad") Console.WriteLine("error");
                else Console.WriteLine("V21_OK\n"+(mode=="noid" ? "" : (mode=="change" && a[1]==key || mode=="two" && a[1]==other || mode=="wrong") ? "ph2":"ph1")+"\n测试手机");
            }
            if(a[2]=="tcpip") Console.WriteLine("restarting in TCP mode port: 5555");
        }
        return 0;
    }
}