using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private double wordZoom=1,wordDx,wordDy;
        private Point? wordDrag;
        private int wordPixelWidth,wordPixelHeight;
        private bool wordChoosing;
        private Point? wordOrigin;
        private Int32Rect? wordCrop;
        private Grid WordView{get{return Get<Grid>("WordViewport");}}
        private Image WordImage{get{return Get<Image>("WordPicture");}}
        private Point WordCenter{get{return new Point(WordView.ActualWidth*.5,WordView.ActualHeight*.5);}}
        private void HookWordPreview(){
            On("WordCrop",()=>{
                if(!WordsOpen||WordImage.Source==null)return;
                if(wordChoosing){EndWordSelection();return;}
                if(wordCrop.HasValue){
                    wordCrop=null;selectedPages.Clear();
                    EndWordSelection();ReadWords(wordMode);return;
                }
                wordChoosing=true;UpdateWordSelection();WordInstructions();
            });
            On("WordPlus",()=>ZoomWordPhoto(wordZoom*1.4,WordCenter));
            On("WordMinus",()=>ZoomWordPhoto(wordZoom/1.4,WordCenter));
            On("WordFit",()=>ZoomWordPhoto(1,WordCenter));
            var area=WordView;
            area.SizeChanged+=delegate{
                if(!WordsOpen)return;
                wordOrigin=null;PositionWordPhoto();
            };
            area.MouseWheel+=(s,e)=>{
                if(!WordsOpen||wordOrigin.HasValue)return;
                ZoomWordPhoto(wordZoom*Math.Pow(1.2,e.Delta/120.0),e.GetPosition(area));
                e.Handled=true;
            };
            area.MouseLeftButtonDown+=(s,e)=>{
                if(!WordsOpen||WordImage.Source==null)return;
                e.Handled=true;
                if(wordChoosing){
                    if(area.CaptureMouse())wordOrigin=e.GetPosition(area);
                    return;
                }
                if(e.ClickCount==2){ZoomWordPhoto(wordZoom>1?1:2,e.GetPosition(area));return;}
                if(wordZoom>1&&area.CaptureMouse())wordDrag=e.GetPosition(area);
            };
            area.MouseMove+=(s,e)=>{
                if(wordOrigin.HasValue){
                    PaintWordSelection(ClipToWordImage(new Rect(wordOrigin.Value,e.GetPosition(area))));
                    return;
                }
                if(!wordDrag.HasValue)return;
                var next=e.GetPosition(area);
                wordDx+=next.X-wordDrag.Value.X;wordDy+=next.Y-wordDrag.Value.Y;wordDrag=next;
                PositionWordPhoto();
            };
            area.MouseLeftButtonUp+=(s,e)=>{
                if(wordChoosing&&wordOrigin.HasValue){
                    var drag=new Rect(wordOrigin.Value,e.GetPosition(area));
                    wordOrigin=null;UseWordSelection(drag);e.Handled=true;
                }
                if(area.IsMouseCaptured)area.ReleaseMouseCapture();
            };
            area.LostMouseCapture+=delegate{
                wordDrag=null;
                if(wordOrigin.HasValue){wordOrigin=null;PaintWordSelection(Rect.Empty);}
            };
        }
        private void EndWordSelection(){
            wordChoosing=false;wordOrigin=null;
            if(WordView.IsMouseCaptured)WordView.ReleaseMouseCapture();
            UpdateWordSelection();WordInstructions();
        }
        private Rect WordBounds{
            get{return new Rect(Canvas.GetLeft(WordImage),Canvas.GetTop(WordImage),WordImage.Width,WordImage.Height);}
        }
        private Rect ClipToWordImage(Rect r){
            return Rect.Intersect(Rect.Intersect(WordBounds,r),new Rect(0,0,WordView.ActualWidth,WordView.ActualHeight));
        }
        private void UseWordSelection(Rect drag){
            if(!WordsOpen||!wordChoosing||WordImage.Source==null)return;
            Rect r=ClipToWordImage(drag),bounds=WordBounds;
            if(!r.IsEmpty&&r.Width>=4&&r.Height>=4){
                double x=wordPixelWidth/bounds.Width,y=wordPixelHeight/bounds.Height;
                int left=Math.Max(0,(int)Math.Floor((r.Left-bounds.Left)*x));
                int top=Math.Max(0,(int)Math.Floor((r.Top-bounds.Top)*y));
                int right=Math.Min(wordPixelWidth,(int)Math.Ceiling((r.Right-bounds.Left)*x));
                int bottom=Math.Min(wordPixelHeight,(int)Math.Ceiling((r.Bottom-bounds.Top)*y));
                if(right-left>=8&&bottom-top>=8){
                    wordCrop=new Int32Rect(left,top,right-left,bottom-top);
                    selectedPages.Clear();
                    EndWordSelection();ReadWords(wordMode);return;
                }
            }
            PaintWordSelection(Rect.Empty);
            WordHint("选区太小，请在图中重新拖出一个稍大的矩形。",true);
        }
        private void UpdateWordSelection(){
            var button=Get<Button>("WordCrop");
            button.IsEnabled=WordImage.Source!=null;
            button.Content=wordChoosing?"取消":wordCrop.HasValue?"整图":"框选";
            button.ToolTip=wordChoosing?"取消框选   Esc":wordCrop.HasValue?"返回整图，保留整图的校对内容":"拖出矩形，只识别框内的文字";
            WordView.Cursor=wordChoosing?Cursors.Cross:wordZoom>1?Cursors.Hand:Cursors.Arrow;
            if(wordCrop.HasValue&&WordImage.Source!=null){
                var image=WordBounds;
                double x=image.Width/wordPixelWidth,y=image.Height/wordPixelHeight;
                var r=wordCrop.Value;
                PaintWordSelection(new Rect(image.X+x*r.X,image.Y+y*r.Y,x*r.Width,y*r.Height));
            }else PaintWordSelection(Rect.Empty);
        }
        private void PaintWordSelection(Rect viewBox){
            var overlay=Get<System.Windows.Shapes.Path>("WordMask");
            var frame=Get<System.Windows.Shapes.Rectangle>("WordFrame");
            bool visible=!viewBox.IsEmpty&&viewBox.Width>0&&viewBox.Height>0;
            Show("WordFrame",visible);
            if(!visible){overlay.Data=null;return;}
            var path=new GeometryGroup{FillRule=FillRule.EvenOdd};
            path.Children.Add(new RectangleGeometry(WordBounds));
            path.Children.Add(new RectangleGeometry(viewBox));
            overlay.Data=path;
            frame.Width=viewBox.Width;frame.Height=viewBox.Height;
            Canvas.SetLeft(frame,viewBox.X);Canvas.SetTop(frame,viewBox.Y);
        }
        private void ZoomWordPhoto(double zoom,Point point){
            if(!WordsOpen||WordImage.Source==null)return;
            double next=Math.Max(1,Math.Min(64,zoom)),factor=next/wordZoom;
            wordDx=wordDx*factor+(point.X-WordCenter.X)*(1-factor);
            wordDy=wordDy*factor+(point.Y-WordCenter.Y)*(1-factor);
            wordZoom=next;PositionWordPhoto();
        }
        private void PositionWordPhoto(){
            var view=WordView;
            var image=WordImage;
            var source=image.Source as BitmapSource;
            if(source==null||view.ActualHeight<=0||view.ActualWidth<=0)return;
            double ratio=Math.Min(view.ActualWidth/source.PixelWidth,view.ActualHeight/source.PixelHeight)*wordZoom;
            image.Width=source.PixelWidth*ratio;image.Height=source.PixelHeight*ratio;
            double x=(image.Width-view.ActualWidth)*.5,y=(image.Height-view.ActualHeight)*.5;
            wordDx=x>0?Math.Max(-x,Math.Min(x,wordDx)):0;
            wordDy=y>0?Math.Max(-y,Math.Min(y,wordDy)):0;
            Canvas.SetLeft(image,wordDx-x);Canvas.SetTop(image,wordDy-y);
            Show("WordSize",view.ActualWidth>=318);
            UpdateWordSelection();
        }
        private void ClearWordPhoto(){
            if(WordView.IsMouseCaptured)WordView.ReleaseMouseCapture();
            wordDrag=null;wordDx=wordDy=0;wordZoom=1;
            wordOrigin=null;wordChoosing=false;wordCrop=null;selectedPages.Clear();
            WordImage.Source=null;
            UpdateWordSelection();
            Text("WordSize","");
        }
        private async void LoadWordPhoto(FoundPhoto stamp){
            ClearWordPhoto();
            Text("WordPhotoHint","正在打开原图…");
            Show("WordPhotoHint",true);
            WordView.Background=Brush("#111517");
            try{
                bool light=false;
                var preview=await Task.Run(()=>{
                    using(var stream=new FileStream(stamp.File,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                        int count;
                        var bounds=ImageDecoder.Inspect(stream,0,out count);
                        double longer=Math.Max(bounds.Width,bounds.Height);
                        double factor=Math.Min(1,Math.Sqrt(6000000.0/(bounds.Width*(double)bounds.Height)));
                        stream.Position=0;
                        var result=ImageDecoder.Decode(stream,(int)Math.Min(8192,Math.Ceiling(longer*factor)));
                        light=LightMatte(result.Bitmap);
                        stamp.Check();
                        return result;
                    }
                });
                if(closed||wordPhoto!=stamp)return;
                Show("WordPhotoHint",false);
                if(light)WordView.Background=Brush("#F1F4F5");
                wordPixelWidth=preview.Width;wordPixelHeight=preview.Height;
                WordImage.Source=preview.Bitmap;
                Text("WordSize",preview.Width+" × "+preview.Height);
                PositionWordPhoto();
            }catch(Exception){if(!closed&&wordPhoto==stamp)Text("WordPhotoHint","无法显示预览");}
        }
        private static bool LightMatte(BitmapSource bitmap){
            if(bitmap.Format!=PixelFormats.Bgra32&&bitmap.Format!=PixelFormats.Pbgra32&&bitmap.Format!=PixelFormats.Indexed8)return false;
            double scale=Math.Min(1,180.0/Math.Max(bitmap.PixelHeight,bitmap.PixelWidth));
            BitmapSource sample=new FormatConvertedBitmap(bitmap,PixelFormats.Pbgra32,null,0);
            if(scale<1)sample=new TransformedBitmap(sample,new ScaleTransform(scale,scale));
            var data=new byte[sample.PixelHeight*sample.PixelWidth*4];
            sample.CopyPixels(data,sample.PixelWidth*4,0);
            long alpha=0,total=0;
            for(int n=0;n<data.Length;n+=4){alpha+=data[n+3];total+=data[n]+2*data[n+1]+data[n+2];}
            return alpha<data.Length*255L/5&&total*255<alpha*4*150;
        }
    }
}
