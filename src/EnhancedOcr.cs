using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed class WordResult {
        internal string Text="";
        internal bool Limited;
        internal int Lines;
        internal long Milliseconds;
    }

    // Explicit, per-picture extraction. The Windows search index, text cache
    // and the image-search model are not touched by this operation.
    internal sealed class EnhancedOcr : IDisposable {
        private const int Edge=1920,Overlap=192,MaxRegions=512;
        private static readonly SemaphoreSlim Gate=new SemaphoreSlim(1,1);
        private readonly OcrPack pack;
        private readonly CancellationToken token;
        private readonly Action<string> report;
        private readonly List<WordLine> lines=new List<WordLine>();
        private readonly WordResult result=new WordResult();
        private OcrNetwork detector,reader;
        private string[] labels;
        private int visited;
        private EnhancedOcr(OcrPack pack,CancellationToken token,Action<string> report){
            this.pack=pack;this.token=token;this.report=report;
        }
        internal static WordResult Read(FoundPhoto photo,WordMode mode,CancellationToken token,
                                         Action<string> progress=null,Int32Rect? area=null){
            if(photo==null)throw new IOException("图片已移动或无法读取。");
            token.ThrowIfCancellationRequested();
            var watch=Stopwatch.StartNew();
            WordResult output;
            if(mode==WordMode.Quick){
                if(progress!=null)progress("正在调用 Windows 识别文字…");
                string text=new LocalOcr().Read(photo,token,area);
                output=new WordResult{Text=text,Lines=text.Length==0?0:text.Split('\n').Length,
                    Limited=text.Length>=LocalOcr.MaxCharacters-1};
            }else{
                if(progress!=null)progress("正在加载"+OcrPack.Label(mode)+"模型…");
                Gate.Wait(token);
                try{
                    using(var ocr=new EnhancedOcr(new OcrPack(OcrPack.Root,mode),token,progress))
                        output=ocr.Extract(photo,area);
                }finally{Gate.Release();}
            }
            token.ThrowIfCancellationRequested();
            output.Milliseconds=watch.ElapsedMilliseconds;
            return output;
        }
        private WordResult Extract(FoundPhoto photo,Int32Rect? area){
            labels=pack.Vocabulary(token);
            using(var stream=new FileStream(photo.File,FileMode.Open,FileAccess.Read,
                    FileShare.ReadWrite|FileShare.Delete,32768,FileOptions.RandomAccess)){
                int frames;
                var b=ImageDecoder.Inspect(stream,0,out frames);
                photo.Width=b.Width;photo.Height=b.Height;
                var target=area??b;
                int w=target.Width,h=target.Height;
                int longer=Math.Max(w,h),shorter=Math.Min(w,h);
                if(shorter<6)return result;
                detector=new OcrNetwork(pack,false,token);
                if(longer<=Edge||longer<shorter*2.0){
                    stream.Position=0;
                    var source=area.HasValue?ImageDecoder.LoadRegion(stream,0,b.Width,b.Height,target,Math.Min(1,Edge/(double)longer)):
                        ImageDecoder.Decode(stream,Edge).Bitmap;
                    Part(source,target,true,0,0,1,1);
                }else{
                    // Slice long screenshots in their EXIF-corrected orientation.
                    // A shared band supplies context, but its lines have one owner.
                    double scale=Math.Min(1,Math.Min(Edge/(double)shorter,Edge*28.0/longer));
                    int span=(int)Math.Floor(Edge/scale),overlap=(int)Math.Floor(Overlap/scale);
                    int step=span-overlap,parts=1+(int)Math.Ceiling(Math.Max(0,longer-span)/(double)step);
                    for(int i=0;i<parts&&!result.Limited;i++){
                        token.ThrowIfCancellationRequested();
                        int start=i*step,size=Math.Min(span,longer-start);
                        var rect=h>w?new Int32Rect(target.X,target.Y+start,w,size):new Int32Rect(target.X+start,target.Y,size,h);
                        stream.Position=0;
                        var image=ImageDecoder.LoadRegion(stream,0,b.Width,b.Height,rect,scale);
                        Part(image,rect,h>w,i==0?0:overlap*.5,i==parts-1?0:overlap*.5,i+1,parts);
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            photo.Check();
            result.Text=WordLine.Compose(lines);
            if(result.Text.Length>LocalOcr.MaxCharacters){
                int count=LocalOcr.MaxCharacters;
                if(Char.IsHighSurrogate(result.Text[count-1]))count--;
                result.Text=result.Text.Substring(0,count);
                result.Limited=true;
            }
            result.Lines=lines.Count;
            return result;
        }
        private void Part(BitmapSource image,Int32Rect rect,bool vertical,double skipStart,double skipEnd,int part,int total){
            token.ThrowIfCancellationRequested();
            if(image.PixelWidth<3||image.PixelHeight<3)return;
            string prefix=total>1?"第 "+part+" / "+total+" 段   ·   ":"";
            if(report!=null)report(prefix+"正在定位文字…");
            var pixels=new OcrPixels(image);
            int w=pixels.MapWidth,h=pixels.MapHeight;
            var mask=detector.Detect(pixels.DetectorInput(token),w,h,token);
            var regions=OcrBox.Locate(mask,w,h,token);
            double sx=rect.Width/(double)image.PixelWidth,sy=rect.Height/(double)image.PixelHeight;
            for(int i=0;i<regions.Count;i++){
                token.ThrowIfCancellationRequested();
                var box=regions[i];
                var line=pixels.Line(box,rect.X,rect.Y,sx,sy);
                if(line.X<rect.X||line.Y<rect.Y||line.X>=rect.X+rect.Width||line.Y>=rect.Y+rect.Height)continue;
                double center=vertical?line.Y-rect.Y:line.X-rect.X;
                if(center<skipStart||center>=(vertical?rect.Height:rect.Width)-skipEnd)continue;
                if(visited++>=MaxRegions){result.Limited=true;break;}
                if(report!=null)report(prefix+"正在识别   "+(i+1)+" / "+regions.Count);
                if(reader==null)reader=new OcrNetwork(pack,true,token);
                int stride;
                var crop=pixels.Crop(box,false,out stride);
                line.Text=reader.Recognize(crop,stride,labels,token,out line.Confidence);
                if(line.Confidence<.65||box.UprightColumn&&line.Confidence<.94){
                    // A vertical sign can run in either direction.
                    double alternate;
                    var other=pixels.Crop(box,true,out stride);
                    string reversed=reader.Recognize(other,stride,labels,token,out alternate);
                    if(reversed.Length>0&&alternate>line.Confidence+.03){
                        line.Text=reversed;line.Confidence=alternate;
                    }
                }
                // Small icons sometimes resemble one isolated digit. Require
                // more evidence for a single character than for a text line.
                if(line.Confidence>=(line.Text.Length==1?.81:.52)&&line.Text.Length>0)lines.Add(line);
            }
        }
        public void Dispose(){
            if(reader!=null)reader.Dispose();
            if(detector!=null)detector.Dispose();
        }
    }
}
