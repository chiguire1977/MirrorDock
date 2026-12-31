// Convert the approved transparent artwork to Windows icon frames and the SDL/HTML PNG.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
static class MakeIcon
{
    // Win32 small icon frames use bottom-up BGRA + a DWORD-aligned AND mask.
    static void WriteDib(Bitmap b,Stream stream)
    {
        var w = new BinaryWriter(stream);
        int n=b.Width, stride=((n+31)/32)*4;
        w.Write(40); w.Write(n); w.Write(2*n);
        w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(n*n*4);
        w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        var mask = new byte[stride*n];
        for(int y=0;y<n;y++)
            for(int x=0;x<n;x++){
                Color c=b.GetPixel(x,n-1-y);
                if(c.A==0)mask[y*stride+x/8]|=(byte)(128>>(x%8));
                w.Write(c.A==0?0:c.ToArgb());
            }
        w.Write(mask);w.Flush();
    }
    static void Main()
    {
        int[] sizes={16,20,24,28,32,36,40,48,56,64,72,80,96,128,256};
        Directory.CreateDirectory("branding");
        using (var source = new Bitmap(@"assets\icon.png"))
        using (var output = new BinaryWriter(File.Create("mirror.ico")))
        {
            if (source.Width != source.Height || source.Width < 256 || source.GetPixel(0,0).A != 0)
                throw new InvalidDataException("Expected a square transparent master PNG.");
            output.Write((short)0);output.Write((short)1);output.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            foreach(int size in sizes){
                using (var b=new Bitmap(size,size,PixelFormat.Format32bppArgb))
                using (var g=Graphics.FromImage(b))
                using (var attr=new ImageAttributes())
                using (var m=new MemoryStream())
                {
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.CompositingQuality=CompositingQuality.HighQuality;
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    attr.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(source,new Rectangle(0,0,size,size),0,0,source.Width,source.Height,GraphicsUnit.Pixel,attr);
                    if(size==256) b.Save(m,ImageFormat.Png); else WriteDib(b,m);
                    if (size==256) File.WriteAllBytes(@"branding\scrcpy.png",m.ToArray());
                    output.Write((byte)size);output.Write((byte)size);output.Write((short)0);
                    output.Write((short)1);output.Write((short)32);output.Write((int)m.Length);
                    output.Write(offset);long entry=output.BaseStream.Position;
                    output.BaseStream.Position=offset;output.Write(m.ToArray());offset+=(int)m.Length;output.BaseStream.Position=entry;
                }
            }
        }
    }
}
