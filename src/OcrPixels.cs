using System;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    // One bounded strip of source pixels. Detection uses a scaled copy but
    // line crops sample the unscaled strip, including for small screenshot text.
    internal sealed class OcrPixels {
        private readonly byte[] bgra;
        private readonly int width,height,offsetX,offsetY,resizedWidth,resizedHeight;
        internal readonly int MapWidth,MapHeight;
        private readonly double stepX,stepY;
        private static readonly float[] Mean={.485f,.456f,.406f};
        private static readonly float[] Std={.229f,.224f,.225f};
        internal OcrPixels(BitmapSource input){
            if(input.Format!=PixelFormats.Bgra32)input=new FormatConvertedBitmap(input,PixelFormats.Bgra32,null,0);
            width=input.PixelWidth;height=input.PixelHeight;
            bgra=new byte[4*width*height];
            input.CopyPixels(bgra,width*4,0);
            // A transparent white caption needs a dark matte; black or colored
            // text on a transparent canvas normally needs a light one.
            int visible=0,transparent=0;
            long sum=0;
            for(int n=0;n<bgra.Length;n+=4){
                if(bgra[n+3]>=128){
                    sum+=bgra[n]+2*bgra[n+1]+bgra[n+2];visible++;
                }else transparent++;
            }
            int matte=transparent>visible&&visible>0&&sum>visible*4L*168?24:255;
            for(int n=0;n<bgra.Length;n+=4){
                int a=bgra[n+3];if(a==255)continue;
                for(int i=n;i<n+3;i++)bgra[i]=(byte)((bgra[i]*a+(255-a)*matte+127)/255);
                bgra[n+3]=255;
            }
            int longest=Math.Max(width,height);
            double scale=longest>1376?1376.0/longest:longest<880?Math.Min(2.5,880.0/longest):1.0;
            resizedWidth=Math.Max(1,(int)Math.Round(width*scale));
            resizedHeight=Math.Max(1,(int)Math.Round(height*scale));
            // Symmetric padding, no aspect ratio distortion. Every input side
            // must be divisible by 32. Keep an outer margin even on tight crops.
            MapWidth=((resizedWidth+24+31)/32)*32;MapHeight=((resizedHeight+24+31)/32)*32;
            offsetX=(MapWidth-resizedWidth)/2;offsetY=(MapHeight-resizedHeight)/2;
            stepX=width/(double)resizedWidth;stepY=height/(double)resizedHeight;
        }
        internal double SourceX(OcrBox box){return (box.X-offsetX)*stepX;}
        internal double SourceY(OcrBox box){return (box.Y-offsetY)*stepY;}
        internal WordLine Line(OcrBox box,double x,double y,double sx,double sy){
            return new WordLine{X=x+SourceX(box)*sx,Y=y+SourceY(box)*sy,
                Width=box.Width*stepX*sx,Height=box.Height*stepY*sy,Cos=box.Cos,Sin=box.Sin};
        }
        internal float[] DetectorInput(CancellationToken token){
            byte[] raw=bgra;
            if(width!=resizedWidth||height!=resizedHeight){
                BitmapSource source=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,bgra,width*4);
                var scaled=new TransformedBitmap(source,new ScaleTransform(1/stepX,1/stepY));
                if(scaled.PixelWidth!=resizedWidth||scaled.PixelHeight!=resizedHeight)
                    throw new InvalidOperationException("文字定位缩放失败。");
                raw=new byte[4*resizedWidth*resizedHeight];
                scaled.CopyPixels(raw,4*resizedWidth,0);
            }
            int plane=MapWidth*MapHeight;
            var tensor=new float[3*plane];
            for(int y=0;y<MapHeight;y++){
                if((y&63)==0)token.ThrowIfCancellationRequested();
                int start=Math.Min(resizedHeight-1,Math.Max(0,y-offsetY))*resizedWidth;
                for(int x=0;x<MapWidth;x++){
                    int b=4*(start+Math.Min(resizedWidth-1,Math.Max(0,x-offsetX)));
                    int p=y*MapWidth+x;
                    for(int c=0;c<3;c++,p+=plane)tensor[p]=(raw[b+c]/255f-Mean[c])/Std[c];
                }
            }
            return tensor;
        }
        // Undo line rotation and resample directly into a planar BGR tensor.
        // The recognizer expects 48px high lines padded with mid-gray at right.
        internal float[] Crop(OcrBox box,bool reverse,out int stride){
            int inkWidth=Math.Max(4,Math.Min(2304,(int)Math.Ceiling(48*box.Width/box.Height)));
            stride=Math.Max(320,(inkWidth+7)&~7);
            int plane=stride*48;
            var data=new float[plane*3];
            double c=reverse?-box.Cos:box.Cos,s=reverse?-box.Sin:box.Sin;
            double dx=c*box.Width/inkWidth*stepX,dy=s*box.Width/inkWidth*stepY;
            for(int y=0;y<48;y++){
                double v=((y+.5)/48-.5)*box.Height;
                double x0=SourceX(box)-.5-.5*(inkWidth-1)*dx-s*v*stepX;
                double y0=SourceY(box)-.5-.5*(inkWidth-1)*dy+c*v*stepY;
                for(int x=0;x<inkWidth;x++){
                    double u=Math.Max(0,Math.Min(width-1.001,x0+x*dx));
                    double t=Math.Max(0,Math.Min(height-1.001,y0+x*dy));
                    int ix=(int)u,iy=(int)t;
                    int a=(iy*width+ix)*4,b=a+width*4;
                    double fx=u-ix,fy=t-iy;
                    int p=y*stride+x;
                    for(int channel=0;channel<3;channel++,p+=plane,a++,b++){
                        double top=bgra[a]+fx*(bgra[a+4]-bgra[a]);
                        double low=bgra[b]+fx*(bgra[b+4]-bgra[b]);
                        data[p]=(float)((top+fy*(low-top))/127.5-1);
                    }
                }
            }
            return data;
        }
    }
}
