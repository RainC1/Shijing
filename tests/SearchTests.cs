using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal static class SearchTests {
        private static void Expect(bool ok,string name){
            if(!ok)throw new Exception("FAIL "+name);
            Console.WriteLine("PASS "+name);
        }
        private static BitmapSource Pattern(int w,int h,int variant){
            byte[] pixels=new byte[w*h*4];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                double u=x/(double)w,v=y/(double)h;
                if(variant==1){double old=u;u=v;v=old;}
                int offset=4*(y*w+x);
                bool disk=(u-.22)*(u-.22)+(v-.68)*(v-.68)<.035;
                pixels[offset]=(byte)(disk?224:30+u*193);
                pixels[offset+1]=(byte)(disk?60:v*207);
                pixels[offset+2]=(byte)(disk?191:25+Math.Abs(Math.Sin(u*6+v*2))*200);
                pixels[offset+3]=(byte)(variant==2?0:255);
            }
            var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,4*w);
            image.Freeze();return image;
        }
        private static void Save(string path,BitmapSource image,BitmapEncoder writer){
            writer.Frames.Add(BitmapFrame.Create(image));
            using(var file=File.Create(path))writer.Save(file);
        }
        private static VisualFeatures Features(BitmapSource image){
            return new VisualFeatures(new Picture{Bitmap=image,Width=image.PixelWidth,Height=image.PixelHeight});
        }
        [STAThread] private static int Main(){
            string temp=Path.Combine(Path.GetTempPath(),"拾景 找图 "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try{
                var search=new PhotoSearch();
                var token=CancellationToken.None;
                string[] names={"测试-原图.png","copy '图'.png","副本二.png","缩小.jpg","镜像.png","旋转.png",
                        "等长文件 1.bmp","等长文件 2.bmp","同名.png","损坏.jpg","空.jpg","找不到.jpg"};
                var files=names.Select(f=>Path.Combine(temp,f)).ToArray();
                var first=Pattern(560,368,0);
                Save(files[0],first,new PngBitmapEncoder());
                File.Copy(files[0],files[1]);File.Copy(files[0],files[2]);
                Save(files[3],Pattern(210,138,0),new JpegBitmapEncoder{QualityLevel=65});
                Save(files[4],new TransformedBitmap(first,new ScaleTransform(-1,1)),new PngBitmapEncoder());
                Save(files[5],new TransformedBitmap(first,new RotateTransform(90)),new PngBitmapEncoder());
                Save(files[6],Pattern(117,98,0),new BmpBitmapEncoder());
                Save(files[7],Pattern(117,98,1),new BmpBitmapEncoder());
                Save(files[8],Pattern(27,21,2),new PngBitmapEncoder());
                File.WriteAllText(files[9],"invalid");File.WriteAllText(files[10],"");
                Expect(new FileInfo(files[6]).Length==new FileInfo(files[7]).Length,"equal-size different-content test data");
                var before=File.ReadAllBytes(files[0]);
                int updates=0;
                var result=search.Run(files.Concat(new[]{files[0].ToUpperInvariant()}).ToList(),null,token,
                    (phase,done,total)=>{if(done>total||done<0)throw new Exception("bad progress");updates++;});
                Expect(updates>=8,"progress for each phase");
                Expect(result.Skipped==2&&result.NoPreview==1,"missing, empty and undecodable files are counted");
                Expect(result.Exact.Count==1&&result.Exact[0].Select(p=>p.File).SequenceEqual(files.Take(3)),
                    "three identical copies, no repeated input or equal-size false match");
                Expect(result.Exact[0].All(f=>f.Width==560&&f.Height==368),"copy group retains original dimensions");
                Console.WriteLine("Version sets: "+String.Join(" / ",result.Versions.Select(g=>String.Join(" ",g.Select(f=>Path.GetFileName(f.File))))));
                Expect(result.Versions.Count==1&&result.Versions[0].Count==4&&
                    result.Versions[0].All(p=>new[]{files[0],files[3],files[4],files[5]}.Contains(p.File)),
                    "compressed, resized, reflected and rotated versions share one group");
                Expect(search.CachedCount==7,"one feature vector per distinct file in duplicate check");
                var matches=search.Run(files,files[0],token,null);
                Console.WriteLine("Match scores: "+String.Join(" ",matches.Ranked.Select(p=>Path.GetFileName(p.File)+"="+p.Score)));
                Expect(matches.Ranked.Count==8&&matches.Skipped==3&&matches.Ranked.All(v=>v.File!=files[0]),"reference excluded, bad files isolated");
                Expect(matches.Ranked.Take(2).Select(f=>f.File).SequenceEqual(files.Skip(1).Take(2)),"stable ordering for ties");
                Expect(matches.Ranked.Take(5).All(f=>f.Score>=90),"all true visual variants are highly ranked");
                Expect(matches.Ranked.Last().File==files[8],"unrelated transparency ranks last");
                Expect(before.SequenceEqual(File.ReadAllBytes(files[0])),"reference bytes unchanged");
                using(File.Open(files[0],FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
                Expect(true,"no source locks after search");
                DateTime old=File.GetLastWriteTimeUtc(files[7]);
                Save(files[7],Pattern(117,98,0),new BmpBitmapEncoder());
                File.SetLastWriteTimeUtc(files[7],old.AddSeconds(5));
                var updated=search.Run(new[]{files[6],files[7]},files[6],token,null);
                Expect(updated.Ranked.Single().Distance==0,"same size, modified content invalidates feature cache");
                var second=search.Run(files,null,token,null);
                Expect(second.Exact.Count==2,"repeat scan verifies bytes again");
                search.Clear();Expect(search.CachedCount==0,"cache reset");
                bool failed=false;
                try{search.Run(files,files[9],token,null);}catch(IOException){failed=true;}
                Expect(failed,"unreadable reference reports failure");
                var stop=new CancellationTokenSource();
                bool cancelled=false;
                try{search.Run(files,null,stop.Token,(phase,done,total)=>{if(phase.Contains("核对"))stop.Cancel();});}
                catch(OperationCanceledException){cancelled=true;}
                Expect(cancelled,"cancel during byte scan");
                var empty=search.Run(new string[0],null,token,null);
                Expect(empty.Exact.Count==0&&empty.Versions.Count==0,"empty scope");
                var sub=Features(Pattern(1,54,0));
                Expect(sub.Distance(sub)==0&&sub.IsVersion(sub),"single-pixel-wide picture");
                var hidden=Features(Pattern(37,21,2));
                Expect(hidden.Distance(Features(Pattern(5,18,2)))<1e-10,"fully transparent colour is ignored");
                IndexTests();
                Samples(search);
                return 0;
            }catch(Exception error){Console.Error.WriteLine(error);return 1;}
            finally{
                foreach(string file in Directory.GetFiles(temp))File.Delete(file);
                Directory.Delete(temp);
            }
        }
        private static void IndexTests(){
            var random=new Random(71);
            var entries=new List<VisualFeatures>();
            for(int k=0;k<52;k++){
                var data=new byte[48*48*3];
                random.NextBytes(data);
                for(int j=0;j<3;j++){
                    var transformed=data.Select(b=>(byte)Math.Min(255,(int)(b*.5)+k*2+j*2)).ToArray();
                    entries.Add(Features(BitmapSource.Create(48,48,96,96,PixelFormats.Rgb24,null,transformed,48*3)));
                }
            }
            var expected=new List<string>();
            var seen=new HashSet<int>();
            for(int i=0;i<entries.Count;i++){
                if(seen.Contains(i))continue;
                var group=new List<int>{i};
                for(int j=i+1;j<entries.Count;j++){
                    if(!seen.Contains(j)&&entries[i].IsVersion(entries[j])){seen.Add(j);group.Add(j);}
                }
                if(group.Count>1)expected.Add(String.Join(",",group));
            }
            var tree=new VersionIndex(entries.ToArray(),CancellationToken.None);
            var actual=tree.Groups(null).Select(g=>String.Join(",",g)).ToList();
            Expect(expected.Count>0,"index test includes similar pairs");
            Expect(expected.SequenceEqual(actual),"version index matches exhaustive grouping on 156 noisy images");
        }
        private static void Samples(PhotoSearch search){
            string desktop=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Web","Wallpaper");
            var photos=new[]{"ThemeC\\img29.jpg","ThemeC\\img30.jpg","ThemeC\\img28.jpg","ThemeC\\img31.jpg",
                "ThemeB\\img24.jpg","ThemeD\\img34.jpg","ThemeA\\img21.jpg","Windows\\img0.jpg",
                "ThemeA\\img23.jpg","ThemeB\\img26.jpg","ThemeD\\img32.jpg","ThemeB\\img25.jpg"}
                .Select(x=>Path.Combine(desktop,x)).Where(File.Exists).ToArray();
            if(photos.Length!=12)return;
            var time=Stopwatch.StartNew();
            for(int i=0;i<4;i++){
                var matches=search.Run(photos,photos[i],CancellationToken.None,null);
                Console.WriteLine(Path.GetFileName(photos[i])+" "+time.ElapsedMilliseconds+"ms  "+
                    String.Join("  ",matches.Ranked.Select(m=>Path.GetFileNameWithoutExtension(m.File)+"="+m.Score)));
                time.Restart();
                Expect(matches.Ranked.Take(3).All(p=>photos.Take(4).Contains(p.File)),"lake scenes rank first for "+Path.GetFileName(photos[i]));
            }
            var copies=search.Run(photos,null,CancellationToken.None,null);
            Expect(copies.Exact.Count==0&&copies.Versions.Count==0,"distinct wallpaper scenes are not duplicates");
        }
    }
}
