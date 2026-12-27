using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Shijing {
    internal static class ReaderTests {
        private static readonly CancellationToken Token=CancellationToken.None;
        private static void Check(bool ok,string name){
            if(!ok)throw new Exception("FAIL "+name);
            Console.WriteLine("PASS "+name);
        }
        private static void BookTest(string root){
            string zip=Path.Combine(root,"试 读 #1.cbz");
            ReaderFixtures.Zip(zip,false);
            using(var book=ReaderBook.FromArchive(zip,Token)){
                Check(book.Pages.Count==5&&book.IsArchive,"archive skips metadata, traversal and absolute names");
                Check(book.Pages[0].Label.EndsWith("1.PNG")&&book.Pages[1].Label.EndsWith("2.png")&&
                    book.Pages[2].Label.EndsWith("10.png"),"archive numeric order, CJK entry paths");
                Check(book.Inspect(0,Token).Width==150&&book.Inspect(2,Token).Wide,"inspect without full image");
                Check(book.Inspect(3,Token).Failed&&book.DecodePage(4,0,Token).Width==158,"isolate broken archive page");
                var roi=book.Region(1,book.Inspect(1,Token),new Int32Rect(10,10,80,130),.5,Token);
                Check(roi.IsFrozen&&roi.PixelWidth==40&&roi.PixelHeight==65,"independent frozen archive crop");
                Check(Directory.GetFileSystemEntries(root).Length==1,"nothing extracted from archive");
            }
            using(File.Open(zip,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
            Check(true,"archive closed and unlocked");
            bool stopped=false;
            try{using(ReaderBook.FromArchive(zip,new CancellationToken(true))){}}
            catch(OperationCanceledException){stopped=true;}
            Check(stopped,"cancel before opening archive");
            string empty=Path.Combine(root,"没有图片.zip");
            ReaderFixtures.Zip(empty,true);bool error=false;
            try{using(ReaderBook.FromArchive(empty,Token)){}}
            catch(IOException){error=true;}
            Check(error,"empty archive rejected");
            File.WriteAllText(empty,"This is not an archive");error=false;
            try{using(ReaderBook.FromArchive(empty,Token)){}}
            catch(IOException){error=true;}
            Check(error,"malformed ZIP rejected and released");
            string tif=Path.Combine(root,"多页.tif");
            ReaderFixtures.Tiff(tif);
            using(var book=ReaderBook.FromFiles(new[]{"before",tif,"after"},1,true,Token)){
                Check(book.MultiFrame&&book.Pages.Count==3&&book.Start==0&&book.Pages.All(p=>p.Source==tif),
                    "multi-frame TIFF excludes neighboring files");
                var size=book.Inspect(1,Token);
                Check(size.Width==158&&size.Height==254&&book.DecodePage(2,0,Token).Width==161,
                    "TIFF pages have independent metadata and pixels");
                var pixels=book.Region(2,book.Inspect(2,Token),new Int32Rect(1,1,30,40),1,Token);
                Check(pixels.PixelWidth==30&&pixels.PixelHeight==40&&pixels.IsFrozen,"TIFF crop from page three");
            }
            string longFile=Path.Combine(root,"long.png");
            ReaderFixtures.LongStrip(longFile,84,70000);
            using(var book=ReaderBook.FromFiles(new[]{longFile},0,true,Token)){
                var size=book.Inspect(0,Token);
                Check(size.Height==70000,"inspect long picture without 32k preview limit");
                var roi=book.Region(0,size,new Int32Rect(0,69500,84,500),1,Token);
                Check(roi.PixelHeight==500&&roi.PixelWidth==84,"read full-detail region far below 32k");
            }
        }
        private static void HistoryTest(string root){
            string db=Path.Combine(root,"reader.db");
            string a=Path.Combine(root,"1.jpg"),b=Path.Combine(root,"2.jpg"),c=Path.Combine(root,"10.jpg");
            var settings=new ReadingOptions{Mode=ReadingMode.Spread,Fit=ReadingFit.Pixel,Zoom=1.18,Gap=8,
                RightToLeft=true,Wide=false,Cover=false};
            var h=new ReadingHistory(db);
            using(var book=ReaderBook.FromFiles(new[]{a,b,c},0,true,Token)){
                h.Load(book,Token);
                Check(!File.Exists(db)&&!h.Resume.HasValue,"opening a book does not create an empty database");
                Check(h.Save(book,new ReadingPoint(1,.26,.51723){Spread=3},settings),"write local position");
                Check(h.Toggle(book,new ReadingPoint(2,.63,.42,true),settings),"pin page independently from position");
            }
            var fresh=new ReadingHistory(db);
            using(var book=ReaderBook.FromFiles(new[]{Path.Combine(root,"0.png"),a,b,c},0,true,Token)){
                fresh.Load(book,Token);
                Check(fresh.Resume.HasValue&&fresh.Resume.Value.Page==2&&fresh.Resume.Value.Spread==3&&Math.Abs(fresh.Resume.Value.Y-.51723)<.000001,
                    "page identity survives insertion and exact offset roundtrip");
                Check(fresh.Bookmarks.ContainsKey(3)&&fresh.Bookmarks[3].Bottom,"bookmark follows page after insertion");
                Check(fresh.Options.Mode==settings.Mode&&fresh.Options.Fit==settings.Fit&&fresh.Options.RightToLeft&&
                    !fresh.Options.Cover&&!fresh.Options.Wide&&fresh.Options.Gap==8&&Math.Abs(fresh.Options.Zoom-1.18)<.0001,
                    "per-book mode, direction, fit, gap, cover and zoom restored");
                fresh.Toggle(book,fresh.Bookmarks[3],settings);
                fresh.Load(book,Token);
                Check(fresh.Bookmarks.Count==0&&fresh.Resume.HasValue,"removing bookmark keeps automatic position");
            }
            using(var book=ReaderBook.FromFiles(new[]{a,b,c},0,false,Token)){
                fresh.Load(book,Token);
                Check(!fresh.Resume.HasValue,"a filtered group does not replace the folder history");
                var broken=new ReadingHistory(Path.Combine(root,"does-not-exist","read.db"));
                Check(!broken.Toggle(book,new ReadingPoint(0,.5,.2),settings)&&broken.Bookmarks.Count==1,
                    "bookmark remains usable if portable directory cannot be written");
            }
            using(var book=ReaderBook.FromFiles(new[]{a,c},0,true,Token)){
                fresh.Load(book,Token);
                Check(!fresh.Resume.HasValue,"removed page never substitutes another page");
            }
            string database=System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(db));
            Check(!database.Contains(root),"no plain file paths in reading history");
        }
        private static void VerifyLazySpreads(){
            var random=new Random(85);
            for(int trial=0;trial<96;trial++){
                int count=random.Next(20,180),selected=random.Next(5,count-3);
                var prefs=new ReadingOptions{Mode=ReadingMode.Spread,Fit=ReadingFit.Page,
                    Cover=trial%2==0,RightToLeft=trial%3!=0};
                var actual=Enumerable.Range(0,count).Select(i=>random.Next(5)==0?
                    new PageSize(1400,870):new PageSize(700,920)).ToArray();
                var known=new PageSize[count];
                var layout=new ReaderLayout();
                int earliest=count;
                int initialStart=-1,initialEnd=-1;
                for(;;){
                    for(int i=Math.Max(0,selected-2);i<=Math.Min(count-1,selected+2);i++)known[i]=actual[i];
                    layout.Build(known,selected,prefs,1128,760,1.25);
                    if(earliest<count&&layout.Last!=earliest-1)throw new Exception("skipped/repeated while moving backwards");
                    if(initialStart<0){initialStart=layout.First;initialEnd=layout.Last;}
                    layout.KeepSpread();
                    earliest=layout.First;
                    if(layout.First==0)break;
                    selected=layout.Adjacent(selected,-1);
                }
                int last=-1;
                for(selected=0;selected<count;){
                    for(int i=Math.Max(0,selected-2);i<=Math.Min(count-1,selected+2);i++)known[i]=actual[i];
                    layout.Build(known,selected,prefs,1128,760,1.25);
                    if(layout.First!=last+1||layout.Last>layout.First&&(actual[layout.Last].Wide||actual[layout.First].Wide))
                        throw new Exception("skipped/repeated while moving forward");
                    if(layout.First==initialStart&&layout.Last!=initialEnd)throw new Exception("pair changed after reversing");
                    layout.KeepSpread();
                    var saved=layout.Position(layout.Last);
                    var reopened=new ReaderLayout();
                    var partial=new PageSize[count];
                    partial[layout.First]=actual[layout.First];partial[layout.Last]=actual[layout.Last];
                    reopened.RestoreSpread(saved);reopened.Build(partial,saved.Page,prefs,850,615,1);
                    if(layout.First!=reopened.First||layout.Last!=reopened.Last)throw new Exception("paired resume");
                    last=layout.Last;selected=layout.Adjacent(selected,1);
                }
                if(last!=count-1)throw new Exception("final page missing");
            }
            Check(true,"96 delayed-header books, deep jumps, reverse traversal and spread resume without skips");
        }
        private static void LayoutTest(){
            var sizes=new[]{new PageSize(640,920),new PageSize(680,940),new PageSize(610,920),new PageSize(1350,890),
                new PageSize(650,950),new PageSize(659,951),new PageSize(680,960)};
            var view=new ReaderLayout();
            var prefs=new ReadingOptions{Mode=ReadingMode.Spread,Fit=ReadingFit.Page};
            view.Build(sizes,0,prefs,1200,680,1);
            Check(view.First==0&&view.Last==0&&view.Adjacent(0,1)==1,"cover stands alone");
            view.Build(sizes,2,prefs,1200,680,1.25);
            Check(view.First==1&&view.Last==2&&view.Boxes[1].Right==view.Boxes[2].Left&&
                view.Boxes[1].Height==view.Boxes[2].Height,"portrait spread joined at shared spine");
            prefs.RightToLeft=true;
            view.Build(sizes,1,prefs,1200,680,1.25);
            Check(view.First==1&&view.Last==2&&view.Boxes[1].Left==view.Boxes[2].Right&&view.Adjacent(2,1)==3&&
                view.Adjacent(1,-1)==0,"RTL places first on right without reversing order");
            view.Build(sizes,3,prefs,1200,680,1);
            Check(view.First==3&&view.Last==3&&view.Adjacent(3,1)==4,"landscape spread stands alone");
            view.Build(sizes,6,prefs,1200,680,1);
            Check(view.First==6&&view.Last==6&&view.Adjacent(6,1)==7,"odd last page, no wraparound");
            prefs.Cover=prefs.Wide=false;
            view.Build(sizes,3,prefs,1200,680,1);
            Check(view.First==2&&view.Last==3,"cover and landscape policy can be disabled");
            var pages=Enumerable.Range(0,10000).Select(i=>new PageSize(415+i%10,522+i%320)).ToArray();
            pages[5042]=new PageSize(744,85000);
            var options=new ReadingOptions();
            foreach(double dpi in new[]{1,1.25,1.5,1.75,2}){
                view.Build(pages,5042,options,1168,706,dpi);
                for(int n=1;n<pages.Length;n++){
                    var r=view.Boxes[n];
                    if(Math.Abs(view.Boxes[n-1].Bottom-r.Top)>.0001||view.PageAtY(r.Top+.01)!=n)
                        throw new Exception("page edge "+n+" at "+dpi);
                }
                var area=view.Boxes[5042];
                var patches=view.Patches(5042,pages[5042],area).ToList();
                for(int j=1;j<patches.Count;j++){
                    var p=patches[j];var last=patches[j-1];
                    if(Math.Abs(p.Box.Top-last.Box.Bottom)>.0001||p.Source.Y!=last.Source.Y+last.Source.Height)
                        throw new Exception("seam at "+dpi);
                }
                view.Scroll(0,area.Top+area.Height*.48);
                var before=view.Position(5042);
                var local=view.Patches(5042,pages[5042],view.Viewport).ToList();
                view.Build(pages,5042,options,870,482,dpi);
                view.Restore(before,new Point(435,0));
                Check(Math.Abs(view.Position(5042).Y-before.Y)<.00001&&local.Count<=3&&patches.Count>40&&
                    Math.Abs(patches.Last().Box.Bottom-area.Bottom)<.001,
                    "10,000 pages, bounded visible crops, seamless edges, stable anchor at "+dpi+"x");
            }
            options.Gap=8;options.Zoom=1.57;
            view.Build(sizes,2,options,1024,652,1);
            view.StartPage(2,false,false);
            var focus=new Point(516,338);
            var anchor=view.Capture(2,focus);
            options.Zoom*=1.33;view.Build(sizes,2,options,1024,652,1);
            view.Restore(anchor,focus);
            var after=view.Capture(2,focus);
            Check(Math.Abs(view.Boxes[2].Top-view.Boxes[1].Bottom-8)<.001&&Math.Abs(anchor.X-after.X)<.001&&
                Math.Abs(anchor.Y-after.Y)<.001,"page spacing and cursor-focused zoom");
            view.StartPage(6,true,false);
            var lastPoint=view.Position(6);
            var appended=sizes.Concat(new[]{new PageSize(765,1100)}).ToArray();
            view.Build(appended,6,options,1024,652,1);
            view.Restore(lastPoint,new Point(512,0));
            Check(Math.Abs(view.Viewport.Bottom-view.Boxes[6].Bottom)<.01,"append pages without jumping past the previous ending");
            VerifyLazySpreads();
        }
        [STAThread] private static void Main(){
            string root=Path.Combine(Path.GetTempPath(),"拾景 阅读 "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try{BookTest(root);HistoryTest(root);LayoutTest();}
            catch(Exception error){
                Console.WriteLine("FAILED "+error.GetType().Name+" "+error.Message+" "+error.StackTrace);
                Environment.ExitCode=1;
            }
            finally{
                foreach(string path in Directory.GetFiles(root))File.Delete(path);
                Directory.Delete(root);
            }
        }
    }
}
