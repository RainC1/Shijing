using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal static class SemanticTests {
        private static void Check(bool ok,string info){
            if(!ok)throw new Exception("FAIL "+info);
            Console.WriteLine("PASS "+info);
        }
        private static void AddExamples(List<string> photos,string extra){
            string system=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Web");
            photos.AddRange(Directory.GetFiles(Path.Combine(system,"Screen"),"*.jpg"));
            string other=Path.Combine(system,"Wallpaper","Spotlight");
            if(Directory.Exists(other))photos.AddRange(Directory.GetFiles(other,"*.jpg"));
            if(Directory.Exists(extra))foreach(var name in new[]{"astronaut","chelsea","coffee","coins","horse","rocket","gravel",
                    "motorcycle_left","chessboard_RGB","grass","page","brick","camera","text","moon","retina"}){
                var path=Path.Combine(extra,name+".png");
                if(File.Exists(path))photos.Add(path);
            }
        }
        private static void Assess(ModelPack pack,List<string> photos,string extra,string destination){
            AddExamples(photos,extra);
            var token=CancellationToken.None;
            var labels=File.ReadAllLines(Path.Combine(destination,"labels.txt")).Where(s=>s.Trim().Length>0).ToList();
            List<float[]> text,images;
            var tokenizer=new ChineseTokenizer(pack.Open(2,token));
            using(var language=new WindowsClip(pack,false,token))text=labels.Select(s=>language.Describe(s,tokenizer)).ToList();
            var visual=new DrawingVisual();
            using(var canvas=visual.RenderOpen())
            using(var encoder=new WindowsClip(pack,true,token)){
                images=new List<float[]>();
                foreach(var path in photos){
                    int x=(images.Count%6)*175,y=(images.Count/6)*118;
                    var pic=ImageDecoder.Load(path,512);
                    images.Add(encoder.Embed(pic));
                    canvas.DrawImage(pic.Bitmap,new Rect(x,y,173,95));
                    var name=new FormattedText(Path.GetFileName(path),System.Globalization.CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,new Typeface("Segoe UI"),12,Brushes.White,1);
                    canvas.DrawText(name,new Point(x+4,y+96));
                }
            }
            var sheet=new RenderTargetBitmap(1050,118*((photos.Count+5)/6),96,96,PixelFormats.Pbgra32);
            sheet.Render(visual);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(sheet));
            using(var fp=File.Create(Path.Combine(destination,"sample-index.png")))png.Save(fp);
            var lines=new List<string>{String.Join("\t",photos.Select(p=>Path.GetFileNameWithoutExtension(p)))};
            for(int j=0;j<text.Count;j++)
                lines.Add(labels[j]+"\t"+String.Join("\t",images.Select(v=>ContentSearch.Similarity(v,text[j]).ToString("F6",System.Globalization.CultureInfo.InvariantCulture))));
            File.WriteAllLines(Path.Combine(destination,"analysis.tsv"),lines);
            var names=photos.Select(p=>Path.GetFileNameWithoutExtension(p)).ToArray();
            File.WriteAllLines(Path.Combine(destination,"neighbors.tsv"),images.Select((v,i)=>names[i]+"\t"+
                String.Join("\t",Enumerable.Range(0,images.Count).Where(n=>n!=i)
                    .Select(n=>new{Label=names[n],Value=ContentSearch.Similarity(v,images[n])})
                    .OrderByDescending(x=>x.Value).Select(x=>x.Label+"="+x.Value.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)))));
        }
        [STAThread] private static int Main(string[] args){
            try{
                string source=Path.GetFullPath(args.Length>0?args[0]:
                    Directory.Exists(@"obj\clip-pack\Shijing.Model")?@"obj\clip-pack\Shijing.Model":@"发布\Shijing.Model");
                var pack=new ModelPack(source);
                Check(!new ModelPack(Path.Combine(source,"absent")).Available,"absent model is optional");
                if(!pack.Available&&args.Length==0){Console.WriteLine("SKIP optional Chinese-CLIP pack absent");return 0;}
                Check(pack.Available,"offline model pack available");
                var token=CancellationToken.None;
                var lex=new ChineseTokenizer(pack.Open(2,token));
                var ids=lex.Encode("水");
                Check(ids.Length==52&&ids.Take(3).SequenceEqual(new long[]{101,3717,102})&&ids.Skip(3).All(t=>t==0),"Chinese query token and padding");
                Check(lex.Encode("  湖 水　")[2]==3717&&lex.Encode("Cat").SequenceEqual(lex.Encode("cat")),"spaces and casing");
                bool refused=false;
                try{lex.Encode(new string('水',51));}catch(IOException){refused=true;}
                Check(refused,"long request cannot silently truncate");
                string desktop=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Web","Wallpaper");
                var photos=new[]{"ThemeC\\img29.jpg","ThemeC\\img30.jpg","ThemeC\\img28.jpg","ThemeC\\img31.jpg",
                    "ThemeB\\img24.jpg","ThemeD\\img34.jpg","ThemeA\\img21.jpg","Windows\\img0.jpg",
                    "ThemeA\\img23.jpg","ThemeB\\img26.jpg","ThemeD\\img32.jpg","ThemeB\\img25.jpg"}
                    .Select(x=>Path.Combine(desktop,x)).Where(File.Exists).ToArray();
                if(args.Length==3){Assess(pack,photos.ToList(),args[1],args[2]);return 0;}
                if(photos.Length!=12){Console.WriteLine("SKIP wallpaper ranking, missing system samples");return 0;}
                var search=new ContentSearch(pack);
                var watch=Stopwatch.StartNew();
                foreach(string query in new[]{"水","雪山下的湖泊","山","彩色丝带","猫"}){
                    var result=search.Run(photos,query,token,null);
                    var shortlist=ContentSearch.Shortlist(result).ToList();
                    Console.WriteLine(query+" "+watch.ElapsedMilliseconds+"ms  "+String.Join(" ",shortlist.Select(f=>Path.GetFileNameWithoutExtension(f.File))));
                    watch.Restart();
                    Check(result.Ranked.Count==12&&result.Skipped==0&&search.CachedCount==photos.Length,"all embeddings available, "+query);
                    if(query=="水")Check(shortlist.Count==4&&shortlist.All(f=>photos.Take(4).Contains(f.File)),"four water photos, no abstract wallpaper");
                    if(query=="雪山下的湖泊")Check(photos.Take(4).Contains(result.Ranked[0].File),"free-form phrase");
                    if(query=="猫")Check(shortlist.Count==0,"no confident matches in a set without cats");
                }
                if(args.Length==2){
                    var many=photos.ToList();
                    AddExamples(many,args[1]);
                    var expected=new Dictionary<string,string>{{"猫","chelsea"},{"咖啡","coffee"},{"摩托车","motorcycle_left"},
                        {"宇航员","astronaut"},{"马","horse"},{"钱币","coins"},{"砖墙","brick"},{"棋盘","chessboard_RGB"}};
                    foreach(var example in expected){
                        var result=search.Run(many,example.Key,token,null);
                        Check(Path.GetFileNameWithoutExtension(result.Ranked.First().File)==example.Value,
                            "top of "+many.Count+" for "+example.Key+" = "+example.Value);
                    }
                    var lakes=ContentSearch.Shortlist(search.Run(many,"水",token,null)).ToList();
                    Console.WriteLine("Water: "+String.Join(" ",lakes.Select(f=>Path.GetFileName(f.File))));
                    Check(lakes.Count==5&&lakes.All(f=>photos.Take(4).Contains(f.File)||Path.GetFileName(f.File)=="img102.jpg"),
                        "top five visible bodies of water among "+many.Count+" local pictures");
                }
                var interrupted=new CancellationTokenSource();
                bool stopped=false;
                try{search.Run(photos,"山",interrupted.Token,(phase,i,total)=>interrupted.Cancel());}
                catch(OperationCanceledException){stopped=true;}
                Check(stopped,"cancel before model load");
                var broken=search.Run(new[]{photos[0],Path.Combine(source,"damaged.png"),photos[0]},"水",token,null);
                Check(broken.Skipped==1&&broken.Ranked.Count==1,"missing file and duplicate input isolated");
                search.Clear();
                Check(search.CachedCount==0,"semantic memory reset");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
