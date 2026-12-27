using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shell;
using System.Windows.Interop;
using System.Windows.Input;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Shijing {
    internal sealed partial class Viewer {
        private bool fullscreen, atBottom, dragging, fitted=true;
        private double dx,dy,scale=1;
        private int angle;
        private Point last;
        private WindowState beforeState;
        private WindowChrome chrome;
        private double Dpi {
            get {
                var source=PresentationSource.FromVisual(stage);
                return source==null ? 1.0 : source.CompositionTarget.TransformToDevice.M11;
            }
        }
        private Point Center { get {return new Point(stage.ActualWidth/2,stage.ActualHeight/2);} }
        private double FitScale {
            get {
                if(picture==null)return 1;
                double w=angle%180==0?picture.Width:picture.Height;
                double h=angle%180==0?picture.Height:picture.Width;
                double pad=fullscreen?0:22;
                return Math.Min(1/Dpi,Math.Min(Math.Max(1,stage.ActualWidth-pad)/w,Math.Max(1,stage.ActualHeight-pad)/h));
            }
        }
        private static double Bound(double offset,double total,double visible){
            double max=Math.Max(0,(total-visible)/2);
            return Math.Max(-max,Math.Min(max,offset));
        }
        private void Position() {
            if(picture==null||stage.ActualHeight<1||stage.ActualWidth<1)return;
            if(fitted)scale=FitScale;
            int w=picture.Width,h=picture.Height;
            double vw=(angle%180==0?w:h)*scale,vh=(angle%180==0?h:w)*scale;
            dx=Bound(dx,vw,stage.ActualWidth);dy=Bound(dy,vh,stage.ActualHeight);
            var m=Matrix.Identity;
            m.Translate(-w/2.0,-h/2.0);m.Scale(scale,scale);m.Rotate(angle);
            m.Translate(Center.X+dx,Center.Y+dy);
            double dpi=Dpi;
            m.OffsetX=Math.Round(m.OffsetX*dpi)/dpi;m.OffsetY=Math.Round(m.OffsetY*dpi)/dpi;
            singleTransform=m;
            PositionMat(Get<Border>("AlphaMat"),m,w,h);
            RenderSingle();
            RenderOptions.SetBitmapScalingMode(photo,dragging||zooming?BitmapScalingMode.LowQuality:BitmapScalingMode.HighQuality);
            Get<Button>("Percent").Content=(scale*dpi*100).ToString(scale*dpi<.1?"0.0":"0")+"%";
            Get<Canvas>("Surface").Cursor=dragging?Cursors.ScrollAll:(vw>stage.ActualWidth||vh>stage.ActualHeight?Cursors.Hand:Cursors.Arrow);
            NeedDetail();
            RefreshLens();
        }
        private void FitImage() {
            if(Comparing){ApplyPose(ComparePose.Fit);return;}
            FinishZoom();fitted=true;dx=dy=0;Position();
        }
        private void ChangeZoom(double factor){
            if(Comparing)ZoomComparison(factor,activePane.Centre,false);
            else Zoom(scale*factor,Center);
        }
        private void OriginalSize(){
            if(Comparing)ZoomComparison(1,activePane.Centre,true);
            else Zoom(1/Dpi,Center);
        }
        private void Zoom(double target,Point focus) {
            if(picture==null||pending!=null)return;
            double next=Math.Max(Math.Min(.025/Dpi,FitScale),Math.Min(16/Dpi,target));
            double factor=next/scale;
            dx=(focus.X-Center.X)*(1-factor)+dx*factor;
            dy=(focus.Y-Center.Y)*(1-factor)+dy*factor;
            scale=next;fitted=false;BeginZoom();Position();
        }
        private void ToggleSize(Point point) {
            if(Comparing){ToggleCompareSize(activePane.Centre);return;}
            if(Math.Abs(scale*Dpi-1)<.0001)FitImage();else Zoom(1/Dpi,point);
        }
        private void Rotate(){
            if(Comparing){RotateComparison();return;}
            if(picture==null||pending!=null)return;
            angle=(angle+90)%360;
            double oldX=dx;dx=-dy;dy=oldX;
            Position();
            Tip(angle==0?"已恢复方向":"旋转 "+angle+"° · 不改动原图");
        }
        private void EndPan(){
            if(!dragging)return;
            dragging=false;
            var canvas=Get<Canvas>("Surface");
            if(canvas.IsMouseCaptured)canvas.ReleaseMouseCapture();
            Position();
        }
        private void ToggleFull(){
            if(!fullscreen&&index<0&&!Reading)return;
            EndPan();EndComparePan();atBottom=false;
            if(!fullscreen){
                beforeState=win.WindowState;
                chrome=WindowChrome.GetWindowChrome(win);
                win.WindowState=WindowState.Normal;
                WindowChrome.SetWindowChrome(win,null);
                win.WindowStyle=WindowStyle.None;
                win.ResizeMode=ResizeMode.NoResize;
                fullscreen=true;
                win.WindowState=WindowState.Maximized;
                Tip("按 Esc 退出全屏 · 移至底部显示工具栏");
            } else {
                fullscreen=false;
                win.WindowState=WindowState.Normal;
                win.ResizeMode=ResizeMode.CanResize;
                win.WindowStyle=WindowStyle.SingleBorderWindow;
                WindowChrome.SetWindowChrome(win,chrome);
                win.WindowState=beforeState;
                Show("Tip",false);
            }
            UpdateChrome();
        }
        private void ToggleWindow(){
            if(fullscreen){ToggleFull();return;}
            win.WindowState=win.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
        }
        private void UpdateChrome(){
            bool image=index>=0;
            var container=Get<Border>("Frame");
            container.BorderThickness=new Thickness(fullscreen?0:1);
            container.Padding=new Thickness(!fullscreen&&win.WindowState==WindowState.Maximized?7:0);
            Show("Header",!fullscreen);
            Show("CompareBar",Comparing&&!fullscreen);
            // In full screen the controls overlay the image, leaving its framing intact.
            Grid.SetRowSpan(stage,fullscreen?2:1);
            bool showFooter=image&&!inGallery&&!Reading&&(!fullscreen||atBottom);
            bool showFilm=showFooter&&(atBottom||!options.Hover)&&paths.Count>1;
            bool before=Get<Grid>("Strip").Visibility==Visibility.Visible;
            Show("Footer",showFooter);
            Show("Strip",showFilm);
            Get<Button>("Film").IsEnabled=paths.Count>1;
            if(showFilm&&!before)ScheduleNearby();
            if(!showFilm)InterlockedCancelThumbs();
            if(paths.Count<2||Comparing||inGallery){Show("Previous",false);Show("Next",false);}
            RefreshMode();
            ReaderChrome();
            if(inGallery||Reading||index<0)StopLens();
            if(lensOn||lensHeld){Show("Previous",false);Show("Next",false);}
            SyncLibraryMonitor();
        }
        private void InterlockedCancelThumbs(){
            System.Threading.Interlocked.Increment(ref stripGeneration);
        }
        private void ApplyOptions(){
            adjusting=true;
            ApplyAppearance();
            Get<RadioButton>(options.Browse?"WheelBrowse":"WheelZoom").IsChecked=true;
            Get<RadioButton>(options.Full?"DoubleFull":"DoubleSize").IsChecked=true;
            Get<RadioButton>(options.Hover?"RibbonHover":"RibbonShow").IsChecked=true;
            Get<RadioButton>(options.Background==2?"CanvasLight":options.Background==1?"CanvasBlack":"CanvasDark").IsChecked=true;
            Get<RadioButton>("Mat"+options.Alpha).IsChecked=true;
            Get<RadioButton>("Step"+options.WheelStep).IsChecked=true;
            Get<RadioButton>("Power"+options.LensPower).IsChecked=true;
            adjusting=false;
            UpdateMat();pageWheel.Clear();
            stage.Background=Brush(options.Background==2?"#E6E8EB":options.Background==1?"#000000":"#111315");
            Get<TextBlock>("ErrorName").Foreground=Brush(options.Background==2?"#172329":"#F4F6F9");
            Get<TextBlock>("ErrorText").Foreground=Brush(options.Background==2?"#3A4957":"#ABB0BA");
            Get<StackPanel>("Welcome").SetValue(TextBlock.ForegroundProperty,Brush(options.Background==2?"#172329":"#F4F6F9"));
            Get<TextBlock>("WelcomeHint").Foreground=Brush(options.Background==2?"#485561":"#ADB4BF");
            Get<Button>("Demo").Foreground=Brush(options.Background==2?"#166854":"#96BFBA");
            Get<Button>("WelcomeFavorites").Foreground=Brush(options.Background==2?"#166854":"#96BFBA");
            Get<Button>("WelcomeSmart").Foreground=Brush(options.Background==2?"#166854":"#96BFBA");
            Get<Button>("WelcomeAlbums").Foreground=Brush(options.Background==2?"#166854":"#96BFBA");
            Get<Button>("WelcomeBooks").Foreground=Brush(options.Background==2?"#166854":"#96BFBA");
            if(Comparing)HighlightPanes();
            var film=Get<Button>("Film");
            film.Background=options.Hover?Brush("Transparent"):Brush("#2B443F");
            film.Foreground=options.Hover?Brush("#CBD0D7"):Brush("#8DE3C5");
            UpdateChrome();
        }
        private void SaveOptions(){
            ApplyOptions();
            if(!options.Save())Tip("此位置无法保存设置，仅本次有效");
        }
        private void Option(string name,Action change){
            Get<RadioButton>(name).Checked+=delegate{if(!adjusting){change();SaveOptions();}};
        }
        private void TogglePrefs(){
            bool open=prefs.Visibility!=Visibility.Visible;
            if(open){CancelHomeLookup();ReleaseLens();HideLens();RefreshPlaces();ShowPreviewInfo();ShowOptions(HasLibrary?"Library":"Feel");}
            prefs.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            Get<Button>("Settings").Background=Brush(open?"#365049":"Transparent");
        }
        private void ClosePrefs(){if(prefs.Visibility==Visibility.Visible)TogglePrefs();}
        private static string[] DemoFiles(){
            string web=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Web");
            string desktop=Path.Combine(web,"Wallpaper");
            return new[]{"ThemeC\\img29.jpg","ThemeC\\img30.jpg","ThemeC\\img28.jpg","ThemeC\\img31.jpg",
                "ThemeB\\img24.jpg","ThemeD\\img34.jpg","ThemeA\\img21.jpg","Windows\\img0.jpg",
                "ThemeA\\img23.jpg","ThemeB\\img26.jpg","ThemeD\\img32.jpg","ThemeB\\img25.jpg"}
                .Select(x=>Path.Combine(desktop,x)).Concat(new[]{Path.Combine(web,"Screen","img102.jpg")}).Where(File.Exists).ToArray();
        }
        private void OpenFile(){
            CancelHomeLookup();
            var picker=new OpenFileDialog {Title="打开图片或漫画包",Filter=ReaderBook.PickerFilter,Multiselect=true,CheckFileExists=true};
            if(picker.ShowDialog(win)==true) Open(picker.FileNames);
        }
        private void KeyPress(object sender,KeyEventArgs e){
            if(WordKey(e))return;
            if(PeekKey(e))return;
            if(EditorKey(e))return;
            if(SmartPanelKey(e))return;
            if(LocationKey(e))return;
            if(ToolKey(e))return;
            if(SidebarKey(e))return;
            if(HomeKeys(e))return;
            if(ReaderKey(e))return;
            if(ActionKey(e)||GalleryKey(e))return;
            if(e.Key==Key.Escape) {
                if(prefs.IsVisible)ClosePrefs();
                else if(fullscreen)ToggleFull();
                else if(fromGallery)OpenGallery(false);
                else if(Comparing)LeaveComparison();
                else win.Close();
                e.Handled=true;return;
            }
            bool ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
            if(!prefs.IsVisible&&e.Key==Key.G&&Keyboard.Modifiers==ModifierKeys.None){
                if(!e.IsRepeat)ToggleGallery();e.Handled=true;return;
            }
            if(ctrl&&e.Key==Key.L){OpenFolder();e.Handled=true;return;}
            if(ctrl&&e.Key==Key.V){if(!e.IsRepeat)PasteLocation();e.Handled=true;return;}
            if(e.Key==Key.O&&ctrl){
                e.Handled=true;ClosePrefs();
                if((Keyboard.Modifiers&ModifierKeys.Shift)!=0)OpenFolder();else OpenFile();
                return;
            }
            if(e.Key==Key.F5&&current!=null){
                strip.Children.Clear();
                if(Comparing)SetComparison(panes.Select(p=>p.Item).ToList(),index,true);
                else Request(index);
                e.Handled=true;return;
            }
            if(e.Key==Key.OemComma&&ctrl){TogglePrefs();e.Handled=true;return;}
            if(!prefs.IsVisible&&e.Key==Key.C&&ctrl&&(Keyboard.Modifiers&ModifierKeys.Shift)!=0){
                if(!e.IsRepeat)ChooseComparison();
                e.Handled=true;return;
            }
            if(!prefs.IsVisible&&e.Key==Key.C&&Keyboard.Modifiers==ModifierKeys.None){
                if(!e.IsRepeat)ToggleComparison();
                e.Handled=true;return;
            }
            if(index<0||prefs.IsVisible)return;
            if(Comparing&&!ctrl){
                if(e.Key==Key.V){LeaveComparison();e.Handled=true;return;}
                if(e.Key==Key.L){if(!e.IsRepeat)ToggleLink();e.Handled=true;return;}
                if(e.Key==Key.Tab){
                    int step=(Keyboard.Modifiers&ModifierKeys.Shift)!=0?-1:1;
                    ActivatePane(panes[(panes.IndexOf(activePane)+panes.Count+step)%panes.Count]);
                    e.Handled=true;return;
                }
                int number=e.Key>=Key.D2&&e.Key<=Key.D9?e.Key-Key.D0:
                    e.Key>=Key.NumPad2&&e.Key<=Key.NumPad9?e.Key-Key.NumPad0:0;
                if(number>=2){ResizeComparison(number);e.Handled=true;return;}
            }
            switch(e.Key) {
                case Key.Right: case Key.PageDown: Move(1);break;
                case Key.Left: case Key.PageUp: Move(-1);break;
                case Key.Home: Request(0);break;
                case Key.End: Request(paths.Count-1);break;
                case Key.Add: case Key.OemPlus:case Key.Up: ChangeZoom(1.25);break;
                case Key.Subtract:case Key.OemMinus:case Key.Down: ChangeZoom(.8);break;
                case Key.D0:case Key.NumPad0: case Key.Z: FitImage();break;
                case Key.D1:case Key.NumPad1: OriginalSize();break;
                case Key.Space: if(!e.IsRepeat){if(gif!=null&&gif.IsAnimated)PlayPause();else ToggleSize(Center);}break;
                case Key.F:case Key.F11:if(!e.IsRepeat)ToggleFull();break;
                case Key.R: Rotate();break;
                case Key.T:options.Hover=!options.Hover;SaveOptions();break;
                default:return;
            }
            e.Handled=true;
        }
        private void HookControls(){
            HookLocation();
            HookComparison();
            HookQuick();
            HookDetails();
            HookWords();
            HookGallery();
            HookReader();
            HookPlaces();
            HookNavigation();
            HookSelection();
            HookLibraryMonitor();
            HookPreviewStore();
            HookViewerTools();
            On("OpenFile",OpenFile);On("ChooseFile",OpenFile);On("ErrorOpen",OpenFile);
            On("ChooseFolder",OpenFolder);On("Demo",()=>Open(DemoFiles(),false,true));
            On("Settings",TogglePrefs);On("Done",ClosePrefs);
            On("Defaults",()=>{options=new Preferences{NoPreviews=options.NoPreviews,GallerySort=options.GallerySort,
                Descending=options.Descending,Compact=options.Compact,Face=options.Face,Mosaic=options.Mosaic,CopyMode=options.CopyMode};SaveOptions();});
            On("Maximize",ToggleWindow);On("CloseApp",()=>win.Close());
            On("Minimize",()=>win.WindowState=WindowState.Minimized);
            On("More",()=>ChangeZoom(1.25));On("Less",()=>ChangeZoom(.8));
            On("Percent",()=>ToggleSize(Center));On("Fit",FitImage);
            On("Original",OriginalSize);On("Rotate",Rotate);
            On("Pause",PlayPause);On("Full",ToggleFull);
            On("Film",()=>{options.Hover=!options.Hover;SaveOptions();});
            On("Back",()=>Move(-1));On("Forward",()=>Move(1));
            On("Previous",()=>Move(-1));On("Next",()=>Move(1));
            Option("WheelBrowse",()=>options.Browse=true);Option("WheelZoom",()=>options.Browse=false);
            Option("DoubleSize",()=>options.Full=false);Option("DoubleFull",()=>options.Full=true);
            Option("RibbonShow",()=>options.Hover=false);Option("RibbonHover",()=>options.Hover=true);
            Option("CanvasDark",()=>options.Background=0);Option("CanvasBlack",()=>options.Background=1);
            Option("CanvasLight",()=>options.Background=2);
            win.PreviewKeyDown+=KeyPress;
            win.PreviewMouseDown+=(s,e)=>{
                if(inGallery&&(SearchBox.IsKeyboardFocusWithin&&!Hit(SearchBox,e.OriginalSource as Visual)||
                    QueryBox.IsKeyboardFocusWithin&&!Hit(QueryBox,e.OriginalSource as Visual)))FocusViewer();
                if(!prefs.IsVisible)return;
                var hit=e.OriginalSource as Visual;
                var toggle=Get<Button>("Settings");
                if(hit==null){
                    if(!prefs.IsMouseOver&&!toggle.IsMouseOver)ClosePrefs();
                } else if(hit!=prefs&&!prefs.IsAncestorOf(hit)&&hit!=toggle&&!toggle.IsAncestorOf(hit))ClosePrefs();
            };
            win.SourceInitialized+=delegate{
                var source=HwndSource.FromHwnd(new WindowInteropHelper(win).Handle);
                if(source!=null)source.AddHook(ChromeMouse);
            };
            win.Deactivated+=delegate{ClosePeek();CloseQuick();ClosePrefs();EndPan();EndComparePan();EndReaderPan();ReleaseLens();HideLens();};
            win.StateChanged+=delegate{UpdateChrome();};
            var surface=Get<Canvas>("Surface");
            surface.MouseDown+=(s,e)=>{
                if(e.ChangedButton==MouseButton.XButton1){Move(-1);return;}
                if(e.ChangedButton==MouseButton.XButton2){Move(1);return;}
                if(e.ChangedButton!=MouseButton.Left||picture==null||pending!=null)return;
                if(e.ClickCount==2) {
                    EndPan();if(options.Full)ToggleFull();else ToggleSize(e.GetPosition(stage));return;
                }
                if(CanPanSingle&&surface.CaptureMouse()){
                    dragging=true;last=e.GetPosition(stage);Position();
                }
            };
            surface.MouseMove+=(s,e)=>{
                if(!dragging)return;
                if(e.LeftButton!=MouseButtonState.Pressed){EndPan();return;}
                var now=e.GetPosition(stage);dx+=now.X-last.X;dy+=now.Y-last.Y;last=now;Position();
            };
            surface.MouseLeftButtonUp+=delegate{EndPan();};surface.LostMouseCapture+=delegate{EndPan();};
            win.MouseMove+=(s,e)=>{
                if(Reading){ReaderChromeHover(e.GetPosition(win));return;}
                if(dragging||panning!=null||PathOpen||inGallery||quickOpen||Inspecting||OrganizerOpen||lensHeld||PeekOpen)return;
                var p=e.GetPosition(win);
                double distance=win.ActualHeight-p.Y;
                bool bottom=distance<=(atBottom?145:fullscreen?18:56);
                if(bottom!=atBottom){atBottom=bottom;UpdateChrome();}
                if(!Comparing&&paths.Count>1) {
                    Show("Previous",!lensOn&&p.X<100);
                    Show("Next",!lensOn&&p.X>win.ActualWidth-100);
                }
            };
            win.MouseLeave+=delegate{
                if(quickOpen)return;
                Show("Previous",false);Show("Next",false);
                if(atBottom){atBottom=false;UpdateChrome();}
            };
            stage.MouseWheel+=(s,e)=>{
                e.Handled=true;
                if(Reading||Comparing||inGallery||e.Delta==0)return;
                if(options.Browse&&(Keyboard.Modifiers&ModifierKeys.Control)==0){WheelPage(e.Delta);return;}
                pageWheel.Clear();Zoom(scale*WheelFactor(e.Delta),e.GetPosition(stage));
            };
            Get<Grid>("Strip").MouseWheel+=(s,e)=>{
                int steps=stripWheel.Add(e.Delta,Environment.TickCount);
                if(steps!=0)BrowseThumbnails(steps*120);
                e.Handled=true;
            };
            win.DragOver+=(s,e)=>{
                if(OrganizerOpen||PeekOpen||WordsOpen){e.Effects=DragDropEffects.None;e.Handled=true;return;}
                var incoming=e.Data.GetDataPresent(DataFormats.FileDrop)?e.Data.GetData(DataFormats.FileDrop) as string[]:null;
                bool valid=incoming!=null&&incoming.Length>0;
                e.Effects=valid?DragDropEffects.Copy:DragDropEffects.None;
                if(!IndexPanelOpen&&!PathOpen&&(OnGroupShelf||inGallery&&activeGroup!=null&&results==null&&!allFavorites)){
                    Text("DragText","松开以整理图片");Show("DragHint",valid);
                }else if(shelfOpen&&!PathOpen&&pendingRemoval==null&&!IndexPanelOpen){
                    Text("DragText",shelfBooks?"松开以添加到书架":"松开以添加到图库");Show("DragHint",valid);
                }else if(!IndexPanelOpen&&!SmartActive&&!shelfOpen)ShowDragCue(incoming,e.OriginalSource as Visual);
                e.Handled=true;
            };
            win.DragLeave+=delegate{ClearDragCue();};
            win.Drop+=(s,e)=>{
                if(OrganizerOpen||PeekOpen||WordsOpen){e.Handled=true;return;}
                var incoming=e.Data.GetDataPresent(DataFormats.FileDrop)?e.Data.GetData(DataFormats.FileDrop) as string[]:null;
                Pane target=DropPane(incoming,e.OriginalSource as Visual);
                ClearDragCue();
                if(!PathOpen&&IndexPanelOpen){SmartDrop(incoming);e.Handled=true;return;}
                if(GroupDrop(incoming,e.OriginalSource as Visual)){e.Handled=true;return;}
                if(shelfOpen&&incoming!=null&&incoming.Length!=0){
                    if(pendingRemoval==null){
                        if(PathOpen&&incoming.Length==1)PathBox.Text=incoming[0];
                        AddShelfItems(incoming,PathOpen);
                    }
                    e.Handled=true;return;
                }
                if(!PathOpen&&SmartDrop(incoming)){e.Handled=true;return;}
                if(target!=null)ReplaceDropped(target,incoming[0]);
                else if(incoming!=null&&incoming.Length>0) {
                    if(PathOpen&&incoming.Length==1){
                        CancelLookup();
                        PathBox.Text=incoming[0];SubmitLocation();
                    } else Open(incoming,!inGallery&&Comparing&&incoming.Length>=2);
                }
                e.Handled=true;
            };
        }
        private IntPtr ChromeMouse(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled){
            if(msg==0x00A1||msg==0x00A4){CloseQuick();ClosePrefs();}
            return IntPtr.Zero;
        }
    }
}
