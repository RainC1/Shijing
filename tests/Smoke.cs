using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;

namespace Shijing {
    static class Smoke {
        internal static void Run(Application app, Viewer viewer, Window window, string[] args) {
            window.ShowInTaskbar=false;window.ShowActivated=false;window.Opacity=0;
            window.Loaded+=async delegate{
                try{
                    if(args.Length<2)await viewer.Exercise(args[0]);
                    else File.WriteAllText(args[0],"");
                    if(args.Length<2||args[1]=="gallery")await viewer.ExerciseGallery(args[0]);
                    if(args.Length<2||args[1]=="search")await viewer.ExerciseSearch(args[0]);
                    if(args.Length<2||args[1]=="content")await viewer.ExerciseContent(args[0]);
                    if(args.Length<2||args[1]=="smart")await viewer.ExerciseSmart(args[0]);
                    if(args.Length<2||args[1]=="reader")await viewer.ExerciseReader(args[0]);
                    if(args.Length<2||args[1]=="places")await viewer.ExercisePlaces(args[0]);
                    if(args.Length<2||args[1]=="library")await viewer.ExerciseLibrary(args[0]);
                    if(args.Length<2||args[1]=="groups")await viewer.ExerciseGroups(args[0]);
                    if(args.Length<2||args[1]=="sync")await viewer.ExerciseSync(args[0]);
                    if(args.Length<2||args[1]=="feel")await viewer.ExerciseFeel(args[0]);
                    if(args.Length<2||args[1]=="words")await viewer.ExerciseWords(args[0]);
                    File.AppendAllText(args[0],"OK"+Environment.NewLine);
                    app.Shutdown(0);
                }catch(Exception ex){
                    File.AppendAllText(args[0],ex.ToString());
                    app.Shutdown(2);
                }finally{
                    try{if(File.Exists(viewer.PreviewTestDatabase))File.Delete(viewer.PreviewTestDatabase);}catch(IOException){}
                }
            };
        }
    }
    internal sealed partial class Viewer {
        private string logFile;
        internal string PreviewTestDatabase{get{return previewStore.Database;}}
        private void Log(string msg){File.AppendAllText(logFile,msg+Environment.NewLine);}
        private void Check(bool ok,string msg){if(!ok)throw new Exception("FAIL "+msg);Log("PASS "+msg);}
        private void Click(string name){Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        private void PressOn(UIElement target){
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left){
                RoutedEvent=UIElement.PreviewMouseDownEvent
            });
        }
        private void KeyDown(Key key){
            win.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(win),Environment.TickCount,key){
                RoutedEvent=UIElement.PreviewKeyDownEvent
            });
        }
        private async Task Until(Func<bool> condition,string desc) {
            var sw=Stopwatch.StartNew();
            while(!condition()){
                if(sw.ElapsedMilliseconds>8000)throw new Exception("Timeout: "+desc+" / "+Get<TextBlock>("ErrorText").Text);
                await Task.Delay(15);
            }
        }
        private void Snapshot(string file){
            var root=Get<Border>("Frame");
            root.UpdateLayout();
            var bmp=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(Path.Combine(Path.GetDirectoryName(logFile),file+".png")))png.Save(stream);
        }
        internal async Task Exercise(string path) {
            logFile=path;File.WriteAllText(path,"");
            await Task.Delay(180);
            Snapshot("welcome");
            string[] samples=DemoFiles();
            Check(samples.Length>=3,"Windows sample pictures available");
            var timer=Stopwatch.StartNew();
            Open(samples);
            await Until(()=>picture!=null&&paths.Count==samples.Length,"sample loaded");
            Log("First WPF picture source assigned in running window, ms: "+timer.ElapsedMilliseconds);
            Check(current==samples[0]&&index==0,"first path loaded");
            Check(picture.Bitmap.IsFrozen,"decoded frame frozen");
            await Until(()=>strip.Children.Count>=3,"thumbnails");
            await Task.Delay(850);
            Snapshot("viewer");
            Click("Settings");await Task.Delay(80);Snapshot("settings");
            Check(prefs.Visibility==Visibility.Visible,"settings open");
            PressOn(Get<RadioButton>("DoubleSize"));
            Check(prefs.IsVisible,"click inside keeps settings open");
            PressOn(Get<Canvas>("Surface"));
            Check(!prefs.IsVisible,"click picture dismisses settings");
            Click("Settings");Click("Done");Check(!prefs.IsVisible,"settings close button");
            Click("Settings");KeyDown(Key.Escape);Check(!prefs.IsVisible,"escape dismisses settings");
            double fitBefore=scale;
            stage.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,120){RoutedEvent=UIElement.MouseWheelEvent});
            Check(!fitted && Math.Abs(scale/fitBefore-1.2)<.001,"wheel zoom");
            Click("Original");
            await Until(()=>picture.Width==picture.Bitmap.PixelWidth,"full resolution");
            Check(Math.Abs(scale*Dpi-1)<.001,"100 percent zoom swaps in full detail");
            Click("More");Check(scale*Dpi>1.1,"increase zoom");
            Click("Fit");Check(fitted,"fit");
            Click("Rotate");Check(angle==90,"rotate");
            Click("Next");await Until(()=>pending==null,"next image");
            Check(current==samples[1]&&angle==0,"navigation resets view");
            for(int i=0;i<32;i++) Move(i<20?1:-1);
            await Until(()=>pending==null,"navigation settle");
            await Task.Delay(350);
            Check(current==samples[9%samples.Length]&&current==paths[index]&&Get<TextBlock>("NameBar").Text==Path.GetFileName(current),"rapid forward/reverse settles on last request");
            Click("Full");await Task.Delay(150);
            Check(fullscreen&&!Get<Grid>("Header").IsVisible,"full screen");
            double initial=stage.ActualHeight;
            atBottom=true;UpdateChrome();stage.UpdateLayout();
            Check(Math.Abs(stage.ActualHeight-initial)<1,"full screen controls do not move picture");
            KeyDown(Key.Escape);await Task.Delay(200);
            Check(!fullscreen&&Get<Grid>("Header").IsVisible,"restore window");
            win.Width=705;win.Height=470;await Task.Delay(320);Snapshot("small");
            Click("Settings");await Task.Delay(80);Snapshot("small-settings");ClosePrefs();
            string bad=Path.Combine(Path.GetDirectoryName(path),"fixture-invalid-"+Guid.NewGuid().ToString("N")+".jpeg");
            try {
                File.WriteAllText(bad,"not an image");
                Open(new[]{bad,samples[0]});
                await Until(()=>paths.Count==2&&Get<StackPanel>("Failure").IsVisible,"invalid format");
                Check(picture==null,"invalid image clears previous pixels");
                Move(1);await Until(()=>picture!=null,"recover");
                Check(current==samples[0],"skip invalid files");
            } finally {File.Delete(bad);}
            Open(new[]{samples[1]});
            await Until(()=>paths.Count>1&&picture!=null&&current==samples[1],"sibling enumeration");
            Check(paths[index]==samples[1],"single photo starts at requested path");
            using(File.Open(samples[1],FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete)){}
            string temp=Path.Combine(Path.GetDirectoryName(path),"空 目录-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try{
                KeyDown(Key.F11);
                Open(new[]{temp});
                await Until(()=>Get<StackPanel>("Failure").IsVisible,"empty folder");
                Check(!fullscreen&&index==-1&&Get<Grid>("Header").IsVisible,"opening empty folder leaves full screen");
                string sample=Path.Combine(temp,"长图 0001.gif");
                try{
                    var encoder=new GifBitmapEncoder();
                    var pixels=new byte[3600*240*3];
                    encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(3600,240,96,96,PixelFormats.Rgb24,null,pixels,3600*3)));
                    using(var output=File.Create(sample)) encoder.Save(output);
                    Open(new[]{temp});
                    await Until(()=>picture!=null&&current==sample,"folder with wide GIF");
                    KeyDown(Key.D1);
                    await Until(()=>picture.Bitmap.PixelWidth==3600,"static GIF detail");
                    Check(picture.Width==3600,"full-resolution static GIF with unicode and spaces");
                } finally {File.Delete(sample);}
            } finally {Directory.Delete(temp);}
            await ExerciseComparisons(samples);
            Log("Viewer and comparison tests passed");
        }
    }
}
