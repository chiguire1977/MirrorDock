using System;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
class VerifyIcons
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint PrivateExtractIcons(string file,int index,int w,int h,out IntPtr icon,out uint id,uint count,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
    static string Read(string file,int n)
    {
        IntPtr h;uint id;
        if(PrivateExtractIcons(Path.GetFullPath(file),0,n,n,out h,out id,1,0)!=1||h==IntPtr.Zero)throw new Exception(file+" extract "+n);
        try{
            using(var b=new Bitmap(n,n))using(var g=Graphics.FromImage(b))using(var m=new MemoryStream()){
                g.DrawIcon(Icon.FromHandle(h),0,0);
                if(b.GetPixel(0,0).A>8||b.GetPixel(n/2,n/2).A<180)throw new Exception("alpha "+n);
                b.Save(m,System.Drawing.Imaging.ImageFormat.Png);
                return Convert.ToBase64String(m.ToArray());
            }
        }finally{DestroyIcon(h);}
    }
    static int Main(string[] args){
        try{
            var bytes=File.ReadAllBytes("mirror.ico");int count=BitConverter.ToUInt16(bytes,4);
            if(count!=15)return 1;
            for(int i=0;i<count;i++){
                int n=bytes[6+i*16];if(n==0)n=256;
                var truth=Read("mirror.ico",n);
                foreach(string file in args)if(Read(file,n)!=truth)throw new Exception(file+" mismatch "+n);
                Console.Write(n+" ");
            }
            Console.WriteLine("PASS "+args.Length+" executables");return 0;
        }catch(Exception ex){Console.WriteLine(ex.Message);return 1;}
    }
}
