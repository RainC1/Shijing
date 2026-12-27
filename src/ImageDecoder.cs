using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed class Picture {
        public BitmapSource Bitmap;
        // Full-resolution dimensions after the file's orientation has been applied.
        public int Width, Height;
        public long Bytes;
        public string Note;
    }

    internal static class ImageDecoder {
        internal const string Patterns =
            "*.jpg;*.jpeg;*.jpe;*.jfif;*.png;*.bmp;*.dib;*.gif;*.tif;*.tiff;*.ico;" +
            "*.webp;*.heic;*.heif;*.avif;*.jxl;*.jxr;*.wdp;*.hdp";
        internal const string Filter = "图片文件|" + Patterns + "|所有文件|*.*";
        private const long MaxDecodedBytes = 256L * 1024 * 1024;
        private const int MaxEdge = 32768;

        internal static bool Supports(string path) {
            if (String.IsNullOrEmpty(path)) return false;
            try {
                string ext = Path.GetExtension(path);
                return ext.Length > 1 && ext.Length <= 5 &&
                    (Patterns + ";").IndexOf("*" + ext + ";", StringComparison.OrdinalIgnoreCase) >= 0;
            } catch (ArgumentException) { return false; }
        }

        internal static Picture Load(string path, int maxSide) {
            if (maxSide < 0) throw new ArgumentOutOfRangeException("maxSide");
            if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("请先选择一张本地图片。");
            try {
                // No UriSource or shell thumbnail cache. All pixels are materialized
                // while the stream is open, and the source file can be moved at any time.
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete, 32768, FileOptions.None)) {
                    return Decode(stream, maxSide);
                }
            } catch (UnauthorizedAccessException e) {
                throw new IOException("没有权限读取此文件。", e);
            } catch (FileNotFoundException e) {
                throw new IOException("图片已被移动或删除。", e);
            } catch (DirectoryNotFoundException e) {
                throw new IOException("找不到图片所在的文件夹。", e);
            } catch (InvalidDataException) {
                throw;
            } catch (OutOfMemoryException e) {
                throw new InvalidDataException("无法解码，图片尺寸过大或可用内存不足。", e);
            } catch (IOException e) {
                throw new IOException("读取图片失败，请检查文件是否可用。", e);
            } catch (Exception e) {
                throw new InvalidDataException("图片损坏或系统缺少对应的图像解码器。", e);
            }
        }

        internal static Picture Decode(Stream stream, int maxSide, int frameNumber=0) {
            if (stream.Length == 0) throw new InvalidDataException("图片文件为空。");
            // Delay decoding until the scale is known. In particular, thumbnail
            // requests must not first allocate the full-resolution pixel buffer.
            var decoder = BitmapDecoder.Create(stream,
                BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);
            if (decoder.Frames.Count == 0) throw new InvalidDataException("文件中没有可显示的图片。");
            if(frameNumber<0||frameNumber>=decoder.Frames.Count)throw new InvalidDataException("找不到指定页。");
            BitmapFrame frame = decoder.Frames[frameNumber];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w <= 0 || h <= 0 || (long)w * h > 512L * 1024 * 1024)
                throw new InvalidDataException("图片尺寸异常或超过当前解码上限。");

            int orientation = GetOrientation(frame);
            int pixelSize = Math.Max(4, (frame.Format.BitsPerPixel + 7) / 8);
            double edge = Math.Max(w, h);
            double desired = maxSide == 0 ? 1.0 : Math.Min(1.0, maxSide / edge);
            double scale = Math.Min(desired, Math.Min(MaxEdge / edge,
                Math.Sqrt(MaxDecodedBytes / ((double)w * h * pixelSize))));
            string note = "";
            if (scale < desired) note = "超大图片，已限制预览分辨率";
            else if (decoder is TiffBitmapDecoder && decoder.Frames.Count > 1)
                note = "多页 TIFF · 按 B 阅读";

            BitmapSource pixels = frame;
            if (scale < 1.0) {
                int targetW = Math.Max(1, (int)Math.Round(w * scale));
                int targetH = Math.Max(1, (int)Math.Round(h * scale));
                pixels = new TransformedBitmap(pixels, new ScaleTransform((double)targetW / w, (double)targetH / h));
            }
            if (orientation > 1)
                pixels = new TransformedBitmap(pixels, OrientationTransform(orientation));

            var cached = new CachedBitmap(pixels, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            cached.Freeze();
            return new Picture {
                Bitmap = cached,
                Width = orientation >= 5 ? h : w,
                Height = orientation >= 5 ? w : h,
                Bytes = (long)cached.PixelWidth * cached.PixelHeight * Math.Max(4, (cached.Format.BitsPerPixel + 7) / 8),
                Note = note
            };
        }

        // Inspect only the frame header, before allocating a pixel buffer.
        internal static Int32Rect Inspect(Stream stream,int index,out int count){
            var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat|
                BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            count=decoder is TiffBitmapDecoder?decoder.Frames.Count:1;
            if(index<0||index>=count)throw new InvalidDataException("找不到指定页。");
            var frame=decoder.Frames[index];
            int w=frame.PixelWidth,h=frame.PixelHeight;
            if(w<=0||h<=0||(long)w*h>512L*1024*1024)throw new InvalidDataException("图片尺寸超过当前解码上限。");
            return GetOrientation(frame)>=5?new Int32Rect(0,0,h,w):new Int32Rect(0,0,w,h);
        }
        private static int GetOrientation(BitmapFrame frame) {
            if (!(frame.Decoder is JpegBitmapDecoder) && !(frame.Decoder is TiffBitmapDecoder)) return 1;
            try {
                var meta = frame.Metadata as BitmapMetadata;
                if (meta == null) return 1;
                object tag = meta.GetQuery(frame.Decoder is JpegBitmapDecoder
                    ? "/app1/ifd/{ushort=274}" : "/ifd/{ushort=274}");
                int value = Convert.ToInt32(tag);
                return value >= 1 && value <= 8 ? value : 1;
            } catch (Exception e) {
                // A malformed optional EXIF field should not hide an otherwise valid picture.
                if (e is OutOfMemoryException) throw;
                return 1;
            }
        }

        // Request only the visible region for detailed multi-picture comparisons.
        // Crop before rotating so a tiny viewport never asks for a full-size
        // transformed surface. Coordinates are pixel edges, not pixel centres.
        private static Int32Rect SourceRect(Int32Rect r,int w,int h,int orientation) {
            int right=r.X+r.Width,bottom=r.Y+r.Height;
            switch(orientation){
                case 2:return new Int32Rect(w-right,r.Y,r.Width,r.Height);
                case 3:return new Int32Rect(w-right,h-bottom,r.Width,r.Height);
                case 4:return new Int32Rect(r.X,h-bottom,r.Width,r.Height);
                case 5:return new Int32Rect(r.Y,r.X,r.Height,r.Width);
                case 6:return new Int32Rect(r.Y,h-right,r.Height,r.Width);
                case 7:return new Int32Rect(w-bottom,h-right,r.Height,r.Width);
                case 8:return new Int32Rect(w-bottom,r.X,r.Height,r.Width);
                default:return r;
            }
        }
        internal static BitmapSource LoadRegion(string path,int expectedWidth,int expectedHeight,Int32Rect rect,double scale,int outputMiB=24){
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,
                    FileShare.ReadWrite|FileShare.Delete,32768,FileOptions.RandomAccess))
                return LoadRegion(stream,0,expectedWidth,expectedHeight,rect,scale,outputMiB);
        }
        internal static BitmapSource LoadRegion(Stream stream,int index,int expectedWidth,int expectedHeight,Int32Rect rect,double scale,int outputMiB=24){
            if(rect.X<0||rect.Y<0||rect.Width<=0||rect.Height<=0||
               rect.X+rect.Width>expectedWidth||rect.Y+rect.Height>expectedHeight||!(scale>0))
                throw new ArgumentOutOfRangeException("rect");
            var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat|
                BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            if(index<0||index>=decoder.Frames.Count)throw new IOException("找不到指定页。");
            var frame=decoder.Frames[index];
            int orientation=GetOrientation(frame);
            int w=frame.PixelWidth,h=frame.PixelHeight;
            if((orientation>=5?h:w)!=expectedWidth||(orientation>=5?w:h)!=expectedHeight)
                throw new IOException("图片已更新，请按 F5 刷新。");
            Int32Rect source=SourceRect(rect,w,h,orientation);
            BitmapSource part=new CroppedBitmap(frame,source);
            int bpp=Math.Max(4,(frame.Format.BitsPerPixel+7)/8);
            // A single 4K viewport plus its pan margin needs more than 24 MiB.
            // Multi-pane and reading jobs keep the original per-tile cap.
            double bytes=Math.Max(1,Math.Min(48,outputMiB))*1024.0*1024;
            double limit=Math.Sqrt(bytes/(source.Width*(double)source.Height*bpp));
            double ratio=Math.Min(1,Math.Min(scale,limit));
            if(ratio<1) {
                double targetW=Math.Max(1,Math.Round(source.Width*ratio));
                double targetH=Math.Max(1,Math.Round(source.Height*ratio));
                part=new TransformedBitmap(part,new ScaleTransform(targetW/source.Width,targetH/source.Height));
            }
            if(orientation!=1)part=new TransformedBitmap(part,OrientationTransform(orientation));
            var loaded=new CachedBitmap(part,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            loaded.Freeze();
            return loaded;
        }

        private static Transform OrientationTransform(int tag) {
            switch (tag) {
                case 2: return new ScaleTransform(-1, 1);
                case 3: return new RotateTransform(180);
                case 4: return new ScaleTransform(1, -1);
                case 5: return new MatrixTransform(0, 1, 1, 0, 0, 0);
                case 6: return new RotateTransform(90);
                case 7: return new MatrixTransform(0, -1, -1, 0, 0, 0);
                default: return new RotateTransform(270);
            }
        }
    }
}
