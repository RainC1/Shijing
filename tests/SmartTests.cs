using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Shijing {
    internal static class SmartTests {
        private static readonly CancellationToken Token=CancellationToken.None;
        private static void Check(bool ok,string message){
            if(!ok)throw new Exception("FAIL "+message);
            Console.WriteLine("PASS "+message);
        }
        private static void TestOcr(string dir){
            var receipt=Path.Combine(dir,"q01.png");
            var unrelated=Path.Combine(dir,"付款.png");
            var tall=Path.Combine(dir,"q03.png");
            SmartFixtures.Screenshot(receipt,"您的订单已付款成功","月光书店   订单编号  236581");
            SmartFixtures.Screenshot(unrelated,"图书借阅提醒","请在月底之前归还图书",false,1);
            SmartFixtures.Screenshot(tall,"长截图底部的付款记录","订单编号   288006",true);
            string snippet;
            double rank;
            Check(new TextLookup("付款 2365").Find("您的订单已 付 款 成功\n编号２３６５８１",out snippet,out rank)&&snippet.Contains("订单"),
                "OCR substring matching, split CJK, fullwidth digits and multiple terms");
            Check(!new TextLookup("付款 编号").Find("付款",out snippet,out rank),"all OCR terms must occur");
            LocalOcr ocr;
            try{ocr=new LocalOcr();}
            catch(IOException){Console.WriteLine("SKIP no local OCR language");return;}
            Console.WriteLine("OCR language "+ocr.Language);
            if(!ocr.Language.StartsWith("zh")){Console.WriteLine("SKIP no Chinese OCR language");return;}
            var text=ocr.Read(FoundPhoto.Inspect(receipt),Token);
            Console.WriteLine("sample recognized as "+text.Replace('\n',' '));
            Check(new TextLookup("付款").Find(text,out snippet,out rank)&&snippet.Contains("付款"),"Chinese OCR result from image pixels");
            Check(!new TextLookup("付款").Find(ocr.Read(FoundPhoto.Inspect(unrelated),Token),out snippet,out rank),"ignore misleading filenames");
            var longText=ocr.Read(FoundPhoto.Inspect(tall),Token);
            Check(new TextLookup("付款").Find(longText,out snippet,out rank),"read small text near bottom of long screenshot");
            Check(longText.Replace(" ","").Split(new[]{"883768"},StringSplitOptions.None).Length==2&&
                longText.Replace(" ","").Split(new[]{"552987"},StringSplitOptions.None).Length==2,
                "long screenshot overlap contributes both boundary lines exactly once");
        }
        private static void TestIndex(string dir){
            var source=Path.Combine(dir,"风景 A'B");
            string b=Path.Combine(source,"子目录");
            Directory.CreateDirectory(b);
            var pack=new ModelPack(Path.GetFullPath(@"发布\Shijing.Model"));
            var lite=new ModelPack(Path.Combine(dir,"missing"));
            var path=Path.Combine(dir,"独立索引.sqlite3");
            var service=new SmartSearch(new SearchIndex(path));
            var parent=new IndexedFolder(" \""+source+"\\\" ",true,false);
            var child=new IndexedFolder(b,true,true);
            string receipt=Path.Combine(b,"q01.png"),other=Path.Combine(b,"付款.png");
            File.Copy(Path.Combine(dir,"q01.png"),receipt);
            File.Copy(Path.Combine(dir,"付款.png"),other);
            var local=new ContentSearch(pack);
            Check(!service.Index.Exists&&service.Index.Folders().Count==0&&!File.Exists(path),
                "opening a viewer or empty smart search creates no database");
            Check(parent.Includes(receipt)&&!new IndexedFolder(source,false,false).Includes(receipt)&&
                !parent.Includes(source+"2\\other.png")&&!PhotoCatalog.CanIndex(FileAttributes.Offline)&&
                !PhotoCatalog.CanIndex(FileAttributes.ReparsePoint),"path boundaries, quoted paths and offline placeholders");
            bool refused=false;
            try{new IndexedFolder(@"\\server\photos",true,true);}catch(IOException){refused=true;}
            Check(refused&&!IndexedFolder.LocalTree(Path.Combine(dir,"not-there")),"reject UNC or unavailable local folders");
            bool chinese=false;
            try{chinese=new LocalOcr().Language.StartsWith("zh");}catch(IOException){}
            if(chinese){
                var temp=new[]{receipt,other,receipt,Path.Combine(dir,"bad.jpg")};
                var match=service.Run(local,temp,null,SmartMode.Words,"付款",null,Token,null);
                Check(match.Ranked.Single().File==receipt&&match.Ranked.First().Excerpt.Contains("付款")&&
                      match.Skipped==1&&match.Analyzed==2&&service.CachedCount==2&&!File.Exists(path),
                      "temporary OCR matches pixels once, handles missing file and stays in memory");
                var borrowed=service.Run(local,temp,null,SmartMode.Words,"借阅",null,Token,null);
                Check(borrowed.Ranked.Single().File==other,"second OCR query reuses the temporary text");
                service.Clear();
                Check(service.CachedCount==0,"clear recognition memory");
                using(var work=new IndexTask(Token,null)){
                    service.Index.Build(child,lite,work);
                    Check(work.Recognized==2&&work.Encoded==0,"OCR-only index without an installed model pack");
                }
                var library=service.Index.Folders().Single();
                Check(library.ReadText&&library.Texts==2&&library.Total==2&&library.Updated>0,"persist folder options and counts");
                service=new SmartSearch(new SearchIndex(path));
                Check(service.Run(local,null,"",SmartMode.Words,"付款",null,Token,null).Ranked.Single().File==receipt,
                    "reopened SQLite recognizes text without loading a model");
            }
            string web=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Web");
            var samples=new[]{@"Wallpaper\ThemeC\img28.jpg",@"Wallpaper\ThemeC\img29.jpg",@"Wallpaper\ThemeC\img30.jpg",
                @"Wallpaper\ThemeC\img31.jpg",@"Screen\img102.jpg",@"Wallpaper\ThemeA\img21.jpg",@"Wallpaper\ThemeB\img24.jpg",
                @"Wallpaper\ThemeD\img34.jpg",@"Wallpaper\ThemeB\img26.jpg",@"Wallpaper\Windows\img0.jpg"}
                .Select(s=>Path.Combine(web,s)).ToArray();
            if(!pack.Available||samples.Any(s=>!File.Exists(s))){Console.WriteLine("SKIP full local index sample set");return;}
            var photos=new List<string>();
            for(int i=0;i<samples.Length;i++){
                string copy=Path.Combine(i==0?b:source,i+".jpg");
                File.Copy(samples[i],copy);
                photos.Add(copy);
            }
            var watch=Stopwatch.StartNew();
            using(var work=new IndexTask(Token,null)){
                service.Index.Build(parent,pack,work);
                Check(work.Encoded==12&&work.Recognized==0&&work.Failed==0,"include child images, encode only requested features");
            }
            Console.WriteLine("Build 12 pictures "+watch.ElapsedMilliseconds+" ms");
            watch.Restart();
            using(var work=new IndexTask(Token,null)){
                service.Index.Build(parent,pack,work);
                Check(work.Encoded==0&&work.Reused==12&&work.Recognized==0,"unchanged update reuses all 12 entries");
            }
            Console.WriteLine("Reuse 12 pictures "+watch.ElapsedMilliseconds+" ms");
            var fresh=new SmartSearch(new SearchIndex(path));
            var content=new ContentSearch(pack);
            watch.Restart();
            var water=fresh.Run(content,null,"",SmartMode.Scene,"水",null,Token,null);
            var five=ContentSearch.Shortlist(water).ToList();
            Console.WriteLine("First indexed search "+watch.ElapsedMilliseconds+" ms "+String.Join(" ",five.Select(f=>Path.GetFileName(f.File))));
            Check(water.Ranked.Count==12&&five.Count==5&&five.All(f=>photos.Take(5).Contains(f.File))&&content.CachedCount==0,
                "reopened index returns five water scenes, with no image inference or overlapping duplicates");
            watch.Restart();
            var repeat=fresh.Run(content,null,parent.Id,SmartMode.Scene,"水",null,Token,null);
            Console.WriteLine("Warm indexed search "+watch.ElapsedMilliseconds+" ms");
            Check(repeat.Ranked.Select(f=>f.File).SequenceEqual(water.Ranked.Select(f=>f.File)),"root scope and all roots same ranking");
            var examples=fresh.Run(content,null,"",SmartMode.Example,null,photos[0],Token,null);
            Console.WriteLine("Image neighbor scores "+String.Join(" ",examples.Ranked.Select(p=>Path.GetFileName(p.File)+"="+(1-p.Distance).ToString("F3"))));
            Check(examples.Ranked.Count==11&&examples.Ranked.All(f=>f.File!=photos[0])&&photos.Take(5).Contains(examples.Ranked.First().File),
                "image-to-image matches another landscape and excludes the reference");
            var nearest=ContentSearch.SimilarExamples(examples.Ranked,5).ToList();
            Check(nearest.Count==4&&nearest.All(f=>photos.Take(5).Contains(f.File)),
                "reference shortlist stops before unrelated abstract pictures");
            Check(!ContentSearch.SimilarExamples(examples.Ranked.Where(f=>f.File==receipt),5).Any(),
                "unrelated receipt cannot force a confident reference match");
            var direct=fresh.Run(content,photos,null,SmartMode.Example,null,photos[0],Token,null);
            Check(direct.Ranked.Count==9&&Math.Abs(direct.Ranked[0].Distance-examples.Ranked[0].Distance)<.001,
                "temporary image-to-image and quantized index agree");
            if(chinese){
                var noWords=fresh.Run(content,null,parent.Id,SmartMode.Words,"付款",null,Token,null);
                Check(noWords.OcrDisabled==12&&noWords.Ranked.Count==0,"an overlapping folder with OCR disabled exposes no saved words");
                var union=fresh.Run(content,null,"",SmartMode.Words,"付款",null,Token,null);
                Check(union.Ranked.Single().File==receipt&&union.Analyzed==2&&union.OcrDisabled==10,"OCR-enabled child takes priority for a combined query");
                fresh.Index.Remove(child.Id);
                using(var db=new PhotoMarks.Storage(path,false))
                using(var row=db.SQL("SELECT COUNT(*) FROM assets WHERE words IS NOT NULL")){
                    Check(row.Next()&&row.Number(0)==0&&File.Exists(receipt),"removing OCR source purges its text, preserving photos and shared vectors");
                }
            }
            File.Copy(other,receipt,true);
            File.Delete(photos[9]);
            var changes=fresh.Run(content,null,"",SmartMode.Scene,"水",null,Token,null);
            Check(changes.Analyzed==10&&changes.Skipped==1&&changes.PendingCount==1&&
                changes.Ranked.All(f=>f.File!=receipt&&f.File!=photos[9]),"changed and missing files are never returned as stale results");
            using(var work=new IndexTask(Token,null)){
                fresh.Index.Build(parent,pack,work);
                Check(work.Reused==10&&work.Encoded==1&&fresh.Index.Folders().Single().Total==11,"incremental update removes missing file and analyzes only the replacement");
            }
            using(var work=new IndexTask(Token,null)){
                fresh.Index.Build(new IndexedFolder(source,false,false),pack,work);
                Check(fresh.Index.Folders().Single().Total==8,"turning off nested folders removes child members");
            }
            fresh.Index.Remove(parent.Id);
            Check(fresh.Index.Folders().Count==0&&File.Exists(photos[0])&&File.Exists(receipt),"removing last folder never changes originals");
            var cancellation=new CancellationTokenSource();
            bool canceled=false;
            using(var work=new IndexTask(cancellation.Token,(phase,i,total)=>{if(phase=="分析画面"&&i>0)cancellation.Cancel();})){
                try{fresh.Index.Build(parent,pack,work);}
                catch(OperationCanceledException){canceled=true;}
                var partial=fresh.Index.Folders().Single();
                Check(canceled&&partial.Images>0&&partial.Images<11&&partial.Updated==0,"cancel flushes completed work and flags an incomplete index");
            }
            using(var work=new IndexTask(Token,null)){
                fresh.Index.Build(parent,pack,work);
                Check(work.Reused>0&&work.Encoded+work.Reused==11&&fresh.Index.Folders().Single().Images==11,
                    "resume after interruption does not redo committed images");
            }
            using(var work=new IndexTask(Token,null)){
                work.Pause(true);
                var wait=Task.Run(()=>work.Wait());
                Check(!wait.Wait(100),"paused work does not progress");
                work.Pause(false);
                Check(wait.Wait(3000),"resume releases paused worker");
            }
        }
        // Separate, optional end-to-end stress run. Each entry is actually
        // decoded, embedded and read using the local OCR engine.
        private static void TestAlbum(string dir){
            var pack=new ModelPack(Path.GetFullPath(@"发布\Shijing.Model"));
            if(!pack.Available||!new LocalOcr().Language.StartsWith("zh"))throw new Exception("Requires Chinese OCR and Full");
            string a=Path.Combine(dir,"跨页测试"),b=Path.Combine(a,"子文件夹");
            Directory.CreateDirectory(b);
            var album=new IndexedFolder(a,true,true);
            var index=new SearchIndex(Path.Combine(dir,"stress.sqlite3"));
            var search=new SmartSearch(index);
            var content=new ContentSearch(pack);
            var expected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<257;i++){
                string file=Path.Combine(i<130?a:b,i.ToString("D4")+".png");
                bool valid=i%2==0;
                if(valid)expected.Add(file);
                SmartFixtures.Screenshot(file,valid?"您的订单已付款成功":"图书借阅提醒",
                    (valid?"月光书店   订单编号  ":"山谷书店   图书编号  ")+(236500+i),false,i);
            }
            var watch=Stopwatch.StartNew();
            int probes=0;
            using(var work=new IndexTask(Token,(phase,done,total)=>{
                if(phase=="分析图片与文字"&&done>=(probes+1)*76&&probes<3){
                    var partial=search.Run(content,null,"",SmartMode.Words,"付款",null,Token,null);
                    Check(partial.Analyzed>0&&partial.Analyzed+partial.PendingCount==257&&partial.Ranked.All(p=>expected.Contains(p.File)),
                        "search while indexing, committed subset "+partial.Analyzed);
                    probes++;
                }
            })){
                index.Build(album,pack,work);
                Check(work.Encoded==257&&work.Recognized==257&&work.Failed==0&&probes==3,"257 full image inferences and OCR passes");
            }
            Console.WriteLine("Cold analysis 257 "+watch.ElapsedMilliseconds+" ms, db "+new FileInfo(index.Database).Length+" bytes");
            watch.Restart();
            var persisted=new SmartSearch(new SearchIndex(index.Database));
            var hits=persisted.Run(content,null,"",SmartMode.Words,"付款",null,Token,null);
            Console.WriteLine("Indexed OCR lookup "+watch.ElapsedMilliseconds+" ms");
            Check(hits.Ranked.Count==129&&expected.SetEquals(hits.Ranked.Select(p=>p.File))&&hits.Analyzed==257,
                "paged OCR lookup spans 128, 256 and the last row with no extra results");
            var classified=persisted.Run(content,null,"",SmartMode.Scene,"截图",null,Token,null);
            Check(classified.Ranked.Count==257&&classified.Ranked.Select(p=>p.File).Distinct().Count()==257&&
                content.CachedCount==0,"paged scene lookup across 257 saved vectors without re-encoding");
            using(var work=new IndexTask(Token,null)){
                var child=new IndexedFolder(b,true,true);
                index.Build(child,pack,work);
                Check(work.Reused==127&&work.Processed==0,"overlapping subfolder adds no duplicate analysis work");
                hits=persisted.Run(content,null,"",SmartMode.Words,"付款",null,Token,null);
                Check(hits.Ranked.Count==129&&hits.IndexedFiles.Count==257,"overlapping subfolder adds no duplicate hits");
                index.Remove(child.Id);
            }
            File.Delete(Path.Combine(b,"0256.png"));
            File.Copy(Path.Combine(a,"0001.png"),Path.Combine(a,"0000.png"),true);
            File.Copy(Path.Combine(a,"0002.png"),Path.Combine(b,"0260.png"));
            watch.Restart();
            using(var work=new IndexTask(Token,null)){
                index.Build(album,pack,work);
                Console.WriteLine("Refresh 257 with 1 deletion, 1 replacement, 1 addition "+watch.ElapsedMilliseconds+" ms");
                Check(work.Reused==255&&work.Encoded==2&&work.Recognized==2&&work.Failed==0,
                    "paginated incremental refresh only analyzes two new stamps");
            }
            hits=persisted.Run(content,null,album.Id,SmartMode.Words,"付款",null,Token,null);
            Check(hits.Ranked.Count==128&&hits.PendingCount==0&&hits.Analyzed==257,"consistent totals after three changes");
            index.Remove(album.Id);
            Check(index.Folders().Count==0&&Directory.EnumerateFiles(a,"*",SearchOption.AllDirectories).Count()==257,
                "all remaining originals still present after clearing large source");
        }
        [STAThread] private static int Main(string[] args){
            string dir=Path.Combine(Path.GetTempPath(),"拾景-找图-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try{
                Task.Run(()=>{if(args.Contains("--album"))TestAlbum(dir);else{TestOcr(dir);TestIndex(dir);}}).GetAwaiter().GetResult();
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{
                Directory.Delete(dir,true);
            }
        }
    }
}
