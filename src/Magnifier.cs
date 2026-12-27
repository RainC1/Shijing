using System;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private const int LensSize=204;
        private readonly LatestWork lensWorker=new LatestWork();
        private readonly DispatcherTimer lensRest=Timer(64);
        private int lensVersion,lensPower=2;
        private bool lensOn,lensHeld,lensFailed;
        private Canvas lensCapture;
        private Pane lensPane;
        private Point lensPoint;
        private BitmapSource lensPixels;
        private Int32Rect lensRect;
        private double lensLevel;
        private string lensFile;
        private CompareFrame lensFrame;
        private Picture LensImage{get{return lensPane==null?picture:lensPane.Preview;}}
        private void HookLens(){
            On("Lens",ToggleLens);
            HookLensSurface(Get<Canvas>("Surface"),null);
            lensRest.Tick+=delegate{lensRest.Stop();ReadLensDetail();};
            stage.PreviewMouseWheel+=(s,e)=>{
                if((!lensHeld&&!lensOn)||lensFile==null||(Keyboard.Modifiers&ModifierKeys.Control)!=0)return;
                e.Handled=true;
                int delta=lensWheel.Add(e.Delta,Environment.TickCount);
                if(delta==0)return;
                lensPower=delta>0?Math.Min(8,lensPower*2):Math.Max(2,lensPower/2);
                RefreshLens();
            };
        }
        private void HookLensSurface(Canvas area,Pane pane){
            area.MouseDown+=(s,e)=>{
                if(e.ChangedButton!=MouseButton.Middle||!LensAvailable(pane)||dragging||panning!=null)return;
                if(!area.CaptureMouse())return;
                lensHeld=true;lensCapture=area;
                if(!lensOn)lensPower=options.LensPower;
                PointLens(pane,e.GetPosition(area));e.Handled=true;
            };
            area.MouseUp+=(s,e)=>{
                if(e.ChangedButton!=MouseButton.Middle||lensCapture!=area)return;
                ReleaseLens();e.Handled=true;
            };
            area.LostMouseCapture+=delegate{if(lensCapture==area)ReleaseLens();};
            area.MouseMove+=(s,e)=>{
                if(!lensOn&&!lensHeld)return;
                if(lensHeld&&e.MiddleButton!=MouseButtonState.Pressed)ReleaseLens();
                if(lensHeld||lensOn)PointLens(pane,e.GetPosition(area));
            };
            area.MouseLeave+=delegate{if(lensPane==pane&&!lensHeld)HideLens();};
        }
        private bool LensAvailable(Pane pane){
            return !Reading&&!inGallery&&!closed&&!quickOpen&&!Inspecting&&!OrganizerOpen&&!PathOpen&&
                !prefs.IsVisible&&pending==null&&(Comparing?pane!=null&&panes.Contains(pane)&&pane.Ready:
                    pane==null&&picture!=null&&current!=null);
        }
        private void ToggleLens(){
            if(lensOn){StopLens();return;}
            var pane=Comparing?activePane:null;
            if(!LensAvailable(pane))return;
            lensOn=true;lensPower=options.LensPower;
            var button=Get<Button>("Lens");
            Accent(button,true);
            AutomationProperties.SetName(button,"关闭放大镜");
            button.ToolTip="关闭放大镜  M / Esc · 滚轮调整倍率";
            var area=pane==null?Get<Canvas>("Surface"):pane.Canvas;
            PointLens(pane,area.IsMouseOver?Mouse.GetPosition(area):new Point(area.ActualWidth/2,area.ActualHeight/2));
            if(lensFile==null)PointLens(pane,pane==null?Center:pane.Centre);
            Tip("放大镜 · 滚轮调倍率，Esc 关闭");
        }
        private void ReleaseLens(){
            var capture=lensCapture;
            lensHeld=false;lensCapture=null;
            if(capture!=null&&capture.IsMouseCaptured)capture.ReleaseMouseCapture();
            if(!lensOn)HideLens();
        }
        private void HideLens(){
            if(lensFile==null)return;
            lensRest.Stop();lensWorker.Replace(null);Interlocked.Increment(ref lensVersion);
            lensPixels=null;lensFile=null;lensPane=null;lensFailed=false;lensLevel=0;
            Get<Image>("LensPhoto").Source=null;
            Show("LensLayer",false);
        }
        private void StopLens(){
            if(!lensHeld&&!lensOn&&lensFile==null)return;
            lensOn=false;ReleaseLens();lensWheel.Clear();
            var button=Get<Button>("Lens");Accent(button,false);
            AutomationProperties.SetName(button,"放大镜");
            button.ToolTip="放大镜  M · 按住鼠标中键临时查看";
        }
        private void RefreshLens(){
            if(lensFile!=null)PointLens(lensPane,lensPoint);
        }
        private void PointLens(Pane pane,Point point){
            if((!lensHeld&&!lensOn)||!LensAvailable(pane)){HideLens();return;}
            var area=pane==null?Get<Canvas>("Surface"):pane.Canvas;
            var file=pane==null?current:pane.File;
            var source=pane==null?picture:pane.Preview;
            var frame=pane==null?SingleFrame:pane.Frame;
            if(!frame.Transform.HasInverse||!new Rect(area.RenderSize).Contains(point)){HideLens();return;}
            var inverse=frame.Transform;inverse.Invert();
            Point imagePoint=inverse.Transform(point);
            if(!new Rect(0,0,source.Width,source.Height).Contains(imagePoint)){HideLens();return;}
            if(lensFile!=file||lensPane!=pane){HideLens();lensFile=file;lensPane=pane;}
            lensPoint=point;
            Point location=area.TranslatePoint(point,stage);
            var ring=Get<Grid>("LensRing");
            double span=Math.Min(212,Math.Max(90,Math.Min(stage.ActualWidth,stage.ActualHeight)-8));
            ring.RenderTransform=span==212?Transform.Identity:new ScaleTransform(span/212,span/212);
            Canvas.SetLeft(ring,Math.Max(3,Math.Min(stage.ActualWidth-span-3,location.X-span/2)));
            Canvas.SetTop(ring,Math.Max(3,Math.Min(stage.ActualHeight-span-3,location.Y-span/2)));
            double factor=lensPower*212/span;
            Matrix m=frame.Transform;
            m.Translate(-point.X,-point.Y);m.Scale(factor,factor);m.Translate(LensSize/2,LensSize/2);
            lensFrame=new CompareFrame{Transform=m,Zoom=frame.Zoom*factor,Area=new Size(LensSize,LensSize)};
            var canvas=Get<Canvas>("LensCanvas");
            canvas.Background=stage.Background;
            PositionMat(Get<Border>("LensMat"),m,source.Width,source.Height);
            Text("LensLabel",lensPower+"×");
            Show("Previous",false);Show("Next",false);Show("LensLayer",true);
            PaintLens(source);
        }
        private void PaintLens(Picture source){
            int w=source.Width,h=source.Height;
            bool playing=lensPane==null&&animatedFrame;
            BitmapSource pixels=playing?(BitmapSource)photo.Source:source.Bitmap;
            var view=lensFrame.VisibleRegion(w,h,0);
            double wanted=Math.Min(1,lensFrame.Zoom*Dpi);
            bool ready=playing||pixels.PixelWidth>=w*wanted-.5&&pixels.PixelHeight>=h*wanted-.5;
            var m=lensFrame.Transform;
            if(!ready&&lensPixels!=null&&CompareFrame.Contains(lensRect,view)){
                pixels=lensPixels;
                w=lensRect.Width;h=lensRect.Height;
                m.TranslatePrepend(lensRect.X,lensRect.Y);
                ready=lensLevel>=wanted-.001;
            }
            var image=Get<Image>("LensPhoto");
            image.Width=w;image.Height=h;image.Source=pixels;
            image.RenderTransform=new MatrixTransform(m);
            // The preview follows the pointer synchronously. Only a stationary
            // lens asks the decoder for original pixels around that point.
            lensRest.Stop();
            if(!ready&&!lensFailed&&!dragging&&panning==null)lensRest.Start();
        }
        private void ReadLensDetail(){
            if(lensFile==null||!LensAvailable(lensPane))return;
            int id=turn,revision=lensVersion;
            int w=LensImage.Width,h=LensImage.Height;
            string file=lensFile;
            var rect=lensFrame.VisibleRegion(w,h,82);
            if(rect.Width<=0||rect.Height<=0)return;
            double level=Math.Min(1,lensFrame.Zoom*Dpi*1.25);
            lensWorker.Replace(delegate{
                if(!IsCurrent(id)||revision!=Volatile.Read(ref lensVersion))return;
                BitmapSource loaded=null;
                try{loaded=ImageDecoder.LoadRegion(file,w,h,rect,level);}
                catch(Exception){ /* The live preview remains usable. */ }
                Later(delegate{
                    if(!IsCurrent(id)||revision!=lensVersion||lensFile!=file||!LensAvailable(lensPane))return;
                    if(loaded==null){lensFailed=true;Text("LensLabel",lensPower+"× · 预览");return;}
                    lensRect=rect;lensLevel=level;lensPixels=loaded;
                    PaintLens(LensImage);
                });
            });
        }
    }
}
