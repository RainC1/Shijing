using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private static int DisplayEdge(double width,double height,double dpi){
            double required=Math.Max(width,height)*dpi;
            return required<=1024?1024:required<=1536?1536:required<=2304?2304:required<=3072?3072:3840;
        }
        private bool CanPanSingle{
            get{return picture!=null&&((angle%180==0?picture.Width:picture.Height)*scale>stage.ActualWidth+.01||
                (angle%180==0?picture.Height:picture.Width)*scale>stage.ActualHeight+.01);}
        }
        private void SizeViewerControls(){
            double width=win.ActualWidth;
            bool pause=Get<Button>("Pause").Visibility==Visibility.Visible;
            Show("Hint",width>1120);
            Show("AlphaButton",width>=(pause?780:745));
            Show("OpenFileLabel",width>=825);
        }
        private readonly DispatcherTimer zoomRest=Timer(88),singleRest=Timer(110);
        private readonly LatestWork singleReader=new LatestWork();
        private Matrix singleTransform=Matrix.Identity;
        private int singleRevision;
        private bool zooming,singleFailed;
        private BitmapSource singlePixels;
        private Int32Rect singleRect;
        private double singleLevel;
        private CompareFrame SingleFrame{
            get{return new CompareFrame{Area=stage.RenderSize,Transform=singleTransform,Zoom=scale};}
        }
        private void HookSingleDetail(){
            zoomRest.Tick+=delegate{FinishZoom();};
            singleRest.Tick+=delegate{singleRest.Stop();LoadSingleDetail();};
        }
        private void BeginZoom(){
            zooming=true;
            zoomRest.Stop();zoomRest.Start();
        }
        private void FinishZoom(){
            zoomRest.Stop();zooming=false;
            if(!dragging)RenderOptions.SetBitmapScalingMode(photo,BitmapScalingMode.HighQuality);
        }
        private void ResetSingleDetail(){
            FinishZoom();singleRest.Stop();singleReader.Replace(null);
            Interlocked.Increment(ref singleRevision);
            singlePixels=null;singleLevel=0;singleFailed=false;
        }
        private void RenderSingle(){
            if(picture==null)return;
            int w=picture.Width,h=picture.Height;
            var m=singleTransform;
            // Replace, don't paint the same translucent pixels twice.
            if(!animatedFrame){
                if(singlePixels!=null&&CompareFrame.Contains(singleRect,SingleFrame.VisibleRegion(w,h,0))){
                    photo.Source=singlePixels;
                    m.TranslatePrepend(singleRect.X,singleRect.Y);
                    w=singleRect.Width;h=singleRect.Height;
                } else photo.Source=picture.Bitmap;
            }
            photo.Width=w;photo.Height=h;
            photo.RenderTransform=new MatrixTransform(m);
        }
        private bool WantsDetail(){
            if(Reading||Comparing||inGallery||picture==null||pending!=null||originalRequested||
                current==null||animatedFrame||dragging||closed||singleFailed)return false;
            int w=picture.Width,h=picture.Height;
            double wanted=Math.Min(1,scale*Dpi);
            if(picture.Bitmap.PixelWidth>=w*wanted-.5&&picture.Bitmap.PixelHeight>=h*wanted-.5)return false;
            return singlePixels==null||singleLevel<wanted-.001||
                !CompareFrame.Contains(singleRect,SingleFrame.VisibleRegion(w,h,0));
        }
        private void NeedDetail(){
            singleRest.Stop();
            Interlocked.Increment(ref singleRevision);
            if(WantsDetail())singleRest.Start();
        }
        private void LoadSingleDetail(){
            if(!WantsDetail())return;
            int id=turn,revision=singleRevision;
            string file=current;
            int w=picture.Width,h=picture.Height;
            // Small photos get their whole original. A large panorama or a
            // high-megapixel photo needs only a padded viewport, even at 1:1.
            bool cropped=(long)w*h>12000000||Math.Max(w,h)>8192;
            var region=SingleFrame.VisibleRegion(w,h,128/Dpi);
            double level=Math.Min(1,scale*Dpi*1.22);
            singleReader.Replace(delegate{
                if(!IsCurrent(id)||revision!=Volatile.Read(ref singleRevision))return;
                try{
                    Picture full=null;BitmapSource pixels=null;
                    if(cropped)pixels=ImageDecoder.LoadRegion(file,w,h,region,level,48);
                    else full=cache.Get(file,0);
                    if(!IsCurrent(id)||revision!=Volatile.Read(ref singleRevision))return;
                    Later(delegate{
                        if(!IsCurrent(id)||revision!=singleRevision||!WantsDetail())return;
                        if(cropped){
                            singlePixels=pixels;singleRect=region;singleLevel=level;
                            RenderSingle();RefreshLens();
                        }else{
                            if(full.Width!=w||full.Height!=h){Tip("图片尺寸已变化，请按 F5 刷新");return;}
                            originalRequested=true;picture=full;UpdateInfo();Position();
                            if(!String.IsNullOrEmpty(full.Note))Tip(full.Note);
                        }
                    });
                } catch(Exception){
                    Later(delegate{
                        if(!IsCurrent(id)||revision!=singleRevision||animatedFrame)return;
                        singleFailed=true;Tip("未能读取细节，已保留预览。按 F5 可重试");
                    });
                }
            });
        }
    }
}
