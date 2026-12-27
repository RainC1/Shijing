using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using BitmapSource=System.Windows.Media.Imaging.BitmapSource;

namespace Shijing {
    // Uses only recognition languages already installed on this device.
    // Windows Runtime objects are created and consumed on the worker.
    internal sealed class LocalOcr {
        private readonly OcrEngine engine;
        internal readonly string Language;
        private readonly int edge;
        internal const int MaxCharacters=48000;
        internal LocalOcr(){
            try {
                var languages=OcrEngine.AvailableRecognizerLanguages;
                var preferred=languages.FirstOrDefault(l=>l.LanguageTag.StartsWith("zh-Hans",StringComparison.OrdinalIgnoreCase)||
                    l.LanguageTag.Equals("zh-CN",StringComparison.OrdinalIgnoreCase))??
                    languages.FirstOrDefault(l=>l.LanguageTag.StartsWith("zh",StringComparison.OrdinalIgnoreCase));
                if(preferred!=null)engine=OcrEngine.TryCreateFromLanguage(preferred);
                if(engine==null)engine=OcrEngine.TryCreateFromUserProfileLanguages();
                if(engine==null&&languages.Count>0)engine=OcrEngine.TryCreateFromLanguage(languages[0]);
                if(engine==null)throw new InvalidOperationException();
                Language=engine.RecognizerLanguage.LanguageTag;
                edge=Math.Min(3200,(int)OcrEngine.MaxImageDimension);
            }catch(Exception e){
                throw new IOException("未找到可用的 Windows 本地文字识别语言。请在系统语言设置中检查文字识别组件。",e);
            }
        }
        private static bool EastAsian(char c){
            return c>=0x3000&&c<=0x9fff||c>=0xf900&&c<=0xfaff||c>=0xff00&&c<=0xffef;
        }
        private static string LineText(OcrLine line){
            var result=new StringBuilder();
            double right=0;
            foreach(var word in line.Words){
                string text=word.Text.Trim();
                if(text.Length==0)continue;
                var rect=word.BoundingRect;
                bool adjacentDigits=result.Length>0&&Char.IsDigit(result[result.Length-1])&&Char.IsDigit(text[0])&&
                    rect.X-right<.35*rect.Height;
                if(result.Length>0&&!EastAsian(result[result.Length-1])&&!EastAsian(text[0])&&
                   !adjacentDigits&&!Char.IsPunctuation(text[0]))result.Append(' ');
                result.Append(text);
                right=rect.X+rect.Width;
            }
            return result.ToString();
        }
        private void ReadPart(BitmapSource source,StringBuilder output,CancellationToken token,
                bool vertical=true,double skipStart=0,double skipEnd=0){
            token.ThrowIfCancellationRequested();
            if(source.Format!=PixelFormats.Bgra32)source=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
            int width=source.PixelWidth,height=source.PixelHeight;
            int longer=Math.Max(width,height);
            if(longer<670&&longer>=140&&longer*2<=edge){
                source=new TransformedBitmap(source,new ScaleTransform(2,2));
                width=source.PixelWidth;height=source.PixelHeight;
            }
            if(width<6||height<6)return;
            byte[] pixels=new byte[width*height*4];
            source.CopyPixels(pixels,width*4,0);
            for(int n=3;n<pixels.Length;n+=4){
                int alpha=pixels[n];
                if(alpha==255)continue;
                for(int c=n-3;c<n;c++)pixels[c]=(byte)((pixels[c]*alpha+255*(255-alpha)+127)/255);
                pixels[n]=255;
            }
            token.ThrowIfCancellationRequested();
            using(var bitmap=new SoftwareBitmap(BitmapPixelFormat.Bgra8,width,height,BitmapAlphaMode.Ignore)){
                using(var writer=new DataWriter()){
                    writer.WriteBytes(pixels);
                    bitmap.CopyFromBuffer(writer.DetachBuffer());
                }
                var job=engine.RecognizeAsync(bitmap);
                var signal=new TaskCompletionSource<bool>();
                OcrResult read;
                try{
                    job.Completed=(op,status)=>signal.TrySetResult(true);
                    using(token.Register(()=>{try{job.Cancel();}catch(Exception){}}))
                        signal.Task.GetAwaiter().GetResult();
                    token.ThrowIfCancellationRequested();
                    read=job.GetResults();
                }finally{job.Close();}
                foreach(var line in read.Lines){
                    token.ThrowIfCancellationRequested();
                    if((skipStart>0||skipEnd>0)&&line.Words.Count!=0){
                        // Every strip can see the overlap. Only the strip that
                        // owns the center of a line contributes it to the text.
                        double first=Double.MaxValue,last=0;
                        foreach(var word in line.Words){
                            var r=word.BoundingRect;
                            first=Math.Min(first,vertical?r.Y:r.X);
                            last=Math.Max(last,vertical?r.Y+r.Height:r.X+r.Width);
                        }
                        double center=(first+last)*.5/(vertical?height:width);
                        if(center<skipStart||center>=1-skipEnd)continue;
                    }
                    string s=LineText(line);
                    if(String.IsNullOrEmpty(s))continue;
                    if(output.Length>0)output.Append('\n');
                    output.Append(s);
                    if(output.Length>=MaxCharacters)break;
                }
            }
        }
        internal string Read(FoundPhoto photo,CancellationToken token,Int32Rect? area=null){
            token.ThrowIfCancellationRequested();
            var output=new StringBuilder();
            using(var stream=new FileStream(photo.File,FileMode.Open,FileAccess.Read,
                FileShare.ReadWrite|FileShare.Delete,32768,FileOptions.RandomAccess)){
                int frames;
                var bounds=ImageDecoder.Inspect(stream,0,out frames);
                photo.Width=bounds.Width;photo.Height=bounds.Height;
                var selection=area??bounds;
                int w=selection.Width,h=selection.Height;
                int longer=Math.Max(w,h),shorter=Math.Min(w,h);
                // Slice tall screenshots in overlapping strips so small type
                // at either end is not reduced to a handful of pixels.
                if(shorter<6)return "";
                double scale=Math.Min(1,Math.Min(edge*32.0/longer,Math.Min(edge/(double)shorter,
                    Math.Max(1500.0/shorter,edge*16.0/longer))));
                int span=(int)Math.Floor(edge/scale);
                if(longer<=edge||longer<shorter*2||span>=longer){
                    stream.Position=0;
                    var pixels=area.HasValue?ImageDecoder.LoadRegion(stream,0,bounds.Width,bounds.Height,selection,
                        Math.Min(1,edge/(double)longer),40):ImageDecoder.Decode(stream,edge).Bitmap;
                    ReadPart(pixels,output,token);
                }else{
                    int overlap=Math.Max(1,(int)(84/scale));
                    for(int start=0;start<longer;start+=span-overlap){
                        token.ThrowIfCancellationRequested();
                        int count=Math.Min(longer-start,span);
                        var region=h>w?new Int32Rect(selection.X,selection.Y+start,w,count):
                            new Int32Rect(selection.X+start,selection.Y,count,h);
                        stream.Position=0;
                        var pixels=ImageDecoder.LoadRegion(stream,0,bounds.Width,bounds.Height,region,scale);
                        double half=overlap*.5/count;
                        ReadPart(pixels,output,token,h>w,start==0?0:half,start+count>=longer?0:half);
                        if(output.Length>=MaxCharacters||start+count>=longer)break;
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            photo.Check();
            int keep=Math.Min(MaxCharacters,output.Length);
            if(keep>0&&Char.IsHighSurrogate(output[keep-1]))keep--;
            return output.ToString(0,keep);
        }
    }

    internal sealed class TextLookup {
        private readonly string[] terms;
        private readonly string phrase;
        internal TextLookup(string query){
            terms=(query??"").Split((char[])null,StringSplitOptions.RemoveEmptyEntries)
                .Select(Compact).Where(t=>t.Length>0).Distinct().ToArray();
            if(terms.Length==0)throw new IOException("请输入要在图中查找的文字。");
            phrase=String.Concat(terms);
        }
        private static string Compact(string s){
            var output=new StringBuilder();
            foreach(char c in s.Normalize(NormalizationForm.FormKC).ToUpperInvariant())
                if(!Char.IsWhiteSpace(c)&&!Char.IsControl(c))output.Append(c);
            return output.ToString();
        }
        internal bool Find(string text,out string excerpt,out double rank){
            excerpt=null;rank=0;
            if(String.IsNullOrWhiteSpace(text))return false;
            var flat=Compact(text);
            int at=flat.IndexOf(phrase,StringComparison.Ordinal);
            if(at<0){
                if(terms.Any(t=>!flat.Contains(t)))return false;
                rank=1;
                at=flat.IndexOf(terms[0],StringComparison.Ordinal);
            }
            rank+=Math.Min(.9,at*.0001);
            int start=0,n=0;
            while(start<text.Length){
                if(!Char.IsWhiteSpace(text[start])&&!Char.IsControl(text[start])&&n++>=at)break;
                start++;
            }
            int lineStart=start==0?0:text.LastIndexOf('\n',start-1)+1;
            int lineEnd=text.IndexOf('\n',start);
            if(lineEnd<0)lineEnd=text.Length;
            int begin=Math.Max(lineStart,start-10),end=Math.Min(lineEnd,start+Math.Max(30,phrase.Length+6));
            if(begin>0&&Char.IsLowSurrogate(text[begin]))begin--;
            if(end<text.Length&&Char.IsLowSurrogate(text[end]))end++;
            excerpt=(begin>lineStart?"…":"")+text.Substring(begin,end-begin).Trim()+(end<lineEnd?"…":"");
            if(terms.Length>1&&!terms.All(Compact(excerpt).Contains)){
                string addition=String.Join("  ·  ",text.Split('\n').Where(l=>l.Length>0&&
                    terms.Any(Compact(l).Contains)).Take(3).Select(l=>l.Trim()));
                if(addition.Length>0&&addition.Length<=90)excerpt=addition;
            }
            return true;
        }
    }
}
