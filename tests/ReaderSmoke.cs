using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private bool ReaderIdle(){
            return ReaderReady&&readerOpening==null&&!readerInspectBusy&&!readerTileBusy&&
                readObjects.Count>0&&readObjects.Values.OfType<Image>().All(item=>item.Source!=null);
        }
        private async Task WaitForReading(string reason){
            await Until(ReaderIdle,reason);
            await Task.Delay(50);
        }
        private void PressPageNumber(string number){
            ReaderNumber.Text=number;
            ReaderNumber.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(win),Environment.TickCount,Key.Enter){
                RoutedEvent=UIElement.PreviewKeyDownEvent});
        }
        private void CheckReaderBounds(){
            var bar=Get<Grid>("ReaderBar");
            double end=0;
            foreach(string name in new[]{"ReaderContents","ReaderPrev","ReaderNumber","ReaderNext","ReaderMark",
                "ReaderContinuous","ReaderSingle","ReaderSpread","ReaderDir","ReaderLess","ReaderPercent","ReaderMore",
                "ReaderWidth","ReaderPage","ReaderOptions","ReaderFull"}){
                var item=Get<FrameworkElement>(name);
                if(!item.IsVisible)continue;
                var rect=item.TransformToAncestor(bar).TransformBounds(new Rect(item.RenderSize));
                if(rect.Left<end-.5||rect.Right>bar.ActualWidth+.5||rect.Width<25)
                    throw new InvalidOperationException("reader bar overlap "+name+" at "+win.Width+" x="+rect.Left+" last="+end);
                end=rect.Right;
            }
            Check(true,"reader toolbar no clipping at "+win.Width);
        }
        private async Task ExerciseReaderFolder(string folder){
            string one=Path.Combine(folder,"1.png"),two=Path.Combine(folder,"2.png"),ten=Path.Combine(folder,"10.png");
            File.WriteAllBytes(one,ReaderFixtures.Png(ReaderFixtures.Card(520,801,1)));
            File.WriteAllBytes(two,ReaderFixtures.Png(ReaderFixtures.Card(580,902,2)));
            File.WriteAllBytes(ten,ReaderFixtures.Png(ReaderFixtures.Card(600,810,3)));
            Open(new[]{folder});
            await Until(()=>paths.Count==3&&current==one&&picture!=null,"folder loaded");
            KeyDown(Key.B);await WaitForReading("enter by B");
            Check(readerBook.Pages.Select(p=>p.Source).SequenceEqual(new[]{one,two,ten})&&readerPage==0,
                "folder natural page order 1, 2, 10");
            Check(Get<Grid>("ReaderBar").IsVisible&&!Get<Grid>("Footer").IsVisible&&readerLayout.Continuous&&
                !Get<Button>("Compare").IsVisible&&win.Title.Contains("阅读"),"dedicated reading controls");
            Check(readerLayout.Boxes[0].Bottom==readerLayout.Boxes[1].Top&&readerLayout.Top==0,
                "no gap between continuous pages");
            var anchor=ReaderCenter;
            ReaderViewport.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){
                RoutedEvent=UIElement.MouseWheelEvent});
            Check(readerLayout.Top>0&&readerPage==0&&index==0,"wheel scroll overrides normal viewer action");
            double scroll=readerLayout.Top;
            KeyDown(Key.Space);Check(readerLayout.Top>scroll,"space advances one screen");
            KeyDown(Key.Right);Check(readerPage==1&&readerLayout.Top==readerLayout.Boxes[1].Top,"right jumps to next page");
            ReadingWheel(-120,ModifierKeys.None,anchor);
            var focus=readerLayout.Capture(readerPage,anchor);
            ReadingWheel(120,ModifierKeys.Control,anchor);
            var after=readerLayout.Capture(readerPage,anchor);
            Check(Math.Abs(focus.Y-after.Y)<.001&&readerOptions.Zoom>1&&readerLayout.MaxLeft>0,"zoom uses cursor anchor");
            Click("ReaderWidth");await WaitForReading("restore width");
            KeyDown(Key.M);
            var mark=readerHistory.Bookmarks[1];
            Check(mark.Y>0&&readerHistory.Bookmarks.Count==1,"mark saves offset inside page");
            Click("ReaderContents");await Until(()=>readerThumbSlots.Count==3&&
                readerThumbSlots.Values.All(i=>i.Source!=null),"contents thumbnails");
            Check(ReaderDrawerOpen&&ReaderRows.Children.Count==3,"virtual table of contents opens with previews");
            Get<Grid>("ReaderDrawer").RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){
                RoutedEvent=UIElement.MouseDownEvent});
            Check(!ReaderDrawerOpen&&Reading,"click outside closes drawer");
            KeyDown(Key.End);Check(readerPage==2&&readerLayout.Top==readerLayout.MaxTop,"End goes to last page bottom");
            Click("ReaderContents");Click("ReaderMarks");await Task.Delay(80);
            Check(ReaderRows.Children.Count==1&&readerMarksOnly,"bookmarks panel filters pages");
            InvokeChild((Button)ReaderRows.Children[0]);
            Check(!ReaderDrawerOpen&&readerPage==1&&Math.Abs(readerLayout.Position(1).Y-mark.Y)<.001,"bookmark restores paragraph");
            PressPageNumber("900");Check(readerPage==1,"out of range page rejected");
            PressPageNumber("3");Check(readerPage==2&&ReaderNumber.Text=="3","numeric jump with enter");
            KeyDown(Key.Left);
            StepReading(321,false);
            var saved=readerLayout.Position(readerPage);
            Check(saved.Page==1&&saved.Y>0,"prepare offset for reopening");
            KeyDown(Key.Escape);await Until(()=>!Reading&&current==two&&pending==null,"exit to last folder page");
            Check(File.Exists(readerDatabase)&&!Get<Grid>("ReaderHost").IsVisible,"reader history created beside test viewer");
            Open(new[]{folder});await Until(()=>current==one&&paths.Count==3,"open folder again");
            Check(index==0&&!Reading,"ordinary opening stays on first photo");
            Click("Reader");await WaitForReading("resume folder");
            Check(readerPage==1&&Math.Abs(readerLayout.Position(1).Y-saved.Y)<.001&&readerHistory.Bookmarks.ContainsKey(1),
                "reopen restores page, offset and bookmark");
            Click("ReaderMark");Click("Reader");await Until(()=>!Reading&&current==two&&pending==null,"leave reader button");
            Open(new[]{ten});await Until(()=>current==ten&&paths.Count==3,"explicit image");
            Check(current==ten&&!Reading,"explicit photo wins over previous reading location");
            Click("Reader");await WaitForReading("keep explicit later page");
            Check(readerPage==2&&Get<Button>("ReaderResume").IsVisible,"resume chip when selected page differs");
            Click("ReaderResume");Check(readerPage==1&&!Get<Button>("ReaderResume").IsVisible&&
                readerHistory.Bookmarks.Count==0,"one click to continue, removed bookmark stays removed");
            Click("ReaderOptions");RunAction("ReadGap8");
            Check(readerLayout.Boxes[1].Top-readerLayout.Boxes[0].Bottom==8,"optional continuous page gap");
            Click("ReaderOptions");RunAction("ReadGap0");
            Click("ReaderSingle");await WaitForReading("single page");
            Check(!readerLayout.Continuous&&readerLayout.First==readerLayout.Last&&readerLayout.MaxTop==0,
                "single page fits viewport");
            ReaderClick(new Point(readerLayout.Width*.92,100));
            Check(readerPage==2&&readerLayout.First==2,"paged edge click");
            ReadingWheel(120,ModifierKeys.None,ReaderCenter);
            Check(readerPage==1,"wheel turns fitted page");
            Click("ReaderSpread");await WaitForReading("spread");
            Check(readerLayout.First==1&&readerLayout.Last==2&&readerLayout.Boxes[1].Left<readerLayout.Boxes[2].Left,
                "cover and first portrait pair");
            KeyDown(Key.D);
            Check(readerLayout.Boxes[1].Left>readerLayout.Boxes[2].Left&&readerBook.Pages[1].Source==two,
                "RTL mirror preserves source order");
            KeyDown(Key.Right);Check(readerPage==0&&readerLayout.Last==0,"RTL right key goes back to cover");
            Click("ReaderPrev");await WaitForReading("RTL left control");
            Check(readerLayout.First==1&&readerLayout.Last==2,"RTL left button advances");
            Click("ReaderOptions");RunAction("ReadCover");
            Check(readerLayout.First==0&&readerLayout.Last==1,"cover can pair when switched off");
            Click("ReaderOptions");RunAction("ReadCover");
            Click("ReaderDir");
            ShowReaderContext(2,new Point(320,225));testClipboard=null;RunAction("ReadCopy");
            await Until(()=>testClipboard!=null&&testClipboard.ContainsImage(),"spread copy");
            Check(testClipboard.GetImage().PixelWidth==600,"right-click copy uses clicked page instead of focused page");
            ContextClick(ReaderViewport);Check(quickOpen,"right-click opens reading menu");
            KeyDown(Key.Escape);Check(!quickOpen&&Reading,"escape dismisses menu only");
            Click("Settings");PressOn(ReaderViewport);Check(!prefs.IsVisible,"click reader dismisses preferences");
            KeyDown(Key.F11);await Task.Delay(200);
            Check(fullscreen&&!Get<Grid>("ReaderBar").IsVisible,"reader full screen");
            ReaderChromeHover(new Point(30,win.ActualHeight-2));
            Check(Get<Grid>("ReaderBar").IsVisible,"hover reveals floating controls");
            KeyDown(Key.Escape);await Task.Delay(180);
            Check(!fullscreen&&Reading,"first escape restores window");
            Click("Reader");await Until(()=>!Reading&&pending==null,"exit before gallery");
                KeyDown(Key.G);await Until(()=>GalleryReady(3),"gallery reader source");
            PickFile(ten);PickFile(one);FocusGalleryFile(two,true);
            ContextClick(galleryCards[two].Root);RunAction("MenuRead");
            await WaitForReading("open from gallery menu");
            Check(readerPage==1&&readerOptions.Mode==ReadingMode.Spread&&ReaderCount==3,"from-this-page context and saved mode");
            KeyDown(Key.Escape);
            Check(inGallery&&picks.SequenceEqual(new[]{ten,one})&&galleryCursor==two,"gallery selection survives reading");
            HideGallery();
            Click("Compare");await Until(()=>AllLoaded(3),"comparison before reading");
            var group=panes.Select(p=>p.File).ToList();
            Click("Reader");await WaitForReading("overlay comparison");
            Click("Reader");
            Check(Comparing&&panes.Select(p=>p.File).SequenceEqual(group)&&Get<Border>("CompareBar").IsVisible,
                "comparison restored when leaving reading mode");
            LeaveComparison();
            await Until(()=>pending==null,"finish return to single");
        }

        private async Task ExerciseReaderArchive(string dir){
            string zip=Path.Combine(dir,"测试 空格 #3.cbz");
            string bad=Path.Combine(dir,"空白.zip");
            ReaderFixtures.Zip(zip,false);ReaderFixtures.Zip(bad,true);
            var last=current;
            Click("Folder");PasteTestPath("\""+zip+"\"");PressEnter();
            await WaitForReading("CBZ by pasted path");
            Check(readerBook.IsArchive&&!PathOpen&&ReaderCount==5&&readerBook.Pages[2].Label.EndsWith("10.png"),
                "path paste enters archive, numeric chapter order");
            KeyDown(Key.D4);KeyDown(Key.Right);await WaitForReading("archive before landscape");
            Check(readerPage==1&&readerLayout.First==1&&readerLayout.Last==1,"portrait directly before wide page stays alone");
            KeyDown(Key.Right);await WaitForReading("wide page");
            Check(readerPage==2&&readerLayout.First==2&&readerLayout.Last==2,"wide page shown alone");
            ShowReaderContext(2,new Point(140,155));testClipboard=null;RunAction("ReadPath");
            Check(testClipboard.GetText()==zip,"archive copy path uses container");
            ShowReaderContext(2,new Point(140,155));testClipboard=null;RunAction("ReadFile");
            Check(testClipboard.GetFileDropList()[0]==zip,"archive file copy uses original package");
            ShowReaderContext(2,new Point(140,155));testClipboard=null;RunAction("ReadCopy");
            await Until(()=>testClipboard!=null&&testClipboard.ContainsImage(),"archive copy");
            Check(testClipboard.GetImage().PixelWidth==360&&testClipboard.GetImage().PixelHeight==230,
                "archive copy extracts just the clicked image into memory");
            Click("ReaderSingle");GoReading(3);await WaitForReading("corrupt archive page");
            Check(readerBook.Sizes[3].Failed&&readObjects.ContainsKey("broken3"),"corrupt page placeholder");
            KeyDown(Key.Right);await WaitForReading("after corrupt page");
            Check(readerPage==4&&readObjects.Values.OfType<Image>().Any(),"next good page remains readable");
            var previous=readerBook;
            Click("Folder");PasteTestPath(bad);PressEnter();
            await Until(()=>PathOpen&&pathScan==null&&Get<TextBlock>("FolderError").IsVisible,"invalid archive reports error");
            Check(previous==readerBook&&readerPage==4,"invalid path keeps current book open");
            KeyDown(Key.Escape);Click("ReaderMark");Click("ReaderDir");
            KeyDown(Key.F5);await WaitForReading("archive refresh");
            Check(previous!=readerBook&&readerHistory.Bookmarks.ContainsKey(4)&&readerOptions.RightToLeft&&readerPage==4,
                "refresh keeps reading progress and settings");
            KeyDown(Key.B);
            Check(!Reading&&current==last,"archive exit restores previous viewer");
            Open(new[]{zip});await WaitForReading("archive open direct");
            Check(readerPage==4&&readerOptions.Mode==ReadingMode.Single&&readerOptions.RightToLeft,
                "archive direct open resumes exact page and layout");
            KeyDown(Key.B);
            using(File.Open(zip,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
            Check(true,"archive handle released on reader exit");
            string tiff=Path.Combine(dir,"扫描.tiff");
            ReaderFixtures.Tiff(tiff);
            Open(new[]{tiff});await Until(()=>pending==null&&current==tiff&&picture!=null,"load TIFF");
            Click("Reader");await WaitForReading("TIFF reading");
            Check(readerBook.MultiFrame&&ReaderCount==3&&readerPage==0,"TIFF page counter independent of sibling images");
            GoReading(1);await WaitForReading("TIFF page 2");
            ShowReaderContext(1,new Point(200,100));testClipboard=null;RunAction("ReadCopy");
            await Until(()=>testClipboard!=null&&testClipboard.ContainsImage(),"copy TIFF frame");
            Check(testClipboard.GetImage().PixelWidth==158,"clipboard uses TIFF frame two");
            KeyDown(Key.End);KeyDown(Key.Right);
            Check(readerPage==2&&readerBook.Pages[readerPage].Source==tiff,"last frame does not navigate to a sibling");
            Click("Reader");
            string longFile=Path.Combine(dir,"长图.png");
            ReaderFixtures.LongStrip(longFile,228,70000);
            Open(new[]{longFile});await Until(()=>current==longFile&&pending==null,"long PNG");
            Click("Reader");await WaitForReading("long picture");
            Check(readerBook.Sizes[readerPage].Height==70000&&ReaderViewport.Children.Count<=6,
                "long picture virtualized");
            Rect pageRect=readerLayout.Boxes[readerPage];
            var firstPiece=readerLayout.Patches(readerPage,readerBook.Sizes[readerPage],pageRect).First();
            ScrollReading(0,firstPiece.Box.Bottom-Math.Floor(readerLayout.Height*.5));
            await WaitForReading("seam pixels");
            int line=(int)Math.Round(firstPiece.Box.Bottom-readerLayout.Top);
            var rendered=new RenderTargetBitmap((int)readerLayout.Width,(int)readerLayout.Height,96,96,PixelFormats.Pbgra32);
            rendered.Render(ReaderViewport);
            var colors=new byte[4*9];
            rendered.CopyPixels(new Int32Rect((int)readerLayout.Width/2,line-4,1,9),colors,4,0);
            Check(Enumerable.Range(0,9).All(i=>colors[4*i+3]>=254&&colors[4*i]>70),
                "opaque pixel rows through a real WPF long-image tile seam");
            ScrollReading(0,readerLayout.Boxes[readerPage].Top+readerLayout.Boxes[readerPage].Height*.68);
            await WaitForReading("far below preview limit");
            var deep=readerLayout.Position(readerPage);
            Check(Math.Abs(deep.Y-.68)<.001&&readObjects.Values.OfType<Image>().Any()&&readBytes<24*1024*1024,
                "long image deep crop without full render");
            Click("ReaderMark");Click("Reader");Click("Reader");await WaitForReading("deep bookmark");
            Check(Math.Abs(readerLayout.Position(readerPage).Y-deep.Y)<.0001&&readerHistory.Bookmarks.ContainsKey(readerPage),
                "long image exact offset survives reopen");
            Click("Reader");
            Open(new[]{zip});Open(new[]{tiff});
            await Until(()=>current==tiff&&pending==null&&readerOpening==null,"fast open");
            await Task.Delay(125);
            Check(!Reading&&current==tiff,"obsolete archive request cannot replace new photo");
        }
        private async Task ExerciseLargeReader(string dir){
            string path=Path.Combine(dir,"长篇.zip");
            var portrait=ReaderFixtures.Png(ReaderFixtures.Card(570,828,1));
            var wide=ReaderFixtures.Png(ReaderFixtures.Card(610,441,3));
            var strip=ReaderFixtures.Png(ReaderFixtures.Card(220,3324,4));
            using(var output=File.Create(path))
            using(var archive=new ZipArchive(output,ZipArchiveMode.Create)){
                for(int n=421;n>0;n--)ReaderFixtures.Add(archive,"episode/"+n+".png",n==2?strip:n%17==0?wide:portrait);
            }
            Open(new[]{path});await WaitForReading("long series ZIP");
            Check(ReaderCount==421&&readerLayout.Continuous&&readerPage==0,"portrait cover followed by strip selects continuous mode");
            Check(readerBook.Sizes.Count(s=>s.Known)<12&&readObjects.Count<10,"initial load has bounded work for 421 pages");
            AnimateReading(400);KeyDown(Key.Right);
            await Task.Delay(180);
            Check(!readerMotionTimer.IsEnabled&&readerPage==1&&Math.Abs(readerLayout.Top-readerLayout.Boxes[1].Top)<1,
                "jump interrupts an active smooth scroll");
            AnimateReading(400);KeyDown(Key.M);await Task.Delay(160);
            Check(Math.Abs(readerHistory.Bookmarks[1].Y-readerLayout.Position(1).Y)<.001,
                "bookmark freezes ongoing scroll at the visible line");
            for(int i=0;i<50;i++)GoReading((i*37)%ReaderCount);
            GoReading(360);await WaitForReading("fast jump and header corrections");
            Check(readerPage==360&&Math.Abs(readerLayout.Top-readerLayout.Boxes[360].Top)<1&&
                readerBook.Sizes.Count(s=>s.Known)<70,"fast jumps discard obsolete decode queues and keep selected page at top");
            ReaderScroll.Value=ReaderScroll.Maximum;await WaitForReading("scrollbar to bottom");
            Check(readerPage==420&&Math.Abs(readerLayout.MaxTop-readerLayout.Top)<1,"scrollbar end survives lazy header discovery");
            Click("ReaderContents");await Task.Delay(230);
            Check(ReaderRows.Children.Count<18&&readerThumbSlots.ContainsKey(420),"virtual chapter index reveals page 421");
            ReaderList.ScrollToHome();await Task.Delay(180);
            Check(ReaderRows.Children.Count<18&&readerThumbSlots.ContainsKey(0),"drawer virtualizes while scrolling back to cover");
            Click("ReaderDrawerClose");
            GoReading(316);Click("ReaderSpread");await WaitForReading("spread at deep page");
            int initial=readerLayout.First;
            bool complete=true;
            for(int n=0;n<14;n++){
                int previous=readerLayout.First;
                KeyDown(Key.Left);await WaitForReading("reverse over mixed spreads");
                complete&=readerLayout.Last==previous-1;
            }
            for(int n=0;n<14;n++){
                int previous=readerLayout.Last;
                KeyDown(Key.Right);await WaitForReading("forward over mixed spreads");
                complete&=readerLayout.First==previous+1;
            }
            Check(complete&&readerLayout.First==initial,"lazy archive traversal roundtrip across landscape pages");
            Click("ReaderSingle");Click("ReaderWidth");
            for(int n=3;n<=126;n++){
                GoReading(n);
                await Until(ReaderIdle,"long reading run");
            }
            Check(readBytes<=ReadingCacheLimit&&readCache.Count<=120&&readCache.Keys.Any(k=>k.StartsWith("127|"))&&
                !readCache.Keys.Any(k=>k.StartsWith("3|")),"preload next page even after old tiles were evicted");
            Click("ReaderContinuous");AnimateReading(400);
            Open(new[]{Path.Combine(dir,"测试 空格 #3.cbz")});
            await WaitForReading("interrupt motion with book replacement");
            Check(!readerMotionTimer.IsEnabled&&readerPage==4&&ReaderCount==5,"opening another archive cancels previous scrolling");
            KeyDown(Key.Escape);
        }
        private async Task ExerciseReaderScreens(){
            foreach(int width in new[]{690,735,765,790,900,915,1000,1200}){
                win.Width=width;win.Height=width==690?440:790;
                await Task.Delay(65);
                CheckReaderBounds();
                if(width==690)Snapshot("read-compact");
            }
        }
        private async Task ExerciseSampleBook(string path){
            ReaderSample.Write(path);
            Open(new[]{path});await WaitForReading("original comic");
            Check(readerBook.IsArchive&&readerBook.Pages.Count==7&&readerOptions.Mode==ReadingMode.Spread,
                "sample mini-comic opens as a spread with independent cover");
            Click("ReaderSpread");await WaitForReading("demo cover");Snapshot("reader-cover");
            Click("ReaderNext");await WaitForReading("demo pair");Snapshot("reader-spread");
            Check(readerLayout.First==1&&readerLayout.Last==2,"two-page spread after cover");
            Click("ReaderMark");Show("Tip",false);
            Click("ReaderContents");await Until(()=>readerThumbSlots.Count>=6&&
                readerThumbSlots.Values.All(p=>p.Source!=null),"thumbnails ready");
            await Task.Delay(120);Snapshot("reader-contents");
            Click("ReaderDrawerClose");Click("ReaderNext");await WaitForReading("wide demo page");Snapshot("reader-wide");
            Check(readerPage==3&&readerLayout.Last==3,"landscape art does not share its spread");
            Click("ReaderNext");await WaitForReading("demo second pair");Snapshot("reader-dawn");
            Click("ReaderOptions");Snapshot("reader-options");CloseQuick();
            Click("ReaderContinuous");GoReading(2);
            ZoomReading(.65,ReaderCenter);GoReading(2);await WaitForReading("comic strip");Snapshot("reader-scroll");
            double before=readerLayout.Top;
            AnimateReading(132);
            await Until(()=>!readerMotionTimer.IsEnabled,"momentum ends");
            Check(Math.Abs(readerLayout.Top-before-132)<1,"smooth scroll stops at intended distance");
            Click("ReaderOptions");RunAction("ReadSmooth");
            Check(!readerOptions.Smooth,"smooth wheel is optional");
            Check(readBytes<=ReadingCacheLimit,"bounded cache for sample comic");
            Click("Reader");
        }
        internal async Task ExerciseReader(string log){
            logFile=log;
            win.Width=1200;win.Height=790;
            string dir=Path.Combine(Path.GetDirectoryName(log),"read-"+Guid.NewGuid().ToString("N"));
            string folder=Path.Combine(dir,"第 1 卷");
            Directory.CreateDirectory(folder);
            try{
                await ExerciseReaderFolder(folder);
                await ExerciseReaderArchive(dir);
                await ExerciseLargeReader(dir);
                Open(new[]{Path.Combine(dir,"测试 空格 #3.cbz")});
                await WaitForReading("toolbar test");
                await ExerciseReaderScreens();
                KeyDown(Key.Escape);
                await ExerciseSampleBook(Path.Combine(Path.GetDirectoryName(log),"月光邮局.cbz"));
            }finally{
                CancelReaderOpen();
                if(Reading)ReleaseReader();
                if(File.Exists(readerDatabase))File.Delete(readerDatabase);
                foreach(string path in Directory.GetFiles(folder))File.Delete(path);
                Directory.Delete(folder);
                foreach(string path in Directory.GetFiles(dir))File.Delete(path);
                Directory.Delete(dir);
            }
        }
    }
}
