// Standalone tests. Compile with src/ImageDecoder.cs and the same references as build.ps1.
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal static class DecoderTests {
        static void Check(bool value, string message) {
            if (!value) throw new Exception(message);
        }

        static void Save(string file, BitmapEncoder encoder, int orientation) {
            const int w = 120, h = 80;
            var data = new byte[w * h * 3];
            for (int y = 0; y < h; ++y) for (int x = 0; x < w; ++x) {
                int q = (x < w/2 ? 0 : 1) + (y < h/2 ? 0 : 2);
                for (int c=0; c<3; ++c)
                    data[(y*w+x)*3+c] = (byte)((c == q || q == 3) ? 255 : 0);
            }
            var image = BitmapSource.Create(w,h,96,96,PixelFormats.Rgb24,null,data,w*3);
            BitmapMetadata meta = null;
            if (orientation > 0) {
                bool jpg = encoder is JpegBitmapEncoder;
                meta = new BitmapMetadata(jpg ? "jpg" : "tiff");
                meta.SetQuery((jpg ? "/app1" : "") + "/ifd/{ushort=274}", (ushort)orientation);
            }
            encoder.Frames.Add(BitmapFrame.Create(image,null,meta,null));
            using (var stream = File.Create(file)) encoder.Save(stream);
        }

        static string Corners(BitmapSource image) {
            var rgb = new FormatConvertedBitmap(image,PixelFormats.Rgb24,null,0);
            int w = rgb.PixelWidth, h = rgb.PixelHeight;
            var data = new byte[w*h*3];
            rgb.CopyPixels(data, w*3, 0);
            string text = "";
            foreach (int y in new [] {h/4,3*h/4}) foreach (int x in new [] {w/4,3*w/4}) {
                int i = (w*y+x)*3;
                text += data[i] > 200 && data[i+1] > 200 ? 'W' : data[i] > 200 ? 'R' :
                    data[i+1] > 200 ? 'G' : data[i+2] > 200 ? 'B' : '?';
            }
            return text;
        }

        static void Test(BitmapEncoder encoder, string ext, int tag, string expected) {
            string path = Path.Combine(Path.GetTempPath(), "拾景-" + Guid.NewGuid().ToString("N") + ext);
            try {
                Save(path,encoder,tag);
                foreach (int bound in new [] {0, 60, 1000}) {
                    Picture pic = Task.Run(() => ImageDecoder.Load(path,bound)).Result;
                    string code = ext + " " + tag + " " + bound;
                    Check(pic.Bitmap.IsFrozen,code+" frozen");
                    Check(pic.Width == (tag >= 5 ? 80 : 120) && pic.Height == (tag >= 5 ? 120 : 80),code+" native size");
                    int divisor = bound == 60 ? 2 : 1;
                    Check(pic.Bitmap.PixelWidth == pic.Width/divisor && pic.Bitmap.PixelHeight == pic.Height/divisor,code+" scaled size");
                    if(bound==0){
                        var rect=new Int32Rect(17,8,pic.Width-26,pic.Height-23);
                        var part=Task.Run(()=>ImageDecoder.LoadRegion(path,pic.Width,pic.Height,rect,1)).Result;
                        Check(part.IsFrozen&&part.PixelWidth==rect.Width&&part.PixelHeight==rect.Height,code+" native crop dimensions");
                        var whole=new FormatConvertedBitmap(pic.Bitmap,PixelFormats.Bgra32,null,0);
                        var actualPixels=new FormatConvertedBitmap(part,PixelFormats.Bgra32,null,0);
                        var left=new byte[rect.Width*rect.Height*4];
                        var right=new byte[left.Length];
                        whole.CopyPixels(rect,left,rect.Width*4,0);
                        actualPixels.CopyPixels(right,rect.Width*4,0);
                        for(int k=0;k<left.Length;++k)
                            Check(Math.Abs(left[k]-right[k])<=2,code+" region parity");
                        var scaled=ImageDecoder.LoadRegion(path,pic.Width,pic.Height,rect,.5);
                        Check(Math.Abs(scaled.PixelWidth-rect.Width*.5)<=1&&Math.Abs(scaled.PixelHeight-rect.Height*.5)<=1,code+" scaled region");
                    }
                    using (File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
                        string actual = Corners(pic.Bitmap);
                        Check(expected == actual,code+" expected "+expected+" got "+actual);
                    }
                }
            } finally { File.Delete(path); }
        }

        [STAThread]
        public static int Main(string[] args) {
            try {
                string[] expected = {"RGBW","GRWB","WBGR","BWRG","RBGW","BRWG","WGBR","GWRB"};
                Check(ImageDecoder.Supports("image.JPEG") && ImageDecoder.Supports("a.WeBp") &&
                    !ImageDecoder.Supports("no-extension") && !ImageDecoder.Supports("a.jpg.exe"),"extensions");
                for (int i = 1; i <= 8; ++i) {
                    Test(new JpegBitmapEncoder(),".jpg",i,expected[i-1]);
                    Test(new TiffBitmapEncoder(),".tif",i,expected[i-1]);
                }
                Test(new PngBitmapEncoder(),".png",0,expected[0]);
                Test(new BmpBitmapEncoder(),".bmp",0,expected[0]);
                Test(new GifBitmapEncoder(),".gif",0,expected[0]);
                Console.WriteLine("PASS 57 decodes, 38 oriented region decodes, EXIF 1-8, file unlock and cross-thread pixels.");
                foreach (string path in args) {
                    try {
                        foreach (int size in new []{128,0}) {
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            Picture p = ImageDecoder.Load(path,size);
                            Console.WriteLine("{0} {1}x{2}: {3}x{4}, {5} ms, {6}", Path.GetFileName(path),
                                p.Width,p.Height,p.Bitmap.PixelWidth,p.Bitmap.PixelHeight,sw.ElapsedMilliseconds,p.Note);
                        }
                    } catch(Exception e) { Console.WriteLine(e); return 1; }
                }
                return 0;
            } catch (Exception e) { Console.WriteLine(e); return 1; }
        }
    }
}
