using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private bool readerDragging,readerMoved,readerScrubbing;
        private Point readerDown,readerLast;
        private int readerWheelTicks;
        private readonly DispatcherTimer readerMotionTimer=Timer(16);
        private double readerRemaining;
        private int readerMotionAt;
        private void StopReadingMotion(){
            readerMotionTimer.Stop();readerRemaining=0;
        }
        private void AnimateReading(double distance){
            if(Math.Sign(distance)!=Math.Sign(readerRemaining))readerRemaining=0;
            readerRemaining+=distance;
            readerRemaining=Math.Max(-readerLayout.Top,Math.Min(readerLayout.MaxTop-readerLayout.Top,readerRemaining));
            readerMotionAt=Environment.TickCount-14;
            if(!readerMotionTimer.IsEnabled)readerMotionTimer.Start();
            ReadingMotionTick();
        }
        private void ReadingMotionTick(){
            if(!ReaderReady||!readerLayout.Continuous){StopReadingMotion();return;}
            int now=Environment.TickCount;
            int ms=Math.Max(1,unchecked(now-readerMotionAt));
            readerMotionAt=now;
            double before=readerLayout.Top;
            double move=Math.Abs(readerRemaining)<2?readerRemaining:readerRemaining*(1-Math.Exp(-ms/37.0));
            ScrollReading(readerLayout.Left,before+move);
            readerRemaining-=readerLayout.Top-before;
            if(Math.Abs(readerRemaining)<.6/readerLayout.Dpi||before==readerLayout.Top)StopReadingMotion();
        }
        private void HookReaderInput(){
            readerMotionTimer.Tick+=delegate{ReadingMotionTick();};
            ReaderViewport.MouseWheel+=(s,e)=>{
                e.Handled=true;
                ReadingWheel(e.Delta,Keyboard.Modifiers,e.GetPosition(ReaderViewport));
            };
            ReaderViewport.MouseDown+=(s,e)=>{
                if(!ReaderReady)return;
                FocusViewer();ClosePrefs();
                if(e.ChangedButton==MouseButton.XButton1){TurnReading(-1,false);e.Handled=true;return;}
                if(e.ChangedButton==MouseButton.XButton2){TurnReading(1,false);e.Handled=true;return;}
                if(e.ChangedButton!=MouseButton.Left)return;
                var p=e.GetPosition(ReaderViewport);
                e.Handled=true;
                if(e.ClickCount==2&&(readerLayout.Continuous||p.X>readerLayout.Width*.28&&p.X<readerLayout.Width*.72)){
                    EndReaderPan();ToggleFull();return;
                }
                readerDown=readerLast=p;readerDragging=true;readerMoved=false;
                ReaderViewport.CaptureMouse();
            };
            ReaderViewport.MouseMove+=(s,e)=>{
                if(!ReaderReady||!readerDragging)return;
                if(e.LeftButton!=MouseButtonState.Pressed){EndReaderPan();return;}
                var p=e.GetPosition(ReaderViewport);
                if(!readerMoved&&(p-readerDown).Length<3)return;
                readerMoved=true;ReaderViewport.Cursor=Cursors.ScrollAll;
                ScrollReading(readerLayout.Left+readerLast.X-p.X,readerLayout.Top+readerLast.Y-p.Y);
                readerLast=p;e.Handled=true;
            };
            ReaderViewport.MouseLeftButtonUp+=(s,e)=>{
                if(!readerDragging||!ReaderReady)return;
                bool click=!readerMoved;
                var point=e.GetPosition(ReaderViewport);
                EndReaderPan();
                if(click)ReaderClick(point);
                e.Handled=true;
            };
            ReaderViewport.LostMouseCapture+=delegate{readerDragging=false;ReaderViewport.Cursor=Cursors.Arrow;};
            var track=Get<Grid>("ReaderTrack");
            track.MouseLeftButtonDown+=(s,e)=>{
                readerScrubbing=true;track.CaptureMouse();ScrubReading(e.GetPosition(track).X);e.Handled=true;
            };
            track.MouseMove+=(s,e)=>{
                if(readerScrubbing&&e.LeftButton==MouseButtonState.Pressed)ScrubReading(e.GetPosition(track).X);
            };
            track.MouseLeftButtonUp+=delegate{EndReaderPan();};
            track.LostMouseCapture+=delegate{readerScrubbing=false;};
            ReaderNumber.PreviewMouseLeftButtonDown+=(s,e)=>{
                if(!ReaderNumber.IsKeyboardFocusWithin){
                    ReaderNumber.Focus();ReaderNumber.SelectAll();e.Handled=true;
                }
            };
            ReaderNumber.LostKeyboardFocus+=delegate{
                if(Reading)ReaderNumber.Text=(readerPage+1).ToString();
            };
            win.PreviewMouseDown+=(s,e)=>{
                if(!Reading)return;
                StopReadingMotion();
                var hit=e.OriginalSource as Visual;
                if(ReaderNumber.IsKeyboardFocusWithin&&!Hit(ReaderNumber,hit))FocusViewer();
                if(ReaderDrawerOpen&&!Hit(Get<Grid>("ReaderDrawer"),hit)&&!Hit(Get<Button>("ReaderContents"),hit))
                    CloseReaderDrawer();
            };
        }
        private void ReaderClick(Point p){
            if(!ReaderReady||readerLayout.Continuous)return;
            if(p.X<readerLayout.Width*.28){ReaderSide(-1);return;}
            if(p.X>readerLayout.Width*.72){ReaderSide(1);return;}
            int page=readerLayout.Hit(p);
            if(page<0||page==readerPage)return;
            readerPage=page;UpdateReadingPosition(true);RememberReading();
        }
        private void EndReaderPan(){
            readerDragging=false;readerScrubbing=false;
            if(ReaderViewport.IsMouseCaptured)ReaderViewport.ReleaseMouseCapture();
            var track=Get<Grid>("ReaderTrack");
            if(track.IsMouseCaptured)track.ReleaseMouseCapture();
            ReaderViewport.Cursor=Cursors.Arrow;
        }
        private void ReaderChromeHover(Point point){
            if(!fullscreen||quickOpen||PathOpen||readerDragging||readerScrubbing||ReaderNumber.IsKeyboardFocusWithin)return;
            bool show=win.ActualHeight-point.Y<=(atBottom?80:18);
            if(show==atBottom)return;
            atBottom=show;ReaderChrome();
            if(ReaderReady)UpdateReadProgress();
        }
        private void ReadingWheel(int delta,ModifierKeys modifiers,Point focus){
            if(!ReaderReady||delta==0)return;
            FocusViewer();
            bool smooth=modifiers==ModifierKeys.None&&readerLayout.Continuous&&Math.Abs(delta)>=120&&
                SystemParameters.ClientAreaAnimation&&readerOptions.Smooth;
            if(!smooth)StopReadingMotion();
            if((modifiers&ModifierKeys.Control)!=0){
                ZoomReading(Math.Pow(1.16,delta/120.0),focus);return;
            }
            double distance=-delta/120.0*Math.Max(66,Math.Min(165,readerLayout.Height*.19));
            if(smooth){AnimateReading(distance);return;}
            if((modifiers&ModifierKeys.Shift)!=0){
                ScrollReading(readerLayout.Left+distance,readerLayout.Top);return;
            }
            if(!readerLayout.Continuous&&(distance>0?readerLayout.Top>=readerLayout.MaxTop-.1:readerLayout.Top<=.1)){
                if(Math.Sign(readerWheelTicks)!=Math.Sign(delta))readerWheelTicks=0;
                readerWheelTicks+=delta;
                if(Math.Abs(readerWheelTicks)<120)return;
            }
            readerWheelTicks=0;
            StepReading(distance,true);
        }
        private void SubmitReaderPage(){
            int value;
            if(!Int32.TryParse(ReaderNumber.Text,out value)||value<1||value>ReaderCount){
                Tip("请输入 1 到 "+ReaderCount+" 之间的页码");ReaderNumber.SelectAll();return;
            }
            GoReading(value-1);
        }
        private async void ReloadReading(){
            if(!Reading)return;
            var book=readerBook;
            var file=book.Pages[readerPage].Source;
            if(book.IsArchive){await OpenReaderInput(new[]{book.Container},false,CancellationToken.None);return;}
            await PrepareReader(delegate(CancellationToken token){
                var files=book.FolderSource?PhotoCatalog.Collect(new[]{file},token):book.OriginalFiles;
                return ReaderBook.FromFiles(files,files.IndexOf(file),book.FolderSource,token,book.MultiFrame);
            },readerExternal,false,false,CancellationToken.None);
        }
        private bool ReaderKey(KeyEventArgs e){
            ModifierKeys mod=Keyboard.Modifiers;
            Key key=e.Key==Key.System?e.SystemKey:e.Key;
            if(readerOpening!=null&&key==Key.Escape){
                CancelReaderOpen();Show("Tip",false);e.Handled=true;return true;
            }
            if(!Reading){
                if(quickOpen&&menuTarget!=null&&key==Key.B&&mod==ModifierKeys.None){
                    var selectedFile=menuTarget;CloseQuick();StartReadingAt(selectedFile);e.Handled=true;return true;
                }
                if(mod!=ModifierKeys.None||key!=Key.B||prefs.IsVisible||quickOpen||infoFile!=null||
                    inGallery&&(SearchBox.IsKeyboardFocusWithin||QueryBox.IsKeyboardFocusWithin))return false;
                if(!e.IsRepeat)ToggleReader();
                e.Handled=true;return true;
            }
            StopReadingMotion();
            int actionPage=quickOpen&&readerMenuPage>=0?readerMenuPage:readerPage;
            if(quickOpen){
                if(key==Key.Escape||key==Key.Enter||key==Key.Space||key==Key.Tab||
                    key==Key.Left||key==Key.Right||key==Key.Up||key==Key.Down)return ActionKey(e);
                CloseQuick();
            }
            if(prefs.IsVisible){
                if(key==Key.Escape||key==Key.OemComma&&mod==ModifierKeys.Control){ClosePrefs();e.Handled=true;}
                return true;
            }
            if(ReaderNumber.IsKeyboardFocusWithin||e.OriginalSource==ReaderNumber){
                if(key==Key.Escape){FocusViewer();e.Handled=true;}
                else if(key==Key.Enter){SubmitReaderPage();e.Handled=true;}
                else if(key==Key.Tab){FocusViewer();e.Handled=true;}
                return true;
            }
            if(key==Key.Escape){
                if(ReaderDrawerOpen)CloseReaderDrawer();
                else if(fullscreen)ToggleFull();
                else LeaveReader();
                e.Handled=true;return true;
            }
            if(mod==ModifierKeys.Control&&(key==Key.O||key==Key.L||key==Key.V||key==Key.OemComma)||
               mod==(ModifierKeys.Control|ModifierKeys.Shift)&&key==Key.O){
                if(e.IsRepeat){e.Handled=true;return true;}
                CloseReaderDrawer();
                if(key==Key.OemComma)TogglePrefs();
                else if(key==Key.V)PasteLocation();
                else if(key==Key.O&&mod==ModifierKeys.Control)OpenFile();
                else OpenFolder();
                e.Handled=true;return true;
            }
            if(!ReaderReady)return true;
            string file=readerBook.Pages[actionPage].Source;
            if(mod==ModifierKeys.Control&&key==Key.C){if(!e.IsRepeat)CopyReaderPage(actionPage);}
            else if(mod==(ModifierKeys.Control|ModifierKeys.Alt)&&key==Key.C)CopyItem(file,CopyChoice.File);
            else if(mod==(ModifierKeys.Control|ModifierKeys.Shift)&&key==Key.P)CopyItem(file,CopyChoice.Path);
            else if(mod==ModifierKeys.Control&&key==Key.E)RevealFile(file);
            else if(key==Key.Apps||key==Key.F10&&mod==ModifierKeys.Shift)
                ShowReaderContext(readerPage,new Point(win.ActualWidth*.5,win.ActualHeight*.5));
            else if(mod!=ModifierKeys.None&&mod!=ModifierKeys.Shift&&
                    key!=Key.Add&&key!=Key.OemPlus&&key!=Key.Subtract&&key!=Key.OemMinus)return true;
            else switch(key){
                case Key.B:if(!e.IsRepeat)LeaveReader();break;
                case Key.Tab:if(!e.IsRepeat)ToggleReaderDrawer();break;
                case Key.J:
                    CloseReaderDrawer();
                    if(fullscreen){atBottom=true;ReaderChrome();}
                    ReaderNumber.Focus();ReaderNumber.SelectAll();break;
                case Key.M:if(!e.IsRepeat)MarkReadingPage(actionPage);break;
                case Key.F11:case Key.F:if(!e.IsRepeat)ToggleFull();break;
                case Key.F5:if(!e.IsRepeat)ReloadReading();break;
                case Key.Home:GoReading(0);break;
                case Key.End:GoReading(ReaderCount-1,true);break;
                case Key.Left:ReaderSide(-1);break;
                case Key.Right:ReaderSide(1);break;
                case Key.Up:StepReading(-76,true);break;
                case Key.Down:StepReading(76,true);break;
                case Key.PageUp:StepReading(-readerLayout.Height*.86,true);break;
                case Key.PageDown:StepReading(readerLayout.Height*.86,true);break;
                case Key.Space:StepReading(readerLayout.Height*(mod==ModifierKeys.Shift?-.86:.86),true);break;
                case Key.Add:case Key.OemPlus:ZoomReading(1.2,ReaderCenter);break;
                case Key.Subtract:case Key.OemMinus:ZoomReading(1/1.2,ReaderCenter);break;
                case Key.W:ChooseReaderFit(ReadingFit.Width);break;
                case Key.D0:case Key.NumPad0:ChooseReaderFit(ReadingFit.Page);break;
                case Key.D1:case Key.NumPad1:ChooseReaderFit(ReadingFit.Pixel);break;
                case Key.D2:case Key.NumPad2:ChooseReaderMode(ReadingMode.Continuous);break;
                case Key.D3:case Key.NumPad3:ChooseReaderMode(ReadingMode.Single);break;
                case Key.D4:case Key.NumPad4:ChooseReaderMode(ReadingMode.Spread);break;
                case Key.D:if(!e.IsRepeat)ChangeReadingDirection();break;
                default:return true;
            }
            e.Handled=true;return true;
        }
    }
}
