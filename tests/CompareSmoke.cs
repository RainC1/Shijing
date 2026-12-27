using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private void PasteTestPath(string path){
            var data=new DataObject();
            data.SetText(path,TextDataFormat.UnicodeText);
            var paste=new DataObjectPastingEventArgs(data,false,DataFormats.UnicodeText);
            PathBox.RaiseEvent(paste);
            Check(paste.CommandCancelled&&PathBox.Text==CleanLocation(path),"paste routed through WPF text box");
        }
        private void PressEnter(){
            PathBox.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(win),Environment.TickCount,Key.Enter){
                RoutedEvent=UIElement.PreviewKeyDownEvent
            });
        }
        private void CompareClick(Pane pane){
            pane.Canvas.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){
                RoutedEvent=UIElement.MouseDownEvent
            });
        }
        private void ChooseCount(int count){
            var b=(Button)Get<UniformGrid>("CompareCounts").Children[count-2];
            Check(b.IsEnabled,"count "+count+" available");
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        private bool AllLoaded(int count){
            return Comparing&&panes.Count==count&&panes.All(p=>p.Ready&&p.Frame.Zoom>0);
        }
        private async Task ExerciseComparisons(string[] samples){
            win.Width=1200;win.Height=790;
            await Task.Delay(180);
            string shellFolder=Path.GetDirectoryName(samples[0]);
            Check(String.Equals(FolderPicker.Browse(null,shellFolder),shellFolder,StringComparison.OrdinalIgnoreCase),
                "Windows folder picker accepts and returns current folder");
            Check(CleanLocation(@"%WINDIR%\Web")==Path.Combine(Environment.GetEnvironmentVariable("WINDIR"),"Web"),"environment prefix is expanded");
            foreach(string invalid in new[]{@"..\pictures",@"\\some-share\folder",@"https://example.invalid","."," "}) {
                try {CleanLocation(invalid);throw new Exception("accepted an invalid nonlocal path");}
                catch(IOException){}
            }
            Check(true,"local path validation");
            Click("Demo");
            await Until(()=>current==samples[0]&&picture!=null&&paths.Count==samples.Length,"demo for board");
            Click("Folder");
            Check(PathOpen&&PathBox.SelectedText==Path.GetDirectoryName(samples[0]),"address opens with current directory selected");
            PasteTestPath("   \""+Path.GetDirectoryName(samples[0])+"\"    ");
            await Task.Delay(150);Snapshot("path");
            Check(Get<Button>("BrowseFolder").IsEnabled,"browse available");
            string initial=current;
            KeyDown(Key.Right);KeyDown(Key.C);KeyDown(Key.F11);
            Check(current==initial&&!fullscreen&&!Comparing,"address editing does not trigger viewer shortcuts");
            PathBox.Text=Path.Combine(Path.GetDirectoryName(logFile),"不存在 "+Guid.NewGuid().ToString("N"));
            PressEnter();
            await Until(()=>Get<TextBlock>("FolderError").IsVisible,"invalid path error");
            Check(PathOpen&&current==initial&&picture!=null,"invalid location preserves image");
            KeyDown(Key.Escape);Check(!PathOpen&&current==initial,"escape cancels path input");
            Click("ChooseFolder");
            PasteTestPath("\""+Path.GetDirectoryName(samples[0])+"\\\"");
            PressEnter();
            await Until(()=>!PathOpen&&picture!=null&&paths.Count>1,"Explorer quoted directory");
            Check(paths.Contains(samples[0]),"typed path to directory opens siblings");
            Click("Folder");
            PasteTestPath("\""+samples[1]+"\"");
            Click("SubmitFolder");
            await Until(()=>!PathOpen&&picture!=null&&current==samples[1],"file path");
            Check(paths[index]==samples[1],"image path keeps requested selection");
            var directText=new DataObject();
            directText.SetText("\""+samples[0]+"\"",TextDataFormat.UnicodeText);
            PasteLocation(directText);
            await Until(()=>!PathOpen&&picture!=null&&current==samples[0],"direct paste path");
            Check(paths[index]==samples[0],"direct paste from main view");
            var copiedFile=new DataObject(DataFormats.FileDrop,new[]{samples[1]});
            PasteLocation(copiedFile);
            await Until(()=>!PathOpen&&picture!=null&&current==samples[1],"copied file");
            Check(paths[index]==samples[1],"pasted Explorer file");
            Click("Demo");
            await Until(()=>picture!=null&&paths.Count==samples.Length,"load full demo");
            var timer=Stopwatch.StartNew();
            Click("Compare");
            int initialCount=Math.Min(4,samples.Length);
            await Until(()=>AllLoaded(initialCount),"four-pane preview");
            Log("Initial comparison source assignment, ms: "+timer.ElapsedMilliseconds);
            Check(panes.Select(p=>p.File).SequenceEqual(samples.Take(initialCount))&&linked,"comparison starts with ordered neighbors");
            Check(!Get<Canvas>("Surface").IsVisible&&Get<Border>("CompareBar").IsVisible,"comparison controls and board");
            await Task.Delay(880);Snapshot("four");
            var first=panes[0];
            CompareClick(first);
            Check(activePane==first&&index==0,"tile click selects it");
            Click("Settings");PressOn(first.Canvas);Check(!prefs.IsVisible,"compare surface dismisses preferences");
            KeyDown(Key.Tab);
            Check(activePane==panes[1]&&current==samples[1],"Tab selects next frame");
            first.Canvas.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,120){RoutedEvent=UIElement.MouseWheelEvent});
            Check(activePane==first&&panes.All(p=>Math.Abs(p.Pose.Zoom-1.2)<.001),"linked wheel zoom selects hovered cell");
            Click("Fit");
            Click("Original");
            Check(panes.All(p=>Math.Abs(p.Frame.Zoom*Dpi-1)<.001),"all panes at physical 1:1");
            await Until(()=>panes.All(p=>p.Detail!=null||p.Preview.Bitmap.PixelWidth==p.Preview.Width||p.DetailFailed),"visible detail regions");
            Check(panes.All(p=>!p.DetailFailed),"detail decode");
            Check(panes.All(p=>p.Detail==null||p.Detail.PixelWidth==p.Region.Width&&p.Detail.PixelHeight==p.Region.Height),"native-pixel crop");
            PanComparison(new Vector(-135,45));
            Check(first.Pose.X>.5&&panes.All(p=>p.Pose.X==first.Pose.X&&p.Pose.Y==first.Pose.Y),"linked pan uses common relative position");
            await Task.Delay(700);
            Snapshot("detail");
            Click("Sync");
            Click("More");
            Check(!linked&&Math.Abs(first.Frame.Zoom*Dpi-1.25)<.001&&Math.Abs(panes[1].Frame.Zoom*Dpi-1)<.001,"individual zoom leaves other panes unchanged");
            double before=panes[1].Pose.X;
            PanComparison(new Vector(-125,0));
            Check(first.Pose.X!=before&&panes[1].Pose.X==before,"independent pan");
            KeyDown(Key.R);
            Check(first.Angle==90&&panes.Skip(1).All(p=>p.Angle==0),"only selected image rotates");
            KeyDown(Key.L);
            Check(linked&&panes.All(p=>p.Pose.X==first.Pose.X),"relink uses active pane");
            for(int i=0;i<3;i++)KeyDown(Key.R);
            KeyDown(Key.D0);
            Check(panes.All(p=>p.Pose.Zoom==1&&!p.Pose.Pixels),"linked fit resets");
            if(paths.Count>initialCount){
                var others=panes.Skip(1).ToArray();
                KeyDown(Key.Right);
                await Until(()=>AllLoaded(initialCount),"replace selected slot");
                Check(index==initialCount&&panes.Skip(1).SequenceEqual(others),"next skips occupied slots and retains references");
                KeyDown(Key.Left);await Until(()=>AllLoaded(initialCount),"restore previous slot");
                Check(index==0,"reverse replacement");
                await Task.Delay(225);
                var existing=strip.Children.Cast<Button>().First(b=>(string)b.Tag==samples[1]);
                existing.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(index==1&&panes.Select(p=>p.Item).Distinct().Count()==initialCount,"existing thumbnail selects without duplication");
                var replacement=strip.Children.Cast<Button>().First(b=>(string)b.Tag==samples[initialCount]);
                replacement.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(()=>AllLoaded(initialCount),"thumbnail replacement");
                Check(activePane.Item==initialCount&&panes[0].Item==0,"new thumbnail replaces active slot only");
            }
            int maximum=Math.Min(9,samples.Length);
            for(int count=2;count<=maximum;count++){
                ChooseCount(count);
                await Until(()=>AllLoaded(count),"layout "+count);
                Check(panes.Select(p=>p.Item).Distinct().Count()==count&&panes.All(p=>p.Canvas.ActualWidth>0&&p.Canvas.ActualHeight>0),"layout "+count+" unique and nonempty");
            }
            await Task.Delay(800);Snapshot("nine");
            KeyDown(Key.F11);await Task.Delay(160);
            Check(fullscreen&&Comparing&&!Get<Border>("CompareBar").IsVisible,"full-screen comparison");
            KeyDown(Key.Escape);await Task.Delay(185);
            Check(!fullscreen&&Comparing&&Get<Border>("CompareBar").IsVisible,"escape returns from full screen");
            if(maximum==9){
                KeyDown(Key.D1);
                await Until(()=>panes.All(p=>p.Detail!=null||p.Preview.Bitmap.PixelWidth==p.Preview.Width||p.DetailFailed),"nine regions");
                Check(panes.All(p=>!p.DetailFailed),"nine simultaneous original-size images");
                Log("Private MiB at nine 1:1 panes: "+Process.GetCurrentProcess().PrivateMemorySize64/1048576);
                KeyDown(Key.D0);
            }
            win.Width=690;win.Height=440;
            await Task.Delay(420);Snapshot("compare-small");
            Check(panes.All(p=>p.Canvas.ActualHeight>30),"smallest window comparison");
            int saved=index;
            int oldStart=stripStart;
            if(paths.Count>ThumbCapacity){
                BrowseThumbnails(oldStart==0?-120:120);
                Check(stripStart!=oldStart&&index==saved&&panes.Count==maximum,"filmstrip scroll leaves comparison intact");
            }
            Click("Folder");await Task.Delay(70);Snapshot("path-small");KeyDown(Key.Escape);
            Check(!PathOpen&&Comparing,"close path overlay preserves board");
            win.Width=1200;win.Height=790;
            KeyDown(Key.D2);
            await Until(()=>AllLoaded(2),"keyboard choose 2");
            await Task.Delay(250);Snapshot("two");
            var target=current;
            KeyDown(Key.Escape);await Until(()=>!Comparing&&picture!=null&&pending==null,"back to single");
            Check(current==target&&Get<Canvas>("Surface").IsVisible,"return to active image");
            KeyDown(Key.C);await Until(()=>AllLoaded(2),"remember previous board");
            Check(current==target,"reopen previous comparison");
            var remaining=panes[0];
            panes[1].Remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(()=>!Comparing&&picture!=null,"remove from two");
            Check(current==remaining.File,"remove from pair keeps the remaining picture");
            int other=(index+2)%paths.Count;
            ToggleCompareItem(other);
            await Until(()=>AllLoaded(2),"custom pair");
            Check(panes[0].Item==remaining.Item&&activePane.Item==other,"custom nonadjacent pair");
            ToggleCompareItem((index+1)%paths.Count);
            await Until(()=>AllLoaded(3),"add a custom third pane");
            int removing=panes[0].Item;
            ToggleCompareItem(removing);
            Check(panes.Count==2&&panes.All(p=>p.Item!=removing),"remove specific image from comparison");
            for(int i=0;i<42;i++)Move(i<25?1:-1);
            await Until(()=>AllLoaded(2),"rapid compare navigation");
            await Task.Delay(260);
            Check(current==paths[index]&&panes.All(p=>p.File==paths[p.Item]&&p.Preview.Width>0),"fast replacement resolves to latest files");
            KeyDown(Key.F5);
            await Until(()=>AllLoaded(2),"refresh visible images");
            Check(panes.All(p=>!p.Failed),"refresh after navigation");
            await CheckCompareDrops(samples);
            await CheckLocationFixtures(samples);
            await CheckMixedImages(samples[0]);
        }
        private async Task CheckMixedImages(string sample){
            string temp=Path.Combine(Path.GetDirectoryName(logFile),"mixed-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            string tall=Path.Combine(temp,"portrait.png"),tiny=Path.Combine(temp,"small.png");
            try {
                foreach(var file in new[]{tall,tiny}){
                    int w=file==tall?1100:87,h=file==tall?3100:32;
                    var pixels=new byte[w*h*4];
                    for(int n=0;n<w*h;n++) {
                        pixels[n*4]=(byte)(n%w%256);
                        pixels[n*4+1]=(byte)(n/w%256);
                        pixels[n*4+2]=130;
                        pixels[n*4+3]=(byte)((n%w/30)%2==0?200:255);
                    }
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4)));
                    using(var output=File.Create(file))png.Save(output);
                }
                Open(new[]{sample,tall,tiny},true);
                await Until(()=>AllLoaded(3),"portrait, landscape and tiny images");
                Check(panes[1].Frame.W<panes[1].Frame.H&&Math.Abs(panes[2].Frame.Zoom*Dpi-1)<.001,"different aspect ratios fit correctly");
                CompareClick(panes[1]);Click("Original");
                await Until(()=>panes[1].Detail!=null,"large portrait detail");
                Click("More");
                Check(panes.All(p=>Math.Abs(p.Frame.Zoom*Dpi-1.25)<.001),"pixel zoom on mixed image resolutions");
                KeyDown(Key.R);PanComparison(new Vector(200,-80));
                await Task.Delay(520);
                Check(panes[1].Frame.W>panes[1].Frame.H&&panes[1].Detail!=null&&
                    CompareFrame.Contains(panes[1].Region,panes[1].Frame.VisibleRegion(1100,3100,0)),"rotated transparent PNG has correctly positioned detail");
                Open(new[]{sample});
                await Until(()=>!Comparing&&picture!=null,"finish mixed test");
            } finally {File.Delete(tall);File.Delete(tiny);Directory.Delete(temp);}
        }
        private async Task CheckCompareDrops(string[] samples){
            string folder=Path.Combine(Path.GetDirectoryName(logFile),"drop "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string external=Path.Combine(folder,"照片对比测试 "+new String('景',80)+" 01.jpg");
            try {
                File.Copy(samples[1],external);
                int oldCount=paths.Count;
                var left=panes[0];
                var right=panes[1];
                var data=new[]{external};
                ShowDragCue(data,left.Canvas);
                Check(left.DropCue.Visibility==Visibility.Visible&&right.DropCue.Visibility==Visibility.Collapsed&&
                    DropPane(data,left.Canvas)==left,"external image drop targets only one pane");
                ClearDragCue();
                ReplaceDropped(left,external);
                await Until(()=>AllLoaded(2)&&current==external,"external replacement");
                Check(panes[1]==right&&panes[0].File==external&&paths.Count==oldCount+1,"cross-folder replacement");
                win.Width=710;win.Height=500;
                await Task.Delay(230);
                Snapshot("long-name");
                Check(Math.Abs(panes[0].Canvas.ActualWidth-panes[1].Canvas.ActualWidth)<2&&
                    panes[0].Caption.ActualWidth<panes[0].Canvas.ActualWidth,"long caption cannot expand photo canvas");
                ReplaceDropped(right,external);
                await Task.Delay(160);
                Check(paths.Count==oldCount+1&&panes[1]==right&&current==external,"same image not inserted twice");
                win.Width=1200;win.Height=790;
                Click("Demo");
                await Until(()=>!Comparing&&picture!=null&&current==samples[0],"restore normal demo");
                KeyDown(Key.C);
                await Until(()=>AllLoaded(Math.Min(4,samples.Length)),"compare after file drop");
            } finally {File.Delete(external);Directory.Delete(folder);}
        }
        private async Task CheckLocationFixtures(string[] samples){
            string temp=Path.Combine(Path.GetDirectoryName(logFile),"临时 图片 "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            string a=Path.Combine(temp,"相册 02.jpg"),bad=Path.Combine(temp,"相册 10.png"),b=Path.Combine(temp,"相册 20.jpg");
            try{
                Click("Folder");PasteTestPath("\""+temp+"\"");PressEnter();
                await Until(()=>Get<TextBlock>("FolderError").IsVisible,"empty address");
                Check(PathOpen&&Comparing,"empty folder preserves comparison");
                File.Copy(samples[0],a);File.Copy(samples[1],b);
                File.WriteAllText(bad,"invalid data");
                PressEnter();
                await Until(()=>!PathOpen&&!Comparing&&current==a&&picture!=null,"Unicode folder with spaces");
                Check(paths.SequenceEqual(new[]{a,bad,b}),"pasted path with Chinese characters and spaces opens naturally sorted files");
                KeyDown(Key.C);
                await Until(()=>panes.Count==3&&panes.All(p=>p.Failed||p.Ready),"one invalid slot");
                Check(panes[1].Failed&&panes[0].Ready&&panes[2].Ready,"bad slot isolated");
                CompareClick(panes[1]);
                Check(!Get<StackPanel>("Controls").IsEnabled,"failed slot has no image controls");
                panes[1].Remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(()=>AllLoaded(2),"remove broken pane");
                Check(File.Exists(bad)&&panes.All(p=>!p.Failed),"remove never deletes the source");
                Click("Folder");PasteTestPath("\""+temp+"\"");PressEnter();CloseLocation();
                await Task.Delay(150);
                Check(Comparing&&!PathOpen,"cancelled path lookup cannot replace board");
                Open(new[]{b,a},true);
                await Until(()=>AllLoaded(2)&&current==a&&paths.Count==2,"direct two file comparison");
                Check(panes[0].File==b&&panes[1].File==a&&!Get<Button>("Forward").IsEnabled,"explicit selection order and no duplicates");
                Open(samples,true);
                await Until(()=>AllLoaded(Math.Min(9,samples.Length))&&paths.Count==samples.Length,"large explicit comparison");
                Click("Original");
                Open(new[]{samples[0]});
                await Until(()=>!Comparing&&picture!=null&&current==samples[0],"open while comparing");
                await Task.Delay(300);
                Check(!Comparing&&panes.Count==0&&photo.Source==picture.Bitmap&&current==samples[0],"stale detail work cannot overwrite single viewer");
            } finally {
                File.Delete(a);File.Delete(b);File.Delete(bad);Directory.Delete(temp);
            }
        }
    }
}
