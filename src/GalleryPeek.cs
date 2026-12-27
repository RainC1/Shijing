using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private const int HoldMillis=170;
        private readonly DispatcherTimer peekHoldTimer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(HoldMillis)};
        private readonly DispatcherTimer peekRest=Timer(95);
        private readonly LatestWork peekWorker=new LatestWork();
        private readonly LatestWork peekDetailReader=new LatestWork();
        private string peekHoldFile,peekFile;
        private int peekSerial,peekPressedAt,peekDetailSerial;
        private bool peekMomentary,preferGalleryCursor,peekMoving,peekReady,peekFailed;
        private BitmapSource peekPixels;
        private Int32Rect peekRect;
        private double peekLevel;
        private CompareFrame peekFrame;
        private double peekZoom=1,peekX,peekY,peekScale;
        private Point peekLast;
        private Picture peekPicture;
        private GifPlayback peekAnimation;
        private bool PeekOpen{get{return peekFile!=null;}}
        private Canvas PeekSurface{get{return Get<Canvas>("PeekSurface");}}
        private Image PeekPhoto{get{return Get<Image>("PeekPhoto");}}
        private bool CanPeek{
            get{return inGallery&&!closed&&!marquee&&!quickOpen&&!PathOpen&&!prefs.IsVisible&&
                !IndexPanelOpen&&!OrganizerOpen&&!Inspecting&&!SearchBox.IsKeyboardFocusWithin&&!QueryBox.IsKeyboardFocusWithin;}
        }
        private void HookPeek(){
            peekRest.Tick+=delegate{peekRest.Stop();ReadPeekDetail();};
            peekHoldTimer.Tick+=delegate{
                peekHoldTimer.Stop();
                if(CanPeek&&peekHoldFile!=null)OpenPeek(peekHoldFile,true);
                peekHoldFile=null;
            };
            CardsCanvas.MouseMove+=delegate{preferGalleryCursor=false;};
            win.PreviewKeyUp+=(s,e)=>{
                if(e.Key!=Key.Space)return;
                if(peekMomentary){ClosePeek();e.Handled=true;return;}
                if(peekHoldFile==null)return;
                peekHoldTimer.Stop();peekHoldFile=null;
                // A delayed UI thread can receive key-up before a timer tick.
                // In that case a long hold must still never mark a picture.
                if(unchecked((uint)(e.Timestamp-peekPressedAt))<HoldMillis&&CanPeek&&
                    galleryCursor!=null&&galleryFiles.Contains(galleryCursor))PickFile(galleryCursor);
                e.Handled=true;
            };
            win.PreviewMouseDown+=delegate{
                if(peekHoldFile!=null){peekHoldTimer.Stop();peekHoldFile=null;}
            };
            On("PeekNext",()=>StepPeek(1));
            On("GalleryPeek",()=>{FocusViewer();OpenPeek(PeekTarget(),false);});
            On("PeekPrev",()=>StepPeek(-1));
            On("PeekClose",ClosePeek);
            On("PeekOpenFile",AcceptPeek);
            Get<Grid>("PeekLayer").MouseDown+=(s,e)=>{
                if(e.OriginalSource==s){ClosePeek();e.Handled=true;}
            };
            PeekSurface.SizeChanged+=delegate{PositionPeek();};
            PeekSurface.MouseLeftButtonDown+=(s,e)=>{
                e.Handled=true;
                if(e.ClickCount==2){AcceptPeek();return;}
                if(peekZoom>1&&PeekSurface.CaptureMouse()){
                    peekMoving=true;peekLast=e.GetPosition(PeekSurface);PeekSurface.Cursor=Cursors.ScrollAll;
                }
            };
            PeekSurface.MouseMove+=(s,e)=>{
                if(!peekMoving)return;
                if(e.LeftButton!=MouseButtonState.Pressed){EndPeekPan();return;}
                var p=e.GetPosition(PeekSurface);
                peekX+=p.X-peekLast.X;peekY+=p.Y-peekLast.Y;peekLast=p;
                PositionPeek();
            };
            PeekSurface.MouseLeftButtonUp+=delegate{EndPeekPan();};
            PeekSurface.LostMouseCapture+=delegate{EndPeekPan();};
            Get<Grid>("PeekArea").MouseWheel+=(s,e)=>{
                e.Handled=true;
                ZoomPeek(WheelFactor(e.Delta),e.GetPosition(PeekSurface));
            };
        }
        private void EndPeekPan(){
            bool wasMoving=peekMoving;
            peekMoving=false;
            if(PeekSurface.IsMouseCaptured)PeekSurface.ReleaseMouseCapture();
            PeekSurface.Cursor=peekZoom>1?Cursors.Hand:Cursors.Arrow;
            if(wasMoving)PositionPeek();
        }
        private string PeekTarget(){
            if(galleryFiles.Count==0)return null;
            if(!preferGalleryCursor){
                foreach(var card in galleryCards.Values)
                    if(card.Root.IsMouseOver&&galleryFiles.Contains(card.File))return card.File;
            }
            return galleryCursor!=null&&galleryFiles.Contains(galleryCursor)?galleryCursor:galleryFiles[0];
        }
        private void BeginPeekHold(int stamp){
            if(!CanPeek||PeekOpen)return;
            peekPressedAt=stamp;
            peekHoldFile=PeekTarget();
            if(peekHoldFile==null)return;
            peekHoldTimer.Stop();peekHoldTimer.Start();
        }
        private bool PeekKey(KeyEventArgs e){
            if(peekHoldFile!=null&&(e.Key==Key.Left||e.Key==Key.Right||e.Key==Key.PageDown||e.Key==Key.PageUp))
                OpenPeek(peekHoldFile,true);
            if(!PeekOpen){
                if(peekHoldFile!=null&&e.Key!=Key.Space){
                    peekHoldTimer.Stop();peekHoldFile=null;
                    if(e.Key==Key.Escape){e.Handled=true;return true;}
                }
                return false;
            }
            // Let the shell handle Alt+F4, but do not pass navigation or marks
            // through to the obscured gallery.
            if(e.Key==Key.System&&e.SystemKey==Key.F4)return true;
            e.Handled=true;
            switch(e.Key){
                case Key.Left:case Key.PageUp:StepPeek(-1);break;
                case Key.Right:case Key.PageDown:StepPeek(1);break;
                case Key.Home:if(galleryFiles.Count!=0)SetPeekFile(galleryFiles[0]);break;
                case Key.End:if(galleryFiles.Count!=0)SetPeekFile(galleryFiles.Last());break;
                case Key.Enter:if(!e.IsRepeat)AcceptPeek();break;
                case Key.Q:case Key.Escape:if(!e.IsRepeat)ClosePeek();break;
                case Key.Space:if(!peekMomentary&&!e.IsRepeat)ClosePeek();break;
                case Key.D0:case Key.NumPad0:case Key.Z:peekZoom=1;peekX=peekY=0;PositionPeek();break;
                case Key.Add:case Key.OemPlus:case Key.Subtract:case Key.OemMinus:
                    ZoomPeek(e.Key==Key.Add||e.Key==Key.OemPlus?1.25:.8,
                        new Point(PeekSurface.ActualWidth/2,PeekSurface.ActualHeight/2));break;
            }
            return true;
        }
        private void OpenPeek(string file,bool held){
            if(!CanPeek||file==null||!galleryFiles.Contains(file))return;
            peekHoldTimer.Stop();peekHoldFile=null;
            peekMomentary=held;
            tipTimer.Stop();Show("Tip",false);
            Get<Grid>("PeekArea").Background=stage.Background;
            Get<TextBlock>("PeekMessage").Foreground=Brush(options.Background==2?"#36434D":"#BBC9CE");
            Get<Border>("PeekMat").Background=Mats[options.Alpha];
            Text("PeekHint",(held?"松开空格返回":"Esc 返回")+"　·　← → 翻图　·　滚轮缩放");
            Show("PeekLayer",true);
            SetPeekFile(file);
        }
        private void StepPeek(int delta){
            int n=galleryFiles.Count;
            if(!PeekOpen||n<2)return;
            int i=galleryFiles.IndexOf(peekFile);
            SetPeekFile(galleryFiles[(Math.Max(0,i)+n+delta)%n]);
        }
        private void StopPeekWork(){
            Interlocked.Increment(ref peekSerial);
            Interlocked.Increment(ref peekDetailSerial);
            peekDetailReader.Replace(null);peekRest.Stop();
            peekPixels=null;peekReady=peekFailed=false;peekLevel=0;
            peekWorker.Replace(null);
            if(peekAnimation!=null){peekAnimation.Dispose();peekAnimation=null;}
            peekPicture=null;PeekPhoto.Source=null;
            peekZoom=1;peekX=peekY=0;EndPeekPan();
            Show("PeekMat",false);
        }
        private void ClosePeek(){
            peekHoldTimer.Stop();peekHoldFile=null;
            if(!PeekOpen)return;
            peekMomentary=false;peekFile=null;
            StopPeekWork();Show("PeekLayer",false);
            Text("PeekName","");Get<TextBlock>("PeekName").ToolTip=null;
            if(!closed&&win.IsActive)FocusViewer();
        }
        private void AcceptPeek(){
            string file=peekFile;
            ClosePeek();
            if(file!=null&&inGallery&&galleryFiles.Contains(file))ViewFile(file);
        }
        private void SetPeekFile(string file){
            int at=galleryFiles.IndexOf(file);
            if(at<0)return;
            StopPeekWork();
            peekFile=file;
            int id=peekSerial;
            Text("PeekName",Path.GetFileName(file));Get<TextBlock>("PeekName").ToolTip=file;
            Text("PeekCount",(at+1).ToString("N0")+" / "+galleryFiles.Count.ToString("N0"));
            Text("PeekSize","正在读取…");
            Show("PeekNext",galleryFiles.Count>1);Show("PeekPrev",galleryFiles.Count>1);
            Text("PeekMessage","正在读取…");
            GalleryCard card;
            // Display the already-visible tile immediately. Never persist a
            // visit or change the selection until the user explicitly opens it.
            if(galleryCards.TryGetValue(file,out card)&&card.Image.Source!=null){
                var pixels=(BitmapSource)card.Image.Source;
                peekPicture=new Picture{Bitmap=pixels,Width=pixels.PixelWidth,Height=pixels.PixelHeight};
                PeekPhoto.Source=pixels;Text("PeekMessage","");PositionPeek();
            }
            int edge=DisplayEdge(win.ActualWidth-64,win.ActualHeight-140,Dpi);
            peekWorker.Replace(delegate{
                if(Volatile.Read(ref peekSerial)!=id)return;
                Picture next=null;string error=null;
                try{next=cache.Get(file,edge);}
                catch(Exception ex){error=ex.Message;}
                if(Volatile.Read(ref peekSerial)!=id)return;
                Later(delegate{
                    if(!PeekOpen||id!=peekSerial||closed)return;
                    peekPicture=next;
                    if(next==null){
                        PeekPhoto.Source=null;Show("PeekMat",false);
                        Text("PeekSize","无法预览");Text("PeekMessage",error);return;
                    }
                    PeekPhoto.Source=next.Bitmap;peekReady=true;
                    Text("PeekMessage","");Text("PeekSize",next.Width+" × "+next.Height);
                    PositionPeek();
                    if(Path.GetExtension(file).Equals(".gif",StringComparison.OrdinalIgnoreCase))
                        peekAnimation=new GifPlayback(file,frame=>{
                            if(id!=peekSerial||!PeekOpen)return;
                            PeekPhoto.Source=frame;
                            if(peekPicture.Width!=frame.PixelWidth||peekPicture.Height!=frame.PixelHeight){
                                peekPicture=new Picture{Bitmap=frame,Width=frame.PixelWidth,Height=frame.PixelHeight};
                                Text("PeekSize",frame.PixelWidth+" × "+frame.PixelHeight);PositionPeek();
                            }
                        });
                });
            });
        }
        private void ZoomPeek(double by,Point cursor){
            if(peekPicture==null)return;
            double target=Math.Max(1,Math.Min(12,peekZoom*by)),ratio=target/peekZoom;
            peekX=peekX*ratio+(cursor.X-PeekSurface.ActualWidth/2)*(1-ratio);
            peekY=peekY*ratio+(cursor.Y-PeekSurface.ActualHeight/2)*(1-ratio);
            peekZoom=target;PositionPeek();
        }
        private void PositionPeek(){
            if(peekPicture==null||!PeekOpen)return;
            double width=PeekSurface.ActualWidth,height=PeekSurface.ActualHeight;
            if(width<=1||height<=1)return;
            int w=peekPicture.Width,h=peekPicture.Height;
            peekScale=Math.Min(width/w,height/h)*peekZoom;
            peekX=Bound(peekX,peekScale*w,width);peekY=Bound(peekY,peekScale*h,height);
            var m=new Matrix(peekScale,0,0,peekScale,(width-peekScale*w)/2+peekX,(height-peekScale*h)/2+peekY);
            PositionMat(Get<Border>("PeekMat"),m,w,h);
            peekFrame=new CompareFrame{Transform=m,Area=PeekSurface.RenderSize,Zoom=peekScale};
            if(peekReady){
                Text("PeekSize",w+" × "+h+(peekZoom>1.001?"   ·   "+(peekScale*Dpi*100).ToString("0")+"%":""));
            }
            peekRest.Stop();Interlocked.Increment(ref peekDetailSerial);
            if(peekReady&&peekAnimation==null){
                var view=peekFrame.VisibleRegion(w,h,0);
                double wanted=Math.Min(1,peekScale*Dpi);
                var pixels=peekPicture.Bitmap;
                bool sharp=pixels.PixelWidth>=w*wanted-.5&&pixels.PixelHeight>=h*wanted-.5;
                if(!sharp&&peekPixels!=null&&CompareFrame.Contains(peekRect,view)){
                    w=peekRect.Width;h=peekRect.Height;
                    m.TranslatePrepend(peekRect.X,peekRect.Y);pixels=peekPixels;
                    sharp=peekLevel>=wanted-.001;
                }
                PeekPhoto.Source=pixels;
                if(!sharp&&!peekMoving&&!peekFailed)peekRest.Start();
            }
            PeekPhoto.Width=w;PeekPhoto.Height=h;PeekPhoto.RenderTransform=new MatrixTransform(m);
            PeekSurface.Cursor=peekMoving?Cursors.ScrollAll:peekZoom>1?Cursors.Hand:Cursors.Arrow;
        }
        private void ReadPeekDetail(){
            if(!PeekOpen||!peekReady||peekMoving||peekAnimation!=null)return;
            int serial=peekDetailSerial;
            int w=peekPicture.Width,h=peekPicture.Height;
            var rect=peekFrame.VisibleRegion(w,h,96/Dpi);
            if(rect.Width==0||rect.Height==0)return;
            double level=Math.Min(1,peekScale*Dpi*1.2);
            string file=peekFile;
            peekDetailReader.Replace(delegate{
                if(Volatile.Read(ref peekDetailSerial)!=serial)return;
                BitmapSource loaded=null;
                try{loaded=ImageDecoder.LoadRegion(file,w,h,rect,level,48);}catch(Exception){}
                if(Volatile.Read(ref peekDetailSerial)!=serial)return;
                Later(delegate{
                    if(!PeekOpen||peekDetailSerial!=serial||peekFile!=file||closed)return;
                    if(loaded==null){peekFailed=true;return;}
                    peekPixels=loaded;peekRect=rect;peekLevel=level;PositionPeek();
                });
            });
        }
    }
}
