using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Ole=System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;

namespace Shijing {
    internal sealed partial class Viewer {
        [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref Ole.STGMEDIUM medium);
        // Ask the in-memory data object for native formats exactly as an OLE
        // consumer would. The user's system clipboard is never opened here.
        private void AssertNativeFormat(string format,Ole.TYMED type){
            var provider=(Ole.IDataObject)testClipboard;
            var request=new Ole.FORMATETC{cfFormat=unchecked((short)DataFormats.GetDataFormat(format).Id),
                dwAspect=Ole.DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=type};
            Ole.STGMEDIUM medium;
            provider.GetData(ref request,out medium);
            try{
                Check(medium.tymed==type&&medium.unionmember!=IntPtr.Zero,"native OLE format "+format);
            }finally{ReleaseStgMedium(ref medium);}
        }
        private void ContextClick(UIElement target) {
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right){
                RoutedEvent=UIElement.PreviewMouseUpEvent});
        }
        private void RunAction(string id){
            var b=quickButtons.Single(x=>AutomationProperties.GetAutomationId(x)==id);
            if(!b.IsEnabled)throw new Exception("disabled command "+id);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        private void InvokeChild(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        private bool GalleryReady(int total){
            return inGallery&&galleryFiles.Count==total&&galleryCards.Count>0&&
                galleryCards.Values.All(t=>t.Image.Source!=null||t.Failed);
        }
        internal async Task ExerciseGallery(string path){
            logFile=path;
            string library=Path.Combine(Path.GetDirectoryName(path),"收藏 "+Guid.NewGuid().ToString("N")+".db");
            marks=new PhotoMarks(library);
            try{
                await CheckMenuAndClipboard();
                await CheckGalleryFlow(library);
                await StressGallery();
            } finally {
                marks=new PhotoMarks(library+"-unused");
                File.Delete(library);
            }
        }
        private async Task CheckMenuAndClipboard(){
            win.Width=1200;win.Height=790;
            var samples=DemoFiles();
            Click("Demo");
            await Until(()=>current==samples[0]&&picture!=null&&paths.Count==samples.Length&&strip.Children.Count>2,"start menu tests");
            await Task.Delay(480);
            string first=samples[0];
            ContextClick(Get<Canvas>("Surface"));
            Check(quickOpen&&menuTarget==first,"right click opens context for current photo");
            KeyDown(Key.Escape);Check(!quickOpen&&!closed,"Escape closes only menu");
            ShowContext(first,new Point(705,166));await Task.Delay(95);
            Snapshot("context");
            Check(quickButtons.Count>=15,"context includes copy, display, details and marks");
            RunAction("CopyPath");
            Check(testClipboard.GetText()==first&&!quickOpen,"copy full path as Unicode text");
            AssertNativeFormat(DataFormats.UnicodeText,Ole.TYMED.TYMED_HGLOBAL);
            Click("QuickButton");RunAction("CopyName");
            Check(testClipboard.GetText()==Path.GetFileName(first),"copy filename only");
            KeyDown(Key.Apps);RunAction("CopyFile");
            Check(testClipboard.GetFileDropList()[0]==first&&testClipboard.GetDataPresent("Preferred DropEffect"),"Explorer copy file and copy-only effect");
            AssertNativeFormat(DataFormats.FileDrop,Ole.TYMED.TYMED_HGLOBAL);
            AssertNativeFormat("Preferred DropEffect",Ole.TYMED.TYMED_HGLOBAL);
            var thumb=(Button)strip.Children[1];
            ContextClick(thumb);
            Check(menuTarget==samples[1]&&current==first,"thumbnail context does not advance main photo");
            RunAction("CopyPath");Check(testClipboard.GetText()==samples[1],"thumbnail copies its own target");
            Click("QuickButton");RunAction("ShowFolder");
            Check(testRevealedPath==first,"reveal command points at selected file");
            KeyDown(Key.I);
            await Until(()=>Get<Image>("DetailPreview").Source!=null,"info preview");
            Snapshot("information");
            Check(infoFile==first&&Get<TextBox>("DetailPath").Text==first&&Get<StackPanel>("DetailRows").Children.Count>=5,"image info fields and path");
            Click("DetailCopy");
            Check(infoFile==null&&testClipboard.GetText()==first,"copy path from info");
            Click("QuickButton");RunAction("MenuOriginal");
            await Until(()=>Math.Abs(scale*Dpi-1)<.00001,"menu 100%");
            Click("QuickButton");RunAction("MenuFit");Check(fitted,"menu fit");
            Click("QuickButton");RunAction("MenuRotate");Check(angle==90,"menu rotate");
            Click("QuickButton");RunAction("MenuFull");Check(fullscreen,"menu full screen");KeyDown(Key.Escape);
            testClipboard=null;Click("QuickButton");RunAction("CopyImage");
            await Until(()=>testClipboard!=null,"clipboard image");
            var pixels=testClipboard.GetImage();
            Check(pixels!=null&&pixels.PixelWidth==picture.Height&&pixels.PixelHeight==picture.Width,"copy original pixels after rotation, not viewport");
            var png=testClipboard.GetData("PNG") as MemoryStream;
            Check(png!=null&&png.Length>100&&png.Position==0,"PNG clipboard fallback");
            AssertNativeFormat(DataFormats.Bitmap,Ole.TYMED.TYMED_GDI);
            AssertNativeFormat("PNG",Ole.TYMED.TYMED_HGLOBAL);
            testClipboard=null;
            Click("QuickButton");RunAction("CopyImage");
            Click("QuickButton");RunAction("CopyPath");await Task.Delay(350);
            Check(testClipboard.GetText()==first,"newest copy supersedes pending bitmap");
            Click("Compare");await Until(()=>AllLoaded(Math.Min(4,samples.Length)),"context comparison");
            ContextClick(panes[0].Canvas);Check(menuTarget==first&&index==0,"right click picks the clicked comparison image");
            RunAction("CopyFile");Check(testClipboard.GetFileDropList()[0]==first,"comparison copy targets selected file");
            ContextClick(panes[1].Canvas);RunAction("MenuHeart");
            Check(marks.Get(samples[1]).Favorite&&panes[1].Label.Text.Contains("♥"),"favorite from comparison");
            ContextClick(panes[0].Canvas);RunAction("Rate5");Check(marks.Get(first).Stars==5,"star menu sets rating");
            ContextClick(panes[0].Canvas);RunAction("Keep");Check(marks.Get(first).Flag==1,"preserve mark");
            ContextClick(panes[2].Canvas);RunAction("Reject");
            Check(marks.Get(samples[2]).Flag==-1&&File.Exists(samples[2]),"reject does not delete");
            KeyDown(Key.U);Check(marks.Get(samples[2]).Flag==0,"unmark hotkey");
            KeyDown(Key.X);KeyDown(Key.H);
            Check(marks.Get(samples[2]).Flag==-1&&marks.Get(samples[2]).Favorite,"keyboard reject and favorite");
            ActivatePane(panes[0]);Click("MarkButton");
            Check(marks.Get(first).Favorite,"favorite toolbar target");
            Click("Compare");await Until(()=>!Comparing&&current==first&&pending==null,"single after context");
            win.Width=690;win.Height=440;await Task.Delay(180);
            ShowContext(first,new Point(687,432));await Task.Delay(75);
            Snapshot("menu-small");
            var box=Get<Border>("QuickBox");
            Check(Canvas.GetLeft(box)>=0&&Canvas.GetTop(box)>=0&&Canvas.GetTop(box)+box.ActualHeight<=win.ActualHeight,"menu fits minimum window");
            PressOn(Get<Canvas>("QuickLayer"));Check(!quickOpen,"outside click dismisses context");
            win.Width=1200;win.Height=790;await Task.Delay(200);
        }
        private async Task CheckGalleryFlow(string library){
            var samples=DemoFiles();
            marks=new PhotoMarks(library);
            Check(marks.Favorites().Count==3&&marks.Get(samples[0]).Stars==5,"marks persist across library reload");
            KeyDown(Key.G);
            await Until(()=>GalleryReady(samples.Length),"open gallery");
            await Task.Delay(340);
            Check(!Get<Grid>("Footer").IsVisible&&Get<Grid>("GalleryHost").IsVisible,"gallery occupies stage");
            Snapshot("gallery");
            var tile=galleryCards[samples[0]];
            ContextClick(tile.Root);
            Check(menuTarget==samples[0],"gallery right click");
            RunAction("CopyName");Check(testClipboard.GetText()==Path.GetFileName(samples[0]),"copy from gallery");
            Click("FilterHeart");Check(galleryFiles.Count==3,"local favorite filter");
            Click("FilterKeep");Check(galleryFiles.SequenceEqual(new[]{samples[0]}),"pick filter");
            Click("FilterReject");Check(galleryFiles.SequenceEqual(new[]{samples[2]}),"reject filter");
            Click("FilterNeutral");Check(galleryFiles.Count==samples.Length-2,"unmarked filter");
            Click("FilterAll");Click("StarsFilter");RunAction("Minimum4");
            Check(galleryFiles.Count==1&&galleryFiles[0]==samples[0],"minimum star filter");
            SearchBox.Text="no such photo";await Until(()=>galleryFiles.Count==0,"empty search");
            Check(Get<StackPanel>("GalleryEmpty").IsVisible,"empty-state recovery action");
            Click("ClearFilters");
            SearchBox.Text="IMG 29";await Until(()=>galleryFiles.Count==1,"filename query");
            Check(galleryFiles[0]==samples[0],"filename search case independent");
            Click("ClearFilters");Click("AllFavorites");
            await Until(()=>GalleryReady(3),"all favorites");
            Check(galleryFiles.Contains(samples[2]),"favorites scope");
            Click("GroupPhotos");await Until(()=>GalleryReady(samples.Length),"all images");
            await Task.Delay(150);
            InvokeChild(galleryCards[samples[1]].Pick);InvokeChild(galleryCards[samples[0]].Pick);
            Check(picks.SequenceEqual(new[]{samples[1],samples[0]})&&Get<Button>("ComparePicks").IsEnabled,"gallery ordered picks");
            Click("CopyPicks");Check(testClipboard.GetFileDropList().Cast<string>().SequenceEqual(picks),"copy picked file list");
            await Task.Delay(220);Snapshot("picks");
            Click("ComparePicks");
            await Until(()=>AllLoaded(2),"compare gallery selection");
            Check(!inGallery&&panes[0].File==samples[1]&&panes[1].File==samples[0],"compare in chosen order");
            KeyDown(Key.Escape);await Until(()=>GalleryReady(samples.Length),"return to gallery");
            Check(inGallery&&picks.Count==2,"preserve selection on return");
            Click("ClearPicks");Check(picks.Count==0,"clear selection");
            Click("FilterHeart");await Until(()=>GalleryReady(3),"favorites to single");
            ViewFile(samples[0]);await Until(()=>current==samples[0]&&!Comparing&&picture!=null,"filtered single");
            Check(paths.Count==3&&paths.All(p=>marks.Get(p).Favorite),"filtered results bound page navigation");
            KeyDown(Key.Right);await Until(()=>current==samples[1]&&pending==null,"next filtered appearance");
            KeyDown(Key.Escape);await Until(()=>GalleryReady(3),"return to filtered grid");
            Click("FilterAll");await Until(()=>GalleryReady(samples.Length),"return to full set");
            Check(galleryFiles.Count==samples.Length,"reset restores original folder scope");
            Click("Gallery");Check(!inGallery,"gallery toggle");
        }
        private async Task StressGallery(){
            var root=Path.Combine(Path.GetDirectoryName(logFile),"图库 选片 "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var files=new List<string>();
            try{
                for(int i=0;i<320;i++){
                    string file=Path.Combine(root,"筛选 "+(i+1).ToString("D3")+".png");
                    files.Add(file);
                    if(i>=8){File.Copy(files[i%8],file);continue;}
                    int w=220,h=new[]{312,162,113,260,146,218,286,127}[i];
                    var colors=new byte[w*h*4];
                    for(int k=0;k<w*h;k++){
                        int x=k%w,y=k/w;
                        colors[4*k]=(byte)(x*110/w+i*12+50);
                        colors[4*k+1]=(byte)(y*120/h+i*13+20);
                        colors[4*k+2]=(byte)(x*100/w+i*14+12);
                        colors[4*k+3]=(byte)(x==0?0:(x<30?127:255));
                    }
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,colors,w*4)));
                    using(var data=File.Create(file))png.Save(data);
                }
                Open(new[]{root});await Until(()=>current==files[0]&&paths.Count==files.Count,"load generated image folder");
                KeyDown(Key.G);
                await Until(()=>GalleryReady(files.Count)&&Scroller.ScrollableHeight>0,"virtualized gallery initial viewport");
                await Task.Delay(350);
                Check(galleryCards.Count<50&&galleryLayout.Slots.Count==files.Count,"320 images use only viewport controls");
                Check(galleryLayout.Slots.Take(8).Select(r=>r.Height).Distinct().Count()>=6,"masonry with wide, tall and square files");
                Snapshot("mixed-gallery");
                var card=galleryCards[files[0]];
                Point location=card.Root.TranslatePoint(new Point(card.Root.ActualWidth*.5,card.Root.ActualHeight*.5),win);
                var source=win.InputHitTest(location) as Visual;
                Check(HitFile(source)==files[0],"real gallery image hit testing");
                ContextClick((UIElement)source);RunAction("CopyImage");
                await Until(()=>testClipboard!=null&&testClipboard.GetDataPresent("PNG"),"transparent clipboard image");
                var bytes=(MemoryStream)testClipboard.GetData("PNG");
                var decoder=new PngBitmapDecoder(bytes,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                var converted=new FormatConvertedBitmap(decoder.Frames[0],PixelFormats.Bgra32,null,0);
                var data2=new byte[220*4];converted.CopyPixels(new Int32Rect(0,0,220,1),data2,220*4,0);
                Check(data2[3]==0&&data2[7]==127&&data2[150*4+3]==255,"PNG clipboard preserves alpha values");
                for(int i=1;i<8;i++){Scroller.ScrollToVerticalOffset(i*2700);await Task.Delay(35);}
                Scroller.ScrollToEnd();
                await Until(()=>galleryCards.ContainsKey(files.Last())&&galleryCards[files.Last()].Image.Source!=null,"fast scroll to end");
                Check(galleryCards.Count<50&&!galleryCards.ContainsKey(files[0]),"off-screen photos are released");
                string last=files.Last();
                FocusGalleryFile(last,false);KeyDown(Key.H);
                Check(marks.Get(last).Favorite,"mark photo near end of gallery");
                double old=Scroller.VerticalOffset;
                ViewFile(last);
                await Until(()=>!inGallery&&current==last&&picture!=null,"single from last row");
                KeyDown(Key.Escape);
                await Until(()=>inGallery&&galleryCards.ContainsKey(last)&&Scroller.VerticalOffset>old-1000,"restore scroll after single");
                Check(Scroller.VerticalOffset>1000,"return preserves scroll position");
                Click("AllFavorites");
                await Until(()=>GalleryReady(4),"mixed folder favorites");
                Check(galleryFiles.Any(p=>p.StartsWith(root))&&galleryFiles.Any(p=>!p.StartsWith(root)),"cross-directory favorites");
                ContextClick(galleryCards[last].Root);RunAction("MenuHeart");
                Check(galleryFiles.Count==3&&File.Exists(last),"unfavorite updates filtered view without touching file");
                Click("GroupPhotos");
                await Until(()=>GalleryReady(files.Count),"reset scope");
                if(galleryCards.ContainsKey(files[0]))FocusGalleryFile(files[0],false);
                SearchBox.Text="筛选 31";
                var expected=files.Where(p=>Path.GetFileName(p).Contains("31")).ToList();
                await Until(()=>GalleryReady(expected.Count),"search mixed folder");
                Check(expected.Count==13&&galleryFiles.SequenceEqual(expected),"multi-token Unicode file search");
                win.Width=690;win.Height=440;await Task.Delay(350);
                Snapshot("gallery-small");
                Check(Scroller.ActualHeight>=160&&SearchBox.IsVisible&&Get<Button>("ComparePicks").IsVisible,"compact gallery still usable");
                win.Width=1200;win.Height=790;
                Click("ClearFilters");await Until(()=>GalleryReady(files.Count),"restore for selection");
                for(int i=0;i<10;i++)PickFile(files[i]);
                Check(picks.Count==10&&!Get<Button>("ComparePicks").IsEnabled,"select more than nine, limit only comparison");
                Click("ClearPicks");
                Click("Folder");PasteTestPath(Path.GetDirectoryName(DemoFiles()[0]));PressEnter();
                await Until(()=>!PathOpen&&inGallery&&galleryFiles.Count>0&&galleryFiles.Count<files.Count&&
                    !galleryFiles[0].StartsWith(root)&&!galleryCards.Keys.Any(p=>p.StartsWith(root)),"open different folder in gallery");
                Check(picks.Count==0&&SearchBox.Text.Length==0,"switch folder refreshes gallery and clears picks");
                HideGallery();
                await Task.Delay(260);
            } finally {
                foreach(var file in files)File.Delete(file);
                Directory.Delete(root);
            }
        }
    }
}
