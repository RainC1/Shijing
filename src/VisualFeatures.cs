using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    // A compact representation of the first, EXIF-oriented frame. A cell
    // contains the mean visible colour, opacity, luminance and local contrast.
    internal sealed class VisualFeatures {
        internal const int PreviewEdge=144;
        private const int Side=12, Count=Side*Side, Coarse=4;
        private static readonly int[][] Maps=MakeMaps(Side), SmallMaps=MakeMaps(Coarse);
        private struct Cell {
            internal byte R,G,B,A,Y,Detail;
        }
        private readonly Cell[] cells=new Cell[Count];
        private readonly byte[] blocks=new byte[Coarse*Coarse];
        private readonly double[] hue=new double[13],tone=new double[16];
        private readonly double[] mean=new double[5];
        internal readonly int Width,Height;
        private readonly double aspect,brightness,contrast;

        // Area sampling avoids dependence on the decoder's sampling phase.
        // This also handles very thin pictures and pictures smaller than 12 px.
        internal VisualFeatures(Picture picture){
            Width=picture.Width;Height=picture.Height;
            aspect=Math.Log(Width/(double)Height);
            BitmapSource image=picture.Bitmap;
            if(image.Format!=PixelFormats.Bgra32)
                image=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
            int w=image.PixelWidth,h=image.PixelHeight;
            var pixels=new byte[w*h*4];
            image.CopyPixels(pixels,w*4,0);
            for(int i=0;i<pixels.Length;i+=4){
                int a=pixels[i+3];
                // Hidden RGB under transparent pixels has no visual meaning.
                for(int k=0;k<3;k++)
                    pixels[i+k]=(byte)((pixels[i+k]*a+128*(255-a)+127)/255);
                int r=pixels[i+2],g=pixels[i+1],b=pixels[i];
                int high=Math.Max(Math.Max(r,g),b),low=Math.Min(Math.Min(r,g),b);
                double range=high-low,weight=range/(range+32);
                if(range>0){
                    double sector=high==r?(g-b)/range:high==g?2+(b-r)/range:4+(r-g)/range;
                    if(sector<0)sector+=6;
                    AddBin(hue,sector*2,weight,12);
                }
                hue[12]+=1-weight;
                AddBin(tone,Light(r,g,b)*(15.0/255),1,16);
            }
            for(int i=0;i<hue.Length;i++)hue[i]/=w*h;
            for(int i=0;i<tone.Length;i++)tone[i]/=w*h;
            double sum=0,square=0;
            for(int y=0;y<Side;y++)for(int x=0;x<Side;x++){
                Cell c=Average(pixels,w,h,x,y);
                cells[y*Side+x]=c;
                mean[0]+=c.R;mean[1]+=c.G;mean[2]+=c.B;mean[3]+=c.A;mean[4]+=c.Detail;
                sum+=c.Y;square+=c.Y*c.Y;
            }
            for(int i=0;i<mean.Length;i++)mean[i]/=Count;
            brightness=sum/Count;
            contrast=Math.Sqrt(Math.Max(0,square/Count-brightness*brightness));
            const int span=Side/Coarse;
            for(int y=0;y<Coarse;y++)for(int x=0;x<Coarse;x++){
                int value=0;
                for(int dy=0;dy<span;dy++)for(int dx=0;dx<span;dx++)
                    value+=cells[(y*span+dy)*Side+x*span+dx].Y;
                blocks[y*Coarse+x]=(byte)((value+span*span/2)/(span*span));
            }
        }
        private static int Light(int r,int g,int b){return (54*r+183*g+19*b+128)>>8;}
        private static byte Rounded(double value){return (byte)Math.Min(255,Math.Max(0,value+.5));}
        private static void AddBin(double[] histogram,double value,double weight,int bins){
            int left=(int)value;
            double part=value-left;
            histogram[left%bins]+=weight*(1-part);
            histogram[(left+1)%bins]+=weight*part;
        }
        private static Cell Average(byte[] pixels,int w,int h,int x,int y){
            int left=x*w,top=y*h,right=left+w,bottom=top+h;
            double r=0,g=0,b=0,a=0,l=0,s=0;
            for(int py=top/Side;py*Side<bottom;py++){
                int dy=Math.Min((py+1)*Side,bottom)-Math.Max(py*Side,top);
                for(int px=left/Side;px*Side<right;px++){
                    int i=(py*w+px)*4;
                    int area=dy*(Math.Min((px+1)*Side,right)-Math.Max(px*Side,left));
                    int light=Light(pixels[i+2],pixels[i+1],pixels[i]);
                    b+=area*pixels[i];g+=area*pixels[i+1];r+=area*pixels[i+2];a+=area*pixels[i+3];
                    l+=area*light;s+=area*light*light;
                }
            }
            double total=w*h;
            l/=total;
            return new Cell{R=Rounded(r/total),G=Rounded(g/total),B=Rounded(b/total),A=Rounded(a/total),
                Y=Rounded(l),Detail=Rounded(Math.Sqrt(Math.Max(0,s/total-l*l)))};
        }
        // Four rotations, with and without a reflection. All maps are
        // permutations, so transformed feature comparisons need no resampling.
        private static int[][] MakeMaps(int side) {
            var result=new int[8][];
            for(int turn=0;turn<8;turn++){
                int[] map=result[turn]=new int[side*side];
                for(int y=0;y<side;y++)for(int x=0;x<side;x++){
                    int u=turn>=4?side-1-x:x,v=y;
                    for(int k=0;k<(turn&3);k++){int t=u;u=side-1-v;v=t;}
                    map[y*side+x]=v*side+u;
                }
            }
            return result;
        }
        private static double Distribution(double[] x,double[] y){
            double difference=0;
            for(int i=0;i<x.Length;i++)difference+=Math.Abs(x[i]-y[i]);
            return difference*.5;
        }
        internal double Distance(VisualFeatures other){
            double palette=.20*Distribution(hue,other.hue)+.13*Distribution(tone,other.tone);
            double best=double.PositiveInfinity;
            for(int turn=0;turn<Maps.Length;turn++){
                var map=Maps[turn];
                double color=0,opacity=0,difference=0,texture=0,gradient=0;
                double lumaOffset=brightness-other.brightness;
                for(int i=0;i<Count;i++){
                    Cell a=cells[i],b=other.cells[map[i]];
                    color+=Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B);
                    opacity+=Math.Abs(a.A-b.A);
                    difference+=Math.Abs(a.Y-b.Y-lumaOffset);
                    texture+=Math.Abs(a.Detail-b.Detail);
                    if(i%Side!=0)gradient+=Math.Abs((a.Y-cells[i-1].Y)-(b.Y-other.cells[map[i-1]].Y));
                    if(i>=Side)gradient+=Math.Abs((a.Y-cells[i-Side].Y)-(b.Y-other.cells[map[i-Side]].Y));
                }
                double distance=palette+.28*color/(Count*3*108)+.18*difference/(Count*75)+
                    .13*gradient/(2*(Count-Side)*46)+.08*texture/(Count*35)+.32*opacity/(Count*255);
                // Keep colour edits of the same composition close, even when
                // their hue distributions have little overlap.
                if(contrast>20&&other.contrast>20){
                    double structural=.56*difference/(Count*45)+.26*gradient/(2*(Count-Side)*28)+
                        .18*texture/(Count*22)+.19*color/(Count*3*120)+palette*.36+.32*opacity/(Count*255);
                    distance=Math.Min(distance,structural);
                }
                if(turn!=0)distance+=.012;
                best=Math.Min(best,distance);
            }
            return Math.Min(1,best);
        }

        // This coarse metric is invariant under the same eight permutations.
        // It is also a lower-cost precondition for the detailed version test.
        internal double CoarseDistance(VisualFeatures other){
            double common=0;
            for(int i=0;i<mean.Length;i++)common=Math.Max(common,Math.Abs(mean[i]-other.mean[i]));
            int best=int.MaxValue;
            foreach(var map in SmallMaps){
                int sum=0;
                for(int i=0;i<blocks.Length;i++)sum+=Math.Abs(blocks[i]-other.blocks[map[i]]);
                best=Math.Min(sum,best);
            }
            return Math.Max(common,best/(double)blocks.Length);
        }
        internal const double VersionRadius=12;
        internal bool IsVersion(VisualFeatures other){
            if(CoarseDistance(other)>VersionRadius)return false;
            for(int turn=0;turn<Maps.Length;turn++){
                if(Math.Abs(aspect-((turn&1)==0?other.aspect:-other.aspect))>.045)continue;
                var map=Maps[turn];
                int color=0,alpha=0,detail=0;
                double centered=0,offset=brightness-other.brightness;
                for(int i=0;i<Count;i++){
                    Cell a=cells[i],b=other.cells[map[i]];
                    color+=Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B);
                    alpha+=Math.Abs(a.A-b.A);detail+=Math.Abs(a.Detail-b.Detail);
                    double diff=a.Y-b.Y-offset;
                    centered+=diff*diff;
                }
                double spread=Math.Max(contrast,other.contrast);
                // Flat fills and blank pages need a tighter tolerance. A small
                // global exposure shift is less important than changed shapes.
                double allowed=Math.Min(8,1.8+.15*spread);
                double rgbLimit=Math.Min(11,2+.28*spread);
                if(color<=Count*3*rgbLimit&&alpha<=Count*3&&detail<=Count*6&&
                   centered<=Count*allowed*allowed)return true;
            }
            return false;
        }
    }
}
