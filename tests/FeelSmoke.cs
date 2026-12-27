using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private void ReleaseKey(Key key){
            win.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(win),Environment.TickCount,key){
                RoutedEvent=UIElement.PreviewKeyUpEvent});
        }
        private void Wheel(UIElement surface,int delta){
            surface.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta){RoutedEvent=UIElement.MouseWheelEvent});
        }
        private static void MakeTransparentTest(string path){
            var v=new DrawingVisual();
            using(var dc=v.RenderOpen()){
                dc.DrawEllipse(Brush("#57244847"),null,new Point(330,345),220,16);
                dc.DrawRoundedRectangle(Brush("#165950"),null,new Rect(160,116,330,212),33,33);
                dc.DrawRoundedRectangle(Brush("#165950"),null,new Rect(237,82,139,71),18,18);
                dc.DrawRoundedRectangle(Brush("#82E5C0"),null,new Rect(175,126,300,23),10,10);
                dc.DrawRoundedRectangle(Brush("#FC967D"),null,new Rect(398,96,49,20),5,5);
                dc.DrawEllipse(Brush("#EDF7F1"),null,new Point(308,219),89,89);
                dc.DrawEllipse(Brush("#184541"),null,new Point(308,219),75,75);
                dc.DrawEllipse(Brush("#2B7975"),null,new Point(308,219),57,57);
                dc.DrawEllipse(Brush("#8DF7F1E7"),null,new Point(283,196),21,21);
                dc.DrawEllipse(Brush("#FFE9A8"),null,new Point(441,177),13,13);
                dc.DrawGeometry(Brush("#F6BC58"),null,Geometry.Parse("M495 60L505 88 533 98 505 108 495 136 485 108 457 98 485 88Z"));
                dc.DrawGeometry(Brush("#FFF2D1"),null,Geometry.Parse("M544 123L550 137 564 143 550 149 544 163 538 149 524 143 538 137Z"));
            }
            var bmp=new RenderTargetBitmap(650,415,96,96,PixelFormats.Pbgra32);
            bmp.Render(v);File.WriteAllBytes(path,ReaderFixtures.Png(bmp));
        }
        internal async Task ExerciseFeel(string path){
            logFile=path;
            var dir=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path),"qa10-"+Guid.NewGuid().ToString("N"))).FullName;
            var prior=options;var oldMarks=marks;
            try{
                ReturnHome();trackPlacesForTest=false;
                marks=new PhotoMarks(Path.Combine(dir,"qa.sqlite3"));
                options=new Preferences();options.Save();ApplyOptions();
                win.Width=1200;win.Height=790;cardWidth=260;
                await Task.Delay(156);
                string[] samples=DemoFiles();
                Click("Demo");await Until(()=>picture!=null&&paths.Count==samples.Length&&strip.Children.Count>1,"feel samples");
                await Task.Delay(350);
                RegistrationChecks(dir);
                await CheckViewControls(samples);
                await CheckGalleryPeek(samples);
                await CheckPreviewEdges(dir,samples);
                await CheckMatAndLens(dir,samples);
                await CheckLargeDetail(dir,samples);
            }finally{
                ClosePeek();StopLens();ClosePrefs();registration=null;if(win.Topmost)Click("StayOnTop");
                ReturnHome();marks=oldMarks;options=prior;options.Save();ApplyOptions();
                if(Path.GetDirectoryName(dir)==Path.GetFullPath(Path.GetDirectoryName(path))&&
                    Path.GetFileName(dir).StartsWith("qa10-",StringComparison.Ordinal)&&
                    (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0)Directory.Delete(dir,true);
            }
        }
        private async Task CheckViewControls(string[] samples){
            Check(!win.Topmost,"new viewer respects other windows by default");
            Click("StayOnTop");Check(win.Topmost&&Get<RotateTransform>("PinTilt").Angle==0,"pin toggles Topmost and active state");
            Click("Full");KeyDown(Key.Escape);await Task.Delay(120);
            Check(!fullscreen&&win.Topmost,"leaving fullscreen preserves pin");
            Click("QuickButton");RunAction("MenuTop");
            Check(!win.Topmost,"context menu unpins window");
            Click("Settings");Click("FeelTab");Get<RadioButton>("Step10").IsChecked=true;
            Get<RadioButton>("Power4").IsChecked=true;Get<RadioButton>("Mat1").IsChecked=true;
            var persisted=Preferences.Load();
            Check(persisted.WheelStep==10&&persisted.Alpha==1&&persisted.LensPower==4,"step, mat and lens preferences persist");
            Click("LibraryTab");Check(Get<StackPanel>("LibraryOptions").IsVisible&&!Get<StackPanel>("FeelOptions").IsVisible,
                "settings separate library from viewing controls");
            Click("FeelTab");PressOn(Get<Canvas>("Surface"));
            Check(!prefs.IsVisible,"click away still dismisses preferences");
            double before=scale;
            Wheel(stage,60);Wheel(stage,60);
            Check(Math.Abs(scale/before-1.1)<.0001&&zooming,"high resolution zoom deltas compose at selected step");
            await Until(()=>!zooming,"resampling after zoom");
            Check(RenderOptions.GetBitmapScalingMode(photo)==BitmapScalingMode.HighQuality,"high quality rendering restored when wheel stops");
            Click("Original");
            await Until(()=>originalRequested,"normal photo at original size");
            var anchor=new Point(355,283);var a=singleTransform;a.Invert();var pixel=a.Transform(anchor);
            Zoom(scale*1.25,anchor);var after=singleTransform.Transform(pixel);
            Check((after-anchor).Length<1.5,"zoom keeps source pixel at cursor");
            var detents=new WheelSteps();
            Check(detents.Add(30,0)==0&&detents.Add(30,34)==0&&detents.Add(60,60)==1&&detents.Add(-60,120)==0&&
                detents.Add(-60,600)==0&&detents.Add(60,605)==0&&detents.Add(60,630)==1,
                "precision wheel accumulates a notch and resets on reversal or pause");
            options.Browse=true;ApplyOptions();Wheel(stage,-30);Wheel(stage,-60);
            Check(index==0,"fractional travel cannot accidentally turn pages");
            Wheel(stage,-30);await AwaitPicture(samples[1]);
            Check(index==1,"one complete notch advances exactly once");
            Click("Settings");Click("Defaults");Click("Done");
            Check(!options.Browse&&options.WheelStep==20&&options.LensPower==2&&options.Alpha==0,"restore default viewing controls");
            KeyDown(Key.Home);await AwaitPicture(samples[0]);await Task.Delay(240);
            Click("Lens");PointLens(null,new Point(375,248));
            Check(lensOn&&lensFile==current&&Get<Canvas>("LensLayer").IsVisible,"lens button shows sample");
            await Until(()=>lensPixels!=null||picture.Bitmap.PixelWidth==picture.Width,"native lens crop");
            var m=lensFrame.Transform;
            var matrix=singleTransform;matrix.Invert();
            Check((m.Transform(matrix.Transform(lensPoint))-new Point(102,102)).Length<.1,"lens centres on same native coordinates");
            Show("Tip",false);Snapshot("lens");
            stage.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,120){RoutedEvent=UIElement.PreviewMouseWheelEvent});
            Check(lensPower==4&&fitted,"lens wheel changes magnification without disturbing photo");
            KeyDown(Key.R);PointLens(null,Center);
            Check(angle==90&&Math.Abs(lensFrame.Transform.M12/scale-4)<.001,"lens follows manual rotation");
            KeyDown(Key.Escape);
            Check(!lensOn&&lensPixels==null&&!closed,"first Escape closes magnifier only");
            Click("QuickButton");RunAction("MenuLens");Check(lensOn,"menu activates magnifier");
            KeyDown(Key.M);Check(!lensOn,"M disables magnifier");
            var area=Get<Canvas>("Surface");
            area.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Middle){RoutedEvent=UIElement.MouseDownEvent});
            PointLens(null,Center);
            Check(lensHeld&&!lensOn&&lensFile==current,"middle press opens temporary magnifier");
            area.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Middle){RoutedEvent=UIElement.MouseUpEvent});
            Check(!lensHeld&&lensFile==null&&!area.IsMouseCaptured,"middle release closes lens and releases mouse");
            win.Width=690;win.Height=440;await Task.Delay(180);
            AssertInside("StayOnTop","Header");AssertInside("CloseApp","Header");
            AssertInside("Lens","Footer");AssertInside("Full","Footer");
            Check(Get<Button>("Lens").TranslatePoint(new Point(Get<Button>("Lens").ActualWidth,0),win).X<
                Get<Button>("MarkButton").TranslatePoint(new Point(0,0),win).X,"compact toolbar has no overlap");
            Snapshot("footer-compact");
            foreach(InterfaceFace face in Enum.GetValues(typeof(InterfaceFace))){
                options.Face=face;ApplyOptions();
                foreach(bool animation in new[]{false,true}){
                    Show("Pause",animation);SizeViewerControls();win.UpdateLayout();
                    var end=Get<Button>("Lens");
                    var mark=Get<Button>("MarkButton");
                    var menu=Get<Button>("QuickButton");
                    Check(end.TranslatePoint(new Point(end.ActualWidth,0),win).X<mark.TranslatePoint(new Point(0,0),win).X&&
                        menu.ActualWidth<=35&&Get<TextBlock>("Info").ActualWidth>90&&
                        Get<Button>("Full").TranslatePoint(new Point(Get<Button>("Full").ActualWidth,0),win).X<=win.ActualWidth,
                        "compact toolbar fits "+face+" with playback "+animation);
                }
            }
            Show("Pause",false);options.Face=InterfaceFace.Sans;ApplyOptions();SizeViewerControls();
            Click("Settings");Click("SystemTab");win.UpdateLayout();
            AssertInside("SystemTab","Prefs");AssertInside("RegisterViewer","Prefs");Click("Done");
            foreach(int size in new[]{690,745,785,800,825,890,960,1080,1121}){
                win.Width=size;await Task.Delay(50);win.UpdateLayout();
                var toggle=Get<Button>("AlphaButton").IsVisible?Get<Button>("AlphaButton"):Get<Button>("Lens");
                var info=Get<TextBlock>("NameBar");
                Check(toggle.TranslatePoint(new Point(toggle.ActualWidth,0),win).X<
                    Get<Button>("MarkButton").TranslatePoint(new Point(0,0),win).X&&
                    Get<Button>("CloseApp").TranslatePoint(new Point(0,0),win).X<win.ActualWidth-32&&
                    info.ActualWidth>20,"toolbar and filename usable at "+size+" DIPs");
            }
            win.Width=1200;win.Height=790;await Task.Delay(180);
        }
        private async Task CheckGalleryPeek(string[] samples){
            KeyDown(Key.G);await Until(()=>GalleryReady(samples.Length),"gallery for preview");
            FocusGalleryFile(galleryFiles[2],true);string initial=galleryCursor;
            KeyDown(Key.Space);ReleaseKey(Key.Space);
            Check(picks.SequenceEqual(new[]{initial})&&!PeekOpen,"short Space preserves selection behavior");
            BeginPeekHold(unchecked(Environment.TickCount-400));ReleaseKey(Key.Space);
            Check(picks.Count==1&&!PeekOpen,"delayed dispatch cannot turn an intentional hold into a short tap");
            double offset=Scroller.VerticalOffset;string single=current;
            KeyDown(Key.Space);
            Check(!PeekOpen&&peekHoldFile==initial,"hold waits for intent");
            await Until(()=>PeekOpen&&PeekPhoto.Source!=null&&Get<TextBlock>("PeekSize").Text.Contains("×"),"hold large preview");
            Check(peekFile==initial&&inGallery&&peekMomentary,"holding previews keyboard target");
            Snapshot("peek");
            KeyDown(Key.Right);
            await Until(()=>peekFile==galleryFiles[3]&&Get<TextBlock>("PeekSize").Text.Contains("×"),"preview next");
            Wheel(Get<Grid>("PeekArea"),360);Check(peekZoom>1,"wheel zoom stays in quick preview");
            await Until(()=>peekPixels!=null,"quick preview zoom refines pixels");
            Check(PeekPhoto.Source==peekPixels&&peekRect.Width<peekPicture.Width,"quick zoom loads a bounded source region");
            KeyDown(Key.Left);KeyDown(Key.Right);KeyDown(Key.H);ReleaseKey(Key.Space);
            await Task.Delay(240);
            Check(inGallery&&!PeekOpen&&peekPicture==null&&PeekPhoto.Source==null&&current==single&&galleryCursor==initial&&
                picks.SequenceEqual(new[]{initial})&&!marks.Get(galleryFiles[3]).Favorite,"release restores grid, no leaked commands, writes or stale pixels");
            Check(Math.Abs(Scroller.VerticalOffset-offset)<1,"release preserves scroll position");
            KeyDown(Key.Space);KeyDown(Key.Right);
            Check(PeekOpen&&peekMomentary&&peekFile==galleryFiles[3],"arrow inside hold threshold steps preview, not selection");
            ReleaseKey(Key.Space);
            ContextClick(galleryCards[initial].Root);RunAction("MenuPeek");
            Check(PeekOpen&&!peekMomentary,"right-click opens sticky preview");KeyDown(Key.Escape);
            KeyDown(Key.Q);KeyDown(Key.End);
            await Until(()=>peekFile==galleryFiles.Last()&&PeekPhoto.Source!=null,"peek end");
            Check(!peekMomentary&&PeekOpen,"Q opens preview until dismissed");
            KeyDown(Key.Home);Click("PeekNext");string target=galleryFiles[1];
            Check(peekFile==target,"preview buttons follow visible order");
            KeyDown(Key.Enter);await AwaitPicture(target);
            Check(!inGallery&&fromGallery&&!PeekOpen,"Enter promotes current preview to full viewer");
            KeyDown(Key.Escape);await Until(()=>GalleryReady(samples.Length),"back from preview promotion");
            Check(picks.SequenceEqual(new[]{initial}),"opening and returning preserves picks");
            KeyDown(Key.Space);KeyDown(Key.Escape);ReleaseKey(Key.Space);await Task.Delay(200);
            Check(!PeekOpen&&inGallery&&picks.Count==1,"escape during hold threshold cancels without selecting");
            KeyDown(Key.Space);await Until(()=>PeekOpen,"held preview");KeyDown(Key.Escape);ReleaseKey(Key.Space);
            Check(!PeekOpen&&picks.Count==1&&inGallery,"escape during preview suppresses key-up selection");
            ClearPicked();Click("GalleryPeek");
            Check(PeekOpen&&!peekMomentary&&peekFile==galleryCursor,"eye button opens focused photo");
            Click("PeekClose");
            win.Width=690;win.Height=440;await Task.Delay(250);
            KeyDown(Key.Q);win.UpdateLayout();
            AssertInside("PeekBox","PeekLayer");AssertInside("PeekOpenFile","PeekBox");
            AssertInside("PeekHint","PeekBox");AssertInside("PeekNext","PeekBox");
            await Until(()=>peekReady,"small preview loaded");
            Snapshot("peek-small");Click("PeekClose");
            win.Width=1200;win.Height=790;ReturnHome();await Task.Delay(150);
        }
        private async Task CheckPreviewEdges(string dir,string[] samples){
            string broken=Path.Combine(dir,"插图 2.jpg");
            string moving=Path.Combine(dir,"插图 3.gif");
            string a=Path.Combine(dir,"插图 1.jpg");
            File.Copy(samples[0],a);File.WriteAllText(broken,"not a jpeg");
            var gifFile=new GifBitmapEncoder();
            for(int i=0;i<7;i++)gifFile.Frames.Add(BitmapFrame.Create(ReaderFixtures.Card(135,93,i)));
            using(var output=File.Create(moving))gifFile.Save(output);
            Open(new[]{a,broken,samples[3],moving});await AwaitPicture(a);
            KeyDown(Key.G);await Until(()=>GalleryReady(4),"preview filter input");
            SearchBox.Text="插图";await Until(()=>GalleryReady(3),"preview filtered range");
            FocusViewer();FocusGalleryFile(a,true);
            KeyDown(Key.Q);await Until(()=>peekReady,"quick preview in filtered list");
            Check(Get<TextBlock>("PeekCount").Text=="1 / 3","preview restricted to filtered result set");
            KeyDown(Key.Right);await Until(()=>Get<TextBlock>("PeekSize").Text=="无法预览","corrupt preview");
            Check(peekFile==broken&&PeekPhoto.Source==null,"bad preview shows no stale image");
            KeyDown(Key.Right);await Until(()=>peekAnimation!=null&&peekAnimation.IsAnimated,"GIF in quick preview");
            var animation=peekAnimation;
            Check(peekFile==moving&&PeekPhoto.Source!=null,"next after a broken image plays GIF");
            KeyDown(Key.Right);await Until(()=>peekFile==a&&peekReady,"wrap filtered set");
            Check(peekAnimation==null&&!animation.IsAnimated,"leaving GIF cancels its playback");
            KeyDown(Key.End);KeyDown(Key.Home);KeyDown(Key.End);KeyDown(Key.Home);
            await Until(()=>peekFile==a&&peekReady,"rapid preview sequence");
            await Task.Delay(260);
            Check(ReferenceEquals(PeekPhoto.Source,peekPicture.Bitmap)&&peekAnimation==null&&
                Get<TextBlock>("PeekName").Text==Path.GetFileName(a),"rapid preview changes present only the last file");
            PressOn(Get<Grid>("PeekLayer"));
            Get<Grid>("PeekLayer").RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){
                RoutedEvent=UIElement.MouseDownEvent});
            Check(!PeekOpen&&SearchBox.Text=="插图"&&galleryFiles.Count==3,"click outside dismisses, keeping filters");
            KeyDown(Key.Space);await Until(()=>PeekOpen,"preview before closing gallery");
            ReturnHome();ReleaseKey(Key.Space);
            Check(AtHome&&!PeekOpen&&!peekHoldTimer.IsEnabled&&PeekPhoto.Source==null&&!peekRest.IsEnabled,
                "return home releases preview and stops queued detail work");
            await Task.Delay(95);
        }
        private async Task CheckMatAndLens(string dir,string[] samples){
            string png=Path.Combine(dir,"相机 · 透明素材.png");
            MakeTransparentTest(png);var raw=File.ReadAllBytes(png);
            Open(new[]{png,samples[0],samples[1]});await AwaitPicture(png);await Task.Delay(240);
            KeyDown(Key.A);Show("Tip",false);win.UpdateLayout();
            Border mat=Get<Border>("AlphaMat");
            Check(options.Alpha==1&&mat.IsVisible&&mat.Background is DrawingBrush&&Math.Abs(mat.Width-picture.Width*scale)<.01&&
                Math.Abs(mat.Height-picture.Height*scale)<.01&&Canvas.GetLeft(mat)>0,"checkerboard bounded by actual image");
            Snapshot("alpha");
            Click("Rotate");Check(angle==90&&Math.Abs(mat.Height-picture.Width*scale)<.01&&
                Math.Abs(mat.Width-picture.Height*scale)<.01,"underlay follows rotation and rotated fit scale");
            Click("AlphaButton");Check(options.Alpha==2&&mat.Background==Mats[2],"white transparency backing");
            Click("QuickButton");RunAction("MenuMat");Check(options.Alpha==3&&mat.Background==Mats[3],"black mat via menu");
            KeyDown(Key.A);Check(options.Alpha==0&&!mat.IsVisible,"follow canvas disables backing");
            KeyDown(Key.A);Click("Compare");await Until(()=>AllLoaded(3),"comparison alpha");
            Check(panes.All(p=>p.Mat.IsVisible&&p.Mat.Background==Mats[1]),"comparison shares alpha display");
            KeyDown(Key.M);PointLens(panes[0],panes[0].Centre);
            Check(lensOn&&lensFile==png&&Get<Border>("LensMat").Background==Mats[1],"lens samples comparison pane and its transparency");
            PointLens(panes[1],panes[1].Centre);
            Check(lensFile==panes[1].File&&activePane==panes[2],"lens follows pointer without selecting a pane");
            KeyDown(Key.Escape);Check(Comparing&&!lensOn,"comparison survives lens dismissal");
            Check(raw.SequenceEqual(File.ReadAllBytes(png)),"mat and lens do not alter source bytes");
            Check(Preferences.Load().Alpha==1,"keyboard mat choice persisted");
            ReturnHome();
        }
        private async Task CheckLargeDetail(string dir,string[] samples){
            string large=Path.Combine(dir,"超长图.png");ReaderFixtures.LongStrip(large,410,70000);
            var store=new DecodeStore(12);
            var reads=Enumerable.Range(0,8).Select(i=>Task.Run(()=>store.Get(large,1536))).ToArray();
            await Task.WhenAll(reads);
            Check(store.Rendered==1&&store.Hits+store.Shared==7&&reads.All(r=>Object.ReferenceEquals(r.Result,reads[0].Result)),
                "concurrent requests share one decoder and frozen result");
            var sw=Stopwatch.StartNew();
            Open(new[]{large,samples[0]});await AwaitPicture(large);
            Log("70000px preview in running viewer (ms) "+sw.ElapsedMilliseconds);
            Check(picture.Height==70000&&picture.Bitmap.PixelHeight<=previewEdge&&previewEdge==DisplayEdge(stage.ActualWidth,stage.ActualHeight,Dpi),
                "window-sized first preview avoids oversized decode");
            Click("Original");await Until(()=>singlePixels!=null,"single large viewport detail");
            Check(singlePixels.PixelWidth==singleRect.Width&&singlePixels.PixelHeight==singleRect.Height&&
                singleRect.Height<2500&&!originalRequested&&photo.Source==singlePixels,
                "100 percent uses native viewport pixels, never materializes 70k strip");
            Log("70000px strip crop "+singleRect.Width+" x "+singleRect.Height+" full image "+picture.Width+" x "+picture.Height);
            int old=singleRect.Y;dy-=7000;Position();
            Check(photo.Source==picture.Bitmap,"far pan immediately returns to preview");
            await Until(()=>singleRect.Y>old+6000&&photo.Source==singlePixels,"latest pan detail");
            Check(CompareFrame.Contains(singleRect,SingleFrame.VisibleRegion(picture.Width,picture.Height,0)),
                "detail covers current viewport after pan");
            Click("Rotate");await Until(()=>photo.Source==singlePixels,"detail rotation");
            Check(angle==90&&Math.Abs(photo.RenderTransform.Value.M12-scale)<.001,"regional detail follows rotation");
            Click("Fit");Click("Lens");PointLens(null,Center);
            await Until(()=>lensPixels!=null,"lens region for large strip");
            Check(lensRect.Height<picture.Height&&lensPixels.PixelHeight<650,"lens uses limited source region");
            KeyDown(Key.Escape);Click("Original");Click("Next");await AwaitPicture(samples[0]);await Task.Delay(260);
            Check(singlePixels==null&&lensFile==null&&photo.Source==picture.Bitmap&&cache.StoredBytes<=192L*1024*1024,
                "late large photo work cannot replace next photo and cache respects budget");
            Check(DisplayEdge(800,600,1)==1024&&DisplayEdge(1200,800,1)==1536&&DisplayEdge(1200,800,2)==3072&&
                DisplayEdge(9000,6000,2)==3840,"preview tiers consider device scaling and cap output");
            string desktop=Path.Combine(dir,"large-desktop.png");
            await Task.Run(()=>ReaderFixtures.LongStrip(desktop,4160,2500));
            var region=new Int32Rect(10,10,4096,2416);
            var big=await Task.Run(()=>ImageDecoder.LoadRegion(desktop,4160,2500,region,1,48));
            Check(big.PixelWidth==region.Width&&big.PixelHeight==region.Height,"native 4K viewport plus overscan fits single image budget");
            var tile=await Task.Run(()=>ImageDecoder.LoadRegion(desktop,4160,2500,region,1));
            Check(tile.PixelWidth<region.Width&&(long)tile.PixelWidth*tile.PixelHeight*4<24.02*1024*1024,
                "smaller default tile budget retained for reading and comparisons");
        }
    }
}
