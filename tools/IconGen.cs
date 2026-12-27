using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Collections.Generic;
class IconGen
{
    static void Main(string[] args)
    {
        int[] sizes = {16,20,24,32,40,48,64,128,256};
        List<byte[]> pngs = new List<byte[]>();
        foreach(int n in sizes)
        using (Bitmap b = new Bitmap(n,n))
        using (Graphics g = Graphics.FromImage(b))
        using (GraphicsPath path = new GraphicsPath())
        using (SolidBrush dark=new SolidBrush(Color.FromArgb(19,64,55)))
        using (SolidBrush sea=new SolidBrush(Color.FromArgb(35,136,115)))
        using (SolidBrush mint=new SolidBrush(Color.FromArgb(141,227,197)))
        using (var stream = new MemoryStream())
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform(n/32f,n/32f);
            path.AddArc(1,1,16,16,180,90);path.AddArc(15,1,16,16,270,90);
            path.AddArc(15,15,16,16,0,90);path.AddArc(1,15,16,16,90,90);path.CloseFigure();
            g.FillPath(mint,path);g.FillEllipse(dark,7.2f,7.2f,7,7);
            g.FillPolygon(dark,new Point[]{new Point(4,22),new Point(11,16),new Point(15,19),new Point(22,11),new Point(28,19),new Point(28,23),new Point(6,25)});
            g.FillPolygon(sea,new Point[]{new Point(5,24),new Point(14,20),new Point(19,22),new Point(27,19),new Point(28,23),new Point(25,27),new Point(9,27)});
            b.Save(stream, ImageFormat.Png);pngs.Add(stream.ToArray());
        }
        using (var w = new BinaryWriter(File.Create(args[0])))
        {
            w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++){
                w.Write((byte)sizes[i]);w.Write((byte)sizes[i]);w.Write((short)0);w.Write((short)1);
                w.Write((short)32);w.Write(pngs[i].Length);w.Write(offset);offset+=pngs[i].Length;
            }
            foreach(var p in pngs)w.Write(p);
        }
    }
}
